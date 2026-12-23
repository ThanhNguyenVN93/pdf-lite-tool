using System.Drawing.Imaging;
using Guna.UI2.WinForms;
using Microsoft.Win32;
using PdfiumViewer;
using PdfSharp;
using PdfSharp.Drawing;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private bool _redactMode;
    private Guna2Button _redactToolbarBtn = null!;
    private bool _isDraggingRedact;
    private Point _redactDragStart;
    private Rectangle _redactDragRect;
    private readonly Dictionary<int, List<RectangleF>> _pendingRedactions = new();

    // ---------------------------------------------------------------
    // Nhóm 2.1: Đóng dấu nhanh có sẵn (Preset Stamps)
    // ---------------------------------------------------------------
    private void ApplyPresetStamp()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi đóng dấu.", "Đóng dấu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Đóng dấu nhanh lên PDF",
            Width = 350,
            Height = 290,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };

        var stampCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, Margin = new Padding(0, 4, 0, 8) };
        stampCombo.Items.AddRange(new object[] { "ĐÃ DUYỆT", "BẢN NHÁP", "BÍ MẬT", "ĐÃ THANH TOÁN", "BẢN SAO" });
        stampCombo.SelectedIndex = 0;

        var colorCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, Margin = new Padding(0, 4, 0, 8) };
        colorCombo.Items.AddRange(new object[] { "Đỏ (Mặc định)", "Xanh dương", "Xanh lá" });
        colorCombo.SelectedIndex = 0;

        var posCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, Margin = new Padding(0, 4, 0, 8) };
        posCombo.Items.AddRange(new object[] { "Góc trên phải", "Góc dưới phải", "Giữa trang" });
        posCombo.SelectedIndex = 0;

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, Margin = new Padding(0, 4, 0, 12) };
        scopeCombo.Items.Add($"Chỉ trang hiện tại (Trang {_selectedPage})");
        scopeCombo.Items.Add($"Tất cả {_pageCount} trang");
        scopeCombo.SelectedIndex = 0;

        layout.Controls.Add(new Label { Text = "Mẫu con dấu:", AutoSize = true });
        layout.Controls.Add(stampCombo);
        layout.Controls.Add(new Label { Text = "Màu mực:", AutoSize = true });
        layout.Controls.Add(colorCombo);
        layout.Controls.Add(new Label { Text = "Vị trí:", AutoSize = true });
        layout.Controls.Add(posCombo);
        layout.Controls.Add(new Label { Text = "Phạm vi:", AutoSize = true });
        layout.Controls.Add(scopeCombo);

        var btns = new FlowLayoutPanel { Width = 300, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80 };
        var okBtn = new Button { Text = "Đóng dấu...", DialogResult = DialogResult.OK, Width = 112 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã đóng dấu",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_dong_dau.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            string stampText = stampCombo.SelectedItem?.ToString() ?? "ĐÃ DUYỆT";
            XColor ink = colorCombo.SelectedIndex switch
            {
                1 => XColor.FromArgb(205, 37, 99, 235),
                2 => XColor.FromArgb(205, 22, 163, 74),
                _ => XColor.FromArgb(205, 220, 38, 38),
            };
            bool allPages = scopeCombo.SelectedIndex == 1;

            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            var font = new XFont("Segoe UI", 16, XFontStyleEx.Bold);
            var pen = new XPen(ink, 2.2);
            var brush = new XSolidBrush(ink);

            int start = allPages ? 0 : _selectedPage - 1;
            int end = allPages ? doc.PageCount - 1 : _selectedPage - 1;

            for (int i = start; i <= end; i++)
            {
                var page = doc.Pages[i];
                double pw = page.Width.Point;
                double ph = page.Height.Point;

                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                var sz = gfx.MeasureString(stampText, font);
                double boxW = sz.Width + 24;
                double boxH = sz.Height + 14;

                double cx = posCombo.SelectedIndex == 2 ? pw / 2 : pw - boxW / 2 - 42;
                double cy = posCombo.SelectedIndex switch
                {
                    1 => ph - boxH / 2 - 42,
                    2 => ph / 2,
                    _ => boxH / 2 + 42,
                };

                var state = gfx.Save();
                gfx.TranslateTransform(cx, cy);
                gfx.RotateTransform(-14);
                gfx.DrawRoundedRectangle(pen, -boxW / 2, -boxH / 2, boxW, boxH, 6, 6);
                gfx.DrawString(stampText, font, brush, new XRect(-boxW / 2, -boxH / 2, boxW, boxH), XStringFormats.Center);
                gfx.Restore(state);
            }

            doc.Save(saveDlg.FileName);
            AppLogger.Info("Stamp", $"Đã đóng dấu '{stampText}' vào '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã đóng dấu \"{stampText}\" và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Đóng dấu", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Stamp", "Đóng dấu thất bại", ex);
            MessageBox.Show(this, $"Đóng dấu thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // Nhóm 2.2: Che thông tin nhạy cảm (Redaction)
    // ---------------------------------------------------------------
    private void ToggleRedactMode()
    {
        if (_highlightMode && !_redactMode) ToggleHighlightMode();
        if (_editTextMode && !_redactMode) ToggleEditTextMode();

        _redactMode = !_redactMode;
        _pageImage.Cursor = _redactMode ? Cursors.Cross : Cursors.Default;
        _redactToolbarBtn.FillColor = _redactMode ? ColorTranslator.FromHtml("#FEE2E2") : RibbonBgColor;
        _redactToolbarBtn.BorderColor = _redactMode ? ColorTranslator.FromHtml("#EF4444") : RibbonBgColor;
        _redactToolbarBtn.ForeColor = _redactMode ? ColorTranslator.FromHtml("#B91C1C") : RowLabelColor;
        var oldImg = _redactToolbarBtn.Image;
        _redactToolbarBtn.Image = UiIcons.Create(
            UiIcons.IconKind.Redact,
            _redactMode ? ColorTranslator.FromHtml("#B91C1C") : RowLabelColor,
            15);
        oldImg?.Dispose();

        if (!_redactMode && _pendingRedactions.Values.Sum(l => l.Count) > 0)
        {
            var res = MessageBox.Show(
                this,
                "Bạn có muốn lưu các vùng che thông tin (làm phẳng để không thể copy chữ ẩn bên dưới) thành tệp PDF mới không?",
                "Lưu Redaction",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (res == DialogResult.Yes)
            {
                SaveRedactionsToPdf();
            }
        }
    }

    private void SaveRedactionsToPdf()
    {
        if (_document == null || _filePath == null || _pendingRedactions.Count == 0) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã che thông tin",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_da_che.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var output = new SharpPdfDocument();
            using var srcDoc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);

            for (int i = 0; i < _pageCount; i++)
            {
                int pageNum = i + 1;
                if (!_pendingRedactions.TryGetValue(pageNum, out var rects) || rects.Count == 0)
                {
                    output.AddPage(srcDoc.Pages[i]);
                    continue;
                }

                // Làm phẳng trang có vùng che để xoá hoàn toàn lớp chữ bên dưới
                var sizePts = _document.PageSizes[i];
                const float dpi = 200f;
                int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
                int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));
                using var rendered = _document.Render(i, w, h, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                foreach (var norm in rects)
                {
                    AnnotationImageHelper.ApplyRedactEffect(rendered, norm, _redactStyle);
                }

                using var ms = new MemoryStream();
                rendered.Save(ms, ImageFormat.Png);
                ms.Position = 0;

                var newPage = output.AddPage();
                newPage.Width = XUnit.FromPoint(sizePts.Width);
                newPage.Height = XUnit.FromPoint(sizePts.Height);
                using var xImg = XImage.FromStream(ms);
                using var gfx = XGraphics.FromPdfPage(newPage);
                gfx.DrawImage(xImg, 0, 0, newPage.Width.Point, newPage.Height.Point);
            }

            output.Save(saveDlg.FileName);
            AppLogger.Info("Redact", $"Đã che {_pendingRedactions.Count} vùng từ '{_filePath}' -> '{saveDlg.FileName}'");
            _pendingRedactions.Clear();
            MessageBox.Show(this, $"Đã che thông tin vĩnh viễn và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Che thông tin", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Redact", "Lưu Redaction thất bại", ex);
            MessageBox.Show(this, $"Lưu Redaction thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // (Đã chuyển ExportPdfToTxt sang MainForm.Conversions.cs)

    // ---------------------------------------------------------------
    // Nhóm 3.2: Tách PDF theo từng nhóm N trang
    // ---------------------------------------------------------------
    private void SplitEveryNPages()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Cần mở tệp PDF có ít nhất 2 trang để tách nhóm.", "Tách nhóm", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? input = PromptInput("Tách theo nhóm trang", $"Nhập số trang mỗi tệp con (1 – {_pageCount - 1}):", "5");
        if (string.IsNullOrWhiteSpace(input)) return;
        if (!int.TryParse(input.Trim(), out int chunkSize) || chunkSize < 1 || chunkSize >= _pageCount)
        {
            MessageBox.Show(this, "Số trang mỗi nhóm không hợp lệ.", "Tách nhóm", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục lưu các tệp PDF sau khi tách" };
        if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            string baseName = Path.GetFileNameWithoutExtension(_filePath);
            int part = 1;

            for (int i = 0; i < src.PageCount; i += chunkSize)
            {
                using var outDoc = new SharpPdfDocument();
                int end = Math.Min(i + chunkSize, src.PageCount);
                for (int j = i; j < end; j++) outDoc.AddPage(src.Pages[j]);
                string outPath = Path.Combine(folderDlg.SelectedPath, $"{baseName}_phan_{part:D2}.pdf");
                outDoc.Save(outPath);
                part++;
            }

            AppLogger.Info("SplitGroup", $"Đã tách {part - 1} tệp (chunkSize={chunkSize}) từ '{_filePath}' -> '{folderDlg.SelectedPath}'");
            MessageBox.Show(this, $"Đã tách thành {part - 1} tệp PDF trong:\n{folderDlg.SelectedPath}", "Tách nhóm", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SplitGroup", "Tách nhóm thất bại", ex);
            MessageBox.Show(this, $"Tách nhóm thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // Nhóm 3.3: Chèn trang trắng sau trang đang xem
    // ---------------------------------------------------------------
    private void InsertBlankPageAfterCurrent()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chèn trang trắng.", "Trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = $"Lưu PDF (chèn trang trắng sau Trang {_selectedPage})",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_trang_trang.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var outDoc = new SharpPdfDocument();

            for (int i = 0; i < src.PageCount; i++)
            {
                var p = outDoc.AddPage(src.Pages[i]);
                if (i + 1 == _selectedPage)
                {
                    var blank = outDoc.AddPage();
                    blank.Width = p.Width;
                    blank.Height = p.Height;
                }
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("BlankPage", $"Đã chèn trang trắng sau trang {_selectedPage} -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã chèn 1 trang trắng sau Trang {_selectedPage} và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("BlankPage", "Chèn trang trắng thất bại", ex);
            MessageBox.Show(this, $"Chèn trang trắng thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // Nhóm 3.4: Chuẩn hoá toàn bộ trang về khổ A4 chuẩn
    // ---------------------------------------------------------------
    private void NormalizePagesToA4()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chuẩn hoá khổ A4.", "Chuẩn hoá A4", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF khổ A4 chuẩn",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_A4.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var outDoc = new SharpPdfDocument();
            using var form = XPdfForm.FromFile(_filePath);

            for (int i = 0; i < form.PageCount; i++)
            {
                form.PageNumber = i + 1;
                var a4Page = outDoc.AddPage();
                a4Page.Size = PageSize.A4;
                if (form.PixelWidth > form.PixelHeight)
                {
                    a4Page.Orientation = PageOrientation.Landscape;
                }

                double pw = a4Page.Width.Point;
                double ph = a4Page.Height.Point;
                double scale = Math.Min(pw / form.PointWidth, ph / form.PointHeight);
                double drawW = form.PointWidth * scale;
                double drawH = form.PointHeight * scale;
                double x = (pw - drawW) / 2;
                double y = (ph - drawH) / 2;

                using var gfx = XGraphics.FromPdfPage(a4Page);
                gfx.DrawImage(form, x, y, drawW, drawH);
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("NormalizeA4", $"Đã chuẩn hoá {_pageCount} trang về A4 -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã chuẩn hoá {_pageCount} trang về khổ A4 và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Chuẩn hoá A4", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("NormalizeA4", "Chuẩn hoá A4 thất bại", ex);
            MessageBox.Show(this, $"Chuẩn hoá A4 thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // Nhóm 3.5: Gắn / Gỡ menu chuột phải Windows Explorer (.pdf)
    // ---------------------------------------------------------------
    private void ToggleWindowsContextMenu()
    {
        string[] extensions = { ".pdf", ".docx", ".doc", ".rtf", ".xlsx", ".xls", ".pptx", ".ppt", ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".gif", ".txt", ".md", ".log", ".csv" };
        static string GetKeyPath(string ext) => $@"Software\Classes\SystemFileAssociations\{ext}\shell\PdfLiteTool";

        try
        {
            bool anyExists = false;
            foreach (var ext in extensions)
            {
                using var existing = Registry.CurrentUser.OpenSubKey(GetKeyPath(ext));
                if (existing != null)
                {
                    anyExists = true;
                    break;
                }
            }

            if (anyExists)
            {
                var res = MessageBox.Show(
                    this,
                    "\"Mở / Chuyển đổi bằng PDF-lite Tool\" đã có trong menu chuột phải của Windows.\nBạn có muốn GỠ bỏ khỏi tất cả định dạng không?",
                    "Tích hợp Windows",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (res == DialogResult.Yes)
                {
                    foreach (var ext in extensions)
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(GetKeyPath(ext), false);
                    }
                    AppLogger.Info("WindowsContextMenu", "Đã gỡ menu chuột phải Windows cho tất cả định dạng");
                    MessageBox.Show(this, "Đã gỡ mục khỏi menu chuột phải Windows.", "Tích hợp Windows", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }

            foreach (var ext in extensions)
            {
                using var key = Registry.CurrentUser.CreateSubKey(GetKeyPath(ext));
                string label = ext == ".pdf" ? "Mở bằng PDF-lite Tool" : "Chuyển sang PDF bằng PDF-lite Tool";
                key.SetValue("", label);
                key.SetValue("Icon", Application.ExecutablePath);
                using var cmdKey = key.CreateSubKey("command");
                cmdKey.SetValue("", $"\"{Application.ExecutablePath}\" \"%1\"");
            }

            AppLogger.Info("WindowsContextMenu", "Đã thêm menu chuột phải Windows cho PDF, Ảnh và Văn bản");
            MessageBox.Show(
                this,
                "Đã thêm menu chuột phải Windows cho PDF, Ảnh (JPG/PNG/BMP/TIF/GIF) và Văn bản (TXT/MD/LOG/CSV)!",
                "Tích hợp Windows",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("WindowsContextMenu", "Cập nhật Registry menu chuột phải thất bại", ex);
            MessageBox.Show(this, $"Không thể cập nhật Registry:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
