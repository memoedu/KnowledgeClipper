using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace KnowledgeClipper.Workflow;

public sealed record GraspMemoEduAccount(string LearnerId, string DisplayName, string Secret);
public sealed record GraspMemoEduMedia(string Side, string Mime, string Hash, string Path);
public sealed record GraspMemoEduSource(string Text, string Context, string Title);
public sealed record GraspMemoEduItem(Guid Id, string Kind, string TypeId, string Front, string Back,
    GraspMemoEduSource Source, GraspMemoEduMedia[] Media)
{
    public string[]? Path { get; init; }
    public string Mnemonic { get; init; } = "";
    public string Note { get; init; } = "";
}

public static class GraspMemoEduExport
{
    public const string Site = "https://memoedu.github.io/GraspMemoEdu-Pages/";
    public const string Api = "https://124.221.144.155/api/clipper/";
    private const int MediaLimit = 32 * 1024 * 1024;
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static GraspMemoEduItem Chat(ClipDraft parent, CardComposition card, IReadOnlyList<ImageAsset> assets)
    {
        var front = ChatMarkdown.NormalizeMediaReferences(ChatMarkdown.BackWithAnnotation(card.Front, card.FrontAnnotation), assets);
        var back = ChatMarkdown.NormalizeMediaReferences(ChatMarkdown.BackWithAnnotation(card.Back, card.Annotation), assets);
        return Item(Guid.Parse(card.Id), "card", card.TypeId, front, back, Source(parent.Original),
            Images("front", ChatMarkdown.ReferencedImages(front, assets)), Images("back", ChatMarkdown.ReferencedImages(back, assets)))
            with { Mnemonic = card.Mnemonic, Note = card.Note, Path = DeckRouting.QuestionPath(parent) };
    }

    public static GraspMemoEduItem[] Prepare(ClipDraft draft, AnkiNoteDraft note, string? audio)
    {
        return Faces(draft, note, audio).Select((item, i) => item.Kind != "card" ? item :
            item with { Path = note.DeckFor(note.Ordinals[i]).Split("::", StringSplitOptions.TrimEntries) }).ToArray();
    }

