# OpenSekai 代码审查报告（2026-12-07，Sonolus 服务器）

审查基线是 `dev` 上的 `efeae727`（`8fe9c88f` 之后的下一个提交），只审**游戏作为客户端访问第三方 Sonolus 服务器**的部分：HTTP 接口、地址与限流、封面/试听/谱面下载、磁盘缓存、入库、以及界面侧的请求行为。`Assets/Game/Runtime/OpenSekai.Core/NextSekai/Sonolus*.cs` 是本地谱面解释器，与服务器无关，不在本轮范围；WebView 原生的导航白名单与下载重定向按[服务器使用指南](../../guides/server-chart-downloads.md)单独验收，本轮只复核了 iOS 下载记录的删除语义。

判定口径按需求固定：**服务器完全不可信、不可预测**；**避免任何重复与过度请求**是硬要求；**信息准确性优先级不高**——凡是为「显示更准 / 状态更准」而多请求、多重下、多校验的地方都算问题。规格以[服务器页面](../../architecture/server-screen.md)为准，代码与文档冲突时按「少请求 + 不可信服务器」判断哪边该改。

方法：拆成 5 个不相交模块，每个模块一名独立审查员并行审（互不可见），主代理做模块划分、覆盖率核对、逐条复核与去重。共核对 **22 个生产文件、约 9 100 行**，全部读完；关键结论由主代理回到代码行复核（下表「复核」列：✔ 主代理看过代码，○ 仅为审查员结论）。

## 结论摘要

**2 项 P1、17 项 P2、23 项 P3。** 两次未发布提交的方向都对，但都没闭合：

- `8fe9c88f`：封面与缩略图共用配额、封面用访问时间标记、网页下载「先确认再删」、iOS 查询释放——达成。**但旧曲包校验结果只写内存不落盘**，重启后每次进详情都重算（本地 CPU，不发请求），直到 `efeae727` 的 `RecordRepairCheck` 才补上；`CommitPublication` 又把「封面没下到」记成「封面已匹配」。
- `efeae727`：SHA-1 共用、1.1.3 接管、整秒时间戳、批量一次 trim、`Settled` 语义——达成。**但去重只做在磁盘层**：并发的 `_pending` 仍按 URL 作用域键去重，同一份字节的两个签名 URL 同屏下两次；**接管来的封面没有标使用**，下一次 trim 先删它，等于又重下；**复用入口绑死在 NeedsRepair**，「更新」与「文件被删」仍整包重下，最多 256 MiB 的没变音乐也重下。

优先处理顺序见最后一节。最该先动的是 P1-1（一行范围检查）和 P2-1 / P2-2（都是「一次用户操作多打一次服务器」的直接来源）。

## 一、问题清单

