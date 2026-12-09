# 修复静态验收单（fix-review）

对应 [review-final](./review-final.md) 的已修条目与 [fix-handoff](./fix-handoff.md) 的交接记录。复核由各条目的**原发现者**完成（同一批子代理，未新建代理），只读工作树、逐条回到当前文件核对行号；证据在各人的 `.review-tmp/fixcheck/*.md`，汇总数据在 `.review-tmp/fixstatus.json`（均未入库）。

## 总账

| 结果 | 数量 | 说明 |
| --- | --- | --- |
| 通过 | 48 | 含带残留、带测试缺口、带真机项的静态通过 |
| 通过但待真机 | 4 | 逻辑成立，结论要等设备 |
| 仅待真机 | 2 | 静态正确、无法在仓库内判定 |
| 部分通过 | 2 | 文档类，主项已改、残留未清 |
| **不通过** | **5** | 见第一节，需退回重修 |

## 一、不通过（5 条，按优先级）

### 1. P2-3 画面延迟只做了一半（P2）

- 舞台与音符已消费 `VisualLatencyMs`，但 `_views.Draw(_timeline)`、`MusicSeek(_timeline)` 仍走音频时间，2DMV 背景与 HUD 相对舞台差一个视觉延迟。
- 最小修法：把视图侧也切到 view 时间（与 P2-B 拆分后的 `viewEngine` 同源），或让 `Draw/MusicSeek` 接收 view 时间；无测试。

### 2. P3-11 静态槽回滚只覆盖同步失败

- `RestoreIfPending` + `PlayService.cs:313-318` 只在 `transitionAccepted == false` 时回滚；库内开局经 `LegacyPlayPorts.cs:95-96` → `WhenCovered`（`LibraryLoadingOverlay.cs:297-319`）协程晚一帧才 `RequestScene`，`Enter` 返回时已置 true，之后场景启动失败或协程中断不回滚，boot 仍在静态槽，`NextSekaiBoot` 仍无 `Clear`。
- 最小修法：给 `NextSekaiBoot` 加作废入口，并在协程取消/场景切换失败处调用；或把 `transitionAccepted` 的置位延到场景真正启动。

### 3. P3-44 截图脚本未改

- `Tools/capture-screens.ps1:268-272` 仍给每个 `-Result` 追加 timing 截图；`ScreenshotDriver.cs:401` 的 `yield break` 既不产 PNG/`ShotReport`，又跳过 `:452-458` 的清理。
- 最小修法：脚本侧按 `HasTimingPage` 过滤；若保留 driver 早退，必须在早退前走清理。

### 4. P3-24 缩略图缓存未纳入上限

- `.img` 有 128 MiB + LRU，`SonolusThumbnails/*.thumb` 无上限也未计入；删 `.img` 后 `.thumb` 成孤儿；`Trim` 只在新下载后触发；无测试。
- 最小修法：缩略图并入同一配额与 LRU（或级联删除），并在启动/定时也跑 Trim。

### 5. P3-56 文档仍有三处过时

- `docs/what-is-this.md:13`、`docs/architecture/modules.md:41` 仍写 3 个场景；`modules.md:38` 仍写 3 个程序集。`build-and-run.md` 与 `AGENTS.md` 已改。

## 二、通过但带重要残留

| 条目 | 残留 |
| --- | --- |
| P2-A 重试 GC | 收集时 `_hitEffects._runtime` 仍引用上一局，最多多留 1 个；每次重试全量压缩 GC 有卡顿；无测试 |
| P2-C / #68 旋转锁与音量 | `Lock(false)` 改成 `Release`，单所有者语义需注意；无测试；方向与音量待真机 |
| P2-B 判定偏移时钟 | 已分离，新增 Core 测试；preview seek 的那一帧不含 `ViewOffset`（P3） |
| P2-4 练习长条特效 | 根因消除；变速时正按住的长条光效/循环音被清掉且不重建；无测试 |
| P2-5 练习区间 | 两引擎保留 App 的完整音频边界；回归用例未覆盖新的早退分支 |
| P2-D 哈希补下载 | 补验结果只写内存不落盘；每次会话对整段音乐做 SHA-1；可选封面保留会反复提示重新下载 |
| P2-11 缓存命名 | 同 `(URL, hash)` 换字节仍命中旧缓存；签名 URL 会碎片化；`PathOf` 每次有 SHA256 开销 |
| P2-15 iOS 驻留 | 只有成功导入才清；`File.Delete` 抛异常会跳过 acknowledge（下次重导）；无测试 |
| P2-6 RuntimeOnly | `PlayableBy` 丢弃 EnginePlay 中确有定义的 `StaticStage/_InputManager/SlideManager`（id 7/8/85），8 个 fixture 都不含，无用例 |
| P3-14 FrictionFlick | 只修了 `FrictionFlickNote`；`FlickNote.cs:37` 仍 `??=`，NextRUSH tail flick 首次在关 GC 局内分配 |
| P3-35 iOS strdup | 所有权已正确，但同一 hunk 删掉了 iOS 48k/`preferredSampleRate` 兜底（当前 `AudioManager=48000` 时等价） |
| P3-42 WKDownload | 块签名加 `cancelled`、completionHandler 恰好消费一次；3 s 元数据超时会丢已缓存的 Ranked 判定 |
| P3-43 iOS 音频 | 只修了“查询失败冒充 48 kHz”；会话类别与静音键未修，待真机 |
| P3-50 / P3-54 文档 | ADR 9:16 竖屏残留；README 首屏 26 MB 未处理 |
| P3-27 空闲降帧 | 长帧不再吃预算；规则落在未受测的 `Update` 层，`Evaluate` 仍未截断，`FramerateUtilityTests:86` 还断言“单帧 3.5 s 降帧” |

