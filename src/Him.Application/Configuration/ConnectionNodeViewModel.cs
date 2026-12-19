using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public abstract partial class ConnectionNodeViewModel : ConfigNodeViewModel
    {
        public ObservableCollection<DeviceNodeViewModel> Devices { get; } = new ObservableCollection<DeviceNodeViewModel>();

        public override string NodeId => ConnectionId;

        public override string NodeName => Name;

        public abstract bool CanAddDevice { get; }

        [ObservableProperty]
        private string connectionId = string.Empty;

        [ObservableProperty]
        private string name = string.Empty;

        [ObservableProperty]
        private int connectTimeoutMs = 5000;

        [ObservableProperty]
        private int requestTimeoutMs = 3000;

        [ObservableProperty]
        private int highPriorityQueueCapacity = 64;

        [ObservableProperty]
        private int normalPriorityQueueCapacity = 256;

        [ObservableProperty]
        private bool enableWriteReadBack = true;

        [ObservableProperty]
        private bool autoReconnectEnabled = true;

        [ObservableProperty]
        private int autoReconnectInitialDelayMs = 1000;

        [ObservableProperty]
        private int autoReconnectMaxDelayMs = 30000;

        [ObservableProperty]
        private int autoReconnectMaxAttempts = 10;

        public abstract ConnectionJsonConfig ToJsonConfig();

        public override bool Matches(string query)
        {
            return Contains(ConnectionId, query) || Contains(Name, query);
        }

        protected override IEnumerable<ConfigNodeViewModel> EnumerateChildren()
        {
            return Devices;
        }

        internal void AttachDevice(DeviceNodeViewModel device)
        {
            if (device == null)
            {
                throw new ArgumentNullException(nameof(device));
            }

            if (device.Parent != null)
            {
                throw new InvalidOperationException($"设备节点 {device.DeviceId} 已经属于其他连接。");
            }

            device.Parent = this;
            Devices.Add(device);
        }

        internal void DetachDevice(DeviceNodeViewModel device)
        {
            if (Devices.Remove(device))
            {
                device.Parent = null;
            }
        }

        protected void ApplyCommon(ConnectionJsonConfig config)
        {
            ConnectionId = config.ConnectionId;
            Name = config.Name;
            ConnectTimeoutMs = config.ConnectTimeoutMs;
            RequestTimeoutMs = config.RequestTimeoutMs;
            HighPriorityQueueCapacity = config.HighPriorityQueueCapacity;
            NormalPriorityQueueCapacity = config.NormalPriorityQueueCapacity;
            EnableWriteReadBack = config.EnableWriteReadBack;

            var auto = config.AutoReconnect ?? new AutoReconnectJsonConfig();
            AutoReconnectEnabled = auto.Enabled;
            AutoReconnectInitialDelayMs = auto.InitialDelayMs;
            AutoReconnectMaxDelayMs = auto.MaxDelayMs;
            AutoReconnectMaxAttempts = auto.MaxAttempts;
        }

        protected T PopulateCommon<T>(T config)
            where T : ConnectionJsonConfig
        {
            config.ConnectionId = ConnectionId;
            config.Name = Name;
            config.ConnectTimeoutMs = ConnectTimeoutMs;
            config.RequestTimeoutMs = RequestTimeoutMs;
            config.HighPriorityQueueCapacity = HighPriorityQueueCapacity;
            config.NormalPriorityQueueCapacity = NormalPriorityQueueCapacity;
            config.EnableWriteReadBack = EnableWriteReadBack;
            config.AutoReconnect = new AutoReconnectJsonConfig
            {
                Enabled = AutoReconnectEnabled,
                InitialDelayMs = AutoReconnectInitialDelayMs,
                MaxDelayMs = AutoReconnectMaxDelayMs,
                MaxAttempts = AutoReconnectMaxAttempts
            };
            return config;
        }
    }
}
