# 字体

目的：说明项目里用到的字体、它们各自的角色、许可，以及如何重新生成 TMP 字体资产。
适用读者：需要改 UI 文案、替换字体或排查「文字空白 / 方块 / 大小异常」的开发者。
前置条件：Unity 6000.7.0f1，项目已打开一次（`Library/` 已生成）。
> 最后更新：2026-12-12（加「各语言的字形」：十二种界面语言各用哪套字体、缺什么；此前 2026-12-11：日语子集）

## 概述

项目自带三套字体：

| 用途 | 字体 | 位置 | 许可 |
| --- | --- | --- | --- |
| 曲库页面（`LibraryScreen`） | 思源黑体 SC Medium（`SourceHanSansSC-Medium SDF_Dynamic`） | `Assets/Game/Resources/Fonts/SourceHanSansSC-Medium.otf` | SIL OFL 1.1（`OFL.txt` 同目录） |
| 打歌与其余 UI | 思源黑体 Source Han Sans SC（Medium / Bold） | `Assets/Game/Resources/Fonts/SourceHanSansSC-{Medium,Bold}.otf` | SIL OFL 1.1 |
| 日语界面的汉字、假名和全角标点 | OpenSekai Sans JP（Medium / Bold），思源黑体 JP 的子集，见[日语字形](#日语字形) | `Assets/Game/Resources/Fonts/OpenSekaiSansJP-{Medium,Bold}.otf` | SIL OFL 1.1（修改版，`OFL.txt` 同目录） |

TMP 侧有 4 个字体资产（`Assets/Graphics/Resources/font/`）：

- `SourceHanSansSC-Medium SDF_Base` / `SourceHanSansSC-Bold SDF_Base`：绝大多数 `TMP_Text` 的 `m_fontAsset`
- `SourceHanSansSC-Medium SDF_Dynamic` / `SourceHanSansSC-Bold SDF_Dynamic`：作为前两者的 fallback

四个资产都是 **Dynamic** 图集（2048×2048，point size 35，padding 5）。第一次用到某个字时 TMP 才把字形烘进图集，所以新克隆仓库里它们的图集通常是 1×1 占位，这属于正常状态。

Medium 和 Bold 两份 SDF_Dynamic 随包提供曲库常用字形，包括省略号、菜单文字、可打印 ASCII 和常用假名。打开 Unity 菜单 `OpenSekai/Dev/Fonts/Bake Library Glyphs` 可更新这两份图集。曲名中的其他字仍可在运行时添加。

## 快速开始

改文案不需要动字体：只要字符落在思源黑体的覆盖范围内，运行时自动烘字。

排查「文字不显示」：

1. 编辑器里跑一次 `OpenSekai/Library/Play Local Baseline Automatically`，看结算面板是否有字。
2. 若结算面板正常、只有某个 prefab 的文本空白，检查该 `TMP_Text` 的 `m_sharedMaterial` 是否指向了一个旧字体图集（应为 `{fileID: 0}`，让 TMP 用字体资产自己的材质）。
3. 若全部空白，检查 `FontAssetManager` 里的四个 `Resources.Load` 路径是否与 `Assets/Graphics/Resources/font/` 下的资产名一致。

## 详细说明

### 为什么从 Rodin 换成了思源黑体

此前的日文字体随包分发有许可风险，而且没有简体中文覆盖。Unity 6 升级时 `TMP_FontAsset.ClearFontAssetData` 还会在「字体资产没有可用图集像素」的播放器包里触发空指针崩溃（`FontAssetManager.SetupBuiltinFontAsset` → `ClearAtlasTextures`）。换成 OFL 的思源黑体后，字体可以随包分发，也可以随时重烘。

### 图集尺寸与指标

- 2048×2048，point size 35，padding 5，SDFAA，Dynamic + multiAtlas
- `m_FaceInfo` 的行高/升降部按被替换的 Rodin 资产对齐（lineHeight 70、ascent 30.8、descent −4.2…），避免换代后行距与基线位置漂移
- 一个 2048 图集在 35pt 下大约容纳 1600 个字形；用满后 TMP 会开新页

### 日语字形

SC 也能显示假名和绝大多数日文汉字，但用的是简体中文的字形：「直」「骨」「角」的笔画，「。」「、」在字身里的位置都和日本的写法不同。日语界面因此在 SC 前面放一套日语字形（[多语言计划](../plans/localization.md)）。

- **字体**：`OpenSekaiSansJP-{Medium,Bold}.otf`，由 `Tools/subset-ui-font.ps1` 从思源黑体 JP 的地区子集裁出：JIS X 0208 的两级汉字、假名、全角标点和符号，加半角片假名和几个假名扩展，每个字重 6,918 个字符。拉丁、希腊、西里尔字母不收：思源黑体在各地区版本里画法相同，留给 SC，它们已经烘在 SC 的图集里，日语界面里也不会在运行时现烘。
- **改名**：思源黑体的许可把「Source」列为保留字体名，子集属于修改版，不能再叫这个名字，所以脚本把名称表和 CFF 里的名字都改成 OpenSekai Sans JP，并删掉日文本地化名。原有的版权和商标声明保留。
- **大小（2026-12-11 实测）**：两个 OTF 分别为 2,052 KB 和 2,102 KB，合计约 4.0 MB，都放在 `Resources` 下，会随包。TMP 资产 `OpenSekaiSansJP-{Medium,Bold} SDF_Dynamic` 预烘后各约 8.8 MB（2048×2048 图集占大头，和 SC 的两份一样），行高、基线、采样字号和图集尺寸照抄同字重的 SC 资产，混排时行距不跳。安装包实测（2026-12-12，1.1.5 的 ARM64 包，和多语言之前的同版本包比）：APK 从 97.1 MB 增到 103.3 MB（+6.2 MB）。其中两个 OTF 进包压缩后 +3.7 MB（字形数据本身已压缩，几乎压不动），两份 SDF 资产 +1.6 MB（图集大半是空白，压得很小），十二种语言的 PO 文件合计约 +0.85 MB，代码 +0.07 MB。
- **接法**：`LanguageFonts`（`OpenSekai.Game/Shared/Localization/`）按当前语言给出动态字体。日语界面里是 JP 资产，它的 fallback 是同字重的 SC；其他语言直接用 SC，JP 字体不加载。`LocalizationStartup` 每次应用语言后调用 `LanguageFonts.Relink()`，把两个 `SDF_Base` 空壳的 fallback 指向当前语言的动态字体；`FontAssetManager` 启动时也这样接。曲库页的 `LibraryUi` 记着字体是按哪种语言解析的，语言变了就重新解析，暂停层每次建立时取一次。
- **字形预烘（2026-12-12 起）**：菜单 `OpenSekai/Dev/Fonts/Bake Japanese Glyphs`（命令行 `-batchmode -quit -executeMethod OpenSekai.EditorTools.FontAssetRebuilder.BakeJapaneseGlyphsFromCommandLine`）把 `ja.po.txt` 全部译文用到的字、两段假名和常用全角标点烘进两份 JP 资产，各 838 字，一张图集用了约四成，剩下的留给曲名在运行时现烘。子集里没有的 `±·×αω—` 留给 SC。两份资产和 SC 的一样关掉 Clear Dynamic Data on Build，`ResourceCatalogTests.TheShippedJapaneseFontsCarryTheInterfaceText` 守住这一点。日语译文大批更新后重跑一次，再按下面的步骤更新清单。

### 各语言的字形

界面有十三种语言（简体中文加十二种译文，见[多语言支持计划](../plans/localization.md#语言与档位)）。只有日语多带一套字体，其余都由思源黑体 SC 画：

| 语言 | 正文字形 | 眉题和数字（Barlow Condensed） | 已知差异 |
| --- | --- | --- | --- |
| 简体中文、英语 | SC | 有 | 无 |
| 日语 | OpenSekai Sans JP，子集外的字回退到 SC | 有 | 曲名里子集外的汉字用简体字形 |
| 繁体中文 | SC | 有 | 汉字是 SC 的字形，和台湾、香港的标准写法有细微差别 |
| 韩语 | SC 的韩文字形（11172 个音节全有） | 有 | 无 |
| 西、葡（巴西）、法、德、意、印尼、越南语 | SC 的拉丁字形（基于 Source Sans） | 有，含越南语的叠加符号 | 无 |
| 俄语 | SC 的西里尔字形 | **没有**西里尔字母 | 俄语的眉题和带字母的数字标签回退到 SC，风格和其他语言不一致 |

- 判断一种新语言能不能加：先用 fontTools 查 SC 是否覆盖它的全部字母。乌克兰语（`іїєґ`）、波兰语和土耳其语（`ąćęłśźżğışİ`）、带重音的希腊字母 SC 都缺，要加 Source Sans 3（OFL，几百 KB）做 fallback；阿拉伯文、希伯来文、天城文、泰文不支持，原因见[多语言支持计划](../plans/localization.md#已定的决定)。
- 二档语言的截图检查做过一次（2026-12-12，韩、俄、越、德的曲库、设置和结算页），字形都正确；之后发布只检查英语和日语。

### 断行与排版

- **禁则**：TMP 的行首、行尾禁则字符在 `Assets/TextMesh Pro/Resources/LineBreaking {Leading,Following} Characters.txt`。行首禁则（不能出现在行首的字）已覆盖日语的句读点、长音、小写假名和右括号，2026-12-11 补了「ゝゞ‥…」。
- **韩语**：`LocalizationStartup` 在韩语界面打开 `TMP_Settings.useModernHangulLineBreakingRules`，按词断行；其他语言关闭，韩文按字断行。
- **日语**（2026-12-12）：按词组断行，不再断在「くだ / さい」中间。TMP 只认空白和零宽空格（U+200B）这类断点，所以分两半做：
  - `L` 载入 `ja.po` 时由 `JapaneseLineBreaks.Mark`（Core）在每个词组边界插零宽空格。边界只看字的种类，不查词典：句读点之后、左括号之前、平假名接汉字或片假名处。最后这条要求平假名至少两个，或者是助词（を、に、の等），这样「引き継ぐ」「取り消し」这类送假名不会被拆开；右括号之后的助词跟着括号（「…」を）。占位符和富文本标签不拆。`Punctuation` 在日语里拼接列表、分句、冒号和句子时也带上零宽空格。
  - `PhraseLineBreaking`（Game）在日语界面把所有假名和汉字加进 TMP 的行首禁则表，切走时去掉，所以只剩零宽空格和空白能断行。没有标记的文字（曲名、服务器描述）一行里找不到断点时，TMP 仍然逐字断开，和以前一样。
  - 规则漏掉的边界只会让一行稍早断开，不会断在词中间。要手动指定断点时在译文里写零宽空格，不要用 `<nobr>`：61 处文字关了富文本。
- **固定宽度控件**：`LibraryUi.FitWidth` 让文字放不下时先缩小，最小到原字号的 75%，仍放不下再省略。`LibraryWidgets.PillButton`、首页页签和首页卡片标题已经接上；药丸按钮的文字离两端留出边距（高度的 30%，近圆形按钮按宽度的 12%），缩小时不会顶到圆角。按钮文字在某些语言里明显更长时（「导出」→「エクスポート」），用 `LibraryWidgets.FitPill` 或 `ServerWidgets.FitLabelledButton` 让按钮在上下限之间按文字加宽，旁边的内容跟着让位。放得下时字号不变，只排一遍版。列表行不接，原因见 [UI 帧预算](../coding-standards/12-ui-frame-budget.md)。接了 `FitWidth` 的标签改字号要用 `LibraryUi.SetFontSize`，直接改 `fontSize` 会被自动缩放忽略。
- **字距**：给中文正文调的字距走 `LibraryUi.SetTextSpacing`，中日韩语言保留，其他语言归零。大写点缀和字标仍用 `SetLetterSpacing`，所有语言都保留。

### 材质

`Assets/Graphics/Resources/font/` 下还有若干「带描边 / 带阴影」的 TMP 材质子集（`musicdifficulty/`、`scenario/`、`musicscoremaker/`）。它们由对应字重的主材质克隆而来，`_MainTex` 指向该字重字体资产的图集纹理。重新烘字后需要重新克隆一次（见下）。

### 重新生成字体资产

1. 直接放 OTF 到 `Assets/Game/Resources/Fonts/`。日语子集用 `Tools/subset-ui-font.ps1 -Source <思源黑体 JP 所在目录>` 重新生成，需要装了 fontTools 的 Python。
2. 菜单 `OpenSekai/Dev/Fonts/Build Source Han Sans Assets` 生成 SC 的 4 个资产（同一路径重建会保留 GUID，引用不会断）；`OpenSekai/Dev/Fonts/Build Japanese Assets` 生成 JP 的 2 个资产，字形指标照抄 SC，生成的是空图集，之后要跑 `Bake Japanese Glyphs`。两者重建后都要跑 `verify-structure.ps1 -UpdateGeneratedAssets`，把清单和资产一起提交。
3. 若行高不对，用 SerializedObject 把 `m_FaceInfo` 的 `m_LineHeight` / `m_AscentLine` / `m_DescentLine` 设成目标值。
4. 材质子集：以新字体资产的主材质为模板 `new Material(target.material)`，`CopyPropertiesFromMaterial(old)` 后把 `_MainTex` 指到 `target.atlasTextures[0]`，覆盖原 `.mat`。

### 运行时 UI 的字距

`OpenSekai/App/UI` 的窄体英文标签用 `LibraryUi.UseSpacedCondensedFont(label, spacing)`。沿用当前字体或在动画中改变字距时，用 `LibraryUi.SetLetterSpacing(label, spacing)`。创建品牌字标用 `HomeView.CreateWordmark`。

TMP 的字偶距记录可以让某些字母对忽略显式字距。公共入口会在当前标签上关闭该特性，并在排版后均分单行大写字母间的空隙。新增页面直接给 `characterSpacing` 赋值会触发 C# 检查。`BrandArtTests` 另外测量实际字形间隙，覆盖字体新增字形和开场动画反复设置字距的情况。

## 示例

`FontAssetManager.SetupBuiltinFontAsset()` 在启动时把 Base 资产与 Dynamic 资产串成 fallback 链：

```csharp
ClearPrimaryFontAssetData(_baseFontDB);
ClearFallbackFontAsset(_baseFontDB);
AddFallbackFontAsset(_baseFontDB, _dynamicFontDB);
```

`ClearPrimaryFontAssetData` 走 `SafeClearFontAssetData`：只有图集边长大于 1 时才真正调用 `ClearFontAssetData`，否则跳过——1×1 占位图集正是播放器崩溃的原因。

## 跑过游戏后变脏的字体资产

TMP 会在运行时把 kerning、连字和字形按需烘进资产文件本身。这四份资产被 prefab 和材质按 GUID 引用，所以必须留在仓库里，但内容一般只应是最初的冷状态（1×1 占位图集、空的特性表）。

实测（2026-11-12）：`SourceHanSansSC-Medium SDF_Dynamic.asset` 跑过一次后从 6,516 字节涨到约 967 KB——2,316 条 kerning 对、113 条连字替换，共 35,222 行 YAML，而字形表仍是空的；`SourceHanSansSC-Medium SDF_Base.asset` 同时丢掉一条连字记录。提交这种缓存会让仓库和安装包都变大，diff 无法审阅、无法合并，换台机器内容还不一样。

TMP 自带的 `LiberationSans SDF - Fallback.asset` 也受同一清单保护。历史提交 `63ffa63e` 的字符表只增加了右箭头 `→`（U+2192），一张动态生成的图集就让文件从 9,748 字节涨到 534,540 字节。成就说明和结算分数都会显示这个字符。回归测试在真实后备字体上烘入右箭头并保存，检查磁盘哈希和丢弃缓存后的字符表。

### 省略号为什么要预烘

TMP 的 `TextOverflowModes.Ellipsis` 只做 `HasCharacter('…')`，不会自己去加字形。曲库页的字体是运行时解析的，真机实测：给运行时 `CreateFontAsset` 出来的资产调 `TryAddCharacters("…")` **只写进了 character 行、没写进 glyph**（日志 `has=True chars=1`），0.8 秒后 TMP 仍把 20 个标签降级成截断。所以改成让资产自带这个字形：

- `SourceHanSansSC-Medium SDF_Dynamic` 在编辑期烘入 U+2026，`LibraryUi.ResolveCjkFont()` 优先用它，不再依赖运行时光栅化。
- 这两份预烘资产的大小和哈希记录在 `Tools/generated-assets.txt`。改动它只需重烘（`-UpdateGeneratedAssets`），不要"还原"回冷状态——还原会让省略号缺陷复现。
- `ResourceCatalogTests.TheShippedProjectFontCarriesTheEllipsisGlyph` 守住这一点：读资产、断言 `HasCharacter('…')` 且 `glyphTable` 非空（只读，不改资产）。
- 两份预烘资产的 **Clear Dynamic Data on Build 都是关的**（`m_ClearDynamicDataOnBuild: 0`）。TMP 自带的 `TMP_PreBuildProcessor` 每次出包前都会清空勾了这一项的动态字体资产的字符表和字形表——以前每次装机都把预烘的省略号清掉、写回磁盘，打出来的包里也就没有它。两份 Base 资产保持勾选。

### 不再需要手动还原（2026-11-14 起）

`Assets/Game/Editor/GeneratedAssetSaveGuard.cs` 让清单里的文件在编辑器里保持提交时的样子：

- **不写盘**：`OnWillSaveAssets` 把这些路径从每次保存里拿掉。Play 模式里 TMP 烘的字形、`FontAssetManager` 启动时的清空与重建，都只发生在内存里。
- **丢弃内存改动**：回到编辑模式时、以及每次出包前（顺序 −100，早于 TMP 的预构建步骤），把这些资产从内存卸载、下次访问时从文件重新读，所以包里装的是提交的版本，而不是这台机器刚烘的缓存。
- **有意重烘**：在 `GeneratedAssetSaveGuard.AllowSaves()` 范围内保存不受限。`FontAssetRebuilder.BuildAssets` 已经包在里面；别的重烘脚本也要这样包。

`GeneratedAssetSaveGuardTests` 守住这三点。下面的还原脚本和检查闸门照旧保留，作为最后一道防线（例如在编辑器外改了文件）。

受管清单只有一处：[`Tools/generated-assets.txt`](../../Tools/generated-assets.txt)（sha256 + 字节数 + 路径）。两道闸门：

```powershell
# 资产在磁盘上变脏（有了保存拦截后一般不会发生）：还原（只会动真正脏了的条目；和清单哈希一致的文件是还没提交的有意重烘，保留不动）
pwsh -NoProfile -File Tools/restore-generated-assets.ps1

# 确实要重新烘（菜单 OpenSekai/Dev/Fonts/Build Source Han Sans Assets 之后）
pwsh -NoProfile -File Tools/verify-structure.ps1 -UpdateGeneratedAssets
```

`Tools/verify-structure.ps1` 发现任一条目与清单不符就返回 1，CI 的 `structure` 作业也会跑它，所以误提交会被拦住。第二条命令把新哈希写回清单，**清单要和字体资产一起提交**——这样"重新烘过字"是一次可见的改动，而不是混在别的提交里。要新增受管资产，往清单里加一行路径即可。

## 常见问题

**为什么新克隆仓库里字体资产只有 6 KB？**
因为图集是 1×1 占位，字形按需烘焙。跑一次游戏后编辑器里的资产会变大，这是正常的，但**不要把变大的版本提交**，见上一节。

**换成思源黑体后正文看起来偏小 / 行距不同？**
先确认 `m_FaceInfo.m_LineHeight` 是否等于 70（与被替换的 Rodin 对齐）；再确认 `m_PointSize` 是 35。两者任一不对都会让换行与基线整体偏移。

**能不能只用一套字体？**
可以，现在就是这么做的：曲库页与打歌都走思源黑体。`LibraryUi.ResolveCjkFont()` 的优先级是 ①项目内预烘的 `SourceHanSansSC-Medium SDF_Dynamic`（自带省略号）②`ResourceCatalog.MediumTtfFont` 在运行时建的 TMP 资产 ③OS 已装字体 ④`Bold SDF_Dynamic` 后备。2026-11 之前第 ① 项指向 `Fonts/NotoSansSC-UI`——一个仓库里并不存在的 Noto 子集，导致那条分支恒返回 null、曲库一直在走后备。

## 相关文档

- [界面与页面系统](../architecture/screen-system.md)
- [打歌运行时](../architecture/live-runtime.md)
- [Unity 6 升级清单](../archive/unity6-upgrade/unity6-upgrade.md)
- [2026-11 重构日志](../changelog/2026-11-refactor-log.md)
