# ONI Together 同步测试

这个上下文描述 Mod 同步入口、执行证据和覆盖清单之间的关系。它用于区分“声明已覆盖”和“实际执行过”。

## Language

**同步入口（Sync Entry）**:
可能发送、接收、转发或应用联机状态的独立入口。稳定身份不依赖源码行号。
_Avoid_: 同步点、hook 数量

**执行声明（Execution Claim）**:
某次测试声明执行过一个同步入口。同一入口可被多个测试重复声明，因此声明数不能代表已覆盖入口数。
_Avoid_: mapped entry

**已映射入口（Mapped Entry）**:
至少绑定一个执行级测试的唯一同步入口。映射本身不等同于测试已经产生有效证据。
_Avoid_: claim、receipt 数

**执行证据（Execution Evidence）**:
由一次真实测试运行产生、并绑定当前目录和二进制身份的入口观察记录。
_Avoid_: 源码搜索结果、类名引用、静态计数

**可写覆盖清单（Coverage-ready Manifest）**:
所有同步入口均已映射，且对应执行证据满足所属运行层约束的覆盖清单。部分迁移结果不属于可写覆盖清单。
_Avoid_: partial export、coverage draft

## RWMT 对齐语言

**提案（Intent）**:
一个玩家、UI 或本地 native 调用提出的未授权领域动作。它还没有 command sequence、scheduled tick 或权威执行资格。
_Avoid_: packet、已同步动作

**权威命令（Authoritative Command）**:
host 接受后安排到确定模拟 tick 的不可变领域动作。它由稳定 kind、target、payload 和 source identity 标识。
_Avoid_: 原始 transport packet、host state update

**命令执行描述符（Command Execution Descriptor）**:
冻结的 authority command handler 身份、执行 schema 和 binding fingerprint。它描述已排程命令如何进入
唯一 typed executor，不描述 Harmony 的方法或 native target。
_Avoid_: `MethodInfo`、Harmony descriptor、proposal route

**Journal 前缀承诺（Journal Prefix Commitment）**:
authority 已发布的有序 frame-byte 前缀及其 digest。它证明顺序和内容，不证明任何 peer 已完成游戏执行。
_Avoid_: receipt、delivery ACK

**语义执行回执（Applied Simulation Receipt）**:
一个 simulator 已在规定 tick phase 执行到的命令前缀和 state hash。它只能在目标解析、执行和状态校验成功后推进。
_Avoid_: queue accepted、packet received

**尾部责任游标（Tail Accepted Cursor）**:
peer 的内部无回调 outbox 已接管 journal frame 的事实。它用于 host replay bookkeeping，不能替代语义执行回执。
_Avoid_: Ready proof、network delivery

**全局切点（Global Cut）**:
一个 canonical generation 的唯一命令前缀边界。snapshot 包含切点及之前的状态，journal 从切点之后的 authority frame 开始。
_Avoid_: per-client repair snapshot

**已发布会话工件（Published Session Artifact）**:
post-reload semantic seal 后可读取的 cut identity、native save 和精确历史证据。它不是新协议命令日志、
语义执行回执或默认 session seed。
_Avoid_: Protocol-13 journal、receipt、legacy-to-new conversion

**peer authority lease（Peer Authority Lease）**:
host 在一个 canonical generation 内对 logical peer 的会话资格记录，包含当前连接资格、
尾部责任、语义回执和 Ready ownership。
_Avoid_: player id、plain token、live bool、transport connection、重连凭据谱系

**会话随机根（Session Random Root）**:
一个已加载 colony 的稳定随机起点及其持久化 stream state。
_Avoid_: local random seed、world seed、time seed

**移民 offer 快照（Immigration Offer Snapshot）**:
某个 printing pod 当前可交付选项的有序、不可变、host-owned 视图。
_Avoid_: UI preview、排序后的 option 集合、local reshuffle result

**交付计划（Delivery Plan）**:
一次移民选择在原生交付后预期出现的零个或多个领域结果及其 planned lifecycle identity。
_Avoid_: single result identity、temporary wrapper identity

**精确 native ingress（Exact Native Ingress）**:
一个以 declaring type、方法、完整参数与版本指纹定义的 Native interception 点。
_Avoid_: inherited reflection match、method-name-only hook、executor descriptor

**Admission Mode**:
session 客户端 admission 的明确入口语义，只有 `Fresh` 一种：每次 join 都是一次全新 admission。
它由 host 在构造 `ClientAdmission` 时写入，并由客户端 pending handshake 状态交叉校验。
`Reconnect` 分支连同整棵 reconnect 子树已被删除；旧版本 peer 发来的该值会在 decode 时被
`Enum.IsDefined` 拒绝，而不是被放行进一个本版本不再实现的模式。
_Avoid_: 从 lease、旧连接、文件是否存在或日志猜测 admission 模式；把 `Reconnect` 当作仍可达的入口

**Client Restore Plan**:
客户端一次 join 所选择的 source、native 执行路径、checkpoint identity 和 tail target 的不可变计划。
source 只有 `AdmissionSnapshot`，执行路径只有 `ColdNativeSnapshot`：每次 join 都从 admission snapshot 冷启动。
`AppliedCheckpointStore` 与 `LiveNativeRebind` 都只在已删除的 reconnect 分支上可达，已随之移除，
因此不存在"in-process checkpoint 的 live-native rebind"这条路径。
_Avoid_: 把 host 的 `CanonicalCutCoordinator.RestorePlan` 当成客户端计划，或把 session checkpoint 当 native save；
把 live-native rebind 当作仍可选的执行路径

**Checkpoint Store Owner**:
在 production root 中唯一创建并注入 `IClientAppliedCheckpointStore` 的 owner。
它持有一个进程生命周期的内存 store，跨 session/generation 存活，不落盘、不提供 default/no-op 实现。
_Avoid_: 在 session factory 内部临时 new store，或复用 host lease ledger
