# 第三轮修复静态验收（fix-review-3）

对象是接班者第三批修复。8 位原发现者复核；证据 `.review-tmp/fixcheck3/*.md`，汇总 `.review-tmp/fixstatus3.json`。

## 结论

**11 个条目：10 通过、1 部分。** 前两轮遗留的四条里三条闭环（P2-3、P3-9、P3-59 由不通过改判通过），只剩 P3-11 的帘释放没做完。

| 条目 | 结果 |
| --- | --- |
| P2-3 画面延迟 | **通过**（视图与舞台同用 `ViewTimelineSeconds`，±120 ms 逐帧 60 帧断言） |
| P3-9 基线 .gz | **通过**（内容一致口径，`--check`/`-VerifyFixtures` 实跑 8 levels / 0 problem） |
| P3-45/46 iOS 回调线程 | **通过（静态）**（显式 `SwitchToMainThread`；但“同步上下文自动回主线程”的解释不成立，注释要改） |
| P3-59 附着点提前松手 | **通过**（撤回上轮不通过：`HOLD_GRACE 3 帧`与 `Last` 状态记接触，0.70 s Miss / 0.78 s Perfect 两例成立） |
| P3-11 静态槽/帘 | **部分**（槽与锁闭环，但库内主路径仍要等 20 s 帘超时） |
| ack 顺序 | 通过（先 ack 再删，失败记日志；设备路径待真机） |
| P3-24 缓存 | 通过（静态锁串行化、两参 Trim 已删；Android atime 待真机） |
| 校准时钟 | 通过（`IsPending` 与 `TryMatch` 同用判定钟；`live-settings.md:83` 已改） |
| P3-33/36 音频层 | 通过（`PREWARM_LAYERS=4`，4 层内首播走预热 state） |
| P3-2 Close | 通过（包进 try/catch，`done\|\|stuck` 兜底） |
| P3-39 签名测试 | 通过（`ToolName` 自切分隔符、用例覆盖两种、文档写清 CI 不等于验证） |

## 一、仍未闭环：P3-11 的帘释放

- 已修：`Application.CanStreamedLevelBeLoaded` 预检让缺场景在同步路径抛、延迟路径走 `onAbandoned`；`AbandonStageHandoff` 撤 boot、还原 recorder、释放 audio、解锁。
- 没修：库内开局握着 `LibraryLoadingOverlay`，`WhenCovered` 经协程晚一帧，`PlayService` 已返回 `Started`；`onAbandoned` 不 `Release` 帘，`LibraryPresenter` 的 Started 分支也不 `HideLoading`，玩家仍等 `ReleaseAfterTimeout` 的 20 s（`LibraryLoadingOverlay.cs:438-445`）。
- 建议：把预检移到 `EnterNextSekaiEngine` 开头（`WhenCovered` 之前），或在 `onAbandoned` 里 `LiveEntryCurtain.Release()`。另 `NEXT_SEKAI_SCENE` 与 `SceneManager.GetSceneName` 是两份字面量，改名会漂移。

## 二、通过项里值得再收的 P3

- **2DMV 启动时刻**：用 `_musicStartMs`（`timeline = fileStart − AudioAdvance`）而非原生 `_preparedMusicStartMs`，视频提前量变成 `V − AudioAdvance`（负值被钳 0），`AudioLatency≠0` 时 2DMV 会多一段偏差；真机看。
- **校准下界**：`IsPending` 没有下界，流速 >≈9.4（`offsetTime < 0.9 s`）时早点可计入但音符未出现、marker 不显示；新用例只测过线后、只单测 `IsPending`。
- **P3-24**：锁在调用方而非缓存内；Android `SetLastAccessTimeUtc` 待真机；Trim 触发点仍只有“画面首次构建 + 每次下载”；串行化无专门测试。
- **ack**：ack 失败仍会继续删文件，留下“原生记录在、zip 已删”，Android 每次打开都报；建议失败时跳过删除或 `NativeCancel`。
- **P3-45/46 注释**：`RunContinuationsAsynchronously` 会把续体排到默认调度器，`TaskAwaiter.UnsafeOnCompleted` 不捕获同步上下文；代码注释里“自动回主线程”的说法要改，否则显式保险会被当冗余删掉。
- **P3-33/36**：预热只保证池里一个 4 层 state，被占用或 >4 层仍会局内建层；无测试钉住 `PREWARM_LAYERS`。
- **P3-30**：按设计不改（无法区分云端复制与真卡死），保留 600 s 截止。

## 三、提交与验证

- `docs/plans/review-2026-12-06/` 与 `Assets/Tests/EditMode/App/TimingPreviewTests.cs` 仍未跟踪，提交时要 `git add`。
- `ApkJarSignatureOrderTests` 的 zipalign 组只在 Android 目标编译；CI 绿不等于对齐验证，需看到 `Passed` 而非 `Ignored`。
- 真机清单不变：旋转锁/音量、双时钟手感与 2DMV、重试 GC、校准误触率、iOS 下载与音频会话、跨平台出包与 16 KB 页、存储故障日志、剪辑练习、高刷降帧、无视图舞台绘制顺序。
