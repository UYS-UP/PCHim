using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public abstract partial class DeviceNodeViewModel : ConfigNodeViewModel
    {
        public ObservableCollection<PointNodeViewModel> Points { get; } = new ObservableCollection<PointNodeViewModel>();

        public override string NodeId => DeviceId;

        public override string NodeName => Name;

        [ObservableProperty]
        private string deviceId = string.Empty;

        [ObservableProperty]
        private string name = string.Empty;

        [ObservableProperty]
        private int retryCount = 1;

        [ObservableProperty]
        private int offlineThreshold = 3;

        [ObservableProperty]
        private int offlineProbeIntervalMs = 10000;

        public abstract DeviceJsonConfig ToJsonConfig();

        public override bool Matches(string query)
        {
            return Contains(DeviceId, query) || Contains(Name, query);
        }

        protected override IEnumerable<ConfigNodeViewModel> EnumerateChildren()
        {
            return Points;
        }

        internal void AttachPoint(PointNodeViewModel point)
        {
            if (point == null)
            {
                throw new ArgumentNullException(nameof(point));
            }

            if (point.Parent != null)
            {
                throw new InvalidOperationException($"点位节点 {point.PointId} 已经属于其他设备。");
            }

            point.Parent = this;
            Points.Add(point);
        }

        internal void DetachPoint(PointNodeViewModel point)
        {
            if (Points.Remove(point))
            {
                point.Parent = null;
            }
        }

        protected void ApplyDeviceConfig(DeviceJsonConfig config)
        {
            DeviceId = config.DeviceId;
            Name = config.Name;
            var health = config.Health ?? new DeviceHealthJsonConfig();
            RetryCount = health.RetryCount;
            OfflineThreshold = health.OfflineThreshold;
            OfflineProbeIntervalMs = health.OfflineProbeIntervalMs;
        }

        protected T PopulateCommon<T>(T config)
            where T : DeviceJsonConfig
        {
            config.DeviceId = DeviceId;
            config.Name = Name;
            config.Health = new DeviceHealthJsonConfig
            {
                RetryCount = RetryCount,
                OfflineThreshold = OfflineThreshold,
                OfflineProbeIntervalMs = OfflineProbeIntervalMs
            };
            foreach (var point in Points)
            {
                config.Points.Add(point.ToJsonConfig());
            }

            return config;
        }
    }
}
