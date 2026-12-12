# 修改与复核记录（review-check）

按 [review-final](review-final.md) 修复，每批先写修改，再由 DeepSeek 集群复核，主审终判。修复前的提交是 `22330972`，路径都相对 `Assets/Game/Runtime/OpenSekai/`。

## 批次 1：修改

2026-12-10，改动在工作区，没有提交。

核心改动：归组只看 `SameCharts.json` 的 `ScoreKey` → 谱面键对照，不再看每局自带的 `chartGroup`。对照有两种写法：服务器的新回答可以覆盖（`replace: true`），本机记着的只补缺。没有新增任何请求。

### L18

- `SameChart.Resolve` 去掉 `chartGroup` 参数，`Best30Index.KeyOf` 和摘要都经过它，所以一个 `ScoreKey` 只能在一个组里。每局的 `chartGroup` 由新类 `PlayedCharts` 收集（同一个 `ScoreKey` 取最近一局的），排在已有对照之后。
- 覆盖旧对照的入口：`SonolusLevelInstaller.SaveDownloadedAsync`、公开的 `ObserveRankAsync`（详情页、安装时发现已是最新）、`ChartRankLookup.FetchVerdictAsync`（检查）、`PlayService` 从服务器直接游玩。只补缺的入口：`RestoreServerRankAsync`（读的是本机存下的详情）、曲库启动时的 `LearnInstalled`、从曲库开局、结算、历史、备份。
- `PlayHistorySummaryCache` 内部和快照（版本 5）都按 `ScoreKey` 存，`Group` 在读取时归组，对照被纠正后能重新分开。旧快照作废一次，从本地历史重建。
- 测试：`SameChartTests.OneScoreKeyServedUnderTwoNamesTakesOnePlace`（修复前失败）、`ANewerAnswerFromTheServerMovesTheScoresToTheRightChart`（撤掉覆盖后失败）。
- 剩余：同一份数据一直挂在两个名字下时，轮流打开两个详情页会让成绩在两组之间移动，但任何时候都只算一张。名字和等级错误属于用户接受的范围。

### M3-P1-3

- `ProfileBackupArchive` 的备份升到 v5：多一个 `SameCharts.json`，只放备份里的局用到的对照；没有就仍导出 v3 或 v4，v1–v4 照常导入。
- `PlayerProfileStore.Prepare` 在工作线程里把备份的对照交给待定的 `RankingHistory.IncomingCharts`，预览的 Best 30 就是合并后的结果，但不改 `SameChart`。`ConfirmImport` 才在主线程学习，只补缺（学习的时机在 C1-2 里改过）。
- 局都已经在本机、只差对照时，`HasChanges` 也为真，可以单独合并对照。
- 测试：`PlayerProfileStoreTests.ABackupTellsTheNewDeviceWhichChartItsOldPlaysWereOn`（撤掉学习后失败）、`ABackupWithoutSharedChartsStaysReadableByOlderVersions`。
- 升级前已删除的曲包按用户决定不处理，写进 [方案文档](../player-profile-and-results.md) 的已知限制，发布时进 release notes。

### L17

- `PlayHistorySummaryCache.Group` 第一次读取时，把历史里的谱面键教给 `SameChart`，之后汇总和按曲包查询用的是同一份对照。
- 预览备份走 `Prepare`，它只折叠、不归组、不学习，可以在工作线程上跑；取消导入不留痕迹。
- 测试：`SameChartTests.AScoreRestoredFromAnotherDeviceIsFoundByThePackage`（修复前失败）。

### M3-P2-2

- 新增 `SameChart.Changed` 事件。`LibraryPresenter.OnSameChartsChanged` 从内存重新取归组后的摘要，再调用 `ILibraryView.RefreshScores` 重画可见格子和详情。不重排列表，不重播进场动画。
- `_historyRead` 防止刷新过程中学到对照时重入。没有用 `ChartRankCache.Changed`，因为判定没变、只有对照变了的时候它不触发。
- 测试：`LibraryPresenterTests.LearningTheChartOfAPackageKeepsItsScoresOnTheOpenList`（撤掉订阅后失败）。

### L19

- `SameChart.Load` 区分两种情况：内容损坏就改名为 `SameCharts.json.corrupt-<时间>`；文件读不了或改名失败时记下 `_unread`，之后每次保存前重新读取、并入，读不到就不写（并入的优先级在 C1-1 里改过）。写入改为 `durable: true`。
- 测试：`SameChartTests.ADamagedTableIsKeptBesideTheNewOne`（修复前失败）、`ATableInUseIsNeitherReplacedNorSetAside`。

### L20

- 文件名改对，归组规则、刷新途径、备份版本和已知限制一起更新。

### M3-P2-3

