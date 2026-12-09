# Sonolus 服务器审查复核（review-2）

本文对[review-1](./review-1.md) 的 42 条问题和第三、六节的判定逐条复核。代码基线是 `dev` 的 `95f16c35`，Sonolus 代码与 review-1 审查的 `efeae727` 一致。判定口径沿用 review-1：服务器完全不可信；不重复、不过度请求是硬要求；显示和状态的准确性优先级低。

## 方法

- 按 review-1 的模块分成 5 组。M1 连接与地址、M2 解析与登记、M4 下载与修复、M5 浏览与详情各交给一名复核员，四人互不可见。M3 媒体缓存由主审自己核。复核员拿到的是 review-1 原文和代码，每条都要回到代码行给出结论。
- 主审回到代码抽查了改动最大的结论：P1-1、P1-2、P2-1、P2-2、P2-4、P2-11、P2-12，以及两条被推翻的（P3-10、第三节 `efeae727` 第 5 点）。抽查结果与复核员一致。
- 没有跑 Unity，也没有联网实测。涉及 UnityWebRequest 后端、IL2CPP 数值转换、Android 解码行为的结论标为「待真机」。

编号沿用 review-1：同级别按其第一节表格自上而下计数。下文位置都相对 `Assets/Game/Runtime/OpenSekai/`。

## 结论摘要

42 条里：**成立 28 条、部分成立 12 条、不成立 2 条**。复核后的级别：

| 级别 | review-1 | 复核后 | 变化 |
| --- | --- | --- | --- |
| P1 | 2 | 1 | P1-1 降为 P2 |
| P2 | 17 | 12 | P2-3、P2-5、P2-6、P2-8、P2-16 降为 P3；P2-17 改为只记录 |
| P3 | 23 | 23 | 降下来 5 条；P3-5、P3-9、P3-15 改为只记录，P3-10、P3-14 撤销 |
| 只记录 / 撤销 | — | 6 | |

整体判断与 review-1 一致：没有失控的请求风暴，浪费集中在「同一资源请求两次」和「失败后无节流重试」。有三处要改 review-1 的结论：

1. **P2-17 的修复建议会增加请求，不应采纳。** 「冷却只在真正收到应答时写」会让本来被锁住的请求放出去，与硬要求相反。
2. **P2-2 的范围写大了。** 两次 GET 只发生在临时游玩，下载、更新、重新下载都只请求一次音乐。
3. **两条不成立：** P3-10「取消落在入库拷贝期间」，入库到页面收尾之间没有让出帧的点，取消插不进来。第三节 `efeae727` 第 5 点「Settled 之后只能删包重下」，每次打开详情页都会在本地重新核验，零请求。

复核中新发现 6 处，见第三节。

## 一、逐条结论

### P1 与 P2

