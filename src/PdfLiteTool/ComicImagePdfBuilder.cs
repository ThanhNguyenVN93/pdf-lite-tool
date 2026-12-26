using PdfSharp.Drawing;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;

namespace PdfLiteTool;

/// <summary>
/// Dựng 1 PDF gồm mỗi ảnh 1 trang (dùng chung cho MOBI truyện tranh và CBZ/CBR),
/// để tái dùng bộ máy xem Pdfium sẵn có của app thay vì viết renderer riêng.
/// </summary>
internal static class ComicImagePdfBuilder
{
    // Nhiều ảnh trong các định dạng này gắn DPI giả/hỏng trong metadata (vd. 1 dpi), khiến
    // XImage.PointWidth/PointHeight (vốn tính theo DPI) phóng đại trang lên hàng chục nghìn
    // điểm và làm Pdfium render ra bitmap khổng lồ rồi crash. Dùng PixelWidth/PixelHeight
    // (không phụ thuộc DPI) quy đổi theo 1 DPI giả định cố định cho ổn định.
    private const double AssumedDpi = 96.0;

    public static void Build(IReadOnlyList<byte[]> images, string outPdfPath, Action<int, int, string>? progress)
    {
        using var doc = new SharpPdfDocument();
        for (int i = 0; i < images.Count; i++)
        {
            progress?.Invoke(i + 1, images.Count, $"Đang dựng trang PDF ({i + 1}/{images.Count})");
            using var ms = new MemoryStream(images[i]);
            try
            {
                using var xImg = XImage.FromStream(ms);
                double ptWidth = xImg.PixelWidth * 72.0 / AssumedDpi;
                double ptHeight = xImg.PixelHeight * 72.0 / AssumedDpi;
                var page = doc.AddPage();
                page.Width = XUnit.FromPoint(ptWidth);
                page.Height = XUnit.FromPoint(ptHeight);
                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawImage(xImg, 0, 0, ptWidth, ptHeight);
            }
            catch
            {
                // Bỏ qua ảnh lỗi/không giải mã được, không chặn cả quyển.
            }
        }

        if (doc.PageCount == 0)
            throw new InvalidDataException("Không dựng được trang nào từ ảnh trong tệp.");

        doc.Save(outPdfPath);
    }
}
