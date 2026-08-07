# 18.48.15 client join 握手下发身份与 host 监听面（设计，2026-08-04）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.48 UI session entry 的重新裁决与冻结设计（2026-08-04）](22-ui-session-entry-design.md) · 下一册：[18.48.16 Presentation UI 系统的冻结设计（2026-08-04）](24-presentation-system-design.md)

本册是 18.48 的子设计，落实「UI Host 与 UI Join 同批交付」所需的 join 侧改造。本册与 18.48 同属**未实现**状态。
参照仍固定在 RWMT revision `4a3be276bbf90cc597abfa5b299935ca8eeeb285`。

## 18.48.15.1 前提修正：握手平面已经存在，缺的是接线

18.48.8 初版把 join 记为「必须先做 B 批的 hello/admission 握手」，据此拆出 C1/C2。**静态核对后该前提不成立**：session 握手平面
是完整的，只是从未被 production 调用过——与 18.47 发现的其它 owner 同一形态。

| 已存在的能力 | 位置 | 现状 |
|---|---|---|
| 客户端握手状态机（`Unbound → HelloPending → AdmissionInstalled`） | `ClientHandshakeDriver.cs:9-16,64-88,116-156` | 已实现 |
| hello / reconnect 发送口 | `ISessionHandshakeTransportPort`（`SessionHandshakeContracts.cs:96-100`） | 已实现 |
| host 下发 admission 的发送口 | `IHostSessionControlTransportPort.TrySendAdmission`（同上 `:102-107`） | 已实现 |
| **admission 已经携带 host 下发的身份** | `ClientAdmission.Peer` / `CanonicalGeneration` / `LeaseBinding`（`SessionControlContracts.cs:200-203`） | 已实现 |
| 握手 driver 已在 bootstrap 内构造 | `AuthenticatedControlBootstrap.cs:37-91` | 已实现 |
| session control 入站分派 | `SessionControlIngress.cs` | 已实现 |

`TryStartHello` 在 production 中**零 caller**（唯一引用在 `NetworkTransportPorts` 的实现与一个 Headless 测试）。
`ProductionSessionActivationOwner.HandleClient`（`:184-202`）跳过整个握手，直接
`_sessions.TryActivateClient(CreateClientIdentityPlaceholder(request))`。

**结论：B 批不是「造一套握手」，而是「把已有握手接上，并删掉绕过它的带外契约」。** 因此 18.48.8 的 C1/C2 拆分依据消失，
同批交付成立。

## 18.48.15.2 真正的设计倒置只有三处

| # | 倒置 | 位置 | RWMT 对应形状 |
|---|---|---|---|
| J1 | 客户端用带外 `hostSenderId` / `sessionEpoch` **在本地伪造 host 身份**，`IsExpectedClientHost` 再拿同一份 configuration 自校验 | `RiptideNativeTransportLifecycle.cs:421-426`、`Carriers.cs:240-250` | 客户端只有 `Connect(address, port, username)`，服务端连接就是身份本身 |
| J2 | 客户端**本地重算** lease binding，与 host 下发的 admission 比对相等 | `ClientHandshakeDriver.cs:152-153` + `TransportDirectories.cs:435-447` | `Multiplayer.session.playerId = packet.playerId`——**采纳**，不重算（`ClientJoiningState.cs:75`） |
| J3 | owner 伪造 `TrustedProposalIdentity` 交给 `TryActivateClient`，握手结果根本没参与 | `ProductionSessionActivationOwner.cs:324-332,189-191` | `ServerJoiningState` 走完才 `ChangeState(ServerLoading)`，身份是握手产物 |

三处的共同点：**用「双方各自算一遍、比对相等」冒充「一方签发、另一方采纳」**。两者在双机手工对齐时表现相同，在产品里
前者不可能成立。

## 18.48.15.3 第四处缺口：host 根本没有监听面

`HandleHost` 只激活 `LoopbackHostTransportConfiguration`（`ProductionSessionActivationOwner.cs:151-155`）；
`request.BindAddress` / `Port` 仅被 `BuildArtifactId` 拿去拼字符串（`:320-322`）。**production 从未在任何端口上监听**，
Riptide host lifecycle 有工厂分支（`NativeTransportFactory.cs:16-20`）但无人以 `RiptideHostTransportConfiguration`
调用它。

