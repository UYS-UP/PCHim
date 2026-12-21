# Progress

## 阶段总览

- 阶段 1：Modbus TCP 核心运行时（已完成）
- 阶段 2：串口 Modbus RTU / ASCII（已完成）
- 阶段 3：配置体系与连接管理（待开始）：JSON 配置加载、连接/设备 ID 全局校验、连接管理器
- 阶段 4：自动重连（已完成）与设备采集调度（待开始）
- 阶段 5：公共连接内核抽取与 S7-1500 支持（已完成）
- 阶段 6：JSON 配置模型与采样值基础类型（已完成）
- 阶段 7：采集调度、双缓冲存储与报警引擎（已完成）
- 阶段 8：WPF 登录与权限控制（第一阶段，已完成）
- 阶段 9：设备离线熔断接入运行时与统一引导层（待开始）
- 阶段 10：WPF 设备/采集/报警界面与数据库持久化（待开始）
- 阶段 11：WPF 系统配置编辑器（基于 JSON 层级的增删查改与文件加载/保存，已完成）
- 阶段 12：WPF 设备监控界面（连接标签、运行时接入、点位实时值/曲线、报警等级统计、Hex/运行日志，已完成）
- 阶段 13：监控点位写入、报警确认与报警历史窗口（含 `devices.write` / `alarms.ack` 权限控制，已完成）
- 阶段 14：SQLite + Dapper 持久化（用户/权限、报警历史、操作审计日志、保留天数清理配置，已完成）
- 阶段 15：点位历史存储与查询（点位 `history` 配置、批量异步落库、抽稀/质量变化写入、原始/聚合查询、历史窗口与清理，已完成）

## 阶段 1：Modbus TCP 核心运行时

- 建立 `Him.Core`、`Him.Modbus`、`Him.Tests`、`Him.ConsoleTests` 项目。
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

## 阶段 5：公共连接内核抽取与 S7-1500 支持

### 已完成

- 新增 `Him.Connections`：`ITransport` / `TcpTransport`、`PriorityMailbox<T>`、`ConnectionRuntimeBase<TRequest, TResponse>`（状态机、pending/epoch/deadline、取消、自动重连/退避/最大次数）。
- 重构 `Him.Modbus` 使用公共内核，保留原有公开 API 与行为。
- 新增 `Him.S7`：`S7ConnectionConfig`（Rack/Slot/TSAP/PDU/握手超时/写后回读/自动重连）、分级 `S7Error`、`S7Address`/`S7ReadItem`/`S7WriteItem`、设备健康运行时。
- 实现 TPKT / COTP / S7comm 编解码与 S7-1500 握手：TCP 建连后必须完成 COTP CR/CC 与 Setup Communication 才进入 `Connected`；自动重连重新执行完整握手。
- 实现批量多 Item Read Var / Write Var，按协商 PDU 长度拆分、多 Item 顺序执行共享超时；支持 DB/M/I/Q 字节与 Bit 项。
- 实现 S7 写后回读（连接级开关默认开启）：写确认后回读校验，不一致返回 Item 级 Verification 错误，回读超时/失败返回带“写操作已确认”的连接级错误。
- 处理 S7 协议细节：响应数据项偶数对齐填充、Item 错误项 4 字节头、写请求多 Item 奇数长度填充。
- 单元测试覆盖配置、编解码、握手失败/超时、初始握手失败不重连、S7 自动重连重新握手、批量拆分、写后回读匹配/不一致/关闭/超时、Item 错误不重连、请求校验。
- 控制台测试直连模拟 S7-1500 `192.168.0.1:102`（Rack 0、Slot 1），验证 DB1 模拟数据批量读取、Bit 读写、奇数长度批量写入、Item 错误与写后回读。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：74 个测试全部通过。
- `dotnet run --project tests/Him.ConsoleTests/Him.ConsoleTests.csproj`：Modbus TCP、串口 RTU/ASCII、S7-1500 全部通过。

## 阶段 6：JSON 配置模型与采样值基础类型

### 已完成

