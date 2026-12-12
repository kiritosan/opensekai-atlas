# 参与 Open Sekai Atlas

感谢你愿意帮忙！这份说明介绍怎么提 issue、怎么申请收录 Ranked 谱面和段位特殊奖牌，以及提交代码前要知道的事。

## 提 issue

在仓库的 Issues 页点「New issue」，按要做的事选一个模板。所有 issue 都要用模板提交。

| 模板 | 用来做什么 |
| --- | --- |
| 问题反馈 | 崩溃、判定异常、谱面显示错误、界面出错等。请写清版本、设备和复现步骤，最好附上[日志](docs/operations/android-logs.md) |
| 功能建议 | 新功能或改进 |
| 申请 Ranked | 把一张 Sonolus 谱面收录为 Ranked，见[下文](#申请-ranked) |
| 段位特殊奖牌 | 为一个段位申请专属的段位牌，见[下文](#段位特殊奖牌) |

提交前请先搜索一下，避免重复。维护者会按模块加上分类标签：`judging`（判定与延迟）、`chart-compat`（谱面兼容）、`packs`（资源包）、`dan`（段位）、`performance`（性能）、`ui`（游戏界面）。怎么导入谱面、调整延迟这类使用问题，先看[开发与使用文档](docs/README.md)。

## 等待反馈的 issue

有些问题维护者没法自己验证（特定机型、系统版本、第三方服务器），或者信息不足无法处理。这类 issue 不会一直挂着，由 `issue-timeouts` 工作流按等待标签计时，天数从标签最后一次加上算起：

| 标签 | 含义 | 第 7 天 | 第 14 天 | 第 21 天 |
| --- | --- | --- | --- | --- |
| `awaiting-verification` | 已尝试修复，等反馈者验证 | 提醒 | 预告将关闭 | 关闭（Completed），加 `unverified` |
| `needs-info` | 信息不足，没法开始修 | 提醒 | 关闭（Not planned），加 `insufficient-information` | — |

- **超时关闭不是确认修复。** `unverified` 表示修复没有得到验证；确认过的 issue 由维护者加 `verified` 后关闭。`cannot-reproduce` 之类的结论照常手动标。
- 反馈者在 issue 下回复，等待标签会摘掉，issue 回到待处理。已被超时关闭的 issue，反馈者回复后会自动重新打开。申请类 issue（`rank-request`、`dan-plate`）的 `needs-info` 由机器人维护，请直接编辑正文补充。
- 数据丢失、安全漏洞、严重崩溃这类高优先级问题加 `no-auto-close`，不参与计时。
- 维护者：修好后回复反馈者的同时加上 `awaiting-verification`。在 Actions 页手动运行 `issue-timeouts` 并勾选 dry run，可以只看它会做什么。
- 看板的状态列（Triage、In Review 等）不由这个工作流改动；用 Projects 自带的 Auto-add 和 Item closed / reopened 自动化就能和标签、开关状态对上。

## 申请 Ranked

Ranked 谱面的成绩可以计入 Best 30 和 Ranking Score。下面这些谱面已经**自动**是 Ranked，不需要申请：

- sonolus.sbuga.com 和 sonolus.sekai.best 上的全部谱面
- opensekai.com 标为「上架」的谱面
- UntitledCharts 评为 Staff Pick 或 Spotlight 的谱面

其他 Sonolus 服务器上的谱面，可以通过 issue 申请收录。

### 流程

1. **提交申请。** 用「申请 Ranked」模板，填谱面链接和推荐理由。
2. **自动检查。** 机器人会从服务器读取谱面的标题、等级和谱面文件哈希，回复在 issue 下面。信息不全或链接有误时会加上 `needs-info` 标签，编辑 issue 修正后机器人会重新检查。
3. **审核。** 维护者打一打这张谱，确认质量和等级合理后，加上 `approved` 标签。
4. **自动开 PR。** 机器人把第 2 步检查到的那一版（不重新读取 issue 和服务器）加进收录名单 `Assets/Game/Resources/Ranked/community-ranked.json`，提交到 `ranked/pending` 分支，并维护一个向 `dev` 的 PR，合并前获批的申请都汇总在这个 PR 里。检查之后 issue 又被改过时，机器人拒绝收录，需要重新检查和审核；申请内容改过的条目会在 PR 里注明。维护者合并后，谱面随**下一个版本**成为 Ranked。

### 收录的范围

- 收录只对申请时的那份谱面有效：名单记下了谱面文件哈希和等级。发布方替换谱面或改动等级后，这张谱面会变回 Unranked，需要重新申请。
- 玩家本地的曲包还要和发布版本一致（和其他 Ranked 谱面的规则相同），改动过的谱面不算。
- 名单随游戏版本发布，不会在运行时联网更新。

## 段位特殊奖牌

一个段位获批后，会得到一枚专门绘制的段位牌。这个段位的段位牌在所有地方都显示为特殊样式：段位页、分享、准备、曲间休息、结算、个人页和选择奖牌。和普通段位牌一样，通过之前段位页上的牌是灰的，通过后才能佩戴。

特殊段位牌认的是段位内容，也就是曲间休息页和结算页上显示的 6 位**识别码**。曲目、倍速、规则或牌面改动后会变成另一个段位，原来的特殊样式不会跟过去。所以请先把段位定稿再申请。

### 流程

1. **提交申请。** 用「段位特殊奖牌」模板，贴上段位的分享文本（段位页点「分享」复制）、识别码、段位介绍和奖牌构想。
2. **自动检查。** 机器人检查分享文本格式和识别码格式。有问题时加上 `needs-info` 标签。
3. **审核。** 维护者确认段位定位合适后，加上 `approved` 标签。机器人会回复一行要加进代码的登记内容。
4. **绘制。** 每枚特殊段位牌都要手工绘制，见下面「维护者：绘制特殊段位牌」。完成后随**下一个版本**生效。

### 维护者：绘制特殊段位牌

1. 新建 `Assets/Game/Runtime/OpenSekai/App/UI/Medals/SpecialPlateArt.Dan{Name}.cs`，在 `SpecialPlateArt` 里写一个 `internal sealed class {Name}DanArt : SpecialPlateArt`。画法和成就特殊奖牌相同，参考同目录下的其他 `SpecialPlateArt.*.cs` 和[奖牌美术说明](docs/reference/medal-art-brief.md)。它是一个只有一级的系列，动效（`GroundMotion`、`FrameMotion`）会播放。
2. 把机器人回复的那一行加进 `DanSpecialPlates.cs` 的 `_granted`，把 `NAME` 换成奖牌名（大写字母和数字）。
3. 跑 `DanSpecialPlatesTests`：它会核对分享文本和识别码是否对应、奖牌名是否重复、图案是否存在。
4. 合并后在 issue 里回复，并在发版后关闭 issue。

## 提交代码

- 开发在 `dev` 分支进行，`main` 只放发布版本。PR 请提到 `dev`。
- 用 Unity 6000.7.0f1 打开项目，见[环境与运行](docs/getting-started/build-and-run.md)。
- 提交前跑和改动相关的测试，见[测试说明](docs/operations/testing.md)。
- 代码规范见[编码规范](docs/coding-standards/README.md)。改了行为的地方，记得同步更新 `docs/` 里对应的文档。
