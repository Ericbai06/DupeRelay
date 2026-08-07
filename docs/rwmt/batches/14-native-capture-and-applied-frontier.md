# 18.26-18.28 native capture correlation、client applied frontier 与 transport sender fail-closed（2026-08-01）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.22-18.25 generation provider closure、root owner assembly、Native ingress wiring 与 reconnect rebind（2026-08-01）](../batches/13-provider-closure-and-reconnect-rebind.md) · 下一册：[18.29-18.33 entity materialization composition、authority egress 与 typed registration source graph（2026-08-01）](../batches/15-entity-materialization-and-source-graph.md)

## 18.26 Native capture local correlation：从受控 ingress 到 ScheduledCommand provenance（2026-08-01）

本批修复的是一条跨层不变量缺口，而不是为单个失败 route 加特例：`HostNativeObservationCapture`
已经带有由 native callback 产生的 `HostNativeLocalCorrelation`，但原链路在生成 observation 和
scheduled command 之间丢弃了它，gateway 重新用 native ordinal 拼出 `host-native:<ordinal>`。这会使
日志、journal、tail 和客户端收到的命令无法指向同一个 native ingress 事实。

本批只把这个本地 provenance 沿已批准的 native capture 链传递到 `ONIScheduledCommand.CausalKey`。
它不改变 host authority proof、causal ticket、random stream、canonical sequence 或 admission owner；
这些字段仍然分别承担授权、顺序和随机性职责。

### 18.26.1 真实生产调用链

```text
native callback
  -> HostNativeObservationCapture(Correlation)
  -> HostNativeCaptureEvidence(Correlation)
  -> HostNativeObservation / Spawn / Incubation
  -> HostNativeObservationPort.Observe
  -> HostNativePreparedCommand(Correlation)
  -> HostNativeAuthorityGateway.AdmitLocked
  -> exact active-capture correlation check
  -> ValidateNativePrepared / payload encoding
  -> ONIScheduledCommand.CausalKey = correlation.Value
  -> CommandCodec / AuthorityFrame / journal / canonical tail
```

`HostNativeObservationCapture` 仍然只是 value-only capture record：它负责校验 correlation 非空、非空白
且不超过协议长度上限，不持有 authority context，也不自行发布命令。`HostNativeCaptureEvidence` 从
capture 读取 correlation，但不重算、不规范化、不把它提升为 authority proof。

### 18.26.2 类职责与依赖方向

| 类/目录 | 本批职责 | 禁止行为 |
| --- | --- | --- |
| `GameBridge/World/HostNativeObservationCapture` | 保存 native callback 的受控本地 correlation | 注入 host proof、ticket、random 或 sequence |
| `Host/Admission/HostNativeCaptureEvidence` | 从 capture 保留 exact correlation，并把它传给对应 observation | 重新生成 ordinal correlation；把本地值当作授权 |
| `GameBridge/World/HostNativeObservation` | 在 spawn/incubation observation 和 prepared command 中保存 immutable correlation | 允许 null、跨 capture 替换或从 command payload 推断 |
| `HostNativeObservationPort` | 将 observation correlation 原样转入 `HostNativePreparedCommand` | 在 port 层重写 causal key 或绕过 admission |
| `HostNativeAuthorityGateway.AdmitLocked` | 在 payload encoding、frame creation 和 publication 之前，与 active grant 做 ordinal exact match | 只校验日志文本、只按 ordinal 推断、先发布再补校验 |
| `NativeCaptureGrant` / `CreateNativeCommand` | 暴露已验证 correlation，并写入 `ONIScheduledCommand.CausalKey` | 用 correlation 取代 authority proof、causal ticket、random 或 sequence |
| `Common/Protocol`、journal、tail | 继续使用既有 `ONIScheduledCommand`/codec/persistence 传递 provenance | 新增 native-only 持久化旁路或改变 reconnect identity |

依赖方向固定为：

```text
native capture facts
  -> immutable observation provenance
  -> host admission exact validation
  -> scheduled command provenance
  -> existing codec/journal/tail transport
```

不得反向从 `CausalKey` 构造 authority context，也不得把本地 correlation 当成 command identity。命令
唯一顺序和去重仍由 `CanonicalGeneration + Tick + Sequence` 以及现有 journal/tail commitment 负责；
correlation 只是把 command 绑定回 native ingress 的可审计来源。

### 18.26.3 Admission、Release 与持久化边界