- `ReadInstalledAsync`、`RestoreServerRankAsync`、`VerifyLocalAsync` 可以接收已经算好的谱面键，`PlayService` 和 `DanSongPreparation` 把开局时算的传进去。服务器没有声明 SHA-1 时完全不读文件，声明了仍要核对 SHA-1，但不再算 SHA-256。
- 曲库的「检查」没有传：那里的键是缓存的，文件可能已经变了。
- 测试：`SonolusInstallIndexTests.ADeclarationThatIsNotASha1IsNotCheckedAndAsksForNoRepair`（撤掉后失败）。

### M3-P2-4

- `CustomMusicScorePlayHistoryStorage.Summarize` 改回逐行折叠，只另外留每个 `ScoreKey` 的谱面键。没有单独的测试：内存占用在现有框架里钉不住，结果由 `PlayHistorySummaryCacheTests` 保证。

### 跑过的检查

- EditMode 相关用例 266 个全部通过；撤掉四处修复再跑，对应的 4 个测试全部失败。
- `verify-structure.ps1 -CheckAssemblies -RequireNoEmptyDirectories`、`verify-coding-standards.ps1` 通过。
- 没有跑真机和 PlayMode。
- 顺带发现：`ResultPageTests` 和 `SonolusInstallIndexTests` 一起跑时，后者有 19 个用例失败（结算页动画访问已销毁的对象）。在修复前的代码上同样失败，和这批无关。

## 批次 1：第一轮复核（check-1）

2026-12-11。原审查员 M3-A、M3-B 逐条复核，另派没参加过审查的 F1 只看改动。8 条全部判为已修好，只有 M3-B 把 M3-P1-3 记为「部分通过」，理由是发布说明还没写。主审逐条回到代码核对，同意。另外提出 4 个修复带来的新问题，全部成立，都已修，并各加了一个修复前失败的测试。

### C1-1 [P1] 对照文件晚些时候才读到时，补缺的值会盖掉文件里正确的对照

- 来源：M3-A（P3）、M3-B NEW-1（P1）。
- 裁定：成立，是主审写错：`Save` 的注释说内存里学到的「更新」，但补缺学到的不是。后果是成绩归错组，不过要先碰上文件被占用，Android 的应用私有目录里几乎不会发生，而且从服务器刷新能纠正，当时取 P2。第二轮按 M3-B 的意见改为 P1：计分出错不因少见而降级。
- 修改：`SameChart._answered` 记下读不到文件期间服务器的回答。读到文件后按「服务器的回答 → 文件 → 补缺」合并。
- 测试：`SameChartTests.ATableReadLaterKeepsItsChartsUnlessTheServerAnswered`。

### C1-2 [P2] 备份切换失败，对照却已经生效

- 来源：M3-A。
- 裁定：成立。界面写着「本机档案保持原样」，Best 30 却可能变。
- 修改：`ConfirmImport` 改为切换成功后才学习。为了中途中断也不丢，备份的对照写进待定存档的摘要快照（`PlayHistorySummaryCache.Prepare` 的 `incomingCharts`），随存档一起切换，下次启动读取摘要时会再学一次。
- 测试：`PlayerProfileStoreTests.TheChartsOfABackupComeInTogetherWithItsPlays`。

### C1-3 [P2] 对照写入失败后不会重试

- 来源：M3-B NEW-2。
- 裁定：成立。原来要等下一次学到不同的对照才会再写。
- 修改：`SameChart._unsaved` 记下没写成功，之后任何一次学习（开局、结算、打开详情等）都会重试，即使没有新内容。没有让导入因此报失败：存档已经切换成功，对照也在快照里，重启后能补回。
- 测试：`SameChartTests.AFailedSaveIsTriedAgain`。

### C1-4 [P3] 晚保存的旧局会改掉快照里的对照

- 来源：F1-1。
- 裁定：成立，只在 `SameCharts.json` 丢失时有影响。
- 修改：`Append` 不再记这一局自带的名字，改记 `SameChart` 已知的对照。没有照建议比较时间，因为对照表里可能是服务器纠正过的，比任何一局都可靠。
- 测试：`SameChartTests.ARunSavedLateDoesNotChangeTheChartTheSnapshotKeeps`。

### 发布说明

已知限制写在 [方案文档](../player-profile-and-results.md)，并注明首次发布时进 release notes。release notes 在发版时才写，现在没有可改的文件，所以不算代码未完成，列为发版时的待办。

### 跑过的检查

- EditMode 相关用例 270 个，连跑三遍全部通过。
- 期间 `PlayerProfileStoreTests.DebugCreditSurvivesRestartAndRefreshRevokesNewestPurchasesAndUnequipsThem` 失败过一次：三笔购买落在同一个时钟刻度时，撤销顺序会变。和这批无关，真人操作走不到。

## 批次 1：第二轮复核（check-2）

2026-12-11。M3-A、M3-B、F1 复核自己提出的条目，C1-1 到 C1-4 全部通过，没有发现新问题。发布说明的处理方式双方接受。C1-1 的级别按 M3-B 的意见定为 P1。主审逐条对照代码确认，没有剩余分歧。

