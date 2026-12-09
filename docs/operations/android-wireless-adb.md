# 无线 adb

> 目的：不插数据线也能用 adb 调试和采集，`Tools/` 下的 Android 脚本用法和 USB 一样。
> 适用读者：开发者、真机测试人员。
> 前置条件：手机已打开开发者选项和 USB 调试；读过 [Android 构建](android-build.md) 的工具链一节。
> 最后更新：2026-11-30

## 概述

无线 adb 只是换了一种连接方式。连上之后，手机在 `adb devices` 里显示为 `IP:端口`，或者 `adb-<序列号>-xxxxxx._adb-tls-connect._tcp` 这样的 mDNS 名字，`adb -s <序列号>` 的用法和 USB 完全相同。适合拔掉数据线测功耗、排除数据线对触摸和发热的影响，或者手机离电脑较远的场景。

| 方式 | 条件 | 特点 |
| --- | --- | --- |
| 从 USB 切换（默认） | 先插线，USB 调试已授权 | 不需要配对码，沿用 USB 的授权；手机重启后失效 |
| 配对（`-Pair`） | Android 11 及以上，打开「无线调试」 | 全程不插线；连接端口每次开关无线调试都会变 |

两种方式都要求手机和电脑在同一个局域网，并且路由器没有开启客户端隔离（AP 隔离）。

## 连接

以下命令都在仓库根目录用 PowerShell 7 运行。脚本连上后打印手机的序列号，同时把它输出到管道，可以写成 `$serial = ./Tools/connect-android-wifi.ps1`。

### 从 USB 切换

```powershell
pwsh -NoProfile -File Tools/connect-android-wifi.ps1
```

脚本找到唯一一台 USB 设备（有多台时用 `-Device` 指定），读出它 `wlan` 网卡的 IPv4 地址，执行 `adb tcpip 5555` 后再 `adb connect`，等到状态变为 `device`。看到连接成功的提示后就可以拔线。手机开热点给电脑上网等情况下读不到 `wlan` 地址，用 `-Address` 指定手机的 IP；端口可以用 `-Port` 改。

