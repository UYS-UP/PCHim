using System.Diagnostics;
using System.Text;
using Him.Protocol.Modbus;
using Him.Protocol.Modbus.Protocol;
using NUnit.Framework;

namespace Him.Tests.Protocol.Modbus;

[TestFixture]
public class ModbusConnectionRuntimeSerialTests
{
    private static readonly TimeSpan TEST_TIMEOUT = TimeSpan.FromSeconds(5);

    [TestCase(ModbusFrameMode.Rtu)]
    [TestCase(ModbusFrameMode.Ascii)]
    public async Task CommonFunctions_Work_With_WriteReadBack(ModbusFrameMode mode)
    {
        var slave = new FakeModbusSlave();
        var transport = new FakeSerialTransport
        {
            Handler = mode == ModbusFrameMode.Rtu
                ? SerialTestFrames.CreateRtuSlaveHandler(slave)
                : SerialTestFrames.CreateAsciiSlaveHandler(slave)
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig(mode));

        var holding = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 2).WaitAsync(TEST_TIMEOUT);
        Assert.That(holding.IsSuccess, Is.True, holding.Error.ToString());
        Assert.That(holding.Value, Is.EqualTo(new ushort[] { 0, 0 }));

        var beforeWrite = transport.Requests.Count;
        var write = await runtime.WriteSingleRegisterAsync("dev-1", 5, 0x1234).WaitAsync(TEST_TIMEOUT);
        Assert.That(write.IsSuccess, Is.True, write.Error.ToString());
        Assert.That(transport.Requests.Count - beforeWrite, Is.EqualTo(2));

        var writeFunctions = transport.Requests.Skip(beforeWrite).Select(r => DecodeRequest(mode, r).Pdu[0]).ToArray();
        Assert.That(writeFunctions, Is.EqualTo(new byte[] { 0x06, 0x03 }));