**批次 1 完成。** 留给发版时：把「升级前已删除的 Sbuga 曲包，旧局可能多算一次」写进 release notes 的「已知问题」。没有在真机上验证。

## 批次 2：修改

2026-12-11，改动在工作区，没有提交，和批次 1 叠在一起。

核心改动：下载从 `SonolusPreviewPlayer` 拆到新类 `App/UI/Server/SonolusPreviewDownloads.cs`。第一片、续片、剩余部分、整段都走 `JoinAsync`，顺序固定为：接上进行中的同一请求 → 缓存 → 拒绝记录（`_refused`）→ 服务器。下面写「记入拒绝」时，指这次服务器页打开期间不再请求这个片段，已到的部分仍能播到头，并给出原因。

### L1

- `DownloadNextAsync`：总长已知、206 没给够也没到结尾时，收下并存盘，然后记入拒绝。
- `SonolusPreviewPlayer.FetchNextAsync`：新的一片让可播时长增加不到 0.01 秒（`SonolusPreviewSlice.MIN_ADDED_SECONDS`）时，同样记入拒绝。
- 代价：单次应答上限小于 64 KB 的正常服务器，试听只能听到第一段。
- 测试：PlayMode `SonolusPreviewSliceTests.AServerThatGivesAByteAtATimeIsNotAskedOn`、`ChunksThatAddNothingToPlayEndTheDownload`（修复前都失败）。

### L2

- 进行中的请求按「片段 + 起点」登记（`_running`），后来者等同一个。`FromCacheAsync` 在请求前先看缓存里有没有完整片段或更长的部分。`SonolusPreviewCache.StorePart` 不用短的覆盖长的。
- 修的时候发现：原来用 `UniTask.Preserve()` 共享任务，它在完成前只允许一个等待者，所以第一片「接上进行中的下载」原来也会出错。改用 `UniTaskCompletionSource`。
- 测试：PlayMode `AChunkUnderWayIsNotAskedForAgain`（修复前失败）、`AFirstChunkUnderWayIsJoined`；EditMode `SonolusPreviewDownloadsTests.WhatTheCacheHoldsIsNotAskedFor`（撤掉后失败）。

### L3

- 续片也经过拒绝记录，原因写进 `part.Failure`，按播完处理。
- 测试：PlayMode `AClipThatTurnsOutTooLargeIsNotAskedForAgain(True)`，第二片回整段 5 MiB，听两次共 2 个请求。

### L5

- `RunAsync`：凡是「服务器答了，但答得不对」（`IsInvalidResponse`，含 `Content-Range` 缺失或对不上、重定向无效）都记入拒绝。网络失败和 4xx / 5xx 状态不算，下次试听再试一次。
- 请求剩余部分只拿到一段时，收下并存盘；够 0.5 秒就从这一段起播。
- 测试：EditMode `APartThatDoesNotSayWhereItIsIsNotAskedForAgain`（三种头，撤掉后失败）、`ARestThatComesInPartIsKeptAndEndsTheDownload`。

### L6

- `SonolusRange.Url` 带回最后应答的地址，同一次试听的后续片直接请求它（`DownloadRangeAsync` 的 `answeredFrom`）。这个地址只来自客户端自己走过的重定向，已经过 HTTPS 检查，请求时仍过目标域名的闸门；再遇到重定向仍按原规则走。
- 从缓存续播时没有这个地址，先从原地址走一遍。地址失效按普通失败处理，这次不重试。
- 测试：PlayMode `ARedirectIsFollowedOnceAPlay`（修复前 6 个请求，现在 4 个）；EditMode `AnExpiredRedirectIsNotRetriedWithinThePlay`。

### L7

- 第一片和续片用同一条规则：总长未知、没给够就是结尾。请求剩余部分时回 416，也把已到的当完整片段。
- 测试：PlayMode `AShortClipOfUnknownLengthTakesOneRequest`、`AClipThatEndsWithItsFirstChunkPlays`（修复前都失败）；EditMode `ARestOfUnknownLengthIsTheEnd`。

### M1-P2-4

- 每片到手后都比较总长和 4 MiB，超过就记入拒绝，这一片照常存盘播放。第一片就超过的仍然整个不播。
- 测试：PlayMode `AClipThatTurnsOutTooLargeIsNotAskedForAgain(False)`。

### M1-P2-6

- `SonolusClient.SendAsync` 新增 `maxPartBytes`：应答是 206 时，声明或收到的字节超过请求的长度就中止，记入拒绝。请求剩余部分时，上限是 4 MiB 减去已到的。续片的末尾不超过 4 MiB，到了 4 MiB 就不再请求。
- 测试：EditMode `APartLongerThanAskedForIsCutOffAndNotAskedForAgain`、`NothingIsAskedForPastTheLimit`（撤掉后都失败）。

### M1-P2-8

