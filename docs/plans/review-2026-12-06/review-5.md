# OpenSekai Atlas 代码审查复核（review-5）

本轮复核 [review-4](./review-4.md) 第二节的五条分歧，对照 `505dcb4d` 的实现、项目内置引擎和锁定版本的上游源码。条目编号沿用 [review-2](./review-2.md) 与 [review-3](./review-3.md)。

| 条目 | 本轮裁定 | 处理 |
| --- | --- | --- |
| M2 P2-3 · 练习区间二次裁剪 | **P2** | 撤回零分入档。保留可通过预检、进场后反复重开的剪辑场景。 |
| M1 P3-7 · 索引 0 同时作哨兵 | **撤回** | 上游导出把 `Initialization` 排在实体 0，两种音符链接按各自的规则处理。 |
| M5 P3-2 · 旧内置浏览残留 | **P3** | 更正位置。保留 `ServerScreen` 的过时注释和无人调用的 revision 逻辑。 |
| M6 P2-2 · 日志写盘故障 | **升为 P1** | 默认判定日志的写盘异常可丢判定和分数。开流失败反复重试是同项中的 P2 表现。 |
| M8 P3-7 · iOS 音频诊断 | **P3** | 保留原生值和回退值混报。静音键行为列为待真机确认，单独不计级。 |

## 1. M2 P2-3 · 练习区间二次裁剪

**同意撤回「零分入档」。原条目保留 P2，影响改为部分剪辑无法开始并反复重开。**

- `LibraryPresenter.cs:586–594` 是生产代码里唯一创建可记录成绩的练习入口，调用 `LibraryModes.FullSong()`。`LibraryModes.cs:108–124` 将它设为 `double.MinValue` 到 `null`，剪辑和选取片段均为 `RecordResult=false`。正常有限的 Live 范围有至少起始缓冲和结算缓冲，全曲不会因为这次求交而成为空区间。即使剪辑退出，`NextSekaiLiveController.cs:1059–1077` 也会在记录历史前返回。review-3 把布尔分支的存在当成了生产可达性，故更正。
- 剪辑有独立的生产入口。`ClipsScreen.cs:582–602,669–686` 允许按时间填写剪辑，已知时长来自曲包记录或音频全长。`PlayService.cs:175–179,386–398` 的 Next SEKAI 预检同样用音频全长。进场后，`NextSekaiLiveController.cs:425–443` 如能读出可听范围就用它计算时间轴。`LiveTimelineSpan.cs:88–96` 据可听结束和最后判定计算结算时间，`NextSekaiLiveController.Practice.cs:25–45` 用该时间裁剪剪辑。
- 定向验证使用音频全长 100 秒、80 秒后静音、最后判定在 78 秒、BGM 偏移为 0、剪辑为 85–90 秒的条件。该范围通过 App 预检，运行时上界为 81 秒，真实 `PracticePlayback.Restart()` 立即置 `Completed`。同一组边界下，全曲练习正常进入播放状态。`NextSekaiLiveController.cs:577–589,943–971` 会对已完成的剪辑调用 `Retry()`，`StartRun()` 又重新计算相同范围（`:296–315`），所以在条件不变时会逐次重开，直到玩家退出。未实机复现整段 UI 流程。

原生也有二次取界（`SoloLiveController.Practice.cs:42–48`）。Next SEKAI 的 `PracticeMinimum/Maximum` 写入后未读属同处清理项。P2 的依据是剪辑入口接受了随后无法游玩的范围，且运行时把空区间当成了应重开的已完成剪辑。

## 2. M1 P3-7 · 索引 0 同时作哨兵

**撤回。** 对项目当前支持的上游导出，未发现合法的 `next` 或 `attachHead` 指向实体 0。

