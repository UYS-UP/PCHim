using Him.Protocol.Modbus;
using NUnit.Framework;

namespace Him.Tests.Protocol.Modbus;

[TestFixture]
public class ModbusConfigTests
{
    [Test]
    public void Valid_Config_Has_No_Validation_Errors()
    {
        var config = CreateValidConfig();

        Assert.That(config.Validate(), Is.Empty);
        Assert.That(config.Port, Is.EqualTo(ModbusConnectionConfig.DEFAULT_TCP_PORT));
        Assert.That(config.EnableWriteReadBack, Is.True);
        Assert.That(config.ConnectTimeout, Is.EqualTo(TimeSpan.FromMilliseconds(ModbusConnectionConfig.DEFAULT_CONNECT_TIMEOUT_MILLISECONDS)));
        Assert.That(config.RequestTimeout, Is.EqualTo(TimeSpan.FromMilliseconds(ModbusConnectionConfig.DEFAULT_REQUEST_TIMEOUT_MILLISECONDS)));
        Assert.That(config.EnableAutoReconnect, Is.True);
        Assert.That(config.AutoReconnectInitialDelay, Is.EqualTo(TimeSpan.FromMilliseconds(ModbusConnectionConfig.DEFAULT_AUTO_RECONNECT_INITIAL_DELAY_MILLISECONDS)));
        Assert.That(config.AutoReconnectMaxDelay, Is.EqualTo(TimeSpan.FromMilliseconds(ModbusConnectionConfig.DEFAULT_AUTO_RECONNECT_MAX_DELAY_MILLISECONDS)));
        Assert.That(config.AutoReconnectMaxAttempts, Is.EqualTo(ModbusConnectionConfig.DEFAULT_AUTO_RECONNECT_MAX_ATTEMPTS));
    }

    [Test]
    public void AutoReconnect_Config_Validate_Reports_Invalid_Values()
    {
        var config = new ModbusConnectionConfig(
            "conn-1",
            "127.0.0.1",
            new[] { new ModbusDeviceConfig("dev-1", 1) },
            autoReconnectInitialDelay: TimeSpan.FromMilliseconds(10),
            autoReconnectMaxDelay: TimeSpan.FromMilliseconds(5),
            autoReconnectMaxAttempts: 0);

        var text = string.Join(" ", config.Validate());

        Assert.That(text, Does.Contain("AutoReconnectMaxDelay"));
        Assert.That(text, Does.Contain("AutoReconnectMaxAttempts"));
    }

    [Test]
    public void Connection_Config_Validate_Reports_Invalid_Values()
    {
        var config = new ModbusConnectionConfig(
            " ",
            "",
            null,
            port: 0,
            connectTimeout: TimeSpan.Zero,
            requestTimeout: TimeSpan.FromSeconds(-1),
            highPriorityQueueCapacity: 0,
            normalPriorityQueueCapacity: 0);

        var text = string.Join(" ", config.Validate());

        Assert.That(text, Does.Contain("ConnectionId"));
        Assert.That(text, Does.Contain("Host"));
        Assert.That(text, Does.Contain("Port"));
        Assert.That(text, Does.Contain("ConnectTimeout"));
        Assert.That(text, Does.Contain("RequestTimeout"));
        Assert.That(text, Does.Contain("HighPriorityQueueCapacity"));
        Assert.That(text, Does.Contain("NormalPriorityQueueCapacity"));
    }

    [Test]
    public void Config_Validate_Rejects_Duplicate_DeviceId_And_UnitId()
    {
        var config = new ModbusConnectionConfig(
            "conn-1",
            "127.0.0.1",
            new[]
            {
                new ModbusDeviceConfig("dev-1", 1),
                new ModbusDeviceConfig("dev-1", 2),
                new ModbusDeviceConfig("dev-2", 2)
            });

        var text = string.Join(" ", config.Validate());

        Assert.That(text, Does.Contain("重复的 DeviceId=dev-1"));
        Assert.That(text, Does.Contain("重复的 UnitId=2"));
    }

    [Test]
    public void Device_Config_Validate_Rejects_Invalid_Id_And_UnitId()
    {
        var emptyId = new ModbusDeviceConfig("", 1).Validate();
        var unitZero = new ModbusDeviceConfig("dev-1", 0).Validate();
        var unitTooLarge = new ModbusDeviceConfig("dev-1", 248).Validate();

        Assert.That(emptyId, Is.Not.Empty);
        Assert.That(unitZero, Is.Not.Empty);
        Assert.That(unitTooLarge, Is.Not.Empty);
    }

    [Test]
    public void Runtime_Constructor_Rejects_Invalid_Config()
    {
        var config = new ModbusConnectionConfig("conn-1", "", new[] { new ModbusDeviceConfig("dev-1", 1) });

        Assert.Throws<ArgumentException>(() =>
            new ModbusConnectionRuntime(config, new FakeTransport(), TestLogger.Create<ModbusConnectionRuntime>()));
    }

    private static ModbusConnectionConfig CreateValidConfig()
    {
        return new ModbusConnectionConfig(
            "conn-1",
            "127.0.0.1",
            new[]
            {
                new ModbusDeviceConfig("dev-1", 1),
                new ModbusDeviceConfig("dev-2", 2)
            });
    }
}
