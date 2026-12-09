# 第四轮修复验收（收尾）

对象是接班者第四批（收尾）修复。5 位原发现者复核，证据 `.review-tmp/fixcheck4/*.md`。

## 结论：6/6 通过

| 条目 | 结果 | 关键点 |
| --- | --- | --- |
| P3-11 帘与静态槽 | 通过（静态） | 预检移到 `WhenCovered` 之前，缺场景同步抛、`finally` 回滚、`LibraryPresenter` 关帘；延迟 catch 先 `onAbandoned` 再 `LiveEntryCurtain.Release()`；`IsInBuild` 取代字面量 |
| 2DMV 启动 | 通过 | 与 `_preparedMusicStartMs` 比，与原生 `StartViewPlaybackIfDue` 同构；不再受 `AudioAdvance` 影响 |
| `IsPending` 下界 | 通过 | 新增 `IsShown`，Tap 命中后要音符已进画面且在遮挡之前；`PlaceNotes` 复用同一函数；临界流速约 10 |
| ack 失败 | 通过（待 Android 出包） | `Settle(ack) \|\| Settle(cancel)` 成功才删 zip，两步都败则保留由 receipt 幂等重导 |
| P3-24 锁 | 通过（atime 待真机） | 锁移进 `SonolusCoverCache.Trim`，`RemoteCovers.TrimCache` 纯转发 |
| P3-45/46 线程 | 通过（静态） | 显式 `SwitchToMainThread` 保留；机制澄清：`UnsafeOnCompleted` 仍捕获同步上下文，上一轮“必然落 ThreadPool”作废 |

## 累计状态

三轮修复（第一轮 61 项、第二轮 33 项、第三轮 11 项、第四轮 6 项，含跨轮重复）已全部闭环；`P3-30` 为设计取舍（无法区分云端复制与真卡死，保留 600 s 截止），不计缺陷。

## 仍待真机/出包

- Android 出包：ack/cancel 这段只在移动端宏内，编辑器覆盖不到，需确认能编译。
- `ApkJarSignatureOrderTests` 的 zipalign 组只在 Android 目标编译，CI 绿不等于对齐验证，需看到 `Passed` 而非 `Ignored`。
- 设备：旋转锁与局内音量、双时钟与 2DMV 同步、完美模式连续重试、校准（含临界流速 10）、iOS 下载与音频会话、跨平台出包与 16 KB 页、存储故障日志、剪辑练习、高刷降帧、无视图舞台绘制顺序、Android `atime`。

## 提交清单

- 带 `docs/plans/review-2026-12-06/` 整目录（未跟踪）。
- 带 `Assets/Tests/EditMode/App/TimingPreviewTests.cs`（未跟踪）。
- 提交前跑 `verify-structure.ps1 -CheckAssemblies -RequireNoEmptyDirectories`、`verify-coding-standards.ps1`、`verify-resource-paths.ps1`。
