using System.Diagnostics;
using Him.Acquisition;
using Him.Core.Points;
using Him.Modbus;
using Him.S7;
using Him.Storage;
using Him.Tests.S7;
using NUnit.Framework;

namespace Him.Tests.Acquisition;

[TestFixture]
public class AcquisitionTests
{
    [Test]
    public void ModbusPlanner_Merges_Contiguous_Addresses_Within_Same_Bucket()
    {
        var points = new[]
        {
            ModbusPoint(1, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 0, PointValueKind.UInt16, 1000),
            ModbusPoint(2, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 2, PointValueKind.UInt16, 1000),
            ModbusPoint(3, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 1, PointValueKind.UInt16, 1000),
            ModbusPoint(4, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 10, PointValueKind.UInt16, 1000),
            ModbusPoint(5, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 4, PointValueKind.UInt16, 500),
            ModbusPoint(6, "dev-1", 2, ModbusAcquisitionRegisterType.HoldingRegister, 0, PointValueKind.UInt16, 1000),
            ModbusPoint(7, "dev-1", 1, ModbusAcquisitionRegisterType.InputRegister, 0, PointValueKind.UInt16, 1000)
        };

        var groups = ModbusAcquisitionPlanner.Build(points);

        var merged = groups.Single(g =>
            g.DeviceId == "dev-1" && g.UnitId == 1 &&
            g.RegisterType == ModbusAcquisitionRegisterType.HoldingRegister && g.IntervalMs == 1000 &&
            g.StartAddress == 0);
        Assert.That(merged.Quantity, Is.EqualTo(3));
        Assert.That(merged.Points.Count, Is.EqualTo(3));
        Assert.That(groups.Any(g => g.StartAddress == 10 && g.IntervalMs == 1000), Is.True);
        Assert.That(groups.Any(g => g.IntervalMs == 500 && g.StartAddress == 4), Is.True);
        Assert.That(groups.Any(g => g.UnitId == 2), Is.True);
        Assert.That(groups.Any(g => g.RegisterType == ModbusAcquisitionRegisterType.InputRegister), Is.True);
    }

    [Test]
    public void ModbusPlanner_Splits_Group_When_Quantity_Exceeds_Protocol_Limit()
    {
        var points = new ModbusAcquisitionPoint[130];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = ModbusPoint(i + 1, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, i, PointValueKind.UInt16, 1000);
        }

        var groups = ModbusAcquisitionPlanner.Build(points);

