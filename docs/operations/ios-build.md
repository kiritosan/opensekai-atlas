# iOS 构建（自签安装，不上架）

iOS 和 Android 一样是正式支持的发行平台，最低 iOS 16.0。iOS 只出未签名的 `.ipa`，由玩家自己签名安装，不进
App Store，每个 GitHub Release 会自动附上一个。维护者没有 iOS 设备，iOS 不做真机验收：发布前用 Actions 确认能
编译，行为问题靠玩家反馈，Release 的 iOS 一节会写明这个版本没有在 iOS 真机上测试。见
[ADR 0006](../decisions/0006-android-only.md) 的「修订（2026-12-11）」。

## 为什么走 GitHub Actions

编译 iOS 必须用 macOS 上的 Xcode。项目在 Windows 上开发，所以分两步在 Actions 里完成
（`.github/workflows/ios-build.yml`）：

1. **export**（`ubuntu-latest`）：用 game-ci 的 iOS 编辑器镜像执行 `OpenSekai.EditorTools.CliBuild.PerformIosBuild`。
   它先按 iOS 重建 `Assets/StreamingAssets/data` 的资源包，再导出 Xcode 工程。`AssetBundlePackagingVerifier`
   会核对工程的 `Data/Raw/data` 里资源包数量是否齐全。
2. **ipa**（`macos-latest`）：`xcodebuild archive` 时关闭签名，删掉 `.app` 里构建带来的所有 `_CodeSignature`，
   从内到外给各个 framework 和 `.app` 补一个 ad hoc 签名（没有证书，等同未签名），用
   `codesign --verify --deep --strict` 校验通过后，把 `Payload/*.app` 打包成 ipa，作为 Actions 产物上传，
   保留 14 天。为 Release 构建时，还会把 ipa 挂到那个 Release 上，并在 release notes 里追加 iOS 一节。

仓库是公开的，macOS 运行器不计费。

## 第一次运行前

在仓库的 Settings → Secrets and variables → Actions 里配置这两个 secret：

| Secret | 内容 |
| --- | --- |
| `UNITY_EMAIL` | Unity 账号邮箱 |
| `UNITY_PASSWORD` | Unity 账号密码 |

缺任何一个时，export 作业会直接报错退出。

Personal 许可证用账号在容器里激活（`game-ci/unity-builder@v6`）。不要用 `UNITY_LICENSE`：从自己电脑复制的
`Unity_lic.ulf` 绑定了那台机器，在 CI 容器里会报 `Machine bindings don't match`，而 Unity 已经不支持
Personal 许可证的手动激活。如果账号开了两步验证，命令行激活可能失败，可以单独注册一个不开两步验证的
Unity 账号给 CI 用。

## 出包

有三种方式：

