# Sonolus 服务器审查终裁（review-3）

本文是[review-1](./review-1.md)（42 条）与[review-2](./review-2.md)（逐条复核）的终裁。代码基线 `dev` 的 `514ce23f`；Sonolus 代码自 `efeae727` 起未变，两个提交之后只加了文档，所以全部行号仍然有效。

裁定口径沿用前两份：**服务器完全不可信、不可预测**；**不重复、不过度请求**是硬要求；**显示与状态的准确性优先级低**。凡 review-2 的减轻/加重理由与这个口径冲突，都按口径重写理由——级别可以采纳，理由不能留下错误结论。

## 方法

- review-1 的 5 名审查员（互不可见）各自拿到 review-2 中与自己模块相关的改判，逐条回代码裁决；主代理不转述、不预判。
- 主代理独立复核了 9 处事实点，作为裁定依据：评论 `time` 的范围检查与 catch 清单（`SonolusModels.cs:589`、`SonolusLevelPage.cs:997/1162`）、`MeansWebsite` 与闸门 429 的交互（`ServerAddressClassifier.cs:86`、`SonolusRequestGate.cs:49-53`）、重定向后 `host` 的取值（`SonolusClient.cs:325-327/371-373`）、`Resolve` 的 `..` 与跨域（`SonolusServerAddress.cs:193-213`）、接管块缺 `MarkCoverUsed`（`RemoteCovers.cs:235-245`）、`TryAutoPreview` 的整首风险（`SonolusPreviewPlayer.cs:22/49`）、入库后的同步链（`SonolusLevelInstaller.cs:618-630`、`SonolusLevelPage.cs:756-757`）、排行榜第 0 页回退（`SonolusLevelPage.cs:1121-1127`）、`SonolusServerInfo.From` 的宽容解析（`SonolusModels.cs:429-451`），以及音频 `data` 的测试断言（`Assets/Tests/PlayMode/LibrarySmokeTests.cs:1267`）与封面状态测试（`SonolusInstallIndexTests.cs:125`）。
- 未跑 Unity、未联网实测；凡依赖运行时行为的结论逐条标了「待真机」。

## 结论摘要

| 级别 | review-1 | review-2 | **终裁** | 变化 |
| --- | --- | --- | --- | --- |
| P1 | 2 | 1 | **1** | P1-1 降 P2（同意）；P1-2 维持 P1 |
| P2 | 17 | 12 | **14** | 同意 5 处降级、2 处撤销、3 处只记录；**驳回 1 处降级（P2-5）**，**提级 1 处（P3-13）**，P1-1 并入 |
| P3 | 23 | 23 | **23** | 回收 P2-3 / P2-6 / P2-8 / P2-16；新增主线程拷贝一条 |
| 只记录 | — | 6 | **3** | P2-17、P3-5、P3-15 |
| 撤销 | — | 2 | **2** | P3-10、P3-14；另有第三节 `efeae727` 第 5 点一并撤销 |

合计仍有 **1 项 P1、14 项 P2、23 项 P3**。整体判断不变：**没有失控的请求风暴，浪费集中在「同一资源请求两次」与「失败后无节流重试」**，其中最贵的一笔是「更新」路径整包重下（P2-4）。

**接受 review-2 的 9 处**：P1-1 降级、P2-3 / P2-6 / P2-8 / P2-16 降级、P2-17 改只记录、P3-5 改只记录、P3-10 撤销、P3-14 撤销、第三节 `efeae727` 第 5 点驳回、P3-1 / P3-11 / P3-22 的表述修正。

**驳回或改写 review-2 的 8 处**：P2-5 应留 P2；P3-13 应升 P2；P3-9 不该只记录；P2-3 的三条理由里两条错；P2-17 的反对理由错（并给了零请求的替代修法）；P2-11 的触发点写错；P2-15 的崩溃面写窄；P3-21 把静态确定的部分挂在了真机上。

## 一、终裁表

