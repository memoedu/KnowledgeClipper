using System.Net;
using System.Text;
using System.Text.Json;
using KnowledgeClipper.Workflow;

var previous=Environment.GetEnvironmentVariable("OPENAI_API_KEY");
if(args.Contains("--live"))
{
    var liveSettings=new LanguageSettings { ApiBaseUrl="https://api.openai.com/v1",Model="gpt-6.2-sol" };
    using var liveHttp=new HttpClient();
    var liveModule=new ContentModule(liveHttp,()=>Environment.GetEnvironmentVariable("DEEPSEEK_KNOWLEDGECLIPPER_API_KEY") ?? "");
    var answer="";
    await liveModule.StreamChatAsync("Answer the arithmetic question briefly.",[],"What is 7 times 8?",[],liveSettings,
        text=>{answer+=text;return Task.CompletedTask;},default,"high");
    if(!answer.Contains("56"))throw new Exception("Live streaming arithmetic failed");
    var config=ModeConfigurationLoader.Load(Path.Combine(args[0],"modes"));
    var translated=await liveModule.ProcessAsync(new CaptureMaterial("好好学习", "好好学习", "source",0,"synthetic",0,DateTimeOffset.UtcNow),"translation",config,
        liveSettings,default);
    if(string.IsNullOrWhiteSpace(translated.Basic?.Back))throw new Exception("Live structured translation failed");
    var imagePath=Path.Combine(args[1],"public-red-square.png");
    var asset=new ImageAsset(imagePath,ImageAsset.Hash(File.ReadAllBytes(imagePath)),"question",1);
    var imageMaterial=new CaptureMaterial("图片是什么颜色？",null,"source",null,"synthetic image",0,DateTimeOffset.UtcNow)
        {VisualQuestion=true,FrontImage=asset};
    var imageAnswer=await liveModule.AnswerAsync(imageMaterial,null,[],"图片是什么颜色？",config,
        liveSettings with {ImageModel="gpt-6.2-sol"},default);
    Directory.CreateDirectory(args[1]);
    WorkflowJson.Save(Path.Combine(args[1],"live.json"),new {stream=answer,structured=translated,image=imageAnswer,externalWrites=false});
    if(!imageAnswer.Answered || !imageAnswer.AnswerText!.Contains("红"))
        throw new Exception("Live image answer failed: "+JsonSerializer.Serialize(imageAnswer));
    Console.WriteLine("PASS live streaming, application-schema translation and image answer through credit recovery");
    return;
}
try
{
    Environment.SetEnvironmentVariable("OPENAI_API_KEY","synthetic-openai-test");
    var settings=new LanguageSettings { ApiBaseUrl="https://api.openai.com/v1",Model="gpt-6.2-sol" };
    foreach(var complete in new[]{true,false})
    {
        using var http=new HttpClient(new Handler(complete));
        var module=new ContentModule(http,()=>throw new Exception("OpenAI must not request a domestic key"));
        var output="";var failed=false;
        try { await module.StreamChatAsync("synthetic instructions",[new ChatMessage {Role="assistant",Parts=[new("text","previous reply")] }],"public arithmetic question",[],settings,s=>{output+=s;return Task.CompletedTask;},default,"high"); }
        catch(IOException){failed=true;}
        if(output!="synthetic answer" || failed==complete)throw new Exception("stream completion/partial-output contract failed");
    }
    using var doc=JsonDocument.Parse("{\"status\":\"incomplete\",\"output\":[]}");
    var rejected=false;try{OpenAiTransport.Text(doc.RootElement);}catch(InvalidDataException){rejected=true;}
    if(!rejected)throw new Exception("incomplete JSON response accepted");
    var retained=new LanguageSettings();
    if(OpenAiTransport.Credential(retained,()=>"legacy-synthetic")!="legacy-synthetic")throw new Exception("retained route changed");
    foreach (var streamError in new[] { false, true })
    {
        var quota = new QuotaHandler("credit_balance_exhausted", streamError);
        using var limited = new HttpClient(quota);
        Environment.SetEnvironmentVariable("OPENAI_API_KEY", "synthetic-openai-quota-" + streamError);
        var module = new ContentModule(limited, () => "synthetic-deepseek");
        for (var i = 0; i < 2; i++)
        {
            var output = "";
            await module.StreamChatAsync("synthetic instructions", [], "public arithmetic", [], settings,
                value => { output += value; return Task.CompletedTask; }, default, "high");
            if (output != "fallback answer") throw new Exception("DeepSeek stream was not consumed");
        }
        if (quota.Primary != 1 || quota.Secondary != 2) throw new Exception("Repeated calls probed an exhausted account");
    }
    var interrupted = new QuotaHandler("credit_balance_exhausted", streamError: true, partial: true);
    using (var limited = new HttpClient(interrupted))
    {
        Environment.SetEnvironmentVariable("OPENAI_API_KEY", "synthetic-openai-partial");
        var module = new ContentModule(limited, () => throw new Exception("Partial output must not cause a backup request"));
        var output = "";
        var interruptedRejected = false;
        try { await module.StreamChatAsync("synthetic", [], "public input", [], settings, s => { output += s; return Task.CompletedTask; }, default); }
        catch (IOException) { interruptedRejected = true; }
        if (!interruptedRejected || output != "partial answer" || interrupted.Secondary != 0) throw new Exception("Partial output was not preserved");
    }
    var rateLimit = new QuotaHandler("rate_limit_exceeded");
    using (var limited = new HttpClient(rateLimit))
    {
        Environment.SetEnvironmentVariable("OPENAI_API_KEY", "synthetic-openai-rate");
        var module = new ContentModule(limited, () => throw new Exception("Ordinary rate limit requested a backup credential"));
        var rejectedRateLimit = false;
        try { await module.StreamChatAsync("synthetic", [], "public input", [], settings, _ => Task.CompletedTask, default); }
        catch (InvalidDataException) { rejectedRateLimit = true; }
        if (!rejectedRateLimit || rateLimit.Primary != 1 || rateLimit.Secondary != 0)
            throw new Exception("Rate limit was incorrectly handled as exhausted credits");
    }
    Console.WriteLine("PASS OpenAI streaming success, interrupted output, stateless history and isolated retained credentials");
    await CheckDesktopCreditFallback(settings with { Model = "gpt-6-luna", ContentMaxRetries = 0 });
}
finally{Environment.SetEnvironmentVariable("OPENAI_API_KEY",previous);}

