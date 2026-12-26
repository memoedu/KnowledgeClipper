# 零碎知识剪藏

协作开发、Agent 提交与合并规则见 [CONTRIBUTING.md](CONTRIBUTING.md)。

Codex 问答已通过 WakeWire 托管原生连接；接口、部署和后续开发入口见 [WakeWire 接入说明](docs/wakewire.md)。原模型、图文消息、流式回复、停止、分叉、界面和导出合同保持不变。

Windows 悬浮式知识采集工具，支持划词朗读、图文提问、多轮问答与组合制卡，可保存到 GraspMemoEdu、Anki 或 RemNote。用户草稿、凭据、模型回合和学习库数据保存在运行环境。

[Windows 安装、更新与功能配置](docs/windows-distribution.md)

## 当前交付状态

新对话的 Sol 默认使用 `gpt-6.2-sol`；API 模型列表提供 6.2 Sol，保留旧 Sol 选项以兼容已保存的会话。文字和图片调用保留原推理强度、输出结构与导出规则。已有会话和历史请求不会因升级自动重放。

RemNote 独立连接支持 IPv4、IPv6 回环安装入口和 Origin:null 沙箱。随机凭据仅交付给受 RemNote frame-ancestors 限制的 iframe HTML，HTML 不开放 CORS；后台 WebSocket 继续校验凭据和原协议。插件使用 Blob Worker 维持原后台传输。2026-10-24 已核验真实连接与 SDK 响应，桌面包及既有制卡数据沿用原部署。

2026-10-19 核对的现役桌面包为 `D:/Artifacts/KnowledgeClipper/image-link-20261019/release-final/RemNoteQuickClipper.Desktop/Release/net8.0-windows/win-x64`。实际进程、桌面快捷方式和 `Personal Tool - KnowledgeClipper` 计划任务均已指向此包。复制明确的图片链接可显示现有图片浮点，静态 SVG 在本地转换；普通网址与原生剪贴板图片沿用原规则。此前表格、预览定位、整合制卡和 Tab 功能保留。RemNote 专用服务仍使用 `performance-20261016/remnote`，HTTP/WS/安装服务分别为 43111/43112/43113。路径是本机部署事实，其他机器按其安装配置核对。

- [图片链接与普通复制回归](D:/Artifacts/KnowledgeClipper/image-link-20261019/validation.md)：172 项剪贴板/浮点检查、140 项实际桌面流程回归与用户 SVG 实际下载转换通过；1,288 份既有数据与配置原字节保留。
- [表格预览与双端导出](D:/Artifacts/KnowledgeClipper/tables-20261018/validation.md)：五种宽度无单元格重叠，双端真实导入及回读、Anki 原生复习器、300 项聊天检查、17 组业务回归和 28 项界面回归通过；1,206 份既有数据与配置原字节保留。
- [重复点击预览修复](D:/Artifacts/KnowledgeClipper/preview-repeat-20261018/validation.md)：内容不变时每次点击均重新定位，28 项界面检查通过；卡片数据及撤销历史保持。
- [整合对话重试与智能多卡验收](D:/Artifacts/KnowledgeClipper/chat-integrate-20261016/validation.md)：空卡整合全部对话，有选材或手工稿时聚焦当前内容并参考跨 Tab 上下文；自动判断张数，支持补充要求指定数量。293 项 Chat、19 项整合界面、27 项 Tab、25 项综合界面及 18 组业务回归通过；真实 API/Codex 和 RemNote/Anki 多卡导出、丢回执恢复通过，1,137 份既有数据与配置字节未变。
- [Tab 关闭、撤回和拖拽验收](D:/Artifacts/KnowledgeClipper/tab-controls-20261016/validation.md)：249 项 Chat、27 项专项界面、18 组业务回归及综合聊天界面通过；原生鼠标拖拽和 Ctrl+Z、连续十轮焦点检查、关闭后来源保留、在途关闭及重开恢复均验证。
- [同页分叉 Tab 与共享卡片验收](D:/Artifacts/KnowledgeClipper/chat-tabs-20261016/validation.md)：从消息分叉或新建空白 Tab，跨分支选材到同一卡片，输入和回复各归原对话；真实 Codex/API 分叉、双端四图导出与回执丢失恢复、专项及综合界面通过。
- [此前性能优化验收](D:/Artifacts/KnowledgeClipper/performance-20261016/validation.md)：优化历史读取/排版、旧制卡记录重开和双端导入；原功能与格式保持。
- [最新批注书面化修复与真实验收](D:/Artifacts/KnowledgeClipper/annotation-formalize-fix-20261015/validation.md)：缺失历史来源不再使辅助操作在发送前报错；保留保存的正文、双面批注及原来源编号。
- [Mermaid 双端原生显示验收](D:/Artifacts/KnowledgeClipper/mermaid-chain-20261015/validation.md)：聊天、预览、RemNote widget 与 Anki 离线矢量图链路共用源码。
- [问答日期目录与后台定位验收](D:/Artifacts/KnowledgeClipper/question-dated-import-20261015/validation.md)：保留类型精确绑定、当日目录、普通摘录顺序及空行规则，冻结旧路径不迁移。
- [全部发布与验收历史](docs/release-history.md)：只用于追溯，不作为当前运行路径或跨任务授权。

