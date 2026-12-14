# 测试

工程使用 Unity Test Framework（`com.unity.test-framework` 1.9.0）。测试分两层：

| 层 | 位置 | 运行环境 | 用途 |
| --- | --- | --- | --- |
| EditMode | `Assets/Tests/EditMode` | 编辑器、不进包 | 纯逻辑、文件 IO、数据契约 |
| PlayMode | `Assets/Tests/PlayMode` | 播放模式 | 曲库场景装配冒烟 |

两个测试程序集都是 `autoReferenced: false`、`defineConstraints: ["UNITY_INCLUDE_TESTS"]`，EditMode 还额外限制为 `Editor` 平台，因此**不会进入 Android 包**。

## 怎么跑

编辑器已打开时，默认在项目根目录用 `Tools/run-tests-in-editor.ps1`（PowerShell 7）。它先编译，编译失败就只列出错误，不跑测试。测试跑完只输出总数和失败用例（消息加指向项目代码的堆栈），完整 JSON 写到 `TestResults/editor-<mode>.json`。两种模式都走异步运行，脚本只读这一轮写入的状态文件（`Temp/pipeline_test_status.json`），所以不会把上一轮的结果当成这一轮的，长时间的运行也不会撞上 CLI 自身的请求超时。退出码 0 表示编译通过且所选用例全部通过。

```powershell
pwsh -NoProfile -File Tools/run-tests-in-editor.ps1 -Filter PressOwnershipTests   # EditMode；不带 -Filter 跑全套
pwsh -NoProfile -File Tools/run-tests-in-editor.ps1 -Mode playmode
pwsh -NoProfile -File Tools/run-tests-in-editor.ps1 -Mode all -IncludeExplicit     # 先 EditMode 后 PlayMode，含 [Explicit] 用例
```

几点注意：

- 跑完 PlayMode 后，残留的静态状态会让不相干的 EditMode 用例失败（`StallReplayTests`、`LiveContextTests`、`ShopPageTests`、`NextRushChartLoaderTests`）。先跑 EditMode，或者先 recompile 触发一次域重载。
- PlayMode 各测试类在同一个运行里依次执行，场景和 `DontDestroyOnLoad` 对象会留给后面的类。加载了 Library 场景的测试类要加 `[UnityOneTimeTearDown]` 调用 `LibraryTestScene.Leave()`，换回空场景并关掉菜单音乐。否则菜单音乐会淡入，混进音频用例从监听器读到的输出；场景里留着名为 Library 的场景时，`SceneManager.CreateScene("Library")` 也会报错。这类问题单独跑某个类时不出现，只在全量运行时出现。
- 从 Bash 用 Windows `powershell -File` 启动这些脚本会无声卡住，要在 PowerShell 7（`pwsh`）里运行。

怀疑编辑器加载的代码和磁盘上的源码不一致时（例如截图退出 Play 模式后复测），可以先跑 `Tools/verify-editor-scripts.ps1`（需要 PowerShell 7.3 以上）。它比对游戏、编辑器与测试程序集实际加载的模块 ID、匹配的 PDB，以及其中每份项目 C# 源码的 SHA-256，也核对新增和删除的脚本。`-Repair` 在发现过期源码时定向导入并复验；省略它就只检查。源码清单取自 `Library/Bee` 里模块 ID 相同的编译器原始 PDB，因为 Unity 后处理过的 PDB 会漏掉只有枚举或接口的文件；`Library/Bee` 里找不到那次编译时才退回后者，这时这类文件会被误报。这一步不是日常必需。

```powershell
pwsh -NoProfile -File Tools/verify-editor-scripts.ps1 -Repair
```

### 脚本异常时的原始命令

`run-tests-in-editor.ps1` 本身出问题、需要排查时，直接用 Unity CLI 驱动已打开的编辑器：

```powershell
unity command script recompile                          # 只是提交编译请求
unity status --until-ready                              # 域重载期间 CLI 会断开，在这里等，不要轮询 eval
unity command script recompile_status --result-only     # 要看到 status: completed|up_to_date、failed: false；errors 直接列出编译错误
unity command test run --mode editor --filter <测试或类名>      # EditMode；不带 --filter 跑全套
unity command test run --mode playmode --async-tests true --timeout 420   # PlayMode 必须异步（参数用连字符）
unity command test status --result-only                 # 轮询到 status: completed
```

- 带 `[Explicit]` 的长流程用例要另加 `--include-explicit true`。
- 新一轮测试跑完前，`test status` 显示的还是上一轮结果。先核对总数和测试名再信它。
- 编译错误看 `recompile_status`，不要去 `Logs/Editor.log` 里找，里面混着以前编译留下的旧错误。

Unity 命令行（`unity test`）会另起一个编辑器实例，**与本机已打开的编辑器互斥**，所以日常用工程内的桥接菜单：

1. 编辑器里 `OpenSekai/Dev/Run EditMode Tests`（或 `Run PlayMode Tests`）。
2. 结果写到 `TestResults/editmode.xml`（或 `playmode.xml`），控制台打一行
   `[Tests] Finished: passed=… failed=… duration=…`。

> **PlayMode 的报告拿不到。** 进播放模式会触发域重载，`TestRunnerBridge` 注册的回调随编辑器脚本域一起被销毁，`RunFinished` 不会回来，所以 `playmode.xml` 不会生成。PlayMode 用例请用 Test Runner 窗口跑，或关掉编辑器后用下面的 `unity test --mode PlayMode`。EditMode 不受影响（不重载域）。

也可以在编辑器已打开时用脚本触发（自动化、CI 前置检查）：

```csharp
OpenSekai.EditorTools.TestRunnerBridge.Run("EditMode", "TestResults/editmode.xml");
```

需要独立进程时（CI、没有打开编辑器），先关闭编辑器再跑：

```powershell
unity test . --mode EditMode --output TestResults/editmode.xml --report-format nunit,junit
unity test . --mode PlayMode --filter "OpenSekai.Tests.PlayMode" --retries 1
```

报告是 NUnit 3 XML，可以直接被 CI 的测试面板读取。

### 结构与缺失脚本基线

```powershell
pwsh -NoProfile -File Tools/verify-structure.ps1
pwsh -NoProfile -File Tools/verify-structure.ps1 -CheckProjects
unity run . --non-interactive -- -executeMethod OpenSekai.EditorTools.MissingScriptAudit.Run
```

结构检查覆盖文档链接、标题锚点和空运行时目录。`-CheckProjects` 在 Unity 重新生成 IDE 项目后检查 `.csproj` 中的源码引用。
Unity 扫描将缺失脚本的资产路径、GUID、fileID 和数量写入 `TestResults/missing-scripts.tsv`。
打开编辑器时也可运行 `OpenSekai/Dev/Audit Missing Scripts`。清理前保存一份扫描结果，清理后再运行并比较。

## 覆盖范围

EditMode：

