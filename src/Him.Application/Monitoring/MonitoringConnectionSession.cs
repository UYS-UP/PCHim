using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Acquisition;
using Him.Alarms;
using Him.Connections;
using Him.Connections.Traffic;
using Him.Core.Points;
using Him.S7;
using Him.Storage;
using Microsoft.Extensions.Logging;

namespace Him.Application.Monitoring
{
    public sealed class MonitoringConnectionSession : IAsyncDisposable
    {
        private static readonly IReadOnlyDictionary<PointKey, PointAlarmSnapshot> EmptyAlarms =
            new Dictionary<PointKey, PointAlarmSnapshot>();

        private readonly MonitoringConnectionDefinition _definition;
        private readonly TimeProvider _timeProvider;
        private readonly IPointHistoryPersistenceService? _pointHistoryPersistence;
        private readonly Dictionary<PointKey, MonitoringPointDefinition> _pointDefinitions =
            new Dictionary<PointKey, MonitoringPointDefinition>();
        private readonly MonitoringLogSink _logSink;
        private readonly TrafficLogHub _trafficHub;
        private MonitoringRuntime? _runtime;
        private PointStorage? _storage;
        private AlarmEngine? _alarm;
        private AcquisitionService? _acquisition;
        private ModbusAcquisitionSource? _modbusSource;
        private S7AcquisitionSource? _s7Source;
        private CancellationTokenSource? _trafficCts;
        private Task? _trafficTask;
        private long _singleReadSequence;
        private bool _disposed;

        public MonitoringConnectionSession(
            MonitoringConnectionDefinition definition,
            TimeProvider? timeProvider = null,
            IPointHistoryPersistenceService? pointHistoryPersistence = null)
        {
            _definition = definition ?? throw new ArgumentNullException(nameof(definition));
            _timeProvider = timeProvider ?? TimeProvider.System;
            _pointHistoryPersistence = pointHistoryPersistence;
            foreach (var point in definition.Points)
            {
                _pointDefinitions[point.Key] = point;
            }

            _logSink = new MonitoringLogSink(_timeProvider);
            _trafficHub = new TrafficLogHub(_timeProvider, 256);
            _logSink.EntryAdded += OnLogEntryAdded;
        }

        public event Action<MonitoringLogEntry>? RuntimeLogAdded;

        public event Action<TrafficLogEntry>? TrafficFrameAdded;

        public event Action<PointUpdateBatch>? SamplesCommitted;

        public event Action<AlarmEvent>? AlarmChanged;

        public MonitoringConnectionDefinition Definition => _definition;

        public ConnectionState State => _runtime?.State ?? ConnectionState.Disconnected;

        public bool IsConnected => State == ConnectionState.Connected;

        public async Task<MonitoringOperationResult> ConnectAsync(CancellationToken cancellationToken = default)
        {
            if (_disposed || _runtime != null)
            {
                return MonitoringOperationResult.Fail("监控会话已释放或已经存在连接运行时。");
            }

            _logSink.Write(LogLevel.Information, "监控", $"开始连接 {_definition.ConnectionId}（{_definition.ProtocolLabel}）...");
            StartTrafficReader();
            try
            {
                _runtime = MonitoringRuntime.Create(_definition.Config, _logSink, _trafficHub);
                var result = await _runtime.ConnectAsync(cancellationToken).ConfigureAwait(false);
                if (!result.IsSuccess)
                {
                    _logSink.Write(LogLevel.Error, "监控", $"连接失败：{result.ErrorMessage}");
                    await CleanupAsync().ConfigureAwait(false);
                    return result;
                }

                CreatePipeline();
                _acquisition!.Start();
                _logSink.Write(LogLevel.Information, "监控", $"连接成功，采集已启动（点位 {_definition.Points.Count} 个）。");
                return MonitoringOperationResult.Ok();
            }
            catch (Exception ex)
            {
                _logSink.Write(LogLevel.Error, "监控", "连接过程异常", ex);
                await CleanupAsync().ConfigureAwait(false);
                return MonitoringOperationResult.Fail($"连接失败：{ex.Message}");
            }
        }

