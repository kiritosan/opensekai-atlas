# 打歌资源包 · 音效样包与首轮清册

## 在编辑器里试听

在 Unity 菜单选择 **OpenSekai → Dev → Material Packs → Enable audio ZIP...**，在打开的目录里选 `material-audio.zip`，再从曲库开一局。这个命令也接受自制音效 ZIP，会按清单顺序启用其中所有组并替换当前音效选择。样包的空击和普通 PERFECT 是短促的高音，按住普通长条会听到低音循环。松手、暂停重试、返回曲库后分别检查低音是否及时停止。选择同一菜单下的 **Restore built-in audio** 后再开一局，即可听回原有音效。两个命令都只在局外生效。

样包的两段声音由正弦波合成。短音为 1.6 kHz 衰减音，长音为 300 Hz。长音文件含 5760 个单声道采样帧，循环区间为第 480 至 5280 帧，右端不含。摩擦音单次触发使用整段，持续触发使用 4800 帧循环。两组还可分别启用。[下载样包](../../Tools/fixtures/material-audio.zip)

## 切换两套上游打击音

在 **Enable audio ZIP...** 中打开本地目录 `LocalPacks/upstream-audio/32c91d9/hit-sounds/`。选择 `custom01.zip` 后，下一局使用上游第一套打击音；选择 `custom02.zip` 后，下一局使用第二套。旧设置里的打击音编号可以保持原值。两个包各含一个 `audio` 组，覆盖下表从 `tap` 到 `traceCritical` 的全部 13 个槽。倒数和结算继续走各自的内置回退。

