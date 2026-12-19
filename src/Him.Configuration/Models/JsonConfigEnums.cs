namespace Him.Configuration
{
    public enum PointAccessJsonConfig : byte
    {
        ReadOnly = 0,
        ReadWrite = 1
    }

    public enum PointDataTypeJsonConfig : byte
    {
        Bool = 0,
        Int16 = 1,
        UInt16 = 2,
        Int32 = 3,
        UInt32 = 4,
        Int64 = 5,
        UInt64 = 6,
        Float32 = 7,
        Float64 = 8,
        String = 9,
        Bytes = 10
    }

    public enum PointByteOrderJsonConfig : byte
    {
        BigEndian = 0,
        LittleEndian = 1,
        BigEndianWordSwap = 2,
        LittleEndianByteSwap = 3
    }

    public enum AlarmLevelJsonConfig : byte
    {
        Low = 0,
        Medium = 1,
        High = 2,
        Critical = 3
    }

    public enum ModbusRegisterTypeJsonConfig : byte
    {
        Coil = 0,
        DiscreteInput = 1,
        InputRegister = 2,
        HoldingRegister = 3
    }

    public enum S7AreaJsonConfig : byte
    {
        Inputs = 0,
        Outputs = 1,
        Merkers = 2,
        DataBlock = 3
    }

    public enum S7ConnectionTypeJsonConfig : byte
    {
        Pg = 1,
        Op = 2,
        Basic = 3
    }

    public enum SerialParityJsonConfig : byte
    {
        None = 0,
        Odd = 1,
        Even = 2,
        Mark = 3,
        Space = 4
    }

    public enum SerialStopBitsJsonConfig : byte
    {
        One = 0,
        OnePointFive = 1,
        Two = 2
    }

    public enum SerialHandshakeJsonConfig : byte
    {
        None = 0,
        XOnXOff = 1,
        RequestToSend = 2,
        RequestToSendXOnXOff = 3
    }
}
