# Sonolus 服务器审查最终修复方案（review-final）

本文把 [review-1](./review-1.md) 到 [review-5](./review-5.md) 五份文档汇总成一份可以直接照着改的修复方案。各条的级别和事实以 review-5 为准，本文不再改级。代码基线是 `dev` 的 `441448c5`，`git diff efeae727 441448c5 -- Assets` 为空，所以文中行号在当时都有效；之后六批修复改动了这些文件，行号已整体偏移，按函数名查找。路径如无特别说明，都相对 `Assets/Game/Runtime/OpenSekai/`。

**范围：** 1 项 P1、14 项 P2、23 项 P3 要修，3 项只记录，2 项撤销。没有失控的请求风暴，浪费集中在两处：同一资源请求两次，以及失败后没有节流的重试。

## 修复时的硬约束

下面五条适用于每一个批次，评审时逐条对照。

1. **修法本身不能增加请求。** 新增的重试只能由玩家点击触发，或者在冷却结束后触发。不加自动重试，不加预取。
2. **服务器给的任何字段都可能是畸形的。** 新写的解析和使用代码要处理缺失、类型错误、越界、NaN、超长和重复。
3. **出错时必须能显示出来。** 服务器给出任何畸形数据，结果最多是「显示错误 + 可以重试」，不能是「永远正在连接」。
4. **显示和状态的准确性优先级低。** 两种修法冲突时，选请求少的那种。
5. **文档和代码同批提交。** 新增的测试登记到[测试覆盖范围](../../operations/testing.md)的覆盖表；改了行为的，同批更新[服务器页面](../../architecture/server-screen.md)里对应的描述。

## 总表

