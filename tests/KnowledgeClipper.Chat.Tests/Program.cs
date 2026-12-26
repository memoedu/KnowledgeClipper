using System.Net;
using System.Text;
using System.Text.Json;
using KnowledgeClipper.Workflow;

var repo = args[0]; var output = args[1]; Directory.CreateDirectory(output);
var checks = new List<string>();
void Check(bool value, string name) { if (!value) throw new Exception(name); checks.Add(name); }
void Reject(Action action, string name) { try { action(); } catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or FileNotFoundException) { checks.Add(name); return; } throw new Exception(name); }
var defaults = Path.Combine(repo, "modes", "chat"); var overrides = Path.Combine(output, "unit-fixture", Guid.NewGuid().ToString("N"));
var config = new ChatConfigurationLoader(defaults, overrides);
var session = new ChatSession { Model = "fixture" };
var chatModes = Path.Combine(repo, "modes", "chat");
var tutorRules = new ChatConfigurationLoader(chatModes, Path.Combine(output, "overrides"),
    ["profiles/whiteboard-tutor.md", "profiles/whiteboard-selection.md"]);
var tutorTurn = tutorRules.Freeze(session, "所选定理", []);
Check(tutorTurn.Instructions.Contains("直接给出所求答案") && tutorTurn.Instructions.Contains("针对所选内容")
    && tutorTurn.ModelInput == "所选定理", "白板说明只进入主对话的系统消息");
Check(!tutorRules.Freeze(session, "制卡", [], "integrate").Instructions.Contains("白板解惑")
    && !new ChatConfigurationLoader(chatModes, Path.Combine(output, "overrides"))
        .Freeze(session, "正常问答", []).Instructions.Contains("白板解惑"),
    "普通问答和制卡辅助动作不使用白板提示词");

var proof = "设 n 为奇数，令 n=2k+1，则 n²=4k(k+1)+1，故 n² 也是奇数。";
var request = StudyCardAuthoring.Plan(proof, "math", "zh", wholeBlock: true);
// Keep the standalone shared module covering the website's complete 13-subject registry without a sibling checkout during CI.
var websiteSubjects = new[] { "math", "physics", "chemistry", "biology", "ml", "pl", "se", "cs", "english", "japanese", "chinese", "linguistics", "economics" };
var subjectRules = StudyCardAuthoring.Plan("学习材料", null, "zh").Instructions.Split('\n')
    .Where(line => line.StartsWith("- ", StringComparison.Ordinal) && line.Contains('：'))
    .Select(line => line[2..line.IndexOf('：')]).ToHashSet(StringComparer.Ordinal);
Check(subjectRules.SetEquals(websiteSubjects.Append("general")) && websiteSubjects.All(subject =>
{
    using var selectedPlan = JsonDocument.Parse(StudyCardAuthoring.Plan("学习材料", subject, "zh").Input);
    return selectedPlan.RootElement.GetProperty("subject").GetString() == subject;
}), "共享学科规则严格覆盖网站全部 13 门学科及通用规则");
using var planInput = JsonDocument.Parse(request.Input);
Check(planInput.RootElement.GetProperty("wholeBlock").GetBoolean()
    && request.Instructions.Contains("连续推导只占一个记忆组块"), "完整内容块传给共享制卡规则");
var derivation = new { subject = "math", group = "奇数的平方", groupSummary = "代入奇数的定义并整理。",
    title = "奇数平方的证明", knowledge = proof, reason = "练习用整数表示奇偶性。",
    evidence = "令 n=2k+1", priority = "recommended", kind = "card", target = "derivation" };
var optional = new { subject = "math", group = derivation.group, groupSummary = derivation.groupSummary,
    title = "逆向判断", knowledge = "若 n² 为奇数，可以用偶数的平方仍为偶数证明 n 为奇数。",
    reason = "用逆否命题判断。", evidence = "n² 也是奇数", priority = "optional", kind = "card" };
string ProofPlan(params object[] candidates) => JsonSerializer.Serialize(new { wholeProof = true, candidates });
var proofPoints = StudyCardAuthoring.ReadPlan(ProofPlan(derivation, optional), proof, 0, "math");
Check(proofPoints.Count == 2 && proofPoints[0].Target == "derivation" && proofPoints[0].Knowledge == proof
    && proofPoints[1].Priority == "optional", "完整证明保留单个核心记忆点与少量补选点");
Reject(() => StudyCardAuthoring.ReadPlan(ProofPlan(derivation, optional with { group = "拆出另一组" }), proof, 0, "math"),
    "拒绝拆组的完整证明");
Reject(() => StudyCardAuthoring.ReadPlan(ProofPlan(derivation, optional with { priority = "recommended" }), proof, 0, "math"),
    "拒绝把补选知识设作证明核心点");
string ProofQuestion(string grading) => JsonSerializer.Serialize(new { questions = new[] {
    new { key = "a1", front = "证明奇数的平方仍是奇数。", answer = proof, explanation = "整理为偶数加一。",
        interaction = new { version = 1, type = "text", grading } }
} });
Check(StudyCardAuthoring.ReadQuestions(ProofQuestion("semantic"), [proofPoints[0]]).Single().Answer == proof,
    "证明题保留完整作答目标");
Reject(() => StudyCardAuthoring.ReadQuestions(ProofQuestion("exact"), [proofPoints[0]]), "完整证明采用开放复现");
var poemMaterial = "春眠不觉晓，处处闻啼鸟。";
var poemPlan = StudyCardAuthoring.Plan(poemMaterial, "chinese", "zh");
using var poemInput = JsonDocument.Parse(poemPlan.Input);
Check(poemPlan.Instructions.Contains("原文措辞记忆点") && poemPlan.Instructions.Contains("不能只有意象、情感或表达效果等文学赏析点")
    && !poemInput.RootElement.TryGetProperty("cardMode", out _), "提取阶段独立保留原文默写目标且不区分制卡模式");
