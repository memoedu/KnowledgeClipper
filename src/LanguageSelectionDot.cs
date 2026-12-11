using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using KnowledgeClipper.Workflow;

namespace KnowledgeClipper;

internal enum FloatingDotTrigger { Selection, CopiedText, CopiedImage }

internal static class DesktopFloatingDots
{
    internal const string Read = "read", Excerpt = "excerpt", Later = "later", Ask = "ask", Ocr = "ocr";
    private static readonly string[] TextActions = [Read, Excerpt, Later];
    private static readonly string[] ImageActions = [Excerpt, Ask, Ocr, Later];

    internal static IReadOnlyList<string> Available(FloatingDotTrigger trigger) =>
        trigger == FloatingDotTrigger.CopiedImage ? ImageActions : TextActions;

    internal static string[] Layout(FloatingDotTrigger trigger, string[] configured)
    {
        var available = Available(trigger);
        IReadOnlyList<string> chosen = configured ?? (trigger == FloatingDotTrigger.CopiedText ? [Later] : available.ToArray());
        return chosen.Where(available.Contains).Distinct(StringComparer.Ordinal).ToArray();
    }

    internal static string Label(string action) => action switch
    {
        Read => "读", Excerpt => "摘", Later => "稍", Ask => "问", Ocr => "识",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
}

// Both floating surfaces keep their snapshot while hovered. Only uninterrupted
// time outside the surface counts towards expiry; a new snapshot starts fresh.
internal sealed class FloatingDotLifetime
{
    internal const int LeaveMilliseconds = FloatingWorkflow.LeaveMilliseconds;
    private bool hovered;
    private long expiresAt;
    internal void Start(long now) { hovered = false; expiresAt = now + LeaveMilliseconds; }
    internal void Clear() { hovered = false; expiresAt = 0; }
    internal void ObservePointer(bool inside, long now)
    {
        if (inside) { hovered = true; return; }
        if (hovered) { hovered = false; expiresAt = now + LeaveMilliseconds; }
    }
    internal bool IsExpired(long now) => !hovered && now >= expiresAt;
}

// Each notification owns encoded pixels rather than a live clipboard handle.
// Continuing a capture after another copy therefore keeps the original image.
internal sealed class ClipboardImageOriginal
{
    private readonly byte[] bytes;
    internal string SourceUrl { get; }
    internal string MediaType { get; }
    internal ReadOnlyMemory<byte> Bytes => bytes;
    internal ClipboardImageOriginal(string sourceUrl, string mediaType, byte[] bytes)
    { SourceUrl = sourceUrl; MediaType = mediaType; this.bytes = (byte[])bytes.Clone(); }
}

internal abstract class ClipboardDotSnapshot(uint sequenceNumber, Point anchor, DateTimeOffset capturedAt)
{
    internal uint SequenceNumber { get; } = sequenceNumber;
    internal Point Anchor { get; } = anchor;
    internal DateTimeOffset CapturedAt { get; } = capturedAt;
}

internal sealed class ClipboardTextSnapshot(uint sequenceNumber, Point anchor, DateTimeOffset capturedAt, string text)
    : ClipboardDotSnapshot(sequenceNumber, anchor, capturedAt)
{
    internal string Text { get; } = text;
}

internal sealed class ClipboardImageSnapshot : ClipboardDotSnapshot
{
    private readonly byte[] png;
    internal ReadOnlyMemory<byte> PngBytes => png;
    internal ClipboardImageOriginal Original { get; }

    internal ClipboardImageSnapshot(uint sequenceNumber, Point anchor, DateTimeOffset capturedAt, byte[] png, ClipboardImageOriginal original = null)
        : base(sequenceNumber, anchor, capturedAt)
    {
        if (png == null || png.Length == 0) throw new ArgumentException("图片内容为空。", nameof(png));
        this.png = (byte[])png.Clone();
        Original = original;
    }

