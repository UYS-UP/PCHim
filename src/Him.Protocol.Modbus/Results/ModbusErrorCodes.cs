namespace Him.Protocol.Modbus
{
    /// <summary>
    /// 一级错误分类，决定上层的处理策略；连接/重连只判断这一层。
    /// </summary>
    public enum ModbusErrorCategory : byte
    {
        None = 0,
        Connection = 1,
        Device = 2,
        Request = 3,
        Cancelled = 4,
        Busy = 5,
        Verification = 6
    }

    public enum ModbusConnectionError : byte
    {
        None = 0,
        NotConnected,
        ConnectFailed,
        Disconnected,
        SendFailed,
        ReceiveFailed,
        Timeout,
        ProtocolViolation,
        OutcomeUnknown,
        WriteConfirmedReadBackFailed,
        WriteConfirmedReadBackTimeout
    }

    public enum ModbusDeviceError : byte
    {
        None = 0,
        IllegalFunction = 1,
        IllegalDataAddress = 2,
        IllegalDataValue = 3,
        ServerDeviceFailure = 4,
        Acknowledge = 5,
        ServerDeviceBusy = 6,
        MemoryParityError = 8,
        GatewayPathUnavailable = 10,
        GatewayTargetDeviceFailedToRespond = 11,
        Unknown = 255
    }

    public enum ModbusRequestError : byte
    {
        None = 0,
        InvalidConfig,
        InvalidDeviceId,
        InvalidAddress,
        InvalidQuantity,
        InvalidData,
        DeviceNotFound,
        ExpiredBeforeSend
    }

    public enum ModbusVerificationError : byte
    {
        None = 0,
        ValueMismatch
    }
}
