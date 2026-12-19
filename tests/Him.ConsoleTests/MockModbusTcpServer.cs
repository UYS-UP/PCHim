using System.Net;
using System.Net.Sockets;
using Him.Core.Buffers;

namespace Him.ConsoleTests;

internal sealed class MockModbusTcpServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptTask;
    private readonly MockModbusSlave _slave = new();

    public MockModbusTcpServer(IPAddress address, int port)
    {
        _listener = new TcpListener(address, port);
        _listener.Start();
        _acceptTask = Task.Run(AcceptLoopAsync);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            await _acceptTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (SocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        _cts.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            using var stream = client.GetStream();
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var header = await ReadExactAsync(stream, 7, _cts.Token).ConfigureAwait(false);
                    if (header == null)
                    {
                        break;
                    }

                    var transactionId = (ushort)((header[0] << 8) | header[1]);
                    var length = (header[4] << 8) | header[5];
                    var unitId = header[6];
                    var pduLength = length - 1;
                    if (pduLength < 1)
                    {
                        break;
                    }

                    var pdu = await ReadExactAsync(stream, pduLength, _cts.Token).ConfigureAwait(false);
                    if (pdu == null)
                    {
                        break;
                    }

                    var responsePdu = _slave.Handle(unitId, pdu);
                    var responseAdu = BuildResponseAdu(transactionId, unitId, responsePdu);
                    await stream.WriteAsync(responseAdu, _cts.Token).ConfigureAwait(false);
                }
            }
            catch (IOException)
            {
            }
            catch (OperationCanceledException)
            {
            }
            catch (SocketException)
            {
            }
        }
    }

    private static async Task<byte[]?> ReadExactAsync(NetworkStream stream, int length, CancellationToken cancellationToken)
    {
        var buffer = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, length - offset), cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                return null;
            }

            offset += read;
        }

        return buffer;
    }

    private static byte[] BuildResponseAdu(ushort transactionId, byte unitId, byte[] pdu)
    {
        var buffer = new ByteBuffer(7 + pdu.Length);
        buffer.WriteUInt16BigEndian(transactionId);
        buffer.WriteUInt16BigEndian(0);
        buffer.WriteUInt16BigEndian((ushort)(pdu.Length + 1));
        buffer.WriteByte(unitId);
        buffer.Write(pdu);
        return buffer.ToArray();
    }
}

internal sealed class MockModbusSlave
{
    private readonly object _sync = new();
    private readonly Dictionary<(byte UnitId, ushort Address), bool> _coils = new();
    private readonly Dictionary<(byte UnitId, ushort Address), ushort> _holdingRegisters = new();

    public byte[] Handle(byte unitId, byte[] pdu)
    {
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
                    var byteCount = (quantity + 7) / 8;
                    var data = new byte[byteCount];
                    for (var i = 0; i < quantity; i++)
                    {
                        var address = (ushort)(startAddress + i);
                        var value = functionCode == 0x01
                            ? _coils.TryGetValue((unitId, address), out var coil) && coil
                            : (address + unitId) % 2 == 1;
                        if (value)
                        {
                            data[i / 8] |= (byte)(1 << (i % 8));
                        }
                    }

                    var buffer = new ByteBuffer(2 + byteCount);
                    buffer.WriteByte(functionCode);
                    buffer.WriteByte((byte)byteCount);
                    buffer.Write(data);
                    return buffer.ToArray();
                }
                case 0x03:
                case 0x04:
                {
                    var startAddress = ReadUInt16(pdu, 1);
                    var quantity = ReadUInt16(pdu, 3);
                    var buffer = new ByteBuffer(2 + quantity * 2);
                    buffer.WriteByte(functionCode);
                    buffer.WriteByte((byte)(quantity * 2));
                    for (var i = 0; i < quantity; i++)
                    {
                        var address = (ushort)(startAddress + i);
                        ushort value;
                        if (functionCode == 0x03)
                        {
                            value = _holdingRegisters.TryGetValue((unitId, address), out var register) ? register : (ushort)0;
                        }
                        else
                        {
                            value = unchecked((ushort)(address + unitId * 100));
                        }

                        buffer.WriteUInt16BigEndian(value);
                    }

                    return buffer.ToArray();
                }
                case 0x05:
                {
                    var address = ReadUInt16(pdu, 1);
                    var value = ReadUInt16(pdu, 3);
                    if (value != 0xFF00 && value != 0x0000)
                    {
                        return BuildException(functionCode, 3);
                    }

                    _coils[(unitId, address)] = value == 0xFF00;
                    return pdu.ToArray();
                }
                case 0x06:
                {
                    _holdingRegisters[(unitId, ReadUInt16(pdu, 1))] = ReadUInt16(pdu, 3);
                    return pdu.ToArray();
                }
                case 0x0F:
                {
                    var startAddress = ReadUInt16(pdu, 1);
                    var quantity = ReadUInt16(pdu, 3);
                    for (var i = 0; i < quantity; i++)
                    {
                        var address = (ushort)(startAddress + i);
                        _coils[(unitId, address)] = (pdu[6 + i / 8] & (1 << (i % 8))) != 0;
                    }

                    var buffer = new ByteBuffer(5);
                    buffer.WriteByte(0x0F);
                    buffer.WriteUInt16BigEndian(startAddress);
                    buffer.WriteUInt16BigEndian(quantity);
                    return buffer.ToArray();
                }
                case 0x10:
                {
                    var startAddress = ReadUInt16(pdu, 1);
                    var quantity = ReadUInt16(pdu, 3);
                    for (var i = 0; i < quantity; i++)
                    {
                        _holdingRegisters[(unitId, (ushort)(startAddress + i))] = ReadUInt16(pdu, 6 + i * 2);
                    }

                    var buffer = new ByteBuffer(5);
                    buffer.WriteByte(0x10);
                    buffer.WriteUInt16BigEndian(startAddress);
                    buffer.WriteUInt16BigEndian(quantity);
                    return buffer.ToArray();
                }
                default:
                    return BuildException(functionCode, 1);
            }
        }
    }

    private static byte[] BuildException(byte functionCode, byte exceptionCode)
    {
        return new[] { (byte)(functionCode | 0x80), exceptionCode };
    }

    private static ushort ReadUInt16(byte[] buffer, int offset)
    {
        return (ushort)((buffer[offset] << 8) | buffer[offset + 1]);
    }
}
