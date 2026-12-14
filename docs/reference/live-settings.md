# 设置项

> 目的：将设置界面与对应字段关联起来，说明落盘位置与生效时机。
> 适用读者：开发者、使用者。
> 前置条件：无。
> 最后更新：2026-12-13

## 概述

设置有两个来源：`LiveSettingData`（走 `LiveSettingsStore` 存 JSON）与 `ApplicationLocalSettings`（本地音量等）。
从首页、曲库或服务器页右上角打开同一套设置。面板标题栏有六个标签页，每页左右两栏：

| 标签页 | 分组 |
| --- | --- |
| 游玩 | 音符（长条条身不透明度、引导线不透明度、同时线）；舞台（大小、左右位置、上下位置）；判定与分数显示（准度条及其高度、FAST / LATE、划键方向提示、减法分数）；操作（双击暂停） |
| 判定 | 延迟校准（音频延迟、音符流速）；判定方式（判定时机、多押分配、同拍键面优先） |
| 画面 | 打歌背景（播放 2D MV、2D MV 亮度、背景亮度、背景动态）；曲库（随机选曲的位置：顶部、底部或不显示，默认底部）；系统（帧率上限、打歌分辨率、播放开场动画、识别剪贴板、游玩期间关闭自动旋转、服务器支持提示） |
| 声音 | 音量（音乐、音效、界面）；音乐（响度平均） |
| 开发 | 诊断（帧耗时日志、判定结果日志、音频同步日志、测试模式、进阶追踪选项）；调试（调试码） |
| 日志 | 左栏：系统日志（保留行数、占用空间与清空、导出）和游玩测试日志（保留局数、占用空间与清空）。右栏：游玩日志列表，每局一行，显示歌曲名、开局时间和大小，各有一个导出按钮，最多列出最近 50 局。不需要开启测试模式，每次切到这一页时重新读取 |

面板重新打开时停在上次使用的标签页（只在本次运行内记住）。

## 核心内容

### 判定追踪

「开发」标签页的「诊断」区中，三项低开销日志（「帧耗时日志」、「判定结果日志」、「音频同步日志」）默认开启且不受测试模式控制，用户主动关闭后记忆。

「测试模式」默认关闭，是进阶诊断总开关。开启后显示「进阶追踪选项」，可在其中按需选择原始触摸、按下事件、常驻通道、抬起事件、长条持握、长条尾键、划动、对象回收、画面表现和画面逐帧，以及各类诊断工具；开启测试模式后也会记录 `Invariant` 异常规则检查。关闭测试模式会隐藏入口并停用进阶诊断，重新开启后恢复已保存的进阶子项选择。日志写入设备持久化目录的 `logs` 文件夹。

「性能面板」提供独立的帧率、长帧和内存统计。「性能 HUD」在测试模式下额外显示 Tick 和分辨率。两个开关均默认关闭，同时关闭时停止采样和绘制。帧耗时日志由「帧耗时日志」开关独立控制，不依赖性能 HUD 或测试模式。

「显示触摸点」默认关闭，从下一局开始生效，资源包页面的演示里不显示。开启后，打歌时每根手指显示一个圆点，上方标出判定换算出的车道坐标（如 `3.4`）；开始时高过判定区的触摸标 `UP`，超出外侧车道的标 `OUT`。圆点刚按下时为绿色，按住或移动时为蓝色，抬起后为橙色，被系统取消时为红色，抬起后约 0.4 秒淡出。圆点画在判定实际使用的世界坐标上，并且和音符经过同一台相机，所以圆点偏离手指就说明判定读到的位置不对。菜单里的触摸特效直接使用屏幕坐标，看不出这类偏差。圆点只反映位置，看不出触摸是否晚到，时间问题要用延迟采样。

「Last 长条标红」默认关闭。开启后，处于 Last 状态的长条条身显示为红色，离开该状态或关闭选项后恢复原有颜色。

「延迟采样」在下一段打歌开始时启动。「打击音混音采样」随延迟采样启动。关闭测试模式会结束正在进行的采样并保存已采集的数据。

按下追踪记录分配前的候选列表、分配后的选择和实际处理结果；抬起追踪记录满足车道和时间条件的候选、因其他手指被跳过的候选、最终选择和结算结果。列表包含音符身份、时间和车道，空列表表示没有符合初步条件的候选。

### 常用设置