当前包包含各轮已经验收的聊天、同页分叉、Tab 关闭/恢复/排序、共享卡片、历史、批注、撤销/重做、补充要求和双端导出修改。源码、部署与验收分别留痕；本轮证据见[图片链接验收](D:/Artifacts/KnowledgeClipper/image-link-20261019/validation.md)，此前代码整合见 [收尾记录](D:/Artifacts/KnowledgeClipper/closeout-20261016/closeout.md)。

## Mac 上的文件导入

Apple 芯片的 Mac 可以用[文件导入工具](tools/MacClipper/README.md)绑定 GraspMemoEdu，将本机 Markdown、文本或 PNG 导入个人自由学习。网页剪藏的问答和制卡也可在安装后的网页应用中使用。

## 使用与设置

在「设置 → 导出对象」绑定 GraspMemoEdu 后，勾选「完整新卡自动保存到网站」。新卡优先进入该账号的个人自由学习，单独的原文摘录仍按模式导出，「稍」仍进待处理队列。关闭选项可恢复原来的模式目标。已确认的历史导入不重发。

问答卡两面写齐后自动保存，修改原卡保留复习进度。展开「网站卡片 · 注记与注释」可分别填写记忆点共用提示和本题解释，翻面后依次显示。两面的批注仍跟随各自正文。连接失败时保留草稿和原账号，点击「立即同步到网站」核对回执。配置示例见[个人牌组格式](docs/personal-decks.md)。