- 新增 `Him.Configuration`：纯 JSON 配置模型，统一 `*JsonConfig` 后缀，不引用协议/传输运行时。
- 连接多态：`modbusTcp / modbusRtu / modbusAscii / s7`；点位多态：`modbus / s7`；使用自定义 `JsonConverterFactory` 按 `type` 分派并保留往返写回判别字段。
- 配置字段：设备、点位权限、单位、描述、字节序（ABCD/DCBA/CDAB/BADC）、采集间隔、报警阈值（四级阈值 + 等级 + 回差 + 延时）、自动重连参数。
- `ProjectJsonConfigValidator` 路径化校验：ID 唯一性、连接/串口/S7 参数、Modbus 寄存器/类型/长度、S7 区域/DB/偏移/长度、字节序适用性、报警阈值顺序与类型约束、设备与点位协议匹配。
- `Him.Core` 新增 `PointValue`（`ulong + string + byte[]`，无 `object` 装箱）、`PointSample`（含数据类型和采样耗时，不含报警状态）。
- 单元测试覆盖 JSON 多态反序列化/序列化往返、未知类型错误、校验规则、PointValue 类型往返与 PointSample 字段。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：87 个测试全部通过。
- 控制台测试：Modbus TCP、串口 RTU/ASCII、S7-1500 保持通过。

## 阶段 7：采集调度、双缓冲存储与报警引擎

### 已完成

- `Him.Core`：`PointKey`、运行时 `PointAccess/PointByteOrder`；`PointSample` 保持无报警状态。
- `Him.Configuration`：`AlarmJsonConfig.LatchUntilAcknowledged`（默认 true）、`DeviceHealthJsonConfig` 及校验。
- `Him.Storage`：`PointStorage` 单消费者、双缓冲、只保留最新样本、时间戳/序号比较、`FlushAsync`、`BatchCommitted` 事件。
- `Him.Alarms`：`AlarmEngine`（TimeProvider 定时器、最高等级单报警、触发延时、回差、锁存确认、Raised/Escalated/Acknowledged/Returned/Cleared 事件、快照查询）。
- `Him.Acquisition`：Modbus/S7 采集计划分组、`PointValueCodec` 解码（含字节序）、`ModbusAcquisitionSource`/`S7AcquisitionSource`、`AcquisitionService` 单连接串行调度并跳过过期周期。
- 测试：Storage 5 个、Alarms 6 个、Acquisition 7 个、配置补充 2 个；使用 `TestTimeProvider` 验证延时/定时/调度。

### 报文捕获补充

- 新增 `Him.Connections.Traffic`：`TrafficFrame`、`ITrafficSink`、`NullTrafficSink`、`TrafficLogHub`（有界 DropOldest 通道 + TimeProvider 时间戳 + Hex）。
- Modbus TCP/RTU/ASCII 与 S7 的帧级 Sent/Received 完整报文发布已接入；连接运行时构造函数支持可选 `ITrafficSink`。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：109 个测试全部通过。
- 控制台测试：Modbus TCP、串口 RTU/ASCII、S7-1500 保持通过。

## 阶段 8：WPF 登录与权限控制（第一阶段）

### 已完成

- 新增 `Him.Persistence`：`UserEntity`（Id、Username、PasswordHash、LastLoginAtUtc、Status Online/Offline、创建/更新时间）、`PermissionEntity`、`UserPermissionEntity`、仓储接口与 `InMemoryIdentityStore` 模拟库。
- 新增 `Him.Application`：PBKDF2-SHA256 密码哈希、默认 admin/123456 种子、登录/退出、权限判断、用户增删查改与权限分配；内置 admin 保护及删除当前用户保护。
- 新增 `Him.Desktop`：Prism.DryIoc + CommunityToolkit.Mvvm；工业灰白主题、登录页、Shell 导航、权限控制页面（用户列表 + 权限编辑面板 + 权限不足页）。
- 侧边栏“权限控制”对已登录用户可见；无 `users.manage` 权限的用户进入显示权限不足；应用服务层同样校验管理权限。
- 登录成功更新最近登录时间并置在线，退出登录置离线；PasswordBox 使用附加属性双向绑定。
- 新增 Identity 单元测试：默认管理员登录/退出、错误密码、密码哈希随机盐、用户 CRUD 与权限分配、非管理员拒绝、内置管理员保护。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：114 个测试全部通过。
- `Him.Desktop.exe` 启动运行正常（窗口保持运行，无启动异常）。
- 控制台测试：Modbus TCP、串口 RTU/ASCII、S7-1500 保持通过。

### 下一步

- 在 Modbus/S7 连接运行时设备入口接入离线门控、重试与探测恢复。
- 实现 `ProjectJsonConfig` 到运行时配置/点位描述符的投影与统一引导层。
- 将 Storage 的 `BatchCommitted` 自动转发到 `AlarmEngine`。
- 连接管理器、设备采集配置重载与 SQLite/MySQL 持久化接入。

