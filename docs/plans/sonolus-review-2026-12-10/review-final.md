# 试听分段、下拉刷新、同谱合并审查最终报告（review-final）

本文汇总 [review-1](review-1.md) 到 [review-5](review-5.md)，可以单独照着改。主审是 Claude Code，复核方是 DeepSeek 集群（6 名审查员）。两边都只读代码，没有跑 Unity，也没有访问真实服务器。

- **范围：** `bae13b92`（试听分段下载）、`2e084af1`（下拉刷新和冷却）、`26c96c9f`（sekai.best 全部 Ranked，并和 Sbuga 同谱合并）。
- **基线：** `dev` 的 `22330972`，行号以它为准。路径如无特别说明，都相对 `Assets/Game/Runtime/OpenSekai/`。
- **口径：** 服务器完全不可信；避免重复与过度请求是硬要求，违反的从 P2 起算；显示更准、状态更准不值得多请求；本地成绩和 Best 30 的正确性不打折扣。

**结论：** 要修 29 项，其中 P1 2 项、P2 18 项、P3 9 项；另有 2 项只记录，2 项撤销。没有剩余分歧，待决定的两件事见[用户决定](#用户决定)。

- **试听：** 服务器正常时，分段下载确实省流量；服务器不正常时，同一份数据会反复下载，最坏是每秒 4 个请求一直发到离开页面。
- **下拉刷新：** 问题集中在「先清空、再请求」，失败后内容没了，还会引出后续请求。
- **同谱合并：** 没有新增请求，但 Best 30 会算错。它还没有随版本发布，应在发布前修好，因为 `chartGroup` 一旦写进玩家的历史就很难改。

## 修复时的约束

1. 修法不能增加请求：不加自动重试，不加「分段失败就改用整段 GET」的回退，不为核对多问服务器。
2. 失败时保留已有的内容和已下载的字节。
3. 行为有变化的，同批更新 [服务器页面](../../architecture/server-screen.md)，新测试登记到 [测试覆盖范围](../../operations/testing.md)。

## 总表

| 批次 | 条目 | 内容 |
| --- | --- | --- |
| 1 | L18（P1）、M3-P1-3（P1）、L17、M3-P2-2、L19、L20、M3-P2-3、M3-P2-4 | 同谱合并与 Best 30，发布前必修 |
| 2 | L1、L2、L3、L5、L6、L7、M1-P2-4、M1-P2-6、M1-P2-8 | 试听的请求规则 |
| 3 | L4、L10、M1-P2-9、L8、L9 | 试听的本地文件 |
| 4 | L11、L12、L13、L14、L15、M2-P2-5、L16 | 刷新不丢内容、不误发请求 |

未标级别的见各条。

## 批次 1：同谱合并

### L18 [P1] 同谱对照没有冲突处理，Best 30 会重复计或错并

- 位置：`Infrastructure/Packages/SameChart.cs:74`（`Resolve`）、`:91`（`Learn`）；`App/Library/Storage/CustomMusicScorePlayHistoryStorage.cs:91`（`SummaryKeyOf`）。
- 触发：Sbuga 或 sekai.best 把同一份谱面数据放在两个谱面名下，或者把 A 曲的数据放在 B 曲名下。玩家下载或游玩。
- 后果：
  - 每局都把当时的名字写进 `chartGroup`，`Resolve` 又优先用它，所以同一个 `ScoreKey` 可以占多个 Best 30 名额，积分变多。提交前只算一个。
  - `Learn` 只保留第一个对照。错的先到，旧局就被归到别的谱面，两张谱只算一张，积分变少；曲库也按错的键查，新成绩显示不出来。
  - 错误的 `chartGroup` 已经写进历史，删掉 `SameCharts.json` 不能完全恢复。
- 修法（按[用户决定](#用户决定)简化，不做冲突状态）：
  - 归组只看对照表，一个 `ScoreKey` 任何时候只属于一张谱面；每局自带的 `chartGroup` 只用来补对照表里没有的。
  - 服务器的新回答（下载、从服务器游玩、打开已安装谱面的详情页、状态未知时的「检查」）覆盖旧对照，这就是刷新途径。都是玩家自己触发、本来就会发的请求，不新增；「检查」仍有 10 分钟间隔。
  - 摘要快照改为按 `ScoreKey` 存，归组在读取时做，对照改了可以重新分。
- 剩余风险：服务器始终给错名字时会一直归错，直到服务器改正并且玩家刷新。用户已接受。
- 改判：review-1 为 P2，review-5 改为 P1，合并 M3-P1-1；2026-12-10 按用户决定改修法。

### M3-P1-3 [P1] 旧 Sbuga 成绩缺少对照时，同一张谱在 Best 30 里算两次

- 位置：`SameChart.cs:122`（`LearnInstalled`）、`App/Library/Storage/ProfileBackupArchive.cs:28`（`Write`）。
- 触发（不需要服务器出错）：v1.1.4 及以前打过的 Sbuga Ranked 局没有 `chartGroup`。玩家后来在 sekai.best 打同一张谱，而且属于下面任一情况：换设备恢复了备份；或者升级前已经删掉 Sbuga 那份曲包。
- 后果：两局各占一个 Best 30 名额，Ranking Score 偏高，最佳成绩和次数也分成两份。重新下载或再打一次 Sbuga 那份，就会恢复。
- 修法：把对照表放进玩家备份。备份格式按版本核对条目数（`ProfileBackupArchive.cs:105`），要提升版本并继续接受旧备份。对照只在 `ConfirmImport` 时合并，合并时走 L18 的冲突规则。
- 修不了的部分：升级前已删除的曲包。旧记录里只有随机的曲包 ID，还原不出谱面名，[用户决定](#用户决定)接受。
- 改判：review-1 漏报；review-3 为 P2，review-5 改为 P1。

### L17 [P2] 恢复备份后，没有来源记录的曲包查不到自己的成绩

- 位置：`App/UI/LibraryModel.cs:286`（`SummaryOf`）、`CustomMusicScorePlayHistoryStorage.cs:158`（`Summarize`）。
- 触发：历史里有 `chartGroup`，新设备恢复备份后从文件导入同一个曲包。
- 后果：汇总时用了历史推出的对照，查询时只用本机学过的，于是曲库、首页和服务器页的 AP/FC 角标都显示没玩过。Best 30 正确。
- 修法：汇总和查询用同一份对照。不能在 `Summarize` 里直接 `Learn`：预览备份时它在工作线程，而且玩家还可能取消导入。改为由摘要缓存带出这次用的对照，在确认导入或本地加载后于主线程学习。
- 改判：修法在 review-3 更正，合并 M3-P2-1。

### M3-P2-2 [P2] 曲库打开后学到新对照，旧副本的成绩会消失

- 位置：`App/UI/LibraryPresenter.cs:84`（`OnRankChanged`）。
- 触发：Sbuga 旧副本还没有对照，sekai.best 那份已经有成绩。在曲库里对旧副本点「检查」，或在服务器页打开它的详情。
- 后果：查询改用新键，列表手里的摘要却没有重新归组，旧副本的最佳成绩和次数不见了。返回首页再进来也不恢复，要等点刷新、服务器导入或打完一局。
- 修法：`SameChart.Revision` 变化后重新取一次归组后的摘要，再刷新显示。只读本地，不发请求。
- 改判：review-3 降为 P3 的理由有误，review-5 恢复 P2。

### L19 [P3] 对照文件损坏后被当成空表覆盖

- 位置：`SameChart.cs:140`（`Load`）、`:110`（`Learn`）。
- 后果：下次写入只剩新学到的几条；已删除曲包的对照找不回来。
- 修法：坏文件改名留下，改名不成功时不覆盖；写入改用 `durable: true`。

### L20 [P3] 文档里的文件名写错

- 位置：`docs/plans/player-profile-and-results.md:254`，`SameChart.json` 应为 `SameCharts.json`。

### M3-P2-3 [P3] 旧的 sekai.best 曲包首次核验时，重复计算 SHA-256

- 位置：`Infrastructure/Packages/ChartRankLookup.cs:48`（`ReadInstalledAsync`）、`:156`（`VerifyLocalAsync`）。
- 后果：开局时已经算过一次，又完整读一遍文件。每个旧安装只有一次，在工作线程上。
- 修法：把已有的哈希传进去。改判：review-4 由 P2 降为 P3。

### M3-P2-4 [P3] 重建摘要时临时多保留一份完整历史

- 位置：`CustomMusicScorePlayHistoryStorage.cs:138`（`Summarize`）。
- 触发：摘要快照失效，或点曲库的刷新。
- 修法：逐行按 `ScoreKey` 折叠，归组放到读取时做。和 L18 一起改。改判：review-4 由 P2 降为 P3。

**测试：** `SameChartTests`、`RankingHistoryTests`、`PlayHistorySummaryCacheTests`、`PlayerProfileStoreTests`、`LibraryPresenterTests`、`ChartRankPreviewTests`、`SonolusInstallIndexTests`。要新增：同一 `ScoreKey` 两个谱面键只占一个名额、错误对照被新回答纠正并在重启后保持、恢复备份后按曲包查成绩、曲库打开时学到对照。

## 批次 2：试听的请求规则

这一批最好一起改：让第一片、续片、剩余部分都走同一个入口，由它检查拒绝记录、合并相同请求、核对应答和上限。

### L1 [P2] 每片只给几个字节时，客户端会不停地要下一片

- 位置：`Infrastructure/Sonolus/SonolusClient.cs:482`（`DownloadRangeAsync`）、`App/UI/Server/SonolusPreviewPlayer.cs:789`（`UpdatePart`）。
- 触发：服务器对每个 Range 只回 1 字节的合法 206；或 MP3 中间有坏帧，可播时长不再增长。进入详情页会自动试听，不需要操作。
- 后果：只受每秒 4 个的闸门和 4 MiB 总量限制，停在页面上就一直发。每次还会重写整个部分文件和播放副本。
- 修法：206 既没给够请求的长度、也没到结尾时，收下并存盘，但这次服务器页打开期间不再请求这个片段。新的一片没有让可播时长增加时，同样停止。不能把短的 206 当协议错误丢掉，那是合法应答。
- 改判：修法在 review-3 更正。

### L2 [P2] 停止后再听，同一片会再下一次

- 位置：`SonolusPreviewPlayer.cs:671`（`FetchNextAsync`）。
- 触发：续片已发出、还没回来时停止，再点试听并播到同一位置。
- 后果：每停、听一次就重复一片，通常 64 KB；服务器忽略 Range 时最多 4 MiB。文档写的「接上还在进行的下载」对续片不成立。两次应答长度不同时，短的还会盖掉长的。
- 修法：续片按「片段 + 起点」登记，后来者等同一个请求；请求前先看缓存是否已经更长；`StorePart` 不用短的覆盖长的。

### L3 [P2] 已被拒绝的片段，有部分缓存时还会请求

- 位置：`SonolusPreviewPlayer.cs:671`（`FetchNextAsync`）。
- 触发：第一片正常，续片回了超过 4 MiB 的整段或不是音频的内容。之后每次重听。
- 后果：每次都重新请求，没有 `Content-Length` 时每次要收满 4 MiB 才中止。2026-12-07 审查的 P2-12 从这条路又出现了。
- 修法：请求前查 `_refused`，命中就把原因写进 `part.Failure`，按播完处理。

### L5 [P2] 分段应答与预期不符时，字节全丢，每次都重来

- 位置：`SonolusClient.cs:482`（`DownloadRangeAsync`）、`SonolusPreviewPlayer.cs:498`（`DownloadRestAsync`）、`:527`（`Remember`）。
- 触发：206 缺 `Content-Range` 或起点不对；或者请求剩余部分时，服务器只给了合法的一段。
- 后果：单次最多丢掉 4 MiB，而且不记住，每次打开详情页自动试听都再来一遍。
- 修法：畸形的应答记入 `_refused`。合法的短分段按 L1 收下并存盘。
- 改判：review-3 并入 M1-P2-3，并区分两种情况。

### L6 [P2] 试听地址有重定向时，每片都重走一遍

- 位置：`SonolusPreviewPlayer.cs:684`（`FetchNextAsync`）、`SonolusClient.cs:666`（`SendAsync`）。
- 后果：每片两个请求，1 MiB 的试听共 32 个；最多 5 跳时每片 6 个。
- 修法：同一次播放里记住第一片最终落到的地址，后面的片直接用。地址失效按普通失败处理，不回头重试。后续请求仍要过目标域名的闸门和 HTTPS 检查。

### L7 [P2] 总长未知时，短的第一片没有当作结尾

- 位置：`SonolusPreviewPlayer.cs:402`（`DownloadFirstAsync`）、`:491`（`DownloadRestAsync`）。
- 触发：`Content-Range: bytes 0-29999/*`。
- 后果：多发一次请求才知道到头了。片段不足 0.5 秒时，416 没有处理，永远播不了，每次重听都再发一次。
- 修法：第一片也按「总长未知且不满一片就是结尾」处理；`DownloadRestAsync` 把 416 当作已到结尾。
- 与 L1 的关系：总长未知的短分段当作结尾，总长已知的按 L1 停止。
- 改判：review-3 由 P3 升为 P2，合并 M1-P2-2。

### M1-P2-4 [P2] 后来才知道超过 4 MiB，仍一直往下要

- 位置：`SonolusPreviewPlayer.cs:703`（`FetchNextAsync`）。
- 触发：第一片的总长是 `*`，第二片给出 100 MB。
- 后果：最多再发约 62 次请求，到 4 MiB 才拒绝。
- 修法：更新 `part.Total` 后立刻和 `MAX_BYTES` 比较，超限就记入 `_refused`，已到的部分照常播完。review-1 漏报。

### M1-P2-6 [P3] 206 的末尾可以超过请求范围

- 位置：`SonolusClient.cs:482`（`DownloadRangeAsync`）。
- 后果：单次最多多收近 4 MiB，累计流量接近上限的两倍。
- 修法：有限范围要求 `end <= to`；续片的限额用 `MAX_BYTES - part.Length`。改判：review-4 由 P2 降为 P3。

### M1-P2-8 [P3] 已知总长时收到 416，会把截断的片段存成完整片段

- 位置：`SonolusPreviewPlayer.cs:687`（`FetchNextAsync`）。
- 后果：之后只循环前一小段，直到缓存被清掉。没有多余请求。
- 修法：只有总长未知或已到总长时，才把 416 当结尾；否则保留部分并停止请求。改判：review-4 由 P2 降为 P3。

**测试：** EditMode `SonolusPreviewSliceTests`、`SonolusRequestGateTests`，PlayMode `SonolusPreviewSliceTests`、`SonolusBrowseTests.APreviewStoppedWhileDownloadingStillLandsInTheCache`。现有的 `RangeServer` 要能回 1 字节分段、`*` 总长、畸形 `Content-Range`、中途改回 200 和重定向，并按总请求数断言。

## 批次 3：试听的本地文件

### L4 [P2] 第一片解不开就删掉重下，每次打开都重复

- 位置：`SonolusPreviewPlayer.cs:200`（`LoadAsync`）。
- 触发：文件头认得，但 Unity 解不开。可能是垃圾数据，也可能是正常文件，比如 MP3 开头的封面标签超过 64 KB。
- 后果：每次打开详情页重下 64 KB 再失败。本地写盘失败也走这条路，会删掉完好的片段。改动前整段留在缓存里，不会重下。
- 修法：解码失败记入 `_refused`；本地 I/O 错误不删缓存；ID3 标签比一片还长时，第一片之后直接要剩余部分。

### L10 [P2] 取消或失败时，播放副本不删

- 位置：`SonolusPreviewPlayer.cs:198`（`LoadAsync`）。
- 触发：副本写好后、解码完成前停止，快速翻看谱面时容易发生。
- 后果：每个最大 4 MiB，留在 `playing/`，不计入 50 MB 缓存上限，直到服务器页销毁。
- 修法：取消和失败都删除；`WritePlayFileAsync` 内部被取消时也要自己清理。改判：review-5 由 P3 升为 P2。

### M1-P2-9 [P2] 存部分片段时先删旧的再写新的

- 位置：`App/UI/Server/SonolusPreviewCache.cs:144`（`StorePart`）。
- 后果：写盘失败时，之前下好的也没了，下次从头下载。
- 修法：先原子写入，成功后再删扩展名不同的旧文件。

### L8 [P3] 完整片段算了两遍 SHA-1，只为一行日志

- 位置：`SonolusPreviewPlayer.cs:521`（`StoreWholeAsync`）、`SonolusPreviewCache.cs:124`（`Store`）。
- 修法：让 `Store` 带回校验结果。

### L9 [P3] 每来一片都把全部内容重写两遍

- 位置：`SonolusPreviewPlayer.cs:720`（`FetchNextAsync`）。
- 后果：4 MiB 的试听累计写约 266 MB，在工作线程上。
- 修法：缓存文件改为追加写入，并处理崩溃留下的半截尾部。播放副本不能原地改，保持现状。先在真机上看写入量，再决定是否值得改。

**测试：** EditMode `SonolusPreviewCacheTests`，PlayMode `SonolusPreviewSliceTests`。要新增：第一片解不开后重开不再请求、解码途中停止后 `playing/` 为空、`StorePart` 写失败时旧片段还在。

## 批次 4：刷新

### L11 [P2] 刷新先丢掉已有内容，失败后还会自动重发

- 位置：`App/UI/Server/SonolusBrowsePage.cs:399`（`ReloadHome`）、`:263`（`OnShown`）；`App/UI/Server/SonolusAnnouncementsPage.cs:153`（`Load`）；`App/UI/Server/SonolusLevelPage.cs:1011`（`StartComments`）、`:1174`（`RestartRecords`）。
- 触发：刷新时服务器出错。
- 后果：首页、公告、评论、排行榜原有的内容都没了，评论要重新一页页加载。首页还会在每次从谱面页返回时自动再请求一次 `levels/info`，不受冷却限制。
- 修法：新数据到了再替换；失败时保留旧内容，弹提示。`OnShown` 在失败之后不自动请求，只认「重试」或刷新。公告的失败是带 `PostsError` 的正常结果，也要按失败处理。
- 改判：review-3 更正，公告重开**不会**自动重发；并入 M2-P2-3。

### L12 [P2] 刷新一个榜单，会丢掉其他榜单的第一页

- 位置：`SonolusLevelPage.cs:1154`（`RefreshRecords`）。
- 后果：共 N 个榜单时，切回去最多多发 2(N−1) 个请求。
- 修法：只替换当前榜单，并且等新数据到了再换。文档里「其他榜单也重读」的说明一起改。

### L13 [P2] 刷新公告列表，会丢掉已读的正文

- 位置：`App/UI/Server/ServerScreen.cs:873`（`ForgetPosts`）、`SonolusAnnouncementsPage.cs:156`（`Load`）。
- 后果：最多 32 条正文要重下。
- 修法：保留正文，去掉 `ForgetPosts`。文档和 `PostsAreAskedOnceAVisitAndRefreshReadsThemAgainOnlyWhenOpened` 一起改。

### L14 [P2] 首页没读到时，在谱面列表下拉刷新的是首页

- 位置：`SonolusBrowsePage.cs:384`（`Reload`）。
- 触发：`levels/info` 失败过，停在「全部谱面」下拉。
- 后果：每次冷却结束后都能白发一次 `levels/info`，列表没刷新，界面没反应。
- 修法：只按 `_mode` 判断。改判：review-3 由 P3 升为 P2。

### L15 [P2] 后面的页还在加载时下拉，会取消它再从头读

- 位置：`SonolusBrowsePage.cs:393`（`Reload`）。
- 修法：`_loadingMore` 时一律忽略，和文档一致。改判：review-3 由 P3 升为 P2。

### M2-P2-5 [P2] 排行榜失败后，点页签就会重新请求

- 位置：`SonolusLevelPage.cs:1161`（`StartRecords`）。
- 触发：排行榜读取或刷新失败，再点这个页签，或切走再切回来。
- 后果：每次点都发 1 到 2 个请求，不受冷却限制。
- 修法：像评论那样单独记「已经开始过」，失败后只认「重试」和刷新。review-1 漏报。

### L16 [P3] 刷新后榜单变了，旧的分页状态没有重置

- 位置：`SonolusLevelPage.cs:1114`（`SetupBoards`）、`:1191`（`LoadRecords`）。
- 触发：刷新简介时服务器改了榜单的数量或顺序，玩家再点旧的「加载更多」。
- 后果：请求错的榜单；榜单变成 0 个时抛异常，这个页面里的排行榜从此刷新不了，重进谱面才恢复。
- 修法：榜单的名字或顺序变了，就清掉记录和分页状态，等玩家再点页签时才请求。

**测试：** PlayMode `SonolusBrowseTests`、`SonolusAnnouncementsTests`。要新增：各列表刷新失败后旧内容还在、首页失败后往返不发请求、刷新 A 榜后切回 B 榜不发请求、刷新公告后重开正文不发请求、加载后页时下拉不发请求、排行榜失败后切页签不发请求。

## 只记录，不修

- **M2-P3-2 [P3]** 第二根手指抬起可能提前触发一次刷新（`App/UI/Server/PullToRefresh.cs:52`，`OnEndDrag`）。和 Unity `ScrollRect` 的行为一致，仍受冷却限制。
- **M3-P3-1 [P3]** 名字全是空白的谱面会显示 RANKED，下载后是 Unranked（`Infrastructure/Packages/ChartRankCache.cs:108`，`IsRankedLevel`）。

## 撤销

- **M2-P2-4** 刷新失败后 10 秒内不能再刷新：冷却本来就该少发请求，文档只承诺「重试」按钮不等冷却。
- **M2-P3-1** 命中缓存也开始冷却：只会少发请求。

## 待真机

- 带大封面标签的 MP3 和 OGG（L4）：Unity 对没有音频帧的第一片是报错，还是给出长度为 0 的片段。后者会走整段下载，能正常播放。
- `UnityWebRequest` 的 `Range` 和压缩编码一起用时，真实服务器怎么应答：UntitledCharts 已测，29 次都按请求的范围返回；其他服务器没有测。
- 播放途中切换蓝牙或来电后，`AudioSettings.dspTime` 有没有重置，试听会不会卡住：蓝牙断开和重连已测，没有卡住，见[真机结果](review-check.md#真机结果2026-12-11)；来电没有测。
- 长试听的写入量和耗时（L9）：已测，定为不修，见[真机结果](review-check.md#真机结果2026-12-11)。

## 用户决定

2026-12-10 用户定下的修改方向：

1. **Sbuga 和 sekai.best 给的谱面名和等级继续信任。** 给错了可以接受，前提是不会因此过度请求服务器，而且玩家有办法刷新成正确的。（原 M3-P1-2；L18 的修法因此改变）
2. **升级前已删除的 Sbuga 曲包不处理。** 旧局会和 sekai.best 的新局各算一次，直到玩家重新下载或再打一次那份谱面。发布说明里要写明。（M3-P1-3 的剩余部分）

四个批次已于 2026-12-11 修完并通过集群复核，见 [review-check](review-check.md)。L9 看过真机上的写入量后定为不修，见[真机结果](review-check.md#真机结果2026-12-11)。

## 没有覆盖

- `Assets/Tests/PlayMode/PreviewSliceSpikeTests.cs` 只扫过。
- 没有运行测试，所有结论来自读代码。