    internal void SavePng(string path) => File.WriteAllBytes(path, png);
}

internal sealed class LanguageSelectionDot : Form
{
    private readonly ToolTip tip = new();
    private readonly Dictionary<string, Button> buttons = new(StringComparer.Ordinal);
    private readonly FloatingDotTrigger trigger;
    private string[] layout = [];
    private sealed record HitArea(Rectangle Bounds);
    private HitArea hitArea;
    internal SelectionSnapshot Selection { get; private set; }
    internal ClipboardImageSnapshot ImageSelection => ClipboardSelection as ClipboardImageSnapshot;
    internal ClipboardDotSnapshot ClipboardSelection { get; private set; }
    internal bool ContainsScreenPoint(Point point) => Volatile.Read(ref hitArea)?.Bounds.Contains(point) == true;

    internal LanguageSelectionDot(Action<SelectionSnapshot, string> invoke)
        : this(FloatingDotTrigger.Selection, (dot, action) => { if (dot.Selection is { } selection) invoke(selection, action); }) { }

    internal static LanguageSelectionDot ForImages(Action<ClipboardImageSnapshot, string> invoke) =>
        new(FloatingDotTrigger.CopiedImage, (dot, action) => { if (dot.ImageSelection is { } image) invoke(image, action); });

    internal static LanguageSelectionDot ForCopiedText(Action<ClipboardTextSnapshot, string> invoke) =>
        new(FloatingDotTrigger.CopiedText, (dot, action) => { if (dot.ClipboardSelection is ClipboardTextSnapshot text) invoke(text, action); });

    private LanguageSelectionDot(FloatingDotTrigger trigger, Action<LanguageSelectionDot, string> invoke)
    {
        this.trigger = trigger;
        Name = AccessibleName = trigger switch
        {
            FloatingDotTrigger.CopiedImage => "knowledge-clipper.image.selection-dot",
            FloatingDotTrigger.CopiedText => "knowledge-clipper.text.clipboard-dot",
            _ => "knowledge-clipper.language.selection-dot"
        };
        Text = trigger == FloatingDotTrigger.CopiedImage ? "图片操作" : "文字操作";
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(231, 237, 245);
        foreach (var action in DesktopFloatingDots.Available(trigger))
        {
            var button = new CircleButton(DesktopFloatingDots.Label(action), action, Name + ".");
            button.Click += (_, _) => { if (layout.Contains(action)) invoke(this, action); };
            buttons.Add(action, button);
            Controls.Add(button);
        }
        SizeChanged += (_, _) => { LayoutActions(); RoundWindow(); PublishHitArea(); };
        LocationChanged += (_, _) => PublishHitArea();
        VisibleChanged += (_, _) => PublishHitArea();
        DpiChanged += (_, _) => { if (IsHandleCreated) BeginInvoke((Action)(() => { ApplyDpiMetrics(); PlaceAtSelection(); })); };
        Configure(null, false, false);
    }

    internal void ShowSelection(SelectionSnapshot selection)
    {
        if (IsDisposed || layout.Length == 0) return;
        Selection = selection;
        ShowAtAnchor();
    }

    internal void ShowImage(ClipboardImageSnapshot snapshot) => ShowClipboard(snapshot);

    internal void ShowClipboard(ClipboardDotSnapshot snapshot)
    {
        if (IsDisposed || layout.Length == 0) return;
        ClipboardSelection = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        ShowAtAnchor();
    }

    private void ShowAtAnchor()
    {
        PlaceAtSelection();
        if (!Visible) Show();
        // Showing on another display may change the physical size.
        PlaceAtSelection();
    }

    internal void HideSelection()
    {
        Selection = null;
        ClipboardSelection = null;
        Volatile.Write(ref hitArea, null);
        if (!IsDisposed) Hide();
    }

    internal void HideImage() => HideSelection();

