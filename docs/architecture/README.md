# 架构

> 目的：说明这套代码为什么这样分层、数据从曲包流到画面经过哪些环节，供改代码的人定位。
> 适用读者：开发者。
> 前置条件：读过 [这是什么](../getting-started/what-is-this.md)。
> 最后更新：2026-11-11

## 概述

运行时由四个程序集组成，依赖方向是 `OpenSekai.App → OpenSekai.NextSekai → OpenSekai.Game → OpenSekai.Core`。

- `OpenSekai.Core` 位于 `Assets/Game/Runtime/OpenSekai.Core/`，是不依赖 Unity 的纯 C# 数据与规则层（含 Sonolus 解释器）。
- `OpenSekai.Game` 位于 `Assets/Game/Runtime/OpenSekai.Game/`，负责页面栈、判定、音频、资源加载和共享数据。
- `OpenSekai.NextSekai` 位于 `Assets/Game/Runtime/OpenSekai.NextSekai/`，是 Next SEKAI 引擎局的场景控制器与宿主，把 Core 的解释器接到 Game 的局内视图、音频与结算。
- `OpenSekai.App` 位于 `Assets/Game/Runtime/OpenSekai/`，负责曲库入口、页面、开局和谱面载入。
- `OpenSekai.Editor` 位于 `Assets/Game/Editor/`，提供 AssetBundle 构建、场景校验和测试菜单。

## 详细说明

| 文档 | 内容 |
| --- | --- |
| [模块划分](modules.md) | 目录职责、依赖方向、`Assets` 下剩余代码的归属 |
| [曲包与谱面数据](chart-package.md) | `.oskp` 结构、`ChartDocument`、兼容旧类型名的 binder |
| [服务器页面](server-screen.md) | 服务器列表、网页服务器、Sonolus 原生浏览 / 搜索 / 详情 / 下载 / 游玩 |
| [资源包页面](resource-pack-screen.md) | 导入与卸载资源包、按类别与槽位混搭、随包预设、内置套装与旧设置迁移 |
| [NextRUSH+ 原生加载](native-next-rush.md) | 并行加载入口、原始曲包、基础兼容范围与下载验证工具 |
| [NextRUSH+ 兼容基线](next-rush-compatibility.md) | 实体与字段的覆盖表，改加载器前对照 |
| [NextRUSH+ 完整支持计划](../plans/next-rush-support-plan.md) | 固定兼容基线、音乐偏移/分组变速/锚点、完整玩法与分阶段验收；忽略技能和 Fever |
| [打歌运行时](live-runtime.md) | 场景切换、时钟、输入回填、判定、计分、结算 |
| [判定规则设计](judging-design.md) | 判定权归属、三条通道、时间与轨道规则、长条四段结构、不变量清单 |
| [开局数据契约](play-session.md) | `PlaySession` / `RuntimeChartDefinition`，以及它们与 `FreeLiveBootData` 的关系 |
| [页面系统](screen-system.md) | `ScreenManager` 的三个注册页面与独立的曲库页 |
| [AssetBundle 与清单](asset-bundles.md) | 打包白名单、bundle 与 JSON 清单 |
| [音频](audio.md) | 曲包音频、外部 WAV、`CriAtomShim` 和播放时钟 |
| [首页、开屏与品牌标](home-and-brand.md) | 首页结构、开屏时间线、菜单音乐与应用图标 |
| [成就接口](achievement-api.md) | 档案、成就、奖牌与头像的前端接口 |
| [长条中间点类型](interior-point-kinds.md) | 中间点类型与判定规则，隐藏点不判、不掉血 |
| [结构重整计划（2026-11，已归档）](../archive/restructuring-2026-11/restructure-plan-2026-11.md) | 结构基线、程序集与目录迁移、测试和发布验收 |

## 相关文档

- [开发计划](../plans/README.md)
- [历史归档](../archive/README.md)

- [ADR 索引](../decisions/README.md)
- [参考手册](../reference/README.md)
- [运维与构建](../operations/README.md)
