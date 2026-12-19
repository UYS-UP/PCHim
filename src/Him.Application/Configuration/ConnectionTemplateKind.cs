namespace Him.Application.Configuration
{
    public enum ConnectionTemplateKind : byte
    {
        ModbusTcp = 0,
        ModbusRtu = 1,
        ModbusAscii = 2,
        S7 = 3
    }
}