而 `NativeTransportActivationPort` 是**单发**的：`_activationConsumed` 一旦置位就不再接受第二次激活（`:69-82`）。
所以「loopback + LAN 监听同时存在」在当前形状下无法表达。

RWMT 对应物：`MultiplayerServer.netManagers` 是一个**列表**，`TryStartLocalServer` 按 settings 往里加 LiteNet / LAN /
Steam manager（`HostWindow.cs:487-513`），而 host 自己的 loopback 连接是另建的 `LocalConnection.Paired`
（`HostUtil.cs:179-188`）。**一个 server、多个 net manager、外加一条 loopback**，这正是 ONI 缺的形状。

## 18.48.15.4 目标 host 链（在 18.47.9 的基础上补监听面）

```text
TryBeginHost(request)                                     [Idle → HostArming]
 → CompositeHostTransportConfiguration
     ├─ LoopbackHostTransportConfiguration(epoch)        = LocalConnection.Paired
     └─ RiptideHostTransportConfiguration(bind, port, epoch) = netManagers.Add(LiteNet)
 → 取 loopback carrier 的 ConnectionGeneration，得 host TrustedProposalIdentity
 → …（18.47.9 原链不变：Capture → fence.Begin → Load → genesis → BindHostSession）…
 → WorldLoadDispatchPhase.Live                             [HostLoading → HostLive]
```

**裁决 H1（composite host lifecycle）**：新增 `CompositeNativeTransportLifecycle`，对 N 个 `INativeTransportLifecycle`
扇出，共享同一个 `NativeIngress` 与**同一个** `NativeConnectionGenerationAllocator`。`NativeTransportActivationPort`
的单发语义**保持不变**——被激活的是这个 composite，仍然只有一次激活。这样 18.47.14 契约 4（host 通过 loopback 取得该
session 的首个 ConnectionGeneration）继续成立：composite 按声明顺序先起 loopback。

**裁决 H2（host epoch 单一来源）**：`ProductionSessionFactory` 要求 admission 源的 `SessionEpoch` 等于 canonical
generation（`:207-209`）。旧 owner 曾把 loopback epoch 和 genesis artifact generation 分开取值；这在只有 loopback 时不会触发，
第一个真实 peer 到达时会被拒绝。host 侧 transport configuration 的 `SessionEpoch` 现在由 owner 从 canonical generation
allocator 取得，并同时用于 loopback、Riptide 和 host artifact，三处使用同一值。

## 18.48.15.5 目标 client 链（对应 RWMT `ClientJoiningState` → `ClientLoadingState`）

```text
TryBeginClient({HostAddress, Port})                       [Idle → ClientJoining]
 → RiptideClientTransportConfiguration(address, port)     = LiteNet Connect(addr, port)
 → 连接建立：注册**结构化**的 host carrier（裁决 J1）
 → ClientHandshake.TryStartHello(hello)                      = Send(ClientProtocolPacket)
 ⋯ 等待 host 的 admission ⋯                                   = 等 ServerJoinDataPacket
 → TryAcceptAdmission(admission, source)：采纳 lease binding（J2）
 → 由 admission 派生 TrustedProposalIdentity（J3）
 → _sessions.TryActivateClient(identity)                   [ClientJoining → ClientLoading]
      AwaitingClientMaterial 是正常等待（18.47.14 契约 9）    = WaitJoinPoint
 → snapshot 传输 + 原生加载 → ReadyCommitted               [ClientLoading → ClientLive]
```

**裁决 J1（host carrier 身份结构化）**：客户端对 host 的 `TrustedTransportIdentity` 不再来自 configuration：

```text
AuthenticatedSenderId = TransportIdentities.HostCarrierSenderId   // 保留常量
SenderIsHost          = true
ConnectionGeneration  = 客户端本地 allocator.Next()
SessionEpoch          = TransportIdentities.UnboundSessionEpoch   // 常量 0
```

