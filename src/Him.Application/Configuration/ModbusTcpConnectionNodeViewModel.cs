using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public sealed partial class ModbusTcpConnectionNodeViewModel : ConnectionNodeViewModel
    {
        public ModbusTcpConnectionNodeViewModel()
        {
            Host = "127.0.0.1";
            Port = 502;
        }

        public override string TypeLabel => "Modbus TCP";

        public override bool CanAddDevice => true;

        [ObservableProperty]
        private string host = "127.0.0.1";

        [ObservableProperty]
        private int port = 502;

        internal void ApplyJsonConfig(ModbusTcpConnectionJsonConfig config)
        {
            ApplyCommon(config);
            Host = config.Host;
            Port = config.Port;
        }

        public override ConnectionJsonConfig ToJsonConfig()
        {
            var config = PopulateCommon(new ModbusTcpConnectionJsonConfig
            {
                Host = Host,
                Port = Port
            });
            foreach (var device in Devices)
            {
                if (device is not ModbusDeviceNodeViewModel modbusDevice)
                {
                    throw new InvalidOperationException("Modbus TCP 连接下只能包含 Modbus 设备。");
                }

                config.Devices.Add((ModbusDeviceJsonConfig)modbusDevice.ToJsonConfig());
            }

            return config;
        }
    }
}
