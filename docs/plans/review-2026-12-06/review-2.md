# OpenSekai Atlas 代码审查报告（review-2）

审查范围：`v1.0.0`（`7a3d6ed2`）→ 当前 `dev`（`505dcb4d`），共 **118 个提交**、**548 个变更文件**（+35,254 / −6,039）。前置报告是 [review-1](./review-1.md)（6 条，覆盖 Next SEKAI 与 Sonolus/Android 导入）。

本报告分两部分：**一、新增** —— 本轮独立审查新发现的问题；**二、复核意见** —— 把 review-1 的每条结论交回第一阶段审过同一段代码的子代理逐条判定后的结果。

## 审查方法

**模块划分**：按改动面与耦合关系切成 11 个模块，548 个变更文件全部归入模块（0 个未归属）。

| 模块 | 范围 | 文件 | 增 / 删 | 审查员 |
| --- | --- | --- | --- | --- |
| M1 | Next SEKAI 引擎核心（`OpenSekai.Core/NextSekai`：Sonolus 解释器、关卡模型、判定统计、自动演奏、皮肤布局） | 63 | +10,775 | 2 |
| M2 | Next SEKAI 运行时与动态舞台（`OpenSekai.NextSekai`、shader、场景、基准工具、美术源） | 107 | +6,927 / −335 | 2 |
| M3 | 原生判定与 Live 运行时（`Game/Live`、NextRUSH 谱面模型与转换、计分扩展、结算写侧） | 109 | +4,418 / −769 | 2 |
| M4 | App 界面（曲库、结算页、段位、时机预览、皮肤预览） | 53 | +3,682 / −876 | 2 |
| M5 | Sonolus 服务器与安装（安装器、限流、缓存、`App/UI/Server`） | 50 | +2,768 / −3,236 | 2 |
| M8 | 平台插件与发布（iOS ObjC、APK 签名、iOS 构建、workflows、asmdef） | 35 | +3,006 / −17 | 2 |
| M6 | 播放流程与帧/诊断（`App/Playback`、Bootstrap、Diagnostics、LiveTrace） | 31 | +1,362 / −131 | 1 |
| M7 | 设置与时间校准（`Core/Settings`、TapCalibration、音频输出、渲染分辨率、URP 资产） | 23 | +619 / −17 | 1 |
| M9+M11 | 工具/fixture 与资源包导入（`verify-structure`、截图驱动、Pack 安装、Android 选择器） | 23 | +263 / −221 | 1 |
| M10 | 文档与仓库治理（`docs/`、README、AGENTS） | 54 | +1,438 / −438 | 1 |

**独立审查**：大模块（M1/M2/M3/M4/M5/M8）各 2 名审查员，两人审**同一范围但互不通信**；小模块各 1 名；共 16 名子代理。每名审查员拿到本模块的文件清单、完整 diff、相关提交信息，以及"必须核对的跨模块接口"清单。**独立审查阶段禁止接触 review-1 与彼此的结论**，因此重叠命中是独立确证，不是复制。

**复核阶段**：复用第一阶段的对应审查员（M1-B、M2-A、M5-B、M9-M11 各一位；大模块只交给一位），把 review-1 原文逐字交给他们，由他们拿当前 HEAD 判断成立与否，未新建代理。

**覆盖率**：548/548 个变更文件已分配；其中 381 个文本文件，报告里明确点名的 357 个，其余 24 个缺口由 5 次定向补查覆盖（M2 的美术源说明、M3 的 9 个测试与 7 个 fixture、M4 的成就页测试、M5 的三个被删文件、M10 的两份文档）。167 个二进制/资源文件按引用关系核对（shader 与场景被 M2 逐行读过；png/meta 只核引用与 GUID 连续性）。

**审查方式**：以当前 HEAD 源码为准——新增文件读全文，修改文件读 diff hunk 加周边上下文，删除文件反查调用点残留。跨模块契约单独核；并用参考实现 `Tools/next-sekai-baseline/sonolus_play.py`、真实引擎数据（`EnginePlay.bytes` 等，有审查员解压解析）与真实出货 APK（有审查员解析中央目录）做交叉核对。**本轮没有跑 Unity 编译或测试**（会与打开中的编辑器冲突），凡涉及真机行为、WebKit/AGP 内部行为的结论一律标注"待确认"。

**结果**：新增 **P1 0 条、P2 26 条、P3 63 条**；review-1 的 6 条**全部成立**，其中 3 条需要修正措辞、1 条分级分歧已裁定。**本轮没有发现 review-1 之外的新 P1**，review-1 的"零血继承"仍是唯一 P1（本轮被独立复现并补全了落点）。

## 一、新增

本部分 89 条（P2 26、P3 63），按模块排列。P2 逐条给位置、触发条件、影响、证据、建议；P3 以表列出位置与触发/影响，完整证据在各审查员的报告文件里（`.review-tmp/findings/`，未入库）。

**去重与裁定**（汇总阶段推翻或修正的结论，避免读者被原始报告误导）：

1. **M3-A「装饰条末项永不结算」——撤回。** 反证：`LongNote.State` 的 setter 在转入 `Done` 前调用 `SettleComboPointsAtEnd()`（`LongNote.cs:33-42`），后者是 `for (i = 0; i < NoteList.Count; i++)` 的全量遍历（`LongNote.Points.cs:30`），末项照样结算。把反证交回 M3-A 后，其独立复核确认撤回，该条降为 P3（只剩"条结束前 83 ms 内到达的接触不再被接受"，且与计划文档 `:241` 的声明一致）。
2. **M3-B「RuntimeOnly 导致两引擎都拒绝」——成立但可达性待确认。** `NextRushCompatibility.cs:122-124` 确实把 RuntimeOnly 记进 `InvalidData`，与 `IsUpstreamPlayable` 的注释（`:39-42`）自相矛盾，`NextRushChartLoaderTests.cs:910-921` 还把这个行为固化成了断言；但现有 fixture 与服务器样本不含这些实体，故按 P2 记录并标注"待确认"。
3. **M8 zipalign——两位审查员分级不一（P3/P2），统一为 P2。** M8-A 实测 1.0.0/1.1.3 出货 APK 的结构完好、`.so` 为 deflate 且 `extractNativeLibs=true`，当前没有可见回归；风险在于缺一道校验 + `release.md` 把"apksigner 顺带对齐"写成了事实。
4. **M5 哈希保留——M5-A 判 P1、M5-B 判 P2，最终按 P2 记入复核（见第二部分）。** 理由是可删包恢复、不丢成绩。

### M1 · Next SEKAI 引擎核心（`OpenSekai.Core/NextSekai`）

P2 2 条、P3 7 条。

#### P2-1 自动演示 seek/变速后把滑条当成“新按下”从半路起手，可能被邻近音符提前判中

- **位置**：`Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusAutoplay.cs:197-203`（Seek 恢复）、`:260`、`:290-298`、`:312-315`（Continue 以 Started=true 上报）、`SonolusAutoplay.cs:417-425`（BuildPlan 里被刻意规避的同一危险）
- **触发条件**：练习模式 + 自动演示（`_boot.IsAuto` 且 `_boot.Practice != null`），在一条跨多音符的滑条（`next` 链 / `attachHead`）进行中变速或跳转。宿主路径：`NextSekaiLiveController.PracticeTransport.cs:46-49`（`BuildRuntime` → `SeekRuntimeAt`）→ `:119-125`（`_runtime.Seek` 后 `_autoplay.Seek(seekEngine, endEngine)`）。`PracticeRate` 的变速是常驻功能，不是边角操作。
- **影响**：恢复的这条手指在**滑条中段的任意位置**以 `Started=1` 出现。引擎把"started"的手指交给所有音符的 touch 回调，落在邻近 tap 的判定带内就会被当成那次 tap 的（提前）按下——这正是 `BuildPlan` 注释里写明要避免的 `jumpsIn` 场景。结果：自动演示出现 Great/Good/Miss（`AutoplayHitsEveryNotePerfect` 所保证的"全 Perfect"在 seek 后不再成立），练习结算分数与 HUD 判定文本错误；若命中附近的是伤害音符，还会掉 40 生命。不会崩溃。
- **证据**：

```csharp
// SonolusAutoplay.cs:189-203（Seek）
if (k <= last && (!contact.JumpsIn || k > first + 1))
{
    double span = _times[k] - _times[k - 1];
    double f = span > 0 ? (engineTime - _times[k - 1]) / span : 1.0;
    x = _xs[k - 1] + (_xs[k] - _xs[k - 1]) * f;
    y = _ys[k - 1] + (_ys[k] - _ys[k - 1]) * f;
}

contact.Id = _nextId++;
contact.Cursor = k;
contact.Ending = k <= last && _times[k] >= endExclusiveEngineTime;
contact.NeedsStart = true;               // 下一帧就是"按下"
contact.X = x;
```

```csharp
// SonolusAutoplay.cs:259-260 / 312-314（Continue）
int start = contact.First;
bool started = contact.NeedsStart;       // true → Started=1
...
touch = new SonolusTouch
{
    Id = contact.Id, Started = started, ...
    StartTime = started ? touchTime : _times[start],
    X = x, Y = y, StartX = started ? x : _xs[start], StartY = started ? y : _ys[start],
```

```csharp
// SonolusAutoplay.cs:417-425（类自己写下的危险）
// A slide that does not begin with a press (a hidden tick, a trace) gets a finger that is already
// down: one that came down on it would also come down in a nearby tap.
bool jumpsIn = (input[members[0]] & Input.Press) == 0;
if (jumpsIn)
{
    var first = CenterOf(runtime, members[0]);
    first.Time -= APPROACH_SECONDS;
    path.Add(OffStage(runtime, members[0], scored, first));
}
```

- **建议**：`Seek` 里不要把跨越 seek 点的接触直接置为 `NeedsStart = true` 后原地按下。两种改法：(a) 以 `OffStage(...)` 计算一个当前时间、远离所有邻近音符带的落点，先把手指"放到场外"再恢复到滑条上（复用 `OffStage`/`InBand`，与 `BuildPlan` 的重试路径一致）；(b) 对 `contact.First < seek 点` 的接触直接放弃（`contact.Ending = true` 并从 `_active` 移除），让后续音符走各自的单音符计划——滑条中段的 tick 通常也有自己的接触。任一改法都要补一条"滑条跨 seek 点且邻近有 tap"的用例（现有 `SpareTouchesStayOffANearbyTap` 就是模板）。

#### P2-2 `SonolusSoundEffects.SeekScheduled` 先清空游标再排序，实际排的是空区间还把队列标记成已排序

- **位置**：`Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusSoundEffects.cs:160-172`（SeekScheduled）、`:175-181`（StopAll 置 `_next = _count`）、`:273-277`（Sort 只排 `[_next, _count)`）
- **触发条件**：练习模式的一次跳转/变速（`SeekRuntimeAt` → `_sounds.SeekScheduled`，见 `NextSekaiLiveController.PracticeTransport.cs:124`），且此前引擎曾以非时间递增顺序调度过事件（`Schedule` 里 `time < _events[_count-1].Time` 时把 `_sorted` 置 false 的那种情况）。
- **影响**：`StopAll()` 先把 `_next` 设成 `_count`，随后 `if (!_sorted) Sort()` 用 `Array.Sort(_events, _next, _count - _next, ...)` 排序长度为 0 的区间，什么也没排，却把 `_sorted` 置 true——`Update` 之后再也不会排序。接着的游标扫描是线性"遇到第一个 `Time >= startTime` 就停"，在真正乱序的队列上会把更早的事件留在游标之前，于是跳转后第一帧 `Update` 会把这些过期事件一次性全部弹出：一串错位的打击音/循环音一起响，或者本该在跳转点之后的事件被跳过。
- **证据**：

```csharp
// SonolusSoundEffects.cs:160-172
public void SeekScheduled(double startTime, double endExclusiveTime = double.PositiveInfinity)
{
    bool wasPaused = _paused;
    StopAll();                       // 这里把 _next = _count
    _paused = wasPaused;
    _endExclusive = endExclusiveTime;
    _now = startTime;
    for (int i = 0; i < _lastPlayed.Length; i++) _lastPlayed[i] = double.NegativeInfinity;
    if (!_sorted) Sort();            // 空区间
    int cursor = 0;
    while (cursor < _count && _events[cursor].Time < startTime) cursor++;
    _next = cursor;
}
```

```csharp
// SonolusSoundEffects.cs:273-277
private void Sort()
{
    Array.Sort(_events, _next, _count - _next, EventOrder.INSTANCE);   // _next == _count → 长度 0
    _sorted = true;
}
```

