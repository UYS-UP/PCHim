using Him.Protocol.Modbus;
using Him.Protocol.Modbus.Protocol;
using NUnit.Framework;

namespace Him.Tests.Protocol.Modbus;

[TestFixture]
public class ModbusSerialChecksumTests
{
    [Test]
    public void Crc16_Matches_Known_Modbus_Vector()
    {
        var request = new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x0A };

        Assert.That(ModbusSerialChecksum.ComputeCrc16(request), Is.EqualTo((ushort)0xCDC5));

        var frame = new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x0A, 0xC5, 0xCD };
        Assert.That(ModbusSerialChecksum.CheckRtuCrc(frame), Is.True);
        frame[7] ^= 0x01;
        Assert.That(ModbusSerialChecksum.CheckRtuCrc(frame), Is.False);
    }

    [Test]
    public void Lrc_Matches_Known_Modbus_Vector()
    {
        var payload = new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x0A };

        var lrc = ModbusSerialChecksum.ComputeLrc(payload);
        Assert.That(lrc, Is.EqualTo((byte)0xF2));

        var withLrc = new byte[payload.Length + 1];
        Array.Copy(payload, withLrc, payload.Length);
        withLrc[withLrc.Length - 1] = lrc;
        Assert.That(ModbusSerialChecksum.CheckAsciiLrc(withLrc), Is.True);
        withLrc[withLrc.Length - 1] ^= 0x01;
        Assert.That(ModbusSerialChecksum.CheckAsciiLrc(withLrc), Is.False);
    }
}

[TestFixture]
public class SerialConfigTests
{
    [Test]
    public void Valid_SerialConfig_Has_No_Errors_And_Supports_Rts_On_Off()
    {
        var rtsOff = new SerialPortConfig("COM10", rtsEnable: false);
        var rtsOn = new SerialPortConfig("COM10", rtsEnable: true);

        Assert.That(rtsOff.Validate(), Is.Empty);
        Assert.That(rtsOn.Validate(), Is.Empty);
        Assert.That(rtsOff.RtsEnable, Is.False);
        Assert.That(rtsOn.RtsEnable, Is.True);
        Assert.That(rtsOn.BaudRate, Is.EqualTo(SerialPortConfig.DEFAULT_BAUD_RATE));
    }

    [Test]
    public void SerialConfig_Validate_Rejects_Invalid_Values()
    {
        var config = new SerialPortConfig(
            "",
            baudRate: 0,
            dataBits: 9,
            stopBits: System.IO.Ports.StopBits.None,
            readSliceTimeout: TimeSpan.Zero,
            interFrameSilenceTimeout: TimeSpan.Zero,
            residualFrameTimeout: TimeSpan.Zero);

        var text = string.Join(" ", config.Validate());
        Assert.That(text, Does.Contain("PortName"));
        Assert.That(text, Does.Contain("BaudRate"));
        Assert.That(text, Does.Contain("DataBits"));
        Assert.That(text, Does.Contain("StopBits"));
        Assert.That(text, Does.Contain("ReadSliceTimeout"));
        Assert.That(text, Does.Contain("InterFrameSilenceTimeout"));
        Assert.That(text, Does.Contain("ResidualFrameTimeout"));
    }

    [Test]
    public void SerialConfig_Rejects_Manual_Rts_With_Rts_Handshake_And_Residual_Below_Silence()
    {
        var config = new SerialPortConfig(
            "COM10",
            handshake: System.IO.Ports.Handshake.RequestToSend,
            rtsEnable: true,
            interFrameSilenceTimeout: TimeSpan.FromMilliseconds(50),
            residualFrameTimeout: TimeSpan.FromMilliseconds(20));

        var text = string.Join(" ", config.Validate());
        Assert.That(text, Does.Contain("RtsEnable"));
        Assert.That(text, Does.Contain("ResidualFrameTimeout"));
    }

    [Test]
    public void Serial_ConnectionConfig_Validates_SerialPort_And_FrameMode()
    {
        var valid = new ModbusConnectionConfig(
            "serial-1",
            new SerialPortConfig("COM10"),
            ModbusFrameMode.Rtu,
            new[] { new ModbusDeviceConfig("dev-1", 1) });

        Assert.That(valid.Validate(), Is.Empty);
        Assert.That(valid.FrameMode, Is.EqualTo(ModbusFrameMode.Rtu));
        Assert.That(valid.SerialPort?.PortName, Is.EqualTo("COM10"));

        var invalidMode = new ModbusConnectionConfig(
            "serial-1",
            new SerialPortConfig("COM10"),
            ModbusFrameMode.Tcp,
            new[] { new ModbusDeviceConfig("dev-1", 1) });

        Assert.That(string.Join(" ", invalidMode.Validate()), Does.Contain("Host"));
    }
}
