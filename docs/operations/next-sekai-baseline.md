# Next SEKAI 引擎编译与几何基准

> 适用读者：要升级上游 Next SEKAI 引擎、更新动态舞台基准或排查 `NextSekaiStageGoldenTests` 失败的人。
> 前置条件：读过 [Next SEKAI 引擎计划](../plans/next-sekai-stage-engine.md) 第 4 节。
> 最后更新：2026-12-07

动态舞台谱面由 Core 里的 `SonolusPlayRuntime` 运行：它是一个 Sonolus 游玩模式解释器，执行上游引擎编译出来的节点图。本页说明这份编译产物从哪来，以及怎样生成用来比对它的基准。

## 工具与产物

`Tools/next-sekai-baseline.ps1` 依赖 [uv](https://docs.astral.sh/uv/) 和 git，不依赖 Unity。上游版本记在 `Tools/next-sekai-baseline/upstream.json`（仓库、提交、许可、sonolus.py 版本）。

| 产物 | 位置 | 谁用 |
| --- | --- | --- |
| 编译好的游玩模式：`EnginePlay.bytes`（gzip 的 `play.json`，节点图与原型）、`EngineConfiguration.bytes`（gzip 的选项配置）、`EngineRom.bytes`（小端 32 位浮点） | `Assets/Game/Resources/NextSekai/` | 游戏运行时和 Core 测试 |
| 内存布局：每个全局量和原型字段在内存块里的偏移 | `Tools/fixtures/next-sekai-stage/engine-layout.json.gz` | 只有基准测试用，用来按名字读内存 |
| 上游自带的 8 张测试关卡（MIT）：`level-data.json.gz`、`level.json` | `Tools/fixtures/next-sekai-stage/<关卡>/` | 基准测试 |
| 基准：`baseline.json.gz`；3 张关卡另有带脚本化触点的 `baseline-touches.json.gz` | 同上 | `NextSekaiStageGoldenTests` |

同一上游提交编译两次，`play.json` 逐字节相同；gzip 用固定时间戳，重新发布不会产生无意义的二进制改动。

## 准备（每个上游版本一次）

```powershell
pwsh -NoProfile -File Tools/next-sekai-baseline.ps1 -Prepare
```

做的事：

1. 把 `upstream.json` 里的提交浅克隆到 `.utmp/next-sekai/<提交>/engine`，用 `uv sync --frozen` 装上游锁定的 Python 环境（Python 3.15、sonolus.py 1.3.0），并核对 sonolus.py 版本。
2. `compile_engine.py` 编译游玩模式到 `.utmp/next-sekai/<提交>/build`，约三分钟。它在编译时记录每个全局量的内存位置，连同原型字段一起写成 `layout.json`。
3. `export_levels.py` 导出上游 `sekai.test_level` 的测试关卡到 `.utmp/next-sekai/<提交>/levels/<关卡>/`：`level-data.json.gz`（紧凑 JSON，gzip 级别 9、时间戳 0）和 `level.json`。目录布局与文件格式和 `Tools/fixtures/next-sekai-stage/<关卡>/` 一致，测试读的就是这份数据。gzip 的字节还取决于 zlib 的实现（上游环境的 Python 3.15 带的是 zlib-ng，和仓库里 fixture 当初用的经典 zlib 压出来不一样），所以导出按**内容**比较：关卡数据（解压后）和标题都没变时不重写文件。
4. `publish_engine.py` 把编译产物写进 `Assets/Game/Resources/NextSekai/` 和布局文件。

`.utmp/` 不入库。

核对 fixture 与上游导出是否一致（只读，内容不同、缺关卡或多出关卡时退出码 1）：

```powershell
pwsh -NoProfile -File Tools/next-sekai-baseline.ps1 -VerifyFixtures
```

`-UpdateFixtures` 直接导出到 fixture 目录，内容没变的关卡文件原样保留。两个开关都要先跑过 `-Prepare`。

## 生成基准

```powershell
pwsh -NoProfile -File Tools/next-sekai-baseline.ps1 -Level Tools/fixtures/next-sekai-stage/arc-test/level-data.json.gz -Out Tools/fixtures/next-sekai-stage/arc-test/baseline.json.gz -Every 0.5
```

`baseline.py` 用 `sonolus_play.py` 跑关卡。后者在 sonolus.py 自带的参考解释器上补齐了解释器没有的部分：实体内存块、游玩生命周期（预处理、出生排序、出生、初始化、顺序更新、触摸、并行更新、终止），以及绘制、出生、音效和粒子这些运行时函数（只记录，不渲染）。除零和定义域错误按 IEEE 754 处理（得到无穷或 NaN），与 Sonolus 运行时一致；sonolus.py 的解释器在这些地方会抛异常。

基准内容：预处理之后的关卡数据全局量和每个实体的数据字段、共享内存（含音符判定框 `hitbox.*`），每个采样帧的关卡内存全局量（镜头、动态布局等）、每块舞台的状态和共享内存、全部绘制调用，以及最后一个采样帧之后每个计分音符的状态和 `EntityInput`（判定、误差、桶、桶值、震动）。给了 `-Touches` 时，触点脚本原样存进基准的 `touches`。数值保留 6 位小数。

基准头部记两个指纹：`engineSha1` 是 `play.json`（`EnginePlay.bytes` 解压后）的 SHA-1，测试会核对；`levelSha1` 是关卡数据**解压后** JSON 的 SHA-1（传入的是 `.gz` 时先解压），与 gzip 头和压缩级别无关，测试不核对，只用来人工确认基准对应哪份关卡。2026-12-06 之前生成的基准里 `levelSha1` 是对 `.gz` 文件字节求的，重新生成后才换成新口径。

参数：

| 参数 | 含义 |
| --- | --- |
| `-Every <秒>` | 每隔这么久采一帧；不给 `-Until` 时采到最后一个判定时刻后 1 秒 |
| `-Until <秒>` | 采样截止时刻 |
| `-Times 1,2.5,4` | 额外的采样时刻 |
| `-Fps` | 帧率，默认 60。第 n 帧的时刻是 n / fps |
| `-Aspect` | 屏幕宽高比，默认 16/9 |
| `-Option 名=值` | 覆盖关卡选项，可重复，例如 `-Option '#MIRROR=1'` |
| `-Touches <json>` | 脚本化触点：`[{"id": 1, "path": [[时刻, x, y], ...]}]`，坐标是 Sonolus 屏幕坐标 |
| `-NoDraws` | 不记录绘制调用 |

现有 8 张关卡的采样间隔：40 秒以上的（`test`、`mask-notes-test`、`easing-demo`、`lane-color-demo`）每 1 秒一帧，其余每 0.5 秒一帧。

### 带脚本化触点的基准

用来核对判定。`touch_script.py` 从一张关卡的无触点基准取出每个计分音符的时刻和判定框，写出触点脚本：手指落在判定框中心，时刻按「准时、晚 30 ms、早 55 ms、晚 80 ms、早 95 ms、不按」循环偏移，Flick 向上划（方向不对的就得到划错的判定），Release 提前按住、在偏移后的时刻松开，每第三个伤害音符被碰到。它不是为了打得好，而是让 Perfect、Great、Good、Miss 和各种输入分支都出现。

```powershell
$cache = '.utmp/next-sekai/<提交>'
& "$cache/engine/.venv/Scripts/python.exe" -I -B Tools/next-sekai-baseline/touch_script.py Tools/fixtures/next-sekai-stage/color-demo/baseline.json.gz "$cache/touches/color-demo.json"
pwsh -NoProfile -File Tools/next-sekai-baseline.ps1 -Level Tools/fixtures/next-sekai-stage/color-demo/level-data.json.gz -Out Tools/fixtures/next-sekai-stage/color-demo/baseline-touches.json.gz -Every 1 -Touches "$cache/touches/color-demo.json"
```

现有：`arc-test`、`color-demo`、`note-elevation-test`，每 1 秒一帧。

## 基准测试

`Assets/Tests/Core/NextSekaiStageGoldenTests.cs` 对每张关卡逐帧运行 `SonolusPlayRuntime`，在采样帧上逐项比对，误差上限 2×10⁻⁶（基准本身舍入到 6 位小数）。它先核对基准记录的 `engineSha1` 与 `EnginePlay.bytes` 解压后的 SHA-1：不一致说明引擎换了版本而基准没重新生成。`ScriptedTouchesMatchUpstream` 按 `sonolus_play.py` 的规则喂入基准里的触点脚本（按脚本顺序；从第一个点起生效，到达最后一个点的那一帧 `ended`；时间取当前时刻和终点的较小者），最后比对每个计分音符的状态和 `EntityInput`。

失败时先看第一条不一致出在哪：

- 预处理阶段（`levelData`、`entity … data`）：多半是关卡加载或某个运算的语义。对照 `sonolus/backend/interpret.py` 和 `SonolusPlayRuntime.Evaluate.cs`。
- 某一帧开始的 `levelMemory` 或舞台字段：生命周期顺序或某个运算在特定输入下的差异。
- 只有绘制数量不同：出生/消失时机，或 `HasSkinSprite` 一类的可用性查询。

## 升级上游

1. 改 `upstream.json` 的 `commit`（sonolus.py 版本跟上游 `uv.lock` 走），运行 `-Prepare`。
2. 运行 `-UpdateFixtures` 把关卡导出到 `Tools/fixtures/next-sekai-stage/<关卡>/`（内容没变的关卡不重写，git 不会出现改动；不要手工复制 `.utmp` 里的 `.gz`，那会因 zlib 实现不同产生无意义的二进制改动），再重新生成 8 张关卡的基准，再按上一节重新生成触点脚本和带触点的基准（判定框位置可能变了）。
3. 跑 `NextSekaiStageGoldenTests`。引擎用到新的运行时函数时，`SonolusEngine.Load` 会列出未实现的函数名。
4. 在 [引擎计划](../plans/next-sekai-stage-engine.md) 里记录这次升级的差异。