按终裁级别排列。位置相对 `Assets/Game/Runtime/OpenSekai/`。

### P1

| 原号 | 问题 | 位置 | 与 review-2 的差异 |
| --- | --- | --- | --- |
| P1-2 | 应答解析与首页建卡都没有数量上限，服务器单方触发 OOM/ANR | `SonolusModels.cs:181-192/388-398`、`SonolusBrowsePage.cs:726-740` | 维持 P1。review-2 的「部分成立」只对了一半：建卡是触发点（`new SonolusLevelCard` 在 `:730`，`:676-679` 是外层循环），但解析层上限仍是必需的——它是唯一同时约束首页、搜索表单、详情 `sections`、评论、记录的契约点。两处都要改，且列表项不该继续持有 `Raw`（`SonolusModels.cs:175`），否则整份 DOM 被钉在内存里 |

### P2

| 原号 | 问题 | 位置 | 与 review-2 的差异 |
| --- | --- | --- | --- |
| P2-1 | 探测失败被判成网站（429/503/5xx/超限/本地限流都算），服务器被静默存成网页服务器；**反方向同样错**：任何 2xx JSON 都被 `SonolusServerInfo.From` 当成 Sonolus 卡片 | `ServerAddressClassifier.cs:86`、`ServerAddPanel.cs:179`、`SonolusModels.cs:429-451` | 合并 review-2 的新发现（它给 P3）。同一判断的两个方向、同样的持久化代价，必须一次改完：只认 404/405/410 或「应答了但不是 Sonolus 数据」为网站；`From` 要有最低字段要求 |
| P2-2 | 音乐下载固定发两次 GET：先探测文件头再整包重下 | `SonolusClient.cs:219/223`、`:264-283` | 范围收窄为**只发生在临时游玩**（下载/更新/修复走 `KeepOrDownloadAsync`，只有一次）。修法：只发一次，按文件头判格式后写临时文件、用 `file://` 解码（`LibrarySmokeTests.cs:1263` 已验证无扩展名 `file://` 可解码），第六节第 2 条随之消失 |
| P2-4 | 「更新」与「已装文件缺失」不复用已通过校验的部分 | `SonolusLevelInstaller.cs:299-303` | 维持 P2，并补 review-2 的两点：(a) **只改封面也判 Outdated**（`:189`），随后谱面与音乐整包重下，比 review-1 写的更常见；(b) 修法有前置条件——`KeepOrDownloadAsync:354` 在声明 hash 为空时无条件采用 kept，对 Outdated 不安全，只在「声明了合法 SHA-1 且一致」时复用 |
| P2-5 | `.pending` 无法恢复时，之后每一次安装都失败，且每次重试整包重下 | `SonolusLevelInstaller.cs:662-663/726-744` | **驳回 review-2 的 P3**。触发面比「pending 与索引同时坏」宽：反序列化失败、Id/Key 不合法、目录名不合法、索引不一致、索引指向的曲包读不出，任一条就够；恢复在**全部下载完**之后才执行，所以每次重试都要整包重下（最多约 290 MB），且没有任何路径会再修它。概率低但后果是确定性失效，属 P2 |
| P2-7 | 封面并发去重键是 URL 作用域，同一份字节的不同签名 URL 并发下两次 | `RemoteCovers.cs:177/193` | 维持。修法风险已排除：把在途键换成 `VerifiedCacheKey` 不会写坏已验证名——`StorePathOf` 只在 `IsVerifiedBy(bytes)` 为真时才用 `sha1-` 名（`SonolusCoverCache.cs:52-53`），未通过校验的字节只能落在 `media-` 键下 |
| P2-9 | 取消即中止在途下载（隐藏页面 / 视口滑出 / 详情页封面重启），回来重下 | `RemoteCovers.cs:205-221`、`SonolusLevelPage.cs:464-467/526`、`SonolusBrowsePage.cs:231` | 维持。详情页那半的时序已核实：`Cancel(ref _coverLoad)` 返回前，`FetchAsync` 的 `finally` 已删掉 `_pending` 并中止旧下载，紧接着的新请求必然重发（UniTask 的取消续体在同一调用栈同步执行） |
| P2-10 | 列表失败后每个滚动事件都重发（无冷却、无负缓存） | `SonolusBrowsePage.cs:517-536` | 维持。文案「滚动到底部重试」说明是有意设计，代价是失败服务器被反复打 |
| P2-11 | 分页没有终止保证 | `SonolusBrowsePage.cs:488-493/512/547`、`SonolusModels.cs:491-494` | 维持 P2，但**触发点要改写**：不是「滚到底」，而是每页成功后无条件自续（`:512`），一页不足一屏时点开列表就会自续，最多约 15 个请求（一页 1 条时 14 次自续）；真正无界的是总条数、去重与 cursor 不前进。`(int)` 越界转换在 `SonolusClient.cs:100/168/187`，x64 与 ARM64 结果不同，待真机 |
| P2-12 | 服务器可把整首歌当试听，打开详情自动整首下载并反复淘汰 | `SonolusPreviewPlayer.cs:22/49/109`、`SonolusLevelPage.cs:837` | 维持。修正两处数字：50 MB 上限在 `SonolusPreviewCache.cs:17`，24 MiB 是单次下载上限（`:22`）；典型整首歌 3–8 MB，所以「反复整首下载」实际是缓存只放 6–16 首，比 review-1 的描述更常见 |
| P2-13 | 封面只验 8 字节魔数、尺寸不受限 | `RemoteCovers.cs:251`、`App/UI/AndroidImageDecoder.cs:81-90` | 维持。`width*height*4` 是 int 运算会回绕，`decodeFile` 先做 GB 级分配；最终是原生 OOM 还是 `AndroidJavaException` 被吞，待真机 |
| P2-14 | 封面失败不记忆，卡片回收或重进页面就再下一次 | `RemoteCovers.cs:251-286` | 维持。修法有个必须避开的陷阱：`DownloadAsync` 的取消与真失败共用 `result = null`，按「null 即失败」记忆会把被滚动取消的封面整会话拉黑；要区分取消，且只在实例内记忆 |
| P2-15 | 高级搜索表单由服务器决定：`query` 重名即崩，且该 session 内筛选永久坏 | `SonolusModels.cs:388-398`、`SonolusSearchPanel.cs:108/151-152/81/221/261`、`SonolusBrowsePage.cs:338-366` | 维持 P2，范围比 review-2 写的宽：两个方向都会崩（前者多 → `Refresh` 越界；前者少 → `RestoreValues` 越界），且不是「被吞」——没有人 catch，异常进 UniTask 未观察处理器，之后每次点筛选都重复抛。默认值无上限那一半同意降 P3（每次提交只发一次请求，后果是 URL 与 `servers.json` 膨胀） |
| P1-1 | 评论 `time` 越界抛异常，评论页签在本页实例内永久卡住 | `SonolusModels.cs:584-589`、`SonolusLevelPage.cs:939/997-1010` | 同意降 P2。补两点：`_commentsStarted` 的复位只在 `catch (SonolusException)` 的重试闭包里，本路径走不到；「重进再试」要求玩家重进详情后**再点一次**评论页签，评论请求不随详情缓存走 |
| P3-13 | `rating` / `playLevel` 无上限，坏的等级会放大本地 Ranking Score、金币与等级成就 | `SonolusModels.cs:140-142`、`SonolusLevelInstaller.cs:793/802`、`Game/Shared/Packages/SongPackageManifest.cs:225-228`、`App/UI/Best30Index.cs:54/62/82` | **提级**（review-1 与 review-2 都判 P3）。`Normalize` 只夹负值、没有上限；`playLevel` 是 `RankingRules.BasePoints`、金币（`playLevel * 25`）与 `PlayLevel >= 32/33` 类成就的乘数，而 `Eligibility` 只拒 `<= 0`。Sbuga 服务器谱面恒 Ranked，所以「服务器自定 `rating` + 玩家安装游玩」会写进 Best 30。这是本轮唯一有经济后果的条目，与服务器负担无关，优先级按「不可信数据落到本地经济」排 |