- 总长已知且还没到头时收到 416：保留已到部分，记入拒绝，不存成完整片段。
- 从缓存续播时总长未知，这种情况仍会把 416 当结尾，没有多余请求。
- 测试：EditMode `PastTheEndIsTheEndOnlyWhenTheLengthWasNotGiven`（撤掉后失败）。

### 批次 2 跑过的检查

- 修复前先写了 8 个 PlayMode 用例，在旧代码上全部失败（其中一个是假服务器写错，改正后在新代码上通过，没有回到旧代码重跑）。
- 临时撤掉 EditMode 覆盖的修复再跑，对应用例全部失败，代码已还原。
- 没有动批次 3 的问题：解不开的片段删掉重下（L4）、播放副本清理（L10）、`StorePart` 先删后写（M1-P2-9）、重复写盘（L9）。L8 随着拆分保持原样。
- EditMode 相关用例 237 个全部通过。PlayMode `SonolusPreviewSliceTests` 和 `SonolusBrowseTests` 共 35 个，跑了三遍：第一遍 `PullingATabDownRefreshesWhatItShows` 失败一次，后两遍和单独跑五遍都通过。它测的是评论和排行榜的下拉刷新，按帧数等待应答；没有回到旧代码确认它原来就会偶尔失败。
- 结构检查和代码规范检查通过。没有在真机上验证。

## 批次 2：第一轮复核（check-3）

2026-12-11。原审查员 M1-A、M1-B 逐条复核，另派没参加过审查的 F2 只看改动。9 条全部通过，F2 没有发现新问题。主审逐条回到代码核对，同意。M1-B 另外提出两条：

### C3-1 [P2] 总长给过一次后又变成未知时，到了结尾还会多发一次请求

- 来源：M1-B（P2）。
- 裁定：成立。同一处还有一个报告没提到的后果：这时没给够的一片会被当成结尾，截断的片段存成完整片段。当时定 P3，因为要服务器前后应答不一致，而且每个片段最多多一次请求。第二轮按 M1-B 的意见改为 P2：口径规定多发请求从 P2 起算。
- 修改：`DownloadNextAsync` 判断结尾、超限和没给够时，这次没给总长就用之前给过的。
- 测试：`SonolusPreviewDownloadsTests.ALengthGivenOnceIsNotForgotten`，最后一片和没给够的一片各一种（修复前都失败）。

### C3-2 没给够就停止的规则没有单独的测试

- 来源：M1-B（P3）。
- 裁定：不成立。只撤掉 `DownloadNextAsync` 里「没给够就记入拒绝」这一处再跑，`SonolusPreviewDownloadsTests.ARestThatComesInPartIsKeptAndEndsTheDownload` 失败。这个用例不经过播放器，不受可播时长检查的影响；续片和剩余部分走的是同一个分支。
## 批次 2：第二轮复核（check-4）

2026-12-11。M1-B 判 C3-1 通过，接受 C3-2 不成立，没有发现新问题。C3-1 的级别按它的意见定为 P2。主审对照代码确认，没有剩余分歧。

**批次 2 完成。** 修完 C3-1 后，EditMode 相关用例 239 个、PlayMode 35 个全部通过。没有在真机上验证，待真机确认：正常服务器上试听起播和换片没有停顿。
## 批次 4：修改

2026-12-11，改动在工作区，没有提交，和批次 1、批次 2 叠在一起。行号全变了，按函数名查找。

两条共同规则：刷新时旧内容留在屏幕上，新数据到了才整个替换，失败只弹「没能刷新：…」；第一次读取失败后只认「重试」和刷新，其他操作都不发请求。

### L11

- 首页：`SonolusBrowsePage.LoadInfo` 不再先清空（`ReloadHome` 已去掉）。失败时有旧内容就保留；没有就记进 `_homeError`，`OnShown` 和 `SetMode` 只显示它，不请求。首页还在读时切回首页，也不再取消重发。
- 谱面列表：已有第一页时走 `RefreshList`，旧的列表、页码和 cursor 留到新第一页到了才换。第一页失败记进 `_listError`，切回来只显示失败。
- 修的时候发现：从首页点「全部谱面」，不论读成功还是失败，每次都从第一页重发。现在 `ShowAll` 显示原来的列表；期间改过服务器设置（`_listStale`）才重读一次。
- 公告：`SonolusAnnouncementsPage.Load` 不清空；抛异常和带 `PostsError` 的结果都按刷新失败处理，会话里的旧列表不动。`posts/info` 缺失的标记（`KeepPostsSource`）照记，免得下次多问一次。
- 评论：`RefreshComments` 走 `LoadCommentsAsync(refresh: true)`。条数改用 `_commentCount`，因为 `Clear` 延迟销毁，同一帧里 `childCount` 不准。
- 排行榜：`RefreshRecords` 走 `LoadRecordsAsync(refresh: true)`。
- 测试：PlayMode `SonolusBrowseTests.AHomePageThatFailsKeepsWhatItShowedAndIsNotAskedAgainByComingBack`、`RefreshingTheLevelsKeepsThemUntilTheNewPageComes`、`RefreshingATabKeepsItsRowsAndAFailureIsNotAskedAgainByTapping`、`ComingBackToAllLevelsAsksNothing`、`AnUnexpectedListFailureShowsAnErrorWithRetry`，`SonolusAnnouncementsTests.AFailedRefreshKeepsThePosts`。