清单依据上游 `LiveConfig.GetNoteSeName` 的套装编号、`TapEffectView` 和 `LongTapEffectView` 引用的 cue，以及 `LiveSoundDefine` 的实际字符串生成。每个 cue 对应一段 WAV，叠层音效按 ACB 的各层音量混合，两套共用同一导出增益。普通与 critical 长按的 `loopFrames` 取自各自音库，以采样帧计，右端不包含在循环内。生成脚本、ACB、WAV 和两个 ZIP 均位于本地 `LocalPacks`。[上游固定版本](https://github.com/cubeww/OpenSekai/tree/32c91d90c7e18135fef1a214144cce3fb756b3e5)

## 制包与调用

ZIP 根目录放 UTF-8 的 `pack.json`。音效文件使用 16 位 PCM WAV、44.1 或 48 kHz、单声道或双声道。标有「循环」的长按与摩擦持续槽在局内只播 `loopFrames` 区间并反复循环，区间之前的起音不会播出，资源包页的试听也只循环播放这一段。清单中的路径使用正斜杠，大小写与 ZIP 条目一致。同包可另放 PNG 和独立的 COMBO、判定文字、判定特效、音符皮肤、轨道和背景组。以下是只替换普通长按音的完整清单，ZIP 中还需有 `sounds/hold.wav`。

```json
{
  "schemaVersion": 1,
  "packId": "example.holds",
  "version": "1.0",
  "groups": [
    {
      "id": "soft",
      "category": "audio",
      "slots": { "audio.long": { "file": "sounds/hold.wav" } }
    }
  ]
}
```

### 随包预设的音效来源

在 v1 清单的 `extensions["opensekai.preset"].categories.audio` 中，可以为单个槽位指定来源。例如，下面的第二套以 `sounds-2` 为主组，倒计时由补充组 `sounds-common` 提供，空击始终使用玩家的内置音效。Perfect 随玩家选择的主组切换。

```json
{
  "groups": ["sounds-2", "sounds-common"],
  "overrides": { "audio.tap": null }
}
```

如果 Perfect 也要固定，可将同一对象中的 `overrides` 改为：

```json
{ "audio.tap": null, "audio.perfect": "sounds-1" }
```

键须为已注册的音效槽位。字符串须为本包内实际提供该槽位的音效组 ID，可以填写主组和补充组以外的组。游戏在应用预设时将该 ID 绑定到预设所属的安装修订。省略的槽位依次查找主组、补充组，最后回退到内置音效。省略整个 `overrides` 或填写 `{}` 均沿用这一查找顺序。

从「资源包」页导入样包，在详情页的「音效」类别里逐组试听。把该预设载入混搭后，复制过来的逐槽选择会保留：在混搭里调整组的顺序或启用别的组都不影响它们，只有停用某个组时，指向该组的逐槽选择才随之移除，保存提示会写明移除了几项。界面还不能单独新建或修改逐槽选择。[最小测试包](../../Tools/fixtures/material-audio-preset.zip)

从 Unity 主线程调用管理接口。单独导入只增加可选修订，显式保存才改变之后的开局。组引用由 `GroupReference` 生成，包含包 ID、内容摘要和组 ID。同类别列表中先提供该槽的组优先，逐槽指定的优先级更高，值为 `null` 表示强制使用内置音效。

```csharp
var store = MaterialPackStore.Shared;
var installed = await store.ImportAsync(zipPath, cancellationToken);
var state = store.List();
state.Audio.Groups.Insert(0, installed.GroupReference("soft"));
state.Audio.Overrides["audio.tap"] = null;
var preview = store.Resolve(state.Audio);
long revision = store.SaveSelection(state.Audio, state.Revision);
```

`ValidateAsync` 校验 ZIP 而不发布。`Resolve` 逐槽返回来源、候选组和生效原因。`Uninstall(packId, digest, revision)` 移除指定修订并清理下一局选择。修订不匹配或局内写入时调用会失败。加载时发现媒体丢失或内容摘要改变，会汇总受影响的槽位到 `PlayStartResult.MaterialPackDiagnostics` 并沿用各自原有的音效。索引和选择位于应用私有目录 `material-packs/state.json`，上一完整状态保存在同目录的 `.bak` 文件，上一状态引用的媒体会保留到下一次提交。

当前音效试作的临时上限为 ZIP 256 项、单文件 8 MiB、清单 256 KiB、解压合计 64 MiB。组合预算为 32 MiB 解码采样数据，按内容摘要与采样区间去重。该值仅计算选中音效的浮点采样，真机运行峰值还包括读取缓冲、创建 clip 的临时内存及游戏自身开销。

## 已接入的音效槽

槽位名都以 `audio.` 开头，和内置 cue 一一对应，对照表和各 cue 在局内的用途见 [音频需求表](audio-spec.md#音符音效)。某个打击音槽位缺失或其 WAV 读取失败时，游戏播放内置 `live_se_key` 的同名 cue。所有槽均沿用原播放入口的音量与触发时机。换包后按下表验收：

| 槽位后缀 | 验收场景 |
| --- | --- |
| `tap` | 点空轨道 |
| `perfect`、`great`、`good`、`critical` | 普通与 critical 音符、不同判定档 |
| `long`、`longCritical` | 按住超过 WAV 时长、松手、重试；NextRUSH 连接条也走这两个槽 |
| `connect`、`connectCritical` | 长条中继 |
| `flick`、`flickCritical` | 普通与 critical 划键及摩擦划键 |
| `trace`、`traceCritical` | 同一 WAV 单次使用全长，保持时使用循环区间 |
| `countdown` | 倒数 |
| `clear`、`fullCombo`、`allPerfect` | 三种成功结果 |
| `companionCombo`、`companionComboAlt`、`companionBreak` | 角色可见时，每跨过 50 连击播放连击语音，两段可交替。至少 10 连击后断连可播放断连语音。 |

陪玩语音可单独放在一个 `audio` 组内，与打击音混搭。任意两句语音至少间隔 5 秒，已有一句正在播放时跳过新请求。暂停、重试、练习回跳及结算会停止这句语音。未提供槽位时该事件静音。

## 已核对的图像入口

COMBO、判定文字、判定特效、音符皮肤、轨道皮肤和背景皮肤已接入打歌资源包，其余图像入口仍消费内置资源。

| 类别 | 当前素材与消费点 | 首轮验证位置 |
| --- | --- | --- |
| 背景 | `Background2DView` 按清单顺序合成普通 PNG 与歌曲封面，视频使用独立表面。[背景皮肤制包说明](material-pack-background.md) | 全屏、封面遮罩、MV 与亮度 |
| Notes | `NotesViewManager` 建立普通／critical 各类音头池。`NoteLineView` 消费 `longNoteLine.png` 与 `traceLine_eff.png`，`PairNoteLineView` 消费 `simultaneousLine.png`。[音符皮肤制包说明](material-pack-notes.md) | 局部轨道，重点检查弯曲、变宽和 NextRUSH 四层网格的 UV |
| 轨道 | `LaneView` 的 `defaultLaneBase`、`defaultLaneLine`、`defaultJudgeLine` 分别持有底板、分道线、判定线。[轨道皮肤制包说明](material-pack-lane.md) | 轨道视觉子节点、透明度和触摸投影 |
| HUD | `ScoreView` 绑定分数槽与段位字，`LifeView` 绑定普通／受伤血条和暂停／跳过按钮，`LiveFrontView` 管理 Auto 标识 | 分数跨档、血条填充、暂停点击区 |
| 判定文字 | `JudgmentView` 依判定档取图，覆盖含 AUTO 的六种主文字。快慢提示由 `JudgmentDescriptionView` 在同帧最差判定确定后显示。[制包与试用说明](material-pack-judgment.md) | 连续同档、Auto 显示设置、同帧多个音符 |
| COMBO | `ComboView` 为普通、AP、光圈各提供一个标签及 0–9 字形，共 33 个槽。[制包与试用说明](material-pack-combo.md) | 跨位数、AP 转普通、断连、重试 |
| 判定特效 | `TapEffectView` 为普通、critical、摩擦、划键、长条和连接点建立效果池，`LongTapEffectView` 持有持续模板，NextRUSH 另有轨道反馈。[判定特效制包说明](material-pack-hit-fx.md) | 轨道局部空间，开始、持续、释放、暂停重开 |
| 结算特效 | `LiveResultView` 先淡入背景，再选择 `fx_result_failed_v2`、`fx_result_finish`、`fx_result_clear_v2`、`fx_result_full_combo_v2` 或 `fx_result_all_perfect_v2` | 全屏，五种结果的触发与跳过 |

## 已验证的边界

2026-11-21，OPPO PLQ110 的独立 Android 测试播放器使用本页 ZIP 通过两项用例。一项检查实际播放源的单次和循环 clip 长度、共用 clip、重试停止和退出释放。另一项在安装后破坏短音文件，检查短音改用原声、长按仍播放样包。打击到出声的物理延迟、完整打歌的内存峰值和视觉素材仍待测量。[实际播放测试](../../Assets/Tests/PlayMode/MaterialPackPlaybackTests.cs) · [包与组合测试](../../Assets/Tests/EditMode/App/MaterialPackStoreTests.cs)
