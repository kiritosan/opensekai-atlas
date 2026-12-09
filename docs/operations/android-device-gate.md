# Android 真机门禁与测试设备

> 目的：记录真机自动验收门禁步骤、判定标准及常用测试设备的特性与注意事项。
> 适用读者：打包与测试人员、开发者。
> 前置条件：读过 [Android 构建](android-build.md) 与 [无线 adb](android-wireless-adb.md)。
> 最后更新：2026-12-06

## 真机门禁（约 1 分半）

用仓库里固定的测试曲包代替动辄两分半的正式曲：`Tools/fixtures/baseline_tap`（manifest 标题 `Test`，总键数 221，9 秒前奏 + 约 40 秒谱面，一局约 55 秒）。

总键数是计分判定点的个数：谱面 173 个音符，加上转换器生成的 77 个长条自动中间点，减去 29 个不判定的音符（隐藏中间点、Guide 条、FrictionHide 头和尾）。2026-11-13 到 2026-12-04 之间自动中间点避让本条自己音符的位置，这个数曾是 209；之后按上游恢复为不避让（见[中间点的四种形态](../architecture/interior-point-kinds.md)），又回到 221。`AutoplayCompletionTests.BaselineTapHas221JudgedNotes` 固定这个数。变更时同步本页、[构建与运行](../getting-started/build-and-run.md)、[发布流程](release.md)和 `Tools/push-device-test-chart.ps1` 的提示。

这份谱面是按类别手写的，覆盖运行时全部音符类别（Normal / Long / Connection / Flick / Friction / FrictionHide / FrictionLong / FrictionHideLong / FrictionFlick / Hidden / Guide 等），所以一局就能看出某类音符有没有退化。`Tools/generate-test-chart.ps1` 是同一份 fixture 的程序化版本（7 类 × Default/Critical），需要纯自动生成时用它覆盖 `score.json`。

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

判定：结算面板出现 `Baseline Tap 64 Notes · 自动 · Lv.1 · 完成`、`1,000,000`、`S`、`总键数 221`、`自动判定 221`，并且 `adb logcat -d -s Unity:E` 里没有本次运行的新错误。

已知良性 E 级日志：每次冷启动会有一条 `java.lang.ClassNotFoundException: Didn't find class "com.google.android.play.core.assetpacks.AssetPackManager"`。这是 Unity 自带的 Play Asset Delivery 探测代码在找不到 Play Core 库时打的日志；我们不用 AAB 资源分包，APK 里也没有该库，所以它是预期行为，不影响启动与打歌（`logcat -b crash` 为空）。判据是「除这一条之外没有其它 E 级日志」。曲库排序按标题，标题 `Test` 会落在 `Final Lap` 之后，点它那一行即可。

推包脚本只写应用私有目录 `Android/data/io.github.opensekai/files/CustomMusicScores/`，不会覆盖用户已有的曲包。

## 测试设备

| 设备 | 分辨率 | 刷新率 | 用途 |
| --- | --- | --- | --- |
| Xiaomi 22041216C | 2460×1080 | 120 Hz 常驻 | 后续默认测试机（用户 2026-11-02 指定） |
| OPPO PLQ110 | 2800×1272 | 自适应，仅触摸到 165 Hz | 旧机，仅做对比 |

新机（22041216C）上有两处与旧机不同，门禁前先确认：

1. `adb shell input tap` 会报 `java.lang.SecurityException: Injecting input events requires ... INJECT_EVENTS permission`。需要在该机开发者选项里打开 **USB 调试（安全设置）**（MIUI/HyperOS 的额外开关），否则只能人工点屏幕。
2. `adb push` 不能直接写 `Android/data/io.github.opensekai/files/`。早先返回 `failed to read copy response: EOF` 并留下空目录，2026-11-30 起（HyperOS，Android 14）返回 `remote fchown failed: Operation not permitted`：应用目录带 setgid 位，adbd 写完后的 fchown 被拒。`Tools/push-device-test-chart.ps1` 先推到 `/data/local/tmp`，再在手机上用 `cp` 复制过去并核对文件大小。手动推其它曲包时照此操作，或把曲包打成 `.oskp` 放进 `/sdcard/Download` 再用应用内「导入 ZIP」。

## 相关文档

- [Android 构建](android-build.md)
- [无线 adb](android-wireless-adb.md)
- [真机验收清单（判定相关）](device-acceptance-checklist.md)
- [发布（GitHub 分发）](release.md)
