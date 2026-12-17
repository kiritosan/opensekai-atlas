# AGENTS.md

## 项目概况

Open Sekai Atlas：以社区自制谱面为主的下落式音游，基于上游 cubeww/OpenSekai 大规模重构。Unity **6000.7.0f1**，URP，发行平台是 Android 和 iOS（都是 ARM64、IL2CPP，ADR 0006）。iOS 由 GitHub Actions 出未签名 ipa，维护者没有 iOS 设备，真机验收和发布前检查只在 Android 上做。Windows 只用作编辑器宿主。

- 文档在 `docs/`，用中文写。全部文档的索引在 `docs/INDEX.md`。`archive/`、`history/`、`changelog/`、`plans/` 记录的是当时的状态，里面的待办要先对照当前代码核实。
- 架构文档里的文件路径有些已经过时（例如还写着 `Runtime/Sekai/Core/Live/...`）。以 `git ls-files` 和最近的 `.asmdef` 为准。
- 编辑器里运行：打开 `Assets/Game/Scenes/Library.unity` 按 Play。构建场景依次是 `Library` → `TransitionBlank` → `Core` → `NextSekaiLive`。

## 常用命令

### 编译与测试

项目平时开在 Unity 编辑器里。编译和跑测试默认用 `Tools/run-tests-in-editor.ps1`，通过 PowerShell 工具（pwsh）驱动这个编辑器；不要用 Bash 工具执行 `powershell -File`，会无声卡住。退出码 0 表示编译通过且所选用例全部通过，完整 JSON 在 `TestResults/editor-<mode>.json`。

```powershell
pwsh -NoProfile -File Tools/run-tests-in-editor.ps1 -Filter <测试或类名>      # EditMode；不带 -Filter 跑全套
pwsh -NoProfile -File Tools/run-tests-in-editor.ps1 -Mode playmode
pwsh -NoProfile -File Tools/run-tests-in-editor.ps1 -Mode all -IncludeExplicit   # 先 EditMode 后 PlayMode，含 [Explicit] 用例
```

- **测试范围**：改动后默认只用 `-Filter` 跑和这次改动相关的测试，从改动文件对应的测试类入手，或查 `docs/operations/testing.md` 的「覆盖范围」。只有更新版本号或用户明确要求时，才跑全量 EditMode / PlayMode。
- 跑完 PlayMode 后，残留的静态状态会让不相干的 EditMode 用例失败。先跑 EditMode，或者先 recompile 触发一次域重载。
- 脚本异常时的原始 `unity command` 序列见 `docs/operations/testing.md`。
- `unity test` 和 `Tools/run-editmode-tests.ps1` 会另起编辑器实例，和已打开的编辑器冲突，只在 CI 或编辑器关闭时用。

### 静态检查（和 CI 的 `structure.yml` 一致，不需要 Unity）

```powershell
pwsh -File Tools/verify-structure.ps1 -CheckAssemblies -RequireNoEmptyDirectories   # 文档链接与锚点、程序集边界、空目录、生成资产、门面行数、Resources.Load 白名单
pwsh -File Tools/verify-coding-standards.ps1            # 用 Roslyn 检查命名和特性换行；-Path 可只查部分文件
pwsh -File Tools/verify-resource-paths.ps1              # 校验 Resources.Load 的字面路径都有对应资产
```

**生成资产**：TextMeshPro 在 Play 和部分测试里会改写被跟踪的思源字体 SDF 资产。提交前运行 `Tools/restore-generated-assets.ps1` 还原。只有确认要重烘时才用 `verify-structure.ps1 -UpdateGeneratedAssets`，并连同 `Tools/generated-assets.txt` 一起提交。

### 手动验证与截图

