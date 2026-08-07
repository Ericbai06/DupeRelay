# 18.47 root-owned session activation owner 与 LAN transport source migration（设计，2026-08-03）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.44-18.46 native layout source migration、Release 依赖闭包与源码迁移收口（2026-08-02）](../batches/19-native-layout-migration-and-release-closure.md) · 下一册：[18.47.16 host genesis 完成事实的类型迁移（设计，2026-08-03）](21-host-genesis-completion-type-migration.md)

## 18.47 root-owned session activation owner 与 LAN transport source migration（设计，2026-08-03）

本节是 18.46.2 指定的下一批的冻结设计。**本节只描述目标状态、调用链与迁移边界，尚未实现**；在本节通过审阅前不改动任何源码，
候选、部署与双机验收状态一律沿用 18.46 的 `PARTIAL / NO-GO`。

本节的每一条设计判断都必须有 RWMT 对应物。凡是 RWMT 没有做、或做法相反的，本节要么改成 RWMT 的形状，要么显式记录为偏离并
说明代价。初稿（2026-08-03 上午）有三条判断在对照 RWMT 源码后被推翻，已直接改正，不保留错误版本。

### 18.47.0 RWMT 参照基线

参照固定在本文件头部声明的同一 revision `4a3be276bbf90cc597abfa5b299935ca8eeeb285`。本节引用的文件与结论：

| RWMT 源 | 结论 | 本节对应 |
|---|---|---|
| `Source/Common/Networking/ConnectionStateEnum.cs` | session 是显式连接状态枚举 | 18.47.3 |
| `Source/Common/Networking/MpConnectionState.cs` | packet handler 按 `[state, packetId]` 二维表分派 | 18.47.3 |
| `Source/Common/Networking/State/ServerJoiningState.cs` | 接纳序列写成线性 `RunState()` | 18.47.3、18.47.5 |
| `Source/Common/Networking/State/ServerLoadingState.cs` | world data 在独立 Loading 状态发送 | 18.47.6 |
| `Source/Common/WorldData.cs` | join point 是命令流里的一个点 | 18.47.6 |
| `Source/Common/PlayerManager.cs` | 单一单调 id 计数器，host = 0 | 18.47.4 |
| `Source/Client/Networking/NetworkingInMemory.cs` | host 通过 loopback 成为普通 client | 18.47.4 |
| `Source/Client/Networking/NetworkingLiteNet.cs` | client 连接只需 address/port/username | 18.47.5 |
| `Source/Client/Networking/State/ClientJoiningState.cs` | 身份由服务端在握手中下发 | 18.47.5 |
| `Source/Client/Saving/LoadPatch.cs` | arm 是「静态槽 + 加载入口 Prefix」 | 18.47.7 |
| `Source/Client/Saving/SaveLoad.cs` | arm 与触发在同一方法内相邻 | 18.47.7 |
| `Source/Client/Networking/HostUtil.cs` | host 从已加载的游戏起步，不拦截世界生成 | 18.47.8 |

### 18.47.1 本批实际是两个缺口，且不可分批

18.46.2 把阻塞记为单一 activation seam。重新做静态核对后，production graph 上有两个互不重叠的缺口，缺任一个都不可能产生双机
session：

1. **control 面：activation owner 缺失。** `ProductionSessionLifecycleBridge.TryActivateFreshHost` 在 production 里唯一的
   caller 是它自己的 `PumpAfterNativeTickCapture`（第 306 行）；`HostBootstrapWorldLoadFence` 全图无实例；
   `NativeWorldLoadOperationSlot.ArmFreshHost` 无 caller；`MultiplayerPersistentRoot.TryCommitHostWorldActivation` 只被
   `MultiplayerRuntimeBootstrap` 的静态转发方法包着，而该转发方法本身无 caller。
2. **data 面：transport 是 fail-closed 桩。** `Multiplayer/Integration/Transport/NativeTransportFactory.cs` 的
   `TryCreateHost`/`TryCreateClient` 无条件 `lifecycle = null; return false`。真实 Riptide/Steamworks 实现在 `Networking/`，
   而 `ProductionSourceBoundary.props` 第 40 行把 `Networking/` 归入 `_RetiredCompile` 并直接 `Error`，即它根本不参与编译。

