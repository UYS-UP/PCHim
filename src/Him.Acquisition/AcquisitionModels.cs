using System;
using System.Collections.Generic;
using Him.Core.Points;

namespace Him.Acquisition
{
    public enum ModbusAcquisitionRegisterType : byte
    {
        Coil = 0,
        DiscreteInput = 1,
        InputRegister = 2,
        HoldingRegister = 3
    }

    public enum S7AcquisitionArea : byte
    {
        Inputs = 0,
        Outputs = 1,
        Merkers = 2,
        DataBlock = 3
    }

    public abstract class AcquisitionPoint
    {
        protected AcquisitionPoint(
            PointKey key,
            int pointIndex,
            string name,
            string unit,
            PointAccess access,
            PointValueKind dataType,
            int length,
            PointByteOrder byteOrder,
            int intervalMs)
        {
            Key = key;
            PointIndex = pointIndex;
            Name = name;
            Unit = unit;
            Access = access;
            DataType = dataType;
            Length = length;
            ByteOrder = byteOrder;
            IntervalMs = intervalMs;
        }

        public PointKey Key { get; }

        public int PointIndex { get; }

        public string Name { get; }

        public string Unit { get; }

        public PointAccess Access { get; }

        public PointValueKind DataType { get; }

        public int Length { get; }

        public PointByteOrder ByteOrder { get; }

        public int IntervalMs { get; }
    }

    public sealed class ModbusAcquisitionPoint : AcquisitionPoint
    {
        public ModbusAcquisitionPoint(
            PointKey key,
            int pointIndex,
            string name,
            string unit,
            PointAccess access,
            PointValueKind dataType,
            int length,
            PointByteOrder byteOrder,
            int intervalMs,
            string deviceId,
            byte unitId,
            ModbusAcquisitionRegisterType registerType,
            int address)
            : base(key, pointIndex, name, unit, access, dataType, length, byteOrder, intervalMs)
        {
            DeviceId = deviceId;
            UnitId = unitId;
            RegisterType = registerType;
            Address = address;
        }

        public string DeviceId { get; }

        public byte UnitId { get; }

        public ModbusAcquisitionRegisterType RegisterType { get; }

        public int Address { get; }

        public int Quantity => GetQuantity(DataType, Length);

        internal static int GetQuantity(PointValueKind dataType, int length)
        {
            switch (dataType)
            {
                case PointValueKind.Bool:
                case PointValueKind.Int16:
                case PointValueKind.UInt16:
                    return 1;
                case PointValueKind.Int32:
                case PointValueKind.UInt32:
                case PointValueKind.Float32:
                    return 2;
                case PointValueKind.Int64:
                case PointValueKind.UInt64:
                case PointValueKind.Float64:
                    return 4;
                case PointValueKind.String:
                case PointValueKind.Bytes:
                    return (length + 1) / 2;
                default:
                    return 1;
            }
        }
    }

    public sealed class S7AcquisitionPoint : AcquisitionPoint
    {
        public S7AcquisitionPoint(
            PointKey key,
            int pointIndex,
            string name,
            string unit,
            PointAccess access,
            PointValueKind dataType,
            int length,
            PointByteOrder byteOrder,
            int intervalMs,
            string deviceId,
            S7AcquisitionArea area,
            int dbNumber,
            int byteOffset,
            int bitOffset)
            : base(key, pointIndex, name, unit, access, dataType, length, byteOrder, intervalMs)
        {
            DeviceId = deviceId;
            Area = area;
            DbNumber = dbNumber;
            ByteOffset = byteOffset;
            BitOffset = bitOffset;
        }

        public string DeviceId { get; }

        public S7AcquisitionArea Area { get; }

        public int DbNumber { get; }

        public int ByteOffset { get; }

        public int BitOffset { get; }

        public int ByteLength => GetByteLength(DataType, Length);

        internal static int GetByteLength(PointValueKind dataType, int length)
        {
            switch (dataType)
            {
                case PointValueKind.Bool:
                    return 1;
                case PointValueKind.Int16:
                case PointValueKind.UInt16:
                    return 2;
                case PointValueKind.Int32:
                case PointValueKind.UInt32:
                case PointValueKind.Float32:
                    return 4;
                case PointValueKind.Int64:
                case PointValueKind.UInt64:
                case PointValueKind.Float64:
                    return 8;
                case PointValueKind.String:
                    return length + 2;
                case PointValueKind.Bytes:
                    return length;
                default:
                    return 1;
            }
        }
    }

    public abstract class AcquisitionPlanGroup
    {
        protected AcquisitionPlanGroup(string key, int intervalMs, IReadOnlyList<AcquisitionPoint> points)
        {
            Key = key;
            IntervalMs = intervalMs;
            Points = points;
        }

        public string Key { get; }

        public int IntervalMs { get; }

        public IReadOnlyList<AcquisitionPoint> Points { get; }
    }

    public sealed class ModbusAcquisitionGroup : AcquisitionPlanGroup
    {
        public ModbusAcquisitionGroup(
            string key,
            int intervalMs,
            IReadOnlyList<ModbusAcquisitionPoint> points,
            string deviceId,
            byte unitId,
            ModbusAcquisitionRegisterType registerType,
            int startAddress,
            int quantity)
            : base(key, intervalMs, points)
        {
            DeviceId = deviceId;
            UnitId = unitId;
            RegisterType = registerType;
            StartAddress = startAddress;
            Quantity = quantity;
            ModbusPoints = points;
        }

        public string DeviceId { get; }

        public byte UnitId { get; }

        public ModbusAcquisitionRegisterType RegisterType { get; }

        public int StartAddress { get; }

        public int Quantity { get; }

        public IReadOnlyList<ModbusAcquisitionPoint> ModbusPoints { get; }
    }

    public sealed class S7AcquisitionGroup : AcquisitionPlanGroup
    {
        public S7AcquisitionGroup(
            string key,
            int intervalMs,
            IReadOnlyList<S7AcquisitionPoint> points,
            string deviceId)
            : base(key, intervalMs, points)
        {
            DeviceId = deviceId;
            S7Points = points;
        }

        public string DeviceId { get; }

        public IReadOnlyList<S7AcquisitionPoint> S7Points { get; }
    }

    public sealed class AcquisitionGroupResult
    {
        public AcquisitionGroupResult(IReadOnlyList<PointSample> samples)
        {
            Samples = samples;
        }

        public IReadOnlyList<PointSample> Samples { get; }
    }

    public interface IAcquisitionSource
    {
        string ConnectionId { get; }

        IReadOnlyList<AcquisitionPlanGroup> BuildGroups();

        System.Threading.Tasks.Task<AcquisitionGroupResult> ExecuteAsync(
            AcquisitionPlanGroup group,
            System.Threading.CancellationToken cancellationToken);
    }
}