- `OpenSekai/Library/Play Local Baseline Automatically`：用 `Tools/fixtures/baseline_tap` 自动打一局，结果应为 `1,000,000 / S`。其他菜单见 `docs/operations/editor-menus.md`，出包见 `docs/operations/android-build.md`。
- 改了 UI 要看效果：`pwsh -NoProfile -File Tools/capture-screens.ps1 -Library -Settings -Result fc -Width 1750 -Height 795`。参数和脚本没覆盖的状态（用 eval 摆画面再渲染相机）见 `docs/operations/screenshot-tools.md`。
- 真机拉取日志：`pwsh -NoProfile -File Tools/read-android-logs.ps1 -Snapshot -IncludeTrace`（或 `-Duration 60 -IncludeTrace`）。脚本经 `Tools/lib/AndroidAdb.psm1` 自动读取 `Tools/.android-wifi-target` / `$env:OPENSEKAI_ANDROID_TARGET` 连接常驻无线 adb（例如手机通过 KernelSU 模块开机自动开启的 `5555` 端口），`offline` 时也会自动重连；不要直接裸跑 `adb devices` 判断是否连上。详见 `docs/operations/android-logs.md` 和 `docs/operations/android-wireless-adb.md`。

## 架构

### 程序集与依赖方向

运行时依赖方向是 `OpenSekai.App → OpenSekai.NextSekai → OpenSekai.Game → OpenSekai.Core`。App 也直接引用 Game 和 Core，NextSekai 也直接引用 Core。

| 程序集 | 目录 | 命名空间 | 说明 |
| --- | --- | --- | --- |
| `OpenSekai.Core` | `Runtime/OpenSekai.Core/` | `OpenSekai.*`、`Sekai.*` 混用 | `noEngineReferences`：纯 C#（只引用 Newtonsoft.Json）。谱面 JSON、曲包清单、SUS 解析、计分、设置数据 |
| `OpenSekai.Game` | `Runtime/OpenSekai.Game/` | 主要是 `Sekai.*` | 从原工程移植的引擎：页面栈、Live 运行时与判定、音符、音频、资源加载、渲染 |
| `OpenSekai.NextSekai` | `Runtime/OpenSekai.NextSekai/` | `OpenSekai.NextSekai.Live` | Next SEKAI 场景控制器与宿主，连接 Core 里的 Sonolus 解释器与 Game 的局内视图、音频及结算 |
| `OpenSekai.App` | `Runtime/OpenSekai/` | `OpenSekai.App.*`、`OpenSekai.Infrastructure.*` | 新写的部分：首页、曲库、服务器（Sonolus）、商店与资源包等 UI，开局流程，曲库存储 |
| `OpenSekai.Editor` | `Game/Editor/` | `OpenSekai.EditorTools.*` | 构建、AssetBundle、截图、校验菜单、`TestRunnerBridge` |

测试分三个程序集：`Assets/Tests/Core`（纯 C#，只引用 Core）、`Assets/Tests/EditMode`（引用全部，包括 Editor）、`Assets/Tests/PlayMode`。

- 新增的 Game 侧代码必须放在 `Runtime/OpenSekai.Game/` 内。放在 `Runtime/` 根下会被编进 `Assembly-CSharp`，引用不到 Core 和插件。
- Game 代码的命名空间保持 `Sekai` 不变，这样搬目录不会影响序列化。移动或改名文件时 `.meta` 必须一起移动（GUID 不变，场景和 prefab 才不会断引用）。
- 移植代码里有几百处 `throw null;` 空实现。不要假设移植来的类功能完整。
- `Sekai.MusicScoreMaker.*`（旧谱面编辑器）已删除。按 ADR 0005，旧编辑器数据和旧曲库 UI 都不做兼容或迁移。

### 跨程序集边界：Game 定义端口，App 写入静态槽

Game 不能引用 App，切场景时也没有传参通道。约定是：Game 定义接口和静态槽，App 在切场景前写入，Live 场景的 `LiveContext.FromRetainedBoot()` 再读出来。例如 `IPlayHistoryRecorder` 由 App 实现，`PlayService` 发布开局数据前写进 `PlayHistoryRecorder.Current`。`FreeLiveBootData`、`EntryPoint.PlayMode`、`PlaySessionContext` 走同一套约定。

