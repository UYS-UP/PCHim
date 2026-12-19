using System.Diagnostics;
using Him.Connections;
using Him.S7;
using NUnit.Framework;

namespace Him.Tests.S7;

[TestFixture]
public class S7ConnectionRuntimeTests
{
    private static readonly TimeSpan TEST_TIMEOUT = TimeSpan.FromSeconds(5);

    [Test]
    public async Task Connect_Fails_When_Cotp_Confirm_Missing()
    {
        var slave = new FakeS7Slave { SendInvalidCotpConfirm = true };
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        await using var runtime = new S7ConnectionRuntime(CreateConfig(), transport, TestLogger.Create<S7ConnectionRuntime>());

        var result = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error.Category, Is.EqualTo(S7ErrorCategory.Connection));
        Assert.That(result.Error.ConnectionError, Is.EqualTo(S7ConnectionError.CotpFailed));
        Assert.That(runtime.State, Is.EqualTo(ConnectionState.Disconnected));
        Assert.That(slave.SetupRequestCount, Is.EqualTo(0));
    }

    [Test]
    public async Task Connect_Fails_When_SetupCommunication_Missing_Or_Rejected()
    {
        var noResponseSlave = new FakeS7Slave { SendSetupResponse = false };
        var transport1 = new FakeS7Transport { Handler = noResponseSlave.HandleAsync };
        await using (var runtime = new S7ConnectionRuntime(
                         CreateConfig(handshakeTimeout: TimeSpan.FromMilliseconds(120)),
                         transport1,
                         TestLogger.Create<S7ConnectionRuntime>()))
        {
            var result = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.ConnectionError, Is.EqualTo(S7ConnectionError.HandshakeTimeout));
            Assert.That(runtime.State, Is.EqualTo(ConnectionState.Disconnected));
        }

        var errorSlave = new FakeS7Slave { SetupErrorClass = 0x84, SetupErrorCode = 0x01 };
        var transport2 = new FakeS7Transport { Handler = errorSlave.HandleAsync };
        await using (var runtime = new S7ConnectionRuntime(CreateConfig(), transport2, TestLogger.Create<S7ConnectionRuntime>()))
        {
            var result = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.ConnectionError, Is.EqualTo(S7ConnectionError.SetupFailed));
            Assert.That(runtime.State, Is.EqualTo(ConnectionState.Disconnected));
        }
    }

    [Test]
    public async Task Initial_Handshake_Failure_Does_Not_AutoReconnect()
    {
        var slave = new FakeS7Slave { SendInvalidCotpConfirm = true };
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        var config = CreateConfig(
            handshakeTimeout: TimeSpan.FromMilliseconds(120),
            enableAutoReconnect: true,
            autoReconnectInitialDelay: TimeSpan.FromMilliseconds(20),
            autoReconnectMaxDelay: TimeSpan.FromMilliseconds(100),
            autoReconnectMaxAttempts: 3);
        await using var runtime = new S7ConnectionRuntime(config, transport, TestLogger.Create<S7ConnectionRuntime>());

        var result = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);
        Assert.That(result.IsSuccess, Is.False);

        await Task.Delay(150);
        Assert.That(transport.OpenAttempts, Is.EqualTo(1));
        Assert.That(slave.CotpRequestCount, Is.EqualTo(1));
        Assert.That(runtime.State, Is.EqualTo(ConnectionState.Disconnected));
    }

    [Test]
    public async Task BatchRead_And_WriteReadBack_Work()
    {
        var slave = new FakeS7Slave();
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig());

        var items = new[]
        {
            new S7ReadItem(new S7Address(S7Area.DataBlock, 0, 1), 1),
            new S7ReadItem(new S7Address(S7Area.DataBlock, 2, 1), 2),
            new S7ReadItem(new S7Address(S7Area.DataBlock, 6, 1), 4),
            new S7ReadItem(new S7Address(S7Area.DataBlock, 10, 1), 4),
            new S7ReadItem(new S7Address(S7Area.DataBlock, 30, 1), 22),
            S7ReadItem.ReadBit(new S7Address(S7Area.DataBlock, 0, 1, 0)),
            S7ReadItem.ReadBit(new S7Address(S7Area.DataBlock, 0, 1, 2))
        };

        var read = await runtime.ReadAsync("s7-dev-1", items).WaitAsync(TEST_TIMEOUT);
        Assert.That(read.IsSuccess, Is.True, read.Error.ToString());
        Assert.That(read.Value.All(r => r.IsSuccess), Is.True);
        Assert.That(read.Value[0].Data, Is.EqualTo(new byte[] { 0x03 }));
        Assert.That(read.Value[1].Data, Is.EqualTo(new byte[] { 0x00, 0x7D }));
        Assert.That(read.Value[2].Data, Is.EqualTo(new byte[] { 0x00, 0x00, 0x8B, 0x60 }));
        Assert.That(read.Value[4].Data[0], Is.EqualTo(20));
        Assert.That(read.Value[4].Data[1], Is.EqualTo(12));
        Assert.That(read.Value[5].Data[0], Is.EqualTo(1));
        Assert.That(read.Value[6].Data[0], Is.EqualTo(0));

        var writeItems = new[]
        {
            new S7WriteItem(new S7Address(S7Area.DataBlock, 26, 1), new byte[] { 0x42, 0x8C, 0x00, 0x00 }),
            new S7WriteItem(new S7Address(S7Area.DataBlock, 52, 1), new byte[] { 0x00, 0x00, 0x13, 0x88 })
        };
        var write = await runtime.WriteAsync("s7-dev-1", writeItems).WaitAsync(TEST_TIMEOUT);
        Assert.That(write.IsSuccess, Is.True, write.Error.ToString());
        Assert.That(write.Value.All(r => r.IsSuccess), Is.True);
        Assert.That(slave.WriteRequestCount, Is.EqualTo(1));
        Assert.That(slave.ReadRequestCount, Is.GreaterThanOrEqualTo(2));
        Assert.That(runtime.DeviceManager.GetDevices()[0].Snapshot.Status, Is.EqualTo(S7DeviceStatus.Online));
    }

    [Test]
    public async Task WriteReadBack_Mismatch_Returns_VerificationError_Without_Faulting()
    {
        var slave = new FakeS7Slave();
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig());

        slave.CorruptReadBack = true;
        var write = await runtime.WriteAsync(
                "s7-dev-1",
                new S7WriteItem(new S7Address(S7Area.DataBlock, 26, 1), new byte[] { 0x42, 0x8C, 0x00, 0x00 }))
            .WaitAsync(TEST_TIMEOUT);

        Assert.That(write.IsSuccess, Is.False);
        Assert.That(write.Error.Category, Is.EqualTo(S7ErrorCategory.Verification));
        Assert.That(write.Error.VerificationError, Is.EqualTo(S7VerificationError.ValueMismatch));
        Assert.That(write.Error.Message, Does.Contain("回读不一致"));
        Assert.That(runtime.State, Is.EqualTo(ConnectionState.Connected));

        slave.CorruptReadBack = false;
        var followUp = await runtime.ReadAsync(
                "s7-dev-1",
                new S7ReadItem(new S7Address(S7Area.DataBlock, 26, 1), 4))
            .WaitAsync(TEST_TIMEOUT);
        Assert.That(followUp.IsSuccess, Is.True, followUp.Error.ToString());
    }

    [Test]
    public async Task WriteReadBack_Disabled_Skips_ReadBack()
    {
        var slave = new FakeS7Slave();
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig(enableWriteReadBack: false));

        var write = await runtime.WriteAsync(
                "s7-dev-1",
                new S7WriteItem(new S7Address(S7Area.DataBlock, 52, 1), new byte[] { 0x00, 0x00, 0x13, 0x88 }))
            .WaitAsync(TEST_TIMEOUT);

        Assert.That(write.IsSuccess, Is.True, write.Error.ToString());
        Assert.That(slave.WriteRequestCount, Is.EqualTo(1));
        Assert.That(slave.ReadRequestCount, Is.EqualTo(0));
    }

    [Test]
    public async Task WriteReadBack_Timeout_Returns_WriteConfirmedReadBackTimeout()
    {
        var slave = new FakeS7Slave();
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        await using var runtime = await ConnectAsync(
            transport,
            CreateConfig(requestTimeout: TimeSpan.FromMilliseconds(200), enableAutoReconnect: false));

        slave.DropNextRead = true;
        var write = await runtime.WriteAsync(
                "s7-dev-1",
                new S7WriteItem(new S7Address(S7Area.DataBlock, 52, 1), new byte[] { 0x00, 0x00, 0x13, 0x88 }))
            .WaitAsync(TEST_TIMEOUT);

        Assert.That(write.IsSuccess, Is.False);
        Assert.That(write.Error.Category, Is.EqualTo(S7ErrorCategory.Connection));
        Assert.That(write.Error.ConnectionError, Is.EqualTo(S7ConnectionError.WriteConfirmedReadBackTimeout));
        Assert.That(write.Error.Message, Does.Contain("写操作已确认"));
        await WaitUntilAsync(() => runtime.State == ConnectionState.Faulted);
    }

    [Test]
    public async Task Batch_Is_Split_By_Negotiated_PduSize()
    {
        var slave = new FakeS7Slave { NegotiatedPduSize = 240 };
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig(requestedPduSize: 240));

        var items = new S7ReadItem[20];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = new S7ReadItem(new S7Address(S7Area.DataBlock, 2, 1), 2);
        }

        var read = await runtime.ReadAsync("s7-dev-1", items).WaitAsync(TEST_TIMEOUT);

        Assert.That(read.IsSuccess, Is.True, read.Error.ToString());
        Assert.That(read.Value.Count, Is.EqualTo(20));
        Assert.That(read.Value.All(r => r.IsSuccess && r.Data.SequenceEqual(new byte[] { 0x00, 0x7D })), Is.True);
        Assert.That(slave.ReadRequestCount, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public async Task ItemTooLarge_Returns_PduSizeExceeded_Without_Faulting()
    {
        var slave = new FakeS7Slave { NegotiatedPduSize = 240 };
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig(requestedPduSize: 240));

        var read = await runtime.ReadAsync(
                "s7-dev-1",
                new S7ReadItem(new S7Address(S7Area.DataBlock, 0, 1), 250))
            .WaitAsync(TEST_TIMEOUT);

        Assert.That(read.IsSuccess, Is.False);
        Assert.That(read.Error.Category, Is.EqualTo(S7ErrorCategory.Request));
        Assert.That(read.Error.RequestError, Is.EqualTo(S7RequestError.PduSizeExceeded));
        Assert.That(runtime.State, Is.EqualTo(ConnectionState.Connected));
        Assert.That(slave.ReadRequestCount, Is.EqualTo(0));
    }

    [Test]
    public async Task ItemLevelError_DoesNotFaultConnection()
    {
        var slave = new FakeS7Slave();
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig());

        var read = await runtime.ReadAsync(
                "s7-dev-1",
                new[]
                {
                    new S7ReadItem(new S7Address(S7Area.DataBlock, 0, 999), 2),
                    new S7ReadItem(new S7Address(S7Area.DataBlock, 2, 1), 2)
                })
            .WaitAsync(TEST_TIMEOUT);

        Assert.That(read.IsSuccess, Is.True, read.Error.ToString());
        Assert.That(read.Value[0].IsSuccess, Is.False);
        Assert.That(read.Value[0].Error.Category, Is.EqualTo(S7ErrorCategory.Device));
        Assert.That(read.Value[0].Error.ItemReturnCode, Is.EqualTo(S7ItemReturnCode.ObjectDoesNotExist));
        Assert.That(read.Value[1].IsSuccess, Is.True);
        Assert.That(read.Value[1].Data, Is.EqualTo(new byte[] { 0x00, 0x7D }));
        Assert.That(runtime.State, Is.EqualTo(ConnectionState.Connected));
    }

    [Test]
    public async Task AutoReconnect_Rehandshakes_And_Recovers()
    {
        var slave = new FakeS7Slave();
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        var config = CreateConfig(
            requestTimeout: TimeSpan.FromMilliseconds(100),
            enableAutoReconnect: true,
            autoReconnectInitialDelay: TimeSpan.FromMilliseconds(50),
            autoReconnectMaxDelay: TimeSpan.FromMilliseconds(200),
            autoReconnectMaxAttempts: 3);
        await using var runtime = await ConnectAsync(transport, config);

        slave.DropNextRead = true;
        var failed = await runtime.ReadAsync(
                "s7-dev-1",
                new S7ReadItem(new S7Address(S7Area.DataBlock, 2, 1), 2))
            .WaitAsync(TEST_TIMEOUT);
        Assert.That(failed.IsSuccess, Is.False);
        Assert.That(failed.Error.Category, Is.EqualTo(S7ErrorCategory.Connection));

        await WaitUntilAsync(() => runtime.State == ConnectionState.Reconnecting);
        await WaitUntilAsync(() => runtime.State == ConnectionState.Connected && transport.OpenCount >= 2);

        Assert.That(slave.CotpRequestCount, Is.GreaterThanOrEqualTo(2));
        Assert.That(slave.SetupRequestCount, Is.GreaterThanOrEqualTo(2));

        var recovered = await runtime.ReadAsync(
                "s7-dev-1",
                new S7ReadItem(new S7Address(S7Area.DataBlock, 2, 1), 2))
            .WaitAsync(TEST_TIMEOUT);
        Assert.That(recovered.IsSuccess, Is.True, recovered.Error.ToString());
        Assert.That(recovered.Value, Is.EqualTo(new byte[] { 0x00, 0x7D }));
    }

    [Test]
    public async Task Invalid_Items_Return_RequestErrors_Without_Sending()
    {
        var slave = new FakeS7Slave();
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig());

        var zeroLength = await runtime.ReadAsync(
                "s7-dev-1",
                new S7ReadItem(new S7Address(S7Area.DataBlock, 0, 1), 0))
            .WaitAsync(TEST_TIMEOUT);
        var dbZero = await runtime.ReadAsync(
                "s7-dev-1",
                new S7ReadItem(new S7Address(S7Area.DataBlock, 0, 0), 1))
            .WaitAsync(TEST_TIMEOUT);
        var badDbForMerker = await runtime.ReadAsync(
                "s7-dev-1",
                new S7ReadItem(new S7Address(S7Area.Merkers, 0, 1), 1))
            .WaitAsync(TEST_TIMEOUT);
        var nullWriteData = await runtime.WriteAsync(
                "s7-dev-1",
                new S7WriteItem(new S7Address(S7Area.DataBlock, 0, 1), null!))
            .WaitAsync(TEST_TIMEOUT);

        Assert.That(zeroLength.Error.RequestError, Is.EqualTo(S7RequestError.InvalidQuantity));
        Assert.That(dbZero.Error.RequestError, Is.EqualTo(S7RequestError.InvalidAddress));
        Assert.That(badDbForMerker.Error.RequestError, Is.EqualTo(S7RequestError.InvalidAddress));
        Assert.That(nullWriteData.Error.RequestError, Is.EqualTo(S7RequestError.InvalidData));
        Assert.That(slave.ReadRequestCount, Is.EqualTo(0));
        Assert.That(slave.WriteRequestCount, Is.EqualTo(0));
    }

    private static S7ConnectionConfig CreateConfig(
        int requestedPduSize = 960,
        TimeSpan? requestTimeout = null,
        TimeSpan? handshakeTimeout = null,
        bool enableWriteReadBack = true,
        bool enableAutoReconnect = false,
        TimeSpan? autoReconnectInitialDelay = null,
        TimeSpan? autoReconnectMaxDelay = null,
        int autoReconnectMaxAttempts = S7ConnectionConfig.DEFAULT_AUTO_RECONNECT_MAX_ATTEMPTS)
    {
        return new S7ConnectionConfig(
            "s7-conn-1",
            "192.168.0.1",
            new[] { new S7DeviceConfig("s7-dev-1") },
            port: 102,
            rack: 0,
            slot: 1,
            requestTimeout: requestTimeout ?? TimeSpan.FromSeconds(2),
            handshakeTimeout: handshakeTimeout,
            requestedPduSize: requestedPduSize,
            enableWriteReadBack: enableWriteReadBack,
            enableAutoReconnect: enableAutoReconnect,
            autoReconnectInitialDelay: autoReconnectInitialDelay,
            autoReconnectMaxDelay: autoReconnectMaxDelay,
            autoReconnectMaxAttempts: autoReconnectMaxAttempts);
    }

    private static async Task<S7ConnectionRuntime> ConnectAsync(FakeS7Transport transport, S7ConnectionConfig config)
    {
        var runtime = new S7ConnectionRuntime(config, transport, TestLogger.Create<S7ConnectionRuntime>());
        var result = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);
        Assert.That(result.IsSuccess, Is.True, result.Error.ToString());
        Assert.That(runtime.State, Is.EqualTo(ConnectionState.Connected));
        return runtime;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed > TEST_TIMEOUT)
            {
                Assert.Fail("等待条件超时。");
            }

            await Task.Delay(10);
        }
    }
}