| 级 | 问题 | 位置 | 模块 | 复核 |
| --- | --- | --- | --- | --- |
| P1 | 评论 `time` 越界抛异常，评论页签永久卡住 | `SonolusModels.cs:584-589` | M2 / M5 | ✔ |
| P1 | 应答解析与首页建卡都没有数量上限，8 MiB JSON 可放大到 OOM / ANR | `SonolusModels.cs:94-114/181-192/218-244/388-398/577-591/614-629`、`SonolusBrowsePage.cs:676-730` | M2 / M5 | ○ |
| P2 | 探测「应答了但失败」（429 / 503 / 5xx / 超限 / 本地限流）被判成网站，Sonolus 服务器被静默存成网页服务器 | `ServerAddressClassifier.cs:86`、`ServerAddPanel.cs:179`、`SonolusRequestGate.cs:49-53` | M1 / M2 | ✔ |
| P2 | 音乐下载固定发两次 GET：先探测文件头再整包重下 | `SonolusClient.cs:219/223`、`:264-283` | M1 / M5 | ✔ |
| P2 | 服务器给的地址没有边界：跨域绝对 URL 直接请求并带自己的 UA、重定向可降级到 HTTP / 跨 host、429 的 backoff 记在原 host 上 | `SonolusServerAddress.cs:185-214`、`SonolusClient.cs:322-326/371-374` | M1 | ✔ |
| P2 | 「更新」与「已装文件缺失」不复用已通过校验的部分，重下最多 256 MiB 未变音乐 | `SonolusLevelInstaller.cs:297-303` | M4 | ✔ |
| P2 | `.pending` 与索引同时不可用时，之后每一次安装都失败，且没有路径能修好 | `SonolusLevelInstaller.cs:662-663/735-740` | M4 | ✔ |
| P2 | iOS 上导入失败会删掉已下好的压缩包，只能整包重下 | `ServerChartDownloads.cs:198-203` | M4 | ✔ |
| P2 | 封面并发去重键是 URL 作用域，同一份字节的不同签名 URL 并发下两次 | `RemoteCovers.cs:177/193` | M3 | ✔ |
| P2 | 接管的 1.1.3 旧封面没有标记使用，下一次 trim 先删它 → 又变回下载 | `RemoteCovers.cs:235-245` | M3 | ✔ |
| P2 | 取消即中止在途下载（隐藏页面 / 视口滑出 / 详情页 `!_cover.enabled`），回来重下 | `RemoteCovers.cs:209-219`、`SonolusBrowsePage.cs:231`、`SonolusLevelPage.cs:464` | M3 / M5 | ✔ |
| P2 | 列表失败后每个滚动事件都重发一次（无冷却、无负缓存） | `SonolusBrowsePage.cs:517-526/547-549` | M5 | ✔ |
| P2 | 分页没有终止保证：一页不足一屏自动连发、cursor 不前进、无去重无上限 | `SonolusBrowsePage.cs:488-492/512/547`、`SonolusModels.cs:491-494` | M2 / M5 | ✔ |
| P2 | 服务器可把整首歌当试听：打开详情自动整首下载，50 MB 只放两首后互相淘汰 | `SonolusPreviewPlayer.cs:22/49/109`、`SonolusLevelPage.cs:837` | M3 | ✔ |
| P2 | 封面只验 8 字节魔数就入库，尺寸不受限（远端可控解码 OOM） | `RemoteCovers.cs:251`、`Assets/Game/Runtime/OpenSekai/App/UI/AndroidImageDecoder.cs:77-87` | M3 | ○ |
| P2 | 封面失败不记忆，卡片回收或重进页面就再下一次；8 MB 上限还小于安装器的 16 MB | `RemoteCovers.cs:251-276` | M3 | ○ |
| P2 | 高级搜索表单完全由服务器决定：`query` 重名即崩，默认值无上限且原样发送并落盘 | `SonolusModels.cs:335-342/388-398`、`SonolusSearchPanel.cs:108/316/181-185`、`ServerRegistry.cs:197-224` | M2 / M5 | ○ |
| P2 | `servers.json` 损坏时静默清空，下一次保存即覆盖，原文不可恢复 | `ServerRegistry.cs:310-346/370-382` | M2 | ○ |
| P2 | Ranked 核验在「请求根本没发出去」时也锁 10 分钟 | `ChartRankLookup.cs:97-114` | M1 | ✔ |
| P3 | `/sonolus/info` 每个会话都重问一次，添加时的结果还被丢弃 | `SonolusClient.cs:76-79`、`ServerAddPanel.cs:159`、`SonolusBrowsePage.cs:328-331` | M1 / M2 / M5 | ✔ |
| P3 | 详情页 `coverChanged` 也比较 `Hash`，用请求换新鲜度 | `SonolusLevelPage.cs:458-467` | M5 | ✔ |
| P3 | 试听被 `OnHidden` 取消，来回切页重下同一段音频 | `SonolusLevelPage.cs:261-266` | M5 | ✔ |
| P3 | 手机上搜索框失焦即发一次搜索请求 | `SonolusBrowsePage.cs:130-136` | M5 | ○ |
| P3 | trim 只保护最后写入的一个，超配额时会删仍在屏幕上的封面；trim 与读取无互斥，失败被缓存成永久占位 | `SonolusCoverCache.cs:194-208` | M3 | ○ |
| P3 | 1.1.3 里非 40 位裸哈希命名的旧文件（`u<fnv64>.img`、`url-…`）永远不被接管 | `SonolusCoverCache.cs:72-76`、`SonolusPreviewCache.cs:39-59` | M3 | ○ |
| P3 | 接管失败静默且旧文件留占配额；原子写的 `.tmp` 残留在 trim 里既不计也不删 | `SonolusCoverCache.cs:94-97/174/183` | M3 | ○ |
| P3 | 非 SHA-1 的声明 hash 被当成可校验：首次安装必弹「校验失败」，修复还要多下一次 | `SonolusLevelInstaller.cs:929-935` | M4 | ✔ |
| P3 | 封面没下到也记成「已匹配」，修复 / 更新会把旧封面丢掉且不再补 | `SonolusLevelInstaller.cs:398-402/1005-1007` | M4 | ○ |
| P3 | 取消落在入库拷贝期间：包其实已入库，页面按「已取消」处理且不刷曲库 | `SonolusLevelInstaller.cs:618-623`、`SonolusLevelPage.cs:757` | M4 | ○ |
| P3 | 超长曲名让目录名超限：安装必失败，每次重试都重下整包 | `SonolusLevelInstaller.cs:788-789` | M4 | ○ |
| P3 | `Imported?.Invoke()` 在 try 之外，订阅者抛异常会吞掉成功提示 | `ServerChartDownloads.cs:225` | M4 | ○ |
| P3 | `rating` / `version` / `limit` 无范围检查，坏的 `playLevel` 会写进 `manifest.json` | `SonolusModels.cs:140-142`、`SonolusLevelInstaller.cs:793` | M2 | ○ |
| P3 | 相对资源 URL 可用 `..` 拼出前缀之外的路径（与地址解析规则不一致） | `SonolusServerAddress.cs:198-213` | M1 | ✔ |
| P3 | Ranked 核验请求不可取消，离开页面后仍占闸门槽位到 20 秒超时 | `ChartRankLookup.cs:128-129` | M1 | ✔ |
| P3 | UntitledCharts 名称格式一变，Ranked 静默全失效且一次请求都不发 | `ChartRankCache.cs:37/67-68/96-98` | M1 | ○ |
| P3 | `www.opensekai.com` 会先被探测一次，重定向后实际打到 opensekai.com | `ServerAddressClassifier.cs:89-91` | M1 | ○ |
| P3 | 服务器列表重建一帧抽干，且不取消进场动画（动画期间改列表会连续 MissingReference） | `ServerListPage.cs:152-155/163-166` | M2 | ○ |
| P3 | 详情缓存 64 条时整体清空（非 LRU），同一会话开过 64 首后回到前面会重发 | `SonolusClient.cs:122-125` | M5 | ✔ |
| P3 | 详情 `description` / `leaderboards` 无上限（几 MB 简介、几千榜单在建下拉时爆量） | `SonolusLevelPage.cs:499-503/1049-1061` | M5 | ○ |
| P3 | 下载完成后 body 至少多一份托管拷贝，音乐再解 PCM（待真机确认音频 `data` 是否非空） | `SonolusClient.cs:209/226-230` | M1 | ○ |
| P3 | 评论 / 排行榜「加载更多」无总条数上限（用户驱动，服务器可让它永远还有下一页） | `SonolusLevelPage.cs:997-1017/1116-1177` | M5 | ○ |
| P3 | 文本字段无长度 / 控制字符过滤，超长 title / tags / content 直接进 TMP 测量 | `SonolusModels.cs:650-654` | M2 | ○ |

