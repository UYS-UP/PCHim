using System;
using System.Collections.Generic;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public static class ConfigNodeFactory
    {
        public static List<ConnectionNodeViewModel> FromProject(ProjectJsonConfig project)
        {
            if (project == null)
            {
                throw new ArgumentNullException(nameof(project));
            }

            if (project.Connections == null)
            {
                throw new InvalidOperationException("项目配置的 connections 不能为空。");
            }

            var result = new List<ConnectionNodeViewModel>(project.Connections.Count);
            foreach (var connectionConfig in project.Connections)
            {
                result.Add(CreateConnection(connectionConfig));
            }

            return result;
        }

        public static ProjectJsonConfig ToProject(IEnumerable<ConnectionNodeViewModel> connections)
        {
            if (connections == null)
            {
                throw new ArgumentNullException(nameof(connections));
            }

            var project = new ProjectJsonConfig
            {
                SchemaVersion = 1
            };
            foreach (var connection in connections)
            {
                project.Connections.Add(connection.ToJsonConfig());
            }

            return project;
        }

        public static ConnectionNodeViewModel CreateDefaultConnection(ConnectionTemplateKind kind, string connectionId)
        {
            ConnectionNodeViewModel connection = kind switch
            {
                ConnectionTemplateKind.ModbusTcp => new ModbusTcpConnectionNodeViewModel
                {
                    ConnectionId = connectionId,
                    Name = "新连接"
                },
                ConnectionTemplateKind.ModbusRtu => new ModbusSerialConnectionNodeViewModel(false)
                {
                    ConnectionId = connectionId,
                    Name = "新连接"
                },
                ConnectionTemplateKind.ModbusAscii => new ModbusSerialConnectionNodeViewModel(true)
                {
                    ConnectionId = connectionId,
                    Name = "新连接"
                },
                ConnectionTemplateKind.S7 => new S7ConnectionNodeViewModel
                {
                    ConnectionId = connectionId,
                    Name = "新连接"
                },
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "不支持的连接类型模板。")
            };

            connection.AttachDevice(CreateDefaultDevice(connection, "dev-1"));
            return connection;
        }

        public static DeviceNodeViewModel CreateDefaultDevice(ConnectionNodeViewModel connection, string deviceId)
        {
            if (connection == null)
            {
                throw new ArgumentNullException(nameof(connection));
            }

            if (connection is S7ConnectionNodeViewModel)
            {
                return new S7DeviceNodeViewModel
                {
                    DeviceId = deviceId,
                    Name = "新设备"
                };
            }

            if (connection is ModbusTcpConnectionNodeViewModel || connection is ModbusSerialConnectionNodeViewModel)
            {
                return new ModbusDeviceNodeViewModel
                {
                    DeviceId = deviceId,
                    Name = "新设备",
                    UnitId = GetNextUnitId(connection)
                };
            }

            throw new InvalidOperationException($"不支持的连接节点类型 {connection.GetType().Name}。");
        }

        public static PointNodeViewModel CreateDefaultPoint(DeviceNodeViewModel device, string pointId)
        {
            if (device == null)
            {
                throw new ArgumentNullException(nameof(device));
            }

            if (device is ModbusDeviceNodeViewModel)
            {
                return new ModbusPointNodeViewModel
                {
                    PointId = pointId,
                    Name = "新点位"
                };
            }

            if (device is S7DeviceNodeViewModel)
            {
                return new S7PointNodeViewModel
                {
                    PointId = pointId,
                    Name = "新点位"
                };
            }

            throw new InvalidOperationException($"不支持的设备节点类型 {device.GetType().Name}。");
        }

        private static ConnectionNodeViewModel CreateConnection(ConnectionJsonConfig config)
        {
            switch (config)
            {
                case ModbusTcpConnectionJsonConfig tcp:
                {
                    var node = new ModbusTcpConnectionNodeViewModel();
                    node.ApplyJsonConfig(tcp);
                    AttachDevices(node, tcp.Devices);
                    return node;
                }
                case ModbusSerialConnectionJsonConfig serial:
                {
                    var node = new ModbusSerialConnectionNodeViewModel(serial is ModbusAsciiConnectionJsonConfig);
                    node.ApplyJsonConfig(serial);
                    AttachDevices(node, serial.Devices);
                    return node;
                }
                case S7ConnectionJsonConfig s7:
                {
                    var node = new S7ConnectionNodeViewModel();
                    node.ApplyJsonConfig(s7);
                    AttachDevices(node, s7.Devices);
                    return node;
                }
                default:
                    throw new InvalidOperationException($"不支持的连接配置类型 {config.GetType().Name}。");
            }
        }

        private static void AttachDevices(ConnectionNodeViewModel connection, List<ModbusDeviceJsonConfig>? devices)
        {
            if (devices == null)
            {
                throw new InvalidOperationException($"连接 {connection.ConnectionId} 的 devices 不能为空。");
            }

            foreach (var deviceConfig in devices)
            {
                var device = new ModbusDeviceNodeViewModel();
                device.ApplyJsonConfig(deviceConfig);
                AttachPoints(device, deviceConfig.Points);
                connection.AttachDevice(device);
            }
        }

        private static void AttachDevices(ConnectionNodeViewModel connection, List<S7DeviceJsonConfig>? devices)
        {
            if (devices == null)
            {
                throw new InvalidOperationException($"连接 {connection.ConnectionId} 的 devices 不能为空。");
            }

            foreach (var deviceConfig in devices)
            {
                var device = new S7DeviceNodeViewModel();
                device.ApplyJsonConfig(deviceConfig);
                AttachPoints(device, deviceConfig.Points);
                connection.AttachDevice(device);
            }
        }

        private static void AttachPoints(DeviceNodeViewModel device, List<PointJsonConfig>? points)
        {
            if (points == null)
            {
                throw new InvalidOperationException($"设备 {device.DeviceId} 的 points 不能为空。");
            }

            foreach (var pointConfig in points)
            {
                switch (pointConfig)
                {
                    case ModbusPointJsonConfig modbusPoint:
                    {
                        var point = new ModbusPointNodeViewModel();
                        point.ApplyJsonConfig(modbusPoint);
                        device.AttachPoint(point);
                        break;
                    }
                    case S7PointJsonConfig s7Point:
                    {
                        var point = new S7PointNodeViewModel();
                        point.ApplyJsonConfig(s7Point);
                        device.AttachPoint(point);
                        break;
                    }
                    default:
                        throw new InvalidOperationException($"不支持的点位配置类型 {pointConfig.GetType().Name}。");
                }
            }
        }

        private static int GetNextUnitId(ConnectionNodeViewModel connection)
        {
            var used = new HashSet<int>();
            foreach (var device in connection.Devices)
            {
                if (device is ModbusDeviceNodeViewModel modbusDevice)
                {
                    used.Add(modbusDevice.UnitId);
                }
            }

            for (var unitId = 1; unitId <= 247; unitId++)
            {
                if (!used.Contains(unitId))
                {
                    return unitId;
                }
            }

            return 1;
        }
    }
}
