# 第二轮修复静态验收（fix-review-2）

对象是接班者第二批修复（工作树 151 个改动文件）。14 位原发现者逐条复核，证据在 `.review-tmp/fixcheck2/*.md`，汇总在 `.review-tmp/fixstatus2.json`。基线为 [fix-review](./fix-review.md)。

## 总账

本轮 33 个条目：**29 通过、3 不通过、1 部分**。加上第一轮的 5 条不通过，两轮后仍未闭环的集中在 4 项。

## 一、仍不通过（按优先级）

### 1. P2-3 画面延迟（未修复）

- `_views?.Draw(_timeline)` / `_views?.MusicSeek(_timeline)` 仍在 `NextSekaiLiveController.cs:623,828`、`PracticeTransport.cs:57-58,109-110`；`NextSekaiViewHost.cs:225` 只透传。本轮只改了类注释与 `HasVisualLatency`。
- 汇总者已独立复核同一结论。修法：`Draw`/`MusicSeek` 收 view 时间（舞台用 `viewEngine`、视图用 `viewEngine − VisualLatency`），并补一条“视图时间 = 舞台时间 − VisualLatency”的用例；`PracticeTransport:208` 一起改。

### 2. P3-45/46 iOS 回调线程（本轮新回归）

- `IosPickWatch :159-160` 用 `RunContinuationsAsynchronously`，`Run`/`PickMobileAsync` 的 `onPicked`/`onError` 可能落到 ThreadPool，而 `PackImport :54-72` 与 `PackScreen` 会在回调里操作 UI。
- 修法：continuation 拉回主线程（`AwaitOnMainThread`/主线程调度），或回调只投递、不直接碰 UI。

### 3. P3-59 附着点“提前松手”用例（静态推断会失败）

- `InteriorPointViewTests.cs:101` 用 `releaseAt: 0.78f`，早于尾键 1.0 s 的早窗 0.875；`ReleaseTail.cs:22-28` 明确提前抬手不判，`LongNoteTail.cs:199-204` 只在窗口内判，条到 1.0 s 才 `CompleteTail`（`LiveHoldCoordinator.cs:281-285`）；而该点 0.875 s 已在 0.958 s 被 `HoldPointNote.cs:100-101` 判 Miss。
- 冲突点：接班者报 `InteriorPointView(7)` 全绿。**必须以实跑为准**：单独重跑 `InteriorPointViewTests`；若真失败，把 release 改到尾窗口内（如 0.95 s）或实现“窗口外松手结束条”。

### 4. P3-9 基线 .gz 未逐字节一致（部分）

- 脚本与 `levelSha1` 已改，但重压 8 个已提交 fixture **8/8 字节不等**（`arc-test` deflate 1792 vs 1801），首次重导出会 churn。
- 修法：提交一次重导出的 fixture，或在文档写明并加“导出字节 == fixture”校验。

## 二、通过但建议顺手处理（P3）

| 条目 | 残留 |
| --- | --- |
| P3-11 异步回滚 | 若“场景不在 build”只打 Error 不抛，`LegacyPlayPorts` 的 catch 不触发，boot 与 `IsStarting` 锁仍留；延迟失败要等 20 s 超时；测试只覆盖 fake surface |
| ack 顺序 | `NativeAcknowledge` 移出所有 try，ack 抛异常会 Task 静默 fault；删除先于 ack，两步间进程死亡会留“原生记录在、文件已删” |
| P3-24 缓存 | 并发 Trim 可能删掉另一个下载刚写未解码的封面；Android `SetLastAccessTimeUtc` 是否生效待真机；两参 Trim 无调用方 |
| P3-30 iOS 选择器 | `PluginBusy` 读插件 `IsBusy`，卡死场景下 5 s 空闲档永不触发，只剩 600 s |
| P3-33/36 音频层 | >2 层的 cue 首次播放仍在局内建层，建议预热 3–4 层 |
| 校准 | `IsPending` 用 view 时钟、`TryMatch` 用 logic 时钟，`ViewLead≠0` 时仍有 0–0.5 s 空轨点击带；`live-settings.md:83` 未随 clamp 更新 |
| P3-2 Close | `Close()` 在 `StepFrame` 的 try/catch 之外，订阅方抛异常会冲出 `Update()` |
| P3-39 签名测试 | 用例在 `#if UNITY_ANDROID` 内，CI 是 ubuntu 不编译，**CI 绿不等于对齐验证过**；Windows 路径在 Unix 会失败；找不到 zipalign 时 Ignore |

## 三、提交完整性

- `docs/plans/review-2026-12-06/` 整目录未跟踪；`docs/INDEX.md:89` 与 `plans/README.md:13` 已链它。
- `Assets/Tests/EditMode/App/TimingPreviewTests.cs`（`testing.md:91` 引用）也未跟踪。
- 提交时连新文件一起 `git add`，否则干净检出断链、缺用例。

## 四、真机清单（未变）

旋转锁与局内音量、双时钟手感、完美模式连续重试、校准（含 0.9 s 窗的误触率）、iOS 下载与音频会话、跨平台出包与签名对齐、存储故障日志、剪辑练习、高刷降帧、AudioSourceGain 禁用时音频线程、无视图舞台绘制顺序。
