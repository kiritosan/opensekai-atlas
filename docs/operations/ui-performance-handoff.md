# 界面首次打开卡顿 · 性能优化交接

更新于 2026-12-01。项目位于 `E:\Projects\OpenSekai`，工作分支为 `dev`。Unity 版本为 6000.6.7f1，目标平台为 Android ARM64 / IL2CPP。首页按页预加载的起点是提交 `ca1abcb5`。在原工作区还可读根目录的 `AGENTS.md`；其他检出可从 [Android 构建](android-build.md) 和 [测试](testing.md) 入手。

## 接手时的状态

**最终版已在真机复测，之后又做了一轮资源包进场优化。** 手机 PLQ110 现在装的是进场版 `Builds/ui-pack-entry/OpenSekai.apk`（SHA-256 `1A67A7F4…46D88CD9`，工作区未提交改动的构建），原存档保留（27 个曲包、43 次游玩）。最终版比第一版多两处改动，资源包演示分帧准备打击特效，剪辑在练习首页预建列表和步骤控件。两处在手机上都有改善，数据见下一节的「最终版复测」；进场版的数据见「资源包进场版」。

| 构建 | 本机 APK（相对于仓库根目录） | 验证范围 |
| --- | --- | --- |
| 本轮基线 | `Builds/ui-verified/OpenSekai.apk` | 上一轮弹窗优化已上机验收。本轮用它测五个入口和设置标签 |
| 第一版 | `Builds/ui-pages/OpenSekai.apk` | 已保留存档安装，测了全部入口、设置、首页空闲和资源包演示中断 |
| 最终版 | `Builds/ui-pages-final/OpenSekai.apk` | 编辑器确认演示载入中退出、重进播放、声音开关、打击与长按特效，以及剪辑进出。已保留存档安装，测了资源包、演示中断、剪辑、首页空闲和自动演奏 |

最终版 Android 构建成功，0 个错误。三个 APK 均已核对 SHA-256。

```text
基线     110EE8695CCD342755CF02DC4095090483DFCD6684F51D73C6547914E2BCED1F
第一版   3C8A775CA45C52AA15C366FA44B5DB34C6A59EACF4303DE2819069539153FBF8
最终版   A73432DB9C016CE8A6E259D9A7D0F1DB1E698B9E6AEA44305D5D534D89CF8065
```

原工作区的 `ProjectSettings/ProjectSettings.asset` 在本轮开始前已有 `runInBackground: 0 → 1` 的本地差异；构建上述验证包时使用了该工作区设置。

**2026-12-01 在天玑 8100（Redmi）上的一轮**，按长帧日志逐项查了首页静止、启动后的停顿和资源包第一次打开：

