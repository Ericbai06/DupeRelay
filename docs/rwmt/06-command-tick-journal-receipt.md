# 6. command、tick、journal 与 receipt 的正确关系

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 上一册：[5. 单一 host authority commit](05-host-authority-commit.md) · 下一册：[7. Client simulator、snapshot、cut 与 reconnect](07-client-snapshot-cut-reconnect.md)

## 6. command、tick、journal 与 receipt 的正确关系

### 6.1 三个 cursor

同一个名称不能承载三种不同语义。每个 simulator 保存：

| cursor | owner | 推进条件 |
| --- | --- | --- |
| `JournalReceiveCursor` | client/host receiving plane | 验证 full canonical envelope、prior-prefix exact equality，并从 authenticated derivation carrier 推导当前 `JournalPrefixCommitment`；只写 buffer。 |
| `TailAcceptedCursor` | host peer ledger | peer 内部 outbox 已接受 immutable bytes；不涉及 socket 或 game execution。 |
| `SimulationApplyCursor` / `AppliedSimulationReceipt` | simulator engine | command 在对应 tick phase 成功执行，tick completion 的 state seal 成功。 |

`JournalReceiveCursor` 可以走过一个尚未到 tick 的 command，把它放进
`ScheduledCommandBuffer`。它不前进 `AppliedSimulationReceipt`。这允许后续
`TickStartFrame` 到达而不违反 frame order。

### 6.2 tick 运行模型

`HostTickScheduler` 是“execute commands at tick T”的唯一 owner。每条 command 的
`ScheduledTick` 在 authority commit 后固定；scheduler 分配 tick 时保证 command sequence
对应的 scheduled tick 不倒退。开始执行 `T` 前，scheduler 封闭 `T` bucket；后续 admission
只能进入未来 tick。

```text
authority commits command frames for T or future T
  -> every simulator journals and buffers exact bytes
  -> HostTickScheduler freezes bucket(T)
  -> host freezes versioned CanonicalNativeStepPlan(T)
  -> authority commits TickStartFrame(T, ExecutableThroughSequence, NativeStepPlan)
  -> each simulator arms one native tick lease carrying that exact plan
  -> Harmony prefix executes bucket(T) and applies the plan through the controlled native seam
  -> Game.SimEveryTick(float) performs the plan's exact 0/N native substeps
  -> Harmony postfix captures native accumulator state
  -> state hash covers deterministic state, native accumulator/current plan and required bucket cursors
  -> authority commits TickCompletionFrame(T, LastExecutedSequence, StateHash)
  -> client matches completion to its pending local hash and advances AppliedSimulationReceipt
```

`TickStartFrame` 授予 tick 的执行资格；`TickCompletionFrame` 证明 host 已完成该 tick。
这两个 frame 不能合并，也不能让 client 等待一个“已经执行完才产生”的 frame 来执行该
frame 所要求的 command。`LastExecutedSequence` 与 `FrameOrdinal` 均由 scheduler/journal
head 推导，caller 不得提供它们作为 authority 输入。completion 的 required prefix identity
也属于 canonical body bytes；client 只接受已经由自身 receive cursor 从更早 envelope 推导出的
exact commitment，不能用 completion 到达时的 current head 或裸 ordinal 回填。

#### native timing hard gate

ABI review 固定了 native 行为：`Game.Update()` 读取 local `Time.deltaTime`，调用 private
`Game.SimEveryTick(float)`；后者修改 private `simDt`、`simSubTick`、`hasFirstSimTickRun`，一次 call
可能运行 0/N 个 1/60 substep，并在每 12 subtick 执行 200ms work。这些字段不由原生 save 持久化。
`GameClock` 也不是 canonical simulation time。

`TickStartFrame` 和 `SimulationTickLease` 因此必须携带 host-authored、versioned
`CanonicalNativeStepPlan`。plan 的 schema 要足以让 exact Native ABI 在所有 peer 上复现同一 native
phase，但本设计不把未经实现证明的 fixed delta、zero default 或 `GameClock` conversion 写进合同。
`GameBridge/Native/Simulation/NativeCanonicalSimulationStatePort` capture/restore native accumulator、current
plan 与 `StateMachineUpdater` bucket cursor state；只有 explicit proof 能证明某个 bucket cursor 与同步
状态无关时，才允许从 canonical state 中移除它。以上 state 全部进入 snapshot 与 state hash。

