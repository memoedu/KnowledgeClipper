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
    public StudyQuestion[]? Questions { get; set; }
    public string? ImportLearner { get; set; }
    public string? ImportDigest { get; set; }

    public static (StudyAuthoringDraft Draft, ImageAsset[] Images) Capture(ChatSession session, CardComposition card,
        CaptureMaterial original, string requirements)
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
}
