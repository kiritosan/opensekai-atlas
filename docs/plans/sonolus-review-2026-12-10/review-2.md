# 试听分段、下拉刷新、同谱合并审查（review-2，集群）

DeepSeek 集群 6 名审查员，每个模块两名（A、B 侧重不同）。第一部分是独立审查的去重汇总，审查员当时没有看过 review-1；第二部分是对 [review-1](review-1.md) 逐条的复核。基线、范围和口径同 review-1。

**第一部分只转述、不裁定**，级别是审查员给的。裁定见 [review-3](review-3.md)。路径相对 `Assets/Game/Runtime/OpenSekai/`。

## 第一部分：独立审查

去重后 25 条：P1 3 条，P2 18 条，P3 4 条。

### 试听（M1）

| 编号 | 来源 | 内容 | 位置 |
| --- | --- | --- | --- |
| M1-P2-1 | A、B | 续片已发出时停止再播，新的播放不接旧请求，同一范围再下一次 | `App/UI/Server/SonolusPreviewPlayer.cs:671`（`FetchNextAsync`） |
| M1-P2-2 | A、B | 总长为 `*` 且首片不满一片时没有当作结尾：多发一次请求；不足 0.5 秒的片段会因 416 永远播不了，每次重听都再发一次 | `SonolusPreviewPlayer.cs:402`（`DownloadFirstAsync`）、`:491`（`DownloadRestAsync`） |
| M1-P2-3 | A | 「一次下完剩余部分」要求一次应答就覆盖到结尾；合法但较短的 206 被整段丢弃，每次重试重下 | `SonolusPreviewPlayer.cs:498`（`DownloadRestAsync`） |
| M1-P2-4 | A | 第二片起才给出超过 4 MiB 的总长时不检查，仍一直下到满 4 MiB（约 65 次请求）才拒绝 | `SonolusPreviewPlayer.cs:703`（`FetchNextAsync`） |
| M1-P2-5 | A、B | 已记入 `_refused` 的片段只要有部分缓存，重听仍会请求 | `SonolusPreviewPlayer.cs:671`（`FetchNextAsync`） |
| M1-P2-6 | A | 206 的末尾可以超过请求的末尾；每片都按完整的 4 MiB 限额收，累计流量可接近上限的两倍 | `Infrastructure/Sonolus/SonolusClient.cs:482`（`DownloadRangeAsync`） |
| M1-P2-7 | B | 首片解码时被取消或失败，`playing/` 里的播放副本不删，反复操作会累积 | `SonolusPreviewPlayer.cs:200`（`LoadAsync`） |
| M1-P2-8 | B | 已知总长时收到 416 仍当作结尾，把截断的片段存成完整片段，以后只循环前一小段 | `SonolusPreviewPlayer.cs:687`（`FetchNextAsync`） |
| M1-P2-9 | B | `StorePart` 先删旧的再写新的，写盘失败时已下载的前缀全丢，下次从头下 | `App/UI/Server/SonolusPreviewCache.cs:144`（`StorePart`） |
| M1-P3-1 | B | 每片都把完整前缀写两遍，4 MiB 累计约 260 MiB | `SonolusPreviewPlayer.cs:720`（`FetchNextAsync`） |

### 下拉刷新（M2）

| 编号 | 来源 | 内容 | 位置 |
| --- | --- | --- | --- |
| M2-P2-1 | A、B | 刷新公告列表丢掉全部已读正文，最多 32 条要重下 | `App/UI/Server/SonolusAnnouncementsPage.cs:156`（`Load`） |
| M2-P2-2 | A、B | 刷新一个榜单清掉所有榜单的第一页 | `App/UI/Server/SonolusLevelPage.cs:1157`（`RefreshRecords`） |
| M2-P2-3 | A、B | 评论和排行榜先清空再请求，刷新失败时已加载的页全部丢失 | `SonolusLevelPage.cs:1011`（`StartComments`）、`:1174`（`RestartRecords`） |
| M2-P2-4 | A、B | 公告读取失败被包装成正常结果：旧列表没了，没有重试按钮，还要等 10 秒冷却；详情刷新失败同样没有不等冷却的重试 | `SonolusAnnouncementsPage.cs:180`（`LoadAsync`）、`SonolusLevelPage.cs:464`（`LoadDetails`） |
| M2-P2-5 | B | 排行榜读取失败后，每点一次当前页签就重新请求，不受冷却限制 | `SonolusLevelPage.cs:1161`（`StartRecords`） |
| M2-P3-1 | A | 命中详情缓存或服务器没有公告时，没有发请求也记冷却 | `SonolusLevelPage.cs:464`（`LoadDetails`）、`SonolusAnnouncementsPage.cs:171`（`Load`） |
| M2-P3-2 | B | 下拉不记录是哪根手指，第二根手指抬起会提前触发刷新 | `App/UI/Server/PullToRefresh.cs:52`（`OnEndDrag`） |

### 同谱合并（M3）