`NativeHarmonyBootstrap.SimEveryTickPrefix(ref float dt, ...)` 已是 current controlled execution seam；
旧 read-only `float` seam 已淘汰，不能再作为 current-source blocking fact。未 arm exact plan 的 local native
call 返回 `Skip`。但 `ref` seam 本身不能证明 canonical runtime：`NativeCanonicalSimulationStatePort` 的 native
cursor proof/provider composition 仍 fail closed。catch-up 仍必须经同一个 generation driver 和
`NativeSimulationLoopAdapter` 执行 exact plan；tail replay 只 journal/buffer frame，不执行 native phase；
`RunCatchUpTick` 没有 production caller，不能视为已闭合路径。

#### native layout manifest hard gate

静态 IL 给出的 scheduler producer coverage 有两条，不能压缩成 `ManifestEntry<T>` 单点：

```text
ordinary: SimAndRenderScheduler.Add(object, bool)
          -> UpdaterManager<T>.Add
          -> public SimAndRenderScheduler.Schedule<T>(name, bucketUpdater, rate, updater, loadBalance)
          -> private ManifestEntry<T>(name, loadBalance)
batch:    public SimAndRenderScheduler.RegisterBatchUpdate<UI,T>(batch)
          -> private ManifestEntry<UI>(actual MakeBucketId, false)
state:    closed GameStateMachine<...>.State.InternalUpdate(...)
          -> StateMachineUpdater.AddBucket
          -> StateMachineUpdater.BucketGroup.AddBucket
```

`UpdaterManager<T>.Add` 不能作为 sole seam。stock `Game.OnSpawn` 直接注册
`RegisterBatchUpdate<ISim200ms, Klei.AI.AmountInstance>` 与
`RegisterBatchUpdate<ISim1000ms, SolidTransferArm>`，两条调用都绕过它。`ManifestEntry<T>` 只负责创建
entry/bucket 并发出 producer-local slot；inner sink guard 在 native call 返回后记录 frame 与 frame-local
insertion slot。它不负责猜 producer family、actual generic identity、rate 或 batch type。

目标类设计包含三个 producer module。`NativeLayoutProducerTargetCatalog` 解析全部八个 closed
`Schedule<UI>` target、两个 stock closed `RegisterBatchUpdate<UI,T>` target、可在实例化前证明的 closed
`InternalUpdate` target，以及 private `ManifestEntry<UI>` slot emitter；unknown external scheduler/batch/state
specialization terminal。`NativeLayoutProducerContext` 是 generic-neutral runtime value：ordinary context
来自 exact `Schedule` 参数和实际 generic context；batch context 由 `RegisterBatchUpdate` transpiler 保存原始
`ldtoken T`、`GetUpdateRate<UI>()` 结果与 `MakeBucketId(Type, rate)` 的实际 local；state context 使用
`__instance.GetType()` 作为 actual state identity，并保存 `BaseState.longName`。不得用 generic declaring type、
nested `State::sm`、`rate -> interface`、stack trace 或 post-hoc object scan 替代 actual identity。

state transpiler 还要捕获真实 locals：`updateTableIdx`、`UpdateAction`、`bucketCount`、slot 和 bucket。
action ordinal 是 action append 之前的 `updateActions.Count`，不是任一 IL local。manager prefix 必须在
`StateMachineManager.CreateStateMachine(Type)` 调用 `Activator.CreateInstance` 之前准备 closed target；
`stateMachineCreatedCBs` 在 `CreateStates -> BindStates -> InitializeStateMachine` 之后才执行，已经太晚。

`NativeLayoutSinkGuards` 为每个 producer bucket 发放 exactly-one permit。两个 sink 都必须 guard，状态只能
按下列次序推进：

```text
Pending
-> EnteredStateMachineSink       # StateMachineUpdater.AddBucket prefix
-> EnteredBucketGroupSink        # BucketGroup.AddBucket prefix
-> Completed(frame, frameLocalSlot)
                                  # exact BucketGroup.AddBucket post-call only
```