        Assert.That(groups.Count, Is.EqualTo(2));
        Assert.That(groups[0].Quantity, Is.EqualTo(125));
        Assert.That(groups[1].Quantity, Is.EqualTo(5));
        Assert.That(groups[0].StartAddress, Is.EqualTo(0));
        Assert.That(groups[1].StartAddress, Is.EqualTo(125));
    }

    [Test]
    public void PointValueCodec_Decodes_Modbus_ByteOrders_And_Types()
    {
        var bigEndian = ModbusPoint(1, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 0, PointValueKind.Float32, 1000, PointByteOrder.BigEndian);
        var wordSwap = ModbusPoint(2, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 0, PointValueKind.Float32, 1000, PointByteOrder.BigEndianWordSwap);
        var littleEndian = ModbusPoint(3, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 0, PointValueKind.Float32, 1000, PointByteOrder.LittleEndian);
        var byteSwap = ModbusPoint(4, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 0, PointValueKind.Float32, 1000, PointByteOrder.LittleEndianByteSwap);

        Assert.That(PointValueCodec.DecodeModbusRegisters(bigEndian, new ushort[] { 0x4289, 0x0000 }, 0).GetSingle(), Is.EqualTo(68.5f));
        Assert.That(PointValueCodec.DecodeModbusRegisters(wordSwap, new ushort[] { 0x0000, 0x4289 }, 0).GetSingle(), Is.EqualTo(68.5f));
        Assert.That(PointValueCodec.DecodeModbusRegisters(littleEndian, new ushort[] { 0x0000, 0x8942 }, 0).GetSingle(), Is.EqualTo(68.5f));
        Assert.That(PointValueCodec.DecodeModbusRegisters(byteSwap, new ushort[] { 0x8942, 0x0000 }, 0).GetSingle(), Is.EqualTo(68.5f));

        var stringPoint = ModbusPoint(5, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 0, PointValueKind.String, 1000, PointByteOrder.BigEndian, length: 4);
        Assert.That(
            PointValueCodec.DecodeModbusRegisters(stringPoint, new ushort[] { 0x4142, 0x4344 }, 0).GetString(),
            Is.EqualTo("ABCD"));
    }

    [Test]
    public void PointValueCodec_Decodes_S7_Data_With_ByteOrder()
    {
        var boolPoint = S7Point(1, PointValueKind.Bool, 0, 0, 0, 1);
        Assert.That(PointValueCodec.DecodeS7(boolPoint, new byte[] { 0x03 }).GetBoolean(), Is.True);
        Assert.That(PointValueCodec.DecodeS7(S7Point(2, PointValueKind.Bool, 0, 2, 0, 1), new byte[] { 0x03 }).GetBoolean(), Is.False);

        var realPoint = S7Point(3, PointValueKind.Float32, 10, 0, 0, 4);
        Assert.That(PointValueCodec.DecodeS7(realPoint, new byte[] { 0x42, 0x89, 0x00, 0x00 }).GetSingle(), Is.EqualTo(68.5f));

        var stringPoint = S7Point(4, PointValueKind.String, 30, 0, 20, 22);
        var stringBytes = new byte[22];
        stringBytes[0] = 20;
        stringBytes[1] = 4;
        stringBytes[2] = (byte)'T';
        stringBytes[3] = (byte)'e';
        stringBytes[4] = (byte)'s';
        stringBytes[5] = (byte)'t';
        Assert.That(PointValueCodec.DecodeS7(stringPoint, stringBytes).GetString(), Is.EqualTo("Test"));
    }

    [Test]
    public async Task ModbusSource_Reads_Input_Registers_And_Creates_Samples()
    {
        var slave = new FakeModbusSlave();
        var transport = new FakeTransport { Handler = slave.HandleAsync };
        var config = new ModbusConnectionConfig(
            "conn-1",
            "127.0.0.1",
            new[] { new ModbusDeviceConfig("dev-1", 1) },
            port: 8686,
            requestTimeout: TimeSpan.FromSeconds(2),
            enableAutoReconnect: false);
        await using var runtime = new ModbusConnectionRuntime(config, transport, TestLogger.Create<ModbusConnectionRuntime>());
        var connect = await runtime.ConnectAsync();
        Assert.That(connect.IsSuccess, Is.True);

        var time = new TestTimeProvider();
        var points = new[]
        {
            ModbusPoint(1, "dev-1", 1, ModbusAcquisitionRegisterType.InputRegister, 0, PointValueKind.UInt16, 1000),
            ModbusPoint(2, "dev-1", 1, ModbusAcquisitionRegisterType.InputRegister, 1, PointValueKind.UInt16, 1000)
        };
        var source = new ModbusAcquisitionSource(runtime, points, time);
        var groups = source.BuildGroups();
        var result = await source.ExecuteAsync(groups[0], CancellationToken.None);

        Assert.That(result.Samples.Count, Is.EqualTo(2));
        Assert.That(result.Samples[0].Value.GetUInt16(), Is.EqualTo(100));
        Assert.That(result.Samples[1].Value.GetUInt16(), Is.EqualTo(101));
        Assert.That(result.Samples[0].Quality, Is.EqualTo(PointQuality.Good));
        Assert.That(result.Samples[0].DataType, Is.EqualTo(PointValueKind.UInt16));
    }

    [Test]
    public async Task S7Source_Reads_DB1_Items_And_Creates_Samples()
    {
        var slave = new FakeS7Slave();
        var transport = new FakeS7Transport { Handler = slave.HandleAsync };
        var config = new S7ConnectionConfig(
            "s7-conn-1",
            "192.168.0.1",
            new[] { new S7DeviceConfig("s7-dev-1") },
            requestTimeout: TimeSpan.FromSeconds(2),
            enableAutoReconnect: false);
        await using var runtime = new S7ConnectionRuntime(config, transport, TestLogger.Create<S7ConnectionRuntime>());
        var connect = await runtime.ConnectAsync();
        Assert.That(connect.IsSuccess, Is.True);

        var time = new TestTimeProvider();
        var points = new[]
        {
            S7Point(1, PointValueKind.Bool, 0, 0, 0, 1),
            S7Point(2, PointValueKind.Int16, 2, 0, 0, 2),
            S7Point(3, PointValueKind.Float32, 10, 0, 0, 4),
            S7Point(4, PointValueKind.String, 30, 0, 20, 22)
        };
        var source = new S7AcquisitionSource(runtime, points, time);
        var groups = source.BuildGroups();
        var result = await source.ExecuteAsync(groups[0], CancellationToken.None);

        Assert.That(result.Samples.Count, Is.EqualTo(4));
        Assert.That(result.Samples[0].Value.GetBoolean(), Is.True);
        Assert.That(result.Samples[1].Value.GetInt16(), Is.EqualTo((short)125));
        Assert.That(result.Samples[2].Value.GetSingle(), Is.EqualTo(68.5f));
        Assert.That(result.Samples[3].Value.GetString(), Is.EqualTo("B20261218-01"));
    }

    [Test]
    public async Task Scheduler_Runs_Serially_And_Skips_Missed_Cycles()
    {
        var time = new TestTimeProvider();
        await using var storage = new PointStorage(time);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FakeSource(time, gate.Task);
        var service = new AcquisitionService(storage, new[] { source }, time);
        service.Start();

        await WaitUntilAsync(() => source.CallCount == 1);
        Assert.That(source.ActiveCount, Is.EqualTo(1));

        // 首次采集尚未结束，推进 350ms 模拟已经错过三个周期。
        time.Advance(TimeSpan.FromMilliseconds(350));
        gate.TrySetResult(true);

        await WaitUntilAsync(() => source.CallCount == 1 && source.ActiveCount == 0);
        var secondCallTime = time.GetUtcNow();
        Assert.That(secondCallTime, Is.EqualTo(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(350)));

        time.Advance(TimeSpan.FromMilliseconds(50));
        await WaitUntilAsync(() => source.CallCount == 2);
        await storage.FlushAsync();
        Assert.That(storage.Current.Count, Is.EqualTo(1));

        await service.StopAsync();
    }

    private static ModbusAcquisitionPoint ModbusPoint(
        int index,
        string deviceId,
        byte unitId,
        ModbusAcquisitionRegisterType registerType,
        int address,
        PointValueKind dataType,
        int intervalMs,
        PointByteOrder byteOrder = PointByteOrder.BigEndian,
        int length = 0)
    {
        return new ModbusAcquisitionPoint(
            new PointKey("conn-1", deviceId, $"pt-{index}"),
            index,
            $"pt-{index}",
            string.Empty,
            PointAccess.ReadOnly,
            dataType,
            length,
            byteOrder,
            intervalMs,
            deviceId,
            unitId,
            registerType,
            address);
    }

    private static S7AcquisitionPoint S7Point(
        int index,
        PointValueKind dataType,
        int byteOffset,
        int bitOffset,
        int dbNumber,
        int byteLength)
    {
        var length = dataType == PointValueKind.String || dataType == PointValueKind.Bytes
            ? byteLength - (dataType == PointValueKind.String ? 2 : 0)
            : 0;
        return new S7AcquisitionPoint(
            new PointKey("s7-conn-1", "s7-dev-1", $"s7-pt-{index}"),
            index,
            $"s7-pt-{index}",
            string.Empty,
            PointAccess.ReadOnly,
            dataType,
            length,
            PointByteOrder.BigEndian,
            1000,
            "s7-dev-1",
            S7AcquisitionArea.DataBlock,
            1,
            byteOffset,
            bitOffset);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed > TimeSpan.FromSeconds(5))
            {
                Assert.Fail("等待条件超时。");
            }

            await Task.Delay(10);
        }
    }

    private sealed class FakeSource : IAcquisitionSource
    {
        private readonly TestTimeProvider _timeProvider;
        private readonly Task _gate;
        private int _callCount;
        private int _activeCount;

        public FakeSource(TestTimeProvider timeProvider, Task gate)
        {
            _timeProvider = timeProvider;
            _gate = gate;
        }

        public string ConnectionId => "conn-1";

        public int CallCount => Volatile.Read(ref _callCount);

        public int ActiveCount => Volatile.Read(ref _activeCount);

        public IReadOnlyList<AcquisitionPlanGroup> BuildGroups()
        {
            var point = new ModbusAcquisitionPoint(
                new PointKey("conn-1", "dev-1", "pt-1"),
                1,
                "pt-1",
                string.Empty,
                PointAccess.ReadOnly,
                PointValueKind.Int32,
                0,
                PointByteOrder.BigEndian,
                100,
                "dev-1",
                1,
                ModbusAcquisitionRegisterType.HoldingRegister,
                0);
            var group = new ModbusAcquisitionGroup("g1", 100, new[] { point }, "dev-1", 1, ModbusAcquisitionRegisterType.HoldingRegister, 0, 1);
            return new AcquisitionPlanGroup[] { group };
        }

        public async Task<AcquisitionGroupResult> ExecuteAsync(AcquisitionPlanGroup group, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _callCount);
            Interlocked.Increment(ref _activeCount);
            try
            {
                if (CallCount == 1)
                {
                    await _gate.WaitAsync(cancellationToken);
                }

                var sample = new PointSample(
                    "conn-1",
                    "dev-1",
                    "pt-1",
                    "pt-1",
                    string.Empty,
                    PointValueKind.Int32,
                    PointValue.FromInt32(CallCount),
                    PointQuality.Good,
                    _timeProvider.GetUtcNow().UtcDateTime,
                    CallCount,
                    TimeSpan.Zero);
                return new AcquisitionGroupResult(new[] { sample });
            }
            finally
            {
                Interlocked.Decrement(ref _activeCount);
            }
        }
    }
}
