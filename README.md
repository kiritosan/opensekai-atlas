<img src="docs/images/app-icon.png" width="96" alt="Open Sekai Atlas 图标" />

# Open Sekai Atlas

**简体中文** · [English](README.en.md) · [日本語](README.ja.md)

Open Sekai Atlas 是一款以社区自制谱面为主的开源下落式音游。你可以在游戏里搜索、试听并下载谱面，也可以导入自己的曲包。下载到曲库的谱面可以离线游玩。支持 Android 和 iOS / iPadOS，全部功能免费，没有广告和会员。

本项目基于上游 [cubeww/OpenSekai](https://github.com/cubeww/OpenSekai) 进行大规模重构与扩展。

**当前项目版本 1.1.6** · [下载（Android / iOS）](https://github.com/Whirlw/opensekai-atlas/releases) · [游玩指南](docs/guides/play-a-chart.md)

## 定制分支的玩法与曲库

在曲库点右侧成绩卡，可以看谱面时长、平均 NPS、最密 8 秒和历史成绩。这里也能收藏、置顶或把同一张谱面加入多个歌单。打完本地谱面后，结算页的「收藏与歌单」可以直接打开这张卡。

想练特定手法，在「玩法与找谱 → 按手法找谱」选择三键以上同押、长条接划或后段爆发。试听、练习、存剪辑都对应列表标出的片段。这个面板还提供每周远征、异步幽灵对战和打歌足迹。定制分支支持首页常驻 Live2D 伙伴、独立成长与互动预设。可用 [伙伴资源包工坊](Tools/companion_studio.py) 制作带动作和语音的外置 Live2D 角色包，步骤见[玩家指南](docs/guides/play-a-chart.md#伙伴资源包工坊)。

在「玩法与找谱 → 训练中心」可以复习最近 30 局的高频掉分片段，或查看点按、划键、长条、摩擦和尾段的 Perfect 率。自适应练习根据每遍的实际表现升降速，原速连续达标三遍后标为已掌握。详见[训练中心](docs/guides/play-a-chart.md#训练中心)。

训练中心的[今日训练](docs/guides/play-a-chart.md#今日训练)会安排热身、手法专项、错题复习和全曲挑战。[冲分助手](docs/guides/play-a-chart.md#冲分助手)可筛选接近 FC、AP 或有望提升 Best 30 的曲目。按手法找谱还支持纵连、高速交互、大跨度、持续耐力、左右侧密集、多指占用和尾杀。

在「分组 → 收藏与歌单」选中自己的歌单，再从列表末尾点「随机」，就能在当前候选曲包中不重复地抽歌。详见[歌单、练习与备份范围](docs/guides/play-a-chart.md#收藏置顶与自定义歌单)。上方下载链接指向发布版，分支功能以实际安装的构建为准。

## 游戏功能

### 现代化 UI

深色扁平的界面，强调色和光晕跟着当前封面变。首页、曲库、服务器、结算和商店用同一套卡片与按钮，翻页、展开和按下都有短促带弹性的动画，开屏、结算、段位认定和成就解锁各有一段演出。商店里的 12 套主题可以换配色和卡片形状。 [界面美术风格指南](docs/reference/ui-style-guide.md)

<img src="docs/images/promo/ui.webp" width="640" alt="全新界面：曲库、服务器、商店、设置等页面" />

### 在游戏里找谱

添加 Sonolus 服务器后，可以浏览推荐栏目、用关键词或高级筛选找谱，在详情页试听、查看评论和排行榜，再下载、更新或直接开打。未下载的谱面可临时游玩，打完可直接保存到曲库。也可以添加网页下载站。 [服务器使用指南](docs/guides/server-chart-downloads.md)

<img src="docs/images/promo/servers.webp" width="640" alt="添加 Sonolus 服务器，浏览社区谱面，试听、下载或临时游玩" />

### 原生支持 Next SEKAI 系谱面

游戏支持 Open Sekai 曲包，以及 Next SEKAI、Next RUSH 和 NextRUSH+ 谱面。可从 Next SEKAI 官方服直接游玩或下载到曲库。本地引擎支持变速、弯曲长条、多彩引导线、下划键和伤害键。通过兼容性检查的动态舞台或非零音符高度谱面，默认交给 Next SEKAI 引擎游玩。 [服务器游玩与下载](docs/guides/server-chart-downloads.md) · [NextRUSH+ 兼容清单](docs/architecture/next-rush-compatibility.md) · [曲包格式](docs/architecture/chart-package.md)

<img src="docs/images/promo/charts.webp" width="640" alt="Next SEKAI 系谱面：多彩引导线、下划键、伤害键" />

### 资源包与手感

导入资源包，按类别替换音符、打击特效、判定、轨道、HUD、音效和背景，也可以混搭不同资源包。可以调节音符流速、判定延迟、同时押线、2D MV 亮度、音乐与音效音量。帧率可跟随屏幕，也可设为 90、120、144、165、185 或 240 FPS，实际表现取决于设备；iPhone 和 iPad 的 ProMotion 机型可以跑到 120 Hz。 [资源包页面](docs/architecture/resource-pack-screen.md) · [设置项](docs/reference/live-settings.md)

<img src="docs/images/promo/skins.webp" width="640" alt="资源包：音符、打击特效、判定和背景" />

### Ranking Score 与成就

结算显示分数、评级、最大连击和判定分布。手动完成的成绩保存在本地，最好的 30 张谱面合计成 Ranking Score，并按分段显示评级徽章。打歌还会解锁成就、奖牌和头像。 [成就规则](docs/reference/achievement-rules.md)

<img src="docs/images/promo/ranking.webp" width="640" alt="ALL PERFECT 结算、Ranking Score 评级与成就" />

### 段位

把几首谱面和通过条件组成一个段位，连续挑战，通过后取得段位牌。段位可以复制成一段文字分享，别人粘贴后就能保存。复制段位后切回游戏，游戏也会询问是否导入。

<img src="docs/images/promo/dan.webp" width="640" alt="自由制作与分享段位" />

### 更多

- **手动打歌与自动演示**。在手动模式挑战点按、长条、划键和摩擦键，也可以用自动模式观看整张谱面的演出。演奏中可以暂停、继续或重开。
- **剪辑练习**。截取一段谱面，按倍速序列反复练习。
- **商店**。用打歌得到的金币兑换头像、主题和动态背景。
- **管理自己的曲库**。导入、导出或删除曲包，按标题、等级或最近修改排序，切换网格或栏目视图。曲库会记住排序、分组和视图。支持 Open Sekai 曲包（`.oskp` 或符合该曲包格式的 `.zip`），桌面编辑器中也可以导入文件夹。
- **申请 Ranked 谱面**。其他 Sonolus 服务器上的谱面可以在仓库提 issue 申请收录，获批后随下一个版本成为 Ranked，成绩计入 Ranking Score。 [申请 Ranked](CONTRIBUTING.md#申请-ranked)
- **定做段位牌**。为自己定稿的段位申请一枚专门绘制的特殊段位牌，获批后随下一个版本生效。 [段位特殊奖牌](CONTRIBUTING.md#段位特殊奖牌)
- **资源包编辑器**。在浏览器里制作和修改资源包，一边播放谱面一边预览音符、判定文字和打击特效，改好后导出 ZIP 直接导入游戏。 [在线使用](https://opensekai-skin-editor.pages.dev/) · [源码仓库](https://github.com/Whirlw/opensekai-skin-editor)

## 开始游玩

1. 在 [GitHub Releases](https://github.com/Whirlw/opensekai-atlas/releases) 下载对应平台的安装包。
   - **Android**：下载 `OpenSekaiAtlas-v<版本>.apk` 直接安装，面向 Android 8.0（API 26）及以上的 ARM64 设备。
   - **iOS / iPadOS**：下载 `OpenSekaiAtlas-v<版本>-unsigned.ipa`，需要 iOS 16.0 及以上。游戏不上架 App Store，ipa 未签名，请用 Sideloadly、AltStore 或 SideStore 以自己的 Apple ID 签名安装（免费账号每 7 天要续签一次）；支持 TrollStore 的设备可以直接安装。 [iOS 安装说明](docs/operations/ios-build.md#安装)
2. 已有曲包时，从首页打开「曲库」，点「导入」选择 `.zip` 或 `.oskp` 文件。想找新谱时，从首页打开「服务器」，添加你使用的 Sonolus 服务器，然后打开谱面详情下载或游玩。 [服务器使用指南](docs/guides/server-chart-downloads.md)
3. 在曲库选择「手动」或「自动」。第一次游玩时可在「设置」里调整流速和判定延迟。

## 从源码运行

用 **Unity 6000.7.0f1** 打开仓库，打开 `Assets/Game/Scenes/Library.unity` 并点击 Play。 [环境与运行](docs/getting-started/build-and-run.md) · [Android 构建](docs/operations/android-build.md) · [iOS 构建](docs/operations/ios-build.md) · [开发文档](docs/README.md) · [参与贡献与提 issue](CONTRIBUTING.md)

## 许可

代码采用 MIT 许可证，思源黑体采用 SIL Open Font License 1.1。随项目分发的美术与音频为自制或 CC0，第三方库与资源按各自许可分发。社区曲包中的音乐、谱面和封面遵循各自的授权。 [MIT 许可证](LICENSE) · [素材来源清单](docs/operations/asset-provenance.md)
