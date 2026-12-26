# 中英文朗读

桌面新合成统一使用 MiMo `mimo-v2.5-tts`。根据实际朗读的文字指定标准普通话、自然美式英语或原文语言。音色、语速和音量随请求传递。划词朗读直接将选区文字作为合成输入，单词或短语正常读一遍。译文、整句等明确操作仍可使用朗读指令。

桌面和网页的划词朗读只播放当前选区，选区内的公式仍按数学读法朗读。来源句或段落用于释义、制卡和判断历史读音是否适用。新选区仅复用本版生成的、与选区内容相符的录音。旧录音保留在历史中供明确重播。

自动英文朗读继续保留原先的过滤规则；手动选择音色时，中英混合材料仍按原文顺序朗读。两种路径的指令均依据实际送去合成的文本确定。

新录音缓存按模型路由和朗读参数区分。历史重播继续核验并播放原录音，包括两种旧缓存格式。明确重新朗读才生成新录音。共享 MimoTTS 客户端优先按完整句子切分长材料，其次使用分句标点和空格。

桌面 helper 使用已有的 MiMo 凭据。语境查词固定使用网站当前的 DeepSeek `deepseek-flash` 文本服务，使用桌面的 DeepSeek 凭据；不随制卡模型切换。旧的 `marin`、`cedar` 等不兼容音色会映射到 MiMo 的默认音色。模型错误由对应的朗读操作报告。

离线回归：`KnowledgeClipper.SpeechUsage.Tests` 与 `KnowledgeClipper.LanguageHistory.Tests`，均已接入维护检查。

真实合成检查在仓库根目录运行已构建的 `KnowledgeClipper.SpeechUsage.Tests.dll --pronunciation <新的 D 盘产物目录>`。用公开的中文与英文单词、句子核验实际模型，保存可试听 MP3 并验证解码。检查无需播放音频或打开用户草稿。

接口依据：[MiMo 官方语音合成文档](https://mimo.mi.com/docs/en-US/quick-start/usage-guide/audio/speech-synthesis-v2.5)。
