# 通用多步任务能力：真实链路验收与改进记录（2026-12-24）

## 结论

在 `D:\computer-use` 现有运行链路上完成了通用任务规划与闭环控制改造，并新增持久用户记忆。**没有为 GitHub 或任何网站写入专用规则**：所有验收任务均由同一套 `Agent` 循环、规划器、工具注册表、任务状态机与结果验证器驱动，模型依据目标、当前画面、工具能力与上一步验证结果自行决定下一步。

- 自动化测试：`cmd /c test.cmd` **188 项全部通过**；`cmd /c test.cmd --visual`（含真实窗口/桌面场景）见文末执行结果。
- 真实模型与公网验收（DeepSeek Flash + 独立 Edge，见 `tests/live/RESULTS.md` 同款探针）：
  - **GitHub 单项目完整闭环通过**（19.4 秒，6 次决策，核对标题、简介、完整链接与推荐理由，evidence=1，截图证据）。
  - **GitHub 三项目探索**真实执行了搜索、筛选、逐个打开仓库页核对（openpilot / PythonRobotics / MuJoCo），但受真实模型输出波动与跨页出处校验约束，最终汇总未一次通过；相应通用瓶颈（跨页已核实链接、动态页面稳定判定、截图回退）已定位并修复。
  - **arXiv 两篇论文通过**（12.1 秒，2 次决策）、**PyPI requests 通过**（8.3 秒，2 次决策）、**arXiv 上下文延续追问通过**（主任务 13.1 秒 + 追问 11.8 秒/5 请求）、**运行中改口与恢复通过**（24.5 秒，8 次决策，657 毫秒内产生新请求）。
  - **Hacker News 失败记录**（exit=1）：页面只暴露相对链接 `item?id=…`，与“完整 https 出处逐字核对”冲突，随后模型输出了不符合协议的 JSON。该失败被如实保留，未为通过示例放宽协议。

## 1. 改进前后对比（基于实际代码证据）

| 维度 | 改进前（假设/现状） | 改进后（代码与验证） |
|---|---|---|
| 任务类型判断 | `TaskProgress.Revise` 用正则 `"持续观察|监控|watch"` 决定 `Monitor`，用 `"然后|之后|…"` 决定 `complex` 并强制下一次回复给 `goals/stage`；任务形状由关键词而非模型决定 | `TaskProgress.cs` 移除任务类型正则；`Hint()` 统一给出“自行判断任务形状”。“持续监看”改为模型的显式动作字段 `{"action":"watch","monitor":true}`（`Plan.cs` 解析、`TaskProgress.Observe` 设置），普通 `watch` 约 1.2 秒无变化自动重查 |
| 意图、约束、成功条件 | 仅提示词零散提及 `goals/stage/expect/remember/evidence` | `Plan` 增加 `constraints`、`success`、`precondition`、`memory`；`TaskState` 维护目标、约束、成功条件、子任务（依赖/状态/证据/尝试与失败次数）、关键观察、已执行动作、候选/已验证链接、失败原因与重试计数；`ModelPlanner` 每轮注入 `StateContext = TaskState.Brief() + UserMemory.ForPrompt(...) + ToolRegistry.Describe()` |
| 工具与命令 | `open` 硬编码 6 个应用；`ToolHint` 固定列表；工具可用性分散在 `if` 中 | `Plan.Parse` 的 `open` 改为安全的应用名语法校验（禁路径/参数/命令），运行时由 `AppLaunch.LocalWindow` + `InstalledApps` 解析已安装应用；`ToolRegistry` 统一声明能力、参数、风险与可用性，执行前 `Validate` 校验；既有 `plan` 批量（2–4 步白名单，逐条实时校验）与本地快速路径保留 |
| 执行闭环与验证 | `done` 有证据/阶段校验；普通输入动作无逐动作预期验证；`StepVerifier` 不存在 | `StepVerifier` 对照最新帧和可读文本核对 `expect`：短字面证据必须逐字出现，长效果描述按真实画面变化判定；无预期输入动作无变化记 `Unverified`；`TaskState.EffectUnclear` 在失败后提示“先确认是否已生效，不要重复有副作用操作” |
| 失败恢复与上限 | 主要是 `TaskProgress.Failed` 全局计数 >4 抛错；窗口持续变化 6 秒直接失败；PrintWindow 失败后 12 秒判窗口不可用 | 结构化 `BlockReport`（卡点、已完成、未完成、已验证/未验证动作数、建议）；`TaskState` 按动作签名 3 次阻断；`Agent.TaskTimeLimit` 默认 15 分钟可注入；`StillCurrent(..., false)` 区分单帧过期与连续动态重绘，`WaitForQuiet` 超时按最新画面继续；`WindowSurface.Capture` 增加 PrintWindow(客户区/无标志)、GDI 回退与瞬态重试；`TaskBrowser.OpenPage` 延长慢页面等待并接受同站点在途导航，避免重复导航 |
| 跨页交付核验 | `done` 只对照当前一帧可见出处 | `TaskBrowser.CheckReport` 同时接受当前可见出处与本任务已核实的 `remember` 事实中的完整链接；最终 `DeliverySummary` 明确区分“已验证 / 未验证 / 未完成” |
| 长期记忆 | 仅当前任务 `Conversation` 与 `TaskProgress.remember`，无持久偏好 | `UserMemory` 持久化到 `%LOCALAPPDATA%\ComputerUse\memory.json`（可用 `COMPUTERUSE_MEMORY_FILE` 覆盖），写/检索/更新/删除/清空、敏感信息拒绝、相关性检索与“最新指令优先”提示；`MemoryCommands` 口语命令；`MemoryWindow` 查看/修改/删除/清空；`Plan.memory` 字段允许模型记录用户明确表达的长期偏好 |

