using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KnowledgeClipper.Workflow;

namespace KnowledgeClipper;

internal static class LanguageGraspMemoEdu
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromMinutes(2) };
    private static string CredentialPath(string root) => Path.Combine(root, "graspmemoedu-export.dpapi");

    internal static bool HasBinding(string root) => File.Exists(CredentialPath(root));

    internal static Task SyncCardAsync(string root, ClipDraft parent, CardComposition card, Action checkpoint) =>
        GraspMemoEduExport.SyncCardAsync(Http, Load(root) ?? throw new InvalidOperationException("请先在导出设置绑定网站。"),
            parent, card, checkpoint);

    internal static CardImportRouter Router(HttpClient other, string root) => new(other, Http, () => Load(root));

    internal static async Task<string> ImportStudyAsync(StudyAuthoringDraft draft, GraspMemoEduAccount account, CancellationToken ct)
    {
        if (draft.ImportLearner != account.LearnerId || draft.Questions == null)
            throw new InvalidOperationException("接收账号已变化，原练习草稿保留在本机。");
        var bytes = draft.CardMode == null && draft.CardsPerPoint == null ? JsonSerializer.SerializeToUtf8Bytes(new {
            candidates = draft.SelectedCandidates(), questions = draft.Questions,
            language = "zh", question = draft.SourceText, title = draft.SourceTitle, route = "",
        }, WorkflowJson.Options) : JsonSerializer.SerializeToUtf8Bytes(new {
            candidates = draft.SelectedCandidates(), questions = draft.Questions,
            language = "zh", question = draft.SourceText, title = draft.SourceTitle, route = "",
            card_mode = draft.EffectiveMode, cards_per_point = draft.EffectiveCount,
        }, WorkflowJson.Options);
        using var response = await GraspMemoEduExport.RequestAsync(Http, HttpMethod.Post, "desktop-import-study", account.Secret, bytes, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("网站未确认导入（HTTP " + (int)response.StatusCode + "），原练习草稿已保留。");
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var result = document.RootElement;
        var digest = GraspMemoEduExport.Hash(bytes);
        var received = result.GetProperty("saved").EnumerateArray().Select(item =>
            (PointId: item.GetProperty("point_id").GetGuid(), CardId: item.GetProperty("card_id").GetGuid())).ToArray();
        if (result.GetProperty("digest").GetString() != digest || !draft.MatchesReceipt(received))
            throw new InvalidDataException("网站回执与本批候选不一致，原练习草稿已保留。");
        return digest;
    }

    internal static GraspMemoEduAccount Load(string root)
    {
        var path = CredentialPath(root);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<GraspMemoEduAccount>(CurrentUserDataProtection.Unprotect(File.ReadAllBytes(path)));
        }
        catch (Exception error) when (error is CredentialStoreException or IOException or JsonException)
        {
            throw new InvalidOperationException("无法读取本机保存的 GraspMemoEdu 授权，请重新绑定。", error);
        }
    }

    internal static async Task<GraspMemoEduAccount> ConnectAsync(string root, Action<string> opened, CancellationToken ct)
    {
        var account = await GraspMemoEduPairing.ConnectAsync(Http, (url, code) =>
        {
            opened(code);
            using var browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }, ct);
        Directory.CreateDirectory(root);
        var path = CredentialPath(root);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, CurrentUserDataProtection.Protect(JsonSerializer.SerializeToUtf8Bytes(account)));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return account;
    }
}
