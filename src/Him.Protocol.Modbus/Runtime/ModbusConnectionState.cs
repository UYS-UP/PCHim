namespace Him.Protocol.Modbus
{
    public enum ModbusConnectionState : byte
    {
        Disconnected = 0,
        Connecting = 1,
        Connected = 2,
        Disconnecting = 3,
        Faulted = 4,
        Reconnecting = 5
    }
}
