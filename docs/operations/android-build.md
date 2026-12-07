# Android 构建

> 目的：从「工具链装没装全」到「APK 体积是多少、权限对不对」，给出可复现的出包流程。
> 适用读者：打包与测试人员、开发者。
> 前置条件：读过 [环境与运行](../getting-started/build-and-run.md) 与 [AssetBundle 与清单](../architecture/asset-bundles.md)。
> 最后更新：2026-11-16

## 概述

出 Android 包只需要三件事：装全 Android Build Support（含 NDK）、跑一次 AssetBundle 打包、执行构建。
产物在 `Builds/<目录>/`。当前发布样本见 [0.6.0 发布包](#060-发布包)，升级过程见 [Unity 6 升级执行记录](../changelog/2026-11-unity6-upgrade.md)。

## 核心内容

### 工具链

| 组件 | 要求 | 本机实际路径 |
| --- | --- | --- |
| Unity | 6000.6.7f1（升级分支） | `C:\Program Files\Unity\Hub\Editor\6000.6.7f1` |
| Android Build Support | 含 `AndroidPlayer`、`SDK\platforms`、`SDK\build-tools`、`NDK`、`OpenJDK` | `...\Editor\Data\PlaybackEngines\AndroidPlayer\` |
| SDK platforms | 34 / 35 / 36 | `...\AndroidPlayer\SDK\platforms\` |
| build-tools | 36.0.0 | `...\AndroidPlayer\SDK\build-tools\36.0.0\` |
| adb | 随 SDK 提供 | `...\AndroidPlayer\SDK\platform-tools\adb.exe` |
| aapt2（核对 APK 用） | 随 build-tools | `...\build-tools\36.0.0\aapt2.exe` |

只装 `tools` 是不够的：Hub 的 `android-sdk-ndk-tools` 有时只解压 `sdk-tools-windows-*.zip`，导致
`platforms` / `build-tools` / `NDK` 全缺，构建会直接失败。

### Player Settings（当前默认）

| 项 | 值 | 设定位置 |
| --- | --- | --- |
| Package Name | `io.github.opensekai` | Player Settings |
| Min SDK | 26 | `AndroidMinSdkVersion`；升级前实际配置已为 26 |
| Target SDK | 跟随最高（当前 36） | `AndroidTargetSdkVersion: 0` |
| Scripting Backend | IL2CPP | `scriptingBackend.Android: 1` |
| Target Architectures | **仅 ARM64** | `AndroidTargetArchitectures: 2` |
| Managed Stripping | **Low** | `managedStrippingLevel.Android: 1` |
| 自定义编译宏 | 无 | `scriptingDefineSymbols` |
| Active Input Handling | Input System Package (New) | `activeInputHandler: 1`；Android 不支持 Both。UI 使用 `InputSystemUIInputModule`，残留旧输入消费者通过 `NativeInput` 读取新系统 |

`ManagedStrippingLevel` 的枚举值是反直觉的：**Disabled=0、Low=1、Minimal=4**，改 YAML 时别写错。

### 出包步骤

```text
1. 菜单 OpenSekai/AssetBundles/Build AssetBundles And Info
   核对 Assets/StreamingAssets/data/AssetBundleInfo.bytes 及其列出的 bundle 文件
   0.5.0 样本含 10 个 bundle 和 1 份清单，assets/sound/ 含 43 个 WAV
2. （改过清单或权限时）删除 Library/Bee/Android/Prj/IL2CPP/Gradle
3. Build Settings → Android → Build（或菜单/CI 调 BuildPipeline）
4. 核对产物：aapt2 dump permissions / badging
```

### 真机门禁（约 1 分半）

用仓库里固定的测试曲包代替动辄两分半的正式曲：`Tools/fixtures/baseline_tap`（manifest 标题 `Test`，
总键数 221，9 秒前奏 + 约 40 秒谱面，一局约 55 秒）。

总键数是计分判定点的个数：谱面 173 个音符，加上转换器生成的 77 个长条自动中间点，减去 29 个不判定的音符
（隐藏中间点、Guide 条、FrictionHide 头和尾）。2026-11-13 到 2026-12-04 之间自动中间点避让本条自己音符的位置，
这个数曾是 209；之后按上游恢复为不避让（见[中间点的四种形态](../architecture/interior-point-kinds.md)），又回到 221。
`AutoplayCompletionTests.BaselineTapHas221JudgedNotes` 固定这个数，它变了要同时改这里、`AGENTS.md` 和推包脚本的提示。

这份谱面是按类别手写的，覆盖运行时全部音符类别（Normal / Long / Connection / Flick / Friction /
FrictionHide / FrictionLong / FrictionHideLong / FrictionFlick / Hidden / Guide 等），所以一局就能看出
某类音符有没有退化。`Tools/generate-test-chart.ps1` 是同一份 fixture 的程序化版本（7 类 × Default/Critical），
需要纯自动生成时用它覆盖 `score.json`。

```powershell
# 1. 推包（需要 PowerShell 7；USB 或无线 adb 都可以，多台设备时加 -Device）
pwsh -NoProfile -File Tools/push-device-test-chart.ps1

# 2. 冷启动并确认曲库里有 Test
adb shell am force-stop io.github.opensekai
adb shell am start -W -n io.github.opensekai/com.opensekai.CustomUnityPlayerActivity

# 3. 点 Test 那一行的「自动」，等 60 秒后截图
adb shell screencap -p /sdcard/gate.png
adb pull /sdcard/gate.png gate.png
```

判定：结算面板出现 `Baseline Tap 64 Notes · 自动 · Lv.1 · 完成`、`1,000,000`、`S`、`总键数 221`、`自动判定 221`，
并且 `adb logcat -d -s Unity:E` 里没有本次运行的新错误。

已知良性 E 级日志：每次冷启动会有一条 `java.lang.ClassNotFoundException: Didn't find class "com.google.android.play.core.assetpacks.AssetPackManager"`。
这是 Unity 自带的 Play Asset Delivery 探测代码在找不到 Play Core 库时打的日志；我们不用 AAB 资源分包，APK 里也没有该库，
所以它是预期行为，不影响启动与打歌（`logcat -b crash` 为空）。判据是「除这一条之外没有其它 E 级日志」。曲库排序按标题，标题 `Test` 会落在 `Final Lap` 之后，点它那一行即可。

推包脚本只写应用私有目录 `Android/data/io.github.opensekai/files/CustomMusicScores/`，不会覆盖用户已有的曲包。

### 测试设备

| 设备 | 分辨率 | 刷新率 | 用途 |
| --- | --- | --- | --- |
| Xiaomi 22041216C | 2460×1080 | 120 Hz 常驻 | 后续默认测试机（用户 2026-11-02 指定） |
| OPPO PLQ110 | 2800×1272 | 自适应，仅触摸到 165 Hz | 旧机，仅做对比 |

新机（22041216C）上有两处与旧机不同，门禁前先确认：

1. `adb shell input tap` 会报 `java.lang.SecurityException: Injecting input events requires ... INJECT_EVENTS permission`。
   需要在该机开发者选项里打开 **USB 调试（安全设置）**（MIUI/HyperOS 的额外开关），否则只能人工点屏幕。
2. `adb push` 不能直接写 `Android/data/io.github.opensekai/files/`。早先返回 `failed to read copy response: EOF` 并留下空目录，
   2026-11-30 起（HyperOS，Android 14）返回 `remote fchown failed: Operation not permitted`：应用目录带 setgid 位，adbd 写完后的 fchown 被拒。
   `Tools/push-device-test-chart.ps1` 先推到 `/data/local/tmp`，再在手机上用 `cp` 复制过去并核对文件大小。手动推其它曲包时照此操作，
   或把曲包打成 .oskp 放进 `/sdcard/Download` 再用应用内「导入 ZIP」。

### 三个必踩的坑

1. **AB 没进包**：`Assets/StreamingAssets/data` 为空时照打不误，APK 里就没有 `assets/data/**`。
   Unity 把 `StreamingAssets` 内容放到 APK 的 `assets/` 根。核对 `assets/data/AssetBundleInfo.bytes` 及清单列出的文件。
2. **权限剥离没生效**：Android 的清单合并发生在多个模块。`RecordingBuildRules` 现在扫描整个 Gradle 工程里
   所有 `AndroidManifest.xml`；同时 `Assets/Plugins/Android/AndroidManifest.xml` 用
   `tools:node="remove"` 声明要删的权限（`READ_EXTERNAL_STORAGE` / `WRITE_EXTERNAL_STORAGE`）。
   自检菜单 `OpenSekai/Dev/Verify Recording Permission Rule` 期望输出 `plainDeclarations=0 removeMarkers=2`。
3. **Unity 复用旧 APK**：只改清单不触发重建，13–35 秒「构建成功」但 APK 的 mtime 与大小都不变。
   必须删 `Library/Bee/Android/Prj/IL2CPP/Gradle`。

### 0.6.0 发布包

`OpenSekai.apk` 为 **95,176,430 字节（90.77 MiB）**。版本为 `0.6.0`（versionCode 87），包名为 `io.github.opensekai`，应用标签为 `OpenSekai`，ABI 为 `arm64-v8a`。已在 PLQ110 上验证覆盖安装和启动。 [0.6.0 发布页](https://github.com/Whirlw/opensekai-atlas/releases/tag/v0.6.0)

SHA-256 为 `3229437792a66487876592bf6d789502849dfda5727c1bc7ebec79b0c0c7e16b`。

### 0.5.0 发布包体积

`Builds/release-0.5.0-2026-11-16/OpenSekaiAtlas.apk` 的文件长度为 **94,039,208 字节（89.68 MiB）**，
SHA-256 `beda190412b4d50dd0b14a9fd02992162f3f812aca80b07653a8ed6bb485139c`。构建配置与 0.4.0 相同（Unity 6000.6.7f1、
Android IL2CPP、Low 托管剥离、ARM64），批处理构建 62.8 秒。用 `aapt2` 核对的 APK 元数据为 `0.5.0`（versionCode 86）、
`arm64-v8a`、minSdk 26 / targetSdk 36，仅声明 `INTERNET` 权限；签名证书与 0.4.0 相同，可直接覆盖安装。

构成（压缩后）：`assets/bin` 48.8 MB、`lib/arm64-v8a` 28.0 MB、`assets/sound` 11.0 MB（43 个 WAV）、`assets/data` 6.0 MB。
比 0.4.0 只多 375,989 字节：`lib` 多 224,064 字节（曲库与演奏界面的新代码），`assets/bin` 多 145,193 字节（菜单页的
uisfx「zen」界面音效 19 个 MP3 共 72,804 字节，以及 Barlow Condensed 字体和它的 SDF 字体资源）。

### 0.4.0 发布包体积

`Builds/release-0.4.0-2026-11-15/OpenSekaiAtlas.apk` 的文件长度为 **93,663,219 字节（89.32 MiB）**，
SHA-256 `a35336ba9238122bbf49a0444c9d9cc521e0e149b6c05d08c27460867bc3efc7`。构建配置与 0.3.0 相同（Unity 6000.6.7f1、
Android IL2CPP、Low 托管剥离、ARM64）。用 `aapt2` 核对的 APK 元数据为 `0.4.0`（versionCode 85）、`arm64-v8a`、
minSdk 26 / targetSdk 36，仅声明 `INTERNET` 权限。

构成（压缩后）：`assets/bin` 48.7 MB、`lib/arm64-v8a` 27.7 MB、`assets/sound` 11.0 MB（43 个 WAV）、`assets/data` 6.0 MB。
比 0.3.0 多约 10.1 MB，其中约 7.9 MB 来自新的 48 kHz 音效包（0.3.0 的 `assets/sound` 为 3.1 MB），其余来自新的美术资源。

### 0.3.0 发布包体积

`Builds/release-0.3.0-2026-11-09/OpenSekaiAtlas.apk` 的文件长度为 **83,514,543 字节（79.65 MiB）**。
构建配置为 Unity 6000.6.7f1、Android IL2CPP、Low 托管剥离、ARM64。用 `aapt2` 核对的 APK 元数据为
`0.3.0`（versionCode 84）、`arm64-v8a`、targetSdk 36，仅声明 `INTERNET` 权限。

### Unity 2022.3 历史包体

| 配置 | APK | `libil2cpp.so`（arm64 / armv7） |
| --- | --- | --- |
| Minimal 剥离 + 双架构 | 156.2 MB | 74.9 / 63.5 MB |
| Low 剥离 + 双架构 | 149.7 MB | 60.4 / 51.5 MB |
| Low 剥离 + 仅 ARM64 | 123.9–125.2 MB | 60.4 MB / — |

构成（ARM64 + Low）：`assets/bin` 69.2 MB、`lib/arm64-v8a` 25.2 MB、`assets/data` 13.1 MB、`.acb` 音频约 13 MB。
`libil2cpp.so` 未压缩 60.4 MB，进包压缩后仅 16.4 MB —— 想继续压体积要动资源和纹理/音频编码，而不是代码。

代价：32 位设备装不上。要兼容老机器把 `AndroidTargetArchitectures` 改回 3，体积回到约 149.7 MB。

## 示例

核对一个已构建的 APK：

```powershell
$aapt2 = "C:\Program Files\Unity\Hub\Editor\6000.6.7f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\build-tools\36.0.0\aapt2.exe"
& $aapt2 dump permissions Builds/Unity6Upgrade-2026-11-02/OpenSekaiAtlas-unity6.apk
& $aapt2 dump badging   Builds/Unity6Upgrade-2026-11-02/OpenSekaiAtlas-unity6.apk | Select-String "package:|native-code|sdkVersion"
```

安装并启动：

```powershell
$adb = "C:\Program Files\Unity\Hub\Editor\6000.6.7f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe"
& $adb install -r Builds/Unity6Upgrade-2026-11-02/OpenSekaiAtlas-unity6.apk
& $adb shell am start -W -n io.github.opensekai/com.opensekai.CustomUnityPlayerActivity
```

## 常见问题与故障排查

- **`Native extension for Android target not found`**：Android Build Support 没装或没装全。
- **构建 13 秒就「成功」但包没变**：见坑 3。
- **装上去闪退**：`adb logcat -s Unity:E` 看异常；Low 剥离下若用到反射，需回归对应功能。
- **权限还在**：核对 `Assets/Plugins/Android/AndroidManifest.xml` 的 `tools:node="remove"` 是否还在，
  以及是否删过 Gradle 缓存目录。

## 相关文档

- [真机性能](android-performance.md)
- [无线 adb](android-wireless-adb.md)
- [AssetBundle 与清单](../architecture/asset-bundles.md)
- [故障排查](troubleshooting.md)
