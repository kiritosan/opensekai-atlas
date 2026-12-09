# Next SEKAI 引擎计划

> **名称（2026-12-05）**：原称「动态舞台引擎」。它从那天起也运行原生加载器拒绝的普通谱面（第 7 节决策 2），所以改称「Next SEKAI 引擎」，与程序集 `OpenSekai.NextSekai` 和场景 `NextSekaiLive` 一致；代码里指引擎的标识符同步改名（`NextSekaiEngineSwitch`、`EnterNextSekaiEngine`、`PlayResult.IsNextSekaiEngine`、`RankingEligibility.NextSekaiEngine`），指「谱面带动态舞台」的 `HasDynamicStage`、`IsDynamicStagePlayable` 不变。文件名保留。
>
> 状态：S0–S3 已完成并通过真机验收（2026-12-04）；S4 进行中：背景、HUD、曲目信息页、暂停、结算特效、打击音效、打击光效（原引擎打击特效，随舞台形变映射）、音符颜色样式、样式交叉淡化、资源包音符贴图和打击特效皮肤已接入，S4 待真机验收。第 7 节的决策已于 2026-12-03 由用户确认；2026-12-04 选定以解释器执行上游编译产物（第 4 节）。
>
> **默认打开（2026-12-04）**：1.0.4 发布时开关（当时叫 `DynamicStageSwitch`，现为 `NextSekaiEngineSwitch.Enabled`，`OpenSekai.App.Playback`）默认 `false`，因为真机实测时服务器上的大部分动态舞台谱面跑不起来：Next SEKAI 编辑器把显示名写成指向不存在实体的引用，解释器加载时报错。原因已查清并修复（第 6.1 节），并在真机上验收（同一天又修了长条身盖住音符的叠放问题，见 4.7 节），默认值改为 `true`。关闭开关时，开局和服务器入库都按原来的方式拒绝动态舞台谱面（「动态舞台（…）」）。
> 制定日期：2026-12-03，仓库基线 `c799eab7`。
> 上游锁定：Next SEKAI 官方引擎 `bfe61449e20484fd403d5314aba61a740aab3486`（2026-11-01）；NextRUSH+ `5dd119156a7f9041403086134cd0a10c66a3d4c1`（2026-11-28）。两者均为 MIT 许可，NextRUSH+ 是官方引擎的 fork，舞台实体的字段一致。
> 关系：本文取代 [NextRUSH+ 完整谱面支持计划](next-rush-support-plan.md) 中 P5（动态舞台）的做法。固定舞台的原生谱面继续走现有加载器，见 [NextRUSH+ 原生加载](../architecture/native-next-rush.md)。

## 1. 目标与边界

为 Next SEKAI 系谱面（Next SEKAI 官方服的 `coconut-next-sekai-1`、Sbuga 的 `next-rush`、UntitledCharts 的 NextRUSH+）中带动态舞台的谱面，单独实现一套打歌引擎。它与现有引擎（`LiveLogic`、`NoteBase` 体系、`LaneView`）分开，有自己的谱面编译、每帧求值、输入判定和渲染，只在时钟、音频、计分、结算这些与舞台无关的地方复用现有代码。

目标是在锁定的上游版本下，画面几何与判定框和上游一致：镜头、多舞台、舞台变换、遮罩、轨道中心、判定线高度、样式，以及挂在舞台上的全部音符和连接。

不做的事：

