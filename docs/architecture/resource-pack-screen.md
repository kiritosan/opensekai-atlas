# 资源包页面

> 目的：说明首页「资源包」入口打开的管理页面：页面结构、每次选择怎样保存、预设与混搭的规则、内置套装的迁移，以及随包元数据与预设的清单格式。
> 适用读者：改资源包页面、资源包存储或打歌开局边界的开发者；制作资源包的人可只读「随包元数据与预设」。
> 前置条件：读过 [首页、开屏与品牌标](home-and-brand.md)、[页面系统](screen-system.md) 和 [音效资源包](../operations/material-pack-audio.md) 的制包部分。
> 最后更新：2026-12-01（删除修订详情的「查看预设」页，改为直接使用整合包）

## 概述

资源包页面与服务器页面一样，由代码构建，自带相机（`depth 103`）和 Canvas，并与首页和曲库共用 `Library.unity`。首页的资源包卡片会放大并铺满整页，然后页面从同色幕布中升起。这是唯一的入口，返回时回到首页。

页面不自行保存状态，所有数据都来自 `MaterialPackStore.Shared`。进入页面时读取 `List()`。玩家每确认一次选择，页面都会通过 `SaveConfiguration` 在同一次提交中写入九类选择、内置套装和方案来源，然后重新读取。新的选择从下一次新开局起生效。当前局和局内重开继续使用开局时捕获的组合。

代码在 `Assets/Game/Runtime/OpenSekai/App/UI/Packs/`：

| 文件 | 职责 |
| --- | --- |
| `PackScreen.cs` | 组件本体：相机与 Canvas、页面栈和滑动、幕布、返回键，以及保存、应用预设、卸载和导入的入口与错误反馈 |
| `PackOverviewPage.cs` | 首页：当前方案卡、已安装修订列表、九类卡片 |
| `PackDetailPage.cs` | 内置和外部整合包共用的设置页面，按类别列出可选的资源组，点「选用」就地保存。导入的修订另有版本信息、随包预设和卸载入口 |
| `PackCategoryPage.cs` | 混搭的单个类别：左侧「已启用」（可排序）和「未启用」两部分列出全部可用资源组，右侧演示 |
| `PackPanels.cs` | 预览卡片和卸载确认（导入进度用共用的 `FileTaskPanel`） |
| `PackMedia.cs` | 读取并校验图标和预览素材，处理试听和内置音符或音效的预览 |
| `PackImport.cs` | 系统选档（Android 走自家 `AndroidDocumentPicker`，和曲包导入同一条路径，不依赖存储权限；iOS 用 `NativeFilePicker`，Editor 使用 ZIP 对话框）和错误文案 |
| `PackWidgets.cs` / `MaterialSlotCatalog.cs` | 共用部件和类别小图，类别与槽位的显示名和分组 |

后端新增内容位于 `OpenSekai.Core/Packaging/MaterialPackConfiguration.cs`，包括类别注册、内置套装、完整配置、随包预设和图标，以及 `Infrastructure/Packages/MaterialPackStore.cs`。

## 核心内容

### 页面

