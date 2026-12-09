# Sonolus 服务器审查终裁复核（review-4）

本文由 review-2 的主审亲自复核[review-3](./review-3.md)（终裁），逐条回到代码，没有用子代理。代码基线是 `dev` 的 `8bf048b1`。`git diff efeae727 8bf048b1 -- Assets` 为空，所以 review-1 到 review-3 引用的行号都有效。口径沿用前三份：服务器完全不可信；不重复、不过度请求是硬要求；显示与状态的准确性优先级低。

没有跑 Unity，也没有联网实测。位置都相对 `Assets/Game/Runtime/OpenSekai/`。

## 结论

**review-3 的终裁可以作为结案依据：1 项 P1、14 项 P2、23 项 P3、3 项只记录、2 项撤销。** 本文不改任何一条的级别，但 review-3 有几处要在修复前更正：

1. **review-3 自身的事实错误 3 处，加 1 处可以关闭的待真机项：**
   - P3-1 说「`SonolusSession.Info` 从不被写入」，不对。
   - P3-8 说「旧包会被永久标成需修复」，不对。
   - P3-13 的两个文件路径写错。
   - 第五节第 5 条（UniTask 取消续体是否同步）不需要真机，可以关闭。
2. **review-3 第二节对 review-2 的 8 处驳斥：** 5 处成立（第 1、2、3、5、8 条），review-2 认错。第 4、6、7 条驳的其实是 review-1 的措辞，review-2 在这三处与 review-3 的事实一致；只有 P2-5 的级别是真分歧，本文同意 review-3 留 P2。
3. **补充两处：**
   - P2-15 的实际后果比两份都写得重：首次打开就卡在「正在连接…」，而且没有重试按钮。
   - P2-8 是否发生取决于文件系统的访问时间策略。
4. **一条横向建议：** 服务器页面的加载函数普遍只 catch `SonolusException`，P1-1 和 P2-15 都是这个缺口的实例。修复时应该统一补上兜底，见第四节。

## 一、review-2 认错的部分

review-3 指出的下列问题，经复核属实，review-2 的说法撤回：

- **P2-3「backoff 记在原 host 反而更保守」：错。** `SonolusClient.cs:325-327` 在发送前用 `request.url` 算出 host，`:371-373` 的 `Backoff` 用的也是它。A 把请求 302 到 B、B 回 429 时，被暂停的是 A，直连 B 的请求不受影响。经重定向打到 B 的请求也不计入 B 的 `InFlight`，所以 B 的并发上限从 4 变成 8。
- **P2-3「UA 只有版本号」不是缓解理由。** [服务器页面](../../architecture/server-screen.md)记录了站方因为 `OpenSekaiAtlas` 用户代理的流量而导致游戏内浏览被整套移除，可归因的正是这个 token。
- **P2-6「重下打的是网页服务器、不是 Sonolus」不是缓解理由**，理由同上：opensekai.com 就是网页服务器。
- **P2-17「修复方向会增加请求」：对闸门暂停这种情况是错的。** 闸门在 `SonolusRequestGate.cs:49-53` 抛异常时，`SendWebRequest`（`SonolusClient.cs:328`）还没执行；不写冷却，玩家重试也只会在本地再被拒一次。review-2 列的另一种「没发出去」（空名）根本走不到这里：`ChartRankCache.Key` 对空名返回 null，`ChartRankLookup.cs:61` 直接返回。所以实际只有闸门暂停这一种。review-3 的修法（本地拒绝不写冷却，只改文案）是零请求，采纳。
- **P2-8 的减轻理由 (a)：错。** 打开页面那次 trim 发生在 `RemoteCovers` 构造时（`ServerScreen.cs:454`，每次构建服务器界面一次），早于接管，所以确实有幸存的旧文件被接管。
- **P3-13 漏判。** review-2 只看到 `Normalize` 夹负值，没有追到 Ranked 的等级来源。核实如下：
  - `ChartRankCache.FromLevel` 把 `Level` 设成 `(int)Math.Round(level.Rating)`（`Infrastructure/Packages/ChartRankCache.cs:117`）。
  - `Verdict.Matches` 要求本地等级与之相等（`:27`），所以 Ranked 谱面的等级只能由服务器决定，本地改 manifest 反而会失去 Ranked。
  - `Normalize` 只夹负值（`OpenSekai.Core/Packaging/SongPackageManifest.cs:225-227`），没有上限。
  - `Best30Index.Evaluate` 用 `PlayLevel` 乘出点数和金币（`App/Library/Storage/Best30Index.cs:54/62`）；`AchievementIndex.cs:122/144` 按 `PlayLevel >= 32/33` 判成就。
  - `IsRankedLevel` 对 Sbuga 恒为 true（`ChartRankCache.cs:96-98`）。

  所以服务器的 `rating` 直接决定本地的 Best 30、金币和成就，升 P2 成立。