| 原号 | 结论 | 复核后 | 依据与修正 |
| --- | --- | --- | --- |
| P1-1 评论 `time` 越界 | 成立 | **P2** | `SonolusModels.cs:589` 大于 253402300799999 ms（含微秒时间戳、Infinity）抛 `ArgumentOutOfRangeException`。`SonolusLevelPage.cs:997/1000` 只 catch 取消和 `SonolusException`，评论页签停在「正在加载」，`_commentsStarted` 不复位，切页签不重试。只影响一个可选页签，应用不崩，也不多发请求，所以降级。不过修复只要一行，仍排第一。「永久」只对当前页面实例成立，重进详情会再请求一次然后再卡住。修复：加上限判断，并给 `LoadCommentsAsync` 加兜底 catch。 |
| P1-2 无数量上限 | 部分成立 | P1 | 起决定作用的是建卡，不是解析。`SonolusBrowsePage.cs:676-679` 的 `BuildHome` 在同一帧为每个栏目的每一条同步 `new SonolusLevelCard`，没有虚拟化也没有上限。几十 KB 的 `{"name":"x"}` 数组就能造出几千张卡，用不着 8 MiB。只在 `ListFrom` 加条数上限挡不住 `JToken.Parse` 的 DOM 内存；8 MiB 文本是否 OOM 要看机型（待真机）。修复：每个栏目只建前 N 张，`ListFrom` 截断到几百条。 |
| P2-1 探测失败判成网站 | 成立 | P2 | `ServerAddressClassifier.cs:86` 规则是 `!IsNetworkFailure` 即网站。429、503、5xx、401、403（`SonolusClient.cs:369-376`）、超限、闸门暂停（`SonolusRequestGate.cs:49-53`）都会被存成 WebView。存错以后，编辑时地址不变就沿用旧类型（`ServerAddPanel.cs:130-133`），只能删掉重加。只有 `SonolusOrWeb` 这条路受影响。修复：只有 404、405、410 或「应答了但不是 JSON」才算网站，其余都按失败报出。 |
| P2-2 音乐两次 GET | 部分成立 | P2 | 只有 `SonolusLevelInstaller.cs:514` 的 `LoadTemporaryAsync`（临时游玩）调 `DownloadAudioAsync`。先用不带 Range 的 GET 读 12 字节然后中止，再用 `GetAudioClip` 整首 GET 一次。下载和修复走 `KeepOrDownloadAsync`，只请求一次。修复：先用 `DownloadAsync` 取一次字节，按文件头判断格式，写临时文件后用 `file://` 解码。`LibrarySmokeTests` 已验证无扩展名的 `file://` 可以解码。改完以后，第六节第 2 条也就不存在了。 |
| P2-3 地址无边界 | 部分成立 | P3 | 跨域绝对 URL 是注释写明的 CDN 设计，UA 只有版本号，请求是匿名的。backoff 记在原 host 反而更保守，后续请求先经过原 host，会一起被挡住。是否会被重定向降级到 HTTP 静态看不出来：`insecureHttpOption: 0`，加上 Android 默认禁止明文，大概率被拦住，待真机。 |
| P2-4 更新与文件缺失不复用 | 成立 | P2 | `SonolusLevelInstaller.cs:299-300` 只在 NeedsRepair 时取已装包。另有一种更常见的情况 review-1 漏了：只改封面也判 Outdated（`:189`），然后谱面和音乐整包重下。注意：Outdated 时不能无条件复用。`KeepOrDownloadAsync` 在声明 hash 为空时直接采用 kept（`:354`），而 URL 或 version 变了的更新正好可能没有 hash。修复：有索引项就按文件分别取已装的谱面和音乐；Outdated 时只在声明了合法 SHA-1 且一致时才复用。 |
| P2-5 `.pending` 锁死安装 | 成立，条件更宽 | P3 | 不需要两者同时坏。pending 单独损坏，或 pending 存在时索引损坏，都会让 `RecoverPublication`（`:726-744`）每次抛异常，而且它在全部下载完以后才执行，所以每次重试都会整包重下。降级是因为前提要在提交窗口内崩溃并且原子写损坏，概率很低。修复：下载前先做恢复检查，失败时不发请求；无法解析的 pending 改名为 `.bad`。 |
| P2-6 iOS 失败删 zip | 部分成立 | P3 | 是 `8fe9c88f` 为回收最大 2 GiB 的文件做的有意取舍，[上一轮复核](../review-2026-12-06/fix-review.md)已记成行为变化。重下打的是网页服务器，不是 Sonolus。zip 损坏这类确定性失败，用原文件重试也没用。修复：只有 IO 错误时保留文件。 |
| P2-7 封面并发去重键是 URL 作用域 | 成立 | P2 | 主审核实：`RemoteCovers.cs:193` 的 `_pending` 用 `PathOf`，也就是 URL 加声明 hash 的作用域键。同一 SHA-1 的两个签名 URL 同屏时，两次都进 `DownloadAsync`。磁盘层要等第一个写完才共用。修复：声明了 SHA-1 时用 `VerifiedCacheKey` 作在途键，没有声明时退回 URL 键。等待者可能拿到另一个 URL 下载的未通过字节，按「准确性优先级低」可以接受。 |
| P2-8 接管的旧封面未标使用 | 成立 | P3 | 主审核实：`File.Move` 保留旧写入时间，`StampWritten` 只截断不刷新，又在 `:243` 加进 `_marked`，所以本次访问不再标记。但只有缓存超过 128 MB 时 trim 才会删它；没超时不会删。超配额时这些旧文件本来就最冷，打开页面那次 trim 就已先删过（第六节第 5 条），所以降级。修复：接管后调 `MarkCoverUsed`，与试听那边（`SonolusPreviewCache.cs:53`）一致。 |
| P2-9 取消中止在途下载 | 成立 | P2 | 主审核实：所有等待者取消后，`FetchAsync` 的 finally 会中止下载（`RemoteCovers.cs:209-219`），页面隐藏、卡片滑出都会触发。详情页更具体：详情应答到达时，如果 `!_cover.enabled`（封面还在下），`LoadCover` 先 `Cancel(ref _coverLoad)` 再重新取（`SonolusLevelPage.cs:464/526`）。唯一的等待者被取消，在途下载跟着中止，紧接着再发一次。（推断：UniTask 的取消回调是同步完成的，所以 finally 在新请求之前就跑完了。）修复：只取消还在限流器里排队的；已发出的让它下完落盘；`LoadCover` 在封面未变时不要重启。 |
| P2-10 列表失败后每次滚动都重试 | 成立 | P2 | `SonolusBrowsePage.cs:517-536` 失败后只复位 `_loadingMore`，`_hasMore` 仍为 true，下一个滚动事件就再发一次。界面文案「滚动到底部重试」说明是有意设计。只在已有结果时发生；429 和 503 期间请求不发出去，但每次都弹 toast。修复：失败后设冷却，或改成显式的「重试」按钮。 |
| P2-11 分页无终止保证 | 部分成立 | P2 | 自动连发有上限：每页至少 1 条，填满一屏再加 4 条就停（`:491/512`），一页一条的服务器大约触发十几次。之后的手动续页没有上限，不按 name 去重，cursor 不前进时会反复拉同一页。`1e300 → int.MinValue` 只是 x64 的行为：IL2CPP ARM64 上大概率饱和成 `int.MaxValue`（待真机），走页码模式，同样没有上限。转换在 `SonolusClient.cs:100/168/187`，不在 Models。修复：设总页数上限，按 name 去重，一页没有新条目或 cursor 重复就停。 |
| P2-12 整首歌当试听 | 成立 | P2 | 打开详情时 `TryAutoPreview` 就自动播放（`SonolusLevelPage.cs:817-838`），单个试听上限 24 MiB（`SonolusPreviewPlayer.cs:22`），全仓没有比较 preview 和 bgm。违背了[服务器页面](../../architecture/server-screen.md)「不为试听下载整首歌」的承诺。修正：50 MB 上限在 `SonolusPreviewCache.cs:17`；「只放两首」是每首接近 24 MiB 时的最坏情况。修复：preview 与 bgm 的 Url 或 Sha1 相同时按无试听处理，`MAX_BYTES` 降到约 4 MiB。 |
| P2-13 封面尺寸不受限 | 成立 | P2 | 主审核实：`AndroidImageDecoder.cs` 的 `decodeFile` 没有先用 `inJustDecodeBounds` 读尺寸，也没有 `inSampleSize`。之后按 `width*height*4` 分配 NativeArray 和 Color32 数组（int 乘法还可能溢出）。几 MB 的 PNG 就能声明出 GB 级的位图。修复：先读尺寸，超过 4096 边长时拒收并删掉缓存文件。 |
| P2-14 封面失败不记忆 | 成立 | P2 | 主审核实：`DownloadAsync` 失败后只返回 null，`RemoteCovers` 没有负缓存；卡片的 `_coverAttempted` 在 `Bind` 时重置（`SonolusLevelCard.cs:148`），回收、滚回或重进页面都会再请求。8 MiB 上限小于安装器的 16 MiB 也属实。修复：按在途键记失败，在本次访问内不再请求。 |
| P2-15 搜索表单 | 部分成立 | P2 | 只有两个 multi 同名、而且 values 数量不同时才出问题：`SonolusSearchPanel.cs:108` 后者覆盖前者，`Refresh` 或 `RestoreValues` 越界。异常在 `SonolusBrowsePage.cs:338` 只 catch `SonolusException`，首页停在「正在连接…」，应用本身不崩。默认值没有上限这一半单独算是 P3，每次提交只发一次请求。修复：按 Query 去重，并给默认值、选项数设上限。 |
| P2-16 `servers.json` 损坏 | 成立 | P3 | 文件只由本地原子写入，服务器给的值都经过 JSON 转义，触发要磁盘损坏或手工编辑，和服务器不可信无关。补充：单条 `id` 是对象时强转会中断循环，前面的保留、后面的全丢；`servers` 不是数组时连 warning 都不打。修复：解析失败时把原文件改名隔离；坏条目跳过，不中断整个循环。 |
| P2-17 Ranked 未发出也锁 10 分钟 | 部分成立 | 只记录 | 真正「没发出去」的只有两种：闸门暂停（这本身就是服务器刚回过 429 或 503）和空名（重试也必然失败）。多锁只会更少请求，受影响的只是提示文案的准确性。**review-1 第七节的修复方向会增加请求，不采纳。** |