- 通用 Sonolus 播放器。解释器只实现游玩模式、只覆盖锁定版本用到的运行时函数；加载时检查，遇到没实现的函数直接拒绝。
- 技能与 Fever。沿用 [NextRUSH+ 计划 3.2 节](next-rush-support-plan.md#32-技能与-fever-的明确处理) 的约定，相关实体只校验语法后忽略。上游依赖 Fever 的绘制（`fever_boundary`）也不实现。
- 预览（preview）和观看（watch）模式。只做游玩，以及游玩引擎里的自动播放。
- 旧 JSON / SUS 谱面。它们与动态舞台无关，继续走现有引擎。

## 2. 为什么单独做

动态舞台推翻了现有引擎的几条底层假设，在原引擎上打补丁的代价比另起一套更大：

| 现有引擎的假设 | 在哪里 | 动态舞台下的情况 |
| --- | --- | --- |
| 触点先换算成一个轨道小数，之后全部在一维轨道坐标上判定 | `TouchLane.Resolve`、`LiveInputRouter.ResolveJudgmentLane`、`LiveConfig.JudgmentPositions` | 同一触点在不同舞台上对应不同轨道，舞台旋转后轨道轴可以是竖的；判定框是每个音符一个屏幕空间四边形 |
| 只有一条全局判定线 | `LiveConfig.JudgmentPositions`、`widthX` | 每块舞台各有判定线，高度（`yOffset`）随时间变 |
| 音符从固定出生点线性插值到判定线，按进度缩放 | `BaseNoteView.CalcNotePosition` | 上游用指数接近曲线，透视强度 `stageTilt` 可在 0–1 间变化，再叠加每块舞台的仿射变换 |
| 长条网格在轨道空间一次建好 | `LongNote` 与原生连接渲染 | 首尾可以挂在不同舞台上，条身要在两端的变换之间插值，需要逐段细分 |
| 舞台是固定美术资源 | `LaneView`、`LanePart` | 分割线、边框、判定线样式、颜色和透明度都由谱面事件驱动，要程序化绘制 |

另外，上游的舞台格式在 2026 年 4 月到 11 月改过多次（`ZoomChange` 换成 `CameraChange`、加入单块舞台的变换、遮罩移进遮罩事件、9 月加入抬升、11 月加入可配置的旋转中心），`revision` 0/1/2 的抬升含义也不同。把这些放在独立引擎里，跟进上游时不会牵动 JSON / SUS 和固定舞台谱面的判定。

## 3. 上游模型摘要

以下按锁定版本的 `sekai/play/dynamic_stage.py`、`sekai/lib/stage.py`、`sekai/lib/layout.py` 和 `sekai/play/note.py` 整理，实施时以源码为准。

### 3.1 实体

| 实体 | 字段 | 作用 |
| --- | --- | --- |
| `Stage` | `fromStart`、`untilEnd`、四条事件链的首项 | 一块舞台。一局可同时有多块，各有判定线 |
| `CameraChange` | `lane`、`size`、`zoom`、`zoomTargetLane`、`zoomTargetY`、`zoomVerticalAlign`、`rotate`、`stageTilt`、`ease`、`next` | 全局镜头：平移与视野、缩放、旋转、透视强度 |
| `StageTransformChange` | `rotate`、`xLaneTranslate`、`yLaneTranslate`、`elevation`、`anchor`、`rotationCenter`、`rotationCenterXOffset`、`rotationCenterYOffset`、`ease`、`next` | 单块舞台的旋转、平移、抬升 |
| `StageMaskChange` | `lane`、`size`、`maskNotes`、`ease`、`next` | 可见宽度；`maskNotes` 同时裁剪音符画面和判定框 |
| `StagePivotChange` | `lane`、`divisionSize`、`divisionParity`、`yOffset`、`yBeatOffset`、`ease`、`next` | 轨道中心、分割线规格、判定线高度 |
| `StageStyleChange` | `laneColor`、`judgeLineColor`、`judgeLineStyle`、左右边框、`fullWidth`、`laneAlpha`、`judgeLineAlpha`、`divisionLineAlpha`、`noteAlpha`（`alpha` 已弃用）、`ease`、`next` | 外观 |

事件按 `next` 成链，用 0–41 号缓动插值。音符、锚点和连接端点通过 `stage` 字段挂到舞台上。镜像会翻转轨道、旋转角、平移和左右边框。

### 3.2 坐标管线

1. 镜头（`CameraInfo`）决定一个基础布局 `LayoutTransform`：`size` 换算成横向缩放，`lane` 是横向平移，再按 `zoom` 绕目标点缩放、按 `rotate` 旋转。
2. 轨道坐标经接近曲线投到屏幕。`stageTilt` 为 1 时是完整透视（`APPROACH_SCALE^(1-x)` 形式），为 0 时是平面线性，中间按保持消失线不动的切片插值。
3. 每块舞台叠一个 2×3 仿射矩阵 `StageScreenTransform`：先做抬升投影，再绕旋转中心旋转，最后平移。有舞台变换时强制锁定宽高比。
4. 反算触点用矩阵的逆；舞台被压成一条线时改用伪逆。

### 3.3 音符与舞台

- 音符保存相对轨道中心的偏移 `rel_lane`。判定用的轨道在预处理时按判定时刻的轨道中心定死；画面上的轨道随当前轨道中心移动。
- 判定框在预处理时按判定时刻的镜头和舞台姿态算好，是屏幕空间四边形（`compute_hitbox_at_time`）。挑选音符时比较触点到判定线段的距离。
- 长按、滑条和空按每帧按舞台当前几何重算（`FrameInputGeometryContext`）。空按归给最近那块舞台的轨道。
- Flick 方向要扣掉镜头和舞台的旋转角。
- 附着点和长条两端挂在不同舞台时，轨道、判定线高度、透明度和变换都在两端之间插值。

## 4. 架构

### 4.1 做法：执行上游编译产物

不逐行移植上游的 Python 源码，而是在 C# 里实现一个 Sonolus 游玩模式解释器，直接执行上游引擎编译出来的节点图。上游每次更新，重新编译、重新生成基准即可，不用跟着改移植代码。

| 部分 | 内容 |
| --- | --- |
| 编译产物 | 锁定版本的游玩模式：27 万个节点、89 个原型、ROM 和选项配置。由 `Tools/next-sekai-baseline.ps1 -Prepare` 编译并发布到 `Assets/Game/Resources/NextSekai/`，见 [引擎编译与几何基准](../operations/next-sekai-baseline.md) |
| 解释器 | `SonolusPlayRuntime`（Core）。节点图展平成数组后递归求值，数值一律用 `double`，运算语义逐条对照 sonolus.py 的参考解释器。实现游玩生命周期：预处理、出生排序、出生、初始化、顺序更新、触摸、并行更新、终止 |
| 宿主接口 | `ISonolusPlayHost`：绘制、音效、粒子，以及皮肤是否有某个精灵等查询。解释器只调接口，不知道 Unity |
| 引擎外壳 | 新程序集 `OpenSekai.NextSekai`：场景、时钟、背景音乐、触摸输入、四边形渲染、精灵映射、结算 |

解释器在编辑器里跑 `lane-color-demo`（293 个实体）约 0.3 ms 一帧。

### 4.2 程序集与目录

| 部分 | 位置 | 说明 |
| --- | --- | --- |
| 解释器 | `Runtime/OpenSekai.Core/NextSekai/`，命名空间 `OpenSekai.NextSekai` | 纯 C#。测试放 `Assets/Tests/Core` |
| 引擎外壳 | 新程序集 `OpenSekai.NextSekai`，目录 `Runtime/OpenSekai.NextSekai/` | 引用 Core 和 Game |
| 接入 | `OpenSekai.App` | 路由、开局、结算回到曲库或服务器详情页 |

依赖方向变为 `App → NextSekai → Game → Core`，App 同时直接引用 Game 和 Core。Game 不得引用 `OpenSekai.NextSekai`。新程序集要加进 `Tools/verify-structure.ps1 -CheckAssemblies` 的边界规则，禁止它引用 App 和 Editor。

### 4.3 与原引擎的共享边界

| 复用 | 现有代码 |
| --- | --- |
| 谱面解析与兼容预检 | `NextRushChart`、`NextRushCompatibility`（只用来判断该不该走新引擎；新引擎直接吃 Sonolus 关卡数据） |
| 时钟与补偿 | `TimingCompensation`（音频延迟、判定偏移）、`InputTimeMapping` 的回推规则、`SoundManager` 的局内背景音乐 |
| 原始触摸采集 | `NativeInput.ActiveTouches`（与 `InputSystemTouchSource` 同源），由 `NextSekaiTouchInput` 换算 |
| 计分 | 累积摊分（`ScoreLogic` 的规则），由 `SonolusJudgmentTally` 读解释器写进各实体 `EntityInput` 的判定 |
| 结算 | `PlayResult`、`PlayResultHandoff`；历史记录待定（见 4.4 节） |
| 素材 | 音符、箭头、节点和长条用当前音符皮肤的图集 `next_sekai.png`（和局内同一套代码生成的美术）；舞台、判定线和光效用同一图集里的白色形状按界面配色上色；音效用局内的打击音和资源包音效（4.9 节）；粒子用局内打击特效的图集 `tex_note_common_all_v2.png`（4.10 节） |

不复用：`LiveLogic`、`NoteBase` 体系、`LiveInputRouter`、`TouchLane`、`BaseNoteView`、`LongNote` 网格、`LaneView`。

### 4.4 开局与路由

- `PlayService.PrepareChart` 对 NextRUSH+ 谱面（服务器临时游玩和已入库的都算）先做兼容预检：报告里出现第 3.1 节任一实体，且没有无效数据和未知实体（`NextRushCompatibilityReport.IsDynamicStagePlayable`）时，直接把原始关卡数据读成 `SonolusLevel` 交给新引擎，不经 `NextRushChartLoader`；否则照旧编译。`NextRushChartLoader` 本身仍拒绝动态舞台。`SonolusLevelInstaller` 入库时对这类谱面跳过原引擎的编译检查。
- 原生加载器拒绝的谱面在开关打开时同样走这条路径（`NextSekaiEngineSwitch.TakesRefused`，判断依据是 `NextRushCompatibilityReport.IsUpstreamPlayable`），服务器入库和临时游玩的检查也一样放行。
- 动态舞台（及上一条的回退谱面）已接入练习（含区间试听/挑段、进度条拖动及四象限调速与判定/流速跟随）、段位（含自定义扣血、归零判定、禁暂停、变速段位与跨场景衔接）、无变速、死亡和完美模式。
- 开局时先加载引擎（`NextSekaiEngineCache`，节点图在线程池解析，一个进程只加载一次），准备资源包的贴图（与原引擎开局相同的 `MaterialAudioPreparation.PrepareAsync`），再把开局数据（`NextSekaiBootData`，其中 `Views` 是给局内视图用的 `FreeLiveBootData`，见第 4.7 节）写进 `NextSekaiBoot` 静态槽，切到 `NextSekaiLive` 场景（`SceneManager.Scene.NextSekaiLive`）。和 `Core` 一样从曲库直接进入，结束后经 `TransitionBlank` 回到曲库或服务器详情页。
- 成绩经 `PlayResultHandoff` 返回，曲库和服务器页照常显示结算。**成绩和普通谱面一样写进游玩历史、Best 30 和 Ranking Score（1.1.0 起，第 7 节决策 3 已取消）**：开局时 `PlayService` 把 `PlayHistoryRecorder.Current` 和局内视图用的 `FreeLiveBootData`（带谱面哈希、是否 Ranked、重试来源）交给场景，`NextSekaiLiveController` 结束时调 `IPlayHistoryRecorder.Finish`，把返回的结算放进 `PlayResult`。计分规则版本用 `PlaySessionContext.RULES_VERSION`，不另设标识。结果仍带 `PlayResult.IsNextSekaiEngine` 标记；只有记录抛异常时结算页才按「未记录」显示（`RankingEligibility.NextSekaiEngine`）。自动演奏、没有谱面哈希等情形的资格判断由记录端统一处理。自动演奏的判定和原引擎一样计入「自动判定」（`autoCount`），不算 Perfect。

### 4.5 每帧流程

1. 时钟（`NextSekaiLiveController`）：有局内视图时，先显示曲目信息页，时钟停在开局前 2 秒处等它淡出（4.11 节）；之后从开局前 2 秒起自由走时；走到背景音乐的起点时恢复播放，之后跟随音频时钟（扣除音频延迟），音乐结束后再自由走时。谱面时间等于音频文件时间减 `bgmOffset`；扣除判定偏移后作为解释器的时间（`RuntimeUpdate.time`），只增不减。
2. 把本帧触点换算成 Sonolus 屏幕坐标（y 从下 -1 到上 1，x 按宽高比缩放），连同按下、抬起、位移、速度写进触摸数组。事件时间按 `InputTimeMapping.FromClock` 的规则从帧时钟回推（最多 250 ms，不超前），用双精度。自动播放时换成 `SonolusAutoplay` 的触点。
3. `Step` 跑一帧生命周期；绘制调用经宿主接口进渲染缓冲，音效进 `SonolusSoundEffects`（4.9 节），之后播出本帧到点的排定音效；粒子的生成、移动和销毁有局内视图时进 `NextSekaiHitEffects`，没有时进 `SonolusParticles`（4.10 节）。
4. 渲染缓冲按 z 排序后提交；本帧的打击按音符交给原引擎的打击特效播出（没有局内视图时，粒子按本帧时刻算出各自的画面，写进叠在舞台上的第二张网格）。
5. `SonolusJudgmentTally` 统计本帧结束判定的音符，每计一个音符触发一次 `Judged`，局内视图据此更新判定字、分数和连击。全部判定完再过 2 秒结束；最后一个音符过后 10 秒仍未判定完也结束。暂停卡片里可以重试或退出（4.11 节）。有局内视图时，完成的一局先按原引擎的规则播结算特效（全 Perfect、Full Combo、Clear；自动演奏为 Clear），音乐照常播放，4 秒后再回到结算页。

上游在同一次 `Step` 里既判定又绘制。外壳按原生局的口径拆开两条时钟：解释器的判定时间如上，绘制时间是谱面时间加画面延迟，两者之差经上游引擎的输入偏移告诉解释器；局内视图（HUD、背景、2DMV）也画在同一个画面时钟上（音频文件时间加画面延迟，`NextSekaiLiveController.ViewTimelineSeconds`）。练习暂停时舞台和视图都停在准确位置，不加画面延迟。

### 4.6 输入与判定

判定完全由上游引擎决定：判定框、挑选音符、长按与滑条的常驻检查、Flick 方向、空按都在节点图里。外壳只负责把触点按 Sonolus 的约定喂进去（同一触点的 id 稳定、首帧 `started`、末帧 `ended`、时间是音乐时间）。

上游判定窗口和项目的 [判定参考](../reference/judging.md) 逐帧相同（S0 已核对 `sekai/lib/buckets.py`），所以第 7 节决策 1 不需要改写判定，只需要计分走项目规则：`SonolusJudgmentTally` 遍历带输入的原型实体，按消失顺序把 `EntityInput` 的判定档（1 Perfect、2 Great、3 Good、0 Miss）累积摊分，Great 85%、Good 50%，Perfect 和 Great 保持连击。伤害音符和原引擎的 NextRUSH+ 路径一样算作计分音符：避开记 Perfect，碰到记 Miss。

生命值扣减与失败已与原引擎对齐（普通失误 `min(500, ceil(20 × 1000 / 总物量))`、伤害音符 40，段位自定义伤害、`FailOnZero` / `IsLastSong` 及无暂停退后台归零失败）；暂未实现：`accuracy` 进入延迟统计。

**自动播放**（`SonolusAutoplay`）：Sonolus 的游玩模式没有自动播放（上游的自动播放是另一个观看模式）。预处理之后，每个计分音符的判定时刻和判定框都在内存里（`target_time` 在实体数据第 26 位，判定框在共享内存第 19 位起，`NextSekaiAutoplayTests` 用引擎布局核对这两个位置）。自动播放据此安排触点，走与手动演奏相同的输入路径，由引擎自己判定：

- 一条滑条是一根手指，依时刻经过链上（`next`）和附着在链上的每个计分音符的判定框中心。第一个音符是按下类（Tap、头部）时在它的时刻按下；否则（滑条从 Trace 或中间点开始）手指在它的时刻从台外跳进判定框，不划过路上的音符。尾部是 Release 时在它的时刻原地抬起，否则先移到台外再抬起。
- 不在滑条上的 Tap 用一个短触点，抬起前移到台外。Trace、中间点、Release 和 Flick 这类不认新按下的音符，手指提前 50 ms 在台外按下，到时刻跳进判定框；Release 在框里抬起，其余移到台外再抬起。
- 「台外」沿音符所在车道的方向往两侧找（3、6、12 个车道宽，最后 50），取第一个不在附近 ±0.25 s 内任何音符车道带里的点。引擎认领按下时只看车道带、不看判定线远近，所以这一步是必要的：落在别的音符车道带里的按下会被那个音符提前认领（Bad 或 Good），原地抬起会被附近的 Release 认成抬起。
- Flick 只划一下，方向按判定框算：框的「上」方向（左右上角中点减左右下角中点）加上音符方向（上、左上、右上、下、左下、右下；镜像选项 `#MIRROR` 打开时左右互换）。滑条上的 Flick 由滑条手指在到达时划，不另起触点。
- 触点时间取音符自己的时刻，所以每个音符都是 0 误差的 Perfect。同一时刻普通触点排在划动前面，因为引擎只读前 16 个触点。
- 已知限制：滑条手指一直按在判定框中心，宽滑条上有伤害音符横扫过来时会碰到（这类谱面要求玩家在滑条带内躲闪）。自动播放不躲，这些伤害音符记 Miss。

### 4.7 渲染

- 舞台画在原引擎的局内视图里（`NextSekaiViewHost`）：`LiveViewFactory` 建出 `FrontUIView` 和 `Background2DView`，背景（谱面视频、商店舞台或封面）、分数、连击、生命值、判定字和结算特效都是普通模式的原样，资源包的皮肤照常生效。视图的车道、音符显示率线不显示（舞台自己画）。曲目信息页、暂停按钮和继续时的倒计时也是视图自己的（4.11 节）。舞台网格挂在前景相机下，按相机的 `orthographicSize` 缩放（Sonolus 屏幕坐标 y 从 -1 到 1），`sortingOrder` 为 -95（没有局内视图时，粒子网格是它的子物体，为 -94）：在视图车道（-100 左右）之上、分数与生命值（-92 起）之下；背景在几何队列里，先于舞台画出。场景自带的相机不再画任何层，只在最底下清屏。视图不判定、不生成音符，时钟由控制器给（音频文件时间），谱面视频在背景音乐开始时起播。
- 没有 `Views`（测试直接发布开局数据）或视图建立失败时，退回到场景相机单独画舞台：正交相机（`orthographicSize` 为 1），坐标系与 Sonolus 屏幕坐标一致。
- 绘制调用给出精灵 id、四个顶点、z 和透明度。外壳把精灵 id 映射到项目素材（`SonolusSkinMap`，经 `SonolusSpriteStyle.For`）：上游皮肤 1351 个精灵名按种类归到图集里的一块区域、区域内的像素矩形、这块矩形在上游四边形里的位置（可以伸出四边形，像 Sonolus 皮肤的精灵变换）和颜色。映射表在加载时按名字建好，每帧只查数组。关卡把音符改成某种颜色（上游 `note_style.py`，精灵名以颜色词结尾，如 "Sekai Slide Note Left Red"）时，按颜色挑皮肤里最接近的一套美术：红用 Flick，绿用长条，黄用 Critical，紫用 Damage，蓝和青用 Tap，黑用 Tap 再压暗；箭头黄色用 Critical 套、其余颜色用 Flick 套，黑色同样压暗；长条的 trace 保留 trace 的形状，名字里的 Neutral 按默认处理。没映射到的精灵（预览用精灵、整块音符精灵、固定舞台图）在 `HasSprite` 里报告缺失，上游会自己走回退。
- 图集是每套音符皮肤纹理目录里的 `next_sekai.png`（2048 × 1536），由 `ArtSource/Tools/Notes.cs` 和 `notes.png` 等同一套代码画出，布局在 `NextSekaiSkinLayout`（Core，生成器也编译它）。内容：8 个 354 × 188 的音符格（与 `notes.png` 的格子一致，外加 Damage）、6 种节点、长条带、同时线、各尺寸的普通与斜向箭头（普通、关键各一套）、摊平的车道和判定线（`ArtSource/Tools/StagePieces.cs`），以及纯色、渐变、光晕三种白色形状。每块四周留 4 px 透明边。来源登记为自制，见 [素材来源](../operations/asset-provenance.md)；不使用上游参考皮肤。
- 音符本体、箭头、节点和长条是皮肤本身的美术。舞台和判定线是局内 `lane_base`、`lane_line`、`judgeLine`（`ArtSource/Tools/Hud.cs`）用同一套公式摊平后的图：纵向是深度（0 为消失点，1 为判定线，画到 1.5），横向是上游四边形的宽度。车道背景是地面（越近越实、判定线附近一抹紫光），分割线是细的内线，舞台边线是外侧的亮边（中心在舞台边缘，一半伸进舞台），判定线是带圆角、边框和两颗菱形的横条，上游的每车道判定分隔线画成局内判定线上的刻度。上游判定线的上下渐变条和两端边框已经包含在横条里，报告为「有但不画」（`SonolusSpriteKind.Hidden`）。带颜色的车道背景仍是纯色，带颜色的判定线把横条往该颜色染。唯一的例外是默认舞台：谱面没有 `Stage` 实体时，上游画自带的默认舞台，判定线颜色在代码里定死为紫色（`sekai/lib/stage.py` 的 `draw_basic_stage`），谱面改不了它，所以画成不着色的局内判定线（`SonolusLevel.HasStages`、`SonolusSkinMap.OnDefaultStage`），和普通谱面一样。有 `Stage` 的谱面跳过默认舞台，每条判定线的颜色都来自它自己的 `StageStyleChange`（没写时是中性色，不是紫色），所以那里的紫色是谱面指定的，照常染紫。引导线和槽位光效仍用白色形状按 `ArtSource/Tools/Core/Theme.cs` 的配色上色。
- 舞台的几块（`SonolusSpriteKind.Floor`）不能整张贴上去：透视纹理映射会把深度按平面透视分布，判定线附近只分到很少几行。批处理把四边形沿长度切成 32 条，每条的纹理行取它两端的深度；深度范围是上游 `DynamicLayout.stage_lane_t`、`stage_lane_b`（关卡内存第 15、16 项），每帧开始前从运行时读出。判定线（`SonolusSpriteKind.Bar`）切成三段：两端按四边形高度保持原比例，圆角和菱形不变形，中段拉伸；太短时两端各取一部分。
- 长条带的两条边轨落在四边形边缘内侧，与局内一致（局内条身比车道窄 0.1 单位，边轨在其外 0.4 单位的纹理里）；透明度跟随设置里的「长条条身透明度」（`NextSekaiBootData.LongNoteOpacity`）。
- 按住中的长条身，上游每一段画两遍：先画普通带，再在同一四边形上画按下带，两层透明度轮流交叉淡入淡出（普通层从 0 升到 1 时按下层保持 1，随后按下层从 1 降到 0）。两层半透明叠起来比一层更不透明，和局内单层、颜色在两带间脉冲的效果不一样。`SonolusQuadBatch` 把紧跟在普通段后、四边形相同的按下段并进前一段：透明度取两层合成后的值 n + a − n·a，纹理取两带交界处的那一行，按下层所占比例 a / (n + a − n·a) 由双线性过滤插出来（图集里按下带紧挨在普通带上方，见 `SonolusQuadBatch.PulseLastRibbon`）。
- 尺寸换算与局内一致：一个车道 1.19 单位，贴图 108 px 一单位；音符本体的第 50～133 行正好填满上游给音符的高度。上游把箭头摆成判定线上一块边长为「音符宽度的一半」的正方形，这里按局内比例把对应尺寸的箭头立在正方形底边中点；向下的箭头是同一张图上下翻转，向右的箭头由上游自己交换左右顶点。
- 音符本体：上游画左中右三段，端头固定 0.25 车道（细板 0.125）。`notes.png` 的端头带标记，按上游宽度挤压会变形，所以 `SonolusSkinGeometry.Reslice` 把三段拼回整块，按皮肤的端头宽度（45 px，约 0.35 车道）重新切开；比两个端头还窄的音符只画两端，各取一部分。
- `SonolusQuadBatch`（Core）收集一帧的绘制、合并本体切片、算出每块四边形的顶点、纹理矩形和颜色，再按 z 稳定排序（同 z 保持绘制顺序，与 Sonolus 一致），不分配内存。上游引擎给几乎所有精灵的 z 都是 16（基线里只有个别 Guide 是 2 和 23），所以谁盖住谁取决于谱面里实体的先后；编辑器导出的谱面把长条（`Connector`）排在全部音符之后，长条身会盖住它下面经过的单点、Flick 尾和节点。排序因此多做三步：同一 z 里，先把轨道底板、分道线、边线和判定线（`SonolusSkinMap.LayerOf` 归为 `Stage`）沉到最前面，与局内一样画在一切之下；紧接着排舞台顶端的遮罩 `#STAGE_COVER`（归为 `Cover`，对应上游 `layers.cover`，在舞台之上、出现位置线与音符之下）；再把长条身、Guide、出现位置线和同时押线（归为 `Ribbon`）提到该 z 第一个音符、箭头或节点（`Note`）之前，其余的顺序不变。舞台要单独处理，是因为谱面没有 Stage 实体时，引擎的默认舞台在所有音符和长条身之后才画，半透明的深色底板会盖在它们上面，长条身明显发暗（2026-12-04 真机实测，茶汤谱面）。2026-12-04 用服务器上的 ENDYMION（`UnCh-d0d3d9917d5643d6a28a8b70963a40f6`）验证：改前 9000 帧里 4960 帧有长条身画在同 z 音符之后，改后为 0，非长条身的顺序与原来的稳定排序完全一致。`NextSekaiQuadRenderer` 只负责写进一张动态网格后一次绘制。上游的四边形是透视里的梯形，直接按两个三角形插值会沿对角线折开，所以每个顶点写 (u·q, v·q, q)，q 由对角线交点算出，着色器 `Sekai/NextSekai/Quad` 逐像素除回去。
- 音符出现位置（遮罩）：玩家设置里的 `NoteShowRate`（`NextSekaiBootData.NoteShowRate`）映射为上游的 `#STAGE_COVER_VERTICAL = 1 − NoteShowRate`，配合 `Stage Cover Mode = STAGE_AND_LINE`（同时绘制遮罩和底边出现位置线）、`#STAGE_COVER_ALPHA = 0.6`（与原引擎 `FrontUIView.prefab` 的 `HideArea` 一致）和 `Stage Cover Note Speed Compensation = OFF`（保持音符流速与动态舞台判定框不变）。含 `StageTransformChange` 的谱面按上游规则自动忽略遮罩。
- 用哪套皮肤跟着设置里的音符皮肤走（`NextSekaiBoot.NoteSkinIndex`）。材质包替换的音符贴图也跟随：开局时 `NextSekaiSkinPatch` 把图集复制到一张渲染纹理，再把材质包换掉的每个音符槽位（`NextSekaiSkinSlots`）的图画到它在图集里的区域上，舞台改画这张纹理。槽位和区域一一对应：7 种音符本体和伤害音符（材质包图按 `NoteSlice` 取出的那块，放进单元格去掉首末空行后的 354 × 186）、5 种节点、24 个向上的箭头、长条条身和同时线；图按区域大小缩放，四周的留边写成边缘像素的颜色、透明度 0，与生成器一致。材质包里的 `Scale`、`Position` 不作用于动态舞台；向下的箭头仍用向上箭头翻转，伤害音符的摩擦节点没有槽位、引导线是染色的白色形状，这几样保持内置。槽位图取自局内视图开局数据里的 `NoteSkin`（只有局内视图建成时才用，建失败时皮肤已经释放）。舞台和判定线另有轨道类资源包的 5 个动态舞台槽位（`NextSekaiSkinSlots.Stage`：`lane.stage.floor`、`lane.stage.divider`、`lane.stage.border`、`lane.stage.judgeLine`、`lane.stage.judgeTick`），给的是已经摊平、按图集格子布局画好的图，同样整张缩放进对应区域，取自开局数据里的 `LaneSkin`。局内视图自己的三个轨道槽位（`lane.base`、`lane.dividers`、`lane.judgeLine`）是按局内透视画的整张图，对不上引擎的四边形，不作用于动态舞台；没有动态舞台槽位时保持内置的舞台和判定线。格子的尺寸和画法见 [轨道皮肤资源包](../operations/material-pack-lane.md#动态舞台槽位)。渲染纹理丢失（`IsCreated` 为假）时在下一帧开头重画，其余时候每帧不做事。
- 离线核对：在 Core 里跑真实关卡、按同样的逻辑栅格化，看过上游测试关卡和服务器样本的若干帧，本体、箭头、节点、长条和透视都对得上。编辑器里的截图核对待做（`NextSekaiLiveTests` 会把画面写到 `TestResults/next-sekai/`）。

### 4.8 性能约束

和 [打歌运行时](../architecture/live-runtime.md) 一样，真机开局后关 GC，每帧零分配。解释器在内存块长到稳定大小后不再分配；节点求值是递归，最深 65 层。真机上 IL2CPP 的求值耗时在 S5 测量；不够时的办法依次是：缓存只读子树的结果、把热点原型的回调预编译成 C# 委托树、按需跳过不可见舞台的绘制。

### 4.9 音效

上游引擎自己按音符种类和判定挑音效（`sekai/lib/effect.py`、`get_note_effect`），某个音效不可用时它会自己退回（例如 Critical 没有专用音时用 Perfect 音）。外壳只负责两件事：给每个音效找声音，以及按 Sonolus 的规则播放。

- **对应的声音**（`NextSekaiSoundOutput`）：15 个上游音效对应局内的打击音 cue：`#PERFECT`、`#GREAT`、`#GOOD` 对应 `se_live_perfect`、`great`、`good`；三个 `_ALTERNATIVE`（Flick）都对应 `se_live_flick`；`#HOLD` 和 `Sekai Critical Hold` 对应长条循环音；`Sekai Tick`、`Sekai Trace` 及其 Critical 版本对应 `connect`、`trace` 系列；`Sekai Critical Tap`、`Sekai Critical Flick` 对应 `critical`、`flick_critical`；`#STAGE`（空按）对应 `se_live_tap`。播放走原引擎的同一条路径（`SoundManager`：资源包里有这个音效就用资源包的，音量按音符音量），cue 缺失时按原生 NextRUSH+ 路径的规则退回（`LiveSoundDefine.NextRushFallbackCue`），仍然没有就向引擎报告缺失。
- **资源包音效**：`SoundManager` 从保留的开局数据（`UserDataManager.FreeLiveBootData`）取资源包音效，所以局内视图建立时把自己的开局数据设为保留的开局数据，和原引擎一样；回到曲库时照常释放。控制器开局时加载内置打击音和共用音效的音效包（与原引擎的 `LoadSound` 相同）。
- **播放规则**（`SonolusSoundEffects`，Core）：同一音效在最小间隔内（上游用 0.02 秒）只播一次；排定的音效和循环音的排定停止进队列，按时间（同时按排定顺序）在到点那一帧播出；循环音的句柄对应一次播放。结束、出错或离开场景时停掉所有循环音。
- **自动演奏**打开上游的 `#EFFECT_AUTO`：引擎在预处理时把每个音符的音效排在它的判定时刻，长条的循环音从头排到尾，判定时不再另播。排定的音效按原引擎自动演奏的办法换算到音频时钟（`BaseLiveController.NoteDspTime`：帧时刻对应的 DSP 时间加一个固定提前量），一帧里的几个音效保持原来的间隔。自动演奏的手指落在音符旁的台外，所以不用空按音。
- 手动演奏时引擎在判定那一帧播，立即进下一个音频块，和原引擎手动判定的音效一样。

### 4.10 粒子

上游引擎自己决定在哪里放什么粒子（`sekai/lib/note.py` 的 `play_note_hit_effects`、`connector.py`）：给出效果名、四边形、时长和是否循环，长条的循环效果每帧移动，结束时销毁。某个效果不可用时它会自己退回。

有局内视图时，打击光效直接用原引擎的打击特效播（`NextSekaiHitEffects`，驱动 `TapEffectView` 和 `LongTapEffectView`），和普通谱面是同一套预制体、资源包皮肤和特效套数，所以亮度、大小和层次与原引擎一致。引擎的粒子只用来回答「在哪、是什么」：

- **读出打击**：一帧的生成先记下，帧末按实体（`SonolusPlayRuntime.CurrentEntity`）汇总。音符贴地的光环（`Circular`）给出车道；Trace 和节点没有光环，用它们的方块（`Tick`）。音符的种类、Critical、宽度（`size`）、方向（`direction`，镜像时反向）、颜色（`style`，0–8 与原生 NextRUSH 相同）取自实体的数据和原型名，判定取自实体的判定结果。Tap、Flick 和长条头尾按各自的种类播；Trace 播 Friction；节点播长条节点光；空按播空按的轨道光（空按的光是舞台自己的 `#LANE_LINEAR`，和音符的轨道光在同一组透视线上，但一直伸到屏幕顶端，参考形状单独一个：`SonolusHitGeometry.EmptyLaneReference`；借用音符轨道光的形状会让映射偏离单位矩阵，越往外的轨道偏得越多）；伤害音符不播。引擎自己的轨道光、槽位光、立着的光球、Flick 光束、尾迹都不再画：原引擎的特效里已经有了。车道反推有 1e-5 量级的误差，取到千分之一车道，免得整车道边上多亮一条轨道光。
- **长按**：引擎的长按循环效果（立着的 `HoldLinear`）对应原引擎的一对长按光，每帧随引擎移动；宽度取同一帧被击中的长条头（Tap 头或 Trace 头）里离它最近的那个，引擎销毁时放回。
- **形变**（`SonolusHitGeometry`，Core）：原引擎的特效是按默认舞台摆的。谱面用 `StageTransformChange`、`StagePivotChange`、`CameraChange` 移动、旋转、缩放或倾斜舞台时，引擎给的四边形跟着变。外壳按反推出的车道算出默认舞台上同一打击的参考四边形（形状从上游 16:9 的生成量出：光环 3.5 车道宽、判定线上下各 1.05 车道，近端中心 1.14618 倍、远端 0.853823 倍车道；立着的光 2 车道宽、2 车道高、顶部中心 1.125 倍；方块 8 车道见方；比 16:9 窄的屏幕整个舞台按宽高比缩小），再求从参考四边形到实际四边形的射影变换（单应矩阵）。粒子着色器在相机投影之后把顶点乘上这个矩阵（`HitFxScreenMap`，换到归一化设备坐标），贴地的部分（水平公告板）用光环的矩阵，立着的部分用立着的光的矩阵。默认舞台上矩阵是单位矩阵，画面与普通谱面完全相同。
- **对比**：同一张非动态舞台谱面在两个引擎下同一时刻截图（自动演奏、4:3），特效的种类、位置、宽度和长按光逐项一致，平均像素差从手调时的 19–23 降到 10–15（余下是封面、音符贴图和背景的差异）；带舞台旋转的 MIT 样例（`arc-test`）上，特效落在引擎的光环四边形里、轨道光沿旋转后的车道。

没有局内视图时（视图创建失败），退回下面自己画的粒子：外壳给每个效果名找画法，在引擎给的四边形里按进度画出来。

- **素材**：普通模式打击特效用的图集 `tex_note_common_all_v2.png`（1024 × 1024，`ArtSource/Tools/Effects.cs` 生成，两套内置特效都用它），从 `effect_asset/live/tap_effect/0` 加载，用完释放这个包的引用。图集按音符分四套配色：Tap 蓝、长条薄荷绿、Flick 粉、Critical 金，每套有星、环、钉环、涟漪、光柱、小环、闪光、碎光、光球、脉冲等格子，Flick 和 Critical 另有斜向光带；还有白色的光柱、闪光、碎光和光核。
- **分类**（`SonolusParticleStyle`，Core）：按效果名归到九种画法，按名字里的音符种类选配色。上游引擎的 505 个效果名全部有画法。

  | 画法 | 上游效果 | 画面 |
  | --- | --- | --- |
  | `Lane` | `Lane Linear`、`#LANE_LINEAR` | 从判定线沿车道升起的光柱，逐渐变淡；空按（`#LANE_LINEAR`）只是一闪的白光 |
  | `Circular` | `Note Circular` | 贴在舞台上的环、涟漪和星向外扩散，Critical 多一圈钉环 |
  | `Linear` | `Note Linear` | 立在音符上的半个光球和光核，几颗碎光往上飘 |
  | `Directional` | `Note Directional`、`#NOTE_LINEAR_ALTERNATIVE_*` | Flick 的斜向光带，跟着引擎给的方向倾斜 |
  | `Tick` | `Tick Note`、`Trace` 的 `Circular`、`#NOTE_CIRCULAR_ALTERNATIVE_*` | 小环加一颗闪光 |
  | `Slot` | `Slot Linear` | 每个车道一根细光柱 |
  | `Trail` | `Trail Linear` | 长条尾迹的细光柱 |
  | `HoldCircular` | `Connector Circular`、`#NOTE_CIRCULAR_HOLD_*` | 长按时贴在舞台上的脉冲光和反复扩散的环（循环） |
  | `HoldLinear` | `Connector Linear`、`#NOTE_LINEAR_HOLD_*` | 长按时立着的光球和反复上升的碎光（循环） |

  配色：名字以颜色结尾时（谱面自定义音符颜色，如 `Sekai Flick Note Circular Blue`、`#NOTE_CIRCULAR_TAP_CYAN`）按颜色取：红用 Flick、绿用长条、黄用 Critical，紫和黑没有对应的一套，用 Tap 那套染色，其余用 Tap。否则按名字里的音符种类取：Critical、Flick、长条类（Slide、Trace、Tick、Hold）、伤害音符（Tap 染紫）、其余为 Tap。
- **动画**（`SonolusParticles`，Core）：每个效果从生成那一帧的引擎时间算进度，到时长结束；循环效果按时长循环，直到引擎销毁。每帧把活着的效果写成图集格子的四边形，格子的位置用效果四边形四个角做双线性插值，所以贴在倾斜舞台上的效果也贴着舞台；每个效果有固定的随机种子，碎光的位置每帧一致。立着的效果（`Linear` 一类）的四边形从音符所在的边往上，所以光球只画上半个，不伸到判定线下面。
- **绘制**：粒子网格叠加发光（`SrcAlpha One`；着色器 `Sekai/NextSekai/Quad` 的混合模式由 `_SrcBlend`、`_DstBlend` 控制，舞台仍是普通透明混合），不按 z 排序。结束（包括播结算特效时）和出错时清空。每帧不分配，除非同时存在的效果比以往都多。
- **跟随设置和资源包**：图集从设置里选的特效套数（`NoteEffect`）的包里取；两套内置图集目前相同。资源包的打击特效（`LiveHitEffectSkin`）按槽位生效：每个上游效果对应一个 `hitFx` 槽位（`SonolusParticleSlots`），资源包给这个槽位的模板 `file` 是一整张与内置图集同布局的图集，效果就从这张图上取同样的格子。对应关系按效果种类和配色：轨道光柱对应 `lane.*`（空按 `lane.tap`），贴地的光环对应 `*.aura`，立着的光球对应 `*.particles`，Flick 的光束对应 `*.flick.flash`，长条节点和 Trace 对应 `tick.aura`、`trace.aura`，长按中的循环效果对应 `long.hold.*`；音符的种类取 Critical、Flick、长条（`long`）或普通（`normal.perfect`，上游不区分判定，Great、Good 槽位不用），带颜色的效果按颜色取（黄 Critical、红 Flick、绿长条）。槽位光（`Slot`）和长条拖尾（`Trail`）没有同布局的槽位，仍用内置图集；受伤闪屏不是粒子。每张不同的图集一个网格（都是叠加发光，先后无关），网格挂在舞台下、排序与内置粒子相同。槽位里的 `scale`、`position`、`templateSet` 和序列帧（`kind: "sequence"`）不作用于动态舞台，序列帧槽位的效果用内置图集。上游的效果大小、开关类选项（`#NOTE_EFFECT`、`#LANE_EFFECT`、`#SLOT_EFFECT` 等）保持默认。

### 4.11 曲目信息页与暂停

- **曲目信息页**：和普通模式一样，开局先显示曲目信息页（封面、曲名、难度、谱面作者），设置里「跳过自制谱信息页」打开时不显示（`LegacyLiveBootAdapter.CreateStageViews` 按设置给 `PlayStartEffectEnabled`）。信息页在的时候控制器处于 `Intro` 阶段：时钟停在开局前 2 秒，先跑一帧画出舞台垫在信息页下面，等视图报告信息页淡出（`LiveViewExt.IsIntroFinished`），最长等信息页时长和 6 秒中较长的一个再加 1 秒，然后开始走时，HUD 淡入、暂停按钮生效。没有局内视图时没有信息页，直接开始。
- **暂停**：生命值栏上的暂停按钮（视图经 `NextSekaiViewHost.PauseRequested` 转给控制器）、返回键，以及系统占用屏幕（切到后台；真机上失去焦点，例如下拉通知栏或来电界面）都会暂停。从开局前的走时到结束前都可以暂停，信息页显示期间和结算特效期间不行。暂停时：
  - 时钟停住，解释器不再运行，画面（包括粒子）停在暂停那一帧；
  - 背景音乐暂停（只在音乐已经开始时，开始前的预备播放本来就是停着的）；
  - 音效里长条的循环音停掉但保持打开，自动演奏预先排好的音效留在队列里（`SonolusSoundEffects.Pause`）；
  - 局内视图停住自己的特效，打开和普通模式相同的暂停卡片（`LivePauseMenus`，曲库风格的 `LivePausePanel`）：继续、重试、返回曲库。
- **继续**：卡片里的继续或再按返回键，视图播 3 秒倒计时，时钟仍停着；倒计时结束后背景音乐、循环音和视图一起恢复，时钟从暂停处接着走。倒计时期间可以再次暂停。暂停期间抬起的手指在恢复后的第一帧按松手报告给引擎（位置取暂停前最后一次的位置，`NextSekaiTouchInput` 对任何没有结束事件就消失的手指都这样做）；一直按着的手指继续算按住。
- **重试**：在同一个场景里从头再来：停掉音乐和全部音效并清空排定（`SonolusSoundEffects.Reset`，同一音效的最小间隔也从头算），清空粒子，视图清掉上一局的状态，按同一份关卡数据新建解释器并预处理，重新准备背景音乐，再从曲目信息页开始。
- **返回曲库**：按中途退出结算，和之前返回键的结果相同。
- **退场**：和普通模式一样，离开前视图先用 2 秒淡到全黑（`NextSekaiViewHost.FadeOut`，即 `LiveViewExt.Finish`），黑透了再切场景；完成的一局在结算特效的 4 秒之后淡出。切回曲库时 `SceneManager.RequestScene` 会立刻释放资源包皮肤，直接切场景时被释放的贴图和材质会在最后一帧露出来（画面中央的紫黑色块），淡到黑之后才切就看不到了。
- **开场的遮罩**：从曲库开局时，曲库的加载遮罩和普通模式一样被带过场景切换（`LegacyPlayPorts.EnterNextSekaiEngine` 先等 `LiveEntryCurtain.WhenCovered`），由曲目信息页开始时释放，遮罩直接淡入信息页，中间不再空出几帧。没有局内视图时，控制器开局就释放遮罩。

## 5. 分阶段

| 阶段 | 内容 | 退出条件 | 状态 |
| --- | --- | --- | --- |
| S0 规格与基准 | 锁定上游版本；编译游玩模式；在 CPython 里补齐游玩生命周期，对任意关卡、时刻和触点脚本输出基准 | 基准脚本可用；上游 8 张测试关卡（MIT）和基准入库 | 完成 |
| S1 解释器 | `SonolusEngine`、`SonolusLevel`、`SonolusPlayRuntime`；全部用到的运行时函数；加载时检查 | 8 张关卡在采样帧上与基准逐项一致（误差 2×10⁻⁶），包括全部绘制调用 | 完成 |
| S2 外壳与画面 | 新程序集、场景、开局与结算路径、时钟与背景音乐；精灵映射与渲染；自动播放 | 动态舞台谱面自动播放完整跑完并回到结算；关键拍截图与上游画面构图一致；不可上 Rank | 完成（2026-12-04），真机验收通过 |
| S3 输入与计分 | 触点喂入、按 `EntityInput` 计分、结算数据 | 脚本化触点的判定与基准一致；手动演奏可玩 | 完成（2026-12-04），真机验收通过 |
| S4 画面补全 | 全部样式与交叉淡化、特效、粒子、背景、镜像 | 样本逐项核对无缺失 | 进行中：背景、HUD、曲目信息页、暂停、结算特效、打击音效和打击光效（原引擎打击特效，随舞台形变映射）已接入（2026-12-04）；音符颜色样式已接入，样式交叉淡化由上游按透明度叠两层精灵完成，外壳只需映射带颜色的精灵；资源包音符贴图和打击特效皮肤已接入（2026-12-04），待真机验收 |
| S5 性能与真机 | 零分配、帧耗时、发热 | 参考设备达标，按 [真机验收清单](../operations/device-acceptance-checklist.md) 完成验收；Rank 已在 1.1.0 提前开放 | |

S2、S3 在编辑器里的验收：

- `NextSekaiAutoplayTests`：8 张上游关卡自动播放，每个计分音符都是 Perfect。
- `PlayMode/NextSekaiLiveTests`：`NextSekaiLive` 场景从开局数据跑到结算，自动播放得 1,000,000，并在几个时刻把画面写到 `TestResults/next-sekai/`；舞台单独画一遍，再在局内视图里画一遍（文件名带 `-views`）。
- `NextSekaiStageGoldenTests.ScriptedTouchesMatchUpstream`：3 张关卡按脚本化触点（准时、早、晚、漏按、正反划动、松手）运行，逐帧比对和每个音符的 `EntityInput` 都与上游一致。
- `PlayServiceDependencyTests.DynamicStageChartsStartTheDynamicStageEngine`：路由与开局数据。
- `SonolusSoundEffectsTests`、`NextSekaiLiveTests.EveryEngineClipHasAHitSound`：音效的播放规则、上游关卡发出的音效，以及每个上游音效都有局内打击音（4.9 节）。
- `SonolusSoundEffectsTests` 的暂停、重置用例和 `NextSekaiLiveTests.APauseHoldsTheRunAndARetryStartsItOver`：暂停时时钟和画面不动、倒计时 3 秒后从原处继续、重试后从头打到 1,000,000；局内视图那一遍先经过曲目信息页（4.11 节）。
- `SonolusHitGeometryTests`：默认舞台上（16:9、4:3、21:9）每个打击的四边形都等于按反推车道算出的参考形状，映射为单位矩阵；映射把一个四边形的四个角送到另一个的四个角（4.10 节）。`NextSekaiLiveTests` 核对有局内视图时打击由原引擎特效播出（不建粒子网格）、暂停时不新增、重试和结束后长按光全部放回。
- `SonolusParticlesTests`：没有局内视图时退回的粒子：每个上游效果名都有画法和配色，效果的生命周期，画出的格子在效果四边形和图集之内，上游关卡跑完所有效果都熄灭（4.10 节）。

构图：画面几何就是上游的绘制调用，黄金测试已逐项比对（误差 2×10⁻⁶），截图只用来看精灵映射是否合理。

2026-12-04 已在真机上验收带背景音乐的开局、手指触控和返回键。同日验收了打击音效（手动演奏的判定音、自动演奏的音效间隔、长条循环音、资源包音效）。长谱面的帧耗时在 S5 实测。之后返回键改为暂停（4.11 节），曲目信息页、暂停、重试、打击光效、音符颜色样式、资源包音符贴图和打击特效待下一轮真机验收：重点看暂停前后音乐与判定是否对齐、长按中暂停再继续时循环音是否恢复、切后台和下拉通知栏是否暂停、重试后音效是否正常、彩色音符是否取对美术、装了资源包时音符和打击光效是否换成资源包的图、切后台回来后资源包音符是否还在（渲染纹理丢失时重画）。

## 6. 验证

- **几何与生命周期基准**：`NextSekaiStageGoldenTests`，做法见 [引擎编译与几何基准](../operations/next-sekai-baseline.md)。
- **判定**：`touch_script.py` 按关卡生成脚本化触点，`-Touches` 生成带触点的基准（`baseline-touches.json.gz`，触点脚本和每个音符的 `EntityInput` 都存在里面），由 `ScriptedTouchesMatchUpstream` 比对。新引擎的判定测试同样不手搓音符，时钟只前进。
- **画面**：`NextSekaiLiveTests` 在关键拍渲染相机写 PNG。构图由黄金测试的绘制调用比对保证。截图含第三方谱面内容的不提交。
- **真实样本**：第三方谱面不入库。`NextSekaiServerSampleTests`（EditMode，`[Explicit]`）读环境变量 `OPENSEKAI_NEXT_SEKAI_SAMPLES` 指向的本地目录（每张谱面一个文件夹，内含 `level-data.json.gz`），按开局的路径读取、分类、加载、准备并自动播放到底，结果写到 `TestResults/next-sekai/server-samples.tsv`。结果见 6.1 节。
- **回归**：现有引擎的测试不应受影响。路由改动后跑 [测试说明](../operations/testing.md) 中 NextRUSH+ 相关的用例。

### 6.1 服务器样本排查（2026-12-04）

样本：Next SEKAI 官方服（coconut）标签「Dynamic Stages」的全部 117 张，UntitledCharts 搜「dynamic」的前 80 张，共 197 张，只存在本地。按 `NextSekaiServerSampleTests` 的路径在桌面 .NET 上逐张跑到底。

修复前：coconut 的 117 张全部在加载时失败。Next SEKAI 编辑器把显示名写成引用（`{"name":"editorName","ref":"Default"}`，出现在舞台、`#TIMESCALE_GROUP` 和 `Editor*Folder` 实体上），指向的实体并不存在。解释器把这当成坏数据抛错，真机上就是开局失败。sonolus.py 1.3.0 的 `parse_level_data` 把找不到的引用读作 0，解释器和基准脚本已改成同样处理（`SonolusPlayRuntimeTests.ReferencesThatNameNoEntityReadAsZero`）。

修复后：

| 结果 | coconut | UntitledCharts | 例子 | 说明 |
| --- | --- | --- | --- | --- |
| 自动播放全 Perfect | 110 | 74 | `coconut-next-sekai-26843`、`coconut-next-sekai-29827` | |
| 跑完，伤害音符记 Miss | 6 | 1 | `coconut-next-sekai-19265`、`coconut-next-sekai-26134` | 滑条带内躲闪的设计，自动播放不躲（4.6 节） |
| 跑完，个别音符没打到 Perfect | 1 | 3 | `coconut-next-sekai-24953`、`UnCh-79831aaa9bb94cc2b32858e43225478d` | 自动播放安排触点的边角情形：曲末最后一个音符、一个点按、同一时刻的多个松手没有打到，一个 Flick 记 Great。引擎本身无报错 |
| 读取时拒绝 | 0 | 2 | `UnCh-7172497ec8cb465fa6cd633d53574912` | 解压后 44 MB、47 MB，超过 `NextRushChart.MAX_JSON_CHARACTERS`（32 MiB）。这是为手机内存设的上限，有意保留 |
| 加载、准备或运行中出错，或有音符没判定 | 0 | 0 | | |

耗时（桌面 .NET，60 fps 逐帧）：多数谱面每帧 1–2 ms；最重的 `coconut-next-sekai-19265`（4261 个音符）平均 9 ms，偶发 50–60 ms 的帧；准备阶段最长约 1.1 s。IL2CPP 真机上可能更慢，需要在真机上实测。

## 7. 已定决策

以下四项已于 2026-12-03 由用户确认。

1. **判定窗口与计分**：沿用项目规则（`JudgeWindow` 与累积摊分），与现有成绩、Best 30 口径一致。成绩记录里另用一个规则标识，与现有引擎的成绩分开。不照搬上游的判定窗口和计分模式。
2. **新引擎的范围**：先只接动态舞台谱面。新引擎稳定后，再决定是否让它接管全部 Next SEKAI 系谱面，并让现有原生路径退回只服务 JSON / SUS，以免两套连接语义长期并存、行为分叉。**2026-12-05 扩大一步**：原生加载器拒绝、但兼容预检没有无效数据和未知实体的谱面，也改交新引擎（开关同为 `NextSekaiEngineSwitch`）；原生能加载的谱面仍走原生。见 [拒绝规则与回退](../architecture/native-next-rush.md#拒绝规则与回退)。
3. **Rank**：原定 S5 前一律不可上 Rank。**2026-12-05 取消这条限制**：动态舞台的成绩和普通谱面一样记录、计分，不另设规则标识（决策 1 里「另用规则标识」也因此不做）。
4. **舞台素材**：用项目自己的代码绘制流程改出来，不使用上游参考皮肤。做法见 4.7 节。

## 8. 风险

- **上游变动快**：锁定版本后跟进上游时，先更新基准再改代码，在本文记录每次升级的差异。
- **两套语义分叉**：见第 7 节决策 2。在接管之前，固定舞台的修复要评估是否同步到新引擎。
- **手感**：判定框按判定时刻定死，舞台高速移动时，画面上看到的音符位置可能和判定框有偏差。这是上游的设计，照搬，并在真机验收中专门检查。
- **解释器性能**：真机上未测。对策见 4.8 节。
- **NextRUSH+ 与官方引擎的差异**：编译产物来自官方引擎。NextRUSH+ 谱面若用到官方引擎没有的原型，加载时报错；需要时另外编译一份 NextRUSH+ 的游玩模式，解释器不变。

## 9. 参考

- Next SEKAI 官方引擎（锁定版本）：[`sekai/play/dynamic_stage.py`](https://github.com/Next-SEKAI/sonolus-next-sekai-engine/blob/bfe61449e20484fd403d5314aba61a740aab3486/sekai/play/dynamic_stage.py)、[`sekai/lib/stage.py`](https://github.com/Next-SEKAI/sonolus-next-sekai-engine/blob/bfe61449e20484fd403d5314aba61a740aab3486/sekai/lib/stage.py)、[`sekai/lib/layout.py`](https://github.com/Next-SEKAI/sonolus-next-sekai-engine/blob/bfe61449e20484fd403d5314aba61a740aab3486/sekai/lib/layout.py)
- NextRUSH+（锁定版本）：[源码树](https://github.com/UntitledCharts/sonolus-next-rush-engine/tree/5dd119156a7f9041403086134cd0a10c66a3d4c1)，其中 `tests/test_dynamic_stage_effects.py`、`tests/test_stage_transform_cache.py`、`tests/test_stage_event_cursors.py` 可作为基准用例的参照
- [NextRUSH+ 兼容基线](../architecture/next-rush-compatibility.md)：实体和字段清单
- [NextRUSH+ 完整谱面支持计划](next-rush-support-plan.md)：固定舞台部分的进度
- [开局数据契约](../architecture/play-session.md)
- sonolus.py 1.3.0 的参考解释器 `sonolus/backend/interpret.py`：解释器运算语义的依据
- [Sonolus 游玩生命周期](https://wiki.sonolus.com/engine-specs/play-lifecycle/overview)