| 面板行 | 字段 | 取值 | 生效时机 |
| --- | --- | --- | --- |
| 音频延迟 | `AudioLatencyMs` | 毫秒，正值让背景音乐提前播放 | 下次开局 |
| 音符流速 | `NoteSpeed` | 步进 0.1，在「判定」页音频延迟下方 | 下次开局 |
| 通过预览进行详细设置 | `NoteSpeed`、`NoteShowRate`（音符出现位置）、`AudioLatencyMs`、`VisualLatencyMs`（画面延迟，正值让音符提前到线）、`JudgeOffsetMs`（判定延迟，正值让手动判定窗口推迟） | 「延迟校准」组底部的插图卡片（`TimingPreviewEntry`），点按钮打开「预览调整」，见下文。画面延迟和判定延迟只在这里调 | 点「确定」后保存，下次开局生效 |
| 判定时机 / 多押分配 | `UseLegacyJudgeTiming` / `UseFramePressMatching` | 旧判定时机会锁定为逐帧分配 | 下次开局 |
| 长条条身不透明度 | `LongNoteBodyOpacity` | 0–100%，每步 10%。默认 100% 使用皮肤原有的不透明度，0% 隐藏条身 | 下次开局 |
| 引导线不透明度 | `GuideOpacity` | 0–100%，每步 10%，默认 60%。作用于 SUS 引导线和 NextRUSH 引导连线，和谱面自带的透明度相乘；0% 隐藏引导线。旧存档的 `GuideAlpha` 会被读入，其中 0 视为默认值 | 下次开局 |
| 同时线 | `UseSimultaneousPushingLine` | 开 / 关 | 下次开局（构建运行时谱面时读取） |
| 显示准度条 | `ShowAccuracyBar` | 默认关。手动演奏时，判定线下显示最近 24 次命中的位置，指针标出最新一击。左早右晚，九档次数按普通点按的时间窗累计。练习跳转及重开会清空统计 | 下次开局 |
| 准度条高度 | `AccuracyBarHeight` | 0–100%，每步 5%。100% 为默认位置，靠近判定线；0% 靠近屏幕安全区域底部 | 下次开局 |
| 显示 FAST / LATE | `ShowFastLate` | 默认关。开启后，GREAT、GOOD、BAD 上方显示 FAST（偏早）或 LATE（偏晚） | 下次开局 |
| 显示划键方向提示 | `ShowFlickMiss` | 默认关。有方向的划键划错方向时，在 GREAT 上方显示方向错误图标。旧存档的两个开关均继承原快慢提示设置 | 下次开局 |
| 双击暂停 | `DoubleTapToPause` | 默认关。开启后，局内右上角的暂停键第一次点击只会让按钮淡出再恢复，0.6 秒内（`LifeView.DOUBLE_TAP_WINDOW_SECONDS`）再点一次才暂停，防止中指或无名指误碰。返回键、切到后台和通知栏不受影响，仍然立即暂停。普通打歌和 Next SEKAI 都生效 | 下次开局 |
| 帧率 | `FrameRateLimit` | 跟随屏幕 / 90 / 120 / 144 / 165 / 185 / 240。Android 选不超过该值、分辨率不变的最高刷新率模式；屏幕没有 90 Hz 模式时会落到更低档（常见为 60 Hz） | **立即**（`FramerateUtility.ApplyFrameRateLimit`） |
| 打歌分辨率 | `RenderResolution` | 自动（0）/ 原生（-1）/ 1440p / 1080p / 720p，默认自动。数值项把屏幕短边限制到该像素数，保持宽高比，不会放大；自动沿用原有规则，按屏幕密度取约 350 dpi，短边夹在 640–1080 之间。普通打歌和 NextRUSH 动态舞台都在开局时用 `Screen.SetResolution` 应用，退出这一局后恢复原生分辨率；菜单界面始终是原生分辨率。只在 Android / iOS 上生效。低像素密度的高分辨率平板（如 2800×1840）帧率不足时调低这一项 | 下次开局（`ScreenConfig.ApplyLiveResolution`） |
| 音乐音量 | `ApplicationLocalSettings.LiveVolume` | 0–200%，每步 10%。超过 100% 的部分由 `AudioSourceGain` 放大采样，响的曲子可能削顶；试听也用这一项 | **立即**（`SoundManager.SetupVolume`） |
| 音效音量 | `ApplicationLocalSettings.LiveVolume.Se` | 0–200% | 立即 |
| 界面音量 | `ApplicationLocalSettings.UiVolume` | 0–200%。界面音效素材录得较轻（峰值约 −11.5 dBFS），`UiSound` 固定乘 2 倍补偿，100% 时峰值约 −5.5 dBFS；超过 1 倍振幅的部分由 `AudioSourceGain` 放大，200% 可能轻微削顶 | 立即 |
| 主界面音乐 | `ApplicationLocalSettings.MenuMusicVolume` | 0–200%，默认 60%。只管主界面背景音乐（`MenuMusic`），不影响试听和演奏 | 立即 |
| 响度平均 | `ApplicationLocalSettings.LoudnessNormalization` | 用于试听和演奏 | 正在播放的试听立即生效 |
| 播放 2D MV | `CustomMusicScoreLiveBackgroundMode`（`UsesCustomMusicScore2DMVBackground`） | 默认开。关闭后带 2D MV 的谱面也不播视频，改用封面场景、资源包背景或选用的动态背景 | 下次开局 |
| 2D MV 亮度 | `MovieBrightness` | 0–100%，每步 10%，默认 100% | 下次开局 |
| 背景亮度 | `Brightness` | 0–100%，每步 10%，默认 100%。用于未播放 2D MV 时的封面、舞台和资源包背景 | 下次开局 |
| 游玩期间关闭自动旋转 | `ApplicationLocalSettings.LockOrientationDuringLive` | 默认开。开局时把屏幕固定在当前的横屏方向，退出这一局后恢复为两个横屏方向之间自动旋转（Player Settings 的 `Auto Rotation`，不含竖屏）。由 `LiveOrientationLock` 执行 | 下次开局 |

