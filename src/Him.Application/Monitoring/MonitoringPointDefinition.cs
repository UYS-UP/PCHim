using System;
using System.Collections.Generic;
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
            int intervalMs,
            ModbusAcquisitionPoint? modbusPoint,
            S7AcquisitionPoint? s7Point,
            PointAlarmRule? alarmRule)
        {
            Key = key;
            Name = name ?? string.Empty;
            Unit = unit ?? string.Empty;
            Description = description ?? string.Empty;
            DataType = dataType;
            IntervalMs = intervalMs;
            ModbusPoint = modbusPoint;
            S7Point = s7Point;
            AlarmRule = alarmRule;
        }

        public PointKey Key { get; }

        public string PointId => Key.PointId;

        public string DeviceId => Key.DeviceId;

        public string Name { get; }

        public string Unit { get; }

        public string Description { get; }

        public PointValueKind DataType { get; }

        public string DataTypeText => DataType.ToString();

        public int IntervalMs { get; }

        public ModbusAcquisitionPoint? ModbusPoint { get; }

        public S7AcquisitionPoint? S7Point { get; }

        public PointAlarmRule? AlarmRule { get; }
    }
}