### P3

| 原号 | 问题 | 位置 | 与 review-2 的差异 |
| --- | --- | --- | --- |
| P2-3 | 服务器给的地址没有边界：跨域绝对 URL 直连并带 `OpenSekaiAtlas` UA、重定向最多 8 跳且 origin 不复核、429 的 backoff 记在原 host | `SonolusServerAddress.cs:193-213`、`SonolusClient.cs:322-327/371-373` | 同意降 P3，但**三条理由里两条要改**（见第二节）。留待修复的实质只有两条：完成后校验最终 origin（必须仍是 HTTPS 且未跨 host），以及 `Backoff` 用响应实际所属 origin |
| P2-6 | iOS 上导入失败会删掉已下好的压缩包 | `ServerChartDownloads.cs:198-203`、`Assets/Plugins/iOS/OpenSekaiWebView.mm:701-702` | 同意降 P3，但「重下打的是网页服务器、不是 Sonolus」不能当减轻理由——opensekai.com 正是因 `OpenSekaiAtlas` 流量被移除游戏内浏览的那家站。真正该收窄的是 `ImportAsync` 的 catch 不分错误类型：只有 `InvalidDataException`（确实不是曲包）才该删包，IO/空间不足/入库后异常保留文件 |
| P2-8 | 接管的 1.1.3 旧封面没有标记使用 | `RemoteCovers.cs:235-245` | 同意降 P3，但**两条理由都不成立**（见第二节）。真实影响：打开页面那次 trim 在接管之前，幸存者才被接管，而它们仍是最冷的；同一会话里第一笔新下载触发的 trim 会先删它们，代价是每个被接管封面多下一次 |
| P2-16 | `servers.json` 损坏时静默清空，下一次保存即覆盖 | `ServerRegistry.cs:316/325-345/370-382` | 同意降 P3（文件只由本地原子写入，与服务器不可信无关）。review-2 的两条补充已核实：单条 `id` 是对象时 `(string)` 强转抛 `ArgumentException` 并中断循环（前面保留、后面全丢）；`servers` 不是数组时连 warning 都不打。修复仍值得做（隔离坏文件 + 坏条目跳过，三行） |
| P3-1 | `/sonolus/info` 每个会话重问一次，且它是整页的单点失败 | `SonolusClient.cs:76-79`、`SonolusBrowsePage.cs:328-334`、`ServerAddPanel.cs:159-168` | 表述更正：「添加时的探测结果被丢弃」不对——名称留空时会用 `info.Title`（`:168`）。真重复的是**打开时的** `/info`：`SonolusSession.Info` 从不被写入，而它唯一消费者是顶栏标题（`Entry.Name` 本来就兜底），并且它 `await` 在 `/levels/info` 之前，失败会连带整页失败 |
| P3-2 | 详情页 `coverChanged` 也比较 `Hash`，用请求换新鲜度 | `SonolusLevelPage.cs:458-467` | 同意只比较 `Url`。漏掉的只是「当前会话内同 URL 换图」，下次列表刷新带新声明就会换 |
| P3-3 | 试听被 `OnHidden` 取消，来回切页重下同一段音频 | `SonolusLevelPage.cs:261-266` | 收窄为「只有下载进行中被隐藏才重下」；已下完的会命中磁盘（`SonolusPreviewPlayer.cs:101`） |
| P3-4 | 手机上搜索框失焦即发一次搜索请求 | `SonolusBrowsePage.cs:130-138/411` | 收窄为「输入新文字后点到别处」；按 Done 的第二次调用被同 label 判断挡掉，`:133` 的注释已过时，删掉 `onEndEdit` 监听不会丢「Done 即搜索」 |
| P3-6 | 1.1.3 里非 40 位裸哈希命名的旧文件永远不被接管 | `SonolusCoverCache.cs:72-76`、`SonolusPreviewCache.cs:39-59` | 维持。代价只是每个资源多下一次，之后按 LRU 自然淘汰 |
| P3-7 | 接管失败静默；原子写的 `.tmp` 残留不计入也不删 | `SonolusCoverCache.cs:94-97/174/183` | 维持（旧文件那半收窄：它匹配 `*.img`，会被 trim 计入并淘汰，不是永久泄漏）。`.tmp` 那半照旧；试听目录用 `GetFiles()` 反而会清 |
| P3-8 | 非 SHA-1 的声明 hash 被当成可校验：封面每次安装重下，整包也不复用，旧包还会被永久标成需修复 | `SonolusLevelInstaller.cs:241/354/921/929-935`、`ChartRankLookup.cs:150-156`、`SonolusModels.cs:32-44` | 维持 P3 但加重：只有 `SonolusSrl.Sha1` 做了「40 位十六进制」判定，其余五处直接用 `.Hash`。`ReadCachedCover:921` 遇到非 SHA-1 声明永远不命中（读到了磁盘字节又丢掉、再下一次），`KeepOrDownloadAsync:354` 让整包不复用，`HasDifferentHash:241` 让该服务器下旧包第一次打开就被记成 NeedsRepair 并去「修复」——修复又因 `:354` 重下整包 |
| P3-9 | 封面缺失被记成「已匹配」，修复/更新时不会沿用旧包的 jacket | `SonolusLevelInstaller.cs:398-402/1005-1006`、`SonolusInstallIndexTests.cs:125` | **驳回「只记录」**：前半确实是有意设计（测试钉住了「缺封面也算匹配」，记成不匹配会永远 Outdated、整包重下），但「修复/更新时封面取不到、不沿用旧 jacket」是可避免的回归，修法零请求（旧 jacket 就在本地，复制即可） |
| P3-11 | 超长曲名让目录名超限，安装必失败且每次重试重下整包 | `Game/Shared/Packages/SongPackageStorage.cs:123-139`、`SonolusLevelInstaller.cs:788-789` | 维持。根源在 `CreateFolderName`（本地导入 zip/文件夹/复制同样受影响），修那里才覆盖全部入口 |
| P3-12 | `Imported?.Invoke()` 在 try 之外 | `ServerChartDownloads.cs:225` | 维持。两个订阅者，前一个抛异常会让后一个与成功提示都不执行 |
| P3-16 | UntitledCharts 名称格式一变，Ranked 静默全失效 | `ChartRankCache.cs:37/67-68/89-94/145` | 维持。补一条代价：改用哈希键会让现存 `ChartRanks/UnCh-*.json` 全部失联、每张已装谱面重新核验（一次性请求），所以要么在正则放宽时保留安全字符集，要么改哈希并做本地改名迁移 |
| P3-17 | `www.opensekai.com` 会先被探测一次 | `ServerAddressClassifier.cs:89-91` | 维持（`IsOpenSekaiSite` 要求 host 严格相等，地址规范化不去掉 `www`） |
| P3-18 | 服务器列表重建一帧抽干、不取消进场动画，建卡途中变化会出现重复卡片 | `ServerListPage.cs:62/152-166` | 维持，review-2 的「重复卡片」补充属实 |
| P3-19 | 详情缓存 64 条整体清空；缓存只活在单个 session | `SonolusClient.cs:52/108-128`、`ServerScreen.cs:311/348` | 维持。session 不共享是更大的因素 |
| P3-20 | 详情简介与榜单无上限 | `SonolusLevelPage.cs:1047-1078`、`LibraryDropdown.cs:258-286` | 维持，表述修正：`SetupBoards` 只复制标题，建对象发生在打开下拉时 |
| P3-21 | 下载后 body 至少多一份托管拷贝，音乐再解 PCM | `SonolusClient.cs:209/226-230` | 维持 P3。**修正框架**：下载/更新/修复走的 `DownloadHandlerBuffer.data` 必然是完整托管拷贝，所以「256 MiB 音乐峰值约 512 MiB」是静态确定的，不需要真机；真机只剩两问——Android 上音频 `data` 是否同样非空、峰值是否真 OOM（`LibrarySmokeTests.cs:1267` 已在编辑器逐字节断言非空） |
| P3-22 | 「加载更多」无总量上限；第 0 页为空时额外请求一次前几名 | `SonolusLevelPage.cs:1116-1160` | 维持，两处修正：主逻辑在 `:961-995`；`GetTopRecordsAsync` 回退是「只填 topRecords」的服务器的唯一数据来源，**不该删**，应按榜单记住第 0 页（含空结果） |
| P3-23 | 服务器文本无长度/控制字符过滤，且可注入 TMP 富文本 | `SonolusModels.cs:650-654`、`LibraryWidgets.cs:99-108`、`ServerWidgets.cs:305` | 维持，修法必须定向：不能全局关 `richText`（全 App 至少 21 处本地文案依赖它），只对承载服务器文本的 label 关，或在解析层转义 `<`/`>` |
| 新 | 入库时最多约 290 MB 的目录拷贝、删 staging、删旧包都在主线程同步执行，界面冻住 | `SongPackageManager.cs:197-218/753-762`、`SonolusLevelInstaller.cs:621-622/626-629/653` | review-2 新发现，维持 P3（真机 >5 s 则 P2）。它与 P3-10 撤销同源：同一段「没有让出点」既让取消插不进来，也让界面冻住；将来若把拷贝挪到工作线程，必须在拷贝后补一次 token 检查并走恢复，否则重新打开 P3-10 的窗口 |