编号规则：同级别按本表自上而下计数（P1-1…P1-2、P2-1…P2-17、P3-1…P3-23），后文的 P2-n / P3-n 都指这个序号。

## 二、服务器负担：请求次数实测

限流前提：全局闸门按 host 4 并发、令牌桶 30、每秒补 4；封面另有 2 并发、每秒 2。下列次数是「按代码路径 + 参数推算」，没有联网实测。

| 操作 | 请求 | 重复 / 可省 |
| --- | --- | --- |
| 添加服务器 | `GET /sonolus/info` ×1（判网站时 0） | 已存在地址也先探测一次才拒绝（P3）；探测结果被丢弃 |
| 打开服务器首页 | `/info` ×1 + `/levels/info` ×1 + 视口内封面 ≤ 卡片数 | `/info` 只为顶栏标题（P3）；每次重进都重新来一遍 |
| 切「全部谱面」 | `levels/list?page=0` ×1 + 首屏封面 | 首页那批封面的在途下载被取消，同批谱面重新下（P2-9） |
| 滚到底（每屏） | 1 页 `levels/list` | 一页不足一屏时会连发多页；失败后每个滚动事件都重试（P2-11 / P2-10） |
| 进详情 | `levels/{name}` ×1 + 封面 0–2 次 + 试听 0–1 次 | 封面可能先发一次又被取消重发（P2-9）；试听可能是整首歌（P2-12） |
| 返回再进同一谱面 | 详情 0 次（5 分钟缓存） | 缓存满 64 条会整体清空 |
| 临时游玩 | 谱面 ×1 + 音频 ×2（探测 + 整包）+ 封面 0–1 | 音频两次 GET 是固定浪费（P2-2） |
| 下载 | 谱面 ×1 + 音乐 ×1 + 封面 0–1（封面缓存命中即 0） | 符合预期 |
| 更新 | 谱面 ×1 + 音乐 ×1 + 封面 0–1 | 音乐通常没变却整首重下（P2-4） |
| 重新下载（NeedsRepair） | 只请求 SHA-1 不符的那部分 | 达成 `efeae727` 的意图 |

