namespace PdfLiteTool;

public partial class MainForm
{
    /// <summary>
    /// Mở EPUB "native" (reflow thật qua epub.js trong WebView2, không qua PDF).
    /// Nếu không mở được thì hỏi người dùng có muốn quay lại <see cref="OpenEpubFile"/>
    /// (chuyển sang PDF như trước đây) hay không.
    /// </summary>
    private void OpenEpubNative(string epubPath)
    {
        if (!File.Exists(epubPath))
        {
            MessageBox.Show(this, $"Không tìm thấy tệp:\n{epubPath}", "Mở EPUB", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var win = new ReaderWindow(epubPath, isEpub: true);
        win.FallbackToPdfRequested += OpenEpubFile;
        win.Show(this);
    }

    /// <summary>
    /// Mở EPUB bằng cách in từng chương (qua WebView2) ra PDF rồi gộp lại, tái dùng
    /// toàn bộ bộ máy xem PDF sẵn có. Cache theo kích thước + thời gian sửa đổi của
    /// file gốc, giống cách MOBI/CBZ/CBR đã làm. Dùng làm phương án dự phòng khi
    /// <see cref="OpenEpubNative"/> không mở trực tiếp được.
    /// </summary>
    private async void OpenEpubFile(string epubPath)
    {
        string? cachedPdf = null;
        try
        {
            var info = new FileInfo(epubPath);
            if (!info.Exists)
            {
                MessageBox.Show(this, $"Không tìm thấy tệp:\n{epubPath}", "Mở EPUB", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string sig = $"{epubPath}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(sig)))[..12];
            string cacheDir = Path.Combine(Path.GetTempPath(), "PdfLiteTool_EpubCache", hash);
            Directory.CreateDirectory(cacheDir);
            cachedPdf = Path.Combine(cacheDir, SanitizeFileName(Path.GetFileNameWithoutExtension(epubPath)) + ".pdf");

            if (!File.Exists(cachedPdf))
            {
                Cursor = Cursors.WaitCursor;
                BeginProgress($"Đang mở EPUB: {Path.GetFileName(epubPath)}...", 100);
                AppLogger.Info("OpenEpub", $"Bắt đầu chuyển EPUB sang PDF tạm: '{epubPath}'");
                try
                {
                    await EpubToPdfConverter.ConvertToPdfAsync(epubPath, cachedPdf, (done, total, status) =>
                        ReportProgress(done, Math.Max(total, 1), status));
                    AppLogger.Info("OpenEpub", $"Đã tạo PDF tạm cho EPUB: '{cachedPdf}'");
                }
                catch
                {
                    if (File.Exists(cachedPdf)) { try { File.Delete(cachedPdf); } catch { /* bỏ qua */ } }
                    throw;
                }
                finally
                {
                    EndProgress();
                    Cursor = Cursors.Default;
                }
            }
            else
            {
                AppLogger.Info("OpenEpub", $"Dùng lại PDF đã cache cho EPUB: '{cachedPdf}'");
            }

            LoadDocument(cachedPdf);
            Text = $"PDF-lite Tool — {Path.GetFileName(epubPath)}";
        }
        catch (Exception ex)
        {
            AppLogger.Error("OpenEpub", $"Không mở được EPUB '{epubPath}'", ex);
            MessageBox.Show(this, $"Không mở được tệp EPUB:\n{ex.Message}", "Lỗi mở EPUB", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
