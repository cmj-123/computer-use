# 任务规划与闭环控制引擎（Task planning & closed-loop control）

本文说明 `D:\computer-use` 在既有 Agent 循环上增量实现的规划/执行/观察/验证闭环。目标是让助手像 Skydive 可观察到的流程那样工作：理解目标与约束、拆出可调整的子任务、每一步先核对前提、执行后看真实屏幕与结果、按证据决定继续/重试/改道/提问/受阻，而不是一次发完整计划或把“动作已调用”当成任务完成。实现以可观察行为为参照独立完成，没有使用 Skydive 的私有源码。

## 模块与接口

| 模块 | 位置 | 职责与接口 |
|---|---|---|
| 规划器边界 / 模型适配器 | `src/Core/Planner.cs` | `ITaskPlanner.DecideAsync(PlannerInput, CancellationToken) -> Task<Plan>`。`PlannerInput` 含目标、`StateContext`（状态文本 + 工具清单）、最新画面编码 OCR 上下文、标题、上一动作、`TaskStateView` 快照与 `ToolRegistry`。默认 `ModelPlanner` 包装既有 `RealtimeSession`（多供应商、图片细节、重连/重试不变），把状态上下文作为独立字段传给 `ModelClient`（`Prompt` 的“任务状态、可用工具与上一步结果”块，不占用 OCR 的 9000 字配额，不改变原有请求字段）。测试可注入 `ScriptedPlanner`。 |
| 任务状态机 / 台账 | `src/Core/TaskState.cs` | `TaskState`（`Goal/Constraints/SuccessCriteria`、`Subtasks` 含 `DependsOn/Status/Evidence/Attempts/Failures`、`CurrentStage`、`Observations`、`Actions`（含前提/预期/结果/证据/耗时）、`Failures`（按动作签名计数，`RetryLimit=3`）、`CaptureArmed/LastCapture`、`MissionStatus`、`BlockedReason`）。提供 `ApplyPlan/BeginAction/CompleteAction/NoteFailure/CompleteCapture/CancelCapture/CompletionIssue/Pause/ResumeFromObservation/Stop/Complete`；`Brief()` 给规划器，`View()` 给测试/UI 的不可变快照。 |
| 工具注册表 | `src/Core/ToolRegistry.cs` | 注册现有 action 与 `delayed_capture`；`ToolSpec` 记录名称、参数、能力说明、风险（`ToolRisk`）、当前可用性与不可用原因；`Describe()` 生成本轮实际可用工具清单；`Validate(plan, captureAvailable, out issue)` 是执行前的工具名/可用性/参数闸门（现有动作的其它前提仍由原执行路径校验）。 |
| 观察与结果验证器 | `src/Core/StepVerifier.cs` | `StepResult`（`Succeeded/Unverified/Failed/Timeout/Blocked/Cancelled`、证据、是否变化、摘要）与 `StepVerifier.Verify(plan, before, after, visibleText)`：有 `expect` 时在最新标题/控件提示/OCR 文本中查找（支持 `|` 多候选）；无 `expect` 的输入动作按真实帧变化判定（无变化 → `Unverified`，不假定成功）；`wait/watch/zoom/navigate/open/annotation` 等观察类动作按已执行处理。`delay_capture` 结果经 `StepResult.From(CaptureOutcome)` 转换。 |
| 延时截图工具 | `src/Core/CaptureTools.cs` | `Discover()` 发现可用方式：内置 `builtin-delay`（始终可用）并探测本机外部截图工具（`SnippingTool.exe`、`ScreenClippingHost.exe`，只列出、不自动启动）；`SaveFrame(after, before, expectChange, directory, signature)` 解码画面 data URL、校验可解析为图片、原子写入 `%LOCALAPPDATA%\ComputerUse\captures\capture-*.png|jpg`，并用 `after.ChangedSince(before)` 验证画面变化；返回 `CaptureOutcome`（成功/未通过验证/失败、路径、尺寸、字节数、是否变化、原因）。 |
| Agent 闭环调度 | `src/Agent.Closure.cs` + `src/Agent.cs` 的接入点 | 任务开始建 `TaskState` 与 `ToolRegistry`；每轮验证上一动作、取走到期捕获结果、记录观察；规划前构造 `StateContext`；执行前 `CheckTool`；`delayed_capture` 启动后台定时捕获任务；失败/工具不可用写回状态；暂停/停止/接管取消捕获并调用 `Win32.ReleaseAll()`；`EndClosure` 保留 `LastMission` 快照。 |
| 输入释放兜底 | `src/Windows/Win32.cs` | 跟踪 `SendInput` 按下的键与鼠标左/右键；`ReleaseAll()` 只对仍按下的键/按钮补发抬起（没有按住时不注入任何输入），供取消/停止/异常收尾调用；原有 `Execute`/`SendKey`/drag 的 finally 释放不变。 |

