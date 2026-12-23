using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace PdfLiteTool;

internal static class AppLogger
{
    private static readonly object SyncLock = new();

    public static string RootLogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PdfLiteTool",
        "logs");

    public static void Info(string featureFolder, string message)
        => Write(featureFolder, "INFO", message);

    public static void Warn(string featureFolder, string message)
        => Write(featureFolder, "WARN", message);

    public static void Error(string featureFolder, string message, Exception? ex = null)
    {
        string full = ex == null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write(featureFolder, "ERROR", full);
    }

    public static string GetFeatureLogDirectory(string featureFolder)
    {
        string safe = string.IsNullOrWhiteSpace(featureFolder) ? "General" : featureFolder.Trim();
        foreach (char c in Path.GetInvalidFileNameChars()) safe = safe.Replace(c, '_');
        return Path.Combine(RootLogDirectory, safe);
    }

    public static void OpenLogsFolder()
    {
        Directory.CreateDirectory(RootLogDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{RootLogDirectory}\"") { UseShellExecute = true });
    }

    private static void Write(string featureFolder, string level, string message)
    {
        try
        {
            string dir = GetFeatureLogDirectory(featureFolder);
            Directory.CreateDirectory(dir);
            string filePath = Path.Combine(dir, $"{DateTime.Now:yyyy-MM-dd}.log");
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
            lock (SyncLock)
            {
                bool isNew = !File.Exists(filePath);
                using var sw = new StreamWriter(filePath, append: true, new UTF8Encoding(encoderShouldEmitUTF8Identifier: isNew));
                sw.Write(line);
            }
        }
        catch
        {
            // Không làm gián đoạn tác vụ chính nếu ghi log gặp lỗi IO
        }
    }
}
