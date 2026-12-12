# Windows 桌面版

从 [Windows 发布记录](https://github.com/memoedu/KnowledgeClipper/releases?q=windows-v) 下载 `KnowledgeClipper-win-Setup.exe`。适用于 Windows 10 和 Windows 11 的 x64 系统。安装程序内含 .NET 运行时，缺少 WebView2 时会尝试安装。安装完成后可从「开始」菜单打开「零碎知识剪藏」。

要保存到 GraspMemoEdu，在「剪藏设置 → 导出」点击「打开网页授权」，登录接收账号并核对网页与桌面显示的配对码。问答卡可直接点击「保存到 GraspMemoEdu」。绑定后，使用默认设置的新材料会导入网站。可在「导出」中指定各模式的目的地，快捷保存使用同一设置。结果在网站「个人自由学习」查看。

桌面在 Windows 当前用户下加密保存剪藏授权。退出网站授权时所用的登录会话，或从网站「设置 → 零碎知识简藏」解除桌面授权后，可回到桌面重新绑定。已确认导入的草稿保留原账号，连接中断后可从同一草稿核对并继续。

桌面版运行时会检查并下载更新。右键托盘图标，选择「软件更新」，可以检查新版、关闭自动检查，或在操作完成后重启安装。更新包通过完整性校验后才会进入待安装状态。公开版默认把数据保存在 `%LOCALAPPDATA%\MemoEdu\KnowledgeClipperData`，升级只更换程序文件。如需自选数据目录，可在首次启动前将用户环境变量 `KNOWLEDGECLIPPER_DATA` 设为程序安装目录之外的绝对路径。

## 首次配置

从托盘打开「设置」。如果只做摘录，可以先配置目标知识库，再按需配置模型和语音。

| 功能 | 所需设置 |
| --- | --- |
| 划词取上下文、SVG 转换 | 安装 Node.js 并加入 PATH，或在设置中填入 `node.exe` 的完整路径。 |
| API 问答和制卡 | 在使用的模型供应商处开通 API，设置供应商、模型和凭据。Codex 问答另需已登录的 Codex 运行时或 WakeWire。 |
| Anki / RemNote 导出 | Anki 需安装并打开 AnkiConnect。RemNote 需安装项目的 [专用 host](../remnote-host/README.md) 和 [插件](../remnote-plugin/README.md)，再绑定自己的目标目录。 |
| 朗读和部分识图 | 在设置中配置 Python。朗读使用 ffplay 和 MimoTTS Python 适配器。MinerU OCR 使用已配置的脚本和凭据。 |
| 图片浮点「识」与 `Alt+O` | 使用支持 `--ocr` 的 [AnnotationCapture](https://github.com/Rowan-memoedu/AnnotationCapture) 和其中已设置的识别账号。默认发现正在运行的批注工具及本机维护安装。其他便携位置可用用户环境变量 `ANNOTATION_CAPTURE_EXE` 指定可执行文件的绝对路径。 |

截图或复制图片后，点浮点「识」，在当次图片上拖动框选。按 `Alt+O` 可打开相同页面并框选当前屏幕。松开鼠标后，批注工具按现有设置识别选区并复制结果。

「设置 → 浮点」为划词、复制文字和复制图片各提供一个列表。勾选控制显示，使用「上移」「下移」控制从左到右顺序。复制文字默认只显示「稍」。复制文件时用文件路径作为文字内容。点「稍」需要配套的新版 RemNote host 和插件，原文或原图直接进入根级「待处理队列」，条目之间保留空行。

按 `Ctrl+Alt+N` 或从托盘选择「录入待处理队列」，即可在小窗口中输入文字。`Enter` 换行，`Ctrl+Enter` 或「发送」将内容提交到同一个待处理队列。窗口在本地草稿保存后关闭，RemNote 导入失败时会打开原草稿供继续处理。

配置文件 `language-settings.json` 中对应的默认布局如下。数组顺序为从左到右，空数组关闭该情形的所有浮点。

```json
{
  "selectedTextDots": ["read", "excerpt", "later"],
  "copiedTextDots": ["later"],
  "copiedImageDots": ["excerpt", "ask", "ocr", "later"]
}
```

已有本机构建版的用户应先保留原程序和数据目录。公开安装版启动时使用自己的数据目录，旧数据可在退出旧版后由用户指定原目录接入。需要沿用旧版的外部服务时，在新版本中核对连接和路径。

## 维护者发布

1. 在待发布的已核验提交上，使用 `Prepare Windows release` 工作流构建发行资产，或使用 `build.ps1` 在本地输出一个全新 Windows 构建。构建用 .NET 8.0.424、Node 和 Python。构建输出和数据目录分开。
2. 使用固定版本的 Velopack CLI `vpk 1.2.161` 运行 `tools/New-WindowsRelease.ps1`，传入三段版本号、包含 `KnowledgeClipper.exe` 的构建目录、全新输出目录和 vpk 路径。脚本会换入公开默认配置，并检查启动所需的设置契约及更新包完整性。包只使用正式应用 ID `KnowledgeClipper`，并发布到 `win` 通道。
3. 在隔离环境完成首次安装和从上一版升级，再创建 `windows-v<版本>` 的 GitHub Release，指向已核验的提交。上传 `KnowledgeClipper-win-Setup.exe`、安装包的 `.sha256`、`releases.win.json` 及其引用的 `*-full.nupkg`。当前没有商业代码签名，发布说明须如实注明。网页依赖和公式运行时继续使用各自的标签。
4. 首次启用 GitHub Pages 时把发布源设为 GitHub Actions。公开 Windows Release 时，`Desktop download page` 会从 `main` 部署最高的已发布桌面版本。若由使用 `GITHUB_TOKEN` 的作业发布，则在 `main` 手动运行该工作流。发布后回读下载按钮、安装包、校验值和更新清单。

从源码运行的开发构建继续用现有部署入口。公开升级路径使用 Velopack，以发行清单中的版本为准，校验通过后替换程序目录。
