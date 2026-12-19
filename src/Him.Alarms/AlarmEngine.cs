using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Him.Core.Points;

namespace Him.Alarms
{
    public sealed class AlarmEngine : IAsyncDisposable
    {
        private readonly Dictionary<PointKey, PointState> _points;
        private readonly Channel<AlarmMessage> _inbox;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<AlarmEngine> _logger;
        private readonly Task _loopTask;
        private IReadOnlyDictionary<PointKey, PointAlarmSnapshot> _snapshot =
            new Dictionary<PointKey, PointAlarmSnapshot>();

        public AlarmEngine(
            IEnumerable<PointAlarmRule> rules,
            TimeProvider? timeProvider = null,
            ILogger<AlarmEngine>? logger = null)
        {
            if (rules == null)
            {
                throw new ArgumentNullException(nameof(rules));
            }

            _timeProvider = timeProvider ?? TimeProvider.System;
            _logger = logger ?? NullLogger<AlarmEngine>.Instance;
            _points = new Dictionary<PointKey, PointState>();
            foreach (var rule in rules)
            {
                if (rule == null)
                {
                    continue;
                }

                if (_points.ContainsKey(rule.PointKey))
                {
                    throw new ArgumentException($"点位 {rule.PointKey} 存在重复报警规则。", nameof(rules));
                }

                var conditions = new ConditionState[rule.Thresholds.Count];
                for (var i = 0; i < conditions.Length; i++)
                {
                    conditions[i] = new ConditionState(rule.Thresholds[i]);
                }

                _points.Add(rule.PointKey, new PointState(rule, conditions));
            }

            _inbox = Channel.CreateUnbounded<AlarmMessage>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
            _loopTask = Task.Run(() => RunAsync());
        }

        public event Action<AlarmEvent>? AlarmEvent;

        public IReadOnlyDictionary<PointKey, PointAlarmSnapshot> GetSnapshot()
        {
            return Volatile.Read(ref _snapshot);
        }

        public async ValueTask PostSamplesAsync(
            IReadOnlyList<PointSample> samples,
            CancellationToken cancellationToken = default)
        {
            if (samples == null)
            {
                throw new ArgumentNullException(nameof(samples));
            }

            var copy = new PointSample[samples.Count];
            for (var i = 0; i < samples.Count; i++)
            {
                copy[i] = samples[i];
            }

            await _inbox.Writer.WriteAsync(AlarmMessage.SamplesMessage(copy), cancellationToken).ConfigureAwait(false);
        }

        public async Task<bool> AcknowledgeAsync(PointKey pointKey, CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _inbox.Writer.WriteAsync(AlarmMessage.Acknowledge(pointKey, completion), cancellationToken)
                .ConfigureAwait(false);
            return await completion.Task.ConfigureAwait(false);
        }

        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _inbox.Writer.WriteAsync(AlarmMessage.Flush(completion), cancellationToken).ConfigureAwait(false);
            await completion.Task.ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            _inbox.Writer.TryComplete();
            try
            {
                await _loopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            foreach (var state in _points.Values)
            {
                CancelTimer(state);
            }
        }

