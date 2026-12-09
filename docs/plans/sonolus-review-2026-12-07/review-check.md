# Sonolus 服务器审查实现核查（review-check）

本文核查 [review-final](./review-final.md) 的修复方案是否按计划落地。基线是 `dev` 的 `c47585a7`：`64c6b19a` 修订方案，随后 6 个实现提交（`89348c3b`、`5a4b834c`、`1720cd2e`、`f3a1fd6a`、`3cd08b4f`、`c47585a7`），共 49 个文件、+3034/−452。方案里引用的行号基于 `441448c5`，实现后已整体偏移，**本文的行号以当前工作区为准**。

方法：按 review-1 的五个模块分给五名审查员，逐条回到当前代码核对「是否实现、实现是否正确、有没有回归」，并读测试判断断言是否真能钉住该行为。主代理另核了三条关键依据（`FromBytesAsync` 的取消路径、`VerifyLocalAsync` 对空声明的返回值、试听播放器的失败记忆）与两处静态一致性（调用点是否都跟上新签名、`Session.Info` / `Raw` 是否有残留）。没有跑 Unity。

## 结论

**方案 38 条（1 P1 / 14 P2 / 23 P3）全部落地，未发现 P1/P2 级回归，也没有新增请求放大。** M2、M5 可直接结案；M1、M3、M4 各有 1–2 条建议发布前修——都是新代码自己带出来的 P3，但打在本轮的核心指标上。

| 类别 | 数量 | 处理 |
| --- | --- | --- |
| 发布前修 | 4 | 字节/等待放大、新的重复请求路径、临时文件泄漏、Ranked 语义不一致 |
| 跟修（一行级） | 10 | 富文本漏口、空标题、代理对、缩略图 `.tmp`、日志与文档、`RedirectTarget` 无 host 等 |
| 测试缺口 | 6 | 含方案自己点名的「取消不记成失败」 |
| 文档同步 | 5 | 行号、`keywords`、P3-2 措辞、平台名、类注释 |
| 真机 | 1 | Android 在 `redirectLimit = 0` 时的 3xx 行为 |
| 行为变更待确认 | 3 | 顶栏标题、首页栏目 >20 条、401/403 网站 |

## 一、逐条核查

判定列：✔ 按方案实现且正确；△ 实现正确但有偏差；✗ 未实现。

### M1 网络与请求层

| 条目 | 实现 | 判定 | 证据 |
| --- | --- | --- | --- |
| P2-3 重定向 | `redirectLimit = 0`，`SendAsync` 自己跟 3xx；每跳新建请求、按目标 host 单独 `EnterAsync`；3xx 判断在 `result` 之前；429 记在应答的 host；最多 5 跳；不允许 HTTPS 降级 | ✔ | `SonolusClient.cs:401-435`、`:438-448`、`:487-490`、`:523-541`、`:95` |
| P2-2 + P3-21 音乐 | 一次 GET 写临时文件 → 读头判格式 → 从文件算 SHA-1 → 临时游玩用 `file://` 解码；字节版与文件版 `KeepOrDownload*` 逐句同构，`Settled` 语义一致 | ✔ | `SonolusClient.cs:282-305/312-345/512-517`；`SonolusLevelInstaller.cs:435-466/469-485` |
| P1-2 步骤 0（按接口 JSON 上限） | 默认 2 MiB，详情 8 MiB；8 个调用点只有详情显式传 8 MiB，无漏传 | ✔ | `SonolusClient.cs:89-90`、`:124/129/145/209/221/230/239/249` |
| `pageCount` 夹取 | 三处统一走 `Json.PageCount`：NaN→0、负数→−1、上限 100000、`−1` 保留 cursor 模式 | ✔ | `SonolusClient.cs:146/232/251`；`SonolusModels.cs:795-801` |
| P2-17 零请求修法 | 闸门抛带 `IsLocalRefusal` 的 429（`SonolusRequestGate.cs` 3 行），调用方按标记跳过冷却 | ✔ | `SonolusClient.cs:34-50`；`SonolusRequestGate.cs:49-52`；`ChartRankLookup.cs:99-100` |
| P3-17 `www.opensekai.com` | 只认 `opensekai.com` 与 `www.opensekai.com` | ✔ | `ServerAddressClassifier.cs:91-95` |

