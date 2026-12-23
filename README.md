# computer-use

一个面向 Windows 的桌面智能助手原型。它接收文字或语音任务，持续读取当前桌面截图，把截图发送给兼容 OpenAI Chat Completions 的视觉模型，再一次执行一个受约束的鼠标或键盘动作，然后回到屏幕反馈循环。界面提供暂停、停止、敏感动作确认和屏幕标注，目标体验接近“边看边做、随时接管”的桌面助手。

仓库从规划阶段起步，当前版本已经能在本机编译和启动。它不依赖 Python 包、Node 包或其他第三方安装程序。

## 已实现

- Windows 原生全屏截图
- 64×64 常驻悬浮麦克风按钮
- 右键菜单提供文字任务、设置和退出
- Windows 已安装语音识别器的中文听写入口
- 视觉模型接口，兼容 DeepSeek 和其他 OpenAI 风格的 /chat/completions
- 默认模型为 deepseek-flash，发送 OpenAI 兼容的 image_url 图像块
- 可选 SSE 流式响应。默认使用低延迟单次 JSON 响应，兼容服务支持时可打开流式开关
- 每次模型回复只允许一个动作，后台持续采样屏幕并把最近对齐帧送入模型
- 鼠标移动、单击、双击、右键、拖动、滚轮
- Unicode 文本输入和有限按键组合
- 任务状态、当前动作和模型备注日志
- guide、review、auto 三种动作模式
- 删除、发送、付款、提交、登录、授权、终端等敏感意图的复核
- 敏感动作确认弹窗，以及右键菜单中的暂停和停止控制
- 双击 Esc 立即停止当前任务
- 连续语音听写。麦克风保持开启时，每个识别到的短句都会作为新指令处理
- 任务完成、暂停、追问、错误和鼠标接管时的系统语音播报，可在设置中关闭
- Windows 原生麦克风 PCM 流采集，采用环形缓冲只保留最新音频块
- 可选 DeepSeek ASR 音频桥接。把最近的 PCM 窗口封装成 WAV，调用 `/v1/tools/asr` 后把转写文本送入任务循环
- `RealtimeSession` 实时会话层。每次只保留一个活动模型请求，支持用户中断、瞬时错误重连和延迟计数
- `RealtimeMediaWindow` 按屏幕时间戳对齐屏幕帧、音频帧和 ASR 文本
- `ContinuousAsrStream` 可取消的连续 ASR 循环。停止、Esc 和关闭聆听都会取消当前上传，临时转写错误会短暂退避后继续监听
- 悬浮按钮提示会显示实时会话状态，例如连接中、分析中、重连中、ASR 识别中和已中断
- 检测到真实鼠标移动或点击时自动暂停，忽略代理注入的鼠标事件
- 透明置顶标注层，标出模型要求点击或拖动的位置
- 严格 JSON 解析，拒绝重复字段、越界坐标、未知动作和未知按键
- 本地设置文件和基础单元测试
- 可替换 OCR 适配层。当前默认关闭，视觉模型直接读取截图

## 快速开始

项目已经使用本机现有的 .NET Framework 编译器，不会自动下载或安装依赖。

~~~powershell
cmd /c build.cmd
cmd /c test.cmd
cmd /c run.cmd
~~~

也可以直接运行 .build\ComputerUse.exe。

第一次启动后，屏幕右下角会出现一个小型麦克风按钮。右键按钮后选择“设置”，填写：

- 接口地址。DeepSeek 官方 OpenAI 兼容地址使用 https://api.deepseek.com
- API Key
- 模型名。默认是 deepseek-flash
- 视觉图片最大宽度。默认 1280，调小可以降低请求体和延迟
- 可选“使用 DeepSeek ASR 进行连续语音识别”。开启后不使用 Windows 语音识别器，而是按短 WAV 窗口调用 DeepSeek ASR
- 可选的系统提示词

配置保存在：

~~~text
%LOCALAPPDATA%\ComputerUse\settings.json
~~~

API Key 只写入当前 Windows 用户目录，不会提交到 Git。仓库也忽略 .env 和本地设置文件。

## 使用方式

1. 先保持 review · 敏感动作确认。
2. 左键点击悬浮麦克风按钮，进入连续聆听。每个识别到的短句都会自动作为任务执行，执行中也可以继续说下一条指令。
3. 需要文字指令时右键按钮，选择“输入文字...”，提交后开始执行。
4. 执行中按钮会变为橙色方块。再次左键、右键选择“停止当前任务”，说“停止”，或快速按两次 Esc，都可以立即停止。
5. 执行中移动真实鼠标或点击鼠标会触发“鼠标接管”，任务自动暂停。右键选择“继续当前任务”，或说“继续”恢复。
6. 对敏感动作仍会显示确认窗口，选择“确认执行”或“拒绝”。
7. guide · 只标注目标位置，不会注入鼠标和键盘事件。模型要求标注时会显示透明置顶标注层。

## 模型动作协议

模型必须返回一个 JSON 对象，不要包 Markdown。一次只返回一个动作。

~~~json
{"action":"click","x":512,"y":430,"note":"点击搜索框"}
~~~

坐标是截图区域内的千分比整数，左上角是 (0,0)，右下角是 (1000,1000)。支持的动作如下：

~~~text
click        x y
double_click x y
right_click  x y
move         x y
drag         x y x2 y2
scroll       x y delta
type         text
key          key
wait         ms
mark         x y，可选 x2 y2
watch
ask          note
done         note
~~~

可用按键包括：

~~~text
tab shift+tab enter escape space backspace delete
left right up down home end pageup pagedown
ctrl+a ctrl+c ctrl+v ctrl+f ctrl+z ctrl+s
~~~

