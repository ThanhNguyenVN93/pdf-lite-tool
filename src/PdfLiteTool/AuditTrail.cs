using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PdfLiteTool;

/// <summary>
/// Nhật ký thao tác file (mở/sửa/lưu) cho từng tài liệu PDF, nhận diện theo hash SHA-256 nội dung
/// (nên theo dõi đúng tài liệu kể cả khi đổi tên/di chuyển) — roadmap 6.2.6 Edit Audit Trail.
/// Lưu dạng JSON tại %AppData%\PdfLiteTool\audit.json, giới hạn số dòng để tránh phình file vô hạn.
/// </summary>
internal static class AuditTrail
{
    private const int MaxEntries = 5000;
    private static readonly object SyncLock = new();

    /// <summary>Có thể đổi tạm thời trong unit test để tránh ghi vào %AppData% thật của máy.</summary>
    public static string AuditFilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PdfLiteTool",
        "audit.json");

    public sealed class AuditEntry
    {
        public DateTime TimestampLocal { get; set; }
        public string Action { get; set; } = "";
        public string FilePath { get; set; } = "";
        public string FileHash { get; set; } = "";
        public string User { get; set; } = "";
        public string Detail { get; set; } = "";
    }

    public static void RecordEvent(string action, string filePath, string detail = "")
    {
        try
        {
            string hash = ComputeFileHashSafe(filePath);
            var entry = new AuditEntry
            {
                TimestampLocal = DateTime.Now,
                Action = action,
                FilePath = filePath,
                FileHash = hash,
                User = Environment.UserName,
                Detail = detail,
            };

            lock (SyncLock)
            {
                var entries = LoadAllInternal();
                entries.Add(entry);
                if (entries.Count > MaxEntries)
                {
                    entries = entries.Skip(entries.Count - MaxEntries).ToList();
                }
                SaveAllInternal(entries);
            }
        }
        catch
        {
            // Không làm gián đoạn tác vụ chính nếu ghi nhật ký gặp lỗi IO
        }
    }

    public static List<AuditEntry> GetAllEvents()
    {
        lock (SyncLock)
        {
            return LoadAllInternal();
        }
    }

    public static List<AuditEntry> GetEventsForFile(string filePath)
    {
        string hash = ComputeFileHashSafe(filePath);
        var all = GetAllEvents();
        if (string.IsNullOrEmpty(hash)) return new List<AuditEntry>();
        return all.Where(e => string.Equals(e.FileHash, hash, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static string ComputeFileHashSafe(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return "";
            using var stream = File.OpenRead(filePath);
            byte[] hash = SHA256.HashData(stream);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
        catch
        {
            return "";
        }
    }

    private static List<AuditEntry> LoadAllInternal()
    {
        try
        {
            if (!File.Exists(AuditFilePath)) return new List<AuditEntry>();
            string json = File.ReadAllText(AuditFilePath, Encoding.UTF8);
            var list = JsonSerializer.Deserialize<List<AuditEntry>>(json);
            return list ?? new List<AuditEntry>();
        }
        catch
        {
            return new List<AuditEntry>();
        }
    }

    private static void SaveAllInternal(List<AuditEntry> entries)
    {
        string dir = Path.GetDirectoryName(AuditFilePath)!;
        Directory.CreateDirectory(dir);
        string json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = false });
        File.WriteAllText(AuditFilePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}