`AdmitLocked` 的拒绝顺序现在明确为：active grant 存在且未 published → proof、causal ticket、random
stream exact match → correlation ordinal exact match → active payload reference match → registry/target/
authority validation → payload encoding → frame creation → `PublishCommandPlan`。因此 correlation mismatch
在任何 bytes、frame、reservation publication 或 tail 可见性之前终止；既有 reservation rollback 和
published terminal 语义不变。

命令进入 `ONIScheduledCommand.CausalKey` 后，沿既有 `CommandCodec`、authority frame、journal、snapshot/
tail replay 路径保存和重放。没有新增 native-specific snapshot 字段，也没有改变 reconnect 的 checkpoint
identity；Reconnect native-world rebind 仍由 18.25 的 concrete carrier proof 和 existing-world restore
transaction 门禁负责，当前依旧是 terminal NO-GO。

这条边界保持 Release-safe：生产实现不引用 `DebugTools`、AgentBridge、测试 fake、调试字符串或 debug
metadata。local correlation 只来自 approved native capture，不接受客户端 intent、日志或旧文本命令注入。

### 18.26.4 精确契约与证据

测试 ownership 只修改 `HostNativeAuthorityContractTests.cs`，复用既有
`host-native-element-resource-lifecycle-contract-red` route，新增 source/AST contract 覆盖：

- capture correlation 的构造、非空/长度约束和 value-only 边界；
- evidence、spawn/incubation observation、prepared command 的 exact forwarding；
- `HostNativeObservationPort` 不丢弃 correlation；
- gateway 在 `ValidateNativePrepared`、编码和 publication 前做 `StringComparison.Ordinal` exact check；
- `CreateNativeCommand` 使用 `correlation.Value`，旧的 `host-native:` ordinal marker 被删除；
- 原有 ElementResource lifecycle、incubation、building 和 Release boundary assertions 保持不变。

本批一次集中验证得到：

- Headless Debug/Release build：`0 error`，Headless 两个配置均 `0 warning`；
- Production Debug/Release build：`0 error`，保留既有 framework reference-conflict warnings；
- 精确 `host-native-element-resource-lifecycle-contract-red`：`PASS`；
- 相邻 checkpoint release、Ready claim/send、authority receipt、scheduled frontier、world/entity
  lifecycle、native ingress、generation provider closure、restore execution、session restore plan：全部
  `PASS`；
- `release-audit-fixture`：`13/13 PASS`；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：
  `7/7 OK`；
- 默认 Headless：`104/117 passed`，13 个既有失败仍来自 deleted source path、immigrant RNG/Harmony、
  world baseline、actual catalog/status、Debug UnitTest metadata 和 `CurrentContext`；本批 correlation
  route 与相邻 contract 没有失败；
- 真实 `release-audit`：`NO-GO`，当前 ONI Managed 目录缺少
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll`，
  因而没有 merged Release assembly 语义证明。

### 18.26.5 状态与后续门禁

- native capture correlation 从 ingress 到 scheduled-command provenance：**GO（源码/离线契约）**；
- authority proof、causal ticket、random stream、canonical sequence 的职责分离：**GO**；
- deterministic command/tick lockstep 全覆盖、generation provider production owner、Reconnect native-world
  concrete owner、双机 LAN、Steam、完整存档、两端 state hash、Release UI、Workshop：**NO-GO / 未验证**；
- 本批没有启动游戏，没有 commit、push、部署或上传 Workshop。

以下 hash 只记录本批源码验证前的离线 build artifact，绝不构成冻结候选；本节文档和 handoff 的写入已
使它们失效：

```text
production Debug DLL    5b12f17f9897810ee292241e8f1ea7439f7d9f192298c929a634888790908604
production Release DLL  11d048842c1f272f410b1ac85179fe8da4299d15fa7997cdcae7ba1bdf666a17
Headless Debug DLL      3e94299e959ae85231940af3ccdaf15c321110a44ec8d1983771f662566df95c
Headless Release DLL    aac3ca1bdfc8c826f18d4ec559d90c2b1965f23a1b6fc4c5f8247c62001a1855
```

源码、测试或文档继续变化会让上述 hash 和全部旧 candidate 失效。项目整体仍为 **`PARTIAL / NO-GO`**。

## 18.27 Client applied frontier：CommitMatch typed result 与 coordinator fail-closed seam（2026-08-01）

本批关闭的是 applied frontier 的跨类失败语义缺口。`ClientPendingTickLedger.CommitMatch` 原来以
`void` 返回，并在 armed tick、completion、local state hash 发生竞争或过期时抛出裸
`InvalidOperationException`。`ClientAppliedCheckpointCoordinator.ApplyMatchedTick` 也无法把这个失败纳入
`ClientStepResult` 顺序，只能让异常越过 applied frontier。该形状会把“checkpoint 已持久化、pending ledger
尚未提交”的中间状态暴露给上层，调用方无法区分可重试状态和必须冻结的状态。

本批把这条跨类接口收敛为 typed terminal 结果。它没有新增 fallback、重试、回滚或第二个 frontier owner。

### 18.27.1 真实调用链与唯一提交顺序

```text
ClientSimulatorEngine.CompleteTick
  -> ClientPendingTickLedger.RecordLocalCompletion
  -> ClientPendingTickLedger.TryMatch / ClientMatchedTick
  -> ClientAppliedCheckpointCoordinator.ApplyMatchedTick
       -> SimulationApplyCursor.PrepareCandidate
       -> ClientJournalCheckpointSource.CaptureAfter
       -> IClientAppliedCheckpointStore.Commit (CAS)
       -> SimulationApplyCursor.CommitCandidate
       -> _checkpoint = committed.Checkpoint
       -> ClientPendingTickLedger.CommitMatch (typed result)
       -> ScheduledCommandBuffer.RemoveCompleted
       -> ClientJournalCheckpointSource.CommitApplied
