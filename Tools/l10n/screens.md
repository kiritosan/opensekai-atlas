# 代码位置与画面

<!-- Tools/l10n-translate.ps1 按条目的 `#:` 文件路径（相对 Assets/Game/Runtime）在这张表里找最长的前缀，把「画面」一列交给模型。准备批次时，找不到匹配的文件会列出来：补一行再重新准备。只改表格的行。 -->

| 路径前缀 | 画面 |
| --- | --- |
| OpenSekai/App/UI/Home/HomeAboutPanel | 首页的「关于」弹卡：版本、许可、致谢、链接 |
| OpenSekai/App/UI/Home/HomeSplash | 开屏动画（启动时短暂显示的字标和提示） |
| OpenSekai/App/UI/Home/HomeMultiplayerCard | 首页「更多」页的多人模式主卡（尚未推出，显示「即将推出」） |
| OpenSekai/App/UI/Home/HomePlayerCards | 首页「个人」页的卡片：个人信息、成就、商店等入口 |
| OpenSekai/App/UI/Home/ | 首页：三页大卡片（「更多」「游玩」「个人」），每张卡有英文眉题、大标题、一句说明和底部状态 |
| OpenSekai/App/UI/LibrarySettings | 设置页：左侧分类，右侧设置项（标签、说明、开关、滑块、下拉框） |
| OpenSekai/App/UI/LibrarySettingRows | 设置页的设置项行（标签、说明、数值） |
| OpenSekai/App/UI/TimingPreview | 设置页里的判定延迟与音频延迟调整面板，带可点击的演示轨道 |
| OpenSekai/App/UI/LivePausePanel | 打歌中的暂停面板（继续、重试、退出） |
| OpenSekai/App/UI/Practice | 曲库的练习设置（倍速、区间） |
| OpenSekai/App/UI/LibraryRankRulesPanel | 曲库里说明 Ranked 规则和积分计算的长文面板 |
| OpenSekai/App/UI/LibraryModes | 曲库的「游玩模式」面板（手动、自动、练习、无变速、死亡、完美等） |
| OpenSekai/App/UI/LibraryImport | 曲库导入曲包的流程与提示 |
| OpenSekai/App/UI/LocalLog | 设置页里的本地日志查看与导出 |
| OpenSekai/App/UI/ClipboardPrompt | 切回游戏时检测到剪贴板里有段位或链接，询问是否导入的弹卡 |
| OpenSekai/App/UI/UiToast | 屏幕上方短暂出现的提示条 |
| OpenSekai/App/UI/LibraryModal | 通用弹卡（标题、正文、确认与取消） |
| OpenSekai/App/UI/ServerChartDownloads | 从服务器下载谱面的进度与结果提示 |
| OpenSekai/App/UI/ | 曲库：左侧谱面列表或网格，右侧详情（封面、曲目信息、最佳成绩、操作行），顶部排序、分组、搜索 |
| OpenSekai/App/UI/Server/Sonolus | 服务器页里一个 Sonolus 服务器的内容：推荐栏目、全部谱面、搜索、谱面详情（试听、评论、排行榜、下载、临时游玩） |
| OpenSekai/App/UI/Server/ServerAdd | 添加服务器的弹卡（输入地址、校验） |
| OpenSekai/App/UI/Server/ | 服务器页：已添加服务器的卡片列表 |
| OpenSekai/App/UI/Packs/MaterialSlotCatalog | 资源包的类别名单（音符皮肤、打击特效、判定文字、轨道、HUD、音效、背景等），带英文眉题 |
| OpenSekai/App/UI/Packs/ | 资源包页：方案卡、已安装资源包列表、类别页、详情页、右侧实时演示、导入 |
| OpenSekai/App/UI/Profile/ | 个人信息页：资料卡（头像、昵称、Ranking Score、个人评级、奖牌）、Best 30、游玩历史、编辑资料、档案备份的导出导入与合并 |
| OpenSekai/App/UI/Medals/ | 奖牌：选择佩戴、奖牌说明 |
| OpenSekai/App/UI/Achievements/AchievementSeriesCopy | 成就系列的名称与说明（多级成就，如「全连达人 · 1」到「· 6」） |
| OpenSekai/App/UI/Achievements/ | 成就页：进度环、统计、成就列表、解锁动画、顶部提示卡 |
| OpenSekai/App/UI/Dan/ | 段位页：段位列表、详情、编辑、粘贴导入、准备、曲间休息、结果、段位牌认定演出 |
| OpenSekai/App/UI/Clips/ | 剪辑页：我的剪辑列表、编辑卡（谱面、起止时间、练习序列、模板）、开始练习 |
| OpenSekai/App/UI/Result/ | 结算页：奖项大字、成绩评级、分数、判定分布、本局积分与 Ranking Score 卡、延迟统计页 |
| OpenSekai/App/UI/Shop/ | 商店：钱包卡、分类标签、商品格、兑换卡、兑换记录 |
| OpenSekai/App/UI/Themes/ | 主题名称与说明（商店里出售的界面配色） |
| OpenSekai/App/Library/Storage/AchievementGoals | 成就的名称和达成条件（成就页列表与解锁提示里显示） |
| OpenSekai/App/Library/Storage/ | 曲库、档案、成绩的存取；文案多是导入导出时的提示和错误 |
| OpenSekai/App/Library/ | 曲库的数据与操作；文案多是排序、分组名称和操作结果提示 |
| OpenSekai/App/Playback/Dan | 段位的规则与条件说明（生命值、通过条件） |
| OpenSekai/App/Playback/ | 开局流程：加载步骤、开局失败的原因 |
| OpenSekai/App/Server/ | 服务器的数据与请求；文案多是连接、下载失败的提示 |
| OpenSekai/App/Bootstrap/ | 启动流程的提示 |
| OpenSekai/App/Diagnostics/ | 诊断与日志面板 |
| OpenSekai/Infrastructure/Sonolus/ | Sonolus 服务器协议：标准常量文本（服务器界面上的按钮、筛选项名称）、连接与解析错误 |
| OpenSekai/Infrastructure/Packages/ | 曲包与资源包的安装、导入；文案多是导入失败的原因 |
| OpenSekai/Infrastructure/Charts/ | 谱面转换；文案多是谱面无法读取的原因 |
| OpenSekai/Live/Conversion/ | 开局前把谱面转换成局内音符；文案是谱面无法游玩的原因，显示在开局失败的提示里 |
| OpenSekai.Core/Packaging/ | 资源包格式校验的错误信息（导入资源包失败时显示给玩家） |
| OpenSekai.Core/ | 谱面与曲包的解析、计分、设置；文案多是读取失败的原因 |
| OpenSekai.Game/Data/WordingManager | 打歌中的暂停框、通用对话框和页头的按钮与提示 |
| OpenSekai.Game/Live/ | 打歌画面（局内 HUD、判定文字） |
| OpenSekai.Game/ | 引擎层：加载页、通用对话框 |
| OpenSekai.NextSekai/ | Next SEKAI 引擎的打歌画面与结算衔接 |