static async Task CheckDesktopCreditFallback(LanguageSettings settings)
{
    const string meaning = """{"meaning_zh":"带路","pronunciation":"/liːd/"}""";
    HttpResponseMessage Complete() => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            status = "completed",
            output = new[] { new { type = "message", content = new[] { new { type = "output_text", text = meaning } } } }
        }))
    };
    var material = new CaptureMaterial("lead", "She will lead the team.", "source", 9, "public test", 0, DateTimeOffset.UtcNow);
    string? originalDigest = null;
    foreach (var scenario in new[] { "primary", "rate", "quota", "replay", "later-replay" })
    {
        Environment.SetEnvironmentVariable("OPENAI_API_KEY", "synthetic-desktop-credit-" + scenario);
        var primary = new StructuredPrimary(scenario, Complete);
        using var http = new HttpClient(primary);
        var module = new ContentModule(http, () => throw new Exception("Remote fallback read the Windows DeepSeek key"));
        var calls = 0;
        int? sealedAttempt = scenario switch { "replay" => 0, "later-replay" => 1, _ => null };
        var route = new DesktopCreditFallback(async (request, digest, attempt, ct) =>
        {
            calls++;
            originalDigest = digest;
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var body = json.RootElement;
            if (request.RequestUri?.AbsoluteUri != "https://api.deepseek.com/v1/responses" ||
                request.Headers.Authorization != null || attempt != 0 || body.GetProperty("model").GetString() != "deepseek-flash" ||
                body.GetProperty("store").GetBoolean() || body.GetProperty("stream").GetBoolean())
                throw new Exception("Incorrect non-streaming Mac fallback request");
            return Complete();
        }, from => sealedAttempt >= from ? sealedAttempt : null, (digest, attempt, _) =>
        {
            calls++;
            if (digest != originalDigest || attempt != sealedAttempt) throw new Exception("Frozen request identity changed");
            return Task.FromResult(Complete());
        });
        try
        {
            var result = await module.LookupMeaningAsync(material,
                settings with { ContentMaxRetries = sealedAttempt ?? 0 }, "Return the word meaning.", creditFallback: route);
            if (scenario == "rate" || result.MeaningZh != "带路") throw new Exception("Incorrect desktop meaning response");
        }
        catch (InvalidDataException error) when (scenario == "rate" && error.InnerException is HttpRequestException) { }
        if (calls != (scenario == "quota" || sealedAttempt != null ? 1 : 0) || primary.Calls != (sealedAttempt == null ? 1 : 0))
            throw new Exception("Unexpected desktop fallback or primary replay");
    }
    Console.WriteLine("PASS desktop primary, normal rate limit, Mac credit fallback and sealed attempt replay");
}

