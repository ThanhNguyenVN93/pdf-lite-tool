namespace PdfLiteTool;

public partial class MainForm
{
    /// <summary>
    /// Mở CBZ/CBR bằng cách chuyển sang PDF tạm (mỗi ảnh trong archive → 1 trang) rồi
    /// tái dùng toàn bộ bộ máy xem PDF sẵn có, cache theo kích thước + thời gian sửa đổi
    /// của file gốc giống cách MOBI đã làm.
    /// </summary>
    private void OpenCbzCbrFile(string archivePath)
    {
        string? cachedPdf = null;
        try
        {
            var info = new FileInfo(archivePath);
            if (!info.Exists)
            {
                MessageBox.Show(this, $"Không tìm thấy tệp:\n{archivePath}", "Mở CBZ/CBR", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string sig = $"{archivePath}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(sig)))[..12];
            string cacheDir = Path.Combine(Path.GetTempPath(), "PdfLiteTool_CbzCbrCache", hash);
            Directory.CreateDirectory(cacheDir);
            cachedPdf = Path.Combine(cacheDir, SanitizeFileName(Path.GetFileNameWithoutExtension(archivePath)) + ".pdf");

            if (!File.Exists(cachedPdf))
            {
                Cursor = Cursors.WaitCursor;
                BeginProgress($"Đang mở CBZ/CBR: {Path.GetFileName(archivePath)}...", 100);
                AppLogger.Info("OpenCbzCbr", $"Bắt đầu chuyển CBZ/CBR sang PDF tạm: '{archivePath}'");
                try
                {
                    CbzCbrConverter.ConvertToPdf(archivePath, cachedPdf, (done, total, status) =>
                        ReportProgress(done, Math.Max(total, 1), status));
                    AppLogger.Info("OpenCbzCbr", $"Đã tạo PDF tạm cho CBZ/CBR: '{cachedPdf}'");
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
                AppLogger.Info("OpenCbzCbr", $"Dùng lại PDF đã cache cho CBZ/CBR: '{cachedPdf}'");
            }

            LoadDocument(cachedPdf);
            Text = $"PDF-lite Tool — {Path.GetFileName(archivePath)}";
        }
        catch (Exception ex)
        {
            AppLogger.Error("OpenCbzCbr", $"Không mở được CBZ/CBR '{archivePath}'", ex);
            MessageBox.Show(this, $"Không mở được tệp CBZ/CBR:\n{ex.Message}", "Lỗi mở CBZ/CBR", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