### M2 解析、登记、服务器页外壳

| 条目 | 实现 | 判定 | 证据 |
| --- | --- | --- | --- |
| P1-1 评论 `time` | `TimeOf` 只在 `0 < ms ≤ DateTimeOffset.MaxValue` 时转换，NaN/Inf/微秒/`1e18`/负数→null；页面侧同时改成 `catch (Exception)` | ✔ | `SonolusModels.cs:640-646`；`SonolusLevelPage.cs:1015-1032` |
| P2-1 反方向 | `From` 要求「JObject 且 `buttons` 是数组」，否则 null → `NotSonolusData`；`MeansWebsite` 只认该标记与 404/405/410 | ✔ | `SonolusModels.cs:470-493`；`SonolusClient.cs:124`；`ServerAddressClassifier.cs:86-88` |
| P2-15 搜索表单 | 去重在 `SonolusSearch.ListFrom`，保留第一个、丢空名与 `type/page/cursor/localization`；`keywords` 刻意保留（客户端只在快速搜索加它） | ✔ | `SonolusModels.cs:400/420-433` |
| P1-2 解析层上限 | 栏目 16 / 每栏目 50 / 一页 200 / tags 32 / 表单 16 / 字段 64 / 候选 256 / 榜单 32 / `pageCount` 夹取 / 列表 5000 / 详情行 1000 / 单串 8192；控制字符去掉（留 `\n`/`\t`），不转义 `<`；`SonolusLevel.Raw` 已删、`details.Raw` 保留 | ✔ | `SonolusModels.cs:690-712`、`:733-758`；`SonolusLevelInstaller.cs:1175` |
| P3-13 夹取 | `RatingOf` 只在 `(0, 100]` 内保留，否则 0；`MAX_PLAY_LEVEL = 100` 在 Core；解析层 / `Normalize` / 使用点三层齐 | ✔ | `SonolusModels.cs:185-189`；`SongPackageManifest.cs:13/231`；`Best30Index.cs:84-86`；`AchievementIndex.cs:142-144` 等 9 处 |
| P2-16 `servers.json` | 读不了 → 改名 `servers.json.corrupt-<UTC>` 隔离；单条坏条目只跳过自己（含 `(string)JObject` 抛异常的情形）；`servers` 非数组打 warning | ✔ | `ServerRegistry.cs:310-362/364-386/392-409` |
| P3-18 列表重建 | 协程 + `_generation` + `_enter.TryCancel()` + 快照 + 一卡一帧 + 变化即重来；`OnDispose` 停协程 | ✔ | `ServerListPage.cs:159-222` |
| 批次 1 兜底 catch | `ServerAddPanel.ProbeAsync` 补 `catch (Exception)`，复位 `_probe`/`SetBusy` 后 `Fail`；只有 `SonolusException && MeansWebsite` 才存网站 | ✔ | `ServerAddPanel.cs:153-189` |

### M3 封面、缩略图、试听、解码

| 条目 | 实现 | 判定 | 证据 |
| --- | --- | --- | --- |
| P2-7 在途去重 | 声明合法 SHA-1 时用 `VerifiedCacheKey` 当在途键；存盘、`_marked`、Trim、缩略图键都用下载返回的实际路径 | ✔ | `RemoteCovers.cs:189/217/294-307` |
| P2-9 取消语义 | 新增 `PendingDownload.Sent`：拿到闸门租约后置真，waiter 只在未发出时移除并取消；`Dispose` 仍然中止全部 | ✔ | `RemoteCovers.cs:233-248/283-286/322-331/165-183` |
| P2-14 失败记忆 | `_failedAt` + 300 s，只存实例内存；取消与真失败分开（取消不记） | △ 按 URL 键记，不是按在途键 | `RemoteCovers.cs:206-214/288-291/310-321/335-341` |
| P2-13 图片尺寸 | 新增 `ImageBounds`：PNG IHDR / JPEG SOF，`long` 运算，边长 ≤4096 且像素 ≤8M；下载后与接管前都过检；Android 先 `inJustDecodeBounds` | ✔ | `ImageBounds.cs:11-26/29-79`；`AndroidImageDecoder.cs:78-95`；`JacketThumbnails.cs:199` |
| P2-12 整首当试听 | 比较做在解析层 `SonolusLevel.From`（URL 或 `Sha1` 相同 → `Preview = null`）；`MAX_BYTES` 降到 4 MiB | ✔ | `SonolusModels.cs:178/191-196`；`SonolusPreviewPlayer.cs:25` |
| P3-6 旧名接管 | 新增 `LegacyUrlPathOf`（封面 FNV-1a-64 over UTF-8 **字节**、试听 SHA-256 前 16 字节），两段式接管 | △ 只覆盖两族，16–128 位十六进制裸名仍接不到 | `SonolusCoverCache.cs:78-104`；`SonolusPreviewCache.cs:43-62` |
| P3-7 失败与 `.tmp` | 接管失败记 warning 并删旧文件；trim 清 10 分钟以上的 `*.tmp` | △ 只扫封面目录，缩略图目录的 `*.thumb.*.tmp` 不管 | `SonolusCoverCache.cs:112-140/232-235/279-286` |
| P2-8 接管标使用 | 接管成功 → `StampWritten` + `MarkCoverUsed`，与文件系统 atime 策略无关 | ✔ | `RemoteCovers.cs:267-279` |

