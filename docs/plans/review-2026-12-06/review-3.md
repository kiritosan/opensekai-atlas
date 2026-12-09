# OpenSekai Atlas 代码审查复核（review-3）

基线为 `v1.0.0`（`7a3d6ed2`），审查对象为 `dev` 的 `505dcb4d`。逐条核对 [review-2](./review-2.md) 的 26 条 P2、63 条 P3、4 项汇总裁定和对 [review-1](./review-1.md) 的 6 条复核。原报告的统计按条目计数，本报告沿用其模块和条目编号，重复或同根因的条目标明关联。等级按当前版本的可达性和影响判断。

## 汇总

- **P1 仍是段位零血继承。** 已用当前 Core 程序集和仓库 `arc-test` 复现 0 血初始化成 1000。结束血量大于 0 时，段位保存失败并阻断续关。
- **review-2 的 26 条 P2 中，17 条维持（其中 M3 P2-1 有条件），7 条降为 P3，2 条撤回。** 撤回项是 `HeadFlickNote` 被原生加载器绑定成判定链尾，以及关闭 iOS 浏览器使下载管理器的弱引用失效。真机回放逐键对齐的删除仍列 P2，属于测试覆盖缺口。
- **review-1 的六条保留。** 原第 4 条拆成旋转锁 P2、局内 BGM 音量 P3。第 5 条的恢复条件、第 6 条的取消语义都需要按下文修订。
- 当前优先处理零血继承、发布时跨平台 AssetBundle 混用、默认开启的逐键日志及其 I/O 故障路径。Next SEKAI 的两个时钟问题适合一起修，仍应分别验收判定偏移和画面延迟。