### 只记录 / 撤销

| 项 | 终裁 | 理由 |
| --- | --- | --- |
| P2-17 Ranked 核验在未发出的请求上也锁 10 分钟 | **只记录（锁不改，文案必须改）** | 同意降级，但**驳回 review-2 的反对理由**，见第二节 |
| P3-5 trim 删屏上封面 | **只记录** | 删除是 `LastUsed` 的严格前缀，日常不会删到刚用的；「永久占位」经复核不成立（失败结果以 `path\|version` 为键，重下后版本变），审查员已自行撤回 |
| P3-15 Ranked 核验不可取消 | **只记录** | 请求已发出，取消不减少服务器侧计数；完成反而落盘、省掉后续重试 |
| P3-10 取消落在入库拷贝期间 | **撤销** | `:620` 之后一路同步到 `SonolusLevelPage.cs:757`，全程无 `await`/`Yield`，取消只能从主线程置位，插不进来。review-1 判错 |
| P3-14 相对 URL 的 `..` | **撤销** | 逃出前缀后仍在同一 host，而服务器本来就能直接给同 host 任意绝对 URL，零额外能力 |
| 第三节 `efeae727` 第 5 点（`Settled` 后只能删包重下） | **撤销** | `ObserveRankAsync` 在 `ScoreKey` 为空时用本地谱面对照当前声明重新核验（`SonolusLevelInstaller.cs:415-432`），零请求；服务器改对声明就恢复 Ranked。review-1 判错 |

