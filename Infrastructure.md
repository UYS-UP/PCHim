# Infrastructure

## 1. 分层与模块

```text
Him.Core
  ├─ Buffers/ByteBuffer：大端写入、扩容、切片等基础缓冲能力
  └─ Points
      ├─ PointValue / PointValueKind：ulong + string + byte[] 的无装箱点位值
      └─ PointSample / PointQuality：不可变采样快照（含数据类型与采样耗时）

Him.Configuration（纯配置，不引用运行时协议/传输）
  ├─ Models
  │   ├─ ProjectJsonConfig / ConnectionJsonConfig（多态：modbusTcp/modbusRtu/modbusAscii/s7）
  │   ├─ DeviceJsonConfig / PointJsonConfig（多态：modbus/s7）
  │   ├─ AcquisitionJsonConfig / AlarmJsonConfig / AlarmThresholdJsonConfig
  │   └─ AutoReconnectJsonConfig / 各种 JsonConfig 枚举
  ├─ Serialization
  │   ├─ ConnectionJsonConfigConverterFactory / PointJsonConfigConverterFactory
  │   ├─ JsonConfigSerializer（camelCase + 枚举字符串 + 多态 Converter）
  │   └─ JsonConfigLoader（反序列化 + 校验结果）
  └─ Validation
      ├─ ProjectJsonConfigValidator（路径化配置校验）
      └─ ConfigValidationError

Him.Connections
  ├─ Transport
  │   ├─ ITransport：Open/Close/DiscardInput/Read/Write 抽象
  │   └─ TcpTransport：TCP 连接实现
  └─ Runtime
      ├─ PriorityMailbox<TMessage>：高/普通两条有界队列 + 唤醒通道
      ├─ ConnectionRuntimeBase<TRequest, TResponse>：生命周期/邮箱/pending/epoch/自动重连内核
      └─ ConnectionState / ConnectionContracts：共享状态与协议适配结果

Him.Modbus
  ├─ Configuration
  │   ├─ ModbusConnectionConfig：连接参数（TCP/串口）、超时、队列容量、写后回读开关、FrameMode
  │   ├─ ModbusDeviceConfig：DeviceId、UnitId
  │   ├─ SerialPortConfig：串口参数、RtsEnable、读写切片/帧静默/残帧超时
  │   └─ ModbusFrameMode：Tcp / Rtu / Ascii
  ├─ Results
  │   ├─ ModbusErrorCategory（一级错误分类）
  │   ├─ ModbusConnectionError / ModbusDeviceError / ModbusRequestError / ModbusVerificationError（二级错误码）
  │   └─ ModbusError / ModbusResult / ModbusResult<T>
  ├─ Devices
  │   ├─ ModbusDeviceManager：保存连接上的设备运行时快照
  │   └─ ModbusDeviceRuntime / ModbusDeviceSnapshot / ModbusDeviceStatus
  ├─ Transport
  │   └─ SerialTransport：同步 SerialPort 实现
  ├─ Protocol
  │   ├─ ModbusRequest / ModbusPduCodec：PDU 构造、响应校验、写后回读验证
  │   ├─ ModbusTcpCodec / ModbusTcpFrameCodec：MBAP 帧收发
  │   ├─ ModbusRtuFrameCodec：RTU 帧、CRC16、长度/静默判帧
  │   ├─ ModbusAsciiFrameCodec：ASCII 帧、LRC、定界符判帧
  │   ├─ ModbusSerialFrameCodecBase / SerialFrameBuffer：串口分包粘包与残帧超时
  │   └─ ModbusSerialChecksum：CRC16 / LRC
  └─ Runtime
      └─ ModbusConnectionRuntime / ModbusTransactionRequest

Him.S7
  ├─ Configuration
  │   └─ S7ConnectionConfig / S7DeviceConfig：Host/Port/Rack/Slot/TSAP/握手与 PDU 参数
  ├─ Results
  │   └─ S7Error / S7Result / S7ItemResult：连接级、Header 级、Item 级分级错误
  ├─ Addressing
  │   └─ S7Address / S7ReadItem / S7WriteItem：DB/M/I/Q 区域、字节与 Bit 读写项
  ├─ Devices
  │   └─ S7DeviceManager / S7DeviceRuntime / S7DeviceSnapshot
  ├─ Protocol
  │   ├─ TpktCodec / CotpCodec / S7CommCodec
  │   └─ S7ProtocolSession：COTP+Setup Communication 握手、Job 收放、批量拆分
  └─ Runtime
      └─ S7ConnectionRuntime / S7TransactionRequest
```

所有配置类统一实现 `Validate()` 返回错误列表；运行时对象统一以 `Runtime` 结尾。连接 ID 在连接管理范围内唯一、设备 ID 在连接内唯一，目前由硬编码配置保证，后续 JSON 配置阶段补充跨连接校验。

## 2. 连接与设备边界

- `ConnectionRuntimeBase<TRequest, TResponse>` 持有 `PriorityMailbox`、`ITransport`、pending 表、epoch、监督循环和自动重连；协议运行时通过 `OpenSessionAsync` / `ExchangeAsync` 适配。只有监督循环的消费者通过协议帧编解码器操作 `ITransport`；UI 线程、采集线程都通过公开的 `Read*Async / Write*Async` 进入邮箱。
- `ModbusDeviceRuntime` 只保存逻辑设备身份 `DeviceId`、协议地址 `UnitId` 以及运行时状态快照，不持有 Socket，也不负责连接；`S7DeviceRuntime` 同样只维护逻辑设备身份和健康快照。
- `UnitId` 是 Modbus 协议地址，`DeviceId` 是逻辑身份，两者独立。
- 帧模式由 `ModbusConnectionConfig.FrameMode` 决定运行时使用 TCP、RTU 还是 ASCII 帧编解码器；PDU 构造、校验和写后回读逻辑由三种模式共享 `ModbusPduCodec`。

## 3. 线程模型

### 控制面

- `ConnectAsync / DisconnectAsync` 使用 `SemaphoreSlim(1,1)` 串行化。
- 状态：`Disconnected -> Connecting -> Connected -> Disconnecting -> Disconnected`；连接级异常在开启自动重连时进入 `Reconnecting`，未开启或重试耗尽后进入 `Faulted`。
- 每次成功连接（包括自动重连）epoch 自增；请求携带 `(epoch, requestId)`。
- `DisconnectAsync` 顺序：取消循环 Token → 关闭传输层打断阻塞读 → 失败所有 pending → 等待监督循环退出 → 释放传输资源。
- 锁 `_sync` 内只做状态、pending 表、入队等内存操作，不做 I/O、不等待循环、不触发用户回调。

### 自动重连