### M4 下载、入库、经济、导入

| 条目 | 实现 | 判定 | 证据 |
| --- | --- | --- | --- |
| P2-4 部分复用 | 有索引项就按文件逐个取已装路径；`MatchesResource` 判「声明是否变」，变了要求合法 SHA-1 一致才复用；缺文件时另一半照常复用；封面依次走缓存、旧 jacket、下载 | ✔ | `SonolusLevelInstaller.cs:314-353/391-415/435-466` |
| P3-8 统一 `Sha1` | 五处校验点都改；`MatchesResource`/`MediaCacheKey`/`BuildSource` 仍用原始 `.Hash`（它们是声明身份与缓存键） | △ 引出 Ranked 语义不一致，见第四节 | `SonolusLevelInstaller.cs:210-211/396/439/1229`；`ChartRankLookup.cs:149-151` |
| P3-9 沿用旧 jacket | 先 `ReadVerifiedImage`（匹配才用、0 请求），再下载；`cover == null` 时回退 `ReadKeptImage` | ✔ | `SonolusLevelInstaller.cs:344-350/566-572/602-607/1313-1330` |
| P2-5 坏 pending | `InstallAsync` 第一件事 `RecoverOrQuarantinePublication`（请求之前）；分类后改名 `.pending.broken-<时间>-<8hex>`，再删它拥有的 `DownloadStage` 与 `Incoming`（stamp + 索引不引用才删），继续安装 | ✔ | `SonolusLevelInstaller.cs:282/873/934-980/982-1022` |
| P3-13 经济层 | 见 M2；另有 `AchievementIndex` 九处读 `PlayLevel` 全过 `LevelOf` | ✔ | `Best30Index.cs:84-86`；`AchievementIndex.cs:142-144` 等 |
| P3-11 目录名截断 | `MAX_TITLE_BYTES = 120`，按 UTF-8 字节、不拆代理对，末尾 `_`/`.` 去掉；总名 ≤133 字节 | ✔ | `SongPackageStorage.cs:127/138/197-219` |
| P3-12 / P2-6 导入 | `RaiseImported` 逐个订阅者 try/catch；iOS 只有 `InvalidDataException` 才删 zip；`RecordWebDownload` 单独 try | ✔ | `ServerChartDownloads.cs:182-245/251-266` |
| P3-16 / P3-19 / P3-22 | 正则 `^UnCh-[0-9a-z][0-9a-z_-]{0,63}$`（旧 `<32 hex>` 仍命中）；详情缓存按 `_uses` LRU 淘汰；榜单第 0 页按榜单记（含空结果与 `topRecords` 回退） | ✔ | `ChartRankCache.cs:41/149`；`SonolusClient.cs:155-190`；`SonolusLevelPage.cs:1137-1180` |

### M5 浏览页、详情页、搜索表单