结论：**单次操作没有失控的请求风暴**（闸门与令牌桶兜住了突发），真正的浪费集中在三处——同一资源重复请求（音频探测、封面取消与去重键、`/info`）、失败后的无节流重试（列表滚动）、以及「该复用却不复用」（更新路径、已下好的 iOS 包）。

## 三、两次未发布提交的判定

### `8fe9c88f`（Sonolus 服务器部分）

意图达成：

- 封面与缩略图共用 128 MB 配额；`Trim` 的字节账把两边都算进去，删封面连带删两个尺寸的缩略图，孤儿缩略图先清，`_trimLock` 保证同一时刻只有一个 trim。
- 封面用**访问时间**标记使用、缩略图名覆盖源文件的**写入时间**，两套时间互不干扰；`VersionOf` 与 `ThumbnailsOf` 用的是同一个写入时间。
- 网页服务器下载「先确认（ack）再删文件」，ack 抛异常才 cancel；两者都失败时保留文件，避免原生记录指向已删文件。iOS 的 `_Query` 改成 `IntPtr` + `Free`，每条返回路径都释放。
- `NeedsRepair` 状态、按钮与文案、详情页打开时 `CheckLegacyInstallationAsync` 的本地校验、`KeptMismatch` 只含谱面与音乐：逻辑成立。

未闭合：

1. `CheckLegacyInstallationAsync` 只改内存里那条索引，没有落盘。重启后 `NeedsRepair` 仍是 `null`，每次进详情页都会重新哈希谱面和音乐（本地 CPU，不发请求）。这一条被 `efeae727` 的 `RecordRepairCheck` 补上——两份提交合起来才等于「每份只算一次」。
2. `CommitPublication` 改成无条件写 `Cover = level.Cover; CoverObserved = true`，而 `DownloadCoverAsync` 把任何 `SonolusException`（404、不是 PNG / JPEG、超过 16 MiB）当成「封面可选、跳过」。于是封面缺失也记成「已声明」，`StateOf` 永远是 Installed，再也不会出现「更新」去补封面，修复 / 更新时还会把旧包里的 jacket 换掉（P3）。
3. `Imported?.Invoke()` 被挪到 try 之外，订阅者抛异常会逃出这个没人 await 的 `async Task`：没有日志、没有成功提示（P3）。

另需注意：P2-1（429 被当成「服务器答了」）不是这次引入的，是 `ServerAddressClassifier` 既有语义与新闸门交互的结果，但它落在「添加服务器」这条链上，改 `8fe9c88f` 的分支时会顺手经过。

### `efeae727`

意图达成：

