# 方案 v2：多供应商 + 能力自动检测 + 图片输入模式优化

状态：**方案稿，待确认；本轮不改代码**
日期：2026-12-24（修订自 v1，按 cking 决定：Live 暂不做）
范围：供应商层、能力自动检测、图片输入模式的清晰度/成本/速度优化
不做（延后）：实时双工 Live（音视频流会话）、工作流学习、长期记忆、屏幕字幕（原 v1 的 Live 设计留作后续，不进本轮排期）

---

## 1. 结论

1. **先把“多供应商”做成底座**：DeepSeek（现有 key 直接用）、Kimi（月之暗面）、Qwen（阿里云百炼）、小米 MiMo，加通用 OpenAI 兼容入口；每家一份预设（地址、模型、参数约束、密钥槽），以后再加厂商只加数据不改核心。
2. **能力必须先检测再使用**：模型有图片输入能力才能作为桌面执行模型；没有就禁用并说明，不靠模型名猜。检测分三层：内置目录 → `/models` 发现 → 一次合成小图探针（不发送任何屏幕内容）。
3. **视频输入能力 ≠ Live**。Kimi/Qwen/MiMo 的“视频输入”是在 Chat Completions 里上传/引用一段视频做**离线理解**（秒级到小时级片段），不是实时音视频双工。所以本轮只把 `VideoInput` 记成能力徽章（“支持视频片段；Live 未启用”），**一律继续走图片帧模式**，不会因为视频能力就切 Live。
4. **图片输入是当前主战场，且已看到明确浪费**：`ModelClient` 现在写死 `detail:"low"`（DeepSeek 文档：low 会把图缩到 512×512）、写死 `temperature:0`（Kimi 文档建议不要手动设置）、写死 `max_tokens`（Kimi/MiMo 示例用 `max_completion_tokens`）、思考开关只认 DeepSeek。先修这些“平台差异”，再谈协议层提速。
5. 分三期：**V0 供应商底座 + 能力检测（2–3 人日）→ V1 图片适配与清晰度策略（2–3 人日）→ V2 图片模式速度与智能（3–5 人日）**，合计约 **7–11 人日**（估算，单人熟悉 C#/WPF）。每期可单独上线、开关回退。

---

## 2. 先纠正一个前提：视频输入 ≠ Live

| 概念 | 各家 Chat Completions 的“视频输入” | Live（实时双工） |
|---|---|---|
| 形式 | 上传/引用一段完整视频（或图像帧列表）随一次请求发送 | 长连接 WebSocket/WebRTC，持续双向音视频流 |
| 例子 | Kimi 上传 `purpose=video` 后 `ms://` 引用、≤500 秒；Qwen `video_url` 或 `video` 帧列表（2 秒–2 小时）；MiMo 模型页声明输入含视频 | Gemini Live、OpenAI Realtime、Qwen-Omni-Realtime（独立协议） |
| 交互 | 一次提问、一次回答（或几轮） | 边看边做、随时打断、连续说话 |
| 本轮 | 只登记能力，不调用 | **不做** |

因此“能视频输入就走 Live”不成立：**当前无论是否支持视频，都走图片帧模式**。等以后做 Live，走的是独立的实时协议适配器，与这里的 `video_url`/`ms://` 无关。`VideoInput` 能力以后可以服务于“录一段操作回放让模型离线分析”，那是另一个功能。

---

## 3. 四家能力现状（官方文档，2026-12-24 查询）

