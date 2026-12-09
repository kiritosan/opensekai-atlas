# OpenSekai Atlas 代码审查最终结论（review-final）

本文件合并六轮（[review-1](./review-1.md) 至 [review-6](./review-6.md)）的最终结论，取代各轮中间稿作为唯一的结论清单。每一项都标了**最终定级**和它在哪一轮被改判；被推翻的结论集中列在第五节，避免再被引用。

## 一、概览

审查范围：`v1.0.0`（`7a3d6ed2`）→ `dev`（`505dcb4d`），118 个提交、548 个变更文件。

| 轮次 | 做了什么 |
| --- | --- |
| [review-1](./review-1.md) | 前置报告 6 条（Next SEKAI 与 Sonolus/Android 导入）。 |
| [review-2](./review-2.md) | 本轮独立审查：11 个模块、16 名审查员（大模块各 2 名、互不通信），新增 89 条，并把 review-1 的 6 条交回原审查员复核。 |
| [review-3](./review-3.md) | 对方对 review-2 的 26 条 P2、63 条 P3、4 项汇总裁定逐条裁定。 |
| [review-4](./review-4.md) | 把 36 个不一致条目发回原审查员对抗性复核：31 条达成一致，5 条留待讨论。 |
| [review-5](./review-5.md) | 对方答复 review-4 的五条：两条坚持并给出新证据，三条接受更正。 |
| [review-6](./review-6.md) | 最终裁定：M2 P2-3 接受 P2、M6 P2-2 接受 P1，其余三条确认一致。 |

**最终数量**：P1 **2 条**、P2 **21 条**、P3 **68 条**。

- review-2 来源的 89 条：5 条撤回、7 条降为 P3、1 条升为 P1，最终 **1 P1 / 16 P2 / 67 P3**。
- review-1 的 6 条：全部成立，**1 P1 / 5 P2**，其中第 4 条拆成旋转锁 P2 + 局内 BGM 音量 P3。

按模块（只统计 review-2 来源的条目）：

| 模块 | P1 | P2 | P3 |
| --- | --- | --- | --- |
| M1 | 0 | 2 | 6 |
| M2 | 0 | 3 | 6 |
| M3 | 0 | 2 | 6 |
| M4 | 0 | 1 | 9 |
| M5 | 0 | 4 | 3 |
| M6 | 1 | 1 | 5 |
| M7 | 0 | 1 | 6 |
| M8 | 0 | 2 | 8 |
| M9 | 0 | 0 | 7 |
| M10 | 0 | 0 | 11 |
| review-1 | 1 | 5 | 1 |

## 二、P1（2 条）

### P1-1 · 零血进入下一首被重置为 1000（review-1，复核确认）

- 位置：`Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusJudgmentTally.cs:83`
- 触发条件：关闭「血量归零时结束」的段位，上一曲以 0 生命通过，下一曲仍由 Next SEKAI 执行。
- 影响：`options.InitialLife > 0 ? options.InitialLife : DEFAULT_LIFE` 把显式传入的 0 换回 1000。链路：`NextSekaiLiveController.cs:1027-1030`（0 血完成不被改判）→ `DanChallengeService.cs:172-174`（下一曲 startLife=0）→ tally:83 改判 → 结束血 > 0 → `DanHistory.cs:105` 校验拒绝、`PlayerProfileStore.Dan.cs:153` 抛 → `DanChallengeService.cs:194-198` 置 Error → `LeaveSongAsync:225` 门闩不成立 → `EndOperation(Error)` 回曲库，整场挑战中断。
- 证据：native 侧 `ScoreLogic.cs:148-149` 用 `??`、不吞 0；`SonolusLevel.cs:116` 是同源分支。
- 定级依据：存档写入被拒 + 挑战进度丢失 + 0 血续关规则被破坏。

### P1-2 · 判定日志默认开启且写入无异常隔离，存储写失败会永久丢掉该判定点的分数（M6，原 P2）

- 位置：`LiveTrace.cs:59,207-208,232,291,336,381-382,394,416`；`JudgmentScheduler.cs:617-626`；`ResultPublication.cs:80,103-116`
- 触发条件：判定结果日志默认开启（不看 test mode），局内开轮次（`SoloLiveController.cs:84,585`），写入器 `AutoFlush=true`；Android 上磁盘满或目录不可写时 `WriteLine` 抛 `IOException`。
- 影响：异常从 `ResultPublication` 的 Judgment 回调（发布标记已占）逃进 `LateUpdate → OnUpdate`（`BaseController.cs:16-19` 无 try/catch），该判定点永不补发、分数槽位永久丢失，本局满分不再等于 1,000,000。`PublishShape.InteriorPoint`（`:95-99`）先 Score 后 Judgment，这种 shape 只跳过判定统计、不跳过计分；长条头/尾键属前两类。
- 证据：本地 .NET 编译仓库的 `LiveTrace` + `ResultPublication` 注入 `IOException`，普通键后续回调未执行、恢复写入后同一点仍拒绝补发。
- 定级依据：诊断是旁路，不得影响判定与计分；项目既有约定是诊断吞掉 IO 失败（`LocalLogs.cs:244-254`）。

## 三、P2（21 条）

### 来自 review-1 的 5 条

#### P2-A（review-1）完美模式自动重试时持续累积旧运行时

- 位置：`NextSekaiLiveController.cs:953-971`（Retry）、`:310/:368`（重建）、`:1184`（GC 守卫）
- 触发条件：非 Perfect 判定触发局内 Retry。
- 影响：重建整套 `SonolusPlayRuntime`，而 GC 仍为 Disabled；每次约 4–5.5 MB，按重试次数累积，真机有 OOM 风险。
- 最终裁定：成立 P2，三方独立命中。

#### P2-B（review-1）判定偏移会移动音符画面

- 位置：`NextSekaiLiveController.cs:627-635`
- 触发条件：1× 手动局，把判定偏移调到 +100 ms。
- 影响：`:629` 扣掉判定偏移，`:635` 的 `logicEngine` 同时供 `:662/:665/:667` 的绘制与判定使用；音符与整块舞台相对音乐和 HUD 晚约 100 ms，判定偏移退化成“舞台对音乐的位移”。
- 最终裁定：成立 P2；与 P2-C 的画面延迟同源，需分别修。

#### P2-C（review-1）Next SEKAI 开局漏设旋转锁和局内音乐音量

- 位置：`NextSekaiLiveController.cs:170-176`
- 触发条件：开启“游玩期间关闭自动旋转”，或冷启动后直接游玩。
- 影响：原生 `BaseLiveController.cs:202-205` 会应用旋转锁与 `LiveVolume.Bgm`，这条路径没有；冷启动直接游玩会沿用 `LibraryEntryPoint.cs:47-49` 设置的 `SystemVolume.Bgm`。
- 最终裁定：旋转锁维持 P2；局内 BGM 音量拆出为 P3（见第四节末行）。

#### P2-D（review-1）保留哈希不符的副本后无法原地补下载

- 位置：`SonolusLevelInstaller.cs:862-872`
- 触发条件：玩家确认保留 SHA-1 不符的文件后，远端字节修好但声明哈希仍是旧值。
- 影响：索引写服务器声明的哈希，`StateOf` 永远 Installed，详情页与安装器都提前返回；保留的音乐只校验 12 字节文件头，坏文件会“安装成功但开局失败”。
- 最终裁定：成立 P2（M5-A 曾判 P1，按“可删包恢复、不丢成绩”裁定为 P2）。

#### P2-E（review-1）Android 资源包在大小校验前会整文件复制

- 位置：`Assets/Plugins/Android/com/opensekai/ShareExportHelper.java:37-38`
- 触发条件：玩家在选择器里选中任意类型的大文件。
- 影响：`*/*` + `Long.MAX_VALUE`，整文件复制进缓存后 `MaterialPackArchive.cs:21-22` 才按 33 MiB 拒绝；600 秒超时只 `Abandon`，不中断 Java 复制，缓存与存储被持续占用。
- 最终裁定：成立 P2；“上限参数可直接传入”需收紧为“需小改签名”。

### 来自 review-2 的 16 条

#### P2-1（M1）自动演示 seek/变速后把滑条当成“新按下”从半路起手，可能被邻近音符提前判中

- 位置：`Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusAutoplay.cs:197-203`（Seek 恢复）、`:260`、`:290-298`、`:312-315`（Continue 以 Started=true 上报）、`SonolusAutoplay.cs:417-425`（BuildPlan 里被刻意规避的同一危险）
- 触发条件：练习模式 + 自动演示（`_boot.IsAuto` 且 `_boot.Practice != null`），在一条跨多音符的滑条（`next` 链 / `attachHead`）进行中变速或跳转。宿主路径：`NextSekaiLiveController.PracticeTransport.cs:46-49`（`BuildRuntime` → `SeekRuntimeAt`）→ `:119-125`（`_runtime.Seek` 后 `_autoplay.Seek(seekEngine, endEngine)`）。`PracticeRate` 的变速是常驻功能，不是边角操作。
- 影响：恢复的这条手指在**滑条中段的任意位置**以 `Started=1` 出现。引擎把"started"的手指交给所有音符的 touch 回调，落在邻近 tap 的判定带内就会被当成那次 tap 的（提前）按下——这正是 `BuildPlan` 注释里写明要避免的 `jumpsIn` 场景。结果：自动演示出现 Great/Good/Miss（`AutoplayHitsEveryNotePerfect` 所保证的"全 Perfect"在 seek 后不再成立），练习结算分数与 HUD 判定文本错误；若命中附近的是伤害音符，还会掉 40 生命。不会崩溃。
- 最终裁定：维持 P2。review-3 认为触发需邻近音符正处于可收按下的时空窗口，复核未推翻原机制。