- 配置项：`ModbusConnectionConfig.EnableAutoReconnect`（默认 `true`）、`AutoReconnectInitialDelay`（默认 1s）、`AutoReconnectMaxDelay`（默认 30s）、`AutoReconnectMaxAttempts`（默认 10），`Validate()` 校验延迟为正数、最大值不小于初始值、最大次数大于 0。
- 触发条件：只有已成功建立的连接在处理请求时发生连接级错误（超时、收发失败、协议违例、写后回读失败等）才触发自动重连；手动 `ConnectAsync` 首次连接失败只返回 `ConnectFailed`，不启动重连。
- 退避算法：第 n 次重试等待 `min(初始延迟 * 2^(n-1), 最大延迟)`。
- 状态流转：连接级错误 → 关闭传输、失败全部 pending、设备标记 Offline → 状态置为 `Reconnecting` → 按退避延迟调用 `ITransport.OpenAsync` → 成功则 epoch 自增并恢复邮箱循环，失败则继续下一次；达到 `AutoReconnectMaxAttempts` 后进入 `Faulted` 并停止。
- 控制面交互：`DisconnectAsync` 取消监督循环并终止自动重连；在 `Reconnecting` 期间调用 `ConnectAsync` 会取消当前退避、清理旧监督循环并立即执行一次手动连接（该手动连接失败同样不会再次自动重连）。
- 重连期间提交的请求快速返回 `Connection/NotConnected`（消息注明正在重连），不会进入邮箱排队。

### 数据面

- 高优先级队列：写请求；普通优先级队列：读请求。
- 唤醒通道容量为 1，仅传递唤醒信号，可合并。
- `HandleAsync` 是唯一消费者，只等待唤醒通道；唤醒后按公平策略排空：连续最多 8 条高优先级后处理 1 条普通请求，避免高优先级洪泛或普通读积压。
- 默认单在途请求：取出一条消息后完成一次或两次（写后回读）串行收发。
- `TaskCompletionSource` 使用 `RunContinuationsAsynchronously`，避免续体占用 I/O 循环。
- 调用方取消只取消排队和等待；已发出的帧由协议层超时或链路故障处理。

### 超时

- 请求提交时以单调时钟计算绝对 `deadline`，保存到邮箱消息。
- 循环取出消息后先检查是否过期；过期请求直接返回 `Request/ExpiredBeforeSend`，不再发送。
- 每次处理使用一个与循环 Token 关联的 `CancellationTokenSource`，按剩余时间设置单次超时；写后回读复用同一个 Token，共享总超时。
- TCP 发送后超时、接收失败或协议帧错误视为链路失步，进入 `Faulted` 并关闭传输层。

## 4. 写后回读事务

- 开关：`ModbusConnectionConfig.EnableWriteReadBack`，默认 `true`。
- 写请求进入邮箱后，`HandleAsync` 内部依次完成：写帧请求/响应 → 回读帧请求/响应 → 值比较。
- 不重新走邮箱，期间不插入其他请求，写和回读共用同一个超时。
- 映射：`05 -> 01`、`0F -> 01`、`06 -> 03`、`10 -> 03`。
- 结果语义：
  - 回读一致：写请求成功。
  - 回读不一致：`Verification/ValueMismatch`，连接保持 `Connected`。
  - 写已确认但回读设备异常：`Device/*`，消息注明写操作已确认。
  - 写已确认但回读超时/失败：`Connection/WriteConfirmedReadBackTimeout` 或 `Connection/WriteConfirmedReadBackFailed`，连接进入故障。

## 5. 分级错误模型

一级枚举 `ModbusErrorCategory` 决定处理策略，连接/重连逻辑只需判断一级分类：

| 一级分类 | 含义 | 是否连接级问题 |
|---|---|---|
| `Connection` | 未连接、连接失败、断开、收发失败、超时、协议违例、写结果未知、写后回读失败 | 是 |
| `Device` | 设备返回 Modbus 异常码，链路本身正常 | 否 |
| `Request` | 配置/参数/设备 ID 不合法，或发送前过期 | 否 |
| `Cancelled` | 调用方取消 | 否 |
| `Busy` | 队列已满 | 否 |
| `Verification` | 写后回读值不一致 | 否 |

二级错误码按分类拆分，不放在同一个枚举中：

- `ModbusConnectionError`：`NotConnected / ConnectFailed / Disconnected / SendFailed / ReceiveFailed / Timeout / ProtocolViolation / OutcomeUnknown / WriteConfirmedReadBackTimeout / WriteConfirmedReadBackFailed`。
- `ModbusDeviceError`：与 Modbus 异常码对应，如 `IllegalFunction / IllegalDataAddress / IllegalDataValue / ServerDeviceBusy` 等。
- `ModbusRequestError`：`InvalidConfig / InvalidDeviceId / InvalidAddress / InvalidQuantity / InvalidData / DeviceNotFound / ExpiredBeforeSend`。
- `ModbusVerificationError`：`ValueMismatch`。

## 6. 设备状态

- `ModbusDeviceStatus`：`Unknown / Online / Offline`。
- 请求成功：设备更新为 `Online`，清除 `LastError`。
- 设备异常或回读不一致：设备保持 `Online`（有响应），记录 `LastError`。
- 连接级失败：设备更新为 `Offline`；断开连接时所有设备标记 `Offline`。
- 快照通过不可变 `ModbusDeviceSnapshot` 原子替换，UI/采集线程可无锁读取。

## 7. 传输与协议

### TCP

- `TcpTransport` 负责 TCP 打开、关闭、读、写，支持连接超时、取消和重新打开。
- `ModbusTcpFrameCodec` 负责 MBAP 封装与响应校验：协议 ID 必须为 0，事务号、UnitId 必须匹配请求，MBAP 长度范围 3-254，正常响应按功能码校验长度和回显，异常响应映射为设备级错误。

### 串口传输

- `SerialTransport` 只使用同步 `SerialPort` API（`Open / Read / Write / Close / DiscardInBuffer`），不使用 `SerialPort.BaseStream` 异步读写，避免异步取消和超时不可控的问题。
- 配置项 `SerialPortConfig`：`PortName / BaudRate / Parity / DataBits / StopBits / Handshake / RtsEnable`，以及：
  - `ReadSliceTimeout`：同步读单次阻塞切片，结束后检查取消/残帧超时；
  - `InterFrameSilenceTimeout`：RTU 未知长度帧的静默判帧间隔；
  - `ResidualFrameTimeout`：残帧在接收缓冲区中的最大停留时间（同时限制首字节年龄和最后字节静默时间）。
