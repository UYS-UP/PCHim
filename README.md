# Him

工业上位机基础框架，当前完成 Modbus TCP / RTU / ASCII 与 S7-1500 连接运行时。

## 项目结构

- `src/Him.Core`：`netstandard2.1`，基础类型（`ByteBuffer`、`PointValue`、`PointSample`）。
- `src/Him.Configuration`：`netstandard2.1`，纯 JSON 配置模型（统一 `*JsonConfig` 后缀）、多态自定义 Converter、配置校验和加载入口，不引用运行时协议或传输层。
- `src/Him.Connections`：`netstandard2.1`，公共传输抽象、TCP 传输、泛型优先级邮箱和连接生命周期内核（含自动重连）。
- `src/Him.Acquisition`：`netstandard2.1`，采集计划/分组、Modbus/S7 采集源与串行调度器。
- `src/Him.Storage`：`netstandard2.1`，双缓冲点位最新值存储（单消费者串行处理批量更新）。
- `src/Him.Alarms`：`netstandard2.1`，基于 TimeProvider 的点位报警引擎（最高等级、触发延时、回差、锁存/确认）。
- `src/Him.Persistence`：`netstandard2.1`，SQLite + Dapper 持久化层（迁移脚本、连接工厂、用户/权限/报警历史/操作审计仓储），保留内存实现供单元测试使用。
- `src/Him.Application`：`netstandard2.1`，登录认证、PBKDF2 密码哈希、权限判断、用户增删查改服务、系统配置编辑 ViewModel、设备监控运行会话/点位趋势/报警统计 ViewModel，以及操作审计、报警历史持久化队列与过期数据清理服务。
- `DBSQL/`：SQLite 数据库目录（默认 `DBSQL/him.db` 运行时自动创建）与配置 `DBSQL/database.json`（报警历史/操作日志保留天数与清理周期）。
- `src/Him.Desktop`：`net10.0-windows` WPF + Prism + CommunityToolkit.Mvvm + ScottPlot.WPF 桌面前端，工业灰白风，当前包含登录、权限控制、系统配置与设备监控页面。
- `src/Him.Modbus`：`netstandard2.1`，Modbus 配置、结果结构、设备运行时、串口传输、Modbus 帧编解码和连接运行时。
- `src/Him.S7`：`netstandard2.1`，S7 配置、地址、结果、设备运行时、TPKT/COTP/S7comm 协议栈和 S7-1500 连接运行时。
- `tests/Him.Tests`：`net10.0`，NUnit 单元测试，使用 NLog 注入日志。
- `tests/Him.ConsoleTests`：`net10.0`，控制台测试，覆盖 TCP、虚拟串口（`COM10<->COM11`）以及模拟 S7-1500（`192.168.0.1:102`）。

## 构建与测试

```powershell
dotnet build Him.sln
dotnet test tests/Him.Tests/Him.Tests.csproj
dotnet run --project tests/Him.ConsoleTests/Him.ConsoleTests.csproj
```

## 当前能力