### P3

| 原号 | 结论 | 复核后 | 依据与修正 |
| --- | --- | --- | --- |
| P3-1 `/info` 每会话重问 | 成立 | P3 | `ServerScreen.cs:311` 每次新建 session，`SonolusBrowsePage.cs:328-331` 再取 `/info`，但它只用来显示标题，而标题本来就回退到 `Entry.Name`。修正：添加时的结果没有被丢弃，名称留空时会用 `info.Title`（`ServerAddPanel.cs:168`）。另外 `/info` 失败会连带首页一起失败。修复：打开时不取 `/info`。 |
| P3-2 `coverChanged` 比较 Hash | 成立 | P3 | `SonolusLevelPage.cs:458-459`。hash 变了缓存键就变，同一 URL 会再 GET 一次，这是用请求换准确性。修复：只比较 Url。 |
| P3-3 试听被 `OnHidden` 取消 | 部分成立 | P3 | 只有下载进行中被隐藏才会重下；已经下完的会落盘，再显示时命中缓存（`SonolusPreviewPlayer.cs:101`）。修复：下载与播放的取消解绑。 |
| P3-4 失焦即搜索 | 成立 | P3 | `SonolusBrowsePage.cs:131-138`。按 Done 时的第二次调用被同 label 判断挡掉了，只有「输入新文字后点到别处」会多一次请求。`:133` 的注释已经过时。修复：删掉 `onEndEdit` 监听。 |
| P3-5 trim 删屏上封面 | 部分成立 | 只记录 | 主审核实：屏上的封面在本次访问里刚标过使用，是最新的；要删到它们，得有 128 MB 比它们还新的封面，实际不会发生。「失败被缓存成永久占位」在 `efeae727` 之后不成立：文件被删就是 `Find` 未命中，重新下载后写入时间变了，缩略图会用新版本重新加载。 |
| P3-6 非 40 位旧名不接管 | 成立 | P3 | 主审核实：`8fe9c88f` 之前的命名是：有十六进制 hash 时用 hash 原文（任意长度），否则封面 `u<fnv64>.img`、试听 `url-<sha256 前 16 字节>`。接管只认 40 位。这些文件仍计入配额，会按 LRU 自然淘汰，代价只是每个资源多下一次。 |
| P3-7 接管失败与 `.tmp` 残留 | 成立 | P3 | 接管时出 IO 错误会留下旧文件，但它匹配 `*.img`，trim 会计入也会淘汰。`AtomicFile` 的临时名是 `<名>.<guid>.tmp`，不匹配 `*.img`，崩溃后的残留不计入也不删。试听缓存用 `GetFiles()`，没有这个问题。 |
| P3-8 非 SHA-1 声明当可校验 | 成立 | P3 | 范围比写的大：`VerifyAsync:929-935`、`KeepOrDownload:354`、`HasDifferentHash:241`、`ReadCachedCover:921` 和 `ChartRankLookup.cs:150-156` 都直接用 `.Hash`。其中 `ReadCachedCover` 遇到非 SHA-1 声明永远不命中，安装时每次都重下封面。「必弹」只在传入 prompt 时成立。修复：安装器统一改用 `SonolusSrl.Sha1`。 |
| P3-9 封面缺失记成已匹配 | 部分成立 | 只记录 | 有意设计，测试 `MissingOptionalCoverMatchesItsRemoteDeclarationWithoutRequiringAnUpdate` 规定了这一点；如果记成不匹配，就会永远显示 Outdated、整包重下，更糟。真正成立的只有一点：修复或更新时封面下载失败，不会沿用旧包的 jacket。 |
| P3-10 取消落在入库拷贝期间 | **不成立** | 撤销 | `SonolusLevelInstaller.cs:618-620` 最后一次检查取消之后，`PublishPackage` 在主线程同步执行，一路同步返回到 `SonolusLevelPage.cs:757`，中间没有让出帧的点，取消插不进来。附带问题见第三节。 |
| P3-11 超长曲名 | 成立 | P3 | 根源在 `OpenSekai.Game/Shared/Packages/SongPackageStorage.cs` 的 `CreateFolderName`，它不截断长度，不在安装器。本地导入 zip、文件夹以及「复制」同样受影响。修复：标题按 UTF-8 截到约 120 字节。 |
| P3-12 `Imported?.Invoke()` 在 try 外 | 成立 | P3 | 有两个订阅者（`HomeScreen`、`DanScreen`）。前一个抛异常时，后一个和成功提示都不会执行。有没有日志取决于 Unity 是否记录未观察的 Task 异常，待确认。 |
| P3-13 数值无范围检查 | 部分成立 | P3 | 负数、NaN、编辑器上的 `int.MinValue` 都会被 `SongPackageManifest.Normalize` 夹成 0。真正能写进 manifest 的是很大的正值。Best 30 和金币要求 Ranked，影响只在显示和排序。 |
| P3-14 相对 URL 的 `..` | **不成立**（风险） | 撤销 | 与 `TryParse` 规则不一致属实，但逃出前缀后仍在同一 host，而服务器本来就能直接给出同 host 的任意绝对 URL，`..` 没有带来额外能力。 |
| P3-15 Ranked 核验不可取消 | 成立 | 只记录 | 请求发出后取消并不减轻服务器负担；完成后会落盘结果，反而省掉一次重试。由用户点击触发，同 key 已去重。 |
| P3-16 UntitledCharts 名称格式 | 成立 | P3 | 补充：`ChartRankCache.cs:37` 的正则同时保证 key 能安全地用作文件名（`:145`）。放宽时必须保留安全字符集，或改用哈希后的 key。 |
| P3-17 `www.opensekai.com` 被探测 | 成立 | P3 | `IsOpenSekaiSite` 要求 host 严格等于 `opensekai.com`，地址规范化不去掉 `www`。每次添加多一次请求。 |
| P3-18 服务器列表重建 | 成立 | P3 | 列表只随用户自己的增删改变化，而且必须落在进场后 0.6 秒内才会出问题。补充：建卡途中如果触发 `Changed`，旧的分步迭代器会继续往列表里加，造成重复卡片。 |
| P3-19 详情缓存整体清空 | 成立 | P3 | 影响很小，只有 300 秒内回看才会重发。更大的因素是缓存只活在单个 session 里（见第六节第 6 条）。 |
| P3-20 简介与榜单无上限 | 部分成立 | P3 | 下拉选项是打开时一次性建出来的（`LibraryDropdown.cs:260-262`），不在 `SetupBoards`。和请求次数无关，属于资源和 ANR 问题。 |
| P3-21 body 多一份拷贝 | 成立 | P3 | 编辑器里音频的 `data` 非空，`LibrarySmokeTests` 逐字节断言过，所以拷贝对音频也成立。上限值得注意：256 MiB 的音乐峰值约 512 MiB，临时游玩还要整首解成 PCM。建议真机测一次峰值，再决定要不要升到 P2。 |
| P3-22 加载更多无总量上限 | 成立 | P3 | 主逻辑在 `SonolusLevelPage.cs:961-995`，不在 `:997-1017`。补充：排行榜第 0 页为空时会额外调一次 `GetTopRecordsAsync`，每次切换榜单都会再来一遍。 |
| P3-23 文本无过滤 | 成立 | P3 | 补充一个注入面：卡片标题、作者等用 `LibraryWidgets.Label`，没关 `richText`，服务器可以注入 `<size>`、`<color>` 之类的 TMP 标签。只有 `ServerWidgets.Paragraph`（简介、评论正文）关了。修复：在 `Json.Text` 统一截断并去掉控制字符，显示服务器文本的 Label 关掉 richText。 |

