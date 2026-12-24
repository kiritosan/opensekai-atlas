# 编辑器菜单

> 目的：把工程里可用的编辑器菜单列全，说明每个菜单做什么、什么时候该用。
> 适用读者：开发者、测试人员。
> 前置条件：工程能在编辑器里正常编译（见 [环境与运行](../getting-started/build-and-run.md)）。
> 最后更新：2026-11-17

## 概述

菜单分三组：`OpenSekai/Library/*`（场景与流程校验）、`OpenSekai/Dev/*`（构建规则自检）、
`OpenSekai/*`（AssetBundle 打包）。CRIWARE 的菜单来自官方插件，与本次重构无关。

## 核心内容

### `OpenSekai/Library/*`

| 菜单 | 什么情况下用 | 输出 |
| --- | --- | --- |
| `Create or Update Scene` | 首次搭场景，或场景外壳需要重建 | 只在目标不存在时复制 UI 外壳；当前场景有未保存改动时拒绝执行 |
| `Begin Startup Check` | Play 模式下窗口没焦点、需要后台推进时 | 临时允许后台运行，停止 Play 后恢复 |
| `Verify Running Scene` | 每次改完曲库/入口，验证是否还正常 | `[LibraryCheck] {...}` 一行 JSON |
| `Play Local Baseline Automatically` | 不开外部曲包，用内置 64 音符样本验证打歌 | 直接调 `PlayService.StartAsync`，跑完出结果面板 |
| `Play Local Baseline Manually` | 同上，但走手动判定 | — |
| `Retire Local Playback Check` | 退出上一条菜单开的打歌 | 按「中途退出」结算 |
| `Verify Direct Play Failures` | 改过开局失败分支后回归 | 依次验证缺文件、坏谱面、取消、重复请求、失败清理 |

`[LibraryCheck]` 的字段含义：

| 字段 | 期望 |
| --- | --- |
| `valid` | `true` |
| `scene` / `route` | `Library` |
| `libraryEntries` | `1`（一个 `LibraryEntryPoint`） |
| `editorEntries` | `0`（不再有 `MusicScoreMakerEntryPoint`） |
| `lightweightLibraryScreens` | `1` |
| `homeScreens` | `1`（冷启动时 `page` 为 `home`，从打歌回来为 `library`） |
| `eventSystems` | `1` |
| `isStartingPlayback` | `false` |

### `OpenSekai/Art/*`

| 菜单 | 什么情况下用 | 输出 |
| --- | --- | --- |
| `Rebuild Music Info Page` | 维护旧版曲目信息页布局（`MusicInfoPageBuilder.cs`） | 设置 `Assets/Graphics/Textures/MusicInfo/*.png` 的导入参数（不压缩），重建 `FrontUIView.prefab` 里 `MusicInfo` 画布的全部子节点并重新连好 `MusicInfoView` 的字段；命令行用 `-batchmode -executeMethod OpenSekai.EditorTools.MusicInfoPageBuilder.RebuildFromCommandLine` |

### `OpenSekai/Brand/*`

| 菜单 | 什么情况下用 | 输出 |
| --- | --- | --- |
| `Export App Icons` | 改了品牌标的几何或配色（`App/UI/Home/BrandArt.cs`）之后 | 重画 `Assets/Graphics/Icons/AppIcon*.png` 与 `docs/images/app-icon.png`，设为不压缩，并在 Player Settings 里指定桌面图标和 Android 自适应图标两层；命令行用 `-batchmode -buildTarget Android -executeMethod OpenSekai.EditorTools.BrandIconExporter.ExportFromCommandLine`。活动目标不是 Android 时拒绝导出（弹窗并抛异常，命令行退出码 1），不写任何文件 |

### `OpenSekai/Dev/*`

| 菜单 | 用途 |
| --- | --- |
| `Verify Recording Permission Rule` | 断言权限剥离规则不删 `tools:node="remove"` 标记；期望 `plainDeclarations=0 removeMarkers=2` |

### `OpenSekai/Screenshots/*`

| 菜单 | 用途 |
| --- | --- |
| `Capture Sample Set (2800x1272)` | 用第一首已安装曲包拍一套样张（曲库、设置、结算、信息页、打歌），输出到 `TestResults/screenshots/<时间>/` |
| `Capture Sample Set (1750x795)` | 同上，1750x795 |
| `Open Last Output` | 打开最近一次截图输出目录 |

完整用法见 [截图工具](screenshot-tools.md)。

### `OpenSekai/AssetBundles/*`

| 菜单 | 用途 |
| --- | --- |
| `Build Asset Bundles And Info` | 按 `OpenSekaiAssetBundleBuildPipeline` 里的白名单 bundle 打包到 `Assets/StreamingAssets/data`，并重写 `AssetBundleInfo.bytes` |

菜单名是 `AssetBundles`（连写）。写成 `Asset Bundles` 会提示菜单项无效。

## 示例

日常改完曲库页的验证组合：

```text
1. 等编译（控制台无 error CS）
2. Play
3. OpenSekai/Library/Verify Running Scene   → [LibraryCheck] "valid":true
4. OpenSekai/Library/Play Local Baseline Automatically → 1,000,000 / S
5. Stop
```

## 常见问题与故障排查

- **菜单点不动 / 没反应**：Unity 正在编译或处于 `is_changing` 状态，等编译完成再点。
- **`Play Local Baseline*` 报样本缺失**：内置样本不在预期目录，菜单会给出明确提示而不会创建曲包。
- **`Verify Running Scene` 报 `valid:false`**：先看 `scene` 与 `libraryEntries` 两个字段，通常是场景里多了/少了入口对象。

## 相关文档

- [环境与运行](../getting-started/build-and-run.md)
- [AssetBundle 与清单](../architecture/asset-bundles.md)
- [故障排查](troubleshooting.md)

### DJ 演奏动作图鉴

在 Library 中选好包含两套演奏骨骼的 DJ 背景资源包，进入 Play 模式，执行 `OpenSekai/DJ/Export Motion Gallery`。导出完成后会定位到本地 `TestResults/DjMotionGallery/index.html`，再次执行会覆盖该文件。生成文件内嵌角色贴图渲染结果，仅供本地检查，不提交仓库。

- 使用当前演奏资源包，分别从初始姿势播放两位角色的全部演奏片段。图鉴不包含大厅与结算骨骼。预览镜头比演奏画面宽，便于核对伸手和举手动作。
- 动态片段取 16 个等间隔样本，末帧不重复循环起点。静态姿势只采一帧。网页支持按角色、名称和类型筛选，空格暂停，左右键逐帧查看。分类按名称推断，片段能独立显示并不代表原版游戏使用了该动作。
- 可以在进度条取消导出。导出过程读取已安装的资源，使用独立相机和临时画布，不改动游戏布局和存档。
