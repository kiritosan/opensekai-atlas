# 从服务器游玩和下载谱面

从首页进入「服务器」，点击「添加服务器」，输入网址即可，不用选类型：Sonolus 链接（分享链接、`sonolus://`）直接按 Sonolus 服务器添加；opensekai.com 按网站添加；其他地址先向它请求 Sonolus 服务器信息，能读到就是 Sonolus 服务器，读到的不是 Sonolus 数据就按网站添加。连不上时只报错，不猜类型。只有「不是 Sonolus 数据」或 404 / 405 / 410 才算网站；其它错误（包括被防火墙或人机验证页挡住的 403、503）一律当作连不上，这类网站目前加不进来，要等能正常访问时再添加。列表初始为空，由玩家添加站点。要改名或换地址，点服务器卡的 ⋯ →「编辑」，会打开同一张卡片并填好现有名称和地址；地址没改只保存名称，改了就按上面的规则重新识别类型。

## Sonolus 服务器

1. 输入服务器地址或粘贴 Sonolus 谱面分享链接。打开服务器后，可从栏目选谱、按关键词搜索，或使用服务器提供的高级筛选。提交过的高级筛选会按服务器记住，重启后可继续使用。
   在首页、段位页或服务器页时，复制一条谱面链接再切回游戏，会弹出「检测到谱面链接」，点「打开谱面」直接进入它的详情页，返回会回到原来的页面。也可以在服务器列表右上角点「粘贴谱面链接」，把链接粘贴进去后点「打开谱面」。
2. 打开谱面详情，可试听、浏览简介、评论或排行榜。试听只播放服务器提供的试听片段；只有完整音乐的谱面显示「无试听」，不会为试听下载整首歌。支持的谱面可直接游玩，也可先下载到曲库供离线使用。
3. 从详情页直接开局，结算后可返回同一详情页。已下载的谱面使用本地文件。未下载的谱面暂存在当前进程的内存中，重启后需重新获取。
4. 游玩后返回详情并点「下载」。相同资源仍在缓存时，游戏直接保存到曲库。安装成功后会释放该谱面的临时缓存。
5. 谱面首页最上面是公告横条，点开是公告页：服务器简介和服务器发的公告。横条显示服务器简介的前两行。为了少向服务器发请求，简介和服务器设置的选项是添加服务器时读到并存下的，之后不再自动更新；想看服务器新改的简介或选项，删掉服务器再添加一次。公告里的网址列在正文下面，点开会先单独显示要去的网站，再显示地址，可以复制，或者在浏览器里打开。
6. 顶栏的「服务器设置」是服务器自己提供的选项（比如关卡背景、是否显示剧透谱面），每个服务器不一样，有的服务器没有。保存后只对这个服务器生效，当前页面会重新加载；没改就保存不会重新加载。设置出了问题、设置卡打不开时，可以在服务器列表里点服务器卡的 ⋯ →「编辑」→「清除服务器设置」恢复默认。

服务器由第三方运营。同一个服务器在第 5 个不同的日子打开时，底部会提示一次（「这已经是你第 5 天访问这个服务器了……」）可以点开首页顶部的公告，看看怎样支持他们。每个服务器只提示这一次，不带链接；不想看到可以在设置「画面 → 系统」里关掉「服务器支持提示」。

要游玩 Next SEKAI 谱面，在「添加服务器」中输入 `https://coconut.sonolus.com/next-sekai`。其他使用 Next SEKAI 引擎（引擎名 `next-sekai`）的 Sonolus 服务器也可以添加，规则相同。点「游玩」或「下载」后，游戏先检查谱面，再读取音乐。通过兼容性检查的动态舞台或非零音符高度谱面，默认交给 Next SEKAI 引擎。详情页会说明不兼容谱面的拒绝原因。Next SEKAI 引擎支持手动、自动、练习（整首或选定区间）、段位、无变速、死亡和完美模式。成绩的记录和 Ranked 资格沿用下文的规则。

共用加载器的功能范围见 [NextRUSH+ 兼容清单](../architecture/next-rush-compatibility.md)。服务器浏览、缓存和安装机制见 [服务器页面](../architecture/server-screen.md)。

## opensekai.com