- **随 Release 自动出包**：Release 正式发布后自动开始，ipa 以 `OpenSekaiAtlas-<tag>-unsigned.ipa` 挂到这个
  Release 上。细节见[发布](release.md#ios-安装包)。
- **给已有的 Release 补传**：Actions → `ios-build` → Run workflow，`release_tag` 填 tag。只对 v1.0.1 之后的
  tag 有效，更早的 tag 里没有 iOS 构建入口。
- **只出测试包**：Run workflow 时 `release_tag` 留空，用所选分支的代码构建。跑完后在本次运行页面下载
  `OpenSekaiAtlas-unsigned-ipa`，下载下来的 zip 解压后就是 `.ipa`。

整个流程大约一小时；macOS 机器排队时，ipa 作业可能因为一直分不到机器被取消（"not acquired by Runner"），
在运行页面点 Re-run failed jobs 即可，不用重新导出。

## 安装

ipa 没有签名，安装方式取决于手上的账号和机型：

- **免费 Apple ID**：用 Sideloadly（Windows 可用）、AltStore 或 SideStore 签名安装，7 天后要重签。
  免费账号同时最多装 3 个自签 App。
- **付费开发者账号**：同样的工具签名，证书有效期内不用重签。
- **TrollStore 支持的机型和系统版本**：直接安装未签名的 ipa。
- **LiveContainer**：需使用 v1.0.3 及之后的 ipa（v1.0.2 存在内嵌 framework 签名不一致问题）。默认请以普通模式启动；开启多任务模式（Multitask Mode）时，私有应用会直接退出并提示 `app returned from its main function with code 0`，可在应用设置里关闭多任务模式，或转换为共享应用（Shared App）后再试。

Bundle ID 是 `io.github.opensekai`，和 Android 包名一致。Sideloadly 这类工具签名时可能会改掉它，不影响使用。
版本号取 `bundleVersion`，Build 号取 `AndroidBundleVersionCode`。

## iOS 版和 Android 版的差异

| 功能 | iOS 版 |
| --- | --- |
| 网页服务器、段位里的「打开来源网页」 | 使用原生 `WKWebView` 全屏页面（`Assets/Plugins/iOS/OpenSekaiWebView.mm`），通过 `WKNavigationDelegate` 拦截下载并交给 `WKDownload` 写入 `Documents/Downloads/`，返回游戏后自动解压导入 |
| 曲包、资源包导入 | 系统文件选择器（`IosDocumentPicker`）。`.oskp` 由 `IosPlistBuildStep` 在 Info.plist 中声明为 zip 的一种 |
| 档案备份导出、日志导出 | 系统导出面板，可以存到「文件」App 或 iCloud 云盘 |
| 高刷 | Player Settings 开启 `appleEnableProMotion`（iPad Pro 需要它），`IosPlistBuildStep` 再写入 `CADisableMinimumFrameDurationOnPhone`（iPhone 需要它），ProMotion 机型可以跑到 120 Hz。`adjustIOSFPSUsingThermalState` 关闭，发热时 Unity 不再把帧率降到 30/15 |
| 屏幕边缘手势 | `deferSystemGesturesMode` 四边全部延迟、`hideHomeButton` 开启：从边缘开始的触摸先交给游戏，系统手势要再划一次。没有这两项时，iPadOS 会扣住贴边的触摸，按下丢失或和抬起一起晚到，表现为漏判和判到后面的音符上 |
| 音频输出调优、触摸探针、Android 图片解码 | 只在 Android 上生效，iOS 走默认路径。延迟用游戏内校准调整 |

opensekai.com 和 Sonolus 服务器都在游戏内浏览和下载，两个平台都能用。

## 在本机导出 Xcode 工程（可选）

要先在 Unity Hub 里为 6000.7.0f1 安装 iOS Build Support，然后执行
`-executeMethod OpenSekai.EditorTools.CliBuild.PerformIosBuild -buildOutput Builds/iOS/Xcode`。

导出会用 iOS 的资源包覆盖 `Assets/StreamingAssets/data`。之后出 Android 包之前，先运行
`OpenSekai/AssetBundles/Build Asset Bundles And Info` 重建，或者直接用编辑器的 Build 按钮，它会自动重建。
导出的工程仍然要拿到 Mac 上编译。

## 排查

- **export 报 `AndroidPlatformIconKind` 之类的编译错误**：iOS 镜像没有装 Android 模块，Editor 代码里直接用到 Android 模块
  类型的地方要包在 `#if UNITY_ANDROID` 里（参照 `BrandIconExporter`）。
- **export 报 `Machine bindings don't match`**：说明 Unity 读到了机器绑定的 `.ulf`。确认 workflow 没有传
  `UNITY_LICENSE`，激活用的是 `UNITY_EMAIL` 和 `UNITY_PASSWORD`。
- **export 的 Unity 日志显示 `result=Succeeded`，game-ci 却报 `There was an error building the project`**：
  game-ci 靠日志里的 `Build succeeded!` 判断成功，`CliBuild.Build` 成功时必须打印这一句，不要删。
- **export 磁盘空间不足**：先检查 `free-disk-space` 这一步有没有正常执行。
- **签名混杂或资源清单缺文件**（v1.0.2 的 ipa 有这个问题）：Unity 自带的 `UnityRuntime.framework` 带着
  Unity Technologies 的签名（分离存放在 `_CodeSignature` 里）。关闭签名时 Xcode 原样嵌入这个签名，但二进制已经换过，
  签名记录的代码长度对不上；嵌入时又删掉了 `Headers/` 和 `Modules/module.modulemap`，`CodeResources` 却还列着这 3 个文件；
  二进制本身还另有链接器加的 ad hoc 签名。打包步骤统一删掉旧签名、重签 ad hoc，并用 `codesign --verify` 把关，
  校验失败时 ipa 作业直接报错，不要跳过这一步。
- **xcodebuild 报签名错误**：确认命令带着 `CODE_SIGNING_ALLOWED=NO`。项目没有开自动签名
  （`appleEnableAutomaticSigning: 0`），不要在 ProjectSettings 里填 Team ID。
