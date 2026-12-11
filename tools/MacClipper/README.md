# 零碎知识剪藏 · Mac 文件导入

适用于搭载 Apple 芯片的 Mac。解压后，在终端进入解压目录。首次执行用 `./knowledge-clipper bind` 打开浏览器。登录接收账号，核对八位配对码并点击「授权桌面导入」。终端显示账号名称后绑定完成。用 `./knowledge-clipper status` 检查当前账号。

```sh
./knowledge-clipper import "摘录.md"
./knowledge-clipper import "问题.png" "答案.md"
```

传入一个文件保存为摘录，传入两个文件按顺序保存为卡片正反面。支持 UTF-8 的 Markdown、纯文本和 PNG 截图。图片请作为单独参数提供。导入会使用网站的个人自由学习，同一份文件重复导入时核对原回执。授权存于 macOS 钥匙串。可从网站剪藏设置撤销授权。

网页或已安装的 GraspMemoEdu 应用也支持提问、制卡及摘录。在学习页用工具栏选择操作，然后按 Command + V 粘贴文字或图片，确认后使用共享编辑器。

## 从已验收的源码构建

在 Apple 芯片的 Mac 上用 .NET 8 SDK 运行 `tools/MacClipper/package.sh <新建输出目录>`。压缩包含单文件工具、本文和运行时许可。用 `knowledge-clipper --help` 核对程序，并通过配对和导入验收后，才能发布到同一已验收提交的 Mac 版本记录。
