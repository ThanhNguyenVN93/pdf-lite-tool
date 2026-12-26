using System.IO.Compression;
using System.Xml.Linq;

namespace PdfLiteTool;

/// <summary>
/// Giải nén .epub (zip chứa XHTML/CSS/ảnh) ra thư mục tạm và đọc thứ tự đọc (spine)
/// từ OPF (qua META-INF/container.xml), để sau đó in từng chương sang PDF bằng WebView2.
/// </summary>
public sealed class EpubDocument
{
    public IReadOnlyList<string> SpineFilePaths { get; }

    private EpubDocument(IReadOnlyList<string> spineFilePaths)
    {
        SpineFilePaths = spineFilePaths;
    }

    public static EpubDocument Open(string epubPath, string extractDir)
    {
        if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
        Directory.CreateDirectory(extractDir);
        ZipFile.ExtractToDirectory(epubPath, extractDir);

        string containerPath = Path.Combine(extractDir, "META-INF", "container.xml");
        if (!File.Exists(containerPath))
            throw new InvalidDataException("Tệp EPUB không hợp lệ: thiếu META-INF/container.xml.");

        var containerDoc = XDocument.Load(containerPath);
        string? opfRelPath = containerDoc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "rootfile")?
            .Attribute("full-path")?.Value;
        if (string.IsNullOrEmpty(opfRelPath))
            throw new InvalidDataException("Không tìm thấy rootfile OPF trong container.xml.");

        string opfPath = Path.Combine(extractDir, opfRelPath.Replace('/', Path.DirectorySeparatorChar));
        string opfDir = Path.GetDirectoryName(opfPath) ?? extractDir;
        var opfDoc = XDocument.Load(opfPath);

        var manifest = opfDoc.Descendants()
            .Where(e => e.Name.LocalName == "item")
            .Where(e => e.Attribute("id") != null)
            .ToDictionary(e => e.Attribute("id")!.Value, e => e.Attribute("href")?.Value ?? string.Empty);

        var spineIds = opfDoc.Descendants()
            .Where(e => e.Name.LocalName == "itemref")
            .Where(e => e.Attribute("linear")?.Value != "no")
            .Select(e => e.Attribute("idref")?.Value ?? string.Empty)
            .Where(id => id.Length > 0);

        var spineFiles = new List<string>();
        foreach (var id in spineIds)
        {
            if (!manifest.TryGetValue(id, out var href) || string.IsNullOrEmpty(href)) continue;
            string fullPath = Path.Combine(opfDir, Uri.UnescapeDataString(href).Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(fullPath)) spineFiles.Add(fullPath);
        }

        if (spineFiles.Count == 0)
            throw new InvalidDataException("Không tìm thấy nội dung (spine) nào trong EPUB này.");

        return new EpubDocument(spineFiles);
    }
}