### 一局的主干

Library 场景（首页、曲库，代码构建的 UI）→ `PlayService` 生成运行时谱面并发布 `FreeLiveBootData` → Core 场景每帧跑 `LiveLogic` 的 `OnUpdate` → `OnInput` → `OnView` → 结算经 `PlayResultHandoff` 回到曲库或服务器详情页。细节见 `docs/architecture/play-session.md` 和 `docs/architecture/live-runtime.md`。

适用 Next SEKAI 回退的谱面由 `PlayService` 发布 `NextSekaiBoot` 并进入 `NextSekaiLive` 场景。该场景由 `NextSekaiLiveController` 驱动，返回时使用同一个 `PlayResultHandoff`。

`ScreenManager` 是旧的 prefab 注册表页面栈，只剩 `Header`、`TouchEffect`、`LiveLoading` 三个页面。新页面用代码构建（参照 `LibraryPageRegistry` 的做法），不要往注册表里加。

### 改判定或时间轴之前要知道的

- 判定规则以 `docs/architecture/judging-design.md` 为准，其中几条不变量：每个可计分判定点只发布一次；三条通道（按下、抬起、常驻）各管一类事，不互相代劳；视觉和判定解耦，判定不读视图状态。
- 时钟有三个补偿量：音频延迟只移背景音乐，画面延迟只移视图，判定偏移只移判定（`TimingCompensation`）。输入时间戳要回推成音乐时间（`LiveLogic.ResolveInputMusicTime`），夹取范围见 `judging-design.md` 第二节。
- 时间网格固定为 480 tick 一拍、1920 tick 一小节。拍号只是记谱信息，不参与任何换算（ADR 0007）。
- 计分用累积摊分，全 Perfect 严格等于 1,000,000。改计分规则时要提升 `PlaySessionContext.RULES_VERSION`。
- 动判定之前先查 `docs/operations/testing.md` 的「覆盖范围」，那里按代码位置列出了改动后必须跑的用例。

### 资源加载与结构门禁

- 固定资源一律通过 `ResourceCatalog`（`OpenSekai.Game/Assets/`）用类型化条目加载。只有按运行时算出的名字取资源时才直接调用 `Resources.Load*`，这有白名单，新文件想直连要连同理由加进 `verify-structure.ps1` 的白名单。
- 几个门面文件（如 `ScreenManager.cs`、`LibraryScreen.cs`、`LongNote.cs`）有行数门禁，超限按 `verify-structure.ps1` 的提示把逻辑拆出去，不要放宽上限。确实要放宽时，和用到它的代码同批提交。

### 改这些之前先读

| 要改的地方 | 先读 |
| --- | --- |
| 判定、长条、窗口数值 | `docs/architecture/judging-design.md`；数值以 `docs/reference/judging.md` 为准；中间点计分看 `interior-point-kinds.md`；被否决过的做法看 `docs/changelog/2026-11-judging-decoupling.md`；真机验收按 `docs/operations/device-acceptance-checklist.md` |
| 局内代码、音频起点 | `docs/architecture/live-runtime.md`（真机开局后关 GC，不要加每帧分配）、`audio.md` |
| 界面（首页、列表、封面、动画） | `docs/coding-standards/12-ui-frame-budget.md`、`11-animation.md`、`docs/reference/ui-style-guide.md`（字距只能走 `LibraryUi` 的接口，CI 会查） |
| 加素材、删资产 | `docs/operations/asset-provenance.md` 和 `docs/reference/audio-credits.md` 登记来源；删之前跑 `Tools/audit-dead-assets.ps1`（见 `pre-release-asset-audit.md`）；图集与皮肤看 `material-pack-import.md` 的 R1–R7、`notes-atlas-spec.md` 的「联动修改」 |
| 材质包 | `docs/plans/material-pack-backend.md`（包格式与安装事务）、`docs/architecture/resource-pack-screen.md` |
| NextRUSH+ / Sonolus | `docs/architecture/native-next-rush.md`、`next-rush-compatibility.md`、`server-screen.md`（Sonolus 画面含第三方内容，截图不要提交） |
| 档案、成就、商店 | `docs/reference/achievement-rules.md`（判定口径）、`docs/architecture/achievement-api.md`、`docs/plans/player-profile-and-results.md`（Best 30 与备份格式） |
| AssetBundle、字体、包依赖 | `docs/architecture/asset-bundles.md`、`docs/reference/fonts.md`；改 `Packages/manifest.json` 前看 ADR 0003 的「踩坑」 |
| 界面文案、多语言 | `docs/reference/ui-style-guide.md` 的「多语言」（写法和宽度）、`docs/plans/localization.md`（语言档位、英文点缀的改法）、`docs/decisions/0008-gettext-localization.md`；字形看 `docs/reference/fonts.md` 的「各语言的字形」；补译用 `l10n-translate` skill（`docs/operations/l10n-translation-workflow.md`） |
| 出包与发布 | `docs/operations/android-build.md`（Gradle 缓存的坑）、`ios-build.md`（Actions 出 ipa、iOS 与 Android 的差异）、`release.md`（`AndroidBundleVersionCode` 只增不减） |

