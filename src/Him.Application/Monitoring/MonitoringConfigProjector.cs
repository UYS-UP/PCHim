using System;
using System.Collections.Generic;
using Him.Acquisition;
using Him.Alarms;
using Him.Configuration;
using Him.Core.Points;

namespace Him.Application.Monitoring
{
    public static class MonitoringConfigProjector
    {
        public static IReadOnlyList<MonitoringConnectionDefinition> Project(ProjectJsonConfig project)
        {
            if (project == null)
            {
                throw new ArgumentNullException(nameof(project));
            }

            if (project.Connections == null)
            {
                throw new InvalidOperationException("项目配置的 connections 不能为空。");
            }

            var result = new List<MonitoringConnectionDefinition>(project.Connections.Count);
            foreach (var connection in project.Connections)
            {
                result.Add(ProjectConnection(connection));
            }

            return result;
        }

        private static MonitoringConnectionDefinition ProjectConnection(ConnectionJsonConfig config)
        {
            switch (config)
            {
                case ModbusTcpConnectionJsonConfig tcp:
                {
                    var devices = new List<MonitoringDeviceDefinition>();
                    foreach (var device in tcp.Devices)
                    {
                        devices.Add(ProjectModbusDevice(tcp.ConnectionId, device));
                    }

                    return new MonitoringConnectionDefinition(tcp, "Modbus TCP", devices);
                }
                case ModbusSerialConnectionJsonConfig serial:
                {
                    var devices = new List<MonitoringDeviceDefinition>();
                    foreach (var device in serial.Devices)
                    {
                        devices.Add(ProjectModbusDevice(serial.ConnectionId, device));
                    }

                    var label = serial is ModbusAsciiConnectionJsonConfig ? "Modbus ASCII" : "Modbus RTU";
                    return new MonitoringConnectionDefinition(serial, label, devices);
                }
                case S7ConnectionJsonConfig s7:
                {
                    var devices = new List<MonitoringDeviceDefinition>();
                    foreach (var device in s7.Devices)
                    {
                        devices.Add(ProjectS7Device(s7.ConnectionId, device));
                    }

                    return new MonitoringConnectionDefinition(s7, "S7-1500", devices);
                }
                default:
                    throw new InvalidOperationException($"不支持的连接配置类型 {config.GetType().Name}。");
            }
        }

        private static MonitoringDeviceDefinition ProjectModbusDevice(string connectionId, ModbusDeviceJsonConfig device)
        {
            var points = new List<MonitoringPointDefinition>(device.Points.Count);
            for (var i = 0; i < device.Points.Count; i++)
            {
                points.Add(ProjectPoint(connectionId, device.DeviceId, (byte)device.UnitId, device.Points[i], i, true));
            }

            return new MonitoringDeviceDefinition(device.DeviceId, device.Name, "Modbus 设备", points);
        }

        private static MonitoringDeviceDefinition ProjectS7Device(string connectionId, S7DeviceJsonConfig device)
        {
            var points = new List<MonitoringPointDefinition>(device.Points.Count);
            for (var i = 0; i < device.Points.Count; i++)
            {
                points.Add(ProjectPoint(connectionId, device.DeviceId, 0, device.Points[i], i, false));
            }

            return new MonitoringDeviceDefinition(device.DeviceId, device.Name, "S7 设备", points);
        }

        private static MonitoringPointDefinition ProjectPoint(
            string connectionId,
            string deviceId,
            byte unitId,
            PointJsonConfig point,
            int pointIndex,
            bool isModbus)
        {
            var key = new PointKey(connectionId, deviceId, point.PointId);
            var unit = point.Unit ?? string.Empty;
            var intervalMs = point.Acquisition?.IntervalMs ?? 1000;
            var dataType = MapDataType(point.DataType);
            var access = MapAccess(point.Access);
            var byteOrder = MapByteOrder(point.ByteOrder);
            ModbusAcquisitionPoint? modbusPoint = null;
            S7AcquisitionPoint? s7Point = null;
            if (isModbus)
            {
                if (point is not ModbusPointJsonConfig modbusConfig)
                {
                    throw new InvalidOperationException($"点位 {key} 不是 Modbus 点位配置。");
                }

                modbusPoint = new ModbusAcquisitionPoint(
                    key,
                    pointIndex,
                    point.Name,
                    unit,
                    access,
                    dataType,
                    point.Length,
                    byteOrder,
                    intervalMs,
                    deviceId,
                    unitId,
                    MapRegisterType(modbusConfig.RegisterType),
                    modbusConfig.Address);
            }
            else
            {
                if (point is not S7PointJsonConfig s7Config)
                {
                    throw new InvalidOperationException($"点位 {key} 不是 S7 点位配置。");
                }

                s7Point = new S7AcquisitionPoint(
                    key,
                    pointIndex,
                    point.Name,
                    unit,
                    access,
                    dataType,
                    point.Length,
                    byteOrder,
                    intervalMs,
                    deviceId,
                    MapS7Area(s7Config.Area),
                    s7Config.DbNumber,
                    s7Config.ByteOffset,
                    s7Config.BitOffset);
            }

            return new MonitoringPointDefinition(
                key,
                point.Name,
                unit,
                point.Description ?? string.Empty,
                dataType,
                access,
                byteOrder,
                point.Length,
                intervalMs,
                modbusPoint,
                s7Point,
                BuildAlarmRule(key, point.Alarm),
                point.History?.Enabled ?? true,
                point.History?.IntervalMs ?? 1000);
        }

