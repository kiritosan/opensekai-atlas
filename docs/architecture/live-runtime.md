# 打歌运行时

> 目的：说明从点击「手动/自动」到返回曲库或服务器之间，代码里发生了什么，尤其是时间与计分这两块容易改错的地方。
> 适用读者：开发者（改判定、改时间轴、改结算）。
> 前置条件：读过 [曲包与谱面数据](chart-package.md)。
> 最后更新：2026-12-05

## 概述

曲库和服务器同属 `Library` 场景。两者调用 `PlayService.StartAsync` 准备数据，之后在 `Core` 场景由 `SoloLiveController` 驱动演奏。完成或退出时发布结果，切回 `Library` 场景并恢复开局来源。判定和计分由 `LiveLogic` 与 `ScoreLogic` 按演奏时钟推进。

## 核心内容

### 开局与返回

1. `PlayService` 检查场景、加载界面及请求是否有效。
2. 读取已安装曲包的数据，或使用 Sonolus 提供的内存曲包。通过 `RuntimeChartLoader` 或 `NextRushChartLoader` 生成运行时谱面。
3. 记录谱面哈希，注册磁盘文件或内存字节中的音频，使用设置快照组装 `PlaySession`。
4. 通过 `LegacyLiveBootAdapter` 发布 `FreeLiveBootData` 并进入 `LiveLoading`。已安装的曲包会携带写入本地成绩所需的曲包键。
5. 结算或取消回到发起页面。服务器开局保留服务器详情，支持重开或保存临时曲包。

取消或失败会返回对应的状态与提示。 [服务器缓存与安装](server-screen.md)

### 开场、跳过和结算

`LiveTimelineSpan` 统一计算手动和自动演奏时序。时间从曲目信息页退场起算，通常在可听音乐起点和首键中较早的时刻前 2 秒开始。首键入场需要更长时间时会再提前。前奏可跳到首键前 2 秒。尾奏从末键后 1 秒可跳过，并立即触发结算特效。自然结算在可听音乐终点和末键中较晚的时刻之后 1 秒触发。按钮仅在对应的可跳过区间内出现。练习和剪辑选取片段的进度条用同一段时序：起点是信息页退场的时刻，终点是自然结算触发的时刻，读数从起点算 00:00。

