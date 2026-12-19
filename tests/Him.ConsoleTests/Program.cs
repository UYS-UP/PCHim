using System.IO.Ports;
using System.Net;
using Him.Protocol.Modbus;
using Him.Protocol.Modbus.Transport;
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

    private static void Ensure(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