```

`CommitMatch` 成功时返回 `ClientStepStatus.Applied`，并只清理 `_starts`、`_completions` 和
`_localStateHash`。它先在同一 lock 内返回已经锁存的 `_terminal`；exact match 不成立时调用既有
`Fail(ClientFailureCode.TickCompletionMismatch, detail)`，由 ledger 锁存并返回
`ClientStepResult.Terminal`。`matched == null` 仍属于调用方参数错误，保留既有参数异常，不把非法调用伪装成
业务 terminal。

coordinator 在 `_checkpoint = committed.Checkpoint` 后立即消费该结果：

```csharp
ClientStepResult committedMatch = _pendingTicks.CommitMatch(matched);
if (committedMatch.IsFailure)
    return committedMatch;
```

只有这个检查成功，才允许 `RemoveCompleted` 和 `CommitApplied`。因此 pending ledger 失配时不会继续删除
scheduled command，也不会推进 journal applied commitment。

### 18.27.2 类职责与深模块接口

| 类/目录 | 本批接口与 owner | 失败和持久化约束 |
| --- | --- | --- |
| `ClientPendingTickLedger` | `CommitMatch(ClientMatchedTick) -> ClientStepResult`；拥有 pending start/completion/local hash 的精确匹配与 terminal latch | 失配只产生 `TickCompletionMismatch` typed terminal；不抛裸业务异常，不清理部分索引 |
| `ClientAppliedCheckpointCoordinator` | 唯一跨类 applied frontier coordinator；消费 `CommitMatch` 结果 | store CAS 成功后仍按固定顺序推进；typed failure 立即返回，不调用 buffer/journal cleanup |
| `SimulationApplyCursor` | 拥有 candidate prepare/commit，维护 native execution receipt | `CommitCandidate` 失败仍 terminal；不由 ledger 或 buffer 重建 receipt |
| `ScheduledCommandBuffer` | 拥有 active command window 和 exact applied receipt removal | 只在 pending match 成功后按 receipt 删除；不承担永久 journal lineage |
| `JournalReceiveCursor` / `ClientJournalCheckpointSource` | 维护永久 frame lineage、tail capture 和 applied commitment | `CommitApplied` 只在 command removal 成功后执行；不在 coordinator failure 时猜测前缀 |
| `IClientAppliedCheckpointStore` | 持有 durable current/previous/staging checkpoint 与 revision CAS | store commit 是 durable boundary；后续 typed failure 不回滚已写入 checkpoint，也不调用 `Clear` |

依赖方向保持为：

```text
native execution receipt
  -> applied checkpoint CAS
  -> pending ledger exact match
  -> active command removal
  -> permanent journal commitment
