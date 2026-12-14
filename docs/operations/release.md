# 发布（GitHub 分发）

> 目的：把「从当前源码打一个能发到 GitHub Releases 的包」这件事固定下来，包括版本号、签名、校验和与说明模板。
> 适用读者：要发版或做发布验证的人。
> 前置条件：读过 [Android 构建](android-build.md)，本机已装 Unity 6000.7.0f1 与 Android Build Support。
> 最后更新：2026-12-13（release notes 末尾附英语、日语折叠译文，两个工作流保持它在最后；此前 2026-12-12：发布前检查加译文门槛和英日截图；此前 2026-12-11：iOS 改为正式支持的平台，但没有 iOS 真机，不进发布前检查；此前：APK 文件名带版本号 `OpenSekaiAtlas-v<版本>.apk`，GitHub 附件同名，v1 签名文件挪到包的最前面，Release 自动附上未签名的 iOS ipa，release notes 自动写网盘链接）

## 概述

本项目是纯开源项目：**只从 GitHub 发布源码、Android APK 和 iOS ipa，不上架任何应用商店**。APK 在本机构建并手动上传；iOS ipa 未签名，由 Actions 在 Release 发布后自动构建并附上（见[iOS 安装包](#ios-安装包)）。两个平台都是正式支持的平台，但维护者没有 iOS 设备，下面的发布前检查只针对 APK。因此没有 AAB、Play Core、商店审核与商店签名流程，需要保证的是另外三件事：

1. 同一个包名下的签名保持稳定，用户才能「下载新 APK → 直接覆盖安装」，不用卸载（卸载会清掉曲库与历史记录）。
2. 每个发布包都能被独立重建，并且有校验和可以对照。
3. 版本号与 tag 一一对应，出问题时能回到确定的提交。

## 快速开始

```powershell
# 1. 从干净的 main 出发
git switch main
git pull
git status --porcelain          # 必须是空的
pwsh -File Tools/verify-structure.ps1 -Release   # 英语、日语译文完整，见「发布前检查」

# 2. 版本号：改 ProjectSettings 里的 bundleVersion 与 AndroidBundleVersionCode
#    然后提交，打 tag（tag 名与 bundleVersion 一致）
#    预发布用 0.1.0-dev 这样的后缀；AndroidBundleVersionCode 必须单调递增，
#    否则覆盖安装会被系统拒绝（INSTALL_FAILED_VERSION_DOWNGRADE）
# 3. 构建（编辑器打开本工程时走 Pipeline 命令；没人开编辑器时用 unity build）
#    文件名带版本号：OpenSekaiAtlas-v<版本>.apk，GitHub 附件和网盘都用这个名字
$version = "1.1.6"   # 与 bundleVersion 一致
$apk = "Builds/$version/OpenSekaiAtlas-v$version.apk"
unity command build run --target Android `
  --outputPath $apk --confirm true

# 4. 校验签名与权限
apksigner verify -v --print-certs --min-sdk-version 23 $apk   # v1 和 v2 都应为 true
zipalign -c -P 16 4 $apk   # 检查其他条目的 4 字节对齐及未压缩原生库的 16 KiB 对齐
jarsigner -verify $apk   # 不应报 internal inconsistencies（签名文件要在包的最前面）
aapt2 dump badging $apk |
  Select-String "package:|sdkVersion|targetSdkVersion|native-code|uses-permission"

# 5. 生成校验和并写进 release notes
Get-FileHash $apk -Algorithm SHA256

# 6. 把 APK 以 OpenSekaiAtlas-<tag>.apk 为名传进网盘的发布文件夹（见「网盘镜像」）
# 7. 发布 Release（上传 APK）后，Actions 的 release-mirrors 往 notes 里写网盘链接，
#    ios-build 自动构建 ipa 并挂到同一个 Release
gh run list --workflow release-mirrors.yml --limit 1
gh run list --workflow ios-build.yml --limit 1
```

## 详细说明

### 签名

仓库里带一个**公开的** release keystore：

| 项 | 值 |
| --- | --- |
| 文件 | `Tools/signing/opensekai-atlas-release.keystore`（PKCS12） |
| 别名 | `opensekai` |
| 库口令 / 别名口令 | `opensekai` |
| 证书 | `CN=Open Sekai Atlas, OU=Community, O=OpenSekai, C=CN` |
| 证书 SHA-256 | `B4:62:79:74:5F:6A:9B:1F:D0:75:7B:9D:3D:94:0B:8A:B6:0E:B1:51:6B:1F:F7:AC:09:EB:21:97:B0:E4:EC:89` |
| 有效期 | 10000 天 |

口令写在这里是刻意的：签名的作用是「同一个包名的更新能被系统接受」，不是防伪。任何人都能用它签出同包名的包，所以**不要用签名判断某个 APK 是不是官方构建**——判断依据是 GitHub Releases 页面本身、tag 和 SHA-256 校验和。

`Assets/Game/Editor/ReleaseSigningBuildStep.cs` 是一个 `IPreprocessBuildWithReport`，在每次 Android 构建前把 keystore 写进 `PlayerSettings`，所以编辑器里点 Build 和命令行构建签出来的证书一致。需要手工确认当前配置时用菜单 `OpenSekai/Dev/Apply Release Signing`。

APK 同时带 v1（JAR）和 v2 签名。minSdk 26 时 Android Gradle 插件默认只签 v2，所有支持的设备都认，但只读 `META-INF` 的工具和部分安装器会把这样的包报成「未签名」（`jarsigner -verify` 输出 `jar is unsigned`）。`Assets/Game/Editor/ReleaseSigningGradleStep.cs` 在 Gradle 工程生成后给 release 签名配置加上 `enableV1Signing true` 和 `enableV2Signing true`；找不到 release 签名配置时让构建失败，避免发出只有 v2 的包。1.0.0 及更早的发布包只有 v2 签名，证书相同，可以直接覆盖安装。

v1 签名文件还必须排在包的**最前面**。Gradle 插件把 `META-INF/MANIFEST.MF`、`CERT.SF`、`CERT.RSA` 写在所有条目之后，而按顺序读包的工具（`JarInputStream` 以及基于它的第三方安装器、文件管理器和部分 ROM 的安装前扫描）只在开头找清单，找不到就报「安装包没有签名文件」。1.0.1 就是这样：v1 签名有效，但在 Android 17 上有用户被这样拦下。`apksigner verify` 和 `jarsigner -verify` 都按 zip 末尾的目录随机读取，查不出这个问题。

`Assets/Game/Editor/ReleaseSigningPostBuildStep.cs` 在 APK 生成后处理这件事。`ApkJarSignatureOrder` 保留条目内容，把三个签名文件移到包首。接着用 `zipalign -P 16 4` 对齐，再用同一把密钥和 apksigner 的 `--append-signature` 重签 v2。构建会检查 v1、v2、条目顺序和 16 KiB 对齐，全部通过后才替换 APK。只签 v2 时需要保留 `--append-signature`，以便沿用已有的 v1 文件。对齐用例（`ApkJarSignatureOrderTests.ZipalignAfterReorderingAlignsStoredDataAndKeepsTheSignatureFirst`）和这几个类一样只在编辑器的构建目标是 Android 时编译，找不到 Android build-tools 时标为 Ignored；CI 的结构检查不跑 Unity，所以它绿不代表对齐验证过，改签名流程后要在 Android 目标的编辑器里跑一次 `-Filter ApkJarSignatureOrderTests`，确认这条是 Passed 而不是 Ignored。[Android SDK 的 zipalign 说明](https://developer.android.com/tools/zipalign)

核对顺序时用 `jarsigner -verify`：输出里不应出现 `internal inconsistencies`（中文环境为「内部不一致」）和 `Manifest is missing when reading via JarInputStream`。也可以直接看第一个条目：

```powershell
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead("$PWD/$apk")
$zip.Entries[0].FullName   # 应为 META-INF/MANIFEST.MF
$zip.Dispose()
```

核对 v1 时要给 `apksigner verify` 加 `--min-sdk-version 23`。apksigner 按包的 minSdk 模拟系统的校验：minSdk 不低于 24 且包里有 v2 签名时，它和 Android 7.0 以后的系统一样跳过 v1，即使包里有有效的 JAR 签名也报 `Verified using v1 scheme (JAR signing): false`。把 minSdk 指定为 23（低于 24），它才会去校验 `META-INF` 里的 JAR 签名。也可以用 JDK 的 `jarsigner -verify` 交叉核对，应输出「jar 已验证」（英文环境为 `jar verified.`），自签名证书和缺少时间戳的警告是预期的。

> Unity 6 里 `PlayerSettings.Android.keystorePass` / `keyaliasPass` 不写进 `ProjectSettings.asset`（明文口令不落 ProjectSettings），所以 `ProjectSettings.asset` 里看不到口令是正常的；打包时由上面那个预处理步骤注入。

从**旧的 debug 签名包**迁移过来时，签名不同，系统会拒绝覆盖安装，会报 `INSTALL_FAILED_UPDATE_INCOMPATIBLE`。这是**一次性**的：让用户先备份曲库、卸载旧包、再装新包；之后所有版本都用同一把 keystore，就能正常覆盖升级。

### 版本号与 tag

- `bundleVersion`（`projectVersion`）用语义化版本 `MAJOR.MINOR.PATCH`；`AndroidBundleVersionCode` 是单调递增的整数，每次发布 +1，**不能重复**（Google 的要求不适用，但 Android 覆盖安装仍然要求它不小于已安装版本）。
- tag 用 `v` + `bundleVersion`，例如 `v2.1.0`。tag 指向构建用的提交，或指向源码树完全一致的合并提交。发布前用 `git diff --exit-code <构建提交> <发布提交>` 核对。
- release notes 开头只写 tag 指向的提交短哈希，不写构建用的提交；两者源码树一致，发布前已用上面的命令核对过。

### 发布前检查

1. 编辑器门禁：Play → 曲库 → 自动打歌 → `1,000,000 / S`。
2. 真机门禁：见 [Android 真机门禁与测试设备](android-device-gate.md)（`Test` 谱总键数 221，`Unity:E` 除 AssetPackManager 外无日志）。
3. `apksigner verify -v --min-sdk-version 23` 显示 v1 和 v2 都已签名，证书 SHA-256 与上表一致。不加 `--min-sdk-version` 时 v1 总是显示 false，原因见[签名](#签名)。`jarsigner -verify` 不报内部不一致，第一个条目是 `META-INF/MANIFEST.MF`。
4. `aapt2 dump badging` 里 `sdkVersion:'26'`、`targetSdkVersion:'36'`、`native-code:'arm64-v8a'`、权限只有 `INTERNET`。
5. 用同构建配置的 APK 比较字节数。0.6.0 发布包为 95,176,430 字节（90.77 MiB）。[Android 历史包体记录](../reference/android-apk-history.md#060-发布包)
6. 译文门槛：`pwsh -File Tools/verify-structure.ps1 -Release` 通过。它要求英语和日语（一档）没有缺失和 `fuzzy` 条目；其他语言缺的条目只给警告，运行时按语言表回退。不通过时先补译，流程见[界面文案翻译工作流](l10n-translation-workflow.md)。
7. 一档截图：这个版本改过界面或文案时，英语、日语各截一套，看有没有溢出、截断和重叠：`pwsh -NoProfile -File Tools/capture-screens.ps1 -Language en -All`（再换 `-Language ja`）。参数见[截图工具](screenshot-tools.md#脚本参数toolscapture-screensps1)；二档语言不做这项检查。

### iOS 安装包

Release 发布（`published`）后，`.github/workflows/ios-build.yml` 会从这个 Release 的 tag 构建未签名的 ipa，
上传为 `OpenSekaiAtlas-<tag>-unsigned.ipa`，并在 release notes 末尾追加一节「iOS（未签名，需要自签安装）」，
写明字节数、SHA-256、构建提交和安装说明。这一节以 `<!-- ios-build -->` 开头，重跑时整节替换，所以手写的说明
要放在它前面；唯一的例外是英日译文块（`<!-- translations -->` 到 `<!-- /translations -->`），工作流会把它挪回
iOS 一节之后，让它始终在最后（见[release notes 模板](#release-notes-模板)）。

- 构建要一小时左右，macOS 运行器排队时更久。失败或排不上机器时，在 Actions 里对这次运行点 Re-run failed jobs。
- 想给一个已有的 Release 补传或重传 ipa：Actions → `ios-build` → Run workflow，`release_tag` 填 tag（例如 `v1.0.2`）。
  workflow 用所选分支上的版本，代码用 tag 上的版本。v1.0.1 及更早的 tag 没有 iOS 构建入口，补不了。
- 草稿 Release 不会触发，正式发布后才会。
- 维护者没有 iOS 设备，ipa 不进上面的发布前检查，Actions 追加的 iOS 一节会写明这个版本没有在 iOS 真机上测试。
  这个版本改过 `UNITY_IOS` 分支、`Assets/Plugins/iOS/` 或 `IosPlistBuildStep` 时，发布前先用 Run workflow
  （`release_tag` 留空）出一次测试包，确认能编译，免得 Release 发出去才发现 ipa 构建失败。详见 [iOS 构建](ios-build.md)。

### 网盘镜像

GitHub 在国内下载慢，所以 APK 另外放一份到网盘。网盘只是镜像，以 Releases 页面和 SHA-256 为准。

链接写进 release notes 是自动的；把 APK 传到网盘目前是手动的。

1. 每个网盘建一个固定的发布文件夹，给**这个文件夹**开一个永久有效的分享链接。每个版本在里面建一个以 tag 命名的子文件夹（如 `v1.0.3`），链接不变。百度建分享时的「以知识库分享」不用勾：普通文件夹分享也能看到后来加进去的文件（2026-12-03 测过）。勾上会多出订阅和问答，问答要有人管。
2. 把链接存进仓库变量 `RELEASE_MIRRORS`（Settings → Secrets and variables → Actions → Variables），每行一个网盘，格式是 `名称|链接|提取码`，没有提取码就留空：

   ```text
   百度网盘|https://pan.baidu.com/s/xxxxxxxx|abcd
   夸克网盘（需安装客户端）|https://pan.quark.cn/s/xxxxxxxx|
   ```

3. 每次发版前，在这些发布文件夹里新建 `<tag>` 子文件夹，把 APK 以 `OpenSekaiAtlas-<tag>.apk` 为名传进去。notes 里会提示玩家进入以 tag 命名的文件夹。旧版本的文件夹可以留着。
4. Release 发布（`published`）后，`.github/workflows/release-mirrors.yml` 在 notes 里写一节「网盘下载」：列出链接，并提醒玩家用 notes 上方的 SHA-256 核对文件。这一节夹在 `<!-- release-mirrors -->` 和 `<!-- /release-mirrors -->` 之间，重跑时原地替换，并且总排在 iOS 一节和英日译文块前面（ios-build 重跑时会丢掉它自己标记之后的内容，只把译文块挪回末尾）。

- 改了变量或想给旧 Release 补上：Actions → `release-mirrors` → Run workflow，`release_tag` 填 tag。
- 变量为空时这个工作流什么都不改。哪一行的链接不是 `https://` 开头，工作流就报错，notes 也不改。
- 目前放百度网盘和夸克网盘：百度几乎人人有账号，但非会员限速严重；夸克的大文件要装客户端才能下，但限速轻。两家都没有方便的上传接口，所以上传保持手动。123 云盘考察过，没有采用：它的开放接口要付费开通「开发者权益包」才能调用，2026-12-01 起免费用户也不再有每月下载流量，而且在国外访问不稳定（GitHub 的运行器同样在国外）。以后要加网盘，往变量里加一行即可；要做自动上传，先确认那家网盘有能从国外稳定调用的上传接口。

### release notes 模板

```markdown
## Open Sekai Atlas v2.1.0

- 提交：<短哈希>
- 包体：<bytes> 字节（<MiB> MiB）
- SHA-256：<hash>
- 适用：Android 8.0 及以上，arm64-v8a，仅申请 `INTERNET` 权限

### 变更
- …

### 安装
1. 下载 `OpenSekaiAtlas-v2.1.0.apk`
2. 允许「安装未知来源应用」
3. 覆盖安装

### 已知问题
- …

<!-- translations -->
<details>
<summary><b>English</b></summary>

### Changes
- …

### Installation
…

### Known issues
- …

The netdisk and iOS sections above are in Chinese. …

</details>

<details>
<summary><b>日本語</b></summary>

### 変更点
- …

### インストール
…

### 既知の問題
- …

上のネットドライブとiOSの節は中国語です。…

</details>
<!-- /translations -->
```

英语和日语是一档语言，notes 也给这两种语言各写一份完整译文，放进默认折叠的 `<details>`。译文里的界面名称照游戏里的英日文写（查 `Assets/Game/Resources/Localization/` 的 PO 或[多语言术语表](../reference/l10n-glossary.md)）。两段折叠块包在 `<!-- translations -->` 和 `<!-- /translations -->` 之间，写在模板末尾即可：发布后网盘一节插在它前面，iOS 一节也排在它前面，最终顺序是中文、网盘下载、iOS、英日译文，工作流重跑时保持不变。没有这对标记的折叠块会被 iOS 一节重跑时丢掉。

「网盘下载」和 iOS 两节由 Actions 追加，不用写进模板。引擎版本、签名证书指纹、versionCode 和 minSdk / targetSdk 不写进 notes：它们在本文的[签名](#签名)和发布前检查里，每个版本都一样或能从包里读出。

## 示例

本地验证一个已经下发的包是不是这次构建出来的：

```powershell
$apk = "Builds/1.1.6/OpenSekaiAtlas-v1.1.6.apk"
(Get-FileHash $apk -Algorithm SHA256).Hash.ToLower()
# 与 release notes 里的 SHA-256 逐字符对照
```

## 常见问题

**覆盖安装失败 `INSTALL_FAILED_UPDATE_INCOMPATIBLE`**：本次包与已安装包的签名不同。检查是否误用了 debug keystore（`ProjectSettings.asset` 里 `androidUseCustomKeystore` 应为 1，或用菜单重新应用），或用户装的是更早的 debug 版。

**签名后装到设备，曲库报「Access to the path ... is denied」**：release 包不可调试，如果曲库目录是先由 `adb push` 创建的，它属于 shell 而不是应用。用 `Tools/push-device-test-chart.ps1`（已内置 `chmod -R 777`）重推，或者先让应用启动一次再推。这是测试环境的坑，不影响真实用户（他们的目录始终由应用自己创建）。

**构建出来的证书对、但是 `sdkVersion` 还是 25**：Unity 复用了旧的 Gradle 工程，删掉 `Library/Bee/Android/Prj/IL2CPP/Gradle` 重新打包。

## 相关文档

- [Android 构建](android-build.md)
- [编辑器菜单](editor-menus.md)
- [Unity 6 升级清单](../archive/unity6-upgrade/unity6-upgrade.md)