- RTS：默认 `RtsEnable=false`，可配置开启/关闭；使用 `Handshake.RequestToSend` 或 `RequestToSendXOnXOff` 时由驱动控制 RTS，配置校验禁止同时 `RtsEnable=true`。
- 每次请求发送前调用 `DiscardInputAsync` 清理 OS 输入缓冲，帧编解码器同时清空本地接收缓冲，避免上次异常残留影响下一次请求。
- 关闭串口时先取消循环 Token，再同步关闭串口，短读切片保证阻塞读能快速退出。

### RTU / ASCII 帧处理

- RTU：`UnitId + PDU + CRC16(低字节在前)`；响应按功能码计算期望长度，异常响应固定 5 字节，读响应由 byteCount 推导，写响应固定 8 字节；无法识别的功能码在静默间隔后按完整缓冲帧校验，CRC 失败为协议错误。
- ASCII：`:` + 十六进制(UnitId + PDU + LRC) + `\r\n`；非法字符、长度、LRC 失败均为协议错误。
- 粘包/分包：`SerialFrameBuffer` 持续累积多次读取的字节，完整帧提取后处理；响应帧后额外粘附的字节在单在途模型下丢弃，防止污染下次请求。
- 残帧清理：`ModbusSerialFrameCodecBase` 在每轮读取/解析前检查首字节年龄与最后字节静默时间，超过 `ResidualFrameTimeout` 时清空缓冲区并返回 `Connection/Timeout`（消息注明残帧超时），运行时进入 Faulted。

## 8. S7 协议栈

### 连接与握手

- S7 连接成功必须依次完成：TCP 建连 → COTP CR/CC 握手 → S7 Setup Communication（`0xF0`）`Ack-Data` 且 Header ErrorClass/ErrorCode 为 0、协商 PDU 长度有效。
- 只有握手全部成功才进入 `Connected`、递增 epoch、启动邮箱循环；手动 `ConnectAsync` 任意一步失败只返回失败，不触发自动重连。
- 自动重连的每次尝试都重新执行 TCP + COTP + Setup Communication 完整握手；握手失败计为一次重连失败，继续退避，达到最大次数进入 `Faulted`。
- 默认目标参数：端口 102、Rack 0、Slot 1、ConnectionType PG、Local TSAP 0x0100、Remote TSAP 0x0101、请求 PDU 960、握手超时 5s。

### 编解码与批量事务

- TPKT：版本 3、4 字节头 + 长度读取，处理 TCP 分包粘包。
- COTP：CR/CC（TSAP、TPDU size）、DT Data 头；支持多段 DT 重组。
- S7comm：Header 校验（协议 ID 0x32、Ack-Data、PDU 引用匹配）、Setup Communication、Read Var、Write Var。
- S7ANY Item：支持 I/Q/M/DB 区域、DB 号、字节偏移、BitOffset、字节与 Bit 读写项。
- 批量多 Item：按协商 PDU 长度在同一个邮箱事务内拆分为多个 S7 Job 顺序执行，共享同一份请求超时；单条超过 PDU 返回 `Request/PduSizeExceeded`，不发送。
- 数据项对齐：S7 Read Var 响应数据项按偶数字节对齐，奇数长度后有填充字节；写请求数据项在多个 Item 之间奇数长度后补 0 填充；Item 错误响应保留完整 4 字节 Item 头。
- 写后回读：连接级 `EnableWriteReadBack` 默认开启；写成功项在同一事务内立即回读并比较，回读与写共享超时；不一致返回 `Verification/ValueMismatch` 项级错误且不断开连接；写确认后回读超时返回 `Connection/WriteConfirmedReadBackTimeout`，写确认后回读链路失败返回 `Connection/WriteConfirmedReadBackFailed`。

### 错误分级

- 一级：`Connection / Device / Request / Cancelled / Busy / Verification`；只有 `Connection` 触发重连。
- 连接级二级：`ConnectFailed / HandshakeFailed / CotpFailed / SetupFailed / HandshakeTimeout / Disconnected / SendFailed / ReceiveFailed / Timeout / ProtocolViolation / OutcomeUnknown / WriteConfirmedReadBackTimeout / WriteConfirmedReadBackFailed`。
- S7 Header 错误保留 `HeaderErrorClass + HeaderErrorCode`；`0x81` 应用关系类归连接级并触发重连，其余 Header 错误为 Device 级。
- Item return code 独立保留在 `S7ItemReturnCode`，批量结果逐项返回，不影响连接状态。

## 9. JSON 配置模型与采样值

### 配置边界

- `Him.Configuration` 只有持久化配置：统一使用 `*JsonConfig` 后缀，纯 DTO + Converter + Validator，不引用 `Him.Modbus` / `Him.S7` / `Him.Connections`，不包含 `ILogger`、传输层或运行时状态。
- 运行时配置 `ModbusConnectionConfig` / `S7ConnectionConfig` 与 JSON 配置彻底分离；后续由投影/映射层在校验通过后从 `ProjectJsonConfig` 生成运行时不可变快照，不把 JSON DTO 传进运行对象。
- JSON 多态：
  - 连接 `"type"`：`modbusTcp` / `modbusRtu` / `modbusAscii` / `s7`；
  - 点位 `"type"`：`modbus` / `s7`；
  - 使用 `JsonConverterFactory`（`CanConvert` 只匹配抽象基类）按 `"type"` 分派，写出时保留判别字段；未知/缺失类型抛出 `JsonException`，由 `JsonConfigLoader` 统一转为路径化错误。
- 公共点位配置：`PointId / Name / Description / Unit / Access(ReadOnly|ReadWrite) / DataType / Length / ByteOrder / Acquisition.IntervalMs / Alarm`。
- 字节序 `PointByteOrderJsonConfig`：`BigEndian(ABCD) / LittleEndian(DCBA) / BigEndianWordSwap(CDAB) / LittleEndianByteSwap(BADC)`；16 位数值只允许前两种，Bool/String/Bytes 只允许 BigEndian。
- 报警配置：`Enabled / Deadband / DelayMs / Thresholds(LowLow/Low/High/HighHigh)`，每个阈值包含 `Value` 和 `Level(Low/Medium/High/Critical)`；只允许数值点位；校验阈值顺序、回差和延时非负；报警状态由上层根据采样值计算，不进入采样值。
- 点位长度：`String` 配置最大字符数，`Bytes` 配置字节数，其余数据类型 `Length` 必须为 0。
- 校验器检查连接/设备/点位 ID 唯一性、串口参数与 RTS 流控冲突、Modbus UnitId/寄存器地址/数量、S7 Rack/Slot/PDU/DB 号/位偏移、连接与点位协议匹配等，错误带 JSON 路径。

### PointValue 与 PointSample