        private async Task RunAsync()
        {
            try
            {
                while (await _inbox.Reader.WaitToReadAsync().ConfigureAwait(false))
                {
                    while (_inbox.Reader.TryRead(out var message))
                    {
                        try
                        {
                            ProcessMessage(message);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "报警引擎处理消息异常。");
                            message.Completion?.TrySetResult(false);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "报警引擎循环异常退出。");
            }
        }

        private void ProcessMessage(AlarmMessage message)
        {
            switch (message.Kind)
            {
                case AlarmMessageKind.Samples:
                    ProcessSamples(message.Samples!);
                    PublishSnapshot();
                    break;
                case AlarmMessageKind.Timer:
                    ProcessTimer(message.PointKey, message.TimerGeneration);
                    PublishSnapshot();
                    break;
                case AlarmMessageKind.Acknowledge:
                {
                    var result = ProcessAcknowledge(message.PointKey, message.Completion);
                    PublishSnapshot();
                    message.Completion?.TrySetResult(result);
                    break;
                }
                case AlarmMessageKind.Flush:
                    message.Completion?.TrySetResult(true);
                    break;
                default:
                    // 配置重载消息在后续阶段接入。
                    break;
            }
        }

        private void ProcessSamples(PointSample[] samples)
        {
            for (var i = 0; i < samples.Length; i++)
            {
                var sample = samples[i];
                var key = new PointKey(sample.ConnectionId, sample.DeviceId, sample.PointId);
                if (!_points.TryGetValue(key, out var state))
                {
                    continue;
                }

                var sampleTimestamp = ToUtcDateTimeOffset(sample.TimestampUtc);
                if (sampleTimestamp < state.LastSampleTimestamp ||
                    (sampleTimestamp == state.LastSampleTimestamp && sample.Sequence <= state.LastSampleSequence))
                {
                    continue;
                }

                if (!sample.Value.TryGetDouble(out var numericValue))
                {
                    continue;
                }

                state.LastSampleTimestamp = sampleTimestamp;
                state.LastSampleSequence = sample.Sequence;
                var now = _timeProvider.GetUtcNow();

                for (var c = 0; c < state.Conditions.Length; c++)
                {
                    var condition = state.Conditions[c];
                    var violated = IsViolated(condition.Rule, numericValue, condition.Active, state.Rule.Deadband);
                    if (condition.Active)
                    {
                        if (!violated)
                        {
                            condition.Active = false;
                            condition.PendingDeadline = null;
                        }
                    }
                    else if (violated)
                    {
                        if (state.Rule.DelayMs <= 0)
                        {
                            condition.Active = true;
                            condition.PendingDeadline = null;
                        }
                        else if (!condition.PendingDeadline.HasValue)
                        {
                            condition.PendingDeadline = now + TimeSpan.FromMilliseconds(state.Rule.DelayMs);
                        }
                    }
                    else if (condition.PendingDeadline.HasValue)
                    {
                        condition.PendingDeadline = null;
                    }
                }

                state.CurrentValue = numericValue;
                RecomputeState(state, now);
                ScheduleNextTimer(state);
            }
        }

        private void ProcessTimer(PointKey key, long generation)
        {
            if (!_points.TryGetValue(key, out var state) || state.TimerGeneration != generation)
            {
                return;
            }

            state.Timer?.Dispose();
            state.Timer = null;
            var now = _timeProvider.GetUtcNow();
            var activated = false;

            for (var i = 0; i < state.Conditions.Length; i++)
            {
                var condition = state.Conditions[i];
                if (!condition.Active && condition.PendingDeadline.HasValue && now >= condition.PendingDeadline.Value)
                {
                    condition.Active = true;
                    condition.PendingDeadline = null;
                    activated = true;
                }
            }

            if (activated)
            {
                RecomputeState(state, now);
            }

            ScheduleNextTimer(state);
        }

        private bool ProcessAcknowledge(PointKey key, TaskCompletionSource<bool>? completion)
        {
            if (!_points.TryGetValue(key, out var state))
            {
                return false;
            }

            var now = _timeProvider.GetUtcNow();
            if (state.Status == PointAlarmStatus.ActiveUnacknowledged)
            {
                state.Acknowledged = true;
                state.AcknowledgedAtUtc = now;
                state.Status = PointAlarmStatus.ActiveAcknowledged;
                EmitEvent(AlarmEventType.Acknowledged, BuildSnapshot(state), now);
                return true;
            }

            if (state.Status == PointAlarmStatus.ActiveAcknowledged)
            {
                return true;
            }

            if (state.Status == PointAlarmStatus.ReturnedUnacknowledged)
            {
                state.Acknowledged = true;
                state.AcknowledgedAtUtc = now;
                var returnedSnapshot = BuildSnapshot(state);
                EmitEvent(AlarmEventType.Acknowledged, returnedSnapshot, now);
                state.Status = null;
                state.ReturnedAtUtc = null;
                state.ActivatedAtUtc = default;
                state.Acknowledged = false;
                state.AcknowledgedAtUtc = null;
                state.CurrentHighest = null;
                EmitEvent(AlarmEventType.Cleared, BuildNormalSnapshot(state), now);
                return true;
            }

            return false;
        }

        private void RecomputeState(PointState state, DateTimeOffset now)
        {
            var highest = FindHighestActive(state);
            var previousHadActive = state.Status.HasValue &&
                                    (state.Status == PointAlarmStatus.ActiveUnacknowledged ||
                                     state.Status == PointAlarmStatus.ActiveAcknowledged);

            if (highest != null)
            {
                if (!previousHadActive)
                {
                    state.Acknowledged = false;
                    state.AcknowledgedAtUtc = null;
                    state.ReturnedAtUtc = null;
                    state.ActivatedAtUtc = now;
                    state.CurrentHighest = highest;
                    state.Status = PointAlarmStatus.ActiveUnacknowledged;
                    state.LastRule = highest;
                    state.LastLevel = highest.Level;
                    state.LastValue = state.CurrentValue;
                    state.LastThreshold = highest.Value;
                    EmitEvent(AlarmEventType.Raised, BuildSnapshot(state), now);
                    return;
                }

                var previous = state.CurrentHighest;
                var escalated = previous == null || CompareRule(highest, previous) > 0;
                state.CurrentHighest = highest;
                state.LastRule = highest;
                state.LastLevel = highest.Level;
                state.LastValue = state.CurrentValue;
                state.LastThreshold = highest.Value;

                if (escalated)
                {
                    state.Acknowledged = false;
                    state.AcknowledgedAtUtc = null;
                    state.ActivatedAtUtc = now;
                    state.Status = PointAlarmStatus.ActiveUnacknowledged;
                    EmitEvent(AlarmEventType.Escalated, BuildSnapshot(state), now);
                }
                else
                {
                    state.Status = state.Acknowledged
                        ? PointAlarmStatus.ActiveAcknowledged
                        : PointAlarmStatus.ActiveUnacknowledged;
                }

                return;
            }

            if (previousHadActive)
            {
                if (state.CurrentHighest != null)
                {
                    state.LastRule = state.CurrentHighest;
                    state.LastLevel = state.CurrentHighest.Level;
                    state.LastThreshold = state.CurrentHighest.Value;
                }

                state.LastValue = state.CurrentValue;
                state.CurrentHighest = null;

                if (state.Rule.LatchUntilAcknowledged && !state.Acknowledged)
                {
                    state.Status = PointAlarmStatus.ReturnedUnacknowledged;
                    state.ReturnedAtUtc = now;
                    EmitEvent(AlarmEventType.Returned, BuildSnapshot(state), now);
                }
                else
                {
                    var clearedSnapshot = BuildNormalSnapshot(state);
                    state.Status = null;
                    state.ReturnedAtUtc = null;
                    state.ActivatedAtUtc = default;
                    state.Acknowledged = false;
                    state.AcknowledgedAtUtc = null;
                    EmitEvent(AlarmEventType.Cleared, clearedSnapshot, now);
                }
            }
            else if (state.Status == PointAlarmStatus.ReturnedUnacknowledged)
            {
                // 保持等待确认的返回状态。
            }
        }

        private PointAlarmSnapshot BuildSnapshot(PointState state)
        {
            if (state.CurrentHighest != null &&
                (state.Status == PointAlarmStatus.ActiveUnacknowledged ||
                 state.Status == PointAlarmStatus.ActiveAcknowledged))
            {
                return new PointAlarmSnapshot(
                    state.Rule.PointKey,
                    state.Status.Value,
                    state.CurrentHighest.Level,
                    state.CurrentHighest.Kind,
                    state.CurrentValue,
                    state.CurrentHighest.Value,
                    state.ActivatedAtUtc,
                    state.AcknowledgedAtUtc,
                    state.ReturnedAtUtc,
                    state.Rule.LatchUntilAcknowledged);
            }

            return new PointAlarmSnapshot(
                state.Rule.PointKey,
                state.Status ?? PointAlarmStatus.Normal,
                state.LastRule?.Level ?? AlarmLevel.Low,
                state.LastRule?.Kind ?? AlarmThresholdKind.High,
                state.LastValue,
                state.LastThreshold,
                state.ActivatedAtUtc,
                state.AcknowledgedAtUtc,
                state.ReturnedAtUtc,
                state.Rule.LatchUntilAcknowledged);
        }

        private PointAlarmSnapshot BuildNormalSnapshot(PointState state)
        {
            return new PointAlarmSnapshot(
                state.Rule.PointKey,
                PointAlarmStatus.Normal,
                state.LastRule?.Level ?? AlarmLevel.Low,
                state.LastRule?.Kind ?? AlarmThresholdKind.High,
                state.LastValue,
                state.LastThreshold,
                state.ActivatedAtUtc,
                state.AcknowledgedAtUtc,
                state.ReturnedAtUtc,
                state.Rule.LatchUntilAcknowledged);
        }

        private void PublishSnapshot()
        {
            var snapshot = new Dictionary<PointKey, PointAlarmSnapshot>();
            foreach (var pair in _points)
            {
                var state = pair.Value;
                if (state.Status.HasValue && state.Status.Value != PointAlarmStatus.Normal)
                {
                    snapshot[pair.Key] = BuildSnapshot(state);
                }
            }

            Volatile.Write(ref _snapshot, snapshot);
        }

        private void EmitEvent(AlarmEventType eventType, PointAlarmSnapshot snapshot, DateTimeOffset now)
        {
            var handler = AlarmEvent;
            if (handler == null)
            {
                return;
            }

            var evt = new AlarmEvent(eventType, snapshot, now);
            foreach (var callback in handler.GetInvocationList())
            {
                try
                {
                    ((Action<AlarmEvent>)callback)(evt);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "报警事件订阅者处理异常。");
                }
            }
        }