| 供应商 | 当前可用模型（选型参考） | 接口 / 密钥获取 | 图片输入 | 视频输入 | 关键差异 |
|---|---|---|---|---|---|
| **DeepSeek**（已有 key） | `deepseek-flash`（旧 `deepseek-v4-flash-vision-exp` 已下线，请求由 Flash 承接） | `https://api.deepseek.com`；Chat Completions / Responses / Anthropic 兼容；platform.deepseek.com | 支持：Base64 data URL / 公网 URL / Files API；JPEG·PNG·GIF·WebP（按文件内容判断）；`detail`：`low`（缩到 512×512）、`high`/`original`（保原图）、`auto`（现等价 original）；单次 ≤600 张；请求体 ≤48 MiB；单图 ≤32 MiB | 文档未提供（按不支持处理） | 图自动缩放：小图放大、大图缩到约 1300×1300 等效像素，**每图最多 1024 token**；仅 user/system/tool 可带图，assistant 带图报 400；支持 `thinking` 开关与缓存 |
| **Kimi（月之暗面）** | `kimi-k3.1-pro`、`kimi-k3.1-pro-highspeed`、`kimi-k3`（K2 系列预计 2026-12 底下线；moonshot-v1、k2.5 已下线） | 国内 `https://api.moonshot.cn/v1` / 国际 `https://api.moonshot.ai/v1`（key 按平台，不能混用）；platform.moonshot.cn 控制台建 key | 支持：**仅 Base64 或上传文件 `ms://<file_id>`，不支持公网图片 URL**；SVG 不支持；支持工具调用 / JSON Mode | 支持：需先上传（`purpose=video`）再 `ms://` 引用；所有视频合计 ≤500 秒；请求体 ≤100MB；mp4/mov/webm 等 | 1M 上下文；**思考默认常开**（low/high/max）；自动前缀缓存（`prompt_cache_options`）；图片/视频按分辨率与关键帧动态计 token；文档建议不要手动设 temperature/top_p |
| **Qwen（阿里云百炼）** | `qwen3.8-flash`、`qwen3.8-max`、`qwen3-vl-plus`、`qwen3.8-omni-flash` 等（以控制台为准） | 北京 `https://dashscope.aliyuncs.com/compatible-mode/v1` / 新加坡 `dashscope-intl`；百炼控制台建 API Key（`DASHSCOPE_API_KEY`） | 支持：Base64 Data URL / 公网 URL；`detail`：`high`/`low`/`auto`；`max_pixels` 可限像素；Qwen3.8/Qwen3-VL/Qwen-Omni 单图原始 ≤20MB，其他 ≤10MB；Data URI ≤20MB；宽高 >10px、长宽比 ≤200:1；多图 ≤256（URL）/ ≤250（Base64） | 支持：`video_url` 单文件（公网 URL/Base64；Qwen3.8 系列 2 秒–2 小时，qwen3-vl-plus 等 2 秒–1 小时；以模型为准）或 `video` 帧列表（4–8000 张）；**Qwen-VL 只理解画面，Qwen-Omni 还能理解视频音频** | `detail:high` 像素上限可达 16,777,216，`low` 上限 2,621,440；像素越多 token 越高，建议本地先压到合理尺寸；视频帧率 `fps` 0.1–10、默认 2 |
| **小米 MiMo** | `mimo-v2.6-flash`、`mimo-v2.6-pro`、`mimo-v2.6-pro-ultraspeed`（V2.5/V2-Omni 等旧名已下线或迁移，以控制台为准） | `https://api.xiaomimimo.com/v1`（OpenAI 兼容；另有 Anthropic 兼容）；mimo.mi.com/platform/console 建 key | 支持：Base64 或公网图片 URL；JPEG/PNG/GIF/WebP/BMP；单图 ≤50MB；支持多图；**无本地文件上传** | 模型页声明输入模态含视频（全模态理解） | 1M 上下文；结构化输出、工具调用、流式、思考参数（`extra_body: {"thinking":{"type":"disabled"}}`）；缓存命中价很低（Flash：命中 ¥0.02 / 未命中 ¥1 / 输出 ¥2 每百万 token）；文档较新，细节参数以实测为准 |

**结论**：图片输入四家都支持，所以都能进入本轮；视频能力三家有、DeepSeek 无，但本轮只登记不调用。

---

## 4. 供应商层与能力自动检测（V0）

### 4.1 数据模型

`ProviderProfile`（设置里保存非敏感字段，密钥单独加密）：