| 编号 | 来源 | 内容 | 位置 |
| --- | --- | --- | --- |
| M3-P1-1 | A、B | 谱面键只由服务器给的名字算出，任意谱面都能冒充另一张并进入它的 Best 30；`Resolve` 优先用 `chartGroup`、`Learn` 又保留第一个对照，两者冲突时同一张谱会分在两组 | `Infrastructure/Packages/SameChart.cs:53`（`KeyOf`） |
| M3-P1-2 | B | sekai.best 全部算 Ranked 后，服务器给的等级直接决定积分，简单谱写成 Lv 100 就能进 Best 30 | `Infrastructure/Packages/ChartRankCache.cs:108`（`IsRankedLevel`） |
| M3-P1-3 | B | 对照文件不进玩家备份；升级前已删除的曲包也补不出对照。同一张谱在 Best 30 里算两次 | `SameChart.cs:122`（`LearnInstalled`） |
| M3-P2-1 | A | 新设备恢复备份后，Best 30 已归组，曲库却按原 `ScoreKey` 查，显示没玩过 | `App/UI/LibraryModel.cs:286`（`SummaryOf`） |
| M3-P2-2 | A | 曲库开着时学到新对照，列表用的摘要不重新归组，旧副本的成绩暂时消失 | `App/UI/LibraryPresenter.cs:84`（`OnRankChanged`） |
| M3-P2-3 | B | 升级前装的 sekai.best 曲包首次核验时，谱面已经算过的 SHA-256 再算一遍 | `Infrastructure/Packages/ChartRankLookup.cs:48`（`ReadInstalledAsync`） |
| M3-P2-4 | B | 重建摘要时先把全部历史记录放进内存，以前是逐行折叠 | `App/Library/Storage/CustomMusicScorePlayHistoryStorage.cs:138`（`Summarize`） |
| M3-P3-1 | B | 名字全是空白的谱面在页面上显示 RANKED，却生成不了键，下载后是 Unranked | `ChartRankCache.cs:108`（`IsRankedLevel`） |

## 第二部分：对 review-1 的复核

20 条没有一条被判不成立。级别一栏是复核方的意见，和 review-1 不同的加粗。

| 条目 | 复核方 | 判定 | 级别 | 修正或补充 |
| --- | --- | --- | --- | --- |
| L1 | M1-A | 成立 | P2 | HTTP 允许 206 只给请求范围的一部分，不能把短分段一律当协议错误；问题是没有「最少要有多少进展」的规则 |
| L2 | M1-B | 成立 | P2 | 短的盖掉长的，只在服务器前后两次给的长度不同时才会发生 |
| L3 | M1-A | 成立 | P2 | 拒绝原因要写进 `part.Failure`，不能只是不发请求 |
| L4 | M1-B | 成立 | P2 | 完全不认识的格式会抛 `NotAudio` 并被记住，不会重复；只有「文件头认得、Unity 解不开」才会 |
| L5 | M1-A | 成立 | P2 | 有部分缓存时，重发的是缓存末尾之后的范围，不是从 0 开始；合法的短 206 要和畸形应答分开处理 |
| L6 | M1-A | 成立 | P2 | 行号应为 `SonolusClient.cs:458-489`（`DownloadRangeAsync`）和 `:666-708`（`SendAsync`）；最终地址只在同一次播放里复用 |
| L7 | M1-A | 成立 | **P2** | 不足 0.5 秒的片段每次重听都会再发一次 416 |
| L8 | M1-B | 成立 | P3 | 可以让 `Store` 返回校验结果供日志使用 |
| L9 | M1-B | 部分成立 | P3；先删后写 **P2** | 写盘失败会丢掉已下载的前缀，应单独计 |
| L10 | M1-B | 成立 | **P2** | 从缓存续播时副本可以接近 4 MiB；取消发生在 `WritePlayFileAsync` 内部时，外层拿不到路径，也要处理 |
| L11 | M2-A | 部分成立 | P2 | 首页成立。公告的常见失败会变成带 `PostsError` 的正常结果存进会话，重开页面**不会**再请求 |
| L12 | M2-A | 成立 | P2 | 共 N 个榜单时，多发的上限是 2(N−1) |
| L13 | M2-A | 成立 | P2 | 同意保留正文 |
| L14 | M2-B | 成立 | **P2** | 不依赖 L11 也能触发；是每次冷却结束后白发一次，不是每次下拉 |
| L15 | M2-B | 成立 | **P2** | 取消了已发出的请求，再重发第一页 |
| L16 | M2-B | 部分成立 | **P2** | 榜单变成 0 个后，还要点到旧的「加载更多」才抛异常；根因早于本次提交 |
| L17 | M3-A | 成立 | P2 | 不能在 `Summarize` 里直接 `Learn`：预览备份时它在工作线程，而且玩家还没确认导入 |
| L18 | M3-B | 成立 | **P1** | 两张谱都有成绩时积分才会变少；冲突状态要存盘，`Resolve` 也要忽略冲突键的 `chartGroup` |
| L19 | M3-A | 成立 | P3 | 建议改用 `durable` 写入；坏文件没挪走之前不要覆盖 |
| L20 | M3-A | 成立 | P3 | 无 |