- **P3-21 的框架：** `DownloadHandlerBuffer.data` 按 Unity 文档返回原生缓冲的托管拷贝，下载路径的双份峰值是静态确定的，不需要真机。
- **P3-22：** `GetTopRecordsAsync` 是只填 `topRecords` 的服务器唯一的数据来源（`SonolusLevelPage.cs:1124-1127`），应该按榜单记住第 0 页，不能删。review-2 没有建议删，但「切换榜单时重复」的修法要按这个方向做。

## 二、review-3 第二节 8 处驳斥的复核

| # | 驳斥 | 复核 | 说明 |
| --- | --- | --- | --- |
| 1 | P2-3 backoff 记错 host | 成立 | 见第一节。 |
| 2 | P2-3 UA 不是缓解 | 成立 | 见第一节。 |
| 3 | P2-17 反对理由错 | 成立 | 见第一节。 |
| 4 | P2-5 不该降 P3 | **级别同意，事实部分驳错了对象** | review-2 已经写了「pending 单独损坏，或 pending 存在时索引损坏都会锁死」和「每次重试整包重下」，与 review-3 一致；review-3 说的「同时坏」是 review-1 的措辞。真正的分歧只在级别。核实 `RecoverPublication`（`SonolusLevelInstaller.cs:723-760`），review-3 列的六种触发都会抛异常，`PreparePublish:662` 不吞异常，而它在全部下载完以后才执行。确定性失效、每次重试都整包重下、没有修复路径，按「不重复请求」的硬要求留 P2 是对的，review-2 收回 P3。 |
| 5 | P2-8 两条理由都不成立 | (a) 成立；(b) 部分成立 | (b)「超配额时才删」本来就是这条的发生条件，review-3 自己的影响描述也要求缓存处在配额线上。**补充：** `AdoptLegacyFile` 在 `File.Move` 之前用 `File.ReadAllBytes` 读过旧文件。如果数据分区按 `relatime` 挂载，旧文件的访问时间超过 24 小时，读取会把它刷新成现在，`LastUsedUtc` 就是最新，不会先被删；如果按 `noatime` 挂载，review-3 的描述成立。Android 的 `/data` 常见 `noatime`，但要以真机为准。修法不变（接管后显式调用 `MarkCoverUsed`），两种挂载下都正确。 |
| 6 | P2-11 触发点写错 | **驳错了对象** | review-2 写的是「自动连发有上限……一页一条的服务器大约触发十几次。之后的手动续页没有上限」，与 review-3 一致。「滚到底」出自 review-1 第二节的表格。`MaybeLoadMore` 在每页成功后被调用（`SonolusBrowsePage.cs:512`），条件是 `EndActiveIndex >= Count - COLUMNS*2`（`:547`），已核实。 |
| 7 | P2-15 崩溃面写窄 | **部分成立，后果两份都写轻了** | review-2 已经写了两个方向（覆盖后 `Refresh` 越界、前者少时 `RestoreValues` 越界）。review-3 新增的「没有人 catch」属实。但两个方向的异常**都在首次打开时的 `SetSearch` 里抛出**：`Rebuild` 在 `SonolusSearchPanel.cs:70` 内调用 `_rows.Refresh()`，`RestoreValues` 也在 `SetSearch` 里。而 `SonolusBrowsePage.cs:338` 只 catch `SonolusException`，后果是：首页停在「正在连接…」，没有重试按钮（`ShowError` 不会执行）；`_filter` 从构造起就是激活的（`:339` 的 `SetActive` 没执行到），`_search` 已经赋值，所以点「筛选」会经 `Open()` 的 `_rows.Refresh()`（`:81`）再抛一次（覆盖方向）；离开再回来时，`OnShown` 走 `!_homeBuilt && LevelsInfo != null` 分支（`:216`）才把首页建出来。级别 P2 不变。 |
| 8 | P3-21 框架挂错 | 成立 | 见第一节。 |

