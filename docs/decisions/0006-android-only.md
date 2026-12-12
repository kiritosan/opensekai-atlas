# 0006 只发行移动端（Android 与 iOS），不做桌面 Player

- 状态：已采纳
- 日期：2026-11-03
- 相关：[构建与运行](../getting-started/build-and-run.md)、[Android 构建](../operations/android-build.md)、[iOS 构建](../operations/ios-build.md)

## 背景

这个项目早期带有一整套桌面分支持：`StandaloneFileBrowser` 的 Windows/macOS/Linux
后端与 `Ookii.Dialogs.dll`、`ScreenConfig` 里的窗口尺寸记忆与全屏切换、`LiveLogic` 的鼠标回落判定、
`BackupService` 的桌面临时目录分支，以及文档里 Windows Player 的构建与验收步骤。

但这实际上是一个**触屏音游**：判定靠多指触摸，UI 全部按 9:16 竖屏设计，性能基线是 120/165 Hz 的手机屏。
桌面 Player 从来没有被真正验收过——每次跑构建产物都卡在沙箱与 `%LOCALAPPDATA%` 上，桌面基线一直缺失。

## 决定

- **发行平台只有 Android**（IL2CPP、仅 ARM64、minSdk 26；targetSdk 在 ProjectSettings 里设为自动，随构建环境选择，决定时为 36）。
  2026-12-11 起 iOS 也是正式支持的平台，见文末的修订。
- Windows/macOS/Linux 只作为**开发时的编辑器宿主**：编辑器里的鼠标回落、编辑器文件对话框仍然保留，因为
  调试要用它们。
- 与桌面 Player 绑定的东西全部删除或标注为不做：
  - `Assets/Vendor/StandaloneFileBrowser` 整包（含 `Ookii.Dialogs.dll` 与三个平台后端），编辑器改用
    `UnityEditor.EditorUtility` 的文件/文件夹/保存对话框；
  - `ScreenConfig` 的窗口尺寸记忆、全屏切换与 `_standaloneRestoreSize`；
  - `BaseLiveController` 里对应的 `CaptureStandaloneRestoreSize()` 调用；
  - `BackupService`、`LiveLogic` 里 `UNITY_STANDALONE` 的分支（`UNITY_EDITOR` 保留）。
- 计划文档（`architecture/plan/04-*`、`06-*`）里的「Windows／Android 双平台验收」按历史记录保留，但不再执行。

## 影响

- 少一个平台意味着构建清单、发布说明、性能基线、回归门禁都只需要一套。
- 桌面上不再能双击运行 `OpenSekaiAtlas.exe`；想体验请装 APK 或用编辑器 Play。
- 编辑器的文件对话框只在 Windows/macOS/Linux 编辑器可用；一旦哪天有非编辑器宿主需要导包，要重新实现
  `LibraryImport` 的 `#else` 分支（该分支现在直接返回 `null`，会走移动端的默认目录回退）。

## 修订（2026-12-03）：iOS 自签构建

增加一条 iOS 构建：GitHub Actions 导出 Xcode 工程并编译出未签名的 `.ipa`，由玩家自己签名安装，不上架。
每个 GitHub Release 自动附上这个 ipa，并注明没有经过真机测试。流程和功能差异见 [iOS 构建](../operations/ios-build.md)。

- 发行平台、性能基线和真机验收清单仍然只有 Android，iOS 构建不作为门禁。（发行平台一条已由 2026-12-11 的修订取代。）
- iOS 的网页服务器和曲包下载入口使用原生 `WKWebView`。下载由 `WKDownload` 接管，返回游戏后自动导入。
- 文件选择和导出走 NativeFilePicker（`IosDocumentPicker`），`LibraryImport`、`ProfileBackupPicker`、
  `LocalLogExport` 各加了 iOS 分支。

## 修订（2026-12-11）：iOS 转为正式支持的平台

iOS 和 Android 一样是正式支持的发行平台：README、Release 和问题反馈对两个平台同等对待，iOS 上的问题按 bug 处理，
新功能要在两个平台上都能用（做不到的写进 [iOS 构建](../operations/ios-build.md)的差异表）。最低系统版本 iOS 16.0，
仍然只出未签名的 ipa，由玩家自签安装，不上架 App Store。

维护者手上没有 iOS 设备，所以验收方式和 Android 不同：

- 发布前检查、真机门禁、性能基线和判定真机验收清单仍然只在 Android 真机上做。iOS 不做真机验收，Release 的 iOS
  一节如实写明这个版本没有在 iOS 真机上测试。
- 改了 `UNITY_IOS` 分支、`Assets/Plugins/iOS/` 或 `IosPlistBuildStep` 时，发布前用 `ios-build` 的 Run workflow
  （`release_tag` 留空）出一次测试包，确认能导出和编译。
- iOS 上的行为问题靠玩家在 issue 里反馈（注明机型和系统版本），修复后请反馈者在下一个版本确认。

## 备选方案

- **保留 Windows Player 但标「未验收」**：会把一个从没测过的产物留在发布面上，且每次重构都要为它维护分支，
  收益为零，否决。
- **保留 StandaloneFileBrowser 只在编辑器用**：编辑器已有原生对话框，多留一个 3.2 MB 的第三方包不划算，否决。
