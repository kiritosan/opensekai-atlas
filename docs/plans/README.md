# 开发计划

这里收录仍有待实施或验证工作的计划。计划中的状态和提交基线按各文档记录时间理解，开始工作前应对照当前代码核实。

- [个人信息、成绩与段位方案](player-profile-and-results.md) 列出 Claude 前端与 Codex 后端的分工、数据接口和联调验收，涵盖独立结算、Best 30、多曲段位、成就与档案迁移。
- [打歌材质包后端实施方案（ZIP v1）](material-pack-backend.md)：普通媒体与声明式演出的包格式、九类素材组合、会话接口和分期验收。
- [NextRUSH+ 完整谱面支持计划](next-rush-support-plan.md)：原生谱面兼容范围及分阶段验收。
- [Next SEKAI 引擎计划](next-sekai-stage-engine.md)：为带动态舞台的 Next SEKAI 系谱面单独做一套打歌引擎，含上游模型、架构、分阶段和已定决策。
- [装饰条判定向 NextRUSH+ 对齐计划](decoration-bar-judgement-alignment.md)：装饰条下划键末端、中间点区间判定、装饰条上的可判点，含上游依据、差距、分期与测试。
- [Android 延迟优化计划](android-latency-optimization-plan.md)：触控、音频与画面反馈的后续分析和验证。
- [游戏内背景重做计划](live-backgrounds.md)：默认静态背景、封面框和商店动态背景的方案、几何数据和进度。
- [「玩法与找谱」统一规划](atlas-modes-roadmap.md)：远征、幽灵、按手法找谱和打歌足迹四个标签页的数据来源、现状和后续候选功能。
- [多语言支持计划](localization.md)：英语、日语完整支持，另有 10 种语言机器翻译、不保证排版；gettext 式 PO 方案、字体与排版兜底、英文点缀改成副标题，含分期与 CI 门禁。
- [多人模式计划](multiplayer-modes.md)：好友房间、AI 对战和大赛模式的方案与顺序，正式版发布后再做。
- [AI 对战出分模型](ai-opponent-model.md)：逐判定点采样时间偏差，叠加每局性格、手指池、局部难度和失误后波动，开局前生成对手时间轴；段位对战只用等级区间内的 Ranked 谱面，不足 10 张不能开始；含分期与参考项目。
- [代码审查报告（2026-12-06）](review-2026-12-06/review-1.md)：`v1.0.0` 之后 118 个提交的复审，1 项 P1、5 项 P2，重点是段位零血继承。
- [代码审查最终报告（2026-12-02）](code-review-2026-12-02-final.md)：两支团队各 24 名审查员、三轮交叉复核后的合并结论，139 条问题与修复顺序；过程文档在 [archive-review-2026-12-02/](archive-review-2026-12-02/README.md)。
- [代码审查最终报告（2026-11-20）](code-review-2026-11-20-final.md)：第一轮审查的结论与仍开放的 P2 项、专项测量。
- [代码审查报告（2026-12-07，Sonolus 服务器）](sonolus-review-2026-12-07/review-1.md)：只审游戏访问 Sonolus 服务器的部分，5 个模块并行、去重后 2 项 P1、17 项 P2、23 项 P3，重点是重复请求与不可信应答。
- [Sonolus 审查终裁（2026-12-07）](sonolus-review-2026-12-07/review-3.md)：对 review-1 的 42 条与 review-2 的逐条复核做裁定，最终 1 项 P1、14 项 P2、23 项 P3，另有 3 条只记录、2 条撤销。
- [Sonolus 审查结案（2026-12-07）](sonolus-review-2026-12-07/review-5.md)：裁定 review-4 对终裁的复核，更正两边的 17 处事实与归属，级别不变并固定修复顺序；四轮文档到此收口。
- [Sonolus 审查最终修复方案（2026-12-07）](sonolus-review-2026-12-07/review-final.md)：汇总 review-1 到 review-5，按六个批次给出每条的位置、修法、注意事项和要跑的测试，是改代码时的依据。
- [Sonolus 审查实现核查（2026-12-07）](sonolus-review-2026-12-07/review-check.md)：逐条核对方案落地情况，38 条全部实现、无 P1/P2 回归；列出 4 条发布前修、10 条跟修、6 处测试缺口与 1 项真机风险，并记录这些问题的处理结果、复核确认与对确认的处理。
- [Sonolus 审查合并报告（2026-12-09，v1.1.4 之后）](sonolus-review-2026-12-09/review-1.md)：合并 GPT、Gemini、Claude 三份对 `v1.1.4..e494898c` 的审查，5 项 P1、7 项 P2、6 项 P3，集中在公告与服务器设置带来的自动补请求和不可信配置。

代码审查（2026-12-02）的修复汇报与复核已结案，过程文档在 [archive-review-2026-12-02/](archive-review-2026-12-02/README.md)。成就判定口径已移到[参考 · 成就规则](../reference/achievement-rules.md)。已完成或已被后续工作取代的计划见[历史归档](../archive/README.md)。