| 字段 | 说明 |
|---|---|
| `id` / `name` | `deepseek`、`kimi`、`qwen`、`mimo`、`custom` |
| `kind` | `OpenAiCompat`（四家与通用兼容均走这个；差异由 profile 参数声明） |
| `baseUrl` | 预设；Kimi 区分 `.cn` / `.ai`，Qwen 区分北京 / 新加坡 |
| `models` | 从 `/models` 拉取 + 目录合并；`defaultModel` |
| `keyRef` | 指向 DPAPI 加密的密钥槽（见下） |
| `params` | 能力开关：`detailStyle`、`omitTemperature`、`maxTokensField`、`thinkingParam`、`jsonMode`、`publicImageUrl`、`supportsVideoUrl` 等（不写死代码分支） |
| `enabled` / `roles` | 是否启用；充当 `actor` / `planner` / `textOnly` 哪些角色 |

**密钥**：`%LOCALAPPDATA%\ComputerUse\settings.json` 只保留非敏感字段；密钥用 .NET 自带 `ProtectedData.Protect(..., CurrentUser)` 存到 `secrets.dat`（每个供应商一个槽）。当前明文 `api_key` 首次加载自动迁移进 DPAPI 并从 json 删除；兼容读取 `DEEPSEEK_API_KEY` / `MOONSHOT_API_KEY` / `DASHSCOPE_API_KEY` / `MIMO_API_KEY` 环境变量（只导入一次，之后走密钥槽）。设置页只显示掩码与“已配置/未配置”。

**预设**四家 + 自定义：见第 3 节表格的地址与默认模型；自定义沿用现有 `base_url` 任一 OpenAI 兼容网关。

### 4.2 三层能力检测

1. **内置目录（先行、离线）**：随程序发布的模型能力表（带版本号），按 `provider + 模型 ID/家族` 匹配，给出 `Image / Video / Tools / Json / Thinking / Context / ImageLimits / DetailStyle`。第 3 节四家的已知模型都在表内；匹配不到则全标 `Unknown`。目录可随版本更新，不改代码结构。
2. **`/models` 发现（联网、轻）**：`GET {baseUrl}/models`（带 Bearer）拉取账号实际可用模型列表，与目录合并；不存在的模型不显示。
3. **图片探针（只对目录里未知或缓存过期的模型）**：
   - 发一次极小请求：本地生成 64×64 PNG（两个色块 + 一个数字）+ 文本「只回答：可」，`max_tokens` 4、非流式、不开启 JSON 模式；不发送任何屏幕截图。
   - 判定：2xx → `Image=Supported`；400 且报错含 image/vision/multimodal/不支持 等 → `Unsupported`；401/403 → `KeyInvalid`（不写成不支持）；429/5xx/超时 → `Unknown`（稍后再测，绝不猜）；其他 400 → `Unknown` 记下错误摘要。
   - 结果缓存到 `%LOCALAPPDATA%\ComputerUse\capabilities.json`：键为 `sha256(provider|baseUrl|model)`，存 `{image, source, checkedAt, code}`，TTL 14 天；模型或地址变更即失效；真实请求中若返回“不支持图片”的 400，自动翻回 `Unsupported` 并重新提示。
   - 默认开启，可在设置关闭（不影响目录判断）。
4. **视频能力（本轮只读目录，不做自动上传探测）**：Kimi/Qwen/MiMo 的判定来自官方文档目录；DeepSeek 标不支持；未知标 `Unknown`。不上传测试视频（各家格式/上传路径不同且本轮用不到）。以后启用视频/Live 时再加专门探针。

### 4.3 门禁与路由

- 选择模型时：`Image=Supported` 才允许作为**执行/规划（要画面的）模型**；`Unknown` → 提示「先检测（一次点击，约几秒）」；`Unsupported` → 禁用并说明「该模型不接受图片输入，不能用于桌面操作」；仅文本模型可留作非画面角色（文本摘要/意图分类），界面上标「仅文本」。
- 角色：`planner`（首轮目标/失败重规划，强模型）/ `actor`（常规单步，快模型）/ `fallback`（备选链）。初期可都指同一个 DeepSeek 模型，界面允许逐角色指定供应商+模型。
- **降级克制**：同一供应商内模型降级默认允许；**跨供应商自动切换默认关闭**（屏幕截图发到另一家是隐私决定）。开启时设置里明确文案「主供应商失败时，会把画面与任务发给备用供应商」。
- 界面（设置 → 供应商）：
  - 卡片：供应商名、密钥状态（已配置/未配置/无效）、`/models` 拉取的模型下拉、徽章「图片 ✓/✗/?」「视频 ✓（片段，Live 未启用）」「思考」「JSON」。
  - 按钮：「测试连接」「重新检测图片能力」「设为默认」。
  - 模型被禁用时给出原因，不让用户对着 400 猜。