## 二、对 review-1 第三、六节的复核

**第三节 `8fe9c88f` 未闭合项**：第 1 条（旧包核验不落盘）属实，`efeae727` 的 `RecordRepairCheck` 已补上。第 2 条即 P3-9，部分成立，改为只记录。第 3 条即 P3-12，成立。

**第三节 `efeae727` 未达成项**：第 1–4 条分别是 P2-7、P2-8、P2-4 和 P3-6，结论见上表。第 5 条**不成立**：曲库里确实不再显示「检查」，但每次打开服务器详情页，`ObserveRankAsync` 都会在 `ScoreKey` 为空时调用 `VerifyLocalAsync`，用本地谱面对照当前声明重新核验（`SonolusLevelInstaller.cs:424-426`），零请求。服务器把声明改对以后就会恢复 Ranked，不需要删包重下。

**第六节存疑项**：

1. 超时是否落到 `ConnectionError`：静态无法确认。即使不是，走的也是 `:369` 那条普通异常分支，同样被判成网站，结论不变，并入 P2-1 一起修。
2. `ProbeAudioTypeAsync` 的 catch 过滤：静态无法确认。中止是 handler 在 `ReceiveData` 里返回 false 触发的，不是 `Abort()`。按 P2-2 的修法改掉探测以后，这条自然消失。
3. 音频 `data` 是否非空：编辑器里非空（见 P3-21），Android HTTPS 待真机。
4. 已验证缓存跨服务器全局：属实，是有意取舍。但「服务器修正字节后无法替换」**不成立**：字节改了，SHA-1 也就变了，会落到新的键上。
5. 超配额时接管无效：属实，但这些文件本来就是 LRU 里最冷的，不接管也会被淘汰，影响只是多下一次。
6. 链接入口不共享详情缓存：成立，P3。`ServerScreen.cs:348` 和 `:311` 每次都新建 session。修复：按地址复用 client。
7. `DanSongPreparation` 重取详情：部分成立，改为只记录。只在未安装时才取，紧接着就是整包下载，多出的只是一次详情 JSON。