这两个缺口**不可分批**，理由是硬约束而非偏好：`ProductionSessionLifecycleBridge.IsIdentity`（第 341–348 行）要求
`identity.Binding.ConnectionGeneration.Value > 0`，`IsHostActivation`（第 330–335 行）在此之上还要求
`SourcePeer == LogicalPeerId.HostSystem`。connection generation 由 `NativeConnectionGenerationAllocator` 在 transport
lifecycle 内部分配。在 factory 仍然 `return false` 的前提下，production 无法产生任何能通过 `IsHostActivation` 的
`TrustedProposalIdentity`——除非在 production 里伪造 binding，而那正是 18.46.2 明令禁止的。

RWMT 侧印证同一点：`HostUtil.MakeHostOnServer` 必须先有一个 `LocalConnection`，才能调
`playerManager.OnConnected(serverConnection)` 取得 `ServerPlayer`。**连接先于身份**，RWMT 没有「无连接的 host 身份」这种中间态。

### 18.47.2 已核实的 ONI 静态事实

| 事实 | 位置 | 状态 |
|---|---|---|
| fresh-host activation 无 production caller | `ProductionSessionLifecycleBridge.cs:167` | 缺 owner |
| host bootstrap fence 无实例 | `Multiplayer/Host/Joining/HostBootstrapWorldLoadFence.cs:6` | 缺 owner |
| fresh-load arm 无 caller | `Multiplayer/GameBridge/Native/NativeWorldLoadOperationSlot.cs:22` | 缺 owner |
| host world activation commit 无 caller | `MultiplayerPersistentRoot.cs:235` | 缺 owner |
| native transport factory 恒为 false | `Multiplayer/Integration/Transport/NativeTransportFactory.cs` | 缺实现 |
| `Networking/` 不参与编译 | `ProductionSourceBoundary.props:40` | 按设计排除 |
| `NativeIngress` 已完成迁移 | `Multiplayer/Integration/Transport/NativeIngress.cs` | **已就绪**，与 `Networking/` 版本逐行等价 |
| spawn→completion 路由已就绪 | `ProductionWorldLoadCompletionRouter.cs:56` | **已就绪** |
| client snapshot fence 已就绪 | `Multiplayer/Client/Session/ClientWorldLoadFence.cs:82` | **已就绪** |
| `TransportConnectionEpochAllocator` 无 production caller | 唯一引用在 `DebugTools/UnitTests/RiptideSessionEpochTests.cs`，该目录被 `ProductionSourceBoundary.props:48` 排除 | **死代码** |

### 18.47.3 参照 A：session 是显式连接状态机，不是隐式调用链

RWMT 不用「一个大 owner 顺序调用各部件」的形状。它有 `ConnectionStateEnum`（ClientJoining / ClientLoading / ClientPlaying /
ClientBootstrap / ServerJoining / ServerLoading / ServerPlaying / ServerBootstrap / Disconnected），每个状态一个
`MpConnectionState` 子类；packet handler 注册在 `packetHandlers[(int)state, (int)packetId]` 二维表里，
`GetPacketHandler` 直接按当前状态查表。**一个 packet 在错误状态下根本查不到 handler**，这是结构性的 fail-closed，不靠每个
handler 自己写检查。

握手本身写成线性 async 方法。`ServerJoiningState.RunState()` 全文二十行就是完整的接纳序列，读起来就是协议本身：

```text
HandleProtocol(await TypedPacket<ClientProtocolPacket>());
HandleUsername(await TypedPacket<ClientUsernamePacket>());
while (await Server.InitDataTask() is null && await EndIfDead()) ...
connection.Send(Packets.Server_UsernameOk);
if (!HandleClientJoinData(await TypedPacket<ClientJoinDataPacket>())) return;
Server.playerManager.OnJoin(Player);
await Packet(Packets.Client_WorldRequest);
connection.ChangeState(ConnectionStateEnum.ServerLoading);
```

**本节据此改正初稿。** 初稿的 `ProductionSessionActivationOwner` 是一个持有七个部件、靠方法调用串起来的大 owner；那是隐式
调用链，出错时无法定位到某个状态。目标形状改为：owner 内部持有一个显式 `SessionState` 枚举与每状态一个 handler 类，
transition 由 owner 唯一驱动，非法状态下的 typed 请求在查表阶段就被拒绝，而不是深入到 `ProductionSessionLifecycleBridge`
再返回 `Rejected`。