## 二、驳回与改写 review-2 的 8 处

1. **P2-3「backoff 记在原 host 反而更保守」——错。** `host` 在发送前从 `request.url` 算出（`SonolusClient.cs:325-327`），`Backoff` 用的就是它（`:371-373`），而资源可以直连任意 host（`SonolusServerAddress.cs:203-206`）。只要服务器是「API 在 A、媒体在 B、A 302 到 B」这种形状，B 回 429 会让 **A 被停、B 不受影响**，直连 B 的封面/试听继续按 4 并发打。正确表述：跨域下载不增加请求数、降级被 `insecureHttpOption: 0`（`ProjectSettings/ProjectSettings.asset:817`）挡住，所以是 P3，但「更保守」不成立。附带更正「每 host 最多 4 并发」这条保证：重定向时目标 host 的 `InFlight` 不 +1、令牌桶不扣，B 若同时被直连可以到 8 个并发。
2. **P2-3「UA 只有版本号」——不是缓解。** 可归因的 token 是 `OpenSekaiAtlas` 本身；这个项目自己记录过后果（`docs/architecture/server-screen.md:101`：站方反映该 UA 造成大量流量，整套游戏内浏览因此移除）。正确表述：每次跨域下载只是 1 次照常请求，影响面与它造成的流量成正比。
3. **P2-17「修复方向会增加请求」——对闸门暂停这一种情况是错的。** 闸门在 `SonolusRequestGate.cs:49-53` 就抛，`request.SendWebRequest()`（`SonolusClient.cs:328`）根本没执行，所以**去掉应用层冷却一次请求都不会多**。正确修法：把「本地拒绝」与「服务器答了」分开——本地拒绝（闸门暂停）不写冷却、只改文案为「稍后再试」；5xx/401/403 这种确实答了的保持冷却。顺带更正 review-2 的「真正没发出去的只有两种」：空名那条根本不进 `CheckRemoteAsync`（`ChartRankLookup.cs:61-62` 就返回），实际只有闸门暂停一种。
4. **P2-5 降 P3——偏低。** 见终裁表。触发不需要「pending 与索引同时坏」，反序列化/Id/Key/目录名/一致性/索引指向任一条就够；恢复在全部下载完之后，重试即整包重下，且没有修复路径。
5. **P2-8 的两条减轻理由——都不成立。** (a) 打开页面的那次 trim（`RemoteCovers.cs:67-73`，`keep=null`）发生在接管之前，它清掉的是本来也轮不到浏览的最老一批，**幸存者才被接管**；(b)「没超配额时不会删」字面正确但无关——`MarkCoverUsed` 的意义就只在超配额时。真实影响是「每个被接管的封面多下一次」。级别仍 P3，因为没有额外的请求放大。
6. **P2-11 的触发点——写错。** 自续不是「滚到底」才发生，而是每页成功后无条件再判（`:512`），所以打开列表就会自续；量级有界（一页 1 条约 15 个请求）。无界的是总条数、去重与 cursor 不前进。
7. **P2-15 的崩溃面——写窄了。** 两个方向都会崩、抛点有三处、且不是静默吞异常（没有人 catch），后果是该 session 内筛选永久坏。
8. **P3-21 的框架——半条挂错了。** 下载路径的双份拷贝是静态确定的，不需要真机；只有 Android 音频 `data` 与峰值是否 OOM 待真机。

