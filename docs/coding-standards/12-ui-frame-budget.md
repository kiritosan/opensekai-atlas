# 界面的帧预算：隐藏、分步构建、读文件

## 概述

首页和各个入口页面都是代码构建的界面，大部分在首页静止时就在后台建好，点进去时只打开画布。这样做的前提是三件事都守住：隐藏的页面不再干活，后台构建每一步都放得进一帧，点击和翻页的那一帧不第一次读文件。下面三条规则来自天玑 8100 上的实测，数据和来龙去脉见 [界面性能交接](../operations/ui-performance-handoff.md)。

真机基准为天玑 8100、120 Hz。`LongFrameLog` 取设备刷新率与有效帧率上限中较低的一项计算帧预算，记录达到帧预算 1.35 倍的帧。阈值限制在 10–25 ms，满速 120 Hz 时约为 11.25 ms。见 [Android 日志采集](../operations/android-logs.md#长帧日志)。

## 12.1 页面隐藏：关画布或相机，不停用对象

- 页面的最外层画布在不激活的对象上配好（画布、`CanvasScaler`、`GraphicRaycaster`），再激活对象、立刻关画布。缩放器加在已激活的对象上时会按默认 1 倍算尺寸，画布在它改正之前关掉，就会一直停在屏幕像素尺寸上。
- 显示和隐藏只开关画布和射线检测（`canvas.enabled`、`raycaster.enabled`），不调用 `SetActive`。整棵对象停用再启用，每次都要把每个组件停用、启用一遍，再重建整张画布。
- 页面隐藏时对象仍然激活，所以：
  - 靠 `OnDisable` 收尾的组件（按压缩放、下拉框、横滑、长按）还要在 `OnCanvasHierarchyChanged` 里用 `LibraryUi.IsOnShownCanvas` 判断画布是否关了，关了就照停用处理。
  - 带 `Update` 的组件用 `LibraryUi.RootCanvasOf` 缓存最外层画布，画布关着就跳过这一帧。
  - 页面自己的 `SetPresented(false)` 显式停掉预览、动画和弹窗，不指望停用帮忙。
- 重新打开画布要把整页重新合批一次（12–27 ms，落在打开那一帧）。所以首页的入口页面在后台画好以后，只开关相机：
  - 页面在构建时设好 `HomePageScreen.PageCanvas`，`SetPresented` 里开关相机和射线检测之后调用 `ShowCanvas(presented)`。
  - 首页空闲时调用的 `PrepareIdle` 在页面准备完（`IsDrawnAhead` 为真）之后，用单独一步把画布打开，相机仍关着。之后画布一直开着，隐藏时只关相机。曲库本来就是这样；首页自己第一次显示时打开画布，之后隐藏也只关相机和射线检测，并发出 `LibraryUi.PageHidden`。
  - 判断页面是否显示一律用 `LibraryUi.IsShown` / `IsOnShownCanvas`，它们把画布关着和相机关着都算隐藏；不要直接读 `canvas.enabled`。
  - 只关相机时组件收不到 `OnCanvasHierarchyChanged`。手势进行中（按压、下拉框、横滑、长按）要订阅 `LibraryUi.PageHidden`，结束时退订；`ShowCanvas(false)` 会发出它。
  - 前提是页面隐藏后完全静止：画布开着时，隐藏的页面里任何改动都会让整页在首页的帧里重新合批。隐藏后还要反复在后台重新绑定的页面（成就页每次打开后和每局之后都重新准备列表）保持关画布。

## 12.2 后台构建：一步放得进一帧

- 一步的预算：冷机天玑 8100 上约 10 ms。首页每帧本身有 8–10 ms 开销，加起来不到 25 ms。
- 页面的 `Build()` 迭代器用 `yield return null` 分步。一块大部件（一个面板、一个视图、一个弹窗）本身超过预算时，把它做成能分步的部件：
  - 构造函数加 `bool stepwise = false`，原来的构建写成私有迭代器，存进 `internal IEnumerator<object> Steps { get; }`。
  - 不分步时构造函数调用 `LibraryUi.RunSteps(Steps)` 一次建完，测试和别的调用方照旧。
  - 主人在自己的构建里写 `while (part.Steps.MoveNext()) yield return null;`。
  - 原来在构造函数里赋值的 `readonly` 字段改成普通字段。
- 只在少数时刻打开、且打开那一刻本来就在过场里的部件（例如段位结算页），可以从一开始就建在关掉的根节点下，组件第一次显示时才启用。点按钮打开的弹窗不这样做，否则代价会落到点击那一帧。
- 列表的预备绑定同样一行一步，新建一行和填这一行也分开。
- 长帧日志里的 `页面:stepN`、`prepare:页面` 超过预算时，就在那一块里再切一刀。

## 12.3 读文件：点击和翻页的帧不第一次读

- 交互帧（点击、翻页、进出页面）里可以读已经缓存的数据，不在主线程第一次读某个文件或第一次反序列化某种类型。在 IL2CPP 下，第一次反序列化一种类型的开销远大于之后解析同样大小的文件。
- 需要提前读的数据，在用户看不到的时刻（启动画面、首页静止、卡片展开）放到后台线程：
  - 后台只调用纯读取函数，产出新对象，不碰主线程会用的缓存。
  - 主线程第一次需要时接过结果，接之前确认文件没变（例如长度一致）；变了就照常同步读。`RankingHistory.Preload` 是这样做的。
  - 没法安全接过结果时，至少让一份备用实例在后台把同样的文件读一遍再丢掉，把 JSON 读取器的初始化和文件缓存先做掉（`PlayerProfileStore.Preload`）。
- 页面要读的数据，放在 `PrepareSelectedEntry` 的 `Task.Run` 里读，参照 `PackScreen` 和 `ClipsScreen` 的 `ReadEntryAsync`。
- 新增读文件的地方要包一层 `FrameSpans.Measure`，长帧日志才能指到它。
- 资源包（AssetBundle）里的预制件和图片同理：在准备阶段用 `AssetBundleUtility.PreloadAssetsAsync` 在加载线程读好，之后同步的 `LoadAsset` 直接拿缓存。资源包演示的特效预制件和背景图是这样做的。

## 12.4 运行时才知道的文字和图片

服务器上的曲名、谱师和标签在启动时还不知道，`WarmGlyphs` 预热不到；远程封面也要在运行中解码。

- 网络应答到达后、列表或标签绑定之前，用 `await LibraryUi.AddGlyphsAsync(普通文字, 粗体文字, token)` 把这批文字的字形加进字库。它每帧只花约 6 ms，一次补 3 个字，标签画出来时字库里已经有了。不要让标签自己在绘制或滚入的那一帧补字：天玑 8100 上一页 30 个新曲名在一帧里补了 1.3 秒。补字的耗时随字数增长（每字约 1.8 ms，每次更新另有约 3 ms），一次补完一整页同样会超预算。
- 粗体标签用粗体字库，其余用中黑字库。只把文字交给会显示它的那套字库，另一套不补。
- 服务器返回的 JSON 在后台线程解析（`UniTask.RunOnThreadPool`），模型只读 JSON、不碰 Unity 对象。
- 封面走 `JacketThumbnails`，原图不建纹理：
  - 安卓上由 `AndroidImageDecoder` 在后台线程用 `BitmapFactory` 解码，同时最多两张。`LoadImage` 和 `UnityWebRequestTexture` 都会把整张原图传给 GPU，一张 740 px 封面在渲染里占 16–70 ms，而原图只有 CPU 要读。
  - 安卓解不了的文件和编辑器里，退回 `UnityWebRequestTexture`，每帧最多一张，主线程只把字节复制进复用的缓冲区。
  - 缩小、取色和缩略图的 PNG 编码在后台线程。`ImageConversion.EncodeArrayToPNG` 可以在后台线程调用，结果与 `EncodeToPNG` 逐字节相同。
  - 原图大小的像素数组从 `PixelArrays` 借、用完归还。每张封面都新分配 2.2 MB 时，增量回收跟不上，阻塞式回收会让主线程停 50–70 ms，落在哪一段计时里都有可能。
- 新的一页列表用 `DeferBinding` 和 `BindNextVisibleCell` 一帧绑一格；无限列表加载下一页时用 `VirtualListView.AppendItems`，屏幕上已有的格子不重新绑定。
- 列表的格子在等待应答时预建（`PrewarmCell`），填完第一屏后再多建两行（`extraCells`）：滚动以后，可见范围比顶端多出上方的缓冲行和一行被截断的行。少建了，第一次滑动时就要现建格子，每个 14–22 ms。
- 点开就建的页面照 12.2 的分步写法：点击那一帧只建顶栏和必需的部分，其余在页面滑入时一帧一步建完。页面在滑入的前几帧几乎透明，晚一两帧出现的部分看不出来。依赖后建部分的入口（刷新按钮、开始列出）要等那一步建完。原先用这套写法的 opensekai.com 页面和 `ServerScreen.FinishStepsAsync` 已移除，需要时可从 git 历史找回。

## 相关文档

- [界面性能交接](../operations/ui-performance-handoff.md) —— 三条规则背后的实测数据
- [Android 日志采集](../operations/android-logs.md) —— 长帧日志和 `[FrameWork]` 平均耗时的格式
- [11-animation.md](11-animation.md) —— 页面里的动画由谁取消