数据流：

```
用户目标（+ 中途补充/改口）
        │
        ▼
Agent.LoopAsync  ──► ScreenSampler.FreshAsync 取最新连续帧（界面稳定后）
        │
        ▼
UpdateMissionBeforePlanning（Agent.Closure.cs）
   ├─ 验证上一动作：StepVerifier.Verify(pendingPlan, before, current, 标题+控件提示+OCR)
   │      └─ TaskState.CompleteAction(StepResult)   → 更新子任务/失败/证据/LastResult
   ├─ 取走到期延时截图结果：TaskState.CompleteCapture(CaptureOutcome)
   └─ TaskState.NoteObservation(...)                 → 关键观察
        │
        ▼
StateContext = TaskState.Brief() + ToolRegistry.Describe()
        │
        ▼
ITaskPlanner.DecideAsync(PlannerInput{Goal, StateContext, 屏幕/OCR, 上一步, State, Tools})
        │   ModelPlanner → RealtimeSession → ModelClient（原有供应商适配不变）
        ▼
结构化下一步 Plan（严格 JSON 协议 + precondition/expect/goals/stage/constraints/success…）
        │
        ▼
ToolRegistry.Validate（不可用/非法 → 记录失败，写回状态，下一轮重规划）
        │
        ▼
TaskState.ApplyPlan / BeginAction（记录前提、预期、签名、时间）
        │
        ├─ delayed_capture → ArmDelayedCapture：后台到期取帧 → CaptureTools.SaveFrame → captureDone
        ├─ click/type/key/drag/scroll/… → 既有执行器：IndependentInput / Win32.Execute / pulse / 审阅
        ├─ fill/open/navigate/zoom/watch/ask/annotation/plan → 既有分支
        └─ done → CompletionIssue 检查（未完成倒计时/Blocked）→ 既有 evidence/goals 校验 → TaskState.Complete
        │
        ▼
LoopAsync 等待 settleMs → 下一轮取新帧 → （回到 UpdateMissionBeforePlanning）
```

## 每轮执行的工程约束

