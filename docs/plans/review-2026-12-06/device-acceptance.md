# 真机验收记录（2026-12-07）

> 验收对象：提交 `8fe9c88f` 构建的 `.review-tmp/build/OpenSekaiAtlas-v1.1.3.apk`（`versionCode=98` / `versionName=1.1.3`，SHA-256 `6331A76846CB8AE38CF2E462E878D5693F663FD70469A1DA910444DC7667E8DD`）。
> 设备：`FENRBAYH796XQCB6`（`22041216C` / `xaga`，Android 14 / SDK 34，MIUI V816，120 Hz，4 KB 页）。
> 证据截图与原始 `stat` 文件保存在 `.review-tmp/device-accept/`（未跟踪）。

## 总结

11 项待真机条目中，**可自动化部分已全部执行完毕**：

- **通过（4 项）**：#3 完美模式连续重试、#8 剪辑练习、#9 高刷降帧、#11 Android `atime`（附带 1 条亚微秒截断观察）
- **部分通过（2 项）**：#4 校准（临界流速 10 与持久化通过，手感待人工）、#6 跨平台出包 + 16 KB 页（host 侧对齐通过，运行时需 16 KB 页设备）
- **异常/未达预期（1 项）**：#1 旋转锁（实测 `requestedOrientation` 始终为 `SCREEN_ORIENTATION_LANDSCAPE` 而非 `SCREEN_ORIENTATION_LOCKED`，详见下文；局内 BGM 音量待人工）。原因已查明并修复，复查见「附带观察」第 1 条，翻转手感待人工
- **待人工 / 环境阻塞（4 项）**：#2 双时钟 + 2DMV 同步、#5 iOS 下载与音频会话、#7 存储故障日志、#10 无视图舞台绘制顺序

## 逐项结果与证据

| # | 条目 | 结论 | 实测证据 |
| --- | --- | --- | --- |
| 1 | 旋转锁 + 局内 BGM 音量（P2-C / P3-61） | 旋转锁未达预期；音量待人工 | APK 清单 `android:screenOrientation=11`（`USER_LANDSCAPE`），设置「游玩期间关闭自动旋转」为开启（`10-settings-graphics.png`）。但冷启动菜单态、Core 局内（`Aegisfortia`）及 Next SEKAI 局内（`GOODTEK`）下 `dumpsys activity activities` 均显示 `mOriginScreenOrientation=SCREEN_ORIENTATION_USER_LANDSCAPE`、`mOriginRequestOrientation=SCREEN_ORIENTATION_LANDSCAPE`、`overrideOrientation=SCREEN_ORIENTATION_LANDSCAPE`、`requestedOrientation=SCREEN_ORIENTATION_LANDSCAPE`，从未变为 `SCREEN_ORIENTATION_LOCKED`（14），logcat 无异常。强置 `accelerometer_rotation=0; user_rotation=3` 时 `mCurrentRotation` 维持 `ROTATION_90` 未翻转，但因菜单态本身已是 `SCREEN_ORIENTATION_LANDSCAPE`，无法证明 `LiveOrientationLock` 生效（疑似被 Unity 6 运行时或 MIUI 覆盖为单向横屏）。 |
| 2 | 双时钟 + 2DMV 同步 | 待人工 | `screenrecord` 无音轨、`input tap` 存在 10–50 ms 抖动，需人耳 + 人眼在真机实测。 |
| 3 | 完美模式连续重试（P2-A） | **通过** | 在 Next SEKAI 谱面 `GOODTEK`（APPEND 32）开启「完美」模式不操作，连续自动重试 10+ 次，36 s 内采样 6 次 `dumpsys meminfo`：`Native Heap` `41153 → 40393 KB`、`Dalvik Heap` `2704 → 6540 KB`（平稳）、`EGL mtrack` 恒定 `20792 KB`、`GL mtrack` 恒定 `317444 KB`、`TOTAL PSS` `1440610 → 1448264 KB`。重试帧 `[LongFrame]` 稳定在 `71.9–73.0 ms`（`logic.new=1.61–3.30`, `logic.bind=6.63–6.98`, `logic.reset=2.26–2.31`），无 `gc=` 标记；`[FrameWork]` `579–583` 帧/5 s（常规帧 120–121 FPS）；无 `Unity:E` / `AndroidRuntime:E`。测试后已退出并删除临时下载的 `GOODTEK`，曲库还原为 29 首。 |
| 4 | 校准（含临界流速 10） | 持久化与临界流速通过；手感待人工 | 打开「设置 → 判定 → 通过预览进行详细设置」，调至临界流速 `10.00`、判定延迟 `+1 ms`，轨道点击无异常；点「确定」后 `LiveSettingData.json` 立即落盘（`1601 → 1693 B`，mtime 更新），重开预览准确回显 `10.00` / `+1 ms`（`13-calibration-speed10.png`、`14-calibration-persisted.png`）；测试后已还原为 `10.60` / `0 ms`。 |
| 5 | iOS 下载与音频会话 | 待人工（无环境） | 本机无 iOS 构建与真机环境。 |
| 6 | 跨平台出包 + 16 KB 页 | 部分完成 | host 侧 `zipalign -c -P 16 -v 4` 837/837 条目全部 OK；本机 `PAGE_SIZE=4096`，运行时加载需 16 KB 页设备。 |
| 7 | 存储故障日志（P1-2 / P2-13） | 阻塞 | 非 debuggable 且无 root / 写失败注入手段（不靠写满 `/data`）。 |
| 8 | 剪辑练习 | **通过** | 进入「更多 → 剪辑」，对 `ULTIM@TE☆BE∀M!!`（`0:00–0:04.134`，`0.5x → 0.7x → 0.85x → 0.95x → 1x`）点「开始练习」正常进入 `0.5x` 演奏（`FPS 119`，`Tick 3638`）；暂停双击「重试」正常回到倒计时 1、`Tick 0`、`LIFE 1000`、`0.5x`（`FPS 120`）；退出无 `Unity:W`/`Unity:E`/`AndroidRuntime:E`（`19`–`22` 截图）。 |
| 9 | 高刷降帧（P3-27） | **通过** | 菜单页持续活动 5 s（每秒轻触）：`[FrameWork] frames=597`（5.006 s ≈ **119.3 FPS**）；静置后过渡窗口 `frames=431`（约 3 s 降帧），随后稳定 `frames=303`（5.016 s ≈ **60.4 FPS**）。另在冷启动进入服务器页出现 `895.2 ms` 长帧（`> 0.25 s`）后，后续窗口仍保持 `frames=472`（未立即降帧），验证了长帧计入活动的修复点。 |
| 10 | 无视图舞台绘制顺序（P3-10） | 不可达 / 需人工工具 | 正常设备流程无法走到 `_views == null`，需 Frame Debugger / RenderDoc。 |
| 11 | Android `atime`（P3-24） | **通过**（见下方备注） | 冷启动清空内存缓存后进入 UntitledCharts 命中磁盘缓存，`stat -c '%x \| %y \| %n'` 实测 3 个命中封面（`media-2df52ccb...`、`media-5f1c4421...`、`media-92b4583a...`）的 `atime` 从 `01:52:35.701935877` 推进至 `01:54:25.782852000`，`mtime` 保持 `01:52:35.705935...` 不变。底层 f2fs 虽带 `noatime` 挂载，显式 `File.SetLastAccessTimeUtc` 仍可更新 `atime`。 |

