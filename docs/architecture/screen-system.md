# 页面系统

> 目的：说明引擎自带的 `ScreenManager` 页面栈怎么工作、现在还剩哪些页面、曲库页为什么不在这个系统里。
> 适用读者：开发者（加页面、改页面栈行为、排查「界面没出来」）。
> 前置条件：读过 [模块划分](modules.md)。
> 最后更新：2026-12-11

## 概述

页面系统是既有工程留下的基础设施：一张注册表（`EntryScreenLayers.asset`）把「页面类型枚举」映射到
「`ScreenLayerData` 资产」，每个资产再按名字去 `Resources/screen/prefabs/`（`Assets/Graphics/Resources/screen/prefabs/`）找 prefab。
当前注册表有三个条目。曲库由独立的 `LibraryScreen` 负责。

`ScreenManager` 保留场景组件与公开入口。页面栈由 `ScreenStackService` 处理，对话框队列由 `DialogService` 管理，淡入淡出、相机和模糊由 `TransitionService` 协调，`HeaderService` 应用页头配置。

## 核心内容

### 加载与推送

```text
ScreenStackService.LoadEntryScreenLayers()            OpenSekai.Game/Screens/ScreenStackService.cs
  ResourceCatalog.EntryScreenLayers（"Screen/SceneEntry/EntryScreenLayers"）
    → 遍历 Entries，写入 screenMap[entry.ScreenType]
PushUIScreen(type)  →  screenMap 查不到 → LogError("Not Found ScreenLayer;")
                    →  查到 → ScreenLayerData.LoadScreenLayerPrefab()
                             Resources.Load<GameObject>("Screen/Prefabs/" + name)（失败再试小写路径）
```

- 页面栈是 `LimitedStack(16)`，超过上限会**静默丢弃最老的页面**。
- `ScreenLayer` 的生命周期动画是空壳：`PlayStartAnimation()` / `PlayExitAnimation()` 直接返回 `Done()`。

### 已注册的三个页面

| 页面 | 触发方 |
| --- | --- |
| `Header` | `LibraryEntryPoint.AddScreen` |
| `TouchEffect` | 同上 |
| `LiveLoading` | `PlayService.StartAsync` 调 `_surface.PushLiveLoading()`，由 `LegacyPlayPorts` 执行 `PushUIScreen(MenuScreenType.LiveLoading, false)` |

`Assets/Graphics/Resources/screen/data/` 的三个 `ScreenLayerData` 与同级 `prefabs/` 中的三个 prefab 一一对应。

### 曲库页不在页面系统里

`LibraryScreen` 装配曲库组件，`LibraryView` 建 Canvas 与相机（`LibraryScreenCamera`，`ScreenSpaceCamera`，相机 `depth = 100`），
页面通过 `LibraryPageRegistry` 对外暴露 `ILibraryPage`（`IsReady` 等）。`LibraryPresenter` 处理导入、开局及结果，`LibraryModel` 负责列表排序。
这样做的原因：曲库页是全新写的，不需要旧的 prefab/注册表链路，也能被相机截图工具直接渲染。

开局前检查曲库是否就绪的是 `LegacyPlayPorts.IsLibraryReady`：首页正显示服务器页或剪辑页时直接算就绪；否则看 `LibraryPageRegistry.Current` 的 `IsReady`，为空才回退到旧的
`IsActiveScreen(MenuScreenType.MusicScoreMakerTop)`（该页面已删除，回退分支实际不会命中）。

### 曲库里的「随机」

列表里只要有能演奏的歌，就多一项「随机」（`LibraryModel.Random`，没有曲包的占位条目），信息全是问号，不计入曲数。它默认排在列表末尾，玩家可以在设置「画面 → 曲库 → 随机选曲的位置」改到开头（曲库上千首时不用拉到底）或不显示（`ApplicationLocalSettings.LibraryRandomPosition`，默认 `Bottom`）。曲库页通过 `LibraryViewState.OffersRandom` 和 `RandomAtBottom` 摆放它，剪辑和段位的选曲卡没有。在曲库页打开设置改了这一项，关上卡片前列表就已重排（`LibraryPresenter.OnSettingsChanged`）。