- `Core/HitTimingTests`：结算页「延迟统计」的数据。准时带（±1/120 s）不算偏早偏晚、平均值与标准差、空局、日志扩容与重置、最远一次命中落在末柱、8 ms 分柱的边界和柱的主判定档。界面这一半在 `App/ResultPageTests`（翻页、自动演奏没有第二页、横滑翻页而竖滑不翻、调整建议的文案）。
- `Core/TapCalibrationTests`：设置里「预览调整」的点击判定，包括匹配最近音符的 ±900 ms 窗口（拍距 2 秒，大音频延迟也采得到样本）、判定延迟对误差的影响、点按音符的判定档、最近 16 次的平均值与标准差，以及「修正音频延迟」的取整和钳制。预览轨道与面板本身在 `App/TimingPreviewTests`：开、关、再开时点击、命中、标记、音符和 `AudioListener.pause` 都复位，打开前已有的暂停原样归还，过线的音符在匹配窗内停在判定线上（标记不出掩膜），音符是否还画着按判定时钟（与点击匹配同一个时钟）判断、和「此刻点击还算不算它」逐点一致，画面延迟与判定延迟取正负都一样；流速 12 时匹配窗里有一段点击找不到已出现的音符、不计入，遮挡后面的音符也不计入，结算页延迟统计柱的展开与收起幂等。
- `Core/TimingCompensationTests`：三个时机补偿各自移动哪条时钟（音频延迟只移背景音乐播放位置、画面延迟只移画面、判定偏移只移判定）、组合后键与条身共用一条画面时钟、时钟不小于 0、取值钳制、旧帧数迁移的符号，以及 `ViewProgress` 的规则（在途键提前且不过线、在线/越线的键不动、负提前、无提前或无窗口不变）。`Live/ViewLeadTests` 在真实音符与 `LongNoteView` 上固定同一规则；`Settings/LiveSettingsStoreTests` 固定旧值迁移只发生一次、已有毫秒值优先、三个值往返保存。
- `Core/AudioOutputPlanTests`：音频输出配置的选择。改到设备原生采样率；混音块对齐到硬件 burst 的整数倍、不低于 128 帧、且永不变大；设备给不出有效值时保持原配置。真机上的实际结果看 `[AudioOut]` 日志（`AudioOutputTuning`）。
- `Core/NextSekaiStageGoldenTests`：Next SEKAI 引擎（`OpenSekai.Core/NextSekai/` 的 Sonolus 游玩模式解释器）与上游参考实现逐帧一致。8 张上游测试关卡跑完整个时长，在采样帧上比对关卡数据、实体字段与判定框、镜头与动态布局、每块舞台的共享内存和全部绘制调用。`ScriptedTouchesMatchUpstream` 另有 3 张关卡喂入脚本化触点，比对到每个音符的判定。改 `NextSekai/` 下任何文件、`Assets/Game/Resources/NextSekai/` 或升级上游后必跑；基准怎么来、失败怎么查见 [Next SEKAI 引擎编译与几何基准](next-sekai-baseline.md)。
- `Core/NextSekaiAutoplayTests`、`Core/SonolusJudgmentTallyTests`：动态舞台的自动播放（8 张关卡每个计分音符都是 Perfect；`target_time` 和判定框的内存位置与引擎布局一致；Trace、Flick 旁 0.1 秒处有 Tap 时，自动播放多出的按下不被 Tap 抢走，手指先移出舞台再抬起）和计分（自动播放得 1,000,000，Auto 与原生 `ScoreLogic` 一样断连、伪 Perfect 模式才保持连击；评级按谱面自己的阈值；不按时只有避开的伤害音符得分；每个音符触发一次 `Judged`，所加分数之和等于总分；`Close` 把局终仍未结算的音符记 Miss，各类计数之和等于总连击）。`NextSekaiAutoplayTests` 另查加载期的音符布局校验（导入字段占用固定下标、没有一个音符有合法判定区间时拒绝加载）和谱面里手写的引擎管理器实体（7/8/85）丢弃无害。改 `SonolusAutoplay.cs`、`SonolusJudgmentTally.cs`、`SonolusPlayRuntime.VerifyNoteLayout` 或升级上游后必跑。
- `Core/SonolusSoundEffectsTests`：动态舞台的音效按 Sonolus 的规则播放（同一音效在最小间隔内只播一次；排定的音效按时间顺序在到点那一帧播出；排定的循环音按时开始和停止；结束时停掉所有循环音、丢弃未播的排定；暂停时循环音停掉但保持打开，继续时重新起播，排定的音效留在队列里；暂停期间被停止的循环音不再起播；重置后旧的排定清空，同一音效的最小间隔从头算；没有声音的音效报告缺失、从不播放）。再用上游测试关卡跑两遍：打开 `#EFFECT_AUTO` 时，引擎在预处理时把每个音符的音效排在它的时刻，每个音符时刻都有音效、在到点那一帧播出；关闭时在判定那一帧播；两种情况下长条的循环音都会停掉。改 `SonolusSoundEffects.cs`、`NextSekaiSoundOutput.cs` 或升级上游后必跑。
- `Core/SonolusParticlesTests`：动态舞台的粒子用局内打击特效图集画出。上游引擎的每个效果名都有画法，带音符种类或颜色的名字取对应的配色；效果在时长结束时熄灭，循环效果直到销毁；销毁一个效果不影响其他效果的句柄；画出的格子都在效果四边形之内、取自图集里的一格；上游测试关卡和彩色关卡自动播放到底，期间生成了效果（含长条的循环效果），最后全部熄灭；每个画出的效果都对应一个资源包 `hitFx` 槽位（`SonolusParticleSlots`，槽位光和拖尾除外），覆盖除 Great、Good、受伤闪屏和拖尾外的全部槽位，按种类和颜色取槽位；效果的四边形带着它的纹理层。改 `SonolusParticleStyle.cs`、`SonolusParticles.cs`、`SonolusParticleSlots.cs`、重画 `tex_note_common_all_v2.png` 或升级上游后必跑。
- `Core/SonolusPlayRuntimeTests`：解释器的运算语义，以及关卡数据里指向不存在实体的引用按 0 读（Next SEKAI 编辑器把 `editorName` 写成这种引用），无限循环在回调循环预算用尽时报错而不卡死，未实现的 `TimeTo*` 时间函数在加载期被拒绝。改 `SonolusPlayRuntime*.cs`、`SonolusGraphCheck.cs` 后必跑。
- `Core/NextSekaiSkinTests`：动态舞台用音符皮肤的美术绘制。上游每个精灵名都映射到图集里有效的区域（只有预览和整块音符精灵报告缺失），按颜色重染的音符、trace 和箭头取对应颜色的那套美术，黑色压暗；`next_sekai.png` 的尺寸与 `NextSekaiSkinLayout` 一致，仓库里两套皮肤的图与 `ArtSource` 的生成结果相同，箭头尺寸与 `flick-arrows.csv` 一致，区域互不重叠；本体重切后端头宽度等于皮肤的端头宽度，窄音符对半分；`SonolusQuadBatch` 合并本体切片、单独画落单的切片、按 z 稳定排序，舞台各块按深度分条取纹理行，判定线两端保持比例、过短时两端各取一部分，判定线的渐变条不画，长条边轨在四边形内且透明度跟随设置；测试关卡跑 20 秒，纹理坐标都在图集内；材质包音符槽位表（`NextSekaiSkinSlots`）的键都是材质包的音符槽位、区域互不重复，覆盖除伤害摩擦节点外的全部音符块和箭头。改 `SonolusSkinMap.cs`、`NextSekaiSkinSlots.cs`、`SonolusSpriteStyle.cs`、`SonolusQuadBatch.cs`、`NextSekaiSkinLayout.cs`、`ArtSource/Tools/StagePieces.cs` 或重画 `next_sekai.png` 后必跑。
- `EditMode/NextSekai/NextSekaiServerSampleTests`（`[Explicit]`）：把一批下载的服务器谱面按真实路径逐张走一遍（读谱、兼容预检、读成 Sonolus 关卡、去掉忽略的实体、预处理、自动播放到结束），按结果分类写到 `TestResults/next-sekai/server-samples.tsv`。读不了或跑不完的谱面算失败，自动播放没全 Perfect 的只列出。社区谱面不入库：环境变量 `OPENSEKAI_NEXT_SEKAI_SAMPLES` 指向本地目录，每张谱面一个子目录，内含 `level-data.json.gz`；`OPENSEKAI_NEXT_SEKAI_SAMPLE_FILTER` 只跑名字含该字符串的谱面。改解释器、自动播放、兼容预检或升级上游后，有样本时跑。
- `PlayMode/NextSekaiLiveTests`：`NextSekaiLive` 场景从开局数据自动播放到结算，得 1,000,000；舞台单独画和放在局内视图（背景、HUD、结算特效）里各跑一遍，后者还核对舞台由前景相机画出、局内视图的开局数据成为保留的开局数据（资源包音效从这里取）、开局数据里材质包的点按音符画到了舞台的图集上、材质包两个长条特效槽位共用的图集多建了一个粒子网格（`NextSekaiParticles1`，排序同内置粒子）；画面写到 `TestResults/next-sekai/`。自动播放期间有粒子，结束后清空；放在局内视图里时粒子网格在舞台之上（`sortingOrder` -94），舞台单独画时也在舞台之上（`NextSekaiQuadRenderer.PARTICLE_SORTING_ORDER`），并且先经过曲目信息页、期间时钟停在开局前。`APauseHoldsTheRunAndARetryStartsItOver` 在局内视图里自动演奏到 3 秒时暂停：暂停卡片出现，时钟和粒子不动，继续后倒计时 3 秒、从暂停处接着走；再暂停后重试，从头打到 1,000,000。`TheViewsDrawOnTheStagesViewClockWith{APositive,ANegative}VisualLatency` 设 ±120 ms 画面延迟，核对局内视图画在音频时间加画面延迟上、与舞台的绘制时刻相同（差 `bgmOffset`），且仍得 1,000,000。`EveryEngineClipHasAHitSound` 加载内置音效包后核对上游的每个音效都映射到局内的打击音，自动演奏不用空按音。改 `OpenSekai.NextSekai` 程序集（时钟、渲染、视图、音效、粒子、结算）或着色器 `next-sekai-quad.shader` 后跑。
- `PlayMode/NextSekaiSkinPatchTests`：材质包的音符图在 GPU 上画到动态舞台图集的对应区域，读回逐像素核对：点按单元格整块换成材质包的图、首末空行和留边透明，箭头按 `NoteSlice`（从上往下量）取对的那一半且上下不颠倒，长条条身换掉，没换的区域保持原图；材质包没有舞台用到的槽位时不建渲染纹理。改 `NextSekaiSkinPatch.cs`、`next-sekai-skin-patch.shader` 或 `LiveNoteSkin.TryGetArt` 后跑。
- `Charts/ChartDocumentTests`：深拷贝、`Migrate` 的版本与事件过滤、空值容忍、`HasPlayableNotes`。
- `Charts/ChartJsonTests`：JSON 往返、旧类型名映射（`MusicScoreMakerData` → `ChartDocument`）、`MusicId` 覆盖。
- `Charts/ChartTimelineTests`：tick ↔ 秒（120 BPM 4/4 基准）、往返一致性、`ConvertMusicScoreInfo` 排序。
- `Charts/RuntimeChartDefinitionTests`：空文档/空分数、有 tick 无音符、`HasPlayableNotes` 的三个条件、转换后音符数与文档一致。
- `Packages/SongPackageStorageTests`：目录名生成（空白折叠、裁剪、空标题回落；标题按 UTF-8 截到 120 字节，不拆代理对，截断后末尾的 `_` 和 `.` 去掉）、12 位短 id、`SongPackage` 的派生路径与 `MusicId` 稳定性。
- `Packages/ChartFileReaderTests`：写读往返、`MusicId` 打戳、迁移、缺失文件、null 参数、拒绝非谱面扩展名。
- `Playback/PlaySessionTests`：四个 `ArgumentNullException` 守卫、session 字段保持同一引用、`PlaybackSettingsSnapshot` 与后续编辑解耦。
- `Live/ScoreLogicTests`：1/7/64/221/348/1000/2019 音符全 Perfect 严格合计 1,000,000、Perfect/Great/Good/Bad/Miss 的 100%/85%/50%/20%/0%、技能倍率、装饰音符不计分、连击在 Great 及以上累加、空谱基分为 0。
- `Core/ScoreGaugeTests`：S/A/B/C 阈值、gauge 单调与夹紧。
- `Core/LocalizationTests`、`Localization/LocalizationFilesTests`：界面多语言（[ADR 0008](../decisions/0008-gettext-localization.md)）。PO 读取（上下文、续行、转义、复数形式；空的、`fuzzy` 的、复数缺一条的条目和废弃条目不计；条目之间不空行也能分开；坏行报出行号、其余照读）；语言选择（只开放简体中文时一律回到中文，伪语言只在开发版出现，保存的选择优先、其次系统语言、再次英语）；各语言的复数规则；查找按回退链走到原文，`L.In` 不切换界面就能查另一种语言，上下文分开查，参数按 InvariantCulture 格式化，复数按查到条目的那种语言取形式，占位符对不上的译文退回原文并报警告；`L.Eyebrow` 在中日韩语言显示英文单词、其他语言显示副标题译文、没有译文时退回单词；伪语言加括号和填充、不破坏占位符和富文本标签；日语译文在词组边界插零宽空格（句读点、括号、助词和送假名、占位符与标签），只改日语目录，`Punctuation` 在日语里的拼接处也带。`LocalizationFilesTests` 另查随包的每个 `.po.txt` 都导入成 `TextAsset`、解析无错、`Language` 和 `Plural-Forms` 与语言表一致，加载器在编辑器里能切到伪语言、未开放的语言回到中文，`WordingManager` 保留的键经 `L` 取文本。改 `OpenSekai.Core/Localization/`、`LocalizationStartup`、`WordingManager` 或 `.po.txt` 文件后跑。
- `App/SettingsLanguagePageTests`：设置卡片的「语言」页每种可选语言和「跟随系统」各占一行、整行可点，只有当前生效的那行带对勾，「画面」页不再有语言下拉框；点另一种语言先弹重启确认框、用所选语言写，确认前不保存，关掉确认框语言不变。改 `LibrarySettingsPanel` 的语言页、`LanguageSwitchPanel` 或 `LibrarySettingRows.AddChoice` 后跑。重启本身（`LibraryRestart`、`AppRestart.java`）只能在真机上验。
- `Localization/LanguageFontsTests`：按语言排版（[字体](../reference/fonts.md#日语字形)）。日语界面把 JP 字体放在同字重的 SC 前面，两个 `SDF_Base` 空壳的 fallback 跟着换，回到中文后换回；其他语言（含伪语言）只用 SC；JP 资产随包是空图集，行高、基线和采样字号与 SC 一致，源字体含日文字形、不含拉丁字母；韩语界面按词断行，日语按词组（只在零宽空格处换行，切到中文后汉字恢复逐字断行），其他语言按字；日语的句读点、长音、小写假名、重复符号不在行首；固定宽度按钮放得下时不改字号，放不下时缩小但不小于 75%，改字号后下限跟着变；中文正文字距在中日韩语言保留、其他语言归零，大写点缀不受影响。改 `LanguageFonts`、`FontAssetManager`、`LibraryUi` 的字体或字距、`FitWidth`、`LocalizationStartup`、禁则字符文件或 JP 字体后跑。
- `Sonolus/SonolusTextLanguageTests`：英语界面下的 Sonolus 文本。标准常量按 PO 取译文，冒号和括号用半角带空格，`##LOCALIZE` 先取界面语言，单位和相对时间（含 UntitledCharts 的「2m ago」）按数量取单复数，发布方词表只在简体中文界面用、其他语言显示发布方原文，请求的 `localization` 参数跟随界面语言。中文下的文本语法由 `SonolusProtocolTests.RendersTheSonolusTextGrammar` 固定。改 `SonolusText.cs` 或 `SonolusClient.Localization` 后跑。
- `App/MaterialSlotCatalogLanguageTests`：英语界面下的资源包页面名称。分类表读出时才翻译（重置回中文后又是中文标题和英文眉题），非中日韩语言的分类眉题显示副标题，拼出的槽位名逐段翻译（方向箭头加宽度、分数数字），`UiText.List` 用语言自己的列表分隔符。改 `MaterialSlotCatalog.cs` 或 `UiText` 后跑。
- `App/RankingTiersLanguageTests`：阶位名的一行。中文名后跟英文名，英语界面只显示译名、不带英文，`LatinName` 不随语言变。改 `RankingTiers.cs` 后跑。
- `App/AchievementShopLanguageTests`：英语界面下的成就和商店名称。成就表和头像表读出时才翻译，带编号的成就名翻译名字、保留「 · 编号」，奖牌名同样翻译；按语言缓存的系列文案在语言变回中文后重建；商店页签名和头像名随语言切换。改 `AchievementGoals.cs` 的名字读取、`AchievementCopy`、`AchievementSeriesCopy` 的缓存或 `ShopCopy` 后跑。
- 抽取脚本和译文检查不需要 Unity，在 `Tools/verify-structure.ps1` 里跑：`Tools/l10n-extract.ps1 -Check` 确认 `Tools/l10n/messages.pot` 和各语言 PO 与代码一致；抽取脚本对 `Tools/fixtures/l10n-extract/` 的样例代码和旧译文，输出必须等于其中的 `expected.pot`、`expected-en.po.txt`（字面量和 `+` 拼接、上下文、复数、眉题、`L.Mark`、三种位置的 `// L10N:` 注释、多行文本和转义、保留的译文、原文改过时标 `fuzzy` 并记 `#|`、删掉的条目进废弃区）；每个译文的占位符、富文本标签和首尾空白与原文一致。改 `Tools/l10n-extract.ps1` 或 `Tools/lib/Po.psm1` 后，先在临时目录对样例重跑，确认差异符合预期再更新这两个期望文件。
- `Live/PlayResultTests`：`IsAllPerfectClear` 的六种边界、`KindText`、`PlayResultHandoff` 单槽语义。
- `Charts/RuntimeChartConverterTests`：七类 `noteBaseType` 到具体 Note 的映射、长条是「一个 root + hold 子节点」、连接音符并入同一 root、装饰音符不参与计数、Critical 保留类型、BPM 事件进时间轴、只有链头成为 root、孤立尾巴被丢弃、悬空 `nextConnectionId` 不致命、环形连接抛 `InvalidDataException`、FrictionLong 对折叠成 `FrictionHideLongNote`；自动中间点每个 1/8 小节格点都生成，本条自己的连接点所在格点也不避让（与上游一致）。
- `Live/InteriorPointJudgingTests`：长条中间点的四种形态（见[中间点的四种形态](../architecture/interior-point-kinds.md)）。`Tools/fixtures/grid-connections` 经转换器和 `LiveHarness` 固定：隐藏连接点所在格点照样有自动点并计入总连击，可见连接点和它下面的自动点各判一次、各计一次，总连击等于实际判定点数、全 Auto 为 1,000,000。**动到 `AddComboNote`（JSON 或 SUS）、`LongNote.BuildJudgedPoints` 或 `LiveUtility.CalculateTotalComboCount` 时必须跑它**，连同 `AutoplayFrameSkipTests`、`AutoplayCompletionTests`、`SusChartSnapshotTests`。
- `Live/InteriorPointViewTests`：用 `Tools/fixtures/attach-points` 固定附着点（`isSkip` 的连接点，编辑器里的「添加中间点」）在正常游玩中画出、车道落在条身上、被判定并计连击，全 Auto 为 1,000,000；隐藏连接点不画。**动到 `ConnectionNote` 的可见与判定条件、`NoteBase.IsSilentMarker` 或 `LiveNoteFrame.PreviewPractice` 时必须跑它**。
- `Live/NoteSpeedRatioTests`、`Live/NegativeSpeedSectionTests`：负流速和零流速下键从什么时候开始画（`NoteSpeedRatio.FindApproachStart`）。最后一趟总要画；更早的一趟只有从上沿滚进来、又从上沿滚出去时才画（IF = Infinity 里停住再推回去的键，社区版也画）；停在判定线上不算越线；越过判定线之前的、以及被一次跳变（50 ms 内扫过整个显示窗口）甩出屏幕之前的都不画（DEINOS PHAINEIN 第 32–42 小节）；跳变把键甩进屏幕时，从跳变那一刻起画（DEINOS 的 -325 之后被推回上沿的键，社区版也画）。`NegativeSpeedSectionTests` 用 DEINOS 真实谱面固定反转后的前进键不会在反转之前出现、条身不画到判定线下方，用 `Tools/fixtures/stop-and-push-back` 在 6.0 和 10.6 两种流速下逐帧固定停住的键留在原处，以及键被推回屏幕外时同押线跟着消失，不留在轨道尽头；用 `Tools/fixtures/instant-key` 固定在判定时刻才跳进屏幕的键（流速 200 × 音符速度 10000，Designant.）起画时刻舍入到判定时刻时，限制后的提前量不能为零，否则谱面一开头它就以进度 1 停在判定线上；用 `Tools/fixtures/reversed-slide-point`（整首流速 -4 的滑条，中间一个可见连接点，不按）固定连接点过了判定时刻、还没判 Miss 的几帧里，位置停在判定线上，`LongNoteView` 的缩放也不超过 1（1.1.0 反馈的巨大菱形：缩放写在位置的夹取之前）。**动到 `FindApproachStart`、`LiveNoteFrame.CalcTimeOffset`、`NoteLineView` 的起画判断、`PairNoteLineView` 或 `LongNoteView.Move` 时必须跑它们**。
- `Packages/PlayHistoryRecordTests`：旧记录（无 `chartHash`/`rulesVersion`/`sessionId`）仍可反序列化、新字段回落、新记录往返、未知字段忽略。
- 文件导入的加载界面与选择器（改 `FileTaskPanel`、`AndroidDocumentPicker` 或任一导入入口后跑）：`Packages/AndroidBackupPickerTests` 固定选择器没打开、关闭后无应答、复制超时和中途取消的处理，`LibraryPresenterTests` 固定曲包导入的进度与结果，PlayMode 的 `FileTaskPanelTests` 固定加载卡第一帧就完整显示。选择器本身只能在真机上验证。
- `Packages/SongPackageManagerTests`：新建/列出/删除/复制、导出 `.oskp` 后导入回读、导出归档里含 `manifest.json` 与 `score.json`、导入的副本沿用 manifest id 但拿到新目录、坏包与缺失文件的处理。
- `Settings/LiveSettingsStoreTests`：缺文件默认值、保存读回、自动建目录、从 120 Hz 改为跟随屏幕后重启生效、坏 JSON 回落、`null` 路径拒绝；舞台大小和位置默认是设计位置、往返保存、越界值钳制。
- `Live/LiveStageFrameTests`：舞台位置设置（[舞台位置与大小](../architecture/live-runtime.md#舞台位置与大小)）。变换与反变换互逆；特效着色器的 `ShaderClip` 在透视和正交投影下都画到变换说的位置；缩放平移后，画在某个像素上的每条轨道，在该像素触摸时解析回同一条轨道、同一判定线高度；只缩放时判定线中点不动；默认设置不建节点、不改触摸。PlayMode 的 `NextSekaiLiveTests.AMovedStageIsDrawnWhereTheSettingsPutIt` 固定 Next SEKAI 舞台节点的位置和缩放、判定字和连击跟着舞台走、满分不变、离开场景后变换清回恒等。改 `LiveStageFrame`、`LiveStageRoot`、触摸来源的屏幕换算、`note-slide.shader` 或粒子着色器的投影后跑（上下方向在编辑器和手机上相反，截图对了还要上真机看）；画面用截图工具的 `stage` 字段对比。
- `Live/DecorationTailFromChartTests`：**真实谱面驱动**——读 `Tools/fixtures/deco-tail-test10/score.json`（取自报告者 `Test10.zip`），`ChartJson.Read` → `RuntimeChartConverter.Convert` → 用真实 `OnUpdate`/`OnInput` 把手指依次送到每根 `GuideNote` 条的尾时间（flick / friction-flick 给划动采样，普通尾给按下），断言每种尾都判出结果。这是目前唯一能验证「尾进不进候选」的用例，**动到 `_judgmentNoteList` 注册时必须跑它**。
- `Live/DecorationTailJudgmentTests`：装饰条的四种尾（普通尾按下、划键尾划动、摩擦尾触摸、摩擦划键尾划动）各一条，用手工音符经 `LiveHarness` 走真实 `OnUpdate` / `OnInput`，另有两条对照：不碰的尾不被判、划键尾只按不划不被判。划键尾不需要按下（手指早早放上、到点划动即 Perfect），任何条下的划键末端都按 `Long_End_Flick` 评级。旧版手工 `new` 后反射调内部阶段、进不了候选，曾被停放，现已改写恢复。谱面版本见 `DecorationTailFromChartTests`。
- `Live/BarFrictionFlickTailTests`：以摩擦划键结尾的长条（持条与装饰条），走真实 `OnUpdate`/`OnInput`。尾按划键尾的机制判（`FlickTailJudge`）：不需要按下；早划在到尾时间或手指离开 50 ms 后评分；窗口是摩擦划键自己的（早 108.3 ms、晚 125 ms，只有 Perfect）；反向划动为 Great，抬手与不抬手都要结算。`FrictionFlickTailArmingTests` 另查这类尾不走 trace 采样、窗口边界和 1.5 轨车道容差。**动到 `FlickTailJudge`、`FrictionFlickNote` 或 `JudgmentScheduler.DriveFlickTail` 时必须跑这两个**。
- `Live/HoldLoopCueTests`：普通、摩擦起点、隐藏起点的长条按住时都放长条循环音（`LongTapEffectView.HoldCueName`）。
- `Live/DecorationBarPointTests`：装饰条上标了 `judgedOnDecoration` 的点（夹具 `Tools/fixtures/decoration-bar-points`）。标记的点是真实点、未标记的仍是装饰；±83.3 ms 内手指落在条身上即 Perfect，无接触 Miss，条身移动后按当帧位置判；Guide 上同样成立；全 Auto 总连击等于判定点数且为 1,000,000。**动到 `HoldPointNote.JudgesByBarContact`、`LongNote.HasBarContactPoints` 或 `LongNote.Chart.cs` 的装饰继承时必须跑它**。
- `Live/TailReleaseLaneTests`：真实谱面 + `LiveHarness` 逐帧驱动一根普通尾长条，验证**抬手归属**——另一根手指在别的轨道按下再抬起时尾不许被判定、条也不许结束；持握者自己在条内抬手时尾必须被判。拥挤的尾：范围内还有其他触摸时只认 Perfect 区间的抬手，单独抬手任何评级都判；范围外的触摸、同帧也抬起的触摸、同一触摸的多个样本都不算拥挤。**动到 `CoverHoldsWithAnyFinger` 的松手分支时必须跑它**。
- `Live/LongHeadGradeTests`：真实循环里按不同偏移按下普通长条头，断言实际评级（`Long` 表，对称）：±4 ms 和 ±30 ms 均为 Perfect，±60/±80 ms Great，±95 ms Good，±118 ms Bad；晚 150 ms 的按下不进候选、头记 Miss；早 150 ms 的按下不判头，头在窗口关闭后记 Miss。**动到头的窗口表、`PressCandidateWindow` 或 `LongNoteHead.TryJudge` 时必须跑它**。
- `Live/PressCandidateRuleTests`：候选硬标准。按下只收单键、未推进的独立划键、长条普通头（条身、尾、内部点、摩擦键、挂在条上的划键都不收），判定过的键立刻离开；车道（头用条的扩展车道）；时间窗口边界（单键与头 ±125 ms，划键早 125 ms / 晚 141.7 ms）；抬起只收普通尾。真实循环里：一次按下推进划键并在它身上消费，紧随其后的单键不被这次按下判；推进后另一根手指在划键车道内的滑动也能完成它（即使推进它的手指排在本帧前面），车道外的滑动不行；晚 150 ms 的按下推进不了划键。**动到 `IsPressStep` / `AdmitsPress`、`FlickNote.IsJudgment`、`DriveIndependentNotes` 或 `IsReleaseKey` 时必须跑它**。
- `Live/PressOwnershipTests`：按下归属。收集候选不写 `_judgedTouchTimes`、尚未命中的候选不挡后续候选；同帧双押各取更近的音符；去重三步（只剩一个键的手指优先并级联、两指两键按谱面顺序配对、配对的键从其他手指剔除，三指三键与两指三键不配对、其余按车道中心距离再按较小 `fingerId`）；单指按谱面时间、再按 `ChartOrder` 取最早的键，最早的只能拿 Good 及以下而后面的能拿 Great 及以上时让给后者；头按所属条的起点窗口评级；同一手指同帧多个 `Began` 样本共用一个按下额度；「两指争同一音符、其中一指还够得到更早一颗」时两颗都被判，与注册顺序无关。**动到 `LiveCandidatePipeline.Collect` / `SortPressCandidates` 或 `JudgmentScheduler.EvaluateJudgment` 的消费路径时必须跑它**。
- `Live/FrictionHeadLifetimeTests`：摩擦头的键与独立 friction 音符同生命周期。手动搓到、自动播放、未碰到 Miss 三种情况下，头判定的那一帧 `HeadKeyLeftWithItsVerdict` 变真、条身仍在；搓到与自动时判定以 `FrictionLong` 身份在同一帧到达视图一次；普通头的键仍停在线上。视图一侧由 `LongNoteKeyLifetimeTests.ARubHeadsKeyIsTakenOffWithItsVerdict` 固定。
- `Live/ResultPublicationTests`：结果发布。用记录回调的 `ScoreLogic` 走真实 `OnUpdate` / `OnInput`，固定普通键、超时键、头（按下与超时）、普通尾（准时与晚抬手）、内部 combo 点、条身结束补 `Perfect`、隐藏尾、早划三帧倒计时跨过条身终点各自的回调次数、顺序、基分序号、总分、连击与伤害；另有自动播放、重开、回调内重入结算，以及 `ResultPublication` 守卫按对象（不按 `Id`）、只被 `ResetNote` 清空的直接用例。其中 `PressesAndReleasesLeaveTheirOffsetsForTheResultPage` 固定结算页「延迟统计」的取样：按下、抬手、点键各记一次偏移（正为偏晚），超时 Miss 不记，`ScoreLogic.Setup` 清空。**动到 `ResultPublication`、`PublishResult`、`LongNoteHead.Settle` 或 `ScoreLogic` 的基分推进时必须跑它**。
- `Live/DecouplingAcceptanceTests`：判定解耦的六条验收用例（[交接](../archive/judging-2026-11/handoff-2026-11-11.md) §10 第 1 条）。两条头（过线未按仍然发布 Miss、被尾结束时头的结果不被覆盖）、两条抬手归属（尾键横移到另一条车道后要在尾的位置抬手；抬手落在相邻装饰条车道、但仍在条身放宽范围内时不判目标条）、两条 flick 尾（标准时间之前的样本既不判也不记；判定之后继续驱动 30 帧，尾只发布一次、连击只 +1）。前四条走真实 `OnUpdate`/`OnInput` 并断言手指确实被候选路径接住，后两条只驱动尾的决策入口。**动到 `PickLiftTarget`、`Head.Settle`、`LongNoteTail` 的窗口或发布路径时必须跑它**。六条在写入时全部通过：它们固定的是现有行为，不是待修的缺口。
- `Live/HeadDecouplingTests`：头的离场出口。除原有的「按住头只发布一次」「判过的头不被宽限结束覆盖」外，新增三条盯 `LongNote.LeavePlayState()`：条在头结算前被 `ForceTerminate(tail)` 结束仍要补发 Miss（**这条是先红后绿的**）、重复调用只发布一次、已结束的条再按不改变任何结果。**动到 `ForceTerminate` / `FinishSilently` / `SettleExpiredHead` 或 `LongNoteHead.TryJudge` 时必须跑它**。
- `Live/TailBehaviourContractTests`：尾的策略契约（`ITailBehaviour.TryFinish` 一处决定，bar 上不许再出现三个布尔开关）。另有两项盯「**同一根尾只发布一次**」：把已判过的条硬塞回 `Scrolling` 后，窗口过期 / 抬手 / 自判解绑三条路径都必须被拒且不改写任何结果（**先红后绿**）；以及池复用后能重新发布一次。**动到 `LongNoteTail` 的 `PublishTail` / `FailTail` / `DetachStandaloneTail` 或 `Reset` 时必须跑它**。
- `Live/FlickEndBehaviourTests`：划键尾的窗口、延迟结算、方向与速度门槛。其中的独立尾（摩擦划）几条按 `tail-classes.md` §3 的 R1/R2/R3 改写：尾自己写 Miss（条只驱动与读取）、尾判定不结束条、条结束把没判的中间点判 Perfect。**动到 `DetachStandaloneTail`、`ForceTerminate` 对尾的判定、或 `SettleLeftoverAsPerfect` 时必须跑它**。
- `App/PlayServiceDependencyTests`：开局路径依赖全部换成假端口，覆盖四种前置拒绝（曲库未就绪、加载界面未就绪、请求目标不是曲库、当前不在曲库场景）、推入加载界面失败后的回滚与锁释放、开局成功后的持锁与场景退场释放、以及连续两局。用例核对发布的 `FreeLiveBootData.DeckData.UserInfo.DeckId` 取自端口。`NextSekaiEngineSwitch` 打开时，动态舞台谱面通过 `NextSekaiBoot` 进入 `NextSekaiLive` 场景，携带局内视图，按设置显示曲目信息页。用例覆盖手动、自动、练习与区间选择、段位开局数据及无变速、死亡、完美模式，也覆盖越界练习的拒绝。原生加载器拒绝的谱面（如音符高度）在开关打开时回退到 Next SEKAI 引擎，关闭时沿用原生拒绝理由。全是装饰的谱面手动和自动都能开局。`AbandonedNextSekaiEntryWithdrawsTheHandOver` 固定异步入场被放弃（加载幕布在盖满前消失）时撤回 `NextSekaiBoot`、释放视图皮肤、还原记录器与曲包音频并解锁，场景已取走开局数据后不再动。**动开局流程或 `PlayService` 的前置判断时必须跑它**。
- `LiveContextTests`：`LiveContext.FromRetainedBoot()` 把 `UserDataManager`、`EntryPoint.PlayMode`、`PlaySessionContext` 的五个事实逐项抄进上下文；缺 Boot 时其余字段仍完整，null 会话字段降级成空串，两次读取互不影响。用例在 `[SetUp]/[TearDown]` 里存旧值并写回，不会污染同一进程里的其它用例。
- `Resources/GeneratedAssetSaveGuardTests` 覆盖四个思源字体和 TMP 的 LiberationSans 后备字体，包括有意重烘的保存范围、预烘省略号的构建设置，以及真实字体写入新字后的磁盘哈希和内存还原。**动到 `GeneratedAssetSaveGuard`、字体资产或清单时必须跑它**。
- `Resources/ResourceCatalogTests`：`ResourceCatalog` 里每条固定 `Resources` 路径都能加载、类型正确、回退只在主路径失败时生效；另含两条字体相关断言——`Fonts/SourceHanSansSC-Medium` 能被 TMP 建成字面、以及 `LibraryUi.EnsureRequiredGlyphs` 能对三条来源（bundled / OS / 项目资产）补上省略号字形。项目 SDF 资产在用例里是**克隆**后操作的，避免编辑器回写被跟踪的 `.asset`。
- `Sonolus/ServerAddressClassifierTests` 固定添加服务器时的类型判断，opensekai.com（带不带 `www` 都算）不经询问直接算网站。`Packages/ChartRankPreviewTests` 固定 Ranked 检查在服务器出错时保留已有判定，以及 opensekai.com 谱面的检查不发请求。改 `App/Server/ServerAddressClassifier.cs` 或 `Infrastructure/Packages/ChartRankLookup.cs` 后必须跑。
- `Sonolus/SonolusPreviewSliceTests`：MP3 已到部分的时长按完整帧数计算（跳过 ID3、不计被截断的帧、只数缓冲区前若干字节、MPEG-2 每帧 576 个采样、自由码率不算），下一片在离结尾 0.5 秒时请求，`Content-Range` 只在数字自洽时采用，`DownloadRangeAsync` 用回环服务器固定 206 返回起点、忽略 Range 的服务器返回整段、给错分段时报错。PlayMode `SonolusPreviewSliceTests` 用支持 Range 的回环服务器和 10 秒的 8 kHz WAV（三片，约 4、4、2 秒）固定：一片一片按顺序请求、每片只请求一次、换片时不中断也不等待、缓存里拼好的文件与原文件相同且删掉部分文件；早停不再请求、再次试听从缓存读已到部分并从断点接着请求；下一片来晚时等待算作播放中、到了接着播；下一片请求失败时播完已到部分后停下并给出原因；还固定服务器不守规矩时的请求总数：每片只给 1 字节、整片都没有可播内容、第二片才说超过 4 MiB、停止后马上再听（第一片和续片都接上进行中的请求）、重定向只走一次、总长未知的短片段只请求一次、正好一片长的片段能播、解不开的片段只请求一次（缓存里没了也不再请求）、第一片全是 ID3 标签时多请求一次就能播、一片只多出不到 1 秒时接着一次要完剩余部分；播放副本写不了时已下好的部分还在，加载途中任何时候停止都不留副本。`AFirstPartThatIsAllTagsHoldsNoAudio`（EditMode）固定 MP3 和 OGG 怎样判断只有标签。EditMode `Sonolus/SonolusPreviewDownloadsTests` 在下载层固定：`Content-Range` 缺失或对不上、206 超出请求范围时只请求一次，剩余部分只给一段时收下并停止，416 只在总长未知时算结尾，总长给过一次后即使不再给也按它判断结尾，到 4 MiB 不再请求，5xx 下次还会再试，重定向后的地址失效不在同一次试听里重试，缓存里更长的部分直接用、不被短的覆盖，下到了却存不下来时不再请求，同一位置的一片和剩余部分合并成一个请求，每片可播内容太少的片段由下载层记住、重听时也一次要完剩余部分。改 `SonolusPreviewPlayer`、`SonolusPreviewDownloads`、`SonolusPreviewSlice`、`SonolusPreviewCache.StorePart` 或 `SonolusClient.DownloadRangeAsync` 后跑。`PreviewSliceSpikeTests`（PlayMode，`[Explicit]`）读编辑器缓存里的真实试听，测截断文件的解码时长、播到截断处的表现、换片时的静音，以及经播放器和回环服务器逐片播放时的请求与静音，结果写到 `TestResults/preview-slice-*.txt`，换系统或 Unity 版本后可再跑一次。
- 同谱归组（改 `SameChart`、`RankingHistory`、`PlayHistorySummaryCache` 或玩家备份后必跑）：`Packages/SameChartTests` 固定一个 `ScoreKey` 只占 Best 30 一个名额、服务器的新回答才能覆盖旧对照且重启后保持、历史里的谱面键在换设备后仍能按曲包查到成绩、对照文件损坏时改名保留而被占用时不覆盖。`Packages/PlayerProfileStoreTests` 固定备份带对照（v5）、取消导入不学习、没有对照时仍导出旧版本格式。`LibraryPresenterTests.LearningTheChartOfAPackageKeepsItsScoresOnTheOpenList` 固定曲库打开时学到对照不丢成绩。
- `Sonolus/SonolusPreviewCacheTests`：试听片段内容符合 SHA-1 时按 SHA-1 跨地址共用，否则按完整 URL 找回；只下了一部分的单独存放、只写已到的字节、写失败时原来的部分还在、存入完整片段时删除；几个片段同时写入和清理互不影响；1.1.3 的旧文件先校验再接管；超过容量时先删最久没用的、不删刚存的。`Packages/ServerChartImportTests.NextSekaiLevelsAreUnrankedWithNothingToCheck` 固定 Next SEKAI 官方服的谱面没有排位键、一律 Unranked。改 `App/UI/Server/SonolusPreviewCache.cs`、`SonolusPreviewPlayer.cs` 或 `ChartRankCache.SonolusKey` 后跑。`Sonolus/SonolusRequestGateTests` 固定按域名的并发与速率上限，以及 429/503 之后按 Retry-After 暂停；改 `SonolusRequestGate.cs` 或 `SonolusClient.SendAsync` 后跑。`Sonolus/SonolusLevelDetailsCacheTests` 固定详情在会话里留 5 分钟、过期重读、Ranked 核验不走缓存；`Sonolus/SonolusInstallIndexTests.AnInstallTakesTheCoverTheServerPagesAlreadyDownloaded` 与 `AKeptCoverThatIsNotTheOneTheLevelNamesIsDownloadedAgain` 固定下载谱面时复用封面缓存、哈希不符时重新下载；改 `SonolusClient.GetLevelAsync`、`SonolusCoverCache.cs` 或安装器的封面下载后跑。`SonolusInstallIndexTests.ARepairThatGetsTheSameBytesAgainStopsAskingForRepair`、`AKeptCoverMismatchDoesNotAskForARepair`、`TheCheckOfAnOlderCopyIsSavedAndIgnoresItsCover` 固定「重新下载」只重下不符的部分、服务器给出相同字节后不再标记、封面不符不算修复、旧曲包的核对结果写回索引；`RemoteCoversTests.ACoverThatMatchesItsSha1IsSharedByEveryUrlServingIt`、`ACoverThe113CacheKeptIsCheckedAndTakenOver`、`ACoverWrittenAgainGetsANewThumbnailKey` 固定封面按 SHA-1 共用、旧缓存接管（接管后记为刚用过，不会被下一次清理先删）、重新下载的封面不命中之前失败的缩略图。`RemoteCoversTests.ASentDownloadOutlivesItsCallersAndALaterCallerJoinsIt`、`ADownloadWaitingForItsTurnIsDroppedWhenEveryCallerCancels`、`ConcurrentUrlsOfTheSameSha1ShareOneDownload`、`AFailedCoverIsNotAskedForAgainForAWhile` 固定已发出的封面请求不因调用方取消而中止（之后的调用方接上同一个下载，`Dispose` 仍会中止）、还在排队的在全部取消时丢弃、同一 SHA-1 的不同地址只下一次、失败的地址 5 分钟内不再请求。`SonolusInstallIndexTests.ADeclarationThatIsNotASha1IsNotCheckedAndAsksForNoRepair` 固定不是 40 位十六进制的哈希声明按没有声明处理，不校验也不提示修复；`ARepairThatCannotGetTheCoverKeepsTheJacketItHad` 固定封面缓存清空后，与声明一致的旧封面直接复用；`ARepairWhoseCoverDownloadFailsFallsBackToTheJacketItHad` 固定旧封面与声明不符时会请求封面，拿到的不是图片就沿用旧封面。`AnUpdateKeepsTheMusicAndCoverThatDidNotChange`、`ACoverOnlyChangeFetchesNeitherChartNorMusic`、`AnUpdateDoesNotReuseMusicNoSha1Vouches` 固定更新只请求变了的部分（按请求的地址核对），没有 SHA-1 担保的旧文件不复用。`SonolusInstallIndexTests.AnUpdateRecordTheIndexDisagreesWithIsSetAsideWithWhatItOwns`、`AnUnreadableUpdateRecordIsSetAsideAndTheInstallGoesOn` 固定无法完成的 `.pending` 在请求之前被改名放到一边，它拥有的暂存目录和未提交的新目录被删、玩家原有曲包不动，安装照常完成；改安装器的更新恢复后跑。`ServerAddressClassifierTests.OnlyAnAnswerThatIsNotSonolusMeansAWebsite`、`OnlyInfoWithAButtonsArrayIsSonolus` 固定只有「不是 Sonolus 数据」和 404/405/410 才把地址存成网站，`/sonolus/info` 没有 `buttons` 数组就不是 Sonolus，`buttons` 是空数组的是 Sonolus 但没有谱面。`SonolusProtocolTests.ARatingPastTheLevelCapIsNoLevel` 固定越界、缺失和 NaN 的 `rating` 读作 0，`Normalize` 把盘上超过上限的 `playLevel` 读作 0；`SearchFormsKeepTheFirstOfARepeatedQueryAndDropReservedOnes` 固定高级搜索的 `query` 重名只留第一个、丢掉空名和保留名（`keywords` 保留）。`Packages/AchievementTests.ALevelPastTheCapCountsForNothing` 固定超过等级上限的历史记录不得 Best 30 点数、金币和等级成就，Lv.100 本身有效；改 `SongPackageManifest.MAX_PLAY_LEVEL`、`Best30Index.Eligibility` 或 `AchievementIndex` 的等级判断后跑。`SonolusProtocolTests.APreviewThatIsTheMusicIsNoPreview` 固定 `preview` 与 `bgm` 地址或 SHA-1 相同时没有试听；改 `SonolusLevel.From` 或 `SonolusPreviewPlayer` 后跑。`SonolusProtocolTests.OversizedCountsAreCutToTheirLimits`、`LongStringsAreCutAndControlCharactersDropped`、`PageCountIsClampedBeforeItBecomesAnInt` 固定解析层的数量上限、单串 8192 字符截断（不拆代理对）与控制字符过滤、`pageCount` 先在 `double` 上夹取；改 `SonolusLimits` 或 `Json.Clean` / `Json.PageCount` 后跑。`RemoteCoversTests.ACoverTooLargeToDecodeIsNotKeptAndNotAskedForAgain`、`ImageSizeIsReadFromPngAndJpegHeaders` 固定文件头尺寸超限的封面不存盘、按失败记住，以及 PNG / JPEG 尺寸读取；改 `ImageBounds.cs`、`AndroidImageDecoder.cs` 或 `JacketThumbnails` 的解码入口后跑。`Sonolus/SonolusProtocolTests.ParsesDetailsCommentsAndRecords` 固定评论时间超出可表示范围（微秒时间戳、`1e18`、负数）时按无时间处理，不抛异常；改 `SonolusModels.cs` 的评论解析后跑。改安装器的下载与修复、`RemoteCovers.cs` 后跑。
- 请求与缓存的收尾（审查第 6 批）：`Sonolus/SonolusRequestGateTests.ARedirectWaitsForTheGateOfTheHostItGoesTo`、`ATooManyRequestsAnswerPausesTheHostThatGaveIt`、`RedirectsStopAfterTheirLimit`、`ARedirectMayChangeHostButNeverLeaveHttps` 用本机回环上的小服务器固定：重定向由客户端逐跳跟随，每一跳都过目标域名的闸门，429 记在给出它的域名上，最多 5 跳，HTTPS 不降到 HTTP；`ABlockedHostFailsAtOnceInsteadOfWaiting` 同时固定闸门拒绝标记为本地拒绝。`Packages/ServerChartImportTests.ARefusalByTheLocalPauseAllowsAnImmediateRankCheckRetry` 固定本地暂停挡下的 Ranked 核验不写冷却；`AnUntitledChartsNameOfAnotherShapeStillHasASafeKey` 固定 UntitledCharts 名称正则放宽后仍只收安全字符、现有 `UnCh-<32 位十六进制>` 照旧。`RemoteCoversTests.ACoverThe113CacheKeptUnderItsUrlIsTakenOver`、`SonolusPreviewCacheTests.AClipThe113CacheKeptUnderItsUrlIsTakenOver` 固定 1.1.3 按 URL 命名的旧缓存也会接管、不是图片的旧文件删掉后重下；`RemoteCoversTests.TheTrimDeletesWritesThatNeverFinished` 固定清理时删掉 10 分钟以上的 `*.tmp`。`SonolusLevelDetailsCacheTests.AFullCacheLetsOnlyItsLeastRecentlyUsedGo` 固定详情缓存满了只淘汰最久没用的一条。`SonolusProtocolTests.AnUnreadableSavedListIsMovedAsideNotOverwritten`、`ABadSavedEntrySkipsOnlyItself` 固定读不了的 `servers.json` 改名为 `.corrupt-<时间>` 放到一边、之后的保存不覆盖它，单条坏条目只跳过自己。改 `SonolusClient.SendAsync`、`SonolusRequestGate.cs`、`ChartRankLookup.cs`、`ChartRankCache` 的名称正则、两个媒体缓存的旧文件接管与清理、`SonolusClient.RefreshLevelAsync` 或 `ServerRegistry.Load` 后跑。

PlayMode：

- `PauseDoubleTapTests`：「双击暂停」（`LiveSettingData.DoubleTapToPause`）。关闭时点一次就暂停；开启时第一次点只让暂停键闪一下，窗口内第二次点才暂停，暂停后要重新双击；窗口过后再点重新计起，按钮透明度恢复原值；闪到一半暂停时透明度立即复原。改 `LifeView` 的暂停键或 `LiveSpriteButton` 后跑。
- `ServerCardOrderTests`：服务器列表的长按拖动排序。按住后卡片浮起并跟随手指、其他卡片让位，松手才保存，卡片只移动不重建；没动就松手会落回原位；返回键和离开页面恢复原顺序；先移动的手指仍滚动列表且不算点击；拖到底边会把列表滚到底；「移到最前」只对不在第一位的服务器显示。改 `ServerCardGrid`、`ServerCard`、`ServerCardDrag`、`LibraryLongPress` 或 `ServerListPage` 后跑。`ServerRegistry.TryReorder` 的保存和拒绝规则由 EditMode `Sonolus/SonolusProtocolTests.TheOrderOfTheServersIsSavedWithEverythingTheyKeep` 固定。
- `ServerLevelLinkPasteTests`：服务器列表右上角「粘贴谱面链接」打开时只把剪贴板里的链接（不含前后文字）填进输入框；服务器地址和空剪贴板不能打开，手输的 `sonolus://` 链接可以；「打开谱面」把谱面详情页压在列表上面，返回回到列表；返回键关掉卡片。改 `LevelLinkPastePanel`、`ClipboardImport.TryFindLevel` 或 `ServerListPage` 的顶栏后跑。
- `ServerEditPanelTests`：服务器卡 ⋯ 菜单的「编辑」打开添加服务器卡并填好现有名称和地址，只改名不联网，改成 opensekai.com 后按网站保存，再点「添加服务器」时卡片回到添加状态（临时服务器列表，不写 `persistentDataPath`）。改 `ServerAddPanel`、`ServerActionsPanel` 或 `ServerRegistry.TryUpdate` 后跑。`AListChangedWhileItsCardsAreBuiltStartsOverInsteadOfAddingASecondSet` 固定建卡途中列表变化时重新开始、进场动画先取消，最后每个服务器一张卡，没有重复；改 `ServerListPage` 的重建后跑。`AServerThatOffersNoChartsIsNotAdded` 用示例应答固定 `buttons` 为空的服务器只请求一次 `/sonolus/info`，提示「这是 Sonolus 服务器，但没有提供谱面」，不添加、卡片留着可以重试；改 `ServerAddPanel.ProbeAsync` 或 `SonolusServerInfo.From` 后跑。
- 实现核查的跟修（review-check）：`Sonolus/SonolusRequestGateTests.RedirectsShareOneTimeLimit` 用两个各慢 1.5 秒的回环服务器固定整条重定向链共用一个 2 秒超时；`ARedirectMayChangeHostButNeverLeaveHttps` 另固定没有主机名的目标（`https:///x`）被拒；`ARedirectHopReportsNoProgress`、`TheHopWithTheFileReportsItsShareOrUnknown` 固定 3xx 那一跳不报告进度（`SonolusClient.TryProgress`），给出文件的那一跳报比例或 -1。`SonolusLevelDetailsCacheTests.DetailsMayBeLargerThanAList` 固定按接口区分的 JSON 上限（3 MiB 的详情能读，同样大的列表在解析前被拒）。`RemoteCoversTests.ACoverThe113CacheKeptUnderItsUrlIsTakenOver`、`SonolusPreviewCacheTests.AClipThe113CacheKeptUnderItsUrlIsTakenOver` 用黄金值固定 1.1.3 按 URL 起的旧名（FNV-1a 和 SHA-256 都按 UTF-8 字节算）；`ACoverThe113CacheKeptUnderAHashThatIsNotASha1IsTakenOver`、`AClipThe113CacheKeptUnderAHashThatIsNotASha1IsTakenOver` 固定按 64 位十六进制哈希命名的旧文件移到该地址自己的名下。`RemoteCoversTests.ADownloadWaitingForItsTurnIsDroppedWhenEveryCallerCancels` 同时固定取消不记成失败（之后再取同一张会重新请求）。`SonolusInstallIndexTests.ADeclarationThatIsNotASha1IsNotCheckedAndAsksForNoRepair` 同时固定 `ChartRankLookup.VerifyLocalAsync` 对没有 SHA-1 声明的谱面返回本地谱面键，与安装时一致。`SonolusProtocolTests.LongStringsAreCutAndControlCharactersDropped` 同时固定去控制字符的分支截断时不拆代理对；`ABlankTitleFallsBackToTheName` 固定空标题显示 `name`。PlayMode `SonolusBrowseTests.APreviewTooLargeToKeepIsNotDownloadedAgain` 固定超过 4 MiB 的试听只下载一次、失败原因留给页面；`AListStopsAtItsLimitAndSaysSo` 固定列表停在 5000 首、提示用搜索缩小范围、提前停下时不显示页码；`HomeAsksOnlyForItsSectionsAndShowsTwentyCardsOfEach` 固定打开服务器只请求 `levels/info` 和 `/info` 各一次、每个栏目最多 20 张卡。改 `SonolusClient.SendAsync` / `RedirectTarget`、`ChartRankLookup.VerifyLocalAsync`、`SonolusPreviewPlayer` 的下载、`SonolusBrowsePage` 的分页与首页、两个媒体缓存的旧名规则或 `Json.Clean` 后跑。列表失败后的 10 秒冷却（`LIST_RETRY_SECONDS`，读的是真实时钟）暂无用例。
- `SonolusBrowseTests.AnUnexpectedDetailFailureShowsAnErrorWithRetry`、`AnUnexpectedListFailureShowsAnErrorWithRetry`：服务器页面加载时抛出 `SonolusException` 以外的异常（解析放过、页面却用不了的数据），详情页和列表显示「服务器返回了无法识别的数据。」和重试按钮，不停在加载状态；点重试才再请求。改 `SonolusBrowsePage`、`SonolusLevelPage` 的加载函数或 `SonolusException.MessageOf` 后跑。
- `SonolusBrowseTests.PagingStopsWhenTheCursorDoesNotMoveOrAPageAddsNothingNew`：一页不足一屏会立刻请求下一页，cursor 不前进、整页重复或空页时只多请求一次就停。`DetailTagsRenderTheirTextAndWrapAboveTheTabs` 同时固定详情页的标题、标签和作者关掉了富文本，`<b>` 原样显示。改 `SonolusBrowsePage.LoadPageAsync`、`SonolusLevelPage` 的加载更多或服务器文本的标签后跑。
- `SonolusBrowseTests.FastScrollSuppressesCoverRequestsUntilScrollingStops`：快速滑动期间不发新的封面请求，已经发出的不中止，停稳后只请求当前屏幕内的封面。改 `SonolusBrowsePage` 的封面调度或 `RemoteCovers` 的取消逻辑后跑。
- `SonolusBrowseTests.SwitchingBackToALeaderboardShowsWhatItShowedWithoutAsking`：排行榜第 0 页（含回退到 `topRecords` 的空结果）按榜单记住，切回同一榜单不再请求。`ALeaderboardBeingReadIsNotAskedForAgainByComingBack`：榜单还在读时来回切换，每个榜单只请求一次，人不在时读完或失败也记住。`APreviewStoppedWhileDownloadingStillLandsInTheCache`：下载途中停止试听（隐藏详情页就是这样做的）不中止下载，下完写进缓存，再次试听从缓存读、不再请求。改 `SonolusLevelPage.LoadRecordsAsync`、`ReadFirstRecordsAsync` 或 `SonolusPreviewPlayer` 的下载后跑。
- `SonolusBrowseTests.PullingTheLevelsDownSearchesAgain`、`PullingATabDownRefreshesWhatItShows`：下拉刷新（`PullToRefresh`）拉不够远什么也不做；谱面列表下拉从第一页重读；详情的简介、社区、排行榜页签下拉各自只重读自己的内容，读取中再下拉不发，上次请求后的冷却内也不发（用 `SonolusSession.Clock` 换成假时钟）。改 `PullToRefresh`、刷新冷却（`SonolusSession.CanRefresh`）、`SonolusBrowsePage` 或 `SonolusLevelPage` 的刷新后跑，连同下一条。
- `SonolusBrowseTests.AHomePageThatFailsKeepsWhatItShowedAndIsNotAskedAgainByComingBack`、`RefreshingTheLevelsKeepsThemUntilTheNewPageComes`、`ComingBackToAllLevelsAsksNothing`、`RefreshingATabKeepsItsRowsAndAFailureIsNotAskedAgainByTapping`、`LeaderboardsThatChangeWithTheDetailsAreNotAskedForByThemselves`、`LeaderboardsThatKeepChangingAreNotAllKept`、`AnUnexpectedListFailureShowsAnErrorWithRetry`：刷新时旧内容留到新数据到了才换，失败也不动；第一次读取失败后，往返首页、点页签、重选榜单都不再请求，只认「重试」和刷新；首页没读到时在谱面列表下拉刷新的是列表；从首页切回「全部谱面」不请求，服务器设置和上次请求时不一样才重读一次；后面的页在加载时下拉既不发请求也不取消它；刷新一个榜单后切回其他榜单不发请求；刷新详情后榜单挪了位置仍按名字续页，榜单没了就清空、等点了才读，服务器每次都换榜单名字时记住的第一页也有上限。用 `FakeServer` 按路径计请求。
- `SonolusBrowseTests.ASearchUnderWayGoesOnBehindTheHomePage`：列表的第一页还在读时来回切「首页」，不取消也不重发；应答（有结果、空、失败）到时人在首页就不动首页，切回来直接显示。改 `SonolusBrowsePage.SetMode` 或 `LoadPageAsync` 后跑。
- `SonolusBrowseTests.TheNoticeStripLeadsToAnnouncementsAndServerSettingsGoWithTheNextRequests`：旧版本存下、没有卡片的服务器第一次打开时读一次 `/info` 并存到条目上（期间连点两次服务器设置不重发，不带设置），公告横条显示简介（去掉空行、按纯文本），排在栏目上面，下次打开直接用存下的卡片；选项说明显示在该行下面、按纯文本；保存默认值、保存正在用的值都不发请求，改了设置只重读首页栏目一次并带上设置；再开设置卡、进出公告页都不再请求。`HomeAsksOnlyForItsSectionsAndShowsTwentyCardsOfEach` 固定有保存卡片的服务器进入和从谱面页返回两次一共只有一次 `levels/info`、横条直接显示卡片里的简介。`AnUnreadableServerCardIsOnlyAskedAgainOnATap` 固定旧存档那一次 `/info` 读不到后，返回首页和下一次打开都不补请求，只有再点才重读、读到就存下，以及点了设置后页面被盖住时设置卡不会弹在别的页面上。`TheSettingsCardKeepsOnlyChangedFieldsAndBuildsWithinItsBudget` 固定 64 个各 256 项的多选只建 512 个按钮并提示、说明不超过 4 行、保存只带改过的字段。PlayMode 的 `ServerEditPanelTests.SavedServerSettingsAreClearedFromTheEditCardWithoutARequest` 固定编辑卡上的「清除服务器设置」只改本地列表。EditMode 的 `SonolusProtocolTests`（服务器设置部分）固定 `configuration` 的解析与按服务器保存、设置总长上限，`TheServerCardIsKeptWithTheServerAndAskedForOnceForAnOlderSave` 固定卡片的内容（清洗过的文字、只留用到的按钮）、添加时保存、改名和同地址编辑保留、换地址清掉、旧条目读过一次就记下、设置过大时不存，`SonolusLevelDetailsCacheTests.ServerSettingsGoWithEveryRequestAndChangingThemForgetsKeptDetails` 固定设置加在每个接口请求上、同名时请求自己的参数优先、改设置后详情重新请求、设成同样的值不清缓存。改 `SonolusNoticeBar`、`SonolusBrowsePage` 的服务器设置、`SonolusSearch.Configuration`、`ServerRegistry.TrySaveConfiguration` 或 `SonolusClient.Configuration` 后跑。
- `SonolusAnnouncementsTests`：「公告」页先列服务器简介再列公告，服务器文本不按富文本解析；点链接只打开链接卡（返回键先关它），公告正文读一次就记住，同一次访问再开公告页不再请求；帖子读不到时简介照常显示，列表下说明原因。`PostsAreAskedOnceAVisitAndRefreshReadsOnlyTheList` 固定 A→B→A 快速切换时 A 只请求一次、切走的请求照样完成进缓存、换一个公告页实例也不重读正文；刷新（按钮和 `PullToRefresh` 下拉）保留 `/info` 和记住的正文、只重读列表，下拉不够远不刷新，读取中再刷新不发，上次读取后的冷却内按钮和下拉都只弹提示。`AFailedRefreshKeepsThePosts` 固定刷新失败（抛异常，或结果带 `PostsError`）时列表和正文都不变，刷新成功后正在看的公告留在屏幕上且不重读。EditMode 的 `Sonolus/SonolusProtocolTests`（公告部分）固定帖子解析（含保留名和扫描上限）、`#ANNOUNCEMENT` 栏目或第一个帖子栏目的挑选、链接按解析后的形式给出和长度上限、去掉改变文字方向的字符，`SonolusLevelDetailsCacheTests.InfoGoesWithoutSettingsAndPostsAreOneRequestEach` 固定 `/info` 不带设置、公告只请求 `posts/info` 一次、正文不核对自报的名字、`.` 和 `..` 不发请求，`AMissingPostHomePageFallsBackToTheListOnceAndIsRemembered` 用本机回环服务器固定 `posts/info` 回 404 或 422 时只再请求一次 `posts/list`、记下后只请求列表、其他状态不改取，`SonolusProtocolTests.TheServerCardIsKeptWithTheServerAndAskedForOnceForAnOlderSave` 另固定这个标记存进卡片、换地址时清掉，`Sonolus/ServerSupportHintsTests` 固定支持提示按不同天数计、第 5 天只提示一次。改 `SonolusAnnouncementsPage`、`PullToRefresh`、`SonolusLinkPanel`、`SonolusPosts.cs`、`SonolusClient.GetAnnouncementsAsync` 或 `ServerSupportHints` 后跑。
- `LibrarySmokeTests.TemporaryPlayRequestsTheMusicOnce`：临时游玩只请求一次音乐，从下载的文件解码出 `AudioClip`，曲包里的音乐字节与服务器文件一致，暂存目录不留文件。改 `SonolusClient.DownloadAudioAsync`、`DownloadToFileAsync` 或安装器的音乐下载后跑。
- `LibraryRandomTests`：曲库的「随机」信息全是问号，开始后列表滚过末尾再停在抽中的歌上（列表和网格两种布局），返回键能在滚动中和开局前取消并复原列表。抽选范围、重复点击和取消后重抽由 EditMode 的 `LibraryPresenterTests` 固定。改 `LibraryBrowser` 的滚动、`LibraryView.SpinToAsync` 或 `VirtualListView` 后跑。
- 曲库刷新与快速滚动条：EditMode 的 `LibraryPresenterTests` 固定刷新先盖上进度卡、读完再撤下，`SongLibraryCacheTests` 固定快速刷新只重测音频变了的歌，`ListFastScrollerTests` 固定短列表没有滑块、滑块要等玩家滚动才出现、拖动滑块从顶到底移动列表。改 `LibraryPresenter.Resync`、`SongLibraryCache.Rescan`、`ListFastScroller` 或 `VirtualListView` 的偏移后跑。
- `LibrarySmokeTests.LibrarySceneBootsAndShowsThePage`：载入 `Assets/Game/Scenes/Library.unity`，等 `LibraryScreen` 起来并断言 `IsReady` 与 `ScreenManager.ExistsInstance`。单独跑 0.43 s，不依赖同一轮里前面的用例留下的场景。
- `LibrarySmokeTests.InterruptedSonolusUpdateLeavesTheOldPackagePlayableFromTheLibrary` 用四秒短谱验证曲库开局、自动判定、满分结算、返回曲库和释放音频。服务器往返和音频预设也用短谱完成真实播放。
- `LibrarySmokeTests.ShippedWavePackRegistersEveryManifestCue`：按 `StreamingAssets/sound/manifest.csv` 核对清单内的 WAV 全部注册、长度非零、结算音能起播，以及缺失 cue 只警告一次并返回 0。

跑 PlayMode **必须走异步**：进播放模式会触发域重载，同步请求会被丢掉（CLI 会直接拒绝并提示改用 `--async-tests`）。

```powershell
unity command test run --mode playmode --async-tests true --timeout 420
unity command test status --format json
```

用 Pipeline 的 `test status` 取 PlayMode 结果。进入播放模式时的域重载会销毁 `TestRunnerBridge` 注册的回调，导致 `playmode.xml` 无法生成。

2026-11-28 在 Unity 6000.6.7f1 本机验证，常规 PlayMode 76 项全部通过，用时 207.49 秒。精简前同一项目的常规套件为 90 项、476.74 秒。

## 两次运行一致性（P4-2）

`TestRunnerBridge`（菜单 `OpenSekai/Dev/Run EditMode Tests`，或在 `unity_eval` 里调 `TestRunnerBridge.RunEditMode()`）把报告写到 `TestResults/editmode.xml`；两次运行各存一份后比对：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Tools\compare-test-runs.ps1 `
  -First TestResults/p4-2-editmode-run1.xml -Second TestResults/p4-2-editmode-run2.xml
```

脚本按「测试全名 + 结果」逐项比较，出现缺项、多项或结果变化就以非零退出，因此也可以直接进 CI。

2026-11-12 的结果：两次都是 **569 项 / 565 通过 / 0 失败 / 4 跳过**，逐项完全相同，耗时 8.11 s 与 8.11 s。当日跳过的 4 条 `Live/DecorationTailJudgmentTests` 后来已改写恢复。现行用例见上文「覆盖范围」。

> 此后基线继续增长：2026-11-12 判定解耦这一轮收尾时为 **598 项 / 594 通过 / 0 失败 / 4 跳过**（`Live/DecouplingAcceptanceTests` 六条 + `Live/HeadDecouplingTests` 的出口三条 + `Live/TailBehaviourContractTests` 的发布与「Done 不再判」三条 + `Live/FlickEndBehaviourTests` 类 1 的改写三条与新增五条）。上面的 569 是那次一致性实验的记录，不是当前基线。

结构门禁（P4-4 起，`Tools/verify-structure.ps1` 默认执行，无需额外开关）：

- **门面规模**：`ScreenManager.cs` ≤ 600、`LibraryScreen.cs` ≤ 100、`LongNote.cs` ≤ 500 个非空行。超过就报错并提示「拆开而不是把门面养大」；要放宽得和用到它的代码同批提交，改动可见。
- **直接 `Resources.Load*` 白名单**：只有 10 个文件可以直连（`ResourceCatalog` 与 `AssetBundleUtility` 2 个 + 按运行时名字取址的 8 个，每个都在脚本里带一句理由）。新文件要直连就得往白名单里加，否则失败——固定资产的正常路径是 `ResourceCatalog`。
- **缺失脚本为 0**：`MissingScriptAuditTests` 在 EditMode 里跑一遍扫描，断言 `TestResults/missing-scripts.tsv` 只有表头。P4-4 之前这张表有 3 行，来自两个真缺失的脚本；修完为 0，之后由这条测试盯住。

隔离审计（同轮核对）：

- 测试输入全部来自仓库内的 `Tools/fixtures/`，没有本机绝对路径。这些路径按**项目根**解析，所以跑测试的进程工作目录必须是项目根——编辑器内与 `-executeMethod` 都满足，用 `unity test` 从别的目录起会读不到文件。
- 需要落盘的 5 个 fixture 都用 `Path.GetTempPath() + Guid` 建独占目录，并在 `[TearDown]` 删除：`ChartFileReaderTests`、`SongPackageManagerTests`、`PlaySessionTests`、`LiveSettingsStoreTests`、`LibraryPresenterTests`。
- 没有测试写仓库目录，也没有写 `persistentDataPath`。唯一的共享状态读是开局路径：`FreeLiveBootData` 构造时读 `LiveSettingsStore.Shared`，而 `Load()` 只读缓存、只有 `Save()` 会写盘，已核对无副作用。
- 静态状态在用例内配对恢复：`LiveContextTests` 在 `[SetUp]` 存 `UserDataManager.FreeLiveBootData` 与 `EntryPoint.PlayMode` 的旧值，在 `[TearDown]` 写回并 `PlaySessionContext.Clear()`。

## 写测试的约定

- 一条测试一个行为，名字是「被断言的事实」，例如 `OneBarAt120BpmIsTwoSeconds`。
- 用 `Assert.That(actual, Is.EqualTo(expected).Within(tolerance))` 比较浮点。
- 不写依赖 `persistentDataPath` 的测试；需要落盘时用 `Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))` 并在 `[TearDown]` 删掉。
- 需要 `ScriptableObject` 时用 `ScriptableObject.CreateInstance<T>()`，测试结束 `Object.DestroyImmediate`。
- 不要为了测试改生产代码的可见性；确实需要时优先抽纯函数（例如把「哪个数字位该显示」从 `NumberView` 抽出来）。
- **判定链路不要手搓音符**：`new LongNote(...)` + 反射调 `UpdateJudgmentNoteArray` / `AllocateInputJudgableEachNotes` 得到的结论不可信，子音符的进度、视图与候选只在 `OnUpdate` 的整条扫描里推进。要测判定，用真实谱面转换后的音符图，并按 `LiveLogicInputTests` 的方式驱动 `OnUpdate` / `OnInput`。
- 判定相关的用例必须显式设置 `LiveConfig.LoadMasterConfig()` 与 `LiveConfig.UseLegacyJudgeTiming = false`，否则秒级窗口全部判为非法，所有音符都会「不判」。
- **脚手架时钟只能前进**：逐帧驱动时不要先推过头再回头补一帧（`Step(0.95)` 后 `Step(0.938)`）。时间倒退会让长条的 `lastInputTime` 落在未来、持握失效，用例会以「产品 bug」的样子失败。写法是停在事件前一帧，把事件本身作为下一步。
- **断言消息带状态**：失败信息里拼上 `state / holder / IsTailJudgeableAt / 相关时间`，否则一次运行什么也看不出（这是 2026-11-07 用一轮就定位「时钟倒退」的原因）。

## 编译报错但 Unity 不显示

改完脚本先看编译，但 **Unity 的 `unity command console status` 会撒谎**：搬动/删除 `.cs` 之后它可能长时间报 `compilationFailed: true` 而 `entries` 是空的，同时 `Library/ScriptAssemblies/OpenSekai.Game.dll` 的时间戳不动——也就是说它既没告诉你错在哪，也没真的重编。2026-11-09 抽 `TouchDeduplication` 时就卡在这上面十几分钟。

可靠的替代路径是把 Unity 自己生成的编译参数直接喂给它自带的 Roslyn：

```powershell
$dotnet = 'C:\Program Files\Unity\Hub\Editor\6000.7.0f1\Editor\Data\DotNetSdk\dotnet.exe'
$csc    = 'C:\Program Files\Unity\Hub\Editor\6000.7.0f1\Editor\Data\DotNetSdk\sdk\10.0.303\Roslyn\bincore\csc.dll'
$rsp    = (Get-ChildItem 'Library\Bee\artifacts' -Recurse -Filter 'OpenSekai.Game.rsp' |
           Select-Object -First 1).FullName
& $dotnet $csc "@$rsp" -nologo 2>&1 | Select-String 'error CS'
```

几点经验：

- 没有 `Editor\Data\Tools\Roslyn\csc.exe`，只有 `DotNetSdk\...\Roslyn\bincore\csc.dll`，要经 `dotnet.exe` 起。
- `.rsp` 是这次编译实际用的文件列表，**新增的 `.cs` 不在里面**时它会报 `CS0246` 找不到类型：先在 Unity 里 `AssetDatabase.Refresh(ForceSynchronousImport)` + `CompilationPipeline.RequestScriptCompilation()`，等 rsp 重新生成再跑。
- 一条命令就能拿到全部错误（含 `CS0051` 这类可访问性不一致），比在编辑器里翻 Console 快得多。
- 这条路径只验证语法与类型。运行测试前，用「怎么跑」里的 `verify-editor-scripts.ps1` 核对编辑器实际加载的代码。DLL 的修改时间和 `script recompile` 的 `up_to_date` 都无法证明某份源码已被编入。

## 按需运行的长流程

`LibrarySmokeTests.BaselineTapAutoplaysAndReturnsToTheLibrary` 从结算页的「再玩一次」启动 `Tools/fixtures/baseline_tap`，检查长按特效随暂停恢复，并验证整首完成后返回曲库和获得 `1,000,000 / S`。它曾抓到自动判定游标漏掉 118 个音符的回归。修改判定游标、开局边界或结算回传后，运行这条长谱测试。用 `unity test` 跑时编辑器处于 batchmode、不渲染画面，长条头特效里剔除模式为 PauseAndCatchup 的层不会推进，所以那时跳过「恢复后特效播完」这一步，其余检查照常。

常规套件保留段位通关授牌、首曲提前失败，以及禁止暂停时切后台判失败（失焦走同一条路径，但编辑器里不触发失焦处理，要在真机上验）。末音失败与跳过收尾、第二曲重试与退出、零血量打完整套与逐曲变速三条段位流程可按需运行。

```powershell
unity command test run --mode playmode --filter BaselineTapAutoplaysAndReturnsToTheLibrary --include-explicit true --async-tests true
unity command test status --format json
```

在 Unity Test Runner 中也可直接选中单条 `[Explicit]` 用例运行。

## 待补

- `NumberView` 的数字位布局：目前埋在 MonoBehaviour 里，要测就得先把「哪位该显示、用哪张精灵」抽成纯函数。
- 视觉与手感（音符渲染、判定窗口）：单测覆盖不到，见上面的真机门禁。

## CI

- 本地/流水线通用入口：`powershell -NoProfile -ExecutionPolicy Bypass -File Tools/run-editmode-tests.ps1`（先关掉编辑器，CLI 才肯起实例）。脚本把 nunit 报告写到 `TestResults/editmode-ci.xml`、打印 `total/passed/failed`，并以 Unity 的退出码收尾，失败即非零。
- GitHub Actions：`.github/workflows/structure.yml` 不需要 Unity 许可，跑 `verify-structure.ps1`（含上面三项结构门禁）；`.github/workflows/editmode-tests.yml` 用 `game-ci/unity-test-runner@v4`、`unityVersion: auto`、`testMode: EditMode`，上传 `TestResults` 产物。缺失脚本扫描是 EditMode 里的一条测试（`MissingScriptAuditTests`），所以**现有 EditMode 作业已经覆盖它**，不需要额外的 YAML。
- PlayMode 在本地和发布前运行。用 `unity command test run --mode playmode --async-tests true` 启动，再用 `test status` 取结果。真实场景、音频设备和渲染仍由这套测试覆盖。

### 为什么不开 license 时是「绿色跳过」而不是「失败」

`secrets` 上下文在 **job 级 `if`** 里不可用。写 `if: ${{ secrets.UNITY_LICENSE != '' }}` 会让 GitHub 在解析阶段就判定工作流无效，运行结果是 **0 秒、没有 job、结论 failure**（本项目 2026-11-09 的 run #1/#2 就是这样）。现在的写法是先跑一个 `Check for a Unity license` 步骤，把 `present=true/false` 写进 `$GITHUB_OUTPUT`，后面的缓存 / 跑测试 / 上传都用 `if: steps.license.outputs.present == 'true'` 门控；没配就发一条 notice 跳过，运行是 success。

### 配 license secret

三种来源，按可用性排序：

1. **从本机已激活的编辑器取 `.ulf`**（最简单，只要这台机器能正常打开工程）

   Unity 把激活文件放在：

   ```
   Windows  C:\ProgramData\Unity\Unity_lic.ulf
   macOS    /Library/Application Support/Unity/Unity_lic.ulf
   Linux    ~/.local/share/unity3d/Unity/Unity_lic.ulf
   ```

   然后：

   ```powershell
   gh secret set UNITY_LICENSE --body (Get-Content C:\ProgramData\Unity\Unity_lic.ulf -Raw)
   ```

   没有 `gh` 也可以在仓库网页 `Settings → Secrets and variables → Actions → New repository secret` 里粘贴文件内容（整个 XML 原样贴）。

   > 该路径不存在（还是走到了方式 2/3）也不奇怪：Unity 6 的 Personal 授权由 Hub 管理，部分安装方式下不会在 `ProgramData` 落这份文件。找不到就直接用下面的手动激活或邮箱密码。

2. **手动激活文件**（机器上没有已激活的编辑器，或不想动本机授权）

   ```powershell
   "C:\Program Files\Unity\Hub\Editor\6000.7.0f1\Editor\Unity.exe" -batchmode -nographics -createManualActivationFile -logFile -
   ```

   会生成 `Unity_v6000.7.0f1.alf`，上传到 <https://license.unity3d.com/manual> 选版本、下载 `.ulf`，再按上面的方式塞进 secret。

3. **邮箱密码**（Personal 版最省事，但要求账号没有开二步验证）

   ```powershell
   gh secret set UNITY_EMAIL    --body "you@example.com"
   gh secret set UNITY_PASSWORD --body "<密码>"
   ```

   `game-ci` 会拿这组凭据现场激活；同样的凭据不能同时用于多个并行 job，否则先激活的会把后一个踢下线。

### 已知注意点

- **镜像里未必有 `6000.7.0f1`**：`game-ci` 的 unity3d 镜像按版本打 tag，新版本往往滞后。第一次真跑若卡在「找不到该 Unity 版本」，把 workflow 的 `unityVersion` 临时钉到镜像里已有的版本，或自建镜像。
- **fork / PR 拿不到 secret**：`pull_request` 来自 fork 时 secret 为空，上面那套「未配置则跳过」的逻辑会让它绿着跳过，这是预期的，别误以为测试跑过了。
- **付费额度**：public 仓库的 Actions 免费额度较宽松，但一次 EditMode 跑要下载并解压 Unity 镜像，通常 6–12 分钟，注意别在循环里反复触发。
- **不要提交 `.ulf`**。它是机器绑定的授权凭据，`.gitignore` 已忽略 `*.ulf`。只通过 secret 传递。

## 相关文档

- [命令行与出包](android-build.md)
- [编辑器菜单](editor-menus.md)
- [谱面与曲包](../architecture/chart-package.md)
