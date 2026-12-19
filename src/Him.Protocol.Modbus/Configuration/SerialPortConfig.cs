using System;
using System.Collections.Generic;
using System.IO.Ports;

namespace Him.Protocol.Modbus
{
    public sealed class SerialPortConfig
    {
        public const int DEFAULT_BAUD_RATE = 9600;
        public const int DEFAULT_DATA_BITS = 8;
        public const int DEFAULT_READ_SLICE_TIMEOUT_MILLISECONDS = 20;
        public const int DEFAULT_INTER_FRAME_SILENCE_TIMEOUT_MILLISECONDS = 20;
        public const int DEFAULT_RESIDUAL_FRAME_TIMEOUT_MILLISECONDS = 200;

        public SerialPortConfig(
            string portName,
            int baudRate = DEFAULT_BAUD_RATE,
            Parity parity = Parity.None,
            int dataBits = DEFAULT_DATA_BITS,
            StopBits stopBits = StopBits.One,
            Handshake handshake = Handshake.None,
            bool rtsEnable = false,
            TimeSpan? readSliceTimeout = null,
            TimeSpan? interFrameSilenceTimeout = null,
            TimeSpan? residualFrameTimeout = null)
        {
            PortName = portName;
            BaudRate = baudRate;
            Parity = parity;
            DataBits = dataBits;
            StopBits = stopBits;
            Handshake = handshake;
            RtsEnable = rtsEnable;
            ReadSliceTimeout = readSliceTimeout ?? TimeSpan.FromMilliseconds(DEFAULT_READ_SLICE_TIMEOUT_MILLISECONDS);
            InterFrameSilenceTimeout = interFrameSilenceTimeout ?? TimeSpan.FromMilliseconds(DEFAULT_INTER_FRAME_SILENCE_TIMEOUT_MILLISECONDS);
            ResidualFrameTimeout = residualFrameTimeout ?? TimeSpan.FromMilliseconds(DEFAULT_RESIDUAL_FRAME_TIMEOUT_MILLISECONDS);
        }

        public string PortName { get; }

        public int BaudRate { get; }

        public Parity Parity { get; }

        public int DataBits { get; }

        public StopBits StopBits { get; }

        public Handshake Handshake { get; }

        public bool RtsEnable { get; }

        public TimeSpan ReadSliceTimeout { get; }

        public TimeSpan InterFrameSilenceTimeout { get; }

        public TimeSpan ResidualFrameTimeout { get; }

        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();

            if (string.IsNullOrWhiteSpace(PortName))
            {
                errors.Add("串口 PortName 不能为空。");
            }

            if (BaudRate <= 0)
            {
                errors.Add($"串口 {PortName} 的 BaudRate={BaudRate} 必须大于 0。");
            }

            if (DataBits < 5 || DataBits > 8)
            {
                errors.Add($"串口 {PortName} 的 DataBits={DataBits} 超出范围 5-8。");
            }

            if (!Enum.IsDefined(typeof(Parity), Parity))
            {
                errors.Add($"串口 {PortName} 的 Parity={Parity} 无效。");
            }

            if (!Enum.IsDefined(typeof(StopBits), StopBits) || StopBits == StopBits.None)
            {
                errors.Add($"串口 {PortName} 的 StopBits={StopBits} 无效。");
            }

            if (!Enum.IsDefined(typeof(Handshake), Handshake))
            {
                errors.Add($"串口 {PortName} 的 Handshake={Handshake} 无效。");
            }

            if (RtsEnable &&
                (Handshake == Handshake.RequestToSend || Handshake == Handshake.RequestToSendXOnXOff))
            {
                errors.Add($"串口 {PortName} 使用 RTS 硬件流控时不能同时手动设置 RtsEnable=true。");
            }

            if (ReadSliceTimeout <= TimeSpan.Zero || ReadSliceTimeout.TotalMilliseconds > int.MaxValue)
            {
                errors.Add($"串口 {PortName} 的 ReadSliceTimeout 必须大于 0 且不超过 int.MaxValue 毫秒。");
            }

            if (InterFrameSilenceTimeout <= TimeSpan.Zero)
            {
                errors.Add($"串口 {PortName} 的 InterFrameSilenceTimeout 必须大于 0。");
            }

            if (ResidualFrameTimeout <= TimeSpan.Zero)
            {
                errors.Add($"串口 {PortName} 的 ResidualFrameTimeout 必须大于 0。");
            }

            if (ResidualFrameTimeout < InterFrameSilenceTimeout)
            {
                errors.Add($"串口 {PortName} 的 ResidualFrameTimeout 不能小于 InterFrameSilenceTimeout。");
            }

            return errors;
        }
    }
}
