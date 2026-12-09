# 真机验收交接（2026-12-07）

> 交给下一位执行者。目标：把 `docs/plans/review-2026-12-06/fix-review-4.md` 里「仍待真机」的 11 项在真机上验掉。
> 本文只记录**已经发生的事实**和**可直接重跑的命令**，不含推测。

## 0. 一句话现状

修复提交 `8fe9c88f` 的 APK 已构建并装到设备，冷启动正常、数据保留；**所有可自动化真机验收已完成**，结果与证据见 [device-acceptance.md](device-acceptance.md)（4 项通过、2 项部分通过、1 项旋转锁未达预期需排查、4 项待人工/环境阻塞）。

## 1. 产物与环境

| 项 | 值 |
| --- | --- |
| APK | `.review-tmp/build/OpenSekaiAtlas-v1.1.3.apk`，94,412,804 B |
| SHA-256 | `6331A76846CB8AE38CF2E462E878D5693F663FD70469A1DA910444DC7667E8DD` |
| 装机版本 | `versionCode=98` / `versionName=1.1.3`，`lastUpdateTime=2026-12-07 01:40:16` |
| 签名 | 未变（`install -r` 直接 Success），用户数据保留（29 曲包 / 303 次游玩） |
| 构建日志 | `.review-tmp/build-review.log` |
| 启动截图 | `.review-tmp/shot-launch.png` |

设备：`FENRBAYH796XQCB6`（`22041216C` / `xaga`，Android 14 / SDK 34，MIUI V816，7.6 GB RAM）

- 峰值刷新率 120（`settings get system peak_refresh_rate` = 120），面板支持 30–144 Hz，当前 modeId 3 = 120 Hz。
- `getconf PAGE_SIZE` = **4096** → **这台设备验不了 16 KB 页的运行时加载**，只能验 host 侧对齐。
- 包的 `debuggable` 为 false：`adb shell run-as io.github.opensekai ...` → `run-as: package not debuggable`。
- 但 Unity 在 Android 上的 `persistentDataPath` / `temporaryCachePath` 就是**外部**目录，adb shell 能直接读：
  - `/sdcard/Android/data/io.github.opensekai/files`（存档、谱面、logs）
  - `/sdcard/Android/data/io.github.opensekai/cache`（`SonolusCovers`、`SonolusThumbnails`、`JacketThumbnails`、`OpenSekai2DMV`、`OpenSekaiBundles`、`vulkan_pso_cache.bin`）
  - 已实测 `ls -la` 可列、`stat` 可读，所以 **atime 这项不需要 root、也不需要 dev 包**。

adb 路径（PATH 里也有 `adb`）：

```
C:\Program Files\Unity\Hub\Editor\6000.6.7f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe
```

## 2. 出包怎么做的（含三个坑）

1. **编辑器还开着**（pid 63508，Pipeline port 7800，`unity status` 可查）。批处理 CLI 被拒：
   `在 Unity Editor 打开 "E:\Projects\OpenSekai" 时无法使用 --execute-method`。
   而 Android **不支持**不带 `--execute-method` 的内置构建（`目标 Android 没有内置的命令行构建`）。
   → 要么关掉编辑器后跑批处理，要么用编辑器内的异步构建（本次采用后者）。
2. **AssetBundle 必须先按 Android 重建**，否则 735 ms 就失败：`AssetBundles were not built for Android`。
   重建方式（`unity_eval`）：`Sekai.EditorTools.OpenSekaiAssetBundleBuildPipeline.BuildForTarget(BuildTarget.Android, true)`
   （`Assets/StreamingAssets/data` 在 .gitignore 里，重建不会弄脏工作区）。