## 约定

- **代码规范**（`docs/coding-standards/`，CI 会检查）：私有字段 `_camelCase`；序列化字段用 `private` + `[SerializeField]`，命名 camelCase，禁止 public 字段；常量 `ALL_CAPS`；每个特性单独一行；事件用 `event Action<T>`，触发方法命名为 `Raise<事件名>`。动画方面，Inspector 配置的用 `Tween*` 组件，代码计算的用 LitMotion，由创建者在禁用或销毁时取消。
- **界面文案**走 `L.T` / `L.TC` / `L.N` / `L.Eyebrow`（`OpenSekai.Shared.Localization`，ADR 0008），中文原文就是键。`verify-structure.ps1` 按文件统计没走 `L` 的中文字面量，只许减少（基线 `Tools/l10n-baseline.txt`）；日志行不计，确实不是界面文本的行标 `// l10n-ignore`。不要在静态字段初始化器里调用 `L.T`，那时语言还没加载。改了文案要跑 `Tools/l10n-extract.ps1` 更新 `messages.pot` 和各语言 PO（CI 查 `-Check`）；改过原文的条目在所有语言里变成 fuzzy，要补译。发布前 `verify-structure.ps1 -Release` 要求英语和日语没有缺译和 fuzzy 条目。
- **判定测试不要手搓音符**：用真实谱面经 `RuntimeChartConverter` 转换出的音符，由 `LiveHarness` 驱动真实的 `OnUpdate`/`OnInput`。用例里要设置 `LiveConfig.LoadMasterConfig()` 和 `LiveConfig.UseLegacyJudgeTiming = false`。逐帧驱动时时钟只能前进。
- **编辑器存档**：编辑器里的存档（`persistentDataPath` 下的设置、曲库、服务器列表等）可以随意修改，不需要事先征求同意。
- **测试数据**：fixture 放在 `Tools/fixtures/`，路径相对项目根解析。需要写盘时用 `Path.GetTempPath()` 加 Guid 建目录，在 `[TearDown]` 删除。不写 `persistentDataPath`，改过的静态状态在 `[TearDown]` 里恢复。
- **文档**：`verify-structure.ps1` 检查 Markdown 链接和标题锚点，改文档或移动文件时要保持链接有效。
- **提交信息**：近期历史多为一句英文祈使句（如 "Restore stage animation when background motion is re-enabled"）。
- **提交范围**：「提交工作树中的更改，并附上恰当的提交信息。」是 Claude Code 自动生成的提交指令，用户只是点了「提交」按钮。
- **输出量大的机械活**交给 `digest` 子代理，但 Unity 编译和测试例外：自己跑 `Tools/run-tests-in-editor.ps1`，它的报告已经很短，修失败时也需要细节。
