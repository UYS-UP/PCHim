using Him.Connections.Traffic;
using Him.Modbus;
using Him.S7;
using Him.Tests.S7;
using NUnit.Framework;

namespace Him.Tests;

[TestFixture]
public class TrafficLoggingTests
{
    [Test]
    public async Task ModbusTcp_Emits_Sent_And_Received_Frames_With_Hex()
    {
        var time = new TestTimeProvider();
        var hub = new TrafficLogHub(time);
        var slave = new FakeModbusSlave();
        var transport = new FakeTransport { Handler = slave.HandleAsync };
        var config = new ModbusConnectionConfig(
            "conn-1",
            "127.0.0.1",
            new[] { new ModbusDeviceConfig("dev-1", 1) },
            port: 8686,
            enableAutoReconnect: false,
            enableWriteReadBack: false);
        await using var runtime = new ModbusConnectionRuntime(
            config,
            transport,
            TestLogger.Create<ModbusConnectionRuntime>(),
            hub);
        Assert.That((await runtime.ConnectAsync()).IsSuccess, Is.True);

        var read = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1);
        Assert.That(read.IsSuccess, Is.True);

        var frames = Drain(hub);
        Assert.That(frames.Count, Is.EqualTo(2));
        Assert.That(frames[0].Direction, Is.EqualTo(TrafficDirection.Sent));
        Assert.That(frames[0].ConnectionId, Is.EqualTo("conn-1"));
        Assert.That(frames[0].Protocol, Is.EqualTo("modbusTcp"));
        Assert.That(frames[0].TimestampUtc, Is.EqualTo(time.GetUtcNow()));
        Assert.That(frames[0].Hex, Is.EqualTo(Convert.ToHexString(frames[0].Data)));
        Assert.That(frames[0].Data[0], Is.EqualTo(0));
        Assert.That(frames[0].Data[1], Is.EqualTo(1));
        Assert.That(frames[1].Direction, Is.EqualTo(TrafficDirection.Received));
        Assert.That(frames[1].Data.Length, Is.EqualTo(11));
        Assert.That(frames[1].Data[7], Is.EqualTo(0x03));
    }

    [Test]
    public async Task ModbusRtu_Emits_Full_Wire_Frames()
    {
        var time = new TestTimeProvider();
        var hub = new TrafficLogHub(time);
        var slave = new FakeModbusSlave();
        var transport = new FakeSerialTransport
        {
            Handler = SerialTestFrames.CreateRtuSlaveHandler(slave)
        };
        var serialConfig = new SerialPortConfig("COM10", rtsEnable: true);
        var config = new ModbusConnectionConfig(
            "conn-rtu",
            serialConfig,
            ModbusFrameMode.Rtu,
            new[] { new ModbusDeviceConfig("dev-1", 1) },
            enableAutoReconnect: false,
            enableWriteReadBack: false);
        await using var runtime = new ModbusConnectionRuntime(
            config,
            transport,
            TestLogger.Create<ModbusConnectionRuntime>(),
            hub);
        Assert.That((await runtime.ConnectAsync()).IsSuccess, Is.True);

        var read = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1);
        Assert.That(read.IsSuccess, Is.True);

        var frames = Drain(hub);
        Assert.That(frames.Count, Is.EqualTo(2));
        Assert.That(frames[0].Direction, Is.EqualTo(TrafficDirection.Sent));
        Assert.That(frames[0].Protocol, Is.EqualTo("modbusRtu"));
        Assert.That(frames[0].Data, Is.EqualTo(transport.Requests[0]));
        Assert.That(frames[1].Direction, Is.EqualTo(TrafficDirection.Received));
        Assert.That(frames[1].Data[0], Is.EqualTo(1));
        Assert.That(frames[1].Data.Length, Is.EqualTo(7));
    }

    [Test]
    public async Task S7_Emits_Handshake_And_Data_Frames()
    {
        var time = new TestTimeProvider();
        var hub = new TrafficLogHub(time);
        var slave = new FakeS7Slave();
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        var config = new S7ConnectionConfig(
            "s7-conn-1",
            "192.168.0.1",
            new[] { new S7DeviceConfig("s7-dev-1") },
            enableAutoReconnect: false);
        await using var runtime = new S7ConnectionRuntime(
            config,
            transport,
            TestLogger.Create<S7ConnectionRuntime>(),
            hub);
        Assert.That((await runtime.ConnectAsync()).IsSuccess, Is.True);

        var read = await runtime.ReadAsync("s7-dev-1", new S7ReadItem(new S7Address(S7Area.DataBlock, 2, 1), 2));
        Assert.That(read.IsSuccess, Is.True);

        var frames = Drain(hub);
        Assert.That(frames.Count, Is.GreaterThanOrEqualTo(6));
        Assert.That(frames.Count(f => f.Direction == TrafficDirection.Sent), Is.GreaterThanOrEqualTo(3));
        Assert.That(frames.Count(f => f.Direction == TrafficDirection.Received), Is.GreaterThanOrEqualTo(3));
        Assert.That(frames.All(f => f.Protocol == "s7" && f.ConnectionId == "s7-conn-1"), Is.True);
        Assert.That(frames[0].Direction, Is.EqualTo(TrafficDirection.Sent));
        Assert.That(frames[0].Data[0], Is.EqualTo(0x03));
        Assert.That(frames[0].Data[1], Is.EqualTo(0x00));
        Assert.That(frames[0].Hex, Is.EqualTo(Convert.ToHexString(frames[0].Data)));
    }

    private static List<TrafficFrame> Drain(TrafficLogHub hub)
    {
        var frames = new List<TrafficFrame>();
        while (hub.TryRead(out var frame) && frame != null)
        {
            frames.Add(frame);
        }

        return frames;
    }
}
