# Sonolus 服务器审查结案（review-5）

本文裁定[review-4](./review-4.md) 对[review-3](./review-3.md)（终裁）的复核，并给这一轮审查收尾。代码基线 `dev` 的 `4f5d4237`；`git diff efeae727 4f5d4237 -- Assets` 为空，四份文档引用的行号都有效。口径沿用前三份：**服务器完全不可信**；**不重复、不过度请求**是硬要求；**显示与状态的准确性优先级低**。

方法同前：5 名审查员（各自负责的模块）逐条裁决 review-4 的指控，主代理独立复核了其中 6 处（`_session.Info` 的写入点、`Best30Index` / `SongPackageManifest` 的真实路径、`CheckLegacyInstallationAsync` 的守卫、`AdoptLegacyFile` 的读取顺序、`SonolusBrowsePage` 的 catch 集合、`SonolusSearchPanel` 的抛点），另外自己核了 review-2 原文以判断「review-3 的驳斥是否成立了对象」。没有跑 Unity，也没有联网。

## 结论

**级别不变，可以结案：1 项 P1、14 项 P2、23 项 P3、3 项只记录、2 项撤销。** review-4 的四项事实更正全部成立并已采纳；但它自己有 9 处需要更正，[review-3](./review-3.md) 有 8 处需要更正。两边都没有任何一条因此改级。

- **review-4 成立并采纳**：`SonolusSession.Info` 确实被写入（`SonolusBrowsePage.cs:330`）；P3-8 的「永久需修复」不成立（`Settled` 会清除，之后稳定）；P3-13 的两个文件路径更正；第五节第 5 条（UniTask 取消续体）关闭。
- **review-3 有 8 处要更正**：3 处事实（P3-1、P3-8、P3-13 路径）、3 处把 review-1 的措辞算到 review-2 头上、1 处本该关闭却留在待真机、1 处内部自相矛盾（P2-17）。
- **review-4 有 9 处要更正**：并发「8」不是上界、P2-15 只有一个方向在首次打开就崩、兜底清单不全、P3-13 的修法覆盖不了旧数据、「上限 40」会误伤、`Raw` 有测试读者、atime 两分法漏了 ctime、P3-8 的替代代价写轻、第六节与 P3-8 的更正自相矛盾。

## 一、review-4 成立的部分

| 条目 | 采纳 |
| --- | --- |
| P3-1 `SonolusSession.Info` 被写入 | `SonolusBrowsePage.cs:330` 每次 `LoadInfoAsync` 首次成功都写；同一会话内 `/info` 至多发一次（`:328` 判空，`/levels/info` 失败后重试只重发 `/levels/info`）。真重复的是「每次打开服务器都重问」，根因是会话随打开新建（`ServerScreen.cs:311`）**加上**添加时的 `/info` 结果没有随 `ServerEntry` 留下来（只留了被截到 40 字的名称）。修法二选一：把添加结果存进条目并在建会话时带上，或删掉浏览时的 `/info`（顶栏用 `Entry.Name`） |
| P3-8「永久需修复」 | 撤销。`KeepOrDownloadAsync:358-364` 在「新下载字节与已装字节的 SHA-1 相同」时返回 `Settled`，`needsRepair`（`:320`）随之清除并落盘（`:1007/1011`）；`CheckLegacyInstallationAsync:201-202` 与 `RecordRepairCheck:222` 都不会覆盖已有的 `NeedsRepair` 值，所以没有往返 |
| P3-13 路径 | `App/Library/Storage/Best30Index.cs`、`OpenSekai.Core/Packaging/SongPackageManifest.cs`。review-3 写的 `App/UI/`、`Game/Shared/Packages/` 都错 |
| §5 第 5 条（UniTask） | 关闭。`AttachExternalCancellationSource` 的取消回调里 `TrySetCanceled`（`UniTaskExtensions.cs:330-334`），`UniTaskCompletionSourceCore.TrySetCanceled` 在同一调用栈直接 `continuation(...)`（`UniTaskCompletionSource.cs:184-186`），核心没有 `RunContinuationsAsynchronously`。库代码、与平台无关 |

## 二、review-4 需要更正的 9 处

