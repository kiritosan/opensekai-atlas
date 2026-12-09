# Android 历史包体记录

> 目的：归档各历史发布版与旧引擎分支的 APK 体积、SHA-256 与构成对比，供发版回归体积时查表。
> 适用读者：开发者、发布维护者。
> 前置条件：无。
> 最后更新：2026-12-06

## 0.6.0 发布包

`OpenSekai.apk` 为 **95,176,430 字节（90.77 MiB）**。版本为 `0.6.0`（versionCode 87），包名为 `io.github.opensekai`，应用标签为 `OpenSekai`，ABI 为 `arm64-v8a`。已在 PLQ110 上验证覆盖安装和启动。[0.6.0 发布页](https://github.com/Whirlw/opensekai-atlas/releases/tag/v0.6.0)

SHA-256 为 `3229437792a66487876592bf6d789502849dfda5727c1bc7ebec79b0c0c7e16b`。

## 0.5.0 发布包体积

`Builds/release-0.5.0-2026-11-16/OpenSekaiAtlas.apk` 的文件长度为 **94,039,208 字节（89.68 MiB）**，SHA-256 `beda190412b4d50dd0b14a9fd02992162f3f812aca80b07653a8ed6bb485139c`。构建配置与 0.4.0 相同（Unity 6000.6.7f1、Android IL2CPP、Low 托管剥离、ARM64），批处理构建 62.8 秒。用 `aapt2` 核对的 APK 元数据为 `0.5.0`（versionCode 86）、`arm64-v8a`、minSdk 26 / targetSdk 36，仅声明 `INTERNET` 权限；签名证书与 0.4.0 相同，可直接覆盖安装。

构成（压缩后）：`assets/bin` 48.8 MB、`lib/arm64-v8a` 28.0 MB、`assets/sound` 11.0 MB（43 个 WAV）、`assets/data` 6.0 MB。比 0.4.0 只多 375,989 字节：`lib` 多 224,064 字节（曲库与演奏界面的新代码），`assets/bin` 多 145,193 字节（菜单页的 uisfx「zen」界面音效 19 个 MP3 共 72,804 字节，以及 Barlow Condensed 字体和它的 SDF 字体资源）。

## 0.4.0 发布包体积

`Builds/release-0.4.0-2026-11-15/OpenSekaiAtlas.apk` 的文件长度为 **93,663,219 字节（89.32 MiB）**，SHA-256 `a35336ba9238122bbf49a0444c9d9cc521e0e149b6c05d08c27460867bc3efc7`。构建配置与 0.3.0 相同（Unity 6000.6.7f1、Android IL2CPP、Low 托管剥离、ARM64）。用 `aapt2` 核对的 APK 元数据为 `0.4.0`（versionCode 85）、`arm64-v8a`、minSdk 26 / targetSdk 36，仅声明 `INTERNET` 权限。

构成（压缩后）：`assets/bin` 48.7 MB、`lib/arm64-v8a` 27.7 MB、`assets/sound` 11.0 MB（43 个 WAV）、`assets/data` 6.0 MB。比 0.3.0 多约 10.1 MB，其中约 7.9 MB 来自新的 48 kHz 音效包（0.3.0 的 `assets/sound` 为 3.1 MB），其余来自新的美术资源。

## 0.3.0 发布包体积

`Builds/release-0.3.0-2026-11-09/OpenSekaiAtlas.apk` 的文件长度为 **83,514,543 字节（79.65 MiB）**。构建配置为 Unity 6000.6.7f1、Android IL2CPP、Low 托管剥离、ARM64。用 `aapt2` 核对的 APK 元数据为 `0.3.0`（versionCode 84）、`arm64-v8a`、targetSdk 36，仅声明 `INTERNET` 权限。

## Unity 2022.3 历史包体

| 配置 | APK | `libil2cpp.so`（arm64 / armv7） |
| --- | --- | --- |
| Minimal 剥离 + 双架构 | 156.2 MB | 74.9 / 63.5 MB |
| Low 剥离 + 双架构 | 149.7 MB | 60.4 / 51.5 MB |
| Low 剥离 + 仅 ARM64 | 123.9–125.2 MB | 60.4 MB / — |

构成（ARM64 + Low）：`assets/bin` 69.2 MB、`lib/arm64-v8a` 25.2 MB、`assets/data` 13.1 MB、`.acb` 音频约 13 MB。`libil2cpp.so` 未压缩 60.4 MB，进包压缩后仅 16.4 MB —— 想继续压体积要动资源和纹理/音频编码，而不是代码。

代价：32 位设备装不上。要兼容老机器把 `AndroidTargetArchitectures` 改回 3，体积回到约 149.7 MB。

## 相关文档

- [Android 构建](../operations/android-build.md)
- [发布（GitHub 分发）](../operations/release.md)
- [Unity 6 升级执行记录](../changelog/2026-11-unity6-upgrade.md)