- 选中它点「开始演奏」：`LibraryPresenter` 从当前列表抽一首能演奏的歌（搜索和分组会缩小范围），`LibraryBrowser.SpinTo` 让列表接着往下滚，停在抽中的歌上，右侧显示它的信息 0.8 秒后开局。当前开着的模式照常生效。
- 滚动时列表首尾相接，索引超出曲数就从头取，所以只有几首歌也能滚。滚动距离固定，与曲库大小无关，中途在滚得最快时跳到抽中的歌附近。只飞过去的封面不解码。
- 滚动期间整页不接受点击，返回键取消并回到「随机」。曲库在滚动中重新载入也会取消。

### 刷新与响度分析

曲库顶栏的「刷新」先弹确认卡（`LibraryRefreshPanel`），确认后才重新读取全部曲包文件夹和游玩记录（`LibraryPresenter.Resync`）。卡上的「重新分析全部响度」每次打开都是关的：

- 关着（快速刷新）：音频文件名和文件戳都没变的歌保留已测的响度，只测新加的和音频改过的（`SongPackageManager.RescanItems(keepLoudness: true)`）。
- 打开：丢掉全部测量结果，每首重测。这是测量结果出错时的兜底，曲库大时要很久。

读文件夹和测响度都在进度卡（`FileTaskPanel`）下进行，卡片盖住整页。读文件夹时进度条来回走；测响度时按「已测 / 总数」填满，可以取消。取消后已测的保存，剩下的在下次曲库重新载入时由 `LibraryLoudnessScanner` 在后台补上。导入新曲包后的补测不弹卡，照旧在后台进行，只在状态栏显示进度。

### 快速滚动条

曲库列表（曲库页和剪辑、段位的选曲卡）内容超过 4 屏时，右侧有一个可拖动的滑块（`ListFastScroller`，挂在列表的 `ScrollRect` 上）。玩家拖动、甩动列表或滚鼠标滚轮时它出现，停下 1.2 秒后淡出；随机滚动、重新渲染等程序滚动不会让它出现。拖住滑块时列表的位置跟着滑块在轨道上的位置走，期间不加载封面，松手后再给屏幕上的格子补上。只有滑块本身接受点击，轨道旁边的行照常能点。

### 首页与开屏也不在页面系统里

冷启动时 `LibraryEntryPoint` 同时建出 `LibraryScreen`（先不上屏）和 `HomeScreen`（开屏 + 首页），两者都是代码构建、各带一台相机，
同一时刻只开一台。曲库「不上屏」只关相机、`GraphicRaycaster` 和试听，`IsReady` 不变，所以等曲库的工具照常工作。
从打歌回来时曲库直接上屏，首页在后台待命，曲库左上角的返回键回到首页。细节见 [首页、开屏与品牌标](home-and-brand.md)。

### 场景枚举

`Sekai.SceneManager.Scene.Library = 10` 追加在旧枚举末尾，没有重排既有值。

## 示例

加一个新页面（例如「曲包详情」）需要的四步：

```text
1. 在 Assets/Graphics/Resources/screen/prefabs/ 放 prefab（名字与 ScreenLayerData 的 name 一致）
2. 建一个 ScreenLayerData 资产，name 与 prefab 同名
3. 在 EntryScreenLayers.asset 的 Entries 里加一条（ScreenType + ScreenLayerData 引用）
4. 代码里 PushUIScreen(<ScreenType>) —— 枚举值必须先在 MenuScreenType 里定义
```

如果新页面像曲库页一样是代码构建的，就别进这套系统，走 `LibraryPageRegistry` 的模式。

## 常见问题与故障排查

- **日志 `Not Found ScreenLayer;`**：注册表没这条，或 prefab 名字对不上。
- **推了页面但没显示**：检查 prefab 的 Canvas 渲染模式；`ScreenSpaceOverlay` 不会被任何相机渲染（截图工具也拍不到）。
- **页面被莫名顶掉**：栈上限 16，`LimitedStack` 会丢最老的。

## 相关文档

- [模块划分](modules.md)
- [AssetBundle 与清单](asset-bundles.md)
- [重构日志 2026-11](../changelog/2026-11-refactor-log.md)
