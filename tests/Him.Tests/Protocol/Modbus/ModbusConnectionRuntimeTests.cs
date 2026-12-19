using System.Diagnostics;
using Him.Protocol.Modbus;
using NUnit.Framework;

namespace Him.Tests.Protocol.Modbus;

[TestFixture]
public class ModbusConnectionRuntimeTests
{
    private static readonly TimeSpan TEST_TIMEOUT = TimeSpan.FromSeconds(5);

    [Test]
    public async Task CommonFunctions_Work_WithWriteReadBack()
    {
        var transport = new FakeTransport { Handler = new FakeModbusSlave().HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig());

        var coils = await runtime.ReadCoilsAsync("dev-1", 0, 8).WaitAsync(TEST_TIMEOUT);
        Assert.That(coils.IsSuccess, Is.True, coils.Error.ToString());
        Assert.That(coils.Value, Is.All.False);

        var discreteInputs = await runtime.ReadDiscreteInputsAsync("dev-1", 0, 5).WaitAsync(TEST_TIMEOUT);
        Assert.That(discreteInputs.IsSuccess, Is.True, discreteInputs.Error.ToString());
        Assert.That(discreteInputs.Value, Is.EqualTo(new[] { true, false, true, false, true }));

        var beforeWrite = transport.Requests.Count;
        var writeCoil = await runtime.WriteSingleCoilAsync("dev-1", 3, true).WaitAsync(TEST_TIMEOUT);
        Assert.That(writeCoil.IsSuccess, Is.True, writeCoil.Error.ToString());
        Assert.That(transport.Requests.Skip(beforeWrite).Select(r => r.FunctionCode), Is.EqualTo(new byte[] { 0x05, 0x01 }));

        var coilsAfterSingleWrite = await runtime.ReadCoilsAsync("dev-1", 0, 8).WaitAsync(TEST_TIMEOUT);
        Assert.That(coilsAfterSingleWrite.IsSuccess, Is.True, coilsAfterSingleWrite.Error.ToString());
        Assert.That(coilsAfterSingleWrite.Value[3], Is.True);
        Assert.That(coilsAfterSingleWrite.Value.Count(v => v), Is.EqualTo(1));

        var writeCoils = await runtime.WriteMultipleCoilsAsync("dev-1", 8, new[] { true, false, true, true }).WaitAsync(TEST_TIMEOUT);
        Assert.That(writeCoils.IsSuccess, Is.True, writeCoils.Error.ToString());
        Assert.That(transport.Requests.Skip(beforeWrite + 3).Select(r => r.FunctionCode), Is.EqualTo(new byte[] { 0x0F, 0x01 }));

        var writtenCoils = await runtime.ReadCoilsAsync("dev-1", 8, 4).WaitAsync(TEST_TIMEOUT);
        Assert.That(writtenCoils.IsSuccess, Is.True, writtenCoils.Error.ToString());
        Assert.That(writtenCoils.Value, Is.EqualTo(new[] { true, false, true, true }));

        var beforeRegisterWrite = transport.Requests.Count;
        var writeRegister = await runtime.WriteSingleRegisterAsync("dev-1", 5, 0x1234).WaitAsync(TEST_TIMEOUT);
        Assert.That(writeRegister.IsSuccess, Is.True, writeRegister.Error.ToString());
        Assert.That(transport.Requests.Skip(beforeRegisterWrite).Select(r => r.FunctionCode), Is.EqualTo(new byte[] { 0x06, 0x03 }));

        var holding = await runtime.ReadHoldingRegistersAsync("dev-1", 5, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(holding.IsSuccess, Is.True, holding.Error.ToString());
        Assert.That(holding.Value, Is.EqualTo(new ushort[] { 0x1234 }));

        var writeRegisters = await runtime.WriteMultipleRegistersAsync("dev-1", 6, new ushort[] { 1, 2, 3 }).WaitAsync(TEST_TIMEOUT);
        Assert.That(writeRegisters.IsSuccess, Is.True, writeRegisters.Error.ToString());

        var writtenRegisters = await runtime.ReadHoldingRegistersAsync("dev-1", 6, 3).WaitAsync(TEST_TIMEOUT);
        Assert.That(writtenRegisters.IsSuccess, Is.True, writtenRegisters.Error.ToString());
        Assert.That(writtenRegisters.Value, Is.EqualTo(new ushort[] { 1, 2, 3 }));

        var inputRegisters = await runtime.ReadInputRegistersAsync("dev-2", 0, 3).WaitAsync(TEST_TIMEOUT);
        Assert.That(inputRegisters.IsSuccess, Is.True, inputRegisters.Error.ToString());
        Assert.That(inputRegisters.Value, Is.EqualTo(new ushort[] { 200, 201, 202 }));

        var otherDeviceHolding = await runtime.ReadHoldingRegistersAsync("dev-2", 5, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(otherDeviceHolding.IsSuccess, Is.True, otherDeviceHolding.Error.ToString());
        Assert.That(otherDeviceHolding.Value, Is.EqualTo(new ushort[] { 0 }));

        var snapshot = runtime.DeviceManager.GetDevices().Single(d => d.DeviceId == "dev-1").Snapshot;
        Assert.That(snapshot.Status, Is.EqualTo(ModbusDeviceStatus.Online));
        Assert.That(snapshot.LastError, Is.Null);

        var disconnect = await runtime.DisconnectAsync().WaitAsync(TEST_TIMEOUT);
        Assert.That(disconnect.IsSuccess, Is.True);
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Disconnected));
        Assert.That(runtime.DeviceManager.GetDevices().All(d => d.Snapshot.Status == ModbusDeviceStatus.Offline), Is.True);

        var readAfterDisconnect = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(readAfterDisconnect.IsSuccess, Is.False);
        Assert.That(readAfterDisconnect.Error.Category, Is.EqualTo(ModbusErrorCategory.Connection));
        Assert.That(readAfterDisconnect.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.NotConnected));
    }

    [Test]
    public async Task WriteWithReadBackDisabled_Sends_Only_Write_Frame()
    {
        var transport = new FakeTransport { Handler = new FakeModbusSlave().HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig(enableWriteReadBack: false));

        var result = await runtime.WriteSingleRegisterAsync("dev-1", 5, 0x2222).WaitAsync(TEST_TIMEOUT);

        Assert.That(result.IsSuccess, Is.True, result.Error.ToString());
        Assert.That(transport.Requests.Count, Is.EqualTo(1));
        Assert.That(transport.Requests[0].FunctionCode, Is.EqualTo(0x06));
    }

    [Test]
    public async Task WriteReadBackMismatch_Returns_VerificationError_And_Connection_Remains_Usable()
    {
        var transport = new FakeTransport();
        var slave = new FakeModbusSlave();
        var corruptReadBack = false;
        transport.Handler = async (request, cancellationToken) =>
        {
            if (request.FunctionCode == 0x06)
            {
                var writeResponse = await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
                corruptReadBack = true;
                return writeResponse;
            }

            if (request.FunctionCode == 0x03 && corruptReadBack)
            {
                corruptReadBack = false;
                return new byte[] { 0x03, 0x02, 0x99, 0x99 };
            }

            return await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig());

        var writeResult = await runtime.WriteSingleRegisterAsync("dev-1", 5, 0x1234).WaitAsync(TEST_TIMEOUT);
        Assert.That(writeResult.IsSuccess, Is.False);
        Assert.That(writeResult.Error.Category, Is.EqualTo(ModbusErrorCategory.Verification));
        Assert.That(writeResult.Error.VerificationError, Is.EqualTo(ModbusVerificationError.ValueMismatch));
        Assert.That(writeResult.Error.Message, Does.Contain("回读不一致"));
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Connected));

        var snapshot = runtime.DeviceManager.GetDevices().Single(d => d.DeviceId == "dev-1").Snapshot;
        Assert.That(snapshot.Status, Is.EqualTo(ModbusDeviceStatus.Online));
        Assert.That(snapshot.LastError?.Category, Is.EqualTo(ModbusErrorCategory.Verification));

        var followUpRead = await runtime.ReadHoldingRegistersAsync("dev-1", 5, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(followUpRead.IsSuccess, Is.True, followUpRead.Error.ToString());
        Assert.That(followUpRead.Value, Is.EqualTo(new ushort[] { 0x1234 }));
    }

    [Test]
    public async Task WriteReadBackTimeout_Uses_Same_Timeout_And_Faults_Connection()
    {
        var transport = new FakeTransport();
        transport.Handler = (request, cancellationToken) =>
        {
            if (request.FunctionCode == 0x06)
            {
                return Task.FromResult<byte[]?>(request.Pdu.ToArray());
            }

            return Task.FromResult<byte[]?>(null);
        };

        var config = CreateConfig(requestTimeout: TimeSpan.FromMilliseconds(300));
        await using var runtime = await ConnectAsync(transport, config);

        var stopwatch = Stopwatch.StartNew();
        var result = await runtime.WriteSingleRegisterAsync("dev-1", 5, 0x1234).WaitAsync(TEST_TIMEOUT);
        stopwatch.Stop();

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error.Category, Is.EqualTo(ModbusErrorCategory.Connection));
        Assert.That(result.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.WriteConfirmedReadBackTimeout));
        Assert.That(result.Error.Message, Does.Contain("写操作已确认"));
        Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromMilliseconds(1500)));

        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Faulted);
        Assert.That(runtime.DeviceManager.GetDevices().All(d => d.Snapshot.Status == ModbusDeviceStatus.Offline), Is.True);

        var nextRead = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(nextRead.IsSuccess, Is.False);
        Assert.That(nextRead.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.NotConnected));
    }

    [Test]
    public async Task ReadTimeout_Returns_Connection_Timeout_And_Faults_Connection()
    {
        var transport = new FakeTransport
        {
            Handler = (request, cancellationToken) => Task.FromResult<byte[]?>(null)
        };

        var config = CreateConfig(requestTimeout: TimeSpan.FromMilliseconds(200));
        await using var runtime = await ConnectAsync(transport, config);

        var stopwatch = Stopwatch.StartNew();
        var result = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        stopwatch.Stop();

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error.Category, Is.EqualTo(ModbusErrorCategory.Connection));
        Assert.That(result.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.Timeout));
        Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromMilliseconds(1500)));

        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Faulted);
    }

    [Test]
    public async Task WriteSentThenTimeout_Returns_OutcomeUnknown()
    {
        var transport = new FakeTransport
        {
            Handler = (request, cancellationToken) => Task.FromResult<byte[]?>(null)
        };

        var config = CreateConfig(requestTimeout: TimeSpan.FromMilliseconds(200), enableWriteReadBack: false);
        await using var runtime = await ConnectAsync(transport, config);

        var result = await runtime.WriteSingleRegisterAsync("dev-1", 5, 0x1234).WaitAsync(TEST_TIMEOUT);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error.Category, Is.EqualTo(ModbusErrorCategory.Connection));
        Assert.That(result.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.OutcomeUnknown));
        Assert.That(result.Error.Message, Does.Contain("写操作结果未知"));
        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Faulted);
    }

    [Test]
    public async Task DeviceException_Returns_DeviceError_And_Keeps_Connection_Connected()
    {
        var transport = new FakeTransport();
        var slave = new FakeModbusSlave();
        var failOnce = true;
        transport.Handler = async (request, cancellationToken) =>
        {
            if (failOnce && request.FunctionCode == 0x03)
            {
                failOnce = false;
                return FakeModbusSlave.BuildExceptionResponse(request.FunctionCode, 2);
            }

            return await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig(enableWriteReadBack: false));

        var failed = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(failed.IsSuccess, Is.False);
        Assert.That(failed.Error.Category, Is.EqualTo(ModbusErrorCategory.Device));
        Assert.That(failed.Error.DeviceError, Is.EqualTo(ModbusDeviceError.IllegalDataAddress));
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Connected));

        var snapshot = runtime.DeviceManager.GetDevices().Single(d => d.DeviceId == "dev-1").Snapshot;
        Assert.That(snapshot.Status, Is.EqualTo(ModbusDeviceStatus.Online));
        Assert.That(snapshot.LastError?.Category, Is.EqualTo(ModbusErrorCategory.Device));

        var success = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(success.IsSuccess, Is.True, success.Error.ToString());
    }

    [Test]
    public async Task WriteReadBackDeviceException_Returns_DeviceError_With_WriteConfirmed_Message()
    {
        var transport = new FakeTransport();
        transport.Handler = (request, cancellationToken) =>
        {
            if (request.FunctionCode == 0x06)
            {
                return Task.FromResult<byte[]?>(request.Pdu.ToArray());
            }

            return Task.FromResult<byte[]?>(FakeModbusSlave.BuildExceptionResponse(request.FunctionCode, 2));
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig());

        var result = await runtime.WriteSingleRegisterAsync("dev-1", 5, 0x1234).WaitAsync(TEST_TIMEOUT);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error.Category, Is.EqualTo(ModbusErrorCategory.Device));
        Assert.That(result.Error.DeviceError, Is.EqualTo(ModbusDeviceError.IllegalDataAddress));
        Assert.That(result.Error.Message, Does.Contain("写操作已确认"));
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Connected));
    }

    [Test]
    public async Task Disconnect_FailsPendingRequests_And_Unblocks_InFlight_Request()
    {
        var transport = new FakeTransport();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.Handler = async (request, cancellationToken) =>
        {
            started.TrySetResult();
            using (cancellationToken.Register(() => gate.TrySetCanceled(cancellationToken)))
            {
                return await gate.Task.ConfigureAwait(false);
            }
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig());

        var readTask = runtime.ReadHoldingRegistersAsync("dev-1", 0, 1);
        await started.Task.WaitAsync(TEST_TIMEOUT);

        var disconnectTask = runtime.DisconnectAsync();
        var readResult = await readTask.WaitAsync(TEST_TIMEOUT);
        var disconnectResult = await disconnectTask.WaitAsync(TEST_TIMEOUT);

        Assert.That(disconnectResult.IsSuccess, Is.True);
        Assert.That(readResult.IsSuccess, Is.False);
        Assert.That(readResult.Error.Category, Is.EqualTo(ModbusErrorCategory.Connection));
        Assert.That(readResult.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.Disconnected));
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Disconnected));
        Assert.That(transport.CloseCount, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public async Task HighPriority_Write_Is_Processed_Before_Queued_Normal_Reads()
    {
        var transport = new FakeTransport();
        var slave = new FakeModbusSlave();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestCount = 0;

        transport.Handler = async (request, cancellationToken) =>
        {
            if (Interlocked.Increment(ref requestCount) == 1)
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig(enableWriteReadBack: false));

        var read1 = runtime.ReadHoldingRegistersAsync("dev-1", 0, 1);
        await firstStarted.Task.WaitAsync(TEST_TIMEOUT);

        var read2 = runtime.ReadHoldingRegistersAsync("dev-1", 0, 2);
        var write = runtime.WriteSingleRegisterAsync("dev-1", 10, 0xABCD);

        releaseFirst.TrySetResult();

        var read1Result = await read1.WaitAsync(TEST_TIMEOUT);
        var writeResult = await write.WaitAsync(TEST_TIMEOUT);
        var read2Result = await read2.WaitAsync(TEST_TIMEOUT);

        Assert.That(read1Result.IsSuccess, Is.True, read1Result.Error.ToString());
        Assert.That(writeResult.IsSuccess, Is.True, writeResult.Error.ToString());
        Assert.That(read2Result.IsSuccess, Is.True, read2Result.Error.ToString());
        Assert.That(
            transport.Requests.Select(r => r.FunctionCode).ToArray(),
            Is.EqualTo(new byte[] { 0x03, 0x06, 0x03 }));
    }

    [Test]
    public async Task QueueFull_Returns_Busy()
    {
        var transport = new FakeTransport();
        var slave = new FakeModbusSlave();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestCount = 0;

        transport.Handler = async (request, cancellationToken) =>
        {
            if (Interlocked.Increment(ref requestCount) == 1)
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        };

        await using var runtime = await ConnectAsync(
            transport,
            CreateConfig(enableWriteReadBack: false, normalPriorityQueueCapacity: 1));

        var read1 = runtime.ReadHoldingRegistersAsync("dev-1", 0, 1);
        await firstStarted.Task.WaitAsync(TEST_TIMEOUT);

        var read2 = runtime.ReadHoldingRegistersAsync("dev-1", 0, 1);
        var read3 = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);

        Assert.That(read3.IsSuccess, Is.False);
        Assert.That(read3.Error.Category, Is.EqualTo(ModbusErrorCategory.Busy));

        releaseFirst.TrySetResult();
        Assert.That((await read1.WaitAsync(TEST_TIMEOUT)).IsSuccess, Is.True);
        Assert.That((await read2.WaitAsync(TEST_TIMEOUT)).IsSuccess, Is.True);
    }

    [Test]
    public async Task Cancellation_While_Queued_Returns_Cancelled_And_Does_Not_Send()
    {
        var transport = new FakeTransport();
        var slave = new FakeModbusSlave();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestCount = 0;

        transport.Handler = async (request, cancellationToken) =>
        {
            if (Interlocked.Increment(ref requestCount) == 1)
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig(enableWriteReadBack: false));

        var read1 = runtime.ReadHoldingRegistersAsync("dev-1", 0, 1);
        await firstStarted.Task.WaitAsync(TEST_TIMEOUT);

        using var cts = new CancellationTokenSource();
        var read2 = runtime.ReadHoldingRegistersAsync("dev-1", 0, 1, cts.Token);
        cts.Cancel();
        var cancelledResult = await read2.WaitAsync(TEST_TIMEOUT);

        Assert.That(cancelledResult.IsSuccess, Is.False);
        Assert.That(cancelledResult.Error.Category, Is.EqualTo(ModbusErrorCategory.Cancelled));

        releaseFirst.TrySetResult();
        var read1Result = await read1.WaitAsync(TEST_TIMEOUT);
        Assert.That(read1Result.IsSuccess, Is.True, read1Result.Error.ToString());
        await Task.Delay(100);
        Assert.That(transport.Requests.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task Invalid_Requests_And_Unknown_Device_Return_Request_Errors_Without_Sending()
    {
        var transport = new FakeTransport { Handler = new FakeModbusSlave().HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig());

        var zeroQuantity = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 0).WaitAsync(TEST_TIMEOUT);
        var tooManyRegisters = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 126).WaitAsync(TEST_TIMEOUT);
        var addressOverflow = await runtime.ReadHoldingRegistersAsync("dev-1", 65535, 2).WaitAsync(TEST_TIMEOUT);
        var unknownDevice = await runtime.ReadHoldingRegistersAsync("missing", 0, 1).WaitAsync(TEST_TIMEOUT);
        var emptyRegisters = await runtime.WriteMultipleRegistersAsync("dev-1", 0, null!).WaitAsync(TEST_TIMEOUT);
        var emptyCoils = await runtime.WriteMultipleCoilsAsync("dev-1", 0, null!).WaitAsync(TEST_TIMEOUT);
        var writeCoilOverflow = await runtime.WriteMultipleCoilsAsync("dev-1", 65535, new[] { true, true }).WaitAsync(TEST_TIMEOUT);

        Assert.That(zeroQuantity.Error.Category, Is.EqualTo(ModbusErrorCategory.Request));
        Assert.That(zeroQuantity.Error.RequestError, Is.EqualTo(ModbusRequestError.InvalidQuantity));
        Assert.That(tooManyRegisters.Error.RequestError, Is.EqualTo(ModbusRequestError.InvalidQuantity));
        Assert.That(addressOverflow.Error.RequestError, Is.EqualTo(ModbusRequestError.InvalidAddress));
        Assert.That(unknownDevice.Error.RequestError, Is.EqualTo(ModbusRequestError.DeviceNotFound));
        Assert.That(emptyRegisters.Error.RequestError, Is.EqualTo(ModbusRequestError.InvalidData));
        Assert.That(emptyCoils.Error.RequestError, Is.EqualTo(ModbusRequestError.InvalidData));
        Assert.That(writeCoilOverflow.Error.RequestError, Is.EqualTo(ModbusRequestError.InvalidAddress));
        Assert.That(transport.Requests, Is.Empty);
    }

    [Test]
    public async Task Disconnect_Then_Connect_Again_Allows_New_Requests()
    {
        var transport = new FakeTransport { Handler = new FakeModbusSlave().HandleAsync };
        await using var runtime = await ConnectAsync(transport, CreateConfig(enableWriteReadBack: false));

        var again = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);
        Assert.That(again.IsSuccess, Is.True);
        Assert.That(transport.OpenCount, Is.EqualTo(1));

        Assert.That((await runtime.DisconnectAsync().WaitAsync(TEST_TIMEOUT)).IsSuccess, Is.True);
        var reconnect = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);
        Assert.That(reconnect.IsSuccess, Is.True, reconnect.Error.ToString());
        Assert.That(transport.OpenCount, Is.EqualTo(2));

        var result = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(result.IsSuccess, Is.True, result.Error.ToString());
    }

    [Test]
    public async Task Initial_Connect_Failure_Does_Not_Trigger_AutoReconnect()
    {
        var transport = new FakeTransport { OpenException = new IOException("open failed") };
        var config = CreateConfig(
            enableAutoReconnect: true,
            autoReconnectInitialDelay: TimeSpan.FromMilliseconds(20),
            autoReconnectMaxDelay: TimeSpan.FromMilliseconds(100),
            autoReconnectMaxAttempts: 3);
        await using var runtime = new ModbusConnectionRuntime(config, transport, TestLogger.Create<ModbusConnectionRuntime>());

        var result = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error.Category, Is.EqualTo(ModbusErrorCategory.Connection));
        Assert.That(result.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.ConnectFailed));
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Disconnected));

        await Task.Delay(150);
        Assert.That(transport.OpenAttempts, Is.EqualTo(1));
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Disconnected));
    }

    [Test]
    public async Task Fault_Triggers_AutoReconnect_With_Backoff_And_Recovers()
    {
        var slave = new FakeModbusSlave();
        var transport = new FakeTransport();
        var dropNextRead = true;
        transport.Handler = async (request, cancellationToken) =>
        {
            if (dropNextRead && request.FunctionCode == 0x03)
            {
                dropNextRead = false;
                return null;
            }

            return await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        };

        var config = CreateConfig(
            enableWriteReadBack: false,
            requestTimeout: TimeSpan.FromMilliseconds(100),
            enableAutoReconnect: true,
            autoReconnectInitialDelay: TimeSpan.FromMilliseconds(100),
            autoReconnectMaxDelay: TimeSpan.FromMilliseconds(300),
            autoReconnectMaxAttempts: 3);

        await using var runtime = await ConnectAsync(transport, config);

        var failed = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(failed.IsSuccess, Is.False);
        Assert.That(failed.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.Timeout));

        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Reconnecting);
        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Connected && transport.OpenCount >= 2);

        var times = transport.OpenAttemptTimes;
        Assert.That(times.Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(times[1] - times[0], Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(80)));

        var recovered = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(recovered.IsSuccess, Is.True, recovered.Error.ToString());
    }

    [Test]
    public async Task AutoReconnect_Backoff_Stops_At_MaxAttempts_And_Enters_Faulted()
    {
        var slave = new FakeModbusSlave();
        var transport = new FakeTransport();
        var dropNextRead = true;
        transport.Handler = async (request, cancellationToken) =>
        {
            if (dropNextRead && request.FunctionCode == 0x03)
            {
                dropNextRead = false;
                return null;
            }

            return await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        };

        var config = CreateConfig(
            enableWriteReadBack: false,
            requestTimeout: TimeSpan.FromMilliseconds(100),
            enableAutoReconnect: true,
            autoReconnectInitialDelay: TimeSpan.FromMilliseconds(40),
            autoReconnectMaxDelay: TimeSpan.FromMilliseconds(100),
            autoReconnectMaxAttempts: 3);

        await using var runtime = await ConnectAsync(transport, config);
        transport.OpenException = new IOException("reconnect failed");

        var failed = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(failed.IsSuccess, Is.False);

        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Faulted);

        Assert.That(transport.OpenAttempts, Is.EqualTo(4));
        var times = transport.OpenAttemptTimes;
        var firstBackoff = times[2] - times[1];
        var secondBackoff = times[3] - times[2];
        Assert.That(firstBackoff, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(60)));
        Assert.That(secondBackoff, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(80)));
    }

    [Test]
    public async Task Manual_Disconnect_During_Reconnect_Stops_AutoReconnect()
    {
        var transport = new FakeTransport
        {
            Handler = (request, cancellationToken) => Task.FromResult<byte[]?>(null)
        };
        var config = CreateConfig(
            enableWriteReadBack: false,
            requestTimeout: TimeSpan.FromMilliseconds(100),
            enableAutoReconnect: true,
            autoReconnectInitialDelay: TimeSpan.FromMilliseconds(300),
            autoReconnectMaxDelay: TimeSpan.FromMilliseconds(300),
            autoReconnectMaxAttempts: 3);

        await using var runtime = await ConnectAsync(transport, config);

        var failed = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(failed.IsSuccess, Is.False);

        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Reconnecting);
        var disconnect = await runtime.DisconnectAsync().WaitAsync(TEST_TIMEOUT);
        Assert.That(disconnect.IsSuccess, Is.True);
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Disconnected));

        await Task.Delay(450);
        Assert.That(transport.OpenAttempts, Is.EqualTo(1));
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Disconnected));
    }

    [Test]
    public async Task Manual_Connect_During_Reconnect_Cancels_Backoff_And_Connects_Immediately()
    {
        var slave = new FakeModbusSlave();
        var transport = new FakeTransport();
        var dropNextRead = true;
        transport.Handler = async (request, cancellationToken) =>
        {
            if (dropNextRead && request.FunctionCode == 0x03)
            {
                dropNextRead = false;
                return null;
            }

            return await slave.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        };

        var config = CreateConfig(
            enableWriteReadBack: false,
            requestTimeout: TimeSpan.FromMilliseconds(100),
            enableAutoReconnect: true,
            autoReconnectInitialDelay: TimeSpan.FromMilliseconds(1000),
            autoReconnectMaxDelay: TimeSpan.FromMilliseconds(1000),
            autoReconnectMaxAttempts: 3);

        await using var runtime = await ConnectAsync(transport, config);

        var failed = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(failed.IsSuccess, Is.False);

        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Reconnecting);

        var stopwatch = Stopwatch.StartNew();
        var reconnect = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);
        stopwatch.Stop();

        Assert.That(reconnect.IsSuccess, Is.True, reconnect.Error.ToString());
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Connected));
        Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromMilliseconds(700)));
        Assert.That(transport.OpenCount, Is.EqualTo(2));

        var read = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(read.IsSuccess, Is.True, read.Error.ToString());
    }

    private static ModbusConnectionConfig CreateConfig(
        bool enableWriteReadBack = true,
        TimeSpan? requestTimeout = null,
        int normalPriorityQueueCapacity = ModbusConnectionConfig.DEFAULT_NORMAL_PRIORITY_QUEUE_CAPACITY,
        bool enableAutoReconnect = false,
        TimeSpan? autoReconnectInitialDelay = null,
        TimeSpan? autoReconnectMaxDelay = null,
        int autoReconnectMaxAttempts = ModbusConnectionConfig.DEFAULT_AUTO_RECONNECT_MAX_ATTEMPTS)
    {
        return new ModbusConnectionConfig(
            "conn-1",
            "127.0.0.1",
            new[]
            {
                new ModbusDeviceConfig("dev-1", 1),
                new ModbusDeviceConfig("dev-2", 2)
            },
            port: 8686,
            requestTimeout: requestTimeout ?? TimeSpan.FromSeconds(2),
            normalPriorityQueueCapacity: normalPriorityQueueCapacity,
            enableWriteReadBack: enableWriteReadBack,
            enableAutoReconnect: enableAutoReconnect,
            autoReconnectInitialDelay: autoReconnectInitialDelay,
            autoReconnectMaxDelay: autoReconnectMaxDelay,
            autoReconnectMaxAttempts: autoReconnectMaxAttempts);
    }

    private static async Task<ModbusConnectionRuntime> ConnectAsync(FakeTransport transport, ModbusConnectionConfig config)
    {
        var runtime = new ModbusConnectionRuntime(config, transport, TestLogger.Create<ModbusConnectionRuntime>());
        var result = await runtime.ConnectAsync().WaitAsync(TEST_TIMEOUT);
        Assert.That(result.IsSuccess, Is.True, result.Error.ToString());
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Connected));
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