#### P2-2（M1）`SonolusSoundEffects.SeekScheduled` 先清空游标再排序，实际排的是空区间还把队列标记成已排序

- 位置：`Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusSoundEffects.cs:160-172`（SeekScheduled）、`:175-181`（StopAll 置 `_next = _count`）、`:273-277`（Sort 只排 `[_next, _count)`）
- 触发条件：练习模式的一次跳转/变速（`SeekRuntimeAt` → `_sounds.SeekScheduled`，见 `NextSekaiLiveController.PracticeTransport.cs:124`），且此前引擎曾以非时间递增顺序调度过事件（`Schedule` 里 `time < _events[_count-1].Time` 时把 `_sorted` 置 false 的那种情况）。
- 影响：`StopAll()` 先把 `_next` 设成 `_count`，随后 `if (!_sorted) Sort()` 用 `Array.Sort(_events, _next, _count - _next, ...)` 排序长度为 0 的区间，什么也没排，却把 `_sorted` 置 true——`Update` 之后再也不会排序。接着的游标扫描是线性"遇到第一个 `Time >= startTime` 就停"，在真正乱序的队列上会把更早的事件留在游标之前，于是跳转后第一帧 `Update` 会把这些过期事件一次性全部弹出：一串错位的打击音/循环音一起响，或者本该在跳转点之后的事件被跳过。
- 最终裁定：维持 P2。review-3 复现：排入 4 s/1 s 事件、seek 到 2 s，过期的 1 s 项仍悬在队列里，直到 4 s 才被消费。

#### P2-3（M2）画面延迟（VisualLatency）在 Next SEKAI 上没有任何消费者，玩家校准值被静默忽略

- 位置：`Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiLiveController.cs:175-176`（构造 `TimingCompensation` 时传入 `_boot.VisualLatencyMs`）、`:149-157`（只用 `AudioLatencyMs`/`JudgeOffsetMs`）、`:629`（引擎与画面共用 `_timeline - BgmOffset - CurrentLogic…
- 触发条件：玩家在设置里调过"画面延迟"（`LiveSettingData.VisualLatencyMs`），并游玩任何走 Next SEKAI 引擎的谱面。
- 影响：音频延迟只移音乐、判定偏移只移判定这两条都实现了；画面延迟没有任何代码读取。动态舞台上音符的绘制时间与判定时间被同一个 `logicEngine` 绑定，画面既没有按 `ViewTime` 前移，也没有别的等效补偿。结果是：玩家为原版视图校准的 V 毫秒在动态谱面里完全失效，音符相对音乐系统性地偏 V 毫秒（最多 ±300ms），而判定不受影响——表现为"看得见却打不准/打准了但看着偏"，对音游是可复现的体验缺陷。模块自己的注释（`:28-30` "it draws on the same time, so the visual latency setting does not apply yet"）承认了这点，但发布版没有在 UI 上告知或禁用该项。
- 最终裁定：维持 P2。与“判定偏移同时移动画面”是同一套单时钟架构的两个独立缺陷，不能互相替代。

#### P2-4（M2）练习中改速度/判定跟随时旧长条特效不释放，占死 `LongTapEffectView` 的 pair 池

- 位置：`Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiLiveController.PracticeTransport.cs:39-55`；`NextSekaiHitEffects.cs:182-194, 227-232, 261-266, 480-505`；`Assets/Game/Runtime/OpenSekai.Game/Live/View/LongTapEffectView.cs:153-169`
- 触发条件：练习中按住一个长条（或长条正在发光）时，用练习控制条改速度，且 `JudgmentFollows`/`SpeedFollows` 使 `timeScale` 或 `scrollMultiplier` 变化（走 `BuildRuntime` 分支）。
- 影响：`BuildRuntime` 创建新的 `SonolusPlayRuntime`，随后 `SeekRuntimeAt → _runtime.Seek` 用 `SilentPlayHost` 静默重放；旧 runtime 的 `PlayLoopedEffect` 句柄在新 runtime 里不存在，因此 `DestroyParticleEffect` 永远不会作用到 `_holds` 里已有的 `Hold`。这些 Hold 保留着 `EffectPair`（`IsUsed=true`）与最后一帧的 quad，被 `EndFrame` 每帧继续绘制（冻结的光柱/光晕），同时 `_sounds.Reset()` 已把长条循环音停掉且不会重开。长条特效池每种只有 10 个，泄漏 10 个后 `ReserveDynamicHold` 返回 null，后续长条完全不再显示特效，直到下一局。
- 最终裁定：维持 P2。

#### P2-5（M2）练习区间被 `LiveTimelineSpan` 二次裁剪，部分剪辑无法开始并反复重开

- 位置：`NextSekaiLiveController.Practice.cs:41-46, 25-39`；`Assets/Game/Runtime/OpenSekai/App/Playback/PlayService.cs:386-399, 431-433`；`Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiBoot.cs:62-63`；`Assets/Game/Runtime/OpenSekai.Game/L…
- 触发条件：歌曲文件末尾有 > 约 1 秒静音（`TryGetIngameAudibleRange` 会裁掉）、玩家把练习终点选在最后一个音符之后的尾部静音里。App 校验用的是"音频总长"（`audioDuration - level.BgmOffset`），而 live 用的是"可听结束/最后判定 + 1s"。
- 影响：App 认为合法的范围（例如最后音符 100s、可听结束 105s、文件 110s，练习 107–109s）在 live 里 `_practiceMaximum = 106`；`PracticePlayback.Restart` 取 `start=107, end=min(109,106)=106`，`Completed = end <= start` 立即为真；`Update` 里 `_practice.Completed && RecordResult` 直接走 `QuitPractice() → Finish(Completed)`，得到一次 0 音符的"完成"，并按 `RecordHistory` 记入练习历史。更常见的"整首"练习也会被静默截短到可听结束 +1s。`NextSekaiBootData.PracticeMinimum/PracticeMaximum` 由 App 计算却从未被读取，两侧边界语义已分叉。
- 最终裁定：**由 P3 恢复 P2**（六轮终稿）：零分入档撤回，后果改为“部分剪辑无法开始并反复重开”；`ClipPassOverlay` 无暂停/退出控件，开“跳过资讯页”时约两帧一次 `StartRun`，只能杀进程。不升 P1，因为原生 `SoloLiveController` 同构。

#### P2-6（M3）RuntimeOnly 实体被算进 InvalidData，动态舞台谱面被两个引擎同时拒绝，回退链路失效

- 位置：`Assets/Game/Runtime/OpenSekai.Core/Charts/NextRushCompatibility.cs:43`（IsUpstreamPlayable）、`:122`（RuntimeOnly → invalid）、`Assets/Game/Runtime/OpenSekai/App/Playback/NextSekaiEngineSwitch.cs:16`、`:22`、`Assets/Game/Runtime/OpenSeka…
- 触发条件：一份带动态舞台（Stage/CameraChange/Stage*Change，即 Unsupported）的 NextRUSH+ 谱面，同时含任一 RuntimeOnly archetype（StaticStage、ParticleManager、SlideManager、_InputManager、ConnectorSfxManager、SlotGlowEffect、SlotEffect、ComboJudge、JudgmentAccuracy、DamageFlash）。
- 影响：Analyze 把 RuntimeOnly 写进 InvalidData（注释是给"原引擎内部实体"用的），而新的 IsUpstreamPlayable 要求 InvalidData.Count == 0，于是 IsDynamicStagePlayable == false：Plays() 为假 → 不进 Next SEKAI；旧 loader 对这些实体走 CreateNote 的 default: throw Unsupported → TakesRefused() 也为假 → 在 PlayService.PrepareChart 里直接抛出"暂不支持"。即：本来正是要交给上游引擎播放的这一类谱面，被两个引擎同时判死，玩家无法游玩。
- 最终裁定：**有条件维持 P2**：预检可复现（加 `StaticStage` 即拒绝），但现有 fixture 与服务器样本不含这些实体，正式谱面可达性待验。

#### P2-7（M3）删掉了唯一一条真机回放逐判定对齐用例，采集数据已无人读取

- 位置：`Assets/Tests/EditMode/Live/StallReplayTests.cs:83-119`（现只解析 `F`/`T`，`J`/`P` 分支被删）；夹具 `Tools/fixtures/deinos-phainein-device/replay.tsv.gz`；删除的用例见 `git diff 7a3d6ed2 505dcb4d -- Assets/Tests/EditMode/Live/StallReplayTests.cs`（`The…
- 触发条件：任何会改变"哪个音符拿到哪次按下/哪个评级"的改动——本区间的 79fe8a51（每 8 分音符生成自动点，音符 id/顺序整体位移）、79cd77a4（划键尾改 `FlickTailJudge`）、c623d4a1（isSkip 连接点变可判）都属于这一类。
- 影响：仓库里不再有任何用例把"真机捕获的 1500+ 条判定结果"和引擎回放结果对比。删掉的理由是"note ids shifted"，即 id 对不上——正确做法是按谱面时间+车道重映射，而不是删断言。剩下的 `StallReplayTests` 只对比"有 stall / 无 stall"两次回放彼此一致（自己跟自己比），无法发现"两次都错"的回归。
- 最终裁定：维持 P2（测试覆盖缺口）。两名审查员独立命中。

