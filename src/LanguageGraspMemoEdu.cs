using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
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

    internal static CardImportRouter Router(HttpClient other, string root) => new(other, Http, () => Load(root));

    internal static async Task<string> ImportStudyAsync(StudyAuthoringDraft draft, GraspMemoEduAccount account, CancellationToken ct)
    {
        if (draft.ImportLearner != account.LearnerId || draft.Questions == null)
            throw new InvalidOperationException("接收账号已变化，原练习草稿保留在本机。");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new {
            candidates = draft.SelectedCandidates(), questions = draft.Questions,
            language = "zh", question = draft.SourceText, title = draft.SourceTitle, route = "",
        }, WorkflowJson.Options);
        using var response = await GraspMemoEduExport.RequestAsync(Http, HttpMethod.Post, "desktop-import-study", account.Secret, bytes, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("网站未确认导入（HTTP " + (int)response.StatusCode + "），原练习草稿已保留。");
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var result = document.RootElement;
        var digest = GraspMemoEduExport.Hash(bytes);
        var ids = result.GetProperty("saved").EnumerateArray().Select(item => item.GetProperty("point_id").GetGuid()).ToArray();
        if (result.GetProperty("digest").GetString() != digest || ids.Length != draft.Selected.Length || !ids.ToHashSet().SetEquals(draft.Selected))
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
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var challenge = GraspMemoEduExport.Hash(Encoding.ASCII.GetBytes(secret));
        using var begin = await GraspMemoEduExport.RequestAsync(Http, HttpMethod.Post, "desktop-begin", secret, "{}"u8.ToArray(), timeout.Token);
        if (!begin.IsSuccessStatusCode) throw new InvalidOperationException("暂时无法打开 GraspMemoEdu 授权（HTTP " + (int)begin.StatusCode + "）。");
        opened(challenge[..8].ToUpperInvariant());
        using (Process.Start(new ProcessStartInfo(GraspMemoEduExport.Site + "#/settings/knowledge-clipper?desktop=" + challenge) { UseShellExecute = true })) { }
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), timeout.Token);
                using var status = await GraspMemoEduExport.RequestAsync(Http, HttpMethod.Get, "desktop-status", secret, null, timeout.Token);
                if (status.StatusCode == HttpStatusCode.Unauthorized)
                    throw new InvalidOperationException("GraspMemoEdu 授权申请已过期，请重新打开。");
                status.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await status.Content.ReadAsByteArrayAsync(timeout.Token));
                var result = json.RootElement;
                if (result.GetProperty("status").GetString() == "pending") continue;
                var learner = result.GetProperty("learner_id").GetString();
                var name = result.GetProperty("display_name").GetString();
                if (string.IsNullOrWhiteSpace(learner) || string.IsNullOrWhiteSpace(name))
                    throw new InvalidDataException("网站未返回有效的接收账号。");
                var account = new GraspMemoEduAccount(learner, name, secret);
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
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new InvalidOperationException("GraspMemoEdu 授权申请已过期，请重新打开。");
        }
    }
}
