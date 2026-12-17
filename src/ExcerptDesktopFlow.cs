using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using KnowledgeClipper.Workflow;

namespace KnowledgeClipper;

internal sealed class ExcerptDesktopFlow : IDisposable
{
    private readonly Form owner;
    private readonly string dataRoot;
    private readonly Action<string> status;
    private readonly ExcerptStore store;
    private readonly LanguageDesktopCapture capture = new(Path.Combine(AppContext.BaseDirectory, "helpers", "selection.cjs"));
    private readonly HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly List<ExcerptDraftForm> forms = new();
    private readonly Dictionary<string, ExcerptSession> quickSessions = new();
    private readonly SemaphoreSlim pendingQueueGate = new(1, 1);
    private LanguageSettings settings;
    private Form history;
    private bool capturing;
    private readonly CancellationTokenSource lifetime = new();
    internal bool CanRestartForUpdate => !capturing && quickSessions.Count == 0;
    internal event Action<ExcerptSession> SessionChanged;
    internal event Action<string> QuickFeedback;
    private void ReportQuickFeedback(string message)
    {
        if (!owner.IsDisposed && !lifetime.IsCancellationRequested) QuickFeedback?.Invoke(message);
    }

    internal ExcerptDesktopFlow(Form owner, string dataRoot, LanguageSettings settings, Action<string> status)
    { this.owner = owner; this.dataRoot = dataRoot; this.settings = settings; this.status = status; store = new(dataRoot); }

    internal void UpdateSettings(LanguageSettings value) => settings = value;
    internal Task StartAsync(SelectionSnapshot selection = null, bool quick = false) => StartSelectionAsync(selection, quick, false);
    internal Task StartPendingSelectionAsync(SelectionSnapshot selection) => StartSelectionAsync(selection, true, true);

