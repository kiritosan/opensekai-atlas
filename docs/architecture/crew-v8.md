# Crew v8 演出配置

v8 沿用材质包的 `schemaVersion: 1`。角色组在 `extensions.opensekai.companionModel` 下声明
`file`、`files` 和 `crew`。游戏在导入时解析动作 ID、检查已声明文件和语音库，模型创建时准备动画片段及其时长。
局内不会按角色名、文件名或哈希选择演出。

## 封装、预览和修改

从项目根运行。输入目录放单个角色 ZIP，每包可以有多个服装。素材及成品包保留在本地。

```powershell
python Tools/build_crew_v8.py Builds/atlas-modes/Characters-v7.0 Builds/atlas-modes/Characters-v8.0
python Tools/build_crew_v8.py Builds/atlas-modes/Characters-v8.0 TestResults/crew-preview --preview
python Tools/build_crew_v8.py Builds/atlas-modes/Characters-v8.0 TestResults/crew-edited --definitions TestResults/crew-preview/definitions.json
```

- 首次从 v7 转换时，`Tools/crew_routes.json` 按资源组 ID 登记人工复核的动作来源。这里的 `fullCombo.entry` 等名字仅用来读取原包素材。发布的 v8 演出直接引用素材 ID。
- `--preview` 只输出配置、检查结果和时间表。编辑生成的 `definitions.json` 后用第三条命令重新封装。也可以只保留想覆盖的组，每组提供完整的 `crew`。选择不同的输出目录，避免覆盖源文件。预览时间表不渲染动画，画面需在 Unity 或设备中检查。
- `audit.json` 按服装列出动作数、阶段数、阶段语音、特殊演出时间和待机回退。`idleFallbacks` 中的二元组为从零开始的阶段号和成绩类型。缺少独立成绩动作时复用该阶段首页待机。没有语音库时不生成录音。
- `unreachable` 是静态检查结果。工具从场景动作、阶段和有触发规则的序列出发，查找未引用的动作文件、孤立序列、越界时间和缺失的语音。静态检查不保证短歌曲一定能播完，也不能证明视觉语义正确。
- 成品目录的 `SHA256SUMS.txt` 记录各 ZIP 的完整性摘要。原始音频、模型、贴图和动作文件的内容保持不变。

## 字段与时钟

`crew.version` 固定为 8。`assets` 把逻辑 ID 映射到 `files` 已列出的动作或表情。ID 以小写字母开头，后续可用小写字母、数字、点和短横线。
`stages` 按演出顺序排列，含起始阶段，共 1 至 9 项。

| 字段 | 含义 |
| --- | --- |
| `clock` | `song` 按谱面段落切换，`automatic` 使用待机循环边界和玩家阶段设置 |
| `resultsOnly` | 为真时不使用常规连击反馈替换局内待机，显式触发规则仍生效 |
| `live` | 局内的普通反馈动作映射。多阶段或有触发器时使用连续待机，局内特殊反应交给触发器 |
| `stages[i].idle` | 局内 `entry`、必填的 `loop` 和 `exit`。切换顺序为前阶段退场、当前阶段入场、循环 |
| `stages[i].home` | 首页待机和互动映射。每个动作可指定 `entry`、`loop` 和 `expression` |
| `stages[i].result` | `clear`、`fullCombo`、`allPerfect`、`failure` 的映射，进入动作后保持末帧或循环 |
| `stages[i].voiceBank` | 引用同角色的 `opensekai.speech` 语音库，所有阶段一起声明或一起省略 |

首页和结算使用阶段对应的动作表，退出演奏时只传递来源和阶段。正常手动结算会自动展开角色，录音与模型并行准备，准备完成后同步启动。隐藏角色时允许独立播报。关闭结算会取消加载并停止播放。

## 局内演出序列

下面是 `crew` 内两个字段的示例。素材和语音需已存在于对应阶段。

```json
{
  "performances": {
    "special": [
      { "motion": "greet", "offset": 0.2, "voice": "crew.combo", "voiceDelay": 0.3 },
      { "motion": "wave", "loops": 2 }
    ]
  },
  "triggers": [
    { "stage": 1, "when": "idleLoops", "value": 1, "play": "special", "priority": 5 }
  ]
}
```

每个序列为 1 至 16 步，`offset` 从片段内部指定秒数起播，`loops` 为 1 至 32 次。
语音在该步内触发一次，可用 `crew.start`、`crew.combo`、`crew.break`、`crew.low`。
音量、可见性、语音冷却和忙碌状态仍然生效。跳转时不会补播超过半秒的旧录音。
每套服装最多 32 条规则。`priority` 为 0 至 100，数值高的优先，同级按声明顺序。重叠序列各自计时，低优先级序列可能被遮住。
`maxPlays` 为 1 至 32，默认 1，定时序列连续播放指定次数，事件序列按实际触发次数计数。
切换阶段或倒退重定位会重置计数。时间驱动的序列可以直接定位，连击、低血量等历史事件不会凭空重放。

| `when` | `value` |
| --- | --- |
| `sceneEnter`、`stageEnter` | 起始阶段或指定阶段进入待机时，无需数值 |
| `sceneExit` | 局内结束时，阶段已有退场片段时优先使用该片段 |
| `stageElapsed`、`idleLoops` | 完成入场后的秒数，或以待机循环长度为单位的正整数 |
| `songTime`、`songProgress` | 谱面时间秒数，或相对谱面结束时刻的 0 至 1 比例，触发点需位于指定阶段的待机区间 |
| `combo`、`comboBreak`、`lifeLow` | 跨越连击阈值、连击下降、进入正生命值且不高于 25% 的区间 |
| `randomIdle` | 每隔指定正整数个循环进行一次随机选择 |

## 当前包的人工判断

KISKIL-LILLA 的登场片段从 6.3 秒开始，第二阶段完成变身和一次待机后播放特殊演出。
Pilica 和 Rasis 的额外演出时机同样属于 Atlas 编排。Left & Right 的第 3 阶段退场根据动作起始参数与循环末尾的吻合度选定。以上时机未经原版逐帧对照。

验证时设置 `ATLAS_EXTERNAL_COMPANION_DIR` 指向包含至少两份包和 `konoha.zip` 的目录。
运行 `HomeCompanionTests`、`ResultPageTests`、`MaterialPackStoreTests` 以及 PlayMode 的
`MaterialPackHudTests.ExternalCubismPacksSwapModelsAndVoiceGroups` 和
`MaterialPackHudTests.ResultVoiceAndPortraitStartAutomatically`。后者检查自动展示、录音启动与重复绑定。
`python -B -m unittest discover -s Tools/tests -p 'test_crew_v8.py'` 覆盖重封装和无效配置。