## 三、审查员自我更正

- M3 撤回 P3-5 的「永久占位」：失败缓存以 `path|version` 为键，重下后版本变，占位不会持续。
- M4 撤回两处：P3-10（漏了「UniTask 对已完成任务不切帧」）与第三节 `efeae727` 第 5 点（漏了 `ObserveRankAsync` 的本地重核验）。
- M1 更正 P3-1 的表述（探测结果没有被丢弃，只是没留在会话里）与自己上一轮对 P2-17 修法的背书（没区分「本地拒绝」与「服务器答了」）。

## 四、两次提交的终裁

**`8fe9c88f`**：配额共用、访问时间标记、网页下载先确认再删、iOS `IntPtr`+`Free` 达成。未闭合的是「校验结果只写内存」（被 `efeae727` 的 `RecordRepairCheck` 补上）与 P3-9 的封面状态收窄项。

**`efeae727`**：SHA-1 共用（磁盘层）、1.1.3 接管、整秒时间戳、批量一次 trim、`Settled` 语义、`RecordRepairCheck` 不丢更新均达成。未达成的仍是四条，终裁级别如下：

1. 请求层去重（P2-7）：磁盘层共用，并发仍按 URL 键。
2. 接管后未标使用（P2-8 → P3）：代价是每个被接管封面多下一次。
3. 复用入口绑死 NeedsRepair（P2-4）：更新路径仍是最大单笔流量。
4. 接管只覆盖 40 位裸哈希一族（P3-6）。
5. 原第 5 点（`Settled` 后只能删包重下）**撤销**。