### 4.4 迁移与兼容

- 读取旧 `settings.json`（`base_url`/`api_key`/`model`）→ 自动生成一个 `custom`（或按 URL 命中 deepseek）Profile，密钥迁入 DPAPI；旧字段保留只读一次后移除。
- 现有 130 项测试全部保留；新增预设/目录/探针判定/迁移的离线测试（本地 HttpListener 模拟 200/400/401/429）。

---

## 5. 图片输入模式优化（V1 + V2，重点）

### 5.1 现在代码里能直接看到的问题（证据）

| 位置 | 现状 | 影响 |
|---|---|---|
| `ModelClient.RequestAsync` | 所有图片固定 `"detail":"low"` | DeepSeek 的 `low` 会把图缩到 512×512；截图里的字、图标、价格更难看清，更容易点错。这是当前最大的清晰度浪费 |
| 同上 | 固定 `temperature: 0.0` | Kimi 文档建议视觉模型不要手动设 temperature/top_p；部分模型会拒绝或行为异常 |
| 同上 | 固定 `max_tokens: 1024/2048` | Kimi/MiMo 当前示例用 `max_completion_tokens`；`max_tokens` 在 Kimi 已标记弃用 |
| 同上 | 固定 `response_format: json_object`、`thinking` 只认 DeepSeek 确认的端点 | 其他供应商要么不支持、要么参数名不同；不支持时整步失败 |
| `Settings.cs` | 单一 `base_url/api_key/model`；密钥明文写 `settings.json` | 无法多供应商，安全风险 |
| `ModelClient.SystemPrompt` | `reason` 时把 `Reflection` 拼在 system 末尾 | 同一任务相邻步骤前缀变动，削弱 DeepSeek/Kimi/MiMo 的前缀缓存命中 |
| `Agent` 图片策略 | 每步都发「最近 1–2 帧 × 默认设置」，没有按供应商上限/缓存设计 | 换供应商后尺寸、质量、张数没有预算约束 |

### 5.2 清晰度策略（按供应商能力下放）

新增 `VisionPolicy`（每个 ProviderProfile/模型）：`maxWidth`、`jpegQuality`、`detail`、`maxPixels`、`maxImagesPerRequest`、`sendPreviousFrame`、`closeupQuality`。

| 供应商 | 默认 `detail`/处理 | 建议 `maxWidth` / 质量 | 备注 |
|---|---|---|---|
| DeepSeek `deepseek-flash` | 默认 **`auto`（≈original）**；省流档 `low` | 1280 / 60 | 文档：图自动缩到约 1300×1300 等效像素、每图 ≤1024 tokens；所以 1280 宽的原图并不超上限；`low`（512）只在“省流”设置或模型明确表示只需大致布局时可用 |
| Kimi `kimi-k3.1-*` / `k3` | 无 `detail` 参数，本地缩放 | 1280 / 60 | 动态按分辨率/关键帧计 token，图太大只是更贵没更准 |
| Qwen `qwen3.8-*` / `qwen3-vl-plus` | `detail:"high"` 但显式 `max_pixels` 限到约 1280×1280 量级 | 1280 / 60；`max_pixels≈1.6M` | `high` 最高可到 16M 像素，不设 `max_pixels` 会白烧 token；`low` 上限 2.6M、细节差，作为省流档 |
| MiMo `mimo-v2.6-*` | 无 `detail` 参数，本地缩放 | 1280 / 60 | 单图 ≤50MB；闪存版缓存命中价极低（¥0.02/M），适合做 `actor` |
| 通用自定义 | 能力未知时只发最小字段（url + 无 detail），失败再回退 | 1024 / 55 | 不向未知端点发送它可能拒绝的扩展字段 |