音符皮肤、打击音和打击特效的两套内置资源已移至资源包页面，由 `MaterialPackState.Builtin` 保存（套装编号 1 / 2）。首次读取缺少该字段的资源包索引时，会从下面三个旧字段导入一次。之后设置面板不再写入这三个字段，也没有跳转到资源包页面的入口，资源包只从首页的卡片进入，见 [资源包页面](../architecture/resource-pack-screen.md)。

| 旧字段 | 取值 | 对应资源 |
| --- | --- | --- |
| `NoteSkinIndex` | 0 / 1 | `live/note/custom01|02` |
| `NoteSeIndex` | 历史字段 | 内置打击音统一使用 `live/tap_se/live_se_key` |
| `NoteEffect` | 0 / 1 | `effect_asset/live/tap_effect/0|1` |

### 预览调整

「判定」页的「通过预览进行详细设置」打开一张卡片，左边是设置，右边是一条正在播放的轨道。卡片里的改动先只作用于预览，点「确定」才保存；「取消」、关闭按钮和返回键都不保存。卡片打开期间，主界面音乐和试听会暂停（`AudioListener.pause`），关闭后继续。

- 轨道每 2 秒一拍（`TimingPreviewLane.BEAT`）播放合成的敲击声（木鱼似的短促敲击，每小节第一拍略高，峰值归一到满幅），音量跟随「音乐」设置，每拍有一个音符到线。音符的透视、流速与打歌画面使用同一套换算（`LiveConfig.GetNoteViewProgress`、`NoteDisplayOffsetTimeFor`），外观使用当前资源包的点按音符（`notes.notes_2`），并像打歌的 `note-slide.shader` 一样把音符平躺在轨道上（`LaneSlide`：顶点 x 乘以 `1 − ly / 8.42`，两个文件的 `LaneDepth` 要一起改）；资源包没有替换这个槽位时，使用所选内置套装的音符。轨道底板、分道线和判定线也和打歌一样：取打歌画面 `LaneView` 的三层，资源包的 `lane.base`、`lane.dividers`、`lane.judgeLine` 槽位替换对应的层（`LaneView.Describe`），透明度跟随轨道透明度和判定线透明度设置；读不到打歌画面的轨道时，改画预览自带的简易轨道。
- 音符流速可按 ±0.01、±0.1、±1 调整，范围 0.5–12。音符出现位置是轨道上方被遮住的比例，0–80，对应 `NoteShowRate = 1 − 值/100`，打歌时由 `NoteShowRateView` 绘制遮挡。三个延迟可按 ±1、±10 ms 调整，取值范围和 `TimingCompensation` 相同；标题旁的 i 打开该项的说明（正负方向和示例，文字与设置页音频延迟的说明相同），说明盖住轨道期间点击不计入误差。「音频延迟」一行的标题用主题强调色加粗，表明「修正音频延迟」改的是它。
- 点击轨道按打歌的方式判定：使用触摸事件自带的时间戳，时钟由 `AudioClockDrift` 校准到节拍声的采样位置，匹配 ±900 ms 内最近的音符（`CALIBRATION_MATCH_SECONDS`，拍距 2 秒，大音频延迟的设备也采得到样本、不会匹配到相邻一拍）。过线没被点到的音符停在判定线上，直到按判定时钟（与匹配用的同一个时钟，含判定延迟，不含画面延迟）超出这 900 ms，此时再点已不计入它，音符随之消失。反过来，音符还没进入画面（流速快于约 10 时它在到线前不到 0.9 秒才出现，比匹配窗打开得晚；或者还在遮挡后面）时的点击也不计入它。命中的音符立即消失，并按判定档播放打击音（Perfect / Great / Good 用资源包当前配置的 `audio.perfect` / `audio.great` / `audio.good`，没有则用内置音效，Bad 不发声，和打歌一致；音量为音效设置的 `SoundManager.NOTE_GAIN` 倍）。原位置留下一个描边框，框住按下那一刻音符的可见部分（点早时在判定线上方，点晚时就在判定线上，因为过线的音符停在线上），误差毫秒数写在框内，框和数字的颜色表示对应的判定档。负数表示点早，正数表示点晚。
- 「点击误差」显示最近 16 次命中的平均误差和标准差。满 4 次后，「修正音频延迟」会把平均值加到音频延迟上（玩家跟着听到的节拍点，偏差主要来自音频输出延迟）。改动任一延迟都会清空统计。计算见 `TapCalibration`。