添加 `https://opensekai.com/next/`（或 `opensekai.com`）后，它和其它网站一样在内置浏览器里打开，下载和导入见下节。游戏不调用它的接口。之前的游戏内谱面广场因给网站带来过多流量已移除，见 [服务器页面](../architecture/server-screen.md#opensekaicom)。

## Android 网页服务器

点网页服务器后，在内置浏览器中打开它的地址；顶栏的返回按钮先退网页历史，到第一页时回到游戏，系统返回键 / 手势相同，右侧有刷新和关闭。用户自行搜索、登录、完成网站人机验证并点击下载，Android 端由系统 WebView 的 `DownloadListener` 将 HTTPS 下载交给 `DownloadManager`，iOS 端由原生 `WKWebView` 的 `WKNavigationDelegate` 拦截下载并转为 `WKDownload`（`WKDownloadDelegate`）写入应用 `Documents/Downloads/` 目录。返回游戏后自动解压、验证并刷新曲库，无需再次选择文件。

## Ranked 与 Ranking Score

sonolus.sbuga.com 和 sonolus.sekai.best 的全部谱面、opensekai.com 标为「上架」的谱面、UntitledCharts 的 Staff Pick 与 Spotlight，以及玩家在项目仓库申请并获收录的谱面（见 [CONTRIBUTING.md](../../CONTRIBUTING.md#申请-ranked)）均可获得 Ranked。**只有在游戏内「服务器」里下载的谱面才能检查 Ranked 状态**：从文件导入（包括在手机浏览器下载后再导入）的曲包没有来源记录，一律按 Unranked 计。社区收录名单随版本发布，只对申请时的谱面文件和等级有效，发布方替换谱面或改动等级后自动失效。Sbuga 和 sekai.best 的下载与临时游玩直接按来源确认资格。两站都提供世界计划（Project SEKAI）的官方谱面，同一首歌同一难度在两站算作一张谱面：Best 30 只取其中最高的一局，曲库里两份曲包显示同一份最佳成绩和游玩次数。旧下载优先使用本地安装记录核对谱面内容和发布等级。Android 浏览器读取当前详情页已经显示的分区和等级，并把它们按谱面 ID 交给对应的下载任务。opensekai.com 的新站（`https://opensekai.com/next/`）是单页应用，换谱面时不重新加载网页，所以改在点下载的那一刻读取，只认页面地址里的谱面 ID 与详情块、在线预览链接一致时显示的分区和等级。旧站的 `/chart?id=` 链接和新站的 `/next/chart?id=` 链接对应同一个谱面 ID。UntitledCharts 使用单谱详情中的 Staff Pick（奖杯）或 Spotlight（奖章）标签。Next SEKAI 官方服的谱面不会自动成为 Ranked：它的发布状态要翻搜索结果才查得到，游戏不去查；以前按 Ranked 记下的成绩保留。直接游玩与下载使用同一规则，先前下载的谱面可在曲库中点「检查」。

曲库的 RANKED 标签和「谱面详情」来源链接下方的横幅显示该曲包的状态。有来源链接且状态未知的谱面显示「检查」。下载时若无法解析 Ranked 元数据，曲包导入后记为 Unranked。手动核验遇到无法解析的响应时也记为 Unranked，按钮变为「详情」。

在详情页点「刷新Ranked状态」可重新联网核验。手动核验收到服务器响应后，本次运行内同一谱面需等十分钟再核验。网络失败可立即重试，并沿用本地状态。opensekai.com 的谱面不联网核验：判定在网页下载时按页面上的分区和等级写入，没有记录的保持「待确认」。浏览曲库、打开详情、开局和结算都只读取本地记录，离线游玩沿用最近确认的状态。

开局时按来源、谱面内容和发布等级确认资格。普通手动通关的 Ranked 成绩达到 C 评级（百万制 900,000 分）后参与 Best 30。低于 C 的成绩保留在游玩历史中，FC 也没有积分奖励。其他谱面的手动成绩仍保存在历史中。每局保存开局时的资格，重启和导入备份都据此重建积分。旧版成绩没有这项记录，会保留在游玩历史中。

## 集成方式

项目为 Unity 6000.7.0f1，沿用 `Assets/Plugins/Android/com/opensekai/` 的 Java 源码插件方式，由 Unity 的 Android 构建自动编译，无需额外 AAR、Android Studio 工程或场景接线。不要再导入包含相同类的 AAR。Manifest 增加了 INTERNET 权限和不可外部启动的 ChartBrowserActivity；不需要存储权限、AndroidX、OkHttp 或第三方 WebView SDK。使用项目随 Unity 安装的 JDK 和 compileSdk 36 或更高版本。

主要文件：

- `HomeView` / `HomeScreen`：服务器卡、进出动画、进度和导入结果提示、曲库刷新。
- `ServerScreen` / `ServerListPage`：服务器列表与添加；网页服务器经 `ServerChartDownloads.Open(url, title)` 打开（opensekai.com 也一样，见 [服务器页面](../architecture/server-screen.md#opensekaicom)）。
- `ChartBrowserActivity.java`：WebView、顶栏（返回 / 站名与状态 / 刷新 / 关闭）、加载进度条、返回键与手势、生命周期及销毁。
- `MiniWebView.java`：DownloadManager、Cookie / User-Agent / Referer、持久任务记录和查询。
- `ServerChartDownloads.cs`：启动及返回前台后的轮询、串行导入、状态提示和重试。
- `SafeZipExtractor.cs`：后台安全解压；`SongPackageManager.ImportDownloadedZipAsync` 校验并原子发布。

## 文件与恢复

下载保存到 `Application.persistentDataPath/Downloads/<随机UUID>_<过滤后的文件名>`。Android 的 persistentDataPath 对应应用的 external files 目录，启动下载不使用公共 Downloads。下载任务 ID 与真实路径保存在 SharedPreferences；关闭网页、切后台或进程被回收不会主动取消系统任务。下次游戏运行时重新查询，成功任务自动导入。

WebView 是独立的原生 Activity。网页显示期间 Unity 可能暂停；下载仍由系统执行，解压和游戏内进度提示会在返回游戏后继续。系统限制、强行停止应用、无网络及卸载应用可能影响下载；不承诺强行停止后仍执行后台工作。

包先解压到曲库同卷的 `.chart-import-<UUID>` 临时目录。校验 manifest 和谱面后移动到 `CustomMusicScores/server-<下载ID>`，再更新现有缓存。相同下载 ID 的恢复不会重复导入；用户主动重新下载是新任务，会保留为另一份谱面，不覆盖原有曲包。成功后清除任务记录并删除原始压缩包。导入失败保留原包，重新打开「服务器」会重试；下载失败会清除失效任务，需在网站重新下载。iOS 上只有确认不是曲包（`InvalidDataException`）时才放弃任务并删掉压缩包，磁盘已满、读写失败等其它错误同样保留原包等下次重试。入库成功后，记录 Ranked 信息或通知曲库刷新时出错只记日志，不影响成功提示，也不让同一个包再导入一次；每个监听者单独调用，一个出错不影响其它。

进程恰好在解压中被终止可能留下 `.chart-import-*` 临时目录；它不在曲库内，不会被加载。可在确认没有导入进行时清理这些目录。若发布成功后进程终止，固定的安装路径充当收据，下次查询直接恢复缓存。

## 安全与限制

网页只能在所打开站点的 host 及其子域名内导航（OpenSekai 另加其下载页面实际使用的 `tzi998.oss-cn-shanghai.aliyuncs.com` 存储域名，见 `MiniWebView.extraHostsFor`），站外链接被拦截。下载必须由本站页面发起且为 HTTPS，文件可以来自 CDN；Cookie 只发给本站 host。下载内容按曲包严格校验后才导入。Cloudflare 验证使用网页自身的脚本和 iframe，无 JS 到 Unity 的桥接接口。SSL 错误使用系统默认拒绝策略；禁用 file/content 访问及混合内容。

DownloadManager 自己处理 HTTP 重定向，插件无法逐跳审查其目标，因此白名单约束初始 URL 和网页导航；可信服务器须保证下载重定向目的地可信。仅支持 DownloadListener 能提供的 HTTP GET 下载，`blob:`、`data:`、需要 POST 请求体的文件响应不支持，不注入通用 JS 下载桥。网站的验证 POST 若最终跳到 HTTPS GET 附件地址可正常使用。网站验证码由用户完成，不能自动绕过。

ZIP / OSKP 按内容读取，不依赖扩展名；要求包含现有曲包格式的 `manifest.json` 和有效谱面。单个压缩包最多 4096 项，单文件 512 MiB，解压总大小 2 GiB。拒绝绝对路径、`..`、盘符、符号链接和重复文件，按实际输出字节数再次检查限制。解压前检查可用空间，写入中磁盘耗尽作为失败处理。Manifest 的文件引用必须与 manifest 位于同一目录，以匹配现有曲包读取器；压缩包本身可以包含子目录。JSON 和原生 NextRUSH 谱面在后台校验，SUS 转换需要加载 Unity 配置，保留在主线程。不会执行压缩包中的程序或脚本。多个任务可同时下载，导入严格串行；网络暂停、未知总大小和下载失败有独立状态提示。下载轮询发现文件超过 2 GiB 时取消；Unity 暂停时不会轮询，因此它不是系统后台下载的硬性限额。

Android 10–16 使用相同的系统下载与应用专属目录 API；Android 13+ 注册返回手势回调，旧版本处理返回键。系统 WebView 必须已安装且可用。Android 10–16 真机兼容性仍须按下列清单实测，不能以 Java 编译替代。

## 验证清单

1. Android 构建进入首页，点服务器，添加 `https://opensekai.com/next/`，点卡片确认在内置浏览器中打开，登录/人机验证可用。
2. 下载一个真实曲包，返回游戏，确认自动出现进度、成功提示，曲库能找到并播放。在 opensekai.com 新站从谱面广场点进一张上架谱面（不刷新网页）再下载，确认导入后直接是 Ranked。
3. 同时下载多个谱面；未知 Content-Length 不显示错误百分比。
4. 关闭/重复打开网页、网页返回、返回手势、旋转屏幕和切后台，确认界面与下载正常。
5. 下载期间断网再恢复；模拟磁盘不足、404、无效 ZIP，确认失败提示和重试。
6. 下载中杀进程后重启，确认任务恢复；发布后未确认前重启，确认没有重复导入。
7. 检查 `persistentDataPath/Downloads`、曲库安装目录及临时目录清理。
8. 运行 EditMode 的 `ServerChartImportTests` 与现有 `SongPackageManagerTests`，覆盖路径越界、UTF-8、符号链接、文件数限制、恢复去重及失败保留原曲库。
9. 在 Android 10、13、16 至少各一台设备上验证系统 WebView、DownloadManager、返回与后台行为。

体积方面未引入 Chromium、下载 SDK 或 ZIP 库，只有 Java / C# 代码及现有 .NET ZIP 依赖。增量预计为几十至数百 KB，取决于 IL2CPP 裁剪、压缩和已有 ZIP 依赖；这是估算，尚未实测。使用相同构建设置比较集成前后的 APK Analyzer / AAB 大小。当前项目未开启自定义 ProGuard；若未来启用 Java 缩减，需保留 `com.opensekai.MiniWebView` 的 JNI 调用方法（例如 `-keep class com.opensekai.MiniWebView { public *; }`）。

## 历史验证（2026-11-17）

Android IL2CPP 兼容性修复：不再调用 `DriveInfo`（其 `IsReady` 会触发不支持的 `GetDriveFormat` 内部调用）。Android 使用系统 `android.os.StatFs.getAvailableBytes()` 查询实际解压目录的剩余空间；异步导入在 Unity 主线程先获取数值，再传给后台解压器，避免后台线程执行 JNI 调用。空间预检保留 32 MiB 余量，写入时的磁盘不足仍会作为导入失败处理。先前导入失败保留的压缩包无需重新下载：使用新包覆盖安装、不要卸载，然后重新打开服务器并返回游戏即可重试。

- Unity 6000.6.7f1 编辑器编译通过；C# 的 Android Player 分支独立编译通过。
- 两个 Java 插件源文件使用 Unity 自带 JDK、android-36 android.jar 和 Unity classes.jar 编译通过。旧版返回键 API 的弃用提示属于兼容路径。
- EditMode 曲包相关测试共 68 项全部通过，其中服务器导入测试 14 项，包含空间不足预检和传入可用空间快照的边界验证。
- 已检查真实谱面详情与安全下载页面，确认存在用户人机验证及阿里云存储地址。尚未在 Android 真机上完成验证后的实际下载、自动导入和播放；未生成或测量 APK/AAB。

参考：[Android DownloadManager.Request](https://developer.android.com/reference/android/app/DownloadManager.Request)。