## 五、仍然待真机 / 未决

1. `(int)Json.Number` 越界：x64 是 `int.MinValue`（cursor 模式、无 cursor 即停），ARM64 大概率饱和成 `int.MaxValue`（页码模式、永不结束）。两种都影响 P2-11 的表述，不影响级别。
2. 超时是否落到 `ConnectionError`：若否，会走 `InvalidResponse`，仍被 P2-1 判成网站——结论不变，随 P2-1 一起修。
3. Android 上音频 `downloadHandler.data` 是否同样非空（影响 P3-21 与临时游玩那半）；以及 256 MiB 音乐的实际峰值是否 OOM。
4. 20000×20000 PNG 的结局：原生 OOM 还是 `AndroidJavaException` 被吞（P2-13）。
5. `P2-9` 详情页那半的推断依赖 UniTask 取消续体同步执行；已在包源码里核对，但真机上若 UniTask 走 `MainThread` 切帧，需复核。
6. 跨文件重复请求（本轮模块外）：`App/Playback/DanSongPreparation.cs` 未安装时新建 `SonolusClient` 再取详情——多出一次详情 JSON，紧随其后就是整包下载，属只记录；下一轮可与 `ChartRankLookup` 一起归到「请求策略」。

## 六、最终修复顺序

按「先拿掉零成本的浪费，再动有前置条件的复用」排：

