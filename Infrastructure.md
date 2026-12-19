# Infrastructure

## 1. 分层与模块

```text
Him.Core
  └─ Buffers/ByteBuffer：大端写入、扩容、切片等基础缓冲能力

Him.Protocol.Modbus
  ├─ Configuration
  │   ├─ ModbusConnectionConfig：连接参数、超时、队列容量、写后回读开关
  │   └─ ModbusDeviceConfig：DeviceId、UnitId
  ├─ Results
  │   ├─ ModbusErrorCategory（一级错误分类）
  │   ├─ ModbusConnectionError / ModbusDeviceError / ModbusRequestError / ModbusVerificationError（二级错误码）
  │   └─ ModbusError / ModbusResult / ModbusResult<T>
  ├─ Devices
  │   ├─ ModbusDeviceManager：保存连接上的设备运行时快照
  │   └─ ModbusDeviceRuntime / ModbusDeviceSnapshot / ModbusDeviceStatus
  ├─ Transport
  │   ├─ ITransport：Open/Close/Read/Write 抽象
  │   └─ TcpTransport：TCP 连接实现
  ├─ Protocol
  │   ├─ ModbusRequest
  │   └─ ModbusTcpCodec：MBAP/PDU 编解码、响应校验、写后回读验证
  └─ Runtime
      ├─ PriorityMailbox：高/普通两条有界队列 + 唤醒通道
      ├─ MailboxMessage
      └─ ModbusConnectionRuntime
```

所有配置类统一实现 `Validate()` 返回错误列表；运行时对象统一以 `Runtime` 结尾。连接 ID 在连接管理范围内唯一、设备 ID 在连接内唯一，目前由硬编码配置保证，后续 JSON 配置阶段补充跨连接校验。

## 2. 连接与设备边界

- `ModbusConnectionRuntime` 持有 `PriorityMailbox`、`ITransport`、`ModbusDeviceManager`、pending 表和连接 epoch。
- `ModbusDeviceRuntime` 只保存逻辑设备身份 `DeviceId`、协议地址 `UnitId` 以及运行时状态快照，不持有 Socket，也不负责连接。
- 只有 `ModbusConnectionRuntime` 内部的 `HandleAsync` 循环操作 `ITransport`；UI 线程、采集线程都通过公开的 `Read*Async / Write*Async` 进入邮箱。
- `UnitId` 是 Modbus 协议地址，`DeviceId` 是逻辑身份，两者独立。

## 3. 线程模型

### 控制面

- `ConnectAsync / DisconnectAsync` 使用 `SemaphoreSlim(1,1)` 串行化。
- 状态：`Disconnected -> Connecting -> Connected -> Disconnecting -> Disconnected`，连接级异常进入 `Faulted`。
- 每次成功连接 epoch 自增；请求携带 `(epoch, requestId)`。
- `DisconnectAsync` 顺序：取消循环 Token → 关闭传输层打断阻塞读 → 失败所有 pending → 等待 `HandleAsync` 退出 → 释放传输资源。
- 锁 `_sync` 内只做状态、pending 表、入队等内存操作，不做 I/O、不等待循环、不触发用户回调。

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

- `ITransport` 负责字节级打开、关闭、读、写；`TcpTransport` 支持超时、取消和重新打开。
- `ModbusTcpCodec` 负责 MBAP 封装、PDU 构造、响应形状校验、返回功能码与事务号匹配。
- 响应校验：协议 ID 必须为 0，事务号、UnitId 必须匹配请求，MBAP 长度范围 3-254，正常响应按功能码校验长度和回显，异常响应映射为设备级错误。
- 当前仅实现 Modbus TCP，串口 RTU 可在后续实现自己的 `ITransport` 和编解码器。

## 8. 当前限制

- 单在途请求，未实现多请求流水线。
- 手动 `ConnectAsync / DisconnectAsync`，未实现自动重连策略。
- 无连接管理器，连接 ID 的跨连接唯一性待 JSON 配置阶段校验。
- 未实现句柄/租约、点位缓存和采集调度器。
- 无配置文件加载，当前配置由代码硬编码创建。