## 阶段 11：WPF 系统配置编辑器

### 已完成

- 新增 `Him.Application.Configuration` 编辑模型：`ConfigurationViewModel`、`ConfigNodeViewModel` 及连接/设备/点位节点 ViewModel（Modbus TCP、Modbus RTU、Modbus ASCII、S7、Modbus 设备、S7 设备、Modbus 点位、S7 点位）、`AlarmThresholdViewModel`、`ConfigNodeFactory`。
- 配置树严格按 JSON 层级组织：`Project -> Connection -> Device -> Point`；左侧树展示连接协议、设备、点位类型与 ID/名称，右侧按节点类型展示对应 JSON 字段和 JSON 路径提示。
- 增删查改：支持新建连接（选择协议模板并自动带默认设备）、添加设备、添加点位、确认删除节点（连接/设备级联删除）、搜索过滤（保留匹配节点的父链，清空恢复）、属性面板双向编辑；S7 连接强制只能存在 1 个设备，节点 ID 自动生成且避免重复。
- 加载：弹出 `OpenFileDialog` 选择 JSON，读取 UTF-8 后复用 `JsonConfigLoader` 解析与 `ProjectJsonConfigValidator` 校验；解析/校验失败显示路径化错误列表且不替换当前编辑内容；有未保存修改时先确认是否覆盖。
- 保存：弹出 `SaveFileDialog` 选择保存位置（每次保存都弹出），先通过 `ProjectJsonConfigValidator` 校验后写出 UTF-8 无 BOM JSON；阈值非数字或校验失败时阻止保存并显示错误；保存成功后更新当前文件路径、清除未保存标记。
- 权限：侧边栏新增“系统配置”，页面由 `config.manage` 权限控制；无权限用户进入显示“权限不足”，命令层同样阻止操作。
- 文件对话框与消息提示抽象为 `IConfigFileService` / `IConfigPromptService`，Desktop 使用 `Microsoft.Win32.OpenFileDialog/SaveFileDialog` 与 `MessageBox` 实现；Application 层 ViewModel 不依赖 WPF。
- 新增 `ConfigEditorTests` 11 个单元测试：多协议加载与 round-trip 保存、非法 JSON/校验错误不替换树、未保存确认、文件 IO 错误、校验阻止保存、S7/Modbus 节点增删与默认值、阈值解析、搜索过滤、级联删除、权限拒绝。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：125 个测试全部通过。
- `Him.Desktop.exe` 实机 UI 自动化冒烟：登录后进入“系统配置”页面正常，无异常退出。
- WPF 渲染冒烟：四类连接、Modbus/S7 设备与点位详情模板均可加载渲染。

## 阶段 12：WPF 设备监控界面

### 已完成

- 新增共享配置工作区 `ConfigurationWorkspace`：系统配置页加载/保存成功后写入配置快照与来源路径；配置页重新进入时若工作区版本变化且无未保存修改会自动载入；监控页也可直接“导入 JSON 配置”更新同一工作区。
- 新增 `Him.Application.Monitoring`：
  - `MonitoringConfigProjector`：将 `ProjectJsonConfig` 投影为 Modbus/S7 连接定义、设备/点位定义、采集点、报警规则和运行时配置映射。
  - `MonitoringRuntime`：根据 JSON 配置创建 Modbus TCP/RTU/ASCII 或 S7 运行时及对应传输层（TCP/串口）。
  - `MonitoringConnectionSession`：管理单连接运行会话（运行时、TrafficLogHub、日志收集、PointStorage、AlarmEngine、AcquisitionService），负责连接/断开、自动采集、单点读取、样本转发与资源释放。
  - `ConnectionMonitorTabViewModel` / `DeviceMonitorViewModel` / `PointMonitorViewModel` / `MonitoringViewModel`：连接标签、设备卡片、点位实时值、趋势环缓冲（每点 600 点）、单读、总览曲线勾选、报警等级数量和日志集合。