## 三、复核中新发现（不在原清单里）

- `ReleaseSigningPostBuildStep.cs:216` 报错仍拼 `"apksigner " + arguments[2]`，zipalign 失败会显示成 `apksigner 16 failed`，指向错工具。
- 校准窗放宽到 0.9 s，但 `TimingPreviewLane.cs:542` 仍按 0.125 s 剔除过线音符：0.125–0.9 s 的空轨道点击计入统计、marker 落在掩膜外。建议剔除阈值改用 `CALIBRATION_MATCH_SECONDS` 并把过线 progress 夹到 1（**不要**用“可见才计入”，会退回 P2-14）。
- M6 日志 `catch` 带 `when(IsStorageError)`，非存储异常仍可能逃出；`OpenSink` 内 `TrimRounds` 抛错会被误判成写盘故障。
- iOS 导入失败改成 cancel + 删 zip 后，“重开服务器用本地包重试”变成“重下整包”（P3 行为变化）。
- `P3-1` 的修复点在 `SonolusPlayRuntime.cs:422-426`（`ResetToPrepared`），不是 `Evaluate.cs`。

## 四、交接里尚未处理的 28 条

`#2～7`、`#9～10`、`#13`、`#17`、`#19～21`、`#23`、`#30～33`、`#36`、`#39～40`、`#45～49`、`#59`、`#63`，以及 `#60` 的两项（文件级 `frameCount` 白名单、sus 同刻排序说明）。编号与位置见 [review-final](./review-final.md) 的 P3 表。

## 五、真机验收清单（攒一次一起验）

- 旋转锁与局内音量：`P2-C/#68`、`P3-61`（Android `LOCKED(14)` 与恢复、iOS 分支）。
- 双时钟手感：`P2-B`、`P2-3`（正负偏移下的舞台/音符/2DMV/HUD 是否同步）。
- 完美模式连续重试：`P2-A`（卡顿与内存，长谱多次）。
- 校准：`P2-14`（蓝牙 150–500 ms、重开面板、半拍边界）。
- iOS 下载：`P2-15`、`P3-42`（取消、超时、备份排除、失败重下）。
- iOS 音频：`P3-43`（会话类别与静音键）。
- 跨平台出包：`P2-16`、`P3-64`（平台标记迁移期首包、签名后 `zipalign -c -P 16`）。
- 存储故障：`P1-2/P2-13`（磁盘满时判定与计分不丢）。
- 剪辑练习：`P2-5`（含长尾静音的曲包、反复重开是否有出口）。
- 高刷降帧：`P3-27`（120 Hz 冷启动与返回曲库）。

## 六、测试缺口汇总

平台标记迁移、原子替换（`AtomicFile`）、`ProjectSettings` 还原、`zipalign` 门禁、静态槽回滚、打印事件流、跨 seek 接触、缩略图缓存、`FramerateUtility` 新规则、Dan 侧哈希确认、预览面板生命周期——这些修复都**没有**对应的 EditMode/PlayMode 用例；只有 P1-1、P2-B、P2-7、P2-10、P2-14、P2-2、P1-2/P2-13、P3-26 等少数补了测试。

## 七、仓库卫生

- `docs/INDEX.md:89` 与 `docs/plans/README.md:13` 已链 `review-1.md`，但 `docs/plans/review-2026-12-06/` 整个目录仍是未跟踪；提交时要么带上整目录，要么撤掉这两条链接，否则干净检出的链接检查会断。