- 设置项「视觉精度」：**标准（默认，auto/high + 1280）** / **省流（low + 1024 + q55）**；`zoom` 特写仍走原始分辨率裁切（已有，质量 92）。
- 与 `zoom` 联动：标准档下大部分小字已可读；`zoom` 只在模型仍看不清时触发，不再靠“全屏低清 + 永远看不清”硬撑。
- 省流档用于对清晰度不敏感的批量/长任务；作为用户可见开关，而不是写死。

### 5.3 各家请求适配（参数白名单，不猜）

`ProviderAdapter` 统一组装请求，按能力表只发确定支持的字段：

| 项 | DeepSeek | Kimi | Qwen | MiMo | 通用兼容 |
|---|---|---|---|---|---|
| 图片载体 | `image_url: {url: data:...}` | 必须 Base64 data URL 或 `ms://file_id`（**不能公网 URL**） | `image_url` Data URL | `image_url` Data URL | data URL |
| `detail` | ✅ low/high/original/auto | ❌ 不发 | ✅ high/low/auto（另可 `max_pixels`） | ❌ 不发 | 未知不发 |
| `temperature` | 发送 0.0（现有行为） | **不发送**（文档建议不要手动设） | 发送 0.0 | 发送 0.0 | 发送 0.0 |
| 输出长度字段 | `max_tokens` | `max_completion_tokens` | `max_tokens` | `max_completion_tokens` | `max_tokens` |
| 思考关闭 | `thinking:{type:disabled}`（deepseek-flash） | 思考常开，不传关闭参数（用 `reasoning_effort` 按需降 low） | 按模型能力（能关才关） | `thinking:{type:disabled}` | 不发送 |
| `response_format` | json_object | json_object | json_object | json_object（结构化输出） | 能力未知→提示词约束；400 后降级 |
| 图片位置 | 用户内容数组；assistant 带图 400 | `content` 必须是数组（现有已是） | 数组 | 数组 | 数组 |
| 模型下线/迁移 | 旧 vision-exp 已下线，服务由 flash 承接 | K2 系列 12 月底下线，用 K3 系 | 以控制台为准 | V2.5 已下线，用 V2.6 | 目录版本化 + `/models` |

- 适配器内置一次性回退：若带可选字段返回 400 且报错指向该字段（如 detail/max_pixels/response_format 不支持），去掉该字段重试一次并写入能力缓存（`fieldNotSupported`），后续不再发。
- 错误分类沿用现有：429/5xx/超时 → 重试/备用；400 参数类 → 修参数/换适配；401/403 → 标记密钥无效并提示。

### 5.4 Token、缓存与成本

- **稳定前缀**：协议与系统提示保持字节稳定；`Reflection` 从 system 尾部移出为固定区块；任务/历史/OCR 一律在后面。DeepSeek 硬盘缓存、Kimi 自动前缀缓存、MiMo 前缀缓存（命中价仅 ¥0.02/M）都能吃到。
- **提示预算**：按供应商上下文与成本给 OCR/控件提示设字符上限（如 hints ≤5000 字、历史 ≤1200 字、帧 ≤2 张），避免长提示挤占图片预算；超出时按“当前窗口提示 > 最近动作 > OCR”优先级裁剪。
- **图片用量会计**：从响应 `usage` 取输入/输出 token（含缓存字段），按会话累计显示；估算每步图片成本（DeepSeek ≤1024/图；Qwen 按像素；Kimi 动态；MiMo 用 token 计），设置里给“每任务预算上限（token 或估算金额）”，超限提示。
- **图片张数纪律**：默认只发当前最新帧 + 必要时上一帧；`FrameEncoder` 静态帧复用继续；已请求过的放大特写不重复发；同一画面不重复上传。

### 5.5 速度（图片模式下，V2）