| 条目 | 实现 | 判定 | 证据 |
| --- | --- | --- | --- |
| 兜底 catch | 五处加载 + 两处封面全部补 `catch (Exception)`，都在取消之后；统一走 `MessageOf`，复位在途状态并给重试 | ✔ | `SonolusBrowsePage.cs:359-372/534-557`；`SonolusLevelPage.cs:487-500/1015-1035/1202-1220/562-566`；`SonolusLevelCard.cs:393-402` |
| P3-1 删 `/info` | 浏览页不再请求；`SonolusSession.Info` 删除；`Title => Entry.Name` | ✔ 行为变更，见第五节 | `SonolusBrowsePage.cs:112-116/334-335`；`ServerScreen.cs:692-697` |
| P3-2 `coverChanged` | 只比 `Url` | △ `|| !_cover.enabled` 仍在（会重启，但不再产生第二次 GET） | `SonolusLevelPage.cs:463-473` |
| P2-10 失败冷却 | `LIST_RETRY_SECONDS = 10`；`MaybeLoadMore` 是唯一出口，冷却期不发请求；文案改为「稍后滚动到底部重试」 | ✔ | `SonolusBrowsePage.cs:45/545/562-565/594` |
| P2-11 分页 | 按 `name` 去重；5000 条上限；空页/无新条目/cursor 不前进/到上限即停；首页每栏目 20 张 | ✔ | `SonolusBrowsePage.cs:26/85/454/497-508/560-571/715` |
| P2-15 表单 | 三处读 `_flags` 都按 `Math.Min` 取界；`LibrarySettingRows` 的改动是纯文本管道（先关 `richText` 再设文本） | ✔ | `SonolusSearchPanel.cs:154/183/319-321`；`LibrarySettingRows.cs:100-114` |
| P3-3 试听 | 下载与播放取消解绑：`Stop()` 只取消等待，下载跑完写缓存；再试听接上在途下载 | ✔ | `SonolusPreviewPlayer.cs:78-93/120/174-214` |
| P3-20 / P3-22 | 单串 8192 覆盖简介；榜单 32；第 0 页按榜单记忆；「加载更多」1000 条 + cursor 前进 | ✔ | `SonolusModels.cs:699/711`；`SonolusLevelPage.cs:1142-1162` |

## 二、发布前修（4 条）

1. **重定向逐跳重算 body 预算与超时** — `SonolusClient.cs:294-298/409-434/458-472`
   每跳都用完整 `maxBytes` 收、每跳重置 `timeout`：一条逻辑下载最多收 `(MAX_REDIRECTS+1) × 上限`（音乐 **1.5 GiB**），最坏耗时 6 × timeout（音乐 18 分钟、JSON 2 分钟），与文档承诺的 180 s / 20 s 不符。修法：`SendAsync` 维护剩余预算与 deadline，逐跳扣减与取剩余秒数。
2. **4 MiB 试听没有失败记忆** — `SonolusPreviewPlayer.cs:25/110-122`
   4–24 MiB 的试听（或换了 URL、无 hash 而认不出是整首歌）在 4 MiB 处中止、不落盘、无负缓存 → **每次打开详情页重下 4 MiB**。改前 24 MiB 能下完整并缓存，这是修法新引入的重复请求路径，违反硬约束 1。修法：按 `NameOf` 在播放器实例内记一次失败，或把这一代价写进架构文档。
3. **`MusicFile.FromBytesAsync` 取消/写盘失败留孤儿文件** — `SonolusLevelInstaller.cs:521-525`
   `await` 抛 `OperationCanceledException` 后 `return` 不执行，路径无人持有；`NewDownloadPath` 只清一天以上的。最多 256 MiB 留一天，期间再下载可能撞上空间不足。修法：写盘套 try/catch（含 OCE），失败删 `path` 再抛。
4. **非 SHA-1 声明的 Ranked 语义不一致** — `ChartRankLookup.cs:149-151` vs `SonolusLevelInstaller.cs:1235/1247`
   安装路径 `VerifyAsync(expected == null)` 直接通过 → 新装 Ranked；核验路径 `VerifyLocalAsync` 见 `Sha1 == null` 返回 null → `ScoreKey` 空 → Unranked。同一张谱面的状态取决于新旧条目；服务器改那串非法 hash 还会翻转。修法：`VerifyLocalAsync` 在 `Sha1 == null` 时返回本地 score key，与安装路径的「没有合法声明就当没有 hash」对齐。

## 三、跟修（一行级）