        public async Task<PointSample> ReadSinglePointAsync(
            MonitoringPointDefinition point,
            CancellationToken cancellationToken = default)
        {
            if (point == null)
            {
                throw new ArgumentNullException(nameof(point));
            }

            if (_runtime == null || _runtime.State != ConnectionState.Connected || _storage == null)
            {
                var unavailable = CreateBadSample(point, "连接未建立，无法单读。");
                _logSink.Write(LogLevel.Warning, "监控", $"单读 {point.DeviceId}/{point.PointId} 失败：连接未建立。");
                return unavailable;
            }

            try
            {
                PointSample sample;
                if (point.ModbusPoint != null && _modbusSource != null)
                {
                    var group = new ModbusAcquisitionGroup(
                        $"single|{point.Key}",
                        point.IntervalMs,
                        new[] { point.ModbusPoint },
                        point.ModbusPoint.DeviceId,
                        point.ModbusPoint.UnitId,
                        point.ModbusPoint.RegisterType,
                        point.ModbusPoint.Address,
                        point.ModbusPoint.Quantity);
                    var result = await _modbusSource.ExecuteAsync(group, cancellationToken).ConfigureAwait(false);
                    sample = result.Samples.Count > 0
                        ? result.Samples[0]
                        : CreateBadSample(point, "单读未返回样本。");
                }
                else if (point.S7Point != null && _s7Source != null)
                {
                    var group = new S7AcquisitionGroup(
                        $"single|{point.Key}",
                        point.IntervalMs,
                        new[] { point.S7Point },
                        point.S7Point.DeviceId);
                    var result = await _s7Source.ExecuteAsync(group, cancellationToken).ConfigureAwait(false);
                    sample = result.Samples.Count > 0
                        ? result.Samples[0]
                        : CreateBadSample(point, "单读未返回样本。");
                }
                else
                {
                    sample = CreateBadSample(point, "点位协议类型与连接不匹配。");
                }

                var storage = _storage;
                if (storage != null)
                {
                    await storage.EnqueueAsync(new PointUpdateBatch(new[] { sample }), cancellationToken).ConfigureAwait(false);
                    await storage.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                if (sample.Quality == PointQuality.Good)
                {
                    _logSink.Write(LogLevel.Information, "监控", $"单读 {point.DeviceId}/{point.PointId} 成功。");
                }
                else
                {
                    _logSink.Write(LogLevel.Warning, "监控", $"单读 {point.DeviceId}/{point.PointId} 失败：{sample.ErrorMessage}");
                }

                return sample;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logSink.Write(LogLevel.Error, "监控", $"单读 {point.DeviceId}/{point.PointId} 异常", ex);
                return CreateBadSample(point, ex.Message);
            }
        }

        public async Task<MonitoringOperationResult> WritePointAsync(
            MonitoringPointDefinition point,
            string? valueText,
            CancellationToken cancellationToken = default)
        {
            if (point == null)
            {
                throw new ArgumentNullException(nameof(point));
            }

            if (!point.CanWrite)
            {
                return MonitoringOperationResult.Fail("该点位为只读或不支持写入。");
            }

            if (_runtime == null || _runtime.State != ConnectionState.Connected)
            {
                _logSink.Write(LogLevel.Warning, "监控", $"写入 {point.DeviceId}/{point.PointId} 失败：连接未建立。");
                return MonitoringOperationResult.Fail("连接未建立，无法写入。");
            }

            if (!PointWriteCodec.TryParse(point, valueText, out var value, out var parseError))
            {
                _logSink.Write(LogLevel.Warning, "监控", $"写入 {point.DeviceId}/{point.PointId} 输入无效：{parseError}");
                return MonitoringOperationResult.Fail(parseError);
            }

            try
            {
                MonitoringOperationResult result;
                if (point.ModbusPoint != null && _runtime.IsModbus)
                {
                    result = await WriteModbusPointAsync(point, value, cancellationToken).ConfigureAwait(false);
                }
                else if (point.S7Point != null && _runtime.S7Runtime != null)
                {
                    result = await WriteS7PointAsync(point, value, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    result = MonitoringOperationResult.Fail("点位协议类型与连接不匹配。");
                }

                if (result.IsSuccess)
                {
                    _logSink.Write(LogLevel.Information, "监控", $"写入 {point.DeviceId}/{point.PointId} 成功：{PointValueFormatter.FormatValue(value)}");
                }
                else
                {
                    _logSink.Write(LogLevel.Warning, "监控", $"写入 {point.DeviceId}/{point.PointId} 失败：{result.ErrorMessage}");
                }

                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logSink.Write(LogLevel.Error, "监控", $"写入 {point.DeviceId}/{point.PointId} 异常", ex);
                return MonitoringOperationResult.Fail(ex.Message);
            }
        }

        public async Task<bool> AcknowledgeAlarmAsync(PointKey pointKey, CancellationToken cancellationToken = default)
        {
            var alarm = _alarm;
            if (alarm == null || _runtime == null || _runtime.State != ConnectionState.Connected)
            {
                _logSink.Write(LogLevel.Warning, "监控", $"确认报警 {pointKey} 失败：连接未建立。");
                return false;
            }

            try
            {
                var result = await alarm.AcknowledgeAsync(pointKey, cancellationToken).ConfigureAwait(false);
                if (result)
                {
                    _logSink.Write(LogLevel.Information, "监控", $"已确认报警：{pointKey}");
                }
                else
                {
                    _logSink.Write(LogLevel.Warning, "监控", $"确认报警 {pointKey} 未成功（可能已清除或无需确认）。");
                }

                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logSink.Write(LogLevel.Error, "监控", $"确认报警 {pointKey} 异常", ex);
                return false;
            }
        }

        public IReadOnlyDictionary<PointKey, PointAlarmSnapshot> GetAlarmSnapshot()
        {
            return _alarm?.GetSnapshot() ?? EmptyAlarms;
        }

        public async ValueTask DisposeAsync()
        {
            await CleanupAsync().ConfigureAwait(false);
        }

        private void CreatePipeline()
        {
            if (_runtime == null)
            {
                throw new InvalidOperationException("连接运行时尚未创建。");
            }

            var storage = new PointStorage(_timeProvider, _logSink.For<PointStorage>());
            storage.BatchCommitted += OnStorageBatchCommitted;
            _storage = storage;

            var rules = new List<PointAlarmRule>();
            foreach (var point in _definition.Points)
            {
                if (point.AlarmRule != null)
                {
                    rules.Add(point.AlarmRule);
                }
            }

            _alarm = new AlarmEngine(rules, _timeProvider, _logSink.For<AlarmEngine>());
            _alarm.AlarmEvent += OnAlarmEvent;
            IAcquisitionSource source;
            if (_runtime.IsModbus)
            {
                var points = new List<ModbusAcquisitionPoint>();
                foreach (var point in _definition.Points)
                {
                    if (point.ModbusPoint != null)
                    {
                        points.Add(point.ModbusPoint);
                    }
                }

                _modbusSource = new ModbusAcquisitionSource(
                    _runtime.ModbusRuntime!,
                    points,
                    _timeProvider,
                    _logSink.For<ModbusAcquisitionSource>());
                source = _modbusSource;
            }
            else
            {
                var points = new List<S7AcquisitionPoint>();
                foreach (var point in _definition.Points)
                {
                    if (point.S7Point != null)
                    {
                        points.Add(point.S7Point);
                    }
                }

                _s7Source = new S7AcquisitionSource(
                    _runtime.S7Runtime!,
                    points,
                    _timeProvider);
                source = _s7Source;
            }

            _acquisition = new AcquisitionService(storage, new[] { source }, _timeProvider, _logSink.For<AcquisitionService>());
        }

        private void OnStorageBatchCommitted(PointUpdateBatch batch)
        {
            try
            {
                SamplesCommitted?.Invoke(batch);
            }
            catch (Exception ex)
            {
                _logSink.Write(LogLevel.Error, "监控", "样本提交事件处理异常", ex);
            }

            var pointHistory = _pointHistoryPersistence;
            if (pointHistory != null)
            {
                foreach (var sample in batch.Samples)
                {
                    var key = new PointKey(sample.ConnectionId, sample.DeviceId, sample.PointId);
                    if (_pointDefinitions.TryGetValue(key, out var definition))
                    {
                        pointHistory.Enqueue(sample, definition);
                    }
                }
            }

            var alarm = _alarm;
            if (alarm != null)
            {
                _ = ForwardToAlarmAsync(alarm, batch);
            }
        }

        private async Task ForwardToAlarmAsync(AlarmEngine alarm, PointUpdateBatch batch)
        {
            try
            {
                await alarm.PostSamplesAsync(batch.Samples).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!_disposed)
                {
                    _logSink.Write(LogLevel.Error, "监控", "转发报警样本异常", ex);
                }
            }
        }

        private void StartTrafficReader()
        {
            _trafficCts = new CancellationTokenSource();
            var token = _trafficCts.Token;
            _trafficTask = Task.Run(async () =>
            {
                try
                {
                    while (await _trafficHub.Reader.WaitToReadAsync(token).ConfigureAwait(false))
                    {
                        while (_trafficHub.Reader.TryRead(out var frame))
                        {
                            if (frame == null)
                            {
                                continue;
                            }

                            try
                            {
                                TrafficFrameAdded?.Invoke(new TrafficLogEntry(frame));
                            }
                            catch (Exception ex)
                            {
                                _logSink.Write(LogLevel.Error, "监控", "报文日志订阅处理异常", ex);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    _logSink.Write(LogLevel.Error, "监控", "报文日志读取异常", ex);
                }
            }, token);
        }

        private async Task StopTrafficReaderAsync()
        {
            var cts = _trafficCts;
            var task = _trafficTask;
            _trafficCts = null;
            _trafficTask = null;
            if (cts == null)
            {
                return;
            }

            cts.Cancel();
            if (task != null)
            {
                try
                {
                    await task.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            cts.Dispose();
        }

        private async Task CleanupAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _logSink.Write(LogLevel.Information, "监控", "正在停止采集并断开连接...");

            var acquisition = _acquisition;
            _acquisition = null;
            if (acquisition != null)
            {
                try
                {
                    await acquisition.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logSink.Write(LogLevel.Error, "监控", "停止采集异常", ex);
                }
            }

            var storage = _storage;
            _storage = null;
            if (storage != null)
            {
                storage.BatchCommitted -= OnStorageBatchCommitted;
            }

            var runtime = _runtime;
            _runtime = null;
            if (runtime != null)
            {
                try
                {
                    await runtime.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logSink.Write(LogLevel.Error, "监控", "断开连接异常", ex);
                }
            }

            var alarm = _alarm;
            _alarm = null;
            if (alarm != null)
            {
                alarm.AlarmEvent -= OnAlarmEvent;
                try
                {
                    await alarm.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logSink.Write(LogLevel.Error, "监控", "释放报警引擎异常", ex);
                }
            }

            if (storage != null)
            {
                try
                {
                    await storage.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logSink.Write(LogLevel.Error, "监控", "释放点位存储异常", ex);
                }
            }

            _modbusSource = null;
            _s7Source = null;
            await StopTrafficReaderAsync().ConfigureAwait(false);
            _logSink.Write(LogLevel.Information, "监控", "已断开连接。");
        }

        private async Task<MonitoringOperationResult> WriteModbusPointAsync(
            MonitoringPointDefinition point,
            PointValue value,
            CancellationToken cancellationToken)
        {
            var runtime = _runtime!.ModbusRuntime!;
            var modbusPoint = point.ModbusPoint!;
            if (modbusPoint.RegisterType == ModbusAcquisitionRegisterType.Coil)
            {
                if (value.Kind != PointValueKind.Bool)
                {
                    return MonitoringOperationResult.Fail("Coil 点位只支持 Bool 写入值。");
                }

                var coilResult = await runtime.WriteSingleCoilAsync(
                    modbusPoint.DeviceId,
                    (ushort)modbusPoint.Address,
                    value.GetBoolean(),
                    cancellationToken).ConfigureAwait(false);
                return coilResult.IsSuccess
                    ? MonitoringOperationResult.Ok()
                    : MonitoringOperationResult.Fail(FormatError(coilResult.Error.Message, coilResult.Error.ToString()));
            }

            if (modbusPoint.RegisterType != ModbusAcquisitionRegisterType.HoldingRegister)
            {
                return MonitoringOperationResult.Fail("DiscreteInput/InputRegister 不支持写入。");
            }

            var canonical = PointWriteCodec.EncodeCanonical(value, point.DataType, point.Length);
            if ((canonical.Length & 1) != 0)
            {
                Array.Resize(ref canonical, canonical.Length + 1);
            }

            var wire = PointWriteCodec.TransformByteOrder(canonical, point.ByteOrder);
            var registers = PointWriteCodec.ToRegisters(wire);
            if (registers.Length > 123)
            {
                return MonitoringOperationResult.Fail("写入长度超过 Modbus 单次写入上限 123 个寄存器。");
            }

            var registerResult = await runtime.WriteMultipleRegistersAsync(
                modbusPoint.DeviceId,
                (ushort)modbusPoint.Address,
                registers,
                cancellationToken).ConfigureAwait(false);
            return registerResult.IsSuccess
                ? MonitoringOperationResult.Ok()
                : MonitoringOperationResult.Fail(FormatError(registerResult.Error.Message, registerResult.Error.ToString()));
        }

        private async Task<MonitoringOperationResult> WriteS7PointAsync(
            MonitoringPointDefinition point,
            PointValue value,
            CancellationToken cancellationToken)
        {
            var runtime = _runtime!.S7Runtime!;
            var s7Point = point.S7Point!;
            var address = new S7Address(
                MapS7Area(s7Point.Area),
                s7Point.ByteOffset,
                (ushort)s7Point.DbNumber,
                (byte)s7Point.BitOffset);
            S7WriteItem item;
            if (point.DataType == PointValueKind.Bool)
            {
                if (value.Kind != PointValueKind.Bool)
                {
                    return MonitoringOperationResult.Fail("Bool 点位只支持 Bool 写入值。");
                }

                item = S7WriteItem.WriteBit(address, value.GetBoolean());
            }
            else if (point.DataType == PointValueKind.String)
            {
                item = new S7WriteItem(address, PointWriteCodec.EncodeS7String(value.GetString(), point.Length));
            }
            else
            {
                var canonical = PointWriteCodec.EncodeCanonical(value, point.DataType, point.Length);
                var wire = PointWriteCodec.TransformByteOrder(canonical, point.ByteOrder);
                item = new S7WriteItem(address, wire);
            }

            var result = await runtime.WriteAsync(s7Point.DeviceId, item, cancellationToken).ConfigureAwait(false);
            return result.IsSuccess
                ? MonitoringOperationResult.Ok()
                : MonitoringOperationResult.Fail(FormatError(result.Error.Message, result.Error.ToString()));
        }

        private static S7Area MapS7Area(S7AcquisitionArea area)
        {
            switch (area)
            {
                case S7AcquisitionArea.Inputs:
                    return S7Area.Inputs;
                case S7AcquisitionArea.Outputs:
                    return S7Area.Outputs;
                case S7AcquisitionArea.Merkers:
                    return S7Area.Merkers;
                default:
                    return S7Area.DataBlock;
            }
        }

        private static string FormatError(string message, string fallback)
        {
            return string.IsNullOrWhiteSpace(message) ? fallback : message;
        }

        private void OnAlarmEvent(AlarmEvent alarmEvent)
        {
            AlarmChanged?.Invoke(alarmEvent);
        }

        private PointSample CreateBadSample(MonitoringPointDefinition point, string errorMessage)
        {
            return new PointSample(
                point.Key.ConnectionId,
                point.DeviceId,
                point.PointId,
                point.Name,
                point.Unit,
                point.DataType,
                PointValue.Empty,
                PointQuality.Bad,
                _timeProvider.GetUtcNow().UtcDateTime,
                Interlocked.Increment(ref _singleReadSequence),
                TimeSpan.Zero,
                errorMessage);
        }

        private void OnLogEntryAdded(MonitoringLogEntry entry)
        {
            RuntimeLogAdded?.Invoke(entry);
        }
    }
}
