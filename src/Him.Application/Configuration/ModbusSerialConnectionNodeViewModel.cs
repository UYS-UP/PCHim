using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public sealed partial class ModbusSerialConnectionNodeViewModel : ConnectionNodeViewModel
    {
        private bool _isAscii;

        public ModbusSerialConnectionNodeViewModel()
            : this(false)
        {
        }

        public ModbusSerialConnectionNodeViewModel(bool isAscii)
        {
            _isAscii = isAscii;
            PortName = "COM1";
        }

        public override string TypeLabel => _isAscii ? "Modbus ASCII" : "Modbus RTU";

        public override bool CanAddDevice => true;

        [ObservableProperty]
        private string portName = "COM1";

        [ObservableProperty]
        private int baudRate = 9600;

        [ObservableProperty]
        private SerialParityJsonConfig parity = SerialParityJsonConfig.None;

        [ObservableProperty]
        private int dataBits = 8;

        [ObservableProperty]
        private SerialStopBitsJsonConfig stopBits = SerialStopBitsJsonConfig.One;

        [ObservableProperty]
        private SerialHandshakeJsonConfig handshake = SerialHandshakeJsonConfig.None;

        [ObservableProperty]
        private bool rtsEnable;

        [ObservableProperty]
        private int readSliceTimeoutMs = 20;

        [ObservableProperty]
        private int interFrameSilenceTimeoutMs = 20;

        [ObservableProperty]
        private int residualFrameTimeoutMs = 200;

        internal void ApplyJsonConfig(ModbusSerialConnectionJsonConfig config)
        {
            ApplyCommon(config);
            _isAscii = config is ModbusAsciiConnectionJsonConfig;
            PortName = config.PortName;
            BaudRate = config.BaudRate;
            Parity = config.Parity;
            DataBits = config.DataBits;
            StopBits = config.StopBits;
            Handshake = config.Handshake;
            RtsEnable = config.RtsEnable;
            ReadSliceTimeoutMs = config.ReadSliceTimeoutMs;
            InterFrameSilenceTimeoutMs = config.InterFrameSilenceTimeoutMs;
            ResidualFrameTimeoutMs = config.ResidualFrameTimeoutMs;
        }

        public override ConnectionJsonConfig ToJsonConfig()
        {
            ModbusSerialConnectionJsonConfig config = _isAscii
                ? new ModbusAsciiConnectionJsonConfig()
                : new ModbusRtuConnectionJsonConfig();
            PopulateCommon(config);
            config.PortName = PortName;
            config.BaudRate = BaudRate;
            config.Parity = Parity;
            config.DataBits = DataBits;
            config.StopBits = StopBits;
            config.Handshake = Handshake;
            config.RtsEnable = RtsEnable;
            config.ReadSliceTimeoutMs = ReadSliceTimeoutMs;
            config.InterFrameSilenceTimeoutMs = InterFrameSilenceTimeoutMs;
            config.ResidualFrameTimeoutMs = ResidualFrameTimeoutMs;
            foreach (var device in Devices)
            {
                if (device is not ModbusDeviceNodeViewModel modbusDevice)
                {
                    throw new InvalidOperationException("Modbus 串口连接下只能包含 Modbus 设备。");
                }

                config.Devices.Add((ModbusDeviceJsonConfig)modbusDevice.ToJsonConfig());
            }

            return config;
        }
    }
}
