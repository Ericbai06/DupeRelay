# ONI Together RWMT 对齐类设计

**状态：设计基线；源码实施 `PARTIAL / NO-GO`。**

> **reconnect 相关的设计已整体废止（2026-08）。** reconnect 子树（约 8,100 行）已从源码删除，
> 每次 join 都是一次全新 admission：host 先释放被顶替的 peer lease，再 attach 一份新的，
> 客户端不携带也不校验 reconnect proof。本文各分册里出现的 `ReconnectClaim`、
> `ReconnectTransaction`、`ReserveReconnect`、`ReconnectCredentialVerifier` /
> `ReconnectCredentialProof`、`ReconnectCodec`、`ClientReconnect` 等名字在树里 grep 全部为零，
> 其中 `ClientReconnect` 更是 contract test 明令禁止出现的 token。凡涉及 reconnect 的段落
> **一律按"被推翻的方向"读，不是待实现的目标**；标题里的 "reconnect"（第 7 册）保留为历史
> 编号锚点。已就地加了废止说明的是 [05 §5.4](rwmt/05-host-authority-commit.md) 与
> [07 §7.3](rwmt/07-client-snapshot-cut-reconnect.md)。

本文是 ONI Together 下一次同步改造的类、目录、依赖和不变量合同。它以
[RWMT `ScheduledCommand`](https://raw.githubusercontent.com/rwmt/Multiplayer/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Common/ScheduledCommand.cs)
与 [RWMT `Sync`](https://raw.githubusercontent.com/rwmt/Multiplayer/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Client/Syncing/Sync.cs)
的固定 revision `4a3be276bbf90cc597abfa5b299935ca8eeeb285` 为参照；它保留
RWMT 的“提案、排程、同一命令流、global cut、快照加尾日志”模型，不转移
RimWorld 的 faction、map、UI 或序列化假设。

本文覆盖 `Multiplayer/**` 的目标类和旧 `Networking/**` 的迁移入口。第 0–12 节和每个
后续“类设计冻结”小节是先于实现的 class contract；18.x 的“实现与验证记录”只记录已发生的
源码批次和证据，不把当前共享工作树的半成品倒推成目标设计。目标设计优先于同名或相近
的现有类；不符合合同的类要重构或删除，不能用 adapter 把旧 packet/timeline 语义留在
新 authority plane。

`RWMT_ONI_MULTIPLAYER_ARCHITECTURE.md` 保留系统级目标，
`RWMT_CANONICAL_JOINPOINT_DESIGN.md` 保留 cut/reload/replay/Ready 合同。本文固定
它们在代码中的唯一所有者、公开接口和禁止跨越的 seam。


## 文档结构

本文件在 2026-08-03 由单一 9,431 行文档拆分为导航索引 + `docs/rwmt/` 下的分册，每册不超过 500 行。分册内容与拆分前逐字节一致，仅新增 H1 标题与返回索引的面包屑；章节编号（0-12、18.x、“追加批次/当前批次”）保持原样，因此旧的章节号引用仍然有效，但**按行号的引用已失效**，请改用章节号或分册路径。

### A. 冻结类设计

先于实现的 class contract。目标设计优先于同名或相近的现有类。

| 分册 | 内容 |
|---|---|
| [0. 类设计冻结：module、interface、seam 与实例生命周期](rwmt/01-module-seam-lifecycle.md) | module / interface / seam 与实例生命周期的总冻结 |
| [1. 已核对的真实边界与当前判定](rwmt/02-verified-boundaries.md) | 已核对的真实边界与当前判定 |
| [2-3. 领域语言、身份域与目录依赖方向](rwmt/03-domain-language-and-layout.md) | 领域语言、身份域、目录与依赖方向 |
| [4. 同步注册与 typed execution seam](rwmt/04-registration-and-execution-seam.md) | 同步注册与 typed execution seam |
| [5. 单一 host authority commit](rwmt/05-host-authority-commit.md) | 单一 host authority commit |
| [6. command、tick、journal 与 receipt 的正确关系](rwmt/06-command-tick-journal-receipt.md) | command / tick / journal / receipt 的正确关系 |
| [7. Client simulator、snapshot、cut 与 reconnect](rwmt/07-client-snapshot-cut-reconnect.md) | client simulator、snapshot、cut 与 reconnect |
| [8. GameBridge：实体、物化、销毁和随机数](rwmt/08-gamebridge-entity-random.md) | GameBridge 的实体、物化、销毁与随机数 |
| [9. Integration：session transport 与历史协议删除边界](rwmt/09-integration-p13-transport.md) | session transport 与历史协议删除边界 |
| [10-12. Debug/Release isolation、旧模块迁移与不变量](rwmt/10-isolation-migration-invariants.md) | Debug/Release/Workshop isolation、旧模块迁移、不变量与验收边界 |

### B. 批次记录（时间序）

已发生的源码批次、冻结设计与证据。不把共享工作树的半成品倒推成目标设计。最新一册是当前工作面。

| 分册 | 内容 |
|---|---|
| [批次：SyncPatch registration、Native ingress、reservation 与 journal ordering](rwmt/batches/01-sync-registration-and-journal-ordering.md) | SyncPatch 注册面、Native Harmony ingress、reservation publication、tick frontier、journal ordering |
| [批次：generation command-plane、native transport 与 control-input provider](rwmt/batches/02-generation-command-plane-providers.md) | generation command-plane / native transport provider / control-input provider 与 publication reservation |
| [冻结：native producer registry 与 generation provider closure](rwmt/batches/03-native-producer-registry-closure.md) | native producer registry、production session 状态机与 generation provider closure |
| [批次：entity execution/lifecycle source contract、owner phase 与 authority egress](rwmt/batches/04-entity-execution-and-owner-phase.md) | entity execution/lifecycle source contract、root composition、owner phase、authority egress 分界 |
| [冻结：command execution、entity lifecycle 与 native materialization](rwmt/batches/05-command-execution-and-materialization.md) | command execution、entity lifecycle 与 native materialization 的类设计冻结 |
| [18. 类设计冻结：client apply checkpoint 与恢复](rwmt/batches/06-client-apply-checkpoint.md) | client apply checkpoint 的数据不变量、线性化顺序、持久化与 reconnect 边界 |
| [18.12-18.15 D19-D21 实现与分层验证记录（2026-08-01）](rwmt/batches/07-d19-d21-implementation-records.md) | D19 / D20 / D21 的实现与分层验证记录 |
| [18.16 D22 类设计冻结：session Admission Mode 与 Client Restore Plan](rwmt/batches/08-p13-admission-and-client-restore-plan.md) | session admission mode 与 client restore plan 的冻结设计 |
| [18.17 当前源码基线的类设计冻结（implementation contract）](rwmt/batches/09-source-baseline-implementation-contract.md) | 源码基线的分层、规范类矩阵、唯一构造图与运行时顺序 |
| [18.17.9-18.17.13 client restore、activation terminal 与 Release ownership 迁移批次（2026-08-01）](rwmt/batches/10-p13-client-release-ownership-migrations.md) | client restore execution、activation terminal/release、applied-checkpoint Release ownership、building lifecycle ingress、四态执行 |
| [18.18 冻结：scheduled-command admission/execution frontier](rwmt/batches/11-scheduled-command-admission-frontier.md) | scheduled-command admission / execution frontier 的冻结设计 |
| [18.19-18.21 Release DLL audit resolver、ElementResource native spawn 与 client checkpoint coordinator（2026-08-01）](rwmt/batches/12-release-audit-and-native-spawn.md) | Release DLL audit resolver 迁移、ElementResource native spawn、world/entity execution 到 checkpoint coordinator |
| [18.22-18.25 generation provider closure、root owner assembly、Native ingress wiring 与 reconnect rebind（2026-08-01）](rwmt/batches/13-provider-closure-and-reconnect-rebind.md) | provider closure 与 production root owner assembly、native observation ingress、reconnect native-world rebind |
| [18.26-18.28 native capture correlation、client applied frontier 与 transport sender fail-closed（2026-08-01）](rwmt/batches/14-native-capture-and-applied-frontier.md) | native capture local correlation、client applied frontier CommitMatch、session transport sender fail-closed |
| [18.29-18.33 entity materialization composition、authority egress 与 typed registration source graph（2026-08-01）](rwmt/batches/15-entity-materialization-and-source-graph.md) | Native 实体生命周期 owner、authority egress 线性化、retired legacy source、client preload contract、registration source graph |
| [批次：session canonical wire、entity lifecycle 审计、reconnect carrier 与 activation close（2026-08-01/02）](rwmt/batches/16-canonical-wire-and-reconnect-carrier.md) | canonical wire 与 dispatch termination owner、Release 依赖门禁、reconnect native-world carrier、reconnect activation owner graph |
| [18.40-18.42 ABI 收敛、reconnect terminal gate、merged-DLL resolver 与 bucket 布局观察（2026-08-02）](rwmt/batches/17-abi-convergence-and-terminal-gate.md) | 12-owner ABI 收敛与缺口复核、reconnect activation failure terminal gate、merged-DLL staged resolver、Native bucket 布局观察、typed registration owner 迁移 |
| [18.43 三个核心阻塞的重新判定与冻结类设计（2026-08-02）](rwmt/batches/18-three-core-blockers-frozen-design.md) | 三个核心阻塞的重新判定、Native producer 数据面 owner、generation operational owner、Release dependency closure |
| [18.44-18.46 native layout source migration、Release 依赖闭包与源码迁移收口（2026-08-02）](rwmt/batches/19-native-layout-migration-and-release-closure.md) | native layout canonical source migration、Release 真实依赖闭包与候选证据、当前源码迁移收口与验证边界 |
| [18.47 root-owned session activation owner 与 LAN transport source migration（设计，2026-08-03）](rwmt/batches/20-session-activation-owner-design.md) | 逐条对照 RWMT `4a3be276` 的 session 生命周期设计：连接状态机、loopback host 取号、握手下发身份、join point 分层、arm 与触发相邻、LAN transport 迁移与验证矩阵 |

| [18.47.16 host genesis 完成事实的类型迁移（设计，2026-08-03）](rwmt/batches/21-host-genesis-completion-type-migration.md) | 路线 R 所需的子设计：抽出 `IHostWorldLoadCompletion`、集中 host genesis 角色判定、把 snapshot generation 分配提到 owner |
| [18.48 UI session entry 的重新裁决与冻结设计（2026-08-04）](rwmt/batches/22-ui-session-entry-design.md) | 重新裁决 18.47.5/18.47.7/18.47.13/18.47.15 四条；主菜单与暂停菜单入口拓扑、Host typed 前置条件、`Terminated` 世界级复位、状态表全格显式化、Presentation 层边界与 118/118 ABI 代价；Host 与 Join 同批交付 |
| [18.48.15 client join 握手下发身份与 host 监听面（设计，2026-08-04）](rwmt/batches/23-client-join-and-host-listener-design.md) | 握手平面已存在、只缺接线；三处「各自算一遍比对相等」的倒置（host carrier 结构化、lease binding adopt-and-pin、身份由 admission 派生）；host composite lifecycle 补上 LAN 监听面与 epoch 单一来源 |
| [18.48.16 Presentation UI 系统的冻结设计（2026-08-04）](rwmt/batches/24-presentation-system-design.md) | 既有 UI 框架/bundle/prefab 盘点与迁移裁剪；未交付节点隐藏而非置灰；屏幕拓扑与两场景生命周期；UI 无状态、文案与 port 同源；存档列表经 typed port；`SessionState` 全 8 态可见反馈 |
| [18.49 client applied checkpoint store 改为进程内存储（改造计划，2026-08-16）](rwmt/batches/25-client-checkpoint-store-in-memory.md) | 每 tick 的 WriteThrough+Flush(true)+Replace 保护的是无路径消费的场景（唯一读者是同进程 live rebind，崩溃后走 Fresh 不读，`ClientReconnect` 生产从未构造）；换 persistent-root 持有的内存 store，CAS/DiscardForeign 语义不变，删文件 store 与 codec，测试与 §18.7 同步；RWMT 对齐表零磁盘 I/O 收口 |

### 当前状态入口

- 最新裁决与未关闭 gate：[18.44-18.46](rwmt/batches/19-native-layout-migration-and-release-closure.md)
- 下一批的冻结设计（待审阅，未实现）：[18.47](rwmt/batches/20-session-activation-owner-design.md)。该节每条判断均须有
  RWMT `4a3be276` 对应物；无对应物的做法必须登记为显式偏离并说明代价。待确认取舍见 18.47.15。
- 最新裁决（2026-08-04）：[18.48](rwmt/batches/22-ui-session-entry-design.md) 重新裁决了 18.47 的四条冻结条款
  （18.47.5 偏离的清偿时点、18.47.7 的 UI/加载关系、18.47.13 的 UI 目录禁令、18.47.15 的 Release UI gate），并把
  UI Host/Join 纳入产品入口，**Host 与 Join 同批交付**；join 侧改造见
  [18.48.15](rwmt/batches/23-client-join-and-host-listener-design.md)。
  **引用 18.47 这四条时须以 18.48 为准。** 待确认取舍见 18.48.14。
