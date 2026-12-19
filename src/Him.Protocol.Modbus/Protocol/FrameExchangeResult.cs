namespace Him.Protocol.Modbus.Protocol
{
    internal enum FrameExchangeStatus : byte
    {
        Success = 0,
        DeviceException = 1,
        SendFailed = 2,
        ReceiveFailed = 3,
        Timeout = 4,
        ProtocolViolation = 5,
        LoopCancelled = 6
    }

    internal readonly struct FrameExchangeResult
    {
        private FrameExchangeResult(
            FrameExchangeStatus status,
            byte[]? responsePdu,
            ModbusDeviceError deviceError,
            bool sent,
            string message)
        {
            Status = status;
            ResponsePdu = responsePdu;
            DeviceError = deviceError;
            Sent = sent;
            Message = message;
        }

        public FrameExchangeStatus Status { get; }

        public byte[]? ResponsePdu { get; }

        public ModbusDeviceError DeviceError { get; }

        public bool Sent { get; }

        public string Message { get; }

        public static FrameExchangeResult Succeeded(byte[] responsePdu)
        {
            return new FrameExchangeResult(FrameExchangeStatus.Success, responsePdu, ModbusDeviceError.None, true, string.Empty);
        }

        public static FrameExchangeResult FromDeviceException(ModbusDeviceError deviceError, string message)
        {
            return new FrameExchangeResult(FrameExchangeStatus.DeviceException, null, deviceError, true, message);
        }

        public static FrameExchangeResult LoopCancelled()
        {
            return new FrameExchangeResult(FrameExchangeStatus.LoopCancelled, null, ModbusDeviceError.None, false, "连接已取消。");
        }

        public static FrameExchangeResult Failure(FrameExchangeStatus status, bool sent, string message)
        {
            return new FrameExchangeResult(status, null, ModbusDeviceError.None, sent, message);
        }
    }
}