ONI 的状态集按 RWMT 同构裁剪（无 Steam、无 Bootstrap 配置模式）：

```text
SessionState : Idle | HostArming | HostLoading | HostLive
                       | ClientJoining | ClientLoading | ClientLive | Terminated
```

### 18.47.4 参照 B：host 是 0 号 client，通过 loopback 取号

RWMT 只有一个 id 计数器：`PlayerManager.nextPlayerId`，在 `OnConnected` 里 `nextPlayerId++`（第 51、58 行）。它单调、不回收、
断线不递减，因此重连玩家拿到新 id，旧 socket 的滞留回调天然对不上。

host 不是特例。`HostUtil.CreateLocalClient` 用 `LocalConnection.Paired(username)` 造一对内存中配对的 `ConnectionBase`
（`NetworkingInMemory.cs`，两端互设 `remoteConn`，`SendRaw` 通过队列投递给对端），host 自己作为普通客户端连上自己的本地
server；`MakeHostOnServer` 再调 `playerManager.OnConnected(serverConnection)` 走**同一条**取号路径。因为它是第一个连上的，
host 恒为 id 0，`PlayerManager` 第 139 行的 `player.id == 0` 就据此判 host faction。

**设计裁决**：

- 不迁移 `TransportConnectionEpochAllocator`（18.47.2 已证明是死代码）。RWMT 也只有一个计数器，两个 allocator 的取舍本身
  是伪命题。
- 新增一个 loopback / in-memory `INativeTransportLifecycle` 变体，对应 RWMT 的 `LocalConnection.Paired`。host 启动时真实
  建立一条本地连接，由 `NativeConnectionGenerationAllocator.Next()` 正常发号，`IsIdentity` 的
  `ConnectionGeneration > 0` 自然成立，无需凭空指定 host 身份。
- `SessionEpoch` 沿用 transport configuration 的构造参数，不引入第二个分配器。

### 18.47.5 参照 C：身份由握手下发，不是连接前提

RWMT 客户端连接只需三样东西：`ClientLiteNetConnection.Connect(string address, int port, string username)`。**没有 host id。**
连上后 `OnPeerConnected` 进入 `ClientJoiningState`，握手顺序是
`ClientProtocolPacket` → `ServerProtocolOkPacket`（可选密码）→ `ClientUsernamePacket` → `ServerJoinDataPacket`，客户端在最后
一步才 `Multiplayer.session.playerId = packet.playerId`（`ClientJoiningState.cs:75`），而服务端在
`ServerJoiningState.HandleClientJoinData` 里写 `playerId = Player.id`（第 150 行）。**身份是握手的产物，不是握手的前提。**

对照 ONI 现状：`RiptideClientTransportConfiguration` 强制 `hostSenderId != 0`；
`RiptideNativeTransportLifecycle.cs` 第 421–425 行用 `configuration.HostSenderId` 在本地构造 host 的
`TrustedTransportIdentity`，`Carriers.cs` 第 244 行的 `IsExpectedClientHost` 再拿它与同一份 configuration 比对。这是自洽性
检查，不是对 host 的认证；`SessionEpoch` 同样是双端带外约定值，问题相同。RWMT 里没有任何「客户端预先知道服务端身份」的
对应物，初稿设想的常量 host id 方案更是无对应物，排除。

**设计裁决**：目标形状按 RWMT——client 只带 endpoint 连接，先建立未认证连接，由 host 在握手中下发身份，再提升为 trusted。
但改造 `RiptideClientTransportConfiguration` 的契约会牵动 `TrustedTransportIdentity` 的产生时机与 `NativeIngress` 的
接纳条件，超出本批范围。**本批按现契约走**：`action.session.join` 携带 `hostSenderId` 与 `sessionEpoch`，双机手动验收时人工
对齐；同时在本节把该前置条件登记为**已知设计倒置**，B 批必须以 hello/admission 握手替换。这是显式偏离 RWMT，代价已记录。