完成时只读取刚返回的 `bucket.frame`。producer context 携带的是 producer-local slot；inner sink guard 在
`BucketGroup.AddBucket` prefix 从 exact pre-call frame list count 捕获 native frame-local insertion slot，
并把两者合入 completed permit。不得扫描 `bucketGroups`、`bucketFrames`、`bucketTable` 或既有 bucket。
缺 permit、错序、重复进入、exceptional return、rate/UI mismatch、direct
`StateMachineUpdater.AddBucket`、direct `BucketGroup.AddBucket` 都 terminal。

Harmony boundary 仍是 hard gate。项目使用 Harmony `2.4.2`；candidate 必须是
`ContainsGenericParameters == false` 的 exact `MethodInfo`。generic runtime body 可以共享，不能据此自动
判为 `NO-GO`。只有 generic-neutral helper 从 actual instance/value 恢复 identity，且 runtime probe 对每次
invocation 观察到 exactly one wrapper hit，shared body 才可接受；否则 terminal。该条件目前只有静态设计，
没有 Native Mono runtime 证据。

probe 与 future production installer 共用 one-shot transaction。transaction 同时要求 real Unity-ready、
virgin `StateMachineManager.stateMachines` 和 virgin `SimAndRenderScheduler.bucketTable`；assembly load、
`MethodInfo` resolve 或 patch 不立即报错都不是 ready witness。安装、producer invocation、sink completion、
证据封存与 teardown 都在该 transaction 内完成。`MultiplayerMod.OnLoad -> Configure -> Install` 只能 arm
它，不能假定 witness 已成立，也不能用第二个 Harmony root 或延后补注册。

event stream 是 primary evidence。scheduler probe 在同一 all-target installation 中依次覆盖全部八个
`Schedule<UI>` closure、上述两个 stock batch closure 与各自 context-bound `ManifestEntry<UI>`。每个
source invocation 必须产生 exactly one wrapper hit 和 one context bind；`ManifestEntry` hit 或 cleanup
`delegate = null` 是 zero emission/zero permit，entry miss 则必须为 exact
`loadBalance ? GetFrameCount(rate) : 1` 个 producer slot 各产生 one emission 和 one completed permit。
state `InternalUpdate` 同样按每个 bucket slot，而不是按整次 invocation，验证 emission/permit。render rate
`0..2` 必须识别并排除，sim rate `3..7` 才进入 manifest。state probe 先在一个干净 process 安装一个
closed representative、触发至少两个不同 closed state type，以观察 actual `__instance.GetType()` 与
exactly-one generic-neutral wrapper hit；再在另一个干净 process 测试 multiple-closed installation 的
shared-body duplicate/loss policy。`Harmony.GetPatchInfo` 在安装前后记录 owner/count/target mapping，作为
辅助归属证据，不能替代 event stream。

negative probe 在同一 one-shot transaction 内验证 rate/UI mismatch、unknown batch specialization、direct
`StateMachineUpdater.AddBucket`、direct `BucketGroup.AddBucket`，以及 reflection 直接调用 private
`ManifestEntry` 均 terminal。duplicate-install attempt 在调用 Harmony 前 terminal。任何 wrapper
duplicate/loss、context 丢失、sink 次序漂移、cleanup 残留或 virgin/Unity-ready witness 不成立都保持
`NO-GO`；不得退化为 open-generic patch、reflection fallback、rate/name provider 或 post-hoc scan。

`NativeLayoutManifest` 的 canonical body 至少绑定 Native assembly fingerprint、canonical epoch、layout
epoch、仅含 sim registration 的 global order、每个 registration 的 producer family/stable key/producer
slot、sink-assigned frame/frame-local insertion slot、cursor state 与 sealed digest。snapshot 与 state hash
验证整个 body。未知、duplicate、unannotated、render、缺 slot/frame、seal/fingerprint/canonical-generation/
layout-epoch mismatch，或原地向 sealed manifest 加 entry 一律 terminal。restore 先验证 manifest，再按
manifest global order验证 live bucket 的 rate/frame/frame-local slot/name/type，只有完整 layout equality
成功后才恢复 cursor；不得按观察到的 native list 顺序、object reference 或 runtime ordinal 重排。

`NativeLayoutTransition` 是 target-only、当前未实现的 globally ordered layout-transition command。
它只能在 global cut 前显式打开 successor layout epoch；两端随后以相同 producer provenance 注册 same
sim layout、seal successor manifest，并把 successor epoch/manifest digest 放入新的 snapshot/hash lineage。
这不是对既有 sealed manifest 的 mutation。普通 runtime registration、未知/unannotated registration，或
试图原地改写 sealed epoch 都 terminal。它不得依据 `Detached`、worldgen、generation loop phase 或任何
“当前还未 bind”的状态自动允许、延后或 freeze。manifest 的 seal 是 value-state condition，不是 loop-slot
phase gate。

