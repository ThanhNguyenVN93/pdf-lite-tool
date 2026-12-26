using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

/// <summary>
/// Chuyển .epub thành PDF bằng cách in từng chương (XHTML + CSS gốc, tải qua file://)
/// sang PDF riêng lẻ bằng engine Chromium của WebView2 (PrintToPdf), rồi gộp lại thành
/// 1 PDF — để tái dùng bộ máy xem Pdfium sẵn có thay vì viết renderer HTML riêng.
/// </summary>
public static class EpubToPdfConverter
{
    public static async Task<string> ConvertToPdfAsync(string epubPath, string outPdfPath, Action<int, int, string>? progress = null)
    {
        string cacheRoot = Path.Combine(Path.GetTempPath(), "PdfLiteTool_EpubCache");
        string extractDir = Path.Combine(cacheRoot, "_extract", Guid.NewGuid().ToString("N"));
        string wv2DataDir = Path.Combine(cacheRoot, "_wv2data");
        Directory.CreateDirectory(wv2DataDir);

        var epub = EpubDocument.Open(epubPath, extractDir);

        // Form ẩn ngoài màn hình chỉ để WebView2 có 1 window handle hợp lệ để chạy,
        // không hiển thị cho người dùng thấy.
        using var host = new Form
        {
            ShowInTaskbar = false,
            Visible = false,
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            Width = 900,
            Height = 1200,
        };
        using var webView = new WebView2 { Dock = DockStyle.Fill };
        host.Controls.Add(webView);
        _ = host.Handle; // ép tạo native window handle mà không Show() ra ngoài

        try
        {
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: wv2DataDir);
            await webView.EnsureCoreWebView2Async(env);

            var chapterPdfs = new List<string>();
            for (int i = 0; i < epub.SpineFilePaths.Count; i++)
            {
                progress?.Invoke(i + 1, epub.SpineFilePaths.Count, $"Đang in chương ({i + 1}/{epub.SpineFilePaths.Count})");
                string chapterPdf = Path.Combine(extractDir, $"__chapter_{i}.pdf");
                try
                {
                    await PrintChapterAsync(webView, epub.SpineFilePaths[i], chapterPdf);
                    if (File.Exists(chapterPdf)) chapterPdfs.Add(chapterPdf);
                }
                catch
                {
                    // Bỏ qua chương lỗi (XHTML hỏng, ảnh thiếu...), không chặn cả quyển.
                }
            }

            if (chapterPdfs.Count == 0)
                throw new InvalidDataException("Không in được trang nào từ nội dung EPUB này.");

            MergeChapterPdfs(chapterPdfs, outPdfPath);
        }
        finally
        {
            try { Directory.Delete(extractDir, true); } catch { /* bỏ qua, không chặn người dùng */ }
        }

        return outPdfPath;
    }

    private static async Task PrintChapterAsync(WebView2 webView, string htmlFilePath, string outPdfPath)
    {
        var navDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNavCompleted(object? s, CoreWebView2NavigationCompletedEventArgs e) => navDone.TrySetResult(e.IsSuccess);

        webView.CoreWebView2.NavigationCompleted += OnNavCompleted;
        try
        {
            webView.CoreWebView2.Navigate(new Uri(htmlFilePath).AbsoluteUri);
            await navDone.Task;

            var printSettings = webView.CoreWebView2.Environment.CreatePrintSettings();
            printSettings.ShouldPrintBackgrounds = true;
            printSettings.MarginTop = 0.4;
            printSettings.MarginBottom = 0.4;
            printSettings.MarginLeft = 0.4;
            printSettings.MarginRight = 0.4;
            await webView.CoreWebView2.PrintToPdfAsync(outPdfPath, printSettings);
        }
        finally
        {
            webView.CoreWebView2.NavigationCompleted -= OnNavCompleted;
        }
    }

    private static void MergeChapterPdfs(List<string> chapterPdfPaths, string outPdfPath)
    {
        using var output = new SharpPdfDocument();
        foreach (var path in chapterPdfPaths)
        {
            using var input = SharpPdfReader.Open(path, SharpPdfOpenMode.Import);
            foreach (var page in input.Pages) output.AddPage(page);
        }
        output.Save(outPdfPath);
    }
}