## 三、review-3 终裁表逐条复核

只列需要更正或补充的条目。未列出的条目（P2-2、P2-4、P2-10、P2-12、P2-13、P2-16、P3-2、P3-3、P3-4、P3-6、P3-7、P3-9、P3-11、P3-12、P3-16、P3-17、P3-18、P3-19、P3-20、P3-23，以及只记录和撤销的各项），review-3 的事实、位置和级别与代码一致。

| 原号 | review-3 终裁 | 复核 |
| --- | --- | --- |
| P1-2 | P1，并要求列表项不保留 `Raw` | **成立，`Raw` 是新的有效点。** `SonolusLevel.Raw` 在 `SonolusModels.cs:175` 赋值，全仓只有 `SonolusLevelInstaller.cs:868` 读 `details.Raw`，没有读列表项的。`JToken` 持有 `Parent`，列表里留下的每一项都把整份应答 DOM 钉在内存里。建卡位置 `:730` 已核实。 |
| P2-1 | 合并 `SonolusServerInfo.From` 的反方向误判 | 成立。`From` 对非对象的 JSON 也用 `new JObject()` 兜底（`SonolusModels.cs:431`），任何能解析的 2xx JSON 都会被当成有谱面的 Sonolus 服务器。 |
| P2-5 | 留 P2 | 同意，见第二节第 4 条。 |
| P2-7 | 修法不会写坏已验证名 | 成立。`StorePathOf` 只在 `IsVerifiedBy(bytes)` 为真时才用 `sha1-` 名（`SonolusCoverCache.cs:52-53`）。剩下的副作用是：URL B 的等待者可能拿到 URL A 下载的、未通过校验的 `media-` 文件。按「准确性优先级低」可以接受。 |
| P2-9 | 详情页的时序已核实 | 成立。主审核了包源码：`AttachExternalCancellationSource.CancellationCallback` 在取消回调里直接 `TrySetCanceled`（`com.cysharp.unitask/Runtime/UniTaskExtensions.cs:330-333`），续体在同一调用栈里执行。这是库代码，与平台无关，**第五节第 5 条可以关闭**。 |
| P2-11 | 改写触发点 | 事实一致，见第二节第 6 条。 |
| P2-14 | 修法要区分取消与失败 | 成立，是有效的修法约束。`DownloadAsync` 的 `catch (OperationCanceledException)` 与 `catch (Exception)` 都让 `result` 保持 null（`RemoteCovers.cs:270-277`），负缓存只能写在后一个分支里。 |
| P2-15 | 维持 P2，范围更宽 | 见第二节第 7 条，后果更重。 |
| P1-1 | 降 P2，补两点 | 成立。`_commentsStarted = false` 只在 `catch (SonolusException)` 的重试闭包里（`SonolusLevelPage.cs:1000-1010`）。 |
| P3-13 | 升 P2 | 成立，见第一节。**位置更正：** `Best30Index.cs` 在 `App/Library/Storage/`，不在 `App/UI/`；`SongPackageManifest.cs` 在 `OpenSekai.Core/Packaging/`，不在 `Game/Shared/Packages/`。另外 `(int)Math.Round(1e300)` 在 ARM64 上大概率饱和成 `int.MaxValue`，同样会通过 `Eligibility` 的 `<= 0` 检查。 |
| P2-3 | 降 P3，理由改写 | 同意，见第一节。 |
| P2-6 | 降 P3，只对确定性错误删包 | 同意。`ServerChartDownloads.cs:195-203` 的 catch 不分错误类型。 |
| P2-8 | 降 P3 | 同意，补充见第二节第 5 条。 |
| P3-1 | 打开时的 `/info` 是真重复 | **结论同意，依据有一处错。** 「`SonolusSession.Info` 从不被写入」不对：`SonolusBrowsePage.cs:329` 每个会话都会写它。准确的说法是：它只活在本次会话里，添加时的结果没有带进来，`ServerScreen.cs:311` 每次打开又新建 session，所以每次打开都重问一次。「`/info` 失败会让整页失败」属实（`:327-333` 在 `/levels/info` 之前 `await`）。 |
| P3-8 | 维持 P3 但加重 | **加重的事实对一半。** 五处直接用 `.Hash` 属实（`SonolusLevelInstaller.cs:241/354/921/929-935`、`ChartRankLookup.cs:150-156`）。但「旧包还会被**永久**标成需修复」不对：修复时 `KeepOrDownloadAsync` 发现已装字节与声明不符，会下载一次；因为服务器给的还是同一份字节，下载结果与已装的 SHA-1 相同，返回 `Settled`（`:358-364`），`needsRepair` 随之清除。实际代价是每个这样的谱面多一次整包下载，之后稳定。级别 P3 不变。 |
| P3-21 | 修正框架 | 同意，见第一节。 |
| P3-22 | 回退不该删 | 同意，见第一节。 |
| P3-23 | 定向关 richText | 同意。`App` 里有 14 个文件、21 处使用 TMP 标签，全局关闭会破坏本地文案，数字与 review-3 一致。 |
| 新 | 主线程同步拷贝 | 成立。`SongPackageManager.PublishFolder` 的 `CopyDirectory`、`Directory.Move` 与 staging 删除都是同步的（`Infrastructure/Packages/SongPackageManager.cs:197-218/753-762`），由 `SonolusLevelInstaller.cs:621-622` 在主线程调用。review-3 关于「挪到工作线程后必须补 token 检查，否则重新打开 P3-10 的窗口」的提醒是对的。 |

