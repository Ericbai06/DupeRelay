# ONI ONLINE 1.10.1 Release 发布记录

已有 [Steam Workshop 条目 3768243603](https://steamcommunity.com/sharedfiles/filedetails/?id=3768243603) 已更新为 **ONI ONLINE 1.10.1 Release**。Steam 于 **2026-09-30 06:58:30 UTC**（洛杉矶时间 9 月 29 日 23:58:30）接受更新；随后不使用缓存的完整详情查询确认标题、描述与可见性。Steam 下载成功后，实际安装的七个文件再次逐项通过大小与 SHA-256 核对。条目保留原来的 **Private** 可见性。

## 代码与版本

模组版本为 `1.10.1`，程序集版本为 `1.10.1.0`，网络协议为 `13`，目标游戏 build 为 `U59-744825-S`。游戏内名称为 ONI ONLINE，内部标识与 DLL 名仍为 `ONI_Together`。

Release 的日志调整集中在 `ProductionLog`、`RuntimeTelemetry` 与 LAN/Steam 传输入口：

- 通过 `DEBUG` 编译条件排除开发性能汇总、逐包诊断、阶段与 contributor 计数，并排除这些调用表达式中的参数求值。
- 保留会话关键事件、警告和故障记录；错误带 `[ERROR]` 标记，经既有 warning 接收器输出。
- 重复网络异常按固定调用点限频为每五秒最多输出一次，记录累计次数 `occurrences` 与上次输出后的省略次数 `suppressed`。消息只在实际输出时格式化，新会话重置计数。
- 保留供 peer pacing 使用的平均帧耗时采样，继续逐分片更新界面的真实下载进度。

本次正式包同时包含此前已完成的共享暂停、暂停后重连、加载阶段与进度、队友光标和操作提示、中文界面、同步分配优化与主机推进时间余量修复。Release 仍有必要的时间采样；提前计算的部分时间戳不属于条件调用剥离范围。

## 冻结构建与检查

| 标识 | 值 |
| --- | --- |
| 冻结源文件 Git tree | `69688abeb2ac4c93bd4fa162c00cc610415dbfae` |
| 构建 manifest SHA-256 | `291c87665a0cfdfb1a2a5fe5d0dec771e7cf090d938e4f86566edf079bb02dd7` |
| Release DLL SHA-256 | `945884302a1cc49cc5805a9ea39a715cf8ad47e9378cb1f8809f9a40c72323bb` |
| 程序集审计 | 通过，版本 `1.10.1.0`，协议 `13`，禁止的 Release 符号为空 |
| C# 离线测试 | **252/252 通过**，含两种编译配置的日志及网络回归检查 |
| Python 检查 | **506 项测试、304 项子测试通过** |
| 编译 | **0 错误**，4 条既有 `MSB3277` 引用版本冲突警告 |

独立复核重新计算了源码归档的 946 个文件对应的 Git blob 与整个 Git tree；源码、manifest、实际 DLL 和审计结果的绑定一致。程序集含 13 项嵌入资源，其中包括 Windows、macOS、Linux 的六个光标及网络状态 asset bundle。

实际 Workshop 内容目录为七个文件：`ONI_Together.dll`、`mod.yaml`、`mod_info.yaml`、`LICENSE.md`、`THIRD_PARTY_NOTICES.md`、`translations/de.po`、`translations/de.mo`。每个文件的大小与 SHA-256 均与冻结 manifest 相符。独立的 PDB、测试工具与开发桥接代码未进入该包。

发布时的源文件与构建证据保留在发布机器的冻结工作区。

## Steam 接受证据

可随仓库查看的结果及逐文件摘要见 [发布证据摘要](release-1.10.1-2026-09-30.json)。下文文件名相对于发布机器的冻结工作区。

上传回执（`retry-with-existing-preview/upload-receipt.json`） 的实际回调返回 `result=1`、`returnedItemId=3768243603`、`needsLegalAgreement=false`。

上传后的完整查询（`retry-with-existing-preview/workshop-after.json`） 返回 `cached=false`、标题 `ONI ONLINE 1.10.1`、可见性 `Private`、消费应用 `457140`、创建工具 `636750`，所有权与登录账号匹配。返回的 2,775 字节描述与冻结说明逐字节一致。

首次提交在上传预览图时收到超时回执。服务器已接收内容 manifest `3174415676663765293`，但标题仍为旧版。保留原有封面后重试成功，Steam 自身日志记录复用同一个内容 manifest 并完成更新。首次回执与重试原因均保留在发布工作区，重复提交标记分别归属于各次尝试。

Steam 的 `DownloadItemResult_t` 回调返回 `result=1`、应用 `457140`、条目 `3768243603`；成功回调之后才读取安装信息与文件。最终下载检查（`workshop-download-final-verification.json`）确认七文件精确清单、每项大小与 SHA-256 全部匹配，读取前后状态均为已安装且无待更新标记，安装时间戳 `1790751510` 对应本次发布。核对过程中将一个时间戳早于本次发布的旧版客户端缓存文件移到备份目录，保留首份严格清单失败记录与恢复说明（`workshop-cache-recovery.json`），再由新的下载回调与精确清单检查取得最终结果。

## 测试机器与实机证据

两台 macOS 测试机均安装了同一份七文件 Release 包，并完成全部大小及 SHA-256 核对。安装时游戏进程已停止，旧目录已完整备份。安装记录为 `runtime-smoke/local-release-install.json` 和 `runtime-smoke/macmini-release-install.json`。

此前两台 macOS 的 Debug LAN 实机测试已验证加入、同进程重连、共享暂停/恢复和游戏操作；性能第二轮比较的 241 个对齐状态记录一致。具体身份与结果见 [暂停和重连记录](validation-pause-presence-2026-09-29.md) 与 [第二轮性能报告](performance-round2-2026-09-29.md)。

本次新版 Release 的界面验收受到 macOS 捕获错误 `SCStreamErrorDomain -3811` 阻碍，没有取得新版菜单或联机操作验收结果。Steam 远程联机、Windows/Linux、更多玩家与长时间运行仍需对应的实机证据。已上传、包内容一致、已部署与实机游戏行为分别记录。

冻结工作区的 `final-verification.json` 汇总了最终检查结果。