- `PointValue` 为 `readonly struct`：`Kind` + `ulong _bits`（整数、Bool、Float32/Float64 位模式）+ `string? _text` + `byte[]? _bytes`；不保存 `object`，数值读取和报警比较不装箱；提供强类型访问器和 `TryGetDouble`。
- `PointSample` 为 `readonly struct`：`ConnectionId / DeviceId / PointId / Name / Unit / DataType / Value / Quality / TimestampUtc / Sequence / SampleDuration / ErrorMessage`；不包含报警状态。
- 采样成功 `Quality=Good`；失败 `Quality=Bad`、`Value=Empty` 并带错误信息；超时未更新可标记 `Stale/Unknown`。

## 10. 采集、存储与报警

### TimeProvider

- 新模块统一注入 `TimeProvider`；`netstandard2.1` 类库通过 `Microsoft.Bcl.TimeProvider` 使用，采样时间戳、调度、报警延时和测试时间推进都不直接依赖系统时钟。
- 测试使用 `TestTimeProvider` 手动推进时间并触发 `ITimer`。

### 采集 Him.Acquisition

- `AcquisitionService` 为每条连接创建一个 `GroupState` 调度循环：
  - 分组初始 `NextDue = now`，到期执行源采集并等待完成；
  - 执行完成后 `NextDue += IntervalMs`，并跳过所有 `NextDue <= now` 的过期周期，不补采、不重叠；
  - 每个连接同一时刻只有一个采集请求在途；每个源只通过对应运行时读写接口取数。
- Modbus 计划：同 `Connection + Device/UnitId + IntervalMs + RegisterType` 分桶，按地址排序合并连续/重叠地址，寄存器每次最多 125、线圈/离散输入每次最多 2000，超限拆分。
- S7 计划：按 `DeviceId + IntervalMs` 分组，组内构造 `S7ReadItem` 批量读取，PDU 拆分由 S7 运行时处理；Bool 读取对应字节后按 BitOffset 解码。
- `PointValueCodec`：统一处理字节序 `BigEndian/LittleEndian/BigEndianWordSwap/LittleEndianByteSwap`、Modbus 寄存器/线圈、S7 String[2+n] 与位、数值类型解码。
- 绑定配置新增 `DeviceHealthJsonConfig`（`retryCount/offlineThreshold/offlineProbeIntervalMs`）并完成校验；**设备运行时离线门控/重试熔断尚未接入连接运行时**，作为下一步实现。

### 存储 Him.Storage

- `PointUpdateBatch` 承载批量 `PointSample`，`PointStorage` 使用有界 Channel 与单消费者。
- 双缓冲：写缓冲复制当前 front 后应用批次，更新整批完成后在短锁内交换 `front/back`；读取方拿 front 快照，不看到半批状态。
- 每个点位只保留最新一份 `PointSample`，按 `(TimestampUtc, Sequence)` 比较，旧时间戳样本丢弃；不保留历史。
- `FlushAsync` 用于等待队列中此前批次处理完成；`BatchCommitted` 在交换后发布实际接受的样本批次，供报警引擎消费。

### 报警 Him.Alarms

- `AlarmEngine` 单消费者处理样本批次、定时器消息、确认命令与刷新屏障；内部按点位评估四个阈值条件，外部每个点位只输出一个最高等级报警快照。
- 状态：`ActiveUnacknowledged / ActiveAcknowledged / ReturnedUnacknowledged / Normal`（快照只包含非 Normal）。
- 触发延时 `DelayMs` 通过 `TimeProvider.CreateTimer` 实现，只做触发延时；Pending 期间值恢复则取消。
- 回差按阈值方向判断：高限恢复需低于 `阈值 - Deadband`，低限恢复需高于 `阈值 + Deadband`。
- 每个点位一个最高等级（Level 优先，同级按 HighHigh > LowLow > High > Low 排序）；升级重置确认并触发 `Escalated` 事件，降级保留确认状态。
- `LatchUntilAcknowledged=true`：值恢复但未确认时进入 `ReturnedUnacknowledged`，确认后回 Normal；关闭锁存时恢复直接回 Normal。
- 事件：`Raised / Escalated / Acknowledged / Returned / Cleared`；无数据库，无报警历史持久化。

## 11. 报文发送/接收捕获

- 抽象在 `Him.Connections/Traffic/TrafficLogging.cs`：
  - `TrafficDirection { Sent, Received }`；
  - `TrafficFrame`：`ConnectionId / Protocol / Direction / TimestampUtc / Data / Hex`（Hex 在构造时一次性生成大写无分隔十六进制字符串）；
  - `ITrafficSink.Publish(connectionId, protocol, direction, span)`；
  - `NullTrafficSink`：默认空实现，不产生额外开销；
  - `TrafficLogHub`：有界 `Channel<TrafficFrame>`（默认 1024，`DropOldest`，非阻塞写入），`Reader` 供 UI 异步监听，`TimeProvider` 生成时间戳。
- 捕获点放在协议帧完整组装/解析层，而不是在 Transport 字节块层：
  - Modbus TCP：`ModbusTcpFrameCodec` 发送完整 ADU 后发布 Sent，读取完整 MBAP+PDU 后发布 Received；
  - Modbus RTU/ASCII：`ModbusSerialFrameCodecBase` 发送后发布 Sent，RTU 校验前发布完整帧，ASCII 在找到 CRLF 后发布 `:` 到 CRLF 的完整帧；
  - S7：`S7ProtocolSession` 在 COTP CR/CC、Setup Communication 握手以及每个 Job 请求/响应 TPKT 帧收发时发布，协议名为 `"s7"`。
- 运行时构造函数增加可选 `ITrafficSink? trafficSink`（Modbus/S7 均兼容原有调用）；未注入时使用空实现。
- UI 监听方式：注入同一个 `TrafficLogHub`，从 `hub.Reader.ReadAllAsync()` 读取 `TrafficFrame`，直接绑定 `Hex`。写入方不等待 UI，慢消费者只丢弃旧报文，不会阻塞 I/O 循环。

## 12. WPF 桌面端与权限控制（第一阶段）

### 项目分层

- `Him.Persistence`（netstandard2.1）：实体 `UserEntity`（Id、Username、PasswordHash、LastLoginAtUtc、Status、CreatedAtUtc、UpdatedAtUtc）、`PermissionEntity`、`UserPermissionEntity`；仓储接口 `IUserRepository` / `IPermissionRepository` 与 `InMemoryIdentityStore` 模拟实现。
- `Him.Application`（netstandard2.1）：`IPasswordHasher`（PBKDF2-SHA256，格式 `PBKDF2-SHA256$迭代次数$盐$哈希`）、`IAuthService`、`IUserSession`、`IPermissionService`、`IUserManagementService`。
- `Him.Desktop`（net10.0-windows，WPF）：Prism.DryIoc + CommunityToolkit.Mvvm；ViewModel 使用 `[ObservableProperty]` / `[RelayCommand]`。