### L12

- `RefreshRecords` 不再清 `_firstRecords`，只在新数据到了时覆盖当前榜单那一条。
- 测试：`RefreshingATabKeepsItsRowsAndAFailureIsNotAskedAgainByTapping`（加回清空就失败）。

### L13

- 去掉 `SonolusSession.ForgetPosts`。刷新成功后，正在看的公告如果正文已有或正在读（`HasPost`）就继续显示，否则回到服务器简介，不为它发请求。
- 代价：服务器改过的正文，要重新打开服务器才看得到。
- 测试：`SonolusAnnouncementsTests.PostsAreAskedOnceAVisitAndRefreshReadsOnlyTheList`（由 `PostsAreAskedOnceAVisitAndRefreshReadsThemAgainOnlyWhenOpened` 改名改断言，修复前失败）。

### L14

- `SonolusBrowsePage.Reload` 只按 `_mode` 判断。
- 测试：`AHomePageThatFailsKeepsWhatItShowedAndIsNotAskedAgainByComingBack`（改回原判断就失败）。

### L15

- `Reload` 在 `_loadingMore` 时一律忽略，也不占用冷却。
- 测试：`RefreshingTheLevelsKeepsThemUntilTheNewPageComes`（修复前失败）。

### M2-P2-5

- `_recordsStarted` 记「已经开始过」，点页签不再请求。失败按榜单记进 `_recordErrors`，切走再选回来也只显示失败。
- 测试：`RefreshingATabKeepsItsRowsAndAFailureIsNotAskedAgainByTapping`（两处分别撤掉都失败）。

### L16

- 没有照原修法「名字或顺序变了就清掉」，改成按名字保留：`KeepBoard` 在详情刷新后找原来那个榜单，还在就继续显示并从它续页；不在了才清掉记录和分页状态，停在「榜单有变化。」，点「查看」或再点页签才读。这样只是换了顺序时不用重读。
- 刷新详情不再顺带启动评论或排行榜，只有第一次读到详情时才启动。
- 测试：`LeaderboardsThatChangeWithTheDetailsAreNotAskedForByThemselves`（换序、去掉当前榜单、变成 0 个、再出现；撤掉清空就失败）。

### 批次 4 跑过的检查

- 先写测试：在旧代码上，新写和改过断言的用例全部失败。再分别撤掉 L12、L14、`OnShown`、L16、M2-P2-5 的两处，对应用例都失败，代码已还原。
- 批次 2 记录的 `PullingATabDownRefreshesWhatItShows` 偶发失败：这次在同类用例上又遇到一次，原因是按帧数等应答。`WaitForAnswers` 改成按时间等，之后没有再出现。

## 批次 4：第一轮复核（check-5）

2026-12-11。原审查员 M2-A、M2-B 逐条复核，另派没参加过审查的 F3 只看改动。8 条全部通过。主审逐条回到代码核对，同意。三份报告另外提出 6 条新问题，都成立，全部修改：

### C5-1 [P2] 服务器设置改了又改回来，读过的列表仍会重读

- 来源：M2-B（P2）。
- 修改：不再用布尔标记，改记首页和列表上次请求时用的设置（`_homeConfiguration`、`_listConfiguration`），切过去时和现在的设置比较，不同才重读。首页有同样的问题，一起改。
- 测试：`ComingBackToAllLevelsAsksNothing`（修改前失败）。

### C5-2 [P2] 首页的失败提示会盖在谱面列表上

- 来源：M2-B（P2）。列表先读到、首页后失败，看过首页再切回列表时，首页的原因和「重试」还在，点了会去请求首页。
- 修改：首页和列表共用一个状态视图，`ApplyMode` 每次切换先隐藏它，再由当前那一个显示自己的状态。
- 测试：`AHomePageThatFailsKeepsWhatItShowedAndIsNotAskedAgainByComingBack`（修改前失败）。

### C5-3 [P2] 刷新失败的提示会出现在别的页签上

- 来源：F3（P2）。
- 修改：评论、排行榜只在自己的页签还开着、页面还在显示时弹提示；详情只在页面还在显示时弹。
- 测试：`RefreshingATabKeepsItsRowsAndAFailureIsNotAskedAgainByTapping`（修改前失败）。

### C5-4 [P2] 服务器每次刷新都换榜单名字时，记住的第一页没有上限