```

这条 seam 的深度来自 coordinator 对所有跨模块顺序和失败边界的集中拥有；caller 不需要复制 ledger、store、
buffer、journal 的内部状态判断。

### 18.27.3 失败、重连、Release 与 generation 边界

`IClientAppliedCheckpointStore.Commit` 已经成功后，若 `CommitMatch` 发现对象、hash 或 pending indexes 不再
匹配，当前 checkpoint 仍然是 durable。coordinator 把 typed terminal 向上返回并保持 command window 与
journal commitment 未清理；进程恢复时读取该 checkpoint，再按 generation/receipt/commitment 进行 exact
recovery。代码不做内存回滚，也不把 durable checkpoint 降级成未提交状态。

该批没有改变以下边界：

1. generation identity、registry fingerprints、receipt 和 snapshot/tail commitment 仍由既有 owner 校验；
   `CommitMatch` 不负责重算 generation 或 hash。
2. `ReleaseCheckpoint` 仍是显式 Release owner，在 restore gate 中清除 durable checkpoint；typed mismatch
   不得调用 Release。
3. Reconnect 仍先读取并验证 durable checkpoint；native-world rebind concrete carrier、existing-world
   restore transaction、tail replay 和 Ready handoff 仍由 18.25 的 terminal seam 门禁，不能把本批 typed
   result 当成 rebind proof。
4. `JournalReceiveCursor` 继续拥有永久 `_lineage`，`ScheduledCommandBuffer` 不新增第二份永久 lineage；
   这批只修正 applied frontier 的提交顺序。
5. production 源码没有 `DebugTools`、AgentBridge、测试 fake、调试字符串或 Release-only 旁路。

### 18.27.4 生产与测试 ownership

生产 ownership 只修改以下两个深模块：

- `ONI_Together/Multiplayer/Client/Syncing/ClientPendingTickLedger.cs`
  - typed `CommitMatch`、terminal early return、`TickCompletionMismatch` fail-closed、成功 `Applied`
    result。
- `ONI_Together/Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs`
  - 接收 `committedMatch`，在 `RemoveCompleted` 与 `CommitApplied` 前做 failure short-circuit。

测试 ownership 只修改以下四个契约文件，没有修改 `Program.cs` 或 production：

- `ONI_Together.HeadlessTests/TickLifecycleContractTests.cs`
- `ONI_Together.HeadlessTests/ClientAppliedCheckpointContractTests.cs`
- `ONI_Together.HeadlessTests/WorldEntityExecutionLifecycleContractTests.cs`
- `ONI_Together.HeadlessTests/ClientScheduledCommandFrontierContractTests.cs`

测试增加的边界包括 typed return、terminal latch、mismatch `Fail`、方法内禁止裸
`InvalidOperationException`、成功清理索引、以及 coordinator 在 command/journal 清理前的失败短路；既有
persistence、cursor、journal 和 tick ordering 断言保留。

### 18.27.5 本批一次集中验证

已完成的离线证据：

- `dotnet build ONI_Together.HeadlessTests/ONI_Together.HeadlessTests.csproj --no-restore -c Debug`：
  `0 warning / 0 error`。
- `dotnet build ONI_Together/ONI_Together.csproj --no-restore -c Debug -p:DoNotBuildAsMod=true`：
  `0 error`，保留 4 个 framework reference-conflict warning 和 1 个既有 unused-field warning。
- `dotnet build ONI_Together/ONI_Together.csproj --no-restore -c Release -p:DoNotBuildAsMod=true`：
  `0 error`，保留既有 MSB3277 reference-conflict warnings；IL Repack 成功。
- 精确 route `client-applied-checkpoint-contract-red`：`PASS`。
- 精确 route `tick-contract-red`：`PASS`。
- 相邻 route `world-entity-execution-lifecycle-contract-red`、`client-scheduled-command-frontier-contract-red`、
  `client-checkpoint-release-contract-red`、`client-restore-execution-contract-red`、`journal-contract-red`：
  全部 `PASS`。
- `PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：`7/7 OK`。
- `git diff --check`：目标生产与测试文件无 whitespace error。
- `release-audit` 已用本批 Release DLL、`scripts/release_forbidden_markers.txt` 和当前 ONI Managed 路径执行；
  由于 `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll`
  不存在而停止，merged Release assembly 语义证据为 `NO-GO / BLOCKED`。

默认 Headless 全量在本轮启动后未在工具时间窗内终止，随后只终止了本轮明确启动的进程；没有形成可采信的
全量通过或失败统计，因此该层标记为 `UNKNOWN / 未完成`，不能用精确 route 代替。没有启动 ONI 游戏，未做
双机 LAN、Reconnect runtime、两端 hash/RNG parity、完整存档、Steam、Release UI 或 Workshop 验收。

### 18.27.6 GO/NO-GO 与候选状态

