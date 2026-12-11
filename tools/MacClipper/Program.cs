using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using KnowledgeClipper.Workflow;

[assembly: SupportedOSPlatform("macos")]

const string keychainService = "org.memoedu.knowledge-clipper.website";
var data = Environment.GetEnvironmentVariable("KNOWLEDGECLIPPER_DATA")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "KnowledgeClipper");
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(2) };
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };

try
{
    if (args is ["bind"])
    {
        var account = await GraspMemoEduPairing.ConnectAsync(http, (url, code) =>
        {
            Console.WriteLine("请在浏览器登录接收账号，然后核对配对码 " + code + " 并授权。");
            using var browser = Start("/usr/bin/open", [url]);
        }, cancel.Token);
        await RunSecurityAsync(["-i"], $"add-generic-password -U -s {keychainService} -a default -w {account.Secret}");
        var stored = await BoundAccount();
        if (stored.Secret != account.Secret)
            throw new InvalidOperationException("macOS 钥匙串中仍是原授权。");
        Console.WriteLine("已绑定 " + account.DisplayName + "。导入将发送到该账号的个人自由学习。");
    }
    else if (args is ["status"])
    {
        var account = await BoundAccount();
        Console.WriteLine("已绑定 " + account.DisplayName);
    }
    else if (args is ["import", _] or ["import", _, _])
    {
        var account = await BoundAccount();
        var front = ReadFile(args[1]);
        var back = args.Length == 3 ? ReadFile(args[2]) : null;
        var title = Path.GetFileName(args[1]);
        var identity = GraspMemoEduExport.Hash(Encoding.UTF8.GetBytes(
            string.Join("\n", account.LearnerId, title, front.Hash, back?.Hash)));
        var id = new Guid(Convert.FromHexString(identity[..32]));
        Directory.CreateDirectory(data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using var importLock = new FileStream(Path.Combine(data, "file-import.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var store = new DraftStore(data, "file-imports");
        var draft = store.Find(id.ToString("N"));
        if (draft == null)
        {
            var kind = back != null ? "card" : "excerpt";
            var material = new CaptureMaterial(front.Text, null, "unavailable", null, title, 0, DateTimeOffset.UtcNow);
            var item = GraspMemoEduExport.LocalFile(id, material, front.Text, back?.Text ?? "",
                KeepImage(front, "question"), back == null ? null : KeepImage(back, "answer"), back != null);
            draft = new ClipDraft {
                Id = id.ToString("N"), Original = material, Material = material,
                Settings = new LanguageSettings { DefaultToGraspMemoEdu = true }, Configuration = new("", []),
                Input = new("local-file", kind), ConfirmedDestination = ExportDestination.GraspMemoEdu,
                ConfirmedStudyAccount = account.LearnerId, ConfirmedStudy = [item], ImportState = ImportState.Ready,
            };
            store.Save(draft);
        }
        await new CardImportRouter(http, http, () => account).ImportAsync(draft, store, cancel.Token);
        Console.WriteLine("网站已收录 " + id);
    }
    else
    {
        Console.WriteLine("knowledge-clipper bind | status | import <正面.md、.txt 或 .png> [反面文件]");
        return args.Length == 0 || args is ["--help"] ? 0 : 2;
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error is OperationCanceledException ? "操作已取消。" : error.Message);
    return 1;
}

async Task<GraspMemoEduAccount> BoundAccount()
{
    var secret = (await RunSecurityAsync(["find-generic-password", "-s", keychainService, "-a", "default", "-w"])).Trim();
    if (secret.Length != 64 || secret.Any(c => !Uri.IsHexDigit(c)))
        throw new InvalidOperationException("请先用 knowledge-clipper bind 绑定网站账号。");
    return await GraspMemoEduPairing.StatusAsync(http, secret, cancel.Token)
        ?? throw new InvalidOperationException("请先在网站完成授权。");
}

async Task<string> RunSecurityAsync(string[] arguments, string? command = null)
{
    var info = new ProcessStartInfo("/usr/bin/security") {
        RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = command != null,
    };
    foreach (var argument in arguments) info.ArgumentList.Add(argument);
    using var process = Process.Start(info) ?? throw new InvalidOperationException("无法打开 macOS 钥匙串。");
    var output = process.StandardOutput.ReadToEndAsync(cancel.Token);
    var errors = process.StandardError.ReadToEndAsync(cancel.Token);
    if (command != null)
    {
        await process.StandardInput.WriteLineAsync(command);
        process.StandardInput.Close();
    }
    await process.WaitForExitAsync(cancel.Token);
    var error = await errors;
    if (process.ExitCode != 0 || error.Contains("SecKeychain", StringComparison.Ordinal))
        throw new InvalidOperationException("macOS 钥匙串未完成操作。请检查授权，或重新绑定网站。");
    return await output;
}

static Process Start(string executable, string[] arguments)
{
    var info = new ProcessStartInfo(executable);
    foreach (var argument in arguments) info.ArgumentList.Add(argument);
    return Process.Start(info) ?? throw new InvalidOperationException("无法打开默认浏览器。");
}

static LocalFile ReadFile(string path)
{
    var extension = Path.GetExtension(path).ToLowerInvariant();
    if (extension is not (".md" or ".txt" or ".png"))
        throw new InvalidDataException("支持 Markdown、UTF-8 文本和 PNG。");
    using var file = File.OpenRead(path);
    if (file.Length > (extension == ".png" ? 32 * 1024 * 1024 : 80_000))
        throw new InvalidDataException("文件超过网站导入上限。");
    var bytes = new byte[(int)file.Length];
    file.ReadExactly(bytes);
    var hash = GraspMemoEduExport.Hash(bytes);
    if (extension == ".png") return new("", hash, bytes);
    var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
    return new(text, hash, null);
}

ImageAsset? KeepImage(LocalFile file, string role)
{
    if (file.Image == null) return null;
    var assets = Path.Combine(data, "file-assets");
    Directory.CreateDirectory(assets, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    var path = Path.Combine(assets, file.Hash + ".png");
    var asset = new ImageAsset(path, file.Hash, role, 1);
    if (!File.Exists(path))
    {
        using var pending = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None);
        pending.Write(file.Image);
        pending.Close();
        File.Move(path + ".tmp", path);
    }
    asset.ReadVerified();
    return asset;
}

sealed record LocalFile(string Text, string Hash, byte[]? Image);
