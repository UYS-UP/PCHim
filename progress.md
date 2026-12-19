# Progress

## 阶段总览

- 阶段 1：Modbus TCP 核心运行时（已完成）
- 阶段 2：配置体系与连接管理（待开始）：JSON 配置加载、连接/设备 ID 全局校验、连接管理器
- 阶段 3：串口传输与 Modbus RTU（待开始）
- 阶段 4：自动重连与设备采集调度（待开始）
- 阶段 5：WPF + Prism 界面与持久化（待开始）

## 阶段 1：Modbus TCP 核心运行时

### 已完成

- 建立 `Him.Core`、`Him.Protocol.Modbus`、`Him.Tests`、`Him.ConsoleTests` 项目并接入解决方案。
- `Him.Core` 实现 `ByteBuffer`。
- 实现连接/设备配置类及 `Validate()` 校验：连接 ID、Host、Port、超时、队列容量、重复 DeviceId、重复 UnitId、UnitId 范围。
- 实现分级结果结构与错误模型：一级 `ModbusErrorCategory`，二级按连接/设备/请求/写后回读拆分枚举。
- 实现 `ModbusDeviceManager`、`ModbusDeviceRuntime`、不可变设备快照。
- 实现 `ITransport`、`TcpTransport`（超时连接、取消、关闭打断读、可重新打开）。
- 实现 Modbus TCP 编解码与常用功能码：01、02、03、04、05、06、0F、10。
- 实现优先级邮箱：高/普通有界 Channel + 容量 1 唤醒 Channel，单消费者 `HandleAsync`，公平排空。
- 实现 `ModbusConnectionRuntime`：Connect/Disconnect、pending 表、epoch、deadline 检查、发送前过期拦截、链路故障进入 Faulted、调用方取消。
- 实现连接级写后回读开关（默认开启）：写 + 回读在同一个邮箱事务中执行，共享同一份超时，支持不一致/回读异常/回读超时语义。
- 注入 `ILogger`，测试和控制台测试使用 NLog。
- 编写 NUnit 单元测试与本地 `127.0.0.1:8686` 模拟 Modbus TCP 服务端控制台测试。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：30 个测试全部通过。
- `dotnet run --project tests/Him.ConsoleTests/Him.ConsoleTests.csproj`：全部通过。

### 下一步

- 增加 JSON 配置加载和连接 ID 跨连接唯一性校验。
- 增加连接管理器统一持有连接生命周期和物理资源占用。
- 增加 Modbus RTU 串口传输与帧编解码。
- 按需要增加自动重连策略、设备采集调度和点位缓存。