## 2. 可复现的真实执行轨迹

运行环境：Windows 本机、DeepSeek Flash（`deepseek-flash`，来自本机设置）、独立 Edge 测试配置、`tests/live/PublicProbe.cs`。所有日志保存在 `docs/acceptance/`，不含 API Key；备注中的证据 PNG 位于 `.build/live/result-*.png`（本地构建产物，未提交）。

| 场景（真实模型 + 真实浏览器） | 命令 | 结果 / 耗时 / 决策 | 证据 |
|---|---|---|---|
| GitHub 单项目完整闭环 | `ComputerUse.exe --public-task "在 GitHub 找到 commaai/openpilot 仓库页，核对其标题、简介与完整链接，并给出一句推荐理由；只依据当前可见页面"` | **exit=0**，19.4 秒，6 次决策，evidence=1。核对 `openpilot`、简介（robotics OS / 300+ 车型）、`https://github.com/commaai/openpilot` 并给推荐理由 | `github-single-verified.log`；`result-46484.png` |
| GitHub 3 项目探索（多轮真实运行） | `--public-task "在 GitHub 找 3 个有趣的机器人相关开源项目，逐个核对项目页面，列出完整链接和推荐理由；每个结论都要来自实际看到的页面"` | 多次运行均真实完成搜索、筛选（识别 EasySpider 非机器人）、逐个打开仓库页核对（openpilot / PythonRobotics / MuJoCo 或 text-to-cad），最远 23 次决策、100.9 秒；受跨页出处校验、模型 JSON 格式与导航上限约束，最终汇总 exit=1（`evidence=0`）。已针对跨页链接证据、动态页面与截图回退做通用修复 | `github-robotics-run5.log`、`github-robotics-run6.log`、`github-robotics.log`；`result-40180.png` |
| arXiv 两篇机器人论文 | `--public-task "在 arXiv 近期 cs.RO 论文列表里找 2 篇机器人相关论文，给出标题、原文链接和一句主题说明；仅依据当前可见页面"` | **exit=0**，12.1 秒，2 次决策，evidence=1。MimicNow (`2612.39768`)、Belief in Hand (`2612.39744`)，标题/链接逐字核对，列出主题 | `arxiv-robotics.log`；`result-39240.png` |
| PyPI requests 核对 | `--public-task "在 PyPI 找到 requests 库的页面，核对包名、用途和当前页面可见的最新版本号，并给出页面链接；只依据当前可见页面"` | **exit=0**，8.3 秒，2 次决策，evidence=1。包名 `requests`、HTTP 库、版本 `2.34.2`、`https://pypi.org/project/requests/` | `pypi-requests.log`；`result-13304.png` |
| 上下文延续（页面变化后追问） | `--public-task "在 arXiv cs.RO recent 列表里找 2 篇机器人论文，给出标题和链接" "刚才列出的第二篇论文的标题和链接是什么？核对后只返回这一条"` | **exit=0**，主任务 13.1 秒/4 决策，追问 11.8 秒/5 请求；准确返回 `[2] Belief in Hand … https://arxiv.org/abs/2612.39744`；运行前注入了持久偏好（列出来源链接、区分已验证/未验证），输出符合该偏好 | `arxiv-followup-memory.log`；`result-3756.png` |
| 运行中改口与恢复 | `--public-amend "去 arXiv 近期列表给我找四篇大模型论文，列出标题和出处链接" "只需要一篇标题明确含 LLM 的，保留标题和出处链接"` | **exit=0**，6.79 秒命中在途请求，657 毫秒内出现新请求；24.5 秒/8 决策完成，使用 `plan` 批量动作，交付 `Accuracy Is Stable, Answers Are Not …`（`https://arxiv.org/abs/2612.39664`） | `arxiv-amend.log`；`result-40180.png` |
| Hacker News（失败记录） | `--public-task "在 Hacker News 首页找 2 条与机器人或人工智能相关的讨论，列出标题和完整链接，只依据当前可见页面" "刚才列出的第一条讨论标题是什么？…"` | **exit=1**，45.2 秒/10 决策。HN 首页仅给相对 `item?id=` 链接，与完整 https 出处校验冲突，模型随后输出协议不符 JSON；未为通过示例放宽出处校验 | `hackernews-followup.log` |