    internal void Configure(string[] configured, bool quickLanguage, bool quickExcerpt)
    {
        var enabled = DesktopFloatingDots.Layout(trigger, configured);
        if (!layout.SequenceEqual(enabled))
        {
            HideSelection();
            layout = enabled;
        }
        foreach (var (action, button) in buttons)
        {
            button.Visible = layout.Contains(action);
            tip.SetToolTip(button, action switch
            {
                DesktopFloatingDots.Read => quickLanguage ? "后台生成默认语言卡并导入" : "语言学习（是否朗读由设置决定）",
                DesktopFloatingDots.Excerpt => quickExcerpt ? "后台直接导入摘录" : "打开摘录",
                DesktopFloatingDots.Later => "加入 RemNote 待处理队列",
                DesktopFloatingDots.Ask => "用默认 API 模型和快速问答直接提问",
                _ => "在批注工具中框选这张图片并识别"
            });
        }
        ApplyDpiMetrics();
    }

    private void PublishHitArea() => Volatile.Write(ref hitArea,
        !IsDisposed && Visible && (Selection != null || ClipboardSelection != null) ? new HitArea(Bounds) : null);

    private void PlaceAtSelection()
    {
        if ((Selection == null && ClipboardSelection == null) || IsDisposed) return;
        var anchor = ClipboardSelection?.Anchor ?? new Point(Selection.X, Selection.Y);
        var area = Screen.FromPoint(anchor).WorkingArea;
        var gap = Math.Max(2, 2 * DeviceDpi / 96);
        var x = anchor.X + gap;
        var y = anchor.Y + gap;
        if (x + Width > area.Right) x = anchor.X - Width - gap;
        if (y + Height > area.Bottom) y = anchor.Y - Height - gap;
        Location = new Point(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - Width)),
            Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - Height)));
    }

    private void RoundWindow()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        using var path = new GraphicsPath();
        var diameter = Math.Min(ClientSize.Width, ClientSize.Height);
        path.AddArc(0, 0, diameter, diameter, 90, 180);
        path.AddArc(ClientSize.Width - diameter, 0, diameter, diameter, 270, 180);
        path.CloseFigure();
        var old = Region; Region = new Region(path); old?.Dispose();
    }

    private void LayoutActions()
    {
        var inset = ScaleMetric(2);
        var diameter = ScaleMetric(19);
        for (var index = 0; index < layout.Length; index++)
            buttons[layout[index]].Bounds = new Rectangle(inset + index * (diameter + inset), inset, diameter, diameter);
    }

    private int ScaleMetric(int pixels) => Math.Max(1, (int)Math.Round(pixels * DeviceDpi / 96.0));

    private void ApplyDpiMetrics()
    {
        if (IsDisposed) return;
        var inset = ScaleMetric(2);
        var diameter = ScaleMetric(19);
        ClientSize = new Size(inset + Math.Max(1, layout.Length) * (diameter + inset), diameter + 2 * inset);
        LayoutActions(); RoundWindow(); PublishHitArea();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDpiMetrics();
    }

    private sealed class CircleButton : Button
    {
        private bool hover;
        private bool pressed;
        internal CircleButton(string text, string action, string prefix = "knowledge-clipper.language.selection-dot.")
        {
            Text = text;
            Name = AccessibleName = prefix + action;
            TabStop = false; FlatStyle = FlatStyle.Flat;
            BackColor = Color.FromArgb(38, 90, 150); ForeColor = Color.White;
            Font = new Font("宋体", 7, FontStyle.Regular, GraphicsUnit.Point);
            Cursor = Cursors.Hand;
            FlatAppearance.BorderSize = 0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width <= 0 || Height <= 0) return;
            using var path = new GraphicsPath(); path.AddEllipse(ClientRectangle);
            var old = Region; Region = new Region(path); old?.Dispose();
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(pressed ? Color.FromArgb(25, 65, 112) : hover ? Color.FromArgb(48, 107, 175) : BackColor);
            e.Graphics.FillEllipse(brush, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var value = base.CreateParams; value.ExStyle |= 0x08000000 | 0x00000080; return value; }
    }
    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0021) { message.Result = new IntPtr(3); return; }
        base.WndProc(ref message);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { Volatile.Write(ref hitArea, null); tip.Dispose(); }
        base.Dispose(disposing);
    }
}