| 问题 | 位置 |
| --- | --- |
| 详情页 `_state` 用 `LibraryWidgets.Label`，承载服务器 `EngineTitle` 却是富文本（P3-23 唯一漏口） | `SonolusLevelPage.cs:163/641` |
| `UiToast` 也未关 `richText`，而 toast 里拼了服务器名 | `UiToast.cs:39`；`ServerListPage.cs:123/372` |
| 早停时页码自相矛盾：「第 2 / 100000 页 · 已全部加载」 | `SonolusBrowsePage.cs:583-598` |
| 加载失败后「筛选」仍可见，点它只弹「该服务器没有提供高级搜索」 | `SonolusBrowsePage.cs:340` |
| 标题清洗成 `""` 时不回落 `name`，卡片空标题 | `SonolusModels.cs:169` |
| `Json.Clean` 控制字符分支截断不检查代理对（另一分支有保护） | `SonolusModels.cs:742-752` |
| 缩略图目录的 `*.thumb.*.tmp` 既不计配额也不清 | `SonolusCoverCache.cs:235/279-286` |
| 拒绝封面（非图片/超大）静默无日志，但 `server-screen.md:180` 承诺有该日志 | `RemoteCovers.cs:288-291` |
| `RedirectTarget` 不要求目标有 host（`https:///path` 能过） | `SonolusClient.cs:526-541` |
| `CaptureResponder` 只映射初始 URL（编辑器里加 302 样例会真联网） | `SonolusClient.cs:405-407` |

## 四、测试缺口与弱断言

方案自己的硬约束是「测试登记同批」；45 个新用例整体质量很高（回环裸 TCP 服务器真的走 `SendAsync`，`CaptureResponder` 用请求清单钉「只重下变动部分」）。缺口如下：

| 缺口 | 说明 |
| --- | --- |
| 「取消后不记成失败」 | **方案点名要，没有用例**；现有的 `ADownloadWaitingForItsTurnIsDroppedWhenEveryCallerCancels` 把取消记成失败也会通过 |
| 首页每栏目 20 张、10 秒冷却、5000 条上限、浏览页不请求 `/info` | 四个行为都没有用例；现有首页用例的栏目正好 20 条，压在边界上 |
| 哪个接口用哪个 JSON 上限 | 没有任何用例；把详情那行 8 MiB 删掉不会失败——正是漏传风险 |
| 旧名接管的黄金值 | 路径由被测函数自己算出，只断言形状；FNV 写成字符循环仍然全绿（当前算法正确，但钉不住） |
| P3-9 的回退分支 | `ARepairThatCannotGetTheCoverKeepsTheJacketItHad` 实际走的是「旧 jacket 直接复用」（0 请求），没走到「下载失败再回退」；`testing.md` 的措辞过度声明 |
| 其它 | `{}` 与 `{"buttons":[]}` 两形态、`ProbeAsync` 的新 `catch`、iOS 导入失败分支、缺文件时的按文件复用 |

另：`TestResults/editor-*.json` 还停在 01:21，早于这六个提交——**这批改动没有可验证的测试记录**，发布前应跑 `Sonolus` 与 `Packages` 相关过滤器。

## 五、文档与真机

- `review-final.md` 的行号全部基于 `441448c5`，已整体偏移（文档陈旧，不是代码 bug）。其中两处措辞与实现不符：把 `keywords` 列为应丢弃的保留名（实现刻意保留，更对）；P3-2 说「封面没变时 `LoadCover` 不会重启」（实际仍重启，只是不再产生第二次 GET）。
- `server-screen.md` 的重定向一节写「编辑器（**Linux**，curl 后端）」，本项目编辑器宿主是 Windows，应删掉平台名。
- `SonolusModels.cs` 的类注释仍说保留列表项的原始 JSON，而 `SonolusLevel.Raw` 已删。
- **唯一真机风险**：Android 的 `UnityWebRequest` 在 `redirectLimit = 0` 时是否同样给出 `responseCode` 与 `Location`。文档已标待真机；若不给，所有重定向会以连接错误收场，签名 URL 的下载会失败。这是本轮最需要真机确认的一点。
- 三处行为变更需产品确认（都合规）：顶栏标题改用玩家命名；首页栏目超 20 条不可达且无「查看全部」；被 WAF 403/503 挡住的普通网站现在加不进来（方案取舍，应写进使用指南）。

## 六、复核与处理

逐条回到代码复核，结论与处理如下。发布前修的 4 条、跟修的 10 条全部成立，都已修复；第四节的测试缺口除了 10 秒冷却都补了用例。