- 来源：F3（P2）。
- 修改：`KeepBoard` 在记住的榜单超过 32 个（`SonolusLimits.LEADERBOARDS`）时，丢掉已经不在列表里的；失败记录同样处理。没超过时不丢，榜单暂时消失又回来不用重读。
- 测试：`LeaderboardsThatKeepChangingAreNotAllKept`（修改前留下 64 个）。

### C5-5 [P3] 刷新详情没有「正在刷新…」，失败提示也和其他列表不一样

- 来源：F3（P3）。
- 修改：`RefreshDetails` 和它的失败分支改用同样的两条提示。没有单独的测试。

### C5-6 [P3] 公告页的类注释还写着刷新会丢掉正文

- 来源：M2-A、M2-B（P3）。
- 修改：注释改成和代码一致。

另外，主审自己核对时发现：后面的页失败后有 10 秒暂停，刷新成功后没有清掉，新列表要等暂停过去才会自动续页。现在刷新成功时一并清零。

### 批次 4 记下但没有修的

改动之前就有，最终报告没有列。两条后来都在批次 3 一起修了（N4-1、N4-2）：

- 榜单还在读时切到另一个再切回来，会取消并重新请求，快速来回点每次都发。
- 列表的某一页还在读时点「首页」会取消它，切回来重新请求这一页。现有用例 `ReturningFromHomeRestartsTheInterruptedFirstSearchPage` 固定了这个行为。

## 批次 4：第二轮复核（check-6）

2026-12-11。M2-B、F3 判 C5-1 到 C5-6 全部通过，级别没有分歧，没有发现新的运行时问题。M2-B 指出两处测试缺口（P3），都已补上，撤掉修复后都会失败：

- 刷新成功后清掉续页暂停：`RefreshingTheLevelsKeepsThemUntilTheNewPageComes`。
- 停在列表时改设置又改回来，首页不重读：`ComingBackToAllLevelsAsksNothing`。

**批次 4 完成。** PlayMode 相关用例 48 个连跑两遍全部通过，EditMode 相关用例 305 个通过、2 个跳过。结构检查和代码规范检查通过。没有在真机上验证，待真机确认：下拉松手后的「正在刷新…」提示和内容替换看起来自然。

## 批次 3：修改

2026-12-11，改动在工作区，没有提交，和批次 1、2、4 叠在一起。行号全变了，按函数名查找。批次 4 复核时记下、当时没修的两条重复请求也在这一批修，编号 N4-1、N4-2。

### L4

- 解不开的片段不再从缓存里删（`SonolusPreviewPlayer.LoadPartAsync`），以后每次打开都读到它，失败但不请求；同时记入拒绝，缓存里没了这次也不再请求。
- 读缓存片段、写播放副本时出的本地错误不再删片段，也不记入拒绝，下次从缓存再试。
- 第一片只有标签时不解码，直接要剩余部分，一共两次请求：`SonolusPreviewSlice.IsOnlyTags` 看 MP3 的 ID3v2 标签是否盖过这一片，OGG 是否还没出现完整的音频页（原修法只提了 MP3，OGG 的封面写在头部页里，是同一个问题）。格式已经坏掉的 OGG 不算，按解不开处理。WAV 不做这个判断，`data` 块之前放超过 64 KB 内容的 WAV 会按解不开处理。
- 补一处：下到的内容写不进缓存时（例如磁盘满），原来每次打开都重下再失败。现在记入拒绝，服务器页打开期间不再请求（`SonolusPreviewDownloads.RunAsync`）。
- 测试：PlayMode `SonolusPreviewSliceTests.AClipThatCannotBeDecodedIsNotAskedForAgain`、`AnMp3WhoseTagFillsTheFirstChunkPlaysAfterOneMoreRequest`、`APlaybackCopyThatCannotBeWrittenLosesNothing`；EditMode `SonolusPreviewSliceTests.AFirstPartThatIsAllTagsHoldsNoAudio`、`SonolusPreviewDownloadsTests.WhatCannotBeKeptIsNotAskedForAgain`。除 `IsOnlyTags` 的单元测试外，修复前都失败。

### L10

- `WritePlayFileAsync` 被取消或失败时自己删掉副本；`LoadPartAsync` 解码时被取消或失败也删。
- 测试：PlayMode `APreviewStoppedWhileItLoadsLeavesNoPlaybackCopy`，在不同的帧停止（修复前失败；两处分别撤掉都失败）。

### M1-P2-9

- `StorePart` 先原子写入，成功后才删扩展名不同的旧文件。
- 测试：EditMode `SonolusPreviewCacheTests.APartThatCannotBeWrittenLeavesTheOneBefore`（修复前失败）。

### L8

- `StoreWholeAsync` 不再自己算，看 `Store` 给的文件名：只有内容符合 SHA-1 的片段才按 SHA-1 命名。日志内容不变。
- 没有单独的测试。

### L9