| 优化 | 做法 | 证据/收益方向 |
|---|---|---|
| 流式提前派发 | `stream=true` 时，`ActionReply` 边收边检测 JSON 配平，完整即解析校验派发，不等 `[DONE]` | 现读到流结束才 `Plan.Parse`；每步省一次收尾等待 |
| 事件驱动等待 | 第步末尾固定的 `settleMs`（45–600 ms）与 `Task.Delay` 改为 `SceneMap` 变化事件 + 最小间隔 + 上限 | 现有采样已能逐像素判变化；等待只在真的没变化时发生 |
| 动作微批 | 模型可一次返回 ≤3 个现有动作（`batch`，白名单：click/type/key/scroll/fill/wait；禁 ask/done/watch/需审阅动作）；本地逐条执行、每条前重新校验目标，失败立即停并回报 | 当前每步一轮；表单/连续输入类任务轮次 −30% 以上（估算），每轮少一次传图 |
| 角色路由 | `planner` 强视觉模型只做首轮与重规划；`actor` 快模型（如 MiMo Flash / DeepSeek Flash）做常规步；预算上限 | 减少强模型调用；同类依据见 v1 |
| 本地直达 | 现有滚动、编号直选、显示/隐藏编号；扩展“点击唯一同名可见控件”“输入框已聚焦时说输入文字”“打开白名单应用” | 不请求模型，毫秒级 |
| 失败升级 | 同一目标连续 2 次被 `TargetChanged`/核对失败 → 自动切 `planner` 强模型或请求 `zoom`，而不是同级重试 | 现有重试只换提示；用更强视觉/更清晰图解决根因 |

### 5.6 图片模式的“智能”小改进

- `zoom`（已实现）保留：在标准档下触发率会下降，但仍是小字/图标兜底。
- OCR（已有，可选）与控件提示是文本侧证据：对 DeepSeek 这类每图 ≤1024 token 的模型，文本提示并不输图片；提示里保留“控件名+坐标、窗口标题、链接、证据”，让模型少靠猜。
- `expect`（预期变化）与 `done` 证据核验保持现状，不因换供应商放松。

---

## 6. 分期计划与验收

| 期 | 内容 | 主要文件/新增 | 验收 | 估算 |
|---|---|---|---|---|
| **V0 供应商底座 + 检测** | 四家预设 + 自定义；`ProviderProfile`、`secrets.dat`(DPAPI) 与旧配置迁移；`/models` 拉取；内置能力目录；图片探针与缓存；设置页供应商卡片/测试/检测/禁用提示；角色选择 | 新 `Providers/`（Profile、Registry、Secrets、Capabilities、Probe）；改 `Settings.cs`、`SettingsWindow.cs` | 130 项旧测试通过；新增目录/探针/迁移/门禁测试；DeepSeek key 自动迁移且可用；无 key 供应商显示未配置不报错；无图模型不能选为执行模型 | 2–3 d |
| **V1 图片适配** | `ProviderAdapter` 参数白名单；`VisionPolicy` 标准/省流；DeepSeek `low`→`auto` 默认；Kimi 去 temperature / 用 `max_completion_tokens`；Qwen `max_pixels`；稳定前缀；提示预算；用量计数 | 改 `ModelClient.cs`；新 `Providers/Adapter.cs`、`VisionPolicy.cs`；`Agent` 读策略 | 四家各自 mock 请求格式断言通过；真实 DeepSeek 小图/大图对比；任务成功率不降、标准档清晰度提升；省流档 token 下降 | 2–3 d |
| **V2 图片模式速度与智能** | 流式提前派发；事件驱动等待；`batch` 动作微批及执行器守卫；角色路由 + 同供应商降级 + 可选跨供应商；本地直达扩展；失败升级（zoom/强模型）；预算上限 | 改 `Agent.cs`、`ActionReply.cs`、`ModelClient.cs`、`Settings.cs`；新 `BatchExecutor.cs` | 基准任务（表单、整理、检索、追问、编号）耗时降 20–35%（目标，先测基线）；成功率不降；微批失败能停下回报；130+ 测试通过 | 3–5 d |

**总计约 7–11 人日（估算）。** 建议顺序：V0 → V1 先让四家都能稳定使用图片输入，再做 V2 提速。V2 的微批/路由可用开关逐项打开，逐项看指标。
**后续（不在本轮）**：Live 双工（原 v1 方案，需要实时协议、音频回放、打断与隐私开关，另排 5–8 人日）；工作流学习/长期记忆/屏幕字幕。