- 内容与声明 SHA-1 一致的封面 / 试听按 SHA-1 命名，跨地址共用；`StorePathOf` 只在字节真通过校验时才用共用名。磁盘层去重成立。
- 1.1.3 的 40 位裸哈希文件「先校验再接管」，已验证名存在时不重新下载。
- 写入时间取整秒（IL2CPP 的 `utime` 只保整秒），缩略图名不再因为一次标记使用而漂移。
- 一批下载结束后只 trim 一次（2 秒窗口），持续滚动时只扫描不删除，不产生服务器请求。
- 修复只重下不符的部分；服务器再次给出同一份字节时 `Settled`，不再询问、不再标修复、按未核验处理。`RecordRepairCheck` 写回前重读磁盘并核对 key / 目录 / `NeedsRepair.HasValue`，不丢更新；写盘失败只降级为 warning。
- 封面不再算「需要修复」。

未达成或引入新问题：

1. **去重只到磁盘层，没到请求层**：`_pending` 的键仍是 `MediaCacheKey`（URL + 声明 hash 的 SHA-256）。同一份字节的两个签名 URL、或一张走主站一张走 CDN，同屏并发就是两次 GET（P2-7）。测试 `ACoverThatMatchesItsSha1IsSharedByEveryUrlServingIt` 是 `await` 完第一次再第二次，刚好掩盖这个场景。
2. **接管来的封面没有标记使用**：`AdoptLegacy` 之后只 `StampWritten`（截断旧的 mtime），没有 `MarkCoverUsed`，还把它加进 `_marked` 让之后的命中跳过标记。它因此是 trim 里最冷的一条，下一次 trim（下一次打开页面或下一批下载后）先删它——与「接管后不再下载」的意图相反（P2-8）。试听那边同一操作调了 `MarkUsed`，对比可见漏了。
3. **接管只覆盖 40 位裸哈希这一族**：1.1.3 无 hash 的封面叫 `u<fnv64>.img`、试听叫 `url-<sha256 前 16 字节>`，`LegacyPathOf` 只认 `cover.Sha1`，这些文件既不接管也不删，升级后照样全部重下一次（P3）。
4. **复用入口绑死在 `StateOf == NeedsRepair`**：`repairing` 只在 NeedsRepair 时取已装包，而 `FindCurrentPackage` 只在 Installed 时返回包。于是「更新」（Outdated）和「已装但谱面 / 音乐之一被删」（Missing）两条路 `keptChart / keptAudio` 全为 null，谱面和音乐各重下一次（P2-4）。谱面更新时音乐几乎不变，这是当前最大的单笔浪费。文档只承诺「重新下载时复用」，所以这是可省的流量而非违约。
5. `Settled` 之后永久停在「未核验」：`Ranked` 存在但 `ScoreKey` 为空，曲库显示 Unranked，「检查」按钮变成「详情」，游戏内没有重新核验入口，只能删包重下（设计取舍，记录）。

## 四、服务器完全不可信：攻击面清单

| 输入 | 解析 / 使用处 | 后果 |
| --- | --- | --- |
| 评论 `time` 超出 `DateTimeOffset` 区间（含微秒时间戳、`1e18`） | `SonolusModels.cs:584-589` | `ArgumentOutOfRangeException` 逃出 `UniTaskVoid`，评论页签永久「正在加载」 |
| `sections[].items`、`tags`、`searches[].options`、`comments`、`records` 数量 | `SonolusModels.cs:94/181/218/388/577/614` | 8 MiB JSON 可造数十万对象；首页同步逐条建卡 → OOM / ANR |
| `searches` 字段名重复、`def` 是任意对象 / 超长字符串 | `SonolusModels.cs:315-342/388-398` | 打开服务器即崩（`IndexOutOfRangeException`）；多 MB 的 URL 与 `servers.json` |
| `pageCount` 极大 / 负数 / 非整数、`cursor` 不前进 | `SonolusModels.cs:478-495`、`SonolusClient.cs:100` | 无限翻页 + 重复条目累积；`1e300` 转成 `int.MinValue` 后按 cursor 模式处理 |
| 资源 `url` 指向别的 host、`//host`、`..` 段 | `SonolusServerAddress.cs:185-214` | 带自己的 UA 请求任意第三方；`..` 可逃出前缀（同 host） |
| 302 到 HTTP 或别的 host（最多 8 跳） | `SonolusClient.cs:322-326` | 绕过「拒绝 HTTP」；429 的 backoff 记在原 host |
| 声明 `hash` 不是 SHA-1（`sha1:…`、sha256、截断 hex） | `SonolusLevelInstaller.cs:929-935` | 首次安装必弹「校验失败」，修复多下一次 |
| 声明 SHA-1 与实际字节不符、或每次给不同字节 | `SonolusLevelInstaller.cs:349-369` | `Settled` 后不再询问（正确）；但若每次字节都变，每次修复都要重下一次 |
| 封面字节是超大 PNG（几 MB、20000×20000） | `RemoteCovers.cs:251`、`AndroidImageDecoder.cs:77-87` | 解码端无尺寸上限，浏览即 OOM |
| 封面返回 HTML / 404 / 超限 / 写盘失败 | `RemoteCovers.cs:251-276` | 失败不记忆，每次绑定或重进页面重下一次 |
| 曲名 / 作者超长 | `SonolusLevelInstaller.cs:788-789` | 目录名超 255 字节，字节全下完之后安装失败，每次重试重下整包 |
| `servers.json` 被写坏 | `ServerRegistry.cs:310-346` | 服务器列表静默清空，下一次保存覆盖原文 |

