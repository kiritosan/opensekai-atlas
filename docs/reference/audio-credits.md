# 音频素材署名与来源记录

> 目的：每一个随包分发的音频都要能追溯来源与授权。`Tools/audit-audio-provenance.ps1` 读这张表并与工程里的音频比对，缺行即失败。
> 适用读者：做音频替换的人、发版前做合规检查的人。
> 前置条件：读过 [音频素材替换](../operations/audio-replacement.md)、[音频来源建议](../operations/audio-sourcing.md)。
> 最后更新：2026-12-02

## 规则

- `自制` = 自己合成/录制，按本项目 MIT 分发，不需要署名。
- `CC0` = 无需署名，但仍记录来源，便于复核与将来替换。
- `CC BY` / `CC BY-SA` = **必须**在游戏内致谢处署名，并在本表写全：标题、作者、URL、授权版本、改动说明。
- `限本项目` = 生成工具的条款不允许按 MIT 或 CC0 公开（例如 Suno）。文件旁必须放一份 `LICENSE-AUDIO.txt`，写明来源、所依据的条款版本，以及“只能作为本项目的一部分原样再分发”。这类音乐登记在下面的[随包音乐](#随包音乐)一节，不进 cue 清单。
- 发布前本表不允许出现 `待定`。

live_se_key 的日期为原件登记日期。作者于 2026-11-25 主动将这 13 个 WAV 原件及其随包发行的 PCM16 版本以 [CC0-1.0](https://creativecommons.org/publicdomain/zero/1.0/) 公开。

这 13 个音效用字节 Seed Audio 1.0 模型经小云雀 AI 生成。依据[小云雀用户服务协议](https://sf1-cdn-tos.douyinstatic.com/obj/ies-hotsoon-draft/vco/a40822a6-30c0-4037-919d-49230f660a25.html)（2026-04-03 生效版）第 9.2 条，在法律允许范围内，生成内容的知识产权归用户所有，作者因此可以将其以 CC0 公开。协议第 4.2 条禁止删除平台添加的 AI 标识；随包发行的 PCM16 是重新导出的，不再带原件的元数据，本表“来源”一栏即为 AI 生成的披露。

## 清单

| bundle | cue | 来源 | 作者 | 授权 | URL | 取得日期 | 改动 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| live/tap_se/live_se_key | se_live_connect | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_connect_critical | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_critical | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_flick | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_flick_critical | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_good | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_great | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_long | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_long_critical | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_perfect | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_tap | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_trace | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/tap_se/live_se_key | se_live_trace_critical | Seed Audio 1.0（小云雀 AI）生成后由作者手动编辑 | OpenSekai 音效贡献者 | CC0-1.0 | — | 2026-11-25 | 按同名参考音效匹配响度，导出 PCM16 |
| live/sound/live_se/common | SE_LIVE_COUNT_DOWN | CC0 Freesound: hat-2 (876729) + 自制 | cat-fox_alex; OpenSekai procedural audio pack | CC0-1.0 | https://freesound.org/s/876729/ | 2026-11-15 | Single A5 bell beep over filtered hat; 0.22 s |
| live/sound/live_se/common | se_live_clear | CC0 Freesound: hat-2 (876729) + 36-bar sweep ascend 01 (874685) + 自制 | cat-fox_alex, loganzsound; OpenSekai procedural audio pack | CC0-1.0 | https://freesound.org/s/876729/ https://freesound.org/s/874685/ | 2026-11-15 | Original A-major bell arpeggio + excerpted chime sweep, stereo reverb; no melodic quotation |
| live/sound/live_se/common | se_live_full_combo | CC0 Freesound: hat-2 (876729) + 36-bar sweep ascend 01 (874685) + 自制 | cat-fox_alex, loganzsound; OpenSekai procedural audio pack | CC0-1.0 | https://freesound.org/s/876729/ https://freesound.org/s/874685/ | 2026-11-15 | Longer original A-major bell arpeggio and chord + excerpted chime sweep, stereo reverb; no melodic quotation |
| live/sound/live_se/common | se_live_all_perfect | CC0 Freesound: hat-2 (876729) + chime ball rapid shakes (873723) + 36-bar sweep ascend long ring out (874687) + 自制 | cat-fox_alex, loganzsound; OpenSekai procedural audio pack | CC0-1.0 | https://freesound.org/s/876729/ https://freesound.org/s/873723/ https://freesound.org/s/874687/ | 2026-11-15 | Two-octave original A-major arpeggio, bell chord, shimmer, shake sparkle and ring-out excerpt, stereo reverb; no melodic quotation |
| live/sound/live_se/common | SE_AREA_TRANSITION_SEKAI | CC0 Freesound: chime ball rapid shakes (873723) + 36-bar sweep ascend 01 (874685) + brass wind chimes light handling 02 (874639) + 自制 | loganzsound; OpenSekai procedural audio pack | CC0-1.0 | https://freesound.org/s/873723/ https://freesound.org/s/874685/ https://freesound.org/s/874639/ | 2026-11-15 | Soft transition: low-passed swept-noise whoosh, bar-chime glissando and brass wind-chime excerpt, faint shake sparkle, wet reverb; no bell; 0.95 s |

## 随包音乐

不属于 ACB cue 的整首音乐。`audit-audio-provenance.ps1` 不检查这一节，新增或替换音乐时要手动维护。

- **`Assets/Game/Resources/Music/starry_night_sky.ogg`**：Starry Night Sky，主界面背景音乐，由 `MenuMusic` 经 `ResourceCatalog.MenuMusic` 加载并循环播放。
  - 来源：Suno 生成（付费订阅），2026-12-02 经 Suno 官方渠道在套餐下载额度内下载。
  - 作者：OpenSekai 贡献者。
  - 授权：`限本项目`，依据 [Suno 服务条款](https://suno.com/terms)（2026-09-03 生效版），全文见同目录的 `LICENSE-AUDIO.txt`。
  - 改动：剪辑为 59 秒循环段，48 kHz 立体声 Ogg Vorbis。导入设置为 Streaming、Vorbis 质量 0.7。
  - 原始 WAV 母带不进 git，存放在 `LocalPacks/audio-sources/`。

## Atlas DJ

内置按键和双向搓盘音效由 DjSamples 在运行时合成。Solar 示例包的三段 WAV 由 `ArtSource/Tools/build_dj.py` 原创合成，随项目许可分发。