        private static PointAlarmRule? BuildAlarmRule(PointKey key, AlarmJsonConfig? alarm)
        {
            if (alarm == null || !alarm.Enabled || alarm.Thresholds == null)
            {
                return null;
            }

            var thresholds = new List<AlarmThresholdRule>(4);
            AddThreshold(thresholds, AlarmThresholdKind.LowLow, alarm.Thresholds.LowLow);
            AddThreshold(thresholds, AlarmThresholdKind.Low, alarm.Thresholds.Low);
            AddThreshold(thresholds, AlarmThresholdKind.High, alarm.Thresholds.High);
            AddThreshold(thresholds, AlarmThresholdKind.HighHigh, alarm.Thresholds.HighHigh);
            if (thresholds.Count == 0)
            {
                return null;
            }

            return new PointAlarmRule(
                key,
                thresholds,
                alarm.Deadband,
                alarm.DelayMs,
                alarm.LatchUntilAcknowledged);
        }

        private static void AddThreshold(
            List<AlarmThresholdRule> thresholds,
            AlarmThresholdKind kind,
            AlarmThresholdJsonConfig? threshold)
        {
            if (threshold?.Value == null)
            {
                return;
            }

            thresholds.Add(new AlarmThresholdRule(kind, threshold.Value.Value, MapAlarmLevel(threshold.Level)));
        }

        private static PointValueKind MapDataType(PointDataTypeJsonConfig dataType)
        {
            switch (dataType)
            {
                case PointDataTypeJsonConfig.Bool:
                    return PointValueKind.Bool;
                case PointDataTypeJsonConfig.Int16:
                    return PointValueKind.Int16;
                case PointDataTypeJsonConfig.UInt16:
                    return PointValueKind.UInt16;
                case PointDataTypeJsonConfig.Int32:
                    return PointValueKind.Int32;
                case PointDataTypeJsonConfig.UInt32:
                    return PointValueKind.UInt32;
                case PointDataTypeJsonConfig.Int64:
                    return PointValueKind.Int64;
                case PointDataTypeJsonConfig.UInt64:
                    return PointValueKind.UInt64;
                case PointDataTypeJsonConfig.Float32:
                    return PointValueKind.Float32;
                case PointDataTypeJsonConfig.Float64:
                    return PointValueKind.Float64;
                case PointDataTypeJsonConfig.String:
                    return PointValueKind.String;
                case PointDataTypeJsonConfig.Bytes:
                    return PointValueKind.Bytes;
                default:
                    throw new InvalidOperationException($"不支持的数据类型 {dataType}。");
            }
        }

        private static PointAccess MapAccess(PointAccessJsonConfig access)
        {
            return access == PointAccessJsonConfig.ReadWrite ? PointAccess.ReadWrite : PointAccess.ReadOnly;
        }

        private static PointByteOrder MapByteOrder(PointByteOrderJsonConfig byteOrder)
        {
            switch (byteOrder)
            {
                case PointByteOrderJsonConfig.LittleEndian:
                    return PointByteOrder.LittleEndian;
                case PointByteOrderJsonConfig.BigEndianWordSwap:
                    return PointByteOrder.BigEndianWordSwap;
                case PointByteOrderJsonConfig.LittleEndianByteSwap:
                    return PointByteOrder.LittleEndianByteSwap;
                default:
                    return PointByteOrder.BigEndian;
            }
        }

        private static ModbusAcquisitionRegisterType MapRegisterType(ModbusRegisterTypeJsonConfig registerType)
        {
            switch (registerType)
            {
                case ModbusRegisterTypeJsonConfig.Coil:
                    return ModbusAcquisitionRegisterType.Coil;
                case ModbusRegisterTypeJsonConfig.DiscreteInput:
                    return ModbusAcquisitionRegisterType.DiscreteInput;
                case ModbusRegisterTypeJsonConfig.InputRegister:
                    return ModbusAcquisitionRegisterType.InputRegister;
                default:
                    return ModbusAcquisitionRegisterType.HoldingRegister;
            }
        }

        private static S7AcquisitionArea MapS7Area(S7AreaJsonConfig area)
        {
            switch (area)
            {
                case S7AreaJsonConfig.Inputs:
                    return S7AcquisitionArea.Inputs;
                case S7AreaJsonConfig.Outputs:
                    return S7AcquisitionArea.Outputs;
                case S7AreaJsonConfig.Merkers:
                    return S7AcquisitionArea.Merkers;
                default:
                    return S7AcquisitionArea.DataBlock;
            }
        }

        private static AlarmLevel MapAlarmLevel(AlarmLevelJsonConfig level)
        {
            switch (level)
            {
                case AlarmLevelJsonConfig.Critical:
                    return AlarmLevel.Critical;
                case AlarmLevelJsonConfig.High:
                    return AlarmLevel.High;
                case AlarmLevelJsonConfig.Medium:
                    return AlarmLevel.Medium;
                default:
                    return AlarmLevel.Low;
            }
        }
    }
}
