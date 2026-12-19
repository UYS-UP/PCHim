using System.Collections.Generic;

namespace Him.Application.Monitoring
{
    public sealed class MonitoringDeviceDefinition
    {
        public MonitoringDeviceDefinition(string deviceId, string name, string typeLabel, IReadOnlyList<MonitoringPointDefinition> points)
        {
            DeviceId = deviceId ?? string.Empty;
            Name = name ?? string.Empty;
            TypeLabel = typeLabel ?? string.Empty;
            Points = points ?? new List<MonitoringPointDefinition>();
        }

        public string DeviceId { get; }

        public string Name { get; }

        public string TypeLabel { get; }

        public IReadOnlyList<MonitoringPointDefinition> Points { get; }
    }
}