var poemRecall = new { subject = "chinese", group = "春晓", groupSummary = "以春日晨起情景写春。", title = "春日晨起诗句",
    knowledge = "春眠不觉晓，处处闻啼鸟。诗句写春眠未觉天明、醒来处处鸟鸣的情境。",
    reason = "准确记忆与理解诗句。", evidence = poemMaterial, priority = "recommended", kind = "card", codeLanguage = (string?)null, target = (string?)"source_wording" };
var poemAnalysis = poemRecall with { title = "春晓的听觉描写", knowledge = "诗人以清晨鸟鸣表现春日生机。", target = (string?)null };
string PoemPlan(params object[] candidates) => JsonSerializer.Serialize(new { wholeProof = false, candidates });
var poemPoints = StudyCardAuthoring.ReadPlan(PoemPlan(poemRecall, poemAnalysis), poemMaterial, 0, "chinese");
Check(poemPoints.Count == 2 && poemPoints[0].Target == "source_wording" && poemPoints[0].Knowledge.Contains(poemMaterial)
    && poemPoints[1].Target == null, "原文措辞与表达分析两个知识目标独立保留");
Reject(() => StudyCardAuthoring.ReadPlan(PoemPlan(poemRecall with { knowledge = "写春日晨起与鸟鸣。" }), poemMaterial, 0, "chinese"), "原文记忆点不得用意译替代原句");
Reject(() => StudyCardAuthoring.ReadPlan(PoemPlan(poemRecall with { kind = "practice" }), poemMaterial, 0, "chinese"), "原文记忆点必须是独立卡片");
Reject(() => StudyCardAuthoring.ReadPlan(PoemPlan(poemRecall with { codeLanguage = "python" }), poemMaterial, 0, "chinese"), "原文记忆点不得携带编程目标");
var poemMemoryRequest = StudyCardAuthoring.Questions([poemPoints[0]], "zh", StudyCardAuthoring.MemoryMode);
var poemApplicationRequest = StudyCardAuthoring.Questions([poemPoints[0]], "zh", StudyCardAuthoring.ApplicationMode);
Check(poemMemoryRequest.Instructions.Contains("记忆类型须考查理解性默写") && poemMemoryRequest.Instructions.Contains("不能把原句直接呈现在题面")
    && poemApplicationRequest.Instructions.Contains("应用类型可考查原句的辨识"), "原文目标在记忆模式用语义线索复刻，在应用模式保留适当变式");
var poemFill = """{"questions":[{"key":"a1","front":"表现春日睡醒时已听闻处处鸟鸣的诗句是：{{blank:b1}}，{{blank:b2}}。","answer":"春眠不觉晓，处处闻啼鸟。","explanation":"由不觉天明与听见啼鸟的语义复现原句。","interaction":{"version":1,"type":"fill_blank","grading":"exact","blanks":[{"id":"b1","answers":["春眠不觉晓"]},{"id":"b2","answers":["处处闻啼鸟"]}]}}]}""";
var poemText = """{"questions":[{"key":"a1","front":"写出《春晓》中以睡眠和听觉同时描写春晨的两句诗。","answer":"春眠不觉晓，处处闻啼鸟。","explanation":"先写未觉天明，再写醒后所闻。","interaction":{"version":1,"type":"text","grading":"exact","answers":["春眠不觉晓，处处闻啼鸟。"]}}]}""";
var poemChoice = """{"questions":[{"key":"a1","front":"哪种情形与《春晓》这两句的情境一致？","answer":"春日清晨睡醒后听见鸟鸣。","explanation":"诗句同时写春眠与鸟鸣。","interaction":{"version":1,"type":"choice","options":[{"id":"a","text":"春日清晨睡醒后听见鸟鸣"},{"id":"b","text":"秋日夜晚见到落花"}],"correct_id":"a"}}]}""";
Check(StudyCardAuthoring.ReadQuestions(poemFill, [poemPoints[0]], StudyCardAuthoring.MemoryMode).Single().Interaction.GetProperty("grading").GetString() == "exact"
    && StudyCardAuthoring.ReadQuestions(poemText, [poemPoints[0]], StudyCardAuthoring.MemoryMode).Single().Interaction.GetProperty("type").GetString() == "text",
    "原文记忆点可使用准确填空及理解性默写问答");
Reject(() => StudyCardAuthoring.ReadQuestions(poemText.Replace("\"grading\":\"exact\"", "\"grading\":\"semantic\""), [poemPoints[0]], StudyCardAuthoring.MemoryMode), "原文记忆点拒绝语义判题");
Reject(() => StudyCardAuthoring.ReadQuestions(poemChoice, [poemPoints[0]], StudyCardAuthoring.MemoryMode), "原文记忆点不以识别选项代替默写");
Check(StudyCardAuthoring.ReadQuestions(poemChoice, [poemPoints[0]], StudyCardAuthoring.ApplicationMode).Count == 1, "原文应用卡可用相关情境辨识");
Reject(() => StudyCardAuthoring.ReadQuestions(poemFill.Replace("\"id\":\"b1\"", "\"type\":\"text\",\"id\":\"b1\""), [poemPoints[0]], StudyCardAuthoring.MemoryMode), "拒绝填空中混用未定义题型字段");
Reject(() => StudyCardAuthoring.ReadQuestions(poemChoice.Replace("\"correct_id\":\"a\"", "\"correct_id\":\"a\",\"grading\":\"exact\""), [poemPoints[0]], StudyCardAuthoring.ApplicationMode), "拒绝选择题混用 grading");
var taxonomyMaterial = "参与蛋白质合成的 RNA 包括 messenger RNA (mRNA)、transfer RNA (tRNA) 和 ribosomal RNA (rRNA)。mRNA 携带遗传信息，tRNA 携带 amino acid，rRNA 构成 ribosome 的核心。";
var taxonomyRequest = StudyCardAuthoring.Plan(taxonomyMaterial, "biology", "zh");
Check(taxonomyRequest.Instructions.Contains("原文使用英语表达") && taxonomyRequest.Instructions.Contains("在 group、groupSummary、title、knowledge 中忠实保留")
    && taxonomyRequest.Instructions.Contains("分类关系，以及 A1、A2、A3 各自的 definition"), "提取规则保留英文术语并将分类关系建立为独立记忆点");
