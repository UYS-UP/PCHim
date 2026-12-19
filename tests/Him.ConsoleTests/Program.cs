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

            Console.WriteLine("ConsoleTests 全部通过。");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ConsoleTests 失败: " + ex);
            return 1;
        }
    }

    private static void Ensure(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