- 公共连接内核：优先级邮箱、pending/epoch/deadline、尽力取消、自动重连开关（默认开启）、指数退避（初始 1s、最大 30s、默认最多 10 次）；手动连接失败不自动重连，连接级错误才触发；重连期间手动 `DisconnectAsync` 停止、手动 `ConnectAsync` 取消退避并立即重连。
- Modbus 帧模式：`ModbusFrameMode.Tcp / Rtu / Ascii`；常用功能码 `01 / 02 / 03 / 04 / 05 / 06 / 0F / 10`。
- Modbus 写后回读：连接级配置开关，默认开启；写 + 回读同一个事务共享超时。
- Modbus 串口：同步 `SerialPort` API，支持 `RtsEnable` 开关、分包/粘包处理、RTU 静默判帧、ASCII 定界符与 LRC、残帧超时清理。
- S7-1500：TPKT + COTP + S7comm 协议栈；**连接成功必须 TCP + COTP + Setup Communication 握手全部成功**；批量多 Item 读/写，按协商 PDU 长度拆分；支持字节与 Bit 读写项；写后回读开关默认开启；Header 级与 Item 级分级错误。
- JSON 配置：通过自定义 Converter 按 `"type"` 多态区分 `modbusTcp / modbusRtu / modbusAscii / s7` 连接与 `modbus / s7` 点位；配置包含设备、点位权限、单位、字节序、采集间隔、报警阈值/回差/延时/等级，统一校验后供运行时投影使用。
- 运行时采样值：`PointValue` 使用 `PointValueKind + ulong + string + byte[]` 存储，不使用 `object` 装箱；`PointSample` 记录连接/设备/点位、名称、单位、数据类型、值、质量、时间戳、序号、采样耗时和错误信息，不包含报警状态。
- 采集与存储：`AcquisitionService` 每连接单 worker 串行调度，按到期时间执行并跳过已错过周期；Modbus 合并同从站/同周期/同寄存器类型连续地址并限制 125 寄存器/2000 位，S7 按设备/周期批量读取；结果批量写入 `PointStorage`。
- `PointStorage` 使用双缓冲，单消费者按时间戳/序号只保留每个点位最新 `PointSample`，向后发布不可变快照；提供 `BatchCommitted` 事件供报警层消费。
- 报警：`AlarmEngine` 每点位只输出一个最高等级报警，支持触发延时（`TimeProvider` 定时器）、回差、`latchUntilAcknowledged`（默认 true）、按点位确认、事件通知；不接数据库，不把报警状态放进采样值。
- 报文捕获：可在创建连接运行时注入 `ITrafficSink`（通常使用 `TrafficLogHub`）；Modbus TCP/RTU/ASCII 和 S7 在帧编解码/协议会话层发布完整的 Sent / Received 原始帧字节，UI 通过 `TrafficLogHub.Reader` 异步监听并读取 `TrafficFrame.Hex` 展示 hex 报文。未注入时使用 `NullTrafficSink`，不产生额外开销。
- WPF 权限控制：启动进入登录页，默认管理员 `admin / 123456`；登录后侧边栏导航到“权限控制”，仅拥有 `users.manage` 权限的用户可查看和增删改查用户及分配权限，其他用户点击后显示“权限不足”；内置 admin 不可删除、不可重命名且始终保留全部权限；数据库当前为内存模拟实现。
- WPF 系统配置：侧边栏“系统配置”按 `config.manage` 权限控制；左侧树严格按 `Project -> Connection -> Device -> Point` 层级展示并支持搜索过滤，右侧按协议类型（Modbus TCP/RTU/ASCII、S7）编辑完整 JSON 字段；支持新建/删除连接与默认设备、添加设备/点位、阈值编辑；加载通过文件对话框选择 JSON 并解析校验（失败不覆盖当前树并显示路径化错误），保存通过文件对话框选择位置、先校验后写出 UTF-8 JSON，并显示当前文件与未保存状态。
- WPF 设备监控：侧边栏“设备监控”按 `devices.view` 权限控制；未导入 JSON 或配置中无连接时显示空状态提示和“导入 JSON 配置”按钮；有配置时每个连接生成一个标签页，点击“连接/断开”创建或停止该连接的运行时、采集调度、点位存储与报警引擎。设备卡片显示四档报警数量徽标（严重/高/中/低）；点位行显示报警等级与待确认/已确认状态，点击点位展开写入输入框、写入按钮、单读按钮、待确认报警下拉和“报警历史”按钮；右侧使用 ScottPlot.WPF 绘制选中点位曲线与总览曲线；底部展示该连接的 Hex 报文日志与运行日志（最新在上，限制 300 条）。
- 点位写入与报警确认：写入支持 Modbus Coil/保持寄存器与 S7 DB/M/Q 的 Bool/数值/String/Bytes，写后回读并自动单读刷新趋势；报警确认通过报警历史窗口或待确认下拉操作，支持确认选中/确认全部待确认；写入受 `devices.write` 权限控制，报警确认受 `alarms.ack` 权限控制，无权限时按钮禁用并在命令入口再次校验。
- SQLite 持久化：使用 `Microsoft.Data.Sqlite` + `Dapper`，启动时自动迁移建表、初始化权限字典和默认管理员 `admin / 123456`、将残留在线用户重置为离线。持久化用户与权限、报警事件历史、操作审计日志（登录/退出、用户管理、配置加载/保存、点位写入、报警确认/清除）以及点位历史样本；报警历史、点位历史和操作日志通过单消费者异步队列落库。重启后未关闭报警保留为待确认并可在报警历史窗口确认；`DBSQL/database.json` 可配置报警/日志保留天数（`retentionDays`）、点位历史保留天数（`pointHistoryRetentionDays`）与清理周期（`cleanupIntervalHours`）；原始 Hex 报文和运行日志仍不写入 SQLite。
- 点位历史：点位 JSON 支持可选 `history` 配置（`enabled` 默认 true，`intervalMs` 默认 1000）；采样按点位历史间隔抽稀写入 SQLite（Good 样本按间隔写入，Bad/Stale 只在质量变化时记录，避免离线刷屏）；选中点位展开区新增“历史查询”按钮，窗口支持最近 15 分钟/1 小时/8 小时/24 小时/7 天/30 天及自定义时间范围，短范围显示原始样本与曲线，超过 2 小时自动按时间桶聚合（平均/最小/最大/样本数），String/Bytes 等非数值点位仅显示表格；长范围查询与表格、ScottPlot 历史曲线、汇总统计一屏展示。
- 日志通过 `ILogger` 注入，测试使用 NLog。

## 测试约定

- TCP 测试地址：`127.0.0.1:8686`。
- 串口虚拟对：`COM10-COM11`。
- 模拟 S7-1500：`192.168.0.1:102`，Rack 0，Slot 1，DB1。