> **清偿时点已由 18.48.3 裁决 D 定死（2026-08-04）**：产品 UI 不可能要求玩家输入 `hostSenderId` / `sessionEpoch`，UI Join 的
> 入口契约固定为 `address[:port]`。因此该倒置必须在 UI Join 上线**之前**清偿，B 批是 UI Join（C2 gate）的硬前置；
> 「在 Join 表单暴露高级字段」的绕行方案已被否决。见 [18.48.8](22-ui-session-entry-design.md)。

### 18.47.6 参照 D：world data 在独立 Loading 状态发送，且必须等 join point

RWMT 把快照传输与握手分成两个状态。`ServerLoadingState.RunState()` 只有四行：

```text
await Server.worldData.WaitJoinPoint();
await EndIfDead();
SendWorldData();
connection.ChangeState(ConnectionStateEnum.ServerPlaying);
```

`WorldData.TryStartJoinPointCreation` 发一个 `CommandType.CreateJoinPoint` 全局命令并开始把命令收进 `tmpMapCmds`，
`EndJoinPointCreation` 时整体切换。**join point 是命令流里的一个点，不是一次随手的快照抓取**——这与本仓库
`RWMT_CANONICAL_JOINPOINT_DESIGN.md` 的合同一致。客户端侧 `ClientLoadingState.HandleWorldData` 收齐后
`Loader.ReloadGame(...)`，随后 `Client_WorldReady`。

**设计裁决**：ONI 的 client 激活链按同一分层落位——`ClientJoining` 只做握手与身份，`ClientLoading` 才做 snapshot transfer 与
原生加载，Ready 是 `ClientLoading → ClientLive` 的 transition 条件。`ProductionSessionLifecycleBridge.TryActivateClient` 返回
`AwaitingClientMaterial` 时对应 RWMT 的「join point 尚未完成」，是**正常等待**而非失败，owner 不得据此判失败。

### 18.47.7 参照 E：arm 与触发必须在同一方法内相邻

RWMT 有与 `NativeWorldLoadOperationSlot` 完全同构的 arm：`LoadPatch` 用静态字段 `gameToLoad` 加
`[HarmonyPatch(SavedGameLoaderNow.LoadGameFromSaveFileNow)]` 的 Prefix——`gameToLoad == null` 时 `return true` 放行原版单机
加载，非 null 时用内存数据加载并 `return false` 吃掉原版路径，`finally` 里立即置空。这与 `AttachNativeLoad` 的「空槽放行 /
kind 不符抛错 / 匹配则认领」三分支是同一模式；ONI 只是把裸静态字段换成了带 `WorldLoadCapability` 的 typed slot 与
fail-closed 状态机，这一点比 RWMT 更严格，予以保留。

顺序上 RWMT **从不把 arm 与触发分开**：`SaveLoad.LoadInMainThread` 中 `LoadPatch.gameToLoad = gameData;`（第 117 行）与
`SavedGameLoaderNow.LoadGameFromSaveFileNow(null)`（第 124 行）相隔七行、同一方法内，中间只有 `Find.Root.Start()`。mod 永远
自己驱动加载，从不把一次需要认领的加载交给 UI 去触发。

**设计裁决**：arm 与原生加载入口必须在 owner 内部相邻，不暴露「已 arm、待触发」中间态。UI 永远不碰游戏的加载入口，只调用
`ISessionActivationPort`。这样 Debug 与 Release 走完全同一条码路，C 批迁 UI 时该 seam 不需要改动。初稿相反的建议作废。

> **已由 18.48.3 裁决 B 细化（2026-08-04）**：「UI 永远不碰游戏的加载入口」在 RWMT 侧不成立
> （`HostWindow.HostFromSpSaveFile` 由 UI 驱动了一次原版加载）。正确的区分是**未认领加载**（空槽放行，UI 允许触发）与
> **已认领加载**（由 `WorldLoadCapability` arm，UI 永远禁止触发）。本段其余结论——arm 与触发相邻、UI 只经
> `ISessionActivationPort` 进入 session 面——保持不变。见
> [18.48](22-ui-session-entry-design.md)。

### 18.47.8 参照 F：host 从已加载的世界起步（路线 R，已确认）