var taxonomy = new { subject = "biology", group = "RNA 类型", groupSummary = "RNA 在蛋白质合成中的分类及作用。", title = "RNA 分类",
    knowledge = "参与蛋白质合成的 RNA 包括 messenger RNA (mRNA)、transfer RNA (tRNA) 和 ribosomal RNA (rRNA)。",
    reason = "识别三类 RNA。", evidence = "messenger RNA (mRNA)、transfer RNA (tRNA) 和 ribosomal RNA (rRNA)", priority = "recommended", kind = "card" };
var taxonomyPoints = StudyCardAuthoring.ReadPlan(ProofPlan(taxonomy,
    taxonomy with { title = "mRNA definition", knowledge = "mRNA 携带遗传信息。", evidence = "mRNA 携带遗传信息" },
    taxonomy with { title = "tRNA definition", knowledge = "tRNA 携带 amino acid。", evidence = "tRNA 携带 amino acid" },
    taxonomy with { title = "rRNA definition", knowledge = "rRNA 构成 ribosome 的核心。", evidence = "rRNA 构成 ribosome 的核心" })
    .Replace("\"wholeProof\":true", "\"wholeProof\":false"), taxonomyMaterial, 0, "biology");
Check(taxonomyPoints.Count == 4 && taxonomyPoints.Select(point => point.Group).Distinct().Count() == 1
    && taxonomyPoints[0].Knowledge.Contains("messenger RNA") && taxonomyPoints[2].Knowledge.Contains("amino acid"), "分类与各定义并列，保留原文英语");
var memoryRequest = StudyCardAuthoring.Questions(taxonomyPoints.Take(2).ToArray(), "zh", StudyCardAuthoring.MemoryMode, 3);
var applicationRequest = StudyCardAuthoring.Questions(taxonomyPoints.Take(2).ToArray(), "zh", StudyCardAuthoring.ApplicationMode, 3);
Check(memoryRequest.Instructions.Contains("理解性默写") && memoryRequest.Instructions.Contains("观察结果和机制关键词")
    && memoryRequest.Instructions.Contains("不需虚构情境") && applicationRequest.Instructions.Contains("解释证据或预测")
    && memoryRequest.Instructions.Contains("在 front、answer、explanation 中沿用原词"), "制卡阶段按记忆或应用模式分别使用题型及语境规则");
Check(memoryRequest.Instructions.Contains("配对用 matching") && memoryRequest.Instructions.Contains("排序用 sorting")
    && memoryRequest.Instructions.Contains("复刻问答或复刻填空"), "记忆类制卡明确可使用配对、排序与理解性默写复刻");
var trueFalseQuestions = """{"questions":[{"key":"a1","front":"列举相关类型。","answer":"三种 RNA。","explanation":"分类关系。","interaction":{"version":1,"type":"text","grading":"semantic"}},{"key":"a2","front":"判断相关陈述。","answer":"两种说法一真一假。","explanation":"辨析作用。","interaction":{"version":1,"type":"true_false","statements":[{"id":"s1","text":"陈述甲","correct":true},{"id":"s2","text":"陈述乙","correct":false}]}}]}""";
var twoPoints = taxonomyPoints.Take(2).ToArray();
Check(StudyCardAuthoring.ReadQuestions(trueFalseQuestions, twoPoints).Count == 2, "判断题每项可使用布尔答案 true 或 false");
string ValidationMessage(string malformed)
{
    try { StudyCardAuthoring.ReadQuestions(malformed, twoPoints); }
    catch (InvalidDataException error) { return error.Message; }
    throw new Exception("应拒绝无效判断题。");
}
var missingCorrect = ValidationMessage(trueFalseQuestions.Replace(",\"correct\":false", ""));
var stringCorrect = ValidationMessage(trueFalseQuestions.Replace("\"correct\":false", "\"correct\":\"false\""));
Check(missingCorrect == stringCorrect && missingCorrect.StartsWith("题目 a2：", StringComparison.Ordinal)
    && missingCorrect.Contains("statements") && missingCorrect.Contains("布尔值 correct")
    && StudyCardAuthoring.ValidationHint(missingCorrect) == missingCorrect, "判断项缺失 correct 或错误类型时提供具体且受控的原始题号校验要求");
var repairRequest = StudyCardAuthoring.Repair(memoryRequest, missingCorrect);
Check(repairRequest.Input == memoryRequest.Input && repairRequest.Instructions.StartsWith(memoryRequest.Instructions, StringComparison.Ordinal)
    && repairRequest.Instructions.Contains(missingCorrect, StringComparison.Ordinal), "重试保留原材料及全部规则并附加具体校验原因");