- `ClientPendingTickLedger.CommitMatch` 的 typed terminal interface：**GO（源码/离线契约）**。
- applied frontier 的跨类 failure short-circuit：**GO（源码/离线契约）**。
- store/CAS、command window、journal lineage、Reconnect checkpoint 和 Release clear 边界：**保持既有契约**。
- deterministic command/tick lockstep 全覆盖、generation provider production owner、Reconnect native-world
  concrete carrier、双机 LAN、完整存档、Steam、Release UI、Workshop：**NO-GO / 未验证**。

本批没有冻结候选。生产 Debug/Release 与 Headless 工件如曾计算 hash，也会因源码、测试和本文档继续变化而
立即失效；没有 commit、push、部署或上传 Workshop。项目整体仍为 **`PARTIAL / NO-GO`**。

## 18.28 session transport sender：native exception 到统一 fail-closed false（2026-08-01）

本批处理的是 session native transport sender 的跨层失败不变量。原来的显式
`INativeTransportSender.TrySend` 在 `SessionTransportLifecycle` 中直接调用 native lifecycle；native
发送异常可以越过 transport seam，进入 handshake、reconnect、admission、client intent 或 authority 的
调用方。接口本身已经使用 `bool` 表示 send accepted/rejected，因此异常不应成为另一种未声明的结果形态。

本批把异常收敛在拥有 native lifecycle 的唯一 adapter 内：参数非法、native 未绑定和 native `TrySend`
异常全部返回 `false`。上层既有 caller 继续按原有 bool/typed receipt 语义处理，不新增吞错成功、重绑 generation、
清理 carrier 或 transport fallback。

### 18.28.1 真实调用链与四类发送入口

```text
NativeTransportFactory.TryCreateHost/TryCreateClient
  -> RiptideNativeTransportLifecycle / SteamworksNativeTransportLifecycle
  -> SessionTransportLifecycle.Bind (single-consume native owner)
  -> ProductionSessionControl.TransportLifecycle
  -> ProductionProcessTransportBindingSlot.TrySend
  -> BootstrapTransport / session control ports
       -> NetworkSessionHandshakeTransportPort.TrySendHello/TrySendReconnect
       -> NetworkHostSessionControlTransportPort.TrySendAdmission
       -> NetworkClientProposalTransportPort.TrySend
       -> NetworkAuthorityTransportPort.TrySend
  -> existing authority receipt / handshake state / intent outcome
```

`SessionTransportLifecycle` 的显式 sender 现在保持以下顺序：

```text
carrier/payload null check -> false
  -> CaptureNative
  -> native null -> false
  -> try { native.TrySend(carrier, payload) }
  -> catch (Exception) -> false
```

`ProductionAuthorityRuntimePorts.SendCommittedLocked` 已经把 sender 的 `false` 或异常映射为
`AuthorityDeliveryStatus.SendRejected`；本批保留该 typed receipt 语义。handshake/admission/client proposal
继续把 `false` 映射成各自已有的 unavailable/rejected 状态；没有把 transport fault 改成 `Applied` 或
`Queued`。

### 18.28.2 类职责与 generation/Release 边界

| 类/目录 | 本批 owner 与接口 | 保持的约束 |
| --- | --- | --- |
| `INativeTransportSender` | 既有 `bool TrySend(carrier, payload)` result seam | `false` 表示未发布；异常不属于接口可见结果 |
| `SessionTransportLifecycle` | 唯一拥有 native lifecycle 引用的 adapter；负责异常收敛 | `Bind` 仍单次消费；`TryStop` 仍先清 `_native`，再 stop，finally 清 carriers |
| `ProductionProcessTransportBindingSlot` | 维持 exact active `ProductionSessionControl` 和单调 generation | 继续只转发 active lifecycle；不按 generation alone 清理，不允许旧 lifecycle 重绑 |
| `NetworkSessionHandshakeTransportPort` | 校验 hello/reconnect codec、carrier 和 wire payload 后发送 | sender false 让 handshake pending state 回到既有 unbound/rejected 分支 |
| `NetworkHostSessionControlTransportPort` | 校验 admission peer/binding/lease 后发送 | 发送失败不执行 accepted-peer promotion |
| `NetworkClientProposalTransportPort` | 校验 client host connection/carrier 后发送 intent | sender false 返回既有 unavailable outcome |
| `NetworkAuthorityTransportPort` / `ProductionAuthorityRuntimePorts` | authority payload sender 与 delivery receipt owner | sender false/exception 继续映射 `SendRejected`，reservation/publication 语义不变 |
| `GenerationControl` | pump、terminate、release 和 native stop 顺序 owner | `Terminate/Release` 仍关闭 activation、终止 dispatch、TryStop、再释放 exact generation |