| 批次 | 条目 | 一句话 |
| --- | --- | --- |
| 1 | P1-1（P2）、兜底 catch、P3-2、P3-17、P2-8（P3）、P3-4 | 一行级修改，加上统一的异常兜底 |
| 2 | P2-2 + P3-21、P2-7 + P2-9、P2-14、P2-10、P3-1、P3-8 + P3-9 | 直接多打服务器的 |
| 3 | P2-4、P2-12 | 最大的单笔流量 |
| 4 | P2-5、P2-1、P3-13（P2）、P2-15 | 会让功能坏掉或写进本地经济的 |
| 5 | P1-2（含 P3-20 简介半、P2-15 默认值半）、P2-13、P2-11、P3-23 | 不可信输入的上限 |
| 6 | P2-3、P2-6、P2-16、P3-3、P3-6、P3-7、P3-11、P3-12、P3-16、P3-18、P3-19、P3-20 榜单半、P3-22、主线程拷贝 | 其余 P3，按模块合批 |
| 不做 | P2-17 原修法、P3-5、P3-15；撤销 P3-10、P3-14 | 见[不做与撤销](#不做与撤销) |

括号里是终裁级别，与原编号不同时才标。每个批次提交一次，提交前只跑该批次列出的测试。

## 批次 1：一行级修改和兜底 catch

收益最高的是兜底 catch。P1-1 和 P2-15 都是这个缺口的实例，补上之后不会多发任何请求。

### 兜底 catch

服务器页面的加载函数普遍只接住 `OperationCanceledException` 和 `SonolusException`。其他异常（越界、空引用、索引越界）会进入 UniTask 的未观察异常处理器，页面就停在加载状态，而且没有重试按钮。

| 位置 | 漏接异常后的表现 |
| --- | --- |
| `App/UI/Server/SonolusBrowsePage.cs:319` `LoadInfoAsync`（catch 在 `:355-364`） | 首页停在「正在连接…」，重试按钮在 `ShowLoading` 里已经被隐藏（`ServerWidgets.cs:402`） |
| `SonolusBrowsePage.cs:477` `LoadPageAsync`（catch 在 `:514-536`） | 列表停在加载状态 |
| `App/UI/Server/SonolusLevelPage.cs:440` `LoadDetailsAsync`（catch 在 `:478/481`） | 一直显示「正在读取谱面信息…」，按钮不可用，也没有重试 |
| `SonolusLevelPage.cs:961` `LoadCommentsAsync`（catch 在 `:997-1010`） | 评论页签卡死，`_commentsStarted` 不复位 |
| `SonolusLevelPage.cs:1116` `LoadRecordsAsync`（catch 在 `:1162-1165`） | 排行榜页签卡死 |
| `App/UI/Server/ServerAddPanel.cs:153` `ProbeAsync`（catch 在 `:170/174`） | `_probe` 不清空，`SetBusy(true)` 不复位，按钮停在「正在连接…」，`Confirm` 直接返回 |

**修法：** 在 `catch (OperationCanceledException)` 之后、`catch (SonolusException)` 之后各加一个 `catch (Exception exception)`。处理方式和 `SonolusException` 分支相同：清空在途状态、复位 started 和 busy 标记、走 `ShowError` 或 `Fail` 显示「服务器返回了无法识别的数据」并给出重试按钮，再 `Debug.LogException`。重试仍由玩家点击触发。同文件的 `InstallAsync`（`SonolusLevelPage.cs:771`）已经这样写了，可以照抄。

两处封面加载（`LoadCoverAsync` 等）也缺这个 catch，但 `RemoteCovers` 内部已经兜底，风险低，可以顺手补上。

### P1-1（P2）：评论 `time` 越界

`Infrastructure/Sonolus/SonolusModels.cs:584-589`：`time > 0d` 之后直接 `DateTimeOffset.FromUnixTimeMilliseconds((long)time)`，超出 `DateTimeOffset` 范围就抛 `ArgumentOutOfRangeException`。

**修法：** 只在 `0 < time <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()` 时转换，其余情况（含 NaN）记为无时间。再加上面的兜底 catch，两层都要有。

### 其余一行级

| 条目 | 位置 | 修法 |
| --- | --- | --- |
| P3-2 | `SonolusLevelPage.cs:458-459` | `coverChanged` 只比较 `Cover?.Url`，不比较 `Hash`。（实现后：封面没变时 `LoadCover` 仍会重启，但在途下载按地址去重，不再产生第二次 GET，也不中止在途下载，同时减轻 P2-9） |
| P3-17 | `App/Server/ServerAddressClassifier.cs:89-91` | `IsOpenSekaiSite` 也接受 `www.opensekai.com`，不再先探测一次 |
| P2-8（P3） | `App/UI/Server/RemoteCovers.cs:235-245` | 接管旧封面后显式调用 `MarkCoverUsed`。`utime` 不受 `noatime` 影响，所以不管设备怎么挂载都正确。试听那边的接管已经调用了 `MarkUsed` |
| P3-4 | `SonolusBrowsePage.cs:130-138` | 删掉 `onEndEdit` 监听和 `:133` 过时的注释。按 Done 搜索仍由 `onSubmit` 负责 |

**测试：** `Sonolus/SonolusProtocolTests`（新增越界 `time` 用例）、`Sonolus/ServerAddressClassifierTests`（新增 `www` 用例）、`Sonolus/RemoteCoversTests`（`ACoverThe113CacheKeptIsCheckedAndTakenOver` 补一条断言：接管后它不是 trim 里最先被删的）、PlayMode `ServerEditPanelTests`、`SonolusBrowseTests`。

## 批次 2：直接多打服务器的

### P2-2 + P3-21：音乐下载路径

这两条改的是同一段音乐下载代码，合在一起做，避免同一处改两遍。

- **P2-2：** `Infrastructure/Sonolus/SonolusClient.cs:219/223`、`:264-283`：先发一次请求探测文件头，再整包重下。只有临时游玩走这条路，下载、更新和修复走 `KeepOrDownloadAsync`，只请求一次。
- **P3-21：** `SonolusClient.cs:209/226-230`：`DownloadHandlerBuffer.data` 是一份完整的托管拷贝，256 MiB 的音乐峰值约 512 MiB，这是静态就能确定的。

**修法：** 音乐只请求一次，用 `DownloadHandlerFile` 直接写临时文件。完成后读文件头判断格式，从文件流算 SHA-1，临时游玩用 `file://` 解码。`LibrarySmokeTests.cs:1263` 已经验证过不带扩展名的 `file://` 能解码。改完以后，`ProbeAudioTypeAsync` 的 catch 过滤问题（review-1 第六节）也随之消失。

**只有音乐改成写文件，谱面保持字节。** `DownloadAsync` 被 `KeepOrDownloadAsync` 的字节复用和 `ReadDownloadedChartAsync`（`SonolusLevelInstaller.cs:543`）的解析共用，谱面上限只有 32 MiB，改成文件收益小，牵动大。`KeepOrDownloadAsync` 的音乐分支要改成按文件比较 SHA-1。

### P2-7 + P2-9：封面在途去重和取消中止

- **P2-7：** `RemoteCovers.cs:177/193` 的 `_pending` 以 URL 作用域的 `MediaCacheKey` 为键，同一份字节换一个签名 URL 就会并发下载两次。**修法：** 声明了合法 SHA-1 时，改用 `VerifiedCacheKey` 作为在途键，否则仍用 `MediaCacheKey`。这不会写坏已验证名，因为 `StorePathOf` 只在字节通过校验时才使用 `sha1-` 名（`Infrastructure/Sonolus/SonolusCoverCache.cs:52-53`）。
- **P2-9：** `RemoteCovers.cs:205-221` 在等待者降到 0 时中止在途下载。隐藏页面、卡片滑出视口、详情页重启封面加载都会触发，回来就要重下。**修法：** 页面隐藏、卡片滑出视口时，已经发出的下载不再中止，跑完后照常写入缓存，只是不再回调已取消的等待者。还没发出的请求仍然可以取消。**`RemoteCovers.Dispose`（离开服务器部分）仍然中止全部在途下载**，不能连这个也去掉，否则离开以后还有下载在跑。详情页这半由批次 1 的 P3-2 进一步减少。

### P2-14：封面失败不记忆

`RemoteCovers.cs:251-286`：失败后卡片回收或重新进入页面，就会再下载一次。

**修法：** 在 `RemoteCovers` 实例里按在途键记住失败，同一会话内不再请求。**要避开的坑：** `DownloadAsync` 被取消和真失败都返回 `null`，如果把「null 就是失败」记下来，被滚动取消的封面会在整个会话里被拉黑。所以要先把取消区分出来，只记住真失败，而且只记在实例内，不落盘。

### P2-10：列表失败后每次滚动都重发

`SonolusBrowsePage.cs:517-536`：列表加载失败后没有冷却，每个滚动事件都会再发一次。

**修法：** 失败后改成显式的「重试」按钮，或者加冷却（例如 10 秒）。冷却期间滚动不发请求。文案「滚动到底部重试」随之更改。

### P3-1：每次打开都请求 `/sonolus/info`

`SonolusBrowsePage.cs:328-334`：会话随每次打开新建（`ServerScreen.cs:311`），所以每次打开服务器都会请求一次 `/info`。而且它在 `/levels/info` 之前 `await`，失败会让整页失败。它唯一的用途是顶栏标题，`Entry.Name` 本来就是兜底。

**本文决定：** 删掉浏览时的 `/info` 请求，顶栏直接用 `Entry.Name`。这样不多发请求，还去掉了一个单点故障。另一种做法是把添加服务器时的探测结果存进 `ServerEntry`，但那要改存储格式，收益不比直接删掉大。

`SonolusSession.Info` 全仓只有 `SonolusBrowsePage.cs:328/330` 两处使用，删掉请求后它就成了死代码，一起删掉：`ServerScreen.cs:695` 的属性，以及 `:698` 的 `Title` 改成直接返回 `Entry.Name`。同批核对 [服务器页面](../../architecture/server-screen.md) 的接口表，确认 `/sonolus/info` 只在添加服务器时使用。

### P3-8 + P3-9：统一用 `SonolusSrl.Sha1`，沿用旧 jacket

- **P3-8：** 只有 `SonolusSrl.Sha1` 判断了「40 位十六进制」，另外五处直接用 `.Hash`：`Infrastructure/Sonolus/SonolusLevelInstaller.cs:241/354/921/929-935`、`Infrastructure/Packages/ChartRankLookup.cs:150-156`。声明的 hash 不是 SHA-1 时有三个后果：封面在 `ReadCachedCover:921` 永远不命中，每次安装、修复、更新都白下一次封面；每次安装或更新都要额外修复重下一次声明不符的那份文件，服务器再给出同一份字节后由 `Settled` 清除；服务器每次更新都会重走一遍。**修法：** 五处都改成 `SonolusSrl.Sha1`，非 SHA-1 的声明按「没有 hash」处理。
- **P3-9：** `SonolusLevelInstaller.cs:398-402/1005-1006`：修复或更新时如果封面取不到，不会沿用旧包的 jacket。**修法：** 取不到封面时，从旧包目录复制 jacket，不发请求。前半「缺封面也算匹配」是有意设计，`SonolusInstallIndexTests.cs:125` 钉住了这个行为，不要改。

P3-8 必须在批次 3 的 P2-4 之前完成，因为 P2-4 的复用条件依赖「合法 SHA-1」这个判断。

**测试：** `Sonolus/RemoteCoversTests`（新增「两个签名 URL 并发只下载一次」用例，现有的 `ACoverThatMatchesItsSha1IsSharedByEveryUrlServingIt` 是先 await 再请求，覆盖不到并发；新增「取消后不记成失败」用例）、`Sonolus/SonolusInstallIndexTests`（新增非 SHA-1 声明的封面命中与不标需修复用例）、`Sonolus/SonolusLevelDetailsCacheTests`、PlayMode `SonolusBrowseTests`、`LibrarySmokeTests` 里临时游玩的音频用例。

## 批次 3：最大的单笔流量

### P2-4：更新和文件缺失时不复用已验证的部分

`SonolusLevelInstaller.cs:299-303`：只有状态是 NeedsRepair 时才取已装包来复用。「更新」（Outdated）和「已装但谱面或音乐被删」（Missing）两条路都会整包重下。更常见的是 `:189`：只改了封面也会判成 Outdated，然后谱面和音乐整包重下。

**修法：** 只要索引里有这一项，就按文件逐个复用。**前置条件：** `KeepOrDownloadAsync:354` 在声明 hash 为空时会无条件采用已有文件，这对 Outdated 不安全。所以 Outdated 路径只在「声明了合法 SHA-1、且与已有文件一致」时复用，否则重下。

### P2-12：服务器可以把整首歌当试听

`App/UI/Server/SonolusPreviewPlayer.cs:22/49/109`、`SonolusLevelPage.cs:837`：打开详情页会自动下载试听，服务器可以把整首歌放在 `preview` 里。缓存上限 50 MB（`SonolusPreviewCache.cs:17`）只放得下 6 到 16 首，所以会反复整首下载。

**修法：** `preview` 与 `bgm` 的 URL 相同，或声明的 hash 相同时，按没有试听处理。再把单次下载上限 `MAX_BYTES`（`App/UI/Server/SonolusPreviewPlayer.cs:22`，现在是 24 MiB）降到 **4 MiB**。试听片段通常在 1 MiB 以内，4 MiB 留了余量，又放不下一首完整的歌。

**测试：** `Sonolus/SonolusInstallIndexTests`（新增「更新时音乐未变不重下」和「只改封面不重下谱面与音乐」用例；`ARepairThatGetsTheSameBytesAgainStopsAskingForRepair` 这组要保持通过）、`Sonolus/SonolusPreviewCacheTests`、`Packages/ServerChartImportTests`、PlayMode `LibrarySmokeTests.InterruptedSonolusUpdateLeavesTheOldPackagePlayableFromTheLibrary`。

## 批次 4：会让功能坏掉或写进本地经济的

### P2-5：`.pending` 无法恢复时，之后每次安装都失败

`SonolusLevelInstaller.cs:662-663/726-744`：下列任一情况就会触发：反序列化失败、Id 或 Key 不合法、目录名不合法、索引不一致、索引指向的曲包读不出。恢复是在全部下载完之后才执行的，所以每次重试都要整包重下，最多约 290 MB，而且没有任何路径会修好它。

**修法：** 在发任何请求之前先做恢复。恢复失败时把坏的 pending 改名隔离（例如加 `.broken-<时间>` 后缀），记日志，然后继续安装，不发多余请求。

**隔离时注意孤儿目录。** pending 里记着本次更新拥有的目录（`Incoming` 和 `DownloadStage`，`SonolusLevelInstaller.cs:773`），直接隔离会留下最多约 290 MB 的孤儿目录。隔离前尽量解析出这两个字段，校验合法后用现成的 `SongPackageManager.DeleteOwnedTree` 删掉（`:761-765` 的恢复路径就是这样做的）。解析不出来时，至少把 pending 的原文和这两个目录的路径写进日志。

### P2-1：探测失败被判成网站，以及反方向

- `App/Server/ServerAddressClassifier.cs:86`、`App/UI/Server/ServerAddPanel.cs:179`：429、503、5xx、超过大小上限、本地限流都被 `MeansWebsite` 判成「是网站」，服务器被静默存成网页服务器。
- `Infrastructure/Sonolus/SonolusModels.cs:429-451`：反过来，任何 2xx 的 JSON 都会被 `SonolusServerInfo.From` 当成 Sonolus 服务器。

**修法：** 两个方向一次改完。只有 404、405、410，或者「答了但不是 Sonolus 数据」才算网站。限流、5xx、超时、超过大小上限、本地拒绝一律显示错误，不保存。

**「不是 Sonolus 数据」要有单独的标记。** 现在 `SendAsync` 的三种超限（`SonolusClient.cs:341/350/386`）、非 Success 的「请求失败」（`:381`）和 `GetJsonAsync` 的 JSON 解析失败（`:307`）都抛 `SonolusException.InvalidResponse`，共用同一个判断。如果只按现在的异常种类实现，超大的 `/sonolus/info` 仍然会被存成网站。要给解析失败和 `From` 不通过单独加一种异常种类（或标记），`MeansWebsite`（`ServerAddressClassifier.cs:86`）只认这个标记和 404/405/410。

`From` 的最低字段是 **`buttons` 必须是数组**。Sonolus 的 `/info` 一定有 `buttons`，而 `title` 有真实服务器会省略，不能作为判断条件。不满足就按「不是 Sonolus 数据」处理。离线测试用编辑器里的 `SampleServer`（`Assets/Game/Editor/OpenSekai/Screenshots/SampleServer.cs:100-102`，返回 `{title, buttons:[{type:"level"}]}`）。`Sonolus/SonolusLiveServerTests` 需要环境变量，CI 跑不到，不能作为依据。

同批更新 [服务器页面](../../architecture/server-screen.md) 文件表里 `ServerAddressClassifier` 那一行，现在写的是「询问失败时只有网络错误不算网站」。

### P3-13（P2）：`rating` 没有上限，会写进本地经济

链路如下。`Infrastructure/Packages/ChartRankCache.cs:117` 把 `Level` 设成 `(int)Math.Round(level.Rating)`，`Verdict.Matches:27` 要求本地等级与它相等，所以 Ranked 谱面的等级只能由服务器决定。`SongPackageManifest.Normalize` 只夹负值。`playLevel` 会乘进 Best 30 的点数（`App/Library/Storage/Best30Index.cs:54`）和金币（`:62`），并参与等级成就（`App/Library/Storage/AchievementIndex.cs:122/144/180/200/218/240`）。而 `Eligibility` 只拒绝 `<= 0`（`Best30Index.cs:82`）。Sbuga 上的谱面一律算 Ranked。在 ARM64 上，`(int)Math.Round(1e300)` 会饱和成 `int.MaxValue`，同样能通过 `<= 0` 的检查。

**本文决定：** 加一个等级上限常量 `MAX_PLAY_LEVEL = 100`，放在 `OpenSekai.Core/Packaging/SongPackageManifest.cs`，App 可以直接引用。仓库里没有现成的上限，样本值是 20、32、35，APPEND 和 NextRUSH 自定义谱面有 40 以上的，100 只挡荒谬值。**越界的值一律记为 0，不夹到上限**，这样会走现成的 `RankingEligibility.InvalidChart` 被拒绝。如果夹到 100，一个荒谬的谱面仍然能按 100 级拿点数和金币。

三层都要改，缺一层就有漏洞：

| 层 | 位置 | 覆盖哪部分数据 |
| --- | --- | --- |
| 解析层 | `SonolusModels.cs` 读 `rating` 处：`!(x > 0 && x <= MAX_PLAY_LEVEL)` 时记为 0（这个写法也能排除 NaN）。`RatingText`（`:140-142`，同样有越界转换）、`ChartRankCache.FromLevel:117` 的 `Verdict.Level`、安装器写 `manifest.playLevel`（`SonolusLevelInstaller.cs:793/802`）都从这里取值 | 新安装的数据 |
| `Normalize` | `OpenSekai.Core/Packaging/SongPackageManifest.cs:225-228`：`playLevel > MAX_PLAY_LEVEL` 时记为 0 | 盘上已有的旧包（每次读取都会经过 `Normalize`） |
| 使用点 | `Best30Index.cs:82` 的 `Eligibility` 加上 `PlayLevel > MAX_PLAY_LEVEL → InvalidChart`；`AchievementIndex` 的等级判断跳过越界的游玩 | 已经写进游玩历史的等级（`CustomMusicScorePlayHistoryStorage.cs:264` 不经过 `Normalize`，而 Best 30 和成就每次都按历史重建，见 `RankingHistory.cs:225-241`） |

这一条不改计分规则，不需要提升 `PlaySessionContext.RULES_VERSION`。

### P2-15：高级搜索表单由服务器决定，`query` 重名就崩

位置：`SonolusModels.cs:388-398`、`App/UI/Server/SonolusSearchPanel.cs:81/108/151-152/180-185/261`、`SonolusBrowsePage.cs:338-366`。两个方向的后果不同：

- **前一个 multi 的 `values` 比后一个多：** `_flags` 被覆盖（`:108`），`Rebuild` 末尾的 `_rows.Refresh()`（`:261`）按前者的下标读后者的数组，首次打开服务器就抛异常。此时首页停在「正在连接…」，没有重试按钮。筛选按钮保持可见，但点下去在 `Open()` 的 `_rows.Refresh()`（`:81`）里再抛一次。顶栏每次刷新都重取 `/levels/info` 再崩一次。离开再回来，首页会被建出来，但状态条留在屏幕中央；结果页按返回会得到空白页。
- **前一个比后一个少：** `Rebuild` 里两边都安全。只有在该服务器保存过高级筛选时，才会在 `RestoreValues`（`:151-152`）里抛；否则在提交时 `BuildQuery`（`:180-185`）里抛，页面可用，只是点搜索没反应。

**修法：** 解析层按 `Query` 去重，保留第一个；同时丢掉空名和保留名（`type`、`page`、`cursor`、`localization`；实现时 `keywords` 不算保留名，服务器的高级表单常声明它，客户端只在快速搜索时自己加），否则这些参数会和客户端自己加的同名参数一起重复发送（`SonolusSearchPanel.cs:168`、`SonolusClient.cs:288/422/426`）。`SonolusSearchPanel` 里读 `_flags` 的三处都按 `Math.Min(flags.Length, option.Values.Count)` 取界。再加上批次 1 的兜底 catch，就算还有别的畸形表单，也只会显示错误。默认值没有长度上限的那一半是 P3，放进批次 5 的 P1-2 一起做。

**测试：** `Sonolus/ServerAddressClassifierTests`（新增 429、503、超时不判成网站，以及缺最低字段的 JSON 不算 Sonolus）、`Sonolus/SonolusProtocolTests`（重名 `query`、越界和 NaN 的 `rating`）、`Sonolus/SonolusInstallIndexTests`（新增「坏 pending 被隔离后可以正常安装」用例）、`Packages/ServerChartImportTests`、`Packages/RankingHistoryTests`、`Packages/AchievementTests`（新增「越界等级不计入 Best 30 和成就」用例）、PlayMode `ServerEditPanelTests`、`SonolusBrowseTests`。

## 批次 5：不可信输入的上限

### P1-2：解析和建卡都没有数量上限

`SonolusModels.cs:181-192/388-398` 和 `SonolusBrowsePage.cs:726-740`：服务器单方面就能触发 OOM 或 ANR。触发点是首页逐条建卡（`new SonolusLevelCard` 在 `:730`），但解析层的上限也必须有，因为它是唯一能同时约束首页、搜索表单、详情 `sections`、评论和记录的地方。

**修法：**

0. **先降低 JSON 的下载上限。** 下面三条都在 `JToken.Parse` 之后才生效，而这时 8 MiB 文本的 DOM 已经分配好了，按 5 到 15 倍估算约 40 到 120 MB，`downloadHandler.text` 还会再多一份字符串。`MAX_JSON_BYTES`（`SonolusClient.cs:48`）现在是所有接口共用的 8 MiB。改成按接口分别设：`levels/info`、`levels/list`、评论和记录降到 2 MiB 左右，详情保留现值。具体数值在实现前用 UntitledCharts 和 Sbuga 的实际应答大小核对，留 10 倍余量。彻底的修法是边读边解析、读到条目上限就停，但改动大，这次不做。
1. **解析层上限：** 每个栏目的条目数、`tags` 数、搜索字段数和每个字段的候选数、评论条数、记录条数，以及单个字符串的长度（含 `title`、`description`、栏目标题和搜索默认值）。超出的部分截断，不报错。具体数值在实现时按现有服务器样本定，并写进 [服务器页面](../../architecture/server-screen.md)。
2. **首页每个栏目只建前 N 张卡。**
3. **列表项不再持有 `Raw`**（`SonolusModels.cs:175`），否则整份 DOM 会一直留在内存里。生产代码只读 `details.Raw`（`SonolusLevelInstaller.cs:868`），保留它。测试 `Assets/Tests/EditMode/Sonolus/SonolusInstallIndexTests.cs:42` 用 `Level(name: name).Raw` 改 `rating`，要连带把这个 helper 改成直接返回 `JObject`。

单串长度上限包含 `description`，所以 P3-20 的简介半一起解决，不需要单独升 P2。P2-15 的默认值长度那半也在这里解决。

### P2-13：封面只验魔数，尺寸不受限

`RemoteCovers.cs:251`、`App/UI/AndroidImageDecoder.cs:81-90`：`width*height*4` 是 int 运算，会回绕，`decodeFile` 会先做 GB 级的分配。

**修法：** 解码前先读出图片尺寸（PNG 读 IHDR，JPEG 读 SOF，或者 Android 用 `inJustDecodeBounds`），超过上限的直接当作失败，并按 P2-14 记住。尺寸运算改用 `long`。

### P2-11：分页没有终止保证

`SonolusBrowsePage.cs:488-493/512/547`、`SonolusModels.cs:491-494`、`SonolusClient.cs:100/168/187`：每一页成功后都会无条件判断是否继续（`:512`），所以一页不足一屏时，打开列表就会自动翻页，量级有界，一页 1 条时约 15 个请求。真正无界的是总条数、去重和 cursor 不前进。

**修法：** 加总条数上限，按 `name` 去重，遇到空页或 cursor 没有前进就停止。`pageCount` 先在 `double` 上夹到合理范围再转 `int`，不依赖平台的越界转换行为。

### P3-23：服务器文本可以注入 TMP 富文本

`SonolusModels.cs:650-654`、`App/UI/LibraryWidgets.cs:99-108`、`ServerWidgets.cs:305`。

**修法：** 必须定向处理。全 App 至少有 21 处本地文案依赖 `richText`，不能全局关掉。只在承载服务器文本的 label 上关掉 `richText`，或者在解析层把 `<` 和 `>` 转义，同时去掉控制字符。

**测试：** `Sonolus/SonolusProtocolTests`（新增超量条目和超长字符串截断、`pageCount` 越界用例）、`Sonolus/RemoteCoversTests`（新增超大尺寸图片被拒并记住用例）、`Sonolus/SonolusInstallIndexTests`（helper 改动后保持通过）、PlayMode `SonolusBrowseTests`。

## 批次 6：其余 P3，按模块合批

| 模块 | 条目 | 位置 | 修法 |
| --- | --- | --- | --- |
| 网络层 | P2-3 | `Infrastructure/Sonolus/SonolusClient.cs:322-327/371-373`、`SonolusServerAddress.cs:193-213` | 不能简单禁止跳转换 host：签名 URL 过期后 302 到新地址是 CDN 的常见形态，硬拒会让下载直接失败。改成 `redirectLimit = 0`，由 `SendAsync` 自己跟随 3xx：每一跳只允许 HTTPS，最多 5 跳，跟随前按目标 host 重新进一次闸门；`Backoff` 记在实际回 429/503 的那个 host 上。这样每一跳都按自己的 host 计入并发和令牌桶，跨源并发能到 4 + 4 × 源站数的问题也随之收住。**实现前先验证：** 在编辑器和 Android 上确认 `redirectLimit = 0` 时能拿到 3xx 状态码和 `Location` 头，而不是 Redirect Limit Exceeded 错误；并且自己处理 3xx 要放在现有 `result != Success` 判断（`:379-382`）之前 |
| 媒体缓存 | P3-6、P3-7，以及 P2-8 接管失败显式化 | `Infrastructure/Sonolus/SonolusCoverCache.cs:72-76/94-97/174/183`、`App/UI/Server/SonolusPreviewCache.cs:39-59` | 合成一次改动：接管 1.1.3 的 `u<fnv64>.img` 和 `url-<…>` 两族旧文件；接管失败时记日志并删掉或隔离旧文件，避免每次下载前都整份读一遍再哈希；trim 时清掉残留的 `.tmp` |
| 安装与入库 | P3-11 | `Assets/Game/Runtime/OpenSekai.Game/Shared/Packages/SongPackageStorage.cs:123-139` | 在 `CreateFolderName` 里按字节截断目录名，这样本地导入也一起修好 |
| | P3-12 | `App/UI/ServerChartDownloads.cs:225` | `Imported?.Invoke()` 放进 try，逐个调用订阅者，每个单独 catch 并记日志 |
| | P2-6 | `ServerChartDownloads.cs:198-203`、`Assets/Plugins/iOS/OpenSekaiWebView.mm:701-702` | 只有 `InvalidDataException`（确实不是曲包）才删压缩包，IO 错误、空间不足、入库后的异常都保留文件 |
| | 主线程拷贝 | `Infrastructure/Packages/SongPackageManager.cs:197-218/753-762`、`SonolusLevelInstaller.cs:621-622/626-629/653` | 真机测一下 290 MB 拷贝的耗时，超过 5 秒就升 P2。如果把拷贝挪到工作线程，拷贝后必须再检查一次 token 并走恢复，否则会重新打开已撤销的 P3-10 那个窗口 |
| 服务器列表 | P2-16 | `App/Server/ServerRegistry.cs:316/325-345/370-382` | `servers.json` 读不了时改名隔离坏文件，不清空；单条坏条目跳过，不中断循环；`servers` 不是数组时打 warning |
| | P3-18 | `App/UI/Server/ServerListPage.cs:62/152-166` | 重建时取消进场动画，分帧建卡，建卡途中列表变化就重新开始，不叠加 |
| 页面 | P3-3 | `SonolusLevelPage.cs:261-266` | 试听下载进行中被 `OnHidden` 时，不中止下载，让它写进缓存 |
| | P3-19 | `SonolusClient.cs:52/108-128`、`ServerScreen.cs:311/348` | 详情缓存满了按 LRU 淘汰，不整体清空。会话之间共享缓存的收益更大，但涉及 `ServerScreen` 的生命周期，可以单独做 |
| | P3-20 榜单半 | `SonolusLevelPage.cs:1047-1078`、`App/UI/LibraryDropdown.cs:258-286` | 榜单数量随 P1-2 的解析层上限一起截断 |
| | P3-22 | `SonolusLevelPage.cs:961-995/1116-1160` | 「加载更多」加总量上限。`GetTopRecordsAsync` 的回退不能删，它是「只填 topRecords」的服务器唯一的数据来源；改成按榜单记住第 0 页的结果，包括空结果 |
| Ranked | P3-16 | `Infrastructure/Packages/ChartRankCache.cs:37/67-68/89-94/145` | 放宽名称格式的正则时，保留安全字符集，让现有的 `ChartRanks/UnCh-*.json` 仍然有效。如果改用哈希做键，要同时做本地改名迁移，否则每张已装谱面都会重新核验一次 |

**测试：** `Sonolus/SonolusRequestGateTests`（新增「重定向跨 host 被拒」和「429 记在响应 origin 上」用例）、`Sonolus/RemoteCoversTests`、`Sonolus/SonolusPreviewCacheTests`、`Sonolus/SonolusLevelDetailsCacheTests`、`Sonolus/SonolusInstallIndexTests`、`Packages/ServerChartImportTests`、PlayMode `ServerEditPanelTests`、`SonolusBrowseTests`。`ServerRegistry` 的现有用例在 `Sonolus/SonolusProtocolTests` 里，P2-16 在那里新增坏文件隔离和坏条目跳过的用例，fixture 用 `Path.GetTempPath()` 加 Guid 建目录。

## 不做与撤销

| 项 | 结论 | 说明 |
| --- | --- | --- |
| P2-17 Ranked 核验在未发出的请求上也锁 10 分钟 | 只记录，改用零请求的修法 | 不按 review-1 的「冷却只在真正收到应答时写」来做。改为：本地拒绝（闸门暂停）不写冷却，文案改成「稍后再试」；5xx、401、403 这种服务器确实答了的，保持冷却。闸门在 `SonolusRequestGate.cs:49-53` 就抛出，`SendWebRequest`（`SonolusClient.cs:328`）根本没有执行，所以这个修法一次请求都不会多。可以和批次 6 的网络层一起做 |
| P3-5 trim 会删屏上的封面 | 只记录 | 删除严格按 `LastUsed` 排序，日常不会删到刚用过的 |
| P3-15 Ranked 核验不能取消 | 只记录 | 请求已经发出，取消不会减少服务器的计数；让它完成反而会落盘，省掉以后的重试 |
| P3-10 取消落在入库拷贝期间 | 撤销 | 拷贝全程同步，没有让出点，取消插不进来。批次 6 如果把拷贝挪到工作线程，要注意它会重新出现 |
| P3-14 相对 URL 的 `..` | 撤销 | 逃出前缀后仍在同一 host，服务器本来就能直接给同 host 的任意绝对 URL |
| `efeae727` 第 5 点（`Settled` 后只能删包重下） | 撤销 | `ObserveRankAsync` 会用本地谱面重新核验，不发请求 |

## 待真机

下面四项只影响表述，不影响修法。修法本身都不依赖这些结果。

1. `(int)Json.Number` 越界在 IL2CPP/ARM64 上得到的具体值（P2-11）。批次 5 改成先在 `double` 上夹取，之后这一项就不再影响行为。
2. 超时是否落到 `ConnectionError`（P2-1）。批次 4 把超时明确判成「显示错误、不保存」之后，两种结果都正确。
3. Android 上音频的 `downloadHandler.data` 是否非空，以及 256 MiB 音乐的实际内存峰值（P3-21）。
4. 超大 PNG 最后是原生 OOM，还是 `AndroidJavaException` 被吞掉（P2-13）。

另外，批次 6 的主线程拷贝要在真机上测一次耗时，决定是否升 P2。Android `/data` 的 atime 策略不用再测，P2-8 的修法与它无关。

## 本轮范围外

`App/Playback/DanSongPreparation.cs` 在谱面未安装时会新建 `SonolusClient` 再取一次详情，比必要的多一次详情请求，紧接着就是整包下载。目前只记录。下一轮可以和 `ChartRankLookup` 一起归到「请求策略」再看。

## 复核修订

本方案初稿（`3e27a99a`）经另一组复核，下面这些地方已经直接改进正文。每一处都对照代码核实过。

- **更正：** P2-12 的 `MAX_BYTES` 在 `SonolusPreviewPlayer.cs:22`，不在 `SonolusPreviewCache.cs`；P2-1 的超限、请求失败和解析失败共用 `InvalidResponse`，需要单独的「不是 Sonolus 数据」标记；P1-2 的三条修法都在解析之后才生效，补上按接口降低 `MAX_JSON_BYTES`；P2-3 不能禁止跳转换 host，改成自己跟随 3xx、每跳重新进闸门。
- **补强：** P2-5 隔离坏 pending 时清理它拥有的目录；P2-2 与 P3-21 合并，只有音乐改成写文件；P2-12 的上限定为 4 MiB；P2-15 去重时丢掉空名和保留名；P2-1 的最低字段改成 `buttons` 必须是数组，离线测试用 `SampleServer`；P2-9 写明 `Dispose` 仍然中止下载；硬约束加上第 5 条，文档和测试登记同批提交。

## 相关文档

- [review-1](./review-1.md)：首轮 42 条
- [review-2](./review-2.md)：逐条复核
- [review-3](./review-3.md)：终裁
- [review-4](./review-4.md)：终裁复核
- [review-5](./review-5.md)：结案
- [服务器页面](../../architecture/server-screen.md)
- [服务器使用指南](../../guides/server-chart-downloads.md)
- [测试覆盖范围](../../operations/testing.md)
