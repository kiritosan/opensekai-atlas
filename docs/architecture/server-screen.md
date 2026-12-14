# 服务器页面

> 目的：说明首页「服务器」入口之后的整套页面：服务器列表、添加服务器、网页服务器（内置 WebView），以及 Sonolus 服务器的原生浏览、搜索、详情、下载与游玩。
> 适用读者：改服务器页面、Sonolus 接入或 WebView 的开发者。
> 前置条件：读过 [首页、开屏与品牌标](home-and-brand.md) 和 [NextRUSH+ 原生加载](native-next-rush.md)。
> 最后更新：2026-12-11

## 概述

服务器页面和首页、曲库一样在 `Library.unity` 里由代码构建，有自己的相机（`depth 102`）和 Canvas，三者同一时刻只开一个。
它第一次被打开时才构建（冷启动不花这份时间）。

- **进入**：首页的服务器卡像曲库卡一样放大盖住整页、颜色过渡到底色，然后服务器列表从同色幕布里升起。
- **服务器列表**：游戏不内置任何谱面服务器。列表一开始是空的，中间提示并给出「添加服务器」按钮；之后的每个服务器都是玩家自己添加的。长按卡片可以拖动排序，⋯ 菜单里有「移到最前」（见[服务器排序](#服务器排序)）。右上角「添加服务器」左边是「粘贴谱面链接」，见下一条。
- **粘贴谱面链接**：精简版的「粘贴段位」卡（`LevelLinkPastePanel`）。打开时剪贴板里有谱面链接就直接填进输入框，只填链接本身，前后的文字不要；也可以点「从剪贴板粘贴」或手动输入。下方显示链接指向的服务器和谱面名，以及谱面是否已在曲库中；服务器地址等不是谱面链接的文本会说明原因，「打开谱面」保持禁用。认链接的规则和[剪贴板识别](home-and-brand.md#剪贴板识别)相同（`ClipboardImport.TryFindLevel`），打开方式也一样：谱面详情页压在列表上面，返回回到列表。从剪贴板填入的文本会记为已提示过，切回游戏时不再弹「检测到谱面链接」。
- **退出**：列表页左上角返回（或 Android 返回键）时幕布落下，服务器卡缩回首页原位。
- **页面栈**：列表 → Sonolus 首页 / 搜索结果 → 谱面详情，左右滑入滑出；返回键先关掉页面上打开的卡片、下拉框，再回上一页。
- **试听**播放服务器提供的试听片段，按 64 KB 一片下载：第一片到了就起播，已到的部分只剩 0.5 秒时才请求下一片，每到一片就换成更长的片段接着放，最后一片到了换成完整片段循环。多数人只听一两秒，大多只花一次 64 KB 的请求；听多久下多久。下载过的部分留在缓存里，下次从断点接着下。只有完整音乐的谱面显示「无试听」，不为试听下载整首歌；`preview` 与 `bgm` 地址相同或 SHA-1 相同时也算没有试听（`SonolusLevel.Preview` 为空）。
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
| `Infrastructure/Sonolus/SonolusText.cs` | `#NEWEST`、`#KEYWORDS` 等 Sonolus 文本常量，经 `L` 按界面语言显示（规则见[多语言计划](../plans/localization.md#其他要改的地方)） |
| `Infrastructure/Sonolus/SonolusPosts.cs` | 公告的数据：帖子列表项与详情的宽松解析、`posts/info` 里 `#ANNOUNCEMENT` 栏目（没有就取第一个帖子栏目）的挑选、正文里链接的提取（见[公告与支持提示](#公告与支持提示)） |
| `App/Server/ServerSupportHints.cs` | 每个服务器被打开的不同天数（`persistentDataPath/server-visits.json`，按地址记），决定支持提示在哪一天出现 |
| `App/Server/ServerRegistry.cs` | 保存的服务器（`persistentDataPath/servers.json`），只有玩家自己添加的；游戏不内置任何服务器。文件读不了（不是 JSON 或根不是对象）时改名为 `servers.json.corrupt-<时间>` 放到一边、列表从空开始，之后的保存不会覆盖它；单条坏条目只跳过自己；`servers` 不是数组时记 warning。Sonolus 服务器另存 `card`（`/info` 的副本，见[接口用法](#sonolus-接口用法)）和 `cardRequested`（读过一次，不论成败） |
| `App/UI/Server/ServerScreen.cs` | 相机、Canvas、背景光晕、页面栈与滑动、模态层与下拉层、提示条、幕布；`ServerPage` 基类、`SonolusSession` |
| `App/UI/Server/ServerListPage.cs` | 服务器卡片网格（沿用首页卡片框）、⋯ 菜单（打开 / 移到最前 / 编辑 / 移除，第一个服务器没有「移到最前」）、顶栏的「粘贴谱面链接」按钮。只有顺序变化时移动现有卡片；其他变化先取消进场动画，再一帧一张地重建，重建途中又有变化就从头开始，不会叠出第二套卡片 |
| `App/UI/Server/LevelLinkPastePanel.cs` | 粘贴谱面链接卡：链接输入框、「从剪贴板粘贴」、识别结果和「打开谱面」（`ServerScreen.OpenLevelLink`） |
| `App/UI/Server/ServerCardGrid.cs` | 卡片的三列排布、进场动画和拖动排序：浮起、让位、边缘滚动、放下与取消（见[服务器排序](#服务器排序)） |
| `App/UI/Server/ServerCard.cs` | 一张服务器卡片：内容、在网格里的位置、滑到新位置和浮起的动画 |
| `App/UI/Server/ServerCardDrag.cs` | 卡片上的手势分流：按住不动浮起卡片，先移动就把拖动交给列表滚动，点按留给按钮 |
| `App/Server/ServerAddressClassifier.cs` | 不用选类型：按地址判断 Sonolus 链接、opensekai.com（直接算网站）、需要询问的地址和不可用的地址；询问失败时只有「答了但不是 Sonolus 数据」（不是 JSON，或 `/sonolus/info` 没有 `buttons` 数组）和 404 / 405 / 410 算网站；限流、5xx、超时、超过大小上限和本地限流都只显示错误，不保存 |
| `App/UI/Server/ServerAddPanel.cs` | 添加服务器卡：地址、名称；需要时先请求 `/sonolus/info`，是 Sonolus 服务器就验证并取默认名称，读到的卡片（`SonolusServerInfo.CardOf`）随服务器一起保存；`buttons` 为空或没有谱面入口时提示「这是 Sonolus 服务器，但没有提供谱面」，不添加，也不当作网站。「编辑」复用同一张卡（`OpenEdit`），经 `ServerRegistry.TryUpdate` 原位保存，换了地址的服务器清掉旧的高级筛选、设置和卡片（新地址探测时读到的卡片替上）。存过服务器设置的 Sonolus 服务器在编辑卡上有「清除服务器设置」 |
| `App/UI/Server/SonolusBrowsePage.cs` | 首页栏目（栏目标题下两列谱面卡）、全部谱面与搜索结果（两列虚拟列表，滚到底自动加载下一页）、快速搜索、筛选；按本地曲包记录的来源匹配已下载与 AP / FC（`LocalRecords`）；只为当前视口内的卡片请求封面，快速滑动期间不发新的封面请求、丢掉还在排队的（已发出的照常下完存进缓存），停稳后再请求当前屏幕内的封面 |
| `App/UI/Server/SonolusSearchPanel.cs` | 按服务器 `searches` 声明生成的高级搜索表单；同一张卡也做「服务器设置」（`/info` 的 `configuration`，见[服务器设置](#服务器设置)） |
| `App/UI/Server/SonolusNoticeBar.cs` | 谱面首页最上面的公告横条：左侧「ⓘ 公告」和一条同色竖线，右边是保存的 `/info` 卡片里简介的前两行（去掉空行），没有卡片时是固定的「点这里查看服务器简介和公告。」，点开「公告」页 |
| `App/UI/Server/SonolusAnnouncementsPage.cs` | 「公告」页（从首页的公告横条进入）：左列服务器简介和公告列表，右侧正文和其中的链接 |
| `App/UI/Server/PullToRefresh.cs` | 列表下拉刷新：挂在列表的 `ScrollRect` 上，松手时内容拉过顶端超过阈值就刷新；拉开的空隙里显示随拉动转动的刷新图标，到阈值变强调色。用在首页、谱面列表、详情的三个页签和公告页左列（见[下拉刷新](#下拉刷新)） |
| `App/UI/Server/SonolusLinkPanel.cs` | 公告里的链接卡：先单独一行显示要去的主机（ASCII 形式，http 链接注明未加密），下面是地址，再选「复制链接」或「在浏览器打开」 |
| `App/UI/Server/SonolusLevelPage.cs` | 谱面详情含封面、等级、难度、引擎、署名和标签。提供试听、临时游玩 / 游玩、下载 / 更新，以及简介、社区和排行榜。顶栏「复制链接」复制服务器网站上的谱面页地址（`LevelPage`）。 |
| `App/UI/Server/SonolusLevelCard.cs` | 谱面卡，仿 Sonolus 的列表项：左封面照曲库网格的做法（右下难度与等级、左下 AP / FC、右上已下载标记），右侧上行作者、引擎与 RANKED，下面居中曲名、曲师和标签。栏目与列表共用 |
| `App/UI/Server/RemoteCovers.cs` | 远程封面磁盘缓存（命名见 `SonolusCoverCache`；写入时间取整秒，保证手机上 IL2CPP 改访问时间不会改动缩略图名；同一批下载结束后统一清理一次），按域名限流（同时最多 2 个，令牌桶容量 4、每秒补 2 个）；有可信 SHA-1 的封面按 SHA-1 合并同时进行的下载，不同地址的同一张图只下一次。还在排队的下载在全部调用方取消时丢弃；已经发出的请求不因卡片滑出或页面隐藏而中止，下完照常写入缓存，只有关闭服务器页（`Dispose`）才中止。下载失败或拿到的不是图片时，同一地址 5 分钟内不再请求（调用方取消不算失败），不是 PNG / JPEG 或尺寸过大的封面会记一条带 URL 的 `[Sonolus] Cover download failed` 日志；解码与取色复用曲库的 `JacketThumbnails` |
| `App/UI/Server/SonolusPreviewPlayer.cs` | 试听：下载 preview（没有就不试听；单次最多 4 MiB，放不下整首歌），按音乐音量循环播放并淡入淡出；也可从给定秒数起播（这时整段下载）。按 64 KB 一片下载（`SonolusPreviewSlice`）：第一次请求 `Range: bytes=0-65535`，按预定的 DSP 时间起播；播到离已到部分的结尾 0.5 秒时请求下一片，把已到的字节写成一个新的播放副本解码，在另一个 AudioSource 上按同一采样位置预约接上；最后一片到了就拼成完整片段存盘（校验 SHA-1）并循环。MP3 已到部分的可播时长按完整帧数计算，不用解码器给的长度（VBR 文件的 Xing 头报的是整段时长）。下一片来晚了就先淡出等待，到了从断点淡入；拿不到就播完已到部分后停下并给出原因。新的一片没让可播时长增加（如 MP3 中间有坏帧）时也这样停下，不再往下要；增加不到 1 秒时，接下来一次要完剩余部分，不一片接一片地连续请求，停下再听也一样。第一片不足 0.5 秒（如 WAV），或者还全是标签（MP3 的 ID3v2、OGG 的头部页，里面有大封面时会超过一片，`SonolusPreviewSlice.IsOnlyTags`）时，先下剩余部分再播。解不开的片段留在缓存里，以后每次都直接失败，不再请求；读写本地文件出错时也不删已下好的部分。播放副本放在缓存目录的 `playing/` 下（播放中的文件不能在所有系统上被替换，也不计入缓存上限），换片、停止或加载失败后删除，启动后第一次写入时清掉上次残留的。停止试听（包括隐藏详情页）只停播放，已发出的那一片照常写进缓存，之后的不再请求。手动点的试听失败时详情页弹出原因 |
| `App/UI/Server/SonolusPreviewDownloads.cs` | 试听的全部请求：第一片、续片、剩余部分和整段都从这里发，顺序固定为缓存 → 进行中的同一请求 → 拒绝记录 → 服务器，到手的先写缓存再交出去。同一次试听里记住重定向后的地址，后面的片直接用；地址失效按普通失败处理，不回头重试。服务器不按规矩应答时不追着要：206 没给够（总长已知）就收下并停止；206 超出请求范围、`Content-Range` 缺失或对不上、超过 4 MiB、不是 MP3 / OGG / WAV，都按缓存名记住，服务器页打开期间不再请求这个片段，已到的部分仍能播。总长未知时，不满一片或 416 视为结尾；总长已知却回 416 时保留已到部分、停止请求。服务器忽略 Range 时第一次请求就拿到整段。网络失败、5xx、404 等不记住，下次试听再试一次。下到了却存不进缓存（如磁盘满）也会记住，否则每次打开都要重下 |
| `App/UI/Server/SonolusPreviewCache.cs` | 试听片段的磁盘缓存（`temporaryCachePath/SonolusPreview`），命名规则同封面缓存（内容符合 SHA-1 的按 SHA-1 共用，其余按完整 URL 和声明），再次打开同一谱面不再下载；只下了一部分的按自身名字存为 `<名字>.part.<扩展名>`，每到一片覆盖一次（无法按 SHA-1 校验，不跨地址共用；写成功才替换，失败时原来的部分还在），存入完整片段时删除；1.1.3 按十六进制哈希（任意长度）或按 URL 命名的旧文件同样接管；总量超过 50 MB 时先删最久没用的 |
| `App/UI/UiToast.cs` | 首页与服务器页共用的底部提示条 |

路径均相对 `Assets/Game/Runtime/OpenSekai/`。复用的曲库部件：`LibraryWidgets`（新增 `TextField`）、`LibrarySettingRows`（新增文本、数值、多选行，供高级搜索）、`LibraryModal`、`LibraryDropdown`、`VirtualListView`、`JacketThumbnails`、首页的 `HomeCardFrame`。

### 服务器排序

显示顺序就是 `servers.json` 里 `servers` 数组的顺序，没有另外的排序字段；新添加的服务器排在最后。改顺序只走 `ServerRegistry.TryReorder`（「移到最前」是 `TryMoveToFront`），传入的顺序必须恰好包含现有的每个服务器一次，否则整个拒绝。

- **浮起**：在卡片上按住 0.4 秒（`ServerCardDrag.HOLD_SECONDS`，复用 `LibraryLongPress`），少于两个服务器或卡片还没建完时不响应。按住之前手指先移动，拖动就交给列表的 `ScrollRect`，松手也不算点击。
- **拖动**：卡片跟着手指，以卡片中心所在的格子为目标位置，其他卡片滑开让位。浮起期间 `ScrollRect` 停用，手指靠近列表上下边缘时由 `ServerCardGrid` 滚动列表。浮起后别的手指点其他卡片没有反应。
- **放下**：松手后保存新顺序；位置没变就不保存。保存失败时提示原因，卡片回到原来的顺序。松手由抬起事件处理，不依赖拖动结束事件：手指浮起卡片后一直没动时不会有拖动事件。
- **取消**：返回键、离开页面、应用切到后台、系统收走触摸（`TouchPhase.Canceled`）或列表在拖动中变化时，卡片回到原来的顺序，不保存。输入模块把系统收走的触摸也报成抬起，所以 `ServerCardDrag.WasCanceled` 另外查触摸的状态。

### Sonolus 接口用法

| 页面 | 请求 |
| --- | --- |
| 添加服务器 | `GET /sonolus/info`：标题、是否提供谱面。这份应答整理成卡片（`SonolusServerInfo.CardOf`：清洗后的标题和简介、是否提供谱面和帖子、原样的 `configuration`）存进 `servers.json` 的 `card`。`configuration` 超过 64 KiB 字符就不存，记 `configurationOmitted`，设置卡提示「这个服务器提供的设置太多，无法显示」 |
| 服务器卡片（`/info`） | 平时**不请求**，公告横条、公告页和服务器设置都用 `servers.json` 里的 `card`。只有两种情况读：添加服务器（或编辑成新地址）时，以及旧版本存下、既没有 `card` 也没有 `cardRequested` 的服务器第一次打开时。后一种先记下 `cardRequested` 再发，成败都只读这一次，下次打开不再自动读。没有卡片时（那一次失败了），点「服务器设置」或打开公告页才再读；读到就存起来，之后不再读。会话里同时只有一个读取（`SonolusSession.ReadInfoAsync`），几处同时要也只发一次。这个请求不带服务器设置，所以设置卡总能打开。卡片不会自动更新，顶栏和公告页的刷新都不重读；要换新的，删掉服务器再添加。页面标题仍用保存的名称 |
| 首页栏目 | `GET /sonolus/levels/info`：`sections`（只显示 `itemType = level` 的非空栏目）、`searches` |
| 全部谱面 | `GET /sonolus/levels/list?page=n`。下一页加载失败后 10 秒内滚到底不自动重试 |
| 快速搜索 | `GET /sonolus/levels/list?type=quick&keywords=…` |
| 高级搜索 | `GET /sonolus/levels/list?type=<search.type>&<每个字段>=…`，字段与默认值全部来自服务器 |
| 详情 / 简介 | `GET /sonolus/levels/{name}`：`item`、`description`、`hasCommunity`、`leaderboards`。`GetLevelAsync` 在同一服务器会话里把详情留 5 分钟，来回打开同一谱面不重复请求；Ranked 核验走 `ReadLevelDetailsAsync`，总是重新读 |
| 社区 | `GET /sonolus/levels/{name}/community/comments/list?page=n` |
| 排行榜 | `GET /sonolus/levels/{name}/leaderboards/{lb}/records/list?page=n`，空时回退到 `/leaderboards/{lb}` 的 `topRecords`（只填 `topRecords` 的服务器只有这一个来源）。第 0 页的结果按榜单记住（包括空结果），详情页存在期间切回同一榜单不再请求；还在读时切走也会读完，切回来接着等同一次读取 |
| 公告 | 点公告横条时才请求。先看保存的卡片（见上）的 `buttons` 里有没有 `post`；有 `post` 时只请求一次 `GET /sonolus/posts/info`，取 `#ANNOUNCEMENT` 栏目，没有就取第一个帖子栏目，最多 20 条。`posts/info` 回 404 或 422（服务器没有这一页，如 UntitledCharts）时，这一次改请求 `GET /sonolus/posts/list` 第一页，并在卡片上记下 `postsFrom: list`，不论列表读没读到；以后打开公告页只请求 `posts/list`，换了地址的服务器随卡片一起清掉这个标记。其他失败（5xx、401、403、网络、本地限流）或什么都没有就到此为止，列表下说明原因，不改取列表。结果在本次打开服务器期间留在会话里。公告页的刷新（顶栏按钮，或把左列下拉超过 96 后松手）只重读这一个请求，会话里记住的公告正文照旧保留，要看服务器改过的正文得重新打开服务器；不重读 `/info`，读取中再刷新不发 |
| 公告正文 | `GET /sonolus/posts/{name}`：只看应答结构（`item` 是对象），不核对它自报的名字，标题用列表里的。按名字记在会话里（最多 32 条），进行中的请求也共用：来回切换帖子不取消、不重发。名字是 `.`、`..`、`info`、`list` 的帖子不列出（会撞上别的路由），`.` 和 `..` 也不会出现在任何请求路径里。帖子接口遇到重定向就报错，不跟随 |
| 下载 / 试听 / 封面 | 跟随 SRL 的 `url`，以 `/` 开头的相对服务器地址（含前缀）拼接 |

#### 下拉刷新

服务器里能刷新的列表都可以下拉刷新（`PullToRefresh`）：把列表拉过顶端约 96 再松手。每次下拉只做一次刷新，刷新的东西就是正在看的那个列表，这个列表还在读取时（包括正在加载后面的页）再下拉不发请求，也不打断正在读的那一页。

**刷新不先清空**：请求发出后只弹提示「正在刷新…」，原来的内容留在屏幕上，新数据到了才整个替换。刷新失败时原内容、已加载的页和「加载更多」都不变，只弹提示「没能刷新：…」，不自动重发；这时已经切到别的页签或离开页面的，不弹提示。公告页读到的结果带 `PostsError`（帖子没读到）时，也按刷新失败处理。

**失败后不自动再读**：第一次读取失败时显示原因和「重试」。之后从谱面页返回、来回切「首页」「全部谱面」「搜索结果」、点详情的页签或重新选这个榜单，都只显示这个失败，不发请求；再读只能点「重试」或刷新。读成功过的列表也一样：从首页切回来显示原来的内容，不再请求；只有服务器设置和上次请求它时不一样，才在下次显示时重读一次（改过又改回来不算）。

**切走不打断正在读的内容**：谱面列表的某一页还在读时切到「首页」，它照常读完，切回来直接显示或接着等；这期间的结果和失败都不影响首页，也不弹提示。排行榜的第一页同样如此（`SonolusLevelPage.ReadFirstRecordsAsync`），每个榜单同时最多一次读取。新的搜索会取消上一次的列表请求，离开页面会取消这个页面的全部请求。

**冷却**：下拉和顶栏刷新按钮共用一个冷却。同一个列表从上次请求（打开时的读取也算）起 10 秒内不能再刷新，只弹提示「刚刚刷新过，N 秒后才能再刷新。」（`SonolusSession.CanRefresh`、`REFRESH_COOLDOWN_SECONDS`）。冷却按列表分开记：首页、谱面列表、公告列表各一个，详情、评论、排行榜按谱面各一个；记在会话里，离开页面再回来不重置，离开服务器才清掉。加载失败后点「重试」不是刷新，不等冷却。

| 列表 | 刷新的内容 |
| --- | --- |
| 首页栏目、谱面列表 | 和顶栏刷新按钮一样：首页重读 `levels/info`，列表从第一页重读 |
| 详情的「简介」页签 | 和顶栏刷新按钮一样，绕过详情缓存重读 `levels/{name}`；读取中再点按钮也不发 |
| 「社区」页签 | 评论从第一页重读 |
| 「排行榜」页签 | 只从第一页重读当前榜单（空时照旧回退 `topRecords`）；记住的其他榜单第一页不动，切过去不再请求 |
| 公告页左列 | 和公告页的刷新按钮一样：重读帖子列表，记住的正文不动（见上表「公告」） |

刷新详情后榜单有变化时，正在看的榜单还在就继续显示它，不管它挪到了第几个；不在了就清掉它的记录和分页状态，停在「榜单有变化。」，点「查看」或再点页签才读剩下的第一个榜单。

都不重读 `/info`。服务器列表和高级搜索卡不请求服务器，没有下拉刷新。

谱面卡上的内容只取自列表应答和本地记录，不为它多发任何请求：

- **RANKED**：按 `ChartRankCache.IsRankedLevel` 从列表数据直接算（Sbuga 与 sonolus.sekai.best 全部、UntitledCharts 的精选与聚光推荐、社区名单），与详情页一致。UntitledCharts 的判定以谱面名为键（`ChartRanks/<名称>.json`）。名称现在是 `UnCh-` 加 32 位十六进制，正则放宽为 `UnCh-` 后跟 1 到 64 个小写字母、数字、`_` 或 `-`（首字符不能是 `_` 或 `-`），格式变了也不会让 Ranked 整体失效；字符集只留在任何文件系统上都安全、且不会只差大小写的字符，现有的判定文件照旧有效。
- **已下载与 AP / FC**：曲库缓存里每个曲包的 `sonolus-source.json` 记了服务器和谱面名，按它匹配本服务器的谱面；同一谱面有多份时取最好的 AP / FC，成绩来自内存中的游玩记录汇总。下载索引（`sonolus-downloads.json`）认得的副本也算已下载。从详情页返回时重新匹配。只临时游玩、没有下载的谱面没有本地曲包，不显示 AP / FC。

`pageCount < 0` 的服务器按 cursor 分页。提交的高级搜索条件按服务器保存在 `servers.json` 的 `advancedSearch` 中，打开表单时按服务器当前声明恢复。高级搜索支持 `text`、`textArea`、`slider`、`toggle`、`select`、`multi`；其它类型（如 `serverItem`）不显示也不发送。字段的 `description`（服务器写的说明）以纯文本显示在该行下面，高级搜索和服务器设置都一样（`LibrarySettingRows.AddNote`）。同一表单里 `query` 重名时只保留第一个；空名和客户端自己会发的参数（`type`、`page`、`cursor`、`localization`）丢掉。`keywords` 不算保留名：客户端只在快速搜索时自己加它，服务器的高级表单常声明它（#KEYWORDS）。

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

**分页终止**：「全部谱面」和搜索结果在一页不足一屏时会立刻请求下一页，所以除了服务器的最后一页，下面任一情况也停止翻页：这一页没有新谱面（按 `name` 去重后为空，含空页）、cursor 和发出去的一样、已列出 5000 首（`LIST_ITEMS`）。在服务器的最后一页之前停下时不显示页码（避免「第 2 / 100000 页 · 已全部加载」），到 5000 首时提示「只列出前 5000 首，请用搜索缩小范围」。打开服务器时请求 `levels/info` 和 `/info` 各一次；`levels/info` 加载失败时隐藏「筛选」。评论和记录的「加载更多」同样要求 cursor 前进，且最多 1000 条（`DETAIL_ROWS`）。

**封面尺寸**：只有魔数还不够，解码前先读尺寸（PNG 的 IHDR、JPEG 的第一个 SOF，`ImageBounds`），边长超过 4096 或超过 8M 像素的封面当作下载失败，按失败记忆在一段时间内不再请求，也不存盘。缩略图生成时再查一次文件头（覆盖已装曲包的 `jacket`），Android 解码器还会先用 `inJustDecodeBounds` 读尺寸；像素缓冲的大小用 `checked` 计算。

**服务器文本当纯文本显示**：承载服务器文本的标签关掉 TMP 的 `richText`（`ServerWidgets.ServerLabel`、`Chip(richText: false)`、高级搜索的 `LibrarySettingRows.PlainText`、榜单下拉框、状态行、服务器列表、详情页显示引擎名的状态行、`UiToast`），`<b>` 之类原样显示。本地文案不受影响，二十多处本地文字依赖富文本。解析层只去掉换行和制表符以外的控制字符，不转义 `<` 和 `>`，避免改动谱面名、URL 和写进曲包的标题。已下载谱面在曲库里显示的标题不在这一批的范围内。

### 重定向

`SonolusClient.SendAsync` 把 `redirectLimit` 设为 0，自己跟随 301 / 302 / 303 / 307 / 308：每一跳都是一次独立请求，先过目标域名的闸门（并发、令牌桶、暂停），429 / 503 记在给出它的域名上，而不是最初请求的域名。最多 5 跳，超过就当作「服务器重定向次数过多」。可以换域名（媒体放在 CDN 的服务器常这样），但不能从 HTTPS 降到 HTTP；没有 `Location` 或目标没有主机名（如 `https:///x`）也算失败。大小上限和超时属于整次下载，不是每一跳：第一跳按请求自己的超时定下截止时间，之后每一跳只拿剩下的秒数，没有剩余就不再发出；重定向读到的字节从后面各跳的上限里扣掉（编辑器的 curl 后端读完响应头就结束这一跳，不读重定向的正文）。重定向那一跳不报告进度，进度条只跟着真正给出文件的那一跳走，不会在读重定向正文的后端上先满再跳回开头。编辑器的示例应答（`CaptureResponder`）每一跳都会映射，所以重定向到的地址也能用本地文件代替，不会真的联网。下载到文件时每一跳新建 `DownloadHandlerFile`，中途失败删掉写了一半的文件。

编辑器（curl 后端）里已确认：`redirectLimit = 0` 时 302 返回 `responseCode = 302`、`result = ConnectionError`、错误「Redirect limit exceeded」，`Location` 头可以读到，所以先看状态码再判断连接错误。Android 的 `UnityWebRequest` 后端是否同样给出状态码和 `Location` 还要真机确认；如果不是，重定向会表现为连接错误。

### 公告与支持提示

谱面首页最上面的公告横条（`SonolusNoticeBar`）一直显示，内容来自保存的卡片，进入服务器时不请求 `/info`。显示简介的前两行，和 Sonolus 客户端在服务器首页显示的一样：空行去掉，只取前两行，逐行扫描取够两行就停，后面的内容不加省略号（右侧箭头已表示还有更多），只有一行长到放不下时才以省略号结尾，按纯文本显示。没有简介时，服务器提供帖子就显示「这个服务器没有写简介，点这里查看公告。」，不提供就显示「这个服务器没有写简介。」。没有卡片（旧存档那一次读取失败）时显示固定的「点这里查看服务器简介和公告。」。简介是添加服务器时的版本，服务器后来改了也不更新（[审查 P1-1](../plans/sonolus-review-2026-12-09/review-1.md#p1-1-每次进入服务器都会请求-info失败后还会反复重试g-m-c)）。点横条打开 `SonolusAnnouncementsPage`。左列第一项是「服务器简介」（`/info` 的标题和简介），下面是服务器的公告；右侧显示选中项的正文，全部按纯文本显示，不显示横幅和缩略图。

公告取哪些帖子，按服务器自己的分类来（2026-12-08 实测）：

| 服务器 | `posts/info` | 公告页列出 |
| --- | --- | --- |
| Next SEKAI 官方服 | `#ANNOUNCEMENT`、`#POST`（玩家发帖）、`#REVIEWING` | `#ANNOUNCEMENT` 栏目的 3 条，不混入玩家帖子 |
| UntitledCharts | 422 | 第一次改读 `posts/list` 第一页并记下，以后只读 `posts/list`（见[审查 P1-3](../plans/sonolus-review-2026-12-09/review-1.md#p1-3-打开公告时会自动请求第二个帖子接口g-m-c)的修复记录） |
| Sbuga | `#COLLABORATION` | 这个栏目（联动曲目页） |
| sonolus.sekai.best | `#NEWEST` | 这个栏目 |

**链接**：正文里的 http / https 地址（去掉句末标点，去重，带账号信息的不要，超过 2048 字符的不要，最多 8 个）按解析后的形式（`Uri.AbsoluteUri`）列在正文下面，显示的和交给浏览器的是同一个字符串。点一下只打开 `SonolusLinkPanel`：第一行单独显示主机名（`IdnHost`，国际化域名显示成 ASCII，长地址也遮不住它；http 链接注明「未加密」），下面是地址，玩家再选「复制链接」或「在浏览器打开」（`Application.OpenURL`）。服务器文本里改变文字方向的字符（U+061C、U+200E、U+200F、U+202A–U+202E、U+2066–U+2069）在解析时和控制字符一起去掉。游戏不认哪条是捐助链接，也不在别处放链接。

**支持提示**：从服务器列表打开一个 Sonolus 服务器时（`ServerScreen.OpenServer`），`ServerSupportHints` 记下今天；同一天再打开不算。到第 5 个不同的日子，底部提示卡显示一次「这已经是你第 5 天访问这个服务器了，它由第三方运营，维持服务需要成本。如果你喜欢这里，可以点开首页顶部的公告，了解怎样支持他们。」（分两行，卡片宽度随最长一行；换行规则和其他提示条一样，见 `UiToast`），9 秒后消失，不弹窗、不带链接。每个服务器一生只提示一次，按地址记（改名、删掉再加回来都不重来），最多记 256 个服务器。设置「画面 → 系统 → 服务器支持提示」（`ApplicationLocalSettings.ShowServerSupportHints`，默认开）关掉时照常计天，但不提示，也不算用掉；重新打开后下次进入时补上。截图工具打开服务器时换成一个临时文件里的记录（预先记好前 4 天），这次打开正好是第 5 天，拍下提示条（`-sonolus-support-hint`），不碰玩家自己的天数；提示卡消失后再拍首页。

### 服务器设置

谱面首页顶栏的「服务器设置」（筛选和刷新之间）打开服务器在 `/info` 的 `configuration.options` 里声明的选项，用的是高级搜索那张卡（`SonolusSearchPanel`，`settings: true`），字段类型、默认值和重名规则相同；`keywords` 在这里也算保留名，因为设置会跟着快速搜索一起发。选项来自保存的卡片，打开时不请求。没有卡片时点按钮才去读，读完再打开；正在读（包括旧存档第一次打开时那次）时点按钮会等它读完，不发第二次；读到前离开了首页就不打开，读失败提示一次，不自动重试。服务器后来增删的选项要删掉服务器再添加才看得到。服务器没有可显示的选项时提示「这个服务器没有提供设置」。表单在第一次打开时才构建，之后再打开只填回保存的值，不重建。整张表单（高级搜索也一样）最多 512 个多选按钮，超出的不显示，表单末尾提示「服务器提供的选项过多，只显示了一部分。」；每个选项的说明最多 4 行、400 字。

点「保存」后：只保存和默认值不同的那几项，按服务器存进 `servers.json` 的 `configuration`（`{ "type": "#configuration", "values": { … } }`），改名和同地址编辑保留，换地址清掉；全是默认值就删掉这一项，什么也不发。转义后的总长超过 2048 字符（`SonolusClient.MAX_CONFIGURATION_QUERY`）就不保存，提示「服务器设置太长，没有保存。」；以前存下的超长设置在打开服务器时不发送。之后 `SonolusClient.Configuration` 把这些参数加在除 `/info` 以外的每个接口请求上（`levels/info`、列表、详情、评论、记录、帖子），请求自己带的同名参数优先；下载文件不带。

保存的值和正在用的一样时什么也不做，不清缓存，也不发请求。真的变了：清掉客户端记住的详情；在首页就重读首页栏目，读过的列表等切回去时再读；在列表里只从第一页重开列表，首页等切回去时再读；已读到的公告保留。服务器列表里「编辑」卡上有「清除服务器设置」（只在存过设置的 Sonolus 服务器上出现），只改本地列表，不发请求，用在设置卡本身打不开的时候。

2026-12-09 实测：UntitledCharts 有关卡背景、评定谱面（未评定 / 精选 / 聚光推荐）、显示服务器资源按钮，英文和土耳其语下另有一个 UwU 选项，中文请求时服务器不提供；Sbuga 有显示剧透谱面和关卡背景；sonolus.sekai.best 有剧透内容（乐曲 / 卡牌）；Next SEKAI 官方服没有选项。段位（`DanSongPreparation`）、Ranked 核验（`ChartRankLookup`）和添加服务器时的探测用自己的客户端，不带这些设置。

### 下载与入库

接受 NextRUSH+（`NextRUSH_P`）、Sbuga Next RUSH（`next-rush`）和 Next SEKAI 引擎（官方服的 `coconut-next-sekai-1`，以及其他服务器以上游仓库名 `next-sekai` 提供的同一引擎，例如 sonolus.sekai.best 的 v2.17.1，比内置的 v2.19.0 旧，关卡数据同为 v13）。Next SEKAI 引擎的谱面在读取音乐前使用游玩加载器检查普通谱，详情页会显示音符高度等具体限制；带动态舞台的谱面在 `NextSekaiEngineSwitch` 打开时（默认打开）跳过这一检查，交给 Next SEKAI 引擎游玩；关闭开关时这类谱面仍按「动态舞台」拒绝。其它引擎在详情页标明原因并禁用下载。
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

依次输出：服务器卡放大 0.35 / 0.70、点进后的列表、添加服务器卡，再直接打开 UntitledCharts（只用于截图，不写进服务器列表）的支持提示条、首页（含公告横条）、高级搜索、服务器设置、公告（服务器简介和第一条公告）、全部谱面、第一个栏目第一首的详情（简介 / 社区 / 排行榜）、返回后的首页。

> **版权提示**：Sonolus 画面里的封面、曲名和评论来自线上服务器的第三方内容。这些截图只用于本地检查，不要提交到仓库、不要放进文档或发布说明，用完即删。要公开的画面在[示例工作区](../operations/screenshot-tools.md#示例工作区)里拍，那里用编辑器内的示例服务器。

## 验证

- `Assets/Tests/EditMode/Sonolus/SonolusProtocolTests.cs`（不联网）：地址与分享链接解析、前缀拼接与资源 URL、栏目 / 搜索表单 / 详情 / 评论 / 排行榜解析、分页、文本常量、引擎判断、manifest 映射、媒体文件头、服务器列表的保存与恢复，以及[不可信输入的上限](#不可信输入的上限)（超量条目截断、超长字符串与控制字符、`pageCount` 越界）。
- `RemoteCoversTests`：尺寸过大的封面不存盘、被记住；PNG / JPEG 文件头的尺寸读取。
- PlayMode `SonolusBrowseTests.PullingTheLevelsDownSearchesAgain`、`PullingATabDownRefreshesWhatItShows`：下拉不够远不刷新；列表下拉从第一页重读，详情三个页签各自重读简介、评论、排行榜，读取中再下拉不发，上次请求后 10 秒内下拉不发。
- PlayMode `SonolusBrowseTests.AHomePageThatFailsKeepsWhatItShowedAndIsNotAskedAgainByComingBack`、`RefreshingTheLevelsKeepsThemUntilTheNewPageComes`、`ComingBackToAllLevelsAsksNothing`、`RefreshingATabKeepsItsRowsAndAFailureIsNotAskedAgainByTapping`、`LeaderboardsThatChangeWithTheDetailsAreNotAskedForByThemselves`、`ASearchUnderWayGoesOnBehindTheHomePage`、`ALeaderboardBeingReadIsNotAskedForAgainByComingBack`，`SonolusAnnouncementsTests.AFailedRefreshKeepsThePosts`：刷新等待中和失败后旧内容都在；失败后往返、点页签、重选榜单不发请求；加载后面的页时下拉不发也不打断；刷新一个榜单不影响其他榜单；榜单变化后不自动请求；列表或榜单还在读时来回切换不重复请求。
- PlayMode `SonolusBrowseTests`：cursor 不前进、整页重复或空页时停止翻页，列表停在 5000 首；有保存卡片的服务器打开时只请求 `levels/info` 并直接显示卡片里的简介，返回首页不补请求，栏目最多 20 张卡；旧存档第一次打开读一次 `/info` 并存下，期间点服务器设置不重发，失败后这次和下次打开都不自动重试，只有点了才再读；公告横条去掉空行、排在栏目上面，点开公告页不再请求；保存的服务器设置随下一次请求发出，默认值和没变的值不发；设置表单按预算构建、只保存改过的字段；选项的说明显示在该行下面；超过 4 MiB 的试听只下载一次；服务器标题、标签和作者按纯文本显示。
- `SonolusProtocolTests` 的公告部分：`buttons` 里的 `post`（最多看 64 个）、帖子列表与详情的解析（去重、缺名丢弃、保留名丢弃、没有标题用名字、条数和扫描上限）、`#ANNOUNCEMENT` 栏目或第一个帖子栏目的挑选、链接提取（按解析后的形式、长度上限）、改变文字方向的字符被去掉。`SonolusLevelDetailsCacheTests.InfoGoesWithoutSettingsAndPostsAreOneRequestEach`：`/info` 不带设置，公告只请求一次 `posts/info`，`.` 和 `..` 的帖子名不发请求。`AMissingPostHomePageFallsBackToTheListOnceAndIsRemembered`（本机回环服务器）：`posts/info` 回 422 或 404 时只再请求一次 `posts/list` 并报告给卡片记下，列表也失败时照样记下；记下后只请求 `posts/list`；500、403、401 不改取列表；服务器自己在 `/info` 里写的 `postsFrom` 不算数。
- `SonolusProtocolTests` 的服务器设置部分：`configuration` 解析成表单（重名保留第一个，`keywords` 和客户端参数丢掉，没有 `configuration` 的旧服务器没有选项），设置按服务器保存、改名保留、换地址清掉、存默认值即删除。`SonolusLevelDetailsCacheTests.ServerSettingsGoWithEveryRequestAndChangingThemForgetsKeptDetails`：设置加在列表和详情请求上，同名时请求自己的参数优先，改设置后详情重新请求。
- `ServerSupportHintsTests`：同一天多次只算一天，第 5 天提示一次、之后不再提示且重启后仍记得，关掉提示时只计天，地址大小写和末尾斜杠视为同一个服务器，坏文件从零开始。
- PlayMode `SonolusAnnouncementsTests`：简介在前、公告在后，服务器文本不按富文本解析；点链接只打开链接卡，返回键先关卡；公告正文按会话记住，来回切换不重发，同一次访问再开公告页不再请求；刷新（按钮或下拉）重读帖子列表、不重读 `/info`，也不重读记住的正文，下拉不够远不刷新，读取中再刷新不发，冷却内按钮和下拉都只弹提示；帖子读取失败时简介照常显示，列表下说明原因。
- `SonolusRequestGateTests`：重定向逐跳过闸门、共用一个超时、不降到 HTTP、目标必须有主机名、重定向那一跳不报告进度。
- PlayMode `ServerCardOrderTests`、EditMode `SonolusProtocolTests.TheOrderOfTheServersIsSavedWithEverythingTheyKeep`：服务器排序，见[测试说明](../operations/testing.md)。
- `ServerEditPanelTests.AServerThatOffersNoChartsIsNotAdded`：`buttons` 为空的服务器不添加，卡片留着并说明原因。`SavedServerSettingsAreClearedFromTheEditCardWithoutARequest`：编辑卡上清除服务器设置，不发请求。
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
