using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using KnowledgeClipper.Workflow;

internal static class QuickCaptureChecks
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    internal static async Task RunAsync(Assembly assembly, string projectRoot, string receipt)
    {
        var checks = new List<string>();
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            checks.Add(name);
            Console.WriteLine("PASS " + name);
        }

        var dataRoot = Path.Combine(@"D:\Caches\KnowledgeClipper\quick-capture-tests", Guid.NewGuid().ToString("N"));
        var drafts = new ExcerptStore(dataRoot);
        using var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        var endpoint = $"http://127.0.0.1:{((IPEndPoint)port.LocalEndpoint).Port}";
        port.Stop();
        using var host = new HttpListener();
        host.Prefixes.Add(endpoint + "/");
        host.Start();
        WorkflowJson.Save(Path.Combine(dataRoot, "language-settings.json"), new LanguageSettings
        {
            GlobalSelection = false, DefaultToGraspMemoEdu = true, RemNoteSdkEndpoint = endpoint
        });

        var configType = assembly.GetType("KnowledgeClipper.AppConfig", true)!;
        var config = configType.GetMethod("Read")!.Invoke(null, [Path.Combine(projectRoot, "appsettings.json")]);
        configType.GetProperty("WorkDirectory")!.SetValue(config, dataRoot);
        var controllerType = assembly.GetType("KnowledgeClipper.Desktop.Core.DesktopController", true)!;
        var controller = controllerType.GetConstructors(Instance).Single(c => c.GetParameters().Length == 5).Invoke(new object?[5]);
        var mainType = assembly.GetType("KnowledgeClipper.BoundClipperForm", true)!;
        using var main = (Form)mainType.GetConstructor(Instance, null, [configType, controllerType, typeof(bool)], null)!
            .Invoke([config, controller, false]);
        _ = main.Handle;
        mainType.GetMethod("EnableLanguageWorkflow", Instance)!.Invoke(main, null);
        var menu = (ToolStripMenuItem)main.ContextMenuStrip!.Items.Find("knowledge-clipper.desktop.menu.quick-capture", false).Single();
        Check(menu.ShortcutKeyDisplayString == "Ctrl+Alt+N", "Windows registers the global shortcut while the main window is hidden");
        var hotkeyId = (int)mainType.GetField("QuickCaptureHotkeyId", BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue()!;
        void Hotkey() => SendMessage(main.Handle, 0x0312, (IntPtr)hotkeyId, IntPtr.Zero);
        Form Capture() => Application.OpenForms.Cast<Form>().Single(window => window.Name == "knowledge-clipper.excerpt.quick-capture");
        Hotkey();
        using var form = Capture();
        var input = (TextBox)form.Controls.Find("knowledge-clipper.excerpt.quick-capture-input", true).Single();
        Check(form.Visible && !main.Visible && form.ActiveControl == input && Screen.FromControl(form).WorkingArea.Contains(form.Bounds),
            "global shortcut opens a compact, focused input without showing the main window");
        var footer = form.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<TableLayoutPanel>().Single();
        var send = footer.Controls.OfType<Button>().Single();
        var hint = footer.Controls.OfType<Label>().Single();
        Check(footer.ClientRectangle.Contains(send.Bounds) && hint.Right <= send.Left &&
            hint.Width >= hint.GetPreferredSize(Size.Empty).Width, "the Send button and keyboard hint fit at the actual monitor DPI");

        var processKey = form.GetType().GetMethod("ProcessCmdKey", Instance)!;
        bool Press(Keys keys) => (bool)processKey.Invoke(form, [Message.Create(input.Handle, 0x0100, (IntPtr)Keys.Enter, IntPtr.Zero), keys])!;
        Check(Press(Keys.Control | Keys.Enter) && form.Visible && !drafts.All().Any(), "blank Ctrl+Enter creates no draft");
        input.Text = "第一行";
        input.SelectionStart = input.TextLength;
        Check(!Press(Keys.Enter), "plain Enter is left to the multiline editor");
        SendMessage(input.Handle, 0x0102, (IntPtr)'\r', IntPtr.Zero);
        input.AppendText("第二行");
        Check(input.Text == "第一行\r\n第二行" && !drafts.All().Any(), "Enter inserts a newline without sending");
        Hotkey();
        Check(ReferenceEquals(form, Capture()) && input.Text == "第一行\r\n第二行", "opening again retains the same unsent text");
        using (var bitmap = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
            bitmap.Save(Path.ChangeExtension(receipt, ".png"));
        }

        Check(Press(Keys.Control | Keys.Enter) && form.IsDisposed, "Ctrl+Enter saves and closes the input");
        var session = drafts.All().Single();
        Check(session.Original.SelectedText == "第一行\r\n第二行", "the durable draft retains the original multiline text");
        var health = await host.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check(health.Request.Url!.AbsolutePath.EndsWith("/health"), "the shared RemNote connection checks readiness");
        Write(health.Response, new { connected = true, supported = true, sdkResponsive = true, acceptWriteOperations = true, pendingQueueSupported = true });
        var request = await host.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using var body = await JsonDocument.ParseAsync(request.Request.InputStream);
        var plan = body.RootElement.GetProperty("plan").Deserialize<RemNoteExportPlan>(WorkflowJson.Options)!;
        Check(request.Request.Url!.AbsolutePath.EndsWith("/export") && plan.RootTitle == "待处理队列" &&
            plan.DocumentPath.Length == 0 && plan.Cards.All(card => card.Kind == "plain" && card.Back.Length == 0) &&
            plan.Cards.Select(card => string.Concat(card.Front.Select(part => part.Text))).SequenceEqual(["第一行", "第二行"]),
            "sends a single batch with the queue's existing plain entries in line order");

        const string rootId = "fixture-root", separatorId = "fixture-separator";
        object Node(string id, string[] text) => new { remId = id, parentId = rootId, text, backText = Array.Empty<string>(),
            remType = 0, isDocument = false, isCardItem = false, isExtraCardDetail = false, practiceEnabled = false,
            children = Array.Empty<string>(), cardIds = Array.Empty<string>(), cardTypes = Array.Empty<string>(), media = Array.Empty<string>() };
        var ids = plan.Cards.Select((_, index) => $"fixture-rem-{index}").ToArray();
        Write(request.Response, new { plan.SchemaVersion, plan.SourceId, rootRemId = rootId, documentRemId = rootId,
            directoryNodes = new[] { new { remId = rootId, parentId = (string?)null, text = new[] { plan.RootTitle }, isDocument = true } },
            cards = plan.Cards.Select((card, index) => new { card.Key, card.Kind, remIds = new[] { ids[index] },
                childRemIds = Array.Empty<string>(), cardIds = Array.Empty<string>(),
                nodes = new[] { Node(ids[index], card.Front.Select(part => part.Text!).ToArray()) } }),
            batchSeparator = new { remId = separatorId, previousRemId = ids[^1], node = Node(separatorId, []) },
            documentChildren = ids.Append(separatorId) });
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (ExcerptCards.Get(session, drafts, session.Cards.Single().Id).ImportState != ImportState.Verified && DateTime.UtcNow < deadline)
            await Task.Delay(25);
        Check(ExcerptCards.Get(session, drafts, session.Cards.Single().Id).ImportState == ImportState.Verified,
            "the shared importer verifies the entries and their trailing separator");

        menu.PerformClick();
        using var next = Capture();
        Check(next.Controls.Find(input.Name, true).Single().Text == "" && drafts.All().Count() == 1,
            "tray opens a fresh input and the previous send produced one draft");
        next.Close();
        WorkflowJson.Save(receipt, new { passed = true, checks });
    }

    private static void Write(HttpListenerResponse response, object body)
    {
        response.ContentType = "application/json";
        response.Close(JsonSerializer.SerializeToUtf8Bytes(body, WorkflowJson.Options), willBlock: true);
    }
}
