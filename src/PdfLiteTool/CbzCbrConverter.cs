using System.Text.RegularExpressions;
using SharpCompress.Archives;

namespace PdfLiteTool;

/// <summary>
/// Chuyển .cbz/.cbr (ảnh truyện tranh nén trong zip/rar) thành PDF để tái dùng bộ máy
/// xem Pdfium sẵn có, theo đúng cách MOBI truyện tranh đã được xử lý.
/// </summary>
public static class CbzCbrConverter
{
    private static readonly string[] ImageExts = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp" };

    public static string ConvertToPdf(string archivePath, string outPdfPath, Action<int, int, string>? progress = null)
    {
        using var archive = ArchiveFactory.Open(archivePath);
        var entries = archive.Entries
            .Where(e => !e.IsDirectory && ImageExts.Contains(Path.GetExtension(e.Key ?? string.Empty), StringComparer.OrdinalIgnoreCase))
            .OrderBy(e => e.Key, NaturalFileNameComparer.Instance)
            .ToList();

        if (entries.Count == 0)
            throw new InvalidDataException("Không tìm thấy ảnh nào trong tệp CBZ/CBR này.");

        var images = new List<byte[]>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            progress?.Invoke(i + 1, entries.Count, $"Đang đọc ảnh ({i + 1}/{entries.Count})");
            using var entryStream = entries[i].OpenEntryStream();
            using var ms = new MemoryStream();
            entryStream.CopyTo(ms);
            images.Add(ms.ToArray());
        }

        ComicImagePdfBuilder.Build(images, outPdfPath, progress);
        return outPdfPath;
    }
}

/// <summary>So sánh tên file kiểu "tự nhiên" để trang 2.jpg đứng trước 10.jpg.</summary>
internal sealed class NaturalFileNameComparer : IComparer<string?>
{
    public static readonly NaturalFileNameComparer Instance = new();
    private static readonly Regex ChunkPattern = new(@"\d+|\D+", RegexOptions.Compiled);

    public int Compare(string? x, string? y)
    {
        x ??= string.Empty;
        y ??= string.Empty;
        var xChunks = ChunkPattern.Matches(x);
        var yChunks = ChunkPattern.Matches(y);
        int count = Math.Min(xChunks.Count, yChunks.Count);
        for (int i = 0; i < count; i++)
        {
            string a = xChunks[i].Value, b = yChunks[i].Value;
            if (char.IsDigit(a[0]) && char.IsDigit(b[0]))
            {
                string an = a.TrimStart('0'), bn = b.TrimStart('0');
                int cmp = an.Length.CompareTo(bn.Length);
                if (cmp == 0) cmp = string.CompareOrdinal(an, bn);
                if (cmp != 0) return cmp;
            }
            else
            {
                int cmp = string.CompareOrdinal(a, b);
                if (cmp != 0) return cmp;
            }
        }
        return xChunks.Count.CompareTo(yChunks.Count);
    }
}