        holding = await runtime.ReadHoldingRegistersAsync("dev-1", 5, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(holding.IsSuccess, Is.True, holding.Error.ToString());
        Assert.That(holding.Value, Is.EqualTo(new ushort[] { 0x1234 }));

        var writeMultiple = await runtime.WriteMultipleRegistersAsync("dev-1", 6, new ushort[] { 1, 2, 3 }).WaitAsync(TEST_TIMEOUT);
        Assert.That(writeMultiple.IsSuccess, Is.True, writeMultiple.Error.ToString());

        holding = await runtime.ReadHoldingRegistersAsync("dev-1", 6, 3).WaitAsync(TEST_TIMEOUT);
        Assert.That(holding.IsSuccess, Is.True, holding.Error.ToString());
        Assert.That(holding.Value, Is.EqualTo(new ushort[] { 1, 2, 3 }));

        var writeCoils = await runtime.WriteMultipleCoilsAsync("dev-1", 8, new[] { true, false, true, true }).WaitAsync(TEST_TIMEOUT);
        Assert.That(writeCoils.IsSuccess, Is.True, writeCoils.Error.ToString());

        var coils = await runtime.ReadCoilsAsync("dev-1", 8, 4).WaitAsync(TEST_TIMEOUT);
        Assert.That(coils.IsSuccess, Is.True, coils.Error.ToString());
        Assert.That(coils.Value, Is.EqualTo(new[] { true, false, true, true }));

        var inputRegisters = await runtime.ReadInputRegistersAsync("dev-2", 0, 3).WaitAsync(TEST_TIMEOUT);
        Assert.That(inputRegisters.IsSuccess, Is.True, inputRegisters.Error.ToString());
        Assert.That(inputRegisters.Value, Is.EqualTo(new ushort[] { 200, 201, 202 }));

        var snapshot = runtime.DeviceManager.GetDevices().Single(d => d.DeviceId == "dev-1").Snapshot;
        Assert.That(snapshot.Status, Is.EqualTo(ModbusDeviceStatus.Online));

        var disconnect = await runtime.DisconnectAsync().WaitAsync(TEST_TIMEOUT);
        Assert.That(disconnect.IsSuccess, Is.True);
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Disconnected));
    }

    [TestCase(ModbusFrameMode.Rtu)]
    [TestCase(ModbusFrameMode.Ascii)]
    public async Task SplitAndStickyResponses_AreHandled(ModbusFrameMode mode)
    {
        var slave = new FakeModbusSlave();
        var transport = new FakeSerialTransport
        {
            Handler = mode == ModbusFrameMode.Rtu
                ? SerialTestFrames.CreateRtuSlaveHandler(slave)
                : SerialTestFrames.CreateAsciiSlaveHandler(slave)
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig(mode));

        transport.ChunkSplitter = response => SplitEvery(response, 1);
        var split = await runtime.ReadHoldingRegistersAsync("dev-1", 5, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(split.IsSuccess, Is.True, split.Error.ToString());

        transport.ChunkSplitter = response => new[] { response.Concat(new byte[] { 0x7E, 0x7E, 0x7E }).ToArray() };
        var sticky = await runtime.ReadHoldingRegistersAsync("dev-1", 5, 1).WaitAsync(TEST_TIMEOUT);
        Assert.That(sticky.IsSuccess, Is.True, sticky.Error.ToString());
    }

    [TestCase(ModbusFrameMode.Rtu)]
    [TestCase(ModbusFrameMode.Ascii)]
    public async Task DeviceException_Returns_DeviceError_And_Keeps_Connection_Connected(ModbusFrameMode mode)
    {
        var transport = new FakeSerialTransport
        {
            Handler = (requestAdu, cancellationToken) =>
            {
                byte unitId;
                byte[] requestPdu;
                if (mode == ModbusFrameMode.Rtu)
                {
                    SerialTestFrames.DecodeRtuRequest(requestAdu, out unitId, out requestPdu);
                    return Task.FromResult<byte[]?>(SerialTestFrames.BuildRtuResponse(
                        unitId,
                        FakeModbusSlave.BuildExceptionResponse(requestPdu[0], 2)));
                }

                SerialTestFrames.DecodeAsciiRequest(requestAdu, out unitId, out requestPdu);
                return Task.FromResult<byte[]?>(SerialTestFrames.BuildAsciiResponse(
                    unitId,
                    FakeModbusSlave.BuildExceptionResponse(requestPdu[0], 2)));
            }
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig(mode, enableWriteReadBack: false));

        var result = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error.Category, Is.EqualTo(ModbusErrorCategory.Device));
        Assert.That(result.Error.DeviceError, Is.EqualTo(ModbusDeviceError.IllegalDataAddress));
        Assert.That(runtime.State, Is.EqualTo(ModbusConnectionState.Connected));
    }

    [TestCase(ModbusFrameMode.Rtu)]
    [TestCase(ModbusFrameMode.Ascii)]
    public async Task InvalidChecksum_Returns_ProtocolViolation_And_Faults_Connection(ModbusFrameMode mode)
    {
        var transport = new FakeSerialTransport
        {
            Handler = (requestAdu, cancellationToken) =>
            {
                byte unitId;
                byte[] requestPdu;
                var responsePdu = new byte[] { 0x03, 0x02, 0x00, 0x01 };

                if (mode == ModbusFrameMode.Rtu)
                {
                    SerialTestFrames.DecodeRtuRequest(requestAdu, out unitId, out requestPdu);
                    var frame = SerialTestFrames.BuildRtuResponse(unitId, responsePdu);
                    frame[frame.Length - 1] ^= 0xFF;
                    return Task.FromResult<byte[]?>(frame);
                }

                SerialTestFrames.DecodeAsciiRequest(requestAdu, out unitId, out requestPdu);
                return Task.FromResult<byte[]?>(SerialTestFrames.BuildAsciiResponse(unitId, responsePdu, corruptLrc: true));
            }
        };

        await using var runtime = await ConnectAsync(transport, CreateConfig(mode, enableWriteReadBack: false));

        var result = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1).WaitAsync(TEST_TIMEOUT);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error.Category, Is.EqualTo(ModbusErrorCategory.Connection));
        Assert.That(result.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.ProtocolViolation));
        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Faulted);
    }

    [TestCase(ModbusFrameMode.Rtu)]
    [TestCase(ModbusFrameMode.Ascii)]
    public async Task ResidualPartialFrame_TimesOut_ClearsBuffer_And_Faults_Connection(ModbusFrameMode mode)
    {
        var transport = new FakeSerialTransport
        {
            Handler = (requestAdu, cancellationToken) =>
            {
                var partial = mode == ModbusFrameMode.Rtu
                    ? new byte[] { 0x01, 0x03, 0x04 }
                    : Encoding.ASCII.GetBytes(":010304");
                return Task.FromResult<byte[]?>(partial);
            }
        };

        await using var runtime = await ConnectAsync(
            transport,
            CreateConfig(
                mode,
                enableWriteReadBack: false,
                interFrameSilenceTimeout: TimeSpan.FromMilliseconds(20),
                residualFrameTimeout: TimeSpan.FromMilliseconds(100)));

        var stopwatch = Stopwatch.StartNew();
        var result = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 2).WaitAsync(TEST_TIMEOUT);
        stopwatch.Stop();

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error.Category, Is.EqualTo(ModbusErrorCategory.Connection));
        Assert.That(result.Error.ConnectionError, Is.EqualTo(ModbusConnectionError.Timeout));
        Assert.That(result.Error.Message, Does.Contain("残帧"));
        Assert.That(stopwatch.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(70)));
        Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromMilliseconds(1500)));
        await WaitUntilAsync(() => runtime.State == ModbusConnectionState.Faulted);
    }

    private static (byte UnitId, byte[] Pdu) DecodeRequest(ModbusFrameMode mode, byte[] requestAdu)
    {
        if (mode == ModbusFrameMode.Rtu)
        {
            SerialTestFrames.DecodeRtuRequest(requestAdu, out var unitId, out var pdu);
            return (unitId, pdu);
        }

        SerialTestFrames.DecodeAsciiRequest(requestAdu, out var asciiUnitId, out var asciiPdu);
        return (asciiUnitId, asciiPdu);
    }

    private static IReadOnlyList<byte[]> SplitEvery(byte[] data, int chunkSize)
    {
        var chunks = new List<byte[]>();
        for (var offset = 0; offset < data.Length; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, data.Length - offset);
            var chunk = new byte[count];
            Array.Copy(data, offset, chunk, 0, count);
            chunks.Add(chunk);
        }

        return chunks;
    }

    private static ModbusConnectionConfig CreateConfig(
        ModbusFrameMode mode,
        bool enableWriteReadBack = true,
        TimeSpan? interFrameSilenceTimeout = null,
        TimeSpan? residualFrameTimeout = null)
    {
        var serialPort = new SerialPortConfig(
            "COM10",
            rtsEnable: true,
            readSliceTimeout: TimeSpan.FromMilliseconds(10),
            interFrameSilenceTimeout: interFrameSilenceTimeout ?? TimeSpan.FromMilliseconds(20),
            residualFrameTimeout: residualFrameTimeout ?? TimeSpan.FromMilliseconds(100));

        return new ModbusConnectionConfig(
            mode == ModbusFrameMode.Rtu ? "conn-rtu" : "conn-ascii",
            serialPort,
            mode,
            new[]
            {
                new ModbusDeviceConfig("dev-1", 1),
                new ModbusDeviceConfig("dev-2", 2)
            },
            requestTimeout: TimeSpan.FromSeconds(2),
            enableWriteReadBack: enableWriteReadBack,
            enableAutoReconnect: false);
    }

    private static async Task<ModbusConnectionRuntime> ConnectAsync(FakeSerialTransport transport, ModbusConnectionConfig config)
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