已经做对、不必再动的：缓存键只产出 `sha1-<40hex>` / `media-<64hex>`，畸形 `hash` / `url` 进不了文件名，无路径穿越；`SonolusText` 有深度上限、时间范围检查与单次 `{0}` 展开；大小上限三层校验（`Content-Length`、逐帧字节、完成后 `nativeData`）；`429 / 503` 期间请求**不发也不排队**（所以暂停结束不会有积压风暴）；取消会真的 `Abort` + `Dispose`，闸门租约不泄漏；`ReadLevelDetailsAsync` 校验服务器返回的谱面名与请求一致。

## 五、覆盖率与分工

| 模块 | 文件 | 行数 |
| --- | --- | --- |
| M1 连接与地址 | `Infrastructure/Sonolus/SonolusClient.cs`、`SonolusRequestGate.cs`、`SonolusServerAddress.cs`、`App/Server/ServerAddressClassifier.cs` | 815 |
| M2 解析与登记 | `Infrastructure/Sonolus/SonolusModels.cs`、`SonolusText.cs`、`App/Server/ServerRegistry.cs`、`App/UI/Server/{ServerAddPanel,ServerListPage,ServerScreen,ServerWidgets}.cs` | 2 841 |
| M3 媒体缓存 | `Infrastructure/Sonolus/SonolusCoverCache.cs`、`App/UI/Server/{RemoteCovers,SonolusPreviewCache,SonolusPreviewPlayer,SonolusHashMismatchPanel}.cs` | 1 066 |
| M4 下载与修复 | `Infrastructure/Sonolus/SonolusLevelInstaller.cs`、`App/UI/ServerChartDownloads.cs` | 1 230 |
| M5 浏览与详情 | `App/UI/Server/{SonolusBrowsePage,SonolusLevelPage,SonolusLevelCard,SonolusSearchPanel}.cs` | 2 974 |
| M1 追加 | `Infrastructure/Packages/ChartRankLookup.cs`、`ChartRankCache.cs`（覆盖率检查时发现的服务器请求方） | 165 + |

路径相对 `Assets/Game/Runtime/OpenSekai/`（`ChartRankLookup` / `ChartRankCache` 在 `Assets/Game/Runtime/OpenSekai/Infrastructure/Packages/`）。

支持材料（当规格读，不算审查目标）：`Assets/Tests/EditMode/Sonolus/*`、`Assets/Tests/PlayMode/{SonolusBrowseTests,ServerEditPanelTests}.cs`、[服务器页面](../../architecture/server-screen.md)、[服务器使用指南](../../guides/server-chart-downloads.md)。

交叉确认（两名审查员独立命中同一机制，已合并为一条）：探测失败被判成网站（M1 + M2）、搜索表单 `query` 重名崩溃（M2 + M5）、分页无终止保证（M2 + M5）、取消导致重下（M3 + M5）、音频两次 GET（M1 + M5 引用）。