### 发布前修

| 条目 | 复核 | 处理 |
| --- | --- | --- |
| 1 重定向逐跳重算预算 | 成立 | `SendAsync` 为整次下载建一个 `Allowance`：第一跳按请求自己的超时定截止时间，后面每一跳只拿剩余秒数，没有剩余就不发；重定向读到的字节从后续各跳的上限里扣。用例 `RedirectsShareOneTimeLimit`（两跳各 1.5 秒，2 秒超时必失败）。字节这一半在编辑器上测不出来：curl 后端在 `redirectLimit = 0` 时读完响应头就结束这一跳，不读重定向正文，所以编辑器本来就不会多收；扣减代码留给会读正文的后端 |
| 2 4 MiB 试听没有失败记忆 | 成立 | `SonolusPreviewPlayer` 按缓存名记住「超过 4 MiB」和「不是音频」，服务器页打开期间不再下载；网络错误、服务器忙不记，下次照常请求。失败原因留在 `LastFailure`，手动点的试听失败时详情页弹出原因。用例 `APreviewTooLargeToKeepIsNotDownloadedAgain` |
| 3 `FromBytesAsync` 留孤儿文件 | 成立 | 写盘不再带取消令牌，写完再检查取消；写盘失败或取消都删掉文件再抛出 |
| 4 非 SHA-1 声明的 Ranked 不一致 | 成立 | `VerifyLocalAsync` 在没有 SHA-1 声明时直接返回本地谱面的 SHA-256 键，与安装时一致；有 SHA-1 时先核对再返回。已确认没有用例断言过旧行为。用例并入 `ADeclarationThatIsNotASha1IsNotCheckedAndAsksForNoRepair` |

### 跟修

10 条全部成立并已修复：详情页 `_state` 与 `UiToast` 关掉富文本；提前停止翻页时不显示页码，到 5000 首时提示用搜索缩小范围；`levels/info` 加载失败或刷新时隐藏「筛选」；标题清洗后为空时回落到 `name`；`Json.Clean` 的去控制字符分支在上限处不留半个代理对；缩略图目录的 `*.tmp` 随清理一起删；被拒的封面记 `[Sonolus] Cover download failed: not a PNG or JPEG` / `image too large to decode` 和 URL；`RedirectTarget` 要求目标有主机名（.NET Core 的 `Uri.TryCreate` 已经拒绝 `https:///x`，Mono 不一定，所以保留这道检查）；`CaptureResponder` 每一跳都映射。

### 审查列为 △ 的条目

- **P3-6 旧名接管**：成立。对照 1.1.3（`24806116`）的代码，封面按 16 到 128 位十六进制哈希命名、试听按任意长度的十六进制哈希命名，不只是 40 位 SHA-1。现在两类都接管：是 SHA-1 且内容相符的移到 SHA-1 名下，其它的移到该地址自己的名下。补了黄金值（`u21e5067689d2e6ab.img`、`url-2f9280054371fd802c7b70e868eaa8f9.mp3`，都按 UTF-8 字节算；按字符算会得到 `u94a109ff0d07c0d4`）和 64 位哈希的接管用例。
- **P3-7 `.tmp` 清理**：成立，缩略图目录已一并清理。
- **P2-14 失败记忆按 URL**：保留现状。失败是「这个地址给出的东西」的属性，换了地址的同一张图可能能下，按 SHA-1 合并会让一个坏镜像连累好镜像。
- **P3-2 `|| !_cover.enabled`**：保留。它让从没显示出来的封面在下次刷新时重试，在途下载按地址去重，不会产生第二次 GET。

### 测试缺口

