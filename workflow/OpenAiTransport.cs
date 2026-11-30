using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KnowledgeClipper.Workflow;

// Provider-specific transport only; content validation and draft ownership stay in the existing workflow.
public static class OpenAiTransport
{
    private sealed class CreditState
    {
        internal DateTimeOffset NextProbe;
        internal bool Probing;
    }

    private static readonly ConcurrentDictionary<string, CreditState> Credits = new();
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromMinutes(15);
    private const string PrimaryResponsesUrl = "https://api.openai.com/v1/responses";

    public static bool Selected(LanguageSettings settings) => new Uri(settings.ApiBaseUrl).Host == "api.openai.com";
    public static string Credential(LanguageSettings settings, Func<string> legacy)
    {
        if (!Selected(settings)) return legacy();
        var value = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(value))
        {
            var file = Environment.GetEnvironmentVariable("OPENAI_ENV_FILE") ?? @"D:\AppData\OpenAI\.env.local";
            value = File.ReadLines(file).FirstOrDefault(line => line.StartsWith("OPENAI_API_KEY="))?[15..].Trim().Trim('"', '\'');
        }
        return !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidOperationException("未配置 OpenAI API 凭据。");
    }

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request,
        Func<string> existingDeepSeekKey, HttpCompletionOption completion, CancellationToken ct,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sendAlternate = null)
    {
        var state = StateFor(client, request);
        if (state == null || request.Content == null)
            return await client.SendAsync(request, completion, ct);
        string? fallbackKey = null;
        bool probe = false, usingFallback;
        lock (state)
        {
            usingFallback = state.Probing || DateTimeOffset.UtcNow < state.NextProbe;
            if (usingFallback && sendAlternate == null)
            {
                fallbackKey = DeepSeekKey(existingDeepSeekKey);
                usingFallback = fallbackKey != null;
            }
            if (!usingFallback && !state.Probing && state.NextProbe != default)
            {
                state.Probing = true;
                probe = true;
            }
        }
        if (!usingFallback)
        {
            try
            {
                var response = await client.SendAsync(request, completion, ct);
                if (response.IsSuccessStatusCode)
                {
                    if (completion != HttpCompletionOption.ResponseHeadersRead)
                        lock (state) state.NextProbe = default;
                    return response;
                }
                if (response.StatusCode != HttpStatusCode.TooManyRequests) return response;
                try
                {
                    using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                    if (error.RootElement.ValueKind != JsonValueKind.Object ||
                        !error.RootElement.TryGetProperty("error", out var fields) || fields.ValueKind != JsonValueKind.Object)
                        return response;
                    if (!IsCreditCode(ErrorCode(fields)))
                        return response;
                    if (sendAlternate == null)
                    {
                        fallbackKey = DeepSeekKey(existingDeepSeekKey);
                        if (fallbackKey == null) return response;
                    }
                }
                catch (JsonException) { return response; }
                catch { response.Dispose(); throw; }
                response.Dispose();
                MarkExhausted(state);
            }
            finally
            {
                if (probe)
                {
                    lock (state)
                    {
                        state.Probing = false;
                        if (state.NextProbe != default) state.NextProbe = DateTimeOffset.UtcNow + ProbeInterval;
                    }
                }
            }
        }
        return await SendAlternateAsync(client, request.Content, fallbackKey, completion, ct, sendAlternate);
    }

    internal static bool StreamCreditsExhausted(JsonElement item)
    {
        if (IsCreditCode(ErrorCode(item))) return true;
        if (item.TryGetProperty("error", out var streamError) && streamError.ValueKind == JsonValueKind.Object &&
            IsCreditCode(ErrorCode(streamError))) return true;
        return item.TryGetProperty("response", out var response) &&
            response.ValueKind == JsonValueKind.Object && response.TryGetProperty("error", out var error) &&
            error.ValueKind == JsonValueKind.Object && IsCreditCode(ErrorCode(error));
    }

    internal static async Task<HttpResponseMessage?> RecoverStreamAsync(HttpClient client, HttpRequestMessage request,
        HttpResponseMessage rejected, Func<string> existingDeepSeekKey, CancellationToken ct)
    {
        if (!IsPrimary(rejected, request) || StateFor(client, request) is not { } state ||
            request.Content == null || DeepSeekKey(existingDeepSeekKey) is not { } key) return null;
        MarkExhausted(state);
        return await SendAlternateAsync(client, request.Content, key, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    internal static void ConfirmStreamSuccess(HttpClient client, HttpRequestMessage request, HttpResponseMessage response)
    {
        if (IsPrimary(response, request) && StateFor(client, request) is { } state)
            lock (state) state.NextProbe = default;
    }

    private static bool IsPrimary(HttpResponseMessage response, HttpRequestMessage original) =>
        (response.RequestMessage ?? original).RequestUri?.AbsoluteUri == PrimaryResponsesUrl;

    private static CreditState? StateFor(HttpClient client, HttpRequestMessage request)
    {
        var key = request.Headers.Authorization?.Parameter ?? client.DefaultRequestHeaders.Authorization?.Parameter;
        if (key == null || request.RequestUri?.AbsoluteUri != PrimaryResponsesUrl) return null;
        var account = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Credits.GetOrAdd(account, _ => new CreditState());
    }

    private static void MarkExhausted(CreditState state)
    {
        lock (state) state.NextProbe = DateTimeOffset.UtcNow + ProbeInterval;
    }

    private static bool IsCreditCode(string? code) => code is "credit_balance_exhausted" or "insufficient_quota";

    private static string? ErrorCode(JsonElement error)
    {
        if (error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String) return code.GetString();
        return error.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString() : null;
    }

    private static async Task<HttpResponseMessage> SendAlternateAsync(HttpClient client, HttpContent content, string? key,
        HttpCompletionOption completion, CancellationToken ct,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? sendAlternate = null)
    {
        var payload = JsonNode.Parse(await content.ReadAsStringAsync(ct))!.AsObject();
        var images = payload["input"]?.AsArray().Any(message => message?["content"] is JsonArray parts &&
            parts.Any(part => (string?)part?["type"] == "input_image")) == true;
        var high = (string?)payload["reasoning"]?["effort"] is "high" or "xhigh" or "max";
        payload["model"] = !images && high ? "deepseek-v4-pro" : "deepseek-flash";
        if (high) payload["reasoning"] = new JsonObject { ["effort"] = "high" };
        else payload.Remove("reasoning");
        using var alternate = new HttpRequestMessage(HttpMethod.Post, "https://api.deepseek.com/v1/responses");
        alternate.Content = JsonContent.Create(payload);
        HttpResponseMessage response;
        if (sendAlternate == null)
        {
            alternate.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            response = await client.SendAsync(alternate, completion, ct);
        }
        else response = await sendAlternate(alternate, ct);
        response.RequestMessage ??= alternate;
        return response;
    }

    private static string? DeepSeekKey(Func<string> legacy)
    {
        var key = legacy();
        if (!string.IsNullOrWhiteSpace(key)) return key;
        key = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
        if (string.IsNullOrWhiteSpace(key) && OperatingSystem.IsWindows())
            key = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY", EnvironmentVariableTarget.User);
        return string.IsNullOrWhiteSpace(key) ? null : key;
    }

    public static object Payload(string model, IEnumerable<object> messages, int? maxTokens, bool json, bool stream, string? effort = null)
    {
        var input = messages.Select(message =>
        {
            var m = JsonSerializer.SerializeToElement(message);
            var role = m.GetProperty("role").GetString()!;
            var content = m.GetProperty("content");
            if (content.ValueKind == JsonValueKind.String) return (object)new { role, content = (object)content.GetString()! };
            return new { role, content = (object)content.EnumerateArray().Select(part =>
                part.GetProperty("type").GetString() == "image_url"
                    ? (object)new { type = "input_image", image_url = part.GetProperty("image_url").GetProperty("url").GetString(), detail = "high" }
                    : new { type = role == "assistant" ? "output_text" : "input_text", text = part.GetProperty("text").GetString() }).ToArray() };
        }).ToArray();
        var body = new Dictionary<string, object> { ["model"] = model, ["input"] = input, ["store"] = false,
            ["stream"] = stream, ["reasoning"] = new { effort = effort ?? "low" },
            ["text"] = json ? new { format = (object)new { type = "json_object" }, verbosity = "medium" } : new { verbosity = "medium" } };
        if (maxTokens != null) body["max_output_tokens"] = maxTokens.Value;
        return body;
    }
    public static string Text(JsonElement response)
    {
        if (response.GetProperty("status").GetString() != "completed") throw new InvalidDataException("OpenAI 响应未完整结束。");
        var text = string.Concat(response.GetProperty("output").EnumerateArray().Where(x => x.GetProperty("type").GetString() == "message")
            .SelectMany(x => x.GetProperty("content").EnumerateArray()).Where(x => x.GetProperty("type").GetString() == "output_text")
            .Select(x => x.GetProperty("text").GetString()));
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("OpenAI 响应为空或被拒绝。");
        return text;
    }
}
