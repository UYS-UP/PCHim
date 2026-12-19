using Him.Core.Buffers;

namespace Him.Tests;

internal sealed class FakeModbusSlave
{
    private readonly object _sync = new();
    private readonly Dictionary<(byte UnitId, ushort Address), bool> _coils = new();
    private readonly Dictionary<(byte UnitId, ushort Address), ushort> _holdingRegisters = new();

    public Task<byte[]?> HandleAsync(FakeModbusRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pdu = request.Pdu;
        var functionCode = pdu[0];

        lock (_sync)
        {
            switch (functionCode)
            {
                case 0x01:
                case 0x02:
                {
                    var startAddress = ReadUInt16(pdu, 1);
                    var quantity = ReadUInt16(pdu, 3);
                    var bits = new bool[quantity];
                    for (var i = 0; i < quantity; i++)
                    {
                        var address = (ushort)(startAddress + i);
                        bits[i] = functionCode == 0x01
                            ? _coils.TryGetValue((request.UnitId, address), out var value) && value
                            : (address + request.UnitId) % 2 == 1;
                    }

                    return Task.FromResult<byte[]?>(BuildReadBitsResponse(functionCode, bits));
                }
                case 0x03:
                case 0x04:
                {
                    var startAddress = ReadUInt16(pdu, 1);
                    var quantity = ReadUInt16(pdu, 3);
                    var registers = new ushort[quantity];
                    for (var i = 0; i < quantity; i++)
                    {
                        var address = (ushort)(startAddress + i);
                        if (functionCode == 0x03)
                        {
                            registers[i] = _holdingRegisters.TryGetValue((request.UnitId, address), out var value) ? value : (ushort)0;
                        }
                        else
                        {
                            registers[i] = unchecked((ushort)(address + request.UnitId * 100));
                        }
                    }

                    return Task.FromResult<byte[]?>(BuildReadRegistersResponse(functionCode, registers));
                }
                case 0x05:
                {
                    var address = ReadUInt16(pdu, 1);
                    var value = ReadUInt16(pdu, 3);
                    if (value != 0xFF00 && value != 0x0000)
                    {
                        return Task.FromResult<byte[]?>(BuildExceptionResponse(functionCode, 3));
                    }

                    _coils[(request.UnitId, address)] = value == 0xFF00;
                    return Task.FromResult<byte[]?>(Copy(pdu));
                }
                case 0x06:
                {
                    var address = ReadUInt16(pdu, 1);
                    var value = ReadUInt16(pdu, 3);
                    _holdingRegisters[(request.UnitId, address)] = value;
                    return Task.FromResult<byte[]?>(Copy(pdu));
                }
                case 0x0F:
                {
                    var startAddress = ReadUInt16(pdu, 1);
                    var quantity = ReadUInt16(pdu, 3);
                    for (var i = 0; i < quantity; i++)
                    {
                        var address = (ushort)(startAddress + i);
                        var value = (pdu[6 + i / 8] & (1 << (i % 8))) != 0;
                        _coils[(request.UnitId, address)] = value;
                    }

                    return Task.FromResult<byte[]?>(BuildWriteMultipleCoilsResponse(startAddress, quantity));
                }
                case 0x10:
                {
                    var startAddress = ReadUInt16(pdu, 1);
                    var quantity = ReadUInt16(pdu, 3);
                    for (var i = 0; i < quantity; i++)
                    {
                        var address = (ushort)(startAddress + i);
                        _holdingRegisters[(request.UnitId, address)] = ReadUInt16(pdu, 6 + i * 2);
                    }

                    return Task.FromResult<byte[]?>(BuildWriteMultipleRegistersResponse(startAddress, quantity));
                }
                default:
                    return Task.FromResult<byte[]?>(BuildExceptionResponse(functionCode, 1));
            }
        }
    }

    public static byte[] BuildExceptionResponse(byte functionCode, byte exceptionCode)
    {
        return new[] { (byte)(functionCode | 0x80), exceptionCode };
    }

    private static ushort ReadUInt16(byte[] buffer, int offset)
    {
        return (ushort)((buffer[offset] << 8) | buffer[offset + 1]);
    }

    private static byte[] Copy(byte[] source)
    {
        var copy = new byte[source.Length];
        Array.Copy(source, copy, source.Length);
        return copy;
    }

    private static byte[] BuildReadBitsResponse(byte functionCode, bool[] bits)
    {
        var byteCount = (bits.Length + 7) / 8;
        var buffer = new ByteBuffer(2 + byteCount);
        buffer.WriteByte(functionCode);
        buffer.WriteByte((byte)byteCount);
        var data = new byte[byteCount];
        for (var i = 0; i < bits.Length; i++)
        {
            if (bits[i])
            {
                data[i / 8] |= (byte)(1 << (i % 8));
            }
        }

        buffer.Write(data);
        return buffer.ToArray();
    }

    private static byte[] BuildReadRegistersResponse(byte functionCode, ushort[] registers)
    {
        var buffer = new ByteBuffer(2 + registers.Length * 2);
        buffer.WriteByte(functionCode);
        buffer.WriteByte((byte)(registers.Length * 2));
        foreach (var register in registers)
        {
            buffer.WriteUInt16BigEndian(register);
        }

        return buffer.ToArray();
    }

    private static byte[] BuildWriteMultipleCoilsResponse(ushort startAddress, ushort quantity)
    {
        var buffer = new ByteBuffer(5);
        buffer.WriteByte(0x0F);
        buffer.WriteUInt16BigEndian(startAddress);
        buffer.WriteUInt16BigEndian(quantity);
        return buffer.ToArray();
    }

    private static byte[] BuildWriteMultipleRegistersResponse(ushort startAddress, ushort quantity)
    {
        var buffer = new ByteBuffer(5);
        buffer.WriteByte(0x10);
        buffer.WriteUInt16BigEndian(startAddress);
        buffer.WriteUInt16BigEndian(quantity);
        return buffer.ToArray();
    }
}
