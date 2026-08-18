# 5. 单一 host authority commit

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 上一册：[4. 同步注册与 typed execution seam](04-registration-and-execution-seam.md) · 下一册：[6. command、tick、journal 与 receipt 的正确关系](06-command-tick-journal-receipt.md)

## 5. 单一 host authority commit

### 5.1 公开深模块

`HostAuthorityCoordinator` 是 authority 数据面的唯一公开入口。它拥有
`AuthorityTransactionGate`；不把 sequence allocation、frame construction、journal append
或 queue commit 公开给其他 production caller。它的 public API 只接受 trusted value input，
只返回 immutable outcome；没有由 caller 传入的 authority view、sequence、ordinal、receipt
或 completion seal。

```text
HostAuthorityCoordinator
  CommitProposal(TrustedProposalIngress)
  BeginTick(HostTickTrigger)
  CompleteTick(HostTickHandle)
  AbortTick(HostTickHandle, HostTickAbort)
  BeginOrAttachCut(CanonicalCutRequest)
  RebindPeer(ReconnectClaim)
  CommitReady(ReadyCommitRequest)
```

session session admission 使用 `Host/Joining/ISessionAdmissionPort`，不把 transport callback
直接接到 coordinator data plane。它只接受 decoded `ClientHello` 与 exact
`TrustedTransportIdentity`，在 `AuthorityTransactionGate` 内验证 protocol、game build、mod/DLC
manifest 和两份 frozen registry fingerprint，并通过 `HostPeerAuthorityLeaseLedger` 创建或 rebind
lease。它签发 immutable `ClientAdmission`；P12 `ProtocolVerified`、wire sender、legacy client id、
packet registry metadata 和 `GameStateRequestPacket` 均不能参与这个 transition。

它的实现可以拆成小的内部 module，外部只学一个 authority seam：

| 内部类 | 唯一责任 |
| --- | --- |
| `ProposalRouter` / `ProposalValidator` | 从 frozen `ProposalRegistry` 解析 proposal，验证 role、phase、world、proposal bounds、desired intent 与 lifecycle target；不信任客户端提供的 expected revision。 |
| `HostCommandPlannerRegistry` | 按 `ProposalRegistryId` 选取唯一 typed planner；planner 在 authority gate 内通过 reservation collector 读取并预留当前 authoritative revision，把 expected -> committed transition 写入 commit，同时限制输出到 declaration 的 execution registry 集合。 |
| `HostPlanReservationSet` | 管理 identity/other planning reservation；append 前 abort，append 后 commit，post-append failure poison。 |
| `CommandSequencer` | 在 authority gate 内分配 monotonic command sequence 和 nondecreasing scheduled tick。 |
| `HostTickScheduler` | 保存 immutable tick buckets、冻结 T bucket、驱动 host semantic execution、产生 tick-start/completion。 |
| `CanonicalFrameEncoder` | 将 typed command 或 tick DTO、exact frame identity 和 `JournalPrefixDerivationCarrier` 编为 canonical envelope bytes；不会解析 legacy packet。 |
| `AuthoritativeCommandJournal` | append exact `AuthorityFrame`，更新 `JournalPrefixCommitment`。 |
| `ISessionAdmissionPort` | 在 authority gate 内将 one exact session hello/reconnect proof 转为 ledger transaction 和 immutable session admission。它不创建 transport identity，不调用 P12 handshake，也不发送非 immutable control bytes。 |
| `HostPeerAuthorityLeaseLedger` | 对每个 peer 保持 binding、credential verifier lineage、tail cursor、semantic receipt、Ready proof 与 live ownership；提供 snapshot/restore、reconnect 和 Ready 的唯一 atomic transition。 |
| `HostAuthorityLifecycleBindingSlot` | long-lived Host/Authority slot。它在 `OnLoad` 已是 concrete dependency，却只在 fresh-host genesis seed/artifact/journal 和 exact world-ready capability 已齐备时 bind coordinator/session；unbound slot 不能执行 admission、tick、cut 或 egress。 |
| `HostBootstrapWorldLoadFence` | Host/Joining 的 fresh-host load owner。它只用 `WorldLoadOperationGeneration`、`WorldLoadCapability` 与 typed transition result arm/complete operation；UI intent、legacy role 和 raw number 没有 authority effect。 |
| `AuthorityOutboxCommitter` | 只对 frozen 的**远端 live peer**预留、提交无回调 internal outbox responsibility；host 已由同一 scheduler 直接执行 bucket，不产生 authority frame loopback。 |
| `AuthorityTerminalFence` | 任何外部可见 partial publication 后停止 generation、解锁，再在锁外 teardown。 |

### 5.2 authority commit 的线性化点

一个合法 intent 的唯一状态变迁是：

```text
untrusted proposal
  -> proposal route/decode/validation
  -> [AuthorityTransactionGate]
       host planner produces a nonempty typed plan + reversible reservations
       validate every planned command against its own execution registration
       allocate sequence + scheduled tick for each planned command
       canonicalize every typed command and allocate its frame ordinal
       freeze current remote live-peer leases and reserve their non-visible outboxes
       append JournalPrefixCommitment
       commit plan reservations, record TailAcceptedCursor and commit outboxes
  -> committed scheduled command set
```

