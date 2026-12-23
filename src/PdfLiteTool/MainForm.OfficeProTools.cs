using System.Drawing.Imaging;
using PdfiumViewer;
using PdfSharp.Drawing;
using ZXing;
using ZXing.Common;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // A. Tạo & Đóng mã QR / Barcode vector sắc nét lên PDF (ZXing.Net)
    // ---------------------------------------------------------------
    private void OpenGenerateQrStampDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chèn mã QR / Barcode.", "Chèn mã QR / Barcode", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Tạo & Đóng mã QR / Barcode lên PDF",
            Width = 620,
            Height = 460,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var leftFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 360,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(14),
        };

        leftFlow.Controls.Add(new Label { Text = "Nội dung mã (Link tra cứu, mã đơn, văn bản...):", AutoSize = true });
        var contentBox = new TextBox
        {
            Width = 326,
            Height = 64,
            Multiline = true,
            Text = $"https://tracuu.example.vn/{Path.GetFileNameWithoutExtension(_filePath)}",
            Margin = new Padding(0, 4, 0, 10),
        };

        leftFlow.Controls.Add(new Label { Text = "Loại mã:", AutoSize = true });
        var formatCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 326, Margin = new Padding(0, 2, 0, 8) };
        formatCombo.Items.AddRange(new object[] { "QR Code (2D)", "Code 128 (Mã vạch 1D)", "Data Matrix (2D)" });
        formatCombo.SelectedIndex = 0;

        leftFlow.Controls.Add(new Label { Text = "Chú thích nhỏ dưới mã (tuỳ chọn):", AutoSize = true });
        var captionBox = new TextBox { Width = 326, Text = "Quét để tra cứu", Margin = new Padding(0, 2, 0, 8) };

        leftFlow.Controls.Add(new Label { Text = "Vị trí & Kích thước:", AutoSize = true });
        var posCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        posCombo.Items.AddRange(new object[] { "Góc trên bên phải", "Góc dưới bên phải", "Góc dưới bên trái", "Góc trên bên trái", "Giữa trang" });
        posCombo.SelectedIndex = 0;

        var sizeNum = new NumericUpDown { Minimum = 40, Maximum = 240, Value = 84, Width = 80 };
        var posRow = new FlowLayoutPanel { Width = 330, Height = 30, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 2, 0, 8) };
        posRow.Controls.Add(posCombo);
        posRow.Controls.Add(new Label { Text = "Cỡ (pt):", AutoSize = true, Margin = new Padding(8, 6, 2, 0) });
        posRow.Controls.Add(sizeNum);

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 326, Margin = new Padding(0, 2, 0, 12) };
        scopeCombo.Items.AddRange(new object[] { $"Chỉ trang hiện tại (Trang {_selectedPage})", "Chỉ trang đầu tiên (Trang 1)", "Tất cả các trang" });
        scopeCombo.SelectedIndex = 0;

        leftFlow.Controls.AddRange(new Control[] { contentBox, formatCombo, captionBox, posRow, scopeCombo });

        var rightPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = UiTheme.SurfaceAlt };
        var previewLbl = new Label { Text = "Xem trước mã:", Dock = DockStyle.Top, Height = 24, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        var previewBox = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
        var errorLbl = new Label { Dock = DockStyle.Bottom, Height = 34, ForeColor = Color.Crimson, TextAlign = ContentAlignment.MiddleCenter };

        var btnPanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80, Height = 30 };
        var applyBtn = new Button { Text = "Chèn & Lưu PDF...", DialogResult = DialogResult.OK, Width = 145, Height = 30 };
        btnPanel.Controls.AddRange(new Control[] { cancelBtn, applyBtn });

        rightPanel.Controls.Add(previewBox);
        rightPanel.Controls.Add(errorLbl);
        rightPanel.Controls.Add(previewLbl);
        rightPanel.Controls.Add(btnPanel);

        BarcodeFormat GetSelectedFormat() => formatCombo.SelectedIndex switch
        {
            1 => BarcodeFormat.CODE_128,
            2 => BarcodeFormat.DATA_MATRIX,
            _ => BarcodeFormat.QR_CODE,
        };

        void UpdatePreview()
        {
            try
            {
                string txt = contentBox.Text.Trim();
                if (string.IsNullOrEmpty(txt))
                {
                    previewBox.Image?.Dispose();
                    previewBox.Image = null;
                    errorLbl.Text = "Nhập nội dung để tạo mã";
                    return;
                }
                var matrix = EncodeBarcodeMatrix(txt, GetSelectedFormat());
                var old = previewBox.Image;
                previewBox.Image = RenderBitMatrixToBitmap(matrix, 220);
                old?.Dispose();
                errorLbl.Text = "";
            }
            catch (Exception ex)
            {
                errorLbl.Text = ex.Message;
            }
        }

        contentBox.TextChanged += (_, _) => UpdatePreview();
        formatCombo.SelectedIndexChanged += (_, _) => UpdatePreview();

        dlg.Controls.Add(rightPanel);
        dlg.Controls.Add(leftFlow);
        dlg.AcceptButton = applyBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);
        UpdatePreview();

        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(contentBox.Text)) return;

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã chèn mã QR / Barcode",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_qr.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var matrix = EncodeBarcodeMatrix(contentBox.Text.Trim(), GetSelectedFormat());
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);

            double sizePt = (double)sizeNum.Value;
            bool is1D = GetSelectedFormat() == BarcodeFormat.CODE_128;
            double drawW = is1D ? Math.Max(sizePt * 1.8, 120) : sizePt;
            double drawH = is1D ? Math.Max(sizePt * 0.55, 38) : sizePt;
            string caption = captionBox.Text.Trim();
            var capFont = new XFont("Segoe UI", 7.5, XFontStyleEx.Regular);

            for (int i = 0; i < doc.PageCount; i++)
            {
                if (scopeCombo.SelectedIndex == 0 && i + 1 != _selectedPage) continue;
                if (scopeCombo.SelectedIndex == 1 && i != 0) continue;

                var page = doc.Pages[i];
                double pw = page.Width.Point;
                double ph = page.Height.Point;
                double margin = 24;

                double x = posCombo.SelectedIndex switch
                {
                    0 or 1 => pw - drawW - margin,
                    2 or 3 => margin,
                    _ => (pw - drawW) / 2,
                };
                double y = posCombo.SelectedIndex switch
                {
                    0 or 3 => margin,
                    1 or 2 => ph - drawH - margin - (string.IsNullOrEmpty(caption) ? 0 : 12),
                    _ => (ph - drawH) / 2,
                };

                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                // Nền trắng nhẹ để đảm bảo đọc tốt trên mọi nền
                gfx.DrawRectangle(XBrushes.White, x - 4, y - 4, drawW + 8, drawH + (string.IsNullOrEmpty(caption) ? 8 : 20));
                DrawBitMatrixVector(gfx, matrix, x, y, drawW, drawH);

                if (!string.IsNullOrEmpty(caption))
                {
                    gfx.DrawString(caption, capFont, XBrushes.Black, new XRect(x - 4, y + drawH + 2, drawW + 8, 12), XStringFormats.TopCenter);
                }
            }

            doc.Save(sfd.FileName);
            AppLogger.Info("QrStamp", $"Đã chèn {GetSelectedFormat()} vào '{sfd.FileName}'");
            MessageBox.Show(this, $"Đã chèn mã và lưu thành:\n{Path.GetFileName(sfd.FileName)}", "Chèn mã QR / Barcode", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(sfd.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("QrStamp", "Chèn mã QR thất bại", ex);
            MessageBox.Show(this, $"Chèn mã thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static BitMatrix EncodeBarcodeMatrix(string content, BarcodeFormat format)
    {
        var writer = new MultiFormatWriter();
        var hints = new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.CHARACTER_SET] = "UTF-8",
            [EncodeHintType.MARGIN] = 1,
        };
        int w = format == BarcodeFormat.CODE_128 ? 220 : 64;
        int h = format == BarcodeFormat.CODE_128 ? 64 : 64;
        return writer.encode(content, format, w, h, hints);
    }

    private static Bitmap RenderBitMatrixToBitmap(BitMatrix matrix, int targetSize)
    {
        int mw = matrix.Width;
        int mh = matrix.Height;
        var bmp = new Bitmap(targetSize, targetSize);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        float cellW = targetSize / (float)mw;
        float cellH = targetSize / (float)mh;
        for (int y = 0; y < mh; y++)
        {
            for (int x = 0; x < mw; x++)
            {
                if (matrix[x, y])
                    g.FillRectangle(Brushes.Black, x * cellW, y * cellH, (float)Math.Ceiling(cellW), (float)Math.Ceiling(cellH));
            }
        }
        return bmp;
    }

    private static void DrawBitMatrixVector(XGraphics gfx, BitMatrix matrix, double x, double y, double width, double height)
    {
        double cw = width / matrix.Width;
        double ch = height / matrix.Height;
        for (int row = 0; row < matrix.Height; row++)
        {
            int col = 0;
            while (col < matrix.Width)
            {
                if (!matrix[col, row]) { col++; continue; }
                int runStart = col;
                while (col < matrix.Width && matrix[col, row]) col++;
                int runLen = col - runStart;
                gfx.DrawRectangle(XBrushes.Black, x + runStart * cw, y + row * ch, runLen * cw + 0.05, ch + 0.05);
            }
        }
    }

    // ---------------------------------------------------------------
    // B. Tách / Gộp tem vận đơn in nhiệt (A4 ↔ A6 / A5)
    // ---------------------------------------------------------------
    private void OpenThermalLabelSplitterDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở tệp PDF chứa tem vận đơn / phiếu giao hàng trước.", "Tách / Gộp tem vận đơn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Tách / Gộp tem vận đơn in nhiệt (A4 ↔ A6 / A5)",
            Width = 460,
            Height = 290,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        layout.Controls.Add(new Label { Text = "Chọn chế độ xử lý tem vận đơn:", Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 8) });

        var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 410, Margin = new Padding(0, 0, 0, 10) };
        modeCombo.Items.AddRange(new object[]
        {
            "Tách A4 → 4 trang A6 (in nhiệt 100×150mm, 2×2 ô)",
            "Tách A4 → 2 trang A5 (chia đôi Trên / Dưới)",
            "Tách A4 → 2 trang A5 (chia đôi Trái / Phải)",
            "Gộp 4 trang A6 → 1 trang A4 (kèm đường cắt mờ)"
        });
        modeCombo.SelectedIndex = 0;

        var skipBlankChk = new CheckBox { Text = "Tự động bỏ qua các ô trắng trống không có nội dung", Checked = true, AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
        var cutLineChk = new CheckBox { Text = "Vẽ đường nét đứt chia ô (khi gộp A6 → A4)", Checked = true, AutoSize = true, Margin = new Padding(0, 0, 0, 14) };

        var btns = new FlowLayoutPanel { Width = 410, Height = 40, FlowDirection = FlowDirection.RightToLeft };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 30 };
        var runBtn = new Button { Text = "Thực hiện & Lưu...", DialogResult = DialogResult.OK, Width = 145, Height = 30 };
        btns.Controls.AddRange(new Control[] { cancelBtn, runBtn });

        layout.Controls.AddRange(new Control[] { modeCombo, skipBlankChk, cutLineChk, btns });
        dlg.Controls.Add(layout);
        dlg.AcceptButton = runBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF tem vận đơn",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_tem.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        int mode = modeCombo.SelectedIndex;
        bool skipBlank = skipBlankChk.Checked;
        bool drawCutLines = cutLineChk.Checked;

        Cursor = Cursors.WaitCursor;
        BeginProgress("Đang xử lý tem vận đơn...", _pageCount);
        try
        {
            using var output = new SharpPdfDocument();
            const float dpi = 240f;

            if (mode == 0 || mode == 1 || mode == 2)
            {
                int cols = mode == 0 ? 2 : (mode == 2 ? 2 : 1);
                int rows = mode == 0 ? 2 : (mode == 1 ? 2 : 1);

                for (int i = 0; i < _pageCount; i++)
                {
                    ReportProgress(i + 1, _pageCount, $"Đang tách trang {i + 1}/{_pageCount}");
                    var sz = _document.PageSizes[i];
                    int wPx = Math.Max(4, (int)Math.Round(sz.Width / 72f * dpi));
                    int hPx = Math.Max(4, (int)Math.Round(sz.Height / 72f * dpi));
                    using var rendered = (Bitmap)_document.Render(i, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);

                    int cellW = rendered.Width / cols;
                    int cellH = rendered.Height / rows;
                    double cellPtW = sz.Width / cols;
                    double cellPtH = sz.Height / rows;

                    for (int r = 0; r < rows; r++)
                    {
                        for (int c = 0; c < cols; c++)
                        {
                            var cropRect = new Rectangle(c * cellW, r * cellH, cellW, cellH);
                            using var tile = rendered.Clone(cropRect, PixelFormat.Format24bppRgb);
                            if (skipBlank && IsBitmapMostlyBlank(tile)) continue;

                            using var ms = new MemoryStream();
                            tile.Save(ms, ImageFormat.Png);
                            ms.Position = 0;

                            var newPage = output.AddPage();
                            newPage.Width = XUnit.FromPoint(cellPtW);
                            newPage.Height = XUnit.FromPoint(cellPtH);
                            using var xImg = XImage.FromStream(ms);
                            using var gfx = XGraphics.FromPdfPage(newPage);
                            gfx.DrawImage(xImg, 0, 0, newPage.Width.Point, newPage.Height.Point);
                        }
                    }
                }
            }
            else
            {
                // Gộp 4 trang A6 -> 1 trang A4 (595 x 842 pt)
                for (int i = 0; i < _pageCount; i += 4)
                {
                    ReportProgress(Math.Min(i + 4, _pageCount), _pageCount, $"Đang gộp nhóm trang {i + 1}");
                    var a4 = output.AddPage();
                    a4.Width = XUnit.FromPoint(595);
                    a4.Height = XUnit.FromPoint(842);
                    using var gfx = XGraphics.FromPdfPage(a4);

                    double halfW = a4.Width.Point / 2;
                    double halfH = a4.Height.Point / 2;

                    for (int k = 0; k < 4 && i + k < _pageCount; k++)
                    {
                        int srcIdx = i + k;
                        var sz = _document.PageSizes[srcIdx];
                        int wPx = Math.Max(4, (int)Math.Round(sz.Width / 72f * dpi));
                        int hPx = Math.Max(4, (int)Math.Round(sz.Height / 72f * dpi));
                        using var tile = (Bitmap)_document.Render(srcIdx, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                        using var ms = new MemoryStream();
                        tile.Save(ms, ImageFormat.Png);
                        ms.Position = 0;

                        int col = k % 2;
                        int row = k / 2;
                        double x = col * halfW + 8;
                        double y = row * halfH + 8;
                        double boxW = halfW - 16;
                        double boxH = halfH - 16;
                        double ratio = Math.Min(boxW / sz.Width, boxH / sz.Height);
                        double dw = sz.Width * ratio;
                        double dh = sz.Height * ratio;
                        using var xImg = XImage.FromStream(ms);
                        gfx.DrawImage(xImg, x + (boxW - dw) / 2, y + (boxH - dh) / 2, dw, dh);
                    }

                    if (drawCutLines)
                    {
                        var dashPen = new XPen(XColor.FromArgb(160, 148, 163, 184), 0.8) { DashStyle = XDashStyle.Dash };
                        gfx.DrawLine(dashPen, halfW, 0, halfW, a4.Height.Point);
                        gfx.DrawLine(dashPen, 0, halfH, a4.Width.Point, halfH);
                    }
                }
            }

            if (output.PageCount == 0)
            {
                MessageBox.Show(this, "Không tìm thấy tem nào có nội dung để xuất.", "Tách / Gộp tem vận đơn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            output.Save(sfd.FileName);
            AppLogger.Info("ThermalLabel", $"Đã xuất {output.PageCount} trang tem -> '{sfd.FileName}'");
            MessageBox.Show(this, $"Đã xuất thành công {output.PageCount} trang tem:\n{Path.GetFileName(sfd.FileName)}", "Tách / Gộp tem vận đơn", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(sfd.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ThermalLabel", "Xử lý tem vận đơn thất bại", ex);
            MessageBox.Show(this, $"Xử lý tem vận đơn thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    private static bool IsBitmapMostlyBlank(Bitmap bmp)
    {
        int nonWhite = 0;
        int totalSampled = 0;
        int stepX = Math.Max(1, bmp.Width / 40);
        int stepY = Math.Max(1, bmp.Height / 40);

        for (int y = stepY; y < bmp.Height - stepY; y += stepY)
        {
            for (int x = stepX; x < bmp.Width - stepX; x += stepX)
            {
                Color c = bmp.GetPixel(x, y);
                totalSampled++;
                if (c.R < 242 || c.G < 242 || c.B < 242) nonWhite++;
            }
        }
        return totalSampled > 0 && (nonWhite / (double)totalSampled) < 0.008;
    }
}