- 首页静止时的画布开销只在「个人」页偏高，是画面本身重，没有可改的结构问题。见[首页静止时的画布开销](#首页静止时的画布开销)。
- 启动后偶发的 70–90 ms 停顿已修：是粗体基础字体第一次查字距表，由省略号触发。见[启动后的渲染停顿](#启动后的渲染停顿)。
- 资源包第一次开局的 50 ms 已降到约 22 ms：音符预制件改在准备阶段后台读取。剩下的是打击特效池的单步约 20 ms。见[资源包首次打开后的几帧](#资源包首次打开后的几帧)。
- 段位第一次打开从 77 ms 降到约 30–35 ms：列表和曲目行改在页面藏着时先画好。见[段位第一次打开](#段位第一次打开)。之后全页巡检里 40 ms 以上的只剩打开商店（约 41 ms）。
- 商店改成隐藏时只关相机、画布一直开着，打开和返回都从 40–48 ms 降到 30 ms 以下。见[商店只开关相机](#商店只开关相机)。资源包、服务器、剪辑、段位、个人随后也改了，全页巡检里不再有 40 ms 以上的帧。见[其他入口页面也只开关相机](#其他入口页面也只开关相机)。首页自己最后也改了，回首页的帧不再超过 25 ms，见[首页也只开关相机](#首页也只开关相机)。
- 资源包演示第一次开局的长帧从五六帧（26–40 ms）降到一帧约 28 ms；商店动态背景预览打开时的 660 ms 卡顿已消除。见[资源包首次打开后的几帧](#资源包首次打开后的几帧)和[商店动态背景预览](#商店动态背景预览)。

玩家已反馈模式、奖牌、评级徽章、头像、成就奖励预览和谱面详情没有明显卡顿，暂缓后续优化。那一轮遗留的个人页翻页、快速进入成就和奖牌选择器也已留档。[逐轮真机数据](android-performance.md)

## 手机上实际改善了什么

基线、第一版和之后各版在同一台 PLQ110、同一份存档上的逐项数值见 [真机性能](android-performance.md#资源包等五个入口与设置标签2026-11-30)。接手时对各入口的判断：

| 路径 | 接手判断 |
| --- | --- |
| 资源包，含演示启动 | 约 0.60 秒已显示返回、列表、模式选择及「正在准备演示…」。此时可返回，重进能播放。演示开始前后仍有长帧，最终版针对这一段 |
| 服务器列表 | 测的是四个已保存的服务器条目，未测远程服务器响应 |
| 商店 | 首次明显改善；第一版复开两次均为 36 ms，比基线的 24–30 ms 略高 |
| 剪辑 | 首次改善不稳定。手机存档有两段剪辑，最终版进一步预建控件 |
| 段位 | 复开从 85 降至 73 ms，仍高于首页正常帧间隔 |
| 设置弹窗与各标签 | 入口和标签应分别采样；判定、声音两个标签的冷切换明显改善 |

首页也做了对照。冷启动后约 6.5 秒无人点击时，对应的三个长帧从 127、66、121 ms 变为 127、48、109 ms。翻到个人页并停留，最长帧从 42–66 ms 降到 12–18 ms。SurfaceFlinger 能说明长帧在什么时候发生，具体是哪段代码耗时还需要分段计时。[采样方式与完整数据](android-performance.md)

### 最终版复测

安装最终版之前，先在同一场次重测了手机上的第一版，两版对照表见 [真机性能](android-performance.md#资源包等五个入口与设置标签2026-11-30)。资源包首次的界面出现仍是 145 ms，没有变化；演示开始从 320 ms 降到 205–284 ms，有改善但两次相差大，仍是全部入口里最长的一帧；资源包再次进入时演示开始处的长帧消失；剪辑首次从 139 降到 85 ms。

准备中返回可回到首页，重进后 7 秒内只有一个 54 ms 长帧，演示正常显示判定和连击。冷启动不点击时，长帧从第一版的 121、115 ms 变为 103、109 和 121、103 ms；翻到练习页最长 18–24 ms。预建控件没有把停顿挪到首页。本地谱面自动演奏的打击与长按特效正常。

还剩两个长帧，都在资源包首次进入：约 0.70 秒处的 145 ms 和约 1.3 秒处的 205–284 ms。下一节是针对它们的分段计时和修改。

### 资源包进场版

同日用临时计时日志把这两帧拆开，改完后出 `Builds/ui-pack-entry/OpenSekai.apk`（未提交的工作区构建），手机现在装的是这一版。

| 长帧 | 分段计时（首次，ms） | 改法 |
| --- | --- | --- |
| 界面出现，145 | 打开并读取资源包索引 70–86；首次排版 47–65，其中一个文字独占 54–74 | 索引改在首页卡片展开期间由工作线程打开和读取。排版没有动 |
| 演示开始，205–284 | 激活视图 37–40；曲目信息页初始化 38；背景载入 105–139，其中内置背景图所在的包 36–52，其余是曲目信息页文字的首次生成；开局 25–35 | 准备好的视图分三帧执行设置、背景载入和开局。内置背景图的包提前一帧读取。演示不显示曲目信息页，在视图首次激活前就关掉它，不做初始化 |

| 路径 | 最终版（ms） | 进场版（ms，两次） |
| --- | ---: | ---: |
| 资源包首次 · 界面出现 | 145 | 103、85 |
| 资源包首次 · 演示开始 | 205–284 | 最长 42、42，分成三到四帧，每帧 24–42 |
| 资源包再次 | 54 | 18、18 |
| 首次离开资源包 | 30 | 30 |
| 准备中返回后重进，7 秒 | 54 | 36 |
| 剪辑首次 / 再次 | 85 / 12 | 73 / 12 |
| 冷启动不点击 | 103–121、103–109 | 127、109 |

剩下的最长帧是界面出现的 85–103 ms，几乎全在一个文字上：整合包名称用到固定字形表以外的字，TextMeshPro 要为它载入字体文件并补字形。把这一步提前到卡片展开期间试过，最长帧相近，所以没有保留。要继续压，方向是减少动态补字，或者把补字放到看不见的时候做。

### 字形预热版

之后在第二台手机（Redmi `22041216C`，天玑 8100）上建基线，用的是从 PLQ110 搬过去的同一份存档。这台手机上同样的路径普遍慢 1.5–3 倍，首页出现约一秒后还有一个肉眼可见的 207 ms 长帧。

临时日志给每一帧记下三套字库的字符数，结论很整齐：剩下的每个长帧都对应一次启动后的补字。曲库后台刷新补 53 个曲名用字，个人页补 `×`，商店和段位补 `−`，剪辑补 `→` 和 `–`，资源包补两个资源包名用字。启动后每补一次要 75–190 ms，与字数关系不大；启动时一次补齐，三套字库合计约 130 ms。

改法是 `LibraryUi.WarmGlyphs`：首页第一次读曲库时（首页画出来之前），把曲包清单文字、窄体字库的 ASCII 和一组固定符号一次加进中黑、粗体、窄体三套字库。出 `Builds/ui-glyph-warm/OpenSekai.apk`（SHA-256 `5B9808DF…71831B0E`）。天玑手机上首页出现后不再有超过 25 ms 的帧，剪辑首次 124–132 → 25 ms，服务器首次 91 → 17 ms，段位首次 223 → 91–99 ms，资源包界面出现 256–281 → 132 ms，设置弹窗首次 157 → 17 ms；启动时不可见的那一帧从 207–265 变成 356 ms。完整表格见[真机性能](android-performance.md)。

不在曲包清单里的文字（资源包名、剪辑名、服务器条目、玩家名）由字形缓存接住：`LibraryUi.SaveGlyphCache` 在应用切到后台和首页销毁时，把三套字库在运行中补进来的字符写到存档目录的 `glyph-cache.txt`，`WarmGlyphs` 下次启动时一起加回去。文件格式和裁剪规则在 `GlyphWarmCache`，每套字库最多留最新的 512 个字符，`GlyphWarmCacheTests` 覆盖。缓存在编辑器里默认关闭，测试可以用 `LibraryUi.GlyphCachePath` 指到临时目录。出 `Builds/ui-glyph-cache/OpenSekai.apk`（SHA-256 `91BBE074…131CEA09`），天玑手机上第二次会话起资源包界面出现不再有超过 25 ms 的帧。

缓存只对见过的字有效：新装、清数据后的第一次会话，以及第一次见到的文字，仍然会当场补字。新增固定符号时加进 `LibraryUi` 的预热常量，或者直接烘进图集。段位首次（91–99 ms）和商店首次（50–58 ms）的长帧期间字库没有变化，下一节用长帧日志拆开。

### 长帧归因日志

以下测量使用当时的 25 ms 固定阈值。现行版本由「帧耗时日志」开关和自适应阈值控制，详见 [Android 日志采集](android-logs.md#长帧日志)。引擎各阶段的耗时来自插在主循环里的时间戳，页面步骤来自 `FrameSpans.Measure`。`HomePageScreen.AdvanceBuild` 给每个分步构建报「页面:stepN」，`HomeScreen.PrepareHomePage` 报创建、准备和呈现。怀疑哪段代码时可加 `using (FrameSpans.Measure("名字"))`，开关关闭时不计时也不分配。`LongFrameLogTests` 覆盖这条路径。

`TestResults/ui-long-frame-tour.ps1` 冷启动后把六个入口各进出两次并列出日志，`TestResults/enable-long-frame-log.sh` 用 root 打开两个开关。天玑 8100、同一份存档、`Builds/ui-long-frame-log/OpenSekai.apk`（SHA-256 `16A97A6C…0D4A9F27`，比提交的代码多三个段位细分计时）跑出来的结论：

| 现象 | 那一帧（ms） | 日志指到哪里 |
| --- | ---: | --- |
| 段位首次 | 102–112 | `dan.songs` 51–53：每首曲库曲目都对音频文件算一次 SHA-256 |
| 段位再次 | 73–80 | 同上，每次进入都重算 |
| 商店首次 / 再次 | 66–70 / 49–57 | `present:ShopScreen` 30–34 / 17–23，另有 `preLate` 12–16，还没拆 |
| 任何页面返回首页 | 41–74 | `update` 21–31 加 `canvases` 16–39；读曲库和档案只占 2–3，其余是整棵首页界面重新激活和重建 |
| 翻到练习页后 | 26–56 三帧 | `DanScreen:step2`–`step4` 各 20–50：后台分步构建单步过大 |
| 进首页后约 5 秒 | 83 | `render` 74，脚本和界面重建都不在里面，原因未查 |
| 启动第二帧 | 320–345 | `home.profile` 127–152，其余是字形预热；这一帧在启动画面后面 |

段位已修：`DanLibrarySong.AudioHashOf` 按文件大小和修改时间记住音频哈希，首页预建段位页时 `DanScreen.WarmSongLookups` 在后台线程先算好。同一台手机上段位首次降到 69 ms，再次进入降到 31 ms，`dan.songs` 首次还剩 10 ms。`DanChallengeTests` 覆盖哈希跟随文件变化。

返回首页已改：`HomeScreen.SetCanvasShown` 隐藏首页时只关画布和射线检测，不再停用整棵对象，回来时不用重新启用每个组件、重建整张画布。同一台手机上的返回帧：

| 从哪里返回 | 改前（ms） | 改后（ms） | 改后还剩什么 |
| --- | ---: | ---: | --- |
| 资源包、服务器、剪辑、段位 | 41–49 | 26–32，资源包两次里有一次低于 25 | `canvases` 8–11（画布重新打开后的重建），`hidePage` 2–8，`home.show` 4–5 |
| 商店 | 55–74 | 46–47 | `hidePage` 13–18，`canvases` 17–23 |

进入页面的那一帧总长没有变（段位首次 69 → 72，再次 31 → 31，商店 70 → 72），但内部挪了位置：原来停用首页的开销在 `update`，现在首页隐藏时被弄脏的元素由页面滚动列表的 LateUpdate 一并重建，记在 `lateUpdate` 里，9–12 ms，商店和段位首次 20–26 ms。首页隐藏后对象仍然激活，所以靠每帧 Update 重绘的 `VectorGraphic` 加了画布是否开着的判断；以后在首页里新加带 Update 的组件要自己做同样的判断。往返前后的首页截图一致，`HomeOpensShopWithRecordedBalanceAndDanBelowClips` 断言隐藏时对象仍激活、画布关闭。

商店随后也改成了关画布。拆开看它的开销和首页是同一种：进入时激活整棵对象 16–21 ms，滚动列表随后重建画布约 20 ms，返回时停用 10–17 ms。`ShopScreen` 现在从构建起就保持对象激活、画布关闭，每个货架格在创建它的那一步付清第一次布局；预建完成后 `BindAhead` 先把钱包和货架画一遍，但不动主题（收回金币连带换主题仍然留到打开页面时）。同一台手机上：

| 商店 | 改前（ms） | 改后（ms） |
| --- | ---: | ---: |
| 首次进入 | 64–72 | 48 |
| 再次进入 | 47–57 | 四次里两次低于 25，另两次 25–36 |
| 返回首页 | 46–47（首页改完后） | 27–36（原先误记为低于 25，见下文） |

商店首次剩下的 48 ms 里 `canvases` 占 31；之后每次重新开画布 `canvases` 是 13–15，首页重新开画布是 8–11。TextMeshPro 的源码确认开关画布不会重新生成文字，这部分更像是画布重新合批，没有再往下拆。

随后资源包、服务器、剪辑、段位、个人、成就六页也改成同样做法，首页的入口页面里只剩曲库没改（曲库本来就是画布开着、只关相机和射线检测）。几点要知道的：

- **画布要在不激活时配好再打开**。`AddComponent<CanvasScaler>()` 加在已激活的对象上时，它的 `OnEnable` 在设置之前运行，按默认的 1 倍缩放算尺寸；运行时下一帧的 `Update` 才改正，编辑模式里一直不改。画布在改正之前就关掉，会停在屏幕像素尺寸（测试窗口里是 930×475，应为 2015×1029），隐藏时排好的版面全部作废。现在七个页面都先在不激活的对象上加好画布、缩放器和射线检测，再激活、立刻关画布。商店上一版是先关画布再加缩放器，正好踩中，隐藏时按错的尺寸排版，打开时重排；这次一并改了。`HomeWarmsOnlyItsSettledPageAndPrioritizesATappedCard` 断言隐藏着建好的段位页画布尺寸和首页一致。
- **以前靠 `OnDisable` 收尾的组件**，现在页面隐藏时对象还激活着，收不到。按压缩放 `LibraryPressFeedback`、下拉框 `LibraryDropdown`、成就行横滑 `AchievementSwipe`、历史长按 `ProfileHistoryHold` 改为在 `OnCanvasHierarchyChanged`（画布开关时 Unity 会发给下面所有组件）里用 `LibraryUi.IsOnShownCanvas` 判断，画布关了就照停用处理。每帧跑的段位徽章 `RankingBadgeClock` 和勋章跳字 `MedalGradeTicker` 缓存最外层画布，关着就跳过。服务器的试听 `SonolusPreviewPlayer` 和段位课程浮层不在页面画布下，不受影响。以后往页面里加依赖 `OnDisable` 或带 `Update` 的组件，要同样处理。`HiddenCanvasTests` 覆盖按压和跳字。
- 成就页以前为了让隐藏时也能排版，预备阶段就激活整棵对象，再用透明度 0 的 `CanvasGroup` 藏起来；现在画布关着就够了，这个 `CanvasGroup` 删掉了。

同一台手机、同一份存档，`TestResults/ui-long-frame-tour.ps1` 改前一轮、改后两轮（低于 25 ms 不会写日志，记作「<25」）：

| 页面 | 首次进入：改前 → 改后（ms） | 再次进入：改前 → 改后（ms） |
| --- | --- | --- |
| 资源包 | 40 → 30–34 | 29 → 26–31 |
| 服务器 | <25 → <25 | 26 → <25 |
| 剪辑 | 30 → <25 | 31 → <25 |
| 段位 | 72 → 56–75 | 31 → <25–30 |
| 商店 | 48–72 → 37–41 | 33–53 → 30–34 |

- 资源包和段位首次少掉的是激活整棵对象的 `update` 和滚动列表重建的 `lateUpdate`；段位首次波动大，是 `dan.detail` 本身在 15–27 ms 之间波动，没有变好。
- 商店首次从 48 ms 降到 37–41 ms，靠的是上面的尺寸修正：`canvases` 从 31 降到 20。
- 返回首页没有变化，仍然是 26–36 ms，主要是首页重新开画布的 `canvases` 10–15 加 `home.show` 3–6。上一版记的「商店返回低于 25」是看错了日志，商店改完后两轮的商店返回其实是 27–36。
- 代价挪到了后台预建：每块界面在创建它的那一步就付清第一次布局，所以分步构建的单步变重了。段位 `step2`–`step4` 从 21/39/47 变成 27–29/49–50/57–60，剪辑 `step2` 多了一个 31 ms 的帧，商店 `step4` 和 `shop.bindAhead` 各让一帧超过 25 ms。这些帧在首页静止时出现，不在点击的那一帧，但用户在翻页时也能感觉到，所以分步构建的单步大小需要统一约束，下一步就该做这个。

隐藏页面的常驻开销用 `[FrameWork]` 比过：两个版本都跑完一轮进出（所有页面都已建好），停在首页静止 30 秒，各取六个 5 秒窗口。改后 `lateUpdate` 0.06 → 0.09 ms，`canvases` 4.2–4.5 → 4.5–4.7 ms，`render` 2.9–3.1 → 2.7–2.9 ms，`update` 不变（0.45–0.49），合计每帧多大约 0.1 ms。顺带看到的是：首页静止时每帧 `canvases` 就要 4.5 ms 左右，是主线程最大的常驻开销，首页上一直在动的元素每帧都让画布重建，值得单独查（已查，只在「个人」页成立，见[首页静止时的画布开销](#首页静止时的画布开销)）。

### 分步构建的单步大小

页面改成关画布后，每块界面在创建它的那一步就付清激活和第一次布局，单步跟着变重。这一轮把超过一帧预算的步骤逐个拆开，并定下统一的拆法：

- **能分步的部件**：构造函数加 `stepwise` 参数，把原来的构建写成迭代器，通过 `Steps` 交给主人。主人在自己的构建步骤里写 `while (part.Steps.MoveNext()) yield return null;`，一块一帧。不传 `stepwise` 时构造函数用 `LibraryUi.RunSteps` 一次建完，测试和别的调用方不受影响。目前这样做的有段位页的 `DanView`、`DanResultPage`、`DanEditorPanel`、`DanAwardCeremony`，`MedalGradePicker`（8 格一步），剪辑的 `ClipsView`，曲库的 `LibraryDetailPanel`、`LibraryChartInfoPanel`，商店的 `ShopCoin`（边缘纹路 16 道一步），以及 `AchievementUnlockPopup`。
- **只在少数时刻打开的部件**：段位结算页只在一局段位结束、从局内场景回来时打开，所以它从一开始就建在关掉的根节点下。预建时不再启用每个组件、最后再停用一遍，第一次显示时才启用。按钮点开的弹窗（编辑段位、选等级）不这样做，否则代价会落到点击那一帧。
- **数据绑定也算一步**：成就列表预备时新建一行和填这一行分成两步（`achievement.newRow` / `achievement.bindRow`）。商店预先绘制拆成钱包（`shop.bindWallet`）和货架（`shop.bindGoods`），最后一个货架格和它们也不在同一帧。
- **日志**：步骤名从 `step48+` 扩到 `step160+`。后台准备每个页面都报 `prepare:页面`，形状预生成报 `页面:shapes`。没有具体步骤名、却有 `prepare:` 的长帧，就是绑定或形状这类没细分的工作。

预算按冷机天玑 8100 算：一步不超过 10 ms 左右，加上首页每帧的固定开销后，这一帧不到 25 ms。超了就在部件里加一个 `yield return null`，或者把它做成上面那样的分步部件。

同一台手机，改前是上一节改完关画布后的数据，改后是两次完整往返（电池 35–36 °C）：

| 后台预建 | 改前（ms） | 改后 |
| --- | --- | --- |
| 段位 `step2`–`step4` | 27–29 / 49–50 / 57–60 | 拆成约 20 步，没有长帧 |
| 剪辑 `step2` | 帧 31 | 没有长帧 |
| 商店 `step4`（金币）/ 预先绘制 | 帧 27 / 帧 28–30 | 没有长帧 |
| 成就预备绑定 | 每步 18–31，连续三四帧 | 没有长帧 |
| 曲库（启动后） | `step1`/`step5` 17–33 | 没有长帧 |
| 个人页最后一步（成就弹窗） | 18 | 没有长帧 |

测量时要注意温度。这次连续出包测量把电池温度推到 42 °C，同一个步骤比 36 °C 时慢一倍左右（段位编辑器那一步 116 ms 对 57 ms）。首页静止时每帧仍在画，手机不会自己凉下来，所以每轮跑完要 `am force-stop` 关掉游戏，测量前用 `dumpsys battery` 记下温度，两轮温度差太多就不比。

### 启动时读档案

启动第二帧里的 `home.profile` 拆开看，几乎全在第一次 `PlayerProfileStore.Read()`（121 ms），之后每次回到首页同样的读取只要 1–4 ms。冷的那一次里，解析游玩记录约 35 ms，其余是第一次读金币、成就领取、段位存档这些小文件，以及第一次反序列化各个类型。现在 `LibraryEntryPoint.Awake` 调用 `PlayerProfileStore.Local.Preload()`，在资源包和启动画面准备期间用后台线程做两件事：

- `RankingHistory.Preload` 先把游玩记录读好、排好。第一次需要时如果文件长度没变就直接接过来，变了就照常同步读。`PlayerProfileStoreTests.AHistoryReadAheadIsUsedOnlyWhileTheFileIsAsItWas` 覆盖。
- 另一份备用的 `PlayerProfileStore` 把头像、金币、成就领取、段位存档和成就进度读一遍再丢掉。它只读不写，也不碰主线程的缓存，作用是把 JSON 读取器的初始化和文件缓存先做掉。

同一台手机上，启动第二帧的 `profile.read` 从 121 ms 降到 16 ms，`home.profile` 从 130 ms 降到 24 ms，这一帧从 325 ms 降到 226 ms。剩下的主要是首页曲库文字的字形预热（这一帧 +195 个字形），以及曲包索引的第一次读取（`home.readPackages` 10–17 ms）。曲包索引在没有快照时会扫描目录并写快照，不能照搬只读的做法，留着没动。规则整理在 [界面的帧预算](../coding-standards/12-ui-frame-budget.md)。

同一轮修了设置标签首次进入时整行闪白：开关行和链接行的按钮在弹窗已显示时创建，颜色过渡会从不透明白色渐隐 0.15 秒。`LibrarySettingRows.MakeRowButton` 和 `PackWidgets.RowButton` 现在创建后立即落到常态颜色，`SettingsPanelTests` 覆盖。真机上还没有肉眼确认。

### 首页静止时的画布开销

上面记的「首页静止每帧 `canvases` 约 4.5 ms」只在首页停在「个人」页时成立，结论是没有结构上的问题可改。实测用一个临时开关包分别关掉每样空闲动画，在手机上切换（电池 34–39 °C）：

| 首页状态 | `canvases`（ms） | 每 5 秒帧数 |
| --- | --- | --- |
| 「游玩」页（启动后默认），全部动画 | 1.8–2.0 | 600–605 |
| 「个人」页，全部动画 | 4.3–4.5 | 530–540 |
| 「个人」页，关掉奖牌矢量动画 | 3.7–3.8 | 536–540 |
| 「个人」页，关掉首页空闲动画 | 4.0–4.1 | 537 |
| 「个人」页，什么都不动 | 3.0–3.1 | 580–595 |
| 「个人」页，什么都不动，三张卡片也拿掉 | 3.1–3.2 | 570–595 |

- 首页上每帧在动的部分（背景光斑、卡片插画、跑马灯、徽章、奖牌矢量动画）都已经各有一层子画布。在画布开始重建前读重建队列，只有子画布里的元素在排队，最外层首页画布不在里面。
- 「个人」页上任何一处在动（哪怕只是翻页箭头），帧数都掉到约 107 fps；什么都不动才回到 118 fps 左右。三张卡片全拿掉，`canvases` 仍是 3.1 ms，所以这部分不是哪张卡片的工作量，更像是这一页画面重、在等渲染。要再往下查需要开发版的 Profiler，或者 GPU 计时。
- 奖牌字母跳动（`MedalGradeTicker`）和徽章时钟（`RankingBadgeClock`）关掉后数字不变，不是开销来源。
- 背景的十几个光斑每帧改颜色，每帧都重建网格。它们在自己的子画布里，「游玩」页仍是满帧，暂时不动。

### 启动后的渲染停顿

冷启动后约 6–16 秒，首页偶尔有一帧 70–90 ms，几乎全在 `render`。五次冷启动里出现一到三次，不固定在启动后的某个时刻，也出现过在第一次从商店或曲库返回时。查到的情况：

- 停顿在首页相机自己的渲染里（`camera:HomeScreenCamera` 约 70 ms），不在别的相机。长帧日志现在给每台相机记一个 `camera:相机名` 片段，见 [Android 日志采集](android-logs.md#长帧日志)。
- 同一时刻系统日志里只有联发科调频服务在这一帧开始约 20 ms 后加锁、帧结束后解锁，是对掉帧的反应，不是原因。也大多没有垃圾回收。
- 查过并排除了曲库相机：它建出来时是开着的，会把只建了背景的曲库画一帧，现在一建出来就按是否显示设定开关。只省了 0.6 ms，停顿照旧。
- 试过把隐藏的曲库也改成关画布。停顿没有变，第一次进曲库反而多一帧 29–38 ms（打开画布时的整页合批），已撤回。曲库隐藏时画布开着、相机关着，静止的画布不会每帧合批，所以这样做没有常驻开销。

**原因（已修）**：停顿时主线程一直在跑，渲染线程只跑了约 4 ms，所以不是在等 GPU，也不是驱动在渲染线程上编着色器。开发版构建里按名字录下所有 Profiler 标记，这一帧几乎全是 `FontEngine.GetOpenTypeFontFeatures` / `GetPairAdjustmentRecords`，约 80 ms。也就是 TextMeshPro 第一次为某个字体资产查字距表。

触发它的是省略号 `…`。TMP 每次生成文字都会找省略号，而且先在文字自己的字体里找，不走后备字体：

- 预烘的 `BarlowCondensed-SemiBold SDF`（`bakedLetters` 的标签，比如档案页的段位徽章、曲库横幅）没有这个字，它的后备是 `SourceHanSansSC-Bold SDF_Base`。
- 演示和打歌的前景界面 `FrontUIView` 直接用 `Bold SDF_Base`。

`Bold SDF_Base` 是动态字体，就把 `…` 加进自己的图集，并把这个字体的字距查询排到这一帧渲染时做。同一个字体资产只有第一次查询贵，所以一次进程只停一次，落在首页还是资源包演示，看哪边先画出这样的标签。之前的「没有字形增加」不对：`LibraryUi.LoadedGlyphCount` 只数曲库那三个页面字体，不数 `SDF_Base`。

修法：`LibraryUi.WarmGlyphs` 在首页第一次画出来之前、本来就看不见的那一帧里，顺带把 `…` 加进 `Bold SDF_Base`。三次冷启动里，首页和资源包演示都不再有这一帧，启动后第一批可见长帧从 74–78 ms 降到 25–37 ms。

`GraphicsStateCollection` 的录制在这台机器上什么都录不到（支持并行建管线状态，`BeginTrace` 返回 true，整个会话下来仍是 0 个状态），管线状态预热这条路没走通，好在也用不上了。

### 资源包首次打开后的几帧

第一次进资源包时，呈现那一帧之后还有一串长帧，第二次进入都没有。演示启动的各步现在都报片段（`demo.boot`、`demo.effects`、`demo.background`、`demo.setup`、`demo.load`、`demo.start`），一次冷机采样（35 °C）：

| 帧 | 耗时（ms） | 落在哪里 |
| --- | --- | --- |
| 呈现 | 39.5 | `present:PackScreen` 13.9，`canvases` 14.4 |
| 下一帧 | 29.9 | `demo.boot` 10.7（演示谱面转换和开局数据），`update` 其余约 16 没有片段 |
| 特效池 | 29.2 | `demo.effects` 19.8，落在 `early`：建特效池的迭代器单步就有约 20 ms，2 ms 的切片管不住 |
| 开局 | 59.2 | `demo.start` 50.5（`RouteCameras` 加 `StartRound`） |
| 演示第一次显示 | 81.4 | `camera:PackScreenCamera` 71.9 |

最后一帧就是[启动后的渲染停顿](#启动后的渲染停顿)：首页那次没发生时，演示的前景界面第一次画出来，`Bold SDF_Base` 第一次查字距表。现在这一步挪到了启动时看不见的那一帧，复测三次都没有这一帧。

`demo.start` 的 50 ms 里有 42 ms 是建音符池（`NotesViewManager.CreateNotePool`）：14 个音符预制件和 3 张连线贴图第一次从 `Resources` 同步读进来（开发版里看到约 38 ms 的 `Loading.ReadObject`、精灵加载和贴图上传）。现在演示在准备阶段就用 `Resources.LoadAsync` 在后台把它们读好（`NotesViewManager.PreloadNoteAssetsAsync`），开局时同步加载直接拿到已读好的资源。复测四次：建池从 42 ms 降到 8.5 ms，开局那一帧从 59–74 ms 降到 31–39 ms，和这一页其他第一次打开的帧持平。`demo.logic` 片段是开局里建判定逻辑和音符池的部分。

剩下的是 `demo.effects` 的单步约 20 ms（四次里有一次 39.5 ms），确定是主线程工作，可以按 [12.2](../coding-standards/12-ui-frame-budget.md#122-后台构建一步放得进一帧) 再拆。

**之后又拆了一轮（已修）。** 首页改成只开关相机后，全页巡检剩下的长帧只有资源包演示第一次开局的几步。用临时片段细分后，各步分别耗在：

| 步骤 | 耗时（ms） | 花在哪里 | 改法 |
| --- | --- | --- | --- |
| `demo.boot` | 14–17 | 转换演示谱面 12–13 | 谱面在工作线程转换（`Task.Run`），和正式开局的 `PlayService` 一样 |
| `demo.effects` 第一步 | 21–23 | 读第一批特效预制件和它们的贴图 20 | 建特效池之前，`LiveHitEffectSkin.PreloadPrefabsAsync` 用 `AssetBundle.LoadAssetAsync` 在加载线程读好这两个视图要用的预制件（`TapEffectView.PrefabNames`、`LongTapEffectView.PrefabNames`） |
| `demo.background` | 27–35 | 从资源包同步读默认背景图 | `Background2DView.WarmDefaultBackgroundAsync` 改成异步读 |
| `demo.start` | 20–30 | 第一次构造 `LiveLogic` 7–12，设置判定逻辑和音符池 11–16 | 两步各放一帧（`demo.newLogic`、`demo.logic`），开局那一帧直接用准备好的逻辑 |

异步读资源包里的资源走 `AssetBundleUtility.PreloadAssetsAsync`：主线程只打开资源包（只读文件头），资源在加载线程读完后放进加载器的缓存，之后同步的 `LoadAsset` 直接拿到。编辑器里资源从源文件读，这一步什么都不做，所以只能在真机上验证。

改后真机（31 °C）一次：资源包第一次打开只剩一帧 27.9 ms（`demo.setup` 14.2 ms，其中视图设置约 12 ms，加上演示相机第一次渲染 8.7 ms），第二次打开一帧 25.8 ms。截图核对过，音符、判定和打击特效都正常。

**发布前复测又拆了一轮。** 冷机（34–35 °C）复测时，资源包第一次打开的最长帧是 41.9 ms：特效池单步 35.9 ms；`early` 里还有一帧 23.4 ms 没有片段，是异步加载和 `InstantiateAsync` 在帧首做收尾。改法：

- `LiveDemoController.CreateAsync` 准备期间，把 `Application.backgroundLoadingPriority` 降到 `Low`，`AsyncInstantiateOperation.SetIntegrationTimeMS` 设为 2 ms，演示就绪后恢复。期间若有正式开局改了加载优先级，以它的为准。
- `BeginAsync` 先让一帧再做 `Configure`。它是被加载完成唤醒的，原来和那一帧的收尾挤在一起。之后视图设置单独一帧，片段名 `demo.attach`、`demo.viewSetup`。
- 打击特效池每个预制件一步，长按特效的两组预热分两步。临时片段 `fx.prefab`、`fx.create`、`fx.warmup`、`logic.bind`、`logic.pool`、`logic.reset` 留着，关着时不计时。

冷机两轮：特效池和 `early` 不再出现在长帧日志里，最长帧从 41.9 降到 29.3 ms。剩下的有三处：视图设置 `demo.viewSetup` 12.7 ms 加演示相机第一次渲染，合计 26.5–27.8 ms；判定逻辑 `demo.logic` 16.9 ms（其中 `logic.pool` 11.5 ms），一轮 25.2 ms；点击后两三帧 `render` 16–18 ms，没有对应的相机，原因待查。

接着把视图设置和音符池也拆成分步：

- `LiveViewBase.SetupSteps`、`CreateNotePoolSteps` 默认一步做完。`LiveFrontView` 把设置拆成七步：相机与子视图、HUD、判定类视图、信息类视图、轨道、音符视图、特效与布局。第一步记下屏幕尺寸，`Update` 在最后一步布局之前不会动。
- `LiveLogic.SetupSteps` 先绑定谱面，音符池每种音符一步（`NotesViewManager.CreateNotePoolSteps`），三条连线视图各一步，最后做其余部分。原来的 `Setup`、`CreateNotePool` 一次跑完这些步骤，正式开局的顺序不变。
- `LiveDemoController.BeginAsync` 每帧推进一步（`RunSteps`）。视图设置期间，停放的演示相机 `cullingMask` 设为 0，否则半成品的视图每帧都要画一遍，第一次画还发生在 `UpdateSpriteAlpha(0)` 之前，那一帧的 `FrontCamera` 有 17–20 ms。设置完成后恢复遮罩，让第一次完整绘制单独占一帧。

冷机（34.7–34.8 °C）两轮：资源包第一次和第二次打开都没有 25 ms 以上的帧。第一轮里首页相机有一段时间每帧渲染 12–17 ms（平时约 1.5 ms），回服务器、商店首页的帧也因此超过 25 ms；第二轮没有出现，判断是那一轮机器的状态。

### 商店动态背景预览

商店里点开动态背景的兑换卡片，原来用同步的 `LiveDemoController.Create` 在一帧里建完整个演示：真机上这一帧 660 ms，后面还有一帧 35 ms。现在 `ShopStageDemo` 和资源包演示一样走 `LiveDemoController.CreateAsync`（多了 `stageOnly` 参数），空谱面也在工作线程转换。改后连续打开两次，都没有 25 ms 以上的帧，截图核对过舞台照常在动。

### 段位第一次打开

全页巡检里，段位第一次打开是最长的一帧，两次都是 77 ms：`present:DanScreen` 35.5 ms（其中 `dan.detail` 20–23 ms，`dan.songs` 7–12 ms），画布重建 24–31 ms。页面本身早就在首页分步建好了，但列表行、曲目行和挑战记录行要到打开时第一次绑定数据才建出来，接着排版。

现在页面建完、曲目音频的哈希也在后台算完以后，`DanScreen` 在页面还藏着的时候把数据先画一遍（`DanView.BindAhead`）。每一步只做一件事：读记录，建一行列表，建一行曲目或挑战记录，查曲目，最后绑定。打开时照常重新读、重新绑定，这时各行已经在，第一次排版也做过了，绑定的多是相同的值。冷机（35–37 °C）两次：第一次打开 34.5 / 29.7 ms，`present:DanScreen` 5–8 ms，`dan.detail` 2–3 ms。提前绑定的各步都没有超过 25 ms，没出现在长帧日志里；片段名是 `dan.ahead`。

热机时的数字不能和冷机比：42 °C 时同一套巡检里，商店和回首页的帧普遍比冷机长 10–20 ms。

### 商店只开关相机

段位改完后，全页巡检里 40 ms 以上的只剩打开商店（40.6–47.6 ms，其中画布重建约 22 ms，`present:ShopScreen` 约 9 ms），从商店回首页也有 40–48 ms（`hidePage` 11–15 ms）。商店的货架和钱包早就在后台画好了，剩下的画布重建是重新打开画布时整页重新合批，每次打开都要付。

现在 `ShopScreen` 在后台画完货架之后，再用一步把画布打开（相机仍关着，长帧日志里是 `ShopScreen:canvasOn`）。之后显示和隐藏只开关相机和射线检测，画布一直开着，和曲库一样。规则见 [12.1](../coding-standards/12-ui-frame-budget.md#121-页面隐藏关画布或相机不停用对象)。冷机（34–35 °C）两次巡检：

| 帧 | 改前（ms） | 改后（ms） |
| --- | ---: | ---: |
| 打开商店 | 40.6–47.6 | 28.4、29.1，另两次不到 25 |
| 从商店回首页 | 40.1–48.7 | 25.6、26.9，另两次不到 25 |
| 后台打开画布（首页静止时一次） | — | 27.3、31.4 |

代价是首页翻到「个人」页后，有一帧 27–31 ms 在合批藏着的商店，只有一次。

### 其他入口页面也只开关相机

资源包、服务器、剪辑、段位、个人五页随后也改成同样做法，做法收进了 `HomePageScreen`：页面设好 `PageCanvas`，`SetPresented` 里调用 `ShowCanvas`；首页空闲时的 `PrepareIdle` 在页面画完（段位要等提前绑定结束，`IsDrawnAhead`）之后用一步打开画布。成就页没改：它每次打开后和每局之后都会在隐藏时重新准备列表，画布开着的话每一步都要整页合批。

画布一直开着以后，原来靠「画布关了」察觉页面隐藏的地方都要换：

- `MedalGradeTicker`、`RankingBadgeClock`、`VectorGraphic` 每帧的检查改用 `LibraryUi.IsShown`，相机关着也算隐藏，否则藏着的页面会每帧改字、改网格，让整页在首页的帧里合批。
- 按压、下拉框、成就横滑、档案长按原来在 `OnCanvasHierarchyChanged` 里放手，只关相机时收不到。现在手势进行中订阅 `LibraryUi.PageHidden`，`ShowCanvas(false)` 发出它。`HiddenCanvasTests` 补了只关相机的用例。

冷机（34–35 °C）两次全页巡检，再没有 40 ms 以上的帧，最长是资源包演示的一步特效池（32.8–37.6 ms）。段位第一次打开已经不到 25 ms；剪辑、商店打开 25–27 ms；回首页 26–31 ms，是首页自己重新开画布（`canvases` 13–15 ms），首页仍是关画布隐藏。后台开画布的那一步只有商店超过 25 ms（27.7、29.5）。巡检后在首页静止 30 秒，`canvases` 平均 4.35–4.44 ms、`render` 2.8 ms，和改前巡检后的 4.37–4.64 / 2.8–3.0 ms 一样，藏着的页面没有常驻开销。截图核对过，藏着的页面不会画到首页上。

### 首页也只开关相机

上面剩下的回首页 26–31 ms 是首页自己重新打开画布。现在 `HomeScreen` 的画布在启动时关着，第一次显示时打开，之后隐藏只关相机和射线检测（`SetCanvasShown`），并发出 `LibraryUi.PageHidden`，让首页上进行中的按压放手。首页隐藏时空闲动画、开场画面、关于和设置面板都停掉，画布虽然开着，但静止不动。`LibrarySmokeTests` 里判断首页是否隐藏改用 `LibraryUi.IsShown`。

冷机（32 °C）全页巡检，打开和返回各页都不再出现 25 ms 以上的帧，剩下的长帧只有启动和资源包演示第一次开局的几步。常驻开销和改前一样：

| 场景 | 改前 | 改后 |
| --- | --- | --- |
| 冷启动后首页静止，`canvases`（ms）/ 每 5 秒帧数 | 2.1–2.9 / 534–577 | 1.8–2.1 / 574–602 |
| 巡检后首页静止 | 4.35–4.44 / 约 535 | 4.41–4.42 / 537–540 |
| 段位页打开、首页藏在下面 | 1.39–1.46 / 591–597 | 1.63–1.64 / 586–594 |

第一次 A/B 测出改后巡检后静止慢约 20%（`canvases` 5.5 ms），换成相同的冷启动和巡检顺序重测后没有复现，是那一次的机器状态。截图核对过，藏着的首页不会画到页面上。

### 段位后台构建再切分

下一个目标是首页上不再有超过 25 ms 的帧。复测时，段位后台构建有三步各让一帧超过 25 ms（30.1–32.8 ms）：`step13` 是授牌仪式的圆环，它在主线程画一张 802² 的贴图；`step22` 是编辑器的弹窗加「从曲库添加」选择器；`step36` 是准备挑战面板。改法：

- `DanScreen.ShapesForEntry` 用 `LibraryShapes.RoundPreload` 在工作线程先画好仪式的圆环（`DanAwardCeremony.RING_RADIUS`），仪式里的圆环和光点也分到两步。
- `DanPreparePanel`、`DanSharePanel` 改成能分步的部件（12.2 的写法），`DanEditorPanel` 在弹窗、曲目按钮、曲库选择器、预览牌和图案之间各多切一刀。
- `DanView.BindAhead` 在最后一次绑定之后再让一步。原来绑定和首页的 `canvasOn` 落在同一帧，合计 41 ms。

天玑 8100 两轮巡检（第二轮结束时 39.7 °C），`DanScreen:stepN` 不再出现在长帧日志里。段位还剩两帧略超：提前绑定的最后一步 `dan.detail` 13–27 ms（`BindDetail` 一次绑完右侧），以及后台开画布的那一帧，`canvases` 18 ms，合计 26.6 ms。

随后 `BindDetail` 也改成分步：段位牌一步（片段名 `dan.plate`），统计与说明一步，每行曲目、每行挑战记录各一步。打开页面时仍用 `LibraryUi.RunSteps` 一次绑完。手机已升到 40–41 °C，又跑了四轮：三轮段位没有 25 ms 以上的帧，后台开画布那一帧也没超；有一轮 `dan.detail` 的一步是 37.7 ms，同一帧发生了 GC（`gc=1`），没能复现。另有一轮 `DanScreen:step7` 是 28.3 ms，也带 GC。这几轮里成就、商店的后台步骤明显变多，是机器发热，要在冷机上复测才能和上面的数字比。

### 商店分块开画布（未采用）

试过把商店的钱包卡和商品卡各放进一个嵌套画布（`HomePageScreen.AddSection`）：后台先开页面画布，再每帧开一块。冷机两轮，开画布那一帧 28.9 / 30.0 ms，`canvases` 14.6 ms；改前是 29.2 / 29.1 ms，`canvases` 16.5–16.9 ms。各块开画布的帧都不到 25 ms，但页面画布本身仍要 14.6 ms，整帧没有降，所以没有采用。

### 还剩哪些 25 ms 以上的帧

2026-12-01，天玑 8100，冷机（电池 34–35 °C），`ui-long-frame-tour.ps1` 共八轮，启动不计。巡检只覆盖六个入口的进出和首页翻页，打歌、弹窗、列表滚动、购买等没有测。发布标准（进出各页不出现 25 ms 以上的帧）在除一轮之外的各轮都满足，那一轮的机器状态异常。

点击或翻页时：

| 时机 | 耗时（ms） | 花在哪里 | 出现频率 |
| --- | --- | --- | --- |
| 首页翻到「个人」页 | 27–67 | 新露出的卡片第一次绘制，首页相机 17–53 ms 或底层相机约 31 ms；一次是建页 `createPage` 37 ms | 每轮都有，常连着两帧 |
| 从资源包回首页 | 25.6 | 重读档案和摘要（`home.summary` 6.5 ms） | 八轮一次 |
| 从服务器或商店回首页、再次进商店 | 26–34 | 首页相机绘制 14–17 ms（平时约 1.5 ms）；商店画布重新合批 18 ms | 只在机器异常的那一轮 |

首页静止时的后台预建（不影响发布，但首页有动画时能看到卡顿）：

| 步骤 | 耗时（ms） | 单步工作 |
| --- | --- | --- |
| 商店开画布 | 29–34 | 整页合批，`canvases` 15–19 ms |
| 段位开画布 | 27–30 | 同上，`canvases` 17–19 ms |
| 段位牌提前绑定（`dan.plate`） | 30.8 | 18.7–19.3 ms |
| `DanScreen:step23`（编辑器弹窗） | 25–31 | 15–19 ms |
| 成就的预建步骤和列表行 | 25–32 | 12–20 ms |
| `ProfileScreen:step64` | 32.8 | 主要是绘制，`render` 22 ms |
| `ServerScreen:step8` | 26–27 | 14–15 ms，几乎每轮都有 |
| 商店、剪辑的个别步骤 | 25–27 | 偶发 |

可见的长帧里最大的是首页翻到「个人」页，下一步先查它。之前一次首页渲染停顿查出来是 TextMeshPro 第一次查字距表（见[启动后的渲染停顿](#启动后的渲染停顿)），这次也先确认停顿是否在主线程，再看是哪个标记。

为此在本地写了一个临时探针 `Assets/Game/Runtime/OpenSekai/App/Diagnostics/MarkerProbe.cs`，没有提交。它只在开发版构建（`DEVELOPMENT_BUILD`）里编译，正式包和编辑器都不受影响：录下主线程所有计时的 Profiler 标记，遇到 25 ms 以上的帧就写一行 `[Markers]`，列出最耗时的标记。开发版用 `unity command build run --options '["Development"]'` 出包，第一次没出包，是因为 `ProfilerRecorderHandle.Handle` 不是公开成员，编译失败。2026-12-02 用过一次后已删除，见下一节。

### 2026-12-02 夜间一轮：交互帧

天玑 8100（Redmi），全页巡检加 Aegisfortia 自动演奏 10 秒（`TestResults/ui-long-frame-tour-all.ps1`），共九轮（`fix3`–`fix8` 等）。目标是加载画面以外不出现 25 ms 以上的帧。

改了什么：

- 开局：资源包索引改在后台线程打开（`MaterialPackStore.OpenSharedAsync`），点「开始」后加载幕淡入时的 119 ms 帧消失。之前试过把打歌视图提前实例化（只改了加载画面后面那一帧），已撤回，只留计时片段。
- 曲库：隐藏时在后台一帧一个地预建另一种布局（列表/网格）的格子（`VirtualListView.PrewarmCell`），切到网格从 60 ms 降到 25 ms 以下（偶尔绑定封面 31 ms）。试听要等页面静止（幕已升起、列表入场结束、没有惯性滚动、换歌后 0.4 s）才开始播放。
- 弹窗：`LibraryModal` 新增 `stayAwake`，用自己的嵌套画布开关，不再 `SetActive`。只用在「编辑资料」和奖牌选择上。`LibraryUi.IsOnShownCanvas` 现在把关着的嵌套画布也算隐藏。
- 编辑资料：52 / 37 ms 降到 25 ms 左右。头像格在构建时逐个唤醒。
- 奖牌选择：71 ms 降到 25 ms 以下。个人页显示后一帧画一块奖牌预热；打开后每帧最多画 4 块。滚动回调只在打开且不在分步绑定时生效，之前内容尺寸一变就会一次画完。
- 个人页：列表行在构建时预建，出现时每帧绑定一行（右侧卡片晚 0.1 s 才升起）。第一次打开 47 ms 降到约 28 ms。
- 成就切分类、商店切分类：每帧绑定 1 行或 1 个商品，跟着逐个淡入的动画走。新成就行分三步构建（`AchievementRow` 的 `stepwise`）。
- 设置：首页空闲时预建设置卡片；开发标签的日志列表推迟一帧刷新。
- 服务器页：卡片一步建一张。回首页时的曲库摘要推迟一帧。

还剩的 25 ms 以上的帧：

| 时机 | 耗时（ms） | 原因 |
| --- | --- | --- |
| 进曲库、结算返回曲库 | 39–41 | 流式试听 `AudioSource.Play()` 同步打开音频流约 33 ms。现在只在页面完全静止时发生 |
| 点搜索框 | 30–36 | TMP 在 `LateUpdate` 里同步打开安卓软键盘，约 25 ms |
| 首页空闲预建 | 26–30 | 商店整页开画布（`canvases` 15–17 ms），首页有空闲动画，看得到 |
| 翻页、回首页偶发 | 30–100 | 渲染线程或呈现等待（`render` / `afterRender`），不固定 |
| 打歌退出到曲库 | 27–44 | `TransitionBlank` 和黑幕淡入期间，按加载算 |
| 开发标签日志 | 28–32 | 只在测试模式有日志时出现 |

表外的交互帧（切网格、成就和商店分类、编辑资料等）在 25 ms 上下波动，轮次之间差异较大。临时探针 `MarkerProbe.cs` 只能给出引擎级标记（看不到脚本），已删除。

### opensekai.com 页面

以下为旧内置浏览页面移除前的测量记录。`OpenSekaiSiteClient.ReadAsync` 和 `ServerScreen.FinishStepsAsync` 随该页面退出。现行网页服务器由 `ServerScreen.OpenServer` 进入平台 WebView。见 [服务器页面](../architecture/server-screen.md#opensekaicom)。

天玑 8100（Redmi），`TestResults/os-long-frame-tour.ps1`：冷启动后进服务器，目录翻两遍（滑动、切分区、切难度、排序、点开两张谱面、试听），再开关编辑和添加服务器卡片。每轮前清空 `SonolusCovers`、`SonolusThumbnails`、`SonolusPreview` 缓存。改动前手机约 30 °C，之后几轮在 37–45 °C 之间，越往后越热，所以后几轮的数字偏保守。

只算服务器页面内的帧（`MARK Server` 到 `MARK Server back`）：

| 轮次 | 长帧数 | ≥ 50 ms | 最长（ms） |
| --- | --- | --- | --- |
| 改动前 `os-base` | 62 | 26 | 1350 |
| 字形、列表、后台解析 `os-fix3` | 15 | 0 | 45 |
| 最终 `os-fix8` / `os-fix9` | 7 / 10 | 0 | 33 / 44 |

改了什么，按原来的耗时排：

- 切难度第一次 1350 ms、点开谱面 265–298 ms、翻页 473 ms：站点返回的曲名、谱师、标签不在启动时预热的字形里，标签在绘制那一帧补字。现在应答到达后先 `LibraryUi.AddGlyphsAsync`，每帧约 6 ms、一次 3 个字地补完，再绑定列表。
- 目录第一屏 404 ms、滚动 164–473 ms：一次绑完一整屏格子，滚动时现建格子。现在等待应答时预建一屏格子，填完后再多建两行；新的一页一帧绑一格（`DeferBinding`）；加载下一页用 `AppendItems`，屏幕上已有的格子不重新绑定。
- 应答 JSON 改在后台线程解析（`OpenSekaiSiteClient.ReadAsync`）。
- 封面：原来在主线程 `LoadImage` 解码一张 740 px 封面 18–33 ms，后来改用 `UnityWebRequestTexture`，又剩下取像素 15–18 ms。最后在安卓上用 `BitmapFactory` 在后台线程解码（`AndroidImageDecoder`），完全不建原图纹理，原图大小的像素数组复用（`PixelArrays`）。中间几轮里，切分区时 55–82 ms 的帧在 `render`、`list.bind` 之间换着出现，每次都带 `gc=1`：是每张封面 2.2 MB 的新数组让增量回收跟不上，触发了阻塞式回收。数组复用以后，这类帧没有再出现。
- 试听：流式加载（`streamAudio`），写缓存文件改到后台线程。
- 点开谱面 21–24 ms、进目录 15–21 ms。该版将整页同步构建改为先建顶栏和左栏（目录只建顶栏），余下界面随滑入逐帧构建（`ServerScreen.FinishStepsAsync`）。改后这两项未再出现在当轮长帧日志里。

还剩的 25 ms 以上的帧：

| 时机 | 耗时（ms） | 原因 |
| --- | --- | --- |
| 切分区、切难度 | 25–44 | 点下去那一帧，`Restart` 把列表清空，约 24 个格子逐个 `SetActive(false)`，`list.items` 23–26 ms。要省掉需要 `VirtualListView` 支持格子不停用、原地等新数据，影响所有列表，没有做 |
| 翻页、滚动、切页偶发 | 25–30 | 只有 `render` / `afterRender`，没有脚本计时，手机 44 °C 以上时更多 |
| 谱面详情到达 | 25 左右 | `os.chart.detail` 8–14 ms，加上同帧的布局 |


## 代码从哪里读

| 入口 | 实现与维护要点 |
| --- | --- |
| 首页调度 | `HomeScreen.PrepareHomePage`、`HomePageScreen.PrepareEntry`。首页滑动停稳后只轮转当前页的卡片。选中入口后，数据准备与入场动画并行，主线程每帧约 2 ms 的预算在步骤之间检查。单个过大的构建步骤仍然会超时 |
| 字体与形状 | `FontAssetRebuilder.BakeLibraryGlyphs` 从固定 UI 文案收集中文字形。中黑、粗体各新增 360 个，分别在原 2048² 图集上持久化到 1,094 个，无需新图集页。更新生成资产时同步 `Tools/generated-assets.txt`。玩家自定义文案仍走动态字库。`LibraryShapes.RoundPreload` 提供工作线程绘制、主线程上传的现成范例 |
| 资源包界面 | `PackScreen.Build`、`PackOverviewPage.Build` 提前分步构建总览。`PackScreen.PrepareSelectedEntry` 在卡片展开期间用工作线程打开共享存储（`MaterialPackStore.OpenSharedAsync`）并读取索引，`SetPresented` 直接使用读到的结果；其他入口仍同步读取。入场淡入允许点击，返回、导入、模式选择和列表具有优先级。保留自动演示和存档中选择的资源包 |
| 资源包演示 | `PackDemo.StartAsync` 在后台解析配置绑定。`LiveViewFactory.CreateDemoViewsAsync` 异步载入并实例化视图，摄像机在准备期间停用。`LiveFrontView.PrepareDemoEffectsAsync` 在开始播放前分帧建立相同的打击与长按特效池，并关掉曲目信息页。`LiveDemoController.BeginAsync` 把视图设置、背景载入和开局各放一帧，期间摄像机画进一张备用纹理，正在播放的旧演示暂停。静音预览在开启声音时才加载音效包。正式打歌和商店舞台预览继续使用原同步入口 |
| 服务器 / 商店 | `ServerListPage.Build` 分步建列表，服务注册表变更时刷新。`ShopScreen.PrepareContent`、`ShopView.PrepareNextTile` 分步准备商品卡和静态文字；余额、拥有和使用状态在进入时更新 |
| 剪辑 / 段位 | `ClipsScreen.PrepareSelectedEntry` 在工作线程读取并排序已保存的剪辑、模板。最终版的 `ClipsView.PrepareEntryWidgets` 按实际存档数量预建控件，点击时仍读取最新数据。`DanScreen.Reload` 只读段位相关奖牌数据，避免打开段位时读取完整玩家档案 |
| 设置标签 | `LibrarySettingsPanel.SelectTab` 按标签延迟构建，每个标签独立持有 `LibrarySettingRows`，切换时只刷新当前控件。开发页的 `LocalLogPanel.Refresh` 仍会读取日志文件；如果重现明显停顿，记录当时日志数量和耗时 |

这些首页入口和弹窗在 Library 场景内创建。已有曲库预加载可以继续复用。可移到工作线程的有文件读取、解析、排序和像素计算；UI 对象创建、TMP 绑定、纹理上传则通过分步执行或 Unity 的异步 API 准备。首次比再次慢时，先确认首次承担了哪些工作，再选预加载时机。

## 两个容易重新引入的回归

- **演示取消。** Unity 正在把异步实例接入层级时，直接取消原生实例化曾触发 103 条相同的 `AssetChangedNotifier: Cannot unsubscribe an invalid EntityId.` 断言。当前实现立即撤销展示请求，让已发起的实例化完成，再检查请求是否仍有效并清理隐藏对象。复现必须等到 `LiveDemo/PreparingViews` 已创建再退出。只在 280 ms 防抖窗口内返回会漏测。
- **演示里的曲目信息页。** 它必须在视图首次激活之前关掉。先激活再关时，演示启动确实变快，但首次回到首页那一帧从约 30 ms 变成约 100 ms：首页第一个文字多花了约 73 ms。每次改演示启动顺序后，都要另测首次离开资源包的那一帧，进场采样窗口覆盖不到它。
- **隐藏页面的文字。** 上一轮提前创建控件时曾出现按钮标签宽度为零。核对个人页和实际按钮文字的截图，保留 `LibraryUi.CreateText` 的文本初始化顺序，以及 `ProfileHistoryInteractionTests` 的相关断言。

## 下次恢复真机验证

1. 先确认要测的包。用 `Get-FileHash -Algorithm SHA256` 核对本地 APK。保留原存档覆盖安装，手机解锁后记录刷新率、首页页码和当前资源包预设。旧版与新版均用同一路径、同一存档，重启进程测首次，同进程返回再进入测复开。
2. 优先测资源包。分别记录点击至界面可操作、演示准备期间提前返回是否生效，以及演示首帧前后的最长间隔。重进保留至少 7 秒采样，并截图确认判定与连击在播放。另走一遍本地谱面自动演奏，观察普通打击及长按特效。
3. 然后测剪辑。翻到练习首页后，一轮尽快点击，一轮停留到预加载完成再点。记录翻页及停留期间的峰值、剪辑首开和复开，核对列表、第一段剪辑的步骤与时长。这样可以发现卡顿有没有被挪到首页。
4. 如仍有长帧，再分别给数据读取、UI 绑定、TMP 首次绘制、特效池建立和演示第一帧加计时。资源包第一版曾在点击后约 0.54–0.68 秒和 0.91–1.24 秒分别出现长帧，分段采样比只取总耗时更容易确定下一步。

本工作区保留了下列 PowerShell 脚本。在独占已解锁的 PLQ110、覆盖安装完成后，从仓库根目录运行，传入新的标签可保留历史样本。脚本内有本机设备标识和横屏触点，换手机前需核对。构建、脚本、原始帧、截图和 XML 均在 Git 忽略目录；换机器时可复制 `TestResults` 和所需 APK。

```powershell
./TestResults/ui-entry-extra.ps1 -Version NextA -Section Resources
./TestResults/ui-entry-extra-resources-interrupt.ps1 -Version NextA
./TestResults/ui-entry-extra.ps1 -Version NextA -Section Clips
./TestResults/ui-entry-extra-home-idle.ps1 -Version NextA
```

只有干净检出时也可手工重建同一指标。用 `adb shell dumpsys SurfaceFlinger --list` 找到游戏的 `SurfaceView[io.github.opensekai/…](BLAST)#…` 层（名字以 `SurfaceView[io.github.opensekai/` 开头、带 `BLAST`）。点击前后每约 0.28 秒读取该层的 `--latency` 环形缓冲，取每行第二列实际呈现时间，剔除 0 和最大整数哨兵，汇总去重排序，相邻差值除以 1,000,000 得到毫秒。同一次呈现可能出现在多次读取中。截图放在帧时间窗口之外，结束时核实点击到达了预期页面。稳态打歌另有 [FPS 采集工具](../../Tools/measure-android-fps.ps1)。

## 验证证据

| 本机文件（均在 `TestResults/`） | 内容 |
| --- | --- |
| `ui-entry-extra-pages-baseline.txt`、`ui-entry-extra-hotspots-baseline-repeat.txt` | 基线页面与热点复测。设置初测另见 `ui-entry-extra-settings-baseline.txt` |
| `ui-entry-extra-pages-pagesv1.txt`、`ui-entry-extra-hotspots-pagesv1-repeat.txt`、`ui-entry-extra-practice-pagesv1-repeat.txt` | 第一版页面、热点、剪辑与段位复测。设置详见 `ui-entry-extra-settings-pagesv1.txt` |
| `ui-entry-extra-resources-interrupt-pagesv1.txt`、`ui-entry-device-extraPagesV1ResourcesInterrupt*` | 第一版准备中返回、回到首页、重进播放的 7 秒窗口和截图 |
| `ui-first-display-extraV1b*.txt`、`ui-first-display-extraFinalA*.txt`、`ui-first-display-extraFinalB*.txt`、`ui-entry-extra-extra*HomeIdle.txt`、`ui-entry-device-extraFinalA*` | 最终版复测与同场第一版对照的原始帧和截图，含演示中断、立刻点击剪辑和自动演奏 |
| `ui-timing-Timing*.txt`、`ui-timing-Fix*.txt` | 分段计时日志。Timing 是改动前，Fix1–Fix9 是各轮尝试；Fix1–Fix6 记录了首次回首页的回归，Fix9 是定稿做法 |
| `ui-first-display-extraEntry*.txt`、`ui-entry-extra-extraEntryAHomeIdle.txt`、`ui-entry-device-extraEntryA*` | 进场版的原始帧和截图，含首次与再次离开、演示中断、剪辑、首页空闲和自动演奏 |
| `ui-entry-home-menu-Edit.xml`、`ui-entry-home-menu-Play.xml` | 62 项 EditMode 和 10 项 PlayMode 专项回归通过。涉及字体、设置、商店、演示谱面、首页、服务器、剪辑和段位 |
| `ui-entry-pack-demo-cancellation-red.xml`、`ui-entry-pack-demo-regression.xml` | 精确取消时机的失败记录与修复后的 12/12 通过记录，包含演示播放、退出、重进、声音开关和共用特效 |
| `ui-entry-clips-regression.xml` | 最终版追加剪辑预建后，首页进入剪辑并打开选谱、剪辑播放与从暂停退出两项通过 |
