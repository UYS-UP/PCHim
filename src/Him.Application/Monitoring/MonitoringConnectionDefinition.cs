using System.Collections.Generic;
using Him.Configuration;

namespace Him.Application.Monitoring
{
    public sealed class MonitoringConnectionDefinition
    {
        public MonitoringConnectionDefinition(
            ConnectionJsonConfig config,
            string protocolLabel,
            IReadOnlyList<MonitoringDeviceDefinition> devices)
        {
            Config = config;
            ConnectionId = config.ConnectionId;
            Name = config.Name;
            ProtocolLabel = protocolLabel;
            Devices = devices;
            var points = new List<MonitoringPointDefinition>();
            foreach (var device in devices)
            {
                points.AddRange(device.Points);
            }

            Points = points;
        }

        public ConnectionJsonConfig Config { get; }

        public string ConnectionId { get; }

        public string Name { get; }

        public string ProtocolLabel { get; }

        public IReadOnlyList<MonitoringDeviceDefinition> Devices { get; }

        public IReadOnlyList<MonitoringPointDefinition> Points { get; }
    }
}
