namespace Him.S7
{
    public enum S7ErrorCategory : byte
    {
        None = 0,
        Connection = 1,
        Device = 2,
        Request = 3,
        Cancelled = 4,
        Busy = 5,
        Verification = 6
    }

    public enum S7ConnectionError : byte
    {
        None = 0,
        NotConnected,
        ConnectFailed,
        HandshakeFailed,
        CotpFailed,
        SetupFailed,
        HandshakeTimeout,
        Disconnected,
        SendFailed,
        ReceiveFailed,
        Timeout,
        ProtocolViolation,
        OutcomeUnknown,
        WriteConfirmedReadBackTimeout,
        WriteConfirmedReadBackFailed
    }

    public enum S7RequestError : byte
    {
        None = 0,
        InvalidConfig,
        InvalidDeviceId,
        InvalidAddress,
        InvalidQuantity,
        InvalidData,
        DeviceNotFound,
        ExpiredBeforeSend,
        PduSizeExceeded
    }

    public enum S7HeaderErrorClass : byte
    {
        None = 0x00,
        ApplicationRelationship = 0x81,
        ObjectDefinition = 0x82,
        NoResources = 0x83,
        ErrorOnServiceProcessing = 0x84,
        ErrorOnSupplies = 0x85
    }

    public enum S7ItemReturnCode : byte
    {
        Success = 0xFF,
        HardwareFault = 0x01,
        AccessNotAllowed = 0x03,
        AddressOutOfRange = 0x05,
        DataTypeNotSupported = 0x06,
        DataTypeInconsistent = 0x07,
        ObjectDoesNotExist = 0x0A,
        Unknown = 0x00
    }

    public enum S7VerificationError : byte
    {
        None = 0,
        ValueMismatch
    }
}