1. **并发「B 的上限从 4 变成 8」不是上界。** 每次 `SendAsync` 只进一次闸门（`SonolusClient.cs:327`）再发（`:328`），跳转由 UWR 完成，不会为最终 host 再进一次闸门，所以目标 host 的 `InFlight` 与令牌桶都记不到。单源站 + 直连 = 8 只是特例；一般情况 B 的并发 ≤ 4（直连）+ 4 × 同时活动的源站数，突发 ≤ 30 + 30 × 源站数——`SonolusRequestGate` 只有 `_hosts`，**没有全局上限**（`:20-23/102-112`），新 host 的桶初值就是 30。源站数量由服务器在资源 URL 里决定，所以这一条随 P1-2 一起看。级别仍 P3：每次跨域下载仍是 1 次照常请求，条数不放大，被放大的是目的地与节流对象。
2. **P2-15 只有一个方向在首次打开就崩。** 「前一个 multi 的 `values` 多于后一个」：`_flags` 被覆盖（`SonolusSearchPanel.cs:108`），`Rebuild` 末尾 `_rows.Refresh()`（`:261`）按前者下标读后者数组 → `IndexOutOfRangeException`，**首次打开即抛**。「前者少」：`Rebuild` 里两边都安全，只在「该服务器已保存过高级筛选」时于 `RestoreValues`（`:151-152`）抛，否则在提交时 `BuildQuery`（`:180-185`）抛——**页面可用，只是点搜索没反应**。
3. **P2-15 的后果比 review-4 写的还重一档。** 首次打开崩掉后：`_status` 停在「正在连接…」（重试按钮在 `ShowLoading` 里就被隐藏，`ServerWidgets.cs:402`），`ShowError` 走不到；`_filter.gameObject.SetActive(advanced != null)`（`:339`）没执行，按钮**保持可见**（不是隐藏），点下去在 `Open()` 的 `_rows.Refresh()`（`:81`）再抛，成为死按钮；顶栏刷新每次都重取 `/levels/info` 再崩一次；离开再回来时 `OnShown` 走 `!_homeBuilt && LevelsInfo != null`（`:216`）确实把首页建出来，但 `BuildHome` 不碰 `_status`，状态条留在屏幕中央；结果页按返回走 `SetMode(Home)` 会隐藏状态条但首页仍未建，得到空白页。级别 P2 不变。
4. **兜底 catch 清单不全。** review-4 列了 `LoadInfoAsync`（`:355-364`）、列表（`:514-536`）、`LoadCommentsAsync`（`:997-1010`）、`LoadRecordsAsync`；漏了 `SonolusLevelPage.LoadDetailsAsync`（`:440`，只有 `:478` 取消与 `:481` `SonolusException`，漏了会表现为「正在读取谱面信息…」永不结束、按钮永不可用且无重试）与 `ServerAddPanel.ProbeAsync`（`:170/174`，异常后 `_probe` 非空、`SetBusy(true)` 不复位，按钮停在「正在连接…」且 `Confirm` 早退）。两处封面加载也缺，但 `RemoteCovers` 内部已兜底，风险低。
5. **P3-13 的修法覆盖不了旧数据。** 「解析层夹上限 + 记 Unranked」只对新安装生效：旧包的 `playLevel` 在盘上的 `manifest.json` 里，只有 `SongPackageManifest.Normalize`（`:225-228`）会在**每次读取**时跑（`SongPackage.cs:16` 等）；已写进游玩历史的等级（`CustomMusicScorePlayHistoryStorage.cs:264`）连 `Normalize` 都不过，而 Best 30 与成就每次按历史重建（`RankingHistory.cs:225-241`）。另外「Unranked」不是解析层的概念，落地用现成的 `RankingEligibility.InvalidChart`（`Best30Index.cs:82` 已有 `PlayLevel <= 0` 的判断）。
6. **「上限例如 40」会误伤。** 仓库没有等级上限常量，样本值是 20/32/35；PJSK APPEND 与 NextRUSH 自定义谱面存在 40 以上。用 100 或 999 这类只挡荒谬值的界，并在经济路径**拒绝**（`InvalidChart`）而不是**改写**。
7. **「只有 `details.Raw` 被读」不准确。** 生产代码确实没有列表项读者，但测试读了：`Assets/Tests/EditMode/Sonolus/SonolusInstallIndexTests.cs:42` 用 `Level(name: name).Raw` 改 `rating`。P1-2 里「删列表项 `Raw`」这条要连带把该 helper 改成直接返回 `JObject`。
8. **atime 两分法漏了 ctime。** `File.Move` 是 rename，会把 ctime 顶到现在；relatime 的规则是「atime 早于 mtime **或 ctime** 就刷新」。接管后首次生成缩略图必然读源图（新名下没有旧缩略图，`JacketThumbnails.cs:271`），这次读在 rename 之后，因此**无条件**刷新 atime——`>24h` 只对 rename 之前那次读成立，不是发生的必要条件。准确的条件是：读会更新 atime（relatime/lazytime）时不发生；读根本不更新 atime 时才发生（`noatime` 设备、Windows 编辑器上 NTFS 默认关闭 last-access）。
9. **P3-8 的替代代价写轻了。** 不是「整包」：只有声明不符的那份重下（谱面 ≤32 MiB 或音乐 ≤256 MiB），其余照常复用；封面那半**不随 `needsRepair` 稳定**（见下）；「稳定」以服务器再次给出同一份字节为前提；也不是「每个谱面一生一次」——每次服务器更新都走新装路径，`kept` 为空，`Settled` 分支要求 `keptHash != null`，所以每次安装/更新都会重新走一遍「保留确认 → 记 NeedsRepair → 点修复再下一次」。