RWMT 的 host 入口在 `HostUtil.HostServer` 注释里写死了四种，全部建立在**游戏已加载**之上：单机存档（服务器浏览器 / 游戏中）、
replay（服务器浏览器 / 游戏中）。序列是 `CreateSession` → `SetupGameFromSingleplayer` → `PrepareLocalServer` →
`CreateLocalClient` → `PrepareGame` → `SaveLoad.SaveAndReload()` → `MakeHostOnServer` → `SendGameData` → `StartLocalServer`。
**RWMT 不存在「拦截一次 fresh world generation」的场景。**

`SaveAndReload` 的确定性原理必须看清楚，否则会照抄错：它先 `SaveGameData()` 把当前世界存成字节，再
`LoadInMainThread(gameData)` 用**同一份字节**重载，最后 `CreateGameDataSnapshot(...)` 把那份字节封成要发给客户端的快照。
所以 host 的 live 状态与「客户端加载同一份字节后的状态」逐位一致——确定性来自**双方都由同一份字节到达状态**，而不是来自
世界生成过程本身可复现。

**路线 R 已于 2026-08-03 确认采纳。** ONI 侧的映射全部落在已存在但无 production caller 的类型上：

| RWMT | ONI 对应 | 现状 |
|---|---|---|
| `SaveLoad.SaveGameData()` | `NativeSnapshotArtifactAdapter.Capture`（`SaveLoader.Instance.Save(path)` + `File.ReadAllBytes`） | 已实现 |
| `LoadPatch.gameToLoad` + Prefix | `NativeWorldLoadOperationSlot` 的 arm / `AttachNativeLoad` | 已实现 |
| `SaveLoad.LoadInMainThread` | `NativeWorldLoadOperationSlot.Load(SnapshotArtifact)` → `SaveLoader.Instance.Load(FastReader)` | 已实现 |
| 重载的生命周期围栏 | `HostWorldReloadFence`（`WorldLoadLifecycleRole.HostCanonicalReload`） | **已实现，零 production caller** |
| `CreateGameDataSnapshot` | `FreshHostGenesisBootstrapExecutor.Publish` → `HostAuthoritySeed` | 已实现 |
| `MakeHostOnServer` | `MultiplayerPersistentRoot.BindHostSession` + `TryCommitHostWorldActivation` | 已实现，无 caller |

`HostWorldReloadFence` 已经存在、且从未被 production 调用过，说明这条路径在既有设计里已被预留。路线 R 是启用它，不是新建。

**两处必须纠正初稿的过头表述**：

1. **路线 R 不取消 genesis。** host 仍须产出第一份 canonical seed，`FreshHostGenesisBootstrapExecutor` 依旧是那个产出者。
   变的只是它的 native 事实来源：由「fresh world-gen 后捕获」改为「`HostCanonicalReload` 重载完成后捕获」。因此
   `BootstrapWorldLifecycleEventSink.Advance` 必须**扩展**为同时接受 `SnapshotArtifact` + `HostCanonicalReload`
   （现在第 196–201 行只在 `GeneratedWorld` + `HostBootstrap` 时返回 random source），而不是被绕开。
2. **路线 R 不取消首个 native tick 的 pump。** RWMT 在 `LoadPatch` Prefix 末尾用
   `LongEventHandler.ExecuteWhenFinished` 对所有 `ITickable` 各 tick 一次以初始化缓存——即 RWMT 同样在加载完成后、进入
   playing 之前跑一轮 tick。ONI 的 `PumpAfterNativeTickCapture` 形状正确，保留。

路线 R 实际降级为 v1 暂不使用的，只有 `HostBootstrapWorldLoadFence` 与 `ArmFreshHost` 的 `GeneratedWorld` 分支这一组
（源码保留，不删除，留给后续「直接从世界生成开局」形态）。host 与 client 由此**共用同一条 `SnapshotArtifact` 加载路径**，
这是本路线的主要收益。

### 18.47.9 目标 class graph

