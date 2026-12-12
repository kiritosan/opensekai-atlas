# 试听分段、下拉刷新、同谱合并审查（review-5，主审收尾）

主审回代码核对了 [review-4](review-4.md) 里坚持的五条，全部接受。没有剩余分歧。路径相对 `Assets/Game/Runtime/OpenSekai/`。

| 条目 | 终裁 | 核对结果 |
| --- | --- | --- |
| L18 / M3-P1-1 | P1 | review-3 有两处错。一是「积分只会变少」：`Resolve` 先看记录自带的 `chartGroup`，`Learn` 只保留第一个对照，所以同一份谱面用不同名字提供时，会占多个 Best 30 名额；本次提交之前都按 `ScoreKey` 算一个。二是「修正对照就能恢复」：`chartGroup` 已经写进历史，只删对照文件不够 |
| M3-P1-3 | P1 | 不需要服务器作恶。v1.1.4 已经有 Sbuga 的 Ranked 记录，都没有 `chartGroup`；本次提交让 sekai.best 也计入 Best 30，同一张谱因此会算两次。另外核实：旧记录里的曲包 ID 是随机生成的，没有谱面名，已删除的曲包无法在本地还原 |
| M3-P2-2 | P2 | review-3 写的「曲库每次显示都会 `Refresh`」是错的。`Refresh` 只在初次构建、服务器导入、档案数据变化和点刷新时调用 |
| L10 | P2 | `Trim` 用 `GetFiles()`，确实不包含 `playing/` |
| M1-P2-9 | P2 | 丢弃已付流量按口径从 P2 起算 |
