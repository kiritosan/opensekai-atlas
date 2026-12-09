# OpenSekai Atlas 代码审查复核（review-6）

本报告是对 [review-5](./review-5.md) 五条裁定的最终答复。两条按对方的证据改判，三条确认一致；没有留下新的分歧。

## 结果

| 条目 | review-4 我方 | review-5 对方 | 最终 |
| --- | --- | --- | --- |
| M2 P2-3 · 练习区间二次裁剪 | P3（零分不可达） | P2（剪辑无法开始并反复重开） | **P2**（后果改写） |
| M1 P3-7 · 索引 0 同时作哨兵 | 撤回 | 撤回 | **撤回** |
| M5 P3-2 · 旧内置浏览残留 | P3（依据更正） | P3（接受更正） | **P3** |
| M6 P2-2 · 日志写盘故障 | P2 | P1 | **P1** |
| M8 P3-7 · iOS 音频诊断 | P3（静音作废） | P3（静音转真机项） | **P3** |

### M2 P2-3：接受 P2，但后果改成“剪辑无法开始并反复重开”

- 上一轮我们以“零分入档不可达”降为 P3，这条**继续有效**：`RecordResult=true` 的唯一生产入口是 `LibraryModes.FullSong()`，空交集到不了入档分支（`NextSekaiLiveController.cs:1059-1077`）。
- 对方给出的入口经复核**可达**：`ClipsScreen.cs:582,679-686` 按歌曲全长校验剪辑 → `:593-601` 生成 Clip 计划 → `PlayService.cs:175-179,386-398` 预检上界取 `audioDuration`（100 s）→ 进场后 `NextSekaiLiveController.cs:425-443` 用可听结束 80 s 算上界 81 s → `NextSekaiLiveController.Practice.cs:44-45` 裁到 81 s → `PracticePlayback.cs:94-101` 立即 `Completed`。
- “逐次重开”**成立且没有 UI 出口**：`Retry()` 只排除 Loading/Outro/Finished（`:945`），`StartRun` 重算同一范围（`:296-315`）；Completed 状态下 `TogglePause`（`PracticePlayback.cs:165-168`）、`PausePractice`（`Practice.cs:67-69`）、Intro 返回键（`:89-91`）、`Pause()` phase 守卫（`:904`）全部提前返回，`ClipPassOverlay` 没有暂停/退出控件（`:26-54`）。开“跳过资讯页”时退化为约两帧一次的 `StartRun` 循环。
- 为什么不升 P1：同样的循环在原生 `SoloLiveController.cs:269-279,574-610` 也存在，不是 Next SEKAI 新引入的回归；根因是“剪辑上界用音频全长、live 上界用可听结束 +1”的边界语义。按 P2 记，后果按上面改写。

### M6 P2-2：接受 P1

- 链条逐环成立：判定日志默认开启（`LiveTrace.cs:59,207-208,291`，不看 test mode）→ 局内开轮次（`SoloLiveController.cs:84,585`）→ `AutoFlush` 写入器（`:336`）→ 写入/关闭全部裸调用（`:232,255,381-382,394,416`）。
- `ResultPublication.cs:80` 先 `ClaimPublication()` 再回调（类注释 `:48-50` 写明 marked before any callback，只有 `ResetNote`/重试才清）；`Head/ExpiredHead` 与默认 shape 是 Judgment 在 Score 之前（`:103-116`）；`JudgmentScheduler.cs:617-626` 先写日志后 `UpdateNoteResult`，累加器只在 Score 回调里前进（`ScoreLogic.cs:246,258`）——该判定点永不补发、分数槽位永久丢失，本局满分不再等于 1,000,000。
- 异常路径没有兜底：`BaseController.cs:16-19` 的 `LateUpdate → OnUpdate()` 无 try/catch，`LiveLogic.cs:234` 是表达式体，`JudgmentScheduler` 全链路无捕获。
- 需收窄：`PublishShape.InteriorPoint`（`ResultPublication.cs:95-99`）先 Score/Combo 后 Judgment，这种 shape 只跳过判定统计、不跳过计分；长条头/尾键属于前两类，影响面仍大。
- 定级理由：诊断是旁路，不得影响判定与计分；项目既有约定也是诊断吞掉 IO 失败（`LocalLogs.cs:244-254`），此处属漏做。

### 三条一致项

- **M1 P3-7 撤回**：对方撤回了“合法链接指向实体 0”的可能，并补了八个上游导出的扫描（6,464 个命名引用，实体 0 全是 `Initialization`）；同时指出节点 28980 的证据只覆盖 `next`，`attachHead` 走 `is_attached` 分支——这一点我们接受。
- **M5 P3-2 保留 P3**：对方接受“`ServerListPage` 没有旧域名判断”的更正，并给出真实位置 `ServerListPage.cs:224-228`（按平台选提示文案，且因 `IsAvailable` 恒真而不可达）。落地的清理项仍是 `ServerScreen.cs:16-18` 的过时注释与 `SongPackageSource.cs:51-63` 的 revision 孤儿 API。
- **M8 P3-7 保留 P3**：静音键从缺陷列表移除，转真机验收项；保留 `AudioOutputTuning.cs:155-162` 把查询失败（0）回退成 48000 后同时用于日志与 `AudioOutputPlan.Choose` 的混报问题。

## 最终分级

**P1 2 条、P2 16 条、P3 67 条**（review-2 原为 1 / 26 / 63）。

- P1：review-1 的零血继承；M6 P2-2 升上来的日志写盘故障（判定/计分被诊断拖垮）。
- P2：M1 两条、M2 两条、M3 两条（RuntimeOnly 回退、真机回放用例被删）、M4 一条、M5 四条、M6 一条（日志分配与 IO 退化）、M7 一条（校准窗）、M8 两条（iOS 驻留、跨平台 AssetBundle）、M2 P2-3（本次恢复）。
- P3：其余 67 条，含本轮从 P2 降下来的 7 条与从 P3 撤回后剩余的改写项。

## 仍然只能等真机或产品口径的部分

- 真机：iOS 音频会话类别与静音键、iOS 落盘目录的备份行为、Android 存储故障下的日志表现、跨平台连续出包、WebKit 的取消/超时行为。
- 产品口径：剪辑练习“反复重开只能杀进程”是否还接受（我们按 P2 记，理由是原生同构）；日志写盘失败是否要求保住分数（已按 P1 处理）。
