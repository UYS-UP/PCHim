using System.Text;
using Him.Protocol.Modbus;
using Him.Protocol.Modbus.Protocol;

namespace Him.Tests;

internal static class SerialTestFrames
{
    public static void DecodeRtuRequest(byte[] adu, out byte unitId, out byte[] pdu)
    {
        if (adu.Length < 4 || !ModbusSerialChecksum.CheckRtuCrc(adu))
        {
            throw new InvalidOperationException("RTU 请求帧无效。");
        }

        unitId = adu[0];
        pdu = new byte[adu.Length - 3];
        Array.Copy(adu, 1, pdu, 0, pdu.Length);
    }

    public static byte[] BuildRtuResponse(byte unitId, byte[] pdu)
    {
        var frame = new byte[1 + pdu.Length + 2];
        frame[0] = unitId;
        Array.Copy(pdu, 0, frame, 1, pdu.Length);
        var crc = ModbusSerialChecksum.ComputeCrc16(frame.AsSpan(0, frame.Length - 2));
        frame[frame.Length - 2] = (byte)(crc & 0xFF);
        frame[frame.Length - 1] = (byte)(crc >> 8);
        return frame;
    }

    public static void DecodeAsciiRequest(byte[] adu, out byte unitId, out byte[] pdu)
    {
        if (adu.Length < 7 || adu[0] != (byte)':')
        {
            throw new InvalidOperationException("ASCII 请求帧无效。");
        }

        var hexLength = adu.Length - 3;
        var bytes = new byte[hexLength / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)((HexValue(adu[1 + i * 2]) << 4) | HexValue(adu[2 + i * 2]));
        }

        if (!ModbusSerialChecksum.CheckAsciiLrc(bytes))
        {
            throw new InvalidOperationException("ASCII 请求 LRC 无效。");
        }

        unitId = bytes[0];
        pdu = new byte[bytes.Length - 2];
        Array.Copy(bytes, 1, pdu, 0, pdu.Length);
    }

    public static byte[] BuildAsciiResponse(byte unitId, byte[] pdu, bool corruptLrc = false)
    {
        var payload = new byte[1 + pdu.Length + 1];
        payload[0] = unitId;
        Array.Copy(pdu, 0, payload, 1, pdu.Length);
        var lrc = ModbusSerialChecksum.ComputeLrc(payload.AsSpan(0, payload.Length - 1));
        if (corruptLrc)
        {
            lrc ^= 0xFF;
        }

        payload[payload.Length - 1] = lrc;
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

    public static Func<byte[], CancellationToken, Task<byte[]?>> CreateRtuSlaveHandler(FakeModbusSlave slave)
    {
        return async (requestAdu, cancellationToken) =>
        {
            DecodeRtuRequest(requestAdu, out var unitId, out var pdu);
            var request = new FakeModbusRequest(unitId, pdu);
            var responsePdu = await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
            return responsePdu == null ? null : BuildRtuResponse(unitId, responsePdu);
        };
    }

    public static Func<byte[], CancellationToken, Task<byte[]?>> CreateAsciiSlaveHandler(FakeModbusSlave slave)
    {
        return async (requestAdu, cancellationToken) =>
        {
            DecodeAsciiRequest(requestAdu, out var unitId, out var pdu);
            var request = new FakeModbusRequest(unitId, pdu);
            var responsePdu = await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
            return responsePdu == null ? null : BuildAsciiResponse(unitId, responsePdu);
        };
    }

    private static int HexValue(byte value)
    {
        if (value >= (byte)'0' && value <= (byte)'9')
        {
            return value - (byte)'0';
        }

        if (value >= (byte)'A' && value <= (byte)'F')
        {
            return value - (byte)'A' + 10;
        }

        if (value >= (byte)'a' && value <= (byte)'f')
        {
            return value - (byte)'a' + 10;
        }

        throw new InvalidOperationException($"非法十六进制字符: {value}");
    }
}