- 预设和混搭的左下方都列出游戏内置整合包和所有带随包预设的已安装修订。预设页使用叠层图标，右侧演示当前组合。点任一整合包右侧箭头进入它的设置页面。混搭页保留九宫格，点整合包只是一键把它的九类配置设为当前混搭，作为继续修改的起点。其他单模块资源包也可以从列表进入详情。
- **整合包设置**：内置整合包提供两套音符皮肤、两套打击特效和一套默认音效（live_se_key）。外部整合包列出随包预设声明的类别中可作主组的资源组：该类别的全部资源组，减去预设排在主组之后的补充组（补充组始终跟在选中的组后面）。只有一个选项的类别默认选中，不显示。点某行的「选用」立即保存并显示「已选用」，不切换模式，也不跳转。外部整合包的选择属于该修订，卸载时一并移除；作为预设使用时立即生效，混搭要再点一次该整合包才会载入。
- **修订详情**：显示随包预设的声明类别。内置整合包和带随包预设的修订都有「使用整合包」（混搭下为「用作混搭起点」）按钮，直接套用；正在使用时按钮变灰，显示「正在使用」。没有随包预设的修订按类别列出全部资源组、每组提供的槽位数和在混搭中的位置，每组都可预览或进入所在类别启用。旧版本安装的修订尚未回填元数据时，页面会提示重新导入。
- **类别页**：左侧列出本类别全部已安装资源组。上半部分「已启用」按优先级排列，上面的覆盖下面的，可用箭头上移、下移，或停用。下半部分「未启用」列出其余资源组，点「启用」会把它排到最上方。每行都可预览。都没有提供的部分使用内置整合包的套装（音符皮肤、打击特效和音效），其余类别使用游戏默认；类别页不再单独设置内置回退。右侧演示整个混搭。
- **预览**：只读。图片从安装修订中读取，并按清单记录的哈希校验后再切出对应矩形。音效可以试听，再点一次停止。关闭卡片或切换来源会停止试听。卡片标明素材来自资源包还是游戏内置，并说明该组提供的槽位范围。单项读取失败时，该格显示「无法预览」，其他内容不受影响。内置音符皮肤从 `Resources/live/note/custom0N` 读取，内置音效通过 `SoundManager` 播放对应的 cue。其他内置资源是打歌中的动态演出，卡片会说明无法预览。

### 保存与方案

| 动作 | 结果 |
| --- | --- |
| 在混搭页载入整合包，或在类别页启用、停用、调整顺序 | 通过一次 `SaveConfiguration` 保存当前混搭，之后可继续逐类调整 |
| 在整合包设置页点「选用」 | 内置整合包：`SaveBuiltinBundle`，同时更新混搭的回退套装；外部整合包：`SaveBundleGroup`。都不切换模式 |
| 选中当前已经生效的选项、只浏览或取消 | 不提交，方案保持不变 |
| 在预设页选择整合包 | 切换当前整合包，保留混搭配置 |
| 保存失败（预算超限、引用无效、修订冲突、本局进行中） | store 不提交，页面重新读取并保留最后一次有效组合，同时提示原因 |

`SaveConfiguration` 在 store 的写锁内校验九类选择、套装和预算。内置整合包的模块选择单独保存，所有整合包和混搭都回退到它：保存时混搭的 `Builtin` 副本一并改为同样的套装，当前预设及其演示立即读取新的回退套装。外部整合包的逐类选择保存在 `MaterialPackState.BundleGroups`（键为 `packId/digest`，值为类别到组 ID），`MaterialPresets.Build` 用选中的组替换预设的主组，预设的补充组保留在后面。选中预设自带的主组时不留记录。

### 逐槽解析

优先使用逐槽指定，其次使用该类别启用列表中第一个提供该槽的组，最后使用本类内置资源。`MaterialPackStore.Describe(category, selection)` 返回每个槽的 `Source`、`Reason`（`override`、`priority`、`builtin`）和 `Candidates`，`IsExplicitBuiltin` 用来区分「指定为内置」和「跟随后落到内置」。`MaterialPackResolver.HiddenSlots` 给出当前组合下不会显示的槽：结算事件被整段序列替换时，该事件的部件和布局不显示；打击特效被整段序列替换时，对应的拖尾不显示。`ComboLayoutSource` 给出 COMBO 布局来自哪一组，即启用列表中第一个提供布局的组。

### 内置套装与旧设置

`MaterialPackState.Builtin` 保存音符皮肤和打击特效的套装编号（1 或 2），音效固定为 1。旧索引缺少该字段时，从 `NoteSkinIndex` 和 `NoteEffect` 迁移；旧音效编号统一对应 `live_se_key`。原有外部组、顺序和逐槽指定保持不变。迁移结果在第一次写入时落盘；在此之前，每次读取都从同样的旧值得出同样结果，因此迁移是幂等的。