#### P2-8（M4）资源包索引读取失败时时机预览不回退到内置音符，整条轨道没有音符

- 位置：`Assets/Game/Runtime/OpenSekai/App/UI/TimingPreviewPanel.cs:215` 与 `:231`（catch 过滤太窄）、`Assets/Game/Runtime/OpenSekai/App/UI/PreviewNoteLook.cs:69`、`Assets/Game/Runtime/OpenSekai/Infrastructure/Packages/MaterialPackStore.cs:335`
- 触发条件：`state.json` 与 `state.json.bak` 都损坏/不可读（`MaterialPackStore` 构造函数会把 `JsonException`/`InvalidDataException` 重新抛出），随后打开设置 → 判定 → 通过预览进行详细设置。
- 影响：`PreviewNoteLook.LoadAsync` 的异常类型不在过滤名单里，`LoadLookAsync` 整体 fault，`_look` 永远为空；`TimingPreviewLane.PlaceNotes` 要求 `_look != null`，于是 12 个音符全部不显示，只剩一条没有音符的轨道，玩家无法校准；异常只以 UniTask 未观察异常的形式进日志。文件里明确承诺"Falls back to the built-in set 1 when the packs cannot be read"，实际没有兑现。
- 最终裁定：维持 P2。

#### P2-9（M5）没有封面的谱面永远显示「更新」，并反复全量重下（`cover == null` 使 `StateOf` 恒为 Outdated）

- 位置：`Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusLevelInstaller.cs:184-187`（以及同文件 258、266、268-272、871）
- 触发条件：安装时封面缺失，三条路都会走到：(a) 服务器封面是 WebP 等非 PNG/JPEG（`ImageExtension` 只认 PNG/JPEG，文档 `docs/architecture/server-screen.md:137` 自己写了“封面一直是占位：封面不是 PNG / JPEG”）；(b) 封面下载/校验抛 `SonolusException` 被 `catch` 吞掉；(c) 本次改动新增的“SHA-1 不符 → 仍要保留？”面板里玩家点「不用封面」。
- 影响：安装成功但索引里 `cover = null`；`StateOf` 把「本地无封面 vs 服务器有封面」判成不同 → 永远 `Outdated`。谱面详情页因此一直显示「更新」和“服务器上的谱面已更新”，玩家每次点更新都会把谱面 + 几十 MB 音乐重新下载、重新发布、删旧目录，然后再次停在 `Outdated`（选了「不用封面」时还会再问一遍）。无法进入稳定的已安装状态，白耗流量，且玩家会以为服务器在不停更新。
- 最终裁定：维持 P2。远端本来也没有封面时两个 null 匹配，不会触发。

#### P2-10（M5）详情页「刷新」被新增的 5 分钟详情缓存吞掉

- 位置：`Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusClient.cs:108`；`Assets/Game/Runtime/OpenSekai/App/UI/Server/SonolusLevelPage.cs:105`、`:444`
- 触发条件：打开一个谱面详情（首次请求），5 分钟内服务器改了简介/标签/封面/版本，玩家点右上角刷新，或退出再进。
- 影响：`GetLevelAsync` 命中缓存直接返回旧对象，`LoadDetailsAsync` 于是用同一份旧 `details` 重建 UI；`ShowLevel/SetupBoards/LoadCover` 的"新数据"分支全部落空。刷新按钮可见、可点、无效果，玩家会认为服务器没更新。`ObserveRankAsync` 也因此拿不到新的 `level.Data.Hash`（它只在 `prior.DataHash != level.Data?.Hash` 时重算 Ranked），新版本谱面的 Ranked 判定要等缓存过期。
- 最终裁定：维持 P2。

#### P2-11（M5）封面/试听缓存按“服务器声明的哈希”命名却从不校验字节，哈希过期或重复时不同谱面共用同一份文件

- 位置：`Assets/Game/Runtime/OpenSekai/App/UI/Server/RemoteCovers.cs:111`；`Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusCoverCache.cs:20`；`Assets/Game/Runtime/OpenSekai/App/UI/Server/SonolusPreviewCache.cs:117`
- 触发条件：服务器声明了过期/重复的封面哈希（`SonolusLevelInstaller.cs:756` 注释承认"declare a stale hash for a file that is otherwise fine"），或同一 hash 在两份不同封面上复用；先浏览 A，再浏览 B。
- 影响：缓存文件名 = `cover.Hash`。`RemoteCovers.FetchAsync` 只做 `File.Exists` 就返回，`DownloadAsync` 落盘前只验证"是不是 PNG/JPG"，从不比对 SHA-1。于是 B 永远显示 A 的封面（或损坏缓存里的图），并且因为文件存在而永远不会重新下载；详情页大图（`_large`）同样命中。安装路径相反：`ReadCachedCover` 会验 `Sha1Hex`，所以这是"浏览显示错误、入库正确"的不一致，玩家会看到曲库封面与服务器页封面不同。试听缓存同一问题：错一次就永远错，不会自愈。
- 最终裁定：维持 P2，前提是服务器声明哈希错误、复用或未更新。

#### P2-12（M5）段位自动安装没有接入哈希不符的确认回调，已知哈希不符的谱面在段位里只能硬失败

- 位置：`Assets/Game/Runtime/OpenSekai/App/Playback/DanSongPreparation.cs:80`；`Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusLevelInstaller.cs:806`
- 触发条件：段位谱面链接指向一个未安装的 Sonolus 谱面，其服务器声明哈希与字节不符（M5 明确为这类谱面加了确认框）。
- 影响：`InstallAsync(client, details, null, token)` 省略了 `confirmMismatch`，`VerifyAsync` 直接抛 `SonolusException("谱面校验失败…")`，整个 `PrepareAsync` 失败；而 UI 侧的段位流程没有确认面板，玩家无法越过。结果：同一谱面在服务器详情页可以"仍然继续"下载并游玩，在段位里永远打不开。旧版本对两者都是硬失败，所以不是回归，但 M5 引入的能力只覆盖了一半调用方。
- 最终裁定：维持 P2。

#### P2-13（M6）日志写盘失败没有熔断，一次 IO 故障放大成“每判定一次异常”

- 位置：`Assets/Game/Runtime/OpenSekai.Game/Shared/Diagnostics/LiveTrace.cs:307`（`EnsureSink`）、`:317`（`OpenSink` 的 catch）
- 触发条件：`persistentDataPath/logs` 不可写或写满（`Directory.CreateDirectory` / `new FileStream` 抛 `IOException`/`UnauthorizedAccessException`），或运行中该目录被清理工具删掉。此时 `_sink` 始终为 null，而 `EnsureSink` 的判断是“`_inRound && _sink == null` 就再开一次”。
- 影响：配合问题 1 的默认开启，**每一条判定/生成日志都会重跑一次 `Directory.CreateDirectory` + `FileStream` 构造（抛异常）+ `Debug.LogWarning`**。磁盘满的设备上一局下来是数千次异常构造（异常本身昂贵且分配）+ 数千条警告涌进系统日志，本来只是“诊断丢了”的问题升级成局内帧时间恶化。另外 `OpenSink` 失败时若 `_logFilePath` 尚为 null，下一次会重新计算 `RoundId`，同一局可能出现多个轮次 ID，`LocalLogs.WriteRoundArchive`/`ListRounds` 按 ID 归档时会找不到前半段。
- 最终裁定：维持 P2。同源的“异常跳过判定与计分”已单列为 P1。

#### P2-14（M7）点击校准的匹配窗只有 ±125 ms，大音频延迟设备采不到样本或得到反号

- 位置：`Assets/Game/Runtime/OpenSekai.Core/Simulation/TapCalibration.cs:13`（`MATCH_WINDOW_SECONDS`）、`:62-76`（`TryMatch` 的 >125 ms 直接返回 false）、`Assets/Game/Runtime/OpenSekai/App/UI/TimingPreviewLane.cs:430-451`（`Tap` 只把 `TryMatch` 命中的误差写进…
- 触发条件：玩家的实际输出延迟 D（或上一次设置残留的 `AudioLatencyMs`）与判定的组合使 `D − AudioLatencyMs − JudgeOffsetMs` 的绝对值超过 125 ms。典型：蓝牙/LE 耳机（`AudioOutputTuning` 自己写明“adds 100 ms or more”）、或把音频延迟设到 150–500 ms 后回到有线设备想重新校准、或先把判定延迟调到 ±150 ms 再校准。
- 影响：`TimingPreviewPanel` 的“点击误差”永远显示“尚未点击”，“修正音频延迟”按钮永远不可用；而 `TimingCompensation` 允许的音频延迟是 −200…+500 ms，正好覆盖这些采不到的范围。玩家会认为校准功能坏了。
- 最终裁定：维持 P2，机制修正为“先归最近拍再看 ±125 ms”：375–500 ms 会被归到邻拍并给出反号（400→−100、500→0），不只是采不到样本。

