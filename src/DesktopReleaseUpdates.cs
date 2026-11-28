using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Velopack;
using Velopack.Sources;

namespace KnowledgeClipper;

internal sealed class DesktopReleaseUpdates : IDisposable
{
    private const string Repository = "https://github.com/memoedu/KnowledgeClipper";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);

    private readonly BoundClipperForm form;
    private readonly UpdateManager updates;
    private readonly ToolStripMenuItem autoCheck;
    private readonly ToolStripMenuItem checkNow;
    private readonly ToolStripMenuItem install;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 60000 };
    private readonly CancellationTokenSource lifetime = new();
    private readonly string pausePath;
    private DateTimeOffset nextCheck;
    private bool checking;
    private bool disposed;

    internal static void Attach(BoundClipperForm form, AppConfig config)
    {
        if (!config.PublicDistribution) return;
        var manager = new UpdateManager(new GithubSource(Repository, null, false));
        _ = new DesktopReleaseUpdates(form, manager, config.WorkDirectory);
    }

    private DesktopReleaseUpdates(BoundClipperForm form, UpdateManager updates, string workDirectory)
    {
        this.form = form;
        this.updates = updates;
        pausePath = Path.Combine(workDirectory, "auto-updates.disabled");
        var menu = new ToolStripMenuItem("软件更新") { Name = "knowledge-clipper.desktop.menu.updates" };
        form.ContextMenuStrip.Items.Insert(form.ContextMenuStrip.Items.Count - 2, menu);
        var version = updates.CurrentVersion?.ToString() ?? "开发构建";
        menu.DropDownItems.Add(new ToolStripMenuItem("当前版本 " + version) { Enabled = false });
        menu.DropDownItems.Add("下载页", null, (_, _) => OpenDownloadPage());
        autoCheck = new ToolStripMenuItem("自动检查并下载") { Checked = !File.Exists(pausePath), Enabled = updates.IsInstalled };
        autoCheck.Click += async (_, _) =>
        {
            try
            {
                if (autoCheck.Checked) File.WriteAllText(pausePath, "");
                else File.Delete(pausePath);
                autoCheck.Checked = !File.Exists(pausePath);
                if (autoCheck.Checked) await CheckAsync(false, true);
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("Cannot save update preference: {0}", ex.GetType().Name);
                Show("保存更新设置失败，请检查数据目录是否可写。");
            }
        };
        menu.DropDownItems.Add(autoCheck);
        checkNow = new ToolStripMenuItem("检查更新…") { Enabled = updates.IsInstalled };
        checkNow.Click += async (_, _) => await CheckAsync(true);
        menu.DropDownItems.Add(checkNow);
        install = new ToolStripMenuItem("重启并安装更新…");
        install.Click += (_, _) => Install();
        menu.DropDownItems.Add(install);
        RefreshPending();
        timer.Tick += async (_, _) => await CheckAsync(false);
        form.Shown += (_, _) => timer.Start();
        form.FormClosed += (_, _) => Dispose();
    }

    private async Task CheckAsync(bool manual, bool ignoreInterval = false)
    {
        if (checking || disposed || !updates.IsInstalled ||
            (!manual && (!autoCheck.Checked || (!ignoreInterval && DateTimeOffset.UtcNow < nextCheck)))) return;
        checking = true;
        checkNow.Enabled = install.Enabled = false;
        checkNow.Text = "正在检查更新…";
        nextCheck = DateTimeOffset.UtcNow + CheckInterval;
        try
        {
            var latest = await updates.CheckForUpdatesAsync();
            if (disposed) return;
            if (latest != null && updates.UpdatePendingRestart?.Version != latest.TargetFullRelease.Version)
            {
                checkNow.Text = "正在下载更新…";
                await updates.DownloadUpdatesAsync(latest, cancelToken: lifetime.Token);
            }
            if (!disposed && manual)
            {
                var pending = updates.UpdatePendingRestart;
                Show(pending == null ? "已是最新版本。" :
                    $"版本 {pending.Version} 已就绪。可在托盘的「软件更新」中重启并安装。");
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Update check or download failed: {0}", ex.GetType().Name);
            if (!disposed)
            {
                nextCheck = DateTimeOffset.UtcNow + TimeSpan.FromHours(1);
                if (manual) Show("更新检查或下载失败，请稍后重试。");
            }
        }
        finally
        {
            checking = false;
            if (!disposed)
            {
                checkNow.Enabled = updates.IsInstalled;
                checkNow.Text = "检查更新…";
                RefreshPending();
            }
        }
    }

    private void RefreshPending()
    {
        var pending = updates.IsInstalled ? updates.UpdatePendingRestart : null;
        install.Enabled = !checking && pending != null;
        install.Text = pending == null ? "重启并安装更新…" : $"重启并安装 {pending.Version}…";
    }

    private void Install()
    {
        var pending = updates.UpdatePendingRestart;
        if (pending == null || checking) return;
        if (MessageBox.Show($"将重启零碎知识剪藏并安装版本 {pending.Version}。现在继续吗？", "软件更新",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        if (!form.CanRestartForUpdate)
        {
            Show("请先完成当前操作并关闭编辑窗口，再安装更新。");
            return;
        }
        try
        {
            updates.WaitExitThenApplyUpdates(pending);
            form.ExitApplication();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Could not start update installation: {0}", ex.GetType().Name);
            Show("无法开始安装，请稍后重试。");
        }
    }

    private static void OpenDownloadPage() =>
        Process.Start(new ProcessStartInfo("https://memoedu.github.io/KnowledgeClipper/") { UseShellExecute = true });

    private static void Show(string message) =>
        MessageBox.Show(message, "软件更新", MessageBoxButtons.OK, MessageBoxIcon.Information);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Dispose();
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
