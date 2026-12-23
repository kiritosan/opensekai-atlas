> 现行打歌画包位于 `ArtSource/`。生成器使用随素材保存的尺寸和绘图参数。

# 素材来源清单

> 目的：登记仓库里每一类素材的来源与许可，发布任何二进制之前用它确认仓库不含无授权素材。代码是 MIT，字体是 OFL，其余贴图与音效必须是自制、CC0 或买断授权。每次增删素材都更新这里，数字用文末命令重新生成，不要凭记忆写。
>
> **现状（2026-11-16，0.5.0）**：代码 MIT、字体 OFL，音效 / 音符皮肤 / HUD / 判定特效 / 背景均为自制或 CC0（打击音由 AI 生成后手工编辑，以 CC0 发布；部分演出音含 Freesound 的 CC0 素材，见 [音频署名](../reference/audio-credits.md)）。主界面音乐是 Suno 生成，条款为「限本项目」。`Tools/audit-audio-provenance.ps1` 输出 `AUDIT OK`。

## 判定口径

- **来源只有四类**：`MIT`（本项目代码，以及随许可文件一同收录的第三方 MIT 代码，如 Next SEKAI 引擎）、`OFL`（可随包分发的开源字体）、`自制` / `CC0`（音频与美术）、`限本项目`（生成工具条款不允许公开再授权的音乐，文件旁必须放 `LICENSE-AUDIO.txt`，见 [音频署名](../reference/audio-credits.md)）。
- **状态**：`现行` / `保留` / `已删`。任何新增素材都必须先在这里登记来源与许可。
- 替换美术时统一用**同 GUID 重画**：只覆盖 PNG 字节，保留 `.meta`、`.asset`（切片矩形、九宫格边界、pivot）、GUID 与 prefab 引用。所以换图不需要改 prefab、不需要改代码，也不引入引用丢失。
- 图集里的精灵走 `Tools/apply-atlas-art.ps1`：按精灵 `m_Rect` 与 `m_RD.texture` 的 GUID 定位到真正的图集 PNG，再用 `CompositingMode.SourceCopy` 贴进去。**不要用编辑器里的 `OpenSekai/Paint Kit/2. Apply painted sprites`** —— 它会打印 `applied 157, failed 0` 却不动像素。

## 当前清单

下表是当前清单的摘要；最新数字以 `Tools/audit-asset-provenance.ps1` 的输出为准：

