using System.IO.Ports;
using System.Text;
using Him.Protocol.Modbus;

namespace Him.ConsoleTests;

internal sealed class MockSerialModbusSlave : IAsyncDisposable
{
    private readonly SerialPort _port;
    private readonly ModbusFrameMode _mode;
    private readonly MockModbusSlave _slave = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loopTask;

    public MockSerialModbusSlave(string portName, SerialPortConfig clientConfig, ModbusFrameMode mode)
    {
        _mode = mode;
        _port = new SerialPort(
            portName,
            clientConfig.BaudRate,
            clientConfig.Parity,
            clientConfig.DataBits,
            clientConfig.StopBits)
        {
            Handshake = clientConfig.Handshake,
            ReadTimeout = 20,
            WriteTimeout = 1000,
            ReadBufferSize = 4096,
            WriteBufferSize = 2048
        };

        _port.Open();
        if (clientConfig.Handshake != Handshake.RequestToSend &&
            clientConfig.Handshake != Handshake.RequestToSendXOnXOff)
        {
            _port.RtsEnable = clientConfig.RtsEnable;
        }

        _port.DiscardInBuffer();
        _port.DiscardOutBuffer();
        _loopTask = Task.Run(Loop);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try
        {
            await _loopTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (TimeoutException)
        {
        }

        _cts.Dispose();

        try
        {
            _port.Close();
        }
        catch
        {
        }

        try
        {
            _port.Dispose();
        }
        catch
        {
        }
    }

    private void Loop()
    {
        var buffer = new List<byte>();
        var chunk = new byte[256];

        while (!_cts.IsCancellationRequested)
        {
            int read;
            try
            {
                read = _port.Read(chunk, 0, chunk.Length);
            }
            catch (TimeoutException)
            {
                continue;
            }
            catch (Exception)
            {
                break;
            }

            for (var i = 0; i < read; i++)
            {
                buffer.Add(chunk[i]);
            }

            if (_mode == ModbusFrameMode.Rtu)
            {
                ProcessRtu(buffer);
            }
            else
            {
                ProcessAscii(buffer);
            }
        }
    }

    private void ProcessRtu(List<byte> buffer)
    {
        while (buffer.Count >= 2)
        {
            var functionCode = buffer[1];
            int expectedLength;

            if ((functionCode & 0x80) != 0)
            {
                expectedLength = 5;
            }
            else
            {
                switch (functionCode)
                {
                    case 0x0F:
                    case 0x10:
                        if (buffer.Count < 7)
                        {
                            return;
                        }

                        expectedLength = 9 + buffer[6];
                        break;
                    default:
                        expectedLength = 8;
                        break;
                }
            }

            if (buffer.Count < expectedLength)
            {
                return;
            }

            var frame = buffer.GetRange(0, expectedLength).ToArray();
            buffer.RemoveRange(0, expectedLength);

            if (!CheckRtuCrc(frame))
            {
                continue;
            }

            var unitId = frame[0];
            var pdu = new byte[frame.Length - 3];
            Array.Copy(frame, 1, pdu, 0, pdu.Length);
            var responsePdu = _slave.Handle(unitId, pdu);
            var responseFrame = BuildRtuResponse(unitId, responsePdu);

            try
            {
                _port.Write(responseFrame, 0, responseFrame.Length);
            }
            catch (Exception)
            {
                return;
            }
        }
    }

    private void ProcessAscii(List<byte> buffer)
    {
        while (true)
        {
            var colon = buffer.IndexOf((byte)':');
            if (colon < 0)
            {
                if (buffer.Count > 513)
                {
                    buffer.Clear();
                }

                return;
            }

            if (colon > 0)
            {
                buffer.RemoveRange(0, colon);
            }

            var crlfIndex = -1;
            for (var i = 1; i + 1 < buffer.Count; i++)
            {
                if (buffer[i] == 0x0D && buffer[i + 1] == 0x0A)
                {
                    crlfIndex = i;
                    break;
                }
            }

            if (crlfIndex < 0)
            {
                if (buffer.Count > 513)
                {
                    buffer.Clear();
                }

                return;
            }

            var hexLength = crlfIndex - 1;
            if (hexLength < 6 || hexLength > 510 || (hexLength & 1) != 0)
            {
                buffer.RemoveRange(0, crlfIndex + 2);
                continue;
            }

            var payload = new byte[hexLength / 2];
            for (var i = 0; i < payload.Length; i++)
            {
                if (!TryHexValue(buffer[1 + i * 2], out var high) ||
                    !TryHexValue(buffer[2 + i * 2], out var low))
                {
                    payload = Array.Empty<byte>();
                    break;
                }

                payload[i] = (byte)((high << 4) | low);
            }

            buffer.RemoveRange(0, crlfIndex + 2);
            if (payload.Length < 3 || !CheckAsciiLrc(payload))
            {
                continue;
            }

            var unitId = payload[0];
            var pdu = new byte[payload.Length - 2];
            Array.Copy(payload, 1, pdu, 0, pdu.Length);
            var responsePdu = _slave.Handle(unitId, pdu);
            var responseFrame = BuildAsciiResponse(unitId, responsePdu);

            try
            {
                _port.Write(responseFrame, 0, responseFrame.Length);
            }
            catch (Exception)
            {
                return;
            }
        }
    }

    private static byte[] BuildRtuResponse(byte unitId, byte[] pdu)
    {
        var frame = new byte[1 + pdu.Length + 2];
        frame[0] = unitId;
        Array.Copy(pdu, 0, frame, 1, pdu.Length);
        var crc = ComputeCrc16(frame.AsSpan(0, frame.Length - 2));
        frame[frame.Length - 2] = (byte)(crc & 0xFF);
        frame[frame.Length - 1] = (byte)(crc >> 8);
        return frame;
    }

    private static byte[] BuildAsciiResponse(byte unitId, byte[] pdu)
    {
        var payload = new byte[1 + pdu.Length + 1];
        payload[0] = unitId;
        Array.Copy(pdu, 0, payload, 1, pdu.Length);
        payload[payload.Length - 1] = ComputeLrc(payload.AsSpan(0, payload.Length - 1));

        const string hex = "0123456789ABCDEF";
        var builder = new StringBuilder(payload.Length * 2 + 3);
        builder.Append(':');
        foreach (var value in payload)
        {
            builder.Append(hex[value >> 4]);
            builder.Append(hex[value & 0x0F]);
        }

        builder.Append("\r\n");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    private static ushort ComputeCrc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        for (var i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (var bit = 0; bit < 8; bit++)
            {
                if ((crc & 0x0001) != 0)
                {
                    crc = (ushort)((crc >> 1) ^ 0xA001);
                }
                else
                {
                    crc >>= 1;
                }
            }
        }

        return crc;
    }

    private static byte ComputeLrc(ReadOnlySpan<byte> data)
    {
        var sum = 0;
        for (var i = 0; i < data.Length; i++)
        {
            sum += data[i];
        }

        return (byte)((256 - (sum & 0xFF)) & 0xFF);
    }

    private static bool CheckRtuCrc(byte[] frame)
    {
        var crc = ComputeCrc16(frame.AsSpan(0, frame.Length - 2));
        var expected = (ushort)(frame[frame.Length - 2] | (frame[frame.Length - 1] << 8));
        return crc == expected;
    }

    private static bool CheckAsciiLrc(byte[] payload)
    {
        var sum = 0;
        for (var i = 0; i < payload.Length; i++)
        {
            sum += payload[i];
        }

        return (sum & 0xFF) == 0;
    }

    private static bool TryHexValue(byte value, out int result)
    {
        if (value >= (byte)'0' && value <= (byte)'9')
        {
            result = value - (byte)'0';
            return true;
        }

        if (value >= (byte)'A' && value <= (byte)'F')
        {
            result = value - (byte)'A' + 10;
            return true;
        }

        if (value >= (byte)'a' && value <= (byte)'f')
        {
            result = value - (byte)'a' + 10;
            return true;
        }

        result = 0;
        return false;
    }
}