## 三、复核中新发现

| 级 | 问题 | 位置 |
| --- | --- | --- |
| P3 | `SonolusServerInfo.From` 收到任何 JSON 都当成 Sonolus 服务器，是 P2-1 的反方向误判 | `Infrastructure/Sonolus/SonolusModels.cs:429` |
| P3 | 服务器文本可以注入 TMP 富文本标签（并入 P3-23 一起修） | `LibraryWidgets.Label` |
| P3 | 入库时最多约 290 MB 的目录拷贝在主线程同步执行，会卡住界面 | `SongPackageManager.PublishFolder`，经 `SonolusLevelInstaller.cs:620` |
| P3 | 详情应答到达时重启封面加载，中止并重发同一封面（并入 P2-9） | `App/UI/Server/SonolusLevelPage.cs:464/526` |
| P3 | 排行榜第 0 页为空时额外请求一次前几名，切换榜单时重复（并入 P3-22） | `App/UI/Server/SonolusLevelPage.cs:1124-1128` |
| P3 | 服务器列表建卡途中触发变化，会出现重复卡片（并入 P3-18） | `App/UI/Server/ServerListPage.cs:62` |

## 四、修复顺序（复核后）

1. **一行级**：P1-1（`time` 上限加兜底 catch）、P3-2（只比较 Url）、P3-17（接受 `www`）、P2-8（接管后标使用）。
2. **直接多打服务器的**：P2-2（临时游玩只请求一次音频）、P2-7 和 P2-9（在途键改用已验证名，已发出的下载不中止，`LoadCover` 不重启）、P2-14（失败记忆）、P2-10（失败冷却）、P3-1（打开时不取 `/info`）。
3. **最大的单笔流量**：P2-4（有索引项就复用已装文件，Outdated 时要求合法 SHA-1 一致）、P2-12（preview 与 bgm 同源按无试听处理）。
4. **不可信输入的上限**：P1-2（首页每个栏目只建前 N 张）、P2-13（先读图片尺寸）、P2-11（分页上限加去重）、P2-15（表单去重）、P3-8（统一用 `Sha1`）、P3-23。
5. 其余 P3 按模块合批。P2-17 和第七节对应的「冷却只在真正收到应答时写」**不做**。

## 相关文档

- [review-1](./review-1.md)：本文复核的对象
- [服务器页面](../../architecture/server-screen.md)
- [上一轮修复复核（2026-12-06）](../review-2026-12-06/fix-review.md)