## 四、横向建议：服务器页面的兜底 catch

P1-1 和 P2-15 是同一个缺口的两个实例：服务器页面的异步加载函数只 catch `OperationCanceledException` 和 `SonolusException`，解析层或 UI 层抛出的其他异常会逃出 `UniTaskVoid`，页面停在加载状态，而且没有重试入口。已核实的同类函数：

- `SonolusBrowsePage.LoadInfoAsync`（`:355-364`）与列表加载（`:514-536`）
- `SonolusLevelPage.LoadCommentsAsync`（`:997-1010`）与记录加载（`LoadRecordsAsync`）

建议修 P1-1 时一并给这些函数加 `catch (Exception)`：记日志，再按 `SonolusException` 的分支走 `ShowError`。服务器不可信，解析层的下一个越界不会是最后一个。这不增加请求：重试仍然由玩家点击触发。

## 五、待真机项（更新 review-3 第五节）

1. `(int)Json.Number` 越界：维持待真机。
2. 超时是否落到 `ConnectionError`：维持，结论随 P2-1 一起修。
3. Android 上音频 `data` 是否非空、256 MiB 的实际峰值：维持。
4. 超大 PNG 的结局：维持。
5. UniTask 取消续体是否同步：**关闭**，见第三节 P2-9。
6. `DanSongPreparation`：维持只记录。
7. **新增：** Android `/data` 的访问时间策略（`noatime` 或 `relatime`），决定 P2-8 是否发生，见第二节第 5 条。修法不依赖这个结果。

## 六、修复顺序

同意 review-3 第六节，只补两点：

- 第 1 步修 P1-1 时，按第四节同时补齐服务器页面的兜底 catch。这样 P2-15 在修表单去重之前，也至少会显示错误和重试按钮，而不是卡在「正在连接…」。
- 第 5 步的 P3-13 应提到第 4 步：它是唯一会写进本地经济和成就的条目，修法只是在解析层把 `rating` 夹到合理上限，再对超出的记录 Unranked。夹取上限（例如 40）要参照现有最高等级来定。

## 相关文档

- [review-1](./review-1.md)：首轮 42 条
- [review-2](./review-2.md)：逐条复核
- [review-3](./review-3.md)：终裁
- [服务器页面](../../architecture/server-screen.md)