- 新增 WPF `MonitoringView`：
  - 空状态：未导入配置或配置无连接时显示提示与导入按钮；无 `devices.view` 权限显示“权限不足”。
  - 连接标签：按配置连接数生成标签；标签内顶部显示协议/连接/状态及“连接/断开”按钮，连接成功启动采集，断开释放运行时与采集资源。
  - 设备区域：设备卡片顶部显示严重/高/中/低四档报警数量徽标与设备类型/ID；点位行显示总览勾选框、名称/ID/类型、实时值/单位、质量、更新时间、“单读”按钮；点击点位名选中点位。
  - 曲线区域：右侧上下两块 ScottPlot.WPF `WpfPlot`，分别为“选中点位曲线”和“总览点位曲线”；总览曲线由左侧勾选点位控制，支持多序列图例与时间轴；仅在采样版本变化时重绘。
  - 日志区域：每个连接底部左右分栏显示 Hex 报文日志与运行日志，最新在上，最多 300 条。
  - 权限与生命周期：侧边栏新增“设备监控”；监控 ViewModel 为单例，退出登录/应用退出时统一停止所有监控会话。
- 新增单元测试与集成测试：
  - `MonitoringTests` 14 个：配置投影、协议标签、趋势环缓冲、值/质量/报警格式化、点位样本应用、报警等级计数、日志裁剪、空状态、工作区标签构建/重载、导入校验、权限拒绝、关闭清理、未连接单读、配置编辑器与工作区/监控同步。
  - `MonitoringSessionTests`：使用本地模拟 Modbus TCP 从站验证真实连接 → 自动采集 → 数值/质量更新 → 趋势累积 → 报警等级统计 → Hex/运行日志 → 单读 → 断开清理全链路。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：140 个测试全部通过。
- `Him.Desktop.exe` 实机 UI 自动化冒烟：登录后进入“设备监控”空状态正常，并可切换回“系统配置”页面。
- WPF + ScottPlot 渲染冒烟：设备卡片、报警徽标、选中点位曲线、总览曲线与日志布局均可正常加载渲染。

## 阶段 13：点位写入、报警确认与报警历史窗口

### 已完成

- 点位写入：
  - 新增 `PointWriteCodec`：按数据类型解析 UI 输入（Bool/整数/浮点/String/十六进制 Bytes），生成大端规范字节并按配置 `byteOrder` 转换，支持 Modbus 寄存器拼接与 S7 String 编码。
  - `MonitoringConnectionSession.WritePointAsync`：Modbus Coil 使用 `WriteSingleCoilAsync`，保持寄存器使用 `WriteMultipleRegistersAsync`（单次上限 123 寄存器，运行时开启写后回读）；S7 使用 `S7WriteItem`（Bit 用 `WriteBit`，数值按字节序转换，String 按 `maxLength+2` 格式编码）；DiscreteInput/InputRegister、S7 Inputs 区域与只读点位禁止写入。
  - 写入成功后自动执行一次单点读取刷新实时值、趋势与报警；写入失败或输入格式错误时显示错误并保持原值。
- 报警历史与确认：
  - `MonitoringConnectionSession` 订阅 `AlarmEngine.AlarmEvent`；标签页维护每个点位的 `AlarmHistory` 与 `PendingAlarmHistory`，处理 Raised/Escalated/Acknowledged/Returned/Cleared，升级时关闭旧记录，确认/清除后从待确认列表移除。
  - `AlarmHistoryItem` 记录等级、阈值类型、触发值/阈值、触发/确认/恢复/最近变化时间与状态；`StatusText` 区分“活动·待确认 / 活动·已确认 / 已恢复·待确认 / 已清除”。
  - 点位行报警徽标显示“等级+状态”（如“高·待确认 / 高·已确认”）；选中点位后展开输入框、写入按钮、单读按钮、待确认报警下拉和“报警历史（待确认 N）”按钮。
  - `AlarmHistoryViewModel` + `AlarmHistoryWindow`：展示点位报警历史，支持确认选中报警、确认全部待确认、刷新；待确认行使用浅红背景标识，窗口按钮/提示根据权限自动禁用或提示。
- 权限控制：
  - 写入操作要求 `devices.write`；确认报警要求 `alarms.ack`。点位写入控件、报警历史确认按钮在无权限时禁用并显示权限说明；`WritePointAsync` / `AcknowledgeAlarmAsync` / 报警历史命令入口均再次检查权限，绕过 UI 也会被拒绝并记录运行日志。
  - 报警历史窗口仍可查看历史；仅确认操作受 `alarms.ack` 限制。