### 登录与权限语义

- 默认内存库：`admin / 123456`，启动时通过 PBKDF2 生成哈希，不保存明文；默认管理员拥有全部权限。
- 用户数据库状态只有 `Online / Offline`：登录成功更新 `LastLoginAtUtc` 并置 Online，退出登录置 Offline。
- 权限模型：用户-权限多对多，默认权限字典包含 `users.manage / config.manage / devices.view / devices.write / alarms.view / alarms.ack / traffic.view`。
- 权限控制页面入口受 `users.manage` 控制：其他用户点击侧边栏“权限控制”直接显示“权限不足”页面内容；应用服务层对创建/更新/删除用户同样做权限校验。
- 用户增删查改：添加用户（用户名、初始密码、权限勾选）、编辑用户名/重置密码/调整权限、删除用户、查询列表（ID、名称、最近登录、当前状态）。内置 admin 不可删除、不可重命名，权限固定为全部；不能删除当前登录用户。
- 侧边栏“权限控制”对已登录用户始终可见，点击后由 PermissionViewModel 判断权限并切换权限不足/管理界面。

### Prism / MVVM / 视觉风格

- `ShellWindow` 作为 Prism Shell：顶栏显示当前用户和退出登录，左侧导航栏，中间 `ContentRegion`。
- 启动时 region 导航到 `LoginView`；登录成功发布 `UserLoggedInEvent`，Shell 更新登录状态并导航 `PermissionView`；退出登录调用 `LogoutAsync` 并导航回 `LoginView`。
- `PasswordBox` 通过 `PasswordBoxBinding` 附加属性与 ViewModel 双向绑定。
- 工业灰白主题：`Themes/Colors.xaml`（灰白背景、钢蓝强调色、红/绿状态色）+ `Themes/Controls.xaml`（扁平按钮、紧凑 DataGrid、输入框、卡片容器），正文使用 Microsoft YaHei UI / Segoe UI。
- 权限页面一屏布局：左侧用户 DataGrid，右侧用户/权限编辑面板，顶部操作按钮，底部提示。

### 系统配置编辑器

- `Him.Application.Configuration` 不依赖 WPF：`ConfigurationViewModel` 管理 `ObservableCollection<ConnectionNodeViewModel>`、选中节点、搜索、权限、未保存状态和加载/保存/添加/删除命令。
- 节点 ViewModel 每个类型独立文件，直接对应 JSON 配置对象：连接公共字段 + 协议字段（`ModbusTcpConnectionNodeViewModel` / `ModbusSerialConnectionNodeViewModel` / `S7ConnectionNodeViewModel`），设备（`ModbusDeviceNodeViewModel` / `S7DeviceNodeViewModel`），点位（`ModbusPointNodeViewModel` / `S7PointNodeViewModel`）；`AlarmThresholdViewModel` 保存阈值文本与等级，空文本表示未配置。
- `ConfigNodeFactory` 负责 `ProjectJsonConfig <-> 节点树` 映射与默认模板：新建连接自动创建默认设备（Modbus 选下一个可用 UnitId，S7 自动 1 个设备），新建设备/点位自动生成不重复 ID；`ToJsonConfig()` 在保存前统一校验。
- 配置页 `ConfigurationView`：左侧 TreeView 通过显式分级 `HierarchicalDataTemplate` 渲染三层节点，`TreeViewItem` 的 `IsSelected/IsExpanded/IsVisible` 绑定节点属性；右侧 `ContentControl` 通过按具体节点类型的 `DataTemplate` 切换编辑器，公共片段复用 `ConnectionCommonFieldsView` / `DeviceCommonFieldsView` / `PointCommonFieldsView`。
- 文件交互边界：`IConfigFileService`（打开/保存 JSON 对话框、UTF-8 读写）与 `IConfigPromptService`（确认/错误提示）由 Desktop 实现；加载使用 `JsonConfigLoader`，保存使用 `ProjectJsonConfigValidator` + `JsonConfigSerializer`；阈值非数字或配置校验失败不弹出保存对话框、不写文件。
- 搜索通过节点 `Matches` 与递归 `ApplyFilter` 实现：保留匹配节点及其祖先路径，匹配父节点时其子节点全部可见，清空搜索恢复完整树；节点属性变化标记 `IsDirty`（忽略选择/展开/可见性变化），界面显示“未保存”标记。
- 权限不足时 `ConfigurationViewModel.Initialize()` 清空编辑树并阻止全部命令；Desktop 注册 `ConfigFileService`、`ConfigPromptService`，并导航注册 `ConfigurationView`。

## 13. 设备监控界面（WPF + ScottPlot）

### 配置来源与生命周期

- `ConfigurationWorkspace` 是配置页与监控页之间的共享配置快照，包含 `CurrentConfig`、`SourcePath` 与递增 `Version`。
- 配置页加载/保存成功后调用 `SetConfig`；配置页重新进入时若工作区版本变化且当前不脏，则自动重载工作区配置；监控页导入 JSON 后也写入工作区，并可用 `ConfigurationViewModel` 在同一次会话中继续编辑。
- 监控 ViewModel 注册为 Desktop 单例；`MonitoringView` 每次 `Loaded` 时调用 `Initialize()` 检查 `devices.view` 权限并同步工作区版本；`ShutdownAsync()` 在退出登录和应用退出时统一调用，逐个停止会话。

### 运行时接入与会话

- `MonitoringConfigProjector.Project` 把 `ProjectJsonConfig` 转换为 `MonitoringConnectionDefinition`：
  - 每个点位映射为 `ModbusAcquisitionPoint` 或 `S7AcquisitionPoint`（含数据类型、字节序、地址、周期），同时根据 `AlarmJsonConfig` 生成 `PointAlarmRule`，不修改纯配置 DTO。
  - `MonitoringRuntime.Create` 根据连接类型构造 `ModbusConnectionRuntime`/`S7ConnectionRuntime` 及 `TcpTransport`/`SerialTransport`，并把连接运行时、传输层日志统一接入 `MonitoringLogSink`。
- `MonitoringConnectionSession` 在连接时创建完整管道：`TrafficLogHub`（报文）→ `PointStorage` → `AlarmEngine`，`AcquisitionService` 使用现有 Modbus/S7 采集源按配置周期自动采集；`PointStorage.BatchCommitted` 样本同时投递给 UI 会话更新和 `AlarmEngine.PostSamplesAsync`。
- 单读：用该点位单独构造 `ModbusAcquisitionGroup` / `S7AcquisitionGroup` 并调用现有采集源 `ExecuteAsync`，结果写入同一个 `PointStorage`，因此单读同样更新实时值、趋势和报警。
- 断开/失败：按采集停止 → 取消存储订阅 → 释放连接运行时 → 释放报警/存储 → 停止报文读取的顺序清理；会话内所有后台线程在释放时终止。