开局时，`MaterialAudioPreparation` 在捕获资源组合的同时取得内置套装。`PlayService` 用 `PlaybackSettingsSnapshot.WithBuiltinSets` 把套装写入本局的设置快照，不修改 `LiveSettingsStore` 的数据。打歌场景中的 `BaseLiveController.Setup` 从 `BootData.LiveSettingData` 设置音符和打击特效的资源包名。打击音优先播放当局资源包提供的音效，缺项回退到 `live_se_key`。资源包索引无法读取时，快照保留旧设置的值。设置面板的三组开关和后来的跳转行都已移除。

### 导入与卸载

- 导入：点击后立刻显示加载卡 `FileTaskPanel`（曲包和玩家备份的导入也用它），依次显示「正在打开系统文件选择器…」「正在读取所选文件…」「正在校验并安装…」，任何一步都能取消，处理过程中再次点击导入不会生效。Android 启动选择器时会停止绘制游戏，所以卡片不做淡入，并等 `FileTaskPanel.DrawnAsync` 画到屏幕上之后才去调选择器。选择器 15 秒没有出现（`AndroidDocumentPicker.LAUNCH_DEADLINE_SECONDS`）或系统没有文件选择器时，结束等待并提示原因。`ImportAsync` 完成后刷新列表，并自动打开新修订的详情页。导入只安装资源，不改变当前组合。相同 `PackId + Digest` 的内容会提示已安装过。相同包 ID 的新内容会作为新修订安装，当前选择继续引用原修订。
- 卸载：确认卡片使用 `PreviewUninstall` 列出受影响的类别、将移除的逐槽选择，以及当前预设是否会失效。`Uninstall(..., out impact)` 会移除引用并按剩余候补或内置资源重新计算。卸载预设来源或改变了当前组合时，方案变为混搭。卸载未参与当前方案的修订不会改变方案。

### 随包元数据与预设

根级 `extensions` 中的两个命名空间由本游戏读取，其余命名空间会被忽略。这两个对象中的字段名固定，出现未知字段或结构无效时作为清单错误拒绝导入。没有这两个字段的 v1 ZIP 照常导入，包名显示为 `PackId`，并使用默认图标。

```json
{
  "extensions": {
    "opensekai.metadata": { "displayName": "墨色打歌", "icon": "art/icon.png" },
    "opensekai.preset": {
      "name": "清脆打击",
      "categories": {
        "audio": { "groups": ["dry-hits"] },
        "notes": { "groups": ["ink-notes"] }
      }
    }
  }
}
```

| 字段 | 规则 |
| --- | --- |
| `displayName` | 可选，非空字符串 |
| `icon` | 可选，ZIP 内 PNG 的相对路径，须通过现有路径与 PNG 校验 |
| `name` | 预设名，必填 |
| `categories.<类别>.groups` | 本包内属于该类别的组 ID，按优先级排列。第一个是默认主组，玩家可在整合包设置页换成本类别中不在此列表后段的其他组；其后的组作为补充，始终排在主组之后 |
| `categories.audio.overrides` | 可选。按槽位指定玩家内置音效（`null`）或本修订内提供该槽位的音效组 ID。更换主组后继续生效；未指定的槽位按组顺序解析 |
| `categories.<类别>.builtinSet` | 兼容旧包。允许在 `notes`、`hitFx`、`audio` 中填写 1 或 2。游戏使用玩家在内置整合包中选择的套装，新包可以省略此字段 |

应用整合包时，组 ID 绑定到发布该预设的安装修订。未提供的槽位和类别使用内置整合包对应的资源。旧版本安装的修订没有这些元数据（`MetadataVersion` 为 0）。页面打开时会调用 `BackfillMetadataAsync`，从已安装目录读取根清单回填一次，并在回填前确认文件仍与摘要一致。

### 陪伴角色与外置 Live2D

在资源包的「陪伴角色」槽位选择角色。设置里的「陪伴角色 → 显示方式」在下次开局生效。

