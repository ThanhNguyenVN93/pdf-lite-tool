namespace PdfLiteTool;

public partial class MainForm
{
    /// <summary>
    /// Mở MOBI "native" (đọc thẳng HTML gốc của PalmDOC/MOBI6, ảnh nhúng base64, qua
    /// WebView2, không qua PDF). Nếu không mở được (HUFF/CDIC, KF8/AZW3 thuần, DRM) thì
    /// hỏi người dùng có muốn quay lại <see cref="OpenMobiFile"/> (chuyển sang PDF) hay không.
    /// </summary>
    private void OpenMobiNative(string mobiPath)
    {
        if (!File.Exists(mobiPath))
        {
            MessageBox.Show(this, $"Không tìm thấy tệp:\n{mobiPath}", "Mở MOBI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var win = new ReaderWindow(mobiPath, isEpub: false);
        win.FallbackToPdfRequested += OpenMobiFile;
        win.Show(this);
    }

    /// <summary>
    /// Mở MOBI bằng cách chuyển sang PDF tạm (ảnh → trang PDF 1-1, hoặc chữ → PDF dàn trang)
    /// rồi tái dùng toàn bộ bộ máy xem PDF sẵn có. Kết quả convert được cache theo
    /// kích thước + thời gian sửa đổi của file gốc để mở lại không phải xử lý lại từ đầu.
    /// Dùng làm phương án dự phòng khi <see cref="OpenMobiNative"/> không mở trực tiếp được.
    /// </summary>
    private void OpenMobiFile(string mobiPath)
    {
        string? cachedPdf = null;
        try
        {
            var info = new FileInfo(mobiPath);
            if (!info.Exists)
            {
                MessageBox.Show(this, $"Không tìm thấy tệp:\n{mobiPath}", "Mở MOBI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string sig = $"{mobiPath}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(sig)))[..12];
            string cacheDir = Path.Combine(Path.GetTempPath(), "PdfLiteTool_MobiCache", hash);
            Directory.CreateDirectory(cacheDir);
            cachedPdf = Path.Combine(cacheDir, SanitizeFileName(Path.GetFileNameWithoutExtension(mobiPath)) + ".pdf");

            if (!File.Exists(cachedPdf))
            {
                Cursor = Cursors.WaitCursor;
                BeginProgress($"Đang mở MOBI: {Path.GetFileName(mobiPath)}...", 100);
                AppLogger.Info("OpenMobi", $"Bắt đầu chuyển MOBI sang PDF tạm: '{mobiPath}'");
                try
                {
                    MobiToPdfConverter.ConvertToPdf(mobiPath, cachedPdf, (done, total, status) =>
                        ReportProgress(done, Math.Max(total, 1), status));
                    AppLogger.Info("OpenMobi", $"Đã tạo PDF tạm cho MOBI: '{cachedPdf}'");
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
                AppLogger.Info("OpenMobi", $"Dùng lại PDF đã cache cho MOBI: '{cachedPdf}'");
            }

            LoadDocument(cachedPdf);
            Text = $"PDF-lite Tool — {Path.GetFileName(mobiPath)}";
        }
        catch (Exception ex)
        {
            AppLogger.Error("OpenMobi", $"Không mở được MOBI '{mobiPath}'", ex);
            MessageBox.Show(this, $"Không mở được tệp MOBI:\n{ex.Message}", "Lỗi mở MOBI", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }
}