## 三、review-3 自身的 8 处更正

1. **P3-1**：「`SonolusSession.Info` 从不被写入」错，见第一节。
2. **P3-8**：「旧包会被永久标成需修复」错，见第一节。
3. **P3-13**：两个路径写错，见第一节。
4. **§2 第 4 条**（P2-5）：「review-2 的降级只估了『pending 与索引同时坏』的概率」——错。review-2 原文就写了「pending 单独损坏，或 pending 存在时索引损坏」，也写了「每次重试都会整包重下」；真分歧只在级别，review-4 与我同判 P2。
5. **§2 第 6 条**（P2-11）：「review-2 的触发点写错」——错。review-2 写的是「自动连发有上限……一页一条的服务器大约触发十几次」，与终裁一致；「滚到底」出自 review-1 第二节的表格。
6. **§2 第 7 条**（P2-15）：「范围比 review-2 写的宽」——错。review-2 已写 `Refresh` 与 `RestoreValues` 两个方向；两份都写轻的是**后果**，不是范围（见第二节第 3 条）。
7. **§5 第 5 条**：UniTask 取消续体本该关闭（审查员上一轮已核过包源码），我却留成待真机。
8. **P2-17 行内自相矛盾**：「只记录（锁不改，文案必须改）」与第七节「本地拒绝不写冷却」并存，执行时会二选一。统一为：**级别只记录；修法采纳零请求版**——本地拒绝（闸门暂停）不写冷却、文案改「稍后再试」；5xx/401/403 这类确实答了的保持冷却。闸门在 `SonolusRequestGate.cs:49-53` 就抛，`SendWebRequest`（`SonolusClient.cs:328`）没执行，所以这条修法一次请求都不会多。

## 四、条目正文的最终表述

只列正文有变化的条目，其余以终裁为准。

- **P2-3（P3）**：跨域绝对 URL 与重定向没有边界；`Backoff` 记在发送前算出的 host 上，被 429 的可能是目标 host，停的却是源站；目标 host 的闸门记账失效（无全局上限，见第二节第 1 条）。修法：跳转后复核最终 origin（scheme 必须仍是 HTTPS、host 未变），`Backoff` 用响应实际所属 origin。
- **P2-8（P3）**：接管把旧文件 rename 成 `sha1-` 名，不刷新 mtime；在 atime 会被读取刷新的设备上（relatime/lazytime，含 rename 后的缩略图读）不会先被删，在 `noatime`（Android `/data` 常见）或 NTFS 关闭 last-access 的设备上仍是冷项，同一会话下一次 trim 就先删它 → 该封面多下一次。修法不变：接管后显式 `MarkCoverUsed`（`utime` 不受 noatime 约束，两种设备都正确）。顺带：接管失败时旧文件留在原地，每次触发下载都会先整份读+哈希它一遍才发请求，所以失败要显式化（日志/负缓存）。
- **P2-15（P2）**：见第二节第 2、3 条——「前者多」首次打开即崩且无重试，「前者少」只在已保存查询或提交时崩；`_filter` 保持可见但成死按钮。
- **P2-17（只记录）**：见第三节第 8 条的统一表述。
- **P3-1（P3）**：见第一节。
- **P3-8（P3）**：五处直接用 `.Hash`（`SonolusLevelInstaller.cs:241/354/921/929-935`、`ChartRankLookup.cs:150-156`）。后果分三段：封面 `ReadCachedCover:921` 永不命中 → **每次安装/修复/更新都白下一次封面**（字节被丢弃）；每个安装/更新多一次修复性重下（只重下声明不符的那份），服务器再给同一份字节后 `Settled` 清除；每次服务器更新重新走一遍。不是「永久需修复」。
- **P3-13（P2）**：`ChartRankCache.FromLevel:117` 把 `Level` 设为 `(int)Math.Round(level.Rating)`，`Verdict.Matches:27` 要求本地等级相等，所以 Ranked 谱面的等级只能由服务器决定（本地改 manifest 只会掉成 Unranked）；`Normalize` 只夹负值。ARM64 上 `(int)Math.Round(1e300)` 饱和成 `int.MaxValue`（x64 是 `int.MinValue`），两者都能过 `Eligibility` 的 `<= 0`。修法三层：解析层夹（新数据，同时覆盖 `RatingText`（`SonolusModels.cs:140-142`，同一次越界转换）、`Verdict.Level` 与 `manifest.playLevel`）、`Normalize` 加上限（旧包，读取时生效）、使用点加界（旧历史不经 `Normalize`；Best 30 用 `InvalidChart`，成就另加，`AchievementIndex.cs:122/144/180/240`）。夹取写法要处理 NaN（`!(x > 0 && x <= cap)`），上限用 100 或 999。
- **P3-20（P3，有条件）**：榜单半维持 P3（打开下拉才建对象）。简介半在默认页签上把整串服务器文本交给 TMP 建网格，几 MB 就是几百个子网格——只要 **P1-2 的解析层上限包含 `description`/`title`/栏目标题的单串长度**，就不必单独升 P2；否则简介半应升 P2。本文把这条写进 P1-2 的修复范围。
- **P1-2（P1）**：补一处改动清单——删列表项 `Raw` 要连带改 `SonolusInstallIndexTests.cs:42` 的 helper（它用 `Level(...).Raw` 改 `rating`）。解析层上限要覆盖：每个栏目的条目数、搜索字段数与候选数、评论/记录条数、单串文本长度（含 `description`）。