var unknownType = ValidationMessage(trueFalseQuestions.Replace("\"true_false\"", "\"UNTRUSTED_MODEL_CONTENT\""));
Check(!unknownType.Contains("UNTRUSTED_MODEL_CONTENT") && StudyCardAuthoring.ValidationHint(unknownType) == unknownType
    && StudyCardAuthoring.ValidationHint(missingCorrect.Replace("a2：", "a999999：")) == null
    && StudyCardAuthoring.ValidationHint(missingCorrect + "\nUNTRUSTED_MODEL_CONTENT") == null
    && !StudyCardAuthoring.Repair(memoryRequest, "UNTRUSTED_MODEL_CONTENT").Instructions.Contains("UNTRUSTED_MODEL_CONTENT"),
    "错误类型、无效短编号、额外文本和任意外部提示不得进入修复信息");
var matchingQuestion = """{"questions":[{"key":"a1","front":"配对 RNA 和相应作用。","answer":"mRNA 携带遗传信息，tRNA 携带 amino acid。","explanation":"两类 RNA 的作用不同。","interaction":{"version":1,"type":"matching","left":[{"id":"m","text":"mRNA"},{"id":"t","text":"tRNA"}],"right":[{"id":"a","text":"携带 amino acid"},{"id":"b","text":"携带遗传信息"}],"pairs":[{"left":"m","right":"b"},{"left":"t","right":"a"}]}}]}""";
var sortingQuestion = """{"questions":[{"key":"a1","front":"一次蛋白质合成中排列与信息传递有关的过程。","answer":"先获得 mRNA，再发生翻译。","explanation":"RNA 携带遗传信息。","interaction":{"version":1,"type":"sorting","items":[{"text":"翻译"},{"text":"获得 mRNA"}],"correct_order":[1,0]}}]}""";
Check(StudyCardAuthoring.ReadQuestions(matchingQuestion, [taxonomyPoints[0]], StudyCardAuthoring.MemoryMode).Single().Interaction.GetProperty("type").GetString() == "matching"
    && StudyCardAuthoring.ReadQuestions(sortingQuestion, [taxonomyPoints[1]], StudyCardAuthoring.MemoryMode).Single().Interaction.GetProperty("type").GetString() == "sorting",
    "共享规则接受站点的配对及排序答题协议");
Reject(() => StudyCardAuthoring.ReadQuestions(matchingQuestion.Replace("\"id\":\"m\"", "\"html\":\"<b>mRNA</b>\",\"id\":\"m\""), [taxonomyPoints[0]], StudyCardAuthoring.MemoryMode),
    "拒绝配对题中的生成 HTML");
Reject(() => StudyCardAuthoring.ReadQuestions(sortingQuestion.Replace("\"text\":\"翻译\"", "\"html\":\"<b>翻译</b>\",\"text\":\"翻译\""), [taxonomyPoints[1]], StudyCardAuthoring.MemoryMode),
    "拒绝排序题中的生成 HTML");
Reject(() => StudyCardAuthoring.ReadQuestions(matchingQuestion.Replace("\"left\":\"m\"", "\"id\":\"unused\",\"left\":\"m\""), [taxonomyPoints[0]], StudyCardAuthoring.MemoryMode),
    "拒绝配对答案键中的未定义字段");
Reject(() => StudyCardAuthoring.ReadQuestions(sortingQuestion.Replace("\"text\":\"翻译\"", "\"id\":\"s1\",\"text\":\"翻译\""), [taxonomyPoints[1]], StudyCardAuthoring.MemoryMode),
    "拒绝排序条目混用 id 字段");
using var questionInput = JsonDocument.Parse(memoryRequest.Input);
var variantKeys = questionInput.RootElement.GetProperty("candidates").EnumerateArray().ToArray();
Check(variantKeys.Length == 6 && variantKeys.Select(item => item.GetProperty("key").GetString()).Distinct().Count() == 6
    && variantKeys.GroupBy(item => item.GetProperty("pointKey").GetString()).All(group => group.Count() == 3), "两个记忆点各分配三张不同短编号的题目");
var variants = Enumerable.Range(0, 6).Select(index => new { key = $"a{index + 1}", front = $"RNA 测试情境 {index + 1}",
    answer = "reference", explanation = "key evidence", interaction = new { version = 1, type = "text", grading = "semantic" } }).ToArray();
string VariantOutput(IEnumerable<object> questions) => JsonSerializer.Serialize(new { questions });
var authoredVariants = StudyCardAuthoring.ReadQuestions(VariantOutput(variants.Reverse()), taxonomyPoints.Take(2).ToArray(), StudyCardAuthoring.MemoryMode, 3);
Check(authoredVariants.Take(3).All(question => question.CandidateId == taxonomyPoints[0].Id)
    && authoredVariants.Skip(3).All(question => question.CandidateId == taxonomyPoints[1].Id)
    && authoredVariants[0].Front == variants[0].front, "任意模型输出顺序仍按记忆点与变式身份归位");
Reject(() => StudyCardAuthoring.ReadQuestions(VariantOutput(variants.Take(5)), taxonomyPoints.Take(2).ToArray(), StudyCardAuthoring.MemoryMode, 3), "拒绝缺少变式的结果");
Reject(() => StudyCardAuthoring.ReadQuestions(VariantOutput(variants.Take(5).Append(variants[0])), taxonomyPoints.Take(2).ToArray(), StudyCardAuthoring.MemoryMode, 3), "拒绝重复变式短编号");
Reject(() => StudyCardAuthoring.ReadQuestions(VariantOutput(variants.Take(5).Append(variants[5] with { front = variants[0].front })), taxonomyPoints.Take(2).ToArray(), StudyCardAuthoring.MemoryMode, 3), "拒绝重复题面");
Reject(() => StudyCardAuthoring.Questions(taxonomyPoints, "zh", "other", 3), "拒绝未知制卡类型");
Reject(() => StudyCardAuthoring.Questions(taxonomyPoints, "zh", StudyCardAuthoring.ApplicationMode, 0), "拒绝无效卡片数量");
Check(new LanguageSettings().StudyCardsPerPoint == 3 && FloatingSettings.Fields.Single(field => field.Key == "studyCardsPerPoint").Maximum == 10,
    "默认三张且数量设置范围为 1–10");
