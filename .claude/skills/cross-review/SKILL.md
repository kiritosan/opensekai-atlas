---
name: cross-review
description: 双团队交叉代码审查。主审（当前的 Claude Code）单线程独立审，DeepSeek 集群（codex -p deepseek）并行独立审，再轮流复核对方的结论直到没有分歧，最后在 docs/plans/ 下产出 review-1 到 review-final；用户定下修改方向后，由主会话修复，再让集群复核修改，直到全部通过。用户要求双团队审查、交叉复核、DeepSeek 集群审查，或要对一个版本区间、一个子系统做完整审查时使用；按已有的最终报告修复、核查修改也用它。只看一个小 diff 或单个 PR 时不用。
---

正文和 Codex 共用一份。读 `.agents/skills/cross-review/SKILL.md`（相对仓库根目录）并照做，其中的相对链接以那个目录为准。

主会话一定要亲自审查、修复和复核，不要用子代理；只有输出量大的机械活可以交给 `digest` 子代理。
