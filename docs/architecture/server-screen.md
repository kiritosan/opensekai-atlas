# 服务器页面

> 目的：说明首页「服务器」入口之后的整套页面：服务器列表、添加服务器、网页服务器（内置 WebView），以及 Sonolus 服务器的原生浏览、搜索、详情、下载与游玩。
> 适用读者：改服务器页面、Sonolus 接入或 WebView 的开发者。
> 前置条件：读过 [首页、开屏与品牌标](home-and-brand.md) 和 [NextRUSH+ 原生加载](native-next-rush.md)。
> 最后更新：2026-12-06

## 概述

服务器页面和首页、曲库一样在 `Library.unity` 里由代码构建，有自己的相机（`depth 102`）和 Canvas，三者同一时刻只开一个。
它第一次被打开时才构建（冷启动不花这份时间）。

- **进入**：首页的服务器卡像曲库卡一样放大盖住整页、颜色过渡到底色，然后服务器列表从同色幕布里升起。
- **服务器列表**：游戏不内置任何谱面服务器。列表一开始是空的，中间提示并给出「添加服务器」按钮；之后的每个服务器都是玩家自己添加的。
- **退出**：列表页左上角返回（或 Android 返回键）时幕布落下，服务器卡缩回首页原位。
- **页面栈**：列表 → Sonolus 首页 / 搜索结果 → 谱面详情，左右滑入滑出；返回键先关掉页面上打开的卡片、下拉框，再回上一页。
- **试听**播放服务器提供的试听片段，下载过的片段留在缓存里。只有完整音乐的谱面显示「无试听」，不为试听下载整首歌；`preview` 与 `bgm` 地址相同或 SHA-1 相同时也算没有试听（`SonolusLevel.Preview` 为空）。
- **临时游玩**加载谱面和音乐，在当前进程暂存数据。曲包已入库时，按钮为「游玩」，使用曲库文件。结算后回到原服务器页面。
- **下载**保存曲包并写入曲库和安装索引。「更新」替换旧曲包。若已有相同版本的缓存数据，下载会复用缓存，入库成功后释放。临时缓存有容量上限，重启游戏后清空。

## 核心内容

### 文件