真实运行与模拟的区别：上表全部调用真实 DeepSeek 模型、真实 Edge 网络页面与真实 PrintWindow/UIA 采集；`tests/ClosureTests.cs`、`tests/EvolutionTests.cs` 中通过 `ScriptedPlanner`/`ScriptedView`/`ClosureView` 的运行属于**模拟规划**单元测试，用于确定性验证状态机、记忆、时间上限、改口、点击穿透与延时截图等机制，不冒充真实模型结果。

## 3. 自动化测试与真实桌面测试

- `cmd /c test.cmd`：**188 项全过**（含 10 项本次闭环/记忆/泛化测试、5 项预期验证/记忆/时间上限/改口/未见措辞测试）。
- `cmd /c test.cmd --visual`：含真实窗口的精灵胶囊边界、黑色小鼠标滑行、真实桌面延时捕获会消失菜单、玻璃背景与标注层检查；以最后一次执行结果为准（此前在 Skydive 悬浮层不遮挡时 191 项全过）。
- `build.ps1 -LiveTest`：编译 `tests/live/LiveProbe.cs` 与 `PublicProbe.cs`，用于上表真实运行。

## 4. 修改文件与模块连接

新增：`src/Core/UserMemory.cs`、`MemoryCommands.cs`、`src/UI/MemoryWindow.cs`、`tests/EvolutionTests.cs`、`docs/acceptance-generalization.md`、`docs/acceptance/*.log`。
修改：`src/Core/TaskProgress.cs`、`Plan.cs`、`ModelClient.cs`、`RealtimeSession.cs`、`ToolRegistry.cs`、`TaskState.cs`、`StepVerifier.cs`、`CaptureTools.cs`、`Planner.cs`、`src/Agent.cs`、`Agent.Independent.cs`、`Agent.Conversation.cs`、`Agent.Closure.cs`、`src/Windows/Win32.cs`、`WindowSurface.cs`、`TaskBrowser.cs`、`src/UI/MainWindow.cs`、`MainWindow.Menu.cs`、`MainWindow.Voice.cs`、`tests/Runner.cs`、`tests/ClosureTests.cs`、`tests/GlassTests.cs`、`tests/live/PublicProbe.cs`、`README.md`、`docs/closure-engine.md`。

数据流：`MainWindow`（输入/语音/记忆命令/菜单）→ `TaskQueue` → `Agent.LoopAsync` → `ScreenSampler` + `WindowSource/DesktopSource` → `UpdateMissionBeforePlanning`（`StepVerifier` + `TaskState`）→ `PlanningContext`（`TaskState.Brief()` + `UserMemory.ForPrompt()` + `ToolRegistry.Describe()`）→ `ITaskPlanner`（`ModelPlanner` 或测试 `ScriptedPlanner`）→ `ToolRegistry.Validate` → 既有执行器（`IndependentInput` / `Win32.Execute` / `TaskBrowser` / `Agent.Batch` / `CaptureTools`）→ 下一步新帧再验证；`UserMemory` 同时由 `MemoryCommands` 与 `MemoryWindow` 读写，并注入 `Agent.Memory`。

## 5. 如何运行

```powershell
cd D:\computer-use
cmd /c test.cmd
cmd /c test.cmd --visual
.\build.ps1 -LiveTest
& .\.build\live\ComputerUse.exe --public-task "在 GitHub 找到 commaai/openpilot 仓库页，核对其标题、简介与完整链接，并给出一句推荐理由；只依据当前可见页面"
```

日志中的 `COMPUTERUSE_MEMORY_FILE` 用于真实验收隔离用户记忆文件，不上传凭证；快捷方式和精灵/黑色小鼠标不受影响。

## 6. 剩余限制与下一步

- **真实模型输出波动**：同一 GitHub 多项目任务在不同运行中可能因模型字段超长/JSON 格式错误或链接出处不逐字核对而未通过最终校验；协议与防虚构校验保持严格，不通过示例放宽。下一步可给 `done` 增加“候选核对清单”结构化字段，让模型逐条附带已核实来源，减少长段 note 中的格式错误。
- **相对链接站点**：Hacker News 等只暴露相对 URL 的页面与“逐字复制完整 https 出处”的校验不匹配；下一步可在 `WindowHints` 中记录链接的原始 href 与规范化绝对 URL 的对应关系，只对当前页面真实存在的相对链接做本地解析，仍不凭空补全。
- **外部截图工具**：`CaptureTools` 仅探测列出系统截图工具，实际延时截图走内置 `builtin-delay`。
- **记忆检索**：当前为本地词元/范围相关度 + 全局偏好，不含向量索引；超过 80 条按最近更新淘汰；不会自动保存密码/密钥/验证码等敏感内容。
- 独立模式仍按既有设计不弹逐步审批；新建/修改记忆只写本机 `%LOCALAPPDATA%\ComputerUse\memory.json`，用户可通过命令或“记忆与偏好…”窗口查看、修改、删除和清空。
