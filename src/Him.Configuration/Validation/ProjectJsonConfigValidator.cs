using System;
using System.Collections.Generic;

namespace Him.Configuration.Validation
{
    public static class ProjectJsonConfigValidator
    {
        public static IReadOnlyList<ConfigValidationError> Validate(ProjectJsonConfig? config)
        {
            var errors = new List<ConfigValidationError>();
            if (config == null)
            {
                errors.Add(new ConfigValidationError("$", "项目配置不能为空。"));
                return errors;
            }

            if (config.SchemaVersion != 1)
            {
                errors.Add(new ConfigValidationError("$.schemaVersion", $"不支持的 SchemaVersion={config.SchemaVersion}。"));
            }

            if (config.Connections == null)
            {
                errors.Add(new ConfigValidationError("$.connections", "connections 不能为空。"));
                return errors;
            }

            var connectionIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < config.Connections.Count; i++)
            {
                ValidateConnection(config.Connections[i], $"$.connections[{i}]", connectionIds, errors);
            }

            return errors;
        }

        private static void ValidateConnection(
            ConnectionJsonConfig? connection,
            string path,
            HashSet<string> connectionIds,
            List<ConfigValidationError> errors)
        {
            if (connection == null)
            {
                errors.Add(new ConfigValidationError(path, "连接配置不能为空。"));
                return;
            }

            ValidateConnectionBase(connection, path, connectionIds, errors);

            var devices = connection.GetDevices();
            if (devices == null)
            {
                errors.Add(new ConfigValidationError(path + ".devices", "devices 不能为空。"));
                return;
            }

            if (connection is ModbusTcpConnectionJsonConfig tcp)
            {
                if (string.IsNullOrWhiteSpace(tcp.Host))
                {
                    errors.Add(new ConfigValidationError(path + ".host", "Host 不能为空。"));
                }

                if (tcp.Port < 1 || tcp.Port > 65535)
                {
                    errors.Add(new ConfigValidationError(path + ".port", $"Port={tcp.Port} 超出范围 1-65535。"));
                }

                ValidateDevices(devices, path, ConnectionKind.Modbus, errors);
                return;
            }

            if (connection is ModbusSerialConnectionJsonConfig serial)
            {
                ValidateSerialConnection(serial, path, errors);
                ValidateDevices(devices, path, ConnectionKind.Modbus, errors);
                return;
            }

            if (connection is S7ConnectionJsonConfig s7)
            {
                ValidateS7Connection(s7, path, errors);
                ValidateDevices(devices, path, ConnectionKind.S7, errors);
                if (devices.Count != 1)
                {
                    errors.Add(new ConfigValidationError(path + ".devices", "当前版本 S7 连接必须且只能配置 1 个设备。"));
                }

                return;
            }

            errors.Add(new ConfigValidationError(path, $"不支持的连接配置类型 {connection.GetType().Name}。"));
        }

