using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KnowledgeClipper.Workflow;

public static class GraspMemoEduPairing
{
    public static async Task<GraspMemoEduAccount> ConnectAsync(HttpClient http, Action<string, string> open,
        CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var challenge = GraspMemoEduExport.Hash(Encoding.ASCII.GetBytes(secret));
        try
        {
            using var begin = await GraspMemoEduExport.RequestAsync(http, HttpMethod.Post, "desktop-begin", secret,
                "{}"u8.ToArray(), timeout.Token);
            if (!begin.IsSuccessStatusCode)
                throw new InvalidOperationException("暂时无法打开 GraspMemoEdu 授权（HTTP " + (int)begin.StatusCode + "）。");

            open(GraspMemoEduExport.Site + "#/settings/knowledge-clipper?desktop=" + challenge,
                challenge[..8].ToUpperInvariant());
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), timeout.Token);
                var account = await StatusAsync(http, secret, timeout.Token);
                if (account != null) return account;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new InvalidOperationException("GraspMemoEdu 授权申请已过期，请重新打开。");
        }
    }

    public static async Task<GraspMemoEduAccount?> StatusAsync(HttpClient http, string secret, CancellationToken ct)
    {
        using var response = await GraspMemoEduExport.RequestAsync(http, HttpMethod.Get, "desktop-status", secret, null, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("GraspMemoEdu 授权已失效，请重新绑定。");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var result = json.RootElement;
        if (result.GetProperty("status").GetString() == "pending") return null;
        var learner = result.GetProperty("learner_id").GetString();
        var name = result.GetProperty("display_name").GetString();
        if (string.IsNullOrWhiteSpace(learner) || string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("网站未返回有效的接收账号。");
        return new GraspMemoEduAccount(learner, name, secret);
    }
}