## 一、review-2 新增 P2 逐条复核

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| M1 P2-1 自动演示 seek 重按滑条 | 维持 P2，触发有条件 | `SonolusAutoplay.Seek`（168–203）给跨 seek 的活跃接触重新设 `NeedsStart`。`Continue`（256–315）沿滑条坐标派发 `Started`，与 `BuildPlan`（417–425）把新接触放到场外的保护有差异。只有附近另一个音符处于可收按下的时间和空间窗口时才会抢判。源码证实这条输入路径，具体评级或损血取决于谱面和触点。 |
| M1 P2-2 seek 排序空队列 | 维持 P2，已复现 | `SonolusSoundEffects.SeekScheduled`（160–181）把 `_next` 推到 `_count` 后才调用按剩余区间排序的 `Sort`（273–277）。排入 4s、1s，seek 到 2s，实测过期的 1s 项仍悬在队列里，4s 才消费，单音示例中被最小间隔检查丢弃。其他音色或循环可迟到或被挡在区间边界之后。应该先排序 seek 要重新扫描的完整区间，二分查找依赖有序区间。已排过的后缀也不能代表全队列有序。 |
| M2 P2-1 画面延迟被忽略 | 维持 P2，已知限制 | `NextSekaiLiveController.cs:149–176,627–667` 和 `NextSekaiViewHost.cs:84–85` 显示设置随 boot 传入，但当前舞台绘制没有读取它。原条目的「判定偏移只移判定」也应修正，偏移同时作用于舞台。见本文复核 3。独立显示时钟不能直接用 `_timeline + V` 代替，需保留 chart/engine 时间域及变速、`BgmOffset` 换算。 |
| M2 P2-2 练习变速遗留长按光 | 维持 P2 | `PracticeTransport.cs:39–55,95–124` 的变速重建保留渲染器，普通跳转会额外 `ClearParticles`。`NextSekaiHitEffects.cs:182–194,227–232,261–266,480–505` 按句柄留住 pair，新运行时无法保证接管旧句柄。可以残留冻结特效及占用池容量。每次恰好泄漏一个、到第十次立即耗尽以及循环音一直静默，均随效果类型、句柄复用及后续事件而变。 |
| M2 P2-3 练习区间二次裁剪 | 维持 P2，附条件 | `PlayService.ResolveStagePracticeRange` 以音频总长和末键计算边界，`NextSekaiLiveController.AlignPracticeRange` 却以 `LiveTimelineSpan` 重新取界。`PracticePlayback.Restart` 对空交集立即置 `Completed`。尾部静音足够长、可听区间可取得且计划起点在实际终点之后时，`RecordResult` 路径可进 `Finish(Completed)` 并尝试记录零分练习。`RecordResult=false` 的剪辑或练习不应计入该后果。结果的总键数也可能仍来自初始 tally。 |
| M3 P2-1 RuntimeOnly 阻断引擎回退 | 有条件维持 P2 | `NextRushCompatibility.cs:39–47,122–124` 和 `NextSekaiEngineSwitch.cs:16–22` 的阻断前提已证实。Core 实测 `Initialization + Stage` 放行，加 `StaticStage` 后拒绝。这个实验只证明预检，当前样本仍未证明含这些内部实体的正式谱面应该放行，或上游可正确播放。现有测试同时放入未知 `FeverStartV2`，不能单独证明 RuntimeOnly 的拒绝理由。验证有效导出或上游语义后再调整策略。 |
| M3 P2-2 HeadFlick 当链尾必 Miss | 撤回 | `NextRushChartLoader.cs:790–815,1669–1680` 在把真实音符交给 `AddNoteListAndSetupChildNote` 前先要求 `IsBoundTailKind`，即 `Tail*`。`HeadFlickNote` 作为普通原生分段端点走独立头处理、借用几何端点或被拒绝。中间节点也用 `BorrowEndpoint`，额外 `BindComboTail` 同样检查 `Tail*`。下游同时具有 head/tail 标签的互斥现象存在，但报告给出的加载路径不能产生该状态。 |
| M3 P2-3 真机逐键回放断言被删 | 维持 P2（测试） | `5bda71cb` 删除 `TheDeviceRunReplaysToTheDevicesJudgments`。现有 `StallReplayTests` 仍取真实录制的 F/T 帧与触点做 stall 对照。回放归档另含 1821 条 J 和 1007 条 P，现有解析器未用它们做真机结果对照。重建匹配键时需区分同拍同轨同类对象及新增自动点，可优先用稳定谱面标识，再加同组序号或角色。 |
| M3 P2-4 原生朝向锁状态恢复 | 降 P3，真机方向待测 | `LiveOrientationLock.cs:14–37` 将非 `LandscapeRight` 的读值落为左横屏、退出写回 `AutoRotation`，没有保存原方向策略。当前 `ProjectSettings.asset:11,61–64` 本来就是只允许两侧横屏的自动旋转。未证实真机在锁定时会返回 `AutoRotation`，也未找到本局中可以关闭此设置却要求即时生效的入口。跨端验证右横屏开局和退场即可区分风险。 |
| M4 P2-1 结算延迟统计空页 | 降 P3 | `ResultPage.Pager.cs:89` 按手动且有成绩显示页签，`NextSekaiLiveController.Finish` 没附 `WithTiming`。无采样页已有明确空态和 0 键数，成立的是该引擎缺采样、页签未区分无能力和本局无样本。段位走自身结果流程，部分练习不发布通用结算。 |
| M4 P2-2 预览素材索引异常没有降级 | 维持 P2 | `MaterialPackStore.cs:336–349,399` 在主索引及备份无法载入时可抛异常。`PreviewNoteLook.cs:69–98`、`PreviewLaneLook.cs:35–61` 的内部捕获主要保护单个媒体读取，面板 `LoadLookAsync`（202–247）也未捕获外层 `JsonException` 或 `InvalidDataException`。首开可在 `SetLook` 前退出，`TimingPreviewLane.PlaceNotes` 因 look 为空跳过音符。 |
| M5 P2-1 无封面反复触发更新 | 维持 P2 | `SonolusLevelInstaller.cs:176–196,256–275,862–872` 对比远端非空封面与安装索引空封面，状态持续为 `Outdated`。封面失败、格式不支持或用户跳过时成立。远端原本也无封面时两个 null 会匹配。最好保留选择跳过的资源身份，再区分需要重试的封面错误。 |
| M5 P2-2 刷新无法跳过详情缓存 | 维持 P2 | 服务器列表默认构造 `SonolusLevelPage`（`ServerScreen.cs:331`），页面 Refresh 和首载共用 `LoadDetails`（`SonolusLevelPage.cs:100–105,424–447`）。`SonolusClient.GetLevelAsync`（49、108–121）在 300 秒内复用详情。应让显式刷新走网络并回写缓存，保留普通翻页的复用。可注入详情委托的其它入口需按各自委托判断。 |
| M5 P2-3 浏览封面和试听串缓存 | 维持 P2，依赖坏声明 | `SonolusCoverCache.PathOf`、`RemoteCovers`、`SonolusPreviewCache.NameOf` 用声明的十六进制 hash 作磁盘键，命中未复验字节。复用哈希或未更新哈希时可串图、试听或卡在旧版本。安装的 `ReadCachedCover` 会验 hash，但用户仍可确认保留不符的封面，所以「入库必正确」超出证据。 |
| M5 P2-4 段位自动安装不接受哈希例外 | 维持 P2 | `DanSongPreparation.cs:57–83` 省略 `confirmMismatch`，`SonolusLevelInstaller.VerifyAsync`（793–809）对必需文件没有同意即抛错。先在详情页确认并装好后可以复用本地包。修复应明确段位流程是提供同一确认，还是引导先下载，不能在后台自动接受不符文件。 |
| M6 P2-1 默认日志逐键分配、写盘 | 维持 P2 | `NoteBase.cs:759–760`、`JudgmentScheduler.cs:617–623` 在默认开启的 Judge 类别格式化字段。`LiveTrace.cs:218–233,291–304,335–336` 同步记录 Unity 日志、环形缓冲和开启 AutoFlush 的文件。默认热点成本成立，系统调用次数、脚本堆栈成本和可见掉帧仍应以 Player profile 测量。 |
| M6 P2-2 日志故障反复开流 | 维持 P2 | `LiveTrace.cs:307–350` 开流失败后每条日志都会再试。若失败在创建目录，`RoundId` 尚未生成；若在文件打开后段失败，`_logFilePath` 已缓存，重试沿用原轮次 ID。因此删除「同局多个轮次 ID」的推断。另需一并处理已打开流的 `WriteLine` 抛错，该调用在 `Write` 内未捕获。 |
| M7 P2-1 点击校准采样范围 | 维持 P2，已修正触发描述 | `TapCalibration.TryMatch` 先选择最近拍再看 ±125 ms，故残差离当前拍超窗可能无样本，靠近相邻拍时也可能得到错误方向的样本。Core 实测 150/300 ms 被拒，400 ms 被归到下一拍且报告 −100 ms，500 ms 被归为下一拍 0。扩大窗口只能改善一部分无样本问题，无法消除跨拍歧义。 |
| M7 P2-2 200% UI 音量削顶 | 降 P3，听感待测 | `UiSound.cs:40,84` 确实给 `PlayOneShot` 传 `2 × Volume`，200% 对应传 4，未走 `AudioSourceGain`。此外的 2 倍系数在区间基线已存在。大于 1 的增益有削顶风险，具体取决于音源峰值及混音余量，不能从参数推出 50% 以上统一削顶或响度不变。 [Unity PlayOneShot](https://docs.unity.com/en-us/engine/6000.0/script-reference/unityengine/audiosource/playoneshot) |
| M8 P2-1 关闭 iOS 浏览器丢失落盘回调 | 撤回 | `OpenSekaiWebView.mm:449–469` 的 `self` 是 `OpenSekaiDownloadManager` 单例，与被关闭的 `OpenSekaiWebViewController` 是不同对象。JS 回调（948–964）成功或返回错误都调用常驻管理器的 `finishMetadataForTask`，活动任务持有 webView。若 WebKit 始终不回调，仍缺超时兜底，属于另一条待真机验证的路径。见 M8 P3-6。 [Apple 下载目标回调](https://developer.apple.com/documentation/webkit/wkdownloaddelegate/download%28_%3Adecidedestinationusing%3Asuggestedfilename%3Acompletionhandler%3A%29) |
| M8 P2-2 iOS 下载文件驻留和备份 | 维持 P2，修正重试与上限 | `OpenSekaiWebView.mm:130–145,383–419` 使用 `Documents/Downloads`，未排除备份。`ServerChartDownloads.cs:71–80,140–204` 仅成功导入才清理，重新打开服务器会清 `_attempted` 并允许重试。长度未知时已有逐秒实际字节轮询取消，但导入串行进行时暂停轮询，限额存在越过窗口；「只在写完才检查」「只能重装回收」均超出证据。 [Apple 文件系统指引](https://developer.apple.com/documentation/foundation/using-the-file-system-effectively) |
| M8 P2-3 iOS/Android 共用 AssetBundle 输出 | 维持 P2 | `CliBuild.cs:31–53` 只有 iOS 命令先 `BuildForTarget`，共享 `Assets/StreamingAssets/data`。`AssetBundlePreBuildStep.cs:38–64` 只验清单和时间，后置检查文件数。顺序执行两平台构建可把 iOS 产物装入 Android，编辑器构建按钮另有重建路径。当前没有运行跨平台构建，“背景或音效消失”的真机表现未验。 |
| M8 P2-4 APK ZIP 对齐检查 | 降 P3，发布护栏 | `ReleaseSigningPostBuildStep.cs:62–98` 重排后只验签名及条目顺序。SDK 36.0.0 对本地 1.0.0、1.1.3 运行 `zipalign -c -P 16 -v 4` 均通过，`resources.arsc` 已对齐，`.so` 当前压缩存放。文档中“顺带做 16 KB 对齐”不足以当发布保证，不能据此反推当前包未对齐。应验最终包，需要改填充时在重新签名前做。 [Android zipalign 文档](https://developer.android.com/tools/zipalign?hl=en) |
| M10 P2-1 Next SEKAI 模式及 Rank 文档 | 降 P3 | `server-chart-downloads.md:13`、`native-next-rush.md:174` 和 `testing.md:136` 的现状/覆盖描述应跟实现同步。计划文档的 S2「不可上 Rank」是历史验收口径，后文 `:280` 已记载取消。当前成绩是否进 Best 30 仍受正常 Ranked、模式和有效成绩条件约束。 |
| M10 P2-2 README 和指南兼容范围 | 降 P3 | `README.md:27` 仍写动态舞台、非零高度一律提示原因，`NextSekaiEngineSwitch` 默认开启并可接管预检允许的动态谱和部分原生拒绝谱。保留对开关、兼容预检和引擎支持范围的约束。 |
| M10 P2-3 AGENTS 缺程序集、构建场景 | 降 P3 | `AGENTS.md` 漏新场景与依赖支路。`CliBuild.cs:19–25,64–70` 的报错针对四个硬编码场景的文件不存在，手工配置漏项的构建也可能只是少打场景。现行图上 App 还直接依赖 Game/Core，补图时应保留这些边。 |

## 二、review-2 新增 P3 逐条复核

### M1 · Next SEKAI 引擎核心

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · Spawn 复用实体残留 | 有条件成立 | `SonolusPlayRuntime.Evaluate.cs:788–804` 只拷实参，复用时未清该实体剩余 memory/data/shared。Python 参考实现初始化完整块。尚无当前 pinned 关卡读到残留的复现。 |
| 2 · 未 despawn 实体不计 Miss | 有条件成立 | tally 固定总键数、`Update` 只接收 `STATE_DESPAWNED`。若有计分键一直未进入该状态，控制器末键超时仍可结算，分项少于总键数。应先证明有通过预检的谱面触发该情况。 |
| 3 · 时序操作码为占位 | 成立，升级风险 | `SonolusPlayRuntime.Evaluate.cs:576–583` 是恒等/常量，`SonolusGraphCheck` 允许加载。解压当前 `EnginePlay.bytes`，四个相关操作码出现 0 次。 |
| 4 · Auto 连击口径 | 成立 | `SonolusJudgmentTally.cs:176–196` 先用引擎评级推进连击、再折算 Auto 计数，原生 `ScoreLogic` 默认 Auto 不保连。限定默认 Auto 显示口径，Rank 资格不受影响。 |
| 5 · 自定义评级阈值 | 有条件成立 | tally 固定 `ScoreGauge.Standard`，原生按 `MusicData.Score` 构建。当前自建谱 boot 没有自定义 S/A/B/C 阈值，差异会在外部配置进入此路径时生效。 |
| 6 · 上游字段硬编码 | 部分成立 | 运行时加载没有验证索引，升级错误会错读字段。但 pinned 引擎有 `NextSekaiAutoplayTests` 与 `NextSekaiModeTests.InputIntervalOffsetsMatchThePinnedEngine` 等布局检查，另有 golden 输出比对。 |
| 7 · 索引 0 同时作哨兵 | 有条件成立 | `SonolusTimelineBounds.cs:130–134,175–188` 和 `SonolusAutoplay.cs:480–486` 不跟随 0。应先用真实导出确认上游允许一条合法的目标链接指向实体 0，且不会同样把它当默认值。 |

### M2 · Next SEKAI 运行时与动态舞台

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · ViewHost 退出未走基类 | 部分成立 | `NextSekaiViewHost.OnExit` 只清自身拥有的视图资源及 `ViewLeadSeconds`。控制器另有 GC、分辨率、局内音乐和音效清理，原生出口也会清 `HasVisualLatency`。需要核实异常销毁路径或未来共用旋转锁时的配对清理，现有代码不支持「上一局画面延迟必泄漏」的断言。 |
| 2 · 自动分辨率固定 Low | 成立 | Controller 和 ViewHost 明确传 Low，原生会按 `MVQualityType` 区分 High。背景 RT 有自己的画质路径，任一档位在设备上的实际尺寸仍取决于 DPI 和上限。 |
| 3 · `-Prepare` 与压缩夹具 | 部分成立 | `next-sekai-baseline.ps1:51–68` 和操作文档本来就把原始关卡导出到 `.utmp`，该参数从未承诺更新仓库关卡夹具。真正缺口是更新夹具的压缩/提交步骤需要单独做，而 baseline 对输入文件字节的 hash 会受重压缩影响。 |
| 4 · 无视图回退网格顺序 | 有条件成立 | `NextSekaiQuadRenderer.cs:76–82` 与 `NextSekaiQuadMesh.cs:28–49` 未显式设分层顺序。正常有 ViewHost 走打击特效路径。舞台覆盖加法粒子属于无视图回退的渲染风险，需观察实际排序。 |
| 5 · 转场失败残留 boot | 成立，与 M6-2 重复 | `PlayService.cs:187–211,301–315` 发布后异常时回收 material，`NextSekaiBoot.cs:73–86` 只有 `Take` 可以清槽。异常分支可留下持有已释放资源的 boot，受理后被外部转场替换则需单独验证。 |
| 6 · stage 视图缺 NativeBgmOffsetSeconds | 成立，影响有限 | `LegacyLiveBootAdapter.CreateStageViews` 未复制 `Create` 的赋值，`LiveFrontView` 进行音频到谱面的换算可见两个 BGM 起点口径。当前 Next SEKAI 舞台音符、判定不由原生视图时基驱动。 |

### M3 · 原生判定与 Live 运行时

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · 装饰条接触窗到条尾截止 | 记录为既定规则 | `HoldPointNote.AdvanceBarContact/Terminate` 与 `LongNote.Points.cs:21–42` 证明条结束强制结算，点仍发布。计划也明确条存在期是接触上限，暂无法认定是缺陷。保留晚侧边界测试机会。 |
| 2 · BPM 和缺失拍数边界 | 部分成立 | `NextRushChartLoader.cs:339–347,1690–1695` 的原生有效 BPM 上界是 `float.MaxValue`，极大 BPM 可生成近重叠时间。`60 / 1e38` 仍非零，问题是时间分辨率和密度。缺失 `#BEAT` 取 0 是有注释的上游语义。 |
| 3 · 摩擦划尾懒分配 | 成立 | `FrictionFlickNote.TailJudge` 首次访问 new，`FlickTailJudge` 自带指针数组。这是每个首次使用尾键的成本，实际分配位置取决于是否提前访问。 |
| 4 · Finish 后舞台相机被重新启用 | 成立 | `Background2DView.Finish`（545–549）关相机，却未修改 `_stageMoving/_stagePaused`。仍启用的动背景组件下一次 `Update`（412–445）可重新打开。 |
| 5 · 触点 TMP 格式化每次分配 | 撤回 | 此项目锁定的 UGUI/TMP 实现中，`TMP_Text.SetText(string,float)` 直接填内部字符缓冲，`AddFloatToInternalTextBackingArray` 没有走 `string.Format`。首次扩容等开销需实测；显示条件是诊断设置，组件本身没有从发行构建排除。 |
| 6 · cut 前状态、isSkip 手动测试 | 成立（测试） | `LiveLogicInputTests.cs:154–157` 跳过 cut 前子点，未断言 `Done`。定位到的 `isSkip` 专项用例侧重转换、显示或 Auto，缺该分支的专门手动输入验收。 |
| 7 · 221 提示、白名单、同刻顺序 | 部分成立 | `AutoplayCompletionTests` 提示去改未记 221 的 `AGENTS.md`；`SingleTimeSourceTests` 的文件级例外确实比调用点宽。`sus-p2-6/expected.txt` 固定同刻顺序的事实成立，是否属于偶然顺序要看该排序是否是所测转换契约。 |

### M4 · App 界面

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · 预览面板静音恢复绑 IsOpen | 成立，触发需验证 | `TimingPreviewPanel.cs:152–199` 改全局 `AudioListener.pause`，且 Dispose 有 `IsOpen` 门槛。`LibraryModal.IsOpen` 在有 canvas 时读取 `activeInHierarchy`，先禁用父节点再销毁可跳过恢复。正常 Cancel/Save 会恢复。 |
| 2 · 自定义音符贴图每次回读 | 成立 | `PreviewNoteLook.cs:37,120–156` 内置 bounds 有缓存，资源包 look 每次构建会 `Blit/ReadPixels/GetPixels32`。具体耗时和与节拍器首响的相对时机需实测。 |
| 3 · 建议文案未说明延迟类型 | 部分成立 | `ResultTimingView.AdviceFor` 只说「设置里的延迟」，设置页首层显式显示音频延迟。两者的调整目的可能不同，应点名目标项。`TapCalibration` 明确用点击误差建议音频延迟，原报告不能仅凭采样公式认定改音频延迟一定错。 |
| 4 · 选谱无候选文案 | 成立 | `DanLibraryPicker.cs:127,193` 先筛候选再算总数，曲库非空但全被筛掉时会显示「还没有曲包」。 |
| 5 · 新 UI 测试覆盖 | 部分成立 | `TapCalibrationTests` 覆盖数学，`ResultPageTests.cs:273–331` 覆盖结算页实装、统计和文案。缺的是预览面板生命周期和异步交互、柱图动画取消。源码行数不能换算为未覆盖行数。 |
| 6 · 首开同步补完分帧 | 成立 | `LibrarySettingsPanel.OpenTimingPreview` 停止预建后，`TimingPreviewPanel.Open` 先同步跑剩余 `Steps`。部分首次点击会在本帧承担未建组件及音频准备成本。 |
| 7 · 隐藏后 Reveal 未取消 | 成立，另有混跑证据 | `ResultTimingView.Dispose/Settle` 会取消，但 `ResultPage.Hide` 只取消自身时间线并停用对象。若只隐藏且没有同步销毁，已经启动的柱图动画会在后台继续到完成。EditMode 混跑已观察到 `ResultPage.Block.Apply` 与 `ResultTimingView.Grow` 写入被销毁的 UI，证明测试退出路径也漏了动画清理；Player 的销毁回调另需验证。 |
| 8 · 返回关闭下拉音效 | 成立 | `ClipsScreen.cs:249` 统一播放 Close，`DanLibraryPicker.Back` 可能只合上分组/排序下拉。 |

### M5 · Sonolus 服务器与安装

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · 封面磁盘缓存无上限 | 成立 | `SonolusCoverCache` 按资源生成文件路径，`RemoteCovers` 写盘。内存并发和单个响应限额不限制累计磁盘大小，未见该目录的常规淘汰逻辑。 |
| 2 · 内置浏览删除后残留 | 部分成立 | `ServerChartDownloads` 的入口说明与 `ServerListPage` 的旧域名/平台分支有陈旧信息。现有 iOS/Android 共用网页入口与外部服务器路由仍然是活代码，清理应按调用逐支核对。 |
| 3 · 试听 hash 长度不限制 | 成立 | `SonolusPreviewCache.NameOf` 对全十六进制串未校验长度，服务器给超长串可导致路径错误。只在该声明持续且同一路径反复使用时表现为持续不可用。 |

### M6 · 播放流程与诊断

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · 大帧计入曲库空闲 | 有条件成立 | `MenuIdleFramerate.Evaluate` 累加未截断的 `unscaledDeltaTime`，一次超过阈值的样本足以降帧。当前没有捕捉到场景第一帧实际携带整段加载时间，故保留为条件风险。 |
| 2 · 动态舞台静态槽未回滚 | 成立，合并 M2-5 | `NextSekaiBoot` 残留是主要资源问题。`PlayHistoryRecorder.Current` 也未在该失败分支复原，但通常仍指向 App 共享 recorder，未见独立存档损害。 |
| 3 · 帧诊断相机标签增长 | 成立 | `LongFrameLog.cs:71,144,458–467` 字典用 Camera 实例作键，关闭诊断才清。一段长会话反复销毁相机会留下托管键与字符串，独立于原生 Camera 资源销毁。 |
| 4 · iOS 选择器缺超时兜底 | 有条件成立 | `IosDocumentPicker.cs:21–36` 只由插件回调结束任务，未加超时。插件正常选中、取消均有回调，挂起/系统打断后回调丢失和持续 busy 尚未实机证明。 |
| 5 · Game 友元边界扩大 | 成立（维护） | `AssemblyInfo.cs:10` 对整个 NextSekai 程序集开放 internal，`FreeLiveBootData.ReleaseMaterialAudio` 公开。依赖方向仍从 NextSekai 指向 Game，属于接口面积与所有权的维护问题。 |

### M7 · 设置与时间校准

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · Scene renderer 移除 8 个 feature | 记录为有意变更 | `ac59b346` 清空 `SceneSekaiRenderer.asset` 的 feature 列表，`RendererSettingsTests` 显式断言空列表并区分 UI renderer。资产结构变化属实，未提交丢失画面的当前复现。 |
| 2 · 高音量首次 AddComponent | 成立 | `AudioSourceGain.SetBoost` 首次需要 >1 的增益会给目标加 filter，`CriAtomShim.cs:736` 能在播放池路径触发。成本集中在每个对象首次满足条件时，也可能已在开局前预热。 |
| 3 · 帧率测试静态值未恢复 | 成立（测试） | `FramerateUtilityTests.cs:14–26,55–63` 恢复 `Application.targetFrameRate`，未复位 `ActiveTargetFrameRate`。后续存在读取方，未观察到具体失败顺序。 |
| 4 · iOS strdup 查询每秒泄漏 | 证据不足 | ObjC 返回 strdup 与 C# `extern string` 属实，但 helper 的 `String::New` 只说明转换本身，不说明 P/Invoke 生成 wrapper 的最终所有权。需要查看 iOS 的两个实际 wrapper 是否释放返回指针，或用 Instruments 验证。音频查询也不沿用下载轮询频率。 [Unity P/Invoke wrapper 说明](https://unity.com/blog/engine-platform/il2cpp-internals-pinvoke-wrappers) |
| 5 · CriAtom SetVolume 忽略层增益 | 成立，暂时无调用 | `CriAtomShim.cs:736,1132–1150` 首次播放乘各层 `VolumeScale`，重新设音量不保留该因子。用法搜索只有定义，当前没有已知的运行影响。 |

### M8 · 平台插件与发布

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · 签名后处理静默跳过非 APK | 成立，范围是未来产物 | `ReleaseSigningPostBuildStep.cs:37–51` 对非单个存在的自定义签名 APK 提前返回。当前官方单 APK 不触发，AAB 不直接承担顺序扫描器安装 APK 的契约。 |
| 2 · 清理覆盖异常、产物复制非原子 | 成立 | `ReleaseSigningPostBuildStep.cs:98–101` 的 finally 可以再抛，覆盖原错误，`File.Copy(...,true)` 失败可留下发布路径上的不完整文件。 |
| 3 · 签名测试缺对齐与端到端 | 成立（测试） | `ReleaseSigningGradleStepTests` 是结构/字符串测试，`ApkJarSignatureOrderTests` 已实际解包比字节和压缩长度，但无实际 SDK 对齐验收、ZIP 注释或顺序已正确的幂等覆盖。与 M8 P2-4 相关。 |
| 4 · Issue 关闭和 403 重试 | 部分成立 | `issue_timeouts.py:168–193` 遇到缺失且到期的提醒会先发提醒并 return，因此正常配置下不会跳过整条提醒链。网络调用无次级限流重试。`close` 先删等待标签再 PATCH，若只 PATCH 失败会留下开着但已失去 sweep 等待标签的 issue；若删标签之前失败，重跑才可能重复评论。 |
| 5 · iOS 导出写 ProjectSettings | 成立，有条件 | `CliBuild.PerformIosBuild` 填缺失的 bundle ID，并与 Android version code 同步 iOS build number。值发生变化时才可能落成 tracked diff。 |
| 6 · WKDownload 回调收尾 | 部分成立 | `failTask` 没清 awaiting 与 pending block，失败后 JS 回来仍可能触发一个已经过期的 destination 回调，或在 JS 不回调时留下捕获 task 的循环。源码不能证明之前已执行同一个 block。`cancelId` 确实直接清 pending block；需测等待目标时取消的 WebKit 行为。Apple 明确允许 `cancel:nil`。 [Apple WKDownload.cancel](https://developer.apple.com/documentation/webkit/wkdownload/cancel%28_%3A%29) |
| 7 · iOS AudioSession 和 48 kHz 日志 | 部分成立 | `OpenSekaiAudio.mm:34–66` 只读会话信息，托管失败路径回退 48 kHz。静音键的实际行为取决于 Unity Player 会话类别与配置，需要真机确认。原生探测值与回退值在诊断命名上应区分。 |

### M9 + M11 · 工具、fixture 与资源包导入

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · 无统计页也生成 timing 截图 | 成立 | `capture-screens.ps1:268–272` 为选中样例生成 timing 变体，`ScreenshotDriver.cs:399–405` 直接跳页，`ResultPage.ShowPage` 会把 Auto/无成绩夹回总评。 |
| 2 · iOS 资源包副本未清 | 成立 | `PackImport.DiscardPicked` 只有 Android 实现。锁定的 NativeFilePicker iOS 以导入/复制模式返回路径；资源包托管流程没清理该副本。确切驻留周期由系统及 provider 的临时文件管理决定。 |
| 3 · iOS 选择器错误冒充取消 | 成立 | `PackImport.cs:45–53` 捕获异常后调用 `onPicked(null)`；Android 用 `onError`。同步异常在 iOS 只留日志，没有按契约报告给 PackScreen。 |
| 4 · 截图异常时不恢复选谱偏好 | 成立 | `ScreenshotDriver.More.cs:119–128` 仅在正常路径恢复 `picker.view`，临时切换走会持久化的 `SetViewMode`。截图环节一旦抛异常就可能留下 Grid。 |
| 5 · 忽略链接检查悄悄跳过 | 成立 | `verify-structure.ps1:136–151,337–339` 在 Git 不可用时略过，在 Git 错误时忽略 stderr 和最终退出状态。本地全局忽略、仓库私有忽略也会影响判定。 |
| 6 · 非 Android 活动目标跳过自适应图标 | 成立 | `BrandIconExporter.cs:109–121` 用 `UNITY_ANDROID` 条件编译。菜单完成不能证明 Android 自适应图标被更新，注释已说明手动运行的目标要求。 |
| 7 · revision API 无调用 | 成立（维护） | `SongPackageSource.WithRevision/ReadRevision` 只余定义。安装逻辑删去 revision 后，旧序列化字段的兼容仍可保留，孤儿入口可单独清理。 |

### M10 · 文档与仓库治理

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · ADR iOS 浏览器 | 成立 | `0006-android-only.md:42` 仍称隐藏入口。`ServerChartDownloads` 和 iOS 插件已有 WKWebView 接线，包含网页下载和自动导入路径。 |
| 2 · RulesVersion 6/7 | 成立 | `glossary.md:72` 写 6，`PlaySessionContext.RULES_VERSION` 和 ADR 0004 写 7。 |
| 3 · 判定实现引用过期 | 成立 | `judging-design.md:49,320,405` 指向已不存在的 `JudgeDueComboPoints`、`SplitMeshBuffer`、`SplitMeshCount` 名称。 |
| 4 · 测试文档、授权忽略与测试提示 | 部分成立 | `testing.md:111` 的测试类名与实际 `ScoreGaugeTests` 不符；`:296` 的「未专门忽略」与 `git check-ignore -v -- a.ulf` 命中 `.gitignore:158` 冲突。221 的错误来源提示已见 M3-7。parked 项应比对实际测试属性，报告未提供完整第四项的测试名，无法据此确认。 |
| 5 · 宣传 GIF 登记 | 成立 | `docs/images/promo` 有 6 个 GIF，实测 27,417,068 字节（26.15 MiB），来源表没有这一组。网络加载体验和素材许可在此处仍是独立问题。 |
| 6 · 帧预算文档阈值 | 成立 | `12-ui-frame-budget.md:7` 写固定 25 ms，`LongFrameLog.ResolveThresholdMs` 使用刷新率自适应阈值。120 Hz 的公式结果约 11.25 ms。 |
| 7 · 入门构建场景 | 成立，与 M10 P2-3 同步修 | `build-and-run.md:22` 列三场景，`EditorBuildSettings.asset` 和 `CliBuild` 都列第四个 `NextSekaiLive`。 |
| 8 · 旧性能交接段落 | 成立，作为历史记录保留 | `ui-performance-handoff.md:415,418` 提到已删除的 `OpenSekaiSiteClient.ReadAsync` 和 `ServerScreen.FinishStepsAsync`，现在查不到实现。标注当时版本和现行入口即可保留测量史。 |

## 三、review-2 汇总裁定复核

| 原裁定 | 本轮复核 |
| --- | --- |
| 1 · 撤回「装饰条末项永不结算」 | 同意撤回。`LongNote.State` 在进入 Done 时调用 `SettleComboPointsAtEnd`，遍历包含末项。余下的接触晚窗受条结束约束，`judging-design.md:236` 已明确这一口径。 |
| 2 · RuntimeOnly 两引擎拒绝，实谱可达待确认 | 同意保留条件。合成对象已能改变预检结果，但测试样本的分类路径不能证明把内部实体当谱面实体载入是有效行为。 |
| 3 · ZIP 对齐统一 P2 | 调整为 P3。现成包通过 SDK 检查，确认的问题是缺独立发布门禁和文档过度承诺。 |
| 4 · 哈希保留按 P2 | 同意。手工删包可以恢复，不清除成绩记录。真正需要补的是保留后的原地重拉能力和失败状态提示。 |

## 四、对 review-1 六条复核的复核

| 编号 | 裁定 | 证据与修订 |
| --- | --- | --- |
| 1 · 零血进入下一首变 1000 | P1 维持 | `SonolusJudgmentTally.cs:83` 将显式 0 折成 1000，本轮用 `arc-test` 再现，初始总键数 17。`DanChallengeService.cs:172–198,225–227` 已把上首剩余生命传入并在存档失败后停止续关。`DanHistory.cs:105` 在第二首结束时生命大于 0 才触发拒绝；恰好再耗到 0 时可以继续，但这一首仍额外获得了可消耗生命。 |
| 2 · 完美模式自动重试累积运行时 | P2 维持 | `NextSekaiLiveController.cs:697–703,953–971` 从活动局自动 Retry，再经 `:310,368` 新建运行时，`:1182–1195` 不会为这条路径恢复垃圾回收。支持连续重试产生积压的结论。报告列出的每次 4/5.5 MB 是估算，随实体、语音、渲染与池大小变化，本轮没有 Player 内存测量。 |
| 3 · 判定偏移同时移动画面 | P2 维持 | `Step/StepFrame`（`NextSekaiLiveController.cs:627–667`）让解释器在扣完判定偏移的同一 engine 时间内判定并生成四边形，`:607` 的 HUD 等视图仍用 `_timeline`。1× 手动局 +100 ms 会使舞台绘制相对未移时的层晚约 100 ms；命中触点也会换算到偏移后的时钟。review-2 对最终链路的修正成立，功能上还需要单独实现 M2 P2-1 的画面延迟。 |
| 4 · Next SEKAI 漏旋转锁和 BGM 音量 | 拆为 P2 + P3 | `BaseLiveController.cs:202–205` 两项都应用，`NextSekaiLiveController.cs:170–176` 与 `NextSekaiViewHost.OnAwake` 没有执行对应逻辑。默认旋转锁 P2。音量 P3，`LibraryEntryPoint.cs:47–49` 设 `SystemVolume.Bgm`，`LibrarySettingsPanel.cs:783–788` 的保存路径可改为 `LiveVolume.Bgm`。因此条件是当前 SoundManager 仍持有菜单或其它旧增益，冷启动是明确例子。 |
| 5 · 哈希不符副本无法原地补下载 | P2 维持，并修正两轮的表述 | 核心前提是远端当前身份与安装索引按 `StateOf` 仍匹配。服务器曾宣告 H，本地保留不符的文件，之后远端实际文件修到 H 且声明仍为 H，会卡在 Installed；声明换成不匹配的新值通常会转 Outdated。声明变化无需被自身字节校验为真就能改变状态，所以 review-2 的「只有同时改正声明才能自愈」太绝对。还需区分音频仅通过格式头检查、正式开局解码可能失败。`SongPackageManager.DeleteEntry` 删包和解除跟踪，不删成绩。 |
| 6 · Android 资源包先整文件复制 | P2 维持 | `ShareExportHelper.java:37–38,123–143,164–213` 对资源包接受 `*/*`、给读取线程 `Long.MAX_VALUE`，`MaterialPackArchive.cs:21–22` 事后才按 33 MiB 拒绝。现有 `copy` 接口可以接收上限，需在入口提供该值。600 秒的 `Abandon` 标记结果作废，不中断线程，完成时会丢弃临时文件，卡在 I/O 仍会占用空间。`pending` 在 `OnActivityResult` 就清了，原生层本来允许新请求；另有 `PackScreen.cs:574–576` 对已销毁页面早退时漏掉缓存清理。 |

### 复核阶段的整体判断

1. review-1 六条都有当前源码证据。它的范围是有重点的抽查，两轮对测试通过范围、真机行为和未审代码的推论都应限于实际证据。
2. review-2 的新增 P2 涵盖 M1–M8 与 M10。它对原生判定、日志和平台分支补足了很多覆盖，但两项运行时故障在追到上游类型守卫与实际对象所有权后应撤回。
3. 当前本地能读到 review-1 写出的 EditMode、PlayMode 两份 XML，分别为 143/143、2/2。review-2 当时没跑 Unity，与本地现在能核对报告并不矛盾；这两份记录也不覆盖已删的真机逐键结果对照。

## 五、验证记录与边界

- Core 直接执行 9 条已编译用例（NextSekaiMode、SonolusSoundEffects、TapCalibration）；全部通过。这一轮另跑的小实验覆盖了零血初始化、乱序排程 seek、RuntimeOnly 预检差异、点击匹配的跨拍样本，并读取了 pinned 引擎操作码和真机回放记录类型。
- Android SDK 36.0.0 对本地 `Builds/1.0.0/OpenSekai.apk` 和 `Builds/1.1.3/OpenSekaiAtlas-v1.1.3.apk` 检查 ZIP 对齐均通过。`aapt2 dump xmltree` 确认两包 `extractNativeLibs=true`。这两份包是历史产物。
- 第一轮定向 Unity EditMode 批处理已进入 Test Runner，150 秒超时，无 XML。逐键诊断使 Unity 项目日志增长到约 2.18 GB，保留在本地忽略目录 `Logs/Editor.log`。随后缩小范围，移除开销大的判定回放和谱面加载组，用单独日志重跑。
- 第二轮 EditMode 混跑 122 项，114 过、8 未过（`TestResults/review-3-editmode.xml`）。失败都计在 `SonolusInstallIndexTests`：7 项被结算动画的 `MissingReferenceException` 打断（栈指向 `ResultPage.cs:504`，同一日志也有 `ResultTimingView.cs:266`），1 项收到早先异步任务未观察的 404。单独重跑安装测试 20/20（`TestResults/review-3-sonolus-isolated.xml`）。混跑结果说明测试之间有异步清理问题，无法据此认定新出现了 8 项安装回归。
- 文档结构、程序集边界、Markdown 链接和资源路径检查通过。逐条表格核对为 26、63、4、6 条。
- Android/iOS 真机验收、iOS IL2CPP 生成 wrapper、跨平台连续出包和 Android Player 的 GC/音频测量均待验证。
