# Sonolus 审查合并报告（2026-12-09，v1.1.4 之后）

本文合并了三份独立审查，审的是 `v1.1.4..e494898c` 中与 Sonolus 服务器有关的提交，三份分别由 GPT、Gemini 和 Claude 完成。合并时去掉了重复的条目，统一了级别，每一条都对照代码核实过。审查只读了代码，没有跑 Unity 测试，也没有访问真实服务器。路径如无特别说明，都相对 `Assets/Game/Runtime/OpenSekai/`。行号以 `e494898c` 为准，改动之后请按函数名查找。

**结论：** 当前改动违反了「避免重复与过度请求」这条硬要求。首页和公告页有好几条会自动补发请求的路径；设置没改，点「保存」也会清缓存并重新请求。另外有两处新入口，允许服务器只靠一份响应就拖慢客户端，或者让之后的 API 请求一直失败。

**范围：** 5 项 P1、7 项 P2、6 项 P3，另有 1 条不采纳。

| 提交 | 内容 | 结论 |
| --- | --- | --- |
| `4045fe80` | 服务器公告、支持提示、服务器设置 | 本文全部问题的来源 |
| `bd71265d` | 接受 `next-sekai` 引擎名 | 没有新增请求，见[不采纳](#不采纳) |
| `c04aac04`、`e494898c` | 支持提示卡片、长 toast 换行 | 不发请求；toast 关了富文本，报错文字由本地生成 |

来源标记：**G** 为 GPT，**M** 为 Gemini，**C** 为 Claude。

## 修复时的硬约束

沿用[上一轮的约束](../sonolus-review-2026-12-07/review-final.md#修复时的硬约束)，本轮重申下面四条：

1. **修法本身不能增加请求。** 重试只能由玩家点击触发。不加自动重试，也不加预取。
2. **显示和状态的准确性优先级低。** 只要是为了「显示更准、状态更准」而多请求、多下载或多做校验，都算问题。两种修法冲突时，选请求少的那种。
3. **服务器给的任何字段都可能是畸形或超大的。** 新入口的解析和构建 UI 都要有总量预算，不能只给单个字段设上限。
4. **文档和代码同批提交。** 改了行为，就同批更新[服务器页面](../../architecture/server-screen.md)和[服务器谱面下载指南](../../guides/server-chart-downloads.md)里对应的描述。新增的测试登记到[测试覆盖范围](../../operations/testing.md)。

## P1

### P1-1 每次进入服务器都会请求 `/info`，失败后还会反复重试〔G M C〕

位置：`App/UI/Server/SonolusBrowsePage.cs` 中 `OnShown`（259–267 行）和 `LoadServerInfo`／`LoadServerInfoAsync`（437–475 行）。

- 每次 `OpenServer` 都会新建一个 `SonolusSession`，所以每次进服务器，除了 `/levels/info` 还会多一次 `/info`。即使玩家不看公告，也不开服务器设置，也照样请求。这次请求只用来显示首页顶部两行简介，以及预先备好设置表单。
- 同一文件 389 行原本有注释「No /sonolus/info here: adding the server already asked it」，新代码违反了这条既有约定。添加服务器时（`App/UI/Server/ServerAddPanel.cs` 159 行）已经读过一次 `/info`，但那份结果没有保存。
- 请求失败后，`_session.Info` 和 `_serverInfoLoad` 都回到 null，代码也不会记下「本会话已经请求过」。之后玩家每次从谱面页、结算页或公告页返回，`OnShown` 都会再请求一次 `/info`。服务器一直返回 500 时，玩家每看一张谱面，就多一次失败请求。

**修法：** 二选一。

- 进入服务器时不请求 `/info`。公告条改成一个不带简介的固定入口，玩家点公告或服务器设置时再请求。
- 添加服务器时，把 `/info` 中要用的字段（描述、是否有 posts、configuration）存进 `ServerEntry`，平时就用这份，只在玩家手动刷新时重读。

两种做法都要在会话里记下「请求过」，失败之后不再自动重试，只能由玩家点设置、公告或刷新来重试。

### P1-2 设置没改，点「保存」也会清缓存并重新请求〔G M C〕

位置：`App/UI/Server/SonolusSearchPanel.cs` 中 `Submit`（213 行）、`SonolusBrowsePage.cs` 中 `ApplyConfiguration`（517–543 行）、`Infrastructure/Sonolus/SonolusClient.cs` 中 `Configuration` 的 setter（133–141 行）。

- `changed` 表示表单是否偏离了服务器默认值，不表示和已保存的值不同。`Submit` 每次都会调用回调，`ApplyConfiguration` 也不比较新旧配置。所以按已保存的值原样保存时，下面这些仍然都会发生：
  - setter 清空谱面详情缓存（最多 64 条 `/levels/{name}`）；
  - 清空 `_session.Announcements`；
  - 重读 `/levels/info`；
  - 如果在列表模式，再请求一次列表第一页。
- 即使设置真的改了，也不必在列表背后重读首页。`SetMode(Mode.Home)` 切回首页时本来就会按需加载，作废已读公告也只是为了显示准确。

**修法：**

- `ApplyConfiguration` 和 setter 都先比较键值对，没有变化就直接返回。
- 设置变了时，新值随玩家下一次触发的请求生效：
  - 在首页，重读 `/levels/info`；
  - 在列表模式，只重开列表，同时把首页标成过期，等切回首页时再读；
  - 不清空公告。

### P1-3 打开公告时会自动请求第二个帖子接口〔G M C〕

位置：`Infrastructure/Sonolus/SonolusClient.cs` 中 `GetAnnouncementsAsync`（171–205 行）。

出现下面任何一种情况，都会接着请求 `/posts/list`：

- `/posts/info` 里没有标题正好是 `#ANNOUNCEMENT` 的栏目，但它已经返回了别的 post 栏目；
- `/posts/info` 返回 401、403、404、500、502、504。186 行的 `catch` 只排除了本地拒绝、429 和网络故障。429 和 503 会被主机闸门在本地拦下，不会真的发出去；
- 返回的内容无效、不是 Sonolus 数据，或者超过了大小上限。

结果是，服务器可以稳定地让每次打开公告都花掉两次帖子请求。

**修法：** 每次只请求一个帖子接口。

- `/posts/info` 读到了就用它：有 `#ANNOUNCEMENT` 栏目就用这个栏目，没有就用第一个 post 栏目。
- 结果为空或请求失败，就保留已经读到的简介，显示「公告列表没能读取」，到此结束，不再回退。

Claude 原先建议「只对 404 和 422 回退」，这仍然是两次请求。按硬约束 2，本文采用 G 的严格做法。

### P1-4 服务器设置会被附加到之后所有的 API 请求，可能让它们一直失败〔G M C〕

位置：`SonolusSearchPanel.cs` 中 `BuildQuery`（172–211 行）、`SonolusClient.cs` 中 `GetJsonAsync` 附加配置的部分（471–476 行）、`App/Server/ServerRegistry.cs` 中 `TrySaveConfiguration`。

- 只要有一项偏离默认值，`BuildQuery` 就会把所有受支持的字段，连同保持默认值的字段，一起写进 `servers.json`，并附加到之后每一个 API 请求的 URL 上。
- 默认值和多选项都由服务器提供，上限是 64 个字段、每个字符串 8192 字符、每个多选 256 项。转义后，最坏情况下查询串可以达到 MB 级。
- `/info` 也会附加这份配置。一旦 URL 过长被拒（414，或客户端本地失败），连 `/info` 也读不到，服务器设置就打不开，在页面里没法恢复默认值。配置已经持久化，重启也没用。编辑服务器的时候，只要地址不变，配置也会原样保留。

**修法：**

- 只保存和发送玩家实际改过的字段。
- 对编码后的查询串总长度设上限，例如 2048 字节；超过就拒绝保存，并提示玩家。
- 请求 `/info` 时不附加配置。M 建议这样做，这样服务器设置总能打开。
- 在服务器列表的编辑面板里，加一个本地的「清除服务器设置」入口，不需要发任何请求。

### P1-5 `/info` 一返回就构建设置表单，服务器可以让首页一次生成上万个控件〔G M〕

位置：`SonolusBrowsePage.cs` 中 `ShowServerInfo`（477–487 行）、`SonolusSearchPanel.cs` 中 `Rebuild` 和 `AddRow`（多选项走 `AddChips`，说明文字走 `AddNote`）。

- 即使玩家从没打开过设置，`/info` 一到也会在主线程同步执行 `_settingsPanel.SetSearch` → `Rebuild`。按目前的上限，64 个多选字段、每个 256 项，最多会建出 16,384 个选项按钮，并逐个测量文字。
- `AddNote` 会把每个字段 8192 字符以内的说明原样排版出来，没有高度上限。
- 设置面板没开时，每次 `OnShown` 都会调用 `ShowServerInfo`，所以从谱面页返回一次就要整张表单重建一次。

**修法：**

- 改成第一次打开设置时才构建，配置没变就不重建。
- 给整张表单设一个共用的控件预算，例如选项按钮总数不超过 512 个，超出部分不显示，并提示「服务器提供的选项过多」。
- 说明文字限制显示的行数。

高级搜索表单（`/levels/info` 的 searches）是这个问题已经存在的同类，修的时候用同一份预算。

## P2

### P2-1 刷新时连带重读 `/info`，还会并发重复请求〔G M C〕

位置：`SonolusBrowsePage.cs` 中 `Reload`（355–371 行）、`App/UI/Server/SonolusAnnouncementsPage.cs` 中 `Load(true)`（130–155 行）。

- 首页和搜索结果共用 `Reload`。在列表模式点刷新，也会清空 `_session.Info` 和 `_session.Announcements`，再请求一次 `/info`。
- `Reload` 不会隐藏公告条。`/info` 还没返回时点进公告页，页面看到 `session.Info == null`，就会再并发请求一次 `/info`。
- 公告页的刷新和错误重试都会把 `_session.Info` 置空。刷新还没完成，或者刷新失败后返回首页，首页又会因为 `Info` 为空再补请求一次。

**修法：**

- 刷新只作用于当前页面的内容：列表模式只重开列表；公告页只重读帖子，保留 `Info`。
- `/info` 在会话里只保留一个进行中的请求，后来的调用复用它。可以在 `SonolusSession` 上挂一个 `UniTask` 来实现。
- 刷新时先隐藏公告条。

### P2-2 公告正文请求会重复发送〔G C〕

位置：`SonolusAnnouncementsPage.cs` 中的 `_posts`（36 行），以及 `Select`／`LoadPostAsync`（234–301 行）。

- 正文缓存只存在于单个公告页里。退出再进来，已经读过的正文会重新下载。
- `Select` 会取消正在进行的正文请求，但服务器多半已经收到了。快速按 A→B→A 的顺序点，A 会被请求两次。

**修法：** 把正文结果和进行中的请求都放进 `SonolusSession` 的缓存，限制条数（例如 32 条），用请求时的名字作为键。切换帖子时只切换显示，不取消进行中的请求，让它完成后写入缓存。

### P2-3 正文回显的名字不一致时，结果会被丢弃〔G C〕

位置：`SonolusClient.cs` 中 `GetPostAsync`（207–216 行）。

响应里的 `item.name` 和请求的名字不一致时，代码会丢掉已经读到的正文，然后抛错。错误页给了重试按钮，但每次重试都会得到同样的结果，用户可以无限重发这个请求。

**修法：** 删掉名字比较。标题沿用列表里选中的那一条，缓存键用请求时的名字，只检查响应的结构，确认 `item` 和 `description` 是可读的。

### P2-4 帖子名可以把正文请求引到别的路由〔G M〕

位置：`SonolusClient.cs` 中 `GetPostAsync` 和 `Escape`（752–760 行）。

帖子名是服务器给的。`Uri.EscapeDataString` 会把 `.` 和 `..` 原样保留，`/sonolus/posts/..` 规范化之后变成 `/sonolus/`。名字也可能正好是 `info` 或 `list`，跟帖子的其他路由撞在一起。等响应回来再检查名字，已经拦不住这次请求了。

**修法：** 发请求之前就拒绝 `.`、`..`、`info`、`list` 这几个名字。在 `SonolusPost.From` 里过滤掉，这些帖子就不会出现在列表里。

### P2-5 外链确认面板可能截掉主机名，打开的也是未经规范化的原始字符串〔G M〕

位置：`App/UI/Server/SonolusLinkPanel.cs`（37–44 行、89 行）、`Infrastructure/Sonolus/SonolusPosts.cs` 中 `LinksIn`、`SonolusModels.cs` 中 `IsStripped`（817 行）。

- 地址的显示区域固定高 112，超出部分用省略号截断，但「在浏览器打开」会把完整的原始字符串交给 `Application.OpenURL`。很长的地址在确认时可能会遮住真正的注册域名。
- 打开的是正则匹配出的原文，而不是 `uri.AbsoluteUri`。.NET 的 `Uri` 和系统浏览器对 `\` 这类字符的解析可能不一样。
- `IsStripped` 用的是 `char.IsControl`，过滤不掉 U+202A–U+202E、U+2066–U+2069 这类双向控制字符（它们属于 Cf 类，不是控制字符）。服务器可以借此在链接或标题里伪装域名。

**修法：**

- 确认面板单独用一行，显示从 `Uri` 解析出的主机名，完整地址可以滚动查看。
- 打开时用 `uri.AbsoluteUri`。
- 链接长度超过 2048 就不列出来。
- 去掉服务器文本里的双向控制字符。

整个确认过程不需要发任何请求。

### P2-6 等待 `/info` 时离开页面，设置面板会弹在别的页面上〔M〕

位置：`SonolusBrowsePage.cs` 中 `OnHidden`、`LoadServerInfoAsync`（454–475 行）、`OpenServerSettings`（490 行）。

玩家点了「服务器设置」，`/info` 还没到时就进了谱面页或公告页。`OnHidden` 既不取消 `_serverInfoLoad`，也不清除 `_openSettingsOnInfo`。等 `/info` 返回，设置面板就会弹在当前页面上面。

**修法：** 在 `OnHidden` 里把 `_openSettingsOnInfo` 设为 false。弹出之前检查 `_shown`。

### P2-7 公告相关的解析没有扫描上限〔M〕

位置：`SonolusModels.cs` 中 `SonolusServerInfo.From` 遍历 `buttons`、`SonolusPosts.cs` 中 `AnnouncementSection` 遍历 `sections`，以及 `SonolusPost.ListFrom`。

这些循环只按有效结果计数，没有限制扫描的原始元素个数。一份 2 MiB 的响应可以塞进十几万个无效或重名的对象，让解析逐个读字段、清洗字符串。

**修法：**

- `buttons` 最多扫描 64 个，`sections` 最多扫描 `SonolusLimits.SECTIONS` 个。
- `ListFrom` 最多扫描 `limit * 4` 个原始元素。
- `buttons` 里同时找到 level 和 post 之后就停止扫描。

## P3

| 编号 | 来源 | 位置 | 问题 | 修法 |
| --- | --- | --- | --- | --- |
| P3-1 | G | `SonolusClient.cs` 的 `SendAsync`（`MAX_REDIRECTS = 5`） | 公告接口沿用通用的重定向策略，一次读取最多会发 6 个 GET；同一个地址来回循环时，会一直跳到上限 | 这套策略 v1.1.4 之前就作用于所有 API。两种处理任选：新接口遇到重定向就结束；或者把所有 API 的重定向上限统一收紧。全局收紧要单独决定 |
| P3-2 | M | 公告页的刷新按钮 | 连续点击会取消请求再重发。主机闸门会限流，但被取消的请求服务器多半已经收到 | 刷新时如果已有进行中的请求，就忽略这次点击 |
| P3-3 | M | `SonolusLinkPanel`／`LinksIn` | 允许打开明文 `http://` 链接 | 确认面板对 http 链接加一句提示；或者只列出 https 链接 |
| P3-4 | M | `SonolusAnnouncementsPage.cs` 163、174、282、293 行 | 任务结束时 `CancellationTokenSource` 只置为 null，没有调用 `Dispose` | 先 `Dispose` 再置 null |
| P3-5 | M | `SonolusNoticeBar.cs` 中 `TextOf`（94 行） | 为了取前两行，把最长 8192 字符的整段文字 `Split` 开 | 逐行扫描，取够两行就停 |
| P3-6 | C | `SonolusBrowsePage.cs` 中 `ShowServerInfo` | 设置面板没开时，每次 `OnShown` 都会重建表单 | 随 P1-5 一起修：配置没变就不重建 |

## 不采纳

- **`bd71265d` 中谱面检查的异常没被包装〔M〕：** `ReadDownloadedChartAsync` 遇到非 IO、非 JSON 的异常，会原样向外抛出。这个行为在 `coconut-next-sekai` 引擎名下早就存在，这次只是多认了一个引擎名。外层的 `SonolusException.MessageOf` 会把它显示成错误提示，不会让页面卡住，也不会多发请求。

## 核实记录

下面是合并时对照代码核实过的说法，其余条目在三份审查里互相印证。

- 多选字段用 `AddChips` 一项一个按钮（`SonolusSearchPanel.cs` 315–328 行），所以 16,384 个控件这个数字成立。
- `IsStripped` 等于 `char.IsControl(c) && c != '\n' && c != '\t'`，不会去掉 Cf 类字符。
- `Escape` 就是 `Uri.EscapeDataString`，不会转义 `.`。
- 主机闸门只在收到 429 或 503 后暂停这个主机（`SonolusClient.cs` 659–661 行），所以 P1-3 里 500、502、504 会真正发出第二个请求。
- 添加服务器时的 `/info` 是 v1.1.4 之前就有的请求，读完之后没有保存。

## 修复批次

| 批次 | 条目 | 要跑的测试 |
| --- | --- | --- |
| 1：请求 | P1-1、P1-2、P1-3、P2-1、P2-2、P2-3、P3-2 | PlayMode 的 `SonolusBrowseTests`、`SonolusAnnouncementsTests`；EditMode 的 `SonolusProtocolTests`、`SonolusLevelDetailsCacheTests` |
| 2：不可信输入 | P1-4、P1-5、P2-4、P2-5、P2-6、P2-7、P3-1、P3-3、P3-6 | 同上，加上 `ServerSupportHintsTests` |
| 3：清理 | P3-4、P3-5 | `SonolusAnnouncementsTests` |

每个请求类的修法都要补一条用例，断言请求次数。可以参照 `SonolusBrowseTests` 里计数的写法，逐一覆盖：

- 进入服务器；
- 从谱面页返回；
- `/info` 失败后返回首页；
- 原样保存设置；
- 打开公告；
- 在帖子之间来回切换。

## 修复记录（2026-12-09）

18 项全部按本文修了，代码、测试和文档在同一批改动里，还没提交。跑过的测试：EditMode `OpenSekai.Tests.EditMode.Sonolus` 180 项通过（另有 2 项联网用例跳过），PlayMode `OpenSekai.Tests.PlayMode.Sonolus` 23 项、`ServerEditPanelTests` 4 项通过；`verify-coding-standards.ps1`、`verify-structure.ps1` 无报错。没有在真机上看过，也没有跑截图。

| 编号 | 做法 | 和上文修法的出入 |
| --- | --- | --- |
| P1-1 | 采用第二种，并且更严：添加服务器时读到的 `/info` 整理成卡片（`SonolusServerInfo.CardOf`），存进 `ServerEntry.Card`，公告横条、公告页、服务器设置都用它。平时一律不读 `/info`，玩家手动刷新也不读。旧版本存下的服务器第一次打开时读一次，发出前先记 `cardRequested`，成败都只读这一次；只有卡片缺失时，点公告或服务器设置才再读 | 上文写的是「只在玩家手动刷新时重读」，现在刷新也不读，卡片不会更新，要更新就删掉服务器重新添加。卡片里的 `configuration` 超过 64 KiB 字符就不存 |
| P1-2 | 保存的值和正在用的相同就直接返回；变了时首页只重读首页，列表只重开列表，首页标记过期，切回时再读；不清公告 | 无 |
| P1-3 | 只请求 `posts/info`：有 `#ANNOUNCEMENT` 用它，没有用第一个帖子栏目，失败或为空就结束。只有 404 和 422（服务器没有这一页）例外：这一次改请求 `posts/list` 第一页，并在 P1-1 存下的卡片上记 `postsFrom: list`，以后直接请求 `posts/list` | 采用了 Claude 原先「只对 404 和 422 回退」的建议，但每个服务器只多发一次：没有这一页的服务器（UntitledCharts 回 422）第一次打开公告页发两个请求，之后每次一个。列表也读不到时同样记下，不再试 `posts/info`；换地址时随卡片清掉 |
| P1-4 | 只保存、只发送改过的字段；转义后超过 2048 字符拒绝保存，旧的超长设置在打开服务器时不发；`/info` 不带设置；编辑卡上加「清除服务器设置」 | 无 |
| P1-5 | 设置表单第一次打开时才构建，再开只填值；整张表单最多 512 个多选按钮，说明最多 4 行、400 字 | 高级搜索表单共用这份预算，但仍在 `levels/info` 到达时构建，没有改成打开时才建 |
| P2-1 | 刷新只读当前页面的内容；`/info` 在会话里只保留一个进行中的请求，后来的调用等它 | 没有做「刷新时先隐藏公告条」：刷新已经不碰 `/info`，用不上 |
| P2-2 | 正文和进行中的请求都放进 `SonolusSession`（最多 32 条），切换帖子只停止等待，请求照样完成进缓存 | 无 |
| P2-3 | 删掉名字比较，只看应答里 `item` 是不是对象；标题用列表里的 | 无 |
| P2-4 | `SonolusPost.From` 丢掉 `.`、`..`、`info`、`list`；`Escape` 拒绝 `.` 和 `..` | `Escape` 的拒绝对关卡 `name`（服务器给的标识，不是显示的歌曲名 `title`）和排行榜名同样生效，等于顺手修了关卡详情、社区和排行榜路由的同类问题 |
| P2-5 | 链接按 `Uri.AbsoluteUri` 列出和打开，超过 2048 字符不列；链接卡单独一行显示 `IdnHost`；解析时去掉改变文字方向的字符 | 完整地址仍是截断显示，没有做成可以滚动 |
| P2-6 | `OnHidden` 清掉等待标记并停止等待，弹出前检查 `_shown` | 无 |
| P2-7 | `buttons` 最多看 64 个，两个都找到就停；`sections` 最多看 16 个；`ListFrom` 最多看 `limit * 4` 个 | 无 |
| P3-1 | 帖子的两个接口遇到重定向就报错 | 另外给所有请求加了一条：重定向回到这条链上已经请求过的地址时立刻停止。只拦循环，不影响正常的重定向 |
| P3-2 | 首页、列表、公告页的刷新在读取中再点都不发 | 无 |
| P3-3 | 链接卡对 http 链接注明「未加密」 | 无 |
| P3-4 | 公告页的 `CancellationTokenSource` 结束时先 `Dispose` 再置空 | 无 |
| P3-5 | `TextOf` 逐行扫描，取够两行就停 | 无 |
| P3-6 | 随 P1-5 修 | 无 |

实现时发现一个坑：UniTask 的 `Preserve()` 只在任务完成后缓存结果，进行中仍然只能有一个等待者，两个调用同时等同一个读取会抛「Already continuation registered」。所以会话里的共享读取改用 `UniTaskCompletionSource`。失败作为值放进结果里，不直接抛出，避免没人等待时出现未观察到的异常。