「提取记忆点制卡」与网站共用知识结构提取和出题规则。生成前可选择「应用」或「记忆」，默认应用；在「设置 → 采集与练习」设置每个记忆点的默认制卡数量，默认 3 张，范围 1–10 张。展开层级查看记忆点的各张题目与答案，生成后类型、数量及所选记忆点与该次导入回执绑定，失败时沿用原草稿。应用与记忆可分别生成并导入。记忆类生物题可使用真实实验、生命过程与现象提取术语、观察结果及机制，选择、填空、配对和排序等题型应与所练关系相符。应用题也可要求解释证据和预测结果。命题情境参考[浙江省教育考试院](https://www.zjzs.net/art/2025/1/10/art_31_10738.html)和[北京教育考试院](https://www.bjeea.cn/html/ksb/gaozhaozhuanban/2025/0604/87121.html)。

桌面直连 OpenAI Responses 时，收到余额耗尽错误即用 DeepSeek 续跑。图像使用 `deepseek-flash`，高推理纯文字使用 `deepseek-v4-pro`。流式正文、结构化内容和图片沿用原有验证，已有部分回复的请求继续保留原回执。OpenAI 从 `OPENAI_ENV_FILE` 或本机外部 `.env.local` 读取凭据，DeepSeek 优先用剪藏专用凭据。

- Windows 默认选中文字显示「读、摘、稍」，复制文字只显示「稍」，复制图片显示「摘、问、识、稍」。在「设置 → 浮点」的三个列表中，分别勾选和上下移动动作，列表从上到下对应浮点从左到右。全部取消勾选即可关闭该情形的浮点。
- 点「稍」把当次原文或原图追加到 RemNote 根级 Document「待处理队列」。内容直接写在文档下，每次末尾保留一个同级空行。此功能需要同版的 RemNote host 和插件。
- 按 `Ctrl+Alt+N` 打开「录入待处理队列」，`Enter` 换行，`Ctrl+Enter` 发送。输入的文字沿用浮点「稍」的待处理队列。也可从托盘打开这个窗口。
- 浮点出现在指针右下方，屏幕边缘处向左或向上避让。点「识」在批注工具中对本次图片框选识别。按 `Alt+O` 可直接框选当前屏幕。
- 复制 PNG/JPEG/GIF/BMP/SVG 图片直链，下载完成后显示同一图片浮点；普通网址不探测，真实剪贴板图片始终优先。SVG 原文件与来源随图片操作保存在本地，进入既有流程的是 PNG；不改写剪贴板。
- 图文输入进入同一问答页。图片浮点「问」按配置的 API 快捷问模型发送一次，保留草稿供继续问答。
- 多轮消息可选入卡片正反面，保留原始 Markdown、公式、图片与 Mermaid。双面正文和批注支持独立或全部书面化、图转文字、补充图片、预览、撤销及重做。
- “整合对话”在卡面与选材均空时使用全部保留对话；有选材或手工内容时以其为重点，参考对话补足上下文。模型按知识目标判断张数，也可在补充要求中指定 1 至 20 张；停止或超时后 API 辅助请求可在原页面明确再次生成，旧输入和部分输出保留，Codex 不确定回合继续按原身份核对。
- 消息旁第五个按钮为“分叉”；原对话和分叉用左侧顶部 Tab 切换，末尾“＋”和右上“新建对话”均在同页创建空白 Tab。所有 Tab 共用右侧卡片，可跨分支选材；关闭重开恢复原状态。
- Tab 支持点 × 关闭和拖拽排序；在 Tab 栏按 Ctrl+Z 可逐次撤回关闭，也可点加号左侧的撤回按钮。关闭保留卡片来源，排序与关闭历史随草稿保存；输入框和卡片区继续使用各自原有撤销。
- 问答历史按会话归组；导出子卡保留各自冻结身份。旧记录重开不自动生成或导入。
- Anki 背面保留完整正面及分割线，精确旧托管模板可升级，自定义模板不覆盖；RemNote 按类型/模式与日期组织，核验后后台打开页面并选中正文。
- 设置中的模型、语音、上下文和导出目标通过应用界面维护；内置规则在 `modes`，个人覆盖和运行数据在 `D:/AppData/KnowledgeClipper`。

先看[现行完整流程](docs/workflow-overview.md)，了解采集、问答、制卡、导入与历史恢复。完整用法、设置文件、连接恢复、导出合同见 [问答与组合制卡](docs/chat-workflow.md)。RemNote 产品集成使用[专用 host](remnote-host/README.md)及[独立插件](remnote-plugin/README.md)，不依赖 MCP。

## 构建与验证

需要 Windows、.NET 8 SDK、Node/npm、WebView2 Runtime。当前本机 .NET 位于 `D:/Applications/RemNoteQuickClipperRuntime/dotnet-sdk-8.0.424/dotnet.exe`。

```powershell
pwsh -NoProfile -File ./build.ps1 -BuildOutput D:/Artifacts/KnowledgeClipper/build -BuildCache D:/Caches/KnowledgeClipper/build
```

构建包含离线前端、Mermaid 组件及依赖许可；禁止覆盖正在运行的输出。输出入口是 `<BuildOutput>/RemNoteQuickClipper.Desktop/Release/net8.0-windows/win-x64/KnowledgeClipper.exe`。Codex 登录运行时由 `tools/Install-CodexChatRuntime.ps1` 安装；凭据使用原生登录，不写入仓库。

测试先构建项目，再运行准确 DLL；Windows 长任务使用既有超时包装。常规回归在 `tests`，前端真实验收使用 `tools/Invoke-IsolatedDesktopTest.ps1` 的隔离桌面。host/plugin 各自运行 `npm test`；插件另运行 `npm run typecheck`。真实模型、Anki 与 RemNote 验收仅使用独立公开样本，保留原身份与失败回执，不以删除回执重跑未知请求。

## 网站中的浮点操作

GraspMemoEdu 复用 `workflow` 中的浮点路由、选区、语言卡、摘录和问答编辑器。`web/floating` 将该程序集发布为浏览器可运行的 WebAssembly，`web/chat` 同时为 WebView2 和网页构建卡片编辑器。网站宿主提供当前账号的存储和模型连接。网页问答、卡片和批注在后台保存草稿。连续输入时，同一字段排队等待写入的内容只保留最新值，保存期间可继续输入和使用中文输入法。

代码助手可以把已完成的对话作为「问」工作区的初始消息。打开已有对话时直接使用共享卡片编辑器，不自动发送新问题。代码选区使用同一工作流验证挖空范围，并以原始文本片段保留代码标点和缩进。

划词朗读只播放当前选区。选区内的公式按数学读法朗读。来源上下文继续用于释义和制卡，卡片和摘录保留可编辑的 LaTeX。公式朗读按需加载 KaTeX 和 MathCAT 的中英文规则。桌面用 Node 调用相同模块。

桌面和站点划词语音只使用 MiMo `mimo-v2.5-tts`，直接合成所选文字。语境查词只使用网站当前的 DeepSeek `deepseek-flash`。桌面音色、历史录音兼容和真实模型验证见[中英文朗读](docs/pronunciation.md)。

桌面构建继续使用 `build.ps1`。它按 `web/math-speech/runtime-lock.json` 校验数学朗读运行文件。离线构建可用 `KC_MATH_MODULE_DIR` 指定已下载的同版本模块。使用锁定的 Rust 和 wasm-bindgen，在已安装 `wasm32-unknown-unknown` 目标的平台可执行 `python tools/math_runtime.py <输出目录> --build <编译缓存目录>` 从源重建。

主分支的共享工作流变更由 Floating browser release 构建并发布同一提交的包和设置清单。手工构建时先构建 `web/chat`，再执行 `dotnet publish web/floating/KnowledgeClipper.Browser.csproj -c Release -p:RuntimeFrameworkVersion=8.0.30 -o <发布目录>`。用 `python tools/package_floating.py <发布目录>/wwwroot <聊天构建输出> <输出目录>/knowledge-clipper-web.zip` 打包。使用 `dotnet run --project tools/ExportFloatingCatalog -c Release -- modes <输出目录>/clipper_catalog.json` 生成同一提交的设置与模式清单。

白板解惑在浏览器主对话中加载专用系统提示词。桌面和站点的共享制卡按完整学习目标提取，一个连续证明保留在一个组块，核心记忆点考查整条推导。站点更新时用同一源码版本构建 `tools/StudyCardAuthoring`，与浏览器包及模式清单配套部署。

网站浮点从共享目录读取快捷开关。快捷操作在后台运行同一个工作流，普通操作和失败后打开的草稿使用原编辑器。新设置沿用一句来源上下文，已保存的上下文选择继续生效。

网页包的问答附件通过浏览器生成的 `blob:` 地址预览。打包时使用网页宿主的图片策略，桌面构建继续使用 WebView 的虚拟图片地址。

## 数据与恢复边界

- 用户数据位于 `D:/AppData/KnowledgeClipper`，源码、缓存和产物分别位于 `D:/Projects`、`D:/Caches`、`D:/Artifacts`；误放的测试回执可恢复归档到 `D:/Quarantine`。
- `Unknown` 必须先核对原身份；导入不确定时不能重新添加或改为新来源。已经确认的目标、内容与日期不随设置或重试漂移。
- 更新沿用原计划任务、快捷方式与服务端口，切换前检查活动请求并保存基线、任务和回滚入口。当前正在使用的应用重启遵循用户的会话授权。
- 回滚只恢复已核对的程序/任务配置；保留新草稿、媒体及 journal，不删除远端卡片、不用旧版重发新结构。
- 旧包、失败证据和回滚材料保留用于复核；Git 只保存源码、提示词、依赖锁、测试和文档。

工程约束见 [AGENTS.md](AGENTS.md)；第三方许可在 [licenses](licenses/) 及构建生成的 notices 中。
