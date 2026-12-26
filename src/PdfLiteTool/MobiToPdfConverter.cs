using PdfSharp.Drawing;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;

namespace PdfLiteTool;

/// <summary>
/// Chuyển .mobi (truyện tranh dạng ảnh hoặc sách dạng text PalmDOC) thành PDF
/// để tái dùng toàn bộ bộ máy xem (Pdfium) sẵn có của app, thay vì viết lại
/// 1 renderer riêng cho MOBI.
/// </summary>
public static class MobiToPdfConverter
{
    /// <summary>Số ảnh tối thiểu để coi là truyện tranh/ảnh thay vì sách chữ.</summary>
    private const int MinImagesForComicMode = 3;

    public static string ConvertToPdf(string mobiPath, string outPdfPath, Action<int, int, string>? progress = null)
    {
        var mobi = MobiDocument.Open(mobiPath);

        var images = mobi.ExtractImagesInOrder((done, total) =>
            progress?.Invoke(done, total, $"Đang đọc ảnh MOBI ({done}/{total})"));

        if (images.Count >= MinImagesForComicMode)
        {
            ComicImagePdfBuilder.Build(images, outPdfPath, progress);
            return outPdfPath;
        }

        string? text = mobi.ExtractPlainText();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidDataException(
                "Không đọc được nội dung MOBI này (có thể dùng nén HUFF/CDIC, định dạng KF8/AZW3 thuần, hoặc có DRM).");
        }

        BuildTextPdf(text, outPdfPath, progress);
        return outPdfPath;
    }

    private static void BuildTextPdf(string text, string outPdfPath, Action<int, int, string>? progress)
    {
        using var doc = new SharpPdfDocument();
        var font = new XFont("Times New Roman", 12, XFontStyleEx.Regular);
        const double marginX = 50;
        const double marginTop = 56;
        const double marginBottom = 56;

        var page = doc.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        var gfx = XGraphics.FromPdfPage(page);
        double maxWidth = page.Width.Point - marginX * 2;
        double lineHeight = 12 * 1.5;
        double y = marginTop;

        var paragraphs = text.Replace("\r\n", "\n").Split('\n');
        for (int p = 0; p < paragraphs.Length; p++)
        {
            if (p % 200 == 0) progress?.Invoke(p, paragraphs.Length, $"Đang dựng PDF từ văn bản ({p}/{paragraphs.Length} đoạn)");
            foreach (var line in WrapTextToWidth(gfx, paragraphs[p], font, maxWidth))
            {
                if (y + lineHeight > page.Height.Point - marginBottom)
                {
                    gfx.Dispose();
                    page = doc.AddPage();
                    page.Size = PdfSharp.PageSize.A4;
                    gfx = XGraphics.FromPdfPage(page);
                    y = marginTop;
                }
                gfx.DrawString(line, font, XBrushes.Black, new XPoint(marginX, y + 12));
                y += lineHeight;
            }
        }
        gfx.Dispose();

        doc.Save(outPdfPath);
    }

    private static List<string> WrapTextToWidth(XGraphics gfx, string text, XFont font, double maxWidth)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            lines.Add(string.Empty);
            return lines;
        }

        var words = text.Split(' ');
        var current = new System.Text.StringBuilder();
        foreach (var word in words)
        {
            string candidate = current.Length == 0 ? word : $"{current} {word}";
            if (gfx.MeasureString(candidate, font).Width <= maxWidth)
            {
                current.Clear();
                current.Append(candidate);
            }
            else
            {
                if (current.Length > 0)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                }
                if (gfx.MeasureString(word, font).Width > maxWidth)
                {
                    foreach (char c in word)
                    {
                        if (gfx.MeasureString(current.ToString() + c, font).Width > maxWidth && current.Length > 0)
                        {
                            lines.Add(current.ToString());
                            current.Clear();
                        }
                        current.Append(c);
                    }
                }
                else
                {
                    current.Append(word);
                }
            }
        }
        if (current.Length > 0) lines.Add(current.ToString());
        return lines;
    }
}