proposal decode/validation 失败时没有 sequence、journal、outbox、allocator frontier、game object
或 peer state 变化。planner 只能通过 host-owned read ports 读取 game state；它不能 native
materialize。真实 network I/O 在 internal outbox commit 之后运行，不能在 authority gate 内回调
上层或调用 disconnect delegate。reservation 只保留 immutable bytes/identity frontier、绝不对外
可见；planner、outbox reserve 或 frame encoding 失败时 abort 所有 reservation，journal 还未
append，因此没有 published command。append failure 同样 abort reservation。journal append 成为
canonical publication；之后才允许 commit plan reservation、写 `TailAcceptedCursor` 并 commit
outbox。成功 append 后的任何 failure（包括 plan reservation、tail record 或任一 outbox commit）
都触发 `AuthorityTerminalFence`：poison 尚未完成的 reservation、禁止该 generation 继续进展，
不倒退 journal 或假装未发布。

`AuthorityEgressTransaction` 可以保留为 `HostAuthorityCoordinator` 的 private collaborator；
它不能继续作为 caller 在 admission 后单独调用的公开 API。`IHostLoopbackOutbox` 不属于目标
contract：host scheduler 直接从 immutable bucket 执行本地 command。保留一个 loopback reservation
只会制造第二份 local-delivery 时序和虚假的 transport success。

### 5.3 provenance

`TrustedProposalIngress` 从 transport `DispatchContext` 生成：logical peer、connection binding、
connection generation 和 authenticated sender 都来自 session state。wire payload 里的 sender id、
logical peer、tick、sequence、frame ordinal、execution target identity 一律不作为 authority input。
`CausalKey` 可以来自 client proposal，但 coordinator 对同一 peer/generation/key 的相同 proposal
bytes 返回同一 immutable plan/outcome；不同 bytes terminal。host 生成的 planned identity、target、
sequence、tick、frame ordinal 和 canonical payload 永远不由 proposal 覆盖。

### 5.4 peer authority lease：重连、Ready 与 egress 的单一 aggregate

`PeerReplayState` 只描述 tail 与 semantic receipt，不能单独承担 reconnect credential 或 live
ownership。目标 `HostPeerAuthorityLeaseLedger` 是 `Host/Joining` 的深模块，所有 peer session
transition 都经过它；`Integration/Runtime` 不再保存一份可写的 peer token/bool 字典。

`ISessionAdmissionPort` 是首次 hello 与 reconnect proof 进入这个 aggregate 的唯一 Host
control-plane seam。它从 `ClientHello` 和 current `TrustedTransportIdentity` 获得输入，在 gate 内
freeze/validate compatibility 后调用 `AttachAuthenticatedPeer` 或 `ReserveReconnect`。transport code
不分配 `LogicalPeerId`、不选择 capability、不给 receipt/prefix 填默认值，也不决定 lease stage。

```text
HostAuthorityCoordinator
  -> HostPeerAuthorityLeaseLedger
       HostPeerAuthorityLease
         LogicalPeerId
         CanonicalEpochGeneration + LifecycleBindingId
         PeerTransportBinding
         ReconnectCredentialVerifier + CredentialLineage
         PeerReplayState(TailAcceptedCursor, AppliedSimulationReceipt)
         ReadyProofRecord + HostPeerLeaseStage
  -> AuthorityOutboxCommitter(remote live leases only)
  -> IAuthenticatedAuthorityTransportRegistry(read-only currentness + send adapter)
```

`HostPeerAuthorityLease` 的 stage 为 `Loading`、`ReadyReserved`、`Live`、
`ReconnectReserved`、`Terminal`。它的 public seam 保持五个操作：`AttachAuthenticatedPeer`、
`ReserveReconnect`、`ReserveReadyCommit`、`FreezeLiveEgress`、`CaptureOrRestoreSeed`。这些操作
由 authority gate 调用；ledger 内部可以使用 reservation 对象处理 append 前 abort、append 后
commit 和 publication failure poison。

`ReserveReconnect` 必须同时验证旧 binding、opaque credential proof、credential lineage、exact
`ReadyProofRecord` 与 current transport。替换 binding 的 connection generation 恰好等于旧值加一，
且 capability、barrier owner、tail owner 与 credential lineage 一起轮换。commit 前后任一状态均不能
让旧 binding、旧 credential 或旧 Ready proof 获得 callback 权限。`ReserveReadyCommit` 只接受与
snapshot identity、journal commitment、`AppliedSimulationReceipt` 精确相等的 proof；成功后才把
lease 变为 `Live`。

per-target ownership 这条 policy 已从 `AuthorityPolicy` 移除（原 `OwningPeer = 3`）：admission
seam 只看得到 proposal 和 peer，看不到目标归属，因此它只可能恒被拒绝，留着反而是个陷阱。要重新
引入，先建 target-ownership projection，再给它一个新的枚举值——不要复用 3，也不要把 lease 的
`Live` 当成 ownership。

持久化的 `HostAuthorityReplaySeed` 因而保存 `HostPeerAuthorityLeaseSeed[]`，不再只保存
`PeerReplayState[]`。每个 seed 至少含 logical peer、完整 binding、credential verifier/lineage、
tail/receipt、Ready stage/proof 与 terminal reservation state。plaintext reconnect token、legacy
`ulong` token、client id、`SyncBarrier` 或 old ready flag 都不能转换成这些字段。现有把
`ProductionAuthorityPeerLease` 放在 Integration 并以 `string ReconnectToken + bool Live` 表示
session 的草案只可作为待删除实现，不可成为 composition 输入。
