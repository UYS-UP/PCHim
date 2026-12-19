using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Core.Points;
using Him.S7;

namespace Him.Acquisition
{
    public sealed class S7AcquisitionSource : IAcquisitionSource
    {
        private readonly S7ConnectionRuntime _runtime;
        private readonly IReadOnlyList<S7AcquisitionPoint> _points;
        private readonly TimeProvider _timeProvider;
        private long _sequence;

        public S7AcquisitionSource(
            S7ConnectionRuntime runtime,
            IEnumerable<S7AcquisitionPoint> points,
            TimeProvider? timeProvider = null)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            if (points == null)
            {
                throw new ArgumentNullException(nameof(points));
            }

            var copy = new List<S7AcquisitionPoint>(points);
            _points = copy.AsReadOnly();
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public string ConnectionId => _runtime.ConnectionId;

        public IReadOnlyList<AcquisitionPlanGroup> BuildGroups()
        {
            var groups = S7AcquisitionPlanner.Build(_points);
            var result = new AcquisitionPlanGroup[groups.Count];
            for (var i = 0; i < groups.Count; i++)
            {
                result[i] = groups[i];
            }

            return result;
        }

        public async Task<AcquisitionGroupResult> ExecuteAsync(
            AcquisitionPlanGroup group,
            CancellationToken cancellationToken)
        {
            if (group is not S7AcquisitionGroup s7Group)
            {
                throw new ArgumentException("采集分组类型不是 S7AcquisitionGroup。", nameof(group));
            }

            var started = _timeProvider.GetTimestamp();
            var timestamp = _timeProvider.GetUtcNow().UtcDateTime;
            var readItems = new S7ReadItem[s7Group.S7Points.Count];
            for (var i = 0; i < readItems.Length; i++)
            {
                var point = s7Group.S7Points[i];
                var address = new S7Address(MapArea(point.Area), point.ByteOffset, (ushort)point.DbNumber, 0);
                readItems[i] = new S7ReadItem(address, point.ByteLength);
            }

            S7Result<IReadOnlyList<S7ItemResult>> result;
            try
            {
                result = await _runtime.ReadAsync(s7Group.DeviceId, readItems, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var durationOnError = _timeProvider.GetElapsedTime(started);
                return new AcquisitionGroupResult(BuildBadSamples(s7Group, ex.Message, timestamp, durationOnError));
            }

            var duration = _timeProvider.GetElapsedTime(started);
            if (!result.IsSuccess)
            {
                return new AcquisitionGroupResult(BuildBadSamples(s7Group, result.Error.ToString(), timestamp, duration));
            }

            var samples = new List<PointSample>(s7Group.S7Points.Count);
            for (var i = 0; i < s7Group.S7Points.Count; i++)
            {
                var point = s7Group.S7Points[i];
                var itemResult = i < result.Value.Count ? result.Value[i] : null;
                if (itemResult == null || !itemResult.IsSuccess)
                {
                    var error = itemResult == null ? "S7 响应缺少对应数据项。" : itemResult.Error.ToString();
                    samples.Add(CreateSample(point, PointValue.Empty, PointQuality.Bad, timestamp, duration, error));
                    continue;
                }

                try
                {
                    var value = PointValueCodec.DecodeS7(point, itemResult.Data);
                    samples.Add(CreateSample(point, value, PointQuality.Good, timestamp, duration, null));
                }
                catch (Exception ex)
                {
                    samples.Add(CreateSample(point, PointValue.Empty, PointQuality.Bad, timestamp, duration, ex.Message));
                }
            }

            return new AcquisitionGroupResult(samples);
        }

        private List<PointSample> BuildBadSamples(
            S7AcquisitionGroup group,
            string? errorMessage,
            DateTime timestampUtc,
            TimeSpan duration)
        {
            var samples = new List<PointSample>(group.S7Points.Count);
            foreach (var point in group.S7Points)
            {
                samples.Add(CreateSample(point, PointValue.Empty, PointQuality.Bad, timestampUtc, duration, errorMessage));
            }

            return samples;
        }

        private PointSample CreateSample(
            S7AcquisitionPoint point,
            PointValue value,
            PointQuality quality,
            DateTime timestampUtc,
            TimeSpan duration,
            string? errorMessage)
        {
            return new PointSample(
                point.Key.ConnectionId,
                point.Key.DeviceId,
                point.Key.PointId,
                point.Name,
                point.Unit,
                point.DataType,
                value,
                quality,
                timestampUtc,
                Interlocked.Increment(ref _sequence),
                duration,
                errorMessage);
        }

        private static S7Area MapArea(S7AcquisitionArea area)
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
    }
}