### 其余常用字段（无界面入口）

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `Brightness` | float | 背景亮度 |
| `LaneTransparent` | float | 轨道透明度 |
| `JudgeLineAlpha` | float | 判定线的不透明度 |
| `UseCutIn` | bool | 是否播放 cut-in |
| `UseVibration` | bool | 打击震动 |
| `UseAllPerfectEffect` | bool | AP 特效 |
| `IsMirror` | bool | 镜像谱面 |
| `FeverEffectTypeIndex` | int | Fever 特效类型 |
| `LiveMode` | enum | `High3D / Default3D / Mode2D / Low / OriginalMV` |

### 存储位置

| 数据 | 位置 | 写入方 |
| --- | --- | --- |
| `LiveSettingData` | `persistentDataPath` 下的设置 JSON | `LiveSettingsStore.Shared.Save` |
| 本地音量等 | `ApplicationLocalSettings`，`SaveToStorage()` | 面板的音量行 |

### 读取时机

`LiveConfig` 的 `LoadOptionData()`**每次开局**读盘。之后 `BaseLiveController.Setup` 用本局快照 `BootData.LiveSettingData` 中的三个索引（开局时由资源包页的内置套装写入）覆盖音符和打击特效的资源包名（`NoteSeIndex` 不在这里用，打击音由资源包页的内置套装经 `MaterialPackStore` 决定）：

```csharp
SetNoteSkinAssetBundleName(Mathf.Clamp(liveSettingData.NoteSkinIndex, 0, 1));
SetNoteEffectName(liveSettingData.NoteEffect);
SetFeverEffectName(liveSettingData.FeverEffectTypeIndex);
```

取名规则：`live/note/custom{i+1:00}`、`live/note_preview/custom{i+1:00}`、`custom{i+1:00}`、
`effect_asset/live/tap_effect/{i}`、`effect_asset/live/fever/{i}`。音符皮肤的 prefab 已经放在 `Assets/Game/Resources/note` 直接打进包，不再是 AssetBundle；打击特效 `tap_effect/0`、`tap_effect/1` 在 `OpenSekaiAssetBundleBuildPipeline` 的白名单里；
`fever` 不在白名单，所以面板没有做 Fever 选项。

## 示例

修改判定偏移的等效代码（面板内部就是这么做的）：

```csharp
var settings = LiveSettingsStore.Shared.Load();
settings.JudgeOffsetMs = TimingCompensation.ClampJudgeOffset(value);
LiveSettingsStore.Shared.Save(settings);
```

## 常见问题与故障排查

- **改了皮肤没变化**：皮肤在 `LoadOptionData()` 里读盘，必须重新开局。
- **帧率选项没效果**：确认 `FrameRateLimit` 不是 0（跟随屏幕）；Android 上还要看系统是否允许该刷新率。
- **设置没保存**：`Save()` 失败会打日志；检查 `persistentDataPath` 是否可写。

## 相关文档

- [打歌运行时](../architecture/live-runtime.md)
- [AssetBundle 与清单](../architecture/asset-bundles.md)
- [真机性能](../operations/android-performance.md)