| 资源组 | 路径 | 文件 | 体积 | 来源 / 许可 | 状态 |
| --- | --- | --- | --- | --- | --- |
| 音符皮肤 custom01 | `Assets/Game/Resources/live/note/custom01` | 94 | 2.17 MB | 自制，素材目录 `ArtSource/Notes`；含动态舞台图集 `next_sekai.png`（由同一生成器把本皮肤的音符、箭头、节点、长条和摊平的车道、判定线拼成一张） | 现行 |
| 音符皮肤 custom02 | `Assets/Game/Resources/live/note/custom02` | 94 | 2.17 MB | 自制，素材目录 `ArtSource/NotesV2`；同样含 `next_sekai.png` | 现行 |
| 打击音 live_se_key | `Assets/StreamingAssets/sound/live/tap_se/live_se_key` | 13 | 2.23 MB | AI 生成后由作者手动编辑，CC0-1.0 | 现行 |
| 共享演出音 | `Assets/StreamingAssets/sound/live/sound/live_se/common` | 5 | 2.36 MB | 自制与 CC0 素材，详见音频署名 | 现行 |
| CRI 音频负载 | 全仓 | 0 | 0 | 已删除 | 已删 |
| 主界面音乐 | `Assets/Game/Resources/Music` | 1 | 3.11 MB | Suno 生成，`限本项目`，许可见同目录 `LICENSE-AUDIO.txt`，详见音频署名 | 现行 |
| 界面音效 zen | `Assets/Game/Resources/UiSound/Zen` | 19 | 0.07 MB | CC0-1.0，uisfx「zen」包（github.com/romainsimon/uisfx），许可见同目录 `LICENSE-AUDIO.txt` | 现行 |
| live 背景 2dmode | `Assets/Game/AssetBundles/resources/startapp/live/2dmode` | 2 | 2.61 MB | 自制（`ArtSource/Backgrounds`） | 现行 |
| 加载背景 longLoading | `Assets/Graphics/Resources/loading` | 0 | 0 | 已删除（页面不存在） | 已删 |
| HUD / UI 大图 | `Assets/Graphics/Resources/screen` | 8 | 6.01 MB | 自制 | 现行 |
| 通用背景 commonbg | `Assets/Graphics/Resources/commonbg` | 0 | 0 | 已删除 | 已删 |
| live UI 预制 | `Assets/Graphics/Resources/live` | 10 | 3.82 MB | 自制（画包 `new_effects`） | 现行 |
| HUD sprite | `Assets/Graphics/Sprites` | 14 | 0.09 MB | 自制（画包 `new_hud` + 程序化替身） | 现行 |
| 图集精灵 | `Assets/Graphics/Textures/sactx-*.png` | — | — | 自制 / CC0 | 已删除，精灵迁入 SpriteAtlases（见[材质包导入](material-pack-import.md)） |
| 示例封面 | `ArtSource/SampleCovers` | 22 | 48.93 MB | ChatGPT 生图后由作者手动调整；只用于截图和宣传片，不进安装包 | 现行 |
| 打歌素材 | `ArtSource` 下的五个打歌素材目录 | 220 | 15.83 MB | 自制，`ArtSource/Tools/render.ps1` 按界面风格绘制，两套皮肤各含紫色 Damage 键身和节点。字形取自 Barlow Condensed（OFL）。预览目录另存 3 张示例工作区截图和 3 张音符预览 | 现行 |
| 文档截图 | `docs/images/ui-style` | 81 | 6.2 MB | 自制界面与示例封面的截图，不含第三方素材，见[截图工具](screenshot-tools.md#示例工作区) | 现行 |
| README 宣传动画 | `docs/images/promo` | 18 | 12.68 MB | 自制，剪自 Open Sekai Atlas 项目宣传片：中文 6 段剪自成片，英语、日语各 6 段（`en/`、`ja/`）是同一段落换成对应语言界面重新渲染的。动画 WebP，仅在项目文档中分发 | 现行 |
| 应用图标 | `Assets/Graphics/Icons` | 3 | 0.95 MB | 程序生成（`BrandArt`，菜单 `OpenSekai/Brand/Export App Icons`；原 398 B 占位图已删） | 现行 |
| 字体 | `Assets/Game/Resources/Fonts` | 7 | 36.13 MB | OFL（思源黑体 SC；OpenSekai Sans JP，即思源黑体 JP 的子集修改版，因保留字体名「Source」而改名，说明见 `OFL.txt`；Barlow Condensed SemiBold，许可见 `BarlowCondensed-OFL.txt`） | 保留 |
| 补字字体 | `Assets/Graphics/Fonts` | 3 | 0.06 MB | OFL（Noto Sans Armenian Bold，取自 notofonts，许可见 `NotoSansArmenian-OFL.txt`）。只把 ֎ 烘进 128×128 的静态 SDF 图集，挂在 TMP Settings 的全局后备字体上，用作真·皆传第 13 级的文字等级；静态图集不引用 ttf，ttf 不进安装包 | 现行 |
| 代码 | `Assets/Game/Runtime` | 796 | 2.12 MB | MIT | 保留 |
| Next SEKAI 引擎 | `Assets/Game/Resources/NextSekai` | 4 | 1.8 MB | MIT，Next SEKAI 官方引擎（github.com/Next-SEKAI/sonolus-next-sekai-engine，提交见 `Tools/next-sekai-baseline/upstream.json`）编译出的游玩模式节点与配置，许可见同目录 `LICENSE.txt`，生成方法见[动态舞台基准](next-sekai-baseline.md) | 现行 |
| 动态舞台测试关卡与基准 | `Tools/fixtures/next-sekai-stage` | — | 3.0 MB | MIT，同一上游仓库自带的 8 张测试关卡及由它生成的基准，许可见同目录 `LICENSE.txt`；只用于测试，不进安装包 | 现行 |

字体 36 MB 与代码 2 MB 按许可保留；主界面音乐按「限本项目」条款随包；其余素材均为自制或 CC0。

## 维护规则

1. **新增美术**：先画进画包目录，再走 `Tools/apply-atlas-art.ps1` 或 `Tools/replace-note-skins.ps1`；源文件与许可记进本表。不要直接引用来源不明的贴图、prefab 或 shader。
2. **新增音频**：按 `StreamingAssets/sound/<bundle>/<cue>.wav` 落盘，并在 `docs/reference/audio-credits.md` 加一行署名（自制 / CC0 / 作者 / 日期 / 处理说明）。`Tools/audit-audio-provenance.ps1` 会检查 18 条署名是否齐全。
3. **新增第三方代码**：只允许放进 `Assets/Vendor/`，并在本表登记包名、版本与许可；不要改写成项目自有代码。
4. **发布前**：跑下面三条命令，全部通过才推 GitHub / 出 APK。

## 复查用的命令

```powershell
pwsh -NoProfile -File Tools/audit-asset-provenance.ps1   # 分组体积与许可
pwsh -NoProfile -File Tools/audit-audio-provenance.ps1   # 音频应有 18 条署名
pwsh -NoProfile -File Tools/audit-dead-assets.ps1        # 删资产前：识别按名字加载等存活路径
```

前两条应分别给出分组表与 `AUDIT OK`。旧的图集覆盖率脚本（`audit-atlas-coverage.ps1`）只扫已删除的 `sactx-*` 图集页，不再使用。

## 相关文档

- [发布流程](release.md)
- [素材包导入](material-pack-import.md)
- [音频外部音源包](audio-replacement.md)
- [发布前素材总检](pre-release-asset-audit.md)
- [项目索引](../INDEX.md)

## Atlas DJ

内置六张 PNG（`Assets/Game/Resources/Dj`）与 `Tools/fixtures/Atlas-DJ-Solar.zip` 由仓库中的 `ArtSource/Tools/build_dj.py` 用数学图形和波形原创生成，随项目许可分发。

## DJ 实时骨骼运行库

Packages/spine-csharp-4.3.45.tgz 是从 [Esoteric Software 官方仓库的 spine-csharp/src](https://github.com/EsotericSoftware/spine-runtimes/tree/25f3ffa397a126df957a0b50b5648f6f50831a41/spine-csharp/src) 打包的本地 UPM 依赖，附上游 LICENSE。该依赖遵循 Spine Runtimes License Agreement，许可文本同时随 Assets/StreamingAssets/Spine-LICENSE.txt 进入安装包。发行前按[上游许可](https://github.com/EsotericSoftware/spine-runtimes/blob/25f3ffa397a126df957a0b50b5648f6f50831a41/LICENSE)核实使用和分发条件。两名角色的原始骨骼、纹理与控制台来自用户提供的 SpineAssets.zip，仅保存在本地外部资源包，未纳入仓库。

### DJ Live 2.4 命中特效

`Assets/Game/Resources/Dj/DjHitFx.shader` 为本项目手写。个人外部包的 8 张纹理和 15 套粒子参数取自用户提供的 HitFX-Params.zip，由 `Tools/build_dj_hitfx.py` 在本地转换。仓库不含该压缩包、提取的纹理或粒子数据。

### DJ Live 2.7 按键与 HUD

本机资源包工具 `Tools/build_dj_buttons.py` 从用户提供的 OneMoreMix.zip 读取 gameplay/Buttons/sprites 下的三张 PNG。FAST、SLOW 与 Combo 参考同包 animation 下的 Fast、Slow 和 BeatAnimation_PlayUI 动画数据。图片和生成包仅保留在本机。
