using System.Text;
using Him.Core.Buffers;
using Him.S7;

namespace Him.Tests.S7;

internal sealed class FakeS7Slave
{
    private readonly object _sync = new();
    private readonly byte[] _db1 = new byte[60];

    public FakeS7Slave()
    {
        InitializeDb1();
    }

    public bool SendCotpConfirm { get; set; } = true;

    public bool SendInvalidCotpConfirm { get; set; }

    public bool SendSetupResponse { get; set; } = true;

    public byte SetupErrorClass { get; set; }

    public byte SetupErrorCode { get; set; }

    public int NegotiatedPduSize { get; set; } = 960;

    public bool DropNextRead { get; set; }

    public bool CorruptReadBack { get; set; }

    public int CotpRequestCount { get; private set; }

    public int SetupRequestCount { get; private set; }

    public int ReadRequestCount { get; private set; }

    public int WriteRequestCount { get; private set; }

    public Task<byte[]?> HandleAsync(byte[] requestFrame, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            var payload = new byte[requestFrame.Length - 4];
            Array.Copy(requestFrame, 4, payload, 0, payload.Length);
            var pduType = payload[1];
            if (pduType == 0xE0)
            {
                CotpRequestCount++;
                if (!SendCotpConfirm)
                {
                    return Task.FromResult<byte[]?>(null);
                }

                var cc = SendInvalidCotpConfirm
                    ? new byte[] { 0x06, 0xCC, 0x00, 0x01, 0x00, 0x01, 0x00 }
                    : new byte[] { 0x06, 0xD0, 0x00, 0x01, 0x00, 0x01, 0x00 };
                return Task.FromResult<byte[]?>(BuildTpkt(cc));
            }

            if (pduType != 0xF0 || payload[0] < 2)
            {
                return Task.FromResult<byte[]?>(null);
            }

            var s7Offset = 1 + payload[0];
            var pdu = new byte[payload.Length - s7Offset];
            Array.Copy(payload, s7Offset, pdu, 0, pdu.Length);
            return Task.FromResult(HandleS7Pdu(pdu));
        }
    }

    private byte[]? HandleS7Pdu(byte[] pdu)
    {
        var pduReference = ReadUInt16(pdu, 4);
        var parameterLength = ReadUInt16(pdu, 6);
        var dataLength = ReadUInt16(pdu, 8);
        var parameters = new byte[parameterLength];
        Array.Copy(pdu, 10, parameters, 0, parameterLength);
        var data = new byte[dataLength];
        Array.Copy(pdu, 10 + parameterLength, data, 0, dataLength);
        var function = parameters[0];

        if (function == 0xF0)
        {
            SetupRequestCount++;
            if (!SendSetupResponse)
            {
                return null;
            }

            if (SetupErrorClass != 0 || SetupErrorCode != 0)
            {
                return BuildAckData(pduReference, Array.Empty<byte>(), Array.Empty<byte>(), SetupErrorClass, SetupErrorCode);
            }

            var responseParameters = new byte[8];
            responseParameters[0] = 0xF0;
            responseParameters[2] = 0;
            responseParameters[3] = 1;
            responseParameters[4] = 0;
            responseParameters[5] = 1;
            responseParameters[6] = (byte)(NegotiatedPduSize >> 8);
            responseParameters[7] = (byte)NegotiatedPduSize;
            return BuildAckData(pduReference, responseParameters, Array.Empty<byte>());
        }

        if (function == 0x04)
        {
            ReadRequestCount++;
            if (DropNextRead)
            {
                DropNextRead = false;
                return null;
            }

            var itemCount = parameters[1];
            var responseData = new ByteBuffer();
            for (var i = 0; i < itemCount; i++)
            {
                var itemOffset = 2 + i * 12;
                var transportSize = parameters[itemOffset + 3];
                var length = ReadUInt16(parameters, itemOffset + 4);
                var dbNumber = ReadUInt16(parameters, itemOffset + 6);
                var area = parameters[itemOffset + 8];
                var addressBits = (parameters[itemOffset + 9] << 16) |
                                  (parameters[itemOffset + 10] << 8) |
                                  parameters[itemOffset + 11];
                var byteOffset = addressBits >> 3;
                var bitOffset = addressBits & 0x07;

                if (area != (byte)S7Area.DataBlock || dbNumber != 1 ||
                    (transportSize == 0x01 ? byteOffset >= _db1.Length : byteOffset + length > _db1.Length))
                {
                    responseData.WriteByte(0x0A);
                    responseData.WriteByte(0x00);
                    responseData.WriteUInt16BigEndian(0);
                    continue;
                }

                if (transportSize == 0x01)
                {
                    var value = (byte)((_db1[byteOffset] >> bitOffset) & 0x01);
                    responseData.WriteByte(0xFF);
                    responseData.WriteByte(0x03);
                    responseData.WriteUInt16BigEndian(1);
                    responseData.WriteByte(value);
                    responseData.WriteByte(0x00);
                }
                else
                {
                    responseData.WriteByte(0xFF);
                    responseData.WriteByte(0x04);
                    responseData.WriteUInt16BigEndian((ushort)(length * 8));
                    for (var j = 0; j < length; j++)
                    {
                        var value = _db1[byteOffset + j];
                        if (CorruptReadBack && i == 0 && j == 0)
                        {
                            value ^= 0xFF;
                        }

                        responseData.WriteByte(value);
                    }

                    if ((length & 1) != 0)
                    {
                        responseData.WriteByte(0x00);
                    }
                }
            }

            var responseParameters = new[] { (byte)0x04, (byte)itemCount };
            return BuildAckData(pduReference, responseParameters, responseData.ToArray());
        }

        if (function == 0x05)
        {
            WriteRequestCount++;
            var itemCount = parameters[1];
            var returnCodes = new byte[itemCount];
            var dataOffset = 0;
            for (var i = 0; i < itemCount; i++)
            {
                var itemOffset = 2 + i * 12;
                var transportSize = parameters[itemOffset + 3];
                var length = ReadUInt16(parameters, itemOffset + 4);
                var dbNumber = ReadUInt16(parameters, itemOffset + 6);
                var area = parameters[itemOffset + 8];
                var addressBits = (parameters[itemOffset + 9] << 16) |
                                  (parameters[itemOffset + 10] << 8) |
                                  parameters[itemOffset + 11];
                var byteOffset = addressBits >> 3;
                var bitOffset = addressBits & 0x07;

                if (dataOffset + 4 > data.Length)
                {
                    returnCodes[i] = 0x05;
                    continue;
                }

                var dataTransportSize = data[dataOffset + 1];
                var dataLengthBits = ReadUInt16(data, dataOffset + 2);
                dataOffset += 4;
                var byteLength = dataTransportSize == 0x03 ? 1 : dataLengthBits / 8;
                if (dataOffset + byteLength > data.Length)
                {
                    returnCodes[i] = 0x05;
                    break;
                }

                if (area != (byte)S7Area.DataBlock || dbNumber != 1 ||
                    (transportSize == 0x01 ? byteOffset >= _db1.Length : byteOffset + length > _db1.Length))
                {
                    returnCodes[i] = 0x0A;
                }
                else if (transportSize == 0x01)
                {
                    var bit = (data[dataOffset] & 0x01) << bitOffset;
                    _db1[byteOffset] = (byte)((_db1[byteOffset] & ~(1 << bitOffset)) | bit);
                    returnCodes[i] = 0xFF;
                }
                else
                {
                    for (var j = 0; j < byteLength; j++)
                    {
                        _db1[byteOffset + j] = data[dataOffset + j];
                    }

                    returnCodes[i] = 0xFF;
                }

                dataOffset += byteLength;
                if (i < itemCount - 1 && (byteLength & 1) != 0)
                {
                    dataOffset++;
                }
            }

            var responseParameters = new[] { (byte)0x05, (byte)itemCount };
            return BuildAckData(pduReference, responseParameters, returnCodes);
        }

        return BuildAckData(pduReference, Array.Empty<byte>(), Array.Empty<byte>(), 0x84, 0x01);
    }

    private void InitializeDb1()
    {
        _db1[0] = 0x03;
        WriteUInt16BigEndian(_db1, 2, 125);
        WriteUInt16BigEndian(_db1, 4, 2);
        WriteInt32BigEndian(_db1, 6, 35680);
        WriteSingleBigEndian(_db1, 10, 68.5f);
        WriteSingleBigEndian(_db1, 14, 1.25f);
        WriteSingleBigEndian(_db1, 18, 12.8f);
        WriteSingleBigEndian(_db1, 22, 75.0f);
        WriteSingleBigEndian(_db1, 26, 70.0f);
        _db1[30] = 20;
        var batchNo = Encoding.ASCII.GetBytes("B20261218-01");
        _db1[31] = (byte)batchNo.Length;
        Array.Copy(batchNo, 0, _db1, 32, batchNo.Length);
        WriteInt32BigEndian(_db1, 52, 5000);
        WriteInt32BigEndian(_db1, 56, 5400000);
    }

    private static byte[] BuildAckData(
        ushort pduReference,
        byte[] parameters,
        byte[] data,
        byte errorClass = 0,
        byte errorCode = 0)
    {
        var buffer = new ByteBuffer(12 + parameters.Length + data.Length);
        buffer.WriteByte(0x32);
        buffer.WriteByte(0x03);
        buffer.WriteUInt16BigEndian(0);
        buffer.WriteUInt16BigEndian(pduReference);
        buffer.WriteUInt16BigEndian((ushort)parameters.Length);
        buffer.WriteUInt16BigEndian((ushort)data.Length);
        buffer.WriteByte(errorClass);
        buffer.WriteByte(errorCode);
        buffer.Write(parameters);
        buffer.Write(data);

        var pdu = buffer.ToArray();
        var cotp = new ByteBuffer(3 + pdu.Length);
        cotp.WriteByte(0x02);
        cotp.WriteByte(0xF0);
        cotp.WriteByte(0x80);
        cotp.Write(pdu);
        return BuildTpkt(cotp.ToArray());
    }

    private static byte[] BuildTpkt(byte[] payload)
    {
        var buffer = new ByteBuffer(4 + payload.Length);
        buffer.WriteByte(0x03);
        buffer.WriteByte(0x00);
        buffer.WriteUInt16BigEndian((ushort)(4 + payload.Length));
        buffer.Write(payload);
        return buffer.ToArray();
    }

    private static ushort ReadUInt16(byte[] data, int offset)
    {
        return (ushort)((data[offset] << 8) | data[offset + 1]);
    }

    private static void WriteUInt16BigEndian(byte[] data, int offset, ushort value)
    {
        data[offset] = (byte)(value >> 8);
        data[offset + 1] = (byte)value;
    }

    private static void WriteInt32BigEndian(byte[] data, int offset, int value)
    {
        data[offset] = (byte)(value >> 24);
        data[offset + 1] = (byte)(value >> 16);
        data[offset + 2] = (byte)(value >> 8);
        data[offset + 3] = (byte)value;
    }

    private static void WriteSingleBigEndian(byte[] data, int offset, float value)
    {
        WriteInt32BigEndian(data, offset, BitConverter.SingleToInt32Bits(value));
    }
}