        private void ScheduleNextTimer(PointState state)
        {
            CancelTimer(state);
            DateTimeOffset? earliest = null;
            foreach (var condition in state.Conditions)
            {
                if (!condition.Active && condition.PendingDeadline.HasValue)
                {
                    if (!earliest.HasValue || condition.PendingDeadline.Value < earliest.Value)
                    {
                        earliest = condition.PendingDeadline.Value;
                    }
                }
            }

            if (!earliest.HasValue)
            {
                return;
            }

            var now = _timeProvider.GetUtcNow();
            var due = earliest.Value - now;
            if (due < TimeSpan.Zero)
            {
                due = TimeSpan.Zero;
            }

            var generation = state.TimerGeneration;
            var key = state.Rule.PointKey;
            state.Timer = _timeProvider.CreateTimer(
                _ => _inbox.Writer.TryWrite(AlarmMessage.TimerMessage(key, generation)),
                null,
                due,
                Timeout.InfiniteTimeSpan);
        }

        private void CancelTimer(PointState state)
        {
            state.TimerGeneration++;
            state.Timer?.Dispose();
            state.Timer = null;
        }

        private static AlarmThresholdRule? FindHighestActive(PointState state)
        {
            AlarmThresholdRule? best = null;
            for (var i = 0; i < state.Conditions.Length; i++)
            {
                var condition = state.Conditions[i];
                if (!condition.Active)
                {
                    continue;
                }

                if (best == null || CompareRule(condition.Rule, best) > 0)
                {
                    best = condition.Rule;
                }
            }

            return best;
        }