全曲练习（游玩模式「练习」）不打开练习面板时和普通游玩一样：先播曲目信息页，前奏和尾奏有同样的跳过按钮，结束时结算特效同样保持 4 秒（`RESULT_EFFECT_HOLD_SECONDS`）再淡出，进入结算页。练习面板打开后，跳过按钮让位给面板，从面板跳转后不再补出跳过按钮。剪辑同样播信息页；选取片段（`PracticePlanKind.Pick`）不播。 [音乐偏移](native-next-rush.md#音乐偏移与演奏时序)

### 时钟

| 量 | 来源 | 单位 |
| --- | --- | --- |
| `currentGameTime` | `Time.realtimeSinceStartupAsDouble`（`BaseLiveController`） | 秒 |
| 音乐时间 | 音频解码进度（`PackageAudio` / `AcbDecoder`），经 `fillerSec` 延迟后传入 | 秒 |
| 每帧推进 | `SoloLiveController` 每帧调 `liveLogic.OnUpdate(musicTime - fillerSec, currentGameTime)` | 秒 |

判定窗口本身是**以帧定义**的常量：`CalcFrameToTime(frame) = frame / 60`，Fast/Late 的正中区间为 ±1/120 秒。
也就是说窗口换算依赖这条 60 fps 的基准，而不是当前渲染帧率。

### 输入时间回填

触摸事件自带的时间戳是「秒」，与当前帧的音乐时间不是同一时刻，必须回推：

```csharp
// Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/LiveLogic.cs，实现委托给 OpenSekai.Core/Simulation/InputTimeMapping.cs
public static float ComputeInputMusicTime(double frameMusicTime, double frameGameTime, double inputTime)
```

规则：`deltaSeconds = inputTime - frameGameTime`；正向夹到 `0`（不能判到未来），负向夹到 `-0.25s`
（更早的事件按 −0.25 s 计，不丢弃）；返回 `frameMusicTime + deltaSeconds`。

历史实现是 `(time - currentGameTime) * TargetFrameTime + currentFrameInfo.time`，把秒乘以 1/60 当帧用，
100 ms 的真实延迟会被算成约 1.7 ms。这个实现已经改掉，现在只作为设置里「下一帧（旧式）」模式保留。

### 计分

`Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/ScoreLogic.cs`：

- 每音符基分按累积摊分：第 i 个音符（0 基）拿 `round(1e6*(i+1)/n) - round(1e6*i/n)`
- Perfect/Auto、Great、Good、Bad、Miss 分别获得音符基分的 100%、85%、50%、20%、0%。
- 连击清零规则：`effectiveResult < NoteResult.Great` 时 `combo = 0`
- 百万制评级线为 C 900,000、B 950,000、A 975,000、S 990,000。左上角分数条在各线之间线性填充，到达评级线时分别填至 45%、60%、75%、90%，在 1,000,000 分填满。

计分规则版本记在 `PlaySessionContext.RULES_VERSION`。版本 1 使用 `floor(1e6/n)`，版本 2 引入累积摊分，版本 3 将 Great 和 Bad 的得分比例调整为 85% 和 20%，版本 4 让抬手、尾划、擦滑的窗口随倍速缩放，画面延迟不再改变擦滑判定，并调整同拍候选归属与扣血缩放，版本 5 让旧格式谱面的长条自动连击点与上游一致（不避让本条节点、同一时刻的点各判各的），版本 6 让装饰条下的划键末端按长条尾划键判、中间点改为区间判定，并让装饰条上的真实点计分（见[装饰条判定对齐计划](../plans/decoration-bar-judgement-alignment.md)），版本 7 让谱面里 `isSkip` 的连接点（附着点）画出并判定、计连击（见[中间点的四种形态](interior-point-kinds.md)），当前版本 **8** 让 Next SEKAI 引擎局的口径与原生一致：局终仍未结算的计分音符记 Miss，评级按谱面自己的 S/A/B/C 阈值，自动演奏的 Auto 断连（伪 Perfect 模式除外）。各版本的说明以 `PlaySessionContext.cs` 的注释为准。

### 结算与返回

`SoloLiveController`：

- `PreExit`：`PlayResultHandoff.Publish(PlayResult.FromBootData(...))` 写入单槽，`_context.PlayHistory.Finish(...)` 写播放历史
- `OnExit`：`SceneManager.RequestScene(ReturnScene ?? Library)`
- 结果类型：完成 / 失败 / 中途退出 / 加载失败；中途退出走 `OnRetireByMySelf`，不写历史

### 暂停

曲库流程下 `ShowPauseDialog` 走 `LivePauseOverlay`（代码构建的 `ScreenSpaceOverlay` 画布），
提供继续 / 重开 / 退出到曲库。退出即「中途退出」结算。

失焦（下拉通知栏、来电浮层、分屏切到另一侧）时：工程开着 Run In Background，所有界面（局内也一样）照常运行，
局内由 `SoloLiveController` 自己停（编辑器里除外）：开打后失焦就弹暂停框（不许暂停的段位判失败）；
加载时失焦，准备好音乐后就停在开场前等焦点回来；歌曲信息页上失焦，开打的第一帧就暂停。
真正切到后台时，所有界面都会照常暂停。

不要在运行时把 `Application.runInBackground` 改成 false。Android 上，Unity 在这一刻如果窗口没有焦点，
会走 Activity `onPause` 用的那条完整暂停路径（`UnityPlayer.setupUnityToBePaused`）。真机上收起通知栏、
焦点回来以后，游戏也没有再跑一帧，就卡在曲库的加载页上（2026-12 的「加载时失焦卡死」）。Java 侧拿焦点状态的
时机比 C# 的 `Application.isFocused` 早，C# 这边判断不出这个时间差，所以靠先查焦点再改也避不开。

### 舞台位置与大小

设置「游玩」页的「舞台」分区有三项：`LiveSettingData.StageScale`（0.5～1.5，以判定线中点为中心缩放）、`StageOffsetX` / `StageOffsetY`（以屏幕高度为单位，向右、向上为正，各 ±0.5）。三项都是默认值时什么都不做，局内和改动前完全一样。

做法是「舞台按设计摆放，整体在屏幕上缩放平移；触摸反向映射回设计位置」，所以判定代码、音符位置、特效的轨道映射一律不变：

- 数学部分在 `LiveStageFrame`（`OpenSekai.Game/Live/Runtime/`）：视口坐标里先绕支点缩放再平移，提供反变换和给特效着色器的 `ShaderClip`。局内视图算出支点后写进静态槽 `LiveStageFrame.Current`，离开局内时清回恒等。
- 原生引擎：`LiveStageRoot` 在 `LiveUI` 下建一个 `Stage` 节点，把轨道（`LaneRoot`）、隐藏线、判定字、判定说明、连击和音符根挂进去，按前景相机算出位置和缩放。分数、血条、暂停键、全屏元素和背景不动（背景是一张画好的舞台图，移动舞台后和轨道不再对齐，这是有意的）。
- 音符着色器 `note-slide.shader` 的透视以全局变量 `_LiveStageOriginX`（舞台中线的世界 x，默认 0）为中心挤压。
- 打击特效按设计位置画（`_TapEffectProjectionMatrix` 不变，长按光束对齐、Next SEKAI 特效拟合仍按设计位置计算），粒子着色器最后一步用全局量 `_LiveStageClip`（`ShaderClip`）在 y 朝上的设备坐标里缩放平移。必须放在 Next SEKAI 的屏幕映射 `_HitFxMap*` 之后，否则映射的透视会绕错的点。也不能叠进投影矩阵：投影的 y 要随平台翻转，编辑器和手机方向相反，叠进去的上下平移在其中一边会反向（手机上曾表现为放大时特效往判定线下飘、缩小时往上飘、上移时落到线下）。
- 触摸：`InputSystemTouchSource` 和编辑器的鼠标回退在 `ScreenToWorldPoint` 之前先用 `ScreenToBase` 把像素映射回设计位置；Next SEKAI 在 `NextSekaiTouchInput.ToScreen` 里同样反算。判定容差是世界单位，会随舞台一起缩放。
- Next SEKAI：`NextSekaiViewHost.UpdateStageScale` 每帧按同一个变换摆 `NextSekaiStage` 节点；支点取原生判定线的位置。
- 资源包页和商店的演示（`LiveDemoController`）始终用设计位置。

### 开局时关闭 GC

`BaseLiveController.LiveStart` 先强制回收一次，真机上（`!UNITY_EDITOR`）再把 `GarbageCollector.GCMode` 设为 `Disabled`，整局不再回收。所以局内每帧分配都会一直累积到退出：改局内代码时不要新增每帧分配，也不要指望关 GC 掩盖分配。编辑器里不关 GC，分配问题要在真机或 Profiler 上看。

## 示例

想验证「输入时间没算错」，用 100 ms 延迟的触摸事件：

```text
frameMusicTime = 12.4s, frameGameTime = 100.0s, inputTime = 99.9s
旧公式: (99.9 - 100.0) * (1/60) + 12.4 = 12.3983  ← 延迟被当成 1.7ms
新公式: 12.4 + (99.9 - 100.0)          = 12.3      ← 正确回退 100ms
```

## 常见问题与故障排查

- **自动模式连击一直是 0**：`NoteResult.Auto` 低于 `Great` 门槛，`UpdateCombo` 会清零。属既有行为。
- **判分比预期松/紧**：先确认改的是帧常量还是秒；窗口定义在 `CalcFrameToTime`。
- **打完不回曲库**：看 `FreeLiveBootData.ReturnScene` 是否为 `Library`；`PlayService` 只接受该值。

## 相关文档

- [计分修正 ADR](../decisions/0004-cumulative-scoring.md)
- [曲包与谱面数据](chart-package.md)
- [音频](audio.md)
- [打歌历史与结果](../guides/play-a-chart.md)