- **建议**：在 `StopAll()` 之前（或之后显式用 `Array.Sort(_events, 0, _count, EventOrder.INSTANCE)`）对 `[0, _count)` 整体排序，并让 `Sort()` 负责的区间与调用点一致；游标用二分（`LowerBound`）而不是线性扫描，这样即使不改排序也能对乱序数据保持正确。`SkipScheduledBefore` 不受影响（它不动 `_next`），可以作为对照。

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | 补丁式 seek 后同一 runtime 重新 `Spawn` 的实体带上一轮 memory/data 残留，与参考实现的零填充不一致 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusPlayRuntime.Evaluate.cs:788-804`；参考 `Tools/next-sekai-baseline/sonolus_play.py:356-370`；复用路径 `Son | `Seek`/`ResetToPrepared` 之后实体下标被复用（练习的任意跳转、变速重建），且被 Spawn 的 archetype 的实参少于 `entityMemoryLength`，或其回调读取自身 data/shared。 | 参考解释器给新实体的是"实参 + 补零"的完整 memory、全零 data 与 shared；C# 只把 `n-1` 个实参拷进 memory 的头部，其余槽位保留**上一轮同下标实体**的残留值，data/shared 也整块不重置。当前 pinned 引擎恰好不受影响（我逐 archetype 验证过：只有 StaticStage(7)、_InputManager(8)、SlideManag | if (n - 1 > _memoryLength) throw new InvalidOperationException("Spawn passes more values than entity memory holds."); / Span<doubl |
| 2 | 永不弹队的计分实体既不记 Miss 也不惩罚，`totalComboCount` 与四类计数之和不一致 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusJudgmentTally.cs:143-159`（Update 只数 DESPAWNED）、`:67-84`（总数在构造时固定） | 某条谱面里存在引擎永远不 despawn 的计分实体（例如 `next`/链断掉、引擎侧 `shouldSpawn` 一直为 0 的长条）；宿主对此有专门的兜底：`NextSekaiLiveController.cs:38`（`LAST_NOTE_TIMEOUT_SECONDS = 10`）、`:714`、`:728`——超时后直接进 Outro 并 `Fi | 这些音符既不计 Perfect 也不计 Miss，`Score.totalScore` 停在 1,000,000 以下，而结果页/存档看不到任何 Miss；`perfect+great+good+miss != totalComboCount` 的纪录被写进历史（`CustomMusicScorePlayHistoryStorage.CreateRecord` 直接抄这些字段）。不会崩、也不会错误 | public void Update() / { |
| 3 | 把未实现的时序函数当“已支持”返回常量，换引擎会静默算错而不是加载失败 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusPlayRuntime.Evaluate.cs:576-583`；白名单 `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusGraphCh | 任何使用 `TimeToScaledTime` / `TimeToStartingTime` / `TimeToStartingScaledTime` / `TimeToTimeScale` 的 engine build（当前 pinned 的 EnginePlay.bytes 里这 4 个操作码出现 0 次——我扫过全部 `"func"`，共 107 种， | 这 4 个函数没有进 `IsSupported` 的拒绝名单，载入阶段不会报错；运行时 `TimeToScaledTime` 原样返回、`TimeToStartingTime*` 恒返回 0、`TimeToTimeScale` 恒返回 1。一旦上游引擎更新并开始使用它们（例如用 `TimeToStartingTime` 计算段落起点），判定/绘制会**静默错误**，而不是像 `StackPush` | case SonolusOp.TimeToScaledTime: return Evaluate(a[s]); / case SonolusOp.TimeToStartingScaledTime: |
| 4 | 自动演奏把 Auto 记成“保持连击”，与原生 `ScoreLogic` 的 Auto 口径不一致 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusJudgmentTally.cs:176-178,194-196`；对照 `Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/ScoreLogic. | 任意自动演奏（`_boot.IsAuto`）跑完一局，且设置里 `CustomMusicScoreAutoFakePerfectMode` 为默认值 `AUTO`（`LiveSettingData.cs:310` 默认即 AUTO → `UsesAutoFakePerfectMode == false`）。 | 同一条谱面自动演奏，native 引擎记录 `maxCombo = 0`（`NoteResult.Auto = 4 < NoteResult.Great = 6`，`UpdateCombo` 直接断连），Sonolus 引擎记录 `maxCombo = 音符数`。这个值会写进 `CustomMusicScorePlayHistoryRecord.maxCombo` 并显示在结算页。排名资格不受影响 | _score.combo = judgment == JUDGMENT_PERFECT ｜｜ judgment == JUDGMENT_GREAT ? _score.combo + 1 : 0; / if (_score.combo > _score.maxC |
| 5 | 评级固定用 `ScoreGauge.Standard`，忽略谱面自己的 Master 配置 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusJudgmentTally.cs:197`（`_score.rank = ScoreGauge.Standard.RankOf(...)`）；对照 `Assets/Game/Runtime/Op | 谱面/曲包的 `MasterPlayLevelScore` 带有自定义 S/A/B/C 阈值时，同一条谱面在原生引擎与 Next SEKAI 引擎下的评级会不同。 | 跨端不一致（同一次演奏显示 S 或 A）。目前 `LegacyLiveBootAdapter` 给自建谱面只填 `liveType`/`playLevel`（`LegacyLiveBootAdapter.cs:58-62`、`:123-127`），`ScoreGauge.Create` 会退回 Standard，所以**当前不可复现**；一旦谱面开始携带阈值就会暴露。 | _score.rank = ScoreGauge.Standard.RankOf(_score.totalScore); / _gauge = ScoreGauge.Create(bootData?.MusicData?.Score); |
| 6 | 引擎数据索引是硬编码常量，加载期无校验 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusAutoplay.cs:28-32`（`NOTE_TARGET_TIME = 26`、`NOTE_HITBOX_BOUNDS = 19`）、`SonolusPlayRuntime.cs:73-7 | 替换 `Assets/Game/Resources/NextSekai/Engine*.bytes`（升级上游引擎 / 重新编译）而实体字段顺序变化。 | 不是崩溃，而是最难查的一类静默错误：Seek 会把错误的字段裁成 `+Inf`（本该可判的音符永远判不了或反过来）、自动演示按错误的 target_time 与 hitbox 规划、时间轴边界与 tally 的 `endExclusive` 一起偏。运行期无任何提示。 | public const int NOTE_TARGET_TIME = 26; / public const int NOTE_HITBOX_BOUNDS = 19; |
| 7 | `SonolusTimelineBounds` 把实体索引 0 当成“没有 next”，与引擎语义重叠 | `Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusTimelineBounds.cs:130-134`、`:175-176`、`:187-188`（同样 `<= 0`/`> 0` 的判定），`SonolusAutoplay.cs:480-486 | 谱面里某个 `next`/`firstXxxChange` 的引用真正指向实体 0，或者该引用名字不存在（引擎读作 0）。实体 0 通常是 `Initialization`，但编辑器导出的谱面顺序并不保证。 | 开场活动时间（`FirstActivity`）会被判成"没有变化"，于是 intro skip 按钮出现在本不该出现的时机、提前跳过一段舞台动画；自动演示的 `next` 链也会在这一环提前结束（长条被拆成一串独立音符）。都只是表现层/自动化问题，不会崩。 | int nextEntity = (int)Math.Round(runtime.EntityData(entity, nextIndex)); / if (nextEntity <= 0 ｜｜ nextEntity >= runtime.LevelEntit |

### M2 · Next SEKAI 运行时与动态舞台（`OpenSekai.NextSekai`）

P2 3 条、P3 6 条。

#### P2-1 画面延迟（VisualLatency）在 Next SEKAI 上没有任何消费者，玩家校准值被静默忽略

- **位置**：`Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiLiveController.cs:175-176`（构造 `TimingCompensation` 时传入 `_boot.VisualLatencyMs`）、`:149-157`（只用 `AudioLatencyMs`/`JudgeOffsetMs`）、`:629`（引擎与画面共用 `_timeline - BgmOffset - CurrentLogicDelaySeconds`）；`NextSekaiViewHost.cs:84-85`（视图补偿清零）；对照 `OpenSekai.Core/Simulation/TimingCompensation.cs:30-43` 的 `VisualLatencyMs`/`ViewTime`/`ViewLeadSeconds`。
- **触发条件**：玩家在设置里调过"画面延迟"（`LiveSettingData.VisualLatencyMs`），并游玩任何走 Next SEKAI 引擎的谱面。
- **影响**：音频延迟只移音乐、判定偏移只移判定这两条都实现了；画面延迟没有任何代码读取。动态舞台上音符的绘制时间与判定时间被同一个 `logicEngine` 绑定，画面既没有按 `ViewTime` 前移，也没有别的等效补偿。结果是：玩家为原版视图校准的 V 毫秒在动态谱面里完全失效，音符相对音乐系统性地偏 V 毫秒（最多 ±300ms），而判定不受影响——表现为"看得见却打不准/打准了但看着偏"，对音游是可复现的体验缺陷。模块自己的注释（`:28-30` "it draws on the same time, so the visual latency setting does not apply yet"）承认了这点，但发布版没有在 UI 上告知或禁用该项。
- **证据**：

```csharp
  // NextSekaiLiveController.cs:175
  _compensation = new TimingCompensation(_boot.AudioLatencyMs, _boot.VisualLatencyMs,
      _boot.IsAuto ? 0f : _boot.JudgeOffsetMs);
  // :149-157
  private double PracticeInputWallOffset => -(_compensation.AudioLatencyMs + _compensation.JudgeOffsetMs) / 1000.0;
  private double CurrentLogicDelaySeconds =>
      UsesSourceClock ? -PracticeWallOffset(PracticeInputWallOffset) : _compensation.LogicDelaySeconds;
  // :629（Step）
  double logicChart = _timeline - _boot.BgmOffset - CurrentLogicDelaySeconds;
  ```
  全模块 grep `VisualLatency|ViewLead|ViewTime`：只有 `NextSekaiBoot.cs:35` 的字段和上面这次构造，`_compensation.VisualLatencyMs` 从未被读。

- **建议**：实现"绘制时钟 = `_timeline + VisualLatencyMs/1000`"需要引擎把几何输出与判定时间解耦，代价大；如果本版不做，至少（a）在设置页对走该引擎的谱面禁用/灰掉画面延迟并给出说明，或（b）在 `NextSekaiBootData` 里不传 `VisualLatencyMs`（避免误以为已生效），并在 `docs`/版本说明中列为已知限制。若要实现，参考 `SonolusPlayRuntime` 是否能以第二个时间只跑绘制回调（目前 `Step(logicEngine, ...)` 同时驱动判定与绘制）。
- **汇总裁定**：与复核第 3 条配套读：判定偏移是"过度应用"（也移动画面），画面延迟是"完全未应用"，两者是同一条单时钟链上的两个独立缺陷。
- **第二视角（M2-B）**：音频延迟只移音乐、判定偏移只移判定这两条都实现了；画面延迟没有任何代码读取。动态舞台上音符的绘制时间与判定时间被同一个 `logicEngine` 绑定，画面既没有按 `ViewTime` 前移，也没有别的等效补偿。结果是：玩家为原版视图校准的 V 毫秒在动态谱面里完全失效，音符相对音乐系统性地偏 V 毫秒（最多 ±300ms），而判定不受影响——表现为"看得见却打不准/打准了但看着偏"，对音游是

#### P2-2 练习中改速度/判定跟随时旧长条特效不释放，占死 `LongTapEffectView` 的 pair 池

- **位置**：`Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiLiveController.PracticeTransport.cs:39-55`；`NextSekaiHitEffects.cs:182-194, 227-232, 261-266, 480-505`；`Assets/Game/Runtime/OpenSekai.Game/Live/View/LongTapEffectView.cs:153-169`
- **触发条件**：练习中按住一个长条（或长条正在发光）时，用练习控制条改速度，且 `JudgmentFollows`/`SpeedFollows` 使 `timeScale` 或 `scrollMultiplier` 变化（走 `BuildRuntime` 分支）。
- **影响**：`BuildRuntime` 创建新的 `SonolusPlayRuntime`，随后 `SeekRuntimeAt → _runtime.Seek` 用 `SilentPlayHost` 静默重放；旧 runtime 的 `PlayLoopedEffect` 句柄在新 runtime 里不存在，因此 `DestroyParticleEffect` 永远不会作用到 `_holds` 里已有的 `Hold`。这些 Hold 保留着 `EffectPair`（`IsUsed=true`）与最后一帧的 quad，被 `EndFrame` 每帧继续绘制（冻结的光柱/光晕），同时 `_sounds.Reset()` 已把长条循环音停掉且不会重开。长条特效池每种只有 10 个，泄漏 10 个后 `ReserveDynamicHold` 返回 null，后续长条完全不再显示特效，直到下一局。
- **证据**：

```csharp
  // NextSekaiLiveController.PracticeTransport.cs:46
  BuildRuntime(newTimeScale, newScrollMultiplier, captureSnapshot: true);
  double seekChart = _timeline - _boot.BgmOffset - (_practiceHeld ? 0.0 : CurrentLogicDelaySeconds);
  SeekRuntimeAt(seekChart, _practiceEndChart, preview: _practiceHeld, previousTally: previousTally, skipDespawned: despawned);
  // 注意：PracticeJump() 在 :100 有 _renderer?.ClearParticles()，而这里没有
  ```
  ```csharp
  // NextSekaiHitEffects.cs:184
  Hold hold = _freeHolds.Count > 0 ? _freeHolds.Pop() : new Hold();
  ...
  _holds.Add(hold);
  // :227 Destroy(handle) / :261 Clear() 是仅有的释放入口
  ```

- **建议**：在 `PracticeRate` 调用 `BuildRuntime` 之前加 `_renderer?.ClearParticles()`（与 `PracticeJump` 一致），或让 `BuildRuntime` 统一负责清理 `_hitEffects` 与 `_particles`；并确保重建后活动中的长条由新 runtime 重新 spawn/接管（必要时把 `_holds` 的有效句柄映射一并迁移）。

#### P2-3 练习区间被 `LiveTimelineSpan` 二次裁剪，可能立即 Completed 并记一条 0 分结果

- **位置**：`NextSekaiLiveController.Practice.cs:41-46, 25-39`；`Assets/Game/Runtime/OpenSekai/App/Playback/PlayService.cs:386-399, 431-433`；`Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiBoot.cs:62-63`；`Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/PracticePlayback.cs:85-107`
- **触发条件**：歌曲文件末尾有 > 约 1 秒静音（`TryGetIngameAudibleRange` 会裁掉）、玩家把练习终点选在最后一个音符之后的尾部静音里。App 校验用的是"音频总长"（`audioDuration - level.BgmOffset`），而 live 用的是"可听结束/最后判定 + 1s"。
- **影响**：App 认为合法的范围（例如最后音符 100s、可听结束 105s、文件 110s，练习 107–109s）在 live 里 `_practiceMaximum = 106`；`PracticePlayback.Restart` 取 `start=107, end=min(109,106)=106`，`Completed = end <= start` 立即为真；`Update` 里 `_practice.Completed && RecordResult` 直接走 `QuitPractice() → Finish(Completed)`，得到一次 0 音符的"完成"，并按 `RecordHistory` 记入练习历史。更常见的"整首"练习也会被静默截短到可听结束 +1s。`NextSekaiBootData.PracticeMinimum/PracticeMaximum` 由 App 计算却从未被读取，两侧边界语义已分叉。
- **证据**：

```csharp
  // NextSekaiLiveController.Practice.cs:44
  _practiceMinimum = _timelineSpan.StartSeconds - _boot.BgmOffset;
  _practiceMaximum = Math.Max(_practiceMinimum, _timelineSpan.ResultEffectSeconds - _boot.BgmOffset);
  ```
  ```csharp
  // PlayService.cs:390
  minimum = Math.Min(0.0, -level.BgmOffset);
  maximum = audioDuration - level.BgmOffset;
  ```
  ```csharp
  // PracticePlayback.cs:94
  double start = Math.Max(_plan.StartSeconds, MinimumSeconds);
  double end = Math.Min(_plan.EndSeconds ?? MaximumSeconds, MaximumSeconds);
  Completed = end <= start;
  if (Completed) { _hold(); return; }
  ```

- **建议**：用 App 传入的 `PracticeMinimum`/`PracticeMaximum` 覆盖 `AlignPracticeRange` 的结果（或让 App 直接按 `LiveTimelineSpan` 语义校验）；至少在 `Completed` 且起止非法时不要进入 `QuitPractice`/记录结果，而是提示范围无效。
- **第二视角（M2-B）**：两侧口径不同（App 侧 = min(0,-BgmOffset)/audioDuration-BgmOffset 与 firstNote/lastNote+RUN_OUT；Live 侧 = `LiveTimelineSpan.StartSeconds/ResultEffectSeconds`，含 lead-in 与 run-in/out），于是可能出现"App 校验通过、实际练习条范围却是另一段"

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | `NextSekaiViewHost.OnExit` 覆盖基类但未调用 `base`，局内状态与音频未还原 | `NextSekaiViewHost.cs:333-345`；`BaseLiveController.cs:697-712` | 任何一局 Next SEKAI 结束/退出场景时。 | `LiveConfig.HasVisualLatency` 不会被清回 false（上一次原生 live 若开过画面延迟会一直为 true，影响 `LongTapEffectView`/`NoteBase.HasTimedTraceFeedback` 等分支）、`SoundManager.Instance.StopAll()` 与 `LiveOrientationLock.Release()` 被 | protected override void OnExit() / { |
| 2 | 自动渲染分辨率硬编码 Low，忽略玩家画质设置且与背景 RT 尺寸来源不一致 | `NextSekaiLiveController.cs:172`；`NextSekaiViewHost.cs:86`；`BaseLiveController.cs:198`；`ScreenConfig.cs:82-97, 159-169` | `RenderResolution = 自动` 且玩家把画质设为 Middle/High（高 DPI 手机）。 | 屏幕按 `ResolutionQuality.Low` 缩小（`LowDPISize`，350 DPI），而 `LiveSettingData.QualityType` 的高画质被忽略；同时 `NextSekaiViewHost.EnsureBackgroundTextureSizeForCurrentScreen()` 走 `BootData.MVQualityType`，背景 RT 按玩家画质 | ScreenConfig.ApplyLiveResolution(_boot.RenderResolution, ScreenConfig.ResolutionQuality.Low); / ScreenConfig.ApplyLiveResolution(S |
| 3 | 基线工具导出的 level 与仓库 fixture 扩展名不一致，`-Prepare` 无法再生成测试读取的 `.gz` | `Tools/next-sekai-baseline/export_levels.py:25-32`；`Tools/fixtures/next-sekai-stage/*/level-data.json.gz`；`Assets/Tests/Core/NextSekaiStageGoldenTests | 维护者按文档运行 `pwsh -File Tools/next-sekai-baseline.ps1 -Prepare` 后想把 fixture 更新进仓库。 | 导出脚本写 `<out>/<level>/level-data.json`（未压缩），而仓库 fixture 与 golden 测试读的是 `level-data.json.gz`；工具不会替换测试数据，容易产生"新旧两份、测试仍跑旧数据"的静默漂移。另外 `baseline.py` 的 `levelSha1` 直接对 `.gz` 文件字节求哈希，gzip 时间戳一变就失配（虽然输出 gzip 用 | (directory / "level-data.json").write_text(json.dumps(data, indent=1), encoding="utf-8") / public void LevelMatchesUpstream(string |
| 4 | 无视图回退路径的舞台与加法粒子没有排序层级，绘制顺序取决于 tie-break | `Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiQuadRenderer.cs:76-82`（粒子网格作为舞台子物体创建，未设 sortingOrder）、`NextSekaiQuadMesh.cs:28-49`（MeshRenderer 也不设  | `NextSekaiBootData.Views == null`，或 `NextSekaiViewHost.Create` 失败回退为"只画舞台"；此时粒子效果用 `SonolusParticles` 的网格绘制（`particles:true` 且无 `hitEffects`）。 | 舞台网格与各粒子网格都位于相机的 z=0、同一个 Transparent 队列、sortingOrder 都是 0。URP 对同距离透明物体的先后没有保证；若粒子先画，舞台不透明区域（alpha≈1 的 lane/note）会把加法光盖掉，表现为"命中没有光"。有视图时不会有这个问题（live 自己的 TapEffect 由 overlay 相机后画）。 | _particleMeshes[i] = new NextSekaiQuadMesh(name, _stage.Object.transform, textures[i], true, 256); / var meshRenderer = _object.Ad |
| 5 | `NextSekaiBoot` 静态槽没有作废入口，转场失败会留下已 Dispose 的 boot | `Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiBoot.cs:73-86`（`Publish/Peek/Take`，没有 `Clear`）；`PlayService.cs:187-211`（先 `Publish`，再 `EnterNextSeka | `Publish` 之后场景切换抛异常/被取消/被别处抢先切走，或 `NextSekaiLive` 场景没有启动（例如打包时场景缺失、外部强制切场景）。 | 这里有两个不同程度的后果，需要分开看。(a) 如果 `Publish` 之后 `EnterNextSekaiEngine` 抛异常，`PlayService` 的 `finally` 会 `DisposeMaterial(material)`，而 `boot.Views` 引用的是同一批对象——资源确实释放了，但静态槽里留下一个"已 Dispose 的 boot"，任何后续 `Peek`/误 `T | public static void Publish(NextSekaiBootData data) => _current = data; / public static NextSekaiBootData Peek() => _current; |
| 6 | `CreateStageViews` 没有设置 `MusicData.NativeBgmOffsetSeconds`，视图与判定的 BGM 起点不一致 | `Assets/Game/Runtime/OpenSekai/App/Playback/LegacyLiveBootAdapter.cs:90-133`（对照同文件 `Create` 的 `:68`）；`Assets/Game/Runtime/OpenSekai.Game/Data/LiveMusi | Next SEKAI 谱面的 `level.BgmOffset` 与曲包 manifest 的 `fillerSec` 不相等时。 | `LiveFrontView.OnUpdate` 用 `MusicData.AudioToChartTime` 计算 chart 时间，`NativeBgmOffsetSeconds == null` 时回退到 `Music.fillerSec`；而控制器/舞台用的是 `_boot.BgmOffset = level.BgmOffset`。目前动态舞台的视图不显示原生音符，实际影响被闲置；一旦复用 | boot.MusicData.IsUseCustomScore = true; / boot.MusicData.CustomPlayLevel = entry.Manifest.playLevel; |

### M3 · 原生判定与 Live 运行时（`OpenSekai.Game/Live`）

P2 4 条、P3 7 条。

#### P2-1 RuntimeOnly 实体被算进 InvalidData，动态舞台谱面被两个引擎同时拒绝，回退链路失效

- **位置**：`Assets/Game/Runtime/OpenSekai.Core/Charts/NextRushCompatibility.cs:43`（IsUpstreamPlayable）、`:122`（RuntimeOnly → invalid）、`Assets/Game/Runtime/OpenSekai/App/Playback/NextSekaiEngineSwitch.cs:16`、`:22`、`Assets/Game/Runtime/OpenSekai/App/Playback/PlayService.cs:349`、`:355`
- **触发条件**：一份带动态舞台（Stage/CameraChange/Stage*Change，即 Unsupported）的 NextRUSH+ 谱面，同时含任一 RuntimeOnly archetype（StaticStage、ParticleManager、SlideManager、_InputManager、ConnectorSfxManager、SlotGlowEffect、SlotEffect、ComboJudge、JudgmentAccuracy、DamageFlash）。
- **影响**：Analyze 把 RuntimeOnly 写进 InvalidData（注释是给"原引擎内部实体"用的），而新的 IsUpstreamPlayable 要求 InvalidData.Count == 0，于是 IsDynamicStagePlayable == false：Plays() 为假 → 不进 Next SEKAI；旧 loader 对这些实体走 CreateNote 的 default: throw Unsupported → TakesRefused() 也为假 → 在 PlayService.PrepareChart 里直接抛出"暂不支持"。即：本来正是要交给上游引擎播放的这一类谱面，被两个引擎同时判死，玩家无法游玩。
- **证据**：

`@csharp
// NextRushCompatibility.cs:42-44
public bool IsUpstreamPlayable => InvalidData.Count == 0
    && Archetypes.All(a => a.Status != NextRushEntityStatus.Unknown);
// NextRushCompatibility.cs:122-124
case NextRushEntityStatus.RuntimeOnly:
    invalid.Add(group.Key + " 是引擎内部实体");
    break;
`@
`@csharp
// NextRushChartLoader.cs:502
default: throw Unsupported(entity.Archetype);
// PlayService.cs:349,355
if (NextSekaiEngineSwitch.Plays(report)) return (entry, null, hash, LoadStageLevel(entry, temporary));
catch (Exception exception) when (exception is not OperationCanceledException && NextSekaiEngineSwitch.TakesRefused(report))
`@

- **建议**：给 NextRushCompatibilityReport 增加一个"仅本引擎无法编译"的集合（或让 Analyze 把 RuntimeOnly 记到单独的 EngineOnly 列表），IsUpstreamPlayable 只看真正的 InvalidData（bgmOffset 越界、缺 Initialization、非有限数等），不要被 RuntimeOnly 短路；同时补一条 StaticStage + Stage 的 IsDynamicStagePlayable == true 用例。
- **汇总裁定**：已核对 `NextRushCompatibility.cs:122-124`：RuntimeOnly 确实被写进 `InvalidData`，而 `IsUpstreamPlayable`（`:43`）只要求 `InvalidData` 为空、注释（`:39-42`）却说"每个实体都是上游定义的"——两者自相矛盾，且 `NextRushChartLoaderTests.cs:910-921` 把这个行为固化成了断言。**可达性待确认**：现有 fixture 与服务器样本里没有 StaticStage/ParticleManager 等实体，所以这条是"放行策略不一致"而非"已发生的回退失效"。

#### P2-2 `HeadFlickNote` 成为链尾时三条判定入口互斥失效，必然 Miss

- **位置**：`Assets/Game/Runtime/OpenSekai.Game/Live/Notes/FlickNote.cs:35`（JudgesAsFlickTail）、`:104`-`:107`（Excute 先判 IsNextRushHead 直接 return）、`:129`-`:133`（AcceptsNextRushHeadSample 要求 State == Input）；`Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/LiveCandidatePipeline.cs:52`-`:56`（IsPressStep 因 JudgesAsFlickTail 返回 false）；`Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/JudgmentScheduler.cs:380`-`:389`（DriveIndependentNotes 先跳过 IsNextRushHead，后面才是 tailJudge 分支）
- **触发条件**：连接链的最后一个节点是 NormalHeadFlickNote/CriticalHeadFlickNote（或一个既是 activeHead 又被绑定成链尾的 FlickNote）。NextRushChartLoader.CreateNote（:466-:471）对 HeadFlickNote 无条件设 isNextRushHead: true，LongNoteTail.IsTailCandidate 不排除它，因此会被 AddNoteListAndSetupChildNote 绑成 childNote → ParentRole == Tail。
- **影响**：JudgesAsFlickTail 为真 → 不是 press step（永远进不了 State.Input）→ AcceptsNextRushHeadSample 永假；同时 Excute 走 head 分支提前 return、DriveIndependentNotes 也跳过它 → TailJudge 从不被驱动。该尾键无论是划还是不划，最后都只能由 SettleNextRushHead 判 Miss：连击断、1000000 不可达。
- **证据**：

`@csharp
// FlickNote.cs:35
internal bool JudgesAsFlickTail => ParentRole == NoteParentRole.Tail || _isNextRushTailFlick;
// FlickNote.cs:104-107
if (IsNextRushHead)
{
    AdvanceNote(currentFrameInfo, offsetTime, settleTimeout: false);
    return;
}
// FlickNote.cs:131
if (State != NoteState.Input || touch.phase == InputTouchPhase.Canceled
// LiveCandidatePipeline.cs:52-55
if (note is FlickNote flick)
    return !flick.JudgesAsFlickTail && note.State == NoteState.Scrolling;
`@
`@csharp
// JudgmentScheduler.cs:380-387
if (note == null || note.State == NoteState.Done || note is LongHoldCombo { JudgesByBarContact: false } or NextRushDamageNote
    || note is FlickNote { IsNextRushHead: true } or FrictionFlickNote { JudgesAsFlickTail: false }
    || note is NormalNote { IsIndependentRelease: true }
    || LiveCandidatePipeline.IsPressStep(note)) continue;
FlickTailJudge tailJudge = note switch
{
    FlickNote { JudgesAsFlickTail: true } flickTail => flickTail.TailJudge,
`@

- **建议**：让 JudgesAsFlickTail 只在非 IsNextRushHead 时为真（ParentRole == Tail && !IsNextRushHead），或在 loader 里对"链尾 + HeadFlick"显式改名/去掉 isNextRushHead；再补一条 HeadFlickNote 作链尾的 loader/判定用例。

#### P2-3 删掉了唯一一条真机回放逐判定对齐用例，采集数据已无人读取

- **位置**：`Assets/Tests/EditMode/Live/StallReplayTests.cs:83-119`（现只解析 `F`/`T`，`J`/`P` 分支被删）；夹具 `Tools/fixtures/deinos-phainein-device/replay.tsv.gz`；删除的用例见 `git diff 7a3d6ed2 505dcb4d -- Assets/Tests/EditMode/Live/StallReplayTests.cs`（`TheDeviceRunReplaysToTheDevicesJudgments`，约 45 行）
- **触发条件**：任何会改变"哪个音符拿到哪次按下/哪个评级"的改动——本区间的 79fe8a51（每 8 分音符生成自动点，音符 id/顺序整体位移）、79cd77a4（划键尾改 `FlickTailJudge`）、c623d4a1（isSkip 连接点变可判）都属于这一类。
- **影响**：仓库里不再有任何用例把"真机捕获的 1500+ 条判定结果"和引擎回放结果对比。删掉的理由是"note ids shifted"，即 id 对不上——正确做法是按谱面时间+车道重映射，而不是删断言。剩下的 `StallReplayTests` 只对比"有 stall / 无 stall"两次回放彼此一致（自己跟自己比），无法发现"两次都错"的回归。
- **证据**：

```csharp
// StallReplayTests.cs:100-115（HEAD）
switch (f[0])
{
    case "F":
        frame = new Frame { Game = ..., Logic = ..., Delta = ... };
        replay.Frames.Add(frame);
        break;
    case "T":
        frame.Touches.Add(new Sample { ... });
        break;
}
```

删除的断言（原文件）形如：

```csharp
Assert.That(both.Length, Is.GreaterThan(1500), "the harness view must see the run's notes");
Assert.That(taps.Length, Is.LessThanOrEqualTo(2), "a tap or hold must get the device's result\n" + differing);
Assert.That(pressSame, Is.EqualTo(replay.DevicePressErrors.Count), "every press must land on the device's note at the device's error");
```

- **建议**：恢复该用例，把 `DeviceResults` 的 key 从"音符 id"换成"(谱面时间, 车道中心, 类型)"的复合键（或在 `LiveHarness` 里输出该复合键），保留"tap/hold 最多 2 条不一致 + 每次按下都落在设备那颗键上"的断言；至少保留 `pressSame` 一项。
- **汇总裁定**：两名审查员独立命中（M3-A、M3-B），且与原用例删除的提交（5bda71cb）自述一致；这条直接削弱了本区间判定语义变更的回归网，建议补回按"谱面时间+车道"重映射的重放断言。
- **第二视角（M3-B）**：原用例对真实设备捕获的 1500+ 判定逐键比对结果与按压误差（唯一能发现"成规模判定错位"的端到端回归门）被删除，原因只是新自动连击点让 note id 偏移；现在的 StallReplayTests 只剩合成输入的 stall 用例，无法发现这一类回归。

#### P2-4 `LiveOrientationLock` 进入时强制 LandscapeLeft、退出时无条件 AutoRotation，设置关闭也无法解锁

- **位置**：`Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/LiveOrientationLock.cs:14`-`:37`
- **触发条件**：进局瞬间 Screen.orientation 读到的不是 LandscapeRight（例如 AutoRotation，或设备尚在竖屏/过渡帧）。
- **影响**：玩家如果正把手机横持在右方向，进局可能被强制写成 LandscapeLeft，画面翻转 180°；退出时 Release() 把方向无条件写回 AutoRotation，如果发行配置允许的方向集合不是两侧横屏，可能回不到进局前的策略。该设置是新增功能，这条路径没有单测（LiveStageFrameTests 只测几何）。
- **证据**：

`@csharp
// LiveOrientationLock.cs:21-25
// The getter reports the side the screen is on now, even while auto-rotation is requested.
Screen.orientation = Screen.orientation == ScreenOrientation.LandscapeRight
    ? ScreenOrientation.LandscapeRight
    : ScreenOrientation.LandscapeLeft;
_locked = true;
// :35-36
_locked = false;
Screen.orientation = ScreenOrientation.AutoRotation;
`@

- **建议**：用 Screen.width > Screen.height 之外更可靠的方向来源（例如进局前 Screen.orientation 与 Screen.autorotateToLandscapeLeft/Right 的组合，或保存进局前值再恢复），并在 Lock 里显式设置 Screen.autorotateToLandscapeLeft/Right；Release 恢复到进局前保存的值而不是 AutoRotation。
- **第二视角（M3-A）**：退出 live 后朝向行为与设置不一致；属于状态泄漏，不影响判定。

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | 装饰条 `judgedOnDecoration` 点的登记依赖“当帧窗口正好打开”，且晚侧窗口在条结束时被截断 | `Assets/Game/Runtime/OpenSekai.Game/Live/Notes/HoldPointNote.cs:29`（`AdvanceBarContact`）、`:168-180`（`Terminate` 的 bar-contact 分支） | 谱面把某个连接点/添加点标成 `judgedOnDecoration`，挂在装饰条（`IsDecorativeBar`：Guide 或 `isDecoration` 条）上；该点的目标时刻 +83.3 ms 晚侧窗口还没有走完时，父条先结束。三条具体入口： 1. 点位于条末尾附近（< 83.3 ms）：条结束 → `Terminate` 立即结算，晚侧窗口没 | 判定点要么被判成 `Perfect`/`Miss` 而没走自己的时间窗（错判），要么根本不发布（总数多于已判数，连击与累计分数永远差一个基分序号，1,000,000 不可达，结果页会显示"少一个点"）。玩家侧表现为"手指明明还压在条上，点却已经判了"或"这个点无论怎么打都不算"。 | for (int i = 0; i < NoteList.Count; i++) / { |
| 2 | NextRUSH+ 校验放宽后的边界：BPM 上界去掉、`#BEAT` 缺失按 0 读 | `Assets/Game/Runtime/OpenSekai/Infrastructure/Charts/NextRushChartLoader.cs`（`TimingMap` 构造：`if (nextBpm <= 0 ｜｜ nextBpm > float.MaxValue) throw Inval | 谱面写 `#BPM = 1e38`（合法通过）或省略 `#BEAT`（按 0 读）。前者把所有 `#BEAT` 换算成 ~0 秒（`60 / bpm` 下溢），几十个音符挤在同一时间戳；后者把整条链压到拍 0。 | 不会崩，但会把一份"必然打不完整"的谱面放进可玩列表（音符同帧生成、判定窗口重叠、连击瞬间堆叠），属于"放行了不该放行的谱面"。与原实现 10000 上限相比这是放宽，且没有对应的下限/密度保护。 | if (nextBpm <= 0 ｜｜ nextBpm > float.MaxValue) throw new InvalidDataException(...); |
| 3 | `FrictionFlickNote` 的 `FlickTailJudge` 在关 GC 的局内懒分配 | `Assets/Game/Runtime/OpenSekai.Game/Live/Notes/FrictionFlickNote.cs:21`、`:33`；`.../FlickTailJudge.cs:64`、`:76`-`:80`；关 GC 点 `BaseLiveController.cs:295 | 一局里有装饰条/长条的摩擦划键尾，第一次进入判定列表（JudgmentScheduler.DriveFlickTail 取 frictionTail.TailJudge）。 | new FlickTailJudge(...) + new Finger[10] 发生在 LiveStart 关闭 GC 之后；每个带摩擦划键尾的条约几百字节，单局数十到数百次，属于"局内分配"约定下的违规（不是每帧，量级也不大，故 P3）。 | `@csharp / internal FlickTailJudge TailJudge => _tailJudge ??= new FlickTailJudge(this, this); |
| 4 | `Background2DView.Finish()` 关掉 stage 相机后，下一帧 `Update()` 又打开 | `Assets/Game/Runtime/OpenSekai.Game/Live/View/Background2DView.cs:545`-`:549`、`:412`-`:446`（:445 无条件 SetContinuousStageCameraEnabled(true)） | Live 进入结算/Finish 后结果特效期间。 | Finish 的"停止舞台渲染"没有生效（_stageMoving 仍为 true、_stagePaused 仍为 false，Update 继续跑并把 jacketCamera 打开），动态舞台在结算期间继续每帧渲染，多花一份背景 RenderTexture 的 GPU/带宽；意图与实现不一致，后续改动容易误判这里已经停了。 | `@csharp / public override void Finish() |
| 5 | 触摸点 overlay 在 lane 变化时 `SetText` 分配字符串，不满足零分配自述 | `Assets/Game/Runtime/OpenSekai.Game/Live/View/LiveTouchOverlay.cs:230`-`:240` | 开发选项"显示触摸点"打开，手指在判定线上横向移动（每 0.1 lane 变化一次）。 | label.SetText("{0:1}", lane) 内部 string.Format 分配；类注释说 "a frame with the overlay on allocates nothing"，与实现不符。该 overlay 只在 LiveTrace.Enabled && ShowTouches 时创建，不进发行包，故 P3。 | `@csharp / float key = outside ? (aboveLine ? ABOVE_KEY : OUTSIDE_KEY) : Mathf.Round(lane * 10f) * 0.1f; |
| 6 | 练习 cut 前子点缺状态断言、`isSkip` 连接点缺手动命中用例 | `Assets/Tests/EditMode/Live/LiveLogicInputTests.cs:154-157`；`Assets/Tests/EditMode/Live/InteriorPointViewTests.cs:52`；实现 `LiveSessionState.cs:99-101` | 任何人改动 `SelectPracticeRange` 对 cut 之前子点的处理，或改动 isSkip 连接点的判定入口。 | 现在 pre-cut 子点是被 `SetStateUnnotice(Done)` 静默关掉的；用例只跳过它们、不断言它们的状态，一旦哪天它们退回 Wait/None（会留在判定列表里吃输入、产生提前命中），这条用例不会失败。isSkip 连接点则是本次语义变更里唯一没有手动输入覆盖的分支（只跑了 Auto）。 | if (time < start) continue; / point.SetStateUnnotice(NoteState.Done); // Result 保持 None |
| 7 | 测试维护性：失败提示指错文档、文件级 frameCount 白名单、sus 期望冻结同刻排序 | `Assets/Tests/EditMode/Live/AutoplayCompletionTests.cs:65`；`Assets/Tests/EditMode/Live/SingleTimeSourceTests.cs:36`；`Tools/fixtures/sus-p2-6/expected. | 测试失败时按提示去改文档；或以后在 `NextSekaiSoundOutput.cs` 里把 `Time.frameCount` 用于判定时基；或改动长条子点的生成顺序。 | 221 这个数实际写在 `android-device-gate.md:12`/`build-and-run.md:61-62`/`release.md:100`，提示里指的 `AGENTS.md` 根本没有；文件级 frameCount 白名单会让未来同类错误逃过 ratchet；expected.txt 把同毫秒 LongHoldCombo 排在 ConnectionNote 前是 `List | "Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiSoundOutput.cs", |

### M4 · App 界面（曲库、结算、段位、时机预览）

P2 2 条、P3 8 条。

#### P2-1 延迟统计页对 Next SEKAI 引擎局（及无采样局）永远空白，但标签照常出现

- **位置**：- `Assets/Game/Runtime/OpenSekai/App/UI/Result/ResultPage.Pager.cs:89`（`_paged` 的门禁）   - `Assets/Game/Runtime/OpenSekai/App/UI/Result/ResultTimingView.cs:155-171`（空态分支）   - `Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiLiveController.cs:1078-1083`（构造 PlayResult，没有 `WithTiming`）   - `Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/SoloLiveController.cs:817`（全工程唯一一处 `WithTiming`）   - `Assets/Game/Runtime/OpenSekai.Game/Shared/Playback/PlayResult.cs:107`（`Timing` 默认 `Empty`）
- **触发条件**：用 Next SEKAI 引擎打完一局（505dcb4d 之后这包含练习、段位、特殊模式这些新模式），或旧引擎里中途退出/全 Miss/一个可计分命中都没有的局，回到结算页点"延迟统计"。
- **影响**：`HasScore` 对这些局为 true、`IsAuto` 为 false，于是`PageTabs` 出现两页；点进去只有"这一局没有可统计的命中"、`平均偏移 —`、`统计键数 0`，没有任何提示说明这个引擎本来就不产出偏移样本。玩家第一反应是"数据丢了"。这不是崩溃，但它是主引擎上 100% 可复现的空页。
- **证据**：

```csharp
  // Result/ResultPage.Pager.cs:87-95
  private void BindPages(PlayResult result)
  {
      _paged = result.HasScore && !result.IsAuto;
      _pageTabs.Root.gameObject.SetActive(_paged);
      _timing.Bind(result);
  ```
  ```csharp
  // Result/ResultTimingView.cs:155-171
  HitTimingSummary timing = result?.Timing ?? HitTimingSummary.Empty;
  bool any = !timing.IsEmpty;
  ...
  _chart.SetActive(any);
  _empty.SetActive(!any);
  ```
  ```csharp
  // NextSekai/NextSekaiLiveController.cs:1078-1083
  var result = new PlayResult(kind, _boot.IsAuto, _boot.PackageDirectory, _boot.Title, _boot.PlayLevel, score,
      settlement: settlement, difficulty: _boot.Difficulty)
      .WithModes(_boot.Practice != null, _boot.ConstantScroll, _boot.Death, _boot.Perfect)
      .WithRate(..., ...)
      .AsNextSekaiEngine();   // 没有 .WithTiming(...)
  ```

- **建议**：把门禁改成"有样本才给页"，即 `ResultPage.Pager.cs:89` 改为
  `_paged = result.HasScore && !result.IsAuto && !result.Timing.IsEmpty;`；
  如果产品上要求 Next SEKAI 也出统计，就应在 `NextSekaiLiveController` 里像 `SoloLiveController.cs:817` 一样补 `WithTiming(...)`（这属于 M6/M7 的接口缺口，需要两侧同一批提交）。
- **第二视角（M4-B）**：页签存在、点进去只有"这一局没有可统计的命中"，柱状图与建议全部缺失；玩家会以为成绩数据丢了。`HasTimingPage` 的注释写的是"a manual run that produced a score"，与实现不符。

#### P2-2 资源包索引读取失败时时机预览不回退到内置音符，整条轨道没有音符

- **位置**：`Assets/Game/Runtime/OpenSekai/App/UI/TimingPreviewPanel.cs:215` 与 `:231`（catch 过滤太窄）、`Assets/Game/Runtime/OpenSekai/App/UI/PreviewNoteLook.cs:69`、`Assets/Game/Runtime/OpenSekai/Infrastructure/Packages/MaterialPackStore.cs:335`
- **触发条件**：`state.json` 与 `state.json.bak` 都损坏/不可读（`MaterialPackStore` 构造函数会把 `JsonException`/`InvalidDataException` 重新抛出），随后打开设置 → 判定 → 通过预览进行详细设置。
- **影响**：`PreviewNoteLook.LoadAsync` 的异常类型不在过滤名单里，`LoadLookAsync` 整体 fault，`_look` 永远为空；`TimingPreviewLane.PlaceNotes` 要求 `_look != null`，于是 12 个音符全部不显示，只剩一条没有音符的轨道，玩家无法校准；异常只以 UniTask 未观察异常的形式进日志。文件里明确承诺"Falls back to the built-in set 1 when the packs cannot be read"，实际没有兑现。
- **证据**：

```csharp
// TimingPreviewPanel.cs:215-219
catch (Exception e) when (e is System.IO.IOException or InvalidOperationException or UnityException)
{
    Debug.LogWarning("[TimingPreview] " + e.Message);
    look = PreviewNoteLook.Builtin(1);
}
// MaterialPackStore.cs:341-346 —— 主索引和备份都坏时会把 JsonException 抛出去
try { _state = ReadState(StatePath); }
catch (Exception e) when (e is IOException or JsonException or InvalidDataException)
{
    if (backup == null) throw;
}
// TimingPreviewLane.cs:532-533
if (_synced && _look != null) { ... PlaceNotes ... }
```

- **建议**：把两处 catch 改成与 `LiveHitClip` 一致的 `catch (Exception e)`（或至少加上 `JsonException/InvalidDataException/ArgumentException`），并保证音符 look 失败时至少 `PreviewNoteLook.Builtin(1)`；lane look 失败走现有"自绘轨道"分支。

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | 预览卡的全局静音只由 `Close()` 恢复，恢复条件挂在 `LibraryModal.IsOpen` 上 | `Assets/Game/Runtime/OpenSekai/App/UI/TimingPreviewPanel.cs:152-155`（置 true）、`:184-199`（`Close` 里恢复）、`:175-182`（`Dispose` 里 `if (IsOpen) Close();`）；`A | 面板处于打开状态时，宿主被销毁或停用 —— 具体是 `LibrarySettingsPanel.OnDestroy` 走 `_timingPreview?.Dispose()` 这条路（页面被销毁/场景切换）。这时 `LibraryModal.IsOpen` 里的 `Root.gameObject.activeInHierarchy` 若是 false，`C | 整个 App 的音效/音乐静音（`UiSound` 有 `ignoreListenerPause`，界面音还在，所以听起来像"只有 BGM 和打击音没了"，更难定位），只能重启恢复。属于"状态泄漏"。 | _listenerWasPaused = AudioListener.pause; / AudioListener.pause = true; |
| 2 | 预览每次打开都对资源包音符贴图做一次主线程 GPU 回读且无缓存 | `Assets/Game/Runtime/OpenSekai/App/UI/PreviewNoteLook.cs:37`（`skin == null ? BuiltinBounds(sprite) : OpaqueBounds(sprite)`）、`:120-126`（内置 sprite 有缓存表  | 装了带 notes 槽的资源包时，每次点"通过预览进行详细设置"。 | 这次回读发生在**面板已经显示、节拍器已经在响**的那一帧（提交说明只保证了它不在"点击帧"），且资源包贴图每次重开都重新回读（内置贴图反而有缓存）。UI 帧预算文档要求 12 ms/帧，一次 1 MB 级 `GetPixels32` + Blit 很容易吃掉一半以上；玩家看到的是"刚进预览卡一下"，而这时他正准备跟着节拍点屏幕。 | private static Rect BuiltinBounds(Sprite sprite) / { |
| 3 | 结果页的修正建议指向“设置里的延迟”，但设置页只剩音频延迟一行 | `Assets/Game/Runtime/OpenSekai/App/UI/Result/ResultTimingView.cs:242-253`（文案）；`Assets/Game/Runtime/OpenSekai/App/UI/LibrarySettingsPanel.cs:397-409`（判 | 结算页显示"整体偏晚 12 ms，可把设置里的延迟调大 12 ms"，玩家照做，打开 设置→判定。 | 这一页唯一叫"延迟"、且被高亮成强调色的行是**音频延迟**，而这条建议的本意是判定偏移（偏移量来自 `sample - note.time`，已经在判定时钟上）。按建议把音频延迟调大，会把音符整体相对音乐后移、音乐与谱面错位，而"点晚了"这件事并没有被修正 —— 玩家越调越怪，且没有任何文案指出该去预览卡里改"判定延迟"。 | return timing.Mean > 0f / ? "整体偏晚 " + ms + " ms，可把设置里的延迟调大 " + ms + " ms" |
| 4 | 剪辑/段位选谱器的空态文案在“曲库非空但无候选”时是错的 | `Assets/Game/Runtime/OpenSekai/App/UI/Dan/DanLibraryPicker.cs:127`（`_items = loadItems().Where(_isCandidate).ToArray()`）、`DanLibraryPicker.cs:193`（`_m | 曲库里有曲包，但一个都不满足候选条件（剪辑要求可演奏/有音频；段位要求可演奏），或者资源包全部缺音频。 | `LibraryListing.TotalCount` 在选谱器里被算成"候选数"（`LibraryModel.Build` 用 `items.Count`），于是 `TotalCount == 0` 走进"还没有曲包"分支，同时标题计数显示"0 首"。玩家会以为曲库被清空了，而不是"这些谱面不能用于剪辑/段位"。 | _emptyText.gameObject.SetActive(_items.Count == 0); / _emptyText.text = listing.TotalCount == 0 ? "还没有曲包" : "没有符合条件的谱面"; |
| 5 | 1208 行新 UI 代码没有自动化覆盖 | `Assets/Game/Runtime/OpenSekai/App/UI/TimingPreviewLane.cs`（794）、`TimingPreviewPanel.cs`（414）、`Result/ResultTimingView.cs`（324）；现有测试只有 `Assets/Tests/C | 任何后续改动（换 `LiveConfig` 的 offset 公式、改 `_modal` 的 stayAwake、改 `TapCalibration` 的窗口）。 | 这次提交里最容易回归的恰恰是没有测试的部分：`Open→Close→再 Open` 的复位（`_taps`、`_hits`、`_loops`、markers、`AudioListener.pause`）、`Covered` 的"盖住后下一帧才计点击"、`Reveal/Settle` 的幂等。`LibraryPickerTests` 只覆盖了选谱器，`ResultPageTests` 覆盖了翻页与统 | grep 结果（`Assets/Tests` 下无任何 `TimingPreview` 引用）： / Assets/Tests/Core/TapCalibrationTests.cs:16 ... TapCalibration.TryMatch |
| 6 | 分帧构建仍有“同步补完”入口，快速点击时首开仍会在一帧里建完整张卡 | `Assets/Game/Runtime/OpenSekai/App/UI/LibrarySettingsPanel.cs:569`（`OpenTimingPreview` 把 `_timingPreviewBuild` 置空后 `Open`）、`Assets/Game/Runtime/OpenSe | 在判定页刚出现的几帧内就点「通过预览进行详细设置」（低端机 30 fps 下约 200 ms 的窗口）；后台构建只推进到一半。 | 点击帧里同步执行剩余步骤，包含 `TimingPreviewLane.Prepare` 的整条点击音轨合成（34,560 个采样点的 sin/exp/noise 循环）、12 个音符与 4 个 marker 的创建、整套设置行的创建；提交 c71bef55 声称"opening it does not stall a frame"，这条路径下仍会卡一帧。 | private void OpenTimingPreview() / { |
| 7 | 结算页关闭后柱状图 Reveal 动画不会取消，在隐藏页上继续跑约 1 秒 | `Assets/Game/Runtime/OpenSekai/App/UI/Result/ResultTimingView.cs:223`（Reveal 启动 motion）、`Assets/Game/Runtime/OpenSekai/App/UI/Result/ResultPage.cs:210 | 在延迟统计页上柱状图生长动画还没跑完时，点返回/重试关闭结算页。 | LitMotion 的 `Grow` 继续对已经隐藏的 RectTransform 写 anchor/alpha 约 1 秒（`GROWN = 0.45 + 18*0.02 + 0.2`）。不崩、不泄漏，但属于"关闭后还有动画在跑"的状态残留，和 UI 动效规范"创建者负责在禁用/销毁时取消"不一致。 | internal void Reveal() / { |
| 8 | 剪辑页返回键把“关闭下拉列表”也报成 Close 音效 | `Assets/Game/Runtime/OpenSekai/App/UI/Clips/ClipsScreen.cs:249`、`Assets/Game/Runtime/OpenSekai/App/UI/Dan/DanLibraryPicker.cs:162` | 在剪辑的选曲卡里打开分组/排序下拉，然后按返回键。 | `DanLibraryPicker.Back()` 只关下拉列表，卡还开着；`ClipsScreen` 却统一播 `UiCue.Close`（关闭整卡的声音），而 `LibraryBrowser.TryCloseDropdown` 在曲库页用的是 `UiCue.Collapse`。段位编辑器同样调用 `Back()` 但不播音，三处不一致。 | if (_picker.IsOpen) / { |

### M5 · Sonolus 服务器与安装

P2 4 条、P3 3 条。

#### P2-1 没有封面的谱面永远显示「更新」，并反复全量重下（`cover == null` 使 `StateOf` 恒为 Outdated）

- **位置**：`Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusLevelInstaller.cs:184-187`（以及同文件 258、266、268-272、871）
- **触发条件**：安装时封面缺失，三条路都会走到：(a) 服务器封面是 WebP 等非 PNG/JPEG（`ImageExtension` 只认 PNG/JPEG，文档 `docs/architecture/server-screen.md:137` 自己写了“封面一直是占位：封面不是 PNG / JPEG”）；(b) 封面下载/校验抛 `SonolusException` 被 `catch` 吞掉；(c) 本次改动新增的“SHA-1 不符 → 仍要保留？”面板里玩家点「不用封面」。
- **影响**：安装成功但索引里 `cover = null`；`StateOf` 把「本地无封面 vs 服务器有封面」判成不同 → 永远 `Outdated`。谱面详情页因此一直显示「更新」和“服务器上的谱面已更新”，玩家每次点更新都会把谱面 + 几十 MB 音乐重新下载、重新发布、删旧目录，然后再次停在 `Outdated`（选了「不用封面」时还会再问一遍）。无法进入稳定的已安装状态，白耗流量，且玩家会以为服务器在不停更新。
- **证据**：

```csharp
  // SonolusLevelInstaller.cs:184-187
  bool same = MatchesResource(entry.Data, level.Data, sameVersion)
      && MatchesResource(entry.Bgm, level.Bgm, sameVersion)
      && MatchesResource(entry.Cover, level.Cover, sameVersion);
  return same ? SonolusInstallState.Installed : SonolusInstallState.Outdated;
  // :192  —— 本地 null 与服务器非 null 直接判不等
  if (installed == null || remote == null) return installed == remote;
  // :871 —— 没有写进曲包的封面，索引里也不记
  Cover = File.Exists(installed.JacketPath) ? level.Cover : null,
  // :258 / :266 —— 封面从可选项到“不是图片”一律变成 null，但安装继续
  if (level.Cover == null) return (null, true);
  return (ImageExtension(cover) != null ? cover : null, verified);
  ```
  ```csharp
  // SonolusLevelPage.cs:588-591
  else if (state == SonolusInstallState.Outdated)
  {
      ServerWidgets.SetLabelledButton(_download, "更新", LibraryIcon.Refresh, LibraryTheme.Colors.Control, LibraryTheme.Colors.Warning);
  }
  ```

- **建议**：把“封面未写入”视为已安装（索引里记一个 `coverSkipped` 标记，或 `StateOf` 在 `entry.Cover == null && !File.Exists(jacket)` 时跳过封面比较），只把“曾经装过封面、现在服务器换了封面”报成 `Outdated`；面板文案也应说明“不用封面后不会再提示更新封面”。修复后补一条 EditMode 用例：无封面安装 → `StateOf == Installed`。
- **汇总裁定**：已核对 `StateOf`/`MatchesResource`（`SonolusLevelInstaller.cs:176-196`）：服务端有封面、本地 `entry.Cover` 为 null 时 `installed == remote` 恒为 false，`StateOf` 永远 Outdated，与审查员描述一致。

#### P2-2 详情页「刷新」被新增的 5 分钟详情缓存吞掉

- **位置**：`Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusClient.cs:108`；`Assets/Game/Runtime/OpenSekai/App/UI/Server/SonolusLevelPage.cs:105`、`:444`
- **触发条件**：打开一个谱面详情（首次请求），5 分钟内服务器改了简介/标签/封面/版本，玩家点右上角刷新，或退出再进。
- **影响**：`GetLevelAsync` 命中缓存直接返回旧对象，`LoadDetailsAsync` 于是用同一份旧 `details` 重建 UI；`ShowLevel/SetupBoards/LoadCover` 的"新数据"分支全部落空。刷新按钮可见、可点、无效果，玩家会认为服务器没更新。`ObserveRankAsync` 也因此拿不到新的 `level.Data.Hash`（它只在 `prior.DataHash != level.Data?.Hash` 时重算 Ranked），新版本谱面的 Ranked 判定要等缓存过期。
- **证据**：

```csharp
  // SonolusClient.cs:108-123
  public async UniTask<SonolusLevelDetails> GetLevelAsync(string name, CancellationToken cancellationToken)
  {
      if (name != null && _details.TryGetValue(name, out KeptDetails kept) && _now() - kept.At < DETAILS_LIFETIME_SECONDS)
      {
          return kept.Details;
      }
      SonolusLevelDetails details = await ReadLevelDetailsAsync(name, cancellationToken);
  ```
  ```csharp
  // SonolusLevelPage.cs:427-431 —— 刷新按钮最终走的就是 GetLevelAsync
  private void LoadDetails()
  {
      Cancel(ref _detailLoad);
      _detailLoad = new CancellationTokenSource();
      LoadDetailsAsync(_detailLoad.Token).Forget();
  }
  ```

- **建议**：给 `GetLevelAsync` 加 `forceRefresh`（或让刷新/错误重试走 `ReadLevelDetailsAsync`），并让 `InstallAsync` 的更新路径也绕过缓存取一次最新 details。
- **第二视角（M5-B）**：`LoadDetails()` 走 `session.Client.GetLevelAsync`，命中 `_details` 缓存就直接返回同一个 `SonolusLevelDetails` 实例；页面上没有任何绕过缓存的入口，所以「刷新」按钮在 5 分钟内是空操作。安装状态（`UpdateActions`）会更新，但服务器字段不会，玩家会认为刷新坏了/服务器没更新。相对而言影响面窄（5 分钟后自

#### P2-3 封面/试听缓存按“服务器声明的哈希”命名却从不校验字节，哈希过期或重复时不同谱面共用同一份文件

- **位置**：`Assets/Game/Runtime/OpenSekai/App/UI/Server/RemoteCovers.cs:111`；`Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusCoverCache.cs:20`；`Assets/Game/Runtime/OpenSekai/App/UI/Server/SonolusPreviewCache.cs:117`
- **触发条件**：服务器声明了过期/重复的封面哈希（`SonolusLevelInstaller.cs:756` 注释承认"declare a stale hash for a file that is otherwise fine"），或同一 hash 在两份不同封面上复用；先浏览 A，再浏览 B。
- **影响**：缓存文件名 = `cover.Hash`。`RemoteCovers.FetchAsync` 只做 `File.Exists` 就返回，`DownloadAsync` 落盘前只验证"是不是 PNG/JPG"，从不比对 SHA-1。于是 B 永远显示 A 的封面（或损坏缓存里的图），并且因为文件存在而永远不会重新下载；详情页大图（`_large`）同样命中。安装路径相反：`ReadCachedCover` 会验 `Sha1Hex`，所以这是"浏览显示错误、入库正确"的不一致，玩家会看到曲库封面与服务器页封面不同。试听缓存同一问题：错一次就永远错，不会自愈。
- **证据**：

```csharp
  // RemoteCovers.cs:113-124
  internal async UniTask<string> FetchAsync(SonolusServerAddress server, SonolusSrl cover, CancellationToken cancellationToken)
  {
      string path = PathOf(server, cover);
      if (path == null || _disposed) return null;
      if (File.Exists(path)) return path;   // 不校验内容
  ```
  ```csharp
  // RemoteCovers.cs:166-184 —— 只验图片头，不验 Hash
  byte[] bytes = await _download(server, cover, pending.Token);
  pending.Token.ThrowIfCancellationRequested();
  if (SonolusLevelInstaller.ImageExtension(bytes) != null)
  { ... File.WriteAllBytes(temporary, bytes); ... }
  ```
  ```csharp
  // SonolusCoverCache.cs:27-30
  string name = !string.IsNullOrEmpty(cover.Hash) && IsHex(cover.Hash)
      ? cover.Hash.ToLowerInvariant()
      : Fnv(server.Resolve(cover.Url) ?? cover.Url);
  return Path.Combine(directory, name + ".img");
  ```

- **建议**：下载后校验 `cover.Hash`（与安装路径一致），不符则不落盘/落盘到 URL 键；`FetchAsync` 缓存命中时也应（至少首次）验哈希，或把缓存键改为"URL 解析结果 + hash"并把 hash 存在文件头里。

#### P2-4 段位自动安装没有接入哈希不符的确认回调，已知哈希不符的谱面在段位里只能硬失败

- **位置**：`Assets/Game/Runtime/OpenSekai/App/Playback/DanSongPreparation.cs:80`；`Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusLevelInstaller.cs:806`
- **触发条件**：段位谱面链接指向一个未安装的 Sonolus 谱面，其服务器声明哈希与字节不符（M5 明确为这类谱面加了确认框）。
- **影响**：`InstallAsync(client, details, null, token)` 省略了 `confirmMismatch`，`VerifyAsync` 直接抛 `SonolusException("谱面校验失败…")`，整个 `PrepareAsync` 失败；而 UI 侧的段位流程没有确认面板，玩家无法越过。结果：同一谱面在服务器详情页可以"仍然继续"下载并游玩，在段位里永远打不开。旧版本对两者都是硬失败，所以不是回归，但 M5 引入的能力只覆盖了一半调用方。
- **证据**：

```csharp
  // DanSongPreparation.cs:75-81
  local = _installer.FindPlayableInstalled(address, level)?.RootDirectory;
  if (local == null)
  {
      var client = new SonolusClient(address);
      var details = await client.GetLevelAsync(level, token);
      var installed = await _installer.InstallAsync(client, details, null, token);
      local = installed.RootDirectory;
  }
  ```
  ```csharp
  // SonolusLevelInstaller.cs:806-810
  var failure = new SonolusException(what + "校验失败（SHA-1 不一致），请重试。");
  if (confirmMismatch == null || !await confirmMismatch(new SonolusHashMismatch(what, expected, actual, optional), cancellationToken))
  {
      throw failure;
  }
  ```

- **建议**：给 `DanSongPreparation` 一个可注入的确认委托（或复用段位界面的统一确认弹窗）；若不希望在段位里弹窗，至少把失败文案改成"该谱面需要先在服务器页确认下载"并给出跳转入口。

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | 封面磁盘缓存没有容量上限或淘汰 | `Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusCoverCache.cs:15-17`、`20-31`；写入点 `Assets/Game/Runtime/OpenSekai/App/UI/Server/RemoteCover | 长期浏览不同服务器/谱面。每张封面按 SHA-1（无 hash 时按完整 URL 哈希）落一个 `.img`，单个最大 8 MiB（`RemoteCovers.MAX_BYTES`）；`SonolusCoverCache` 只有 `PathOf`/`TryRead`，全仓库没有任何 trim/上限逻辑。 | `Application.temporaryCachePath/SonolusCovers` 只增不减。Android 只在系统存储紧张时才会清 cache 目录，正常使用下几百张封面就是几十到几百 MB 的应用占用，且游戏内没有清理入口。另一个 `SonolusThumbnails` 目录里由 `JacketThumbnails` 写 `.thumb`，它的 LRU 只管内存中的 Texture | private const string DIRECTORY = "SonolusCovers"; / internal static string DefaultDirectory => Path.Combine(Application.temporaryC |
| 2 | 删除 opensekai.com 内置浏览后的残留：类注释、域名特判与死分支 | `Assets/Game/Runtime/OpenSekai/App/UI/ServerChartDownloads.cs:52-56`；使用点 `Assets/Game/Runtime/OpenSekai/App/UI/Server/ServerListPage.cs:224-228`、`Asse | 任意平台打开服务器列表/网页服务器。 | `IsAvailable => true`（注释还写着“Both Android and iOS provide an embedded browser with automatic download import”），于是列表卡片的 `!IsAvailable` 分支和 `OpenServer` 的“当前平台不支持网页服务器”提示都是死代码；而 Windows/编辑器下实际是 `Applicat | public static bool IsAvailable => true; / string what = sonolus ? "游戏内浏览 · 高级搜索 · 下载" |
| 3 | `SonolusPreviewCache.NameOf` 不限制 hash 长度，超长 hash 会让试听写盘失败且永久不可用 | `Assets/Game/Runtime/OpenSekai/App/UI/Server/SonolusPreviewCache.cs:117-139`；调用点同文件 `61-80`，异常处理 `Assets/Game/Runtime/OpenSekai/App/UI/Server/SonolusP | 服务器在 `preview.hash` 里给出一个全十六进制、但长度远超 255 的字符串（或不守规矩的超长 hash）。 | 文件名 = 整个 hash + `.mp3/.ogg/.wav`，超过文件系统 255 字节上限后 `File.WriteAllBytes` 抛异常，被 `LoadAsync` 的 `catch (Exception)` 吞成“Preview failed”，试听永远不播放。对照 `SonolusCoverCache.IsHex` 明确限制 16–128 字符，两处对同一个“服务器给的 hash” | if (!string.IsNullOrEmpty(resource.Hash) && resource.Hash.All(Uri.IsHexDigit)) / { |

### M6 · 播放流程与帧/诊断

P2 2 条、P3 5 条。

#### P2-1 判定/音频日志默认开启后，音符生成与判定的热路径每次分配并写盘

- **位置**：`Assets/Game/Runtime/OpenSekai.Game/Shared/Diagnostics/LiveTrace.cs:207`、`:291`、`:226`、`:296`、`:335`；热路径调用点 `Assets/Game/Runtime/OpenSekai.Game/Live/Notes/NoteBase.cs:759`、`Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/JudgmentScheduler.cs:617`
- **触发条件**：任意玩家正常开局（默认值即开启，无需打开测试模式）。`IsOn(Judge)` 因默认 true 而直接短路返回 true，于是 `NoteBase.OnSpawnNote`（每个音符从池里取出时）与 `JudgmentScheduler.OnJudgmentNote`（每个判定点结算时）都会走 `LiveTrace.Write`。
- **影响**：每音符生成/每判定一次 `string.Concat`（5-9 段）+ `DateTime.Now.ToString` + `Debug.Log`（正式包 `m_StackTraceTypes` 全为 ScriptOnly，会抓脚本堆栈）+ 一次 `StreamWriter` 行写（`AutoFlush = true`，每次都是一次 FileStream 写系统调用，不合并）。一个 2000 连击的谱面约 4000 行，密段可达每秒百余次：在“开局后 GCMode.Disabled”的局内这些分配只增不减、要等局结束重开 GC 才集中回收，同时主线程 IO 会造成可见的 micro-stutter。与 `docs/architecture/live-runtime.md` 的“局内不要加每帧分配”和 `docs/reference/live-settings.md` 自称的“低开销”冲突。
- **证据**：

```csharp
// LiveTrace.cs:206-208  默认开启直接短路，与测试模式无关
        if ((category & LiveTraceCategory.Judge) != 0 && _judgeLogEnabled) return true;
        if ((category & LiveTraceCategory.Audio) != 0 && _audioLogEnabled) return true;

// LiveTrace.cs:291-293  默认值就是开
        _judgeLogEnabled = PlayerPrefs.GetInt(JUDGE_LOG_PREF_KEY, 1) != 0;
        _audioLogEnabled = PlayerPrefs.GetInt(AUDIO_LOG_PREF_KEY, 1) != 0;

// LiveTrace.cs:226-233  每条都分配 + logcat + 写盘
            string line = string.Concat("[TL][", category.ToString(), "] ", message);
            Push(line);
            Debug.Log(line);
            if (_sink != null)
            {
                _sink.WriteLine(line);
            }

// LiveTrace.cs:298,335-336  再分配一次时间戳；流是 AutoFlush
            string stamped = string.Concat(DateTime.Now.ToString("HH:mm:ss.fff"), " ", line);
            var stream = new FileStream(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
            _sink = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };

// NoteBase.cs:759-760  音符生成热路径
            if (LiveTrace.IsOn(LiveTraceCategory.Judge))
                LiveTrace.Write(LiveTraceCategory.Judge, string.Concat("spawn id=", Id, " type=", GetType().Name, " t=", MusicScoreInfo.time.ToString("F3"), " state=", State, " deco=", IsDecoration));

// JudgmentScheduler.cs:617-623  每个判定点
            if (OpenSekai.Shared.Diagnostics.LiveTrace.IsOn(...Judge))
            {
                OpenSekai.Shared.Diagnostics.LiveTrace.Write(...Judge, string.Concat(
                    "judge id=", note.Id, " type=", note.GetType().Name, " cat=", note.Category,
```

- **建议**：默认值改为关闭（保留设置页开关），或在正式构建里只保留 ring buffer（`Push`）而跳过 `Debug.Log`/文件写；若确实要默认写盘，至少改成后台线程 + 定长缓冲批量落盘，并让 `Debug.Log` 只在测试模式下发生。判定/生成两条行建议与 `LatencyCapture` 一样走无分配通道。

#### P2-2 日志写盘失败没有熔断，一次 IO 故障放大成“每判定一次异常”

- **位置**：`Assets/Game/Runtime/OpenSekai.Game/Shared/Diagnostics/LiveTrace.cs:307`（`EnsureSink`）、`:317`（`OpenSink` 的 catch）
- **触发条件**：`persistentDataPath/logs` 不可写或写满（`Directory.CreateDirectory` / `new FileStream` 抛 `IOException`/`UnauthorizedAccessException`），或运行中该目录被清理工具删掉。此时 `_sink` 始终为 null，而 `EnsureSink` 的判断是“`_inRound && _sink == null` 就再开一次”。
- **影响**：配合问题 1 的默认开启，**每一条判定/生成日志都会重跑一次 `Directory.CreateDirectory` + `FileStream` 构造（抛异常）+ `Debug.LogWarning`**。磁盘满的设备上一局下来是数千次异常构造（异常本身昂贵且分配）+ 数千条警告涌进系统日志，本来只是“诊断丢了”的问题升级成局内帧时间恶化。另外 `OpenSink` 失败时若 `_logFilePath` 尚为 null，下一次会重新计算 `RoundId`，同一局可能出现多个轮次 ID，`LocalLogs.WriteRoundArchive`/`ListRounds` 按 ID 归档时会找不到前半段。
- **证据**：

```csharp
// LiveTrace.cs:307-313
        private static void EnsureSink()
        {
            if (_inRound && _sink == null)
            {
                OpenSink();          // 失败后没有任何标志，下一次 Write 又会进来
            }
        }
// LiveTrace.cs:324-352
            try
            {
                string directory = LocalLogs.DirectoryPath;
                Directory.CreateDirectory(directory);
                ...
                var stream = new FileStream(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
            }
            catch (Exception exception)
            {
                CloseSink();
                Debug.LogWarning("LiveTrace could not open its log file: " + exception.Message);
            }                            // 没有 _sinkFailed / 退避时间
```

- **建议**：成功前加一个“本轮不再尝试”的标志或按时间退避（例如失败后 10 秒内不再重试），`RoundId` 只在 `BeginRound` 里生成。

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | 空闲降帧把加载/切场景的大 delta 算成空闲，曲库开场动画可能一上来就降帧 | `Assets/Game/Runtime/OpenSekai/App/Bootstrap/MenuIdleFramerate.cs:56`（累加）、`:27`（`Attach` 由 `App/Bootstrap/LibraryEntryPoint.cs:76` 在 `Start` 中调用） | 高刷屏（`ActiveTargetFrameRate > 60`），冷启动或从局内返回曲库后的第一帧。`Attach` 在 `Start` 里执行，紧随其后的第一次 `Update` 读到的 `Time.unscaledDeltaTime` 包含整段场景加载/页面构建时间，可能已达 1-3 秒，于是阈值立刻被吃掉。 | 120/144Hz 机型上“首页/曲库入场动画”这一最显眼的观感一上来就锁在 60 FPS；玩家一动就恢复，所以只在每次进出曲库的头几秒可见。属于可复现的体验问题。 | if (unscaledDeltaTime > 0f) / { |
| 2 | 动态舞台分支失败时没有回滚 `NextSekaiBoot` / `PlayHistoryRecorder` 静态槽 | `Assets/Game/Runtime/OpenSekai/App/Playback/PlayService.cs:200`（写槽）、`:203`（Publish）、`:301-315`（finally） | `NextSekaiBoot.Publish(stageBoot)` 之后、`transitionAccepted = true` 之前抛异常（`_surface.ForceFinishTransition()` 或 `EnterNextSekaiEngine()` 内部，含 `LiveEntryCurtain.WhenCovered` → `SceneMa | 与原生分支不对称——原生分支会 `_boot.Restore(previousBoot)`，动态舞台分支既不重置 `NextSekaiBoot`（`bootPublished` 在 `NextSekaiBoot` 路径上永远为 false），也不清 `PlayHistoryRecorder.Current`。后续任何读 `NextSekaiBoot.Peek()` 的路径都会看到一个指向已失败开局 | PlayHistoryRecorder.Current = _playHistory; / NextSekaiBoot.Publish(stageBoot); |
| 3 | `LongFrameLog` 的相机标签字典只增不减 | `Assets/Game/Runtime/OpenSekai/App/Diagnostics/LongFrameLog.cs:71`（`_cameraLabels`）、`:458-467`（`BeginCamera` 按 `Camera` 实例做 key） | 默认开启（`LongFrameLog.cs:77` 缺省值为 1）持续运行；每次切场景都会新建相机（曲库基相机、局内相机、动态舞台相机），而条目只在 `Remove()`（用户手动关掉帧耗时日志）时才 `Clear()`。 | 一次会话里反复进出打歌会累积大量已销毁 `Camera` 的托管包装 + 名字字符串，属于无界（缓慢）增长；已销毁的 Unity 对象作为字典 key 长期持有引用，也掩盖了相机包装对象的回收。 | private static readonly Dictionary<Camera, string> _cameraLabels = new Dictionary<Camera, string>(); / private static void BeginCa |
| 4 | iOS 文档选择/导出没有超时与前台兜底，可能永久挂起调用方 | `Assets/Game/Runtime/OpenSekai/App/Library/Storage/IosDocumentPicker.cs:21-36`；调用方 `Assets/Game/Runtime/OpenSekai/App/Library/Storage/ProfileBackupPic | `NativeFilePicker` 在系统选择器/分享面板被挂起后没有回调（例如用户在分享面板里切到后台、系统回收了选择器进程），而 `TaskCompletionSource` 没有超时。Android 侧对应的 `AndroidDocumentPicker` 有 `RESULT_GRACE_SECONDS`/`COPY_DEADLINE_SECONDS | `await IosDocumentPicker.ExportAsync(...)` 永不返回，备份页停在“导出中”；且 `EnsureIdle()` 会让之后每一次选择都抛“已有文件选择操作正在进行”。iOS 只是 sideload 平台，故定 P3。 | private static Task<string> PickAsync(params string[] types) / { |
| 5 | 程序集边界被放宽：Game 全部 internal 对 `OpenSekai.NextSekai` 可见，并为此把一个方法改成 public | `Assets/Game/Runtime/OpenSekai.Game/AssemblyInfo.cs:10`；`Assets/Game/Runtime/OpenSekai.Game/Data/FreeLiveBootData.cs:67` | 持续存在的结构性问题。 | `[assembly: InternalsVisibleTo("OpenSekai.NextSekai")]` 的注释只说“播放打击音走原局的 note bus 和 cue 回退”，但实际授予的是整个 Game 程序集的 internal 可见性；`ReleaseMaterialAudio` 也从 internal 变 public，等于把“渲染资源所有权转移”这一生命周期操作公开到 Game 的 | [assembly: InternalsVisibleTo("OpenSekai.NextSekai")] / public void ReleaseMaterialAudio() |

### M7 · 设置与时间校准

P2 2 条、P3 5 条。

#### P2-1 点击校准的匹配窗只有 ±125 ms，大音频延迟设备永远采不到样本

- **位置**：`Assets/Game/Runtime/OpenSekai.Core/Simulation/TapCalibration.cs:13`（`MATCH_WINDOW_SECONDS`）、`:62-76`（`TryMatch` 的 >125 ms 直接返回 false）、`Assets/Game/Runtime/OpenSekai/App/UI/TimingPreviewLane.cs:430-451`（`Tap` 只把 `TryMatch` 命中的误差写进 `TapCalibration`）
- **触发条件**：玩家的实际输出延迟 D（或上一次设置残留的 `AudioLatencyMs`）与判定的组合使 `D − AudioLatencyMs − JudgeOffsetMs` 的绝对值超过 125 ms。典型：蓝牙/LE 耳机（`AudioOutputTuning` 自己写明“adds 100 ms or more”）、或把音频延迟设到 150–500 ms 后回到有线设备想重新校准、或先把判定延迟调到 ±150 ms 再校准。
- **影响**：`TimingPreviewPanel` 的“点击误差”永远显示“尚未点击”，“修正音频延迟”按钮永远不可用；而 `TimingCompensation` 允许的音频延迟是 −200…+500 ms，正好覆盖这些采不到的范围。玩家会认为校准功能坏了。
- **证据**：

```csharp
  // TapCalibration.cs:12-13
  /// <summary>Seconds either side of a note that a tap still reaches it: the tap note's Bad window.</summary>
  public const double MATCH_WINDOW_SECONDS = 0.125d;

  // TapCalibration.cs:68-76
  long index = (long)Math.Round(logicTime / interval, MidpointRounding.AwayFromZero);
  if (index < 0) return false;
  double error = logicTime - index * interval;
  if (Math.Abs(error) > MATCH_WINDOW_SECONDS) return false;
  noteIndex = index;
  errorSeconds = error;
  return true;
  ```
  推导：点击轨的敲击 n 在 playback `n*BEAT`，经设备延迟 D 被听到；玩家在那一刻点击时，app 的 playback 已是 `n*BEAT + D`，于是 `Timeline = n*BEAT + D − AudioLatencyMs`、`logic = … − JudgeOffsetMs`，误差 = `D − AudioLatencyMs − JudgeOffsetMs`。D=150 ms、AudioLatencyMs=0 时误差 +150 ms，被 `:71` 直接丢弃（现有 `TapCalibrationTests.TapBetweenNotesOrBeforeTheFirstMatchesNothing` 里 130 ms 的用例就是断言的 false）。参考 `TimingCompensation.cs:9-10` 的 `MIN/MAX_AUDIO_LATENCY_MS` 与 `AudioOutputTuning.cs:22-23` 的蓝牙说明。

- **建议**：校准用的捕获窗不要复用打歌的 Bad 窗；至少取半拍（`BEAT/2 = 0.25 s`，这也是能唯一归属音符的物理上限），命中后仍按 `GradeOf` 上色，只在展示层表达“超出打歌窗口”；同时把“没有采到样本”的原因（超出 ±250 ms / 点在音符外）反馈到 `_measure`，而不是永远显示“尚未点击”。若要支持 >250 ms，需要把点击轨改成可配置的慢节拍或直接测“点击−听到”的时刻差。

#### P2-2 「界面音量 200%」只放开了 clamp，播放仍按 2 倍振幅 `PlayOneShot` 且不走 `AudioSourceGain`

- **位置**：`Assets/Game/Runtime/OpenSekai/App/UI/UiSound.cs:40`（`UI_GAIN = 2f`）、`:50-61`（本次把 `Clamp01` 改成 `Clamp(0, MAX_VOLUME)`）、`:84`（`PlayOneShot(clip, Volume * UI_GAIN)`）；对照 `Assets/Game/Runtime/OpenSekai/App/UI/LibrarySettingsPanel.cs:495-498`（滑杆 0…`AudioSourceGain.MAX_VOLUME`）与 `docs/reference/live-settings.md:61`（“界面音量 0–200%”）
- **触发条件**：任何一次 UI 点击音；把“界面音量”拖到 50% 以上尤其明显。
- **影响**：`AudioSource.volume` 从未设置（默认 1），`PlayOneShot` 的 `volumeScale` 直接等于 `2 × 设置值`：默认 60% 就已经是 1.2 倍振幅，100% 是 2.0，200% 是 4.0。引擎只夹负数、不夹上限（本机 Unity 文档：“Unity automatically clamps negative scales to zero. Note: Scales larger than one might cause clipping.”），所以 50% 以上全部落在 >1.0 的削顶区，听感上几乎不再变响，且与音乐/音效通道（`AudioSourceGain`：200% = 2.0 振幅）相差 2 倍。“界面音量 0–200%”在实现上不成立。
- **证据**：

```csharp
  // UiSound.cs:40
  private const float UI_GAIN = 2f;
  // UiSound.cs:83-84
  _lastPlayed[cue] = now;
  source.PlayOneShot(clip, Volume * UI_GAIN);
  ```
  `grep AudioSourceGain Assets` 的结果里没有任何 `UiSound` 调用（对比 `MenuMusic.cs:101,171`、`LibraryPreview.cs:330`、`SonolusPreviewPlayer.cs:207`、`PackMedia.cs:254` 都改成了 `AudioSourceGain.Apply`）。`UiSound.cs:113-128` 的 `Source()` 也只 `AddComponent<AudioSource>()`，没有挂 filter。

- **建议**：与其它通道统一——`AudioSourceGain.Apply(_source, Volume)` + `PlayOneShot(clip)`（或至少 `PlayOneShot(clip, 1f)` 并把 `UI_GAIN` 并进 `Volume` 的换算里，明确它是不是响度补偿）。若 `UI_GAIN=2` 是有意的响度补偿，应在文档中写成“100% ≈ 200% 振幅”并去掉 >100% 的滑杆，否则就是现在的双重放大+削顶。

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | `SceneSekaiRenderer` 的 8 个 renderer feature 被整体摘除，测试改为直接加载 feature 资产 | `Assets/Graphics/Rendering/SceneSekaiRenderer.asset:27-28`（`m_RendererFeatures: []`、`m_RendererFeatureMap:` 空）；被摘除的 8 个资产：`OpaqueForward_1`、`OpaqueOut | 任何仍走 `Sekai` shader tag（`SekaiOutline`/`SekaiReflection`/`SekaiTransparentBase`/`SekaiEyelash`）的 3D 角色/舞台/MV 内容。 | 这些 tag 对应的 pass 不再执行（描边、睫毛、反射、透明 base、MusicItem）。同时 `RendererSettingsTests.SceneRendererLoadsEyelashPassAndOutlineCurve` 依旧是直接 `Load("Eyelash_1")` / `Load("SekaiCharacterOutlineFeature_3")`，只验证“资产本身还在 | m_RendererFeatures: [] / m_RendererFeatureMap: |
| 2 | 局内首次使用 >100% 音量时向播放池对象 `AddComponent<AudioSourceGain>` | `Assets/Game/Runtime/OpenSekai.Game/Audio/AudioSourceGain.cs:36-50`（`SetBoost` 的 `AddComponent`）、`Platform/CriWare/CriAtomShim.cs:736`（`Play` 里首次 `Set | 玩家把音效/音乐音量调到 >100% 后开一局，局内第一次播放任意非 NoteBus（cut-in、UI SE、BGM 以外）的 CriAtom 音效。 | `AudioSourceGain` 是在**局内、播放池对象上**懒加的，属于 GC 关闭窗口内的托管分配（每个池对象一次，数量有界）；且一旦加上就随池对象常驻，之后所有复用该对象的音源都要在音频线程回调一次托管 `OnAudioFilterRead`（boost==1 时只读一次 volatile 后返回，但调用本身仍在）。不致命，但违反“局内不加分配”的纪律，且给音频线程留了永久的托管入口。 | if (target.TryGetComponent(out AudioSourceGain gain)) / { |
| 3 | `FramerateUtilityTests` 只恢复 `targetFrameRate`，把静态 `ActiveTargetFrameRate` 泄漏给后续用例 | `Assets/Tests/EditMode/Settings/FramerateUtilityTests.cs:14-26`（`SetUp/TearDown`）、`:55-63`（`SetFrameRate(120)` 后不再复位） | 跑完全套 EditMode（非仅本类）时，后续依赖“跟随屏幕/默认 60”的用例（以及 `MenuIdleFramerate` 相关断言）会看到 `ActiveTargetFrameRate == 120`。 | 与 AGENTS 明确提醒的“PlayMode/静态状态残留会让不相干 EditMode 用例失败”同类；这是本次新增的静态状态（`FramerateUtility.cs:25`）却没有对应的测试隔离。单跑本类不会暴露，CI 全量跑才会偶发。 | [TearDown] / public void TearDown() |
| 4 | iOS 原生查询每次调用都 `strdup`，托管侧声明成 `string` 且从不释放 | `Assets/Plugins/iOS/OpenSekaiWebView.mm:1189-1193`、`Assets/Plugins/iOS/OpenSekaiAudio.mm:63-65`；消费方 `Assets/Game/Runtime/OpenSekai/App/UI/ServerChartD | iOS 上必然发生——`ServerChartDownloads.Start()` 的 `while(true) { Poll(); yield return WaitForSecondsRealtime(1f); }` 每秒调一次 `_OpenSekaiWebView_Query()`，与新增的 `strdup` 一一对应。 | `DllImport` 对**返回值**的 `string`（默认 Ansi/LPStr）只做指针到托管字符串的拷贝，不会 `free`；IL2CPP 同样只 `String::New`。因此每秒泄漏一小块本机堆（无记录时约 3 B + 分配头，有 N 条下载记录时约 200·N B）。量小但确定、无上限，且这条路径在局内（GC 已关闭、每秒仍在跑）也在泄漏。 | extern "C" char *_OpenSekaiWebView_Query(void) { / NSString *json = [[OpenSekaiDownloadManager sharedManager] queryJson]; |
| 5 | `CriAtomAudioRuntime.SetVolume(id, v)` 变成“按新音量重算 boost”并丢掉 `VolumeScale` | `Assets/Game/Runtime/OpenSekai.Game/Platform/CriWare/CriAtomShim.cs:1132-1150` | 目前全仓无调用点（`grep SetVolume` 只剩定义），属死代码；一旦接上（淡入淡出/暂停恢复）就会生效。 | `Play` 写入的是 `_volume * clips[i].VolumeScale / boost`，而 `SetVolume` 写入 `_volume / boost`，多波形 cue 的层音量在第一次 `SetVolume` 后丢失；同时 boost 由新音量重算，若对象上已有别的并发音源（同一 GameObject 多 AudioSource），会互相改 boost。 | float boost = AudioSourceGain.SetBoost(state.GameObject, _volume); / for (int i = 0; i < state.Sources.Length; i++) |

### M8 · 平台插件与发布

P2 4 条、P3 7 条。

#### P2-1 iOS：浏览器关闭后 `next/chart` 下载永远拿不到落盘位置，WKDownload 与 WKWebView 被永久持有

- **位置**：`Assets/Plugins/iOS/OpenSekaiWebView.mm:461`（defer 分支）、`:464`（pendingDestinationBlock 抓 weakSelf）、`:342-362`（finishMetadataForTask）、`:865-880`（detachWebView）
- **触发条件**：在 `opensekai.com/next/chart?id=…` 页面点下载（`awaitingMetadata=YES`），在 `evaluateJavaScript` 的标签脚本回调返回之前关掉浏览器（`onCloseTapped`/`onBackTapped` → `closeBrowser`）。此时 UIViewController 被 dismiss 并释放，而 `task.controller` 与 `pendingDestinationBlock` 里捕获的都是 weak。
- **影响**：落盘用的 `completionHandler`（WebKit 正在等的那一个）**永远不会被调用**——`finishMetadataForTask` 里取出 `pendingBlock` 后，对已释放的 weakSelf 发消息，整个 block 空转。(a) WKDownload 停在「等待决定落盘位置」，既不完成也不失败，没有超时兜底；(b) `_activeById`/`_activeByDownload` 两条强引用链都不释放，`task.retainedWebView` 让 WKWebView（连同 WebContent 进程）活到应用退出；(c) NSUserDefaults 里这条记录长期是 pending，C# 每秒把「曲包下载中 0 KiB」推到状态栏（`ServerChartDownloads.cs:177-178`），重启应用才变成「下载已中断」。
- **证据**：

```objc
// OpenSekaiWebView.mm:461-477
        if (task.awaitingMetadata) {
            defer = YES;
            __weak typeof(self) weakSelf = self;
            task.pendingDestinationBlock = ^{
                [weakSelf completeDestinationForTask:task
                                            response:response
                                   suggestedFilename:suggestedFilename
                                   completionHandler:completionHandler];
            };
        }
```

```objc
// OpenSekaiWebView.mm:342-361  pendingBlock 只有「被调用」这一条路径，没有「控制器没了」的分支
    void (^pendingBlock)(void) = nil;
    @synchronized (self) {
        if (!task.awaitingMetadata) return;
        task.awaitingMetadata = NO;
        ...
        pendingBlock = task.pendingDestinationBlock;
        task.pendingDestinationBlock = nil;
    }
    if (pendingBlock) {
        pendingBlock();
    }
```

- **建议**：`pendingDestinationBlock` 里判断 weakSelf 为空时直接 `completionHandler(nil)`（让 WebKit 走失败路径、`didFailWithError` 收尾）；或在 `detachWebView`/`closeBrowser` 里对 `hasActiveDownloadsForWebView` 的每个任务主动 `cancelId:`；再加一个「开始后 N 秒仍未落盘就 failTask」的兜底。`completionHandler` 要在 `@synchronized` 之外调用，与现有 `completeDestinationForTask` 的写法保持一致。

#### P2-2 iOS：曲包落在 `Documents/Downloads`，不进「排除备份」，导入失败时留下最大 2 GiB 的文件

- **位置**：`Assets/Plugins/iOS/OpenSekaiWebView.mm:132-137`（选 Documents）、`:389-408`（建目录后直接落盘）、`:383-387`（唯一的 2 GiB 关卡）；清理只发生在成功分支 `Assets/Game/Runtime/OpenSekai/App/UI/ServerChartDownloads.cs:198`
- **触发条件**：任何一次下载成功但导入失败（磁盘不足、zip 损坏、曲库写入被拒、`ImportDownloadedZipAsync` 抛异常），或用户在导入开始前杀掉进程；以及任何一个开了 iCloud 备份的用户下载过曲包。
- **影响**：`NSDocumentDirectory/Downloads` 参与 iCloud/iTunes 备份，代码里没有 `NSURLIsExcludedFromBackupKey`（全仓 grep 无此 key），也没放 `NSTemporaryDirectory()`/`Library/Caches`。一个 90 MB 曲包会整份进备份配额；导入失败时文件不删，`_attempted` 又把它锁住不重试（`ServerChartDownloads.cs:160-171`），于是每次失败净增最多 2 GiB 常驻占用，只能靠重装应用回收。另外 `kMaxDownloadBytes` 只看 `response.expectedContentLength`，服务器不给 Content-Length（-1）时这道关直接失效，C# 侧的 `bytes > MAX_TOTAL_BYTES` 只能在已经写完之后才发现。
- **证据**：

```objc
// OpenSekaiWebView.mm:132-137
NSString *DownloadsDirectory(void) {
    NSArray<NSString *> *paths = NSSearchPathForDirectoriesInDomains(NSDocumentDirectory, NSUserDomainMask, YES);
    NSString *documents = paths.firstObject;
    if (documents.length == 0) return nil;
    return [documents stringByAppendingPathComponent:@"Downloads"];
}
```

```objc
// OpenSekaiWebView.mm:383-387  唯一的体积关卡，只看服务器声明的长度
    if (response.expectedContentLength > kMaxDownloadBytes) {
        [self failTask:task reason:@"曲包下载超过 2 GiB，已取消。"];
        completionHandler(nil);
        return;
    }
```

```csharp
// ServerChartDownloads.cs:195-204  只有成功才删文件；失败既不 ack 也不删
                NativeAcknowledge(id);
                Imported?.Invoke();
                Report("曲包已自动导入曲库");
                try { File.Delete(path); } catch (IOException e) { Debug.LogWarning(e.Message); }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ServerChartDownloads] " + e);
```

- **建议**：下载目录改到 `NSTemporaryDirectory()` 或 `Library/Caches`（注意同步调整 `ServerChartDownloads.cs:186-188` 的路径白名单，否则导入会被「曲包文件位于应用下载目录之外」挡掉），或建目录后打上 `NSURLIsExcludedFromBackupKey`；`ImportAsync` 的 catch 里补 `NativeCancel(id)` + `File.Delete(path)`；落盘后用实际文件大小复核 2 GiB。
- **第二视角（M8-B）**：`Documents` 在 iOS 上默认进入 iCloud/iTunes 备份，Apple 的 Data Storage Guidelines 要求"可重新下载的数据"必须排除备份；这里的曲包恰恰是可重新下载的，单个最大 2 GiB。第二条更实际：导入失败后 C# 只记一条 warning，**不 acknowledge 记录**，`queryJson` 会因为文件还在而永远报 status=8

#### P2-3 iOS 导出会把 Android 的 AssetBundle 换成 iOS 变体，而 Android 构建既不重建也不校验平台

- **位置**：`Assets/Game/Editor/CliBuild.cs:44`、`Assets/Game/Editor/OpenSekaiAssetBundleBuildPipeline.cs:107`、`Assets/Game/Editor/AssetBundlePreBuildStep.cs:53`
- **触发条件**：同一份工作区里先给 iOS 出包（本地跑 `PerformIosBuild`，或照 `docs/operations/ios-build.md` 手工导出），随后用 `CliBuild.PerformBuild` 或 `unity command build run` 出 Android 包，中间不点编辑器的 Build 按钮（该按钮由 `BuildPlayerWindow.RegisterBuildPlayerHandler` 接管才会重建 bundle）。
- **影响**：`BuildForTarget(iOS)` 用 `BuildPipeline.BuildAssetBundles(..., BuildTarget.iOS)` 把 Metal 变体的 `shader/live`、`shader/particles`、`shader/sandbox` 等写进**同一个** `Assets/StreamingAssets/data`，Android 包会带着这些 bundle 上架：真机表现正是该检查器存在的理由——没有舞台背景、没有打击音效。两条既有护栏都过：
  1. `AssetBundleFreshnessCheck` 只比较源资产时间戳与 `AssetBundleInfo.bytes` 的时间戳，iOS 刚写完的 Info 必然更新；
  2. `AssetBundlePackagingVerifier` 只数 `assets/data/` 下的文件个数，平台混用个数不变。
  且 `Assets/StreamingAssets/data` 在 `.gitignore:117` 里，`git status --porcelain` 也看不出来（release.md 第 22 行要求它是空的）。
- **证据**：

```csharp
// Assets/Game/Editor/CliBuild.cs:44-53
public static void PerformIosBuild()
{
    if (string.IsNullOrEmpty(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.iOS)))
    {
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, IOS_BUNDLE_IDENTIFIER);
    }
    PlayerSettings.iOS.buildNumber = PlayerSettings.Android.bundleVersionCode.ToString();
    OpenSekaiAssetBundleBuildPipeline.BuildForTarget(BuildTarget.iOS, true);
    Build(BuildTarget.iOS, ResolveOutputPath(DEFAULT_IOS_OUTPUT_PATH));
}
// CliBuild.cs:32-37  PerformBuild 没有对应的重建，直接 Build：
string version = PlayerSettings.bundleVersion;
Build(BuildTarget.Android, ResolveOutputPath($"Builds/{version}/OpenSekaiAtlas-v{version}.apk"));
```
```csharp
// Assets/Game/Editor/OpenSekaiAssetBundleBuildPipeline.cs:84-86, 107
string tempOutputPath = GetAbsoluteProjectPath(Path.Combine(TEMP_OUTPUT_RELATIVE_PATH, target.ToString()));  // 按平台分目录
...
PublishPackagedData(staged, streamingDataPath, backup, AssetDatabase.Refresh);  // 但只有这一个发布目标
```
```csharp
// Assets/Game/Editor/OpenSekaiAssetBundleBuildPipeline.cs:356-368  脚本化构建只警告，不重建
internal sealed class OpenSekaiAssetBundleBuildPreprocessor : IPreprocessBuildWithReport
{
    public int callbackOrder => -1000;
    public void OnPreprocessBuild(BuildReport report)
    {
        if (!OpenSekaiAssetBundleBuildPipeline.HasPackagedAssetBundleInfo())
        {
            Debug.LogWarning("... Use Unity's Build button or ... before scripted builds.");
        }
    }
}
```

- **建议**：在 `AssetBundleInfo` 里写入构建平台（现在没有），preprocess 校验目标平台是否一致并在不一致时报错；或让 `PerformBuild` 像 `PerformIosBuild` 一样先 `BuildForTarget(BuildTarget.Android, true)`。注释里"Android 之后要重建"的提醒只写在 xml doc 上，构建时没有任何强制。

#### P2-4 签名重排后整个包的 ZIP 对齐没有任何校验，`release.md` 还把“apksigner 顺带对齐”写成了事实

- **位置**：`Assets/Game/Editor/ApkJarSignatureOrder.cs:100`、`Assets/Game/Editor/ReleaseSigningPostBuildStep.cs:86`
- **触发条件**：每次 release 构建都会走这条路。`MoveSignatureEntriesFirst` 把每个条目按"清单→SF→RSA→其余原序"重新拼接，**每个条目的 local header 都被写到新偏移**。原本 AGP 写包时对 `resources.arsc`（4 字节）和 `lib/arm64-v8a/*.so`（extractNativeLibs=false 时按 4K/16K 页）做的对齐，随这次搬移全部失效；只有 `apksigner sign` 恰好会重新对齐并重写 local extra 字段时，APK 才恢复对齐。
- **影响**：如果 apksigner 不重做对齐（或未来 build-tools 改了默认行为），发布包就是未对齐的：16 KB 页设备上 `libil2cpp.so`/`libunity.so` 无法直接从 APK 映射，只能退化到解压到临时目录（启动更慢、更占空间），`zipalign -c -P 16` 也通不过。仓库里对 1.1.x 的发布检查清单完全**没有** zipalign 项（`docs/operations/release.md:99-103` 只有 apksigner/jarsigner/aapt2/字节数），代码里也只校验签名方案，不校验对齐。
- **证据**：

```csharp
// Assets/Game/Editor/ApkJarSignatureOrder.cs:100-104
for (int i = 0; i < ordered.Count; i++)
{
    newOffsets[i] = destination.Position;
    CopyLocalRecord(source, destination, ordered[i], buffer);   // 逐条重写，偏移全部改变
}
```
```csharp
// Assets/Game/Editor/ReleaseSigningPostBuildStep.cs:86-96
string verify = Run(java, null, "-jar", apksigner, "verify", "-v", "--min-sdk-version", "23", signed);
if (!verify.Contains("Verified using v1 scheme (JAR signing): true")
    || !verify.Contains("Verified using v2 scheme (APK Signature Scheme v2): true"))
{
    throw new BuildFailedException("[ReleaseSigning] re-signed APK lacks a v1 or v2 signature:\n" + verify);
}

if (!ApkJarSignatureOrder.SignatureEntriesFirst(signed))
{
    throw new BuildFailedException("[ReleaseSigning] apksigner moved the v1 signature entries away from the front.");
}
```
（`docs/operations/release.md:74` 明写"apksigner 顺带做 16 KB 对齐"，但这是对第三方工具行为的假设，构建里没有断言，测试也没有。）

- **建议**：在 `ReleaseSigningPostBuildStep` 末尾加一次对齐自检（直接读 zip 校验 `lib/**/*.so` 与 `resources.arsc` 的 data offset 是否 4K/16K 对齐，或用 SDK 里的 `zipalign -c -P 16 4`），失败就让构建失败；release.md 的检查清单补一条。
- **汇总裁定**：分级统一为 P2（缺校验 + 文档写错）。M8-A 用 Node 解析了 1.0.0/1.1.3 的真实出货 APK：`META-INF/MANIFEST.MF` 在 offset 0、无空洞、Signing Block 完整，`.so` 全是 deflate 且 `extractNativeLibs=true`，所以当前**没有可见回归**；风险在于下次有人改成不压缩 `.so` 或依赖 16 KB 页对齐时会静默出错。
- **第二视角（M8-B）**：如果 apksigner 不重做对齐（或未来 build-tools 改了默认行为），发布包就是未对齐的：16 KB 页设备上 `libil2cpp.so`/`libunity.so` 无法直接从 APK 映射，只能退化到解压到临时目录（启动更慢、更占空间），`zipalign -c -P 16` 也通不过。仓库里对 1.1.x 的发布检查清单完全**没有** zipalign 项（`docs/o

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | post-build 步骤对非 `.apk` 产物完全静默 | `Assets/Game/Editor/ReleaseSigningPostBuildStep.cs:37` | `PlayerSettings.Android.buildAppBundle` 打开（输出 `.aab`）、或 `buildApkPerCpuArchitecture` 打开（输出是目录）、或输出文件还没落盘。 | v1 挪到包首是"Android 17 上的用户被安装器拦下"这个真实问题的修复。这些分支下修复**不会执行**，而构建仍然是绿色的、日志里一个字都没有，只有 release.md 的手工检查项能发现（而且检查项写的是"第一个条目是 META-INF/MANIFEST.MF"，很容易跳过）。当前 `AndroidTargetArchitectures: 2`（仅 ARM64）所以不会触发，等于给未 | if (report == null ｜｜ report.summary.platform != BuildTarget.Android / ｜｜ !PlayerSettings.Android.useCustomKeystore) |
| 2 | `Apply` 的 finally 会顶替原始异常，产物用非原子覆盖写 | `Assets/Game/Editor/ReleaseSigningPostBuildStep.cs:98`、`:101` | apksigner 失败/keystore 缺失（前面已抛 `BuildFailedException`），随后 `Directory.Delete(workDirectory, true)` 在 Windows 上因 java 句柄未释放或目录被占再抛一次；或 `File.Copy` 中途失败（磁盘满、进程被杀）。 | 前者让日志里只剩一个 IO 错误，真正的失败原因（apksigner 的 stderr）被覆盖，发版时排障成本陡增；后者会在发布路径上留下半截 APK，而此刻所有自检都已通过。 | File.Copy(signed, apkPath, true); / Debug.Log("[ReleaseSigning] moved the v1 signature to the front and signed v2 again: " + apkPa |
| 3 | 签名正确性测试只做到“字符串对得上” | `Assets/Tests/EditMode/Structure/ReleaseSigningGradleStepTests.cs:28`、`Assets/Tests/EditMode/Structure/ApkJarSignatureOrderTests.cs:45` | 读测试即可，不是运行时条件。 | `ApkJarSignatureOrderTests` 本身是扎实的（解压后逐条比对字节与 `CompressedLength`、数据描述符用例、无 v1 时抛异常），但它**没有任何对齐断言**（`zipalign`/数据 offset），也没有覆盖 ZIP 注释与"已经是正确顺序"的幂等；`ReleaseSigningGradleStepTests` 全部是对手写样本 `LAUNCHER` 的 | if (Regex.IsMatch(gradle, @"^\s*enableV1Signing\b", RegexOptions.Multiline)) / { |
| 4 | `issue_timeouts.py` 可能在没提醒过的情况下直接关闭，且无 403/次级限流重试 | `Tools/issues/issue_timeouts.py:86-96`（`urlopen` 一次失败即抛，整轮 sweep 中断）、`:161-165`（`close()` 先评论、再打标、再关闭） | 仓库活跃期一次 sweep 要发十几个「评论+打标+关闭」（`labeled_at`/`sent_stages` 对每条 open issue 还要额外 2 次分页 GET），GitHub 次级限流会返回 403；或关闭时 PATCH 恰好失败。 | 403 会让当天剩下的 issue 全部不处理（workflow 报红，可重跑，不产生错误状态）；而「评论成功、PATCH 失败」这一种组合，第二天会重新进入 close 分支（close 分支只看上一阶段的时间戳，不看自己是否已经评论过），同一个 issue 上会出现多条一模一样的「21 天没有收到验证结果」评论。 | request = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode()) / ... |
| 5 | `PerformIosBuild` 会写脏仓库内的 `ProjectSettings.asset` | `Assets/Game/Editor/CliBuild.cs:46` | 任何一次 `PerformIosBuild`（本地或 CI）。 | `SetApplicationIdentifier` 与 `PlayerSettings.iOS.buildNumber` 会落盘到 `ProjectSettings.asset`，而 `docs/operations/release.md:22` 要求出包前 `git status --porcelain` 为空；本地先出 ipa 再出 APK 时，这条纪律检查要么被误判、要么被顺手 `git  | if (string.IsNullOrEmpty(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.iOS))) / { |
| 6 | `WKDownload` 生命周期三处边角：块复用、`cancel:nil`、丢弃 completionHandler | `Assets/Plugins/iOS/OpenSekaiWebView.mm:464`、`:610`、`:624` | ①`/next/chart` 页面的下载在 JS 元数据回调之前就失败（`didFailWithError`）；②用户在 `awaitingMetadata` 窗口内取消（当前只有"超过 2 GiB"会走到）；③同一处 `[activeDownload cancel:nil]`。 | ①`failTask` 不清 `pendingDestinationBlock`，随后 `finishMetadataForTask` 会把**已经执行过**的块再取出来调一次，导致 `decideDestinationUsingResponse` 的 completionHandler 在下载已结束后被调用；②③WebKit 要求 destination/cancel 的 completionH | if (task.awaitingMetadata) { / defer = YES; |
| 7 | iOS 音频只查询 `AVAudioSession` 从不设类别；查询失败时日志把“没查到”写成“原生 48 kHz” | `Assets/Plugins/iOS/OpenSekaiAudio.mm:34-66`（全文只有读，无 `setCategory`/`setActive`/`setPreferredSampleRate`）；调用点 `Assets/Game/Runtime/OpenSekai.Game/Platf | iOS 上把响铃/静音拨片打到静音档；或设备真实输出率不是 48 kHz。 | (a) 全仓没有任何 AVAudioSession 类别设置，iOS 端沿用 Unity 播放器默认（Ambient/SoloAmbient 系），**拨到静音档整局没有声音**，对音游是可复现的体验缺陷；会话也没有明确的「可混音/可后台」策略，与 Unity 自身音频引擎的会话激活之间没有协调点。(b) 这个查询在 BeforeSceneLoad 执行，会话很可能尚未激活，`session.sa | AVAudioSession *session = [AVAudioSession sharedInstance]; / double rate = session.sampleRate; |

### M9 · 工具、fixture 与资源包导入（M9 + M11）

P2 0 条、P3 7 条。

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | `-ResultTiming` 对没有延迟统计页的样例也生成 timing 截图，得到重复的总评页 | `Tools/capture-screens.ps1:268-272`；`Assets/Game/Editor/OpenSekai/Screenshots/ScreenshotDriver.cs:399-405`；`Assets/Game/Runtime/OpenSekai/App/UI/Resul | `pwsh -File Tools/capture-screens.ps1 -Result auto -ResultTiming`，或 `-Result loaderror -ResultTiming`（`-Result` 全量样例时必然触发）。 | `ResultPage` 只有在 `result.HasScore && !result.IsAuto` 时才有第二页；`ShowPage(TIMING_PAGE, false)` 会把页码夹回总评页，因此 `result-auto-timing.png`/`result-loaderror-timing.png` 实际拍到的是总评页，但文件名和 `docs/operations/screensh | if ($ResultTiming) { / $timing = $presets[$name].Clone() |
| 2 | iOS 资源包导入的临时副本从不删除 | `Assets/Game/Runtime/OpenSekai/App/UI/Packs/PackImport.cs:84-97`；`Assets/Game/Runtime/OpenSekai/App/Library/Storage/IosDocumentPicker.cs:8` | iOS sideload 构建里每次导入资源包，`NativeFilePicker.PickFile` 返回的是一份副本；`RunPickedImport` 的 `finally` 调用 `PackImport.DiscardPicked(path)`。 | `DiscardPicked` 的整个实现包在 `#if UNITY_ANDROID && !UNITY_EDITOR` 内，iOS 分支是空操作；每导入一个包就在应用容器里留下一个 ZIP 副本。对比同类的曲包导入 `LibraryImport.cs:52-72` 在 Android/iOS 都会 `File.Delete(path)`。 | internal static void DiscardPicked(string path) / { |
| 3 | iOS 选择器抛异常时不走 `onError`，与 `PickZip` 的契约不一致 | `Assets/Game/Runtime/OpenSekai/App/UI/Packs/PackImport.cs:17-18`、`48-53` | iOS 上 `NativeFilePicker.PickFile` 同步抛异常（插件未初始化、类型不受支持等）。 | Android 分支会 `onError(e)` → `PackScreen` 显示 `DescribeImport(e)`；iOS 分支只 `onPicked(null)`，页面把它当“取消”，既不记录原因也不显示错误。`PackImport` 的类注释明确写“a picker that fails reports the exception through `onError`”，两侧行为不一致 | catch (Exception e) / { |
| 4 | 截图脚本临时切换选谱器视图后，恢复写在正常路径而非 `finally` | `Assets/Game/Editor/OpenSekai/Screenshots/ScreenshotDriver.More.cs:119-128` | `-MorePage` 截图在 `picker.SetViewMode(LibraryViewMode.Grid)` 之后、恢复 `savedView` 之前抛异常（`Capture` 失败、`SetViewMode`/渲染异常、按 Esc 中断）。 | `SetViewMode(Grid)` 已经通过 `LibraryPresenter.WritePreference` 写了 `PlayerPrefs` 并 `Save()`；异常跳过 126-127 行的恢复，开发机上玩家自己的 `picker.view` 被永久改成 Grid。下一张截图/下一次打开选谱器都会受影响。 | string savedView = PlayerPrefs.GetString("picker.view", null); / ILibraryBrowseHost picker = screen.Picker; |
| 5 | `verify-structure.ps1` 的忽略文件链接检查在 git 不可用时静默跳过 | `Tools/verify-structure.ps1:136-151`、`337-339` | CI/构建机 PATH 中没有 `git`（最小镜像、tarball 解压的源码）；或者链接目标只被开发者机器的 `core.excludesFile`/`.git/info/exclude` 忽略（仓库内 `.gitignore` 并未忽略）。 | 前一种情况检查完全跳过、脚本仍因末尾 `exit 0` 成功，新增的保证在 CI 上变成“看似有、实际没有”；后一种情况开发者本地报错而 CI 通过（或反之），与注释声称的“missing from every other checkout”不一致。末尾 `exit 0` 还掩盖了 `git check-ignore` 的真实失败（128，例如 dubious ownership/非仓库），只留下 | if ($linkedFiles.Count -gt 0 -and (Get-Command git -ErrorAction SilentlyContinue)) { / ... |
| 6 | `BrandIconExporter` 在非 Android 活动目标下静默跳过 Android 自适应图标 | `Assets/Game/Editor/OpenSekai/BrandIconExporter.cs:109-121` | 在 Windows 编辑器（Android 模块已安装）里以默认 Standalone 为活动目标运行品牌图标导出菜单；`UNITY_ANDROID` 未定义，整段 Android 图标写入被编译掉。 | 菜单仍然成功返回，但 `PlayerSettings.SetPlatformIcons(Android, ...)` 不再执行；Android 自适应图标保持旧图/空值。注释要求“run this menu with Android as the active target”，但代码没有检查/报错，操作者很容易在 Standalone 下导出并以为已更新。iOS 构建镜像没有 Android 模块 | PlatformIcon[] adaptive = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Adaptive); / ... |
| 7 | 删掉 revision 使用方后，`SongPackageSource` 的 revision API 成为孤儿 | `Assets/Game/Runtime/OpenSekai/Infrastructure/Packages/SongPackageSource.cs:51`（`WithRevision`）、`:59`（`ReadRevision`）；本区间 `SongPackageManager.cs` 删了 4 | 任何人按 API 猜测“包还有 revision 语义”。 | 全仓只剩定义、无调用；下次读这段代码会以为仍有版本校验，实际包安装已不再看 revision。属于死代码，不影响运行。 | internal SongPackageSource WithRevision(int revision) / internal static int ReadRevision(SongPackage package) |

### M10 · 文档与仓库治理

P2 3 条、P3 8 条。

#### P2-1 文档仍称 Next SEKAI 引擎不支持练习、段位、特殊模式，且动态舞台成绩不计 Rank

- **位置**：`docs/guides/server-chart-downloads.md:13`、`docs/architecture/native-next-rush.md:174`、`docs/operations/testing.md:136`；对照 `docs/plans/next-sekai-stage-engine.md:113,115,280`
- **触发条件**：玩家在 Next SEKAI 官方服打开一张带动态舞台的谱面，或开发者按文档判断该引擎的能力边界。
- **影响**：用户被明确告知“不支持练习、段位和特殊模式”“成绩不计入 Rank”，而实际 1.1.0 起成绩计入历史/Best 30，HEAD 刚接入练习/区间、段位、无变速、死亡、完美模式。这会让人放弃已可用的功能，也会让后续维护者按错误边界做回归。
- **证据**：

```text
  docs/guides/server-chart-downloads.md:13
  ……带动态舞台的谱面由单独的 Next SEKAI 引擎游玩，可以自动演奏和手动游玩，暂不支持练习、段位和特殊模式，成绩不计入 Rank。
  docs/architecture/native-next-rush.md:174
  ……与动态舞台谱面走同一路径：成绩照常记录，暂不支持练习、段位、无变速、死亡和完美模式。
  docs/plans/next-sekai-stage-engine.md:113
  - 动态舞台（及上一条的回退谱面）已接入练习（含区间试听/挑段、进度条拖动及四象限调速与判定/流速跟随）、段位（含自定义扣血、归零判定、禁暂停、变速段位与跨场景衔接）、无变速、死亡和完美模式。
  docs/plans/next-sekai-stage-engine.md:280
  3. **Rank**：原定 S5 前一律不可上 Rank。**2026-12-05 取消这条限制**：动态舞台的成绩和普通谱面一样记录、计分
  ```
  ```csharp
  // Assets/Game/Runtime/OpenSekai/App/Playback/PlayService.cs:427-433（HEAD）
  Practice = request.Practice,
  DanSong = request.DanSong,
  ConstantScroll = request.ConstantScroll,
  Death = request.Death,
  Perfect = request.Perfect,
  ```
  ```csharp
  // Assets/Tests/EditMode/App/PlayServiceDependencyTests.cs:446,494,559（HEAD 新增）
  public async System.Threading.Tasks.Task DynamicStageChartsSupportConstantScrollAndPerfect() { ... }
  public async System.Threading.Tasks.Task DynamicStageChartsSupportPracticeAndPickAndRejectOutOfRange() { ... }
  public async System.Threading.Tasks.Task DynamicStageChartsAttachDanSong() { ... }
  ```

- **建议**：把上述三处“暂不支持……”改成“已支持”，把“成绩不计入 Rank”删掉；`testing.md:136` 的 `PlayServiceDependencyTests` 描述同步为“练习/段位/特殊模式可开局”，并补一句“关闭开关时仍拒绝”。

#### P2-2 README/用户指南仍称动态舞台与非零音符高度会“提示原因”，实际默认交给新引擎游玩

- **位置**：`README.md:27`、`docs/guides/server-chart-downloads.md:13`；对照 `Assets/Game/Runtime/OpenSekai/App/Playback/NextSekaiEngineSwitch.cs:13,16,22`、`PlayService.cs:349-360`、`Assets/Game/Runtime/OpenSekai.Core/Charts/NextRushChartLoader.cs:410-412`
- **触发条件**：任一含 `Stage` / `CameraChange` 的动态舞台谱面，或含非零 `elevation` 但其余数据合法的 NextRUSH+ 谱面，默认开关（`Enabled = true`）下开局。
- **影响**：这是 README 的卖点段落和用户指南的核心“兼容范围”说明。实际行为是直接开局，不是提示原因；玩家会以为游戏不支持这些谱面。
- **证据**：

```text
  README.md:27
  ……遇到动态舞台或非零音符高度时，游戏会提示原因。
  docs/guides/server-chart-downloads.md:13
  ……遇到非零音符高度等暂不支持的内容时，详情页会显示具体原因。
  ```
  ```csharp
  // Assets/Game/Runtime/OpenSekai/App/Playback/PlayService.cs:349-360
  if (NextSekaiEngineSwitch.Plays(report)) return (entry, null, hash, LoadStageLevel(entry, temporary));
  ...
  catch (Exception exception) when (exception is not OperationCanceledException && NextSekaiEngineSwitch.TakesRefused(report))
  {
      Debug.Log("[PlayService] The original engine refused the chart, so the Next SEKAI engine plays it: " ...);
      return (entry, null, hash, LoadStageLevel(entry, temporary));
  }
  // Assets/Game/Runtime/OpenSekai/App/Playback/NextSekaiEngineSwitch.cs:13,22
  public static bool Enabled { get; set; } = true;
  public static bool TakesRefused(NextRushCompatibilityReport report) => Enabled && report.IsUpstreamPlayable;
  ```

- **建议**：README 改为“动态舞台和音符高度由 Next SEKAI 引擎处理”；指南把“显示具体原因”限定为“开关关闭，或兼容预检报告无效数据/未知实体时”。

#### P2-3 `AGENTS.md` 的程序集表与构建场景表漏了 `OpenSekai.NextSekai` 与 `NextSekaiLive`

- **位置**：`AGENTS.md:9`（场景）、`AGENTS.md:48`（依赖方向）、`AGENTS.md:50-55`（程序集表）；对照 `Assets/Game/Runtime/OpenSekai.NextSekai/OpenSekai.NextSekai.asmdef`、`Assets/Game/Runtime/OpenSekai/OpenSekai.App.asmdef`、`Assets/Game/Editor/CliBuild.cs:19-25`、`ProjectSettings/EditorBuildSettings.asset:17-19`、`Tools/verify-structure.ps1:190,231-232`
- **触发条件**：新开发者按 AGENTS.md 建/改构建场景清单，或往“Game 层”加动态舞台代码。
- **影响**：`CliBuild.PerformBuild` 要求 4 个场景，缺 `NextSekaiLive` 会直接抛 `Missing build scenes`；而现有文档只说 3 个场景。程序集表没有 `OpenSekai.NextSekai`，依赖方向也只写 `App → Game → Core`，但实际是 `App → NextSekai → Game → Core`，且 `Game` 不能反向引用 `NextSekai`。照文档做会编译失败或把动态舞台代码放错程序集。
- **证据**：

```text
  AGENTS.md:9
  - 编辑器里运行：打开 Assets/Game/Scenes/Library.unity 按 Play。构建场景依次是 Library → TransitionBlank → Core。
  AGENTS.md:48
  运行时依赖方向是 OpenSekai.App → OpenSekai.Game → OpenSekai.Core，反向引用会编译失败。
  ```
  ```csharp
  // Assets/Game/Editor/CliBuild.cs:19-25
  private static readonly string[] _scenes =
  {
      "Assets/Game/Scenes/Library.unity",
      "Assets/Game/Scenes/TransitionBlank.unity",
      "Assets/Game/Scenes/Core.unity",
      "Assets/Game/Scenes/NextSekaiLive.unity",
  };
  ...
  if (scenes.Length != _scenes.Length) throw new InvalidOperationException("Missing build scenes: " ...);
  ```
  ```text
  // Tools/verify-structure.ps1:190,231-232
  foreach ($name in @('OpenSekai.Core', 'OpenSekai.Game', 'OpenSekai.NextSekai', 'OpenSekai.App')) ...
  # The dynamic-stage engine shell sits between Game and App (App -> NextSekai -> Game -> Core).
  'OpenSekai.NextSekai' { $target -in @('OpenSekai.App', ...) ... }
  ```

- **建议**：场景行改为四个场景；依赖方向改为 `App → NextSekai → Game → Core`；程序集表加一行 `OpenSekai.NextSekai`（`Runtime/OpenSekai.NextSekai/`，`OpenSekai.NextSekai.*`，动态舞台引擎），并在“改这些之前先读”里加 `next-sekai-stage-engine.md` / `next-sekai-baseline.md`。

其余 P3（证据列是代码原文摘录，可据"位置"复核）：

| # | 问题 | 位置 | 触发条件 | 影响 | 证据（摘录） |
| --- | --- | --- | --- | --- | --- |
| 1 | ADR 0006 的 iOS 修订说“内嵌浏览器不实现、入口隐藏”，实际已有 WKWebView | `docs/decisions/0006-android-only.md:42`；对照 `Assets/Game/Runtime/OpenSekai/App/UI/ServerChartDownloads.cs:52-56,100-108`、`docs/operations/ios-build.md | 按 ADR 判断 iOS 端功能边界，或在 iOS 上打开网页服务器。 | 决策记录与实现/新文档互相矛盾。ADR 说“入口隐藏”，实际 `IsAvailable => true`，iOS 分支调用 `_OpenSekaiWebView_Open`，网页服务器和自动下载导入都可用。维护者可能因此不去测 iOS 网页服务器，或在别处删掉入口。 | docs/decisions/0006-android-only.md:42 / - Android 内嵌浏览器（MiniWebView）在 iOS 上不实现，相关入口隐藏。 |
| 2 | 术语表把规则版本写成 6，当前是 7 | `docs/reference/glossary.md:72`；对照 `Assets/Game/Runtime/OpenSekai.Game/Shared/Playback/PlaySessionContext.cs:22`、`docs/decisions/0004-cumulative-scori | 开发者按术语表判断当前口径版本，或决定是否需要提升 `RULES_VERSION`。 | 同一区间内 ADR 0004 已把版本改成 7，术语表却写 6；改计分/判定规则的人可能按 6 递增，造成版本号与历史记录混淆。 | docs/reference/glossary.md:72 / ｜ 规则版本（RulesVersion） ｜ 计分/判定口径的编号，当前 6 ｜ OpenSekai.Game/Shared/Playback/PlaySessionContext.cs ｜ |
| 3 | 判定设计文档引用已不存在的方法/字段名 | `docs/architecture/judging-design.md:49,320`（`JudgeDueComboPoints`）、`:405`（`SplitMeshBuffer` / `SplitMeshCount`）；对照 `Assets/Game/Runtime/OpenSekai.Gam | 按文档中的“实现位置/职责”表去查条内点结算或长条网格缓冲。 | 文档给出的方法名在源码里不存在（全仓 grep 只有文档命中），排查会从错误入口开始；缓冲区字段实际是 `_meshSettingBuffer`（`_splitMeshCount + 10`），代码里也没有 `SplitMeshCount` 这个成员。 | docs/architecture/judging-design.md:49 / 3 常驻通道 ....................... JudgeDueComboPoints → DriveIndependentNotes → RefreshSusta |
| 4 | 文档里的交叉引用与用例名有 4 处失效 | 1. `docs/operations/testing.md:111` 写 `Live/ScoreGaugeCalculatorTests`，实际是 `Assets/Tests/Core/ScoreGaugeTests.cs:13`（类名也已是 `ScoreGaugeTests`）； | 按测试说明跑对应用例、按文档维护 221、或判断 parked 用例是否还在跳过。 | `ScoreGaugeCalculatorTests` 在 Test Runner 里选不到；`.ulf` 的说明会让人误以为授权文件未忽略；总键数维护会去找一个不存在的 AGENTS 数字。都是小问题，但都属于“下一个人按文档操作会白跑一趟”。 | docs/operations/testing.md:111 / - Live/ScoreGaugeCalculatorTests：S/A/B/C 阈值、gauge 单调与夹紧。 |
| 5 | 新增 6 个宣传 GIF 约 26 MB 未登记进素材来源清单 | `README.md:17,23,29,35,41,47`、`docs/images/promo/*.gif`；对照 `docs/operations/asset-provenance.md:12`（“任何新增素材都必须先在这里登记来源与许可”）与同表 `:38`（只登记了 `docs/images | 访问 GitHub 仓库首页，或用 `audit-asset-provenance.ps1` 复核素材清单。 | 仓库首页/README 一次拉取约 26.1 MiB 的 GIF（3.4–5.7 MB/个），移动端和国内网络体验很差；素材清单没有这批文件的来源/许可记录，与本项目自己的发布前素材审计口径不一致。内容本身抽查过（`servers.gif` 中帧是“示例谱面站”和虚构曲名），没有第三方封面风险。 | README.md:17 <img src="docs/images/promo/ui.gif" width="640" ...> / README.md:23 <img src="docs/images/promo/servers.gif" ...> |
| 6 | 帧预算文档仍把长帧阈值写死 25 ms，与实现的自适应阈值不一致 | `docs/coding-standards/12-ui-frame-budget.md:7`（`LongFrameLog.ResolveThresholdMs`） | 任何人按本文的天真阈值调试首屏卡顿，或据此判断“多少 ms 才算长帧”。 | 120 Hz 机器上实现把阈值降到约 11.25 ms（`min(25, max(10, 帧预算×1.35))`），文档仍说 25 ms；同区间的 `docs/operations/android-logs.md:36` 已改成自适应，两份文档互相矛盾，按帧预算文档做优化会放过一半的长帧。 | 真机门槛：天玑 8100，120 Hz。日志里不短于 25 ms 的帧都算长帧，由 `LongFrameLog` 写出 |
| 7 | 构建文档的“构建场景（按序）”只有 3 个场景，实际是 4 个 | `docs/getting-started/build-and-run.md:22`（对照 `ProjectSettings/EditorBuildSettings.asset:17-19`、`Assets/Game/Editor/CliBuild.cs:19-25`） | 照文档手工构造构建列表或核对出包场景。 | 缺 `Assets/Game/Scenes/NextSekaiLive.unity`：手工按文档排序会编出没有动态舞台场景的包，而 `CliBuild` 强制的 4 个场景与文档不一致。 | ｜ 构建场景（按序） ｜ `Assets/Game/Scenes/Library.unity` → `Assets/Game/Scenes/TransitionBlank.unity` → `Assets/Game/Scenes/Core.unity` ｜ . |
| 8 | 性能交接文档仍在描述已删除的实现 | `docs/operations/ui-performance-handoff.md:415`、`:418` | 接手性能优化或按文档去找这两条优化实现。 | 两处代码在本区间已随 opensekai.com 内置浏览一起删除，文档却把它们写成现状，读文档的人会去 grep 不存在的方法；同类文档（`android-logs.md`）在本区间已同步更新，这一份漏了。 | - 应答 JSON 改在后台线程解析（`OpenSekaiSiteClient.ReadAsync`）。 / - ... 其余在滑入时一帧一步建完（`ServerScreen.FinishStepsAsync`）... |


## 二、复核意见

复核对象是 [review-1](./review-1.md)（本轮审查开始前已写好、只覆盖 Next SEKAI 与 Sonolus/Android 导入共 6 条的报告）。做法：把 review-1 的对应段落**逐字**交给第一阶段审过同一段代码的子代理（大模块只用其中一位，没有新开代理），由他们拿当前 HEAD 的代码判断成立与否，而不是由汇总者转述。

**结果：6 条全部成立，无失效条目。** 其中 3 条需要修正措辞或分级依据（行号、音乐保留的实际后果、上限参数"可直接传入"的说法），1 条的首阶段误判被复核者自己更正，1 条的分级分歧（P1 vs P2）已裁定。

### 复核 1｜零血进入下一首时被重置为 1000（P1）— 成立，P1 维持

复核人：M1-B（第一阶段独立发现同一条，同为 P1）。

- 行号：review-1 写 `:82-84`，实际替换语句在 **83**（82 是 `totalComboCount`、84 是 `rank`），范围包住、指向无误；段位路径只有这一处（`NextSekaiLiveController.cs:378` 取 `_danSong.StartingLife`）。
- 复核补全了 review-1 没写的落点：0 血完成一曲不被改判（`NextSekaiLiveController.cs:1027-1030`）→ `RemainingLife=0` → 下一曲 `startLife=0`（`DanChallengeService.cs:172-174`）→ `SonolusJudgmentTally.cs:83` 换成 1000 → 结束血 > 0 → `SaveDanAttempt`→`Validate`（`DanHistory.cs:105`）抛（`PlayerProfileStore.Dan.cs:153`）→ `Error`（`DanChallengeService.cs:194-198`）→ `LeaveSongAsync` 的 `Error == null` 门闩（`:225`）不成立 → `EndOperation(Error)` 回曲库，**整场挑战中断**。
- 措辞修正："校验拒绝"不是必然——如果第二首也恰好 0 血，`Validate` 会通过，0 血继续传到第三首。不影响成立。
- 建议：行号收到 83，并补上"0 血可连传"与 `LeaveSongAsync` 这个落点。

### 复核 2｜完美模式自动重试时持续累积旧运行时（P2）— 成立，P2 维持

复核人：M2-A（第一阶段同 P2）。这条是三方独立命中：M1-B、M2-A、M2-B。

- 行号：`:953-971` 精确命中 `Retry()`；真正分配在 `:310`/`:368`，GC 守卫在 `:1184`，建议补引。
- 复核补充的量化：每次重试新建的 `SonolusPlayRuntime` 在 5000 实体量级约 4 MB/局，3000 音符谱约 5.5 MB/局，按重试次数累积，真机有 OOM 风险。

### 复核 3｜判定偏移会移动音符画面（P2）— 成立，但 review-1 的定性不够准

复核人：M2-A（第一阶段看到同一段代码，但**误分类**成"画面延迟被丢弃"，并误写"舞台直接用 `_timeline`"；本次复核自己更正）。

- 行号 `:627-635` 命中 `Step`/`StepFrame`：`:629` 扣掉判定偏移，`:635` 的 `logicEngine` 同时供 `:662`/`:665`/`:667` 的绘制与判定使用，`:607` 只有视图层用未偏移的 `_timeline`。正偏移让音符与整块舞台相对音乐和 HUD 晚约 100 ms，判定偏移退化成"舞台对音乐的位移"。
- 与新增里"画面延迟完全没有消费者"（M2 模块 P2 第 1 条）的关系：**这是同一套单时钟架构的两个独立缺陷，不能互相替代**。判定偏移是"过度应用"（也移动了画面），画面延迟是"完全未应用"。根因是解释器边步进边产生舞台四边形，review-1 说的"应拆开绘制与判定时钟"方向正确，但要注明这是架构级改动，不是改一行。

### 复核 4｜Next SEKAI 开局漏设旋转锁和局内音乐音量（P2）— 成立，建议拆成 P2 + P3

复核人：M2-A（第一阶段已发现旋转锁、**漏了音量**——误信启动时的 `SetupVolume` 已覆盖 `LiveVolume`）。

- 行号：`:170-176` 是应补齐 `Lock`/`SetupVolume` 的位置（不是写错的代码）；对照 `BaseLiveController.cs:202-205` 与 `LibraryEntryPoint.cs:47-49`（冷启动 BGM 用 `SystemVolume.Bgm`）。
- 复核意见：旋转锁影响可玩性，维持 P2；局内音乐音量在冷启动直接游玩时才错、且可被后续设置覆盖，建议单独记 P3。

### 复核 5｜保留哈希不符的副本后无法原地补下载（P2）— 成立，P2 维持，不支持 P1

复核人：M5-B。第一阶段 M5-A 把同一问题定为 P1、M5-B 定为 P2，本次由 M5-B 裁定为 P2。

- 行号 `:862-872` 仍精确指向 `CommitPublication`。
- 措辞修正①："服务器换回正确文件就能自愈"不成立——只有服务器**同时改正声明的哈希**才会自愈（索引哈希 = 远端哈希时永远是 Installed）。
- 措辞修正②："保留副本仍可玩"只对谱面基本成立；保留的音乐只校验 12 字节文件头，坏文件会"安装成功但开局失败"。
- 判 P2 的依据（可验证的恢复路径）：曲库删包（`DeleteEntry` 只删目录 + Untrack，**不动** `PlayHistory`/Best30）→ 回服务器页重下（`PreparePublish` 会清掉死索引项），代价是一次重下，不丢成绩、不坏存档、不阻塞其它曲目。若删包入口不存在或会清成绩才够 P1，仓库两者都不成立。

### 复核 6｜Android 资源包在大小校验前会整文件复制（P2）— 成立，P2 维持

复核人：M9-M11（第一阶段同为 P2）。

- 行号 `:37-38` 准确；当前 HEAD 仍是 `*/*` + `Long.MAX_VALUE`，整文件复制进缓存后 `MaterialPackArchive.cs:21-22` 才按 33 MiB 拒绝。
- 措辞修正："可直接传入上限"过于乐观——`pick(..., long limit)` 在 `:123`、`OpenPlayerBackup(..., long maxArchiveBytes)` 在 `:29-31` 已示范，但 `OpenResourcePack` 与 C# `OpenResourcePackAsync` 本身都没有该参数，需要加常量或小改签名。
- 600 秒超时只触发 C# `GiveUp → Abandon`，Java `copy`（`:203-213`）继续读到 EOF；`Abandon` 清空 `pending` 后还能立刻再选，旧复制仍在跑。
- review-1 没提的后果：临时文件滞留到 EOF/进程被杀、并发重复复制、`PackScreen` 销毁时 `onPicked` 因 `this == null` 提前返回导致缓存不清理、大文件占空间可让后续合法包被 `SafeZipExtractor` 误报空间不足、非 ZIP 文件也会被完整复制。
- P1 不成立：复制是 8 KiB 流式缓冲，不崩溃、不损坏存档。

### 复核阶段的整体判断

1. review-1 的 6 条全部成立，没有一条是误报；它的问题在**覆盖**而不在准确度——6 条里有 3 条集中在 Next SEKAI 控制器、1 条在 Core 计分器，其余只碰了 Sonolus 安装和一个 Java 文件。
2. 本轮 26 条 P2 全部是 review-1 没写过的，分布在本轮才被审到的模块：原生判定（M3）、App 界面与结算（M4）、播放流程与诊断（M6）、设置与时间校准（M7）、平台与发布（M8）、文档（M10）。这说明 review-1 的结论不能当成"其余部分没问题"。
3. review-1 第四节"143 项 EditMode、2 项 PlayMode 全部通过"在当前工作区无法复验；而且第一阶段发现本区间删掉了唯一一条真机回放逐判定对齐的用例（`StallReplayTests`，见新增 M3 P2-3），所以"测试全过"不能作为判定语义没有回归的证据。