依据：客户端与 host 之间**结构上只有一条连接**，编号没有信息量。`LoopbackNativeTransportLifecycle` 已经用
`LocalHostSenderId = 1` 表达同一件事（`:42`）。与 host 侧 peer 编号不冲突——`Matches` 与 `SenderKey` 都把 `SenderIsHost`
计入（`TransportDirectories.cs:453-458`、`RiptideFrameCodec.cs:33-45`）。

`SessionEpoch` 可以是常量，因为它**从不上线**：帧头里没有它（`RiptideFrameCodec.FrameHeader` 只有 sequence/index/count/
bytes），它只参与本地重组键与本地 `Matches`。host 侧对 epoch 的语义校验（`ProductionSessionFactory:207`）针对的是
**host 自己**为 peer 构造的身份，与客户端本地取值无关。**因此 `sessionEpoch` 从客户端契约中整体删除，不需要任何协议改动。**

**裁决 J2（lease binding 采纳而非重算）**：`ClientHandshakeDriver.TryAcceptAdmissionLocked` 现在要求
`admission.LeaseBinding.Equals(LeaseBinding.FromTrustedConnection(host.Connection))`（`:152-153`）——即要求客户端本地算出的
`"transport:" + hostSenderId` 与 host 下发的字符串逐字相等，这正是带外对齐存在的唯一理由。改为 **adopt-and-pin**：

- 首次 admission：校验它到达于**本客户端唯一的 host carrier**（`source.SenderIsHost` 且 `TryResolveClientHost` 命中），
  然后把 `admission.LeaseBinding` **采纳**为该 carrier 的权威 lease 身份并钉死；
- 之后任何 admission 的 lease binding 与已钉死值不符 → `Terminal()`，语义不减；
- `ConnectionBinding` 的构造从「由本地 identity 推导」改为「由采纳的 lease binding 推导」，`TrustedTransportBinding` 的
  一致性断言相应改成对采纳值的断言。

RWMT 依据：`ClientJoiningState.HandleJoinData` 直接 `Multiplayer.session.playerId = packet.playerId`（`:75`），
服务端在 `HandleClientJoinData` 里写 `playerId = Player.id`（`ServerJoiningState.cs:150`）。**签发方唯一，采纳方不重算。**

**裁决 J3（client 本地权威身份由 admission 派生）**：删除 `CreateClientIdentityPlaceholder`
（`ProductionSessionActivationOwner.cs:324-332`）。`TrustedProposalIdentity` 改为
`(admission.Peer, 由采纳的 LeaseBinding 构造的 ConnectionBinding)`。owner 在 admission 安装成功之前**不得**调用
`TryActivateClient`——这是 RWMT「`ServerJoiningState` 走完才换状态」的直接对应。

## 18.48.15.6 请求契约收缩

```text
ClientActivationRequest { string HostAddress; ushort Port; }
```

删除 `HostSenderId`、`SessionEpoch` 两个字段及其校验（`SessionActivationContracts.cs:37-38,50-53,56-57`）；
`RiptideClientTransportConfiguration` 同步删除这两个构造参数（`RiptideNativeTransportLifecycle.cs:68-70,94-96`）。
18.47.5 与 18.47.15 第 2 条登记的「已知设计倒置」由此清偿并注销。

Debug 面 `action.session.join` 的参数同步收缩为 `hostAddress` / `port`（18.47.12 的参数白名单相应修改），
**Debug 与 UI 从此使用完全相同的入参集合**——这是本批可以断言的对等性，不再是口头约定。

## 18.48.15.7 owner 状态机的相位划分

18.47.3 的 `SessionState` 集合不变，但 `ClientJoining` 的含义被收紧为 RWMT 的 `ClientJoining`：

| 状态 | 进入条件 | 期间发生 | 离开条件 | RWMT |
|---|---|---|---|---|
| `ClientJoining` | `TryBeginClient` 被接受 | 建立连接、发 hello、等 admission | admission 安装成功 | `ClientJoiningState` |
| `ClientLoading` | admission 安装成功且 `TryActivateClient` 返回 `Applied` | snapshot 传输与原生加载 | `ReadyCommitted` | `ClientLoadingState` |
| `ClientLive` | 同上 | — | — | `ClientPlaying` |

