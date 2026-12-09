# OpenSekai 代码审查报告（2026-12-06）

审查范围是 `v1.0.0`（`7a3d6ed2`）到当前 `dev`（`505dcb4d`）的 118 个提交，重点看了 Next SEKAI、原生判定与结算、段位和 Best 30、曲库与 Sonolus、移动端导入。`v1.0.0` 已包含 [2026-12-02 上一轮审查](../code-review-2026-12-02-final.md) 的修复。

共发现 1 项 P1、5 项 P2。**优先处理段位的零血继承问题**：它会中断本应继续的挑战，并让该曲的结果无法保存。

## 一、问题清单

| 级 | 问题 | 位置 |
| --- | --- | --- |
| P1 | 零血进入下一首时被重置为 1000 | `SonolusJudgmentTally.cs:82-84` |
| P2 | 完美模式自动重试时持续累积旧运行时 | `NextSekaiLiveController.cs:953-971` |
| P2 | 判定偏移会移动音符画面 | `NextSekaiLiveController.cs:627-635` |
| P2 | Next SEKAI 开局漏设旋转锁和局内音乐音量 | `NextSekaiLiveController.cs:170-176` |
| P2 | 保留哈希不符的副本后无法原地补下载 | `SonolusLevelInstaller.cs:862-872` |
| P2 | Android 资源包在大小校验前会整文件复制 | `ShareExportHelper.java:37-38` |

## 二、Next SEKAI、段位与局内设置

### P1 · 零血进入下一首时被重置为 1000

关闭「血量归零时结束」后，段位可以带 0 血进入下一首。如果下一首由 Next SEKAI 执行，计分器会把传入的 0 当成缺省生命，重新给 1000；结算时段位存档校验拒绝结束血量高于起始血量的结果，后续曲目也会因保存错误停止。已用项目 Core 程序集和 arc-test 关卡复现 0 → 1000。初始化应区分缺省生命和显式传入的 0。

位置：`Assets/Game/Runtime/OpenSekai.Core/NextSekai/SonolusJudgmentTally.cs:82-84`

### P2 · 完美模式自动重试时持续累积旧运行时

非 Perfect 会在局内直接调用 Retry，随后 `StartRun` 为整张谱面重新分配解释器与计分状态。真机在这条路径上仍关闭 GC，下一次 `DisableGcForPlay` 也会因已关闭而提前返回。连续自动重试会累积旧运行时，长谱面影响更大。应在重建前恢复 GC，或复用已准备的运行时状态。

位置：`Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiLiveController.cs:953-971`

### P2 · 判定偏移会移动音符画面

判定偏移先从谱面时钟扣除，所得时间同时用于解释器判定和绘制。在 1× 手动局把判定偏移调到 +100 ms，音符画面也会晚约 100 ms。计划已记录画面延迟设置暂不生效，这条耦合现在也影响原生加载失败后回退到 Next SEKAI 的固定舞台谱面。应拆开绘制和判定时钟。

位置：`Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiLiveController.cs:627-635`

### P2 · Next SEKAI 开局漏设旋转锁和局内音乐音量

原生开局会读取「游玩期间关闭自动旋转」和 `LiveVolume.Bgm`，Next SEKAI 的开局路径没有应用这两项。打开旋转锁后，走该引擎的谱面仍可能在游玩中翻转。冷启动后直接游玩时，局内音乐也会沿用曲库初始化的 `SystemVolume.Bgm`。两条引擎路径应共用这部分开局和退场设置。

位置：`Assets/Game/Runtime/OpenSekai.NextSekai/NextSekaiLiveController.cs:170-176`

## 三、Sonolus 与 Android 导入

### P2 · 保留哈希不符的副本后无法原地补下载

玩家确认保留 SHA-1 不符的谱面或音乐后，安装索引仍写入服务器宣告的哈希。若服务器随后换回正确文件，详情页仍显示「已下载」，下载入口和安装器也都会提前返回。玩家只能先删曲包再下载。保留副本可以继续可玩，同时应提供重新下载并校验的入口。

位置：`Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusLevelInstaller.cs:862-872`

### P2 · Android 资源包在大小校验前会整文件复制

新选择器允许选择任意类型，复制上限是 `Long.MAX_VALUE`。选中大文件后，系统会先把整个文件写进应用缓存，随后导入器才按 33 MiB 的归档上限拒绝。选错文件就可能长时间卡在复制阶段或耗尽剩余空间。原生流式复制已有上限参数，可直接传入资源包的归档上限。

位置：`Assets/Plugins/Android/com/opensekai/ShareExportHelper.java:37-38`

## 四、验证

143 项定向 EditMode、2 项 PlayMode 全部通过，结构、资源路径和 `git diff --check` 也通过。PlayMode 覆盖了段位和完美模式的现有路径，零血跨曲问题另行复现。Android 和 iOS 未做真机验证，工作区干净。两份报告在 `TestResults/review-post-1.0-editmode.xml` 和 `TestResults/review-post-1.0-playmode.xml`（该目录不入库）。