sealed class StructuredPrimary(string scenario, Func<HttpResponseMessage> complete) : HttpMessageHandler
{
    public int Calls { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls++;
        if (request.RequestUri?.Host != "api.openai.com") throw new Exception("Unexpected Windows provider request");
        return Task.FromResult(scenario == "primary" ? complete() : new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                error = new { code = scenario == "rate" ? "rate_limit_exceeded" : "insufficient_quota" }
            }))
        });
    }
}

sealed class Handler(bool completed):HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        if(request.RequestUri!.AbsolutePath!="/v1/responses" || request.Headers.Authorization!.Parameter!="synthetic-openai-test")throw new Exception("incorrect OpenAI route");
        using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));var root=body.RootElement;
        if(root.GetProperty("store").GetBoolean() || root.TryGetProperty("messages",out _) || root.GetProperty("input")[1].GetProperty("content")[0].GetProperty("type").GetString()!="output_text")throw new Exception("incorrect history/request conversion");
        var stream="data: {\"type\":\"response.output_text.delta\",\"delta\":\"synthetic answer\"}\n\n";
        if(completed)stream+="data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"synthetic answer\"}]}]}}\n\n";
        return new(HttpStatusCode.OK){Content=new StringContent(stream,Encoding.UTF8,"text/event-stream")};
    }
}

sealed class QuotaHandler(string code, bool streamError = false, bool partial = false) : HttpMessageHandler
{
    public int Primary { get; private set; }
    public int Secondary { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri?.Host == "api.openai.com")
        {
            Primary++;
            if (streamError)
            {
                var prefix = partial ? "data: {\"type\":\"response.output_text.delta\",\"delta\":\"partial answer\"}\n\n" : "";
                var error = JsonSerializer.Serialize(new { type = "error", error = new { code } });
                return new(HttpStatusCode.OK) { Content = new StringContent(prefix + "data: " + error + "\n\n", Encoding.UTF8, "text/event-stream") };
            }
            return new(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { error = new { code } }))
            };
        }
        Secondary++;
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        if (request.RequestUri?.AbsoluteUri != "https://api.deepseek.com/v1/responses" ||
            request.Headers.Authorization?.Parameter != "synthetic-deepseek" ||
            body.RootElement.GetProperty("model").GetString() != "deepseek-v4-pro")
            throw new Exception("Invalid fallback host, credential or model");
        const string response = """
            data: {"type":"response.output_text.delta","delta":"fallback answer"}

            data: {"type":"response.completed","response":{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"fallback answer"}]}]}}

            """;
        return new(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "text/event-stream") };
    }
}