var studyDraft = new StudyAuthoringDraft { Candidates = taxonomyPoints.ToArray(), Selected = taxonomyPoints.Take(2).Select(point => point.Id).ToArray(),
    CardMode = StudyCardAuthoring.MemoryMode, CardsPerPoint = 3, Questions = authoredVariants.ToArray() };
var receiptCards = studyDraft.Selected.SelectMany(point => Enumerable.Range(0, 3).Select(_ => (point, Guid.NewGuid()))).ToArray();
Check(studyDraft.MatchesReceipt(receiptCards) && !studyDraft.MatchesReceipt(receiptCards[..5])
    && !studyDraft.MatchesReceipt(receiptCards[..5].Append(receiptCards[0]).ToArray()), "多张卡片回执逐点核验数量和卡片身份");
Reject(() => studyDraft.SelectMode(StudyCardAuthoring.ApplicationMode, 3), "未核验导入的批次不可改换类型");
studyDraft.ImportLearner = "fixture"; studyDraft.ImportDigest = "receipt";
studyDraft.SelectMode(StudyCardAuthoring.ApplicationMode, 3);
Check(studyDraft.Questions == null && studyDraft.ImportDigest == null && studyDraft.Selected.Length == 2, "已导入后可使用同组记忆点生成另一类型");
studyDraft.SelectMode(StudyCardAuthoring.MemoryMode, 3);
Check(studyDraft.Questions?.Length == 6 && studyDraft.ImportDigest == "receipt", "切回已导入类型恢复原题与回执");
var legacyStudyDraft = new StudyAuthoringDraft { Questions = [authoredVariants[0]], Selected = [taxonomyPoints[0].Id] };
Check(legacyStudyDraft.EffectiveMode == StudyCardAuthoring.ApplicationMode && legacyStudyDraft.EffectiveCount == 1
    && legacyStudyDraft.CardMode == null && legacyStudyDraft.CardsPerPoint == null, "历史单卡草稿仍按原次数和旧协议重试");
var first = config.Freeze(session, "原始问题", []);
var common = config.Editable("system.md"); File.AppendAllText(common, "\n本轮验证规则。\n");
var revised = config.Freeze(session, "原始问题", []);
Check(first.Files[0].Sha256 != revised.Files[0].Sha256 && !first.Instructions.Contains("本轮验证规则"), "MD 保存后下一轮生效，原快照不变");
Reject(() => config.Resolve("../private.md"), "配置目录穿越拒绝");
var good = File.ReadAllText(common); File.WriteAllText(common, "");
Reject(() => config.Freeze(session, "仍保留的输入", []), "空配置拒绝，不回落旧规则"); File.WriteAllText(common, good);
var user = new ChatMessage { Parts = [new("text", "求 $x^2$。")], Role = "user" };
var assistant = new ChatMessage { Parts = [new("text", "先平方。")], Role = "assistant" };
session.Messages.AddRange([user, assistant]);
var card = new CardComposition(); session.Compositions.Add(card);
ChatComposition.Select(session, card, user.Id, "front", true);
ChatComposition.Edit(card, "我的改稿", "我的答案", "fast-answer");
ChatComposition.Select(session, card, assistant.Id, "back", true);
Check(card.Front == "我的改稿" && card.Back == "我的答案\n\n先平方。" && !card.SourcesChanged, "显式加入追加到手工稿，保留既有正文且不误报来源改变");
var expectedBack = card.Back;
var proposal = ChatComposition.Begin(session, card, "formalize", "", ["fast-answer"]);
ChatComposition.Parse(proposal, "{\"cards\":[{\"front\":\"书面问题\",\"back\":\"不能采用的回答\",\"typeId\":\"fast-answer\"}]}", session, ["fast-answer"]);
Check(proposal.Cards[0].Back == expectedBack, "书面化保留冻结输入中的完整追加背面");
ChatComposition.Edit(card, "更新后的改稿", "我的答案", "fast-answer");
Reject(() => ChatComposition.Adopt(session, proposal), "迟到候选不能覆盖更新稿");
var beforeUndoRevision = card.Revision;
ChatComposition.Undo(card);
Check(card.Front == "我的改稿" && card.Revision > beforeUndoRevision, "撤销恢复编辑稿并保持修订号递增");
Reject(() => ChatComposition.Adopt(session, proposal), "撤销不能使迟到候选重新有效");
var invalid = ChatComposition.Begin(session, card, "integrate", "", ["fast-answer"]);
ChatComposition.Parse(invalid, "模型没有返回 JSON，但该文本必须保留", session, ["fast-answer"]);
Check(invalid.Status == "unparsed" && invalid.RawOutput.Contains("必须保留"), "解析失败保留原回复");
var rendered = ChatMarkdown.Render("给定 $x=2$，求结果。", "# 主步骤\n\n- 先计算 $x^2=4$。\n  - 再验证。\n\n$$\n\\begin{cases}x=2\\\\y=3\\end{cases}\n$$", []);
var tableFixture=File.ReadAllText(Path.Combine(repo,"tests","table-fixture.md"));
var tableRendered=ChatMarkdown.Render(tableFixture,tableFixture,[]);
WorkflowJson.Save(Path.Combine(output,"table-rendered.json"),tableRendered);
Check(tableRendered.FrontHtml.Contains("<table ")&&tableRendered.BackHtml.Contains("<table ")&&tableRendered.FrontHtml.Split("<tr>").Length==5,"双面 Markdown 表格转换为 Anki 四行 HTML 网格");
Check(tableRendered.FrontHtml.Contains("<strong>加粗</strong>")&&tableRendered.FrontHtml.Contains("左|右")&&tableRendered.FrontHtml.Contains("<code>a|b</code>"),"表格内转义竖线、代码与强调保留");
Check(tableRendered.FrontHtml.Contains("\\(S=ab\\)")&&tableRendered.FrontHtml.Contains("text-align:right"),"Anki 表格保留公式与列对齐");
Check(tableRendered.Card.Front.Count(p=>p.Kind=="latex"&&p.Text!.Contains("\\begin{array}{|l|l|r|}"))==1&&
 tableRendered.Card.Back.Length==3&&tableRendered.Card.Back[1].Single().Text!.Contains("\\text{面积}"),"RemNote 表格保持为单个原生公式网格，前后文字顺序不变");