| 缺口 | 处理 |
| --- | --- |
| 取消不记成失败 | `ADownloadWaitingForItsTurnIsDroppedWhenEveryCallerCancels` 取消后再取同一张，断言会重新请求并拿到结果 |
| 首页 20 张、5000 条、不请求 `/info` | `HomeAsksOnlyForItsSectionsAndShowsTwentyCardsOfEach`（30 首的栏目只建 20 张卡，只请求 `levels/info`）、`AListStopsAtItsLimitAndSaysSo` |
| 10 秒冷却 | 暂无用例：冷却读真实时钟（`Time.realtimeSinceStartupAsDouble`），要测得先注入时钟，留到下次改这段代码时一起做 |
| 按接口的 JSON 上限 | `DetailsMayBeLargerThanAList`：3 MiB 的详情能读，同样大的列表被拒 |
| 旧名黄金值 | 见上 |
| P3-9 回退分支 | 新增 `ARepairWhoseCoverDownloadFailsFallsBackToTheJacketItHad`（旧封面与声明不符，会请求封面，拿到的不是图片就沿用旧封面）；`testing.md` 里原用例的措辞改成它实际覆盖的「直接复用」 |
| 其它 | 空标题、代理对截断补了用例；`{}`、`ProbeAsync` 的 `catch`、iOS 导入失败、缺文件按文件复用沿用已有用例，没有再加；`{"buttons":[]}` 当时并没有用例，第八节补上 |

本批跑过的测试：EditMode `SonolusRequestGateTests|RemoteCoversTests|SonolusPreviewCacheTests|SonolusLevelDetailsCacheTests|SonolusInstallIndexTests|ServerChartImportTests|SonolusProtocolTests|ChartRankPreviewTests|ServerAddressClassifierTests` 全部通过；PlayMode `SonolusBrowseTests|ServerEditPanelTests` 全部通过。

### 文档

`review-final.md` 注明行号基于 `441448c5`、已偏移，改正 `keywords` 与 P3-2 两处措辞；`server-screen.md` 删掉平台名，补上整次下载共用上限、每跳映射示例应答、试听失败记忆、无 SHA-1 声明的 Ranked、任意长度哈希的旧名、缩略图 `.tmp`、页码与筛选的变化；`SonolusModels.cs` 的类注释不再说列表项保留原始 JSON；使用指南写明被防火墙 403 / 503 挡住的网站加不进来。

### 仍需确认

- **真机**：Android 的 `UnityWebRequest` 在 `redirectLimit = 0` 时是否给出 `responseCode` 和 `Location`，以及它是否读重定向正文。
- **产品**：顶栏标题用玩家起的名字；首页栏目超过 20 首时多出的只能从「全部谱面」或搜索找到，没有「查看全部」；被 WAF 挡住的网站加不进来。三项都符合硬约束，是否接受由产品决定。

## 七、复核确认

第六节的处理结果由另一组回到代码逐条复核，基线 `b27bc429`。**本文第二到四节记录的是 `c47585a7` 时的状态，那里的问题在 `b27bc429` 已处理完毕，读的时候注意版本。**

四条发布前修与十条跟修**全部在代码里对到**，没有只改文档的地方：

- 重定向的 `Allowance` 在闸门之后应用（`SonolusClient.cs:414-441/456-492`），`Deadline` 只由第一跳设定、后续跳取剩余秒数，重定向读到的字节从后续上限里扣；测试 `RedirectsShareOneTimeLimit` 用两个各 1.5 s 的跳加 2 s 超时断言必失败，并断言 `IsTooLarge == false`，钉住的是超时而不是大小。
- 试听的失败记忆按缓存名只记 `IsTooLarge` 与 `IsNotAudio`（`SonolusPreviewPlayer.cs:31-40/188-247`），网络与 5xx 不记；`LastFailure` 只让手动点的试听弹原因。
- `FromBytesAsync` 写盘不再带令牌，写完再检查取消，失败或取消删文件（`SonolusLevelInstaller.cs:521-545`）。
- `VerifyLocalAsync` 在没有合法 SHA-1 时返回本地 SHA-256 键（`ChartRankLookup.cs:149-172`），新装与旧条目一致。
- 十条跟修逐处核对：`_state` 与 `UiToast` 关富文本、早停不显示页码且到 5000 首改提示、`levels/info` 失败与刷新时隐藏「筛选」、空标题回落 `name`、`Clean` 的控制字符分支也保代理对、缩略图目录一并清 `.tmp`、被拒封面带 URL 的日志、`RedirectTarget` 要求主机名、`CaptureResponder` 每跳映射。
- P3-6 的两族旧名与 P3-7 的 `.tmp` 都已补齐；`LegacyPathOf` 现在按「16 到 128 位十六进制（封面）/ 任意长度（试听）」认定，非 SHA-1 的裸哈希文件移到该地址自己的未校验名下，正好是 `MediaCacheKey` 的落点，后续下载不会重复。