手机重启之前，这个端口一直在局域网上监听。别的电脑连进来仍要在手机上授权，但用完最好关掉，见[断开](#断开)。

### 配对（Android 11 及以上）

1. 开发者选项 → 无线调试 → 打开 → 使用配对码配对设备。
2. 把对话框里的「IP 地址和端口」填给 `-Pair`，再按提示输入六位配对码。配对码有时效，输入前不要关掉手机上的对话框。

```powershell
pwsh -NoProfile -File Tools/connect-android-wifi.ps1 -Pair 192.168.31.120:41235
```

配对成功后，adb 通过 mDNS 发现手机就会自动连接。等不到自动连接时，脚本从 `adb mdns services` 里找到手机公布的连接地址再连。这一步也失败时，用「无线调试」主界面显示的 IP 地址和端口手动连接（这个端口和配对端口不同）：

```powershell
pwsh -NoProfile -File Tools/connect-android-wifi.ps1 -Connect 192.168.31.120:39819
```

配对一次即可，配对记录保存在手机的「已配对的设备」里。之后再打开无线调试，直接用 `-Connect` 或等 adb 自动发现。

### 断线后重连

切换 Wi-Fi、网络休眠或路由器重新分配地址后，设备会变成 `offline` 或从列表里消失。地址没变就用 `-Connect <IP:端口>` 重连；地址变了，就重新从 USB 切换，或者在手机上看新地址。

如果手机固定了局域网 IP 并长期监听 `5555` 端口（例如通过 KernelSU 模块在开机后自动开启无线 adb），可以把目标地址写进环境变量 `OPENSEKAI_ANDROID_TARGET` 或本地忽略文件 `Tools/.android-wifi-target`（例如 `192.168.31.120:5555`）。之后直接运行 `Tools/read-android-logs.ps1` 等依赖 `AndroidAdb.psm1` 的测试或采集脚本时，若当前没有可用设备（或显式指定的 `IP:端口` 处于断开/`offline` 状态），`Select-AdbDevice` 会自动清理 `offline` 并尝试重连。

### 开机自启无线 adb（KernelSU 模块）

已获取 Root（KernelSU）的测试机可以刷入本地模块包 `Tools/ksu-auto-wifi-adb.zip`（因内含本机 `adbkey.pub`，随 `*.zip` 规则被 `.gitignore` 忽略，仅保留在本地）：

1. 在手机端 **KernelSU 管理器 → 模块** 中安装 `Tools/ksu-auto-wifi-adb.zip` 并重启。
2. 模块安装时会把本机 `adbkey.pub` 预置到 `/data/misc/adb/adb_keys`（免弹窗授权），并生成 `/data/adb/auto-wifi-adb.conf`（模板见包内 `auto-wifi-adb.conf.example`）。
3. 在手机上编辑 `/data/adb/auto-wifi-adb.conf`，每行填一个允许自动开启无线 adb 的 Wi-Fi SSID（精确匹配、区分大小写，`#` 开头为注释）。
4. 后台 `service.sh` 每 15 秒检查一次当前连接的 Wi-Fi SSID：命中白名单时自动开启 `5555` 端口并打开调试开关，断开或切到其他网络时自动关闭 `5555` 端口。
5. 需要设为默认无线目标时，将 `<手机IP>:5555` 写入 `Tools/.android-wifi-target` 或环境变量 `OPENSEKAI_ANDROID_TARGET`；多台手机同时在线时通过 `-Device` 或 `$env:ANDROID_SERIAL` 指定。

## 用无线连接跑现有脚本

[read-android-logs.ps1](../../Tools/read-android-logs.ps1)、[push-device-test-chart.ps1](../../Tools/push-device-test-chart.ps1)、[measure-android-fps.ps1](../../Tools/measure-android-fps.ps1) 和连接脚本都通过 [AndroidAdb.psm1](../../Tools/lib/AndroidAdb.psm1) 选择设备，规则依次是：

1. `-Device <序列号>`。
2. 环境变量 `ANDROID_SERIAL`。adb 本身也认这个变量，所以手动输入的 `adb` 命令同样只发给这台手机。
3. 只有一台可用设备时选它。

同一台手机同时插着线又连着无线时，`adb devices` 里会有两条记录。脚本按 `ro.serialno` 把它们认作同一台，优先用无线那条，中途拔线不会打断采集。连着多台手机时必须指定。

```powershell
$env:ANDROID_SERIAL = '192.168.31.120:5555'
./Tools/read-android-logs.ps1 -Duration 60 -Scenario '无线采集' -IncludeTrace
```

`read-android-logs.ps1` 在 `report.json` 的 `device.transport` 里记录 `usb` 或 `wifi`，`summary.md` 的设备一行也会写出连接方式。

## 只用一份 adb

本机的 adb 服务端只有一个，监听 5037 端口，所有 `adb.exe` 都连它。协议版本相同的几份 adb（`adb version` 第一行 `1.0.41` 里的 41）可以共用同一个服务端：本机 Unity 自带的 37.0.1 和 PATH 上的 36.0.1 都是 41，互相调用时服务端不会重启，无线连接也不断。协议版本不同时，后运行的那份会杀掉服务端再重启一个，stderr 里出现 `adb server version (40) doesn't match this client (41); killing...`。USB 设备会自动重新出现，无线连接不会，表现就是无线 adb「时不时掉线」。手机助手、模拟器一类软件常自带旧版 adb，后台还会定期调用它，是这类掉线的常见来源。

脚本按 `-Adb`、`$env:ADB`、Unity 编辑器自带（按 `ProjectSettings/ProjectVersion.txt` 的版本）、`ANDROID_HOME`、`ANDROID_SDK_ROOT`、PATH 的顺序找 adb。选中的设备走无线、而 PATH 上的 `adb` 协议版本不同时，脚本会给出警告；发现服务端被别的版本重启过，也会警告。这时让脚本和手动输入的命令用同一份：

```powershell
# 让脚本也用 PATH 上那份 adb，可以写进 PowerShell 的 $PROFILE
$env:ADB = (Get-Command adb -CommandType Application).Source
```

也可以把 Unity 自带的 `platform-tools` 目录放到 PATH 最前面。编辑器里的 Build And Run 用的是 Unity 自带那份。

## 测量时的注意事项

- **功耗**：开着无线调试时 Wi-Fi 保持活跃，每次 `adb shell` 往返都会唤醒射频，这部分功耗会算进读数。把采样循环放到手机上运行，结果写到 `/data/local/tmp`，测完再取回。采样期间不要开 logcat 流。节点路径因机型而异，见[真机性能](android-performance.md)的功耗一节。

  ```powershell
  # 后台采样 150 次（约 100 秒）。adb 命令立即返回，采样期间不需要保持连接
  # 测试机读电池节点需要 root；有权限的机型去掉外层 su -c "…"，\$ 写成 $
  adb shell 'su -c "nohup sh -c ''for i in \$(seq 150); do cat /sys/class/power_supply/battery/current_now; sleep 0.65; done > /data/local/tmp/power.txt'' >/dev/null 2>&1 &"'
  adb pull /data/local/tmp/power.txt TestResults/power.txt
  ```

- **对比**：USB 和无线两种方式测出的功耗不能直接比较，记录数据时写明连接方式。
- **帧时间**：SurfaceFlinger 的时间戳由手机记录，连接方式不影响数值。但电脑端每隔几百毫秒发一次 adb 命令来轮询，在 Wi-Fi 下往返抖动更大，可能漏读环形缓冲。连续采样要把循环放在一条 `adb shell` 里，在手机上跑：先对游戏图层采一次 `dumpsys SurfaceFlinger --latency '<图层名>'`，接着 `input tap`，再重复若干次 `sleep 0.26; dumpsys SurfaceFlinger --latency '<图层名>'`，整段输出取回电脑后再解析。图层名用 `dumpsys SurfaceFlinger --list` 查，取 `SurfaceView[io.github.opensekai/…](BLAST)#…` 那一行。
- **装包和推文件**：走 Wi-Fi 比 USB 慢。安装 APK 尽量在切换前用 USB 完成。
- **长时间录制**：屏幕熄灭或 Wi-Fi 省电可能让连接断开，录制时保持屏幕点亮。`read-android-logs.ps1` 断开时保留已采集的部分，报告标为 `incomplete`，并给出重连命令。

## 断开

```powershell
pwsh -NoProfile -File Tools/connect-android-wifi.ps1 -Disconnect                 # 断开全部无线连接
pwsh -NoProfile -File Tools/connect-android-wifi.ps1 -Disconnect -CloseTcpPort   # 同时让手机关闭 5555 端口，回到仅 USB
```

`-Device` 可以只断开其中一条。配对方式的连接要在手机上关闭「无线调试」：adb 的 mDNS 自动连接开着时，只断开、不关无线调试，adb 可能马上又连上。

## 常见问题

- **频繁掉线、变成 `offline`**：先确认是否有协议版本不同的 adb 重启了服务端（见[只用一份 adb](#只用一份-adb)），其次是 Wi-Fi 切换或休眠。用 `-Connect` 重连。
- **`failed to connect` 或连接超时**：手机和电脑不在同一网段，或者路由器开了 AP 隔离，校园网和公司网很常见。可以改用手机热点或电脑热点。
- **`unauthorized`**：在手机上允许调试。从 USB 切换沿用 USB 已授权的密钥，一般不会出现。
- **配对成功但连不上**：Windows 防火墙可能拦截 mDNS（UDP 5353）。`adb mdns check` 可以确认 adb 的 mDNS 是否可用；不可用时用 `-Connect` 手动连接。
- **小米 / HyperOS 的 `input tap` 报 `INJECT_EVENTS`**：和 USB 一样，需要打开「USB 调试（安全设置）」，见 [Android 真机门禁与测试设备](android-device-gate.md#测试设备)。
- **手动命令报 `more than one device/emulator`**：只有脚本会把同一台手机的两条记录合并。手动输入的 `adb` 命令要设 `$env:ANDROID_SERIAL` 或加 `-s`。

## 相关文档

- [Android 构建](android-build.md)
- [Android 日志采集](android-logs.md)
- [真机性能](android-performance.md)
- [故障排查](troubleshooting.md)