- 「随包」按清单决定显示 Live2D 或姿态图。
- 「Live2D」只显示模型。模型缺失或加载失败时隐藏角色，可以手动切到姿态图。
- 「姿态图」只使用包内图片。未提供某种姿态时沿用该角色的待机图。

在 HUD 组保留 `opensekai.companion` 的待机图和可选姿态图。外置模型使用组的 `opensekai.companionModel`：

```json
{
  "file": "model/role.model3.json",
  "files": [
    "model/role.model3.json",
    "model/role.moc3",
    "model/texture.png",
    "model/idle.motion3.json",
    "model/cheer.motion3.json"
  ],
  "motions": {
    "idle": { "loop": "model/idle.motion3.json" },
    "celebrate": { "entry": "model/cheer.motion3.json" }
  },
  "voiceGroup": "role-voice"
}
```

`file`、`files`、`motions` 中的路径相对 ZIP 根目录。`model3.json` 自己的文件引用相对其所在目录。把模型引用的 moc3、贴图、物理等文件列入 `files`。`motions` 支持 `idle`、`celebrate`、`break`、`lowLife`、`clear`、`fullCombo`、`allPerfect`、`failure`。`entry` 播放一次，`loop` 循环。没有匹配动作的状态沿用模型的待机循环。`voiceGroup` 可选，指向同一 ZIP 中提供陪伴语音槽位的音频组。

原先用 `id` 指向内置模型的格式仍可用。提供 Cubism SDK for Unity URP 运行库的 Unity 工程，在首次构建支持外置模型的 APK 前运行 `pwsh -File Tools/install-companion-cubism.ps1`，把适配器安装到本机项目的 `Assets/LocalLive2D`。之后更换同格式角色包只需在游戏里导入 ZIP。

陪伴角色的两种显示方式互斥。保存选择时，HUD PNG 计入 HUD 类别的 32 MiB 预算，外置模型引用的解码贴图单独计入陪伴角色 Live2D 的 32 MiB 预算；计算所有图像类别合计的 192 MiB 总预算时，按「姿态图模式」和「Live2D 模式」中较高的一组成本计算：前者是该模式实际会解码的全部 HUD PNG，后者是其他 HUD PNG 加模型贴图。旧索引缺少模型贴图成本时，打开资源包存储会读取模型清单，只按其中引用的已安装 PNG 回填；这次迁移和其他索引迁移一样，在下一次写入状态时落盘。

## 示例

用 EditMode 测试核对接口行为：

```powershell
unity test . --mode EditMode --filter "OpenSekai.Tests.EditMode.MaterialPackConfigurationTests" --output TestResults/editmode-packs.xml
```

在编辑器中打开页面：进入 `Library.unity` 并播放，点击首页右下角的「资源包」卡片，然后用「导入 ZIP」选择 `Tools/fixtures/material-audio.zip`。截图工具可以调用 `HomeScreen.ShowPacksImmediately()` 或 `SeekPacksHandoff(t)`。

## 常见问题与故障排查

- **保存后仍显示原组合**：保存被拒绝时页面会提示原因。常见原因是预算超限（每类 32 MiB，陪伴角色 Live2D 贴图另有 32 MiB，所有图像类别合计 192 MiB，均按解码后计算）、本局进行中或修订冲突。页面已重新读取磁盘上的最后一次有效结果。
- **方案在重启后仍显示预设名**：方案来源保存在 `state.json` 的 `Scheme` 中。只有手动修改、应用其他预设或卸载来源修订时才会变为混搭。
- **详情页提示「此修订安装于旧版本」**：回填失败，通常是安装目录中的文件已被改动或缺失。重新导入同一 ZIP 即可。
- **内置资源预览为空**：只有音符皮肤和音效提供内置预览，其他类别会说明在打歌中呈现。
- **外部整合包设置页没有可选项**：该包每个声明的类别都只有一个可作主组的资源组，页面会说明无需设置。

## 相关文档

- [首页、开屏与品牌标](home-and-brand.md)
- [开局数据契约](play-session.md)
- [设置项](../reference/live-settings.md)
- [音效资源包](../operations/material-pack-audio.md)