    private static GraspMemoEduItem[] Faces(ClipDraft draft, AnkiNoteDraft note, string? audio)
    {
        var id = Guid.Parse(draft.Id);
        var mode = draft.ModeId ?? draft.Route?.ModeId ?? draft.Content?.ModeId ?? "language";
        var source = Source(draft.Original);
        if (draft.Excerpt is { } excerpt)
        {
            var cloze = excerpt.Kind == ExcerptCardKind.Cloze;
            var original = !cloze && string.IsNullOrWhiteSpace(excerpt.Back) && excerpt.BackImages.Length == 0;
            var type = cloze ? "excerpt-cloze" : mode == "image-original" ? original ? "image-excerpt" : "image-answer" : mode;
            var front = cloze ? ExcerptCloze.Question(excerpt.Front) : excerpt.Front;
            var back = cloze ? ExcerptCloze.Answer(excerpt.Front) + (excerpt.Back.Length > 0 ? "\n" + excerpt.Back : "") : excerpt.Back;
            return [Item(id, original ? "excerpt" : "card", type, front, back, source,
                Images("front", excerpt.FrontImages), Images("back", excerpt.BackImages))];
        }

        var image = draft.Material.FrontImage;
        var frontImages = Images("front", image == null ? [] : [image]);
        if (draft.Content?.Basic is { } basic)
        {
            var context = basic.Context;
            var front = image == null ? Join(context, basic.Front) : "";
            var back = image == null ? basic.Back : Join(context, basic.Front, basic.Back);
            return [Item(id, "card", draft.QuestionTarget?.TypeId ?? mode, front, back, source, frontImages, [])];
        }

        string Field(string key) => WebUtility.HtmlDecode(note.Fields.GetValueOrDefault(key, "").Replace("<br>", "\n"));
        var definition = draft.Configuration.Modes.FirstOrDefault(m => m.Definition.Id == mode)?.Definition;
        var writingMode = draft.Practice == PracticeChoice.Writing;
        var language = definition?.Language ?? (draft.Material.SelectedText.Any(c => c is >= '\u3400' and <= '\u9fff') ? "zh" : "en");
        var readingType = "language-" + language;
        var writingType = "language-writing-" + language;
        GraspMemoEduMedia[] readingMedia = frontImages;
        if (!writingMode && (audio ?? draft.AudioPath) is { } path && File.Exists(path)
            && Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase))
            readingMedia = [.. frontImages, new("front", "audio/mpeg", Hash(ReadMedia(path)), path)];
        if (image != null)
            return [Item(id, "card", mode == "language" ? readingType : mode, "",
                Join(Field("Back"), Field("DictionaryDetails")), source, readingMedia, [])];
        return note.Ordinals.Select(ordinal =>
        {
            var (front, back) = note.IsPublishedLanguage ? note.PublishedFaces(ordinal) : ordinal == 0
                ? (Field("SentenceBefore") + Field("Target") + Field("SentenceAfter"), Join(Field("Target"), Field("Pronunciation"), Field("Meaning")))
                : (Field("SentenceBefore") + "（" + Field("Pronunciation") + "；" + Field("Meaning") + "）" + Field("SentenceAfter"), Field("Target"));
            var cardId = ordinal == note.Ordinals[0] ? id : new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(draft.Id + ":study-writing")).AsSpan(0, 16));
            var type = definition?.Practice != null ? mode : ordinal == 0 ? readingType : writingType;
            return Item(cardId, "card", type, front, back, source, ordinal == 0 ? readingMedia : [], []);
        }).ToArray();
    }

    public static GraspMemoEduItem LocalFile(Guid id, CaptureMaterial source, string front, string back,
        ImageAsset? frontImage, ImageAsset? backImage, bool card) =>
        Item(id, card ? "card" : "excerpt", card ? "fast-answer" : "excerpt-manual", front, back, Source(source),
            Images("front", frontImage == null ? [] : [frontImage]), Images("back", backImage == null ? [] : [backImage]));

    private static string Join(params string?[] fields) => string.Join("\n\n", fields.Where(value => !string.IsNullOrWhiteSpace(value)));
    private static GraspMemoEduSource Source(CaptureMaterial material) => new(
        Limit(material.SelectedText, 18000), Limit(material.ContextText ?? "", 18000), Limit(material.SourceTitle, 400));
    private static string Limit(string text, int length) => text.Length <= length ? text
        : string.Concat(text.EnumerateRunes().Take(length).Select(rune => rune.ToString()));
    private static GraspMemoEduMedia[] Images(string side, IEnumerable<ImageAsset> images) =>
        images.Select(image => new GraspMemoEduMedia(side, "image/png", image.Sha256, image.Path)).ToArray();

    private static GraspMemoEduItem Item(Guid id, string kind, string type, string front, string back,
        GraspMemoEduSource source, GraspMemoEduMedia[] frontMedia, GraspMemoEduMedia[] backMedia)
    {
        if (string.IsNullOrWhiteSpace(front) && !frontMedia.Any(m => m.Mime == "image/png") ||
            kind == "card" && string.IsNullOrWhiteSpace(back) && backMedia.Length == 0)
            throw new InvalidDataException("请填写要导入 GraspMemoEdu 的卡片正反面。");
        if (front.EnumerateRunes().Take(18001).Count() > 18000 || back.EnumerateRunes().Take(18001).Count() > 18000
            || type.Length > 70 || frontMedia.Length + backMedia.Length > 51)
            throw new InvalidDataException("卡片内容或附件超过 GraspMemoEdu 的导入上限。");
        return new(id, kind, type, front, back, source, [.. frontMedia, .. backMedia]);
    }

    private static byte[] ReadMedia(string path)
    {
        if (new FileInfo(path).Length > MediaLimit) throw new InvalidDataException("GraspMemoEdu 附件不能超过 32 MB。");
        return File.ReadAllBytes(path);
    }

    internal static byte[] Serialize(GraspMemoEduItem item)
    {
        var size = 0L;
        var attachments = item.Media.Select(media =>
        {
            var bytes = ReadMedia(media.Path);
            size += bytes.Length;
            if (size > MediaLimit || Hash(bytes) != media.Hash)
                throw new InvalidDataException("附件已改变，或总大小超过 GraspMemoEdu 的 32 MB 上限。");
            return new { media.Side, media.Mime, media.Hash, data = Convert.ToBase64String(bytes) };
        }).ToArray();
        // Previously frozen requests must retain their original bytes and receipt digest.
        if (item.Path != null)
            return JsonSerializer.SerializeToUtf8Bytes(new { item.Id, item.Kind, type_id = item.TypeId, item.Front, item.Back,
                item.Source, media = attachments, path = item.Path, point_ids = new[] { item.Id }, item.Mnemonic, item.Note }, Wire);
        return JsonSerializer.SerializeToUtf8Bytes(new { item.Id, item.Kind, type_id = item.TypeId, item.Front, item.Back,
            item.Source, media = attachments }, Wire);
    }

    public static async Task<HttpResponseMessage> RequestAsync(HttpClient http, HttpMethod method, string path,
        string secret, byte[]? body, CancellationToken ct, string? previous = null)
    {
        using var request = new HttpRequestMessage(method, Api + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        if (previous != null) request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"" + previous + "\""));
        if (body != null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        return await http.SendAsync(request, ct);
    }

    private static async Task<bool> VerifyAsync(HttpResponseMessage response, Guid id, string digest, bool reading, CancellationToken ct)
    {
        if (reading && response.StatusCode == HttpStatusCode.NotFound) return false;
        if ((int)response.StatusCode >= 500 || (int)response.StatusCode is 408 or >= 300 and < 400)
            throw new HttpRequestException("GraspMemoEdu 暂未返回可核对的导入结果。");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "GraspMemoEdu 授权已失效，请在导出设置重新绑定。",
                HttpStatusCode.Conflict => "GraspMemoEdu 已有同编号且内容不同的记录。",
                HttpStatusCode.UnprocessableEntity => "GraspMemoEdu 拒绝了卡片类型、正反面或附件，请核对网站和桌面设置。",
                _ => "GraspMemoEdu 导入失败（HTTP " + (int)response.StatusCode + "）。"
            });
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        if (json.RootElement.GetProperty("id").GetGuid() != id || json.RootElement.GetProperty("digest").GetString() != digest)
            throw new InvalidDataException("GraspMemoEdu 的回执与本次卡片内容不符。");
        return true;
    }

    public static async Task SyncCardAsync(HttpClient http, GraspMemoEduAccount account, ClipDraft parent,
        CardComposition card, Action checkpoint, CancellationToken ct = default)
    {
        if (card.ExportDraftId != null || card.SyncAccount != account.LearnerId)
            throw new InvalidOperationException("卡片已冻结或接收账号已变化。");
        var revision = card.Revision;
        var item = parent.Excerpt != null
            ? Prepare(parent, ExportRouting.BuildNote(parent), null).Single()
            : Chat(parent, card, parent.Chat!.Assets);
        if (item.Kind != "card") throw new InvalidOperationException("请补全卡片。");
        var body = Serialize(item);
        var digest = Hash(body);
        if (card.PendingDigest != null)
        {
            using var prior = await RequestAsync(http, HttpMethod.Get, "desktop-receipt?id=" + item.Id, account.Secret, null, ct);
            if (prior.IsSuccessStatusCode)
            {
                using var json = JsonDocument.Parse(await prior.Content.ReadAsByteArrayAsync(ct));
                var receipt = json.RootElement.GetProperty("digest").GetString();
                if (json.RootElement.GetProperty("id").GetGuid() != item.Id || receipt == null ||
                    receipt != card.PendingDigest && receipt != card.SyncDigest)
                    throw new InvalidDataException("网站内容已变化，未覆盖该卡。");
                card.SyncDigest = receipt;
            }
            else if (prior.StatusCode != HttpStatusCode.NotFound || card.SyncDigest != null)
                throw new InvalidOperationException("无法核对网站原卡，请检查授权和网络。");
            card.PendingDigest = null;
        }
        if (digest != card.SyncDigest)
        {
            card.PendingDigest = digest;
            checkpoint();
            using var result = await RequestAsync(http, HttpMethod.Post, "desktop-import", account.Secret, body, ct, card.SyncDigest);
            await VerifyAsync(result, item.Id, digest, false, ct);
            card.SyncDigest = digest;
            card.PendingDigest = null;
        }
        card.SyncedRevision = revision;
        card.SyncError = null;
        checkpoint();
    }

    internal static async Task ImportAsync(HttpClient http, GraspMemoEduAccount? account, ClipDraft draft, DraftStore store, CancellationToken ct)
    {
        await draft.ImportGate.WaitAsync(ct);
        var started = draft.ImportState is ImportState.Writing or ImportState.Unknown;
        try
        {
            if (draft.ImportState == ImportState.Verified) return;
            if (account == null) throw new InvalidOperationException("请在「设置 → 导出」授权 GraspMemoEdu 账号，再继续导入。");
            if (draft.ConfirmedStudyAccount != null && draft.ConfirmedStudyAccount != account.LearnerId)
                throw new InvalidOperationException("此卡片已确认到另一个 GraspMemoEdu 账号，请重新绑定原账号。");
            var items = draft.ConfirmedStudy ?? throw new InvalidDataException("缺少已确认的 GraspMemoEdu 导出内容。");
            draft.ConfirmedStudyAccount = account.LearnerId;
            draft.ImportError = null;
            var verifyFirst = started || draft.ImportState == ImportState.Failed;
            var digests = draft.ConfirmedStudyDigests ??= new();
            foreach (var item in items)
            {
                digests.TryGetValue(item.Id, out var sentDigest);
                if (verifyFirst && sentDigest != null)
                {
                    using var prior = await RequestAsync(http, HttpMethod.Get, "desktop-receipt?id=" + item.Id, account.Secret, null, ct);
                    if (await VerifyAsync(prior, item.Id, sentDigest, true, ct)) continue;
                }
                var body = Serialize(item);
                var digest = Hash(body);
                if (sentDigest != null && sentDigest != digest)
                    throw new InvalidDataException("本机的导出内容与原 GraspMemoEdu 请求不同。");
                digests[item.Id] = digest;
                draft.ImportState = ImportState.Writing;
                store.Save(draft);
                started = true;
                using var result = await RequestAsync(http, HttpMethod.Post, "desktop-import", account.Secret, body, ct);
                await VerifyAsync(result, item.Id, digest, false, ct);
            }
            draft.ImportState = ImportState.Verified;
            draft.Times["verified"] = DateTimeOffset.UtcNow;
            store.Save(draft);
        }
        catch (Exception error)
        {
            draft.ImportState = started ? ImportState.Unknown : ImportState.Failed;
            draft.ImportError = error is HttpRequestException or OperationCanceledException or JsonException
                ? "无法确认 GraspMemoEdu 是否已保存。再次导入时会先核对回执。" : error.Message;
            store.Save(draft);
            throw new InvalidOperationException(draft.ImportError, error);
        }
        finally { draft.ImportGate.Release(); }
    }
}