canonical layout 的 generation seam 使用 target `ICanonicalNativeLayoutPort`，不保留单次 `Freeze()` 合同：

```csharp
internal interface ICanonicalNativeLayoutPort
{
    NativeLayoutManifest SealFresh(CanonicalEpochGeneration generation);
    NativeLayoutManifest RequireClientLayout(
        CanonicalEpochGeneration generation,
        NativeSimulationState snapshotState);
    NativeLayoutTransitionScope BeginSuccessor(NativeLayoutTransition transition);
    NativeLayoutManifest SealSuccessor(NativeLayoutTransitionScope scope);
}
```

`SealFresh`、`RequireClientLayout` 与 `SealSuccessor` 这三个 manifest-returning method 返回刚验证的
immutable manifest identity，使 coordinator、canonical snapshot、transfer/admission、reconnect 和 Ready 可以
携带同一 value，而不通过第二个 mutable lookup 获取 digest。`BeginSuccessor` 只返回 transition scope，
不构成 manifest identity。
`SealFresh` 只封存 virgin producer transaction 的 manifest。snapshot payload 保存 canonical manifest body、
cursor state 和 sealed digest；client `RequireClientLayout` 先验证 payload/digest，再允许 native cursor
restore。reconnect 沿同一 canonical generation 复用已验证的 immutable manifest/digest，不重新收集或 reseal
layout。successor 只能由 `BeginSuccessor(transition)` 打开，并由 matching scope 的 `SealSuccessor` 关闭。
client load 失败时先撤销尚未发布的 layout bind/restore，再清 world-load/generation binding；不能先回滚
snapshot/session 状态后留下已安装的 successor layout。

`AuthorityTransactionGate` 只覆盖 bucket freeze、tick-start publication 和 completion
publication；它不跨 native simulation phase 持有。tick `T` 的 native execution 在锁外进行，
但 `T` bucket 已 immutable，任何 re-entrant Harmony/UI proposal 都重新走
`HostAuthorityCoordinator` 并被排程到未来 tick。host 回到 gate 后只为刚完成的 `T` 派生
`LastExecutedSequence`、state hash 和 `TickCompletionFrame`；不能补写、重排或撤销 `T` bucket。

#### 唯一 `Game.SimEveryTick` 生命周期

`ISimulationLoopSink` 不能再只有 `bool TryBeginSimulationTick(float)`。bool 无法区分
single-player pass-through、loading fence skip 和已经打开的 multiplayer tick，容易让 postfix
对错误的 tick 调 `Complete`。目标 contract 使用 immutable lease：

```csharp
public abstract class SimulationTickStart
{
    public sealed class PassThrough : SimulationTickStart { }
    public sealed class Skip : SimulationTickStart { }
    public sealed class Execute : SimulationTickStart
    {
        public SimulationTickLease Lease { get; }
    }
}

public abstract class NativeSimulationInvocation
{
    public sealed class OrdinaryNativeCall : NativeSimulationInvocation { }
    public sealed class ArmedCanonicalPlan : NativeSimulationInvocation
    {
        public CanonicalNativeStepPlan Plan { get; }
    }
}

public interface ISimulationLoopSink
{
    SimulationTickStart Begin(NativeSimulationInvocation invocation);
    void Complete(SimulationTickLease lease);
    void Abort(SimulationTickLease lease, Exception error);
}
```

`OrdinaryNativeCall` 只表达没有 active session generation 的原生 single-player invocation；它不携带
default/zero plan，也不能进入 generation driver。`GenerationSimulationLoopBindingSlot` 在 Detached 时
可为它返回 `PassThrough`。Binding、Loading 与 Terminating 均返回 `Skip`。Genesis 只接受 Stage A
预注册的 global ControlCut J1 `ArmedCanonicalPlan`，拒绝 ordinary call、normal host/client tick、unarmed
local call 和其他 plan。Bound 才把 normal armed plan 委托给已 promote 的 same exact driver。