```text
ISessionActivationPort            (public typed port；Debug 与未来 UI 的唯一入口)
  ├─ SessionActivationOutcome TryBeginHost(HostActivationRequest)
  ├─ SessionActivationOutcome TryBeginClient(ClientActivationRequest)
  ├─ SessionActivationOutcome TryTerminate()
  └─ SessionActivationStatus  Read()

ProductionSessionActivationOwner : ISessionActivationPort
  ├─ SessionState                    显式状态机（18.47.3），唯一 transition 驱动者
  ├─ WorldLoadLifecycleStateMachine     全图唯一实例（18.47.10）
  ├─ HostWorldReloadFence               HostCanonicalReload 围栏（18.47.8），本批首次实例化
  ├─ ISnapshotArtifactPort              = NativeSnapshotArtifactAdapter，SaveGameData 等价物（18.47.8）
  ├─ INativeWorldLoadPort               = NativeWorldLoadOperationSlot，arm 与触发相邻（18.47.7）
  ├─ ProductionSessionLifecycleBridge   已存在，本批首次获得 caller
  ├─ GenerationRuntime               TryActivateHost / TryActivateClient
  ├─ MultiplayerPersistentRoot          BindHostSession / TryCommitHostWorldActivation / BindClientSession
  └─ INativeTransportConfigurationSource  含 loopback host 变体（18.47.4）
```

host 侧 exact 链（对应 `HostUtil.HostServer`）：

```text
TryBeginHost(request)                                   [Idle → HostArming]
 → 转 loopback transport lifecycle，取 ConnectionGeneration            (18.47.4)
 → ISnapshotArtifactPort.Capture(...)：存出当前世界的原生字节           = SaveGameData()
 → HostWorldReloadFence.Begin(snapshotGeneration)：HostCanonicalReload capability
 → NativeWorldLoadOperationSlot.Load(request(SnapshotArtifact), artifacts) [HostArming → HostLoading]
      arm 与 SaveLoader.Instance.Load 在同一方法内相邻                  = LoadInMainThread()
 → Game.OnSpawn → CompleteNativeSpawn → ProductionWorldLoadCompletionRouter
 → BootstrapWorldLifecycleEventSink（扩展后接受 HostCanonicalReload）：捕获 random state
 → fence.MarkWorldLoaded() → BeginContinuation() → CompleteCanonicalReload()
 → 首个 native tick → PumpAfterNativeTickCapture → 进入 genesis
 → FreshHostGenesisBootstrapExecutor.Publish → HostAuthoritySeed         = CreateGameDataSnapshot()
 → GenerationAssemblyCoordinator → GenerationRuntime.TryActivateHost
 → root.BindHostSession(seed) → root.TryCommitHostWorldActivation()      = MakeHostOnServer()
 → WorldLoadDispatchPhase.Live                                          [HostLoading → HostLive]
```

request 类型只承载 **transport 事实**，不承载能力与身份，对应 RWMT 的 `Connect(address, port, username)`：

```text
HostActivationRequest   { string BindAddress; ushort Port; }
ClientActivationRequest { string HostAddress; ushort Port; ulong HostSenderId; long SessionEpoch; }
```

`WorldLoadCapability`、`TrustedProposalIdentity`、`HostAuthoritySeed`、`ClientSessionStart` **只允许在 owner 内部构造**。
（`ClientActivationRequest` 的后两个字段是 18.47.5 记录的已知偏离，B 批删除。）

### 18.47.10 唯一 `WorldLoadLifecycleStateMachine`

当前 `ProductionPersistentRootComposition.PrepareOwners` 第 68–71 行把 `new WorldLoadLifecycleStateMachine()` 内联进
`WorldLoadDispatchGate` 构造，且后者私有持有 `_lifecycle`、不对外暴露。设计规定该类型提升为
`ProductionGenerationOwnerBundle` 的一等 owner，全图只构造一次，同时注入 `WorldLoadDispatchGate` 与 owner。

这不是洁癖：`IsHostActivation` 要求 `NativeCompletion.OperationGeneration == HostCompletion.OperationGeneration`
（第 334–335 行），两个 generation 都派生自同一个 `WorldLoadCapability`；共享状态机是该等式成立的唯一合法途径。RWMT 侧同构
约束是 `MpConnectionState` 的 `packetHandlers` 静态表——状态权威只有一份。

### 18.47.11 LAN transport source migration

**迁入 production graph**（移动文件，不放开边界）：

| 源 | 目标 |
|---|---|
| `Networking/Transport/Riptide/RiptideNativeTransportLifecycle.cs` | `Multiplayer/Integration/Transport/Native/Lan/` |
| `Networking/Transport/Riptide/RiptideNativeTransportLifecycle.Carriers.cs` | 同上 |
| `Networking/Transport/Riptide/RiptideFrameCodec.cs` | 同上 |
| `Networking/Transport/NativeConnectionGenerationAllocator.cs` | `Multiplayer/Integration/Transport/Native/` |