        private static void ValidateConnectionBase(
            ConnectionJsonConfig connection,
            string path,
            HashSet<string> connectionIds,
            List<ConfigValidationError> errors)
        {
            if (string.IsNullOrWhiteSpace(connection.ConnectionId))
            {
                errors.Add(new ConfigValidationError(path + ".connectionId", "ConnectionId 不能为空。"));
            }
            else if (!connectionIds.Add(connection.ConnectionId))
            {
                errors.Add(new ConfigValidationError(path + ".connectionId", $"ConnectionId={connection.ConnectionId} 重复。"));
            }

            if (connection.ConnectTimeoutMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".connectTimeoutMs", "ConnectTimeoutMs 必须大于 0。"));
            }

            if (connection.RequestTimeoutMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".requestTimeoutMs", "RequestTimeoutMs 必须大于 0。"));
            }

            if (connection.HighPriorityQueueCapacity <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".highPriorityQueueCapacity", "HighPriorityQueueCapacity 必须大于 0。"));
            }

            if (connection.NormalPriorityQueueCapacity <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".normalPriorityQueueCapacity", "NormalPriorityQueueCapacity 必须大于 0。"));
            }

            if (connection.AutoReconnect == null)
            {
                errors.Add(new ConfigValidationError(path + ".autoReconnect", "AutoReconnect 不能为空。"));
                return;
            }

            var auto = connection.AutoReconnect;
            if (auto.InitialDelayMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".autoReconnect.initialDelayMs", "InitialDelayMs 必须大于 0。"));
            }

            if (auto.MaxDelayMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".autoReconnect.maxDelayMs", "MaxDelayMs 必须大于 0。"));
            }

            if (auto.MaxDelayMs < auto.InitialDelayMs)
            {
                errors.Add(new ConfigValidationError(path + ".autoReconnect.maxDelayMs", "MaxDelayMs 不能小于 InitialDelayMs。"));
            }

            if (auto.MaxAttempts < 1)
            {
                errors.Add(new ConfigValidationError(path + ".autoReconnect.maxAttempts", "MaxAttempts 必须大于 0。"));
            }
        }

        private static void ValidateSerialConnection(
            ModbusSerialConnectionJsonConfig serial,
            string path,
            List<ConfigValidationError> errors)
        {
            if (string.IsNullOrWhiteSpace(serial.PortName))
            {
                errors.Add(new ConfigValidationError(path + ".portName", "PortName 不能为空。"));
            }

            if (serial.BaudRate <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".baudRate", "BaudRate 必须大于 0。"));
            }

            if (serial.DataBits < 5 || serial.DataBits > 8)
            {
                errors.Add(new ConfigValidationError(path + ".dataBits", $"DataBits={serial.DataBits} 超出范围 5-8。"));
            }

            ValidateEnum(serial.Parity, path + ".parity", "Parity", errors);
            ValidateEnum(serial.StopBits, path + ".stopBits", "StopBits", errors);
            ValidateEnum(serial.Handshake, path + ".handshake", "Handshake", errors);

            if (serial.RtsEnable &&
                (serial.Handshake == SerialHandshakeJsonConfig.RequestToSend ||
                 serial.Handshake == SerialHandshakeJsonConfig.RequestToSendXOnXOff))
            {
                errors.Add(new ConfigValidationError(path + ".rtsEnable", "使用 RTS 硬件流控时不能同时设置 RtsEnable=true。"));
            }

            if (serial.ReadSliceTimeoutMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".readSliceTimeoutMs", "ReadSliceTimeoutMs 必须大于 0。"));
            }

            if (serial.InterFrameSilenceTimeoutMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".interFrameSilenceTimeoutMs", "InterFrameSilenceTimeoutMs 必须大于 0。"));
            }

            if (serial.ResidualFrameTimeoutMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".residualFrameTimeoutMs", "ResidualFrameTimeoutMs 必须大于 0。"));
            }

            if (serial.ResidualFrameTimeoutMs < serial.InterFrameSilenceTimeoutMs)
            {
                errors.Add(new ConfigValidationError(path + ".residualFrameTimeoutMs", "ResidualFrameTimeoutMs 不能小于 InterFrameSilenceTimeoutMs。"));
            }
        }

        private static void ValidateS7Connection(
            S7ConnectionJsonConfig s7,
            string path,
            List<ConfigValidationError> errors)
        {
            if (string.IsNullOrWhiteSpace(s7.Host))
            {
                errors.Add(new ConfigValidationError(path + ".host", "Host 不能为空。"));
            }

            if (s7.Port < 1 || s7.Port > 65535)
            {
                errors.Add(new ConfigValidationError(path + ".port", $"Port={s7.Port} 超出范围 1-65535。"));
            }

            if (s7.Rack < 0 || s7.Rack > 7)
            {
                errors.Add(new ConfigValidationError(path + ".rack", $"Rack={s7.Rack} 超出范围 0-7。"));
            }

            if (s7.Slot < 0 || s7.Slot > 31)
            {
                errors.Add(new ConfigValidationError(path + ".slot", $"Slot={s7.Slot} 超出范围 0-31。"));
            }

            ValidateEnum(s7.ConnectionType, path + ".connectionType", "ConnectionType", errors);

            if (s7.LocalTsap < 0 || s7.LocalTsap > 65535)
            {
                errors.Add(new ConfigValidationError(path + ".localTsap", $"LocalTsap={s7.LocalTsap} 超出范围 0-65535。"));
            }

            if (s7.HandshakeTimeoutMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".handshakeTimeoutMs", "HandshakeTimeoutMs 必须大于 0。"));
            }

            if (s7.RequestedPduSize < 240 || s7.RequestedPduSize > 960)
            {
                errors.Add(new ConfigValidationError(path + ".requestedPduSize", $"RequestedPduSize={s7.RequestedPduSize} 超出范围 240-960。"));
            }
        }

        private static void ValidateDevices(
            IReadOnlyList<DeviceJsonConfig> devices,
            string connectionPath,
            ConnectionKind kind,
            List<ConfigValidationError> errors)
        {
            var deviceIds = new HashSet<string>(StringComparer.Ordinal);
            var unitIds = new HashSet<int>();

            for (var i = 0; i < devices.Count; i++)
            {
                var devicePath = $"{connectionPath}.devices[{i}]";
                var device = devices[i];
                if (device == null)
                {
                    errors.Add(new ConfigValidationError(devicePath, "设备配置不能为空。"));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(device.DeviceId))
                {
                    errors.Add(new ConfigValidationError(devicePath + ".deviceId", "DeviceId 不能为空。"));
                }
                else if (!deviceIds.Add(device.DeviceId))
                {
                    errors.Add(new ConfigValidationError(devicePath + ".deviceId", $"DeviceId={device.DeviceId} 重复。"));
                }

                if (kind == ConnectionKind.Modbus)
                {
                    if (device is not ModbusDeviceJsonConfig modbusDevice)
                    {
                        errors.Add(new ConfigValidationError(devicePath, "Modbus 连接下只能使用 Modbus 设备配置。"));
                    }
                    else
                    {
                        if (modbusDevice.UnitId < 1 || modbusDevice.UnitId > 247)
                        {
                            errors.Add(new ConfigValidationError(devicePath + ".unitId", $"UnitId={modbusDevice.UnitId} 超出范围 1-247。"));
                        }
                        else if (!unitIds.Add(modbusDevice.UnitId))
                        {
                            errors.Add(new ConfigValidationError(devicePath + ".unitId", $"UnitId={modbusDevice.UnitId} 在连接内重复。"));
                        }
                    }
                }
                else if (device is not S7DeviceJsonConfig)
                {
                    errors.Add(new ConfigValidationError(devicePath, "S7 连接下只能使用 S7 设备配置。"));
                }

                ValidateDeviceHealth(device.Health, devicePath + ".health", errors);
                ValidatePoints(device, devicePath, kind, errors);
            }
        }

        private static void ValidateDeviceHealth(
            DeviceHealthJsonConfig? health,
            string path,
            List<ConfigValidationError> errors)
        {
            if (health == null)
            {
                errors.Add(new ConfigValidationError(path, "Health 不能为空。"));
                return;
            }

            if (health.RetryCount < 0)
            {
                errors.Add(new ConfigValidationError(path + ".retryCount", "RetryCount 不能小于 0。"));
            }

            if (health.OfflineThreshold < 1)
            {
                errors.Add(new ConfigValidationError(path + ".offlineThreshold", "OfflineThreshold 必须大于 0。"));
            }

            if (health.OfflineProbeIntervalMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".offlineProbeIntervalMs", "OfflineProbeIntervalMs 必须大于 0。"));
            }
        }

        private static void ValidatePoints(
            DeviceJsonConfig device,
            string devicePath,
            ConnectionKind kind,
            List<ConfigValidationError> errors)
        {
            if (device.Points == null)
            {
                errors.Add(new ConfigValidationError(devicePath + ".points", "points 不能为空。"));
                return;
            }

            var pointIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < device.Points.Count; i++)
            {
                var pointPath = $"{devicePath}.points[{i}]";
                var point = device.Points[i];
                if (point == null)
                {
                    errors.Add(new ConfigValidationError(pointPath, "点位配置不能为空。"));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(point.PointId))
                {
                    errors.Add(new ConfigValidationError(pointPath + ".pointId", "PointId 不能为空。"));
                }
                else if (!pointIds.Add(point.PointId))
                {
                    errors.Add(new ConfigValidationError(pointPath + ".pointId", $"PointId={point.PointId} 在设备内重复。"));
                }

                if (kind == ConnectionKind.Modbus)
                {
                    if (point is not ModbusPointJsonConfig modbusPoint)
                    {
                        errors.Add(new ConfigValidationError(pointPath, "Modbus 设备下只能使用 Modbus 点位配置。"));
                    }
                    else
                    {
                        ValidateModbusPoint(modbusPoint, pointPath, errors);
                    }
                }
                else
                {
                    if (point is not S7PointJsonConfig s7Point)
                    {
                        errors.Add(new ConfigValidationError(pointPath, "S7 设备下只能使用 S7 点位配置。"));
                    }
                    else
                    {
                        ValidateS7Point(s7Point, pointPath, errors);
                    }
                }

                ValidatePointBase(point, pointPath, errors);
            }
        }

        private static void ValidatePointBase(
            PointJsonConfig point,
            string path,
            List<ConfigValidationError> errors)
        {
            if (string.IsNullOrWhiteSpace(point.Name))
            {
                errors.Add(new ConfigValidationError(path + ".name", "Name 不能为空。"));
            }

            if (point.Unit == null)
            {
                errors.Add(new ConfigValidationError(path + ".unit", "Unit 不能为 null。"));
            }

            ValidateEnum(point.Access, path + ".access", "Access", errors);
            ValidateEnum(point.DataType, path + ".dataType", "DataType", errors);
            ValidateEnum(point.ByteOrder, path + ".byteOrder", "ByteOrder", errors);
            ValidatePointLength(point, path, errors);
            ValidateByteOrder(point, path, errors);

            if (point.Acquisition == null)
            {
                errors.Add(new ConfigValidationError(path + ".acquisition", "Acquisition 不能为空。"));
            }
            else if (point.Acquisition.IntervalMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".acquisition.intervalMs", "IntervalMs 必须大于 0。"));
            }

            if (point.History != null && point.History.IntervalMs <= 0)
            {
                errors.Add(new ConfigValidationError(path + ".history.intervalMs", "History.IntervalMs 必须大于 0。"));
            }

            ValidateAlarm(point, path, errors);
        }

        private static void ValidatePointLength(PointJsonConfig point, string path, List<ConfigValidationError> errors)
        {
            if (point.DataType == PointDataTypeJsonConfig.String)
            {
                if (point.Length < 1 || point.Length > 254)
                {
                    errors.Add(new ConfigValidationError(path + ".length", $"String 类型 Length={point.Length} 超出范围 1-254。"));
                }
            }
            else if (point.DataType == PointDataTypeJsonConfig.Bytes)
            {
                if (point.Length < 1 || point.Length > 65535)
                {
                    errors.Add(new ConfigValidationError(path + ".length", $"Bytes 类型 Length={point.Length} 超出范围 1-65535。"));
                }
            }
            else if (point.Length != 0)
            {
                errors.Add(new ConfigValidationError(path + ".length", "Length 只能用于 String/Bytes 类型点位。"));
            }
        }

        private static void ValidateByteOrder(PointJsonConfig point, string path, List<ConfigValidationError> errors)
        {
            if (!Enum.IsDefined(typeof(PointByteOrderJsonConfig), point.ByteOrder))
            {
                return;
            }

            if (point.DataType == PointDataTypeJsonConfig.Int16 || point.DataType == PointDataTypeJsonConfig.UInt16)
            {
                if (point.ByteOrder != PointByteOrderJsonConfig.BigEndian &&
                    point.ByteOrder != PointByteOrderJsonConfig.LittleEndian)
                {
                    errors.Add(new ConfigValidationError(path + ".byteOrder", "16 位数值类型只支持 BigEndian / LittleEndian。"));
                }
            }
            else if (!IsMultiByteNumeric(point.DataType) && point.ByteOrder != PointByteOrderJsonConfig.BigEndian)
            {
                errors.Add(new ConfigValidationError(path + ".byteOrder", $"{point.DataType} 类型只支持 BigEndian。"));
            }
        }

        private static void ValidateAlarm(PointJsonConfig point, string path, List<ConfigValidationError> errors)
        {
            if (point.Alarm == null)
            {
                errors.Add(new ConfigValidationError(path + ".alarm", "Alarm 不能为空。"));
                return;
            }

            var alarm = point.Alarm;
            if (alarm.Deadband < 0)
            {
                errors.Add(new ConfigValidationError(path + ".alarm.deadband", "Deadband 不能小于 0。"));
            }

            if (alarm.DelayMs < 0)
            {
                errors.Add(new ConfigValidationError(path + ".alarm.delayMs", "DelayMs 不能小于 0。"));
            }

            if (alarm.Thresholds == null)
            {
                errors.Add(new ConfigValidationError(path + ".alarm.thresholds", "Thresholds 不能为空。"));
                return;
            }

            var thresholds = alarm.Thresholds;
            ValidateThreshold(thresholds.LowLow, path + ".alarm.thresholds.lowLow", errors);
            ValidateThreshold(thresholds.Low, path + ".alarm.thresholds.low", errors);
            ValidateThreshold(thresholds.High, path + ".alarm.thresholds.high", errors);
            ValidateThreshold(thresholds.HighHigh, path + ".alarm.thresholds.highHigh", errors);

            var hasThreshold = thresholds.LowLow != null || thresholds.Low != null ||
                               thresholds.High != null || thresholds.HighHigh != null;
            if (alarm.Enabled && !hasThreshold)
            {
                errors.Add(new ConfigValidationError(path + ".alarm", "启用报警时至少配置一个阈值。"));
            }

            if ((alarm.Enabled || hasThreshold) && !IsNumeric(point.DataType))
            {
                errors.Add(new ConfigValidationError(path + ".alarm", $"点位数据类型 {point.DataType} 不支持数值报警阈值。"));
            }

            var values = new List<(string Name, double Value)>();
            AddOrderedThreshold(values, "LowLow", thresholds.LowLow);
            AddOrderedThreshold(values, "Low", thresholds.Low);
            AddOrderedThreshold(values, "High", thresholds.High);
            AddOrderedThreshold(values, "HighHigh", thresholds.HighHigh);
            for (var i = 1; i < values.Count; i++)
            {
                if (values[i - 1].Value > values[i].Value)
                {
                    errors.Add(new ConfigValidationError(
                        path + ".alarm.thresholds",
                        $"阈值顺序无效：{values[i - 1].Name}={values[i - 1].Value} 大于 {values[i].Name}={values[i].Value}。"));
                }
            }
        }

        private static void ValidateThreshold(
            AlarmThresholdJsonConfig? threshold,
            string path,
            List<ConfigValidationError> errors)
        {
            if (threshold == null)
            {
                return;
            }

            if (!threshold.Value.HasValue)
            {
                errors.Add(new ConfigValidationError(path + ".value", "阈值 Value 不能为空。"));
            }

            ValidateEnum(threshold.Level, path + ".level", "Level", errors);
        }

        private static void ValidateModbusPoint(
            ModbusPointJsonConfig point,
            string path,
            List<ConfigValidationError> errors)
        {
            ValidateEnum(point.RegisterType, path + ".registerType", "RegisterType", errors);

            if (point.Address < 0 || point.Address > 65535)
            {
                errors.Add(new ConfigValidationError(path + ".address", $"Address={point.Address} 超出范围 0-65535。"));
            }

            if (point.RegisterType == ModbusRegisterTypeJsonConfig.Coil ||
                point.RegisterType == ModbusRegisterTypeJsonConfig.DiscreteInput)
            {
                if (point.DataType != PointDataTypeJsonConfig.Bool)
                {
                    errors.Add(new ConfigValidationError(path + ".dataType", "Coil/DiscreteInput 点位只支持 Bool 类型。"));
                }
            }
            else if (point.DataType == PointDataTypeJsonConfig.Bool)
            {
                errors.Add(new ConfigValidationError(path + ".dataType", "保持/输入寄存器点位不支持 Bool 类型。"));
            }

            if (point.Address >= 0 && point.Address <= 65535)
            {
                var registerCount = GetModbusRegisterCount(point);
                if (registerCount > 0 && point.Address + registerCount > 65536)
                {
                    errors.Add(new ConfigValidationError(path + ".address", "Address 与寄存器数量超出 Modbus 地址范围 0-65535。"));
                }
            }
        }

        private static int GetModbusRegisterCount(PointJsonConfig point)
        {
            switch (point.DataType)
            {
                case PointDataTypeJsonConfig.Bool:
                case PointDataTypeJsonConfig.Int16:
                case PointDataTypeJsonConfig.UInt16:
                    return 1;
                case PointDataTypeJsonConfig.Int32:
                case PointDataTypeJsonConfig.UInt32:
                case PointDataTypeJsonConfig.Float32:
                    return 2;
                case PointDataTypeJsonConfig.Int64:
                case PointDataTypeJsonConfig.UInt64:
                case PointDataTypeJsonConfig.Float64:
                    return 4;
                case PointDataTypeJsonConfig.String:
                case PointDataTypeJsonConfig.Bytes:
                    return (point.Length + 1) / 2;
                default:
                    return 0;
            }
        }

        private static void ValidateS7Point(
            S7PointJsonConfig point,
            string path,
            List<ConfigValidationError> errors)
        {
            ValidateEnum(point.Area, path + ".area", "Area", errors);

            if (point.DbNumber < 0 || point.DbNumber > 65535)
            {
                errors.Add(new ConfigValidationError(path + ".dbNumber", $"DbNumber={point.DbNumber} 超出范围 0-65535。"));
            }
            else if (point.Area == S7AreaJsonConfig.DataBlock && point.DbNumber == 0)
            {
                errors.Add(new ConfigValidationError(path + ".dbNumber", "DataBlock 区域 DbNumber 不能为 0。"));
            }
            else if (point.Area != S7AreaJsonConfig.DataBlock && point.DbNumber != 0)
            {
                errors.Add(new ConfigValidationError(path + ".dbNumber", "非 DataBlock 区域 DbNumber 必须为 0。"));
            }

            if (point.ByteOffset < 0)
            {
                errors.Add(new ConfigValidationError(path + ".byteOffset", "ByteOffset 不能小于 0。"));
            }

            if (point.BitOffset < 0 || point.BitOffset > 7)
            {
                errors.Add(new ConfigValidationError(path + ".bitOffset", $"BitOffset={point.BitOffset} 超出范围 0-7。"));
            }

            if (point.DataType != PointDataTypeJsonConfig.Bool && point.BitOffset != 0)
            {
                errors.Add(new ConfigValidationError(path + ".bitOffset", "非 Bool 类型点位 BitOffset 必须为 0。"));
            }

            if (point.ByteOffset >= 0 && point.BitOffset >= 0 && point.BitOffset <= 7)
            {
                var addressBits = ((long)point.ByteOffset << 3) + point.BitOffset;
                if (addressBits > 0xFFFFFF)
                {
                    errors.Add(new ConfigValidationError(path + ".byteOffset", "点位地址超出 S7 24 位地址范围。"));
                }
            }

            if (point.ByteOffset >= 0)
            {
                var byteLength = GetS7DataByteLength(point);
                if (byteLength > 0 && ((long)point.ByteOffset + byteLength) * 8 > 0x1000000)
                {
                    errors.Add(new ConfigValidationError(path + ".byteOffset", "点位数据长度超出 S7 地址范围。"));
                }
            }
        }

        private static int GetS7DataByteLength(PointJsonConfig point)
        {
            switch (point.DataType)
            {
                case PointDataTypeJsonConfig.Bool:
                    return 0;
                case PointDataTypeJsonConfig.Int16:
                case PointDataTypeJsonConfig.UInt16:
                    return 2;
                case PointDataTypeJsonConfig.Int32:
                case PointDataTypeJsonConfig.UInt32:
                case PointDataTypeJsonConfig.Float32:
                    return 4;
                case PointDataTypeJsonConfig.Int64:
                case PointDataTypeJsonConfig.UInt64:
                case PointDataTypeJsonConfig.Float64:
                    return 8;
                case PointDataTypeJsonConfig.String:
                    return point.Length + 2;
                case PointDataTypeJsonConfig.Bytes:
                    return point.Length;
                default:
                    return 0;
            }
        }

        private static void AddOrderedThreshold(
            List<(string Name, double Value)> values,
            string name,
            AlarmThresholdJsonConfig? threshold)
        {
            if (threshold != null && threshold.Value.HasValue)
            {
                values.Add((name, threshold.Value.Value));
            }
        }

        private static bool IsNumeric(PointDataTypeJsonConfig dataType)
        {
            return dataType == PointDataTypeJsonConfig.Int16 ||
                   dataType == PointDataTypeJsonConfig.UInt16 ||
                   dataType == PointDataTypeJsonConfig.Int32 ||
                   dataType == PointDataTypeJsonConfig.UInt32 ||
                   dataType == PointDataTypeJsonConfig.Int64 ||
                   dataType == PointDataTypeJsonConfig.UInt64 ||
                   dataType == PointDataTypeJsonConfig.Float32 ||
                   dataType == PointDataTypeJsonConfig.Float64;
        }

        private static bool IsMultiByteNumeric(PointDataTypeJsonConfig dataType)
        {
            return IsNumeric(dataType);
        }

        private static void ValidateEnum<TEnum>(TEnum value, string path, string name, List<ConfigValidationError> errors)
            where TEnum : struct
        {
            if (!Enum.IsDefined(typeof(TEnum), value))
            {
                errors.Add(new ConfigValidationError(path, $"{name}={value} 无效。"));
            }
        }

        private enum ConnectionKind : byte
        {
            Modbus = 0,
            S7 = 1
        }
    }
}