依赖方向固定为：

```text
native lifecycle exception
  -> SessionTransportLifecycle false
  -> process binding sender false
  -> existing handshake/admission/intent/authority result
```

这一批没有把 exception 直接接到 root terminal。root 对 authority decode/client receive 的既有 fail-closed
语义保持不动；binding resolve 仍是 `Rejected`，跨 generation frame 仍由 receiver/buffer 按既有 `Ignored`
规则处理。sender 失败也没有新增 snapshot、tail、checkpoint 或 reconnect identity 字段。

### 18.28.3 持久化、重连和 Release

发送失败发生在 native publication 之前，不产生新的 authority bytes 可见性，不改变 journal/tail commitment，
也不创建新的 client checkpoint。authority dispatch 的 reservation 与 delivery receipt 仍由
`ProductionAuthorityRuntimePorts` 独占；本批只保证底层 sender 的异常不会绕过这个 owner。

Reconnect 仍使用同一 generation-bound connection/carrier 校验和现有 `ClientRestorePlan`；本批没有把 sender
false 当作 native-world rebind proof，也没有让 stopped lifecycle 接收旧 generation 的发送。

Release 仍遵守：

```text
close client activation
  -> terminate dispatch
  -> SessionTransportLifecycle.TryStop
       -> clear native reference
       -> native.Stop
       -> clear carriers
  -> exact generation owner release
```

`TryStop`、`ClearExact`、单调 generation 和一次性 Bind 均未改动。任何 reconnect/native-world owner 缺失仍保持
18.25 的 terminal NO-GO。

### 18.28.4 生产与测试 ownership

生产 ownership 只修改：

- `ONI_Together/Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs`
  - 在显式 `INativeTransportSender.TrySend` 中增加 native `try/catch (Exception) -> false`；
  - 保留 null、未绑定和 native bool result 语义；不修改其他 transport/generation 生命周期。

测试 ownership 只修改：

- `ONI_Together.HeadlessTests/GenerationCommandPlaneTransportContractTests.cs`
  - 复用 `generation-command-plane-transport-contract-red`；
  - 增加 sender 参数、未绑定、try/catch、false result 和禁止旧短路实现的 source contract；
  - 未修改 `Program.cs`、production 其他文件或 runtime fake。

### 18.28.5 一次集中验证结果

- Headless Debug build：`0 warning / 0 error`。
- Headless Release build：`0 warning / 0 error`。
- Production Debug build：`Build succeeded`，`0 error`；保留既有 MSBuild reference-conflict/unused-field
  warnings。
- Production Release build：`Build succeeded`，`0 error`；IL Repack 成功，保留 4 个既有 MSB3277 warnings。
- 精确 `generation-command-plane-transport-contract-red`：`PASS`。
- 相邻 `ready-claim-send-linearization-contract-red`、`authority-delivery-receipt-contract-red`、
  `p13-client-session-activation-contract-red`、`generation-publication-input-contract-red`、
  `client-scheduled-command-frontier-contract-red`、`client-checkpoint-release-contract-red`：全部 `PASS`。
- `PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：`7/7 OK`。
- production/test ownership 文件 trailing-whitespace scan：无命中。
- `release-audit` 使用本批 Release DLL、marker file 和当前 Managed 路径执行；由于
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll`
  不存在，merged Release assembly 语义审计为 `NO-GO / BLOCKED`。
- 默认 Headless 全量离线套件使用 20 秒有界进程组执行；未在时间窗内终止，已终止该进程组，结果为
  `UNKNOWN / 未完成`，没有用精确 route 代替全量证据。

### 18.28.6 GO/NO-GO 与候选状态

- native sender exception 不越过 transport seam，false result 继续进入既有 caller result：**GO（源码/离线契约）**。
- handshake、reconnect、admission、authority 的真实游戏发送与 transport fault recovery：**未验证**。
- generation provider production owner、Reconnect native-world concrete carrier、deterministic command/tick
  lockstep 全覆盖、双机 LAN、两端 state hash/RNG parity、完整存档、Steam、Release UI、Workshop：
  **NO-GO / 未验证**。

本批没有冻结候选。源码、测试、文档或 Release 工件继续变化都会使此前 hash/candidate 失效；没有 commit、
push、部署或上传 Workshop。项目整体仍为 **`PARTIAL / NO-GO`**。