- **一次一步、按证据前进**：现有“单步 + 可选小批量 `plan`（批量内每步仍重新取帧校验）”不变；新增的台账为每一步保留 `precondition`、`expect`、执行结果与证据。
- **不把计划/调用当完成**：`done` 前 `TaskState.CompletionIssue()` 会拒绝三类情况：延时截图倒计时未结束、任务已 `Blocked`；既有的 `TaskProgress.Verify`（goals/stage/evidence/送达窗口/可见凭据）保持不变。`StepVerifier` 对未找到预期的结果只给 `Unverified` 并反馈给规划器，不会伪装成功。
- **重试与防死循环**：`TaskState.RetryLimit = 3`（按动作签名：action+x+y+x2+y2+seconds+expect_change+target+key+cell），用于工具不可用、延时截图未通过验证等明确失败；达到后状态变为 `Blocked`，`CompletionIssue()` 持续拒绝 `done`，`CheckTool` 重试路径直接抛出 `UserError("多次尝试仍未成功 · …")`。既有 `TaskProgress.Recoveries/Rejected/Looping/WaitForChange` 与 200 步上限继续生效；超时结果类型 `StepOutcome.Timeout` 已预留并在 `StepVerifier` 支撑。
- **暂停/停止/用户接管/恢复**：`Invalidate(reason)`（暂停、前台模式鼠标/键盘接管、窗口或焦点变化）→ 取消挂起的延时截图任务并把结果标为“倒计时被暂停、停止或接管取消（原因）”、`TaskState.Pause`、释放仍按下的输入；`Stop()` → `TaskState.Stop` 并释放；恢复后 `UpdateMissionBeforePlanning` 发现 `Paused` → `ResumeFromObservation()`，从最新画面重新规划。独立模式仍按既有设计忽略偶发鼠标操作（用户可同时用电脑），非独立模式保持原有接管暂停。
- **授权**：沿用 `Safety.NeedsReview(settings.ControlMode, plan, task)` 与确认窗口/`confirm` 字段；`delayed_capture` 是只读观察工具（`ToolRisk.Observe`，不移动输入、不写目标应用），不新增对外动作；新工具的副作用范围（本机 captures 目录保存截图）与既有屏幕取帧同属本地。
- **不破坏既有能力**：精灵（VoiceIsland）、黑色小鼠标/轨迹、桌面批注、独立指针/编号/工作流/语音路由全部保留；`ModelClient.BuildBody` 新增的可选参数默认 `null`，原有调用与请求前缀稳定性不变。

## 延时截图（`delayed_capture`）协议与行为

模型输出示例：

```json
{"action":"delayed_capture","seconds":3,"expect_change":true,"precondition":"右键菜单尚未打开","expect":"画面出现菜单","constraints":"只能通过界面完成","success":"截图文件已保存且画面出现菜单","note":"截取会消失的菜单"}
```

- `seconds`：1–15 整数；`expect_change`：可选布尔，默认 `true`（`false` 表示预期画面保持不变）。
- 执行：`StepAsync` 分支 → `ArmDelayedCapture` → 在 `%LOCALAPPDATA%\ComputerUse\captures` 下保存到期帧（测试可用 `Agent.CaptureDirectory` 覆盖）；后台 `Task.Run` 等到 `deadline` 后调用 `ScreenSampler.FreshAsync(deadline, deadline-1ms, token)` 取 deadline 之后的最新帧（≤ 采样间隔），与 arm 时的帧用 `ChangedSince` 比较（SceneMap 或 data URL）；`StepVerifier`/`CaptureTools` 给出 `Succeeded/Unverified`，下一轮由 `UpdateMissionBeforePlanning` 作为“延时截图结果：…”进入 `previous` 与 `TaskState.LastResult`，规划器据此决定 `done`、重试（更短倒计时/去掉伴随动作）或 `ask`。
- 发现与替代：`ToolRegistry.Describe()` 中列出 `delayed_capture` 的当前可用性与 `CaptureTools.Discover()` 的方式说明。若宿主/测试把 `Agent.CaptureAvailable` 设为 `false` 或没有可用视图，`Validate` 返回明确原因，状态记录 `tool:delayed_capture` 失败并重规划；达到 3 次进入 `Blocked`。真实模型可据反馈改用 `wait`+观察、键盘入口或 `ask`；软件不硬编码任何任务步骤。

## 测试证据

- 普通自动化测试（`cmd /c test.cmd`，无需真实模型网络）：178 项全部通过，其中 10 项为本次新增（`tests/ClosureTests.cs`）：
  1. `Plan accepts precondition, constraints, success and delayed_capture with strict bounds`
  2. `TaskState tracks subtasks, dependencies, observations, actions, failures and retries`
  3. `ToolRegistry lists live tools and rejects unavailable delayed capture`
  4. `StepVerifier checks explicit expectations and unverified input against the new frame`
  5. `CaptureTools saves real image data and verifies screen change`
  6. `Closure loop arms a delayed capture, waits for the result and completes only after verification`
  7. `Closure loop replans after a failed capture and rejects completion before the countdown ends`（含倒计时未完成时 `done` 被拒、失败结果进入下一轮 `LastResult`、第二次重试成功）
  8. `Closure loop falls back when delayed capture is unavailable and blocks repeated retries`
  9. `Closure pause and stop cancel a pending capture and release held inputs`
  10. `Closure loop verifies visible expectations in another task and reports unverified steps`（不同任务类型：基于可见标题 `expect` 的核对，首次未验证、更新界面后重试并完成）
