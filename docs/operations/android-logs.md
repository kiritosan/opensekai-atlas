# Android 日志采集

游戏内打开「设置」的「日志」标签页，可分别查看两类日志的占用空间、调整保留量或清空。系统日志默认保留最近 2000 行，保存在 `persistentDataPath/logs/system.log`，多行消息和异常堆栈按实际行数计算。游玩测试日志默认保留最近 10 局，测试模式开启后，每次开局及重试创建新的 `live-*.log`；暂停和恢复属于同一局，该局的 `latency-*.tsv` 采样随追踪文件一起清理。旧版文件缺少局标识，每个旧文件按一局计入。同一页右侧按局列出游玩日志，显示歌曲名和开局时间；旧版日志没有记录歌曲名，显示「未记录歌曲」。「导出系统日志」和每局的「导出」会把文件打成 zip（`OpenSekai-system-log-<时间>.zip`、`OpenSekai-play-log-<开局时间>.zip`，后者包含该局的 `live-*.log` 和全部 `latency-*.tsv`），再交给系统的保存对话框，不需要连接电脑。上述设置只管理游戏自身保存的文件。Android 的 Logcat 和 Unity 的 Editor.log、Player.log 由平台管理。

在仓库根目录用 PowerShell 7 运行。用 USB 连接手机，开启 USB 调试并授权；也可以走[无线 adb](android-wireless-adb.md)，用法不变。若手机已通过 KernelSU 模块等方式常驻监听无线 adb（如 `5555` 端口），并在环境变量 `OPENSEKAI_ANDROID_TARGET` 或本地忽略文件 `Tools/.android-wifi-target` 中写好了目标 `IP:端口`，直接运行 `Tools/read-android-logs.ps1` 即可自动连接（`offline` 时自动清理并重连），无需先手动 `adb connect`。工具优先使用 Unity 自带的 ADB，也可以用 `-Adb` 或 `$env:ADB` 指定路径。多台设备连接时，用 `-Device` 或 `$env:ANDROID_SERIAL` 指定序列号；同一台手机同时插线又连着无线时，工具选无线那条。

```powershell
# 看到 Recording 提示后，在手机上复现
./Tools/read-android-logs.ps1 -Duration 60 -Scenario '长条换手漏判' -IncludeTrace

# 闪退之后立即抓取缓冲区
./Tools/read-android-logs.ps1 -Snapshot
```

判定问题先在游戏设置里开启追踪并选中相关类别。限时录制结束后，`-IncludeTrace` 会拉取新增或增长的文件，并标出采样范围内的行号。快照加上 `-IncludeTrace` 时会拉取最近创建的整份追踪文件。测性能时，在游戏设置里打开「性能 HUD」，并在录制期间游玩。

要单独看长条状态，先在游戏里启用「Hold」追踪，然后运行：

```powershell
./Tools/read-android-logs.ps1 -Duration 60 -IncludeTrace -HoldTransitions
./Tools/read-android-logs.ps1 -Duration 60 -IncludeTrace -BarTime 12.345
```

`hold-transitions.json` 只保留 `barExcute` 中前后状态不同的记录，包括谱面头时间、发生时的音乐时间、前后状态和原始行号。`-BarTime` 按日志中的谱面头时间（秒）筛选，同一时刻起头的多条长条均会匹配。Logcat 和 LiveTrace 可能记录同一个事件，以各自的来源和行号保留。这个筛选只涵盖日志中已经记录的状态变化。排查换手和回按时，可同时查看原始的 `Hold`、`Resident` 和 `Release` 记录。

`live-*.log` 的第一行写着生成它的构建：`commit=<短哈希>[+dirty] built=<UTC 时间>`（`BuildStampBuildStep` 在每次打包前写入，`editor` 表示没有打包信息）。第二行是 `# song=<歌曲名>`，日志页的列表读取这一行；没有歌曲名时不写。分析前先确认这个提交与仓库里要对照的代码一致；不一致时，日志反映的是另一份代码。

