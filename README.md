# Him

工业上位机基础框架，当前完成 Modbus TCP、Modbus RTU、Modbus ASCII 连接运行时。

## 项目结构

- `src/Him.Core`：`netstandard2.1`，基础类型（当前包含 `ByteBuffer`）。
- `src/Him.Protocol.Modbus`：`netstandard2.1`，Modbus 配置、结果结构、设备运行时、优先级邮箱、TCP/串口传输和连接运行时。
- `tests/Him.Tests`：`net10.0`，NUnit 单元测试，使用 NLog 注入日志。
- `tests/Him.ConsoleTests`：`net10.0`，控制台测试，覆盖 TCP（`127.0.0.1:8686`）和虚拟串口（`COM10<->COM11`）。

## 构建与测试

```powershell
dotnet build Him.sln
dotnet test tests/Him.Tests/Him.Tests.csproj
dotnet run --project tests/Him.ConsoleTests/Him.ConsoleTests.csproj
```

## 当前能力

- 帧模式：`ModbusFrameMode.Tcp / Rtu / Ascii`。
- 常用 Modbus 功能码：`01 / 02 / 03 / 04 / 05 / 06 / 0F / 10`。
- `ModbusConnectionRuntime` 提供 `ConnectAsync / DisconnectAsync / Read*Async / Write*Async`。
- 连接内设备通过 `ModbusDeviceManager` 管理，设备运行时状态由 `ModbusDeviceRuntime` 维护。
- 优先级邮箱：UI 写请求走高优先级，采集读请求走普通优先级。
- 写后回读：连接级配置开关，默认开启；写请求与回读在同一个事务中执行并共享同一份超时。
- 自动重连：连接级配置开关，默认开启；仅在已建立连接发生连接级错误时触发，采用指数退避（默认初始 1s、最大 30s、最多 10 次），手动 `ConnectAsync` 失败不触发，手动 `DisconnectAsync` 会停止重连。
- 分级错误码：一级分类决定是否属于连接/重连问题，二级错误码描述具体原因。
- `SerialTransport`：使用同步 `SerialPort` API，支持 `RtsEnable` 开/关、同步读写切片超时、关闭打断读、输入缓冲清理。
- 串口帧处理：RTU 使用 CRC16 与静默/长度判帧，ASCII 使用 `:`/`\r\n` 定界与 LRC；支持分包、粘包，并通过 `ResidualFrameTimeout` 清理超时残帧。
- 日志通过 `ILogger` 注入，测试使用 NLog。

## 测试约定

- TCP 测试地址：`127.0.0.1:8686`。
- 串口虚拟对：`COM10-COM11`。