命名空间统一改为 `ONI_Together.Multiplayer.Integration.Transport.Native.Lan`。该闭包的全部 `using` 为
`ONI_Together.Diagnostics`、`ONI_Together.Multiplayer.Common.Session`、`ONI_Together.Multiplayer.Integration.Transport`、
`Riptide*`、`Shared.Profiling` 与 BCL——**没有任何图外依赖**，`RiptideNetworking.Riptide 2.2.1` 已是既有 `PackageReference`。
迁移总量 4 个文件、约 1,100 行。

**新增**：loopback `INativeTransportLifecycle` 变体（18.47.4），对应 RWMT `LocalConnection`。

**改写**：`Multiplayer/Integration/Transport/NativeTransportFactory.cs` 加入 Riptide 与 loopback 分支；Steamworks 分支保持
`return false` 直到 B 批。

**删除**：`Networking/Transport/NativeIngress.cs`、`Networking/Transport/NativeTransportFactory.cs`（in-graph 版本已等价）。

**不迁**：`TransportConnectionEpochAllocator.cs`（死代码）、`Networking/Transport/Steamworks/**`（`SteamLobby.Browser` 依赖
`UI.LobbyListEntry`，`SteamLobby.Metadata` 依赖 `UnityPasswordInputDialogueUI`，须先断依赖，属 B 批）、
`Networking/Packets/**`（P12 遗留）。

**边界不变**：`ProductionSourceBoundary.props` 的 `_RetiredCompile` 列表**不放开** `Networking/`。本批不是「把
`Networking/**` 拉回 Release」，而是把真实实现搬进已授权目录，`Networking/` 仍然整体禁编译。

### 18.47.12 Debug 控制面边界

- 操作命名为 `action.session.host`、`action.session.join`、`action.session.terminate`，复用
  `AgentControlOperations` 既有的 `ActionPrefix` 路由（`AgentControlOperations.cs:71`），**不新增 operation prefix**。
  18.46.1 记录的 `session.host` 被拒，根因即 `session.` 既非 `query.` 也非 `action.`，落到 `unsupported_operation`。
- action 参数只允许 transport 事实：host 侧 `bindAddress`/`port`，client 侧 `hostAddress`/`port`/`hostSenderId`/`sessionEpoch`。
- `DebugTools/**` 不得出现 `WorldLoadCapability`、`TrustedProposalIdentity`、`HostAuthoritySeed`、`ClientSessionStart`、
  `RiptideHostTransportConfiguration`、`RiptideClientTransportConfiguration` 任一类型名。由 Headless 契约断言。
- `AgentControlOperations.IsReplaySafe` 对 action 保持 false。
- `MultiplayerRuntimeBootstrap` 的 partial 钩子由 `InstallOptionalRuntimeDiagnostics(IIntentPort)` 扩展为同时下传
  `ISessionActivationPort`。该接口属 production 命名空间，Release 侧 partial 仍为空实现。

### 18.47.13 本批显式不做的事

`UI/`、`Menus/`、`Patches/`、`Networking/Packets/`、`Networking/Transport/Steamworks/` 一律不动；不改 Harmony target
（ABI 应保持 116/116、patchability 116 inspected / 0 unpatchable）；不 commit、不 push、不上传 Workshop。

> **已由 18.48.3 裁决 A 重新裁决（2026-08-04）**：该禁令的目的是防止 P12 的 UI callsite 回流命令图，不是禁止存在任何 UI。
> 下一批的 production UI 落在 `Multiplayer/Integration/Presentation/`，`_RetiredCompile` 的 `UI/`、`Menus/`、`Patches/`
> 三条**不放开**；Harmony target 与 ABI 基线由 116/116、8 installed 重新冻结为 118/118、10 installed。见
> [18.48](22-ui-session-entry-design.md)。

### 18.47.14 Headless 契约与验证矩阵

本批必须新增的契约：

1. `SessionState` transition 表完备：每个状态下的非法 typed 请求在查表阶段拒绝，不下沉到
   `ProductionSessionLifecycleBridge`（对应 RWMT `packetHandlers[state, packetId]` 的结构性 fail-closed）。