3. **`Builds\` 目录不允许创建子目录**（`Access denied`），所以产物只能放 `.review-tmp\build\`。
   想放回 `Builds\` 得先修 Windows 权限（需要一次完全权限批准）。

实际用的构建调用（异步，先返回 `buildId`，再轮询 `build.status`）：

```
unity_command build.run --target Android --outputPath .review-tmp/build/OpenSekaiAtlas-v1.1.3.apk --confirm true
```

结果：231 s，0 error / 6 warning（都是既有的：`LiveStage.shader:145` 的 `evaluateGlow` 未初始化变量 ×3、IL2CPP 提示 ×3）。
构建带 `+dirty` 是因为 `ProjectSettings/QualitySettings.asset` 有未提交改动（`enableLODCrossFade 1→0`）。
需要 dev/debuggable 包时给 `build.run` 传 `--options Development`（未实测是否能解锁 `run-as`）。

## 3. 已经验完的

- **16 KB 对齐（host 侧）**：`zipalign -c -P 16 -v 4 <apk>` → `Verification successful`，837 个条目全部 OK。
  设备是 4 KB 页，**运行时那一半还没验**，需要 16 KB 页设备。
- **装机与启动**：`install -r` Success；冷启动 `TotalTime 663 ms`；`logcat` 无 `Unity:E` / `AndroidRuntime:E`；进程存活。
- 曲库页面正常渲染（v1.1.3、FPS 59、曲包/游玩计数与装机前一致）。

## 4. 剩下 11 项：怎么验、能不能自动

| # | 项 | 断言方式 | 可行性 |
| --- | --- | --- | --- |
| 1 | 旋转锁 + 局内 BGM 音量（P2-C / P3-61） | 进一局后 logcat 有 `[OrientationLock] locked LandscapeLeft/Right`，退局有 `released`；`requestedOrientation` 应保持 `LANDSCAPE(0)` 或 `REVERSE_LANDSCAPE(8)`，不会出现 `LOCKED(14)`（原因见 [device-acceptance.md](device-acceptance.md) 附带观察第 1 条）。画面不随翻转需手持翻转确认（adb 改 `user_rotation` 对固定方向无效）。音量只能人耳 | 日志可自动；翻转与音量人工 |
| 2 | 双时钟 + 2DMV 同步 | 只能人耳+人眼（`screenrecord` 无音轨；`input tap` 抖动 10–50 ms） | 人工 |
| 3 | 完美模式连续重试（P2-A） | 进 Next SEKAI 谱后**不操作**，Miss 会触发自动 Retry；循环里采 `dumpsys meminfo` + `[LongFrame] gc=` / `[FrameWork]` 断言不单调增长 | 可自动（需进一局 Next SEKAI 谱） |
| 4 | 校准（含临界流速 10） | 设置持久化/门控可自动（读 `files` 下的设置文件、看日志）；校准手感人工 | 一半自动 |
| 5 | iOS 下载与音频会话 | 本机无 iOS 环境 | 人工（另找机器） |
| 6 | 跨平台出包 + 16 KB 页 | host 侧已验；运行时需 16 KB 页设备 | 部分完成 |
| 7 | 存储故障日志（P1-2 / P2-13） | 需 root 或注入写失败；**不要**靠写满 `/data` | 阻塞（缺手段） |
| 8 | 剪辑练习 | AI 点 UI + 截图/日志断言进入、重开 | 可自动 |
| 9 | 高刷降帧（P3-27） | 看 `[FrameWork] frames=` / `[LongFrame]`（`LiveTrace.WritePerformance`，默认开）；语义：3 s 空闲降到 60，>0.25 s 的长帧算活动 | 可自动 |
| 10 | 无视图舞台绘制顺序（P3-10） | 需 Frame Debugger / RenderDoc；正常设备流程走不到 `_views == null` | 人工/不可达 |
| 11 | Android `atime`（P3-24） | `stat -c '%x' /sdcard/Android/data/io.github.opensekai/cache/SonolusCovers/*.img` 前后对比；浏览服务器页触发 `MarkCoverUsed`（`File.SetLastAccessTimeUtc`） | 可自动 |

关键代码位置（读断言前先看）：

- `Assets/Game/Runtime/OpenSekai.Game/Live/Runtime/LiveOrientationLock.cs`：两端都用 `Screen.orientation` 固定当前一侧（Android 按 Unity 当前请求的 `0`/`8` 判断左右），退出时恢复 `AutoRotation`。不要绕过 Unity 直接调 `setRequestedOrientation`，Unity 自己的传感器监听会写回。
- `Assets/Game/Runtime/OpenSekai/App/Bootstrap/MenuIdleFramerate.cs`：`Update` 里 `delta > 0.25f` 也算用户活动（这就是 P3-27 的修复点）。
- `Assets/Game/Runtime/OpenSekai/App/Diagnostics/LongFrameLog.cs`：`[LongFrame]` / `[FrameWork]` 两种行，阈值 `min(25, max(10, 帧预算×1.35))`。
- `Assets/Game/Runtime/OpenSekai/Infrastructure/Sonolus/SonolusCoverCache.cs`：`LastUsedUtc` 取 `atime > mtime ? atime : mtime`；`Trim` 有 `_trimLock`。

## 5. 建议顺序

1. **atime**（不碰 UI，直接 stat 前后对比）。
2. **高刷降帧**（冷启动后立刻抓 `[FrameWork]`，再对比空闲 3 s 后）。
3. **进局**：旋转锁 → 完美模式重试。
4. **剪辑练习 / 校准持久化**（AI 点 UI）。
5. 其余人工，做完把 `files/logs/live-*.log` 收回来按 `LiveTrace` 类别定位。

## 6. 不要踩的坑

- 不要随手杀掉 **pid 63508** 的 Unity 编辑器（属于 fixer 会话）；要关先问人。
- 不要用 `unity test` / `test.run`：之前误触发整轮 Unity 测试，`Editor.log` 涨到 3.95 GB；跑测试用 `Tools/run-tests-in-editor.ps1`。
- `adb shell` 里的命令**不能再带 `adb` 前缀**（会自动进 shell，`adb logcat -c` 这类要放在宿主侧）。
- pwsh 里调 adb / git 用 `Start-Process -RedirectStandardOutput` 落到文件再读；直接管道捕获会 EPERM。
- git 走 `.review-tmp/g.ps1`（`pwsh -NoProfile -File .review-tmp/g.ps1 <args>`）。
- `Builds\` 不能建子目录。
- 复核链路已闭环：6 轮 review + 4 轮修复验收都在 `docs/plans/review-2026-12-06/`，本次验收对象固定是 `8fe9c88f`，不需要再翻 review 文档找结论。

## 7. 现成命令片段

```powershell
$adb = "C:\Program Files\Unity\Hub\Editor\6000.6.7f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe"
$d = "FENRBAYH796XQCB6"

# 启动并抓日志
& $adb -s $d shell am start -W -n io.github.opensekai/com.opensekai.CustomUnityPlayerActivity
& $adb -s $d logcat -d -t 2000 > logcat.txt        # 找 [LongFrame] / [FrameWork] / [AudioOut]

# 封面缓存 atime（前后各跑一次）
& $adb -s $d shell stat -c '%x | %y | %n' /sdcard/Android/data/io.github.opensekai/cache/SonolusCovers/u058cc7913cde8512.img

# 当前窗口方向
& $adb -s $d shell dumpsys window windows | Select-String "screenOrientation|mCurrentRotation"

# 内存（重试循环用）
& $adb -s $d shell dumpsys meminfo io.github.opensekai
```