| 位置 | 职责 |
| --- | --- |
| `Infrastructure/Sonolus/SonolusServerAddress.cs` | 地址与分享链接解析（裸域名、HTTPS、路径前缀、`/levels/{name}`、`sonolus://`、`open.sonolus.com` 包装），资源 URL 相对服务器前缀解析；拒绝 HTTP |
| `Infrastructure/Sonolus/SonolusModels.cs` | 宽松解析：服务器信息、`levels/info` 的栏目与搜索表单、列表分页（页码 / cursor）、详情、评论、排行榜记录 |
| `Infrastructure/Sonolus/SonolusClient.cs` | `UnityWebRequest` 匿名 GET，`localization=zhs`、超时、取消、大小上限，401/403/404/429/5xx 转成中文提示；重定向由客户端逐跳跟随（见[重定向](#重定向)）。详情在会话里最多留 64 条，满了淘汰最久没用的一条 |
| `Infrastructure/Sonolus/SonolusCoverCache.cs` | 封面缓存的位置与命名（`temporaryCachePath/SonolusCovers`）。内容与声明的 SHA-1 一致的封面按 SHA-1 命名，不管来自哪个地址都共用一份，签名或会变的 URL 也能命中；没有 SHA-1 或内容不符的按「完整 URL + 声明」命名，只在该地址内复用。1.1.3 的旧文件（按 16 到 128 位十六进制哈希命名的，和没有这样的哈希时按 URL 命名的）先校验再接管：哈希是 SHA-1 且内容相符的移到 SHA-1 名下，不是 SHA-1 的（如 64 位）移到该地址自己的名下，不重新下载；内容不对或移动失败的旧文件直接删掉，之后照常重新下载。清理时顺带删掉封面目录和缩略图目录里 10 分钟以上的 `*.tmp`（没写完的写入）。封面和缩略图共用 128 MB 上限，超出时先删最久没用的。`RemoteCovers` 往里存，下载谱面时先从这里取封面，内容与谱面声明的 SHA-1 不符才重新下载 |
| `Infrastructure/Sonolus/SonolusRequestGate.cs` | 所有发往服务器的请求共用的限流（`SendAsync` 里），按域名计：同时最多 4 个，令牌桶容量 30、每秒补 4 个；收到 429 或 503 后按 `Retry-After`（默认 30 秒，最长 10 分钟）暂停给出应答的域名，期间的请求不发出、直接提示稍后再试。这种本地拒绝没有发出请求，Ranked 核验不因此记 10 分钟冷却 |
| `Infrastructure/Sonolus/SonolusLevelInstaller.cs` | 下载 data / bgm / cover、校验 SHA-1（只认 40 位十六进制的声明，其它写法视为没有声明，见 `SonolusSrl.Sha1`）、按文件头识别格式、解析一次谱面、写 manifest 与 `sonolus-source.json`，经 `SongPackageManager.ImportFolder` 入库；维护「已下载 / 可更新」索引 |
| `Infrastructure/Sonolus/SonolusText.cs` | `#NEWEST`、`#KEYWORDS` 等 Sonolus 文本常量的中文 |
| `App/Server/ServerRegistry.cs` | 保存的服务器（`persistentDataPath/servers.json`），只有玩家自己添加的；游戏不内置任何服务器。文件读不了（不是 JSON 或根不是对象）时改名为 `servers.json.corrupt-<时间>` 放到一边、列表从空开始，之后的保存不会覆盖它；单条坏条目只跳过自己；`servers` 不是数组时记 warning |
| `App/UI/Server/ServerScreen.cs` | 相机、Canvas、背景光晕、页面栈与滑动、模态层与下拉层、提示条、幕布；`ServerPage` 基类、`SonolusSession` |
| `App/UI/Server/ServerListPage.cs` | 服务器卡片网格（沿用首页卡片框）、⋯ 菜单（打开 / 编辑 / 移除）。列表变化时先取消进场动画，再一帧一张地重建；重建途中又有变化就从头开始，不会叠出第二套卡片 |
| `App/Server/ServerAddressClassifier.cs` | 不用选类型：按地址判断 Sonolus 链接、opensekai.com（直接算网站）、需要询问的地址和不可用的地址；询问失败时只有「答了但不是 Sonolus 数据」（不是 JSON，或 `/sonolus/info` 没有 `buttons` 数组）和 404 / 405 / 410 算网站；限流、5xx、超时、超过大小上限和本地限流都只显示错误，不保存 |
| `App/UI/Server/ServerAddPanel.cs` | 添加服务器卡：地址、名称；需要时先请求 `/sonolus/info`，是 Sonolus 服务器就验证并取默认名称；`buttons` 为空或没有谱面入口时提示「这是 Sonolus 服务器，但没有提供谱面」，不添加，也不当作网站。「编辑」复用同一张卡（`OpenEdit`），经 `ServerRegistry.TryUpdate` 原位保存，换了地址的服务器清掉旧的高级筛选 |
| `App/UI/Server/SonolusBrowsePage.cs` | 首页栏目（栏目标题下两列谱面卡）、全部谱面与搜索结果（两列虚拟列表，滚到底自动加载下一页）、快速搜索、筛选；按本地曲包记录的来源匹配已下载与 AP / FC（`LocalRecords`）；只为当前视口内的卡片请求封面，快速滑动期间不发新的封面请求、丢掉还在排队的（已发出的照常下完存进缓存），停稳后再请求当前屏幕内的封面 |
| `App/UI/Server/SonolusSearchPanel.cs` | 按服务器 `searches` 声明生成的高级搜索表单 |
| `App/UI/Server/SonolusLevelPage.cs` | 谱面详情含封面、等级、难度、引擎、署名和标签。提供试听、临时游玩 / 游玩、下载 / 更新，以及简介、社区和排行榜。顶栏「复制链接」复制服务器网站上的谱面页地址（`LevelPage`）。 |
| `App/UI/Server/SonolusLevelCard.cs` | 谱面卡，仿 Sonolus 的列表项：左封面照曲库网格的做法（右下难度与等级、左下 AP / FC、右上已下载标记），右侧上行作者、引擎与 RANKED，下面居中曲名、曲师和标签。栏目与列表共用 |
| `App/UI/Server/RemoteCovers.cs` | 远程封面磁盘缓存（命名见 `SonolusCoverCache`；写入时间取整秒，保证手机上 IL2CPP 改访问时间不会改动缩略图名；同一批下载结束后统一清理一次），按域名限流（同时最多 2 个，令牌桶容量 4、每秒补 2 个）；有可信 SHA-1 的封面按 SHA-1 合并同时进行的下载，不同地址的同一张图只下一次。还在排队的下载在全部调用方取消时丢弃；已经发出的请求不因卡片滑出或页面隐藏而中止，下完照常写入缓存，只有关闭服务器页（`Dispose`）才中止。下载失败或拿到的不是图片时，同一地址 5 分钟内不再请求（调用方取消不算失败），不是 PNG / JPEG 或尺寸过大的封面会记一条带 URL 的 `[Sonolus] Cover download failed` 日志；解码与取色复用曲库的 `JacketThumbnails` |
| `App/UI/Server/SonolusPreviewPlayer.cs` | 试听：下载 preview（没有就不试听；单次最多 4 MiB，放不下整首歌），按音乐音量循环播放并淡入淡出；也可从给定秒数起播。停止试听（包括隐藏详情页）只停播放，下载照常写进缓存；同一片段再次试听时接上还在进行的下载，不重复请求。超过 4 MiB（下到上限就中止，不存盘）或不是 MP3 / OGG / WAV 的片段按缓存名记住，服务器页打开期间不再下载；手动点的试听失败时详情页弹出原因 |
| `App/UI/Server/SonolusPreviewCache.cs` | 试听片段的磁盘缓存（`temporaryCachePath/SonolusPreview`），命名规则同封面缓存（内容符合 SHA-1 的按 SHA-1 共用，其余按完整 URL 和声明），再次打开同一谱面不再下载；1.1.3 按十六进制哈希（任意长度）或按 URL 命名的旧文件同样接管；总量超过 50 MB 时先删最久没用的 |
| `App/UI/UiToast.cs` | 首页与服务器页共用的底部提示条 |

路径均相对 `Assets/Game/Runtime/OpenSekai/`。复用的曲库部件：`LibraryWidgets`（新增 `TextField`）、`LibrarySettingRows`（新增文本、数值、多选行，供高级搜索）、`LibraryModal`、`LibraryDropdown`、`VirtualListView`、`JacketThumbnails`、首页的 `HomeCardFrame`。

### Sonolus 接口用法

| 页面 | 请求 |
| --- | --- |
| 添加服务器 | `GET /sonolus/info`：标题、是否提供谱面。打开服务器时不再请求，页面标题用保存的名称 |
| 首页栏目 | `GET /sonolus/levels/info`：`sections`（只显示 `itemType = level` 的非空栏目）、`searches` |
| 全部谱面 | `GET /sonolus/levels/list?page=n`。下一页加载失败后 10 秒内滚到底不自动重试 |
| 快速搜索 | `GET /sonolus/levels/list?type=quick&keywords=…` |
| 高级搜索 | `GET /sonolus/levels/list?type=<search.type>&<每个字段>=…`，字段与默认值全部来自服务器 |
| 详情 / 简介 | `GET /sonolus/levels/{name}`：`item`、`description`、`hasCommunity`、`leaderboards`。`GetLevelAsync` 在同一服务器会话里把详情留 5 分钟，来回打开同一谱面不重复请求；Ranked 核验走 `ReadLevelDetailsAsync`，总是重新读 |
| 社区 | `GET /sonolus/levels/{name}/community/comments/list?page=n` |
| 排行榜 | `GET /sonolus/levels/{name}/leaderboards/{lb}/records/list?page=n`，空时回退到 `/leaderboards/{lb}` 的 `topRecords`（只填 `topRecords` 的服务器只有这一个来源）。第 0 页的结果按榜单记住（包括空结果），详情页存在期间切回同一榜单不再请求 |
| 下载 / 试听 / 封面 | 跟随 SRL 的 `url`，以 `/` 开头的相对服务器地址（含前缀）拼接 |

谱面卡上的内容只取自列表应答和本地记录，不为它多发任何请求：

- **RANKED**：按 `ChartRankCache.IsRankedLevel` 从列表数据直接算（Sbuga 全部、UntitledCharts 的精选与聚光推荐、社区名单），与详情页一致。UntitledCharts 的判定以谱面名为键（`ChartRanks/<名称>.json`）。名称现在是 `UnCh-` 加 32 位十六进制，正则放宽为 `UnCh-` 后跟 1 到 64 个小写字母、数字、`_` 或 `-`（首字符不能是 `_` 或 `-`），格式变了也不会让 Ranked 整体失效；字符集只留在任何文件系统上都安全、且不会只差大小写的字符，现有的判定文件照旧有效。
- **已下载与 AP / FC**：曲库缓存里每个曲包的 `sonolus-source.json` 记了服务器和谱面名，按它匹配本服务器的谱面；同一谱面有多份时取最好的 AP / FC，成绩来自内存中的游玩记录汇总。下载索引（`sonolus-downloads.json`）认得的副本也算已下载。从详情页返回时重新匹配。只临时游玩、没有下载的谱面没有本地曲包，不显示 AP / FC。

`pageCount < 0` 的服务器按 cursor 分页。提交的高级搜索条件按服务器保存在 `servers.json` 的 `advancedSearch` 中，打开表单时按服务器当前声明恢复。高级搜索支持 `text`、`textArea`、`slider`、`toggle`、`select`、`multi`；其它类型（如 `serverItem`）不显示也不发送。同一表单里 `query` 重名时只保留第一个；空名和客户端自己会发的参数（`type`、`page`、`cursor`、`localization`）丢掉。`keywords` 不算保留名：客户端只在快速搜索时自己加它，服务器的高级表单常声明它（#KEYWORDS）。

UntitledCharts 实测（2026-11-18）：`levels/info` 有 4 个栏目（Random Staff Pick、#NEWEST、#RANDOM、#POPULAR）和一个 14 字段的 `advanced` 表单；列表 1557 页；详情含 7 个排行榜。

### 不可信输入的上限

服务器的应答一律当作不可信输入，超出下面的上限就截断或当作失败，不报错，也不为此多发请求。

**JSON 下载上限**按接口区分（`SonolusClient`）：`/info`、`levels/info`、列表、评论和记录 2 MiB（`MAX_JSON_BYTES`），详情 8 MiB（`MAX_DETAILS_JSON_BYTES`，完整应答要写进 `sonolus-source.json`）。2026-12-07 实测：UntitledCharts 的 `levels/info` 73,867 B、一页列表 69,631 B、`/info` 1,902 B、详情 7,417 B；Sbuga 的 `levels/info` 60,915 B、列表 53,167 B。2 MiB 约是最大实测值的 28 倍。上限在 `JToken.Parse` 之前生效，DOM 最多约 2 MiB 的 5 到 15 倍。

**解析层上限**（`SonolusLimits`，超出部分丢掉）：

| 项目 | 上限 | 实测参考 |
| --- | --- | --- |
| 栏目数 / 每个栏目的谱面 | 16 / 50 | UntitledCharts 4 个栏目，每个 1 到 3 首 |
| 一页列表、评论、记录 | 200 条 | 列表每页 10 首 |
| 每首谱面的标签 | 32 | 最多 11 |
| 搜索表单 / 每个表单的字段 / 每个字段的候选与默认勾选 | 16 / 64 / 256 | 1 个表单、16 个字段、最多 13 个候选 |
| 排行榜 | 32 | 7 |
| 单个字符串（标题、简介、栏目标题、搜索默认值等） | 8192 个字符，不拆开代理对 | |
| `pageCount` | 先在 `double` 上夹到 [-1, 100000] 再转 `int`，NaN 读作 0 | 1577 页 |

列表项不保留整份 JSON（`SonolusLevel` 没有 `Raw`），只有详情的 `Raw` 留着写进曲包。首页每个栏目最多建 20 张卡（`HOME_CARDS_PER_SECTION`），没有「查看全部」，多出的谱面要从「全部谱面」或搜索里找。标题清洗后为空（缺失、只有空白或控制字符）时显示谱面的 `name`。

**分页终止**：「全部谱面」和搜索结果在一页不足一屏时会立刻请求下一页，所以除了服务器的最后一页，下面任一情况也停止翻页：这一页没有新谱面（按 `name` 去重后为空，含空页）、cursor 和发出去的一样、已列出 5000 首（`LIST_ITEMS`）。在服务器的最后一页之前停下时不显示页码（避免「第 2 / 100000 页 · 已全部加载」），到 5000 首时提示「只列出前 5000 首，请用搜索缩小范围」。打开服务器时只请求 `levels/info`，不请求 `/info`（添加服务器时已请求过）；`levels/info` 加载失败时隐藏「筛选」。评论和记录的「加载更多」同样要求 cursor 前进，且最多 1000 条（`DETAIL_ROWS`）。

**封面尺寸**：只有魔数还不够，解码前先读尺寸（PNG 的 IHDR、JPEG 的第一个 SOF，`ImageBounds`），边长超过 4096 或超过 8M 像素的封面当作下载失败，按失败记忆在一段时间内不再请求，也不存盘。缩略图生成时再查一次文件头（覆盖已装曲包的 `jacket`），Android 解码器还会先用 `inJustDecodeBounds` 读尺寸；像素缓冲的大小用 `checked` 计算。

**服务器文本当纯文本显示**：承载服务器文本的标签关掉 TMP 的 `richText`（`ServerWidgets.ServerLabel`、`Chip(richText: false)`、高级搜索的 `LibrarySettingRows.PlainText`、榜单下拉框、状态行、服务器列表、详情页显示引擎名的状态行、`UiToast`），`<b>` 之类原样显示。本地文案不受影响，二十多处本地文字依赖富文本。解析层只去掉换行和制表符以外的控制字符，不转义 `<` 和 `>`，避免改动谱面名、URL 和写进曲包的标题。已下载谱面在曲库里显示的标题不在这一批的范围内。

### 重定向

`SonolusClient.SendAsync` 把 `redirectLimit` 设为 0，自己跟随 301 / 302 / 303 / 307 / 308：每一跳都是一次独立请求，先过目标域名的闸门（并发、令牌桶、暂停），429 / 503 记在给出它的域名上，而不是最初请求的域名。最多 5 跳，超过就当作「服务器重定向次数过多」。可以换域名（媒体放在 CDN 的服务器常这样），但不能从 HTTPS 降到 HTTP；没有 `Location` 或目标没有主机名（如 `https:///x`）也算失败。大小上限和超时属于整次下载，不是每一跳：第一跳按请求自己的超时定下截止时间，之后每一跳只拿剩下的秒数，没有剩余就不再发出；重定向读到的字节从后面各跳的上限里扣掉（编辑器的 curl 后端读完响应头就结束这一跳，不读重定向的正文）。重定向那一跳不报告进度，进度条只跟着真正给出文件的那一跳走，不会在读重定向正文的后端上先满再跳回开头。编辑器的示例应答（`CaptureResponder`）每一跳都会映射，所以重定向到的地址也能用本地文件代替，不会真的联网。下载到文件时每一跳新建 `DownloadHandlerFile`，中途失败删掉写了一半的文件。

编辑器（curl 后端）里已确认：`redirectLimit = 0` 时 302 返回 `responseCode = 302`、`result = ConnectionError`、错误「Redirect limit exceeded」，`Location` 头可以读到，所以先看状态码再判断连接错误。Android 的 `UnityWebRequest` 后端是否同样给出状态码和 `Location` 还要真机确认；如果不是，重定向会表现为连接错误。

### 下载与入库

接受 NextRUSH+（`NextRUSH_P`）、Sbuga Next RUSH（`next-rush`）和 Next SEKAI 官方服（`coconut-next-sekai-1`）。后者在读取音乐前使用游玩加载器检查普通谱，详情页会显示音符高度等具体限制；带动态舞台的谱面在 `NextSekaiEngineSwitch` 打开时（默认打开）跳过这一检查，交给 Next SEKAI 引擎游玩；关闭开关时这类谱面仍按「动态舞台」拒绝。其它引擎在详情页标明原因并禁用下载。
上限：谱面数据 32 MiB、音乐 256 MiB、封面 16 MiB；有 hash 的资源逐个校验 SHA-1，失败不入库。
`rating` 不在 (0, 100] 内（含缺失和 NaN）时读作 0，不夹到上限，manifest 的 `playLevel` 和 Ranked 判定都从这里取值；0 级谱面不计 Best 30、金币和等级成就（见[成就规则](../reference/achievement-rules.md#演奏记录怎样计数)）。
暂存目录在 `temporaryCachePath/SonolusStaging/<随机>`，谱面能解析后才交给 `ImportFolder`，结束即删除。曲库目录名是「标题_id」，标题按 UTF-8 截到 120 字节（不拆代理对，`SongPackageStorage.MAX_TITLE_BYTES`），超长曲名不会让目录名超出文件系统的 255 字节；本地导入走同一个函数。
音乐只请求一次，直接写到 `SonolusStaging/downloads/<随机>` 文件，在文件上校验 SHA-1、识别格式，再移进暂存目录，不在内存里整份持有；临时游玩也从同一文件解码。`downloads` 里超过一天的残留文件在下次下载时清掉。

曲包内容与命令行工具 `Tools/download-sonolus-chart.ps1` 一致：

```text
manifest.json          chartFormat = next-rush，title/composer/userName/playLevel 来自谱面，难度取自标签（Easy … Append），没有则 master
level-data.json.gz     服务器原始压缩字节
audio.mp3|ogg|wav      按文件头识别
jacket.png|jpg         可选；封面失败不影响入库
sonolus-source.json    服务器地址、name、version、引擎、各资源 hash、导入器版本、完整详情
```

「已下载」索引在 `persistentDataPath/sonolus-downloads.json`，按服务器和谱面名称记录安装目录、谱面、音乐及封面资源。目录被删后，安装记录自动失效。
其中任一资源的哈希改变都会显示「更新」。双方都未提供哈希时，按资源地址和版本判断。更新先安装新包，再原子保存索引，成功后才删除旧包。

谱面或音乐的 SHA-1 不符、而玩家选择保留时，索引记为需要修复，详情页显示「重新下载」。封面是可选的，保留不符的封面不算需要修复。重新下载时，已经符合 SHA-1 的部分直接复用，只向服务器重新请求不符的部分；拿不到新封面时沿用曲包原来的封面。
「更新」和缺文件的重新下载同样按文件逐个复用：声明没变的部分照修复的规则复用；声明变了的（如新版本）只在服务器声明了 SHA-1、且已有文件与之一致时复用，没有 SHA-1 就重新下载。只改了封面的更新只请求封面，曲包原来的封面与声明的 SHA-1 一致时也直接拿来用。如果服务器再次给出完全相同的字节，说明是服务器的声明有误，再下载也不会变好：这次不再询问，也不再标记为需要修复，谱面仍按未核验处理（不计 Ranked）。服务器没有声明 SHA-1（缺失，或写法不是 40 位十六进制）的谱面无从核验，安装时照收，Ranked 核验（`ChartRankLookup.VerifyLocalAsync`）同样直接取本地谱面的键，新旧副本的 Ranked 判定一致，不会因服务器改了那串声明而翻转。临时游玩时保留的不符数据同样按部分复用。在索引记录修复状态之前安装的曲包，第一次打开详情页时只核对谱面和音乐，结果写回索引，之后不再重复计算。
复制开始前，安装器将本次更新的新旧目录和操作标识写入 `sonolus-downloads.json.pending`。应用启动时按磁盘上的下载索引恢复：索引尚未切换就保留旧包，已切换就保留新包。清理仅针对本次更新标记的目录和专用暂存区，曲库缓存同步后才移除更新记录。
每次下载在发出任何请求之前先做这一步恢复。记录本身无法完成时（读不出、名称无效、与索引不一致、选中的曲包读不出），改名为 `.pending.broken-<时间>` 放到一边，原文写进日志，删掉它拥有的暂存目录，以及带本次更新标记、又没有索引行引用的新目录，然后继续安装；玩家原有的曲包不动。磁盘暂时读写失败不算记录的问题，这次安装报错，记录留到下次。

入库时的目录拷贝（最多约 290 MB）、删暂存目录和删旧包都在主线程同步执行，大曲包会让界面停一会儿；这段没有让出点，所以取消也插不进来。耗时还没在真机上测过：超过 5 秒就该把拷贝挪到工作线程，挪的时候拷贝后要再检查一次取消并走恢复。

下载可随时取消；能否播放仍以 [NextRUSH+ 原生加载](native-next-rush.md) 的兼容范围为准，不兼容的谱面在开局时报原因。

### opensekai.com

opensekai.com 和其它网页服务器一样在 WebView 里打开，游戏不调用它的接口。添加时不请求 `/sonolus/info`，直接记为网页服务器（`ServerAddressClassifier.IsOpenSekaiSite`，带 `www` 的地址也算）。

游戏内浏览（谱面广场、详情、试听、下载与更新）整套移除。原因是站方在 2026-12-06 的公告里反映 `OpenSekaiAtlas` 用户代理造成大量流量，主要来自整首音乐的试听。之前的实现在 git 历史里（`Infrastructure/OpenSekaiSite/`、`OpenSekaiBrowsePage`、`OpenSekaiChartPage`），和站方商定优化方案后再考虑恢复。

Ranked：网页下载时按页面上的分区标签写入判定，键仍是 `os-<id>`，已记录的判定保留。游戏不再联网核验 opensekai.com 的谱面，没有判定的副本保持「待确认」，点「检查」时只提示暂不支持。

### 网页服务器（WebView）

网页服务器在 Android 的独立 Activity（`ChartBrowserActivity`）与 iOS 的全屏 `WKWebView` 页面（`Assets/Plugins/iOS/OpenSekaiWebView.mm`）里打开，顶栏与游戏同色：**返回**（先退网页历史，到第一页时回到游戏）、站名和状态、刷新、关闭。
Android 的系统返回键 / 返回手势与 iOS 的侧滑返回同返回按钮。可导航的范围是该站的 host 及其子域名（OpenSekai 另加其曲包存储域名）；站外链接被拦截并在顶栏提示。
下载必须由本站页面发起、且为 HTTPS，文件本身可来自 CDN；Android 通过 `DownloadListener` 交给 `DownloadManager`（Cookie 只发给本站 host），iOS 通过 `WKNavigationDelegate` 拦截并转为 `WKDownload`（`WKDownloadDelegate`）写入 `Documents/Downloads/`。下载与导入流程见 [服务器使用指南](../guides/server-chart-downloads.md)。
编辑器里没有内置 WebView，会用系统浏览器打开网址。

## 示例

截一套服务器页面（需要联网，UntitledCharts 的内容以当时为准）：

```powershell
powershell -File Tools/capture-screens.ps1 -Server -Width 1920 -Height 1080
```

依次输出：服务器卡放大 0.35 / 0.70、点进后的列表、添加服务器卡，再直接打开 UntitledCharts（只用于截图，不写进服务器列表）的首页、高级搜索、全部谱面、第一个栏目第一首的详情（简介 / 社区 / 排行榜）、返回后的首页。

> **版权提示**：Sonolus 画面里的封面、曲名和评论来自线上服务器的第三方内容。这些截图只用于本地检查，不要提交到仓库、不要放进文档或发布说明，用完即删。要公开的画面在[示例工作区](../operations/screenshot-tools.md#示例工作区)里拍，那里用编辑器内的示例服务器。

## 验证

- `Assets/Tests/EditMode/Sonolus/SonolusProtocolTests.cs`（不联网）：地址与分享链接解析、前缀拼接与资源 URL、栏目 / 搜索表单 / 详情 / 评论 / 排行榜解析、分页、文本常量、引擎判断、manifest 映射、媒体文件头、服务器列表的保存与恢复，以及[不可信输入的上限](#不可信输入的上限)（超量条目截断、超长字符串与控制字符、`pageCount` 越界）。
- `RemoteCoversTests`：尺寸过大的封面不存盘、被记住；PNG / JPEG 文件头的尺寸读取。
- PlayMode `SonolusBrowseTests`：cursor 不前进、整页重复或空页时停止翻页，列表停在 5000 首；打开服务器只请求 `levels/info`，栏目最多 20 张卡；超过 4 MiB 的试听只下载一次；服务器标题、标签和作者按纯文本显示。
- `SonolusRequestGateTests`：重定向逐跳过闸门、共用一个超时、不降到 HTTP、目标必须有主机名、重定向那一跳不报告进度。
- `ServerEditPanelTests.AServerThatOffersNoChartsIsNotAdded`：`buttons` 为空的服务器不添加，卡片留着并说明原因。
- `ServerAddressClassifierTests`：添加服务器时的类型判断，opensekai.com 不经询问直接算网站。
- `ChartRankPreviewTests`：opensekai.com 谱面的 Ranked 检查不发请求。
- `SonolusLiveServerTests`（可选，联网）：设置 `OPENSEKAI_SONOLUS_LIVE=untitledcharts.com` 后读取栏目与两页列表，把第一首 NextRUSH+ 谱面装进临时曲库，检查谱面字节与 SHA-1 一致、可解析、索引为「已下载」。
- `Tools/capture-screens.ps1 -Server`：见上文示例。

Android 的 WebView 顶栏、试听解码和下载后开局按网页下载指南的真机清单单独验证。

## 常见问题与故障排查

- **添加时提示「服务器返回的不是 Sonolus 数据」**：地址指向了网站首页以外的东西，或服务器不在根路径；带上路径前缀，或直接粘贴一个谱面分享链接。
- **详情页「下载」是灰的**：谱面使用了其他引擎，或详情还没加载完。
- **游玩后想保存谱面**：在结算点「返回服务器」，回到原详情后点「下载」。若缓存已被回收，则会重新请求所需资源。
- **服务器列表突然空了**：`servers.json` 读不了，已改名为 `servers.json.corrupt-<时间>` 放在同一目录，日志里有 `[Servers]` 警告；修好后改回原名即可恢复。
- **封面一直是占位**：封面不是 PNG / JPEG、尺寸超过上限，或下载失败（见日志 `[Sonolus] Cover download failed`）。

## 相关文档

- [Sonolus 谱面下载接入调研](../archive/sonolus-download-2026-11.md)
- [NextRUSH+ 原生加载](native-next-rush.md)
- [服务器使用指南](../guides/server-chart-downloads.md)
- [首页、开屏与品牌标](home-and-brand.md)
- [截图工具](../operations/screenshot-tools.md)
