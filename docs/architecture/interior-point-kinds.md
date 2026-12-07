# 中间点的四种形态与判定（契约）

状态：已实现。接触窗、按住与宽限、尾键补判的细则见[判定规则设计 · 条内点与条身状态](judging-design.md#64-条内点与条身状态)，本文只讲四种形态和计分口径。

一根长条身上可以出现四种中间点，只有三种判定，特效只看「有没有菱形」。

| # | 名称 | 数据 | 改变条形状 | 显示菱形 | 判定 |
|---|---|---|---|---|---|
| 1 | 自动中间点 | 转换器生成、`IsSkip = true` 的 `LongHoldCombo` | 否 | 否 | **是** |
| 2 | 预设中间点 | 谱面里的 `Connection`（`ConnectionNote`）；`IsSkip` 的是附着点，车道由条身曲线算出 | 是（附着点否） | 是 | **是** |
| 3 | 隐藏中间点 | 谱面里的 `HiddenConnection`（`HiddenConnectionNote`；SUS 的 skip 点也转成它） | 是 | 否 | **否** |
| 4 | 添加中间点 | 谱面里的 `LongHoldCombo`（`IsSkip = false`） | 否 | 是 | **是** |

「改变形状」= 在 `LineNoteList` 里，条身要按它的位置折；1 和 4 只挂在 `NoteList` 上，所以不折。附着点（`IsSkip` 的 `ConnectionNote`，编辑器里的「添加中间点」）虽在 `LineNoteList` 里，条身计算会跳过它，车道由 `RuntimeNoteGeometry.CalcSkipNoteLane` 按前后两个非 skip 节点插值，谱面里写的车道（编辑器存成 0–11）不用。

附着点在规则版本 7 之前被当成隐藏点：不画、不判、不计连击，只有练习模式拖动进度时预览会画出菱形。版本 7 起按编辑器和原作的显示，画出菱形、按预设点判定并计连击。

## 判定规则

1. **三个计分点共用条身接触窗**：自动点、预设点和添加点按同一套条身规则判定（见上方链接）。
2. **同一位置各判一次**：与上游一致，自动点在条头之后、条尾之前的开区间内每个 1/8 小节（240 tick）格点都生成，
   不避让本条自己的连接点、隐藏连接点和添加点。同一根条里两个中间点落在同一时刻（例如预设点和它下面的自动点）
   是两个判定点，`JudgedPoints` 都保留，各判一次、各计一次连击。隐藏连接点下面的自动点照常判定和计分。
3. **两根条同一位置各判一次**：列表是每根条自己的，互不影响。
4. **隐藏点不判、也不掉血**：既不在 `JudgedPoints` 里，过期时也按 `Pass` 收场
   （`ConnectionNote` 的 `IsSkip` 走隐藏分支并在 `Terminate` 时记为 Pass，
   `PublishResult` 不发声）。
5. **计分口径一致**：`LiveUtility.CalculateTotalComboCount` 用同一个谓词
   （`LongNote.IsJudgedInteriorPoint`）计数，隐藏点不占份额，所以一次全 Auto 仍是 1,000,000。

NextRUSH+ 原生 Tick 按[原生谱规则](native-next-rush.md)处理。未绑定到长条的独立连接键使用自身车道的接触窗。所有计分的中间点都按目标时刻前后 ±83.3 ms 的区间判定，不再有「只认过线那一帧」的点（规则版本 6）。

## 装饰条上的点

装饰条（Guide 或谱面标了 `isDecoration` 的条）上的点默认继承装饰，不判、不计分。谱面给点写 `"judgedOnDecoration": true`（`ChartNote.judgedOnDecoration`，缺省不写出）时，预设点和添加点改为真实点，对应上游挂在 Guide 上、没有 `activeHead` 的附着 Tick：

- 不要求条被按住，区间内有手指落在条身当帧的车道范围里即算接触，结算方式与条内点相同（`HoldPointNote.JudgesByBarContact`）。
- 点自己标了 `isDecoration`，或是 `isSkip` 的添加点（`LongHoldCombo`）时，这个字段不起作用；`isSkip` 的连接点（附着点）照常生效。转换器生成的自动点仍是装饰。
- 计入总连击，全 Auto 仍为 1,000,000。装饰条因此要进判定列表（`LongNote.HasBarContactPoints`），自动播放由条自己作答。
- 旧谱面没有这个字段，行为不变。

## 特效规则

有菱形才有特效，没菱形就没有：

- 判定表现仍由 `JudgmentScheduler.OnJudgmentNote` 驱动，`NoteBase.IsSilentMarker` 的点不进表现层（1 因此安静；附着点覆写为 `false`）；
- 2（`ConnectionNote`）和 4（可见的 `LongHoldCombo`）会走 `TapEffectView`：
  `NoteCategory.Connection` 与 `NoteCategory.Combo` 现在都播放 `Connection()` 那个菱形特效；
- 隐藏点的 `PublishResult` 为空，根本到不了表现层。

## 落地位置

| 关注点 | 位置 |
|---|---|
| 什么算要判的中间点 | `LongNote.IsJudgedInteriorPoint` / `LongNote.JudgedPoints` |
| 按条收集（不去重） | `LongNote.BuildJudgedPoints` |
| 条身接触及尾键关联判定 | `HoldPointNote`，由条身更新、输入和尾键结算驱动 |
| 自动播放时的判定 | `LongNote.ConnectionNoteAutoJudgment` |
| 隐藏点的静默 | `HiddenConnectionNote`（`HasJudgment`、`IsVisible` 为假）；自动点的静默看 `NoteBase.IsSilentMarker` |
| 计分口径 | `LiveUtility.CalculateTotalComboCount` |
| 菱形特效 | `TapEffectView.Excute` 的 `Connection` / `Combo` 分支 |
| 自动点的生成（不避让） | JSON：`RuntimeChartConverter.AddComboNote`；SUS：`SusNoteConverter.AddComboNote` |

## 测试

`Assets/Tests/EditMode/Live/InteriorPointJudgingTests.cs`：
三种形态都判、隐藏不判、同位各判一次、两根条各判一次、自动播放只回答判定点；
用 `Tools/fixtures/grid-connections` 经转换器和 `LiveHarness` 固定：隐藏连接点所在格点有自动点且计入总连击，
可见连接点和它下面的自动点各判一次、各计一次连击，总连击等于实际判定点数、全 Auto 为 1,000,000。

`Assets/Tests/EditMode/Live/InteriorPointViewTests.cs`（夹具 `Tools/fixtures/attach-points`）：附着点在正常游玩中生成视图、车道落在条身上、被判定并计入总连击，全 Auto 为 1,000,000；隐藏连接点不生成视图。

`Assets/Tests/EditMode/Live/DecorationBarPointTests.cs`（夹具 `Tools/fixtures/decoration-bar-points`）：装饰条上的真实点。

回归：`AutoplayFrameSkipTests`（DEINOS 整曲丢帧仍 1,000,000）、
`RuntimeChartConverterTests`（本条自己的连接点所在格点也生成自动点，别人的位置同样不避让）、
`AutoplayCompletionTests.BaselineTapHas221JudgedNotes`（真机门禁谱的总键数）、
`SusChartSnapshotTests`（SUS 通道，`Tools/fixtures/sus-p2-6/expected.txt`）。