**旧名黄金值独立复现**（这是唯一能证伪「字节写成字符」的断言）：`https://cdn.test/封面.png` 按 UTF-8 字节的 FNV-1a-64 得 `u21e5067689d2e6ab`，与用例一致；按字符算得 `94a109ff0d07c0d4`，与第六节写的反例一致。`https://cdn.test/试听.mp3` 的 SHA-256 前 16 字节得 `url-2f9280054371fd802c7b70e868eaa8f9`，同样一致。

三处小出入，都不影响结案：

1. **`{"buttons":[]}` 仍没有用例。** 第六节说「`{}` / `{"buttons":[]}` 沿用已有用例」：`{}` 确实被 `{"title":"A website's JSON"}` 这条同路径覆盖，但空数组走的是另一支（`HasLevels = false` → 「这是 Sonolus 服务器，但没有提供谱面」），没有用例钉住。行为本身正确，只是这句措辞不精确。
2. **「本批跑过的测试全部通过」无法从仓库验证。** `TestResults/*.json` 在 `.gitignore:136` 里被忽略；仓库有提交 `TestResults/*.redacted.log` 的惯例，这一批没有加。需要留证据就补一份日志或重跑。
3. **10 秒冷却仍无用例**，第六节已如实说明原因（读真实时钟、需先注入时钟），是上一轮六个测试缺口里唯一未补的一个，可以接受。

仍然挂着的只有三件事，都不是代码问题：Android 真机确认 `redirectLimit = 0` 时是否给出 `responseCode` 与 `Location`（唯一硬风险，不给会让签名 URL 的下载失败）；三项产品决策（顶栏用玩家命名、首页栏目超 20 首不可达、被 WAF 403 / 503 挡住的网站加不进来）；以及 `SonolusClient` 每跳 `progress` 会重置导致进度条可能回跳，属既有行为，本轮未动。

结论：实现与方案一致，`c47585a7` 里查出的 4 + 10 条已全部处理，没有引入新的请求放大。

## 八、对复核确认的处理

基线 `67d4f9f1`。第七节的三处出入和进度条回跳逐条核对：

1. **`{"buttons":[]}` 没有用例：成立，已补。** `ServerAddressClassifierTests.OnlyInfoWithAButtonsArrayIsSonolus` 加了空数组一例（是 Sonolus、`HasLevels = false`）；PlayMode `ServerEditPanelTests.AServerThatOffersNoChartsIsNotAdded` 用示例应答走完整个添加流程：只请求一次 `/sonolus/info`，提示「这是 Sonolus 服务器，但没有提供谱面。」，不添加、不当作网站，卡片留着可以换地址再试。第六节那句措辞已改正。
2. **测试结果无法从仓库验证：维持。** 测试结果不进仓库。本节在 `67d4f9f1` 加上改动后重跑：EditMode 用第六节的筛选条件，235 例全过（含本节新加的 7 例）；PlayMode `SonolusBrowseTests|ServerEditPanelTests` 20 例全过。要核对就按这两条筛选重跑。
3. **10 秒冷却无用例：维持。** 要先把冷却改成可注入时钟，留到下次改 `SonolusBrowsePage` 时做。
4. **进度条每跳重置：成立，已修。** `SendOnceAsync` 原先每一跳都按本跳的 `Content-Length` 报进度；读重定向正文的后端上，3xx 那一跳会先报到 1，下一跳又从 0 开始。现在进度由 `SonolusClient.TryProgress` 给出，3xx 那一跳不报告，进度条只跟给出文件的那一跳；大小上限的检查不变。编辑器的 curl 后端不读重定向正文，回跳在编辑器里看不到，所以用例直接固定 `TryProgress`（`SonolusRequestGateTests.ARedirectHopReportsNoProgress`、`TheHopWithTheFileReportsItsShareOrUnknown`）。没有增加请求。

仍然挂着的：Android 真机确认 `redirectLimit = 0` 时的 `responseCode` 与 `Location`（顺带看重定向正文读不读）；三项产品决策。

## 相关文档

- [review-1](./review-1.md)：首轮 42 条
- [review-3](./review-3.md)：终裁
- [review-5](./review-5.md)：结案
- [review-final](./review-final.md)：修复方案
- [服务器页面](../../architecture/server-screen.md)
- [测试覆盖范围](../../operations/testing.md)