#### P2-15（M8）iOS：曲包落在 `Documents/Downloads`，不进「排除备份」，导入失败时可能留下最大 2 GiB 的文件

- 位置：`Assets/Plugins/iOS/OpenSekaiWebView.mm:132-137`（选 Documents）、`:389-408`（建目录后直接落盘）、`:383-387`（唯一的 2 GiB 关卡）；清理只发生在成功分支 `Assets/Game/Runtime/OpenSekai/App/UI/ServerChartDownloads.cs:198`
- 触发条件：任何一次下载成功但导入失败（磁盘不足、zip 损坏、曲库写入被拒、`ImportDownloadedZipAsync` 抛异常），或用户在导入开始前杀掉进程；以及任何一个开了 iCloud 备份的用户下载过曲包。
- 影响：`NSDocumentDirectory/Downloads` 参与 iCloud/iTunes 备份，代码里没有 `NSURLIsExcludedFromBackupKey`（全仓 grep 无此 key），也没放 `NSTemporaryDirectory()`/`Library/Caches`。一个 90 MB 曲包会整份进备份配额；导入失败时文件不删，`_attempted` 又把它锁住不重试（`ServerChartDownloads.cs:160-171`），于是每次失败净增最多 2 GiB 常驻占用，只能靠重装应用回收。另外 `kMaxDownloadBytes` 只看 `response.expectedContentLength`，服务器不给 Content-Length（-1）时这道关直接失效，C# 侧的 `bytes > MAX_TOTAL_BYTES` 只能在已经写完之后才发现。
- 最终裁定：维持 P2。“只能重装回收”撤回——`Open()` 会清 `_attempted` 允许重试；保留 `acknowledge` 早于 `File.Delete` 造成的孤儿与导入期间轮询停摆。

#### P2-16（M8）iOS 导出会把 Android 的 AssetBundle 换成 iOS 变体，而 Android 构建既不重建也不校验平台

- 位置：`Assets/Game/Editor/CliBuild.cs:44`、`Assets/Game/Editor/OpenSekaiAssetBundleBuildPipeline.cs:107`、`Assets/Game/Editor/AssetBundlePreBuildStep.cs:53`
- 触发条件：同一份工作区里先给 iOS 出包（本地跑 `PerformIosBuild`，或照 `docs/operations/ios-build.md` 手工导出），随后用 `CliBuild.PerformBuild` 或 `unity command build run` 出 Android 包，中间不点编辑器的 Build 按钮（该按钮由 `BuildPlayerWindow.RegisterBuildPlayerHandler` 接管才会重建 bundle）。
- 影响：`BuildForTarget(iOS)` 用 `BuildPipeline.BuildAssetBundles(..., BuildTarget.iOS)` 把 Metal 变体的 `shader/live`、`shader/particles`、`shader/sandbox` 等写进**同一个** `Assets/StreamingAssets/data`，Android 包会带着这些 bundle 上架：真机表现正是该检查器存在的理由——没有舞台背景、没有打击音效。两条既有护栏都过： 1. `AssetBundleFreshnessCheck` 只比较源资产时间戳与 `AssetBundleInfo.bytes` 的时间戳，iOS 刚写完的 Info 必然更新； 2. `AssetBundlePackagingVerifier` 只数 `assets/data/` 下的文件个数，平台混用个数不变。 且 `Assets/StreamingAssets/data` 在 `.gitignore:117` 里，`git status --porcelain` 也看不出来（release.md 第 22 行要求它是空的）。
- 最终裁定：维持 P2。

## 四、P3（68 条）

“处置”列里“自 P2 降级”的 7 条见第五节；其余保留。

