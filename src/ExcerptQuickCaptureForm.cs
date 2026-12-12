using System;
using System.Drawing;
using System.Windows.Forms;

namespace KnowledgeClipper;

internal sealed class ExcerptQuickCaptureForm : Form
{
    private readonly Action<string> submit;
    private readonly TextBox input = new()
    {
        Name = "knowledge-clipper.excerpt.quick-capture-input",
        AccessibleName = "待处理内容",
        Dock = DockStyle.Fill,
        Multiline = true,
        AcceptsReturn = true,
        ScrollBars = ScrollBars.Vertical
    };
    private readonly Label error = new() { AutoSize = true, ForeColor = Color.DarkRed, Visible = false };
    private readonly Button send = new() { Text = "发送", AutoSize = true, Enabled = false };

    internal ExcerptQuickCaptureForm(Action<string> submit)
    {
        this.submit = submit;
        Name = "knowledge-clipper.excerpt.quick-capture";
        Text = "录入待处理队列";
        Font = new Font("微软雅黑", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(430, 208);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(new Label { Text = "Enter 换行    Ctrl+Enter 发送", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        footer.Controls.Add(send, 1, 0);
        layout.Controls.Add(input, 0, 0);
        layout.Controls.Add(error, 0, 1);
        layout.Controls.Add(footer, 0, 2);
        Controls.Add(layout);
        ActiveControl = input;

        input.TextChanged += (_, _) => send.Enabled = !string.IsNullOrWhiteSpace(input.Text);
        send.Click += (_, _) => Submit();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Left + Math.Max(0, (area.Width - Width) / 2),
            area.Top + Math.Max(0, (area.Height - Height) / 2));
    }

    internal void FocusInput()
    {
        if (!Visible)
        {
            Location = Cursor.Position;
            Show();
        }
        Activate();
        input.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != (Keys.Control | Keys.Enter)) return base.ProcessCmdKey(ref msg, keyData);
        Submit();
        return true;
    }

    private void Submit()
    {
        if (string.IsNullOrWhiteSpace(input.Text)) return;
        try
        {
            submit(input.Text);
        }
        catch (Exception ex)
        {
            error.Text = "未保存：" + ex.Message.TakeText(120);
            error.Visible = true;
            input.Focus();
            return;
        }
        Close();
    }
}