涉及不可逆或对外发送的动作时，模型应返回 confirm:true。客户端在 review 模式还会结合任务、备注和输入内容做本地复核。

## 延迟设计

- 单个长连接复用 HttpClient
- 截图先缩放，再压缩为 JPEG data URL
- 视觉请求限制短输出和低温度
- 后台持续采样屏幕，模型每次决策使用最新截图，动作仍保持单步串行
- 实时会话层采用一个活动请求的串行门。暂停、停止、Esc 或鼠标接管会取消当前请求，暂停恢复后会重新观察屏幕，408、429 和 5xx 会自动重连一次
- 重连请求只保留最新屏幕帧，避免把失败前的旧画面重复上传
- 屏幕帧和音频帧按最近屏幕时间戳组成 1.2 秒对齐窗口，允许 250 毫秒音频尾部容差
- 记录请求完成延迟和响应头到达延迟，测试用本地延迟服务器验证这两项指标
- 默认采样间隔为 100 毫秒，可在设置中调整
- 图像块使用 `detail: low`、可调 JPEG 质量和短 JSON 输出，优先降低屏幕理解延迟
- 只把当前屏幕、任务、前一步动作和可选 OCR 文本送入模型

## 当前边界

- 当前 Windows 原生版只注入到与助手同等或更低完整性级别的窗口。管理员权限窗口可能拒绝输入。
- OCR 已抽象成适配层，当前构建默认返回空文本，避免引入新的安装依赖。视觉模型仍会直接看到截图。
- 当前任务循环最多 200 步，达到上限会暂停。
- 语音是本机连续听写入口，还没有持续唤醒词。
- 当前实现已经后台连续采样并发送最新压缩截图，并在本地持续采集 PCM 音频块。可选的 DeepSeek ASR 模式按短音频窗口转写，DeepSeek 端的动作决策仍使用图像接口。`RealtimeSession` 负责本地实时控制、取消、重连和延迟统计。没有把不存在的远端视频/音频输入端点伪装成已实现功能。
- DeepSeek ASR 官方接口是完整音频文件请求，不支持流式识别。因此这里采用约 0.8 秒新音频触发一次短窗口上传，延迟会高于本机语音识别，并且会产生额外 API 请求。
- 鼠标接管暂停已经实现。用户真实鼠标移动或点击会暂停任务，注入事件会被忽略。
- 没有实现跨会话历史、凭据管理、浏览器专用 DOM 操作或后台服务。
- 远程模型会看到发送的屏幕截图。不要在未确认的情况下把密码、验证码、私密文档或其他敏感内容暴露给远程模型。
- 用户可以随时停止，但程序不会自动判断所有第三方应用的业务风险。review 模式适合首次使用。

## 测试

测试覆盖 JSON 重复字段、动作边界、按键白名单、坐标映射、安全复核、本地设置、暂停门、鼠标接管、语音播报、音频缓冲、WAV 编码、屏幕音频对齐、连续 ASR 中断与错误恢复、DeepSeek ASR 上传、端到端模型请求、任务暂停恢复，以及实时会话的延迟、重连和中断：

~~~powershell
cmd /c test.cmd
~~~

测试通过时会显示：

未设置密钥时会通过 20 项本地测试。设置 `DEEPSEEK_API_KEY` 后会额外运行真实 API 集成测试，验证 `/models`、视觉 Chat Completions 和实时会话请求。再设置 `DEEPSEEK_ASR_INTEGRATION=1` 会调用真实 ASR 接口，完整运行通常显示 22 项通过。

PowerShell 中可以临时设置环境变量后运行：

~~~powershell
$env:DEEPSEEK_API_KEY = "你的密钥"
cmd /c test.cmd
Remove-Item Env:DEEPSEEK_API_KEY
~~~

## 代码结构

~~~text
src/Core/Json.cs          严格 JSON 解析
src/Core/Plan.cs          动作协议、坐标、安全复核
src/Core/Settings.cs      本地配置
src/Core/ModelClient.cs   OpenAI/DeepSeek 兼容接口
src/Core/RealtimeSession.cs 实时请求、取消、重连和延迟统计
src/Core/RealtimeMediaWindow.cs 屏幕、音频和 ASR 文本时间对齐
src/Core/ContinuousAsrStream.cs 可中断的连续 ASR 流
src/Core/ExecutionGate.cs 线程安全暂停门
src/Windows/Screen.cs     截图与图片编码
src/Windows/ScreenSampler.cs 后台连续屏幕采样与最近帧缓存
src/Windows/AudioStream.cs 原生 PCM 麦克风流和环形缓冲
src/Core/AudioWav.cs       PCM 窗口 WAV 封装
src/Core/DeepSeekAsrClient.cs DeepSeek ASR 文件接口
src/Windows/VoiceSpeaker.cs 系统语音播报
src/Windows/MouseTakeoverDetector.cs 鼠标接管检测
src/Windows/Win32.cs      鼠标、键盘和 Esc 监听
src/Windows/Ocr.cs        OCR 可替换适配层
src/Agent.cs              观察 → 决策 → 单步执行 → 反馈循环
src/UI/MainWindow.cs      悬浮麦克风按钮、语音入口和停止控制
src/UI/PromptWindow.cs    文字任务输入
src/UI/ConfirmWindow.cs   敏感动作确认
src/UI/AnnotationWindow.cs 透明置顶标注层
tests/Runner.cs           无第三方测试运行器
~~~

后续可以在不改变动作协议的情况下接入真正的 Windows OCR 适配器、唤醒词和远端音频多模态会话。
