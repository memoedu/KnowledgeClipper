namespace KnowledgeClipper.Workflow;

public sealed class StudyAuthoringDraft
{
    public string CardId { get; set; } = "";
    public string Material { get; set; } = "";
    public string Focus { get; set; } = "";
    public string SourceText { get; set; } = "";
    public string SourceTitle { get; set; } = "";
    public StudyCandidate[]? Candidates { get; set; }
    public Guid[] Selected { get; set; } = [];
    public string? CardMode { get; set; }
    public int? CardsPerPoint { get; set; }
    public StudyQuestion[]? Questions { get; set; }
    public string? ImportLearner { get; set; }
    public string? ImportDigest { get; set; }
    public List<StudyAuthoringCompletedBatch> CompletedBatches { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public string EffectiveMode => CardMode ?? StudyCardAuthoring.ApplicationMode;
    [System.Text.Json.Serialization.JsonIgnore]
    public int EffectiveCount => CardsPerPoint ?? (Questions == null ? StudyCardAuthoring.DefaultCardsPerPoint : 1);

    public static (StudyAuthoringDraft Draft, ImageAsset[] Images) Capture(ChatSession session, CardComposition card,
        CaptureMaterial original, string requirements, int cardsPerPoint = StudyCardAuthoring.DefaultCardsPerPoint)
    {
        var sourceIds = card.FrontSources.Concat(card.BackSources).ToHashSet();
        var fields = new[] { card.Front, card.Back, card.FrontAnnotation, card.Annotation };
        var messages = ChatWorkspace.Messages(session).Where(message => message.Action == null && message.Status == "completed");
        if (sourceIds.Count > 0 || fields.Any(field => !string.IsNullOrWhiteSpace(field)))
            messages = messages.Where(message => sourceIds.Contains(message.Id));
        var selected = string.Join("\n\n", fields.Concat(messages.Select(ChatComposition.Material))
            .Where(field => !string.IsNullOrWhiteSpace(field)).Distinct(StringComparer.Ordinal));
        if (selected.Length == 0) selected = original.SelectedText;
        var images = ChatMarkdown.ReferencedImages(selected, session.Assets);
        if (images.Length == 0 && original.FrontImage is { } originalImage && string.IsNullOrWhiteSpace(selected))
            images = [originalImage];
        if (string.IsNullOrWhiteSpace(selected) && images.Length == 0)
            throw new InvalidDataException("请先选取要提取记忆点的对话、文字或图片。");
        var sourceText = string.IsNullOrWhiteSpace(original.SelectedText) ? selected : original.SelectedText;
        if (string.IsNullOrWhiteSpace(sourceText)) sourceText = "图片学习材料";
        var material = string.IsNullOrWhiteSpace(selected) ? "学习材料见附件。" : selected;
        return (new StudyAuthoringDraft { CardId = card.Id, Material = material, Focus = requirements,
            CardMode = StudyCardAuthoring.ApplicationMode, CardsPerPoint = cardsPerPoint,
            SourceText = string.Concat(sourceText.EnumerateRunes().Take(18000).Select(rune => rune.ToString())),
            SourceTitle = string.Concat(original.SourceTitle.EnumerateRunes().Take(400).Select(rune => rune.ToString())) }, images);
    }

    public void Select(IEnumerable<Guid> selected)
    {
        if (Candidates is null || Questions is not null) throw new InvalidDataException("本批选择已冻结。");
        var ids = selected.ToHashSet();
        if (!ids.IsSubsetOf(Candidates.Select(item => item.Id))) throw new InvalidDataException("存在无效的记忆点。");
        Selected = Candidates.Where(item => ids.Contains(item.Id)).Select(item => item.Id).ToArray();
    }

    public StudyCandidate[] SelectedCandidates() => Candidates?.Where(item => Selected.Contains(item.Id)).ToArray() ?? [];

    public bool MatchesReceipt(IReadOnlyList<(Guid PointId, Guid CardId)> received) =>
        received.Count == Selected.Length * EffectiveCount &&
        received.Select(item => item.CardId).Distinct().Count() == received.Count && received.All(item => item.CardId != Guid.Empty) &&
        received.Select(item => item.PointId).ToHashSet().SetEquals(Selected) &&
        received.GroupBy(item => item.PointId).All(group => group.Count() == EffectiveCount);

    public void SelectMode(string mode, int defaultCount)
    {
        if (mode is not (StudyCardAuthoring.ApplicationMode or StudyCardAuthoring.MemoryMode))
            throw new InvalidDataException("未知的制卡类型。");
        if (mode == EffectiveMode) return;
        if (Questions != null && ImportDigest == null)
            throw new InvalidDataException("请先完成当前已生成卡片的导入。");
        if (Questions != null && ImportDigest != null)
        {
            CompletedBatches.RemoveAll(batch => (batch.CardMode ?? StudyCardAuthoring.ApplicationMode) == EffectiveMode);
            CompletedBatches.Add(new(CardMode, CardsPerPoint, Selected, Questions, ImportLearner, ImportDigest));
        }
        var previous = CompletedBatches.SingleOrDefault(batch => (batch.CardMode ?? StudyCardAuthoring.ApplicationMode) == mode);
        CardMode = previous == null ? mode : previous.CardMode;
        CardsPerPoint = previous == null ? defaultCount : previous.CardsPerPoint;
        Selected = previous?.Selected ?? Selected;
        Questions = previous?.Questions;
        ImportLearner = previous?.ImportLearner;
        ImportDigest = previous?.ImportDigest;
    }
}

public sealed record StudyAuthoringCompletedBatch(string? CardMode, int? CardsPerPoint, Guid[] Selected,
    StudyQuestion[] Questions, string? ImportLearner, string ImportDigest);