        private static int CompareRule(AlarmThresholdRule left, AlarmThresholdRule right)
        {
            var levelCompare = ((int)left.Level).CompareTo((int)right.Level);
            if (levelCompare != 0)
            {
                return levelCompare;
            }

            return GetKindRank(left.Kind).CompareTo(GetKindRank(right.Kind));
        }

        private static int GetKindRank(AlarmThresholdKind kind)
        {
            switch (kind)
            {
                case AlarmThresholdKind.HighHigh:
                    return 4;
                case AlarmThresholdKind.LowLow:
                    return 3;
                case AlarmThresholdKind.High:
                    return 2;
                case AlarmThresholdKind.Low:
                    return 1;
                default:
                    return 0;
            }
        }

        private static bool IsViolated(
            AlarmThresholdRule rule,
            double value,
            bool currentlyActive,
            double deadband)
        {
            if (rule.Kind == AlarmThresholdKind.High || rule.Kind == AlarmThresholdKind.HighHigh)
            {
                return currentlyActive
                    ? value >= rule.Value - deadband
                    : value >= rule.Value;
            }

            return currentlyActive
                ? value <= rule.Value + deadband
                : value <= rule.Value;
        }

        private static DateTimeOffset ToUtcDateTimeOffset(DateTime timestamp)
        {
            if (timestamp.Kind == DateTimeKind.Utc)
            {
                return new DateTimeOffset(timestamp);
            }

            if (timestamp.Kind == DateTimeKind.Local)
            {
                return new DateTimeOffset(timestamp.ToUniversalTime());
            }

            return new DateTimeOffset(DateTime.SpecifyKind(timestamp, DateTimeKind.Utc));
        }