- 新增/扩展测试：
  - `MonitoringTests` 新增权限控制测试（无 `devices.write` / `alarms.ack` 时写入与确认被拒绝、按钮状态与权限提示、报警历史窗口打开）。
  - `MonitoringSessionTests` 集成测试扩展：真实 Modbus 连接 → 自动采集 → 报警历史与待确认下拉数据 → 确认报警（状态与徽标变化）→ 单读 → 写入 250 → 回读显示 → 断开清理；模拟从站支持 0x06 / 0x10 写寄存器与回读。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：141 个测试全部通过。
- `Him.Desktop.exe` 实机 UI 自动化冒烟：登录后进入设备监控页正常。
- WPF 渲染冒烟：选中点位展开区（写入/单读/报警历史/待确认下拉）与报警历史窗口正常加载渲染。

## 阶段 14：SQLite + Dapper 持久化

### 已完成

- 数据库基础设施：
  - `Him.Persistence` 引入 `Microsoft.Data.Sqlite` 10.0.12 与 `Dapper` 2.1.66。
  - 数据库固定放在解决方案根目录 `DBSQL/him.db`（运行时自动创建目录和文件），`DBSQL/database.json` 保存清理配置 `retentionDays=180`、`cleanupIntervalHours=24`，不使用环境变量。
  - `SqliteConnectionFactory` 启用外键与 5 秒忙等待超时；`DatabaseInitializer` 使用内嵌 SQL 迁移资源（当前 `001_initial.sql`），启用 WAL/synchronous=NORMAL，记录 `schema_migrations`，启动时将残留在线用户重置为离线。
  - 统一 UTC ISO-8601 时间文本存储（显式格式化/解析，避免时区偏移歧义）。
- 表结构：`schema_migrations`、`users`、`permissions`（迁移内种子 7 项权限）、`user_permissions`（级联删除）、`alarm_history`、`operation_logs` 及对应查询/清理索引。
- 仓储与身份：
  - `SqliteUserRepository` / `SqlitePermissionRepository` 实现现有仓储接口，并新增 `AddWithPermissionsAsync` / `UpdateWithPermissionsAsync` 事务方法；`UserManagementService` 创建/更新用户与权限改为事务执行。
  - `SqliteIdentitySeed` 首次运行自动创建 `admin / 123456`（PBKDF2 哈希）并赋予全部权限；重复执行幂等。
  - `App.xaml.cs` 切换为 SQLite 仓储；启动前同步完成迁移与种子初始化，失败弹出错误提示；`InMemory` 实现仅保留给单元测试。
- 报警历史持久化：
  - 新增 `AlarmHistoryRecord` 与 `IAlarmHistoryRepository` / `SqliteAlarmHistoryRepository`（按 `incident_id` Upsert、按点位查询、按连接查询待确认、按保留天数删除已关闭记录）。
  - `AlarmHistoryPersistenceService` 使用单消费者 Channel 按顺序异步写入报警事件；`ConnectionMonitorTabViewModel` 在 Raised/Escalated/Acknowledged/Returned/Cleared 事件中落库并记录确认人。
  - 启动/重建监控标签时从数据库加载未关闭的待确认报警（`LoadPersistedAlarmsAsync`）；重启后保留待确认并显示在点位徽标/待确认下拉/报警历史窗口；历史报警可直接在窗口确认，更新数据库并记录确认人。
  - 打开报警历史窗口前按点位加载最近 200 条持久化历史并与内存实时记录合并去重。
- 操作审计日志：
  - 新增 `OperationLogRecord`、`IOperationLogRepository` / `SqliteOperationLogRepository` 与 `OperationLogService` 异步写队列。
  - 已接入：登录成功/失败、退出登录、用户创建/更新/删除（含权限不足失败）、配置加载/保存、点位写入成功/失败、报警确认成功/失败、报警清除事件。
  - 原始 Hex 报文和运行日志仍不写入 SQLite，保持 NLog/内存方式。
- 过期清理：
  - `PersistenceCleanupService` 按 `DatabaseOptions.RetentionDays` 与 `CleanupIntervalHours` 在启动时和周期性地删除过期已关闭报警历史与过期操作日志；未关闭的待确认报警即使超过保留天数也不会被删除。
  - 应用退出时按顺序停止监控会话、停止清理定时器、退出登录、排空报警历史写入队列与操作审计队列。