- 重新解压内置 `EnginePlay.bytes`（SHA-1 `019cde37b8088e9e061580d38604ec3ffeacd330`）。节点 `28980` 的确是 `Greater(Get(4001,19), 0)`，从 72 个导入音符 `next` 的 archetype 的 `preprocess` 可达。锁定版本源码也写作 `self.next_ref.index > 0`。对音符 `next`，本地过滤与引擎一致。 [上游 `play/note.py`](https://github.com/Next-SEKAI/sonolus-next-sekai-engine/blob/bfe61449e20484fd403d5314aba61a740aab3486/sekai/play/note.py#L211-L218)
- `attachHead` 实际受 `is_attached` 控制，进分支后读取 `BaseNote`；节点 `28980` 的证据只适用于 `next`。不过锁定版本的谱面构造器和转换器都把 `Initialization` 放在实体 0，附件端点由滑条音符生成。实际扫描八个已提交的上游导出，共 6,464 个命名引用，实体 0 均为 `Initialization`，没有命中实体 0，也没有未解析引用。该证据足以撤回当前缺陷。 [上游附件读取](https://github.com/Next-SEKAI/sonolus-next-sekai-engine/blob/bfe61449e20484fd403d5314aba61a740aab3486/sekai/play/note.py#L229-L250) [上游谱面构造](https://github.com/Next-SEKAI/sonolus-next-sekai-engine/blob/bfe61449e20484fd403d5314aba61a740aab3486/sekai/level_utils.py#L371-L409) [上游谱面转换](https://github.com/Next-SEKAI/sonolus-next-sekai-engine/blob/bfe61449e20484fd403d5314aba61a740aab3486/sekai/lib/converter.py#L153-L173)

## 3. M5 P3-2 · 旧内置浏览残留

**保留 P3，接受 review-4 对依据的更正。**

- `ServerListPage.cs:224–228` 的分支按服务器类型和运行平台选择提示文案，没有 review-3 所称的旧域名判断。移动端自动导入及其它平台走系统浏览器的路径都存在（`ServerChartDownloads.cs:75–85`）。`IsAvailable` 当前恒为 `true`（`:52–56`），所以「当前平台不支持」这句提示本身是不可达分支，和旧域名无关。
- `ServerAddressClassifier.cs:67–69,88–91` 对 `opensekai.com` 直接判为 `Web`，`ServerAddPanel.cs:137–149` 在这一路保存后返回，确实省掉 Sonolus 探测。原注释描述的是现行行为。
- 可落地的清理项是 `ServerScreen.cs:16–18` 仍称网站走游戏内 JSON API，当前 `OpenServer` 对网页走 `ServerChartDownloads.Open`（`:288–309`）。`SongPackageSource.cs:51–63` 的 `WithRevision` 和 `ReadRevision` 在生产和测试中都无调用。`Revision` 只能由 `WithRevision` 设值，现行 `WriteWeb` 到不了写 `revision` 字段的分支（`:152–158`）；来源 URL 的读取和写入仍有调用。

## 4. M6 P2-2 · 日志写盘故障

**升为 P1。支持的目标是判定和计分别被诊断写盘拖垮。日志在存储失败时可以少记，无需承诺磁盘满后仍能保存结果。**

- `LiveTrace.cs:98–110,199–215,280–293` 的判定结果日志默认开启，测试模式关闭也会命中。`SoloLiveController.cs:84,585` 会为常规局内和重试开启日志轮次。`LiveTrace.cs:335–336` 创建 `AutoFlush=true` 的写入器。若打开之后写入报 `IOException`，`Write`、`Invariant`、`WritePerformance` 和 `Flush` 各自的写入或刷新可抛出（`:218–233,241–256,391–395,410–416`）。
- `JudgmentScheduler.cs:613–626` 在维护判定统计前写日志。常规键和尾键的发布先占用该判定点的发布标记，再顺序执行判定、连击、分数、伤害回调（`ResultPublication.cs:80–117`）。所以这里抛错既跳过本次判定统计，也到不了累加分数的代码（`JudgmentScheduler.cs:690–694`、`ScoreLogic.cs:246–259`）。即便下一帧存储恢复，同一判定点也不会补发。具体影响随判定点类别和回调顺序变化。`JudgmentScheduler.cs:669–686` 的连击回调也在更新连击和模式状态前写日志。
- 临时 .NET 验证程序直接编译仓库里的 `LiveTrace` 与 `ResultPublication`，用替身填补 Unity API 和音符，并在流成功写过一行后注入 `IOException`。普通键的后续回调未执行，恢复写入后同一点仍拒绝补发，新键能正常发布。另验证 `WritePerformance` 会抛错，`Shutdown` 在关闭流失败时留下原 `_sink` 和活动轮次（`LiveTrace.cs:374–384,420–425`）。这是故障注入，没有占满磁盘，也没有跑 Unity 或在 Android 上模拟存储故障。
- 原有 P2 表现保留在同一条内：如果开流失败后清理成功，`EnsureSink` 每行仍重试并重复告警（`LiveTrace.cs:307–350`）。`_logFilePath` 在开流前缓存，因此这些重试沿用同一轮次 ID。关闭流的异常还可从 `OpenSink` 的 `catch` 逸出。

## 5. M8 P3-7 · iOS 音频诊断

**保留一条 P3，静音键仅留作真机验收项。**

- `OpenSekaiAudio.mm:34–61` 优先查询实际采样率，其次取 `preferredSampleRate`，两者都无值时返回 0。`AudioOutputTuning.cs:155–162` 在原生返回 0 时把同一变量改为 48000，随后既用于日志 `native=`，也传给 `AudioOutputPlan.Choose`（`:65–84`）。例如 Unity 原为 44100 Hz 时，传入 `48000/0` 会请求按 48000 Hz 重置，并打印 `rate set to native`。使用实际 `AudioOutputPlan` 已复现该请求和文案，未验证 iOS Player 是否接受重置。诊断应能区分实测值、偏好值和托管回退值。
- 原生插件仅查询 `AVAudioSession`。Apple 对 `ambient` 和 `playback` 的静音键行为有不同规定，本轮未验证 Unity Player 局内实际的 category 或音频输出。因此当前缺陷列表移除「静音档整局无声」。确认行为时，可用发布附带的 iOS 构建记录局内 category，并分别检查两种静音键状态下的 BGM 和键音。 [Apple `ambient`](https://developer.apple.com/documentation/AVFAudio/AVAudioSession/Category-swift.struct/ambient) [Apple `playback`](https://developer.apple.com/documentation/AVFAudio/AVAudioSession/Category-swift.struct/playback)

## 验证范围

复查了上述生产入口和调用顺序，扫描了内置引擎与八个上游 fixture，并用本地 .NET 编译和执行练习区间、判定发布故障注入及音频决策的定向验证。未运行 Unity 测试或 Android/iOS 真机验收。本轮只新增本报告。

仓库结构检查报告一处已有断链。`review-4.md:3` 引用的 `review-2.backup.md` 在当前工作区不存在。