开启「判定结果」（`Judge`）追踪后，长条内部点（`LongHoldCombo`）的每次变化都有一行。`pointDue` 表示到达谱面时刻，`by=` 是推进它的方法。`pointHit` 和 `pointMiss` 记录正常结算，`pointTailHit` 表示因关联尾键收到输入而判 `Perfect`，`pointTerminateHit` 和 `pointTerminateMiss` 记录收尾结算。每行带 `now`、`dueAt` 和所属长条的状态、是否有手指、当前判定车道。内部点在 ±83.3 ms 内记录父条处于按住或 `Last` 的接触，`inPlay` 表示是否已有记录。排查超窗 Miss 时对照整个接触窗内的条身状态。

每次运行会在 `TestResults/android-logs/` 下创建子目录，并输出 `summary.md` 的路径。先读摘要，再按行号查看 `logcat.log` 或 `live-*.log`。用 `report.json` 查看全部错误组、每次出现的位置、设备和版本、采集状态、追踪类别计数以及各性能窗口的数据。

Logcat 按标签采集 Unity 和 Android 崩溃信息。快照可能包含历史记录，同一台设备上的其他应用也可能产生这些标签。先核对时间、进程 ID 和崩溃记录中的包名，再归因到 OpenSekai。工具不清空设备的日志缓冲区。断连时会保留已采集的日志，并在报告中标注采集未完成。没有样本时，先核对采集范围和游戏内的开关。

## 长帧日志

「帧耗时日志」开关打开时（默认开启，不受测试模式控制），每个超过自适应阈值（按当前刷新率帧预算的 1.35 倍，下限 10 ms、上限 25 ms）的帧在 Logcat 里有一行 `[LongFrame]`（含 GPU/RT/Main/Wait 帧计时与各阶段 Span），在菜单里也写；局内还会写进该局的 `live-*.log`。正式包同样可用，不需要开发版。

```text
[LongFrame] ms=101.9 gc=1 | update=90.4 preLate=7.0 canvases=1.3 render=1.7 | dan.songs=52.9 present:DanScreen=74.0
```

- `ms` 是这一帧的总长。`glyphs=+N` 表示这一帧里页面字库多了 N 个字符，也就是当场补了字。`gc=N` 是这一帧里发生的垃圾回收次数。
- 第一段是引擎各阶段的耗时，只列不短于 1 ms 的：`update` 是脚本的 Update 和协程，`lateUpdate` 是脚本的 LateUpdate（滚动列表在这里强制重建刚激活的画布），`canvases` 是界面布局和网格重建，`render` 是提交渲染，`afterRender` 到下一帧开始为止。
- 第二段是代码自己报的片段，同名的累加，可以嵌套，所以相加可能超过 `ms`。`页面:stepN` 是该页面分步构建的第 N 步，`present:页面` 是呈现它的那次调用。`camera:相机名` 是这台相机在 `render` 里的渲染时间，由长帧日志自己计时，用来看出 `render` 里的停顿落在哪台相机上。`demo.*` 是资源包演示开局的各步：`demo.boot` 建开局数据，`demo.background`、`demo.setup`、`demo.load`、`demo.start` 是演示控制器的几步（`demo.start` 里建判定逻辑和音符池的部分另记为 `demo.logic`），`demo.effects` 是预建特效池的一个切片。

要给一段代码加片段，用 `using (FrameSpans.Measure("名字")) { ... }`，只能在主线程用。「帧耗时日志」关闭时不计时。

另外每 5 秒写一行 `[FrameWork]`，是这 5 秒里普通帧（不含已经单独写过的长帧）各阶段的平均耗时，精确到 0.01 ms。它看的是长帧看不出的常驻开销，例如隐藏着的页面每帧还在跑的脚本：

```text
[FrameWork] frames=530 | update=0.46 lateUpdate=0.09 canvases=4.64 afterCanvases=0.84 render=2.82 afterRender=0.30
```

`frames` 是窗口里的普通帧数，120 Hz 下 5 秒满帧是 600。各阶段相加约等于帧间隔，等下一帧的时间也算在某个阶段里，所以要比同一阶段改前改后的差，不要把总和当成纯工作量。`canvases` 尤其如此：实测里只要画布上有一处在动，画面重的一页 `canvases` 就比画面轻的一页多 1 ms 以上，看起来含有等待渲染的时间（见[界面性能交接](ui-performance-handoff.md#首页静止时的画布开销)）。判断一项改动有没有用，先看 `frames` 有没有回到 600。

复测时用同一台设备、同一谱面和相同设置。比较 FPS、最慢帧和各窗口 P95。单个窗口的 P95 和整局 P95 是不同的统计量。