### 线程与 UI 更新

- `MonitoringViewModel` 在 UI 线程 `Initialize/ApplyConfiguration` 时捕获 `SynchronizationContext`；`ConnectionMonitorTabViewModel` 把它作为 `_uiContext`，后台存储/日志/报文事件通过 `PostToUi` 回到 UI 线程更新 `ObservableCollection` 与点位 ViewModel。
- 连接状态、自动重连状态和报警等级数量由 `MonitoringView` 的 250ms `DispatcherTimer` 调用 `MonitoringViewModel.Refresh()` 轮询更新；报警数量使用 `AlarmEngine.GetSnapshot()`，按点位归属设备汇总严重/高/中/低四档。
- 每个点位 `PointTrendBuffer` 是固定容量 600 的环形缓冲（仅存有效数值，忽略 NaN/Infinity）；趋势控件只在选中点位/勾选集合或版本变化时清空并重建 ScottPlot 序列，避免每个刷新周期无意义重绘。

### WPF 控件

- `TrendPlotControl`：封装 `ScottPlot.WPF.WpfPlot`，支持 `SelectedPoint`（读取 `Tab.SelectedPoint`）与 `Overview`（汇总 `IsTrendChecked` 点位）两种模式；时间轴使用 `Axes.DateTimeTicksBottom()` + OADate，总览模式显示图例；颜色按点位 `TrendColorIndex` 从固定工业色调色板取色。
- 日志：`MonitoringLogSink` 记录运行时日志（限制 300 条），`TrafficLogEntry` 格式化 Hex 帧（TX/RX）；标签页内左右分栏 `ListBox` 最新置顶展示，新增时裁剪尾部。
- 布局：`MonitoringView` 的空状态与权限不足页复用卡片样式；连接内容为“顶部状态栏 + 设备/曲线中部 + 底部日志区”；设备卡片报警徽标使用四色（严重红/高橙/中琥珀/低钢蓝），无报警时降低透明度。

## 14. 点位写入、报警确认与报警历史窗口

### 点位写入

- `PointWriteCodec.TryParse` 按点位数据类型解析文本：Bool 支持 true/false、1/0、on/off、开/关；整数/浮点使用 InvariantCulture 并做范围校验；String 检查不超过配置长度；Bytes 支持 `01 0A FF`、`01-0A-FF`、逗号分隔的十六进制。
- `PointWriteCodec.EncodeCanonical` 生成网络大端规范字节；`TransformByteOrder` 按 `PointByteOrder` 编码为设备字节序；`ToRegisters` 将偶数长度字节拆为 Modbus 寄存器；`EncodeS7String` 按 `maxLength + 2` 生成 S7 String 格式（长度字节 + 实际长度 + ASCII 字符）。
- `MonitoringConnectionSession.WritePointAsync` 仅允许可写点位：
  - Modbus Coil → `WriteSingleCoilAsync`；HoldingRegister → `WriteMultipleRegistersAsync`（单点最多 123 个寄存器，运行时按配置执行写后回读）；DiscreteInput/InputRegister 返回不支持写入。
  - S7 Bool → `WriteBit`；其他类型 → `S7WriteItem` 字节写入（运行时写后回读）；Inputs 区域视为不可写。
- 写入成功由标签页自动调用单点读取刷新实时值/曲线/报警；写入失败或输入无效时显示错误并写入运行日志，不修改当前显示值。

### 报警历史与确认

- `MonitoringConnectionSession` 订阅 `AlarmEngine.AlarmEvent`，通过 `AlarmChanged` 转发给标签页；标签页在 UI 线程处理事件，按点位维护 `AlarmHistory`（全部历史，最新在前）与 `PendingAlarmHistory`（需要确认的最新报警，最新在前）。
- 事件处理：
  - Raised/Escalated：关闭该点位旧的未关闭记录（“已被新报警替代”），创建新历史记录；
  - Returned：更新当前未关闭记录为“已恢复·待确认”，仍保留在待确认列表；
  - Acknowledged：更新记录状态/确认时间；活动已确认记录从待确认列表移除；
  - Cleared：更新记录并标记关闭（“已清除”），从待确认列表移除。
- `PointMonitorViewModel.SetAlarm(level, status)` 将点位行徽标显示为“等级·待确认 / 等级·已确认”；`AlarmHistoryItem` 触发计算属性通知（状态文本、摘要、时间、确认时间等）。
- 选中点位展开区包含：写入输入框+写入按钮、单读按钮、“报警历史（待确认 N）”按钮，以及待确认报警下拉 `ComboBox`（`DisplayMemberPath=Summary`）。
- `IAlarmHistoryDialogService` 由 Desktop `AlarmHistoryDialogService` 实现，模态打开 `AlarmHistoryWindow`；`AlarmHistoryViewModel` 管理 `AlarmHistory`/`PendingAlarmHistory` 视图、选中行、确认选中/确认全部待确认/刷新命令及权限提示，窗口关闭时 `Dispose` 取消集合订阅。
- `AlarmHistoryWindow` 使用只读 `DataGrid` 展示触发时间、等级、阈值类型、触发值、阈值、状态、确认时间、最近变化；待确认行浅红底；顶部按钮“确认选中报警 / 确认全部待确认 / 刷新 / 关闭”。

### 权限模型

- 写入：`devices.write`；确认：`alarms.ack`。`ConnectionMonitorTabViewModel` 根据 `IPermissionService` 计算 `CanWritePoints` / `CanAcknowledgeAlarms`；点位 `CanWrite/CanWriteNow` 叠加写权限；`WriteHint` 在无权限时提示“无设备写入权限（devices.write）”。
- `AlarmHistoryViewModel` 暴露 `CanAcknowledge/CanAcknowledgeSelected/CanAcknowledgeAll/PermissionHint`，窗口按钮绑定这些属性；即使通过命令或直接调用方法，`ConnectionMonitorTabViewModel.WritePointAsync/AcknowledgeAlarmAsync` 也会重新校验权限并记录拒绝日志。
- 报警历史查看不要求 `alarms.ack`，只限制确认操作。

## 15. SQLite + Dapper 持久化

### 数据库与配置

