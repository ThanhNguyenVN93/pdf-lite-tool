using PdfiumViewer;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // Tự động tải lại khi file PDF bị thay đổi từ bên ngoài (giống SumatraPDF) —
    // hữu ích khi dùng chung với công cụ khác (LaTeX, script xuất PDF...) ghi đè
    // file đang mở. Giữ nguyên trang/zoom/rotation/chế độ xem, không làm phiền
    // người dùng bằng dialog.
    // ---------------------------------------------------------------

    private void AttachFileWatcher(DocTab tab)
    {
        try
        {
            string? dir = Path.GetDirectoryName(tab.FilePath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

            var debounce = new System.Windows.Forms.Timer { Interval = 500 };
            debounce.Tick += (_, _) =>
            {
                debounce.Stop();
                _ = ReloadTabFromDiskAsync(tab);
            };
            tab.ReloadDebounceTimer = debounce;

            var watcher = new FileSystemWatcher(dir, Path.GetFileName(tab.FilePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            };
            FileSystemEventHandler onChange = (_, _) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(() =>
                    {
                        debounce.Stop();
                        debounce.Start();
                    });
                }
                catch (ObjectDisposedException) { /* form đang đóng */ }
            };
            watcher.Changed += onChange;
            watcher.Renamed += (s, e) => onChange(s, e);
            watcher.EnableRaisingEvents = true;
            tab.Watcher = watcher;
        }
        catch (Exception ex)
        {
            // Theo dõi file ngoài chỉ là tiện ích phụ — lỗi ở đây không được phép
            // chặn việc mở file chính (vd. ổ mạng không hỗ trợ FileSystemWatcher).
            AppLogger.Error("FileWatch", $"Không theo dõi được thay đổi của '{tab.FilePath}'", ex);
        }
    }

    private void DetachFileWatcher(DocTab tab)
    {
        tab.ReloadDebounceTimer?.Stop();
        tab.ReloadDebounceTimer?.Dispose();
        tab.ReloadDebounceTimer = null;
        if (tab.Watcher != null)
        {
            tab.Watcher.EnableRaisingEvents = false;
            tab.Watcher.Dispose();
            tab.Watcher = null;
        }
    }

    private async Task ReloadTabFromDiskAsync(DocTab tab)
    {
        if (!_tabs.Contains(tab) || !File.Exists(tab.FilePath)) return;

        PdfDocument? fresh = null;
        for (int attempt = 0; attempt < 6 && fresh == null; attempt++)
        {
            if (attempt > 0) await Task.Delay(200);
            try
            {
                fresh = PdfDocument.Load(OpenPdfSharedStream(tab.FilePath));
            }
            catch (PdfException ex) when (ex.Error == PdfError.PasswordProtected)
            {
                return; // Không tự bật dialog nhập mật khẩu khi tải lại ngầm; giữ bản đang xem.
            }
            catch (IOException)
            {
                // Tệp có thể đang được ghi dở (ứng dụng khác chưa đóng file) — thử lại sau một nhịp.
            }
            catch (Exception ex)
            {
                AppLogger.Error("FileWatch", $"Không tự tải lại được '{tab.FilePath}'", ex);
                return;
            }
        }
        if (fresh == null) return;

        if (!_tabs.Contains(tab))
        {
            fresh.Dispose();
            return;
        }

        AppLogger.Info("FileWatch", $"Tự tải lại '{tab.FilePath}' do bị thay đổi từ bên ngoài");

        // _selectedPage/_zoom/... chỉ được ghi ngược vào tab lúc chuyển tab (SyncActiveTabFields),
        // nên nếu đây là tab đang active thì tab.SelectedPage có thể cũ — phải dùng field "sống".
        bool isActive = _activeTabIndex >= 0 && _tabs[_activeTabIndex] == tab;
        int keepPage = isActive ? _selectedPage : tab.SelectedPage;

        var oldDoc = tab.Document;
        tab.Document = fresh;
        tab.PageCount = fresh.PageCount;
        tab.SelectedPage = tab.PageCount <= 0 ? 0 : Math.Clamp(keepPage, 1, tab.PageCount);
        tab.OcrTextCache.Clear();
        oldDoc.Dispose();

        if (!isActive) return;

        _document = tab.Document;
        _pageCount = tab.PageCount;
        _selectedPage = tab.SelectedPage;
        _ocrTextCache.Clear();
        ClearPageLinksCache();
        ClearSearchHighlightBounds();
        ClearContentBoundsCache();
        _continuousCanvas.ClearCache();
        RebuildThumbnails();
        RebuildOutlineTree();
        RebuildCustomBookmarkList();
        RenderCurrentPage();
        UpdateDocumentProperties();
        UpdateStatusBar();
    }
}