        private sealed class PointState
        {
            public PointState(PointAlarmRule rule, ConditionState[] conditions)
            {
                Rule = rule;
                Conditions = conditions;
                LastSampleTimestamp = DateTimeOffset.MinValue;
                LastSampleSequence = long.MinValue;
            }

            public PointAlarmRule Rule { get; }

            public ConditionState[] Conditions { get; }

            public bool Acknowledged { get; set; }

            public PointAlarmStatus? Status { get; set; }

            public AlarmThresholdRule? CurrentHighest { get; set; }

            public AlarmThresholdRule? LastRule { get; set; }

            public AlarmLevel LastLevel { get; set; }

            public double CurrentValue { get; set; }

            public double LastValue { get; set; }

            public double LastThreshold { get; set; }

            public DateTimeOffset ActivatedAtUtc { get; set; }

            public DateTimeOffset? AcknowledgedAtUtc { get; set; }

            public DateTimeOffset? ReturnedAtUtc { get; set; }

            public DateTimeOffset LastSampleTimestamp { get; set; }

            public long LastSampleSequence { get; set; }

            public ITimer? Timer { get; set; }

            public long TimerGeneration { get; set; }
        }

        private sealed class ConditionState
        {
            public ConditionState(AlarmThresholdRule rule)
            {
                Rule = rule;
            }

            public AlarmThresholdRule Rule { get; }

            public bool Active { get; set; }

            public DateTimeOffset? PendingDeadline { get; set; }
        }

        private enum AlarmMessageKind : byte
        {
            Samples = 0,
            Timer = 1,
            Acknowledge = 2,
            Flush = 3
        }

        private sealed class AlarmMessage
        {
            private AlarmMessage(
                AlarmMessageKind kind,
                PointSample[]? samples,
                PointKey pointKey,
                long timerGeneration,
                TaskCompletionSource<bool>? completion)
            {
                Kind = kind;
                Samples = samples;
                PointKey = pointKey;
                TimerGeneration = timerGeneration;
                Completion = completion;
            }

            public AlarmMessageKind Kind { get; }

            public PointSample[]? Samples { get; }

            public PointKey PointKey { get; }

            public long TimerGeneration { get; }

            public TaskCompletionSource<bool>? Completion { get; }

            public static AlarmMessage SamplesMessage(PointSample[] samples)
            {
                return new AlarmMessage(AlarmMessageKind.Samples, samples, default, 0, null);
            }

            public static AlarmMessage TimerMessage(PointKey key, long generation)
            {
                return new AlarmMessage(AlarmMessageKind.Timer, null, key, generation, null);
            }

            public static AlarmMessage Acknowledge(PointKey key, TaskCompletionSource<bool> completion)
            {
                return new AlarmMessage(AlarmMessageKind.Acknowledge, null, key, 0, completion);
            }

            public static AlarmMessage Flush(TaskCompletionSource<bool> completion)
            {
                return new AlarmMessage(AlarmMessageKind.Flush, null, default, 0, completion);
            }
        }
    }
}
