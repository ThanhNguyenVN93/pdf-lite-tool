using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using SysImageFormat = System.Drawing.Imaging.ImageFormat;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using PdfiumViewer;
using Tesseract;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // Đợt 1.1: PDF → Ảnh (dải trang, ảnh dài, nén ZIP, thang xám)
    // ---------------------------------------------------------------
    private void ExportPdfToImages()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi xuất ra ảnh.", "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Xuất PDF ra ảnh",
            Width = 410,
            Height = 355,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, Margin = new Padding(0, 4, 0, 6) };
        scopeCombo.Items.Add($"Chỉ trang hiện tại (Trang {_selectedPage})");
        scopeCombo.Items.Add($"Tất cả {_pageCount} trang");
        scopeCombo.Items.Add("Tuỳ chọn dải trang (ví dụ: 1-3, 5)");
        scopeCombo.SelectedIndex = 0;

        var rangeBox = new TextBox
        {
            Width = 360,
            PlaceholderText = $"Nhập trang từ 1 đến {_pageCount} (vd: 1-3, 5)",
            Enabled = false,
            Margin = new Padding(0, 0, 0, 10),
        };
        scopeCombo.SelectedIndexChanged += (_, _) => rangeBox.Enabled = scopeCombo.SelectedIndex == 2;

        var formatCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 173 };
        formatCombo.Items.AddRange(new object[] { "PNG (nét)", "JPG (nhẹ)" });
        formatCombo.SelectedIndex = 0;

        var dpiCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 173, Margin = new Padding(14, 0, 0, 0) };
        dpiCombo.Items.AddRange(new object[] { "150 DPI", "200 DPI", "300 DPI" });
        dpiCombo.SelectedIndex = 1;

        var optRow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 4, 0, 10) };
        optRow.Controls.Add(formatCombo);
        optRow.Controls.Add(dpiCombo);

        var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, Margin = new Padding(0, 4, 0, 10) };
        modeCombo.Items.AddRange(new object[]
        {
            "Từng ảnh riêng lẻ (thư mục hoặc 1 tệp)",
            "Ghép thành 1 ảnh dài (cuộn dọc)",
            "Đóng gói tất cả vào 1 tệp .zip",
        });
        modeCombo.SelectedIndex = 0;

        var grayCheck = new CheckBox
        {
            Text = "Chuyển sang thang xám (đen trắng / giảm dung lượng)",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 14),
        };

        layout.Controls.Add(new Label { Text = "Phạm vi trang:", AutoSize = true });
        layout.Controls.Add(scopeCombo);
        layout.Controls.Add(rangeBox);
        layout.Controls.Add(new Label { Text = "Định dạng & độ phân giải:", AutoSize = true });
        layout.Controls.Add(optRow);
        layout.Controls.Add(new Label { Text = "Kiểu xuất:", AutoSize = true });
        layout.Controls.Add(modeCombo);
        layout.Controls.Add(grayCheck);

        var btns = new FlowLayoutPanel { Width = 360, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84 };
        var okBtn = new Button { Text = "Xuất ảnh...", DialogResult = DialogResult.OK, Width = 110 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        List<int> pages;
        if (scopeCombo.SelectedIndex == 0)
        {
            pages = new List<int> { _selectedPage };
        }
        else if (scopeCombo.SelectedIndex == 1)
        {
            pages = Enumerable.Range(1, _pageCount).ToList();
        }
        else
        {
            try
            {
                pages = ParsePageRanges(rangeBox.Text, _pageCount);
            }
            catch (FormatException ex)
            {
                MessageBox.Show(this, ex.Message, "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (pages.Count == 0)
            {
                MessageBox.Show(this, "Dải trang không hợp lệ.", "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        bool isPng = formatCombo.SelectedIndex == 0;
        float dpi = dpiCombo.SelectedIndex switch { 0 => 150f, 2 => 300f, _ => 200f };
        string ext = isPng ? "png" : "jpg";
        SysImageFormat fmt = isPng ? SysImageFormat.Png : SysImageFormat.Jpeg;
        bool grayscale = grayCheck.Checked;
        int outputMode = modeCombo.SelectedIndex; // 0: riêng lẻ, 1: ảnh dài, 2: zip
        string baseName = Path.GetFileNameWithoutExtension(_filePath);

        Cursor = Cursors.WaitCursor;
        BeginProgress($"PDF → Ảnh ({pages.Count} trang)...", pages.Count);
        AppLogger.Info("PdfToImages", $"Bắt đầu xuất {pages.Count} trang từ '{_filePath}' (mode={outputMode}, dpi={dpi}, ext={ext}, gray={grayscale})");
        try
        {
            if (outputMode == 1)
            {
                using var saveDlg = new SaveFileDialog
                {
                    Filter = isPng ? "Ảnh PNG (*.png)|*.png" : "Ảnh JPEG (*.jpg)|*.jpg",
                    FileName = $"{baseName}_anh_dai.{ext}",
                    Title = "Lưu ảnh dài đã ghép",
                };
                if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

                ExportStitchedLongImage(pages, dpi, grayscale, saveDlg.FileName, fmt);
                AppLogger.Info("PdfToImages", $"Đã ghép ảnh dài: '{saveDlg.FileName}'");
                MessageBox.Show(this, $"Đã ghép {pages.Count} trang thành 1 ảnh dài:\n{Path.GetFileName(saveDlg.FileName)}", "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else if (outputMode == 2)
            {
                using var saveDlg = new SaveFileDialog
                {
                    Filter = "Tệp nén ZIP (*.zip)|*.zip",
                    FileName = $"{baseName}_anh.zip",
                    Title = "Lưu bộ ảnh dạng .zip",
                };
                if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

                if (File.Exists(saveDlg.FileName)) File.Delete(saveDlg.FileName);
                using var zip = ZipFile.Open(saveDlg.FileName, ZipArchiveMode.Create);
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    int pageNum = pages[idx];
                    ReportProgress(idx + 1, pages.Count, $"Đang nén trang {pageNum}");
                    using var bmp = RenderPageBitmap(pageNum - 1, dpi, grayscale);
                    using var ms = new MemoryStream();
                    bmp.Save(ms, fmt);
                    var entry = zip.CreateEntry($"{baseName}_trang_{pageNum:D3}.{ext}", System.IO.Compression.CompressionLevel.Optimal);
                    using var entryStream = entry.Open();
                    ms.Position = 0;
                    ms.CopyTo(entryStream);
                }

                AppLogger.Info("PdfToImages", $"Đã đóng gói ZIP: '{saveDlg.FileName}'");
                MessageBox.Show(this, $"Đã đóng gói {pages.Count} ảnh vào \"{Path.GetFileName(saveDlg.FileName)}\".", "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else if (pages.Count == 1)
            {
                int pageNum = pages[0];
                using var saveDlg = new SaveFileDialog
                {
                    Filter = isPng ? "Ảnh PNG (*.png)|*.png" : "Ảnh JPEG (*.jpg)|*.jpg",
                    FileName = $"{baseName}_trang_{pageNum}.{ext}",
                    Title = "Lưu ảnh trang PDF",
                };
                if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

                ReportProgress(1, 1, $"Đang xuất trang {pageNum}");
                using var bmp = RenderPageBitmap(pageNum - 1, dpi, grayscale);
                bmp.Save(saveDlg.FileName, fmt);
                AppLogger.Info("PdfToImages", $"Đã xuất 1 trang: '{saveDlg.FileName}'");
                MessageBox.Show(this, $"Đã xuất trang {pageNum} ra \"{Path.GetFileName(saveDlg.FileName)}\".", "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục lưu các ảnh trang PDF" };
                if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

                for (int idx = 0; idx < pages.Count; idx++)
                {
                    int pageNum = pages[idx];
                    ReportProgress(idx + 1, pages.Count, $"Đang xuất ảnh trang {pageNum}");
                    string outPath = Path.Combine(folderDlg.SelectedPath, $"{baseName}_trang_{pageNum:D3}.{ext}");
                    using var bmp = RenderPageBitmap(pageNum - 1, dpi, grayscale);
                    bmp.Save(outPath, fmt);
                }

                AppLogger.Info("PdfToImages", $"Đã xuất {pages.Count} ảnh vào '{folderDlg.SelectedPath}'");
                MessageBox.Show(this, $"Đã xuất {pages.Count} ảnh vào:\n{folderDlg.SelectedPath}", "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("PdfToImages", "Xuất ảnh thất bại", ex);
            MessageBox.Show(this, $"Xuất ảnh thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    private Bitmap RenderPageBitmap(int pageIndex, float dpi, bool grayscale)
    {
        var sizePts = _document!.PageSizes[pageIndex];
        int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
        int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));
        using var rendered = _document.Render(pageIndex, w, h, dpi, dpi, _rotation, PdfRenderFlags.Annotations);
        var bmp = new Bitmap(rendered);
        if (!grayscale) return bmp;

        using (bmp)
        {
            return ConvertBitmapToGrayscale(bmp);
        }
    }

    private static Bitmap ConvertBitmapToGrayscale(Bitmap source)
    {
        var result = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(result);
        var cm = new ColorMatrix(new[]
        {
            new[] { 0.299f, 0.299f, 0.299f, 0f, 0f },
            new[] { 0.587f, 0.587f, 0.587f, 0f, 0f },
            new[] { 0.114f, 0.114f, 0.114f, 0f, 0f },
            new[] { 0f,     0f,     0f,     1f, 0f },
            new[] { 0f,     0f,     0f,     0f, 1f },
        });
        using var attrs = new ImageAttributes();
        attrs.SetColorMatrix(cm);
        g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attrs);
        return result;
    }

    private void ExportStitchedLongImage(List<int> pages, float dpi, bool grayscale, string outPath, SysImageFormat fmt)
    {
        var bitmaps = new List<Bitmap>(pages.Count);
        try
        {
            foreach (int p in pages)
            {
                bitmaps.Add(RenderPageBitmap(p - 1, dpi, grayscale));
            }

            const int gap = 10;
            int maxW = bitmaps.Max(b => b.Width);
            long rawTotalH = bitmaps.Sum(b => (long)b.Height) + (long)gap * Math.Max(0, bitmaps.Count - 1);

            // GDI+ có giới hạn chiều cao ảnh lớn; thu tỉ lệ an toàn nếu vượt ngưỡng ~26.000px
            double scale = rawTotalH > 26000 ? 26000.0 / rawTotalH : 1.0;
            int canvasW = Math.Max(1, (int)Math.Round(maxW * scale));
            int canvasH = Math.Max(1, (int)Math.Round(rawTotalH * scale));
            int scaledGap = Math.Max(2, (int)Math.Round(gap * scale));

            using var canvas = new Bitmap(canvasW, canvasH, PixelFormat.Format24bppRgb);
            using var g = Graphics.FromImage(canvas);
            g.Clear(Color.FromArgb(236, 240, 245));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            int y = 0;
            foreach (var bmp in bitmaps)
            {
                int drawW = Math.Max(1, (int)Math.Round(bmp.Width * scale));
                int drawH = Math.Max(1, (int)Math.Round(bmp.Height * scale));
                int x = (canvasW - drawW) / 2;
                g.DrawImage(bmp, new Rectangle(x, y, drawW, drawH));
                y += drawH + scaledGap;
            }

            canvas.Save(outPath, fmt);
        }
        finally
        {
            foreach (var b in bitmaps) b.Dispose();
        }
    }

    // ---------------------------------------------------------------
    // Đợt 1.2: PDF → TXT / Markdown (tự động OCR trang scan)
    // ---------------------------------------------------------------
    private void ExportPdfToTxt()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi xuất văn bản.", "PDF → TXT", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Xuất PDF ra văn bản (TXT / Markdown)",
            Width = 410,
            Height = 325,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, Margin = new Padding(0, 4, 0, 6) };
        scopeCombo.Items.Add($"Tất cả {_pageCount} trang");
        scopeCombo.Items.Add($"Chỉ trang hiện tại (Trang {_selectedPage})");
        scopeCombo.Items.Add("Tuỳ chọn dải trang (ví dụ: 1-3, 5)");
        scopeCombo.SelectedIndex = 0;

        var rangeBox = new TextBox
        {
            Width = 360,
            PlaceholderText = $"Nhập trang từ 1 đến {_pageCount} (vd: 1-3, 5)",
            Enabled = false,
            Margin = new Padding(0, 0, 0, 10),
        };
        scopeCombo.SelectedIndexChanged += (_, _) => rangeBox.Enabled = scopeCombo.SelectedIndex == 2;

        var formatCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, Margin = new Padding(0, 4, 0, 10) };
        formatCombo.Items.AddRange(new object[]
        {
            "Văn bản thuần (.txt)",
            "Markdown (.md) — có tiêu đề trang rõ ràng",
        });
        formatCombo.SelectedIndex = 0;

        var ocrCheck = new CheckBox
        {
            Text = "Tự động OCR (Việt + Anh) nếu trang scan không có chữ",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 0, 0, 14),
        };

        layout.Controls.Add(new Label { Text = "Phạm vi trang:", AutoSize = true });
        layout.Controls.Add(scopeCombo);
        layout.Controls.Add(rangeBox);
        layout.Controls.Add(new Label { Text = "Định dạng xuất:", AutoSize = true });
        layout.Controls.Add(formatCombo);
        layout.Controls.Add(ocrCheck);

        var btns = new FlowLayoutPanel { Width = 360, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84 };
        var okBtn = new Button { Text = "Xuất tệp...", DialogResult = DialogResult.OK, Width = 110 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        List<int> pages;
        if (scopeCombo.SelectedIndex == 0)
        {
            pages = Enumerable.Range(1, _pageCount).ToList();
        }
        else if (scopeCombo.SelectedIndex == 1)
        {
            pages = new List<int> { _selectedPage };
        }
        else
        {
            try
            {
                pages = ParsePageRanges(rangeBox.Text, _pageCount);
            }
            catch (FormatException ex)
            {
                MessageBox.Show(this, ex.Message, "PDF → TXT", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (pages.Count == 0)
            {
                MessageBox.Show(this, "Dải trang không hợp lệ.", "PDF → TXT", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        bool isMarkdown = formatCombo.SelectedIndex == 1;
        bool autoOcr = ocrCheck.Checked;
        string tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        string langCode = ResolveOcrLangCode(tessdataPath);

        if (autoOcr && string.IsNullOrEmpty(langCode))
        {
            var ans = MessageBox.Show(
                this,
                "Không tìm thấy dữ liệu OCR (vie.traineddata / eng.traineddata) trong thư mục \"tessdata\".\nBạn có muốn tiếp tục xuất chỉ phần text có sẵn (bỏ qua OCR)?",
                "PDF → TXT",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (ans != DialogResult.Yes) return;
            autoOcr = false;
        }

        string baseName = Path.GetFileNameWithoutExtension(_filePath);
        using var saveDlg = new SaveFileDialog
        {
            Filter = isMarkdown ? "Markdown (*.md)|*.md" : "Tệp văn bản (*.txt)|*.txt",
            Title = isMarkdown ? "Xuất văn bản PDF ra .md" : "Xuất văn bản PDF ra .txt",
            FileName = $"{baseName}.{(isMarkdown ? "md" : "txt")}",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        BeginProgress($"PDF → TXT ({pages.Count} trang)...", pages.Count);
        AppLogger.Info("PdfToTxt", $"Bắt đầu xuất {pages.Count} trang từ '{_filePath}' ra '{saveDlg.FileName}' (md={isMarkdown}, autoOcr={autoOcr}, lang={langCode})");
        TesseractEngine? ocrEngine = null;
        string? tempImg = null;
        int ocrPages = 0;

        try
        {
            var sb = new StringBuilder();
            if (isMarkdown)
            {
                sb.AppendLine($"# {baseName}");
                sb.AppendLine();
            }

            for (int pIdx = 0; pIdx < pages.Count; pIdx++)
            {
                int pageNum = pages[pIdx];
                ReportProgress(pIdx + 1, pages.Count, $"Đang trích chữ trang {pageNum}");
                int idx = pageNum - 1;
                string text = _document.GetPdfText(idx)?.Trim() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(text) && autoOcr)
                {
                    ReportProgress(pIdx + 1, pages.Count, $"Đang OCR trang {pageNum}");
                    ocrEngine ??= new TesseractEngine(tessdataPath, langCode, EngineMode.Default);
                    tempImg ??= Path.Combine(Path.GetTempPath(), $"pdflitetool_txtexport_{Guid.NewGuid():N}.png");

                    using var bmp = RenderPageBitmap(idx, 300f, false);
                    bmp.Save(tempImg, SysImageFormat.Png);
                    PreprocessImageForOcr(tempImg);

                    using var pix = Pix.LoadFromFile(tempImg);
                    using var ocrPage = ocrEngine.Process(pix);
                    text = ocrPage.GetText()?.Trim() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(text)) ocrPages++;
                }

                if (isMarkdown)
                {
                    sb.AppendLine($"## Trang {pageNum}");
                    sb.AppendLine();
                    sb.AppendLine(string.IsNullOrWhiteSpace(text) ? "_(Trang trống)_" : text);
                    sb.AppendLine();
                    sb.AppendLine("---");
                    sb.AppendLine();
                }
                else
                {
                    sb.AppendLine($"=== Trang {pageNum} ===");
                    sb.AppendLine(text);
                    sb.AppendLine();
                }
            }

            File.WriteAllText(saveDlg.FileName, sb.ToString(), Encoding.UTF8);
            AppLogger.Info("PdfToTxt", $"Hoàn tất: {pages.Count} trang (OCR {ocrPages} trang) -> '{saveDlg.FileName}'");

            string summary = ocrPages > 0
                ? $"Đã xuất {pages.Count} trang (trong đó tự động OCR {ocrPages} trang scan) ra:\n{Path.GetFileName(saveDlg.FileName)}"
                : $"Đã xuất văn bản {pages.Count} trang ra:\n{Path.GetFileName(saveDlg.FileName)}";
            MessageBox.Show(this, summary, "PDF → Văn bản", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("PdfToTxt", "Xuất văn bản thất bại", ex);
            MessageBox.Show(this, $"Xuất văn bản thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            ocrEngine?.Dispose();
            EndProgress();
            Cursor = Cursors.Default;
            if (tempImg != null && File.Exists(tempImg))
            {
                try { File.Delete(tempImg); } catch { /* ignore */ }
            }
        }
    }
}
