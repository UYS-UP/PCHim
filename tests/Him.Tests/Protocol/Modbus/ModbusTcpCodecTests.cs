using Him.Protocol.Modbus;
using Him.Protocol.Modbus.Protocol;
using NUnit.Framework;

namespace Him.Tests.Protocol.Modbus;

[TestFixture]
public class ModbusTcpCodecTests
{
    [Test]
    public void BuildReadRequestAdu_Produces_Valid_Mbap_Frame()
    {
        var pdu = ModbusTcpCodec.BuildReadRequestPdu(ModbusTcpCodec.FUNCTION_READ_HOLDING_REGISTERS, 0x0001, 0x0002);
        var adu = ModbusTcpCodec.BuildRequestAdu(0x1234, 0x01, pdu);

        Assert.That(adu, Is.EqualTo(new byte[]
        {
            0x12, 0x34, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x01, 0x00, 0x02
        }));
    }

    [Test]
    public void BuildWriteMultipleCoilsPdu_Packs_Bits_Lsb_First()
    {
        var pdu = ModbusTcpCodec.BuildWriteMultipleCoilsPdu(0x0010, new[] { true, true, false, true, true });

        Assert.That(pdu, Is.EqualTo(new byte[]
        {
            0x0F, 0x00, 0x10, 0x00, 0x05, 0x01, 0x1B
        }));
    }

    [Test]
    public void BuildWriteMultipleRegistersPdu_Writes_BigEndian_Values()
    {
        var pdu = ModbusTcpCodec.BuildWriteMultipleRegistersPdu(0x0020, new ushort[] { 0x1234, 0xABCD });

        Assert.That(pdu, Is.EqualTo(new byte[]
        {
            0x10, 0x00, 0x20, 0x00, 0x02, 0x04, 0x12, 0x34, 0xAB, 0xCD
        }));
    }

    [Test]
    public void ValidateNormalResponse_Checks_Function_Code_And_Shape()
    {
        var readRequest = ModbusTcpCodec.BuildReadRequestPdu(ModbusTcpCodec.FUNCTION_READ_HOLDING_REGISTERS, 0, 2);
        var readResponse = new byte[] { 0x03, 0x04, 0x00, 0x01, 0x00, 0x02 };
        var badReadResponse = new byte[] { 0x03, 0x02, 0x00, 0x01 };

        var writeRequest = ModbusTcpCodec.BuildWriteSingleRegisterPdu(5, 0x1234);
        var writeResponse = new byte[] { 0x06, 0x00, 0x05, 0x12, 0x34 };
        var badWriteResponse = new byte[] { 0x06, 0x00, 0x05, 0x12, 0x35 };

        Assert.That(ModbusTcpCodec.ValidateNormalResponse(readRequest, readResponse), Is.True);
        Assert.That(ModbusTcpCodec.ValidateNormalResponse(readRequest, badReadResponse), Is.False);
        Assert.That(ModbusTcpCodec.ValidateNormalResponse(writeRequest, writeResponse), Is.True);
        Assert.That(ModbusTcpCodec.ValidateNormalResponse(writeRequest, badWriteResponse), Is.False);
    }

    [Test]
    public void MapDeviceException_Maps_Known_And_Unknown_Codes()
    {
        Assert.That(ModbusTcpCodec.MapDeviceException(1), Is.EqualTo(ModbusDeviceError.IllegalFunction));
        Assert.That(ModbusTcpCodec.MapDeviceException(2), Is.EqualTo(ModbusDeviceError.IllegalDataAddress));
        Assert.That(ModbusTcpCodec.MapDeviceException(6), Is.EqualTo(ModbusDeviceError.ServerDeviceBusy));
        Assert.That(ModbusTcpCodec.MapDeviceException(99), Is.EqualTo(ModbusDeviceError.Unknown));
    }

    [Test]
    public void BuildReadBackRequestPdu_Uses_Correct_Read_Function()
    {
        var coilWrite = ModbusTcpCodec.BuildWriteSingleCoilPdu(3, true);
        var registerWrite = ModbusTcpCodec.BuildWriteSingleRegisterPdu(5, 0x1234);
        var coilsWrite = ModbusTcpCodec.BuildWriteMultipleCoilsPdu(8, new[] { true, false, true });
        var registersWrite = ModbusTcpCodec.BuildWriteMultipleRegistersPdu(20, new ushort[] { 1, 2, 3 });

        Assert.That(ModbusTcpCodec.BuildReadBackRequestPdu(coilWrite), Is.EqualTo(new byte[] { 0x01, 0x00, 0x03, 0x00, 0x01 }));
        Assert.That(ModbusTcpCodec.BuildReadBackRequestPdu(registerWrite), Is.EqualTo(new byte[] { 0x03, 0x00, 0x05, 0x00, 0x01 }));
        Assert.That(ModbusTcpCodec.BuildReadBackRequestPdu(coilsWrite), Is.EqualTo(new byte[] { 0x01, 0x00, 0x08, 0x00, 0x03 }));
        Assert.That(ModbusTcpCodec.BuildReadBackRequestPdu(registersWrite), Is.EqualTo(new byte[] { 0x03, 0x00, 0x14, 0x00, 0x03 }));
    }

    [Test]
    public void VerifyReadBack_Detects_Match_And_Mismatch()
    {
        var registerWrite = ModbusTcpCodec.BuildWriteSingleRegisterPdu(5, 0x1234);
        var matchedRegisterResponse = new byte[] { 0x03, 0x02, 0x12, 0x34 };
        var mismatchRegisterResponse = new byte[] { 0x03, 0x02, 0x12, 0x35 };

        var matchResult = ModbusTcpCodec.VerifyReadBack(registerWrite, matchedRegisterResponse, out _);
        var mismatchResult = ModbusTcpCodec.VerifyReadBack(registerWrite, mismatchRegisterResponse, out var mismatchMessage);

        Assert.That(matchResult, Is.EqualTo(WriteReadBackResult.Matched));
        Assert.That(mismatchResult, Is.EqualTo(WriteReadBackResult.Mismatch));
        Assert.That(mismatchMessage, Does.Contain("回读不一致"));

        var coilsWrite = ModbusTcpCodec.BuildWriteMultipleCoilsPdu(8, new[] { true, false, true });
        var matchedCoilsResponse = new byte[] { 0x01, 0x01, 0x05 };
        var mismatchCoilsResponse = new byte[] { 0x01, 0x01, 0x07 };

        Assert.That(ModbusTcpCodec.VerifyReadBack(coilsWrite, matchedCoilsResponse, out _), Is.EqualTo(WriteReadBackResult.Matched));
        Assert.That(ModbusTcpCodec.VerifyReadBack(coilsWrite, mismatchCoilsResponse, out _), Is.EqualTo(WriteReadBackResult.Mismatch));
    }

    [Test]
    public void TryParseBits_And_Registers_Validate_ByteCount()
    {
        var bitsPdu = new byte[] { 0x01, 0x01, 0x05 };
        var registersPdu = new byte[] { 0x03, 0x04, 0x00, 0x0A, 0x00, 0x0B };

        Assert.That(ModbusTcpCodec.TryParseBits(bitsPdu, 3, out var bits), Is.True);
        Assert.That(bits, Is.EqualTo(new[] { true, false, true }));

        Assert.That(ModbusTcpCodec.TryParseRegisters(registersPdu, 2, out var registers), Is.True);
        Assert.That(registers, Is.EqualTo(new ushort[] { 10, 11 }));

        Assert.That(ModbusTcpCodec.TryParseRegisters(registersPdu, 3, out _), Is.False);
    }
}
