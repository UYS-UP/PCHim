using System.IO.Ports;
using System.Net;
using Him.Modbus;
using Him.Connections.Transport;
using Him.Modbus.Transport;
using Him.S7;
using Microsoft.Extensions.Logging;
using NLog.Extensions.Logging;

namespace Him.ConsoleTests;

internal static class Program
{
    private const string TEST_HOST = "127.0.0.1";
    private const int TEST_PORT = 8686;

    private static async Task<int> Main()
    {
        using var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddNLog();
        });

        try
        {
            var config = new ModbusConnectionConfig(
                "conn-1",
                TEST_HOST,
                new[]
                {
                    new ModbusDeviceConfig("dev-1", 1),
                    new ModbusDeviceConfig("dev-2", 2)
                },
                port: TEST_PORT,
                requestTimeout: TimeSpan.FromSeconds(2));

            var errors = config.Validate();
            Ensure(errors.Count == 0, "配置校验失败: " + string.Join(" ", errors));

            await using var server = new MockModbusTcpServer(IPAddress.Loopback, TEST_PORT);
            await using var transport = new TcpTransport(config.Host, config.Port, loggerFactory.CreateLogger<TcpTransport>());
            await using var runtime = new ModbusConnectionRuntime(
                config,
                transport,
                loggerFactory.CreateLogger<ModbusConnectionRuntime>());

            var connectResult = await runtime.ConnectAsync();
            Ensure(connectResult.IsSuccess, "连接失败: " + connectResult.Error);

            var coils = await runtime.ReadCoilsAsync("dev-1", 0, 8);
            Ensure(coils.IsSuccess && coils.Value.All(v => !v), "FC01 初始线圈读取失败: " + coils.Error);

            var writeCoil = await runtime.WriteSingleCoilAsync("dev-1", 3, true);
            Ensure(writeCoil.IsSuccess, "FC05 写单线圈失败: " + writeCoil.Error);

            coils = await runtime.ReadCoilsAsync("dev-1", 0, 8);
            Ensure(coils.IsSuccess && coils.Value[3] && coils.Value.Count(v => v) == 1, "FC01 线圈回读失败。");

            var writeCoils = await runtime.WriteMultipleCoilsAsync("dev-1", 8, new[] { true, false, true, true });
            Ensure(writeCoils.IsSuccess, "FC15 写多线圈失败: " + writeCoils.Error);

            coils = await runtime.ReadCoilsAsync("dev-1", 8, 4);
            Ensure(coils.IsSuccess && coils.Value.SequenceEqual(new[] { true, false, true, true }), "FC01 多线圈回读失败。");

            var discreteInputs = await runtime.ReadDiscreteInputsAsync("dev-1", 0, 5);
            Ensure(
                discreteInputs.IsSuccess && discreteInputs.Value.SequenceEqual(new[] { true, false, true, false, true }),
                "FC02 离散输入读取失败: " + discreteInputs.Error);

            var writeRegister = await runtime.WriteSingleRegisterAsync("dev-1", 5, 0x1234);
            Ensure(writeRegister.IsSuccess, "FC06 写单寄存器失败: " + writeRegister.Error);

            var holding = await runtime.ReadHoldingRegistersAsync("dev-1", 5, 1);
            Ensure(holding.IsSuccess && holding.Value.SequenceEqual(new ushort[] { 0x1234 }), "FC03 单寄存器回读失败。");

            var writeRegisters = await runtime.WriteMultipleRegistersAsync("dev-1", 6, new ushort[] { 1, 2, 3 });
            Ensure(writeRegisters.IsSuccess, "FC16 写多寄存器失败: " + writeRegisters.Error);

            holding = await runtime.ReadHoldingRegistersAsync("dev-1", 6, 3);
            Ensure(holding.IsSuccess && holding.Value.SequenceEqual(new ushort[] { 1, 2, 3 }), "FC03 多寄存器回读失败。");

            var otherDeviceHolding = await runtime.ReadHoldingRegistersAsync("dev-2", 5, 1);
            Ensure(otherDeviceHolding.IsSuccess && otherDeviceHolding.Value[0] == 0, "设备隔离验证失败。");

            var inputRegisters = await runtime.ReadInputRegistersAsync("dev-2", 0, 3);
            Ensure(
                inputRegisters.IsSuccess && inputRegisters.Value.SequenceEqual(new ushort[] { 200, 201, 202 }),
                "FC04 输入寄存器读取失败: " + inputRegisters.Error);

            var disconnectResult = await runtime.DisconnectAsync();
            Ensure(disconnectResult.IsSuccess, "断开连接失败: " + disconnectResult.Error);

            var afterDisconnect = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 1);
            Ensure(
                !afterDisconnect.IsSuccess && afterDisconnect.Error.ConnectionError == ModbusConnectionError.NotConnected,
                "断线后请求应返回 NotConnected。");

            await RunSerialTestsAsync(loggerFactory);
            await RunS7TestsAsync(loggerFactory);

            Console.WriteLine("ConsoleTests 全部通过。");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ConsoleTests 失败: " + ex);
            return 1;
        }
    }

    private static async Task RunSerialTestsAsync(ILoggerFactory loggerFactory)
    {
        var ports = SerialPort.GetPortNames();
        if (!ports.Contains("COM10") || !ports.Contains("COM11"))
        {
            Console.WriteLine("未检测到 COM10/COM11 虚拟串口对，跳过串口 ConsoleTests。");
            return;
        }

        await RunSerialModeAsync(loggerFactory, ModbusFrameMode.Rtu, rtsEnable: true);
        await RunSerialModeAsync(loggerFactory, ModbusFrameMode.Ascii, rtsEnable: false);
    }

    private static async Task RunSerialModeAsync(ILoggerFactory loggerFactory, ModbusFrameMode mode, bool rtsEnable)
    {
        var serialConfig = new SerialPortConfig(
            "COM10",
            baudRate: 9600,
            parity: Parity.None,
            dataBits: 8,
            stopBits: StopBits.One,
            handshake: Handshake.None,
            rtsEnable: rtsEnable);

        var connectionConfig = new ModbusConnectionConfig(
            mode == ModbusFrameMode.Rtu ? "serial-rtu" : "serial-ascii",
            serialConfig,
            mode,
            new[]
            {
                new ModbusDeviceConfig("dev-1", 1),
                new ModbusDeviceConfig("dev-2", 2)
            },
            requestTimeout: TimeSpan.FromSeconds(2));

        var errors = connectionConfig.Validate();
        Ensure(errors.Count == 0, "串口配置校验失败: " + string.Join(" ", errors));

        await using var slave = new MockSerialModbusSlave("COM11", serialConfig, mode);
        await using var transport = new SerialTransport(serialConfig, loggerFactory.CreateLogger<SerialTransport>());
        await using var runtime = new ModbusConnectionRuntime(
            connectionConfig,
            transport,
            loggerFactory.CreateLogger<ModbusConnectionRuntime>());

        var connectResult = await runtime.ConnectAsync();
        Ensure(connectResult.IsSuccess, $"{mode} 串口连接失败: " + connectResult.Error);

        var holding = await runtime.ReadHoldingRegistersAsync("dev-1", 0, 2);
        Ensure(holding.IsSuccess && holding.Value.SequenceEqual(new ushort[] { 0, 0 }), $"{mode} 串口读取保持寄存器失败: " + holding.Error);

        var write = await runtime.WriteSingleRegisterAsync("dev-1", 5, 0x1234);
        Ensure(write.IsSuccess, $"{mode} 串口写单寄存器失败: " + write.Error);

        holding = await runtime.ReadHoldingRegistersAsync("dev-1", 5, 1);
        Ensure(holding.IsSuccess && holding.Value[0] == 0x1234, $"{mode} 串口写后回读失败。");

        var writeMultiple = await runtime.WriteMultipleRegistersAsync("dev-2", 10, new ushort[] { 11, 22, 33 });
        Ensure(writeMultiple.IsSuccess, $"{mode} 串口写多寄存器失败: " + writeMultiple.Error);

        var otherHolding = await runtime.ReadHoldingRegistersAsync("dev-2", 10, 3);
        Ensure(otherHolding.IsSuccess && otherHolding.Value.SequenceEqual(new ushort[] { 11, 22, 33 }), $"{mode} 串口多寄存器回读失败。");

        var writeCoil = await runtime.WriteSingleCoilAsync("dev-1", 3, true);
        Ensure(writeCoil.IsSuccess, $"{mode} 串口写单线圈失败: " + writeCoil.Error);

        var coils = await runtime.ReadCoilsAsync("dev-1", 0, 8);
        Ensure(coils.IsSuccess && coils.Value[3], $"{mode} 串口线圈回读失败。");

        var inputRegisters = await runtime.ReadInputRegistersAsync("dev-2", 0, 2);
        Ensure(inputRegisters.IsSuccess && inputRegisters.Value.SequenceEqual(new ushort[] { 200, 201 }), $"{mode} 串口输入寄存器读取失败: " + inputRegisters.Error);

        var disconnectResult = await runtime.DisconnectAsync();
        Ensure(disconnectResult.IsSuccess, $"{mode} 串口断开失败: " + disconnectResult.Error);

        Console.WriteLine($"{mode} 串口 ConsoleTests 通过 (COM10<->COM11, RtsEnable={rtsEnable})。");
    }

    private static async Task RunS7TestsAsync(ILoggerFactory loggerFactory)
    {
        var config = new S7ConnectionConfig(
            "s7-conn-1",
            "192.168.0.1",
            new[] { new S7DeviceConfig("s7-dev-1") },
            port: 102,
            rack: 0,
            slot: 1,
            requestTimeout: TimeSpan.FromSeconds(3));

        var errors = config.Validate();
        Ensure(errors.Count == 0, "S7 配置校验失败: " + string.Join(" ", errors));

        await using var transport = new TcpTransport(config.Host, config.Port, loggerFactory.CreateLogger<TcpTransport>());
        await using var runtime = new S7ConnectionRuntime(
            config,
            transport,
            loggerFactory.CreateLogger<S7ConnectionRuntime>());

        var connect = await runtime.ConnectAsync();
        Ensure(connect.IsSuccess, "S7 连接失败: " + connect.Error);

        var db1 = S7Area.DataBlock;
        var items = new[]
        {
            new S7ReadItem(new S7Address(db1, 0, 1), 1),
            new S7ReadItem(new S7Address(db1, 2, 1), 2),
            new S7ReadItem(new S7Address(db1, 4, 1), 2),
            new S7ReadItem(new S7Address(db1, 6, 1), 4),
            new S7ReadItem(new S7Address(db1, 10, 1), 4),
            new S7ReadItem(new S7Address(db1, 14, 1), 4),
            new S7ReadItem(new S7Address(db1, 18, 1), 4),
            new S7ReadItem(new S7Address(db1, 22, 1), 4),
            new S7ReadItem(new S7Address(db1, 26, 1), 4),
            new S7ReadItem(new S7Address(db1, 30, 1), 22),
            new S7ReadItem(new S7Address(db1, 52, 1), 4),
            new S7ReadItem(new S7Address(db1, 56, 1), 4)
        };

        var read = await runtime.ReadAsync("s7-dev-1", items);
        Ensure(read.IsSuccess, "S7 批量读取失败: " + read.Error);
        Ensure(read.Value.Count == items.Length, "S7 批量读取返回项数量不一致。");

        for (var i = 0; i < read.Value.Count; i++)
        {
            Ensure(read.Value[i].IsSuccess, $"S7 DB1 Item[{i}] 读取失败: {read.Value[i].Error}");
        }

        var bits = read.Value[0].Data[0];
        Ensure((bits & 0x01) != 0 && (bits & 0x02) != 0 && (bits & 0x04) == 0 && (bits & 0x08) == 0, $"bSystemEnable/bMotorRun/bValveOpen/bAlarmOverTemp 数据不符: 0x{bits:X2}");

        Ensure(ToInt16BigEndian(read.Value[1].Data) == 125, "iProductCount 期望 125。");
        Ensure(ToInt16BigEndian(read.Value[2].Data) == 2, "iRunMode 期望 2。");
        Ensure(ToInt32BigEndian(read.Value[3].Data) == 35680, "diTotalEnergy 期望 35680。");
        Ensure(ToSingleBigEndian(read.Value[4].Data) == 68.5f, "rTemperature 期望 68.5。");
        Ensure(ToSingleBigEndian(read.Value[5].Data) == 1.25f, "rPressure 期望 1.25。");
        Ensure(ToSingleBigEndian(read.Value[6].Data) == 12.8f, "rFlowRate 期望 12.8。");
        Ensure(ToSingleBigEndian(read.Value[7].Data) == 75.0f, "rTankLevel 期望 75.0。");
        Ensure(ToSingleBigEndian(read.Value[8].Data) == 70.0f, "rTempSetpoint 期望 70.0。");

        var stringData = read.Value[9].Data;
        Ensure(stringData[0] == 20 && stringData[1] == 12, $"sBatchNo 字符串元数据不符: max={stringData[0]}, actual={stringData[1]}");
        var batchNo = System.Text.Encoding.ASCII.GetString(stringData, 2, stringData[1]);
        Ensure(batchNo == "B20261218-01", $"sBatchNo 期望 B20261218-01，实际 {batchNo}。");

        Ensure(ToInt32BigEndian(read.Value[10].Data) == 5000, "tCycleTime 期望 T#5s。");
        Ensure(ToInt32BigEndian(read.Value[11].Data) == 5400000, "tRunDuration 期望 T#1h30m。");

        // 写后回读：写回当前值，不改变模拟 PLC 状态。
        var writeItems = new[]
        {
            new S7WriteItem(new S7Address(db1, 26, 1), read.Value[8].Data),
            new S7WriteItem(new S7Address(db1, 52, 1), read.Value[10].Data)
        };
        var write = await runtime.WriteAsync("s7-dev-1", writeItems);
        Ensure(write.IsSuccess, "S7 批量写入失败: " + write.Error);
        Ensure(write.Value.All(r => r.IsSuccess), "S7 批量写入存在失败项。");

        var verify = await runtime.ReadAsync(
            "s7-dev-1",
            new[] { new S7ReadItem(new S7Address(db1, 26, 1), 4), new S7ReadItem(new S7Address(db1, 52, 1), 4) });
        Ensure(verify.IsSuccess && verify.Value.All(r => r.IsSuccess), "S7 写入后回读失败。");
        Ensure(verify.Value[0].Data.SequenceEqual(read.Value[8].Data), "rTempSetpoint 写入后回读不一致。");
        Ensure(verify.Value[1].Data.SequenceEqual(read.Value[10].Data), "tCycleTime 写入后回读不一致。");

        var oddBatchWrite = await runtime.WriteAsync(
            "s7-dev-1",
            new[]
            {
                new S7WriteItem(new S7Address(db1, 0, 1), read.Value[0].Data),
                new S7WriteItem(new S7Address(db1, 2, 1), read.Value[1].Data)
            });
        Ensure(
            oddBatchWrite.IsSuccess && oddBatchWrite.Value.All(r => r.IsSuccess),
            "S7 奇数长度批量写入失败: " + oddBatchWrite.Error);

        var bitRead = await runtime.ReadAsync(
            "s7-dev-1",
            new[]
            {
                S7ReadItem.ReadBit(new S7Address(db1, 0, 1, 0)),
                S7ReadItem.ReadBit(new S7Address(db1, 0, 1, 2))
            });
        Ensure(bitRead.IsSuccess, "S7 Bit 读取失败: " + bitRead.Error);
        Ensure(bitRead.Value.All(r => r.IsSuccess), "S7 Bit 读取存在失败项。");
        Ensure(bitRead.Value[0].Data[0] != 0, "bSystemEnable Bit 读取期望 true。");
        Ensure(bitRead.Value[1].Data[0] == 0, "bValveOpen Bit 读取期望 false。");

        var bitWrite = await runtime.WriteAsync(
            "s7-dev-1",
            S7WriteItem.WriteBit(new S7Address(db1, 0, 1, 0), true));
        Ensure(bitWrite.IsSuccess, "S7 Bit 写入失败: " + bitWrite.Error);

        var mixedError = await runtime.ReadAsync(
            "s7-dev-1",
            new[]
            {
                new S7ReadItem(new S7Address(db1, 0, 999), 2),
                new S7ReadItem(new S7Address(db1, 2, 1), 2)
            });
        Ensure(mixedError.IsSuccess, "S7 混合错误读取整体失败: " + mixedError.Error);
        Ensure(!mixedError.Value[0].IsSuccess && mixedError.Value[0].Error.Category == S7ErrorCategory.Device, "S7 不存在 DB 应返回 Item 级错误。");
        Ensure(mixedError.Value[1].IsSuccess && ToInt16BigEndian(mixedError.Value[1].Data) == 125, "S7 Item 错误后的有效 Item 解析错位。");

        var disconnect = await runtime.DisconnectAsync();
        Ensure(disconnect.IsSuccess, "S7 断开失败: " + disconnect.Error);

        Console.WriteLine("S7 ConsoleTests 通过 (192.168.0.1:102, Rack=0, Slot=1, DB1)。");
    }

    private static short ToInt16BigEndian(byte[] data)
    {
        return (short)((data[0] << 8) | data[1]);
    }

    private static int ToInt32BigEndian(byte[] data)
    {
        return (data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3];
    }

    private static float ToSingleBigEndian(byte[] data)
    {
        return BitConverter.Int32BitsToSingle(ToInt32BigEndian(data));
    }

    private static void Ensure(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
