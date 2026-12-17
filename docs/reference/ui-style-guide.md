# 界面美术风格指南

> 目的：记录打歌画面以外全部界面的美术风格、数值和现成部件，写新界面时照着做就能和现有界面一致。
> 适用读者：写界面的开发者（含 AI 助手）、画界面素材的美术。
> 前置条件：能读 C#；知道界面由代码构建，见 [页面系统](../architecture/screen-system.md)。
> 最后更新：2026-12-12（「文案」加「多语言」一节，自查加两条译文相关的项）

## 概述

范围是开屏、首页、曲库、开局前的加载与曲目信息页、结算、服务器、资源包、个人信息、段位、成就、商店、剪辑、设置，以及它们的弹卡和提示。打歌画面、HUD 和收尾演出不在范围内；局内的暂停卡用的是同一套弹卡，按 [弹卡](#弹卡librarymodal) 做。

数值以代码为准。本文的颜色抄自 `UiPalette.cs` 与 `UiThemeCatalog.cs`（`Assets/Game/Runtime/OpenSekai.Game/Shared/UI/`），尺寸抄自 `LibraryTheme.cs` 和 `HomeTheme.cs`，改了代码要同步改这里。没有特别说明时，路径都相对 `Assets/Game/Runtime/OpenSekai/App/UI/`，尺寸单位是 1920×1080 参考分辨率下的画布单位，颜色的百分比是不透明度。

截图中的歌曲、人名、网址和封面都是为本项目虚构和自绘的，可以放心引用。更新办法见 [截图](#截图)。

## 一分钟速览

![首页](../images/ui-style/home.jpg)

1. **深色底，一团光**。底色 `#0C0F14`，光晕颜色跟着当前封面走。不用纯黑，不用图片背景。
2. **扁平**。纯色面、1 单位描边、柔和光晕和投影。不做金属、宝石、羽翼、木纹这类拟物效果。
3. **强调色只有一个**，取自当前封面；没有封面的页面用品牌色或白色主按钮。
4. **控件是药丸**，圆角等于高度的一半。卡片圆角 18 / 24 / 30 / 36，随层级变大。
5. **中文用思源黑体，数字和英文小标题用 Barlow Condensed**。大数字是画面的主角。
6. **层级靠明度**：Ground → Surface → SurfaceRaised，或白色叠 6% / 16%。不靠粗边框。
7. **一屏一个实心主按钮**，其余是半透明药丸；危险操作是半透明红底红字，并且要点两次。
8. **动效短而有弹性**：0.15 / 0.22 / 0.4 秒，按下缩到 0.97，选中用 `OutBack`。
9. **图标和徽章由代码画**，24 格线性图标，白色贴图染色。
10. **文案短、具体、不喊口号**。出错时说原因和下一步。

## 画布与适配

| 项 | 值 |
| --- | --- |
| Canvas | `ScreenSpaceCamera`，每个部分自带一台正交相机，同一时刻只开一台 |
| CanvasScaler | 参考 1920×1080，`MatchWidthOrHeight = 0.5` |
| 手机 2800×1272 的实际画布 | 约 2136×971 单位，高度比参考少 |
| 相机 depth | 曲库 100、首页 101、服务器 102、资源包 103、个人信息 104、段位 105、成就 106、商店 107、剪辑 108，新页面往后排 |
| 页边距 | 左右 64（`Spacing.PAGE_MARGIN`），这也是避开刘海和圆角的办法，没有另做安全区 |

竖向空间紧：设计时按高 872～1080 单位检查。弹卡用 `LibraryModal`，它会自动缩短以适应矮屏；整页布局从底部往上排，让多出来或少掉的高度落在中间的留白。

## 颜色

### 颜色预设

会随主题变的颜色全部放在一份颜色预设里：`UiPalette`（`Assets/Game/Runtime/OpenSekai.Game/Shared/UI/UiPalette.cs`），当前使用的那份是 `UiTheme.Current`。`LibraryTheme.Colors` 和 `HomeTheme.Colors` 里的底色、面、文字、状态、默认强调色和四个部分色都是它的只读视图，写界面时照旧用这两个类，不直接碰 `UiTheme`。下面各表的值是默认预设的值。

- **白色叠层只有一个来源**：`Control`、`ControlActive`、`Hairline`、`Chip`、`CardHighlight` 都是 `Overlay`（默认白色）按固定不透明度得到的；其他不透明度用 `LibraryTheme.Colors.Overlay(alpha)`。投影和压暗用 `Shade(alpha)`（默认黑色）。不要写 `new Color32(255, 255, 255, n)`。
- **不随主题变的颜色**不进预设：难度、ALL PERFECT / FULL COMBO、Ranked、玩法模式、评级、判定、名次，以及奖牌、成就、头像自己的配色。打歌画面里资源包能替换的部分也不归预设管。
- **不要把主题色存进 `static readonly` 字段**，那样换预设后还是旧颜色；需要别名就写成属性（`private static Color32 Tint => HomeTheme.Colors.Violet;`）。
- 代码构建的页面在构建时读颜色，换预设后要重建才会变；prefab 里的图形挂 `UiPaletteTint`，启用时和换预设时自己更新（曲目信息页由生成器挂好）。

### 主题

商店卖 12 套主题（`Sekai.UiThemes` 是价目表，`Themes/UiThemeCatalog.cs` 是它们的样子）。一套主题 = 一份颜色预设 + 一份皮肤（`UiSkin`）。

| 主题 | id | 价格 | 改了什么 |
| --- | --- | --- | --- |
| 樱霞 · 薄荷 · 琥珀 · 深海 · 暮紫 · 绯红 · 石墨 · 极夜 | `sakura` `mint` `amber` `abyss` `dusk` `crimson` `graphite` `midnight` | 3000 | 只换色 |
| 切面 | `facet` | 10000 | 角一刀切平（`UiCorner.Cut`），圆角 ×0.6，按钮的角是高度的 0.3 |
| 方块 | `block` | 10000 | 圆角最大 6，描边 2 单位 |
| 票根 | `ticket` | 10000 | 四角各咬掉一个圆（`Scoop`），圆角 ×0.55 |
| 叶片 | `leaf` | 10000 | 左上、右下大圆角，另两角近乎直角（`Leaf`），圆角 ×1.25 |

- **配色不是逐个颜色写的**：底色、面和文字由默认预设整体转到主题的色相（`UiThemeCatalog.Tinted`，再给一个饱和度倍数和暗部明度倍数），所以每套主题各层之间的明度台阶和默认外观一样；手工挑的只有强调色、三个部分色和字标色。金色在所有主题里都是金币的金色。
- **皮肤只改默认模版**：`LibraryTheme.Radius` 里的具名圆角（`CHIP` / `COVER_SMALL` / `ROW` / `PANEL` / `CARD`、`HomeTheme.Layout` 的两个）、药丸（`Radius.Pill(height)`，按钮、输入框、标签、分段、开关都走它）和 `LibraryWidgets.Outline` 的描边粗细。用字面半径画的东西（插画、奖牌、头像、圆点、圆盘）不变。
- **写新界面时**：框用具名圆角，药丸用 `Radius.Pill(height)`，不要写 `height * 0.5f`。切角的皮肤会把这些值返回成负数（`LibraryShapes` 按符号决定怎么切），拿它做布局运算前先取绝对值，放大缩小用 `Radius.Grow`。
- **换主题的时机**：`UiThemeCatalog.Apply(id)` 换颜色和皮肤；页面在构建时读它们，所以商店里点「使用」后 `HomeScreen.Rebuild()` 把首页、各部分和曲库整个重建，再回到商店。启动和打歌回来时 `LibraryEntryPoint` 按存档（`LiveSettingData.UiThemeId`）应用。金币被收回、主题不再拥有时，和动态背景一样退回默认。
- 加一套主题：在 `Sekai.UiThemes` 加 id 和价格，在 `UiThemeCatalog.Build` 加它的样子，在 `ShopCopy.Theme` 加名字和说明。id 不改名、不复用。

### 底色与面

| 名称 | 值 | 用途 |
| --- | --- | --- |
| `Ground` | `#0C0F14` | 页面底色、相机清屏色、过场幕布、系统启动画面 |
| `Surface` | `#151A22` | 曲库行、弹卡 |
| `SurfaceSelected` | `#222A36` | 选中的曲库行 |
| `SurfaceRaised` | `#1B222C` | 下拉列表、提示条 |
| `HomeTheme.Card` | `#171C27` | 首页卡片和个人 / 段位 / 成就 / 资源包的大卡 |
| `Control` | 白 6% | 一切次级控件的底：圆按钮、输入框、设置分组、列表行 |
| `ControlActive` | 白 16% | 获得焦点的输入框、关着的开关、弱选中的标签 |
| `HomeTheme.Chip` | 白 7% | 首页的标签条、卡片状态标签 |
| `Hairline` | 白 8% | 1 单位描边和分隔线 |
| `CardHighlight` | 白 6% 渐隐 | 大卡顶部 140 单位高的一层光 |
| `CoverPlaceholder` | `#252C38` | 没有封面时的底 |
| `Scrim` | `#06080C` 77% | 弹卡后面的遮罩 |

曲库右侧的成绩卡和谱面详情页的内容卡要透出背景光晕，用 `CardGlass`（`#10141B` 72%）。

### 文字

| 名称 | 值 | 用途 |
| --- | --- | --- |
| `TextPrimary` | `#F2F4F7` | 标题、数值、按钮文字；也是白色主按钮的底 |
| `TextSecondary` | `#C5CEDA` | 次要正文、图标 |
| `TextMuted` | `#9AA6B5` | 说明、小标题、占位文字 |
| `TextOnAccent` | `#0C0F14` | 强调色或白色按钮上的文字 |

不要再造灰阶。禁用态用 `CanvasGroup.alpha = 0.38`，不可玩的曲目整行 0.6。

### 状态

| 名称 | 值 | 用途 |
| --- | --- | --- |
| `Warning` | `#F5C451` | 缺少音频等不致命的问题 |
| `Danger` / `DangerSurface` | `#F58080` / 同色 14% | 删除、失败、错误原因 |
| `Success` | `#7BD88F` | 已下载、已拥有、剩余生命充足 |
| 通过 | `#FFCE78` | 段位通过（`DanCopy.Pass`） |

### 强调色与光晕

`JacketPalette.From` 从封面取一个主色相，鲜艳的像素权重更大：

- **Accent**：同色相，饱和度夹到 0.28～0.45，明度 1。用于选中描边、等级数字、进度、主按钮底。
- **Glow**：同色相，饱和度 ×1.2 夹到 0.45～0.8，明度 0.55。用于背景光晕。
- 饱和度低于 0.08 的封面用中性色 `#C4CCD8` / `#343A44`。没有封面时用默认 `#9DB8FF` / `#25345C`。

页面背景是两团 `LibraryShapes.Glow()`：主光 1900×1900，中心在右上角内 (380, 340)，62%；副光 1100～1200，在底边，强调色 8%～10%。换封面时用 0.4 秒过渡。同一套规则在 `MusicInfoView` 里有一份，改的时候一起改。

### 品牌色

| 名称 | 值 | 用在 |
| --- | --- | --- |
| `Periwinkle` | `#789CFF` | 服务器、音效 |
| `Violet` | `#AC92FF` | 段位、打击特效、首页提示条 |
| `Rose` | `#FF96D2` | 资源包（该部分的强调色）、音符皮肤 |
| `Gold` | `#FFC670` | 成就 |
| 字标强调 | `#C2AEFF` | 字标里的 ATLAS |

新增的部分先从这四个里挑；挑不到再按相近的明度和饱和度加一个。

### 内容语义色

| 组 | 颜色 |
| --- | --- |
| 难度 | EASY `#7BD88F` · NORMAL `#7CC8F5` · HARD `#F5C451` · EXPERT `#F59A9A` · MASTER `#CDA6F5` · APPEND `#F2B0DE`（`Colors.Difficulty`） |
| ALL PERFECT | 粉 `#FF92D6` → 紫 `#BA9EFF` → 青 `#70E0FF`（`AllPerfectStops`），字 `#24123A` |
| FULL COMBO | 上 `#FFEEB0` → 下 `#FFB054`，字 `#4A2604` |
| Ranked | 上 `#FFF7DE` → 下 `#FFD27A` |
| 评级 | 星尘 `#96A3BA` · 新星 `#6ED6C0` · 流星 `#7AB6FF` · 银河 `#B692FF` · 星海 `#FF84C8` · 天穹 `#FFC670` · 寰宇 ALL PERFECT 棱镜（`RankingTiers`） |
| 判定（段位） | PERFECT `#FFCE78` · GREAT `#FF8CBA` · GOOD `#7AB6FF` · BAD `#7BD88F` · MISS `#9AA6B5`（`DanCopy.JudgeColors`） |
| 名次 | 金 `#FFD678` · 银 `#D6DEEB` · 铜 `#E8AA80` |

彩色小标签的写法是**同色字 + 同色 13% 底**（`PackWidgets.Tag`）；需要强调时反过来，实心底配深色字。

## 文字

| 角色 | 字体 | 字号 | 例子 |
| --- | --- | --- | --- |
| 首页大标题 | 思源黑体 Bold | 96（大卡）/ 54（小卡） | 曲库、服务器 |
| 详情标题 | Bold | 46（`DETAIL_TITLE`） | 曲名，最多两行 |
| 页标题 | Bold | 40（`PAGE_TITLE`） | 顶栏 |
| 弹卡标题 | Bold | 34 | 谱面详情 |
| 行标题 | Bold | 26（`ROW_TITLE`） | 曲库行 |
| 正文 / 控件 | Medium | 20～24（`BODY` = 20） | 按钮、设置项 |
| 说明 | Medium | 16～18（`CAPTION` = 18） | 小标题、单位 |
| 眉题 | Barlow Condensed，字距 18～30 | 20～24 | LIBRARY、RANKING SCORE |
| 难度、RANKED、判定名 | Barlow Condensed，字距 1.5～6 | 14～22 | MASTER、PERFECT |
| 大数字 | Barlow Condensed | 30～66；首页 Ranking Score 112，结算分数 124、评级字母 176 | 994,065 |

- 创建文字一律用 `LibraryWidgets.Label`（单行、省略号）或 `LibraryUi.CreateText`（可换行）。外部来的文字（曲名、昵称、服务器文本）用 `PackWidgets.UserLabel` 或关掉 `richText`。
- 窄体用 `LibraryUi.UseCondensedFont`；带字距用 `UseSpacedCondensedFont`。**不要直接改 `characterSpacing`**，会触发 C# 检查，原因见 [字体](fonts.md#运行时-ui-的字距)。
- 眉题用全大写英文，颜色是该部分的色；中文标题永远是白色。
- 数字用千分位，`ToString("N0", InvariantCulture)`；没有值写 `—`。
- 字号按上表取，别用介于两档之间的新值。

## 间距、圆角与尺寸

| 类 | 值 |
| --- | --- |
| 间距 | 4 / 8 / 16 / 24 / 32，页边 64 |
| 圆角 | 标签 8（`CHIP`）· 小封面 12 · 行与设置分组 18（`ROW`）· 弹卡、大封面、成绩卡 24（`PANEL`）· 内容大卡 30 · 首页主卡 36 · 药丸 = 高度 ÷ 2 |
| 按钮高 | 88 页面主按钮 · 76 弹卡按钮 · 72 顶栏 · 52～64 行内 · 46～48 最小 |
| 行高 | 曲库 100 · 设置 72 · 历史 96 · 段位 112 · 资源包 116 · 成就 172 |
| 封面 | 行内 72 · 弹卡 64 · 加载 300 · 详情 380～440 |
| 大卡内边距 | 首页 44 / 56 · 内容卡 32～36 · 弹卡 40 |
| 最小触控 | 44 |

## 形状、投影与图标

全部由 `LibraryShapes` / `HomeShapes` 在运行时生成白色贴图再染色，以 2 倍画布尺寸绘制，圆角形状是九宫格。**新界面不导入 PNG 切图。**

| 要什么 | 用什么 |
| --- | --- |
| 实心圆角 | `LibraryWidgets.Panel(name, parent, radius, color)` |
| 1 单位描边 | `LibraryWidgets.Outline(panel, radius)`；其他粗细用 `LibraryShapes.Ring` |
| 投影 | `LibraryWidgets.Shadow(rect, radius, blur, drop, opacity)` |
| 光晕 | `LibraryShapes.Glow()`，放大并降低不透明度 |
| 横幅（两端渐隐） | `LibraryShapes.Band()`；大面积半透明用 `DitheredBand` 防色带 |
| 渐隐 | `HomeShapes.FadeUp`（上实下虚）、`FadeDown`（下实上虚）、`FadeRight`（左实右虚） |
| 六边形、箭头 | `LibraryShapes.Hexagon / Chevron` |
| 图标 | `LibraryWidgets.Icon(parent, LibraryIcon.X, color, size)` |

投影三档：封面和大卡 28 模糊 / 下移 4 / 25%（`CoverShadow`）；选中的行 24 / 8 / 39%；弹卡 56 / 18 / 67%。

图标在 24×24 的格子里画，线宽约 2.1，圆头，无填充（爱心、锁、播放除外）。按钮里图标约为按钮高的 0.36～0.42。现有 30 个，见 `LibraryIcon`；要加就在 `LibraryShapes.IconDistance` 里用线段和圆拼，不从图标库下载。

大面积的深色渐变要加抖动，贴图不压缩，否则手机上会出色带。

## 部件

新界面先从这里拿，拿不到再写新的，并放进对应的 `*Widgets`。

| 部件 | 入口 | 要点 | 近照 |
| --- | --- | --- | --- |
| 顶栏 | `ServerWidgets.TopBar` | 高 120；左：返回圆钮 72、标题、副标题；右：从右往左排设置和页面按钮 | [图](../images/ui-style/part-topbar.jpg) |
| 圆图标钮 | `ServerWidgets.IconButton`、`PackWidgets.SmallIconButton` | `Control` 底 + 描边，图标 `TextSecondary` | 同上 |
| 主 / 次按钮 | `LibraryWidgets.PillButton`、`ServerWidgets.LabelledButton`（带图标） | 见 [按钮配色](#按钮配色) | [图](../images/ui-style/part-buttons.jpg) |
| 输入框 | `LibraryWidgets.TextField`、`DanWidgets.NumberField / MultiLineField` | 药丸 + 描边；获得焦点变 `ControlActive`；出错 `DanWidgets.SetFieldError` 把描边变红 | [图](../images/ui-style/server-add.jpg) |
| 下拉 | `LibraryDropdown.Create`；动作菜单 `AttachActions`；排序加 `SetDirection` | 列表圆角 20、选项高 52，当前项强调色加对勾，点空白处关闭。排序的列表顶部有「升序 / 降序」分段，按钮右端用方向箭头代替 V 形箭头 | [图](../images/ui-style/part-dropdown.jpg) |
| 分段（强选中） | `LibrarySettingRows.AddSegmented`、曲库的列表 / 网格切换 | 白底深字滑块 | [图](../images/ui-style/part-tabs.jpg) |
| 页签（弱选中） | `HomePageTabs` | `ControlActive` 滑块、白字，随手势连续移动 | [图](../images/ui-style/profile-best30.jpg) |
| 分组标签条 | `LibraryGroupBar` | 高 48，横向滚动，选中白底深字，后跟数量 | [图](../images/ui-style/library-grouped.jpg) |
| 设置分组 | `LibrarySettingRows`：开关、步进、毫秒、分段、下拉、链接、文本、数值、多选 | 灰色小标题 + 圆角 18 的组，行高 72，行间细线 | [图](../images/ui-style/part-settings.jpg) |
| 曲目行 / 格 | `LibraryRowCell`、`LibraryTileCell`、`SonolusLevelCard` | 虚拟列表 `VirtualListView`，滚动中不做入场动画 | [行](../images/ui-style/part-rows.jpg) · [格](../images/ui-style/part-tiles.jpg) |
| 内容大卡 | `HomeCardFrame`；各页的 `Card()` | 圆角 30，`HomeTheme.Card`，顶部一层光，描边画在最上层 | [图](../images/ui-style/home.jpg) |
| 标签 | `ServerWidgets.Chip`、`PackWidgets.Tag` | 宽度跟文字；外部文本会很长时由调用方截断 | [图](../images/ui-style/part-chips.jpg) |
| 成绩标记 | `LibraryAwardBadge`、`LibraryRankedTag` | 只在 FC / AP / Ranked 时出现 | [图](../images/ui-style/part-rows.jpg) |
| 操作行 | `LibraryActionRow` | 高 104，圆底图标 + 标题 + 一行说明 + 箭头，支持两次确认 | [图](../images/ui-style/part-armed.jpg) |
| 提示条 | `UiToast` | 底部药丸，高 64，停 2.2 秒；文字超过 1000 宽或自带换行时在同宽的卡片里换行，卡片随行数加高（顶到页面上沿就以「…」收尾），两行起按行数延长停留，最多 10 秒 | [代码](../../Assets/Game/Runtime/OpenSekai/App/UI/UiToast.cs) |
| 就地提示 | `LibraryDetailPanel.ShowHint` | 按钮旁的小药丸，解释为什么点不了 | [图](../images/ui-style/part-hint.jpg) |
| 加载 / 空 / 失败 | `ServerStatusView` | 居中一行字；加载时呼吸，失败时给「重试」 | [空列表](../images/ui-style/server-empty.jpg) |
| 滚动区 | `ServerWidgets.VerticalList`、`PackWidgets.Scroll` | 弹性 0.12，减速 0.135；加透明底图让空白处也能拖 | — |

### 按钮配色

| 角色 | 底 | 字 | 用在 |
| --- | --- | --- | --- |
| 主按钮（有封面） | 封面强调色 | `TextOnAccent` Bold | 开始演奏、游玩、重试 |
| 主按钮（无封面） | `TextPrimary` | `TextOnAccent` Bold | 添加服务器、保存、开始挑战、导出备份 |
| 次按钮 | `Control` + 描边 | `TextPrimary` | 取消、下载、试听 |
| 危险 | `DangerSurface` | `Danger` | 删除、卸载、清空 |
| 不可用 | `Control` | `TextSecondary`，文字直接写原因 | 无法演奏 · 缺少音频文件 |
| 可点但被拦 | 白 3% | `TextMuted` 55% | 点了用就地提示说明原因 |

一块区域只放一个实心按钮，放在右下角。弹卡里「取消」在左、主按钮在右。

### 选中态

| 对象 | 选中时 |
| --- | --- |
| 列表行 | 底 `SurfaceSelected`，2 单位强调色描边，投影，右移 14 |
| 网格 | 封面外 4 单位强调色环，放大 1.02，标题变强调色 |
| 竖排卡片（资源包、段位） | 描边和底染该项的颜色，右上角一个实心小标签（使用中、佩戴中） |
| 下拉选项 | 强调色文字 + 对勾 |

## 页面骨架

### 整页

1. 相机、Canvas、底色、两团光晕（见 `ServerScreen.Build`）。
2. `PageHost`：一页一个 `CanvasGroup`，推入时滑动。
3. `ModalLayer`：弹卡。4. `Overlay`：下拉列表。5. `UiToast`。6. 幕布。

顶栏占 120，正文从 128 开始，左右各让 64，底部让 40～76。

### 三种布局

| 布局 | 比例 | 用在 |
| --- | --- | --- |
| 列表 + 详情 | 左 48%，右从 52% 开始 | 曲库 |
| 资料卡 + 列表 | 左固定 560～640，间距 28，右侧占满 | 个人信息、段位、成就、资源包（600 / 32） |
| 封面 + 内容 | 左封面 420～440，间距 56～72，右侧堆叠 | 结算、谱面详情 |

左边放「是谁 / 选了什么」，右边放「内容和操作」。主操作总在右下。

### 弹卡（`LibraryModal`）

![设置弹卡](../images/ui-style/settings.jpg)

- 标题区高 112，内边距 40，右上角 64 的关闭圆钮；点遮罩等于关闭。不能随手关掉的（导入中、准备挑战）传 `onClose: null`。
- 常用尺寸：确认 / 操作 780×380～492 · 单列内容 940～1120 宽 · 双列表单 1240×860～900 · 设置 1360×700（标题栏带标签页） · 编辑器与大预览 1500～1640 宽。
- 内容高度不定时用 `FitToBody`。按钮高 76，贴弹卡底边。
- 打开：遮罩和卡片 0.22 秒淡入，卡片从 0.96 弹到 1。关闭是立即的，这样连续换卡不会重叠。例外是导入导出文件的加载卡（`FileTaskPanel`）：第一帧就完整显示，因为系统选择器启动时画面会停住。

### 列表的四种状态

加载、空、失败、有内容都要做。空状态要给出下一步：一句话加一个按钮（[服务器空列表](../images/ui-style/server-empty.jpg)），或至少说明为什么空（[搜索无结果](../images/ui-style/library-empty.jpg)）。

## 动效

| 名称 | 秒 | 缓动 | 用在 |
| --- | --- | --- | --- |
| `FAST` | 0.15 | `OutCubic` / `OutQuad` | 按下、下拉展开 |
| `STANDARD` | 0.22 | `OutCubic`，选中用 `OutBack` | 弹卡、选中、开关、幕布落下（`InCubic`） |
| `SLOW` | 0.4 | `OutQuad` | 光晕换色、幕布升起 |
| 推页 | 0.28 | `OutCubic` | 新页从 64 单位外滑入并淡入，旧页反向移 32 并淡出 |
| 卡片展开 / 收回 | 0.46 / 0.55 | 见 `HomeView` | 首页卡片长成整页、缩回原位 |
| 首页翻页 | 0.42 | `OutCubic` | 跟手，划过 18% 或快速一拨就翻 |
| 卡片入场 | 0.62，错开 0.07 | `OutCubic` | 上升 56 单位 |
| 列表入场 | 0.22，错开 0.025 | 淡入上移 14 | 只在列表第一次出现时，最多 16 项 |
| 数字滚动 | 0.5～0.9 | `OutCubic` | 分数、统计 |

- **按下**：按钮缩到 0.97，大卡和行 0.985，小卡 0.975；松手用 `OutBack` 弹回。挂 `LibraryPressFeedback`，按钮的 `transition` 一律 `None`。
- **警告抖动**：危险行第一次点击左右转 1.6°，0.36 秒；未开放的首页卡横向抖 14 单位。
- **切换部分**：卡片放大铺满并过渡到 `Ground`，目标页从同色幕布里升起；返回时反过来。两页之间永远隔着一块纯 `Ground`。[中途一帧](../images/ui-style/home-handoff.jpg)
- **待机动画**要轻：光点、地球仪、卡扇、徽章上下浮动 8 单位。放进自己的子 Canvas，避免整页重批。
- 较长的演出（开屏、结算、段位认定、成就解锁）写成**时间的纯函数**，用一条 LitMotion 推进。点屏幕跳到结尾，截图工具能停在任意帧。
- 首页和服务器、资源包、个人、段位、成就、商店、剪辑都用 `HomeMotion.Scheduler`（不受 `timeScale` 影响，截图时可换成手动时钟），新页面也用它。持有的 `MotionHandle` 在重播、隐藏和销毁时取消，见 [动画入口规范](../coding-standards/11-animation.md)。

## 音效

每个可点的东西都要有声音，从 `UiCue` 里选，不加新音频。

| 动作 | `UiCue` |
| --- | --- |
| 普通按钮 | `Press` |
| 选中一项、切标签 | `Select` |
| 开关 | `ToggleOn` / `ToggleOff` |
| 下拉 | `Expand` / `Collapse` |
| 弹卡 | `Open` / `Close` |
| 前进 / 返回 | `Forward` / `Back` |
| 开局 / 再来 / 取消 | `Start` / `Retry` / `Cancel` |
| 危险操作：第一次 / 执行 | `Warning` / `Delete` |
| 结果 | `Success` / `Error` / `Achievement` |
| 点了但不行、到头了 | `Blocked` |

声音由处理函数自己决定时，按钮的 `sound` 传 `UiCue.None`，避免响两次。

## 文案

- 按钮 2～4 个字，动词开头：导入、下载、再次挑战。进行中加省略号：正在加载…、刷新中…。
- 标题说是什么，副标题说一句用处或状态。并列信息用 ` · ` 隔开，变化用 ` → `，减号用 `−`。
- 出错写原因和下一步，不道歉、不用感叹号：「无法连接服务器，请检查网络」。
- 危险操作两步：第一行变成「再点一次确认删除」，第二行「此操作无法撤销」。
- 引用界面上的名字用「」。中文和英文、数字之间留空格。
- 时间一周内写相对时间（刚刚、3 小时前、2 天前），更早写 `2026-11-18`。
- 英文只用在眉题、判定、难度、评级和专有名词（Best 30、Ranking Score）。
- 跨页面的用词查阅[玩家可见术语](glossary.md#玩家可见术语)。
- 一个部分的文案集中放在 `*Copy.cs`（`ResultCopy`、`DanCopy`、`ProfileCopy`、`AchievementCopy`）。

### 多语言

界面有十二种译文，中文原文就是键（[ADR 0008](../decisions/0008-gettext-localization.md)）。写新文案时照下面几条，完整规则和原因见[多语言支持计划](../plans/localization.md#文案写法规范)。

- 文案走 `L.T` / `L.TC` / `L.N` / `L.Eyebrow`，不在静态字段初始化器里调用（那时语言还没加载）。
- 不拼句子：`"共" + n + "首"` 写成 `L.T("共 {0} 首", n)`；一句话不拆进两个标签。数量用 `L.N`，中文不分单复数也要用。
- 列表、分句逗号、冒号、括号不写死中文标点，用 `UiText.List`、`UiText.Quoted` 和 `Punctuation`。译文不能在首尾加空格，拼接处的空格只能由代码按语言给。
- 同一个中文词在两处意思不同时（「收藏」作动作和作标签），改用两个不同的词，或用 `L.TC` 加上下文；否则所有语言只能译成同一个词。
- 眉题的英文单词走 `L.Eyebrow`，见[多语言支持计划](../plans/localization.md#英文点缀眉题)。
- 宽度按最长的译文留：固定宽度的按钮、页签、标题接 `LibraryUi.FitWidth`（放不下先缩到 75%，再省略），改字号用 `LibraryUi.SetFontSize`。图标挨着文字时按文字的实际宽度放，不写死偏移（曲库开始按钮的 ▶ 就是这样修的）。德语、法语和俄语通常比中文宽一倍以上。
- 字距只走 `LibraryUi.SetTextSpacing` 或 `SetLetterSpacing`：前者在拉丁、西里尔字母语言里自动归零。
- 改完跑 `Tools/l10n-extract.ps1` 更新译文文件，再按[翻译工作流](../operations/l10n-translation-workflow.md)补译。

## 插画与徽章

![个人评级徽章](../images/ui-style/ranking-badges.jpg)

共同的语言：**几何形 + 染色面 + 实线 + 菱形 + 光点**。画法都是纯数学（有向距离场或三角网格），不依赖 Unity 类型，能在后台线程画、能测试。

| 东西 | 代码 | 规则 |
| --- | --- | --- |
| 品牌标 | `Home/BrandArt.cs` | 「A」是透视轨道，横杠是判定线，环是轨道。不改比例，不加字 |
| 首页插画 | `Home/HomeCards.cs`、`HomePlayerCards.cs`、`HomeShopArt.cs`、`HomeClipArt.cs`、`HomeMultiplayerCard.cs` | 只用现成形状拼：地球仪、卡扇、段位牌、奖牌、小店、剪辑波形、多人房间。小卡在右侧 280×280；主卡的插画铺满右半张卡、越出上下边 |
| 评级徽章 | `Result/RankingCrestArt.cs` | 六边形。到银河为止每级加一样东西；星海起换质感（加粗的平涂外框、切面星），每级只多一样自己的东西 |
| 成就奖牌 | `Medals/SpecialPlateArt.cs` 与各系列的 `SpecialPlateArt.<系列>.cs` | 长方形，和评级区分开。成就奖牌不再分全局的阶：每个系列一套自己的牌面、边框和图案。寻常成就最高一级也只到中档的丰富程度（皆传、真·皆传和三块特殊奖牌是极高难度的成就，特效丰富是有意的，不作参照）；级与级差别要大，低级明显更简单、配色更素（只降低对比度：提亮暗部、把明暗压平，色相和饱和度不变，不调暗也不变灰），每升一级同时多一样东西、对比度向系列的完整配色走一步（细则见 [成就奖牌绘制简报](medal-art-brief.md)）。只有稀有的（原虹阶及以上，`AchievementGoal.MedalRare`）会动，其余整块静止；例外是皆传、真·皆传的 VII、VIII，各有一个简单的动态（皆传一道沿框跑的光，真·皆传框上的颜色缓缓流动）。皆传、真·皆传按难度各分三段：I–VI（Lv.26–31，不算难，按寻常成就画：金色菱形与紫色晶石（比 VII 的水晶粗朴），每级多一颗）、VII–X（Lv.32 起才见难度：每级一座峰或一块晶体；VIII 起配色逐级向 α 过渡）、Lv.36–39（人类极限，最隆重的一套，四级各是一幅画）：α 把 X 的一排峰与晶体聚成一座主峰、一块巨晶；ω 是换成危险色、不断变色的 α，套着一道断开的限制环；第 13 级换成全新主题，皆传是一颗翻滚着等离子的太阳、真·皆传是银河系，图案代替等级字母；第 14 级更像彩蛋：没有牌，整块奖牌就是屏幕上撕开的一道裂缝，皆传的裂缝里是纯黑、真·皆传的是白光，碎屑不断被吸进去，等级是不停变换的乱码。除旧版奖牌（五万键之路等）沿用下一行的阶框外，所有成就系列都已单独画出；段位牌仍用自己的五种模板 |
| 段位奖牌 | `Medals/MedalArt.cs` | 玩家自建的段位用现成模版：初阶 → 进阶 → 高阶 → 星阶 → 虹阶逐级加框线和菱形，虹阶走棱镜色，都不动 |
| 奖牌图案、头像 | `Medals/MedalEmblemArt.cs`、`Profile/AvatarArt.cs` | 扁平，主色加同色浅调，白色只留给「亮着」的那一处。头像越难得颜色越全，见下文 |

新增或升级一档时：从现有那一档长出来，保持比例和配色，先出一张离线对照图再接进游戏。走过的弯路：斜面金属、宝石、翅膀都因为像另一个产品被否了。成就奖牌的离线对照图用 `pwsh -NoProfile -File Tools/medal-lab.ps1 -Series <系列> -Out <png>` 出：不开 Unity，把一个系列每一级在奖励面板、个人信息、选择器（含未取得）、首页小牌、奖励缩略图、图案和圆盘上的样子画在一张图里，会动的再按几个时刻画出动态，并报告顶点数、牌面亮度与彩度、边框亮度和越界。

奖牌面的算法：面 = `Card` 向主色混 26%，左侧色带 27%，描边 75%；未取得时主色向 `TextMuted` 混 75%。头像：底 = `Surface` 向主色混 16%，从上往下一层 36% 的主色渐隐，描边 82%。

头像的配色随得到的难度逐级变全。免费的、1000 金币的和高阶及以下奖牌给的只用主色和它的浅调；3000 金币的和星阶奖牌给的，画里的东西用它本来的颜色（石墨、黄铜、胡桃木、镀铬、纸、黄月亮），主色退到底和一两处点缀，整张两到三个色相；10000 金币的和虹阶、特殊奖牌给的是全彩，多半画一层自己的天空（`AvatarArt.Backdrop`，自下而上两色渐变）盖住底和渐隐，只有描边还是主色。折光之眼连描边也换成白昼折光奖牌那样的渐变边：外圈一道线、里面紧贴一道细线，都从顶部的红经过五色渐变到底部的紫，上面再叠一层和奖牌边框一样的白色渐变，左边最白，过了中线就淡没（`AvatarArt.DrawRim`，画在头像遮罩外面）。眼里的细节也只用光：天上一暖一冷两团光晕和五色的小光点，彩带上下各一道淡淡的光弧（两颗菱形落在弧顶），中心一个十字星芒，横向穿出彩带、在两个眼角各闪一下，竖向只到彩带里，中间的白环外再围一圈光点。第七束光的细节也跟着舞台走：每道彩色光束中间一根亮线，光里飘着几粒尘，空中散着六片各一色的彩纸（不落在同色的光束里），光从票根顶边漫出来、正中闪一下，票根里印一道细金线，票根下面一排七盏脚灯，颜色和光束一一对应。无瑕星图也按虹阶全彩画：深蓝夜空里的黄铜星盘，外圈刻度、四正方位各一颗菱形，背后一道玫红到青的银河，星座连线用银色，每颗星按真实恒星的颜色各发各的光（`_starHues`）。Ranker 是一顶王冠悬在一枚小的寰宇徽章上方，取「排在最前面的人」的意思：王冠三个尖，每个尖从尖顶到底边中点切成明暗两半（和徽章的切面星同一种画法），尖顶各一颗白色宝石，底下一条冠带镶三颗菱形；王冠从左到右走加深的 ALL PERFECT 粉—紫—青（`AvatarArt.Sweep`）。下面的徽章是寰宇徽章的简化：压暗的牌面、左上受光的斜面金属边和中心一颗星，不画外框、光芒和轨道。天上一团粉、一团青的光，周围散几颗四角星。两张的小星点都用 `AvatarArt.Specks` 撒。材质色是 `AvatarArt` 里的共用色（`_graphite`、`_silver`、`_gold`、`_cream`、`_rose`、`_cyan` 等），新画的头像先从里面挑。

对照图：[奖牌各阶](../images/ui-style/medal-tiers.jpg) · [普通系列](../images/ui-style/medal-series.jpg) · [特殊奖牌](../images/ui-style/medal-special.jpg) · [头像](../images/ui-style/avatars.jpg) · [评级升级动画](../images/ui-style/ranking-upgrade.jpg)

## 各界面

正文只放主要画面，其余点链接看。

### 开屏与首页

开屏：音符落到判定线，轨道收拢成品牌标，字标淡入，标飞进首页左上角。时间线见 [首页、开屏与品牌标](../architecture/home-and-brand.md)。[落下](../images/ui-style/splash-fall.jpg) · [命中](../images/ui-style/splash-hit.jpg) · [字标](../images/ui-style/splash-wordmark.jpg)

首页三页，底部页签是「更多」「游玩」「个人」，开在「游玩」。每页一张主卡（占宽 58.5%）加右侧上下两张小卡，间距 24。卡片的固定结构：英文眉题（部分色）→ 大标题 → 一句说明 → 底部状态；右侧是插画。主卡文字压在一块实心底上，向右渐隐进插画。背景是三团缓慢漂移的品牌色极光加上升的光点。[第二页](../images/ui-style/home-player.jpg) · [滑动中](../images/ui-style/home-swipe.jpg) · [关于](../images/ui-style/about.jpg)

### 曲库

![曲库列表](../images/ui-style/library-list.jpg)

左边列表，右边详情：封面与曲目信息、最佳成绩、操作行。整页的强调色和光晕跟着选中的封面变。行内从右到左固定为等级、难度、RANKED、FC/AP；网格里四个角各放一种：左上 RANKED、左下 FC/AP、右下难度与等级、右上缺失提示。

[网格](../images/ui-style/library-grid.jpg) · [分组](../images/ui-style/library-grouped.jpg) · [另一种封面色](../images/ui-style/library-accent.jpg) · [缺音频](../images/ui-style/library-missing.jpg) · [无结果](../images/ui-style/library-empty.jpg) · [成绩卡](../images/ui-style/part-record.jpg) · [谱面详情 Ranked](../images/ui-style/library-details-ranked.jpg) / [Unranked](../images/ui-style/library-details-unranked.jpg) · [规则长文](../images/ui-style/library-rules.jpg) · [操作卡](../images/ui-style/actions.jpg) · [二次确认](../images/ui-style/part-armed.jpg) · [设置](../images/ui-style/settings.jpg) · [设置子页](../images/ui-style/settings-trace.jpg)

### 加载与曲目信息页

加载页居中：封面 300、曲名、当前步骤、不定进度条、取消。它也是进入打歌的幕布。曲目信息页（`MusicInfoView`）用同一套底色、取色和难度标签，但布局在 `FrontUIView.prefab`，由菜单 `OpenSekai/Art/Rebuild Music Info Page` 生成，不要手改 prefab。[加载](../images/ui-style/loading.jpg) · [曲目信息](../images/ui-style/music-info.jpg)

### 结算

![结算 ALL PERFECT](../images/ui-style/result-all-perfect.jpg)

左封面右内容的顺序为奖项大字（FC 金色、AP 棱镜色并带光晕）→ 评级字母和分数 → 判定条 → 本局积分与 Ranking Score 卡 → 右下「重试」。开场约 2.5 秒（升级时约 3.3 秒），点屏幕跳过。

手动演奏的结算右侧有两页，「重试」左边的页签「总评 / 延迟统计」或横滑切换，封面列和操作行不动。翻页不整页平移：离开的一页漂移 120 单位并淡出，进来的一页反向漂入，免得奖项光晕在列边被切断；跟手、松手判定沿用首页翻页的 18% 与快拨速度。「延迟统计」上面是偏早、偏晚、平均偏移、标准差、滑反（方向划错、PERFECT 降成 GREAT 的划键，即局内的 FLICK MISS；谱面没有划键时写 `—`）、统计键数的数字条，下面是 8 ms 一柱的命中偏移分布：柱按多数命中的判定档上色，峰值柱不透明、数字加粗，刻度负数用 `TimingEarly`（冷）、正数用 `TimingLate`（暖），白线是本局平均。柱子在第一次翻过去时从中间向两边长出（0.45 秒，错开 0.02 秒）。命中够 30 次时右上给一句判定延迟的调整建议，变速游玩不给。自动演奏和没能开局的结算没有这一页。

[普通](../images/ui-style/result.jpg) · [FULL COMBO](../images/ui-style/result-full-combo.jpg) · [失败](../images/ui-style/result-failed.jpg) · [自动](../images/ui-style/result-auto.jpg) · [成绩未保存](../images/ui-style/result-save-failed.jpg) · [没能开局](../images/ui-style/result-load-error.jpg)

### 服务器

列表是三列卡片（高 312）；Sonolus 的首页栏目和全部谱面都是两列谱面卡（高 220，`Surface` 底、圆角 18）：左边 188 的封面按曲库网格的做法挂难度与等级、AP / FC 和已下载标记，右边上行作者、引擎和 RANKED，下面居中 34 号曲名、曲师和一行标签；详情页与结算同一种布局，多三个标签页。服务器给的文字一律当纯文本。[空列表](../images/ui-style/server-empty.jpg) · [列表](../images/ui-style/server-list.jpg) · [添加](../images/ui-style/server-add.jpg) · [栏目](../images/ui-style/server-sections.jpg) · [全部](../images/ui-style/server-all.jpg) · [高级搜索](../images/ui-style/server-search.jpg) · [详情](../images/ui-style/server-level.jpg) · [社区](../images/ui-style/server-level-community.jpg) · [排行榜](../images/ui-style/server-level-leaderboard.jpg)

网页服务器的顶栏是 Android 原生界面（`ChartBrowserActivity.java`），颜色和本文一致，改色时一起改。

### 资源包

部分色是 Rose。左边方案卡和列表，右边实时演示。[总览](../images/ui-style/packs-overview.jpg) · [详情](../images/ui-style/packs-detail.jpg) · [预览](../images/ui-style/packs-preview.jpg) · [类别](../images/ui-style/packs-category.jpg)

### 个人信息

![个人信息 Best 30](../images/ui-style/profile-best30.jpg)

左资料卡：头像、昵称、Ranking Score 与个人评级、佩戴的奖牌。右边列表，前三名用金银铜色。[历史](../images/ui-style/profile-history.jpg) · [编辑资料](../images/ui-style/profile-edit.jpg) · [合并预览](../images/ui-style/profile-import.jpg) · [选择奖牌](../images/ui-style/profile-medals.jpg) · [评级徽章](../images/ui-style/ranking-gallery.jpg)

### 段位

左段位列表，右详情；右侧的光和描边用该段位牌的颜色。[段位](../images/ui-style/dan.jpg) · [编辑](../images/ui-style/dan-editor.jpg) · [选择段位牌等级](../images/ui-style/dan-grades.jpg) · [粘贴](../images/ui-style/dan-paste.jpg) / [出错](../images/ui-style/dan-paste-error.jpg) · [删除确认](../images/ui-style/dan-delete.jpg) · [准备](../images/ui-style/dan-prepare.jpg) · [曲间休息](../images/ui-style/dan-rest.jpg) · [通过](../images/ui-style/dan-result-pass.jpg) · [认定演出](../images/ui-style/dan-award.jpg) · [未通过](../images/ui-style/dan-result-fail.jpg)

### 成就

左进度环与统计，右列表。可解锁的行呼吸发光、描边染该成就的颜色；未达成的用进度条。[全部](../images/ui-style/achievements.jpg) · [特殊](../images/ui-style/achievements-special.jpg) · [奖励卡](../images/ui-style/achievements-reward.jpg) · [解锁动画](../images/ui-style/achievements-claim.jpg) · [顶部提示卡](../images/ui-style/achievements-popup.jpg)

### 剪辑

部分色是 Violet。首页「更多」页的主卡是多人模式，还没做：卡片按主卡的规格画（96 号大标题、三行功能说明、底部「即将推出」状态），右半张是一间房，四条倾斜的轨道各属一个座位，三位玩家各选一个难度演奏同一首歌：音符落到判定线、判定字升起、头像下的分数实时增长，第四条空着，座位上的加号在呼吸；点一下整张卡左右抖、提示条说还在路上。剪辑小卡是一段波形：剪辑括号框住保留的部分，播放头按练习模板依次以 0.5x、0.7x、1x 走过，每遍之后歇一下。

剪辑页是「资料卡 + 列表」：左边「我的剪辑」按谱面分组，每段一行，写起止时间、模板与序列，右上角是时长；右边是编辑卡，从上到下是谱面（整行点开选谱）、开始 → 结束与时长、「练习设置」两个开关、练习序列（输入框下面把每一步画成小块，读不出来时输入框描红并写出原因，右端是播放几遍、一轮约多少秒）、模板（点一下套用，右边起名后存为模板），底部是删除、保存或更新剪辑、「选取片段」与「开始练习」。时间可以写 `62.5` 或 `1:02.5`。曲库里没有了的谱面，谱面行变红并提示重新选择。从这页开始的练习结束后，回到这页原来的剪辑上。截图用 `capture-screens.ps1 -MorePage`。

### 商店

部分色是 Gold，和金币一致；三类商品各用一个品牌色：头像 Violet、主题 Rose、动态背景 Periwinkle（`ShopCopy.Tint`）。首页卡片是一间小店：金白条纹遮阳棚、挂着的招牌上转着商店的金币、亮灯的橱窗和半开的门，头像、主题、动态背景三样商品绕着它转。金币（`ShopCoin`）照真币画：左上亮右下暗的凸边、下沉的币面和浮雕星，光扫过时边上闪一下。转动时币面变窄并移向转过来的一侧，另一侧露出有厚度的边，边上是垂直于币面的边齿（站着转的硬币，边齿在屏幕上是横跨边沿的短线，越近上下两端越密越淡）；边朝左时迎光偏亮，朝右时偏暗。小于 64 的金币省掉凸边渐变、边齿和闪光，只留实心的边。左钱包卡：会转的金币（和首页招牌同一个节奏）、余额、金币支出与已兑换件数、兑换记录。设置左侧的刷新按钮和曲库共用样式。点击会清除临时金币并全量重算；余额不足时从最近的兑换开始撤销，收回对应商品，正在使用的头像、主题和动态背景退回默认。主题在兑换卡里和动态背景一样用「使用 / 换回默认」，用上以后整个界面立刻重建成新主题并回到商店。右边是分类标签和四列商品格（`ShopTile`）：上半是商品画面，下面是名称、类别小标签和价格；余额不够时价格变灰，已拥有时描边和底染该商品的颜色、价格换成绿色「已拥有」；正在使用的动态背景在画面右上角加一枚白底深字的「使用中」。点开是兑换卡：左大图，右说明和「价格 / 金币余额 / 兑换后余额」三行，主按钮「兑换」，余额不足或已拥有时按钮写明原因且不可点。已拥有的主题和动态背景用「使用」或「换回默认」。已兑换的头像在「编辑资料」中选择并保存。商品画面全部由形状拼出（`ShopPreview`）：头像是该头像，主题是一张小页面配三枚色块（用该主题自己的底色、卡片色、强调色和切角方式画，不受当前主题影响），动态背景是轨道与判定线，再在轨道尽头加上各自的标志：星轨隧道是三道圆环和卫星，棱镜回廊是方框套菱形框，深空巡航是带环的行星和几颗星，极光平原是三条光带。在售的动态背景有四个：深空巡航、星轨隧道、棱镜回廊 3000 金币，极光平原 10000 金币；只有棱镜回廊用 ALL PERFECT 棱镜色。打歌背景不能抢注意力，宁可偏暗。画法和清单见[游戏内背景重做计划](../plans/live-backgrounds.md)。在售主题有 12 套，见[主题](#主题)。一类还没有商品时，显示该类的空货架和「即将上架」。在售头像按价格分三档：1000 的是原有的六个；3000 的六个（耳机、麦克风、节拍器、磁带、应援棒、小军鼓）比成就头像多几层：零件各有明暗、一道高光、实物该有的小部件，零件用各自材质的颜色；10000 的六个（星冠、水晶音符、银河唱片、日冕、星鲸、凤羽）是全彩，各有自己的天空，另加一层慢速动态（`AvatarArt.DrawMotion`，单独一张画布逐帧重画）：火花轮流闪、唱片转、光沿棱边走、余烬上飘。「编辑资料」里尚未兑换的头像透明度 45%（成就未解锁的是 30%），右下角是金币角标而不是锁。截图用 `capture-screens.ps1 -ShopPage`，最后两张是全部在售头像在两个时刻的图鉴。

## 写一个新界面

1. **先定位**：它是新的一页、一张弹卡，还是现有页的一块？能做成弹卡就不要开新页。
2. **找最像的现有界面**照着排，看上面的链接和源码。
3. **用部件和主题常量**，不写字面颜色和字号。确实要新增颜色、尺寸，加进 `LibraryTheme` / `HomeTheme` 再用。
4. **补全状态**：加载、空、失败、禁用、长文本、无封面、数值为 0。
5. **加动效和声音**，处理返回键（先关下拉，再关弹卡，再退页）。
6. **截图检查** 2800×1272 和 1920×1080，加进截图工具（`ScreenshotDriver`），更新本文。

一张确认卡的最小写法：

```csharp
internal sealed class ExamplePanel : IDisposable
{
    private readonly LibraryModal _modal;

    internal ExamplePanel(RectTransform modalLayer, Action onConfirm)
    {
        RectTransform root = LibraryUi.CreateRect("ExamplePanel", modalLayer);
        LibraryUi.Stretch(root);
        _modal = new LibraryModal(root, new Vector2(780f, 380f), "标题", Close, withSubtitle: true);
        _modal.Subtitle.text = "一句说明";

        TextMeshProUGUI body = PackWidgets.Paragraph(
            _modal.Body, "Text", "正文", 22f, LibraryTheme.Colors.TextSecondary);
        float height = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
        LibraryWidgets.Inset(body.rectTransform, 0f, height + LibraryTheme.Spacing.L, 0f, 0f);

        Button confirm = ServerWidgets.LabelledButton(
            _modal.Body, "Confirm", "确定", LibraryIcon.Check, () => onConfirm?.Invoke(), 200f, height,
            LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.Success);
        LibraryWidgets.Place((RectTransform)confirm.transform, Vector2.right, Vector2.right, Vector2.zero, new Vector2(200f, height));

        Button cancel = LibraryWidgets.PillButton(
            "Cancel", _modal.Body, "取消", Close, 180f, height,
            LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Cancel);
        LibraryWidgets.Outline((Image)cancel.targetGraphic, height * 0.5f);
        LibraryWidgets.Place((RectTransform)cancel.transform, Vector2.right, Vector2.right,
            new Vector2(-200f - LibraryTheme.Spacing.M, 0f), new Vector2(180f, height));
        root.gameObject.SetActive(false);
    }

    internal void Show() => _modal.Open();

    private void Close() => _modal.Close();

    public void Dispose() => _modal.Dispose();
}
```

新的一页从 `AchievementScreen` / `AchievementView` 抄起：一个管相机、Canvas、幕布和返回键，一个管布局。新的一个部分还要在 `HomeScreen` 接入卡片展开和收回。

### 自查

- [ ] 没有字面颜色、没有存进静态字段的主题色、没有 PNG 切图、没有直接设 `characterSpacing`
- [ ] 一块区域只有一个实心按钮，危险操作要点两次
- [ ] 外部文本关了富文本，超长会省略
- [ ] 每个可点的东西有按下反馈和声音，触控区不小于 44
- [ ] 返回键、点遮罩、切后台都处理了，`MotionHandle` 都会取消
- [ ] 画布高 872 时没有重叠
- [ ] 截图里没有第三方封面
- [ ] 文案都走了 `L.*`，没有拼接句子；`Tools/l10n-extract.ps1 -Check` 通过
- [ ] 用 `Tools/capture-screens.ps1 -Language en`（和 `ja`）截过图，英语、日语不溢出、不重叠

## 已知的不一致

照抄旧代码前先看这里；新界面按「应当」一列做。

| 现状 | 应当 |
| --- | --- |
| 曲库顶栏的返回、刷新、设置圆钮没有描边，其余页面的圆钮有；`AddSettingsButton` 在所有页面都没有 | 用 `ServerWidgets.IconButton`，带描边 |
| 14、15、16、17、19、21、22、24、25 等字号散落在各处，没有常量 | 取「文字」一节的档位 |
| 名次金银铜在 `ProfileView` 里写字面值 | 先提进主题再用 |
| 个人历史的 AP / FC 标签用自己的一对颜色（`ProfileCopy`） | 用 `AllPerfectStops` / `FullCombo*` 同色系 |
| 内容大卡的圆角 30 在 `ProfileView`、`DanView`、`AchievementView` 里各有一份常量，`Card()` 也各写了一遍；资源包的演示卡和类别卡用 26 | 新页面用 `HomeTheme.Layout.CARD_RADIUS`，能用 `HomeCardFrame` 就用 |
| 封面取色的算法在 `MusicInfoView` 有第二份（程序集隔离）；颜色本身已经共用 `UiPalette` | 改算法要同步另一处 |

## 截图

`docs/images/ui-style/` 里的图全部来自示例工作区：歌曲、作者、网址是虚构的，封面是 `ArtSource/SampleCovers/` 里为本项目生成的虚构封面，服务器画面由编辑器内的示例服务器应答，不联网。**不要用自己的曲库或线上服务器截图替换**，那里有第三方封面。

更新步骤：

```powershell
pwsh -NoProfile -File Tools/new-sample-workspace.ps1
```

在 Unity 里打开新工作区一次，等导入完成，然后在该目录里：

```powershell
pwsh -NoProfile -File Tools/capture-screens.ps1 -StyleGuide -OutDir TestResults/screenshots/style-guide
```

```powershell
pwsh -NoProfile -File Tools/export-style-guide-images.ps1 -Source TestResults/screenshots/style-guide
```

把 `docs/images/ui-style/` 拷回主工作区提交。参数和示例内容的细节见 [截图工具](../operations/screenshot-tools.md#示例工作区)，录宣传片也用这个工作区。

## 相关文档

- [首页、开屏与品牌标](../architecture/home-and-brand.md) · [服务器页面](../architecture/server-screen.md) · [资源包页面](../architecture/resource-pack-screen.md)
- [页面系统](../architecture/screen-system.md) · [动画入口规范](../coding-standards/11-animation.md) · [字体](fonts.md)
- [截图工具](../operations/screenshot-tools.md) · [素材来源清单](../operations/asset-provenance.md)
