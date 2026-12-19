using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Him.Core.Points;
using Him.Modbus;

namespace Him.Acquisition
{
    public sealed class ModbusAcquisitionSource : IAcquisitionSource
    {
        private readonly ModbusConnectionRuntime _runtime;
        private readonly IReadOnlyList<ModbusAcquisitionPoint> _points;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<ModbusAcquisitionSource> _logger;
        private long _sequence;

        public ModbusAcquisitionSource(
            ModbusConnectionRuntime runtime,
            IEnumerable<ModbusAcquisitionPoint> points,
            TimeProvider? timeProvider = null,
            ILogger<ModbusAcquisitionSource>? logger = null)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            if (points == null)
            {
                throw new ArgumentNullException(nameof(points));
            }

            var copy = new List<ModbusAcquisitionPoint>(points);
            _points = copy.AsReadOnly();
            _timeProvider = timeProvider ?? TimeProvider.System;
            _logger = logger ?? NullLogger<ModbusAcquisitionSource>.Instance;
        }

        public string ConnectionId => _runtime.ConnectionId;

        public IReadOnlyList<AcquisitionPlanGroup> BuildGroups()
        {
            var groups = ModbusAcquisitionPlanner.Build(_points);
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
            if (group is not ModbusAcquisitionGroup modbusGroup)
            {
                throw new ArgumentException("采集分组类型不是 ModbusAcquisitionGroup。", nameof(group));
            }

            var started = _timeProvider.GetTimestamp();
            var timestamp = _timeProvider.GetUtcNow().UtcDateTime;
            var samples = new List<PointSample>(modbusGroup.ModbusPoints.Count);

            try
            {
                if (modbusGroup.RegisterType == ModbusAcquisitionRegisterType.Coil ||
                    modbusGroup.RegisterType == ModbusAcquisitionRegisterType.DiscreteInput)
                {
                    var bitsResult = modbusGroup.RegisterType == ModbusAcquisitionRegisterType.Coil
                        ? await _runtime.ReadCoilsAsync(
                            modbusGroup.DeviceId,
                            (ushort)modbusGroup.StartAddress,
                            (ushort)modbusGroup.Quantity,
                            cancellationToken).ConfigureAwait(false)
                        : await _runtime.ReadDiscreteInputsAsync(
                            modbusGroup.DeviceId,
                            (ushort)modbusGroup.StartAddress,
                            (ushort)modbusGroup.Quantity,
                            cancellationToken).ConfigureAwait(false);

                    var duration = _timeProvider.GetElapsedTime(started);
                    if (!bitsResult.IsSuccess)
                    {
                        return new AcquisitionGroupResult(BuildBadSamples(modbusGroup, bitsResult.Error.ToString(), timestamp, duration));
                    }

                    foreach (var point in modbusGroup.ModbusPoints)
                    {
                        try
                        {
                            var value = PointValueCodec.DecodeModbusBits(point, bitsResult.Value, modbusGroup.StartAddress);
                            samples.Add(CreateSample(point, value, PointQuality.Good, timestamp, duration, null));
                        }
                        catch (Exception ex)
                        {
                            samples.Add(CreateSample(point, PointValue.Empty, PointQuality.Bad, timestamp, duration, ex.Message));
                        }
                    }

                    return new AcquisitionGroupResult(samples);
                }

                var registersResult = modbusGroup.RegisterType == ModbusAcquisitionRegisterType.HoldingRegister
                    ? await _runtime.ReadHoldingRegistersAsync(
                        modbusGroup.DeviceId,
                        (ushort)modbusGroup.StartAddress,
                        (ushort)modbusGroup.Quantity,
                        cancellationToken).ConfigureAwait(false)
                    : await _runtime.ReadInputRegistersAsync(
                        modbusGroup.DeviceId,
                        (ushort)modbusGroup.StartAddress,
                        (ushort)modbusGroup.Quantity,
                        cancellationToken).ConfigureAwait(false);

                var registerDuration = _timeProvider.GetElapsedTime(started);
                if (!registersResult.IsSuccess)
                {
                    return new AcquisitionGroupResult(BuildBadSamples(modbusGroup, registersResult.Error.ToString(), timestamp, registerDuration));
                }

                foreach (var point in modbusGroup.ModbusPoints)
                {
                    try
                    {
                        var value = PointValueCodec.DecodeModbusRegisters(point, registersResult.Value, modbusGroup.StartAddress);
                        samples.Add(CreateSample(point, value, PointQuality.Good, timestamp, registerDuration, null));
                    }
                    catch (Exception ex)
                    {
                        samples.Add(CreateSample(point, PointValue.Empty, PointQuality.Bad, timestamp, registerDuration, ex.Message));
                    }
                }

                return new AcquisitionGroupResult(samples);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Modbus 采集分组 {GroupKey} 执行异常。", modbusGroup.Key);
                var duration = _timeProvider.GetElapsedTime(started);
                return new AcquisitionGroupResult(BuildBadSamples(modbusGroup, ex.Message, timestamp, duration));
            }
        }

        private List<PointSample> BuildBadSamples(
            ModbusAcquisitionGroup group,
            string? errorMessage,
            DateTime timestampUtc,
            TimeSpan duration)
        {
            var samples = new List<PointSample>(group.ModbusPoints.Count);
            foreach (var point in group.ModbusPoints)
            {
                samples.Add(CreateSample(point, PointValue.Empty, PointQuality.Bad, timestampUtc, duration, errorMessage));
            }

            return samples;
        }

        private PointSample CreateSample(
            ModbusAcquisitionPoint point,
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
    }
}