`NativeHarmonyBootstrap` 是唯一 `Game.SimEveryTick(float)` patch-registration owner；它只注册一组
prefix/postfix/finalizer，并将其 callback 委托给唯一的生命周期执行者
`NativeSimulationLoopAdapter`。adapter 的 controlled prefix 构造 ordinary invocation 或取得已 arm plan 后调
process-owned loop slot 的 `Begin`：
`PassThrough` 让原游戏继续且不创建 lease；`Skip` 跳过原游戏；`Execute` 把 lease 存入
Harmony `__state` 并按 plan 运行 native phase。postfix 只能对该 lease 调 `Complete`；finalizer 只能
对该 lease 调 `Abort`。catch-up 同样通过受控 seam 运行这三步，不能另设 direct-native
path。旧 `DeterministicSimulationPatch`、第二个 tick patch 和 receive callback 中的 native tick
一律删除。

`HostSimulationLoop` 与 `ClientSimulationLoop` 都实现这个 contract：

| 阶段 | host | client |
| --- | --- | --- |
| `Begin` | `HostTickScheduler` 在 gate 内 freeze/publish 带 plan 的 `TickStartFrame`；generation driver 执行 frozen bucket 后返回携带 exact plan 的 `HostTickLease`。 | receiver 只 journal/buffer/arm。generation driver 要求 start、plan、完整 command prefix 和前一 completion 都存在，执行 frozen bucket 后返回 `ClientTickLease`。 |
| native phase | adapter 依 plan 驱动 `Game.SimEveryTick` 的 0/N substep 并 capture accumulator/current plan。 | 同一个 adapter 执行同一个 plan；transport/control handler 不得代替，local delta 不进入 authority。 |
| `Complete` | 计算 hash，在 gate 内发布 `TickCompletionFrame`，关闭 host lease。 | 计算 local hash，记录 pending `(generation,tick,lastSequence,hash)`；不推进 `AppliedSimulationReceipt`。 |
| completion receive | host 已发布的 completion 是该 tick 唯一 seal。 | `AuthorityFrameReceiver` 可先缓存 completion；`ClientSimulatorEngine.MatchCompletion` 只在 matching local lease 已完成后比较 host seal，成功才推进 receipt。 |
| `Abort` | 终结当前 generation，绝不发 completion。 | freeze/terminal；本地 pending lease 不能被下一 tick 覆盖。 |

command/native phase 不存在 generic deferred-native observer、registry 或 pending queue。
`SimulationTickBridge`、random state、native simulation state 和 semantic seals 都是 generation-owned，
由 `ProductionGenerationSimulationFactory` 创建后由 generation simulation aggregate 持有，并由
`GenerationAssemblyCoordinator` 在 teardown 最后 dispose。只有 separately proven named Native domain
才能定义自己的可恢复、可哈希 pending state；该 domain 未被证明前不得向 scheduler 插入抽象延迟动作。

client 的 `ProcessControl(TickStartFrame)` 因而只能执行 decode、frame-order validation、buffer 与
arm；它不能调用 native phase 或 state hash port。当前把 native phase 放在
`ClientSimulatorEngine.ProcessControl`，并让 `PersistentSimulationLoop` 返回 `false` 的形状不满足
本合同，必须在 source implementation 前修正。

host 也通过同一 `JournalReceiveCursor`、`ScheduledCommandBuffer`、typed executor、
`NativeMutationGate` 和 `SimulationApplyCursor` 执行。host 没有 admission 时直接调用 ONI
mutation 的旁路。

### 6.3 semantic receipt 和 Ready

`AppliedSimulationReceipt` 至少绑定：

```text
(logical peer, canonical generation, completed tick,
 last executed sequence, required journal prefix commitment, state hash)
```

它只在 target resolve、codec decode、registered executor、native execution、tick phase 和
state hash 都成功后前进。deserialization、frame receive、journal append、page checkpoint、
transport queue acceptance、socket ACK 都不能推进它。

`HostReadyHandoffService` 的 `Prepared` proof 和 `Committed` proof 比较 exact
`AppliedSimulationReceipt` 与 frozen snapshot/cut identity。journal head 增长会使旧
`Prepared` 可撤销；`Committed` 在同一 authority gate 内先进入 peer 的 internal outbox，
再转移 live routing ownership。reconnect 保留 exact semantic receipt，不能用一个
tail accepted cursor 替代它。
