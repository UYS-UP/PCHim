# Progress

## 阶段总览

- 阶段 1：Modbus TCP 核心运行时（已完成）
- 阶段 2：串口 Modbus RTU / ASCII（已完成）
- 阶段 3：配置体系与连接管理（待开始）：JSON 配置加载、连接/设备 ID 全局校验、连接管理器
- 阶段 4：自动重连（已完成）与设备采集调度（待开始）
- 阶段 5：WPF + Prism 界面与持久化（待开始）

## 阶段 1：Modbus TCP 核心运行时

- 建立 `Him.Core`、`Him.Protocol.Modbus`、`Him.Tests`、`Him.ConsoleTests` 项目。
- `Him.Core` 实现 `ByteBuffer`。
- 配置校验、分级错误模型、设备运行时快照、`ITransport` / `TcpTransport`。
- Modbus TCP 常用功能码：01、02、03、04、05、06、0F、10。
- 优先级邮箱、pending 表、epoch、deadline 检查、断线失败 pending、写后回读事务。
- NUnit 单元测试与 `127.0.0.1:8686` 控制台测试。

## 阶段 2：串口 Modbus RTU / ASCII

### 已完成

- 新增 `SerialPortConfig`、`ModbusFrameMode`、`SerialTransport`。
- 串口使用同步 `SerialPort` API，不使用串口异步 API；支持 `RtsEnable` 开/关及与 RTS 硬件流控的配置冲突校验。
- 串口读切片超时、关闭打断读、发送前输入缓冲清理、收发错误分类。
- 拆分 `ModbusPduCodec`（共享 PDU 逻辑）以及 TCP / RTU / ASCII 帧编解码器。
- 实现 CRC16、LRC、RTU 长度/静默判帧、ASCII 定界符判帧。
- 实现 `SerialFrameBuffer` 与 `ModbusSerialFrameCodecBase`，处理分包、粘包、未知功能码帧、残帧超时清空。
- 单元测试覆盖 RTU/ASCII 常用功能码、写后回读、一字节分包、粘包尾随字节、设备异常、校验失败、残帧超时。
- 控制台测试通过 `COM10<->COM11` 实际串口对验证 RTU（RtsEnable=true）与 ASCII（RtsEnable=false）。

## 阶段 4：自动重连

### 已完成

- 连接级配置：`EnableAutoReconnect`（默认开启）、`AutoReconnectInitialDelay`（默认 1s）、`AutoReconnectMaxDelay`（默认 30s）、`AutoReconnectMaxAttempts`（默认 10），均纳入 `Validate()`。
- 仅在已连接状态发生连接级错误时触发自动重连，手动 `ConnectAsync` 失败不触发。
- 指数退避：`min(初始延迟 * 2^(n-1), 最大延迟)`；达到最大次数后进入 `Faulted`。
- 状态新增 `Reconnecting`；重连期间 pending 全部失败，设备标记 Offline，请求快速返回 `NotConnected`。
- `DisconnectAsync` 取消自动重连；重连等待期间手动 `ConnectAsync` 取消退避并立即尝试一次手动连接。
- 单元测试覆盖：首次连接失败不重连、故障后自动恢复、指数退避与最大次数进入 Faulted、断开停止重连、重连期间手动连接取消退避。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：52 个测试全部通过。
- `dotnet run --project tests/Him.ConsoleTests/Him.ConsoleTests.csproj`：TCP、RTU、ASCII 全部通过。

### 下一步

- JSON 配置加载和连接 ID 跨连接唯一性校验。
- 连接管理器统一持有连接生命周期和物理资源占用。
- 设备采集调度和点位缓存。
