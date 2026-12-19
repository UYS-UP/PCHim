using System.Net;
using System.Net.Sockets;

namespace Him.Tests.Monitoring;

internal sealed class FakeModbusTcpServer : IAsyncDisposable
{
    private readonly object _sync = new object();
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptTask;
    private readonly Dictionary<(byte UnitId, ushort Address), ushort> _holdingRegisters =
        new Dictionary<(byte UnitId, ushort Address), ushort>();

    public FakeModbusTcpServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptTask = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }

    public Func<byte, ushort, ushort> RegisterProvider { get; set; } = (_, address) => (ushort)(100 + address);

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

                    var responsePdu = HandlePdu(unitId, pdu);
                    var response = BuildResponse(transactionId, unitId, responsePdu);
                    await stream.WriteAsync(response, _cts.Token).ConfigureAwait(false);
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

    public ushort GetHoldingRegister(byte unitId, ushort address)
    {
        lock (_sync)
        {
            return _holdingRegisters.TryGetValue((unitId, address), out var value)
                ? value
                : RegisterProvider(unitId, address);
        }
    }

    private byte[] HandlePdu(byte unitId, byte[] pdu)
    {
        var function = pdu[0];
        lock (_sync)
        {
            if (function == 0x03 || function == 0x04)
            {
                var startAddress = (ushort)((pdu[1] << 8) | pdu[2]);
                var quantity = (ushort)((pdu[3] << 8) | pdu[4]);
                var response = new byte[2 + quantity * 2];
                response[0] = function;
                response[1] = (byte)(quantity * 2);
                for (var i = 0; i < quantity; i++)
                {
                    var address = (ushort)(startAddress + i);
                    var value = function == 0x03 && _holdingRegisters.TryGetValue((unitId, address), out var stored)
                        ? stored
                        : RegisterProvider(unitId, address);
                    response[2 + i * 2] = (byte)(value >> 8);
                    response[3 + i * 2] = (byte)value;
                }

                return response;
            }

            if (function == 0x06)
            {
                var address = (ushort)((pdu[1] << 8) | pdu[2]);
                var value = (ushort)((pdu[3] << 8) | pdu[4]);
                _holdingRegisters[(unitId, address)] = value;
                return (byte[])pdu.Clone();
            }

            if (function == 0x10)
            {
                var startAddress = (ushort)((pdu[1] << 8) | pdu[2]);
                var quantity = (ushort)((pdu[3] << 8) | pdu[4]);
                for (var i = 0; i < quantity; i++)
                {
                    var value = (ushort)((pdu[6 + i * 2] << 8) | pdu[7 + i * 2]);
                    _holdingRegisters[(unitId, (ushort)(startAddress + i))] = value;
                }

                return new[]
                {
                    function,
                    pdu[1],
                    pdu[2],
                    pdu[3],
                    pdu[4]
                };
            }

            return new[] { (byte)(function | 0x80), (byte)1 };
        }
    }

    private static byte[] BuildResponse(ushort transactionId, byte unitId, byte[] pdu)
    {
        var response = new byte[7 + pdu.Length];
        response[0] = (byte)(transactionId >> 8);
        response[1] = (byte)transactionId;
        response[4] = (byte)((pdu.Length + 1) >> 8);
        response[5] = (byte)(pdu.Length + 1);
        response[6] = unitId;
        Array.Copy(pdu, 0, response, 7, pdu.Length);
        return response;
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
}
