using Him.S7;
using NUnit.Framework;

namespace Him.Tests.S7;

[TestFixture]
public class S7ConfigTests
{
    [Test]
    public void Valid_Config_Has_Defaults_And_No_Errors()
    {
        var config = CreateValidConfig();

        Assert.That(config.Validate(), Is.Empty);
        Assert.That(config.Port, Is.EqualTo(102));
        Assert.That(config.Rack, Is.EqualTo(0));
        Assert.That(config.Slot, Is.EqualTo(1));
        Assert.That(config.RemoteTsap, Is.EqualTo((ushort)0x0101));
        Assert.That(config.RequestedPduSize, Is.EqualTo(960));
        Assert.That(config.EnableWriteReadBack, Is.True);
        Assert.That(config.EnableAutoReconnect, Is.True);
    }

    [Test]
    public void Config_Validate_Reports_Invalid_Values()
    {
        var config = new S7ConnectionConfig(
            "",
            "",
            new[]
            {
                new S7DeviceConfig("dev-1"),
                new S7DeviceConfig("dev-2")
            },
            port: 0,
            rack: 8,
            slot: 32,
            requestedPduSize: 100,
            connectTimeout: TimeSpan.Zero,
            handshakeTimeout: TimeSpan.Zero,
            requestTimeout: TimeSpan.Zero,
            autoReconnectInitialDelay: TimeSpan.FromMilliseconds(10),
            autoReconnectMaxDelay: TimeSpan.FromMilliseconds(5),
            autoReconnectMaxAttempts: 0);

        var text = string.Join(" ", config.Validate());

        Assert.That(text, Does.Contain("ConnectionId"));
        Assert.That(text, Does.Contain("Host"));
        Assert.That(text, Does.Contain("Port"));
        Assert.That(text, Does.Contain("Rack"));
        Assert.That(text, Does.Contain("Slot"));
        Assert.That(text, Does.Contain("RequestedPduSize"));
        Assert.That(text, Does.Contain("ConnectTimeout"));
        Assert.That(text, Does.Contain("HandshakeTimeout"));
        Assert.That(text, Does.Contain("RequestTimeout"));
        Assert.That(text, Does.Contain("AutoReconnectMaxDelay"));
        Assert.That(text, Does.Contain("AutoReconnectMaxAttempts"));
        Assert.That(text, Does.Contain("必须且只能配置 1 个 S7 设备"));
    }

    [Test]
    public void Runtime_Constructor_Rejects_Invalid_Config()
    {
        var config = new S7ConnectionConfig("conn-1", "", new[] { new S7DeviceConfig("dev-1") });

        Assert.Throws<ArgumentException>(() =>
            new S7ConnectionRuntime(config, new FakeS7Transport(), TestLogger.Create<S7ConnectionRuntime>()));
    }

    private static S7ConnectionConfig CreateValidConfig()
    {
        return new S7ConnectionConfig(
            "s7-conn-1",
            "192.168.0.1",
            new[] { new S7DeviceConfig("s7-dev-1") },
            rack: 0,
            slot: 1);
    }
}