`AwaitingClientMaterial` 仍是**正常等待**而非失败（18.47.14 契约 9 不变）。握手期间的失败（连接失败、admission 被拒、
超时）进入 `Terminated`，并按 18.48.6 的裁决在世界卸载时复位——UI Join 失败一次不得让入口永久死亡。

**超时**：hello 发出后若在有界时间内未收到 admission，判定为失败并终止本次尝试。RWMT 靠连接层的
`ConnectionStatusListeners` 与窗口交互表达同一件事；ONI 侧由 owner 持有唯一超时源，UI 只读 `Read()` 展示，
**不得自行计时或自行放弃**。

## 18.48.15.8 本册新增的契约（接 18.48.11 的 16-23）

24. **握手接线契约**：production 中存在 `TryStartHello` 的 caller；`TryActivateClient` 的所有 caller 都在 admission 安装成功
    之后；`CreateClientIdentityPlaceholder` 及其等价物在图中不存在。
25. **host carrier 结构化契约**：客户端 host carrier 的 `AuthenticatedSenderId` / `SessionEpoch` 取自保留常量，不取自任何
    configuration；`RiptideClientTransportConfiguration` 不再暴露这两个值。
26. **adopt-and-pin 契约**：首个 admission 的 lease binding 被采纳并钉死；第二个不同值 → `Terminal`；采纳前后
    `TrustedTransportBinding` 的一致性断言均成立。
27. **身份来源契约**：client 的 `TrustedProposalIdentity.Peer` 恒等于 `admission.Peer`；其 `ConnectionBinding` 恒由采纳的
    lease binding 构造。
28. **composite host 契约**：host 激活产出 loopback + Riptide 两个 carrier，共享同一 ingress 与同一 generation allocator；
    loopback 恒为首个号；`_activationConsumed` 仍只置位一次。
29. **host epoch 契约**：host transport configuration、host artifact 与 genesis 使用同一个 canonical generation；
    三处不再各自独立取值。
30. **入参对等契约**：`action.session.join` 与 UI Join 构造 `ClientActivationRequest` 的字段集合完全相同，且只有
    `hostAddress` / `port`。
31. **握手超时契约**：超时源唯一且在 owner 内；超时后状态为 `Terminated`，世界卸载后可复位为 `Idle`。

## 18.48.15.9 代价与范围

**改动面**（在 18.48 已列的 Presentation 层之外）：

| 文件 | 改动 |
|---|---|
| `SessionActivationContracts.cs` | 删两个字段与校验 |
| `ProductionSessionActivationOwner.cs` | 删 placeholder；`HandleClient` 改为握手驱动；host 侧改 composite 与 epoch 来源 |
| `ClientHandshakeDriver.cs` | `TryAcceptAdmissionLocked` 改 adopt-and-pin |
| `TransportDirectories.cs` | `CreateBinding` 增加「由 lease binding 构造」的路径 |
| `Native/Lan/RiptideNativeTransportLifecycle.cs` + `.Carriers.cs` | 客户端 host carrier 结构化；client configuration 收缩 |
| `Native/`（新增） | `CompositeNativeTransportLifecycle` |
| `DebugTools/AgentControl` | join 参数收缩 |

**不做**：Steam、reconnect 的握手分支（`TryStartReconnect` 保持现状不接线）、LAN 服务发现、密码、玩家列表、
`FreshHost*` 系列改名（18.47.16.7 记账的命名债务继续挂账）。

**ABI 与 catalog**：本册不新增 Harmony target，代价仍为 18.48.10 记录的 118/118 与 10 installed。

**完成 gate**（替代 18.48.12 的 C1/C2 分级）：批次完成后可声称——主菜单出现入口；Host 可从暂停菜单或主菜单选存档到达
`HostLive`；Join 只填 `address[:port]` 即可到达 `ClientLive`；双机 LAN 全程走 UI 验收；错误时机或失败一次不会永久锁死入口。
仍不可声称：Steam、reconnect、完整存档、Workshop。
