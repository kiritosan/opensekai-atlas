# Android 构建

> 目的：提供可复现的 Android 出包、核对与安装流程，以及常见构建坑的避坑清单。
> 适用读者：打包与测试人员、开发者。
> 前置条件：读过 [环境与运行](../getting-started/build-and-run.md) 与 [AssetBundle 与清单](../architecture/asset-bundles.md)。
> 最后更新：2026-12-06

## 概述

出 Android 包只需要三件事：装全 Android Build Support（含 NDK）、确保 AssetBundle 已生成、执行构建。产物默认输出在 `Builds/<version>/OpenSekaiAtlas-v<version>.apk`。

- 真机自动验收与测试机注意事项已拆到 [Android 真机门禁与测试设备](android-device-gate.md)。
- 历史发布包体与 SHA-256 记录已拆到 [Android 历史包体记录](../reference/android-apk-history.md)。

## 工具链

| 组件 | 要求 | 本机实际路径 |
| --- | --- | --- |
| Unity | 6000.7.0f1 | `C:\Program Files\Unity\Hub\Editor\6000.7.0f1` |
| Android Build Support | 含 `AndroidPlayer`、`SDK\platforms`（34、36、37.0）、`SDK\build-tools\36.0.0`、`NDK`、`OpenJDK` | `...\Editor\Data\PlaybackEngines\AndroidPlayer\` |
| adb / aapt2 | 随 SDK 提供 | `...\SDK\platform-tools\adb.exe`、`...\SDK\build-tools\36.0.0\aapt2.exe` |

只装 `tools` 是不够的：Hub 的 `android-sdk-ndk-tools` 有时只解压 `sdk-tools-windows-*.zip`，导致 `platforms` / `build-tools` / `NDK` 全缺，构建会直接失败。

## Player Settings（当前默认）

| 项 | 值 | 设定位置 |
| --- | --- | --- |
| Package Name | `io.github.opensekai` | Player Settings |
| Min / Target SDK | 26 / 跟随最高（当前 36） | `AndroidMinSdkVersion` / `AndroidTargetSdkVersion: 0` |
| Scripting Backend | IL2CPP | `scriptingBackend.Android: 1` |
| Target Architectures | **仅 ARM64** | `AndroidTargetArchitectures: 2` |
| Managed Stripping | **Low** | `managedStrippingLevel.Android: 1` |
| Active Input Handling | Input System Package (New) | `activeInputHandler: 1`（Android 不支持 Both） |

`ManagedStrippingLevel` 的枚举值是反直觉的：**Disabled=0、Low=1、Minimal=4**，改 YAML 时别写错。

## 出包与安装步骤

### 1. 构建 APK

- **命令行（推荐，编辑器关闭时）**：
  ```powershell
  unity build . --target Android --execute-method OpenSekai.EditorTools.CliBuild.PerformBuild --no-tail --non-interactive
  ```
- **编辑器内**：
  1. 若改动了随包资源，先跑菜单 `OpenSekai/AssetBundles/Build AssetBundles And Info`（核对 `Assets/StreamingAssets/data/AssetBundleInfo.bytes` 及对应 bundle）。
  2. 改过清单或权限时，删除 `Library/Bee/Android/Prj/IL2CPP/Gradle`。
  3. `Build Settings → Android → Build`。

### 2. 核对产物（可选）

```powershell
$aapt2 = "C:\Program Files\Unity\Hub\Editor\6000.7.0f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\build-tools\36.0.0\aapt2.exe"
& $aapt2 dump permissions Builds/1.1.3/OpenSekaiAtlas-v1.1.3.apk
& $aapt2 dump badging   Builds/1.1.3/OpenSekaiAtlas-v1.1.3.apk | Select-String "package:|native-code|sdkVersion"
```

### 3. 安装并启动

```powershell
# 无线 adb（目标地址在 Tools/.android-wifi-target）
$target = (Get-Content Tools/.android-wifi-target | Where-Object { $_ -and -not $_.TrimStart().StartsWith('#') } | Select-Object -First 1).Trim()
adb connect $target
adb -s $target install -r Builds/1.1.3/OpenSekaiAtlas-v1.1.3.apk
adb -s $target shell am start -W -n io.github.opensekai/com.opensekai.CustomUnityPlayerActivity
```

## 三个必踩的坑

1. **AB 没进包**：`Assets/StreamingAssets/data` 为空时照打不误，APK 里就没有 `assets/data/**`。核对 `assets/data/AssetBundleInfo.bytes` 及清单列出的文件。
2. **权限剥离没生效**：Android 的清单合并发生在多个模块。`RecordingBuildRules` 扫描整个 Gradle 工程里的 `AndroidManifest.xml`，`Assets/Plugins/Android/AndroidManifest.xml` 用 `tools:node="remove"` 移除存储权限。自检菜单 `OpenSekai/Dev/Verify Recording Permission Rule` 期望输出 `plainDeclarations=0 removeMarkers=2`。
3. **Unity 复用旧 APK**：只改清单不触发重建，13–35 秒「构建成功」但 APK 的 mtime 与大小都不变。必须删 `Library/Bee/Android/Prj/IL2CPP/Gradle`。

## 常见问题与故障排查

- **`Native extension for Android target not found`**：Android Build Support 没装或没装全。
- **构建 13 秒就「成功」但包没变**：见上面的坑 3。
- **装上去闪退**：`pwsh -NoProfile -File Tools/read-android-logs.ps1 -Snapshot` 或 `adb logcat -s Unity:E` 看异常；Low 剥离下若用到反射，需回归对应功能。
- **权限还在**：核对 `Assets/Plugins/Android/AndroidManifest.xml` 的 `tools:node="remove"` 是否还在，以及是否删过 Gradle 缓存目录。

## 相关文档

- [Android 真机门禁与测试设备](android-device-gate.md)
- [Android 历史包体记录](../reference/android-apk-history.md)
- [真机性能](android-performance.md)
- [无线 adb](android-wireless-adb.md)
- [AssetBundle 与清单](../architecture/asset-bundles.md)
- [故障排查](troubleshooting.md)