| # | 模块 | 问题 | 位置 | 影响摘要 | 处置 |
| --- | --- | --- | --- | --- | --- |
| 1 | M1 | 补丁式 seek 后同一 runtime 重新 `Spawn` 的实体带上一轮 memory/data 残留，与参考实现的零填充不一致 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusPlayRuntime.Evaluate.cs:788-804`；参考 `Tools/next-sekai-baseline/sono… | 参考解释器给新实体的是"实参 + 补零"的完整 memory、全零 data 与 shared；C# 只把 `n-1` 个实参拷进 memory 的头部，其余槽位保留**上一轮同下标实体**的残留值，data/shared 也整块不重置。当前 pinned 引擎恰好不受影响（我逐 archetype 验证过：只有 StaticStage(… | 保留 |
| 2 | M1 | 永不弹队的计分实体既不记 Miss 也不惩罚，`totalComboCount` 与四类计数之和不一致 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusJudgmentTally.cs:143-159`（Update 只数 DESPAWNED）、`:67-84`（总数在构造时固定） | 这些音符既不计 Perfect 也不计 Miss，`Score.totalScore` 停在 1,000,000 以下，而结果页/存档看不到任何 Miss；`perfect+great+good+miss != totalComboCount` 的纪录被写进历史（`CustomMusicScorePlayHistoryStorage.Cr… | 保留 |
| 3 | M1 | 把未实现的时序函数当“已支持”返回常量，换引擎会静默算错而不是加载失败 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusPlayRuntime.Evaluate.cs:576-583`；白名单 `Assets/Game/Runtime/OpenSekai… | 这 4 个函数没有进 `IsSupported` 的拒绝名单，载入阶段不会报错；运行时 `TimeToScaledTime` 原样返回、`TimeToStartingTime*` 恒返回 0、`TimeToTimeScale` 恒返回 1。一旦上游引擎更新并开始使用它们（例如用 `TimeToStartingTime` 计算段落起点），判… | 保留 |
| 4 | M1 | 自动演奏把 Auto 记成“保持连击”，与原生 `ScoreLogic` 的 Auto 口径不一致 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusJudgmentTally.cs:176-178,194-196`；对照 `Assets/Game/Runtime/OpenSekai… | 同一条谱面自动演奏，native 引擎记录 `maxCombo = 0`（`NoteResult.Auto = 4 < NoteResult.Great = 6`，`UpdateCombo` 直接断连），Sonolus 引擎记录 `maxCombo = 音符数`。这个值会写进 `CustomMusicScorePlayHistoryRec… | 保留 |
| 5 | M1 | 评级固定用 `ScoreGauge.Standard`，忽略谱面自己的 Master 配置 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusJudgmentTally.cs:197`（`_score.rank = ScoreGauge.Standard.RankOf(...… | 跨端不一致（同一次演奏显示 S 或 A）。目前 `LegacyLiveBootAdapter` 给自建谱面只填 `liveType`/`playLevel`（`LegacyLiveBootAdapter.cs:58-62`、`:123-127`），`ScoreGauge.Create` 会退回 Standard，所以**当前不可复现**；… | 保留 |
| 6 | M1 | 引擎数据索引是硬编码常量，加载期无校验 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusAutoplay.cs:28-32`（`NOTE_TARGET_TIME = 26`、`NOTE_HITBOX_BOUNDS = 19… | 不是崩溃，而是最难查的一类静默错误：Seek 会把错误的字段裁成 `+Inf`（本该可判的音符永远判不了或反过来）、自动演示按错误的 target_time 与 hitbox 规划、时间轴边界与 tally 的 `endExclusive` 一起偏。运行期无任何提示。 | 保留 |
| 7 | M2 | `NextSekaiViewHost.OnExit` 覆盖基类但未调用 `base`，局内状态与音频未还原 | `NextSekaiViewHost.cs:333-345`；`BaseLiveController.cs:697-712` | `LiveConfig.HasVisualLatency` 不会被清回 false（上一次原生 live 若开过画面延迟会一直为 true，影响 `LongTapEffectView`/`NoteBase.HasTimedTraceFeedback` 等分支）、`SoundManager.Instance.StopAll()` 与 `Li… | 保留 |
| 8 | M2 | 自动渲染分辨率硬编码 Low，忽略玩家画质设置且与背景 RT 尺寸来源不一致 | `NextSekaiLiveController.cs:172`；`NextSekaiViewHost.cs:86`；`BaseLiveController.cs:198`；`ScreenConfig.cs:82-97, 159-169` | 屏幕按 `ResolutionQuality.Low` 缩小（`LowDPISize`，350 DPI），而 `LiveSettingData.QualityType` 的高画质被忽略；同时 `NextSekaiViewHost.EnsureBackgroundTextureSizeForCurrentScreen()` 走 `BootD… | 保留 |
| 9 | M2 | 基线工具导出的 level 与仓库 fixture 扩展名不一致，`-Prepare` 无法再生成测试读取的 `.gz` | `Tools/next-sekai-baseline/export_levels.py:25-32`；`Tools/fixtures/next-sekai-stage/*/level-data.json.gz`；`Assets/Tests/… | 导出脚本写 `<out>/<level>/level-data.json`（未压缩），而仓库 fixture 与 golden 测试读的是 `level-data.json.gz`；工具不会替换测试数据，容易产生"新旧两份、测试仍跑旧数据"的静默漂移。另外 `baseline.py` 的 `levelSha1` 直接对 `.gz` 文件字… | 保留 |
| 10 | M2 | 无视图回退路径的舞台与加法粒子没有排序层级，绘制顺序取决于 tie-break | `Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiQuadRenderer.cs:76-82`（粒子网格作为舞台子物体创建，未设 sortingOrder）、`NextSekaiQuadMe… | 舞台网格与各粒子网格都位于相机的 z=0、同一个 Transparent 队列、sortingOrder 都是 0。URP 对同距离透明物体的先后没有保证；若粒子先画，舞台不透明区域（alpha≈1 的 lane/note）会把加法光盖掉，表现为"命中没有光"。有视图时不会有这个问题（live 自己的 TapEffect 由 overla… | 保留 |
| 11 | M2 | `NextSekaiBoot` 静态槽没有作废入口，转场失败会留下已 Dispose 的 boot | `Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiBoot.cs:73-86`（`Publish/Peek/Take`，没有 `Clear`）；`PlayService.cs:187-211… | 这里有两个不同程度的后果，需要分开看。(a) 如果 `Publish` 之后 `EnterNextSekaiEngine` 抛异常，`PlayService` 的 `finally` 会 `DisposeMaterial(material)`，而 `boot.Views` 引用的是同一批对象——资源确实释放了，但静态槽里留下一个"已 Di… | 保留 |
| 12 | M2 | `CreateStageViews` 没有设置 `MusicData.NativeBgmOffsetSeconds`，视图与判定的 BGM 起点不一致 | `Assets/Game/Runtime/OpenSekai/App/Playback/LegacyLiveBootAdapter.cs:90-133`（对照同文件 `Create` 的 `:68`）；`Assets/Game/Runtim… | `LiveFrontView.OnUpdate` 用 `MusicData.AudioToChartTime` 计算 chart 时间，`NativeBgmOffsetSeconds == null` 时回退到 `Music.fillerSec`；而控制器/舞台用的是 `_boot.BgmOffset = level.BgmOffset`… | 保留 |
| 13 | M3 | NextRUSH+ 校验放宽后的边界：BPM 上界去掉、`#BEAT` 缺失按 0 读 | `Assets/Game/Runtime/OpenSekai/Infrastructure/Charts/NextRushChartLoader.cs`（`TimingMap` 构造：`if (nextBpm <= 0 ｜｜ nextBpm… | 不会崩，但会把一份"必然打不完整"的谱面放进可玩列表（音符同帧生成、判定窗口重叠、连击瞬间堆叠），属于"放行了不该放行的谱面"。与原实现 10000 上限相比这是放宽，且没有对应的下限/密度保护。 | 保留 |
| 14 | M3 | `FrictionFlickNote` 的 `FlickTailJudge` 在关 GC 的局内懒分配 | `Assets/Game/Runtime/OpenSekai.Game/Live/Notes/FrictionFlickNote.cs:21`、`:33`；`.../FlickTailJudge.cs:64`、`:76`-`:80`；关 G… | new FlickTailJudge(...) + new Finger[10] 发生在 LiveStart 关闭 GC 之后；每个带摩擦划键尾的条约几百字节，单局数十到数百次，属于"局内分配"约定下的违规（不是每帧，量级也不大，故 P3）。 | 保留 |
| 15 | M3 | `Background2DView.Finish()` 关掉 stage 相机后，下一帧 `Update()` 又打开 | `Assets/Game/Runtime/OpenSekai.Game/Live/View/Background2DView.cs:545`-`:549`、`:412`-`:446`（:445 无条件 SetContinuousStageC… | Finish 的"停止舞台渲染"没有生效（_stageMoving 仍为 true、_stagePaused 仍为 false，Update 继续跑并把 jacketCamera 打开），动态舞台在结算期间继续每帧渲染，多花一份背景 RenderTexture 的 GPU/带宽；意图与实现不一致，后续改动容易误判这里已经停了。 | 保留 |
| 16 | M4 | 预览卡的全局静音只由 `Close()` 恢复，恢复条件挂在 `LibraryModal.IsOpen` 上 | `Assets/Game/Runtime/OpenSekai/App/UI/TimingPreviewPanel.cs:152-155`（置 true）、`:184-199`（`Close` 里恢复）、`:175-182`（`Dispose… | 整个 App 的音效/音乐静音（`UiSound` 有 `ignoreListenerPause`，界面音还在，所以听起来像"只有 BGM 和打击音没了"，更难定位），只能重启恢复。属于"状态泄漏"。 | 保留 |
| 17 | M4 | 预览每次打开都对资源包音符贴图做一次主线程 GPU 回读且无缓存 | `Assets/Game/Runtime/OpenSekai/App/UI/PreviewNoteLook.cs:37`（`skin == null ? BuiltinBounds(sprite) : OpaqueBounds(sprite… | 这次回读发生在**面板已经显示、节拍器已经在响**的那一帧（提交说明只保证了它不在"点击帧"），且资源包贴图每次重开都重新回读（内置贴图反而有缓存）。UI 帧预算文档要求 12 ms/帧，一次 1 MB 级 `GetPixels32` + Blit 很容易吃掉一半以上；玩家看到的是"刚进预览卡一下"，而这时他正准备跟着节拍点屏幕。 | 保留 |
| 18 | M4 | 结果页的修正建议指向“设置里的延迟”，但设置页只剩音频延迟一行 | `Assets/Game/Runtime/OpenSekai/App/UI/Result/ResultTimingView.cs:242-253`（文案）；`Assets/Game/Runtime/OpenSekai/App/UI/Libr… | 这一页唯一叫"延迟"、且被高亮成强调色的行是**音频延迟**，而这条建议的本意是判定偏移（偏移量来自 `sample - note.time`，已经在判定时钟上）。按建议把音频延迟调大，会把音符整体相对音乐后移、音乐与谱面错位，而"点晚了"这件事并没有被修正 —— 玩家越调越怪，且没有任何文案指出该去预览卡里改"判定延迟"。 | 保留 |
| 19 | M4 | 剪辑/段位选谱器的空态文案在“曲库非空但无候选”时是错的 | `Assets/Game/Runtime/OpenSekai/App/UI/Dan/DanLibraryPicker.cs:127`（`_items = loadItems().Where(_isCandidate).ToArray()`）… | `LibraryListing.TotalCount` 在选谱器里被算成"候选数"（`LibraryModel.Build` 用 `items.Count`），于是 `TotalCount == 0` 走进"还没有曲包"分支，同时标题计数显示"0 首"。玩家会以为曲库被清空了，而不是"这些谱面不能用于剪辑/段位"。 | 保留 |
| 20 | M4 | 1208 行新 UI 代码没有自动化覆盖 | `Assets/Game/Runtime/OpenSekai/App/UI/TimingPreviewLane.cs`（794）、`TimingPreviewPanel.cs`（414）、`Result/ResultTimingView.c… | 这次提交里最容易回归的恰恰是没有测试的部分：`Open→Close→再 Open` 的复位（`_taps`、`_hits`、`_loops`、markers、`AudioListener.pause`）、`Covered` 的"盖住后下一帧才计点击"、`Reveal/Settle` 的幂等。`LibraryPickerTests` 只覆盖… | 保留 |
| 21 | M4 | 分帧构建仍有“同步补完”入口，快速点击时首开仍会在一帧里建完整张卡 | `Assets/Game/Runtime/OpenSekai/App/UI/LibrarySettingsPanel.cs:569`（`OpenTimingPreview` 把 `_timingPreviewBuild` 置空后 `Open… | 点击帧里同步执行剩余步骤，包含 `TimingPreviewLane.Prepare` 的整条点击音轨合成（34,560 个采样点的 sin/exp/noise 循环）、12 个音符与 4 个 marker 的创建、整套设置行的创建；提交 c71bef55 声称"opening it does not stall a frame"，这条路… | 保留 |
| 22 | M4 | 结算页关闭后柱状图 Reveal 动画不会取消，在隐藏页上继续跑约 1 秒 | `Assets/Game/Runtime/OpenSekai/App/UI/Result/ResultTimingView.cs:223`（Reveal 启动 motion）、`Assets/Game/Runtime/OpenSekai/A… | LitMotion 的 `Grow` 继续对已经隐藏的 RectTransform 写 anchor/alpha 约 1 秒（`GROWN = 0.45 + 18*0.02 + 0.2`）。不崩、不泄漏，但属于"关闭后还有动画在跑"的状态残留，和 UI 动效规范"创建者负责在禁用/销毁时取消"不一致。 | 保留 |
| 23 | M4 | 剪辑页返回键把“关闭下拉列表”也报成 Close 音效 | `Assets/Game/Runtime/OpenSekai/App/UI/Clips/ClipsScreen.cs:249`、`Assets/Game/Runtime/OpenSekai/App/UI/Dan/DanLibraryPick… | `DanLibraryPicker.Back()` 只关下拉列表，卡还开着；`ClipsScreen` 却统一播 `UiCue.Close`（关闭整卡的声音），而 `LibraryBrowser.TryCloseDropdown` 在曲库页用的是 `UiCue.Collapse`。段位编辑器同样调用 `Back()` 但不播音，三处不一致… | 保留 |
| 24 | M5 | 封面磁盘缓存没有容量上限或淘汰 | `Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusCoverCache.cs:15-17`、`20-31`；写入点 `Assets/Game/Runtime/OpenS… | `Application.temporaryCachePath/SonolusCovers` 只增不减。Android 只在系统存储紧张时才会清 cache 目录，正常使用下几百张封面就是几十到几百 MB 的应用占用，且游戏内没有清理入口。另一个 `SonolusThumbnails` 目录里由 `JacketThumbnails` 写 … | 保留 |
| 25 | M5 | 删除 opensekai.com 内置浏览后的残留：类注释、域名特判与死分支 | `Assets/Game/Runtime/OpenSekai/App/UI/ServerChartDownloads.cs:52-56`；使用点 `Assets/Game/Runtime/OpenSekai/App/UI/Server/Se… | `IsAvailable => true`（注释还写着“Both Android and iOS provide an embedded browser with automatic download import”），于是列表卡片的 `!IsAvailable` 分支和 `OpenServer` 的“当前平台不支持网页服务器”提示都是死… | 保留 |
| 26 | M5 | `SonolusPreviewCache.NameOf` 不限制 hash 长度，超长 hash 会让试听写盘失败且永久不可用 | `Assets/Game/Runtime/OpenSekai/App/UI/Server/SonolusPreviewCache.cs:117-139`；调用点同文件 `61-80`，异常处理 `Assets/Game/Runtime/Op… | 文件名 = 整个 hash + `.mp3/.ogg/.wav`，超过文件系统 255 字节上限后 `File.WriteAllBytes` 抛异常，被 `LoadAsync` 的 `catch (Exception)` 吞成“Preview failed”，试听永远不播放。对照 `SonolusCoverCache.IsHex` 明确限… | 保留 |
| 27 | M6 | 空闲降帧把加载/切场景的大 delta 算成空闲，曲库开场动画可能一上来就降帧 | `Assets/Game/Runtime/OpenSekai/App/Bootstrap/MenuIdleFramerate.cs:56`（累加）、`:27`（`Attach` 由 `App/Bootstrap/LibraryEntryPo… | 120/144Hz 机型上“首页/曲库入场动画”这一最显眼的观感一上来就锁在 60 FPS；玩家一动就恢复，所以只在每次进出曲库的头几秒可见。属于可复现的体验问题。 | 保留 |
| 28 | M6 | 动态舞台分支失败时没有回滚 `NextSekaiBoot` / `PlayHistoryRecorder` 静态槽 | `Assets/Game/Runtime/OpenSekai/App/Playback/PlayService.cs:200`（写槽）、`:203`（Publish）、`:301-315`（finally） | 与原生分支不对称——原生分支会 `_boot.Restore(previousBoot)`，动态舞台分支既不重置 `NextSekaiBoot`（`bootPublished` 在 `NextSekaiBoot` 路径上永远为 false），也不清 `PlayHistoryRecorder.Current`。后续任何读 `NextSeka… | 保留 |
| 29 | M6 | `LongFrameLog` 的相机标签字典只增不减 | `Assets/Game/Runtime/OpenSekai/App/Diagnostics/LongFrameLog.cs:71`（`_cameraLabels`）、`:458-467`（`BeginCamera` 按 `Camera` … | 一次会话里反复进出打歌会累积大量已销毁 `Camera` 的托管包装 + 名字字符串，属于无界（缓慢）增长；已销毁的 Unity 对象作为字典 key 长期持有引用，也掩盖了相机包装对象的回收。 | 保留 |
| 30 | M6 | iOS 文档选择/导出没有超时与前台兜底，可能永久挂起调用方 | `Assets/Game/Runtime/OpenSekai/App/Library/Storage/IosDocumentPicker.cs:21-36`；调用方 `Assets/Game/Runtime/OpenSekai/App/Li… | `await IosDocumentPicker.ExportAsync(...)` 永不返回，备份页停在“导出中”；且 `EnsureIdle()` 会让之后每一次选择都抛“已有文件选择操作正在进行”。iOS 只是 sideload 平台，故定 P3。 | 保留 |
| 31 | M6 | 程序集边界被放宽：Game 全部 internal 对 `OpenSekai.NextSekai` 可见，并为此把一个方法改成 public | `Assets/Game/Runtime/OpenSekai.Game/AssemblyInfo.cs:10`；`Assets/Game/Runtime/OpenSekai.Game/Data/FreeLiveBootData.cs:67` | `[assembly: InternalsVisibleTo("OpenSekai.NextSekai")]` 的注释只说“播放打击音走原局的 note bus 和 cue 回退”，但实际授予的是整个 Game 程序集的 internal 可见性；`ReleaseMaterialAudio` 也从 internal 变 public，等于… | 保留 |
| 32 | M7 | `SceneSekaiRenderer` 的 8 个 renderer feature 被整体摘除，测试改为直接加载 feature 资产 | `Assets/Graphics/Rendering/SceneSekaiRenderer.asset:27-28`（`m_RendererFeatures: []`、`m_RendererFeatureMap:` 空）；被摘除的 8 个资… | 这些 tag 对应的 pass 不再执行（描边、睫毛、反射、透明 base、MusicItem）。同时 `RendererSettingsTests.SceneRendererLoadsEyelashPassAndOutlineCurve` 依旧是直接 `Load("Eyelash_1")` / `Load("SekaiCharacter… | 保留 |
| 33 | M7 | 局内首次使用 >100% 音量时向播放池对象 `AddComponent<AudioSourceGain>` | `Assets/Game/Runtime/OpenSekai.Game/Audio/AudioSourceGain.cs:36-50`（`SetBoost` 的 `AddComponent`）、`Platform/CriWare/CriAt… | `AudioSourceGain` 是在**局内、播放池对象上**懒加的，属于 GC 关闭窗口内的托管分配（每个池对象一次，数量有界）；且一旦加上就随池对象常驻，之后所有复用该对象的音源都要在音频线程回调一次托管 `OnAudioFilterRead`（boost==1 时只读一次 volatile 后返回，但调用本身仍在）。不致命，但违… | 保留 |
| 34 | M7 | `FramerateUtilityTests` 只恢复 `targetFrameRate`，把静态 `ActiveTargetFrameRate` 泄漏给后续用例 | `Assets/Tests/EditMode/Settings/FramerateUtilityTests.cs:14-26`（`SetUp/TearDown`）、`:55-63`（`SetFrameRate(120)` 后不再复位） | 与 AGENTS 明确提醒的“PlayMode/静态状态残留会让不相干 EditMode 用例失败”同类；这是本次新增的静态状态（`FramerateUtility.cs:25`）却没有对应的测试隔离。单跑本类不会暴露，CI 全量跑才会偶发。 | 保留 |
| 35 | M7 | iOS 原生查询每次调用都 `strdup`，托管侧声明成 `string` 且从不释放 | `Assets/Plugins/iOS/OpenSekaiWebView.mm:1189-1193`、`Assets/Plugins/iOS/OpenSekaiAudio.mm:63-65`；消费方 `Assets/Game/Runtime… | `DllImport` 对**返回值**的 `string`（默认 Ansi/LPStr）只做指针到托管字符串的拷贝，不会 `free`；IL2CPP 同样只 `String::New`。因此每秒泄漏一小块本机堆（无记录时约 3 B + 分配头，有 N 条下载记录时约 200·N B）。量小但确定、无上限，且这条路径在局内（GC 已关闭、… | 保留 |
| 36 | M7 | `CriAtomAudioRuntime.SetVolume(id, v)` 变成“按新音量重算 boost”并丢掉 `VolumeScale` | `Assets/Game/Runtime/OpenSekai.Game/Platform/CriWare/CriAtomShim.cs:1132-1150` | `Play` 写入的是 `_volume * clips[i].VolumeScale / boost`，而 `SetVolume` 写入 `_volume / boost`，多波形 cue 的层音量在第一次 `SetVolume` 后丢失；同时 boost 由新音量重算，若对象上已有别的并发音源（同一 GameObject 多 Audi… | 保留 |
| 37 | M8 | post-build 步骤对非 `.apk` 产物完全静默 | `Assets/Game/Editor/ReleaseSigningPostBuildStep.cs:37` | v1 挪到包首是"Android 17 上的用户被安装器拦下"这个真实问题的修复。这些分支下修复**不会执行**，而构建仍然是绿色的、日志里一个字都没有，只有 release.md 的手工检查项能发现（而且检查项写的是"第一个条目是 META-INF/MANIFEST.MF"，很容易跳过）。当前 `AndroidTargetArchite… | 保留 |
| 38 | M8 | `Apply` 的 finally 会顶替原始异常，产物用非原子覆盖写 | `Assets/Game/Editor/ReleaseSigningPostBuildStep.cs:98`、`:101` | 前者让日志里只剩一个 IO 错误，真正的失败原因（apksigner 的 stderr）被覆盖，发版时排障成本陡增；后者会在发布路径上留下半截 APK，而此刻所有自检都已通过。 | 保留 |
| 39 | M8 | 签名正确性测试只做到“字符串对得上” | `Assets/Tests/EditMode/Structure/ReleaseSigningGradleStepTests.cs:28`、`Assets/Tests/EditMode/Structure/ApkJarSignatureOr… | `ApkJarSignatureOrderTests` 本身是扎实的（解压后逐条比对字节与 `CompressedLength`、数据描述符用例、无 v1 时抛异常），但它**没有任何对齐断言**（`zipalign`/数据 offset），也没有覆盖 ZIP 注释与"已经是正确顺序"的幂等；`ReleaseSigningGradleSt… | 保留 |
| 40 | M8 | `issue_timeouts.py` 可能在没提醒过的情况下直接关闭，且无 403/次级限流重试 | `Tools/issues/issue_timeouts.py:86-96`（`urlopen` 一次失败即抛，整轮 sweep 中断）、`:161-165`（`close()` 先评论、再打标、再关闭） | 403 会让当天剩下的 issue 全部不处理（workflow 报红，可重跑，不产生错误状态）；而「评论成功、PATCH 失败」这一种组合，第二天会重新进入 close 分支（close 分支只看上一阶段的时间戳，不看自己是否已经评论过），同一个 issue 上会出现多条一模一样的「21 天没有收到验证结果」评论。 | 保留 |
| 41 | M8 | `PerformIosBuild` 会写脏仓库内的 `ProjectSettings.asset` | `Assets/Game/Editor/CliBuild.cs:46` | `SetApplicationIdentifier` 与 `PlayerSettings.iOS.buildNumber` 会落盘到 `ProjectSettings.asset`，而 `docs/operations/release.md:22` 要求出包前 `git status --porcelain` 为空；本地先出 ipa 再出… | 保留 |
| 42 | M8 | `WKDownload` 生命周期三处边角：块复用、`cancel:nil`、丢弃 completionHandler | `Assets/Plugins/iOS/OpenSekaiWebView.mm:464`、`:610`、`:624` | ①`failTask` 不清 `pendingDestinationBlock`，随后 `finishMetadataForTask` 会把**已经执行过**的块再取出来调一次，导致 `decideDestinationUsingResponse` 的 completionHandler 在下载已结束后被调用；②③WebKit 要求 de… | 保留 |
| 43 | M8 | iOS 音频只查询 `AVAudioSession` 从不设类别；查询失败时日志把“没查到”写成“原生 48 kHz” | `Assets/Plugins/iOS/OpenSekaiAudio.mm:34-66`（全文只有读，无 `setCategory`/`setActive`/`setPreferredSampleRate`）；调用点 `Assets/Gam… | (a) 全仓没有任何 AVAudioSession 类别设置，iOS 端沿用 Unity 播放器默认（Ambient/SoloAmbient 系），**拨到静音档整局没有声音**，对音游是可复现的体验缺陷；会话也没有明确的「可混音/可后台」策略，与 Unity 自身音频引擎的会话激活之间没有协调点。(b) 这个查询在 BeforeScen… | 保留 |
| 44 | M9 | `-ResultTiming` 对没有延迟统计页的样例也生成 timing 截图，得到重复的总评页 | `Tools/capture-screens.ps1:268-272`；`Assets/Game/Editor/OpenSekai/Screenshots/ScreenshotDriver.cs:399-405`；`Assets/Game/… | `ResultPage` 只有在 `result.HasScore && !result.IsAuto` 时才有第二页；`ShowPage(TIMING_PAGE, false)` 会把页码夹回总评页，因此 `result-auto-timing.png`/`result-loaderror-timing.png` 实际拍到的是总评页，但… | 保留 |
| 45 | M9 | iOS 资源包导入的临时副本从不删除 | `Assets/Game/Runtime/OpenSekai/App/UI/Packs/PackImport.cs:84-97`；`Assets/Game/Runtime/OpenSekai/App/Library/Storage/IosD… | `DiscardPicked` 的整个实现包在 `#if UNITY_ANDROID && !UNITY_EDITOR` 内，iOS 分支是空操作；每导入一个包就在应用容器里留下一个 ZIP 副本。对比同类的曲包导入 `LibraryImport.cs:52-72` 在 Android/iOS 都会 `File.Delete(path)`… | 保留 |
| 46 | M9 | iOS 选择器抛异常时不走 `onError`，与 `PickZip` 的契约不一致 | `Assets/Game/Runtime/OpenSekai/App/UI/Packs/PackImport.cs:17-18`、`48-53` | Android 分支会 `onError(e)` → `PackScreen` 显示 `DescribeImport(e)`；iOS 分支只 `onPicked(null)`，页面把它当“取消”，既不记录原因也不显示错误。`PackImport` 的类注释明确写“a picker that fails reports the except… | 保留 |
| 47 | M9 | 截图脚本临时切换选谱器视图后，恢复写在正常路径而非 `finally` | `Assets/Game/Editor/OpenSekai/Screenshots/ScreenshotDriver.More.cs:119-128` | `SetViewMode(Grid)` 已经通过 `LibraryPresenter.WritePreference` 写了 `PlayerPrefs` 并 `Save()`；异常跳过 126-127 行的恢复，开发机上玩家自己的 `picker.view` 被永久改成 Grid。下一张截图/下一次打开选谱器都会受影响。 | 保留 |
| 48 | M9 | `verify-structure.ps1` 的忽略文件链接检查在 git 不可用时静默跳过 | `Tools/verify-structure.ps1:136-151`、`337-339` | 前一种情况检查完全跳过、脚本仍因末尾 `exit 0` 成功，新增的保证在 CI 上变成“看似有、实际没有”；后一种情况开发者本地报错而 CI 通过（或反之），与注释声称的“missing from every other checkout”不一致。末尾 `exit 0` 还掩盖了 `git check-ignore` 的真实失败（128… | 保留 |
| 49 | M9 | `BrandIconExporter` 在非 Android 活动目标下静默跳过 Android 自适应图标 | `Assets/Game/Editor/OpenSekai/BrandIconExporter.cs:109-121` | 菜单仍然成功返回，但 `PlayerSettings.SetPlatformIcons(Android, ...)` 不再执行；Android 自适应图标保持旧图/空值。注释要求“run this menu with Android as the active target”，但代码没有检查/报错，操作者很容易在 Standalone 下… | 保留 |
| 50 | M10 | ADR 0006 的 iOS 修订说“内嵌浏览器不实现、入口隐藏”，实际已有 WKWebView | `docs/decisions/0006-android-only.md:42`；对照 `Assets/Game/Runtime/OpenSekai/App/UI/ServerChartDownloads.cs:52-56,100-108`… | 决策记录与实现/新文档互相矛盾。ADR 说“入口隐藏”，实际 `IsAvailable => true`，iOS 分支调用 `_OpenSekaiWebView_Open`，网页服务器和自动下载导入都可用。维护者可能因此不去测 iOS 网页服务器，或在别处删掉入口。 | 保留 |
| 51 | M10 | 术语表把规则版本写成 6，当前是 7 | `docs/reference/glossary.md:72`；对照 `Assets/Game/Runtime/OpenSekai.Game/Shared/Playback/PlaySessionContext.cs:22`、`docs/d… | 同一区间内 ADR 0004 已把版本改成 7，术语表却写 6；改计分/判定规则的人可能按 6 递增，造成版本号与历史记录混淆。 | 保留 |
| 52 | M10 | 判定设计文档引用已不存在的方法/字段名 | `docs/architecture/judging-design.md:49,320`（`JudgeDueComboPoints`）、`:405`（`SplitMeshBuffer` / `SplitMeshCount`）；对照 `Ass… | 文档给出的方法名在源码里不存在（全仓 grep 只有文档命中），排查会从错误入口开始；缓冲区字段实际是 `_meshSettingBuffer`（`_splitMeshCount + 10`），代码里也没有 `SplitMeshCount` 这个成员。 | 保留 |
| 53 | M10 | 文档里的交叉引用与用例名有 4 处失效 | 1. `docs/operations/testing.md:111` 写 `Live/ScoreGaugeCalculatorTests`，实际是 `Assets/Tests/Core/ScoreGaugeTests.cs:13`（类名也… | `ScoreGaugeCalculatorTests` 在 Test Runner 里选不到；`.ulf` 的说明会让人误以为授权文件未忽略；总键数维护会去找一个不存在的 AGENTS 数字。都是小问题，但都属于“下一个人按文档操作会白跑一趟”。 | 保留 |
| 54 | M10 | 新增 6 个宣传 GIF 约 26 MB 未登记进素材来源清单 | `README.md:17,23,29,35,41,47`、`docs/images/promo/*.gif`；对照 `docs/operations/asset-provenance.md:12`（“任何新增素材都必须先在这里登记来源与许… | 仓库首页/README 一次拉取约 26.1 MiB 的 GIF（3.4–5.7 MB/个），移动端和国内网络体验很差；素材清单没有这批文件的来源/许可记录，与本项目自己的发布前素材审计口径不一致。内容本身抽查过（`servers.gif` 中帧是“示例谱面站”和虚构曲名），没有第三方封面风险。 | 保留 |
| 55 | M10 | 帧预算文档仍把长帧阈值写死 25 ms，与实现的自适应阈值不一致 | `docs/coding-standards/12-ui-frame-budget.md:7`（`LongFrameLog.ResolveThresholdMs`） | 120 Hz 机器上实现把阈值降到约 11.25 ms（`min(25, max(10, 帧预算×1.35))`），文档仍说 25 ms；同区间的 `docs/operations/android-logs.md:36` 已改成自适应，两份文档互相矛盾，按帧预算文档做优化会放过一半的长帧。 | 保留 |
| 56 | M10 | 构建文档的“构建场景（按序）”只有 3 个场景，实际是 4 个 | `docs/getting-started/build-and-run.md:22`（对照 `ProjectSettings/EditorBuildSettings.asset:17-19`、`Assets/Game/Editor/CliB… | 缺 `Assets/Game/Scenes/NextSekaiLive.unity`：手工按文档排序会编出没有动态舞台场景的包，而 `CliBuild` 强制的 4 个场景与文档不一致。 | 保留 |
| 57 | M10 | 性能交接文档仍在描述已删除的实现 | `docs/operations/ui-performance-handoff.md:415`、`:418` | 两处代码在本区间已随 opensekai.com 内置浏览一起删除，文档却把它们写成现状，读文档的人会去 grep 不存在的方法；同类文档（`android-logs.md`）在本区间已同步更新，这一份漏了。 | 保留 |
| 58 | M9 | 删掉 revision 使用方后，`SongPackageSource` 的 revision API 成为孤儿 | `Assets/Game/Runtime/OpenSekai/Infrastructure/Packages/SongPackageSource.cs:51`（`WithRevision`）、`:59`（`ReadRevision`）；本区… | 全仓只剩定义、无调用；下次读这段代码会以为仍有版本校验，实际包安装已不再看 revision。属于死代码，不影响运行。 | 保留 |
| 59 | M3 | 练习 cut 前子点缺状态断言、`isSkip` 连接点缺手动命中用例 | `Assets/Tests/EditMode/Live/LiveLogicInputTests.cs:154-157`；`Assets/Tests/EditMode/Live/InteriorPointViewTests.cs:52`；实现… | 现在 pre-cut 子点是被 `SetStateUnnotice(Done)` 静默关掉的；用例只跳过它们、不断言它们的状态，一旦哪天它们退回 Wait/None（会留在判定列表里吃输入、产生提前命中），这条用例不会失败。isSkip 连接点则是本次语义变更里唯一没有手动输入覆盖的分支（只跑了 Auto）。 | 保留 |
| 60 | M3 | 测试维护性：失败提示指错文档、文件级 frameCount 白名单、sus 期望冻结同刻排序 | `Assets/Tests/EditMode/Live/AutoplayCompletionTests.cs:65`；`Assets/Tests/EditMode/Live/SingleTimeSourceTests.cs:36`；`Too… | 221 这个数实际写在 `android-device-gate.md:12`/`build-and-run.md:61-62`/`release.md:100`，提示里指的 `AGENTS.md` 根本没有；文件级 frameCount 白名单会让未来同类错误逃过 ratchet；expected.txt 把同毫秒 LongHoldCo… | 保留 |
| 61 | M3 | `LiveOrientationLock` 进入时强制 LandscapeLeft、退出时无条件 AutoRotation，设置关闭也无法解锁 | `Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/LiveOrientationLock.cs:14`-`:37` | 玩家如果正把手机横持在右方向，进局可能被强制写成 LandscapeLeft，画面翻转 180°；退出时 Release() 把方向无条件写回 AutoRotation，如果发行配置允许的方向集合不是两侧横屏，可能回不到进局前的策略。该设置是新增功能，这条路径没有单测（LiveStageFrameTests 只测几何）。 | 自 P2 降级 |
| 62 | M4 | 延迟统计页对 Next SEKAI 引擎局（及无采样局）永远空白，但标签照常出现 | - `Assets/Game/Runtime/OpenSekai/App/UI/Result/ResultPage.Pager.cs:89`（`_paged` 的门禁） - `Assets/Game/Runtime/OpenSekai/Ap… | `HasScore` 对这些局为 true、`IsAuto` 为 false，于是`PageTabs` 出现两页；点进去只有"这一局没有可统计的命中"、`平均偏移 —`、`统计键数 0`，没有任何提示说明这个引擎本来就不产出偏移样本。玩家第一反应是"数据丢了"。这不是崩溃，但它是主引擎上 100% 可复现的空页。 | 自 P2 降级 |
| 63 | M7 | 「界面音量 200%」只放开了 clamp，播放仍按 2 倍振幅 `PlayOneShot` 且不走 `AudioSourceGain` | `Assets/Game/Runtime/OpenSekai/App/UI/UiSound.cs:40`（`UI_GAIN = 2f`）、`:50-61`（本次把 `Clamp01` 改成 `Clamp(0, MAX_VOLUME)`）、`… | `AudioSource.volume` 从未设置（默认 1），`PlayOneShot` 的 `volumeScale` 直接等于 `2 × 设置值`：默认 60% 就已经是 1.2 倍振幅，100% 是 2.0，200% 是 4.0。引擎只夹负数、不夹上限（本机 Unity 文档：“Unity automatically clamps… | 自 P2 降级 |
| 64 | M8 | 签名重排后整个包的 ZIP 对齐没有任何校验，`release.md` 还把“apksigner 顺带对齐”写成了事实 | `Assets/Game/Editor/ApkJarSignatureOrder.cs:100`、`Assets/Game/Editor/ReleaseSigningPostBuildStep.cs:86` | 如果 apksigner 不重做对齐（或未来 build-tools 改了默认行为），发布包就是未对齐的：16 KB 页设备上 `libil2cpp.so`/`libunity.so` 无法直接从 APK 映射，只能退化到解压到临时目录（启动更慢、更占空间），`zipalign -c -P 16` 也通不过。仓库里对 1.1.x 的发布检… | 自 P2 降级 |
| 65 | M10 | 文档仍称 Next SEKAI 引擎不支持练习、段位、特殊模式，且动态舞台成绩不计 Rank | `docs/guides/server-chart-downloads.md:13`、`docs/architecture/native-next-rush.md:174`、`docs/operations/testing.md:136`；… | 用户被明确告知“不支持练习、段位和特殊模式”“成绩不计入 Rank”，而实际 1.1.0 起成绩计入历史/Best 30，HEAD 刚接入练习/区间、段位、无变速、死亡、完美模式。这会让人放弃已可用的功能，也会让后续维护者按错误边界做回归。 | 自 P2 降级 |
| 66 | M10 | README/用户指南仍称动态舞台与非零音符高度会“提示原因”，实际默认交给新引擎游玩 | `README.md:27`、`docs/guides/server-chart-downloads.md:13`；对照 `Assets/Game/Runtime/OpenSekai/App/Playback/NextSekaiEngine… | 这是 README 的卖点段落和用户指南的核心“兼容范围”说明。实际行为是直接开局，不是提示原因；玩家会以为游戏不支持这些谱面。 | 自 P2 降级 |
| 67 | M10 | `AGENTS.md` 的程序集表与构建场景表漏了 `OpenSekai.NextSekai` 与 `NextSekaiLive` | `AGENTS.md:9`（场景）、`AGENTS.md:48`（依赖方向）、`AGENTS.md:50-55`（程序集表）；对照 `Assets/Game/Runtime/OpenSekai.NextSekai/OpenSekai.Nex… | `CliBuild.PerformBuild` 要求 4 个场景，缺 `NextSekaiLive` 会直接抛 `Missing build scenes`；而现有文档只说 3 个场景。程序集表没有 `OpenSekai.NextSekai`，依赖方向也只写 `App → Game → Core`，但实际是 `App → NextSeka… | 自 P2 降级 |
| 68 | review-1 | 局内 BGM 音量未在 Next SEKAI 开局应用 | `NextSekaiLiveController.cs:170-176`；`LibraryEntryPoint.cs:47-49` | 冷启动直接游玩沿用 `SystemVolume.Bgm`，而非 `LiveVolume.Bgm` | 拆自 review-1 第 4 条 |

## 五、被推翻与降级的结论（不要再用）

**撤回（5 条）**：

- M3 P2-2 `HeadFlickNote` 当链尾必 Miss —— 加载器只把 `Tail*` 绑成判定链尾，`Head*` 链尾直接 Unsupported，状态不可达。
- M8 P2-1 关闭 iOS 浏览器导致下载落盘回调失效 —— `-download:decideDestinationUsingResponse:` 的 self 是 `dispatch_once` 单例，不是被 dismiss 的 ViewController。
- M3 P3-1 装饰条接触窗 —— 点会经 `Terminate → Finish → PublishResult` 发布；只剩计划 `:241` 已声明的晚侧边界，不算缺陷。
- M3 P3-5 TMP `SetText` 分配 —— `SetText(string,float)` 直写内部缓冲，不走 `string.Format`。
- M1 P3-7 索引 0 同时作哨兵 —— 引擎节点 `28980 = Greater(Get(4001,19),0)`，从 72 个 `*Note.preprocess` 可达；八个上游导出的 6,464 个命名引用里实体 0 全是 `Initialization`。

**降为 P3（7 条）**：M3 P2-4 朝向锁、M4 P2-1 延迟统计页、M7 P2-2 界面音量、M8 P2-4 ZIP 对齐、M10 P2-1/P2-2/P2-3 文档三连。

**升为 P1（1 条）**：M6 P2-2 日志写盘故障。

**恢复为 P2（1 条）**：M2 P2-3 练习区间（review-4 曾降 P3，review-5 给出剪辑入口后被证可达）。

## 六、仍然只能等真机或产品口径

- 真机：iOS 音频会话类别与静音键、iOS 落盘目录的备份行为、Android 存储故障下的日志表现、跨平台连续出包、WebKit 的取消/超时。
- 产品口径：剪辑练习“反复重开只能杀进程”是否接受（现按 P2）；诊断写盘失败是否必须保住分数（现按 P1）。