不在范围：`OpenSekai.Core/NextSekai/Sonolus*.cs`（解释器）、`Tools/probe-sonolus.ps1` 与 `Tools/download-sonolus-chart.ps1`（开发脚本）、WebView 的 Java / ObjC 实现（只复核了 iOS 下载记录的删除语义）。

## 六、存疑与未验证

- **超时是否一定落到 `ConnectionError`**：若某平台把 `timeout` 报成非 `ConnectionError`，会走 `InvalidResponse` 分支，`MeansWebsite` 变 true——加服务器时超时会被存成网站。Unity 6 上按文档应是 `ConnectionError`，未跑真机。
- **`ProbeAudioTypeAsync` 的 catch 过滤可能不成立**：`when (header.StoppedAfterHeader && responseCode 是 2xx)`，若 `Abort()` 后某些后端把 `responseCode` 归零，过滤不匹配，`ConnectionFailure` 会冒出去，正常能播的音乐被报成「无法连接服务器」。
- **音频 `downloadHandler.data` 是否非空**：若不是，`DownloadAudioAsync` 会在 `AudioTypeOf(data)` 处抛「与文件头不一致」，临时游玩必然失败；若为空又说明 P3 的「多一份拷贝」对音频不成立。两种都必须真机确认，静态看不出来。
- **已验证缓存是跨服务器全局的**：服务器 B 只要声明与 A 相同的 SHA-1，`Find` 就直接命中、零请求（字节确实等于声明）。这是「少发请求」的取舍，也意味着某服务器修正自己字节后无法替换已缓存的 `sha1-<hash>`。
- **旧缓存超配额时接管无效**：打开页面那次 trim 用 `keep=null`，会先把最老的 1.1.3 文件删掉；真实用户缓存是否常超 128 MB 无法确认。
- **链接入口不共享详情缓存**：`ServerScreen.OpenLevelLink` 新建 `SonolusSession`，同一谱面从列表进过再走链接会再请求一次详情。
- **跨文件重复请求（本轮模块外）**：`App/Playback/DanSongPreparation.cs` 每次 `PrepareAsync` 新建 `SonolusClient` 再取详情，新 client 缓存为空，详情页刚拉过同一首也会再发一次。建议下一轮把它和 `ChartRankLookup` 一起归到「请求策略」再看。

## 七、建议的修复顺序

1. **一次改动能拿掉的重复请求**：P1-1（`time` 范围检查，一行级）、P2-2（音频只发一次请求，或 `Range: bytes=0-11`）。
2. **会误导玩家或让功能失效的语义错误**：P2-1（区分「没发出去」与「答了但不是 Sonolus」）、P2-5（恢复路径永不锁死）、P2-6（iOS 别删已下好的包）、P3-8（非 SHA-1 声明按「无 hash」处理，别弹校验框）。
3. **服务器负担的主要来源**：P2-4（把「可读的已装目录」作为 kept 的来源，而不是只在 NeedsRepair 时给）、P2-7 / P2-8 / P2-9（去重键改成已验证名、接管后标使用、区分「离屏取消」与「在途下载」）。
4. **不可信输入的上限**：P1-2（解析层数量上限 + 首页每栏目只建前 N 条）、P2-13（解析图片宽高再入库）、P2-11（分页硬上限 + 按 name 去重 + 一次手势只续一页）、P2-12（`preview` 与 `bgm` 同源按「无试听」处理）。
5. **节流与负缓存**：P2-10（失败后加冷却或改成显式「重试」）、P2-14（失败记忆）、P2-15（表单字段去重与长度上限）、P2-16（`servers.json` 隔离损坏文件）、P2-17（冷却只在真正收到应答时写）。
6. 其余 P3 按模块批量处理；`SonolusCoverCache` 的 trim 竞态与旧命名接管可以合成一次改动。

## 相关文档

- [服务器页面](../../architecture/server-screen.md)——本轮的规格依据
- [服务器使用指南](../../guides/server-chart-downloads.md)
- [上一轮代码审查（2026-12-06）](../review-2026-12-06/review-1.md)——`8fe9c88f` 修的正是那一轮的发现
