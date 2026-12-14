# 翻译工作流

> 目的：说明界面文案怎么用多个模型翻译、审查和写回，模型为什么这样分配，以及每一步产出什么。
> 适用读者：要翻译新文案、补齐某种语言或调整模型分配的人（含 AI 助手）。
> 前置条件：读过[多语言支持计划](../plans/localization.md)的「翻译文件」「翻译流程」两节。
> 最后更新：2026-12-13

## 概述

游戏这一侧的交接（抽取 PO、收回后检查）见[多语言支持计划](../plans/localization.md#翻译流程)。这份文档讲中间的模型部分：

1. **翻译**：一档语言由 GPT 经 Codex CLI 翻译，二档语言由 Opus 5.5 子代理翻译。
2. **审查**：和译者不同家族的模型只标出问题，不重写。
3. **裁决**：Claude Code 主会话（Opus 5.5）逐条决定保留、采用建议还是另写，再写回 PO。

脚本是 `Tools/l10n-translate.ps1`，在 Claude Code 里用 `/l10n-translate` 技能驱动（`.claude/skills/l10n-translate/SKILL.md`）。Claude 子代理（一档审查的 Fable 5.2、二档翻译的 Opus 5.5）只能在 Claude Code 会话里开，所以整个流程由 Claude Code 编排。

## 模型分配

分配写在 `Tools/l10n/workflow.json`，依据是 [lingo.dev 第 2 版翻译质量基准](https://lingo.dev/zh/benchmarks/llm-translation-quality-edition-2)（2026-12，22 个模型，25 种目标语言，MQM 扣分制，22 个模型互评）。

| 环节 | 一档（en、ja） | 二档（其余 10 种） | 调用方式 |
| --- | --- | --- | --- |
| 翻译 | GPT-6.3 Astra，推理 low（Codex CLI） | Opus 5.5（Claude Code 子代理） | — |
| 审查 | Fable 5.2（Claude Code 子代理） | Gemini 4 Neon，`gemini-4-neon-low`（Antigravity CLI `agy`） | — |
| 裁决 | Opus 5.5 | Opus 5.5 | Claude Code 主会话 |

依据：

- **一档翻译用 GPT-6.3 Astra**：基准前 5 名都是 GPT。GPT-6.2 Astra 均分第一（98.42），每千词重大错误最少（0.08）。英语和日语要完整支持，只有一档用 ChatGPT 额度。2026-12-12 起改用刚发布的 GPT-6.3 Astra：基准还没测它，按同系列新版不会比 6.2 差处理；发布初期它有 3 倍额度，一档的全量（en、ja 各约 1800 条）能少占几个五小时窗口。基准测了 6.3 之后再核对这一条。第一轮正式文案（405 条）是 6.2 译的。
- **二档翻译用 Opus 5.5**：不用 GPT 是因为 ChatGPT Plus 额度撑不住全量：实测 4 次 Codex 调用（提示词 24–27 KB）用掉五小时额度约 8%，按 GPT 翻译二档要 14–20 个五小时窗口。原定用 Fable 5.2（均分 97.62，在 GPT 之外最高），2026-12-12 第 4 期开始前改成 Opus 5.5：二档全量约 150 批，按一档审查时 Fable 子代理的消耗，Claude Max 额度负担太大。Antigravity 也提供 Opus 5.5，但它的 Claude 额度只够一批左右，所以仍走 Claude Code 子代理。Opus 5.5 在基准里的分数还没核对。
- **审查必须跨家族**：基准测了模型给自己打分时偏高多少，GPT-6.2 Sol 和 Astra 分别偏高 +10.5、+10.0，Fable 5.2 偏高 +3.00。所以一档 GPT 的译文由 Fable 审，二档 Opus 的译文由 Gemini 审。脚本发现某档的译者和审查者是同一个模型时会警告。
- **一档审查用 Fable 5.2**：日语 98.20，仅次于 GPT 系列。
- **二档审查用 Gemini 4 Neon**：原定用 Gemini 4 Carbon（Gemini 系里得分最高，95.89），2026-12-12 和二档译者一起改成 Hydrogen，2026-12-13 改成 Neon，推理仍用 low；基准里 Gemini 的推理占比和得分负相关（−0.34）。改掉 Hydrogen 是因为它审得太浅：2026-12-13 那轮二档十种语言各 20 条，它全部报 0 个问题，每批几秒就返回，漏掉了四种语言「响度」的译法和现有译文不一致，以及十种语言的一行说明超宽被截断，这些都是裁决时才发现的。审查者只标问题，由裁决把关误报。Neon 在基准里的分数还没核对。
- **裁决用 Opus 5.5**：自评偏差全场最低（−0.27）。二档译文也出自 Opus 5.5，所以裁决时不偏向译文，审查意见成立就改。
- **推理强度用最低档**：基准翻译时用最低推理。Codex 和 Antigravity 的调用都用 low；子代理无法单独指定。
- **DeepSeek 不参与**：基准没有测 DeepSeek，没有分配依据。

基准的局限：

- 原文是英语，没有「中文 → 其他语言」，我们的原文是中文。基准里各模型的简体中文得分很高，说明它们理解中文没问题，但分配仍是推断。前几批的裁决结果（审查意见被采纳了多少）是校准的依据。
- 没有测繁体中文。`zh-Hant` 按二档处理，简报里写明按台湾用语改写，审查重点看用词。
- 测的是文档段落，界面文案更短、更依赖上下文。所以每条都附上画面、宽度和代码片段。

## 模型拿到什么

模型在临时目录里的空文件夹运行，读不到仓库，全部信息都写进提示词：

| 内容 | 来源 |
| --- | --- |
| 游戏介绍、语气、硬性格式规则、字段含义、眉题、长度、各语言的写法 | `Tools/l10n/brief.md`（共用部分加目标语言那一节） |
| 本批命中的术语：统一写法、不翻译的词、固定译法 | [多语言术语表](../reference/l10n-glossary.md) |
| 每条的画面 | `Tools/l10n/screens.md`，按 `#:` 路径的最长前缀匹配 |
| 每条的说明 | PO 的 `#.` 注释，来自代码里的 `// L10N:` |
| 每条的代码片段 | 调用处前后各几行 |
| 改过原文的条目 | 旧原文和旧译文（PO 的 `#|` 和 `fuzzy` 译文） |
| 二档语言的参考 | 已定稿的英文译文 |

判定名和成绩徽记在所有语言里都写成大写英文（`PERFECT`、`MISS`、`FULL COMBO`、`ALL PERFECT`、`FC`、`AP` 等），中文原文里的「全连」「全 Perfect」也照此改写，见[统一写法](../reference/l10n-glossary.md#统一写法)。

## 流程

```powershell
pwsh -File Tools/l10n-translate.ps1 status
pwsh -File Tools/l10n-translate.ps1 prepare -Languages en,ja
pwsh -File Tools/l10n-translate.ps1 translate
pwsh -File Tools/l10n-translate.ps1 review
pwsh -File Tools/l10n-translate.ps1 issues
pwsh -File Tools/l10n-translate.ps1 apply
```

不带 `-Run` 时用最新的一次。`-Only <批次>` 只处理指定批次，`-Force` 重做已有输出。

### 术语先行

[多语言术语表](../reference/l10n-glossary.md#固定译法)的固定译法是空的时候，先用 `prepare -Glossary` 走一遍同样的流程，把这些语言的术语定下来，`apply` 会写回术语表的单元格。之后的文案批次会带上这些译法，一档语言的译文里没用到固定译法时，脚本会提出来。二档语言要等英语术语定稿后再跑，好带上英文参考。术语表写回后要人看一遍 diff 再提交。

### 每一步做什么

| 步骤 | 做什么 | 产出（`Tools/l10n/runs/<run>/` 下，不提交） |
| --- | --- | --- |
| `prepare` | 取出各语言 PO 里的空条目和 `fuzzy` 条目，按源文件排序，每批 150 条 | `items/<批次>.json`、`translate/<批次>.prompt.md`、`run.json` |
| `translate` | GPT 批次并行调用 Codex，输出按 JSON Schema 约束。子代理批次（Fable、Opus）只打印路径对，由主会话派子代理写 `translate/<批次>.raw.txt`，写完再跑一次 `translate`。两种都逐条检查形式数、占位符、标签、首尾空白、统一写法、不翻译的词。只把没通过的条目带着问题清单重翻一次，结果合并回原输出（Fable 批次生成 `.retry.prompt.md`，子代理写 `.retry.raw.txt`） | `translate/<批次>.json`、日志 |
| `review` | Gemini 批次直接调用 `agy`；子代理批次只生成提示词，由主会话派子代理 | `review/<批次>.prompt.md`、`review/<批次>.json` |
| `issues` | 合并脚本检查、一档的长度和固定译法警告、审查意见。重大、严重和术语问题进入裁决，轻微问题只记录 | `issues.md`、`decisions.json`、`minor.md`、`source-issues.md` |
| `apply` | 所有条目都裁决过才执行；按裁决取最终译文，再检查一遍，全部通过才写回，并去掉 `fuzzy` | 改动的 PO 文件（或术语表）、`applied.json` |

`apply` 按「上下文 + 原文」匹配条目。准备之后 PO 被重新抽取过也没关系；这期间被别人译好的条目会跳过。

### 裁决

`decisions.json` 里每条的 `decision` 从 `pending` 改成：

- `keep`：保留译文。
- `suggestion`：采用审查者的建议。
- `custom`：在 `msgstr` 写定稿的数组。

重新运行 `issues` 不会丢掉已做的裁决（译文没变的条目保留原裁决）。

### 中文原文的问题

译者和审查者发现原文本身有问题时（错别字、和术语不一致、判定词大小写不统一、意思含糊），记进 `source-issues.md`。这些不在翻译里改，交给改代码的人核实。原文改了以后，下次抽取时对应条目变成 `fuzzy`，再走一遍工作流。

## 日常增量

新增文案的流程不变：写中文 → `l10n-extract.ps1` → 本工作流。增量通常只有几条到几十条，每种语言一批：一档两次 Codex 调用，二档十个 Opus 子代理和十次 Gemini 调用，一轮几分钟。发布前用 `status` 确认一档语言没有空条目和 `fuzzy` 条目。

## 额度

| 额度 | 用在 | 首次全量（约 2700 条） |
| --- | --- | --- |
| ChatGPT Plus（Codex） | 一档翻译 | 每种语言 18 批，共 36 批 |
| Claude Max | 一档审查、二档翻译、裁决 | 一档审查 36 批，二档翻译 180 批 |
| Google AI Pro（Antigravity） | 二档审查 | 180 批，`agy usage` 看剩余 |

- 一批 150 条，摊薄每次调用的固定开销（系统提示，以及约 8k token 的简报和术语）。模型不读文件、不跑命令，一批就是一次纯文本调用。
- 实测：提示词 24–27 KB 的 Codex 调用每次约用掉 Plus 五小时额度的 2%。第一轮正式文案（en、ja 各 405 条，6 批 84–126 KB，日语 3 批整批重试）共 9 次调用，剩余额度从 83% 降到 1%，平均每次约 9%。重试已改成只重翻没通过的条目，一个五小时窗口大约能跑 9–10 批，也就是一档约 1400 条。以上是 GPT-6.2 Astra 的数字；GPT-6.3 Astra 发布初期有 3 倍额度。2026-12-12 用 GPT-6.3 Astra 在一个窗口里跑完 en、ja 各 13 批（共 1835 × 2 条，其中 13 批有部分条目重试），跑完剩余额度约 10%。
- 先跑一档，再按语言逐个跑二档。Gemini 额度用完时，在 `workflow.json` 里把二档审查者临时改成别的家族（不能是二档译者 Opus 所在的 Claude 家族）。

## 相关文档

- [多语言支持计划](../plans/localization.md)
- [多语言术语表](../reference/l10n-glossary.md)
- [术语表](../reference/glossary.md)（中文写法）
- [界面美术风格指南](../reference/ui-style-guide.md#文案)
