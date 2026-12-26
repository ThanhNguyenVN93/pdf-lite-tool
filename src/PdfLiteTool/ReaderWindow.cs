using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PdfLiteTool;

/// <summary>
/// Cửa sổ đọc sách riêng (không phải tab PDF): hiển thị EPUB/MOBI dạng "native" —
/// reflow thật qua WebView2, EPUB dùng epub.js (https://github.com/futurepress/epub.js,
/// BSD-2-Clause), MOBI dùng chính HTML gốc được <see cref="MobiDocument"/> giải nén.
/// Không có chú thích/OCR/thumbnail kiểu PDF — đổi lại là trải nghiệm đọc tự nhiên,
/// co giãn theo cỡ cửa sổ/cỡ chữ, giống SumatraPDF hơn là xem ảnh PDF giả lập.
/// </summary>
public sealed class ReaderWindow : Form
{
    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill };
    private readonly string _filePath;
    private readonly bool _isEpub;

    /// <summary>Phát ra khi không render native được (nén HUFF/CDIC, KF8, DRM...) và người dùng
    /// đồng ý quay lại cách cũ: chuyển sang PDF rồi xem qua bộ máy Pdfium sẵn có.</summary>
    public event Action<string>? FallbackToPdfRequested;

    public ReaderWindow(string filePath, bool isEpub)
    {
        _filePath = filePath;
        _isEpub = isEpub;
        Text = Path.GetFileNameWithoutExtension(filePath);
        Width = 900;
        Height = 1000;
        StartPosition = FormStartPosition.CenterScreen;
        var appIcon = UiIcons.GetAppIcon();
        if (appIcon != null) Icon = appIcon;
        Controls.Add(_webView);
        Load += async (_, _) => await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            await _webView.EnsureCoreWebView2Async();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không khởi tạo được WebView2:\n{ex.Message}", "Lỗi mở sách", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }

        string mode = _isEpub ? "epub" : "mobi";
        string? base64 = null;
        string? title = null;
        string? fallbackReason = null;

        try
        {
            if (_isEpub)
            {
                byte[] bytes = await File.ReadAllBytesAsync(_filePath);
                base64 = Convert.ToBase64String(bytes);
                title = Path.GetFileNameWithoutExtension(_filePath);
            }
            else
            {
                var mobi = MobiDocument.Open(_filePath);
                string? html = mobi.ExtractHtmlWithImages();
                if (html == null)
                {
                    fallbackReason = "Tệp MOBI này dùng nén HUFF/CDIC, định dạng KF8/AZW3 thuần, hoặc có DRM — chưa hỗ trợ xem trực tiếp.";
                }
                else
                {
                    base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(html));
                    title = string.IsNullOrWhiteSpace(mobi.Title) ? Path.GetFileNameWithoutExtension(_filePath) : mobi.Title;
                }
            }
        }
        catch (Exception ex)
        {
            fallbackReason = $"Lỗi đọc tệp:\n{ex.Message}";
        }

        if (base64 == null)
        {
            var result = MessageBox.Show(this,
                $"{fallbackReason}\n\nChuyển tệp sang PDF để xem (như trước đây) thay vì xem trực tiếp?",
                "Không xem trực tiếp được", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            Close();
            if (result == DialogResult.Yes) FallbackToPdfRequested?.Invoke(_filePath);
            return;
        }

        if (!string.IsNullOrWhiteSpace(title)) Text = title;

        string assetsDir = EnsureAssetsExtracted();
        _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
            "reader.assets.local", assetsDir, CoreWebView2HostResourceAccessKind.Allow);
        _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

        string bookBase64 = base64;
        string bookTitle = title ?? "";
        _webView.CoreWebView2.NavigationCompleted += async (_, e) =>
        {
            if (!e.IsSuccess) return;
            string script = $"window.loadBook({JsonSerializer.Serialize(bookBase64)}, " +
                             $"{JsonSerializer.Serialize(mode)}, {JsonSerializer.Serialize(bookTitle)})";
            try { await _webView.CoreWebView2.ExecuteScriptAsync(script); }
            catch (Exception ex) { AppLogger.Error("ReaderWindow", "Lỗi nạp sách vào WebView2", ex); }
        };
        _webView.CoreWebView2.Navigate("https://reader.assets.local/reader.html");
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            if (doc.RootElement.TryGetProperty("type", out var t) && t.GetString() == "title"
                && doc.RootElement.TryGetProperty("title", out var tt))
            {
                string newTitle = tt.GetString() ?? "";
                if (!string.IsNullOrWhiteSpace(newTitle)) Text = newTitle;
            }
        }
        catch { /* bỏ qua message không hợp lệ từ trang */ }
    }

    /// <summary>Giải nén epub.js/jszip/reader.html ra đĩa (WebView2 cần folder thật để map virtual host),
    /// đặt theo phiên bản assembly để lần cập nhật sau tự ghi đè bản mới thay vì dùng bản cache cũ.</summary>
    private static string EnsureAssetsExtracted()
    {
        var asm = typeof(ReaderWindow).Assembly;
        string version = asm.GetName().Version?.ToString() ?? "0";
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PdfLiteTool", "ReaderAssets", version);
        Directory.CreateDirectory(dir);

        ExtractIfMissing("reader.html");
        ExtractIfMissing("epub.min.js");
        ExtractIfMissing("jszip.min.js");
        return dir;

        void ExtractIfMissing(string name)
        {
            string dest = Path.Combine(dir, name);
            if (File.Exists(dest)) return;
            string? resName = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(name, StringComparison.OrdinalIgnoreCase));
            if (resName == null) return;
            using var s = asm.GetManifestResourceStream(resName);
            using var fs = new FileStream(dest, FileMode.Create, FileAccess.Write);
            s!.CopyTo(fs);
        }
    }
}