    private async Task StartSelectionAsync(SelectionSnapshot selection, bool quick, bool pendingQueue)
    {
        if (capturing) return;
        capturing = true;
        try
        {
            var snapshot = settings with { };
            status("正在取得摘录原文…");
            var material = await capture.CapturePlainTextAsync(snapshot, selection);
            capturing = false;
            var session = ExcerptCards.Create(material, snapshot, store, pendingQueue);
            if (quick) _ = pendingQueue ? CompletePendingAsync(session) : CompleteQuickAsync(session);
            else { Open(session); status("摘录原文已就绪，可直接导入或继续制卡"); }
        }
        catch (Exception ex)
        {
            status("摘录未完成：" + ex.Message);
            if (quick && selection != null && !owner.IsDisposed)
            {
                // No verified material exists yet: do not turn a stale UIA candidate
                // into an apparently valid draft when protected copying failed.
                ReportQuickFeedback("摘录失败：" + ex.Message + "\n请重新选择文字后摘录。");
            }
        }
        finally { capturing = false; }
    }
    internal Task<bool> StartTextAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Task.FromResult(false);
        try
        {
            Open(ExcerptCards.Create(new(text, null, "unavailable", null, "文字框输入", 0, DateTimeOffset.UtcNow), settings, store));
            status("摘录原文已就绪"); return Task.FromResult(true);
        }
        catch (Exception ex) { status("摘录未提交：" + ex.Message); return Task.FromResult(false); }
    }
    internal string StartMaterial(CaptureMaterial material, LanguageSettings snapshot, string imageId = null, bool quick = false)
        => StartExcerpt(material, snapshot, imageId, quick, false);

    internal string StartPendingMaterial(CaptureMaterial material, LanguageSettings snapshot, string imageId = null)
        => StartExcerpt(material, snapshot, imageId, true, true);

    private string StartExcerpt(CaptureMaterial material, LanguageSettings snapshot, string imageId, bool quick, bool pendingQueue)
    {
        var session = ExcerptCards.Create(material, snapshot, store, pendingQueue, imageId);
        if (quick) _ = pendingQueue ? CompletePendingAsync(session) : CompleteQuickAsync(session);
        else Open(session);
        return session.Id;
    }
    internal string StartImages(ImageMaterialJob job, ExcerptFields fields, ModeSnapshot mode, bool quick = false)
    {
        var original = new CaptureMaterial("正面图片 " + job.Questions.Length + " 张", null, "unavailable", null,
            "图片采集 " + job.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), 0, job.CreatedAt);
        var session = new ExcerptSession { Original = original, Settings = job.Settings, ImageMaterialId = job.Id };
        var exportMode = mode == null ? new ModeSnapshot(ExportRouting.BuiltinModes.Single(m => m.Id == "image-original"), "", "") : mode with { Definition = mode.Definition with { OutputKind = "excerpt" } };
        ExcerptCards.Add(session, store, fields, job.Answers.Length > 0 ? "正面与反面图片" : mode?.Definition.Name ?? "原图", exportMode);
        if (quick) _ = CompleteQuickAsync(session); else Open(session, true);
        return session.Id;
    }
    private Task CompleteQuickAsync(ExcerptSession session) => ImportQuickAsync(session, false);
    private Task CompletePendingAsync(ExcerptSession session) => ImportQuickAsync(session, true);

    private async Task ImportQuickAsync(ExcerptSession session, bool pending)
    {
        quickSessions[session.Id] = session;
        var ct = lifetime.Token;
        var enteredQueue = false;
        try
        {
            if (pending)
            {
                await pendingQueueGate.WaitAsync(ct);
                enteredQueue = true;
            }
            using var request = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
            await FloatingQuickImport.ExcerptAsync(session, store, LanguageGraspMemoEdu.Router(request, dataRoot), ct);
            status("快捷摘录已完成 · " + ExportRouting.ResultSummary(ExcerptCards.Get(session, store, session.Cards[0].Id)));
            ReportQuickFeedback(pending ? "已加入待处理队列" :
                "摘录成功 · " + ExportRouting.ResultSummary(ExcerptCards.Get(session, store, session.Cards[0].Id)));
        }
        catch (AnkiPendingException)
        {
            status("摘录已保存，等待 Anki 打开后自动导入。");
            ReportQuickFeedback("摘录已保存，等待 Anki 打开后导入");
        }
        catch (Exception ex)
        {
            if (lifetime.IsCancellationRequested || owner.IsDisposed) return;
            var card = ExcerptCards.Get(session, store, session.Cards[0].Id);
            card.ImportError ??= ex.Message; store.Cards.Save(card);
            status("快捷摘录需要继续确认：" + ex.Message);
            Open(session);
            ReportQuickFeedback("摘录失败：" + ex.Message);
        }
        finally
        {
            if (enteredQueue) pendingQueueGate.Release();
            quickSessions.Remove(session.Id);
            if (!owner.IsDisposed) SessionChanged?.Invoke(session);
        }
    }
    internal void Resume(string id) => Open(store.Find(id) ?? throw new InvalidOperationException("找不到已保存的摘录。"));
    private ModeSnapshot[] Modes() => ExcerptModeLoader.Load(
        string.IsNullOrWhiteSpace(settings.ExcerptModesDirectory) ? Path.Combine(AppContext.BaseDirectory, "modes") : settings.ExcerptModesDirectory,
        Path.Combine(dataRoot, "modes"));
    internal void PendingImportChanged(ClipDraft draft)
    {
        foreach (var form in forms.ToArray())
            if (!form.IsDisposed && form.Session.Cards.Any(card => card.Id == draft.Id))
            { form.RefreshImportState(); SessionChanged?.Invoke(form.Session); }
        // The history listener treats this event as an invalidation signal.
        SessionChanged?.Invoke(null);
    }
    private void Open(ExcerptSession session, bool newImages = false)
    {
        // History can reopen while the background import owns the session gate.
        // Keep that live session so a manual retry queues behind the same import.
        if (quickSessions.TryGetValue(session.Id, out var active)) session = active;
        var existing = forms.FirstOrDefault(f => !f.IsDisposed && f.Session.Id == session.Id);
        if (existing != null) { existing.Show(); existing.Activate(); return; }
        var form = new ExcerptDraftForm(session, store, Modes, async (mode, ct) =>
        {
            var content = new ContentModule(http, () => ContentCredentials.Resolve());
            var result = await content.ProcessExcerptAsync(session.Original, mode, session.Settings, ct);
            ExcerptCards.Add(session, store, result, mode.Definition.Name, mode);
        }, async (ids, ct, changed) =>
        {
            using var request = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
            var remaining = new List<string>();
            foreach (var id in ids)
            {
                var draft = ExcerptCards.Get(session, store, id);
                if (!draft.Settings.AutoSyncStudyCards || draft.ConfirmedNote != null ||
                    ExportRouting.For(draft) != ExportDestination.GraspMemoEdu)
                { remaining.Add(id); continue; }
                if (draft.ImportState == ImportState.Verified) continue;
                try
                {
                    var account = LanguageGraspMemoEdu.Load(dataRoot) ?? throw new InvalidOperationException("请先绑定网站。");
                    var sync = draft.ExcerptSync ??= new() { Id = draft.Id, SyncAccount = account.LearnerId };
                    await LanguageGraspMemoEdu.SyncCardAsync(dataRoot, draft, sync, () => store.Cards.Save(draft));
                    draft.ImportState = ImportState.Verified;
                    draft.ImportError = null;
                }
                catch (Exception ex)
                {
                    draft.ImportState = ImportState.Unknown;
                    draft.ImportError = ex.Message;
                    throw;
                }
                finally { store.Cards.Save(draft); }
            }
            if (remaining.Count != 0)
                await ExcerptCards.ImportAsync(session, store, LanguageGraspMemoEdu.Router(request, dataRoot), remaining, ct, changed);
        });
        form.CardsChanged += changed => SessionChanged?.Invoke(changed);
        if (newImages) form.Shown += (_, _) => form.SyncNewCards(0);
        // The topmost capture bar must not make the card editor topmost too.
        forms.Add(form); form.FormClosed += (_, _) => forms.Remove(form); form.Show();
    }
    internal void ShowRecent()
    {
        if (history != null && !history.IsDisposed) { history.Show(); history.Activate(); return; }
        history = new Form { Text = "最近摘录", Width = 640, Height = 460, Font = new Font("微软雅黑", 10), StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill, DisplayMember = "Label" };
        list.Items.AddRange(store.Recent().Select(session => new HistoryItem(session,
            session.Original.CapturedAt.ToLocalTime().ToString("MM-dd HH:mm") + "  " + session.Original.SelectedText.Replace("\n", " ").TakeText(45))).ToArray());
        var open = new Button { Text = "打开摘录", Dock = DockStyle.Bottom, Height = 38 };
        void Selected() { if (list.SelectedItem is HistoryItem item) Open(item.Session); }
        open.Click += (_, _) => Selected(); list.DoubleClick += (_, _) => Selected();
        history.Controls.Add(list); history.Controls.Add(open); history.Show(owner);
    }
    private sealed record HistoryItem(ExcerptSession Session, string Label);
    public void Dispose()
    { lifetime.Cancel(); foreach (var form in forms.ToArray()) form.Close(); history?.Close(); http.Dispose(); lifetime.Dispose(); }
}
