namespace KnowledgeClipper.Workflow;

public enum FloatingAction { Read, Card, Excerpt, Ask, Image }

public sealed record FloatingEntry(FloatingAction Action, string Id, string Label, string EnglishLabel, string? QuickSetting = null);
public sealed record FloatingRoute(string Intent, bool Quick, bool CollectImages = false, bool SendOnce = false);

/// <summary>The action selected on the text or image dot, before any host captures or stores material.</summary>
public static class FloatingWorkflow
{
    public const int LeaveMilliseconds = 2000;
    public static readonly FloatingEntry Read = new(FloatingAction.Read, "read", "读", "Read", "quickLanguage");
    public static readonly FloatingEntry Card = new(FloatingAction.Card, "card", "卡", "Card", "quickQuestion");
    public static readonly FloatingEntry Excerpt = new(FloatingAction.Excerpt, "excerpt", "摘", "Excerpt", "quickExcerpt");
    public static readonly FloatingEntry Ask = new(FloatingAction.Ask, "ask", "问", "Ask");
    public static readonly FloatingEntry Image = new(FloatingAction.Image, "image", "图", "Images");

    public static IReadOnlyList<FloatingEntry> Entries(bool image) =>
        image ? [Image, Read, Card, Excerpt, Ask] : [Read, Card, Excerpt, Ask];

    public static FloatingRoute Resolve(FloatingAction action, bool image, LanguageSettings settings) => Resolve(action, image, key => key switch
    {
        "quickLanguage" => settings.QuickLanguage,
        "quickQuestion" => settings.QuickQuestion,
        "quickExcerpt" => settings.QuickExcerpt,
        _ => false
    });

    private static FloatingRoute Resolve(FloatingAction action, bool image, Func<string, bool> quick) => action switch
    {
        FloatingAction.Read => new("language", quick(Read.QuickSetting!)),
        FloatingAction.Card => new("question", quick(Card.QuickSetting!)),
        FloatingAction.Excerpt => new("excerpt", quick(Excerpt.QuickSetting!)),
        FloatingAction.Ask => new("question", false, SendOnce: true),
        FloatingAction.Image when image => new("image", false, CollectImages: true),
        _ => throw new InvalidDataException("所选材料不支持此操作。")
    };

    public static MaterialKind SingleImageKind(string intent, bool quick, LanguageSettings settings) =>
        intent == "excerpt" && quick || settings.OriginalImageMode == true ? MaterialKind.OriginalImages : MaterialKind.OcrImages;
}