**验收口径（先测基线再定数值）**：
- 能力检测：四家已知模型的图片/视频判定与官方文档一致；未知模型探针路径正确（成功/不支持/密钥无效/限流不误判）；缓存过期可重检。
- 图片输入：DeepSeek 默认 `auto` 后含小字截图的识别正确率提升（A/B ≥ 10 个预设任务）；省流档图片 token 明显下降而成功率不降。
- 延迟：V2 后同任务总耗时相较 V0 基线下降目标 20–35%；单次模型 RTT 不劣化。
- 回归：`test.cmd` 全部通过；新增本地回环测试不发真实 key、不把截图发到测试外。

---

## 7. 风险与注意

| 风险 | 说明 | 缓解 |
|---|---|---|
| 各家参数不一致/文档滞后 | 同一字段有的必填、有的会 400（detail、temperature、max_tokens、response_format、thinking） | 参数白名单按能力下发；400 指向可选字段时去字段重试一次并缓存；每家 mock 契约测试 |
| 探针误判 | 429/5xx 被当成“不支持图片” | 只有明确 2xx/明确 400 才写 Supported/Unsupported；其余 Unknown 待重试；真实请求再校准 |
| Kimi 平台/模型迁移 | `.cn` 与 `.ai` key 不通用；K2 系 12 月底下线 | Profile 区分平台；目录标下线模型并提示迁移到 K3 系 |
| Kimi 思考常开 / MiMo 参数较新 | 延迟、成本偏高；MiMo 细节可能和文档有差 | Kimi 用 `reasoning_effort` 降档或只在 planner 用；MiMo 最小字段先跑通再扩展，以实测为准 |
| 跨供应商降级隐私 | 截图可能被发到另一家 | 默认仅同供应商内切换；跨供应商需显式开启并文案说明 |
| DeepSeek `auto` 后 token 增加 | 从 512×512 升到原图，每图上限 1024 tokens | 上限已知（每图 ≤1024），总提示有预算；提供省流档与每任务预算；实测 A/B 后再定默认 |
| 图片太清晰导致慢/贵 | Qwen high 最高 16M 像素、Kimi 动态计 token | 本地统一压到 1280 宽 + 质量 60；Qwen 设 `max_pixels`；只按需 zoom |
| 供应商模型下线频繁 | 2026 年已见 K2/V2.5 下线 | 模型目录版本化 + `/models` 动态合并；启动时提示已下架模型 |

---

## 8. 要你确认的三件事

1. **其他三家的 key**：Kimi（注意 `.cn` 还是 `.ai` 平台）、Qwen（百炼，北京/新加坡）、小米 MiMo——现在已有哪家？没有也没关系：V0 先把选项与检测做好，未配置的显示“未配置”，之后填 key 即启用。DeepSeek 现有 key 可直接自动迁移。
2. **默认视觉精度**：标准档（推荐：DeepSeek `auto` 原图级、Qwen high+限像素、1280px/q60）还是省流档（`low`/1024px/q55）？我建议默认标准，设置里可切省流。
3. **跨供应商降级**：默认只允许同一供应商内模型切换；是否允许主供应商失败时自动把画面发给备用供应商？（默认关闭，隐私稳妥）

确认后我从 V0 开始；每期结束给能力矩阵、请求格式断言结果和基准耗时/用量对比。

---

## 9. 参考来源（查询于 2026-12-24）

- DeepSeek 图像理解：`https://api-docs.deepseek.com/zh-cn/guides/vision`（图像格式、三种传入方式、detail、token 上限/限制）
- Kimi 视觉模型：`https://platform.moonshot.cn/docs/guide/use-kimi-vision-model`；模型选择：`https://www.kimi.ai/zh-hant/help/kimi-api/api-model-selection`
- Qwen OpenAI 兼容：`https://help.aliyun.com/zh/model-studio/qwen-api-via-openai-chat-completions`；模型限制：百炼控制台/帮助文档
- 小米 MiMo 图片理解：`https://mimo.mi.com/docs/zh-CN/quick-start/usage-guide/multimodal-understanding/image-understanding`；模型页：`https://mimo.mi.com/models/zh-CN/mimo-v2.6-flash`；控制台：`https://mimo.mi.com/platform/console`
