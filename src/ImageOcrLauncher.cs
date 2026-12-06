using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace KnowledgeClipper;

internal static class ImageOcrLauncher
{
    private const string ExecutableName = "AnnotationCapture";
    private const string ExecutableOverride = "ANNOTATION_CAPTURE_EXE";
    private static readonly TimeSpan ImageLifetime = TimeSpan.FromMinutes(5);

    internal static void Open(string dataRoot, ClipboardImageSnapshot snapshot)
    {
        var executable = FindExecutable();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable)
        };
        start.ArgumentList.Add("--ocr");
        string imagePath = null;
        try
        {
            if (snapshot != null)
            {
                var folder = ImageFolder(dataRoot);
                Directory.CreateDirectory(folder);
                imagePath = Path.Combine(folder, $"{Guid.NewGuid():N}.png");
                snapshot.SavePng(imagePath);
                start.ArgumentList.Add("--input");
                start.ArgumentList.Add(imagePath);
            }
            using var process = Process.Start(start) ?? throw new InvalidOperationException("批注工具未启动。");
        }
        catch
        {
            if (imagePath != null) TryDelete(imagePath);
            throw;
        }
        if (imagePath != null) _ = DeleteAfterHandoffAsync(imagePath);
    }

    internal static void CleanExpiredImages(string dataRoot)
    {
        try
        {
            var folder = ImageFolder(dataRoot);
            if (!Directory.Exists(folder)) return;
            foreach (var path in Directory.EnumerateFiles(folder, "*.png"))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _) &&
                    DateTime.UtcNow - File.GetLastWriteTimeUtc(path) >= ImageLifetime)
                    TryDelete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string ImageFolder(string dataRoot) => Path.Combine(dataRoot, "annotation-ocr-handoff");

    private static async Task DeleteAfterHandoffAsync(string path)
    {
        await Task.Delay(ImageLifetime).ConfigureAwait(false);
        TryDelete(path);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string FindExecutable()
    {
        var configured = Environment.GetEnvironmentVariable(ExecutableOverride);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (Path.IsPathFullyQualified(configured) && File.Exists(configured)) return configured;
            throw new FileNotFoundException($"{ExecutableOverride} 应指向批注工具的可执行文件。");
        }

        foreach (var process in Process.GetProcessesByName(ExecutableName))
        {
            using (process)
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (File.Exists(path)) return path;
                }
                catch (Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }

        var installed = @"D:\AppData\AnnotationCapture\App\AnnotationCapture.exe";
        if (File.Exists(installed)) return installed;
        throw new FileNotFoundException($"请先启动批注工具，或用 {ExecutableOverride} 指定其可执行文件。");
    }
}
