using System;
using Him.Acquisition;
using Him.Alarms;
using Him.Core.Points;

namespace Him.Application.Monitoring
{
    public sealed class MonitoringPointDefinition
    {
        public MonitoringPointDefinition(
            PointKey key,
            string name,
            string unit,
            string description,
            PointValueKind dataType,
            PointAccess access,
            PointByteOrder byteOrder,
            int length,
            int intervalMs,
            ModbusAcquisitionPoint? modbusPoint,
            S7AcquisitionPoint? s7Point,
            PointAlarmRule? alarmRule,
            bool historyEnabled = true,
            int historyIntervalMs = 1000)
        {
            Key = key;
            Name = name ?? string.Empty;
            Unit = unit ?? string.Empty;
            Description = description ?? string.Empty;
            DataType = dataType;
            Access = access;
            ByteOrder = byteOrder;
            Length = length;
            IntervalMs = intervalMs;
            ModbusPoint = modbusPoint;
            S7Point = s7Point;
            AlarmRule = alarmRule;
            HistoryEnabled = historyEnabled;
            HistoryIntervalMs = historyIntervalMs > 0 ? historyIntervalMs : 1000;
        }

        public PointKey Key { get; }

        public string PointId => Key.PointId;

        public string DeviceId => Key.DeviceId;

        public string Name { get; }

        public string Unit { get; }

        public string Description { get; }

        public PointValueKind DataType { get; }

        public string DataTypeText => DataType.ToString();

        public PointAccess Access { get; }

        public PointByteOrder ByteOrder { get; }

        public int Length { get; }

        public int IntervalMs { get; }

        public ModbusAcquisitionPoint? ModbusPoint { get; }

        public S7AcquisitionPoint? S7Point { get; }

        public PointAlarmRule? AlarmRule { get; }

        public bool HistoryEnabled { get; }

        public int HistoryIntervalMs { get; }

        public bool CanWrite
        {
            get
            {
                if (Access != PointAccess.ReadWrite)
                {
                    return false;
                }

                if (ModbusPoint != null)
                {
                    return ModbusPoint.RegisterType == ModbusAcquisitionRegisterType.Coil ||
                           ModbusPoint.RegisterType == ModbusAcquisitionRegisterType.HoldingRegister;
                }

                return S7Point != null && S7Point.Area != S7AcquisitionArea.Inputs;
            }
        }
    }
}