- 没有改，先移到待真机，测过后定为不修，见[真机结果](#真机结果2026-12-11)。原修法就要求先看真机上的写入量。按代码算：试听从头听完才会写到最多，1 MiB 的试听一共写约 17 MB，4 MiB 的约 260 MB，后者要分 2 到 4 分钟写完，平均每秒 1 到 2.5 MB。改成追加写入最多省一半（播放副本不能原地改），却要处理断电留下的半截内容，不划算。

### N4-1

- 问题（P2，批次 4 之前就有）：榜单还在读时切到另一个再切回来，会取消并重新请求，来回点一次多发两个。
- `SonolusLevelPage.ReadFirstRecordsAsync`：每个榜单的第一页（含回退到 `topRecords`）同时最多一次读取，随页面结束，不随切换取消。切回来接上同一次读取；人不在时读完也存进 `_firstRecords`，失败存进 `_recordErrors`。下拉刷新走同一处。后面的页仍随切换取消，再读要玩家点「加载更多」。
- 代价：快速划过很多榜单时，排队中的请求不再撤回，但每个榜单最多读一次。
- 测试：PlayMode `SonolusBrowseTests.ALeaderboardBeingReadIsNotAskedForAgainByComingBack`，成功和失败各一种（修复前 4 个和 7 个请求，现在 2 个）。

### N4-2

- 问题（P2，批次 4 之前就有）：谱面列表的某一页还在读时点「首页」会取消它，切回来重新请求这一页。
- `SonolusBrowsePage.SetMode` 切到首页不再取消。应答到时人在首页（`LoadPageAsync`）：内容和失败照记，不动首页的状态视图，也不弹提示。切回来时第一页还没到就显示加载状态，接着等。
- 原来的用例 `ReturningFromHomeRestartsTheInterruptedFirstSearchPage` 固定的是旧行为，改成 `ASearchUnderWayGoesOnBehindTheHomePage`：有结果、空、失败三种应答，各在首页时到和切回来之后到（修复前都失败）。`RefreshingTheLevelsKeepsThemUntilTheNewPageComes` 里刷新途中去首页的一段同批改写。

### 批次 3 跑过的检查

- 先写测试再改代码：新写和改过断言的用例在旧代码上全部失败（`IsOnlyTags` 是新函数，除外）。
- 再逐处撤掉修复：标签判断、解不开时的记入拒绝、解码和写入两处的副本清理、人在首页时的成功和失败分支、切回来的加载状态、人不在时的榜单失败记录，对应用例都失败，代码已还原。副本清理的用例最初断言太宽，撤掉写入那一处仍能通过，改成每次停止后都检查，再撤掉就失败。
- PlayMode `SonolusPreviewSliceTests`、`SonolusBrowseTests`、`SonolusAnnouncementsTests` 共 58 个全部通过。EditMode 相关用例 309 个通过，2 个跳过。

## 批次 3：第一轮复核（check-7）

2026-12-11。原审查员 M1-A、M1-B（L4、L10、M1-P2-9、L8、L9）和 M2-B（N4-1、N4-2）逐条复核，另派没参加过审查的 F4 只看改动。L10、M1-P2-9、L8、N4-1、N4-2 全部通过；L9 没有改，两人都判需真机；L4 M1-A 判通过，M1-B 判部分通过（即 C7-1）。主审逐条回到代码核对，同意，并接受 M1-B 对 L4 的意见。新问题三条，都成立，全部修改；主审另外发现一条：

### C7-1 [P2] 整段试听解不开时没有记住

- 来源：M1-B（P2）。整段留在缓存里时不会重下，但被容量清理删掉后，再打开会重下最多 4 MiB。
- 修改：`SonolusPreviewPlayer.DecodeAsync`，第一片、续片和整段都经过它，解不开就记入拒绝。读不到文件改抛 `IOException`，不算解不开，免得文件刚被清掉时误封。
- 记录只在服务器页打开期间有效；关掉再进、缓存也没了，会再下一次。
- 测试：PlayMode `AClipThatCannotBeDecodedIsNotAskedForAgain(True)`（由 `AFirstChunkThatCannotBeDecodedIsNotAskedForAgain` 改名加参数，修改前失败）。

### C7-2 [P3] 几个试听同时写缓存，会被误当成存不下

- 来源：M2-B（P3）。一个下载的清理删掉了另一个刚找到的文件，抛出的 `IOException` 会让那个试听这次再也不能听。
- 修改：`SonolusPreviewCache` 的 `Store` 和 `StorePart` 共用一把锁，都在工作线程上。
- 测试：EditMode `SonolusPreviewCacheTests.ClipsWrittenAtOnceDoNotFailEachOther`（修改前失败）。

### C7-3 [P2] 每片只多出一点可播时长时，会一片接一片连续请求

- 来源：F4（P2，待确认），属于批次 2 的规则。正常的 MP3 和 WAV 走不到，恶意的 OGG 可以；一个试听最多 64 个请求、4 MiB，不会重复。
- 修改：一片带来的可播时长不到 0.5 秒（下一片马上又该请求）时，接下来一次要完剩余部分（`PartPlay.WantsRest`）。
- 测试：PlayMode `AChunkThatAddsLittleIsTheLastAskedForAlone`（修改前失败）。

### C7-4 [P2] 剩余部分还在下载时，同一位置的下一片会重复请求

- 来源：主审核对 C7-3 时发现。停下再听时，新的一次不知道剩余部分已经在路上。
- 修改：`SonolusPreviewDownloads.NextAsync` 合并请求时只看起点，不再区分一片和剩余部分。
- 测试：EditMode `SonolusPreviewDownloadsTests.AChunkAndTheRestFromTheSamePlaceAreOneRequest`（修改前失败）。

## 批次 3：第二轮复核（check-8）

2026-12-11。M1-B、M2-B、F4 判 C7-1、C7-2、C7-4 和 L4 全部通过，级别没有分歧。M1-B 和 F4 都判 C7-3 部分通过，各指出一处，主审核对后都成立：

### C8-1 [P2] 连续请求还有两条路能走

- M1-B：每片刚好增加 0.5 秒时不触发，应答又晚到的话，换片后马上又该请求下一片。
- F4：「接下来要完剩余部分」只记在这一次播放里，停下再听就忘了，要多请求一片才重新发现。
- 修改：门槛改为 1 秒（`SonolusPreviewSlice.MIN_CHUNK_SECONDS`），每片至少够播 1 秒才继续一片一片地要；320 kbps 的 MP3 每片 1.6 秒，不受影响。状态移到 `SonolusPreviewDownloads`（`TakeRestNext`），和拒绝记录一样在服务器页打开期间有效，取代 `PartPlay.WantsRest`。
- 测试：PlayMode `AChunkThatAddsLittleIsTheLastAskedForAlone` 改为多出 0.7 秒（修改前失败）；EditMode `SonolusPreviewDownloadsTests.AClipThatComesInTooSlowlyIsTakenInOneGoByEveryPlay`（撤掉后失败）。

## 批次 3：第三、四轮复核（check-9、check-10）

2026-12-11。M1-B 判 C8-1 通过。F4 先判部分通过：低增长的一片还在下载时停下，重听会先多请求一片普通分段。主审答辩：那一片是没下过的新内容，会存下来；要玩家重听、并把已到的部分放到结尾才会发出；之后立即改为一次要完。不重复下载，也不是自动连发，不修。F4 核对代码后接受，改判通过。没有剩余分歧。

**批次 3 完成**，L9 除外（没有改，移到待真机）。EditMode 相关用例 313 个通过、2 个跳过，PlayMode 60 个全部通过。结构检查和代码规范检查通过。没有在真机上验证，待真机确认：带大封面的 MP3 和 OGG 试听能播，听完长试听时的写入量和流畅度。

## 真机结果（2026-12-11）

从 `0373322d` 用 Unity 6000.7.0f1 打包（1.1.4，versionCode 99），覆盖安装到 OPPO PLQ110（Android 16），由用户在 UntitledCharts 上操作。数据来自 logcat 和游戏自己存的 `system.log`。

- **请求：** 8 首试听共 29 次请求，同一首里每次的起点都不同，没有重复下载，共 1,898,075 字节（这 8 首整段共 5,431,484 字节）。停下再听、连点播放都从缓存接上；快速切换谱面时每首只要了第一片。
- **换片：** 一首 1,242,715 字节、31 秒的试听从头听到尾，中途停过一次，共 19 次请求，拼出的整段 SHA-1 一致。每次都在旧片播完之前接上，播放位置最多差 12 毫秒；最慢的一次应答用了 0.2 秒，还剩约 0.12 秒余量。
- **写入量（L9）：** 按日志里每次存盘的长度推算，这一首共写约 25 MB（缓存和播放副本各一半），与按代码算的一致。
- **换片时的卡顿：** 部分换片有一帧 20–46 毫秒，声音不受影响。没有处理。
- **切换蓝牙：** 同一次试听里，播放到约 3 秒时断开蓝牙音箱，声音停约 1 秒后换到手机继续；中途切到后台 7 秒；回来后又在播放中重新连上音箱。前后 5 次换片都接上了，播放位置最多差 9 毫秒，没有重复请求。没有碰到的：切换设备恰好落在已排定换片的约 0.2 秒里，以及来电。
- **下拉刷新：** 截图确认「正在刷新…」出现时，原来的内容还在。
- **打歌：** 完整打完一局并正常返回，约 165 帧，中途熄屏 63 秒后恢复正常，日志里没有报错。

**L9 定为不修**（用户决定）：只有第一次从头听完才会写到这么多，改成追加写入最多省一半，却要处理断电留下的半截内容。

没有在真机上确认的：带大封面的 MP3 和 OGG 试听（没有碰到这样的谱面）；切换榜单和刷新的请求次数（浏览请求不写日志）。这两项只有自动测试覆盖。来电时的表现没有测，也没有自动测试。