- 真实桌面端到端（`cmd /c test.cmd --visual`，需交互桌面）：`Closure engine captures a disappearing menu on the real desktop` 通过。场景：测试程序以子进程 `Tests.exe --closure-pad` 显示真实的 WinForms 窗口（“打开菜单”按钮，点击后菜单面板出现并在 3.5 秒后自动消失）；独立模式 `Agent` 使用 `WindowSource`（`PrintWindow` 真实窗口画面）、`AnnotationWindow` 倒计时气泡和 `ScriptedPlanner`：第 1 轮 `delayed_capture`（2 秒、`expect_change=true`）→ 第 2 轮通过 `ControlLookup` + `IndependentInput` 对测试窗口按钮做真实后台点击（`BM_CLICK`）打开菜单 → 后台定时任务到期取帧、保存 `646×451`、`18597` 字节的真实截图并验证画面与倒计时前不同 → 规划器收到成功结果后 `done`；状态 `Completed`、动作含 `delayed_capture/click/wait/done`、`calls=6`。本次实测输出：`Live closure delayed capture: 646x451 18597 bytes, actions=6, calls=6`。
- 同一次 `--visual` 运行 182 项通过、1 项失败：既有 `LiveGlass` 因桌面正在运行的 Skydive 顶置悬浮层覆盖屏幕顶部中央受控窗口而失败（与本次改动无关，Skydive 未遮挡时该项通过）。

## 参考 OpenSky（独立分析）

参考副本：工作区根目录 `opensky-ref/`（`git clone --depth 1 https://github.com/saadkamal/opensky.git`，MIT；未向项目复制任何代码）。OpenSky 是 Electron/Node 的桌面代理，**没有**与 Skydive 私有源码的关联；它在“模型实时工具调用 + 每步前后守卫 + 确定性 workflow 回放”方面有可借鉴实现，但没有显式的任务状态机/子任务依赖/可重试台账。

| OpenSky 位置 | 实现要点 | 借鉴到本项目 | 差异 |
|---|---|---|---|
| `opensky-ref/app/realtime.js` L5–6；L247–270；L343–407 | 单一 `desktop` 工具；每屏一轮；`function_call_output` 回传执行结果；`response.done` 先校验同轮所有调用、拒绝重复 `call_id`、每轮最多 20 次、新画面未到前不再调用 | 每轮把“上一步结果”结构化回传规划器；执行前校验所有字段；单步/小批量后必须再观察 | OpenSky 靠原生 tool call 协议；本项目保持严格的单 JSON 动作协议并通过 `PlannerInput`/`StateContext` 注入 |
| `opensky-ref/app/commands.js` L297–478 | `desktop` 工具 schema（1–8 步、`effect` 必填）与 `validate/validateModel` 参数校验 | `ToolRegistry` 的工具清单/参数/风险/可用性与执行前 `Validate` | OpenSky 每次调用可带 1–8 步；本项目默认单步 + 审阅/独立输入校验，`plan` 批量限制 2–4 个白名单动作 |
| `opensky-ref/app/controls/guard.js` L37、L66–73、L753、L1464–1484、L1556–1565 | `expectedState` 检查控件状态；`repeats` 重试去重；无可见变化报 “Do not repeat … or assume it worked”；执行前后核对目标；`unverified` 标记未确认 | `StepVerifier` 的“无变化=未验证、不假定成功”；`TaskState` 按签名统计失败并上限阻断 | OpenSky 的守卫面向单步控件/状态；本项目把验证结果提升为任务级 `StepResult` 与子任务/动作台账 |
| `opensky-ref/app/controls/outcome.js`（`scrollMoved`） | 用局部像素位移判断滚动是否真的发生 | 验证以真实观察为准（`SceneMap`/`ChangedSince`、可见文本证据） | 本项目复用已有 `SceneMap`，不额外计算局部滚动位移 |
| `opensky-ref/app/workflows.js` L44–81、L147–277、L279–339；`app/workflow-learning.js` | 编译 1–N 步 workflow（支持 `expect`/`wait for`/控件状态条件）；`replay` 每步重新定位同一控件、`expect` 4 秒等待、`unverified` 暂停提示；从已执行动作生成模板 | 条件/预期验证与“未确认则暂停/不继续”的思想；重试计数与结果回传 | OpenSky workflow 是确定性的本地步骤重放（显式保存的步骤列表）；本项目是通用 LLM 规划闭环，不保存固定步骤，仅对单个动作做前提/预期验证与重规划 |

