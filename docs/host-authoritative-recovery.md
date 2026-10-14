# Host 权威修正：实现与验收状态

当前实现提供分块封存、认证后的分块传输、客户端 tick 屏障、修正后的完整 hash 复验，以及热量观测和长期运行指标。**四阶段目标尚未完成，原生局部写回未启用，不能据此发布为可自动修正失步的版本。** 原生端口拒绝修正时仍使用已有完整快照恢复。

下文的验证记录对应分块恢复功能提交时的 Protocol 14 源码。

## 阶段与实际能力

| 阶段 | 已实现 | 尚需完成 |
| --- | --- | --- |
| 第一阶段 | 32 × 32 网格分块 hash；维度和边缘尺寸纳入编码；封存绑定 generation、tick、sequence、phase；失配日志记录分块 | 长时间双机数据；网格、热量与行为偏差比例及扩散速度 |
| 第二阶段 | Host 最近 8 份 PostExecution 网格快照，Client 1 份；认证请求与响应；等待 T；校验 patch 集合与 hash；读回整个网格；完整正式 hash 复验后才提交 T；超时及过期回退 | 经过验证的原生完整状态写回；真实 SimDLL 故障注入和下一帧不反弹证据 |
| 第三阶段 | 热量对象按 NetId/Revision 观测；序列化后恢复 Host 缓存；LiteNet 地址变更支持；原会话恢复资格合同 | native 能量与结构热交换状态恢复；完整行为域；保留和重绑定原 runtime；去掉 Host 加入重载 |
| 第四阶段 | 可复现 IL 调用图风险清单；连续运行事件格式与每小时修正/重同步统计 | 风险逐项确认、改写及回归；连续 8 小时实际运行验收 |

正常网格封存仍遵循现有 `StateHashCadence`，每 30 tick 一次。原 `native.physical-grid/v1` 的 field-major hash 保留；新分块编码独立保存每格 15 字节原始位：元素 u16、质量 f32、温度 f32、病菌 u8、病菌数量 i32。223,744 格的 8 份 payload 共 26,849,280 字节，另有对象、摘要和临时分配。性能基准使用托管复制替代原生指针捕获，不能当作游戏帧耗时。

TickCompletion 增加 contributor 与 chunk seal，网络协议升级到 14；旧协议不能解读新帧。分块身份、数量、长度、重复索引、canonical contributor 顺序、合并摘要和尾随字节都受验证。局部写回默认 `UnsupportedNativeGridCorrectionPort`，明确说明拒绝原因。测试注入的精确端口仅证明协调流程，不能证明 SimDLL 写回成立。

## 原生写回的技术前提

本机 SimDLL SHA-256 为 `d332d15417d4c6c32786682aa9b020dd43fde1839b19b5bcc985160a4fea5145`。已对当前安装二进制重新核对 Replace 分支：普通物质路径直接以 `movss` 写入温度与质量，并非通过能量换算生成温度。但它排队执行、触发 substance-change 事件并清除 secondary disease，仍不能当作立即边界修正。

`Grid` 是有一帧延迟的 dense readback；在 `FrameSync.ready` 成立时，worker 可能已完成下一 native frame。`SimData` 存在两份 CellSOA，每份有 11 个 vector；15 字节公开网格只覆盖五类字段。其余包含 properties、radiation、strength、insulation、flow 和 secondary disease。将 T 的读回覆盖进更晚 worker，或者只覆盖五个数组，都不能证明下一 tick 的状态正确。

`CanonicalNativeFrameBoundaryMac.ExecuteAtReadyBoundary` 现在可以在 ready mutex 内执行回调，异常时释放锁，并保留游戏自己的 buffer 交换和 ready/notify 管理。这个接口建立了真实互斥边界；它不证明 canonical tick 与 native frame 的映射，也不赋予任意指针写入权限。

下一项原生验收须在独立测试世界记录同一 tick 的 PostExecution、ready worker 和 PrepareGameData：native 提交/处理计数、两份 CellSOA/GameData 指针及完整相关状态。确认映射之后，分别注入气体、液体、固体、零质量、非零病菌、元素变更和跨块的单 ULP 差异；要求对应边界逐位恢复、下一帧不反弹，随后至少 30 tick 的热量、事件、生命周期和行为状态通过检查。

## 热量、快照与恢复

热量观测只读 `InternalTemperature` 和已验证指针范围内的 elementChunks。`Temperature` getter 会写托管 `deltaKJ`，因此不能用于只读 hash。跨端编码使用稳定 NetId/Revision；本地 SimHandle 仅定位 readback，不进入摘要。未知身份计数和 unavailable 原因明确编码。该域目前属于 observation，不进入严格 combined digest；没有行为完整性证明时不能凭它放行恢复。

`SimTemperatureTransfer.OnSetTemperature` 会写托管缓存、排队 SetElementChunkData，并写读回温度，但未恢复 worker 能量累积值、deltaKJ 和结构热交换句柄。因此热量局部修正同样保持完整快照回退。

健康会话的快照保存现在仍写入原生刷新后的存档值，并在 SerializeData Finalizer 中恢复原活动世界的温度、units、病菌缓存和托管 deltaKJ；快照范围保护所有 live PrimaryElement，普通本地保存保留原 admitted-building 范围。异常大质量会在序列化回调前拒绝捕获，防止质量校正产生无法靠还原字段撤回的原生事件。此项有真实序列化模板夹具和异常/嵌套验证，尚缺实机完整快照往返证据。

`SameSessionResumeEligibility` 验证认证身份、新连接代际、generation、精确执行边界、journal prefix、保留尾部、待执行命令、未决 proposal 及完整状态覆盖证据。这只是必要条件合同，尚未接入新的 runtime 保留/激活路径。现有状态机进入时间仍有实例内 ConditionalWeakTable 与 lazy stamp；aggregate hash 相同没有完整覆盖这些状态。因此 Host 加入重载和现有 Ready 校验仍保留。

## 验证与运行证据

项目检查命令：

```sh
ONI_VERIFY_LOG_DIR=/tmp/oni-authoritative-verification scripts/verify.sh
dotnet build ONI_Together/ONI_Together.csproj -c Release -p:DoNotBuildAsMod=true
dotnet run --no-build --project ONI_Together.HeadlessTests/ONI_Together.HeadlessTests.csproj -c Debug -- physical-grid-benchmark
dotnet run --project scripts/determinism-inventory/DeterminismInventory.csproj -- --self-test
```

详细结果见 [离线验证记录](host-authoritative-recovery-validation.json)。验证使用禁用自动部署的构建。双机故障注入和 8 小时连续运行留待实机验收。

结构化 `[grid-recovery]` 日志区分 correction-attempt、完整 hash 通过后的 correction-success、correction-failure 和实际启动的 full-resync。PostExecution heartbeat 提供 tick 推进证据。采集与统计契约见 `../scripts/RECOVERY_METRICS.md`。缺少连续窗口或推进证据时，不能把没有日志理解为每小时零修正。

静态清单复现命令和局限见 `../scripts/determinism-inventory/README.md`。原始 IL 的候选尚需结合已安装的 Harmony 补丁逐项归类；广泛的渲染可达图不是已确认失步源。参考：[State Synchronization](https://www.gafferongames.com/post/state_synchronization/)、[LiteNetLib NetManager](https://github.com/RevenantX/LiteNetLib/blob/master/LiteNetLib/NetManager.cs)。