## 五、修复顺序（最终）

1. **一行级 + 兜底 catch 一次补齐**：P1-1（`time` 上限 + `catch (Exception)`，清单见第二节第 4 条）、P3-2（只比 `Url`）、P3-17（接受 `www`）、P2-8（接管后 `MarkCoverUsed`）、P3-4（删 `onEndEdit` 监听）。兜底 catch 放在 `OperationCanceledException` 之后，按 `SonolusException` 分支走 `ShowError`/`Fail`；不增加请求，重试仍由玩家点击触发。
2. **直接多打服务器的**：P2-2（临时游玩只请求一次音频）、P2-7 + P2-9（在途键改已验证名、已发出的下载不中止、`LoadCover` 不在封面未变时重启）、P2-14（失败记忆，先区分取消）、P2-10（失败冷却）、P3-1（打开时不取 `/info`）、P3-8 的封面那半（统一用 `SonolusSrl.Sha1`，并从旧包复制 jacket）。
3. **最大的单笔流量**：P2-4（有索引项就按文件复用；Outdated 只在合法 SHA-1 一致时复用）、P2-12（`preview` 与 `bgm` 同源按无试听处理）。
4. **会让功能坏或写进本地经济的**：P2-5（下载前先恢复、坏 pending 隔离）、P2-1 + `SonolusServerInfo.From`（一次改完两个方向）、P3-13（三层夹取）、P2-15（按 `Query` 去重 + 兜底）。
5. **不可信输入的上限**：P1-2（含单串长度与 `Raw`）、P2-13（先读图片尺寸）、P2-11（总量上限 + 按 `name` 去重 + 空页/cursor 判停）、P3-23（对服务器文本定向转义）。
6. 其余 P3 按模块合批；`SonolusCoverCache` 的旧命名接管、接管失败与 `.tmp` 清理可合成一次改动。
7. **不做**：P2-17 的「冷却只在真正收到应答时写」按原样不做（改为本地拒绝不写冷却 + 文案）。

## 六、待真机（4 项）

1. `(int)Json.Number` 越界在 IL2CPP/ARM64 上的具体值（影响 P2-11 的表述；`(int)Math.Round` 那条已定性为饱和，不再待真机）。
2. 超时是否落到 `ConnectionError`（若否，仍随 P2-1 一起修）。
3. Android 上音频 `downloadHandler.data` 是否非空，以及 256 MiB 音乐的实际峰值（P3-21）。
4. 超大 PNG 的结局是原生 OOM 还是 `AndroidJavaException` 被吞（P2-13）。

（原「UniTask 取消续体」已关闭；「Android `/data` 的 atime 策略」并入 P2-8 正文作为条件，修法不依赖它。）

## 七、结案说明

四轮文档到此收口：review-1 出 42 条、review-2 逐条复核、review-3 裁定级别、review-4 复核裁定、本文更正两边并固定表述与顺序。**后续不再出复核文档**，下一步是照第五节改代码；改完按[测试覆盖](../../operations/testing.md)跑对应用例（`Sonolus/SonolusProtocolTests`、`SonolusRequestGateTests`、`SonolusInstallIndexTests`、`RemoteCoversTests`、`SonolusPreviewCacheTests`、`SonolusLevelDetailsCacheTests`，以及 `Packages/ServerChartImportTests`）。

改动最大的一条提醒：**兜底 catch 是这轮收益最高的一处**——P1-1 与 P2-15 是同一个洞口的两个实例，补上以后，服务器给任何畸形数据最多是「显示错误 + 可重试」，不会再变成「永远正在连接」或「评论页签永久卡死」，而且不增加任何请求。

## 相关文档

- [review-1](./review-1.md)：首轮 42 条
- [review-2](./review-2.md)：逐条复核
- [review-3](./review-3.md)：终裁
- [review-4](./review-4.md)：终裁复核
- [服务器页面](../../architecture/server-screen.md)
- [服务器使用指南](../../guides/server-chart-downloads.md)