OpenSky 没有：`delayed_capture`（延时截图）能力、任务级子任务依赖/观察/动作/失败台账、按动作签名的重试上限与 `Blocked` 状态、可替换的规划器接口及 `StepVerifier` 模块；这些是本次增量。

## 运行方法

```powershell
cd D:\computer-use
cmd /c test.cmd              # 178 项自动化测试（无需模型网络）
cmd /c test.cmd --visual     # 追加真实窗口/桌面场景（需交互桌面）
cmd /c build.cmd             # 构建 .build\ComputerUse.exe（若旧实例仍在运行，重启 pc-use 加载新版）
```

真实模型场景：在设置里配置任一支持图片的多模态供应商后，照常提交任务即可走同一闭环；每轮模型请求新增的“任务状态、可用工具与上一步结果”块由 `Agent.Closure.cs` 生成。要手动观察延时截图，可让助手“截取会消失的右键菜单并保存到桌面/核对是否出现”（模型会选择 `delayed_capture`，工具结果与保存路径进入任务状态）。

## 未完成项与边界

- **真实模型自主规划质量未在本次测试中量化**：自动化测试使用 `ScriptedPlanner`/本地脚本，真实 DeepSeek/Kimi/Qwen/MiMo 对 `precondition/expect/goals/constraints/success` 与 `delayed_capture` 的遵循程度取决于模型；提示词已更新但未做多模型回归。
- **外部系统截图工具未自动调用**：`CaptureTools.Discover()` 只检测并列出本机 `SnippingTool.exe`/`ScreenClippingHost.exe`，实际执行统一走内置 `builtin-delay`，避免不可控的系统 UI 自动化；若未来要调用外部工具，可在 `CaptureTools` 增加适配器并由 `ToolRegistry` 暴露第二实现。
- **延时捕获保存的是采样帧编码**（`Screen.Encode` 的 JPEG data URL，或测试源提供的原始 data URL），不是未压缩位图；需要无损原图时应扩展 `FrameEncoder` 保存原始 `Bitmap`。
- **`TargetChanged` 等既有失败路径**仍主要沿用 `TaskProgress.Recoveries` 的既有上限与交互阈值；新状态机会记录这些失败并可经 `CompletionIssue` 阻止带病完成，但“按签名 3 次直接抛错”的严格阻断目前只用于工具不可用与延时捕获未通过验证路径，以免改变既有交互式重定位流程与测试。
- **独立模式审批策略未改变**：独立操作默认不弹逐步审批（与既有 README/设计一致）；不可逆/对外操作在非独立模式由 `Safety.NeedsReview` 拦截确认。如果需要对独立模式的不可逆动作强制逐次授权，需要在产品层改策略。
- **本地步骤回放（工作流）与闭环引擎未合流**：`Workflows.cs` 的录制/重放仍是独立路径；闭环引擎本身不预置任务步骤。
