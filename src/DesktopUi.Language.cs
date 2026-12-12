using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Net.Http;
using System.Threading;
using System.Runtime.InteropServices;
using KnowledgeClipper.Workflow;
using System.Windows.Forms;
using KnowledgeClipper.Desktop.Core;

namespace KnowledgeClipper;

internal sealed partial class BoundClipperForm
{
    private LanguageDesktopFlow languageFlow;
    private ExcerptDesktopFlow excerptFlow;
    private ImageDesktopFlow imageFlow;
    private RecordHistoryFlow historyFlow;
    private MeaningPopup quickFeedbackPopup;
    private LanguageSelectionMonitor selectionMonitor;
    private LanguageSelectionDot selectionDot;
    private ClipboardImageMonitor clipboardImageMonitor;
    private LanguageSelectionDot clipboardImageDot;
    private LanguageSelectionDot clipboardTextDot;
    private ToolStripMenuItem textDotItem, imageDotItem;
    private bool languageWindowShown;
    private LanguageSettingsForm languageSettingsForm;
    private ExcerptDestinationForm excerptDestinationForm;
    private ExcerptQuickCaptureForm quickCaptureForm;
    private const int ExcerptDestinationHotkeyId = 0x4B43;
    private const int ReplayLastHotkeyId = 0x4B44;
    private const int OcrHotkeyId = 0x4B45;
    private const int QuickCaptureHotkeyId = 0x4B46;
    private const string QuickCaptureShortcut = "Ctrl+Alt+N";
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    private bool excerptDestinationHotkeyRegistered;
    private IntPtr excerptDestinationHotkeyHandle;
    private bool replayLastHotkeyRegistered;
    private IntPtr replayLastHotkeyHandle;
    private IntPtr ocrHotkeyHandle;
    private IntPtr quickCaptureHotkeyHandle;
    private ToolStripMenuItem quickCaptureItem;
    private AnkiPendingQueue ankiPending;
    private readonly HttpClient pendingAnkiHttp = new();
    private readonly CancellationTokenSource pendingAnkiLifetime = new();
    private readonly System.Windows.Forms.Timer pendingAnkiTimer = new() { Interval = 5000 };
    internal void EnableLanguageWorkflow()
    {
        languageFlow = new LanguageDesktopFlow(this, config.WorkDirectory,
            message => SetStatus(message, Color.FromArgb(38, 90, 150), Color.FromArgb(238, 245, 255)), settings, config);
        excerptFlow = new ExcerptDesktopFlow(this, config.WorkDirectory, languageFlow.Settings,
            message => SetStatus(message, Color.FromArgb(38, 90, 150), Color.FromArgb(238, 245, 255)));
        languageFlow.QuickFeedback += ShowQuickFeedback;
        excerptFlow.QuickFeedback += ShowQuickFeedback;
        imageFlow = new ImageDesktopFlow(this, config, languageFlow, excerptFlow);
        historyFlow = new RecordHistoryFlow(this, config.WorkDirectory, languageFlow, excerptFlow);
        ankiPending = new AnkiPendingQueue(config.WorkDirectory, pendingAnkiHttp);
        ankiPending.Changed += (draft, store) =>
        {
            if (IsDisposed) return;
            if (store.DirectoryPath.EndsWith("excerpt-cards", StringComparison.OrdinalIgnoreCase)) excerptFlow.PendingImportChanged(draft);
            else languageFlow.PendingImportChanged(draft);
            SetStatus(draft.AwaitingAnki ? "内容已保存，等待 Anki 打开。" : draft.ImportState == ImportState.Verified ? "待导入内容已自动导入 Anki 并核验。" : draft.ImportError,
                Color.FromArgb(38, 90, 150), Color.FromArgb(238, 245, 255));
        };
        pendingAnkiTimer.Tick += async (_, _) =>
        {
            try { await ankiPending.PumpAsync(pendingAnkiLifetime.Token); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!IsDisposed) SetStatus("待导入检查未完成：" + ex.Message, Color.DarkRed, Color.MistyRose); }
        };
        pendingAnkiTimer.Start();
        FormClosed += (_, _) => { pendingAnkiTimer.Stop(); pendingAnkiTimer.Dispose(); pendingAnkiLifetime.Cancel(); ankiPending.Dispose(); pendingAnkiHttp.Dispose(); };
        ((RecordHistoryButton)statusButton).SeparateHistoryClick = true;
        controller.ScreenshotSubmission = imageFlow.Submit;
        selectionDot = new LanguageSelectionDot((selection, action) => {
            var current = selectionMonitor.TryConsume(selection);
            selectionDot.HideSelection();
            languageFlow.HideMeaning();
            if (current)
            {
                _ = action switch {
                    DesktopFloatingDots.Later => excerptFlow.StartPendingSelectionAsync(selection),
                    DesktopFloatingDots.Excerpt => excerptFlow.StartAsync(selection, languageFlow.Settings.QuickExcerpt),
                    DesktopFloatingDots.Read => languageFlow.StartLanguageAsync(selection, languageFlow.Settings.QuickLanguage),
                    _ => throw new InvalidOperationException("未知的文字浮点操作。")
                };
            }
            else SetStatus("选区已变化，请重新选择文字", Color.FromArgb(38, 90, 150), Color.FromArgb(238, 245, 255));
        });
        selectionMonitor = new LanguageSelectionMonitor(this, Path.Combine(AppContext.BaseDirectory, "helpers", "selection.cjs"),
            point => selectionDot.ContainsScreenPoint(point),
            selection =>
            {
                if (clipboardTextDot.Visible || clipboardImageDot.Visible) return;
                selectionDot.ShowSelection(selection);
                languageFlow.PrepareSpeech();
            }, () => selectionDot.HideSelection(),
            message => SetStatus("自动选词未完成：" + message, Color.FromArgb(38, 90, 150), Color.FromArgb(238, 245, 255)));
        clipboardImageDot = LanguageSelectionDot.ForImages((snapshot, action) => _ = HandleClipboardImageAsync(snapshot, action));
        clipboardTextDot = LanguageSelectionDot.ForCopiedText(HandleClipboardText);
        var imageLinks = new ClipboardImageLinkLoader(() => languageFlow.Settings.NodePath,
            Path.Combine(AppContext.BaseDirectory, "helpers", "render-svg.cjs"));
        clipboardImageMonitor = new ClipboardImageMonitor(this,
            snapshot => { selectionDot.HideSelection(); clipboardImageDot.ShowImage(snapshot); },
            () => { clipboardImageDot.HideImage(); clipboardTextDot.HideSelection(); },
            message => SetStatus("复制浮点未显示：" + message, Color.FromArgb(38, 90, 150), Color.FromArgb(238, 245, 255)),
            isDotPoint: point => clipboardImageDot.ContainsScreenPoint(point) || clipboardTextDot.ContainsScreenPoint(point),
            loadLink: imageLinks.LoadAsync,
            textSelected: snapshot => { selectionDot.HideSelection(); clipboardTextDot.ShowClipboard(snapshot); });
        textDotItem = new ToolStripMenuItem("文字浮点") { CheckOnClick = true, Name = "knowledge-clipper.desktop.menu.dot.text" };
        imageDotItem = new ToolStripMenuItem("图片浮点") { CheckOnClick = true, Name = "knowledge-clipper.desktop.menu.dot.image" };
        textDotItem.Click += (_, _) => languageFlow.SaveSettings(languageFlow.Settings with { GlobalSelection = textDotItem.Checked });
        imageDotItem.Click += (_, _) => languageFlow.SaveSettings(languageFlow.Settings with { ClipboardImageDotEnabled = imageDotItem.Checked });
        var destinationItem = new ToolStripMenuItem("原文摘录目标…") { Name = "knowledge-clipper.desktop.menu.excerpt-destination" };
        destinationItem.Click += (_, _) => ShowExcerptDestination();
        quickCaptureItem = new ToolStripMenuItem("录入待处理队列…") { Name = "knowledge-clipper.desktop.menu.quick-capture" };
        quickCaptureItem.Click += (_, _) => ShowQuickCapture();
        var index = ContextMenuStrip.Items.IndexOf(originalItem) + 1;
        ContextMenuStrip.Items.Insert(index, textDotItem); ContextMenuStrip.Items.Insert(index + 1, imageDotItem);
        ContextMenuStrip.Items.Insert(index + 2, destinationItem);
        ContextMenuStrip.Items.Insert(index + 3, quickCaptureItem);
        HandleCreated += (_, _) => { BindExcerptDestinationHotkey(); BindOcrHotkey(); BindQuickCaptureHotkey(); };
        HandleDestroyed += (_, _) => { UnbindExcerptDestinationHotkey(); UnbindOcrHotkey(); UnbindQuickCaptureHotkey(); };
        languageFlow.SettingsChanged += ApplyLanguageSettings;
        Shown += (_, _) => { languageWindowShown = true; ApplyGlobalSelectionSetting(); };
        ApplyLanguageSettings();
        FormClosed += (_, _) => quickCaptureForm?.Close();
        FormClosed += (_, _) => { UnbindExcerptDestinationHotkey(); if (excerptDestinationForm != null && !excerptDestinationForm.IsDisposed) excerptDestinationForm.Close(); clipboardImageMonitor.Dispose(); clipboardImageDot.Dispose(); clipboardTextDot.Dispose(); selectionMonitor.Dispose(); selectionDot.Dispose(); historyFlow.Dispose(); imageFlow.Dispose(); languageFlow.Dispose(); excerptFlow.Dispose(); quickFeedbackPopup?.Dispose(); };
        SetStatus("选中文字后点语言或摘录", Color.FromArgb(38, 90, 150), Color.FromArgb(238, 245, 255));
        BindOcrHotkey();
        BindQuickCaptureHotkey();
        _ = Task.Run(() => ImageOcrLauncher.CleanExpiredImages(config.WorkDirectory));
    }

    private void ShowQuickFeedback(string message)
    {
        if (IsDisposed) return;
        quickFeedbackPopup ??= new MeaningPopup { Name = "knowledge-clipper.quick.feedback-popup", Text = "快捷处理结果" };
        // Same presentation and dismissal as meaning, without a replay handler.
        quickFeedbackPopup.ShowMeaning(message.TakeText(140), Cursor.Position);
    }

    private void ApplyLanguageSettings()
    {
        settings.ContextModeEnabled = languageFlow.Settings.ContextEnabled;
        settings.ContextGranularity = languageFlow.Settings.ContextGranularity;
        excerptFlow.UpdateSettings(languageFlow.Settings);
        BindExcerptDestinationHotkey();
        var original = languageFlow.Settings.OriginalImageMode == true;
        if (settings.OriginalImageMode != original)
        {
            SaveAuthoritativeCaptureModes(settings.ContextModeEnabled, settings.ContextGranularity, original);
            controller.Execute(Action(AutomationCatalog.OriginalImageSet, new SemanticActionArguments { enabled = original }));
        }
        inlineQuestionInput.PlaceholderText = LanguageQuestionInputBox.Hint;
        inlineQuestionInput.AccessibleDescription = inlineQuestionInput.PlaceholderText;
        textDotItem.Checked = languageFlow.Settings.GlobalSelection;
        imageDotItem.Checked = languageFlow.Settings.ClipboardImageDotEnabled;
        var current = languageFlow.Settings;
        selectionDot.Configure(current.SelectedTextDots, current.QuickLanguage, current.QuickExcerpt);
        clipboardTextDot.Configure(current.CopiedTextDots, current.QuickLanguage, current.QuickExcerpt);
        clipboardImageDot.Configure(current.CopiedImageDots, current.QuickLanguage, current.QuickExcerpt);
        ApplyModeVisuals();
        if (languageWindowShown) ApplyGlobalSelectionSetting();
    }

    private void BindExcerptDestinationHotkey()
    {
        if (languageFlow == null || !IsHandleCreated || IsDisposed) return;
        UnbindExcerptDestinationHotkey();
        var gesture = ExcerptHotkey.Parse(languageFlow.Settings.OriginalExcerptHotkey);
        var replayGesture = ExcerptHotkey.Parse(languageFlow.Settings.ReplayLastHotkey);
        excerptDestinationHotkeyRegistered = gesture.VirtualKey != 0 && RegisterHotKey(Handle, ExcerptDestinationHotkeyId, gesture.Modifiers | 0x4000, gesture.VirtualKey);
        if (excerptDestinationHotkeyRegistered) excerptDestinationHotkeyHandle = Handle;
        replayLastHotkeyRegistered = replayGesture.VirtualKey != 0 && RegisterHotKey(Handle, ReplayLastHotkeyId, replayGesture.Modifiers | 0x4000, replayGesture.VirtualKey);
        if (replayLastHotkeyRegistered) replayLastHotkeyHandle = Handle;
        var failed = new List<string>();
        if (gesture.VirtualKey != 0 && !excerptDestinationHotkeyRegistered) failed.Add("RemNote 导入目标");
        if (replayGesture.VirtualKey != 0 && !replayLastHotkeyRegistered) failed.Add("重读上一条");
        if (failed.Count != 0)
            SetStatus(string.Join("、", failed) + "快捷键已被占用，请在设置 → 快捷键修改；托盘入口仍可用。", Color.DarkRed, Color.MistyRose);
    }

    private void UnbindExcerptDestinationHotkey()
    {
        if (excerptDestinationHotkeyRegistered) UnregisterHotKey(excerptDestinationHotkeyHandle, ExcerptDestinationHotkeyId);
        excerptDestinationHotkeyRegistered = false;
        excerptDestinationHotkeyHandle = IntPtr.Zero;
        if (replayLastHotkeyRegistered) UnregisterHotKey(replayLastHotkeyHandle, ReplayLastHotkeyId);
        replayLastHotkeyRegistered = false;
        replayLastHotkeyHandle = IntPtr.Zero;
    }

    private void BindOcrHotkey()
    {
        if (!IsHandleCreated || IsDisposed || ocrHotkeyHandle != IntPtr.Zero) return;
        const uint altNoRepeat = 0x0001 | 0x4000;
        if (RegisterHotKey(Handle, OcrHotkeyId, altNoRepeat, (uint)Keys.O))
            ocrHotkeyHandle = Handle;
        else
            SetStatus("Alt+O 已被占用。仍可通过图片浮点的「识」打开 OCR。", Color.DarkRed, Color.MistyRose);
    }

    private void UnbindOcrHotkey()
    {
        if (ocrHotkeyHandle == IntPtr.Zero) return;
        UnregisterHotKey(ocrHotkeyHandle, OcrHotkeyId);
        ocrHotkeyHandle = IntPtr.Zero;
    }

    private void BindQuickCaptureHotkey()
    {
        if (!IsHandleCreated || IsDisposed || quickCaptureHotkeyHandle != IntPtr.Zero) return;
        var shortcut = ExcerptHotkey.Parse(QuickCaptureShortcut);
        if (RegisterHotKey(Handle, QuickCaptureHotkeyId, shortcut.Modifiers | 0x4000, shortcut.VirtualKey))
        {
            quickCaptureHotkeyHandle = Handle;
            quickCaptureItem.ShortcutKeyDisplayString = QuickCaptureShortcut;
        }
        else
            SetStatus(QuickCaptureShortcut + " 无法注册。可从托盘打开「录入待处理队列」。", Color.DarkRed, Color.MistyRose);
    }

    private void UnbindQuickCaptureHotkey()
    {
        if (quickCaptureHotkeyHandle == IntPtr.Zero) return;
        UnregisterHotKey(quickCaptureHotkeyHandle, QuickCaptureHotkeyId);
        quickCaptureHotkeyHandle = IntPtr.Zero;
        quickCaptureItem.ShortcutKeyDisplayString = "";
    }

    private void ShowQuickCapture()
    {
        if (quickCaptureForm == null || quickCaptureForm.IsDisposed)
        {
            quickCaptureForm = new ExcerptQuickCaptureForm(text =>
            {
                var material = new CaptureMaterial(text, null, "unavailable", null, "快捷录入", 0, DateTimeOffset.UtcNow);
                excerptFlow.StartPendingMaterial(material, languageFlow.Settings);
            });
        }
        quickCaptureForm.FocusInput();
    }

    private async Task OpenRegionOcrAsync(ClipboardImageSnapshot snapshot = null)
    {
        selectionDot.HideSelection();
        clipboardImageDot.HideImage();
        clipboardTextDot.HideSelection();
        try
        {
            var dataRoot = config.WorkDirectory;
            await Task.Run(() => ImageOcrLauncher.Open(dataRoot, snapshot));
        }
        catch (Exception ex)
        {
            ShowQuickFeedback("无法打开识别：" + ex.Message);
        }
    }

    private void ShowExcerptDestination()
    {
        if (languageFlow == null) return;
        if (excerptDestinationForm != null && !excerptDestinationForm.IsDisposed)
        { excerptDestinationForm.Show(); excerptDestinationForm.Activate(); return; }
        var form = new ExcerptDestinationForm(languageFlow);
        excerptDestinationForm = form;
        form.FormClosed += (_, _) => { if (ReferenceEquals(excerptDestinationForm, form)) excerptDestinationForm = null; form.Dispose(); };
        form.Show(); form.Activate();
    }

    private void ApplyGlobalSelectionSetting()
    {
        var settings = languageFlow.Settings;
        if (settings.GlobalSelection && DesktopFloatingDots.Layout(FloatingDotTrigger.Selection, settings.SelectedTextDots).Length != 0)
            selectionMonitor.Start(settings);
        else { selectionMonitor.Stop(); selectionDot.HideSelection(); }
        clipboardImageMonitor.ImagesEnabled = settings.ClipboardImageDotEnabled &&
            DesktopFloatingDots.Layout(FloatingDotTrigger.CopiedImage, settings.CopiedImageDots).Length != 0;
        if (!clipboardImageMonitor.ImagesEnabled) clipboardImageDot.HideImage();
        if (clipboardImageMonitor.ImagesEnabled || DesktopFloatingDots.Layout(FloatingDotTrigger.CopiedText, settings.CopiedTextDots).Length != 0)
            clipboardImageMonitor.Start();
        else clipboardImageMonitor.Stop();
    }

    private void HandleClipboardText(ClipboardTextSnapshot snapshot, string action)
    {
        if (!clipboardImageMonitor.TryConsume(snapshot)) return;
        try
        {
            var settings = languageFlow.Settings;
            var material = new CaptureMaterial(snapshot.Text, null, "unavailable", null, "剪贴板文字", 0, snapshot.CapturedAt);
            switch (action)
            {
                case DesktopFloatingDots.Later: excerptFlow.StartPendingMaterial(material, settings); break;
                case DesktopFloatingDots.Excerpt: excerptFlow.StartMaterial(material, settings, quick: settings.QuickExcerpt); break;
                case DesktopFloatingDots.Read: languageFlow.StartCopiedText(material); break;
            }
        }
        catch (Exception ex) { ShowQuickFeedback("文字处理失败：" + ex.Message); }
    }

    private async Task HandleClipboardImageAsync(ClipboardImageSnapshot snapshot, string action)
    {
        if (!clipboardImageMonitor.TryConsume(snapshot)) return;
        if (action == DesktopFloatingDots.Ocr)
        {
            await OpenRegionOcrAsync(snapshot);
            return;
        }
        clipboardImageDot.HideImage();
        try
        {
            var png = snapshot.PngBytes.ToArray();
            if (snapshot.Original != null) await Task.Run(() => ClipboardImageLinkLoader.SaveOriginal(config.WorkDirectory, snapshot));
            switch (action)
            {
                case DesktopFloatingDots.Later: imageFlow.QueueClipboardImage(png); break;
                case DesktopFloatingDots.Excerpt: imageFlow.StartClipboardImage(png, quick: languageFlow.Settings.QuickExcerpt); break;
                case DesktopFloatingDots.Ask: await languageFlow.StartQuestionInputAsync("", new[] { png }, true); break;
            }
        }
        catch (Exception ex)
        {
            await PresentErrorAsync(ex.Message);
            if (action == DesktopFloatingDots.Later || action == DesktopFloatingDots.Excerpt && languageFlow.Settings.QuickExcerpt)
                ShowQuickFeedback("图片处理失败：" + ex.Message);
        }
    }

    private void OpenLanguageSettings()
    {
        if (languageSettingsForm != null && !languageSettingsForm.IsDisposed)
        {
            languageSettingsForm.Show(); languageSettingsForm.BringToFront(); languageSettingsForm.Activate(); return;
        }
        var dialog = new LanguageSettingsForm(languageFlow, config.WorkDirectory) { OpenExcerptDestination = ShowExcerptDestination };
        languageSettingsForm = dialog;
        dialog.FormClosed += (_, _) => { if (ReferenceEquals(languageSettingsForm, dialog)) languageSettingsForm = null; dialog.Dispose(); };
        dialog.Show(this);
    }
}