- 存储位置固定在解决方案根目录 `DBSQL/him.db`（由 `DatabaseSettingsLoader` 从 `AppContext.BaseDirectory` 向上查找 `Him.sln` 定位；运行时自动创建目录与文件），不使用环境变量。
- `DBSQL/database.json` 配置 `retentionDays`（默认 180，0 表示不清理）与 `cleanupIntervalHours`（默认 24）；加载后创建 `DatabaseOptions` 并校验。
- `SqliteConnectionFactory`：每次操作创建独立连接；启用 `Foreign Keys=True`、`Default Timeout=5`，打开后执行 `PRAGMA busy_timeout=5000`；`DatabaseInitializer` 设置 `journal_mode=WAL`、`synchronous=NORMAL`。
- 时间统一以 ISO-8601 UTC 文本存储，通过 `SqliteDateText.Format/Parse` 显式转换；枚举存整数、布尔存 0/1；列名 snake_case 通过 Dapper `MatchNamesWithUnderscores` 映射。
- 迁移脚本作为 `Him.Persistence` 内嵌资源（`Sqlite/Migrations/*.sql`）；`schema_migrations` 记录版本/描述/应用时间；每个迁移在单独事务内执行；初始脚本创建所有表、索引并写入 7 项默认权限。

### 表结构要点

- `users`：主键自增、`username` 唯一忽略大小写、PBKDF2 哈希、在线状态、最近登录时间、创建/更新时间。
- `permissions`、`user_permissions`：权限字典（固定种子 id 1-7）与用户权限多对多；`ON DELETE CASCADE`。
- `alarm_history`：`incident_id` 主键，保存连接/设备/点位/点位名称、等级、阈值类型、触发值/阈值、状态、锁存标记、`is_closed`/关闭原因、开始/最近变化/确认/恢复/清除时间、确认用户 ID/用户名；索引覆盖 `(connection_id, device_id, point_id, started_at_utc DESC)`、`started_at_utc DESC` 与 `status`。
- `operation_logs`：审计 ID、时间、用户 ID/用户名、分类（Auth/User/Config/Device/Alarm）、动作、目标、成功标记与详情；索引覆盖时间与分类+时间。

### 仓储、种子与事务

- `SqliteUserRepository` / `SqlitePermissionRepository` 替代生产环境内存仓储；`InMemory` 保留给单元测试。
- `IUserRepository` 新增 `AddWithPermissionsAsync` / `UpdateWithPermissionsAsync`，`SqliteUserRepository` 在单个事务内写入用户并替换权限关联，`UserManagementService` 创建/更新用户改用该事务方法；`SqliteUserRepository` 捕获唯一/外键约束并转换为业务异常。
- `SqliteIdentitySeed` 检查 `admin` 不存在时创建默认管理员并授予全部权限，重复调用幂等。
- `DatabaseInitializer.InitializeAsync` 结束时执行 `UPDATE users SET status=0 WHERE status<>0`，避免上次异常退出残留在线状态。
- `App.CreateShell` 在解析 Shell 前同步完成迁移、权限/管理员种子初始化并启动清理服务；失败时 MessageBox 提示并终止启动。

### 报警历史持久化流程

- `AlarmHistoryRecord` 为数据库实体；`AlarmHistoryItem.ToRecord/FromRecord` 在 Application.Monitoring 中映射实时记录与持久化记录。
- `AlarmHistoryPersistenceService` 使用单消费者无界 `Channel<AlarmHistoryMessage>` 异步执行 `IAlarmHistoryRepository.UpsertAsync`，保证同一 `incident_id` 的先插后更顺序；提供 `FlushAsync`，异常仅记录日志不阻塞报警处理。
- 标签页事件处理：
  - Raised/Escalated：关闭旧记录并逐条写入更新，插入新记录并落库；
  - Acknowledged/Returned/Cleared：更新内存记录并落库；Clear 额外记录 `Alarm/AlarmCleared` 审计；确认人由 `IPermissionService.CurrentUser` 记录到 `AcknowledgedByUserId/AcknowledgedByUsername`。
- 启动/加载标签页：`LoadPersistedAlarmsAsync` 查询该连接 `is_closed=0 AND status IN (0,2)` 的报警记录，转换为 `AlarmHistoryItem(IsLive=false)` 合并到点位历史与待确认列表；`RefreshAlarms` 在没有实时快照时使用待确认历史显示点位徽标与设备报警数量，因此重启后待确认报警仍能显示。
- 确认报警：
  - 实时记录且连接在线 → 调用 `AlarmEngine.AcknowledgeAsync`，由事件更新记录并落库；
  - 历史/离线记录 → 直接通过仓储更新记录为已关闭（`Status=Normal`、`CloseReason='历史记录已确认'`、确认时间与确认用户），并更新内存项；无需重连即可确认历史待确认报警。
- 打开报警历史窗口前 `LoadPointHistoryAsync` 按点位读取最近 200 条持久化历史并与内存记录按 `incident_id` 去重合并、按触发/变化时间倒序展示。
- 保留策略：`DeleteClosedBeforeAsync` 只删除 `is_closed=1` 且 `last_changed_at_utc < cutoff` 的记录；待确认记录不受清理影响。

### 操作审计与清理

- `IOperationLogService` / `OperationLogService`：单消费者队列写入 `operation_logs`；`Log(userId, username, category, action, target, success, detail)` 由业务模块调用，`FlushAsync`/`DisposeAsync` 保证退出前排空。
- 审计接入：`AuthService`（登录空凭证/密码错误/成功、退出）、`UserManagementService`（增/改/删成功与权限不足失败）、`ConfigurationViewModel`（加载/保存成功与保存校验失败）、`ConnectionMonitorTabViewModel`（点位写入成功/失败、报警确认成功/失败、报警清除）。
- `PersistenceCleanupService`：启动时立即执行一次清理，之后按 `cleanupIntervalHours` 循环；计算 `cutoff = UtcNow - retentionDays`，调用报警历史与操作日志仓储按天删除并记录删除数量日志。
- 退出顺序（`App.OnExit`）：停止监控会话 → 停止清理定时器 → 退出登录（记录审计）→ 排空/释放报警历史写入服务 → 排空/释放操作日志服务。

## 16. 点位历史存储与查询

### 配置与数据库

- `PointJsonConfig.History`（`PointHistoryJsonConfig`）：`enabled` 默认 true，`intervalMs` 默认 1000；校验 `intervalMs > 0`；配置编辑器点位面板支持编辑，`PointNodeViewModel` 负责往返映射。
- `MonitoringPointDefinition` 增加 `HistoryEnabled` / `HistoryIntervalMs`（构造参数默认 true / 1000），投影器从点位配置映射。
- 迁移 `002_point_history.sql` 创建 `point_history` 表：
  - 定位与显示：`connection_id`、`device_id`、`point_id`、`point_name`、`unit`；
  - 值与质量：`data_type`、`value_kind`、`value_number REAL NULL`、`value_text`、`quality`、`error_message`；
  - 时间：`timestamp_utc` ISO 文本与 `timestamp_ms INTEGER`（UTC 毫秒，查询/分组/清理均用毫秒）；`sequence`。
  - 索引：`(connection_id, device_id, point_id, timestamp_ms DESC)`、`(timestamp_ms)`。