- 测试：
  - 新增 `SqlitePersistenceTests` 7 个：迁移与种子幂等、管理员登录/退出持久化及启动离线重置、用户与权限事务 CRUD、报警历史 Upsert/查询/保留清理、操作日志清理、持久化队列与清理服务、监控标签加载历史待确认并确认历史报警（含确认人与审计日志）。
  - `MonitoringSessionTests` 集成测试接入真实临时 SQLite：实时报警落库、确认状态与确认人落库、写入与确认操作审计、重连/断开清理。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：148 个测试全部通过。
- `Him.Desktop.exe` 实机 UI 自动化：启动自动创建 `DBSQL/him.db`，`admin` 登录/退出后数据库中用户状态、最近登录时间及 Auth/Login、Auth/Logout 审计记录正确写入并可再次启动复用。

## 阶段 15：点位历史存储与查询

### 已完成

- 配置模型：
  - `PointJsonConfig` 新增可选 `History`（`PointHistoryJsonConfig`：`Enabled=true`、`IntervalMs=1000`）。
  - 校验器新增 `history.intervalMs > 0` 校验。
  - 配置编辑器的点位属性面板新增“历史存储”启用开关与写入间隔输入；`PointNodeViewModel` 支持导入/导出该配置。
- 持久化：
  - 新增迁移 `002_point_history.sql`，创建 `point_history` 表与点位时间、全局时间索引；字段包含连接/设备/点位/点位名/单位、数据类型、值类型、`value_number`、`value_text`、质量、UTC 时间文本、UTC 毫秒、序号、错误信息。
  - 新增 `PointHistoryRecord`、`PointHistoryBucket`、`IPointHistoryRepository` / `SqlitePointHistoryRepository`：事务批量插入、时间范围原始查询（倒序取最新 N 条再按时间正序返回）、按时间桶聚合查询（平均/最小/最大/样本数，仅数值记录）、按保留期删除。
  - `DatabaseOptions` 与 `DBSQL/database.json` 增加 `pointHistoryRetentionDays=30`；`PersistenceCleanupService` 同时清理过期点位历史。
- 历史写入链路：
  - 新增 `IPointHistoryPersistenceService` / `PointHistoryPersistenceService`：单消费者异步队列，批量（最多 200 条）事务写入 SQLite；`FlushAsync`/`DisposeAsync` 用于退出排空。
  - `MonitoringConnectionSession` 在 `PointStorage.BatchCommitted` 回调中把样本交给历史写入服务，自动采集、单读和写入回读都进入历史链路。
  - 按点位状态抽稀：首次样本写入；Good 样本需满足 `history.intervalMs` 间隔；质量变化（Good→Bad、Bad→Good 等）立即写入；相同 Bad/Stale 持续期间不重复写入；`history.enabled=false` 不写入。
- 查询与 UI：
  - 新增 `PointHistoryViewModel`：支持快捷范围与自定义时间范围、输入校验、短范围（≤2 小时）原始查询、长范围（>2 小时）自动选择时间桶聚合、非数值点位强制原始表格并禁用曲线、汇总统计、绘图数据快照。
  - 新增 `IPointHistoryDialogService` / Desktop `PointHistoryDialogService` 与 `PointHistoryWindow`：顶部范围工具栏、汇总栏、ScottPlot 历史曲线、原始/聚合 DataGrid、错误与状态提示。
  - 监控页选中点位展开区新增“历史查询”按钮，与写入/单读/报警历史并列；查询权限沿用 `devices.view`。
  - `App.xaml.cs` 注册点位历史仓储/写入服务/弹窗服务，退出时排空点位历史队列。
- 测试：
  - `SqlitePersistenceTests` 新增 2 个：点位历史批量插入/原始查询限制/聚合/清理、历史写入服务抽稀与质量变化/禁用点位测试。
  - `MonitoringTests` 新增 4 个：原始查询汇总与曲线数据、长范围聚合与非数值原始查询、自定义时间校验、历史查询按钮打开窗口。
  - `MonitoringSessionTests` 集成测试扩展：真实采集样本与写入回读值持久化到 `point_history`；现有清理测试覆盖过期点位历史删除。

### 验证结果

- `dotnet build Him.sln`：成功，0 警告，0 错误。
- `dotnet test tests/Him.Tests/Him.Tests.csproj`：154 个测试全部通过。
- `Him.Desktop.exe` 实机 UI 自动化：启动/登录/监控页/退出正常，DBSQL 初始化正常。
- WPF + ScottPlot 历史窗口渲染冒烟：时间范围工具栏、汇总栏、历史曲线、原始数据表均正常加载渲染。
