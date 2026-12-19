using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public sealed partial class S7ConnectionNodeViewModel : ConnectionNodeViewModel
    {
        public S7ConnectionNodeViewModel()
        {
            Host = "192.168.0.1";
            Port = 102;
            Rack = 0;
            Slot = 1;
            ConnectionType = S7ConnectionTypeJsonConfig.Pg;
            LocalTsap = 0x0100;
            HandshakeTimeoutMs = 5000;
            RequestedPduSize = 960;
        }

        public override string TypeLabel => "S7-1500";

        public override bool CanAddDevice => Devices.Count == 0;

        [ObservableProperty]
        private string host = "192.168.0.1";

        [ObservableProperty]
        private int port = 102;

        [ObservableProperty]
        private int rack;

        [ObservableProperty]
        private int slot = 1;

        [ObservableProperty]
        private S7ConnectionTypeJsonConfig connectionType = S7ConnectionTypeJsonConfig.Pg;

        [ObservableProperty]
        private int localTsap = 0x0100;

        [ObservableProperty]
        private int handshakeTimeoutMs = 5000;

        [ObservableProperty]
        private int requestedPduSize = 960;

        internal void ApplyJsonConfig(S7ConnectionJsonConfig config)
        {
            ApplyCommon(config);
            Host = config.Host;
            Port = config.Port;
            Rack = config.Rack;
            Slot = config.Slot;
            ConnectionType = config.ConnectionType;
            LocalTsap = config.LocalTsap;
            HandshakeTimeoutMs = config.HandshakeTimeoutMs;
            RequestedPduSize = config.RequestedPduSize;
        }

        public override ConnectionJsonConfig ToJsonConfig()
        {
            var config = PopulateCommon(new S7ConnectionJsonConfig
            {
                Host = Host,
                Port = Port,
                Rack = Rack,
                Slot = Slot,
                ConnectionType = ConnectionType,
                LocalTsap = LocalTsap,
                HandshakeTimeoutMs = HandshakeTimeoutMs,
                RequestedPduSize = RequestedPduSize
            });
            foreach (var device in Devices)
            {
                if (device is not S7DeviceNodeViewModel s7Device)
                {
                    throw new InvalidOperationException("S7 连接下只能包含 S7 设备。");
                }

                config.Devices.Add((S7DeviceJsonConfig)s7Device.ToJsonConfig());
            }

            return config;
        }
    }
}