## 附带观察

1. **#1 旋转锁（2026-12-07 复查，已修复）**：不是 MIUI 覆写，也不是 Unity 写死单向横屏。HyperOS 的 `mOriginRequestOrientation` 是应用自己传入的值，菜单态下已是 `LANDSCAPE`，系统日志为 `WindowManager: request=SCREEN_ORIENTATION_LANDSCAPE`。Unity 6 在两侧横屏自动旋转下自带传感器监听（`classes.jar` 的 `UnityPlayer.startOrientationListener` 与 `OrientationLockListener`，`libunity.so` 经 JNI 调 `setRequestedOrientation`），自己在 `LANDSCAPE(0)` 与 `REVERSE_LANDSCAPE(8)` 之间切换，所以菜单内双横屏翻转正常。`LiveOrientationLock` 绕过 Unity 直接写 `LOCKED(14)`，Unity 下次请求方向时会写回，倾斜手机时也会照常请求另一侧。
   - 修复：锁定改走 `Screen.orientation`。开局按 Unity 当前的请求（`0` 为 `LandscapeLeft`，`8` 为 `LandscapeRight`）固定在当前一侧，退局恢复 `AutoRotation`，并写 `[OrientationLock] locked …` / `released` 日志。iOS 分支原先退局写回进局前读到的 `Screen.orientation`，在手机上读到的是当前一侧，会把屏幕永久固定在那一侧，已一并改为恢复 `AutoRotation`。
   - 真机复查（同一台 `22041216C`，HyperOS 2.0）：Core 局内（`Aegisfortia`，自动演奏）日志为 `locked LandscapeLeft`，退局为 `released`，`requestedOrientation` 前后均为 `LANDSCAPE`，符合预期。验收不应再以 `dumpsys` 出现 `LOCKED(14)` 为准。
   - 待人工：adb 无法伪造 Unity 监听的加速度计，「局内把手机翻到另一侧，画面不翻；退局后翻转，画面跟随」需手持确认。
2. **#11 `atime` 微秒截断（低优先级）**：Mono/IL2CPP 的 `File.SetLastAccessTimeUtc` 底层调用微秒精度的 `utimes()`，首次命中时会把原 `mtime` 的亚微秒尾数（如 `.705935877`）截断为 `.705935000`，导致 `FileInfo.LastWriteTimeUtc.Ticks` 变化 8 ticks 并触发这批封面在首次复用时重生成一次缩略图；之后因已微秒对齐，不会再反复触发。