- `DatabaseOptions.PointHistoryRetentionDays` 默认 30（`DBSQL/database.json` 的 `pointHistoryRetentionDays`，0 表示不清理）；`PersistenceCleanupService` 单独按该天数调用 `IPointHistoryRepository.DeleteBeforeAsync`。

### 写入链路

- `MonitoringConnectionSession` 构造函数接收可选 `IPointHistoryPersistenceService`，在 `PointStorage.BatchCommitted` 中按 `PointKey` 找到点位定义后调用 `Enqueue(sample, definition)`。
- `PointHistoryPersistenceService`：
  - 内存状态按点位记录 `LastQuality` 与 `LastWrittenMs`（锁保护），判定规则：
    - `history.enabled=false`：跳过；
    - 首次样本：写入；
    - 质量与上次不同：立即写入（Good→Bad、Bad→Good、Bad→Stale 等）；
    - 同质量且为 Good：距上次写入达到 `history.intervalMs` 才写入；
    - 同质量且为 Bad/Stale：跳过，避免离线重复刷屏。
  - 样本转为 `PointHistoryRecord`：`value_number` 由 `PointValue.TryGetDouble` 得到（Bool 为 0/1，String/Bytes 为 null），`value_text` 使用统一格式化（空值显示 `--`），UTC 时间格式与毫秒一致。
  - 单消费者无界 Channel；消费端累积最多 200 条在单个 SQLite 事务中批量插入，失败记录日志并丢弃该批；`FlushAsync` 通过完成消息保证已有记录刷盘；`DisposeAsync` 完成通道并等待循环退出。
- 生命周期：App 注册单例，监控会话连接期间持续写入；应用退出顺序在停止监控会话后释放并排空点位历史服务。

### 查询与聚合

- `SqlitePointHistoryRepository`：
  - `InsertBatchAsync`：Dapper `ExecuteAsync` 在一个事务中逐条参数化插入；返回 0 条直接跳过。
  - `QueryRawAsync`：子查询按 `timestamp_ms DESC, id DESC` 取最新 `limit` 条（上限 20000，默认 5000），外层按时间正序返回，便于绘图。
  - `QueryAggregatedAsync`：筛选 `value_number IS NOT NULL`，按 `CAST(timestamp_ms / bucketMs AS INTEGER) * bucketMs` 分桶，返回 `BucketStartMs/Average/Minimum/Maximum/SampleCount`，按桶时间正序（上限 5000，默认 2000）。
  - `DeleteBeforeAsync`：`DELETE FROM point_history WHERE timestamp_ms < cutoffMs`。
- `PointHistoryViewModel`：
  - 范围选项：15 分钟、1 小时、8 小时、24 小时、7 天、30 天、自定义；快捷范围在查询时按当前时间重新计算，时间文本格式 `yyyy-MM-dd HH:mm:ss`（本地时间），转换为 UTC 毫秒查询。
  - 范围 ≤ 2 小时或非数值点位：原始查询 5000 条；范围 > 2 小时且数值点位：自动选桶（从 1s/5s/10s/30s/1m/5m/15m/1h/6h 取首个大于等于 `rangeMs/1000` 的值，约控制 1000 桶以内），调用聚合查询。
  - 原始结果：填充 `Rows`、统计样本数/最新值/最小/最大/平均/异常质量数量，数值行按时间升序生成绘图数据；String/Bytes 不生成曲线并给出提示。
  - 聚合结果：填充 `Buckets`、合计样本数、加权平均、桶最小/最大，绘图使用桶平均值；异常质量数量显示 `--`。
  - 查询结果通过 `PlotDataChanged` 事件通知窗口；桌面端只在事件触发时重绘 ScottPlot。
- `PointHistoryWindow`：时间范围工具栏、汇总卡片、`WpfPlot` 历史曲线、原始 DataGrid 与聚合 DataGrid 按 `IsRawMode/IsAggregated` 切换；窗口加载时自动执行一次默认范围查询；关闭按钮/状态栏。
- 监控页选中点位展开区按钮顺序：写入输入框+写入按钮、单读、历史查询、报警历史、待确认报警下拉。

## 17. 当前限制

- 单在途请求，未实现多请求流水线。
- 监控模块内部已有 `ProjectJsonConfig -> MonitoringConnectionDefinition/MonitoringRuntime` 投影与会话引导，但尚未抽出全局统一连接管理器；配置编辑器仍为文件级加载/保存，运行中的监控会话在重新进入页面时按工作区配置重建，未提供热重载或运行中增量应用。
- 设备离线门控/重试熔断尚未接入 Modbus/S7 连接运行时的每次操作入口；`DeviceHealthJsonConfig` 字段与校验已准备。
- Storage 与 AlarmEngine 当前由监控会话内部事件串联，尚未抽出全局引导层；报警历史已持久化到 SQLite，但尚未提供历史数据导出、分页 UI 或独立全局报警查询页面。
- 用户/权限、报警历史和操作日志已使用 SQLite 持久化；配置 JSON 快照、原始 Hex 报文和运行日志不写入 SQLite；应用异常退出时在线状态在下次启动由初始化器统一重置，未实现严格会话超时。
- 监控页支持连接/断开、自动采集、单读、点位写入、报警确认、实时曲线、报警数量、待确认下拉、报警历史窗口与 Hex/运行日志；尚未提供独立报警确认页面、报警声音提示、历史导出与批量点位写入。配置编辑器仍为文件级加载/保存。
- 监控趋势每点位仅保留最近 600 个数值点，报警与运行日志为内存有限缓冲；点位历史已持久化到 SQLite（默认 1000ms 抽稀、保留 30 天），长范围查询自动聚合，暂不支持历史 CSV 导出、跨点位对比曲线或自定义任意聚合函数；报警确认权限与写入权限仅在当前会话权限快照内生效，管理员修改当前登录用户权限后需重新登录刷新。
- SQLite 数据库为单文件本地库，未提供 SQLCipher 加密或数据库自动备份/迁移回滚机制；升级前备份需人工完成。
- 未实现句柄/租约。
- 串口 RTS 目前通过 `SerialPortConfig.RtsEnable` 在打开时设置，未提供运行时动态切换接口。
- S7 当前仅面向模拟 S7-1500（Rack 0、Slot 1），未做多型号兼容和路由扩展。