WorkflowJson.Save(Path.Combine(output,"table-rendered.json"),tableRendered);
var tableEscapes=ChatMarkdown.Render("问题","| 特殊字符 | 空格 |\n| --- | --- |\n| & % # _ { } \\ $ ^ ~ | |",[]);
Check(tableEscapes.Card.Back[0][0].Text!.Contains("\\& \\% \\# \\_ \\{ \\}")&&tableEscapes.Card.Back[0][0].Text!.Contains("\\text{ }"),"原生表格安全转义 LaTeX 特殊字符并保留空单元格");
var codeTable=ChatMarkdown.Render("问题","```text\n| a | b |\n| --- | --- |\n| c | d |\n```",[]);
Check(codeTable.Card.Back.All(r=>r.All(p=>p.Kind=="text"))&&!codeTable.BackHtml.Contains("<table"),"代码围栏中的表格语法不转换");
var graphSource = "flowchart LR\n A[输入] --> B[处理]\n B --> C[输出]";
var sequenceSource = "sequenceDiagram\n participant A as 学生\n participant B as 教师\n A->>B: 提问\n B-->>A: 回答";
var graph = ChatMarkdown.Render("普通前文\n\n```mermaid\n"+graphSource+"\n```\n\n后文 $x=2$。", "```mermaid\n"+sequenceSource+"\n```", []);
Check(graph.Card.Front.Single(p=>p.Kind=="mermaid").Text==graphSource && graph.Card.Back.SelectMany(r=>r).Single(p=>p.Kind=="mermaid").Text==sequenceSource,"Mermaid 双面保留源码，不混入正文或数学解析");
Check(graph.FrontHtml.Contains("kc-mermaid-source") && graph.FrontHtml.Contains("A[输入] --&gt; B[处理]") && !graph.FrontHtml.Contains("<img") && graph.Media.Length==0,"Anki 保留转义源码和图块，不栅格化为图片");
var plainCode=ChatMarkdown.Render("```text\nflowchart LR\n A --> B\n```","答案",[]);
Check(plainCode.Card.Front.All(p=>p.Kind=="text"),"普通代码不冒充 Mermaid 图块");
Check(rendered.Card.Front.Any(p => p.Kind == "latex" && p.Block == false && p.Text == "x=2"), "单美元行内公式原生导出");
Check(rendered.Card.Back.SelectMany(r => r).Any(p => p.Kind == "latex" && p.Block == true), "独立公式原生导出");
Check(rendered.Card.BackParents!.Any(p => p >= 0), "列表与标题保留真实答案层级");
Check(!rendered.BackHtml.Contains("<br>\\begin"), "公式内部不插 HTML 换行");
var code = ChatMarkdown.Render("代码 `$literal$` 和金额 $5、$10", "```latex\n$x$\n\\(y\\)\n```\n\n正文 \\(z\\)", []);
Check(!code.Card.Front.Any(p => p.Kind == "latex"), "代码与金额不解析成公式");
Check(code.Card.Back.SelectMany(r => r).Count(p => p.Kind == "latex") == 1, "代码块隔离与括号公式");
Reject(() => ChatMarkdown.Render("![伪图](https://example.com/a.png)", "说明", []), "未登记远程图不能冒充可导出媒体");
var mediaPath = Path.Combine(output, "public-pixel.png");
File.WriteAllBytes(mediaPath, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/N2kAAAAASUVORK5CYII="));
var image = new ImageAsset(mediaPath, ImageAsset.Hash(File.ReadAllBytes(mediaPath)), "question", 1);
var withImages = ChatMarkdown.Render("前 $a$ ![图](asset:" + image.Sha256 + ") 后", "![图](asset:" + image.Sha256 + ")\n\n结论", [image]);
var tableImage=ChatMarkdown.Render("问题","| 图像 | 说明 |\n| --- | --- |\n| ![公开图](asset:"+image.Sha256+") ![重复图](asset:"+image.Sha256+") | 原图 |",[image]);
Check(tableImage.Media.Single().Sha256==image.Sha256&&tableImage.Card.Back[0].Count(p=>p.Kind=="image")==2&&
 tableImage.Card.Back[0][0].Text!.Contains("［图 1］")&&tableImage.Card.Back[0][0].Text!.Contains("［图 2］")&&tableImage.BackHtml.Split("<img").Length==3,"表格图片在 Anki 单元格内保留，RemNote 网格保留位置编号及原图字节且不重复显示");
Check(withImages.Card.Front.Select(p => p.Kind).SequenceEqual(new[] { "text", "latex", "text", "image", "text" }), "正面图文公式交错顺序");
Check(withImages.Media.Length == 1 && withImages.Card.Back.SelectMany(r => r).Any(p => p.Kind == "image"), "双面图片去重并保持位置");
var localUrl = "https://clipper-media.local/" + image.Sha256 + ".png";
var dragged = ChatMarkdown.Render("前 " + localUrl + " 后", "![旧图](" + localUrl + ")", [image]);
Check(dragged.Card.Front.Any(p => p.Kind == "image") && dragged.Card.Back.SelectMany(r => r).Any(p => p.Kind == "image") && dragged.Media.Single().Sha256 == image.Sha256, "拖入裸链接及旧 Markdown 链接均导出真实双面图片");
Check(dragged.FrontHtml.Contains(image.Html) && dragged.BackHtml.Contains(image.Html), "拖入本地链接沿用 Anki 真实媒体 HTML");
Check(ChatMarkdown.NormalizeMediaReferences("`"+localUrl+"`\n\n```\n"+localUrl+"\n```", [image]).Contains("```\n"+localUrl), "代码中的链接保持原文");
Check(ChatMarkdown.NormalizeMediaReferences("[图片]("+localUrl+")", [image]) == "![图片](asset:"+image.Sha256+")", "普通 Markdown 链接兼容转换");
Check(ChatMarkdown.ForDisplay(localUrl, [image]).Contains("![图片]("+localUrl+")"), "旧裸链接预览兼容图片");
Reject(() => ChatMarkdown.Render(localUrl, "说明", []), "未登记本地链接不得冒充素材");
Reject(() => ChatMarkdown.Render(localUrl, "说明", [image with { Path = mediaPath+".missing" }]), "缺失真实图片拒绝导出");
var material = new CaptureMaterial("公开测试问题", null, "generated_allowed", null, "", 0, DateTimeOffset.UtcNow);
var draft = new ClipDraft { Original = material, Material = material, Settings = new(), Configuration = ModeConfigurationLoader.Load(Path.Combine(repo,"modes")),
    Route = new("question","question",true,false), Input = new(Intent:"question"), ModeId = "question", Chat = session };
var store = new DraftStore(output); store.Save(draft);
Check(store.Find(draft.Id)!.Chat!.Messages[0].Text == user.Text, "增量消息随原草稿恢复");
var legacy = JsonSerializer.Serialize(draft, WorkflowJson.Options);
using var legacyDoc = JsonDocument.Parse(legacy);
Check(!legacyDoc.RootElement.GetProperty("chat").TryGetProperty("gate",out _), "不持久化运行时同步对象");
var manualCalls = 0; using var http = new HttpClient(new CountingHandler(()=>manualCalls++));
var coordinator = new ChatCoordinator(draft, store, config, new CodexChatProcess(Path.Combine(repo,"helpers","codex_chat.py"), output), http, () => "fixture", output);
session.Binding.Stage = "unknown"; session.Binding.ThreadId = "original-thread"; session.Input = "保留输入";
try { await coordinator.SendAsync([new("fixture","fixture",[],["text"])]); throw new Exception("Unknown 重发未被阻止"); }
catch (InvalidOperationException) { }
Check(manualCalls == 0 && session.Binding.ThreadId == "original-thread" && session.Input == "保留输入", "Unknown 不调用模型、不新建、不重发");
session.Binding.Stage = "completed";
try { await coordinator.SendAsync([new("another-model","fixture",[],["text"])]); throw new Exception("失效模型未拒绝"); }
catch (InvalidDataException) { }
Check(manualCalls == 0 && session.Binding.ThreadId == "original-thread" && session.Input == "保留输入", "失效模型保留原绑定和输入，不静默切换");
var examplesPath = config.Editable("few-shots/fast-answer.md");
File.WriteAllText(examplesPath,"![未登记示例](asset:"+image.Sha256+")");session.IncludeExamples=true;
Reject(()=>config.Freeze(session,"仍保留的输入",[]),"缺少示例附件时拒绝路径冒充图片");session.IncludeExamples=false;
var apiDraft = new ClipDraft { Original=material,Material=material,Configuration=draft.Configuration,Settings=new(),Chat=new(){Model="fixture",Input="保留 $x$ 源码"} };
using(var apiHttp=new HttpClient(new StreamingHandler())) {
    var api=new ChatCoordinator(apiDraft,store,config,new CodexChatProcess("unused",output),apiHttp,()=>"fixture",output);
    var updates=0;api.Changed+=()=>updates++;
    await api.SendAsync([new("fixture","fixture",[],["text"])]);
    Check(api.Session.Messages.Last().Text=="答案 $x$\n\n第二段"&&updates>2&&api.Session.Binding.Stage=="completed","API 逐段流式回复且保留原 Markdown");
    api.Session.Input="仅整理正面";
    await api.SendAsync([new("fixture","fixture",[],["text"])],"formalize","仅返回 cards JSON");
    Check(api.Session.Messages.Last().Text.StartsWith("{\"cards\""),"API 辅助动作使用自身 JSON 合同，不套旧 Answer Schema");
    var lastSnapshot=api.Session.Prompts.Last();api.Session.Input="模型目录变化后的新问题";
    try {await api.SendAsync([]);throw new Exception("失效模型未拒绝");}catch(InvalidDataException){}
    Check(lastSnapshot.Stage=="completed"&&api.Session.Binding.Stage=="completed"&&api.Session.Prompts.Count==2,"发送前校验失败不能改坏上一回合的完成状态");
}
await AuxiliaryChecks.Run(repo,output,Check);
await AnnotationChecks.Run(repo,output,Check);
TranscriptionChecks.Run(repo,output,Check);
SymmetricChecks.Run(repo,output,Check);
AllFormalizeChecks.Run(repo,output,Check);
DetachedSourceChecks.Run(output,Check);
RedoChecks.Run(Check);
await HistoryChecks.Run(repo,output,Check);
HistorySessionChecks.Run(repo,output,Check);
await BranchChecks.Run(repo,output,Check);
await IntegrationChecks.Run(repo,output,Check);
WorkflowJson.Save(Path.Combine(output,"unit-results.json"), new { checks = checks.Count, passed = checks });
Console.WriteLine($"PASS {checks.Count} chat checks");

if (args.Contains("--extras")) await LiveExtras.Run(repo,output);
if (args.Contains("--branch-live")) await BranchLive.Run(repo,output);
if (args.Contains("--api-branch-live")) await BranchLive.Run(repo,output,true);
if (args.Contains("--annotations-live")) await AnnotationLive.Run(repo,output);
if (args.Contains("--symmetric-exports-live")) await AnnotationLive.Run(repo,output,true);
var corpusIndex=Array.IndexOf(args,"--corpus");
if(corpusIndex>=0)CorpusChecks.Run(args[corpusIndex+1],output);
if(args.Contains("--faults"))await FaultChecks.Run(repo,output);
if(args.Contains("--api-live"))await LiveApi.Run(repo,output);
if(args.Contains("--integration-live"))await IntegrationLive.Run(repo,output,"api");
if(args.Contains("--integration-codex-live"))await IntegrationLive.Run(repo,output,"codex");
if(args.Contains("--integration-exports"))await IntegrationExports.Run(repo,output);
if(args.Contains("--tables-live"))await TableDelivery.Run(repo,output);
if(args.Contains("--anki-live"))await LiveDelivery.Run(repo,output,ExportDestination.Anki);
if(args.Contains("--remnote-live"))await LiveDelivery.Run(repo,output,ExportDestination.RemNote);
if(args.Contains("--compaction-live"))await LiveCompaction.Run(repo,output);
if(args.Contains("--recover-compaction"))await LiveCompaction.Recover(repo,output);

if (args.Contains("--live"))
{
    var liveRoot = Path.Combine(output, "native-live"); Directory.CreateDirectory(liveRoot);
    var liveStore = new DraftStore(liveRoot);
    var idFile = Path.Combine(liveRoot, "draft-id.txt");
    ClipDraft live;
    if (File.Exists(idFile)) live = liveStore.Find(File.ReadAllText(idFile))!;
    else
    {
        live = new() { Original = material, Material = material, Settings = new(), Configuration = draft.Configuration,
            Input = new(Intent:"question"), ModeId="question", Route=new("question","question",true,false),
            Chat=new() { Binding=new() { Provider="codex" } } };
        liveStore.Save(live); File.WriteAllText(idFile, live.Id);
    }
    var liveConfig = new ChatConfigurationLoader(defaults, Path.Combine(liveRoot,"modes"));
    using var liveHttp = new HttpClient();
    var liveCoordinator = new ChatCoordinator(live, liveStore, liveConfig,
        new CodexChatProcess(Path.Combine(repo,"helpers","codex_chat.py"),liveRoot), liveHttp, ()=>throw new Exception("Codex 不应读取 API Key"),liveRoot);
    var catalog = await liveCoordinator.ModelsAsync("codex");
    WorkflowJson.Save(Path.Combine(liveRoot,"models.json"),catalog);
    Console.WriteLine($"Live catalog: {catalog.Length} models");
    if (live.Chat!.Binding.NeedsReconciliation) await liveCoordinator.RecoverAsync();
    if (live.Chat.Prompts.Count == 0)
    {
        live.Chat.Model = catalog.First(m=>m.Id=="gpt-6-luna").Id; live.Chat.Effort = "low";
        live.Chat.Input = "公开验收：一块长方形木板长 7 厘米、宽 4 厘米，材料代号杉木。求面积。仅答两行。";
        await liveCoordinator.SendAsync(catalog);
        Console.WriteLine("Live first turn: " + live.Chat.Binding.NativeStatus);
    }
    if (live.Chat.Prompts.Count == 1 && live.Chat.Binding.Stage == "completed")
    {
        var rule = liveConfig.Editable("system.md"); File.AppendAllText(rule,"\n本次验收的回答必须以「规则已更新」开头。\n");
        live.Chat.Model = catalog.First(m=>m.Id=="gpt-6.1-sol").Id;
        live.Chat.Input = "沿用前一块木板，长增加 2 厘米。复述材料代号，求新面积。最多三行。";
        await liveCoordinator.SendAsync(catalog);
        Console.WriteLine("Live second turn: " + live.Chat.Binding.NativeStatus);
    }
    Check(live.Chat.Binding.Stage=="completed" && live.Chat.Messages.Any(m=>m.Role=="assistant"&&m.Text.Contains("规则已更新")&&m.Text.Contains("杉木")), "产品原生多轮换模型与同文件 MD 更新生效");
    WorkflowJson.Save(Path.Combine(liveRoot,"acceptance.json"),new{live.Chat.Binding.ThreadId,live.Chat.Binding.TurnId,turns=live.Chat.Prompts.Count,checks});
    Console.WriteLine("PASS live product Codex adapter");
}

sealed class CountingHandler(Action count) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    { count(); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{}",Encoding.UTF8,"application/json")}); }
}

sealed class StreamingHandler : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var body=await request.Content!.ReadAsStringAsync(ct);
        var values=body.Contains("formalize.md")?new[]{"{\"cards\":[{\"front\":\"书面问题\",\"back\":\"原背面\",\"typeId\":\"fast-answer\"}]}",""}:new[]{"答案 $x$","\n\n第二段"};
        var stream=string.Concat(values.Select(t=>"data: "+JsonSerializer.Serialize(new{choices=new[]{new{delta=new{content=t},finish_reason=(string?)null}}})+"\n\n"));
        stream+="data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";
        return new(HttpStatusCode.OK){Content=new StringContent(stream,Encoding.UTF8,"text/event-stream")};
    }
}