1. **一行级、零风险**：P1-1（`time` 上限 + 兜底 catch）、P3-2（只比较 `Url`）、P3-17（接受 `www`）、P2-8（接管后补 `MarkCoverUsed`）、P3-4（删 `onEndEdit` 监听）。
2. **直接多打服务器的**：P2-2（临时游玩只请求一次音频）、P2-7 + P2-9（在途键改已验证名、已发出的下载不中止、`LoadCover` 不在封面未变时重启）、P2-14（失败记忆，先区分取消）、P2-10（失败冷却）、P3-1（打开时不取 `/info`）。
3. **最大的单笔流量**：P2-4（有索引项就按文件复用；Outdated 只在合法 SHA-1 一致时复用）、P2-12（`preview` 与 `bgm` 同源按无试听处理，`MAX_BYTES` 降到片段量级）。
4. **会让功能永久坏的**：P2-5（下载前先恢复、失败不发请求，坏 pending 改名隔离）、P2-1 + `SonolusServerInfo.From`（一次改完两个方向）、P3-8（统一用 `SonolusSrl.Sha1`，优先安装器侧）、P2-15（按 `Query` 去重、异常兜底）。
5. **不可信输入的上限**：P1-2（首页每栏目只建前 N 张 + 解析层上限 + 列表项不保留 `Raw`）、P2-13（先读图片尺寸）、P2-11（总量上限 + 按 `name` 去重 + 空页/cursor 判停）、P3-13（夹取 `rating`/`playLevel` 上限）、P3-23（对服务器文本定向转义）。
6. 其余 P3 按模块合批；`SonolusCoverCache` 的接管失败与 `.tmp` 清理可合成一次改动。
7. **不做**：P2-17 的「冷却只在真正收到应答时写」按原样不做，改成「本地拒绝不写冷却 + 文案改」。

## 相关文档

- [review-1](./review-1.md)：首轮 42 条
- [review-2](./review-2.md)：逐条复核
- [服务器页面](../../architecture/server-screen.md)
- [服务器使用指南](../../guides/server-chart-downloads.md)
- [上一轮修复复核（2026-12-06）](../review-2026-12-06/fix-review.md)