2. `WorldLoadLifecycleStateMachine` 在 production graph 中构造点唯一，且 `WorldLoadDispatchGate` 与 owner 持有同一实例。
3. root 持有唯一 `ProductionSessionActivationOwner`，且该 owner 持有 18.47.9 列出的全部部件；缺任一部件 composition
   fail-closed。
4. host loopback 取号契约：host 通过 loopback lifecycle 取得 `ConnectionGeneration > 0`，且恒为该 session 的首个号
   （对应 RWMT host id = 0）。
5. arm 与触发相邻契约：owner 之外不存在原生加载入口的 caller；arm 与 `SaveLoader.Instance.Load` 之间不存在可观察的中间态。
6. 路线 R host 链契约：host 与 client 使用同一 `NativeWorldLoadKind.SnapshotArtifact` 路径；host capability role 恒为
   `HostCanonicalReload`；`BootstrapWorldLifecycleEventSink` 在该 role 下捕获 random state（扩展后的
   `Advance` 分支）；`HostBootstrap` role 在 v1 不得出现在任何 production 调用中。
7. LAN factory 契约：Riptide 配置产出 lifecycle；loopback 配置产出 lifecycle；Steamworks 配置仍 `return false`；null 参数
   fail-closed。
8. `RiptideFrameCodec` 编解码 round-trip 与超长帧拒绝。
9. `AwaitingClientMaterial` 必须原样上报为等待态，不得被 owner 折叠成失败（对应 RWMT `WaitJoinPoint`）。
10. Debug source boundary：`DebugTools/**` 不含 18.47.12 列出的禁止类型名。
11. Release audit：Release 程序集中不得出现 `ONI_Together.Networking` 命名空间；必须出现新的
    `Multiplayer.Integration.Transport.Native.Lan` 类型；AgentBridge/AgentControl/DebugTools 类型、字符串、metadata、PDB
    仍为空。

回归门槛（须全绿方可冻结候选）：Production/Headless 的 Debug 与 Release 编译 0 error；Headless 全套 ≥ 111 passed 且 exit 0；
Python 297 tests + integration 35 tests exit 0；generation operational 11/11；Steam Native ABI 116/116；
patchability 116 inspected / 0 unpatchable；actual ONI catalog audit 通过且 active Harmony catalog 仍为 8 个 installed target。

### 18.47.15 完成 gate 与待确认取舍

本批完成后**可以**声称的，仅限：小存档双机 LAN 真实 session 到达 `Live`、两端 canonical state hash 与 RNG 一致、
`action.session.*` 经 root-owned port 生效。

本批完成后**仍不可**声称：Steam、reconnect、完整存档、Release UI、Workshop。这些保持 `NO-GO`。

> **Release UI 一条已由 18.48.3 裁决 C 收缩（2026-08-04）**：它是本批的 gate，不是永久禁令。分级后的可声称边界见
> [18.48.12](22-ui-session-entry-design.md)。

已确认的取舍：

1. **路线 R（18.47.8）已于 2026-08-03 采纳。** v1 降级为暂不使用的只有 `HostBootstrapWorldLoadFence` 与 `ArmFreshHost` 的
   `GeneratedWorld` 分支，源码保留不删除。genesis 与首个 native tick 的 pump 均保留。

仍需显式确认的一点：

2. **18.47.5 记录的已知偏离。** 本批保留 `hostSenderId` / `sessionEpoch` 带外传参，与 RWMT 的握手下发相反。需确认该偏离
   在本批可接受，且 B 批必须以 hello/admission 握手替换。

host genesis 完成事实的类型迁移已在 18.47.16 定死，不再是开口。

### 18.47.16 host genesis 完成事实的类型迁移

该迁移的完整设计见独立分册：
[18.47.16 host genesis 完成事实的类型迁移（已定死）](21-host-genesis-completion-type-migration.md)。
结论摘要：抽出 `IHostWorldLoadCompletion` 取代 `HostBootstrapWorldLoadCompletion` 的四个使用点，集中角色判定，
并把 snapshot generation 的分配从 facts source 提到 owner——最后一条是路线 R 真正的阻塞点。
该分册追加的契约 12–15 视为 18.47.14 的一部分。
