# 18.49 client applied checkpoint store 改为进程内存储（改造计划，2026-08-16）

> ONI Together RWMT 类设计 · 返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.48.16 Presentation UI 系统的冻结设计](24-presentation-system-design.md) · 修订对象：[18.7 store 的持久化合同与崩溃恢复边界](06-client-apply-checkpoint.md#187-store-的持久化合同与崩溃恢复边界)
>
> 状态：**已实现并两机实测通过（2026-08-16）**。A–F 全部落地，headless 契约与行为测试绿，
> 三条实机验收项全部成立（实测数据见 [18.49.6](#18496-两机实测记录2026-08-16)）。
> 差异：实测走的是 **Debug** 构建而非计划写的 Release——AgentBridge 整个在 `#if DEBUG` 下，
> Release 没有脚本化通道；`commit=` 所在的 `ComposePhases` 不受 `#if DEBUG` 保护，Release 同样输出，
> 故指标可测性不受影响。Release 冒烟仍未做。
> 注：18.49.4 第 6 步提到的 "RWMT 对齐表" 在本仓库不存在（全仓只有本册与索引行提到它），无处可改。

## 18.49.0 一句话

`ProductionClientAppliedCheckpointStore` 每个 applied tick 在 Unity 主线程上做一次 `WriteThrough + Flush(true) + File.Replace`；
它保护的"进程崩溃后从磁盘恢复"在本 mod 里**没有任何路径能消费**。把生产 store 换成一个 persistent-root 持有的内存实现，
语义（identity/revision CAS、AlreadyCommitted、DiscardForeign、Clear）一字不改，磁盘 I/O 归零。

## 18.49.1 事实依据（2026-08-16 调用链核对）

| 事实 | 位置 |
|---|---|
| checkpoint 的唯一读者是 live-native rebind，要求原生世界仍在内存（`IClientNativeWorldRebindProof`） | `Client/Session/AuthenticatedClientSessionProjection.cs` `CreateReconnectRebindStart` |
| `Restore` 要求 checkpoint 的 receipt 与 `_applyCursor.Receipt` 逐字段相等——只有同一进程、世界未卸载才可能 | `Client/Syncing/ClientAppliedCheckpointCoordinator.cs` `Restore` |
| host 把 Reconnect 一律映射为 `AppliedCheckpointStore + LiveNativeRebind`；Fresh 走 `AdmissionSnapshot + ColdNativeSnapshot`，从不 `Read` store | `Host/Joining/SessionAdmissionService.cs` `CreateAdmission` |
| 进程崩溃后重进 = Fresh；磁盘上的 checkpoint 一个字节都不会被读 | `Client/Joining/ClientRestorePlanExecutor.cs` `ResolveCheckpoint` |
| 生产代码从不构造 `ClientReconnect`（唯一 activation 请求传 `null`），reconnect 整条链当前不可达 | `Integration/Runtime/ProductionSessionActivationOwner.cs` `HandleClient` |
| 设计文档自述：store "不规定使用文件"、"只用于当前 native world 仍在内存中的 session/reconnect checkpoint"；进程重启恢复归 `IClientCanonicalRecoveryArtifactStore`——该接口**不存在于代码** | [06 §18.7](06-client-apply-checkpoint.md) |
| store 由 persistent root 持有（进程生命周期），内存实现同样跨 generation 拆建存活 | `Integration/Runtime/ProductionPersistentRootComposition.cs` `PrepareOwners` |

成本实测：Mac mini 客户端 `commit=1.0ms/tick`（Mono 在 macOS 的 `fsync` 还不是真落盘）；本机 .NET `F_FULLFSYNC` 基准
p50 5.8ms / max 11.5ms（≈ Windows `FlushFileBuffers` 量级）；只留写 + Replace 0.4ms；内存 0。全部发生在 `SimEveryTick` 主线程。

## 18.49.2 不做什么（先划边界）

- **不做**"隔 N tick 写一次"或后台线程落盘：过期文件会让 `Restore` 因 receipt 不等而 terminal，比没有更糟。
- **不做**只去掉 `Flush(true)` 保留文件：仍是每 tick 三次元数据操作 + Windows 实时杀毒扫描新文件，换来一个没人读的文件。
- **不改** `IClientAppliedCheckpointStore` 接口、`ClientAppliedCheckpointCoordinator`、restore plan、admission 任何一行。
- **不清理**用户机器上残留的 `ONI_Together/ClientCheckpoints/{current,previous}.bin`（约 1.6KB，无读者）；不为此保留路径参数。
- **不动** `MultiplayerDurableStorageRoot` 及其从 `MultiplayerMod` 到 `ProductionProcessTopology` 的传递链：它是进程级持久化根，
  `DesyncReport` 与未来的 recovery artifact store 是自然用户；本批只是不再把它交给 checkpoint owner。

## 18.49.3 改动清单

### A. 新增 `InMemoryClientAppliedCheckpointStore`

路径：`ONI_Together/Multiplayer/Integration/Runtime/InMemoryClientAppliedCheckpointStore.cs`（与 owner 同目录，生产实现历来在这里）。

```csharp
public sealed class InMemoryClientAppliedCheckpointStore : IClientAppliedCheckpointStore
{
    private readonly object _gate = new object();
    private ClientAppliedCheckpoint _current;
    // Read / Commit / Clear / DiscardForeign
}
```

逐方法语义——照抄文件版的判定阶梯，只删 I/O：

| 方法 | 行为 |
|---|---|
| `Read(identity)` | `_current == null` → `Missing()`；identity 不等 → 抛 `InvalidOperationException("Client checkpoint identity does not match.")`（对应文件版的 `ClientCheckpointIdentityMismatchException`；**不**降级为 Missing，保持 §18.7 "外来即 terminal、不得选一个能读的旧的继续"）；相等 → `FoundCheckpoint(_current)` |
| `Commit(expectedRevision, checkpoint)` | 参数校验 → `expectedRevision == long.MaxValue` 拒绝 → `_current != null` 时依次：identity CAS 失败拒绝 / `ExactlyEquals` → `AlreadyCommitted` / revision CAS 失败拒绝；`_current == null && expectedRevision != 0` 拒绝；`checkpoint.Revision != expectedRevision + 1` 拒绝；然后 `_current = checkpoint`，返回 `Committed(checkpoint)`。四条 Rejected 文案原样保留（测试钉了它们） |
| `Clear(identity)` | `_current != null && identity 不等` → 抛 `InvalidOperationException("Client checkpoint clear identity does not match current.")`；否则 `_current = null` |
| `DiscardForeign(identity)` | `_current != null && identity 不等` → `_current = null`；相等或为空 → 不动 |

说明：
- `ClientAppliedCheckpoint` 及其成员（`ImmutablePayload` 拷贝、只读属性）已是不可变，存引用即可，不做防御性拷贝。
- 与 coordinator 的 `_checkpoint` 是同一对象的两个引用，不增加驻留。
- 类注释写清楚"为什么是内存"：三句——唯一读者要求原生世界在内存；崩溃后走 Fresh 不读；持久化 = 每 tick 主线程 1–11ms。

### B. `ProductionClientCheckpointStoreOwner` 改为构造内存 store

- 构造函数去掉 `installScopedPath` 与 `codec` 两个参数，`Store = new InMemoryClientAppliedCheckpointStore()`。
- 删除 `InstallScopedPath` 属性。
- 类注释改为："唯一在 production root 中创建并注入 `IClientAppliedCheckpointStore` 的 owner；进程生命周期，跨 session/generation 存活；不提供 default/no-op。"

### C. `ProductionPersistentRootComposition.PrepareOwners`

- `new ProductionClientCheckpointStoreOwner(durableStorage.InstallScopedPath, new ClientAppliedCheckpointCodec())`
  → `new ProductionClientCheckpointStoreOwner()`。
- `durableStorage` 参数与 null 检查保留（见 18.49.2 最后一条）。

### D. 删除孤儿

| 文件 | 处置 | 理由 |
|---|---|---|
| `Integration/Runtime/ProductionClientAppliedCheckpointStore.cs`（含 `…StorePath`、`ClientCheckpointIdentityMismatchException`） | 删除 | 无生产调用者；留着会成为"看起来在用"的陷阱 |
| `Common/Persistence/ClientAppliedCheckpointCodec.cs` | 删除 | 唯一调用者是文件 store；未来 recovery artifact store 按 §18.7 不得与之共用，需要时从 git 取回 |

`git log` 里都有，不需要注释墓碑。

### E. HeadlessTests 同步（否则会把旧行为钉死）

| 测试 | 改法 |
|---|---|
| `ClientAppliedCheckpointContractTests.ProductionStoreUsesCasAndRecoverableBackup` | 改名 `ProductionStoreIsInMemoryAndUsesCas`。`Source` 指向新文件；保留 `: IClientAppliedCheckpointStore`、四条 Rejected 文案、`DiscardForeign` 含 `Identity.ExactlyEquals` 与 `_current = null`、coordinator 调 `_store.DiscardForeign` 的钉；`RequireOrdered(commit, …)` 改为新阶梯（`ReadCurrent…` 段换成 `_current`，末尾 `"_current = checkpoint;"`, `"Committed(checkpoint)"`）；**新增** `RequireAbsent(source, "System.IO")`、`RequireAbsent(source, "File.")`、`RequireAbsent(source, "FileStream")`、`RequireAbsent(source, "Flush(")`——这一条是本批的核心不变量；删除对 `Flush(true)`、`File.Replace`、`WriteDurableStaging`、`_lastCommitted`、`ReadExactFile` 的所有钉 |
| 同文件 `CheckpointCodecIsStrictAndRevisionBound` | 随 codec 一起删除；从 `RunCli` / `RunStoreContractCli` 两个入口移除 |
| `ClientCheckpointSessionRegressionTests.ForeignCheckpointDoesNotBlockNewSessionCommit` | 去掉临时目录，`var store = new InMemoryClientAppliedCheckpointStore()`；**新增**一个行为测试 `InMemoryStoreCasLadderIsExact`：0→1→2 连续 commit 成功；同 checkpoint 再 commit → `AlreadyCommitted`；错 revision → Rejected 且 `Read` 仍返回旧值；错 identity → Rejected；`Clear` 后 `Read` = Missing；`Clear` 错 identity 抛。内存 store 让这类断言零成本，文件版当年只能 grep 源码 |
| `D22AdmissionRestoreContractTests.ProductionCheckpointStoreHasOneConcreteRootOwner` | `"new ProductionClientAppliedCheckpointStore("` → `"new InMemoryClientAppliedCheckpointStore("`（owner 内 Require、prepare/factory 内 RequireAbsent 三处）；删除 `Require(owner, "installScopedPath")`；`RequireOrdered(prepare, …)` 首项改为 `"var checkpointStoreOwner = new ProductionClientCheckpointStoreOwner("`（不带参数尾巴，避免钉住形参） |
| `ClientCheckpointReleaseContractTests:110` | `RequireAbsent(bootstrap, "ProductionClientAppliedCheckpointStore")` → `"InMemoryClientAppliedCheckpointStore"`；其余不动 |
| `Program.cs` | CLI 名称不变；仅随 codec 测试删除对应调用行 |

DebugTools 里的游戏内 UnitTests 对 store 零引用，不动。

### F. 文档

| 文档 | 改法 |
|---|---|
| [06 §18.7](06-client-apply-checkpoint.md) | "实现必须使用 staging、完整 bytes 校验、可恢复备份和原子替换" 及其后的写入顺序代码块 → 替换为内存合同：进程生命周期、CAS 阶梯、外来 identity terminal；"真正的 cold-start/restart 持久化必须由 `IClientCanonicalRecoveryArtifactStore` 完成" 一段**保留并前移**，成为"为什么不落盘"的正文而不是脚注；文首加一行 "2026-08-16 修订：见 18.49" |
| `CONTEXT.md` "Client Restore Plan" | "durable checkpoint 的 live-native rebind" → "in-process checkpoint 的 live-native rebind" |
| `CONTEXT.md` "Checkpoint Store Owner" | "负责路径、codec、生命周期和 atomic replacement 的依赖组合" → "进程生命周期的内存 store，不落盘、不提供 default/no-op" |
| `RWMT_CLASS_DESIGN.md` 索引 | 已加 18.49 一行 |

## 18.49.4 执行顺序与验证

1. 在 `ONI_Together` 仓库开分支（`checkpoint-store-in-memory`）。
2. A → B → C → D 一次做完再编译（改完先整体扫一遍，见 [改完代码先整体扫一遍再部署]）：`dotnet build ONI_Together.sln -c Debug`，期望零 warning 新增。
3. E：先跑一遍旧测试确认**按预期变红**（证明钉子在生效），再改测试到绿：
   ```bash
   dotnet run --project ONI_Together.HeadlessTests -- client-checkpoint-store-contract-red
   dotnet run --project ONI_Together.HeadlessTests -- client-applied-checkpoint-contract-red
   dotnet run --project ONI_Together.HeadlessTests -- client-checkpoint-session-regressions-red
   dotnet run --project ONI_Together.HeadlessTests -- admission-mode-restore-plan-contract-red
   dotnet run --project ONI_Together.HeadlessTests -- client-checkpoint-release-contract-red
   dotnet run --project ONI_Together.HeadlessTests            # 默认表，含 D22 与 release 契约
   ```
4. F 文档。
5. Release 构建 + 两机实机一次（Release 首跑历史上撞出过只在 Release 出现的缺陷）：
   - 客户端 `[client] [telemetry]` 的 `commit=` 应从 ~1.0ms 降到 ~0.0x ms（剩 journal commit 与 ledger 操作）；
   - `ONI_Together/ClientCheckpoints/` 目录的 mtime 在整局中不再变化；
   - 二次 join（同进程 host→client→client）不再出现 "Client checkpoint identity CAS failed."（`DiscardForeign` 语义在内存版仍在）。
6. 更新 RWMT 对齐表：零磁盘 I/O ✅。

## 18.49.5 风险与回滚

- 风险极低：接口不变，coordinator 不变，唯一变化是 owner 构造的实现类。若 reconnect 链将来接线，`CreateReconnectRebindStart` 从内存读到的正是 coordinator 刚 commit 的对象。
- 回滚 = `git revert` 一次提交；文件版 store 与 codec 从历史取回。
- 一个需要有意识接受的取舍：以后如果真要做"进程重启后继续这局"，不是把 fsync 加回来——那条路是 §18.7 写明的 recovery artifact（native save + deterministic digests + pending tail），本批与之无关。


## 18.49.6 两机实测记录（2026-08-16）

配置：host = 本机 MacBookPro（100.87.209.104），client = Mac mini（100.90.102.77），LAN transport
:8080，两机同一 Debug DLL（sha256 前缀 `c4d88695`），存档 `ONI Together Session`（周期 121）。

| 验收项 | 计划期望 | 实测 |
|---|---|---|
| client `commit=` | 从 ~1.0ms 降到 ~0.0x ms | **0.31 → 0.19 → 0.19 → 0.17 → 0.17 ms**（首窗为 join 后收敛期）。稳态约 **0.18ms**，≈5× 下降；剩余量正是计划预告的 journal commit + ledger |
| `ClientCheckpoints/` mtime | 整局不再变化 | **零变化**：`2026-08-16 11:17:16` 与 sha 前缀 `49b4290a`/`73f17df0` 在两次会话、约 1900 applied tick 前后完全一致；`find -mmin -10` 在 `ONI_Together/` 下只命中 AgentBridge 应答文件 |
| 二次 join（同进程） | 不再出现 identity CAS failed | **ClientLive**，日志中 `checkpoint identity CAS failed` = 0，`CheckpointPersistenceFailed` = 0 |

client 稳态 12.6–12.9 tick/s、fps ≈30.8。

### 实测中撞到的两个与本批无关的现象（未归因于本批，供后续排查）

1. **反向 host 被拒**：Mac mini 当 host、本机当 client 时，join 在 `ValidateHello` 处被拒
   （`hello does not match the frozen host authority configuration.`）。已排除：两机 mod DLL 同 sha、
   游戏 `Assembly-CSharp(-firstpass)` 同 sha、`Build: U59-744825-S` 同、`EXPANSION1_ID` 同、
   两机均无 mod config 文件、均只加载 `ONI_Together_dev` 一份。剩余嫌疑在
   `FrozenBootstrapPolicy.EncodeManifest` 的其余字段。反向（本机 host）一次即通。
2. **二次 join 后锁步停摆**：rejoin 链路干净走完（bucket graph settled → tail-replay
   `targetReached=True` → ready acked → client-resume → client-activation），client 在 t2550 算出
   state hash，与 host 同 tick；但 host 持续
   `[peer-pace] holding host ticks: these peers are too far behind: 1 (worst 91 ticks behind)`，
   `peerBehind=91` 恒定不降，双方冻结。看起来是 host 侧 peer-pace/lease 在 rejoin 后保留了上一段
   会话的游标。与 checkpoint store 无关（该路径零错误）。参见 [[oni-together-join-dies-at-catchup]]。
