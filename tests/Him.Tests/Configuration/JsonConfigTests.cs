using Him.Configuration;
using Him.Configuration.Validation;
using NUnit.Framework;

namespace Him.Tests.Configuration;

[TestFixture]
public class JsonConfigTests
{
    private const string VALID_JSON = """
    {
      "schemaVersion": 1,
      "connections": [
        {
          "type": "modbusTcp",
          "connectionId": "conn-1",
          "name": "1#产线",
          "host": "127.0.0.1",
          "port": 8686,
          "connectTimeoutMs": 5000,
          "requestTimeoutMs": 3000,
          "enableWriteReadBack": true,
          "autoReconnect": { "enabled": true, "initialDelayMs": 1000, "maxDelayMs": 30000, "maxAttempts": 10 },
          "devices": [
            {
              "deviceId": "dev-1",
              "name": "1#从站",
              "unitId": 1,
              "points": [
                {
                  "type": "modbus",
                  "pointId": "pt-temp",
                  "name": "温度",
                  "unit": "℃",
                  "access": "ReadOnly",
                  "dataType": "Float32",
                  "byteOrder": "BigEndianWordSwap",
                  "registerType": "HoldingRegister",
                  "address": 10,
                  "acquisition": { "intervalMs": 1000 },
                  "alarm": {
                    "enabled": true,
                    "deadband": 0.5,
                    "delayMs": 1000,
                    "thresholds": {
                      "lowLow": { "value": 0, "level": "Critical" },
                      "low": { "value": 10, "level": "Medium" },
                      "high": { "value": 80, "level": "Medium" },
                      "highHigh": { "value": 100, "level": "Critical" }
                    }
                  }
                }
              ]
            }
          ]
        },
        {
          "type": "modbusRtu",
          "connectionId": "conn-rtu",
          "name": "RTU",
          "portName": "COM10",
          "baudRate": 9600,
          "parity": "None",
          "dataBits": 8,
          "stopBits": "One",
          "handshake": "None",
          "rtsEnable": true,
          "devices": [
            {
              "deviceId": "dev-rtu",
              "unitId": 2,
              "points": [
                {
                  "type": "modbus",
                  "pointId": "pt-count",
                  "name": "计数",
                  "access": "ReadWrite",
                  "dataType": "UInt16",
                  "registerType": "HoldingRegister",
                  "address": 0,
                  "acquisition": { "intervalMs": 500 }
                }
              ]
            }
          ]
        },
        {
          "type": "modbusAscii",
          "connectionId": "conn-ascii",
          "portName": "COM10",
          "devices": [
            {
              "deviceId": "dev-ascii",
              "unitId": 3,
              "points": [
                {
                  "type": "modbus",
                  "pointId": "pt-coil",
                  "name": "启动",
                  "dataType": "Bool",
                  "registerType": "Coil",
                  "address": 1
                }
              ]
            }
          ]
        },
        {
          "type": "s7",
          "connectionId": "s7-conn-1",
          "name": "S7-1500",
          "host": "192.168.0.1",
          "port": 102,
          "rack": 0,
          "slot": 1,
          "connectionType": "Pg",
          "localTsap": 256,
          "handshakeTimeoutMs": 5000,
          "requestedPduSize": 960,
          "devices": [
            {
              "deviceId": "s7-dev-1",
              "points": [
                {
                  "type": "s7",
                  "pointId": "s7-temp",
                  "name": "温度",
                  "unit": "℃",
                  "dataType": "Float32",
                  "area": "DataBlock",
                  "dbNumber": 1,
                  "byteOffset": 10,
                  "bitOffset": 0,
                  "acquisition": { "intervalMs": 1000 }
                },
                {
                  "type": "s7",
                  "pointId": "s7-string",
                  "name": "批号",
                  "dataType": "String",
                  "length": 20,
                  "area": "DataBlock",
                  "dbNumber": 1,
                  "byteOffset": 30,
                  "bitOffset": 0
                },
                {
                  "type": "s7",
                  "pointId": "s7-enable",
                  "name": "使能",
                  "dataType": "Bool",
                  "area": "DataBlock",
                  "dbNumber": 1,
                  "byteOffset": 0,
                  "bitOffset": 0
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    [Test]
    public void Deserialize_All_Connection_And_Point_Types_With_Custom_Converters()
    {
        var result = JsonConfigLoader.Load(VALID_JSON);

        Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.Errors));
        Assert.That(result.Config, Is.Not.Null);
        var project = result.Config!;
        Assert.That(project.Connections.Count, Is.EqualTo(4));

        var tcp = project.Connections[0] as ModbusTcpConnectionJsonConfig;
        Assert.That(tcp, Is.Not.Null);
        Assert.That(tcp!.Devices[0].Points[0], Is.InstanceOf<ModbusPointJsonConfig>());
        var tcpPoint = (ModbusPointJsonConfig)tcp.Devices[0].Points[0];
        Assert.That(tcpPoint.DataType, Is.EqualTo(PointDataTypeJsonConfig.Float32));
        Assert.That(tcpPoint.ByteOrder, Is.EqualTo(PointByteOrderJsonConfig.BigEndianWordSwap));
        Assert.That(tcpPoint.Access, Is.EqualTo(PointAccessJsonConfig.ReadOnly));
        Assert.That(tcpPoint.Alarm!.DelayMs, Is.EqualTo(1000));
        Assert.That(tcpPoint.Alarm.LatchUntilAcknowledged, Is.True);
        Assert.That(tcpPoint.Alarm.Thresholds.HighHigh!.Value, Is.EqualTo(100));
        Assert.That(tcpPoint.Alarm.Thresholds.HighHigh.Level, Is.EqualTo(AlarmLevelJsonConfig.Critical));
        Assert.That(tcpPoint.Acquisition!.IntervalMs, Is.EqualTo(1000));

        Assert.That(project.Connections[1], Is.InstanceOf<ModbusRtuConnectionJsonConfig>());
        Assert.That(project.Connections[2], Is.InstanceOf<ModbusAsciiConnectionJsonConfig>());

        var s7 = project.Connections[3] as S7ConnectionJsonConfig;
        Assert.That(s7, Is.Not.Null);
        Assert.That(s7!.Devices[0].Points[0], Is.InstanceOf<S7PointJsonConfig>());
        var s7String = (S7PointJsonConfig)s7.Devices[0].Points[1];
        Assert.That(s7String.DataType, Is.EqualTo(PointDataTypeJsonConfig.String));
        Assert.That(s7String.Length, Is.EqualTo(20));
        Assert.That(s7String.ByteOffset, Is.EqualTo(30));
    }

    [Test]
    public void Serialize_RoundTrip_Writes_Discriminator_For_Connections_And_Points()
    {
        var config = JsonConfigSerializer.Deserialize(VALID_JSON);

        var json = JsonConfigSerializer.Serialize(config);

        Assert.That(json, Does.Contain("\"type\": \"modbusTcp\""));
        Assert.That(json, Does.Contain("\"type\": \"modbusRtu\""));
        Assert.That(json, Does.Contain("\"type\": \"modbusAscii\""));
        Assert.That(json, Does.Contain("\"type\": \"s7\""));
        Assert.That(json, Does.Contain("\"type\": \"modbus\""));
        Assert.That(json, Does.Contain("\"byteOrder\": \"BigEndianWordSwap\""));

        var roundTrip = JsonConfigSerializer.Deserialize(json);
        Assert.That(roundTrip.Connections.Count, Is.EqualTo(4));
        Assert.That(roundTrip.Connections[0], Is.InstanceOf<ModbusTcpConnectionJsonConfig>());
        Assert.That(roundTrip.Connections[3], Is.InstanceOf<S7ConnectionJsonConfig>());
        Assert.That(ProjectJsonConfigValidator.Validate(roundTrip), Is.Empty);
    }

    [Test]
    public void Unknown_Or_Missing_Discriminator_Returns_Load_Error()
    {
        var unknownConnection = """
        { "connections": [ { "type": "opcUa", "connectionId": "c1" } ] }
        """;
        var missingConnectionType = """
        { "connections": [ { "connectionId": "c1" } ] }
        """;
        var unknownPointType = """
        {
          "connections": [
            {
              "type": "modbusTcp",
              "connectionId": "c1",
              "host": "127.0.0.1",
              "devices": [
                {
                  "deviceId": "d1",
                  "unitId": 1,
                  "points": [ { "type": "opcUa", "pointId": "p1" } ]
                }
              ]
            }
          ]
        }
        """;

        Assert.That(JsonConfigLoader.Load(unknownConnection).IsSuccess, Is.False);
        Assert.That(JsonConfigLoader.Load(unknownConnection).Errors[0].Path, Is.EqualTo("$"));
        Assert.That(JsonConfigLoader.Load(missingConnectionType).IsSuccess, Is.False);
        Assert.That(JsonConfigLoader.Load(unknownPointType).IsSuccess, Is.False);
        Assert.That(JsonConfigLoader.Load(unknownPointType).Errors[0].Message, Does.Contain("未知点位配置类型"));
        Assert.That(JsonConfigLoader.Load("{ invalid json").IsSuccess, Is.False);
    }

    [Test]
    public void Validation_Reports_Duplicate_Ids_And_Connection_Errors()
    {
        var project = CreateValidProject();
        var tcp1 = (ModbusTcpConnectionJsonConfig)project.Connections[0];
        var tcp2 = new ModbusTcpConnectionJsonConfig
        {
            ConnectionId = tcp1.ConnectionId,
            Host = "",
            Port = 0,
            AutoReconnect = new AutoReconnectJsonConfig
            {
                InitialDelayMs = 100,
                MaxDelayMs = 50,
                MaxAttempts = 0
            },
            Devices =
            {
                new ModbusDeviceJsonConfig
                {
                    DeviceId = "dup-dev",
                    UnitId = 999,
                    Points =
                    {
                        new ModbusPointJsonConfig { PointId = "p1", Name = "x" },
                        new ModbusPointJsonConfig { PointId = "p1", Name = "" }
                    }
                },
                new ModbusDeviceJsonConfig { DeviceId = "dup-dev", UnitId = 1 }
            }
        };
        project.Connections.Add(tcp2);

        var errors = ProjectJsonConfigValidator.Validate(project);
        var text = string.Join("\n", errors);

        Assert.That(text, Does.Contain("ConnectionId=conn-1 重复"));
        Assert.That(text, Does.Contain("Host 不能为空"));
        Assert.That(text, Does.Contain("Port=0"));
        Assert.That(text, Does.Contain("MaxDelayMs 不能小于 InitialDelayMs"));
        Assert.That(text, Does.Contain("MaxAttempts 必须大于 0"));
        Assert.That(text, Does.Contain("DeviceId=dup-dev 重复"));
        Assert.That(text, Does.Contain("UnitId=999"));
        Assert.That(text, Does.Contain("PointId=p1"));
        Assert.That(text, Does.Contain("Name 不能为空"));
    }

    [Test]
    public void Validation_Validates_Modbus_Point_Rules()
    {
        var project = CreateValidProject();
        var device = ((ModbusTcpConnectionJsonConfig)project.Connections[0]).Devices[0];
        device.Points.Clear();
        device.Points.Add(new ModbusPointJsonConfig
        {
            PointId = "coil-bad",
            Name = "coil",
            DataType = PointDataTypeJsonConfig.Int16,
            RegisterType = ModbusRegisterTypeJsonConfig.Coil
        });
        device.Points.Add(new ModbusPointJsonConfig
        {
            PointId = "register-bad",
            Name = "bool",
            DataType = PointDataTypeJsonConfig.Bool,
            RegisterType = ModbusRegisterTypeJsonConfig.HoldingRegister
        });
        device.Points.Add(new ModbusPointJsonConfig
        {
            PointId = "string-bad",
            Name = "str",
            DataType = PointDataTypeJsonConfig.String,
            Length = 0,
            RegisterType = ModbusRegisterTypeJsonConfig.HoldingRegister,
            Address = 65535
        });
        device.Points.Add(new ModbusPointJsonConfig
        {
            PointId = "byteorder-bad",
            Name = "u16",
            DataType = PointDataTypeJsonConfig.UInt16,
            ByteOrder = PointByteOrderJsonConfig.BigEndianWordSwap,
            RegisterType = ModbusRegisterTypeJsonConfig.HoldingRegister,
            Address = 10
        });
        device.Points.Add(new ModbusPointJsonConfig
        {
            PointId = "overflow",
            Name = "f32",
            DataType = PointDataTypeJsonConfig.Float32,
            RegisterType = ModbusRegisterTypeJsonConfig.HoldingRegister,
            Address = 65535
        });

        var text = JoinErrors(project);
        Assert.That(text, Does.Contain("Coil/DiscreteInput 点位只支持 Bool"));
        Assert.That(text, Does.Contain("保持/输入寄存器点位不支持 Bool"));
        Assert.That(text, Does.Contain("String 类型 Length=0"));
        Assert.That(text, Does.Contain("16 位数值类型只支持 BigEndian / LittleEndian"));
        Assert.That(text, Does.Contain("Address 与寄存器数量超出"));
    }

    [Test]
    public void Validation_Validates_Alarm_And_Acquisition_Rules()
    {
        var project = CreateValidProject();
        var point = (ModbusPointJsonConfig)((ModbusTcpConnectionJsonConfig)project.Connections[0]).Devices[0].Points[0];
        point.Acquisition = new AcquisitionJsonConfig { IntervalMs = 0 };
        point.Alarm = new AlarmJsonConfig
        {
            Enabled = true,
            Deadband = -1,
            DelayMs = -1,
            Thresholds = new AlarmThresholdsJsonConfig
            {
                Low = new AlarmThresholdJsonConfig { Value = 50, Level = AlarmLevelJsonConfig.Medium },
                High = new AlarmThresholdJsonConfig { Value = 10, Level = AlarmLevelJsonConfig.Medium },
                HighHigh = new AlarmThresholdJsonConfig { Value = null }
            }
        };

        var text = JoinErrors(project);
        Assert.That(text, Does.Contain("IntervalMs 必须大于 0"));
        Assert.That(text, Does.Contain("Deadband 不能小于 0"));
        Assert.That(text, Does.Contain("DelayMs 不能小于 0"));
        Assert.That(text, Does.Contain("阈值 Value 不能为空"));
        Assert.That(text, Does.Contain("阈值顺序无效"));

        point.DataType = PointDataTypeJsonConfig.String;
        point.Length = 4;
        var text2 = JoinErrors(project);
        Assert.That(text2, Does.Contain("不支持数值报警阈值"));
    }

    [Test]
    public void Validation_Validates_S7_Point_Rules_And_Device_Count()
    {
        var project = CreateValidProject();
        var s7 = (S7ConnectionJsonConfig)project.Connections[1];
        s7.Devices[0].Points.Clear();
        s7.Devices[0].Points.Add(new S7PointJsonConfig
        {
            PointId = "db-zero",
            Name = "x",
            Area = S7AreaJsonConfig.DataBlock,
            DbNumber = 0,
            DataType = PointDataTypeJsonConfig.UInt16
        });
        s7.Devices[0].Points.Add(new S7PointJsonConfig
        {
            PointId = "bit-bad",
            Name = "x",
            Area = S7AreaJsonConfig.DataBlock,
            DbNumber = 1,
            DataType = PointDataTypeJsonConfig.UInt16,
            BitOffset = 1
        });
        s7.Devices[0].Points.Add(new S7PointJsonConfig
        {
            PointId = "merker-db",
            Name = "x",
            Area = S7AreaJsonConfig.Merkers,
            DbNumber = 5,
            DataType = PointDataTypeJsonConfig.UInt16
        });
        s7.Devices.Add(new S7DeviceJsonConfig { DeviceId = "s7-dev-2" });

        var text = JoinErrors(project);
        Assert.That(text, Does.Contain("DataBlock 区域 DbNumber 不能为 0"));
        Assert.That(text, Does.Contain("非 Bool 类型点位 BitOffset 必须为 0"));
        Assert.That(text, Does.Contain("非 DataBlock 区域 DbNumber 必须为 0"));
        Assert.That(text, Does.Contain("必须且只能配置 1 个设备"));
    }

    [Test]
    public void Validation_Validates_Device_Health_Config()
    {
        var project = CreateValidProject();
        var device = ((ModbusTcpConnectionJsonConfig)project.Connections[0]).Devices[0];
        device.Health = new DeviceHealthJsonConfig
        {
            RetryCount = -1,
            OfflineThreshold = 0,
            OfflineProbeIntervalMs = 0
        };

        var text = JoinErrors(project);
        Assert.That(text, Does.Contain("RetryCount 不能小于 0"));
        Assert.That(text, Does.Contain("OfflineThreshold 必须大于 0"));
        Assert.That(text, Does.Contain("OfflineProbeIntervalMs 必须大于 0"));
    }

    [Test]
    public void Validation_Validates_Serial_And_Point_Protocol_Matching()
    {
        var project = CreateValidProject();
        var rtu = (ModbusRtuConnectionJsonConfig)project.Connections[2];
        rtu.RtsEnable = true;
        rtu.Handshake = SerialHandshakeJsonConfig.RequestToSend;
        rtu.InterFrameSilenceTimeoutMs = 100;
        rtu.ResidualFrameTimeoutMs = 50;
        var modbusDevice = rtu.Devices[0];
        modbusDevice.Points.Add(new S7PointJsonConfig { PointId = "wrong", Name = "x" });

        var text = JoinErrors(project);
        Assert.That(text, Does.Contain("使用 RTS 硬件流控时不能同时设置 RtsEnable=true"));
        Assert.That(text, Does.Contain("ResidualFrameTimeoutMs 不能小于 InterFrameSilenceTimeoutMs"));
        Assert.That(text, Does.Contain("Modbus 设备下只能使用 Modbus 点位配置"));
    }

    private static string JoinErrors(ProjectJsonConfig project)
    {
        return string.Join("\n", ProjectJsonConfigValidator.Validate(project));
    }

    private static ProjectJsonConfig CreateValidProject()
    {
        var project = new ProjectJsonConfig();
        project.Connections.Add(new ModbusTcpConnectionJsonConfig
        {
            ConnectionId = "conn-1",
            Host = "127.0.0.1",
            Port = 8686,
            Devices =
            {
                new ModbusDeviceJsonConfig
                {
                    DeviceId = "dev-1",
                    UnitId = 1,
                    Points =
                    {
                        new ModbusPointJsonConfig
                        {
                            PointId = "pt-1",
                            Name = "温度",
                            Unit = "℃",
                            DataType = PointDataTypeJsonConfig.Float32,
                            RegisterType = ModbusRegisterTypeJsonConfig.HoldingRegister,
                            Address = 10,
                            Acquisition = new AcquisitionJsonConfig { IntervalMs = 1000 },
                            Alarm = new AlarmJsonConfig
                            {
                                Enabled = true,
                                Deadband = 0.5,
                                DelayMs = 1000,
                                Thresholds = new AlarmThresholdsJsonConfig
                                {
                                    Low = new AlarmThresholdJsonConfig { Value = 10, Level = AlarmLevelJsonConfig.Medium },
                                    High = new AlarmThresholdJsonConfig { Value = 80, Level = AlarmLevelJsonConfig.Medium }
                                }
                            }
                        }
                    }
                }
            }
        });
        project.Connections.Add(new S7ConnectionJsonConfig
        {
            ConnectionId = "s7-conn-1",
            Host = "192.168.0.1",
            Devices =
            {
                new S7DeviceJsonConfig
                {
                    DeviceId = "s7-dev-1",
                    Points =
                    {
                        new S7PointJsonConfig
                        {
                            PointId = "s7-pt-1",
                            Name = "温度",
                            Unit = "℃",
                            DataType = PointDataTypeJsonConfig.Float32,
                            Area = S7AreaJsonConfig.DataBlock,
                            DbNumber = 1,
                            ByteOffset = 10
                        }
                    }
                }
            }
        });
        project.Connections.Add(new ModbusRtuConnectionJsonConfig
        {
            ConnectionId = "conn-rtu",
            PortName = "COM10",
            Devices =
            {
                new ModbusDeviceJsonConfig
                {
                    DeviceId = "dev-rtu",
                    UnitId = 2,
                    Points =
                    {
                        new ModbusPointJsonConfig
                        {
                            PointId = "pt-rtu",
                            Name = "计数",
                            DataType = PointDataTypeJsonConfig.UInt16,
                            Address = 0
                        }
                    }
                }
            }
        });
        return project;
    }
}
