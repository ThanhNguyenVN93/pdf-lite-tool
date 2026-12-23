using System.Drawing.Imaging;
using System.Text.RegularExpressions;
using PdfiumViewer;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Cv = OpenCvSharp;
using CvMat = OpenCvSharp.Mat;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 3. Chèn Header & Footer chuyên nghiệp ({TenFile}, {Ngay}, {Trang}/{TongTrang})
    // ---------------------------------------------------------------
    private void AddHeaderFooterToDocument()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chèn Header & Footer.", "Header & Footer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Chèn Header & Footer",
            Width = 560,
            Height = 460,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        TextBox? activeBox = null;
        TextBox MakeBox(string placeholder, string defaultText = "")
        {
            var tb = new TextBox
            {
                Width = 164,
                PlaceholderText = placeholder,
                Text = defaultText,
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
            };
            tb.GotFocus += (_, _) => activeBox = tb;
            return tb;
        }

        var root = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        var hintLbl = new Label
        {
            Text = "Nhấn vào thẻ biến bên dưới để chèn nhanh vào ô đang chọn:",
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 0, 0, 6),
        };
        root.Controls.Add(hintLbl);

        var varFlow = new FlowLayoutPanel { Width = 516, Height = 32, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        string[] vars = { "{TenFile}", "{Ngay}", "{Gio}", "{Trang}", "{TongTrang}" };
        foreach (var v in vars)
        {
            var chip = UiTheme.CreateSecondaryButton(v, 88, 26);
            chip.Font = new Font("Segoe UI", 8.25f);
            chip.Margin = new Padding(0, 0, 6, 0);
            chip.Click += (_, _) =>
            {
                var target = activeBox;
                if (target == null) return;
                int pos = target.SelectionStart;
                target.Text = target.Text.Insert(pos, v);
                target.SelectionStart = pos + v.Length;
                target.Focus();
            };
            varFlow.Controls.Add(chip);
        }
        root.Controls.Add(varFlow);

        // Header row
        root.Controls.Add(new Label { Text = "Tiêu đề đầu trang (Header):", AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Margin = new Padding(0, 2, 0, 4) });
        var hdrRow = new FlowLayoutPanel { Width = 516, Height = 30, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        var hdrLeft = MakeBox("Trái (vd: {TenFile})");
        var hdrCenter = MakeBox("Giữa");
        var hdrRight = MakeBox("Phải (vd: {Ngay})");
        hdrLeft.Margin = new Padding(0, 0, 8, 0);
        hdrCenter.Margin = new Padding(0, 0, 8, 0);
        hdrRow.Controls.AddRange(new Control[] { hdrLeft, hdrCenter, hdrRight });
        root.Controls.Add(hdrRow);

        // Footer row
        root.Controls.Add(new Label { Text = "Chân trang (Footer):", AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Margin = new Padding(0, 2, 0, 4) });
        var ftrRow = new FlowLayoutPanel { Width = 516, Height = 30, WrapContents = false, Margin = new Padding(0, 0, 0, 12) };
        var ftrLeft = MakeBox("Trái");
        var ftrCenter = MakeBox("Giữa", "Trang {Trang}/{TongTrang}");
        var ftrRight = MakeBox("Phải");
        ftrLeft.Margin = new Padding(0, 0, 8, 0);
        ftrCenter.Margin = new Padding(0, 0, 8, 0);
        ftrRow.Controls.AddRange(new Control[] { ftrLeft, ftrCenter, ftrRight });
        root.Controls.Add(ftrRow);

        activeBox = hdrLeft;

        // Tùy chọn font, lề, màu, đường kẻ
        var optRow1 = new FlowLayoutPanel { Width = 516, Height = 32, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        optRow1.Controls.Add(new Label { Text = "Cỡ chữ:", AutoSize = true, Padding = new Padding(0, 5, 4, 0) });
        var fontSizeNum = new NumericUpDown { Minimum = 6, Maximum = 24, Value = 9, Width = 56, Margin = new Padding(0, 2, 16, 0) };
        optRow1.Controls.Add(fontSizeNum);

        optRow1.Controls.Add(new Label { Text = "Cách mép (mm):", AutoSize = true, Padding = new Padding(0, 5, 4, 0) });
        var marginMmNum = new NumericUpDown { Minimum = 4, Maximum = 40, Value = 10, Width = 56, Margin = new Padding(0, 2, 16, 0) };
        optRow1.Controls.Add(marginMmNum);

        optRow1.Controls.Add(new Label { Text = "Màu chữ:", AutoSize = true, Padding = new Padding(0, 5, 4, 0) });
        var colorCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        colorCombo.Items.AddRange(new object[] { "Xám đậm", "Đen", "Xanh dương" });
        colorCombo.SelectedIndex = 0;
        optRow1.Controls.Add(colorCombo);
        root.Controls.Add(optRow1);

        var lineCheck = new CheckBox { Text = "Vẽ đường kẻ ngang phân cách Header / Footer", AutoSize = true, Checked = true, Margin = new Padding(0, 2, 0, 6) };
        var skipFirstCheck = new CheckBox { Text = "Bỏ qua trang đầu tiên (Trang bìa)", AutoSize = true, Checked = false, Margin = new Padding(0, 0, 0, 14) };
        root.Controls.Add(lineCheck);
        root.Controls.Add(skipFirstCheck);

        var btns = new FlowLayoutPanel { Width = 516, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 90, 34);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Áp dụng & Lưu...", 146, 34);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        root.Controls.Add(btns);

        dlg.Controls.Add(root);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        bool hasAny = !string.IsNullOrWhiteSpace(hdrLeft.Text) || !string.IsNullOrWhiteSpace(hdrCenter.Text) || !string.IsNullOrWhiteSpace(hdrRight.Text)
                   || !string.IsNullOrWhiteSpace(ftrLeft.Text) || !string.IsNullOrWhiteSpace(ftrCenter.Text) || !string.IsNullOrWhiteSpace(ftrRight.Text);
        if (!hasAny)
        {
            MessageBox.Show(this, "Bạn chưa nhập nội dung nào cho Header hoặc Footer.", "Header & Footer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã chèn Header & Footer",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_header_footer.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            int total = doc.PageCount;
            string fileNameNoExt = Path.GetFileNameWithoutExtension(_filePath);
            string today = DateTime.Now.ToString("dd/MM/yyyy");
            string nowTime = DateTime.Now.ToString("HH:mm");

            double fontSize = (double)fontSizeNum.Value;
            double marginPt = (double)marginMmNum.Value * 72.0 / 25.4;
            XColor textColor = colorCombo.SelectedIndex switch
            {
                1 => XColors.Black,
                2 => XColor.FromArgb(24, 90, 189),
                _ => XColor.FromArgb(80, 80, 80),
            };
            var font = new XFont("Arial", fontSize, XFontStyleEx.Regular);
            var brush = new XSolidBrush(textColor);
            var linePen = new XPen(XColor.FromArgb(190, 190, 190), 0.6);

            string ExpandVars(string template, int pageNum) => template
                .Replace("{TenFile}", fileNameNoExt, StringComparison.OrdinalIgnoreCase)
                .Replace("{Ngay}", today, StringComparison.OrdinalIgnoreCase)
                .Replace("{Gio}", nowTime, StringComparison.OrdinalIgnoreCase)
                .Replace("{Trang}", pageNum.ToString(), StringComparison.OrdinalIgnoreCase)
                .Replace("{TongTrang}", total.ToString(), StringComparison.OrdinalIgnoreCase);

            for (int i = 0; i < total; i++)
            {
                if (skipFirstCheck.Checked && i == 0) continue;
                var page = doc.Pages[i];
                double pw = page.Width.Point;
                double ph = page.Height.Point;
                double sideMargin = Math.Max(18, marginPt);
                int pageNum = i + 1;

                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);

                string hl = ExpandVars(hdrLeft.Text, pageNum);
                string hc = ExpandVars(hdrCenter.Text, pageNum);
                string hr = ExpandVars(hdrRight.Text, pageNum);
                bool hasHeader = !string.IsNullOrWhiteSpace(hl) || !string.IsNullOrWhiteSpace(hc) || !string.IsNullOrWhiteSpace(hr);

                if (hasHeader)
                {
                    var hdrRect = new XRect(sideMargin, marginPt, Math.Max(20, pw - sideMargin * 2), fontSize + 6);
                    if (!string.IsNullOrWhiteSpace(hl)) gfx.DrawString(hl, font, brush, hdrRect, XStringFormats.TopLeft);
                    if (!string.IsNullOrWhiteSpace(hc)) gfx.DrawString(hc, font, brush, hdrRect, XStringFormats.TopCenter);
                    if (!string.IsNullOrWhiteSpace(hr)) gfx.DrawString(hr, font, brush, hdrRect, XStringFormats.TopRight);

                    if (lineCheck.Checked)
                    {
                        double ly = marginPt + fontSize + 5;
                        gfx.DrawLine(linePen, sideMargin, ly, pw - sideMargin, ly);
                    }
                }

                string fl = ExpandVars(ftrLeft.Text, pageNum);
                string fc = ExpandVars(ftrCenter.Text, pageNum);
                string fr = ExpandVars(ftrRight.Text, pageNum);
                bool hasFooter = !string.IsNullOrWhiteSpace(fl) || !string.IsNullOrWhiteSpace(fc) || !string.IsNullOrWhiteSpace(fr);

                if (hasFooter)
                {
                    double fy = Math.Max(10, ph - marginPt - fontSize - 4);
                    var ftrRect = new XRect(sideMargin, fy, Math.Max(20, pw - sideMargin * 2), fontSize + 6);
                    if (!string.IsNullOrWhiteSpace(fl)) gfx.DrawString(fl, font, brush, ftrRect, XStringFormats.BottomLeft);
                    if (!string.IsNullOrWhiteSpace(fc)) gfx.DrawString(fc, font, brush, ftrRect, XStringFormats.BottomCenter);
                    if (!string.IsNullOrWhiteSpace(fr)) gfx.DrawString(fr, font, brush, ftrRect, XStringFormats.BottomRight);

                    if (lineCheck.Checked)
                    {
                        double ly = fy - 2;
                        gfx.DrawLine(linePen, sideMargin, ly, pw - sideMargin, ly);
                    }
                }
            }

            doc.Save(saveDlg.FileName);
            AppLogger.Info("HeaderFooter", $"Đã chèn Header/Footer -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã chèn Header & Footer và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Header & Footer", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("HeaderFooter", "Chèn Header & Footer thất bại", ex);
            MessageBox.Show(this, $"Chèn Header & Footer thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 4. Chèn nhanh PDF / Ảnh tại vị trí đang xem (Insert PDF Here)
    // ---------------------------------------------------------------
    private void InsertFromFileAtPage(int targetPage, bool insertAfter)
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chèn trang.", "Chèn trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var openDlg = new OpenFileDialog
        {
            Title = insertAfter
                ? $"Chọn PDF hoặc Ảnh để chèn SAU Trang {targetPage}"
                : $"Chọn PDF hoặc Ảnh để chèn TRƯỚC Trang {targetPage}",
            Filter = "PDF hoặc Ảnh (*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|Tệp PDF (*.pdf)|*.pdf|Tệp ảnh (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff",
            Multiselect = true,
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK || openDlg.FileNames.Length == 0) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi chèn trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_da_chen.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var baseDoc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var outDoc = new SharpPdfDocument();

            void AppendSelectedFiles()
            {
                foreach (string srcPath in openDlg.FileNames)
                {
                    string ext = Path.GetExtension(srcPath).ToLowerInvariant();
                    if (ext == ".pdf")
                    {
                        using var addDoc = SharpPdfReader.Open(srcPath, SharpPdfOpenMode.Import);
                        for (int k = 0; k < addDoc.PageCount; k++)
                        {
                            outDoc.AddPage(addDoc.Pages[k]);
                        }
                    }
                    else
                    {
                        using var img = XImage.FromFile(srcPath);
                        var imgPage = outDoc.AddPage();
                        imgPage.Size = PageSize.A4;
                        if (img.PixelWidth > img.PixelHeight)
                        {
                            imgPage.Orientation = PageOrientation.Landscape;
                        }
                        double pw = imgPage.Width.Point;
                        double ph = imgPage.Height.Point;
                        double margin = 18;
                        double scale = Math.Min((pw - margin * 2) / img.PointWidth, (ph - margin * 2) / img.PointHeight);
                        double drawW = img.PointWidth * scale;
                        double drawH = img.PointHeight * scale;
                        using var gfx = XGraphics.FromPdfPage(imgPage);
                        gfx.DrawImage(img, (pw - drawW) / 2.0, (ph - drawH) / 2.0, drawW, drawH);
                    }
                }
            }

            for (int i = 0; i < baseDoc.PageCount; i++)
            {
                int pageNum = i + 1;
                if (!insertAfter && pageNum == targetPage)
                {
                    AppendSelectedFiles();
                }
                outDoc.AddPage(baseDoc.Pages[i]);
                if (insertAfter && pageNum == targetPage)
                {
                    AppendSelectedFiles();
                }
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("InsertPdfHere", $"Đã chèn {openDlg.FileNames.Length} tệp {(insertAfter ? "sau" : "trước")} trang {targetPage} -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã chèn trang thành công và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Chèn trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("InsertPdfHere", "Chèn trang thất bại", ex);
            MessageBox.Show(this, $"Chèn trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 5. Chia đôi 1 trang thành 2 trang (Split Half / Poster)
    // ---------------------------------------------------------------
    private void SplitHalfPages()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chia đôi trang.", "Chia đôi trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Chia đôi trang (Split Half)",
            Width = 390,
            Height = 250,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };

        layout.Controls.Add(new Label { Text = "Hướng cắt đôi mỗi trang:", AutoSize = true });
        var dirCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, Margin = new Padding(0, 4, 0, 10) };
        dirCombo.Items.AddRange(new object[]
        {
            "Cắt dọc ở giữa (Trái | Phải) — sách scan 2 trang",
            "Cắt ngang ở giữa (Trên / Dưới)",
        });
        dirCombo.SelectedIndex = 0;
        layout.Controls.Add(dirCombo);

        layout.Controls.Add(new Label { Text = "Phạm vi áp dụng:", AutoSize = true });
        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, Margin = new Padding(0, 4, 0, 12) };
        scopeCombo.Items.AddRange(new object[]
        {
            $"Tất cả {_pageCount} trang",
            "Chỉ các trang khổ ngang (Width > Height)",
            $"Chỉ trang đang xem (Trang {_selectedPage})",
        });
        scopeCombo.SelectedIndex = 0;
        layout.Controls.Add(scopeCombo);

        var btns = new FlowLayoutPanel { Width = 340, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Chia đôi & Lưu...", 136, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi chia đôi trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_chia_doi.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            bool verticalCut = dirCombo.SelectedIndex == 0;
            int scope = scopeCombo.SelectedIndex;

            using var outDoc = new SharpPdfDocument();
            using var form = XPdfForm.FromFile(_filePath);

            for (int i = 0; i < form.PageCount; i++)
            {
                form.PageNumber = i + 1;
                double w = form.PointWidth;
                double h = form.PointHeight;

                bool shouldSplit = scope switch
                {
                    1 => w > h,
                    2 => (i + 1) == _selectedPage,
                    _ => true,
                };

                if (!shouldSplit)
                {
                    var p = outDoc.AddPage();
                    p.Width = XUnit.FromPoint(w);
                    p.Height = XUnit.FromPoint(h);
                    using var gfx = XGraphics.FromPdfPage(p);
                    gfx.DrawImage(form, 0, 0, w, h);
                    continue;
                }

                if (verticalCut)
                {
                    double halfW = w / 2.0;
                    var pLeft = outDoc.AddPage();
                    pLeft.Width = XUnit.FromPoint(halfW);
                    pLeft.Height = XUnit.FromPoint(h);
                    using (var gfx = XGraphics.FromPdfPage(pLeft))
                    {
                        gfx.DrawImage(form, 0, 0, w, h);
                    }

                    var pRight = outDoc.AddPage();
                    pRight.Width = XUnit.FromPoint(halfW);
                    pRight.Height = XUnit.FromPoint(h);
                    using (var gfx = XGraphics.FromPdfPage(pRight))
                    {
                        gfx.DrawImage(form, -halfW, 0, w, h);
                    }
                }
                else
                {
                    double halfH = h / 2.0;
                    var pTop = outDoc.AddPage();
                    pTop.Width = XUnit.FromPoint(w);
                    pTop.Height = XUnit.FromPoint(halfH);
                    using (var gfx = XGraphics.FromPdfPage(pTop))
                    {
                        gfx.DrawImage(form, 0, 0, w, h);
                    }

                    var pBottom = outDoc.AddPage();
                    pBottom.Width = XUnit.FromPoint(w);
                    pBottom.Height = XUnit.FromPoint(halfH);
                    using (var gfx = XGraphics.FromPdfPage(pBottom))
                    {
                        gfx.DrawImage(form, 0, -halfH, w, h);
                    }
                }
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("SplitHalf", $"Đã chia đôi trang -> '{saveDlg.FileName}' ({outDoc.PageCount} trang)");
            MessageBox.Show(this, $"Đã tạo \"{Path.GetFileName(saveDlg.FileName)}\" ({outDoc.PageCount} trang).", "Chia đôi trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SplitHalf", "Chia đôi trang thất bại", ex);
            MessageBox.Show(this, $"Chia đôi trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 6. Tách PDF theo Dung lượng tối đa hoặc theo Mục lục (Bookmarks)
    // ---------------------------------------------------------------
    private void SplitPdfAdvanced()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Cần mở tệp PDF có ít nhất 2 trang để tách.", "Tách nâng cao", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool hasBookmarks = _document.Bookmarks != null && _document.Bookmarks.Count > 0;

        using var dlg = new Form
        {
            Text = "Tách PDF theo Dung lượng / Mục lục",
            Width = 420,
            Height = 260,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };

        var bySizeRadio = new RadioButton
        {
            Text = "Tách theo dung lượng tối đa mỗi tệp (MB):",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 0, 0, 6),
        };
        var sizeRow = new FlowLayoutPanel { Width = 360, Height = 32, WrapContents = false, Margin = new Padding(20, 0, 0, 10) };
        var sizeNum = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 500,
            DecimalPlaces = 1,
            Increment = 1,
            Value = 5,
            Width = 80,
        };
        sizeRow.Controls.Add(sizeNum);
        sizeRow.Controls.Add(new Label { Text = "MB (phù hợp gửi email / cổng dịch vụ công)", AutoSize = true, Padding = new Padding(8, 5, 0, 0), ForeColor = UiTheme.TextMuted });

        var byBookmarkRadio = new RadioButton
        {
            Text = hasBookmarks
                ? $"Tách theo Mục lục / Bookmarks ({_document.Bookmarks!.Count} chương/mục)"
                : "Tách theo Mục lục / Bookmarks (Tệp này không có Bookmark)",
            AutoSize = true,
            Enabled = hasBookmarks,
            Margin = new Padding(0, 0, 0, 16),
        };

        bySizeRadio.CheckedChanged += (_, _) => sizeNum.Enabled = bySizeRadio.Checked;

        layout.Controls.Add(bySizeRadio);
        layout.Controls.Add(sizeRow);
        layout.Controls.Add(byBookmarkRadio);

        var btns = new FlowLayoutPanel { Width = 370, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Chọn thư mục & Tách...", 168, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục lưu các tệp PDF sau khi tách" };
        if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

        if (byBookmarkRadio.Checked && hasBookmarks)
        {
            SplitByBookmarksToFolder(folderDlg.SelectedPath);
        }
        else
        {
            long maxBytes = (long)((double)sizeNum.Value * 1024.0 * 1024.0);
            SplitByMaxSizeToFolder(folderDlg.SelectedPath, maxBytes);
        }
    }

    private void SplitByMaxSizeToFolder(string folderPath, long maxBytes)
    {
        try
        {
            using var src = SharpPdfReader.Open(_filePath!, SharpPdfOpenMode.Import);
            string baseName = Path.GetFileNameWithoutExtension(_filePath!);
            int part = 1;
            int idx = 0;

            while (idx < src.PageCount)
            {
                using var chunk = new SharpPdfDocument();
                int added = 0;
                while (idx < src.PageCount)
                {
                    chunk.AddPage(src.Pages[idx]);
                    using var ms = new MemoryStream();
                    chunk.Save(ms, false);
                    long currentLen = ms.Length;

                    if (added > 0 && currentLen > maxBytes)
                    {
                        // Bỏ trang vừa thêm để giữ dưới ngưỡng (trừ khi 1 trang đơn đã vượt ngưỡng)
                        chunk.Pages.RemoveAt(chunk.PageCount - 1);
                        break;
                    }
                    idx++;
                    added++;
                }

                string outPath = Path.Combine(folderPath, $"{baseName}_phan_{part:D2}.pdf");
                chunk.Save(outPath);
                part++;
            }

            AppLogger.Info("SplitBySize", $"Đã tách {part - 1} tệp (ngưỡng {maxBytes / (1024.0 * 1024.0):F1} MB) -> '{folderPath}'");
            MessageBox.Show(this, $"Đã tách thành {part - 1} tệp PDF trong:\n{folderPath}", "Tách theo dung lượng", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SplitBySize", "Tách theo dung lượng thất bại", ex);
            MessageBox.Show(this, $"Tách theo dung lượng thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SplitByBookmarksToFolder(string folderPath)
    {
        try
        {
            var chapters = new List<(string Title, int StartPageIdx)>();
            foreach (PdfBookmark bm in _document!.Bookmarks!)
            {
                int p = Math.Clamp(bm.PageIndex, 0, _pageCount - 1);
                chapters.Add((bm.Title ?? "Chuong", p));
            }
            chapters = chapters
                .OrderBy(c => c.StartPageIdx)
                .GroupBy(c => c.StartPageIdx)
                .Select(g => g.First())
                .ToList();

            if (chapters.Count == 0)
            {
                MessageBox.Show(this, "Không tìm thấy mục lục hợp lệ để tách.", "Tách theo mục lục", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using var src = SharpPdfReader.Open(_filePath!, SharpPdfOpenMode.Import);
            int created = 0;

            for (int c = 0; c < chapters.Count; c++)
            {
                int start = chapters[c].StartPageIdx;
                int end = (c + 1 < chapters.Count) ? chapters[c + 1].StartPageIdx - 1 : src.PageCount - 1;
                if (end < start) continue;

                using var outDoc = new SharpPdfDocument();
                for (int p = start; p <= end; p++)
                {
                    outDoc.AddPage(src.Pages[p]);
                }

                string safeTitle = Regex.Replace(chapters[c].Title.Trim(), @"[\\/:*?""<>|]", "_");
                if (string.IsNullOrWhiteSpace(safeTitle)) safeTitle = $"Chuong_{c + 1:D2}";
                if (safeTitle.Length > 60) safeTitle = safeTitle[..60].Trim();

                string outPath = Path.Combine(folderPath, $"{c + 1:D2}_{safeTitle}.pdf");
                outDoc.Save(outPath);
                created++;
            }

            AppLogger.Info("SplitByBookmark", $"Đã tách {created} tệp theo mục lục -> '{folderPath}'");
            MessageBox.Show(this, $"Đã tách thành {created} tệp PDF theo mục lục trong:\n{folderPath}", "Tách theo mục lục", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SplitByBookmark", "Tách theo mục lục thất bại", ex);
            MessageBox.Show(this, $"Tách theo mục lục thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 8. Cân bằng kích thước & Căn lề đồng bộ (Uniform Margins + Gutter Margin)
    // ---------------------------------------------------------------
    private void NormalizeWithUniformMargins()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi căn lề.", "Căn lề đồng bộ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Cân bằng kích thước & Căn lề đồng bộ",
            Width = 420,
            Height = 330,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };

        layout.Controls.Add(new Label { Text = "Khổ giấy đích:", AutoSize = true });
        var sizeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 370, Margin = new Padding(0, 4, 0, 10) };
        sizeCombo.Items.AddRange(new object[]
        {
            "A4 (210 × 297 mm)",
            "A3 (297 × 420 mm)",
            "Letter (215.9 × 279.4 mm)",
            "Giữ kích thước gốc từng trang",
        });
        sizeCombo.SelectedIndex = 0;
        layout.Controls.Add(sizeCombo);

        layout.Controls.Add(new Label { Text = "Lề đồng bộ (mm) — Trên / Dưới / Trái / Phải:", AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        var marginRow = new FlowLayoutPanel { Width = 370, Height = 32, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        NumericUpDown MakeMmNum(decimal val) => new() { Minimum = 0, Maximum = 80, Value = val, Width = 72, Margin = new Padding(0, 0, 10, 0) };
        var topNum = MakeMmNum(12);
        var botNum = MakeMmNum(12);
        var leftNum = MakeMmNum(15);
        var rightNum = MakeMmNum(12);
        marginRow.Controls.AddRange(new Control[] { topNum, botNum, leftNum, rightNum });
        layout.Controls.Add(marginRow);

        layout.Controls.Add(new Label { Text = "Bù lề đóng gáy (Gutter Margin, mm):", AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        var gutterRow = new FlowLayoutPanel { Width = 370, Height = 32, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        var gutterNum = new NumericUpDown { Minimum = 0, Maximum = 40, Value = 8, Width = 72, Margin = new Padding(0, 0, 12, 0) };
        var mirrorCheck = new CheckBox { Text = "Đối xứng trang chẵn/lẻ (in 2 mặt)", AutoSize = true, Checked = true, Padding = new Padding(0, 3, 0, 0) };
        gutterRow.Controls.Add(gutterNum);
        gutterRow.Controls.Add(mirrorCheck);
        layout.Controls.Add(gutterRow);

        var btns = new FlowLayoutPanel { Width = 370, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Áp dụng & Lưu...", 144, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã căn lề đồng bộ",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_can_le.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            const double mmToPt = 72.0 / 25.4;
            double mTop = (double)topNum.Value * mmToPt;
            double mBot = (double)botNum.Value * mmToPt;
            double mLeft = (double)leftNum.Value * mmToPt;
            double mRight = (double)rightNum.Value * mmToPt;
            double gutter = (double)gutterNum.Value * mmToPt;
            bool mirror = mirrorCheck.Checked;
            int sizeIdx = sizeCombo.SelectedIndex;

            using var outDoc = new SharpPdfDocument();
            using var form = XPdfForm.FromFile(_filePath);

            for (int i = 0; i < form.PageCount; i++)
            {
                form.PageNumber = i + 1;
                var page = outDoc.AddPage();

                if (sizeIdx == 3)
                {
                    page.Width = XUnit.FromPoint(form.PointWidth);
                    page.Height = XUnit.FromPoint(form.PointHeight);
                }
                else
                {
                    page.Size = sizeIdx switch
                    {
                        1 => PageSize.A3,
                        2 => PageSize.Letter,
                        _ => PageSize.A4,
                    };
                    if (form.PixelWidth > form.PixelHeight)
                    {
                        page.Orientation = PageOrientation.Landscape;
                    }
                }

                double pw = page.Width.Point;
                double ph = page.Height.Point;

                bool isOddPage = (i + 1) % 2 == 1;
                double extraLeft = (!mirror || isOddPage) ? gutter : 0;
                double extraRight = (mirror && !isOddPage) ? gutter : 0;

                double boxX = mLeft + extraLeft;
                double boxY = mTop;
                double boxW = Math.Max(20, pw - boxX - mRight - extraRight);
                double boxH = Math.Max(20, ph - mTop - mBot);

                double scale = Math.Min(boxW / form.PointWidth, boxH / form.PointHeight);
                double drawW = form.PointWidth * scale;
                double drawH = form.PointHeight * scale;
                double dx = boxX + (boxW - drawW) / 2.0;
                double dy = boxY + (boxH - drawH) / 2.0;

                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawImage(form, dx, dy, drawW, drawH);
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("UniformMargins", $"Đã căn lề đồng bộ {_pageCount} trang -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã căn lề đồng bộ {_pageCount} trang và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Căn lề đồng bộ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("UniformMargins", "Căn lề đồng bộ thất bại", ex);
            MessageBox.Show(this, $"Căn lề đồng bộ thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 9. Cắt xén tự động viền trắng (Auto-Crop Whitespace)
    // ---------------------------------------------------------------
    private void AutoCropWhitespace()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi cắt viền trắng.", "Cắt viền tự động", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? padStr = PromptInput("Cắt viền trắng tự động", "Nhập khoảng lề an toàn giữ lại quanh nội dung (mm):", "5");
        if (string.IsNullOrWhiteSpace(padStr)) return;
        if (!double.TryParse(padStr.Trim(), out double padMm) || padMm < 0 || padMm > 50)
        {
            MessageBox.Show(this, "Giá trị lề không hợp lệ (0–50 mm).", "Cắt viền tự động", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã cắt viền trắng tự động",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_autocrop.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            double padPt = padMm * 72.0 / 25.4;
            int croppedCount = 0;

            for (int i = 0; i < doc.PageCount; i++)
            {
                var sizePts = _document.PageSizes[i];
                int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72.0 * 96.0), 120, 1200);
                int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72.0 * 96.0), 120, 1600);

                using var bmp = (Bitmap)_document.Render(i, wPx, hPx, 96, 96, false);
                var bounds = DetectContentBounds(bmp);
                if (bounds == null) continue;

                var rect = bounds.Value;
                var page = doc.Pages[i];
                double pw = page.Width.Point;
                double ph = page.Height.Point;

                double leftPt = Math.Max(0, rect.Left / (double)bmp.Width * pw - padPt);
                double rightPt = Math.Min(pw, rect.Right / (double)bmp.Width * pw + padPt);
                // Bitmap Y=0 ở trên, PDF Y=0 ở dưới
                double topFromTopPt = Math.Max(0, rect.Top / (double)bmp.Height * ph - padPt);
                double botFromTopPt = Math.Min(ph, rect.Bottom / (double)bmp.Height * ph + padPt);
                double pdfBottom = Math.Max(0, ph - botFromTopPt);
                double pdfTop = Math.Min(ph, ph - topFromTopPt);

                if (rightPt - leftPt > 20 && pdfTop - pdfBottom > 20)
                {
                    var cropBox = new PdfSharp.Pdf.PdfRectangle(new XPoint(leftPt, pdfBottom), new XPoint(rightPt, pdfTop));
                    page.CropBox = cropBox;
                    page.MediaBox = cropBox;
                    croppedCount++;
                }
            }

            doc.Save(saveDlg.FileName);
            AppLogger.Info("AutoCrop", $"Đã cắt viền trắng {croppedCount}/{doc.PageCount} trang -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã cắt viền trắng tự động {croppedCount} trang và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Cắt viền tự động", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("AutoCrop", "Cắt viền trắng tự động thất bại", ex);
            MessageBox.Show(this, $"Cắt viền tự động thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static Rectangle? DetectContentBounds(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            int w = bmp.Width;
            int h = bmp.Height;
            var buf = new byte[stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);

            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int y = 0; y < h; y++)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < w; x++)
                {
                    int idx = rowOffset + x * 4;
                    byte b = buf[idx];
                    byte g = buf[idx + 1];
                    byte r = buf[idx + 2];
                    if (r < 245 || g < 245 || b < 245)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (maxX < minX || maxY < minY) return null;
            return Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    // ---------------------------------------------------------------
    // 10. Trình tạo & chỉnh sửa Mục lục PDF (Bookmark Editor)
    // ---------------------------------------------------------------
    private void OpenBookmarkEditor()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chỉnh sửa Mục lục.", "Mục lục PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var items = new List<(string Title, int Page)>();
        if (_document.Bookmarks != null)
        {
            foreach (PdfBookmark bm in _document.Bookmarks)
            {
                items.Add((bm.Title ?? "Mục", Math.Clamp(bm.PageIndex + 1, 1, _pageCount)));
            }
        }

        using var dlg = new Form
        {
            Text = "Tạo & Chỉnh sửa Mục lục PDF (Bookmarks)",
            Width = 520,
            Height = 440,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var listBox = new ListBox
        {
            Left = 16,
            Top = 16,
            Width = 472,
            Height = 230,
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = UiTheme.TextPrimary,
            Font = new Font("Segoe UI", 9.5f),
        };

        void RefreshList(int selectIdx = -1)
        {
            listBox.Items.Clear();
            foreach (var it in items)
            {
                listBox.Items.Add($"[Trang {it.Page}]  {it.Title}");
            }
            if (selectIdx >= 0 && selectIdx < listBox.Items.Count)
            {
                listBox.SelectedIndex = selectIdx;
            }
        }
        RefreshList();

        var titleBox = new TextBox
        {
            Left = 16,
            Top = 260,
            Width = 280,
            PlaceholderText = "Tên chương / mục (vd: Chương 1: Giới thiệu)",
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = UiTheme.TextPrimary,
        };
        var pageNum = new NumericUpDown
        {
            Left = 304,
            Top = 260,
            Width = 74,
            Minimum = 1,
            Maximum = _pageCount,
            Value = _selectedPage,
        };
        var addBtn = UiTheme.CreatePrimaryButton("+ Thêm", 102, 26);
        addBtn.Left = 386;
        addBtn.Top = 259;
        addBtn.Click += (_, _) =>
        {
            string t = titleBox.Text.Trim();
            if (string.IsNullOrEmpty(t)) return;
            items.Add((t, (int)pageNum.Value));
            titleBox.Clear();
            RefreshList(items.Count - 1);
        };

        var updateBtn = UiTheme.CreateSecondaryButton("Cập nhật mục chọn", 138, 28);
        updateBtn.Left = 16;
        updateBtn.Top = 298;
        updateBtn.Click += (_, _) =>
        {
            int idx = listBox.SelectedIndex;
            if (idx < 0 || idx >= items.Count) return;
            string t = titleBox.Text.Trim();
            if (string.IsNullOrEmpty(t)) t = items[idx].Title;
            items[idx] = (t, (int)pageNum.Value);
            RefreshList(idx);
        };

        var delBtn = UiTheme.CreateSecondaryButton("Xoá mục", 92, 28);
        delBtn.Left = 162;
        delBtn.Top = 298;
        delBtn.Click += (_, _) =>
        {
            int idx = listBox.SelectedIndex;
            if (idx < 0 || idx >= items.Count) return;
            items.RemoveAt(idx);
            RefreshList(Math.Min(idx, items.Count - 1));
        };

        var sortBtn = UiTheme.CreateSecondaryButton("Sắp xếp theo trang", 142, 28);
        sortBtn.Left = 262;
        sortBtn.Top = 298;
        sortBtn.Click += (_, _) =>
        {
            items = items.OrderBy(x => x.Page).ToList();
            RefreshList();
        };

        listBox.SelectedIndexChanged += (_, _) =>
        {
            int idx = listBox.SelectedIndex;
            if (idx >= 0 && idx < items.Count)
            {
                titleBox.Text = items[idx].Title;
                pageNum.Value = Math.Clamp(items[idx].Page, 1, _pageCount);
            }
        };

        var saveBtn = UiTheme.CreatePrimaryButton("Lưu Mục lục vào PDF...", 172, 34);
        saveBtn.Left = 222;
        saveBtn.Top = 352;
        saveBtn.DialogResult = DialogResult.OK;

        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 86, 34);
        cancelBtn.Left = 402;
        cancelBtn.Top = 352;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { listBox, titleBox, pageNum, addBtn, updateBtn, delBtn, sortBtn, saveBtn, cancelBtn });
        dlg.AcceptButton = saveBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF với Mục lục mới",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_mucluc.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            doc.Outlines.Clear();
            foreach (var it in items)
            {
                int pageIdx = Math.Clamp(it.Page - 1, 0, doc.PageCount - 1);
                doc.Outlines.Add(it.Title, doc.Pages[pageIdx], true);
            }
            doc.Save(saveDlg.FileName);
            AppLogger.Info("BookmarkEditor", $"Đã lưu {items.Count} mục lục -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã lưu {items.Count} mục lục vào \"{Path.GetFileName(saveDlg.FileName)}\".", "Mục lục PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("BookmarkEditor", "Lưu Mục lục thất bại", ex);
            MessageBox.Show(this, $"Lưu Mục lục thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 11. Xử lý hàng loạt nhiều tệp PDF (Batch Processing)
    // ---------------------------------------------------------------
    private void OpenBatchProcessor()
    {
        using var openDlg = new OpenFileDialog
        {
            Title = "Chọn nhiều tệp PDF để xử lý hàng loạt",
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Multiselect = true,
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK || openDlg.FileNames.Length == 0) return;

        using var dlg = new Form
        {
            Text = $"Xử lý hàng loạt ({openDlg.FileNames.Length} tệp PDF)",
            Width = 430,
            Height = 250,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };
        layout.Controls.Add(new Label { Text = $"Đã chọn {openDlg.FileNames.Length} tệp PDF. Chọn thao tác áp dụng:", AutoSize = true, Margin = new Padding(0, 0, 0, 8) });

        var actionCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380, Margin = new Padding(0, 0, 0, 10) };
        actionCombo.Items.AddRange(new object[]
        {
            "Chuẩn hoá khổ A4 + Căn lề đều (12 mm)",
            "Đánh số trang + Footer ({TenFile} — Trang {Trang}/{TongTrang})",
        });
        actionCombo.SelectedIndex = 0;
        layout.Controls.Add(actionCombo);

        var btns = new FlowLayoutPanel { Width = 380, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = new Padding(0, 16, 0, 0) };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Chọn thư mục xuất & Chạy", 196, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục lưu các tệp PDF sau khi xử lý hàng loạt" };
        if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

        int success = 0;
        int failed = 0;
        int mode = actionCombo.SelectedIndex;
        string today = DateTime.Now.ToString("dd/MM/yyyy");

        foreach (string srcPath in openDlg.FileNames)
        {
            try
            {
                string nameNoExt = Path.GetFileNameWithoutExtension(srcPath);
                string outPath = Path.Combine(folderDlg.SelectedPath, $"{nameNoExt}_batch.pdf");

                if (mode == 0)
                {
                    using var outDoc = new SharpPdfDocument();
                    using var form = XPdfForm.FromFile(srcPath);
                    const double marginPt = 12.0 * 72.0 / 25.4;
                    for (int i = 0; i < form.PageCount; i++)
                    {
                        form.PageNumber = i + 1;
                        var p = outDoc.AddPage();
                        p.Size = PageSize.A4;
                        if (form.PixelWidth > form.PixelHeight) p.Orientation = PageOrientation.Landscape;
                        double pw = p.Width.Point;
                        double ph = p.Height.Point;
                        double boxW = Math.Max(20, pw - marginPt * 2);
                        double boxH = Math.Max(20, ph - marginPt * 2);
                        double scale = Math.Min(boxW / form.PointWidth, boxH / form.PointHeight);
                        double drawW = form.PointWidth * scale;
                        double drawH = form.PointHeight * scale;
                        using var gfx = XGraphics.FromPdfPage(p);
                        gfx.DrawImage(form, marginPt + (boxW - drawW) / 2.0, marginPt + (boxH - drawH) / 2.0, drawW, drawH);
                    }
                    outDoc.Save(outPath);
                }
                else
                {
                    using var doc = SharpPdfReader.Open(srcPath, SharpPdfOpenMode.Modify);
                    var font = new XFont("Arial", 9, XFontStyleEx.Regular);
                    var brush = new XSolidBrush(XColor.FromArgb(80, 80, 80));
                    int total = doc.PageCount;
                    for (int i = 0; i < total; i++)
                    {
                        var page = doc.Pages[i];
                        double pw = page.Width.Point;
                        double ph = page.Height.Point;
                        using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                        var rect = new XRect(24, ph - 26, Math.Max(20, pw - 48), 16);
                        gfx.DrawString($"{nameNoExt}  •  {today}", font, brush, rect, XStringFormats.BottomLeft);
                        gfx.DrawString($"Trang {i + 1}/{total}", font, brush, rect, XStringFormats.BottomRight);
                    }
                    doc.Save(outPath);
                }
                success++;
            }
            catch (Exception ex)
            {
                failed++;
                AppLogger.Warn("BatchProcess", $"Lỗi xử lý '{srcPath}': {ex.Message}");
            }
        }

        AppLogger.Info("BatchProcess", $"Hoàn tất xử lý hàng loạt: {success} thành công, {failed} lỗi -> '{folderDlg.SelectedPath}'");
        MessageBox.Show(
            this,
            $"Đã xử lý xong {success}/{openDlg.FileNames.Length} tệp PDF (lỗi: {failed}).\nThư mục xuất:\n{folderDlg.SelectedPath}",
            "Xử lý hàng loạt",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    // ---------------------------------------------------------------
    // 12. Ghép xen kẽ 2 tệp PDF mặt trước / mặt sau (Interleave Duplex Scan)
    // ---------------------------------------------------------------
    private void InterleaveTwoPdfs()
    {
        using var frontDlg = new OpenFileDialog
        {
            Title = "Bước 1/2: Chọn tệp PDF các trang MẶT TRƯỚC (1, 3, 5...)",
            Filter = "Tệp PDF (*.pdf)|*.pdf",
        };
        if (frontDlg.ShowDialog(this) != DialogResult.OK) return;

        using var backDlg = new OpenFileDialog
        {
            Title = "Bước 2/2: Chọn tệp PDF các trang MẶT SAU (2, 4, 6...)",
            Filter = "Tệp PDF (*.pdf)|*.pdf",
        };
        if (backDlg.ShowDialog(this) != DialogResult.OK) return;

        var revRes = MessageBox.Show(
            this,
            "Các trang trong tệp MẶT SAU có đang bị ngược thứ tự không?\n\n" +
            "• Chọn YES nếu bạn lật cả xấp giấy khi scan mặt sau (phổ biến nhất).\n" +
            "• Chọn NO nếu tệp mặt sau đã đúng thứ tự từ đầu đến cuối.",
            "Ghép xen kẽ 2 mặt",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);
        if (revRes == DialogResult.Cancel) return;
        bool reverseBack = revRes == DialogResult.Yes;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã ghép xen kẽ",
            FileName = $"{Path.GetFileNameWithoutExtension(frontDlg.FileName)}_ghep_2mat.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var frontDoc = SharpPdfReader.Open(frontDlg.FileName, SharpPdfOpenMode.Import);
            using var backDoc = SharpPdfReader.Open(backDlg.FileName, SharpPdfOpenMode.Import);
            using var outDoc = new SharpPdfDocument();

            int maxCount = Math.Max(frontDoc.PageCount, backDoc.PageCount);
            for (int i = 0; i < maxCount; i++)
            {
                if (i < frontDoc.PageCount)
                {
                    outDoc.AddPage(frontDoc.Pages[i]);
                }
                if (i < backDoc.PageCount)
                {
                    int backIdx = reverseBack ? (backDoc.PageCount - 1 - i) : i;
                    outDoc.AddPage(backDoc.Pages[backIdx]);
                }
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("Interleave", $"Đã ghép xen kẽ ({frontDoc.PageCount} + {backDoc.PageCount} trang, reverseBack={reverseBack}) -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã ghép xen kẽ thành công ({outDoc.PageCount} trang) -> \"{Path.GetFileName(saveDlg.FileName)}\".", "Ghép xen kẽ 2 mặt", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Interleave", "Ghép xen kẽ thất bại", ex);
            MessageBox.Show(this, $"Ghép xen kẽ thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 13. Đảo ngược thứ tự trang (Reverse Pages)
    // ---------------------------------------------------------------
    private void ReverseAllPages()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Cần mở tệp PDF có ít nhất 2 trang để đảo ngược thứ tự.", "Đảo ngược trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã đảo ngược thứ tự trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_dao_nguoc.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var outDoc = new SharpPdfDocument();
            for (int i = src.PageCount - 1; i >= 0; i--)
            {
                outDoc.AddPage(src.Pages[i]);
            }
            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("ReversePages", $"Đã đảo ngược {src.PageCount} trang -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã đảo ngược {_pageCount} trang và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Đảo ngược trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ReversePages", "Đảo ngược trang thất bại", ex);
            MessageBox.Show(this, $"Đảo ngược trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 14. Nhân bản trang đang xem (Duplicate Page — in tem/phiếu N-up)
    // ---------------------------------------------------------------
    private void DuplicateCurrentPage()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi nhân bản trang.", "Nhân bản trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? input = PromptInput($"Nhân bản Trang {_selectedPage}", "Nhập số bản muốn tạo (2 – 100):", "4");
        if (string.IsNullOrWhiteSpace(input)) return;
        if (!int.TryParse(input.Trim(), out int copies) || copies < 2 || copies > 100)
        {
            MessageBox.Show(this, "Số bản không hợp lệ (2 – 100).", "Nhân bản trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var modeRes = MessageBox.Show(
            this,
            $"Bạn muốn tạo tệp mới CHỈ gồm {copies} bản của Trang {_selectedPage} (tiện cho in N-up nhiều tem/phiếu)?\n\n" +
            "• Chọn YES: Tạo tệp mới chỉ gồm các bản sao của trang này.\n" +
            "• Chọn NO: Chèn thêm các bản sao ngay sau trang này trong tài liệu gốc.",
            "Nhân bản trang",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);
        if (modeRes == DialogResult.Cancel) return;
        bool onlyCopies = modeRes == DialogResult.Yes;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi nhân bản trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_nhan_ban_t{_selectedPage}.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var outDoc = new SharpPdfDocument();

            if (onlyCopies)
            {
                for (int k = 0; k < copies; k++) outDoc.AddPage(src.Pages[_selectedPage - 1]);
            }
            else
            {
                for (int i = 0; i < src.PageCount; i++)
                {
                    outDoc.AddPage(src.Pages[i]);
                    if (i + 1 == _selectedPage)
                    {
                        for (int k = 1; k < copies; k++) outDoc.AddPage(src.Pages[i]);
                    }
                }
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("DuplicatePage", $"Đã nhân bản trang {_selectedPage} x{copies} -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã tạo \"{Path.GetFileName(saveDlg.FileName)}\" ({outDoc.PageCount} trang).", "Nhân bản trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("DuplicatePage", "Nhân bản trang thất bại", ex);
            MessageBox.Show(this, $"Nhân bản trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 15. Chèn trang trắng tự động cho in 2 mặt (Duplex Blank Pages)
    // ---------------------------------------------------------------
    private void InsertBlankPagesForDuplex()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chèn trang trắng.", "Trang trắng 2 mặt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool hasBookmarks = _document.Bookmarks != null && _document.Bookmarks.Count > 0;
        var choice = MessageBox.Show(
            this,
            "Chọn chế độ chèn trang trắng cho in 2 mặt:\n\n" +
            "• Chọn YES: Chèn 1 trang trắng sau MỖI trang (để chừa mặt sau ghi chú).\n" +
            (hasBookmarks
                ? "• Chọn NO: Tự động chèn trang trắng vào cuối các chương có số trang lẻ (theo Bookmark) để chương mới luôn nằm ở mặt phải."
                : "• (Tệp chưa có Bookmark nên chế độ NO không khả dụng)"),
            "Trang trắng cho in 2 mặt",
            hasBookmarks ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.OKCancel,
            MessageBoxIcon.Question);

        if (choice == DialogResult.Cancel) return;
        bool everyPage = choice == DialogResult.Yes || choice == DialogResult.OK;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã chèn trang trắng 2 mặt",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_duplex_blanks.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var outDoc = new SharpPdfDocument();

            if (everyPage)
            {
                for (int i = 0; i < src.PageCount; i++)
                {
                    var p = outDoc.AddPage(src.Pages[i]);
                    var blank = outDoc.AddPage();
                    blank.Width = p.Width;
                    blank.Height = p.Height;
                }
            }
            else
            {
                var chapterStarts = _document.Bookmarks!
                    .Cast<PdfBookmark>()
                    .Select(b => Math.Clamp(b.PageIndex, 0, src.PageCount - 1))
                    .Distinct()
                    .OrderBy(x => x)
                    .ToList();

                var chapterEndNeedsBlank = new HashSet<int>();
                for (int c = 0; c < chapterStarts.Count; c++)
                {
                    int start = chapterStarts[c];
                    int end = (c + 1 < chapterStarts.Count) ? chapterStarts[c + 1] - 1 : src.PageCount - 1;
                    int len = end - start + 1;
                    if (len > 0 && len % 2 == 1)
                    {
                        chapterEndNeedsBlank.Add(end);
                    }
                }

                for (int i = 0; i < src.PageCount; i++)
                {
                    var p = outDoc.AddPage(src.Pages[i]);
                    if (chapterEndNeedsBlank.Contains(i))
                    {
                        var blank = outDoc.AddPage();
                        blank.Width = p.Width;
                        blank.Height = p.Height;
                    }
                }
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("DuplexBlanks", $"Đã chèn trang trắng 2 mặt ({outDoc.PageCount} trang) -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã lưu \"{Path.GetFileName(saveDlg.FileName)}\" ({outDoc.PageCount} trang).", "Trang trắng 2 mặt", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("DuplexBlanks", "Chèn trang trắng 2 mặt thất bại", ex);
            MessageBox.Show(this, $"Thao tác thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 16. Xoay trang thông minh (Smart Auto-Rotate)
    // ---------------------------------------------------------------
    private void SmartAutoRotatePages()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi xoay trang.", "Xoay thông minh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Xoay trang thông minh",
            Width = 390,
            Height = 200,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };
        layout.Controls.Add(new Label { Text = "Chọn quy tắc xoay tự động:", AutoSize = true });
        var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, Margin = new Padding(0, 6, 0, 14) };
        modeCombo.Items.AddRange(new object[]
        {
            "Xoay tất cả trang Ngang → Dọc (90°)",
            "Xoay tất cả trang Dọc → Ngang (90°)",
            "Xoay 180° các trang chẵn (2, 4, 6...)",
            "Xoay 180° các trang lẻ (1, 3, 5...)",
        });
        modeCombo.SelectedIndex = 0;
        layout.Controls.Add(modeCombo);

        var btns = new FlowLayoutPanel { Width = 340, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Xoay & Lưu...", 130, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi xoay trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_da_xoay.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            int mode = modeCombo.SelectedIndex;
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            int rotated = 0;

            for (int i = 0; i < doc.PageCount; i++)
            {
                var p = doc.Pages[i];
                bool isLandscape = p.Width.Point > p.Height.Point;
                bool isOdd = (i + 1) % 2 == 1;
                int delta = 0;

                if (mode == 0 && isLandscape) delta = 90;
                else if (mode == 1 && !isLandscape) delta = 90;
                else if (mode == 2 && !isOdd) delta = 180;
                else if (mode == 3 && isOdd) delta = 180;

                if (delta != 0)
                {
                    p.Rotate = (p.Rotate + delta) % 360;
                    rotated++;
                }
            }

            doc.Save(saveDlg.FileName);
            AppLogger.Info("SmartRotate", $"Đã xoay {rotated}/{doc.PageCount} trang (mode={mode}) -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã xoay {rotated} trang và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Xoay thông minh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SmartRotate", "Xoay trang thất bại", ex);
            MessageBox.Show(this, $"Xoay trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 17. Tách riêng trang theo Hướng giấy (Dọc / Ngang)
    // ---------------------------------------------------------------
    private void SplitByOrientation()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Cần mở tệp PDF có ít nhất 2 trang để tách theo hướng giấy.", "Tách theo hướng giấy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục lưu tệp trang Dọc và tệp trang Ngang" };
        if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var portraitDoc = new SharpPdfDocument();
            using var landscapeDoc = new SharpPdfDocument();

            for (int i = 0; i < src.PageCount; i++)
            {
                var p = src.Pages[i];
                bool swapped = p.Rotate == 90 || p.Rotate == 270;
                double w = swapped ? p.Height.Point : p.Width.Point;
                double h = swapped ? p.Width.Point : p.Height.Point;
                if (w > h) landscapeDoc.AddPage(p);
                else portraitDoc.AddPage(p);
            }

            string baseName = Path.GetFileNameWithoutExtension(_filePath);
            int created = 0;
            if (portraitDoc.PageCount > 0)
            {
                portraitDoc.Save(Path.Combine(folderDlg.SelectedPath, $"{baseName}_doc_{portraitDoc.PageCount}tr.pdf"));
                created++;
            }
            if (landscapeDoc.PageCount > 0)
            {
                landscapeDoc.Save(Path.Combine(folderDlg.SelectedPath, $"{baseName}_ngang_{landscapeDoc.PageCount}tr.pdf"));
                created++;
            }

            AppLogger.Info("SplitOrientation", $"Đã tách Dọc={portraitDoc.PageCount}, Ngang={landscapeDoc.PageCount} -> '{folderDlg.SelectedPath}'");
            MessageBox.Show(
                this,
                $"Đã tách xong:\n• Trang Dọc: {portraitDoc.PageCount} trang\n• Trang Ngang: {landscapeDoc.PageCount} trang\n\nLưu tại: {folderDlg.SelectedPath}",
                "Tách theo hướng giấy",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SplitOrientation", "Tách theo hướng giấy thất bại", ex);
            MessageBox.Show(this, $"Tách theo hướng giấy thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 18. Bảng tổng quan Thumbnail (Contact Sheet / Index PDF)
    // ---------------------------------------------------------------
    private void CreateContactSheetPdf()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi tạo bảng tổng quan.", "Bảng tổng quan", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Tạo Bảng tổng quan Thumbnail (Contact Sheet)",
            Width = 390,
            Height = 250,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };
        layout.Controls.Add(new Label { Text = "Số ô thu nhỏ trên mỗi trang A4:", AutoSize = true });
        var gridCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, Margin = new Padding(0, 4, 0, 10) };
        gridCombo.Items.AddRange(new object[]
        {
            "3 × 4 (12 trang / tờ A4 dọc)",
            "4 × 5 (20 trang / tờ A4 dọc)",
            "2 × 3 (6 trang / tờ A4 dọc)",
            "4 × 3 (12 trang / tờ A4 ngang)",
        });
        gridCombo.SelectedIndex = 0;
        layout.Controls.Add(gridCombo);

        var labelCheck = new CheckBox { Text = "Hiển thị nhãn 'Trang X' dưới mỗi ô", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 6) };
        var borderCheck = new CheckBox { Text = "Vẽ khung viền quanh mỗi ô", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 14) };
        layout.Controls.Add(labelCheck);
        layout.Controls.Add(borderCheck);

        var btns = new FlowLayoutPanel { Width = 340, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Tạo & Lưu...", 130, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu PDF Bảng tổng quan Thumbnail",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_contact_sheet.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            (int cols, int rows, bool landscape) = gridCombo.SelectedIndex switch
            {
                1 => (4, 5, false),
                2 => (2, 3, false),
                3 => (4, 3, true),
                _ => (3, 4, false),
            };
            int perSheet = cols * rows;
            bool showLabel = labelCheck.Checked;
            bool showBorder = borderCheck.Checked;

            using var outDoc = new SharpPdfDocument();
            using var form = XPdfForm.FromFile(_filePath);
            var font = new XFont("Arial", 8.5, XFontStyleEx.Regular);
            var textBrush = new XSolidBrush(XColor.FromArgb(60, 60, 60));
            var borderPen = new XPen(XColor.FromArgb(190, 190, 190), 0.6);

            for (int start = 0; start < form.PageCount; start += perSheet)
            {
                var page = outDoc.AddPage();
                page.Size = PageSize.A4;
                if (landscape) page.Orientation = PageOrientation.Landscape;

                double pw = page.Width.Point;
                double ph = page.Height.Point;
                double margin = 24;
                double gapX = 10;
                double gapY = 12;
                double labelH = showLabel ? 14 : 0;
                double cellW = (pw - margin * 2 - gapX * (cols - 1)) / cols;
                double cellH = (ph - margin * 2 - gapY * (rows - 1)) / rows;
                double thumbAreaH = Math.Max(10, cellH - labelH);

                using var gfx = XGraphics.FromPdfPage(page);
                for (int k = 0; k < perSheet && start + k < form.PageCount; k++)
                {
                    int r = k / cols;
                    int c = k % cols;
                    double cx = margin + c * (cellW + gapX);
                    double cy = margin + r * (cellH + gapY);

                    form.PageNumber = start + k + 1;
                    double scale = Math.Min(cellW / form.PointWidth, thumbAreaH / form.PointHeight);
                    double dw = form.PointWidth * scale;
                    double dh = form.PointHeight * scale;
                    double dx = cx + (cellW - dw) / 2.0;
                    double dy = cy + (thumbAreaH - dh) / 2.0;

                    gfx.DrawImage(form, dx, dy, dw, dh);
                    if (showBorder)
                    {
                        gfx.DrawRectangle(borderPen, dx, dy, dw, dh);
                    }
                    if (showLabel)
                    {
                        var lblRect = new XRect(cx, cy + thumbAreaH + 2, cellW, 12);
                        gfx.DrawString($"Trang {start + k + 1}", font, textBrush, lblRect, XStringFormats.TopCenter);
                    }
                }
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("ContactSheet", $"Đã tạo Contact Sheet ({outDoc.PageCount} tờ) -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã tạo Bảng tổng quan ({outDoc.PageCount} trang) -> \"{Path.GetFileName(saveDlg.FileName)}\".", "Bảng tổng quan", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ContactSheet", "Tạo bảng tổng quan thất bại", ex);
            MessageBox.Show(this, $"Tạo bảng tổng quan thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 19. Dịch chuyển & Thu phóng nội dung theo % / mm (Scale & Offset)
    // ---------------------------------------------------------------
    private void ScaleAndShiftContent()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chỉnh tỉ lệ/vị trí nội dung.", "Thu phóng & Dịch chuyển", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Thu phóng & Dịch chuyển nội dung (In phôi / Chống mất mép)",
            Width = 420,
            Height = 250,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };

        var scaleRow = new FlowLayoutPanel { Width = 370, Height = 32, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        scaleRow.Controls.Add(new Label { Text = "Tỉ lệ nội dung (%):", Width = 150, Padding = new Padding(0, 5, 0, 0) });
        var scaleNum = new NumericUpDown { Minimum = 50, Maximum = 150, Value = 92, Width = 80 };
        scaleRow.Controls.Add(scaleNum);
        scaleRow.Controls.Add(new Label { Text = "(90–95% chống mất mép)", AutoSize = true, Padding = new Padding(8, 5, 0, 0), ForeColor = UiTheme.TextMuted });

        var shiftXRow = new FlowLayoutPanel { Width = 370, Height = 32, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        shiftXRow.Controls.Add(new Label { Text = "Dịch ngang X (mm):", Width = 150, Padding = new Padding(0, 5, 0, 0) });
        var shiftXNum = new NumericUpDown { Minimum = -80, Maximum = 80, Value = 0, DecimalPlaces = 1, Width = 80 };
        shiftXRow.Controls.Add(shiftXNum);
        shiftXRow.Controls.Add(new Label { Text = "(+ phải / - trái)", AutoSize = true, Padding = new Padding(8, 5, 0, 0), ForeColor = UiTheme.TextMuted });

        var shiftYRow = new FlowLayoutPanel { Width = 370, Height = 32, WrapContents = false, Margin = new Padding(0, 0, 0, 14) };
        shiftYRow.Controls.Add(new Label { Text = "Dịch dọc Y (mm):", Width = 150, Padding = new Padding(0, 5, 0, 0) });
        var shiftYNum = new NumericUpDown { Minimum = -80, Maximum = 80, Value = 0, DecimalPlaces = 1, Width = 80 };
        shiftYRow.Controls.Add(shiftYNum);
        shiftYRow.Controls.Add(new Label { Text = "(+ xuống / - lên)", AutoSize = true, Padding = new Padding(8, 5, 0, 0), ForeColor = UiTheme.TextMuted });

        layout.Controls.Add(scaleRow);
        layout.Controls.Add(shiftXRow);
        layout.Controls.Add(shiftYRow);

        var btns = new FlowLayoutPanel { Width = 370, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Áp dụng & Lưu...", 140, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi thu phóng & dịch chuyển",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_scale_{scaleNum.Value}.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            double factor = (double)scaleNum.Value / 100.0;
            const double mmToPt = 72.0 / 25.4;
            double dx = (double)shiftXNum.Value * mmToPt;
            double dy = (double)shiftYNum.Value * mmToPt;

            using var outDoc = new SharpPdfDocument();
            using var form = XPdfForm.FromFile(_filePath);

            for (int i = 0; i < form.PageCount; i++)
            {
                form.PageNumber = i + 1;
                double pw = form.PointWidth;
                double ph = form.PointHeight;
                var p = outDoc.AddPage();
                p.Width = XUnit.FromPoint(pw);
                p.Height = XUnit.FromPoint(ph);

                double drawW = pw * factor;
                double drawH = ph * factor;
                double x = (pw - drawW) / 2.0 + dx;
                double y = (ph - drawH) / 2.0 + dy;

                using var gfx = XGraphics.FromPdfPage(p);
                gfx.DrawImage(form, x, y, drawW, drawH);
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("ScaleShift", $"Đã thu phóng {scaleNum.Value}% dịch ({shiftXNum.Value}, {shiftYNum.Value})mm -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã áp dụng và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Thu phóng & Dịch chuyển", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ScaleShift", "Thu phóng & dịch chuyển thất bại", ex);
            MessageBox.Show(this, $"Thao tác thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 20. Đánh số hồ sơ liên hoàn qua nhiều file (Bates Numbering)
    // ---------------------------------------------------------------
    private void ApplyBatesNumbering()
    {
        using var openDlg = new OpenFileDialog
        {
            Title = "Chọn các tệp PDF cần đánh số hồ sơ liên hoàn (Bates)",
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Multiselect = true,
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK || openDlg.FileNames.Length == 0) return;

        using var dlg = new Form
        {
            Text = $"Đánh số hồ sơ liên hoàn ({openDlg.FileNames.Length} tệp)",
            Width = 440,
            Height = 290,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };

        var prefixRow = new FlowLayoutPanel { Width = 390, Height = 30, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        prefixRow.Controls.Add(new Label { Text = "Tiền tố (Prefix):", Width = 140, Padding = new Padding(0, 5, 0, 0) });
        var prefixBox = new TextBox { Width = 230, Text = "HS-2026-", BackColor = UiTheme.SurfaceAlt, ForeColor = UiTheme.TextPrimary };
        prefixRow.Controls.Add(prefixBox);

        var numRow = new FlowLayoutPanel { Width = 390, Height = 30, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        numRow.Controls.Add(new Label { Text = "Số bắt đầu:", Width = 140, Padding = new Padding(0, 5, 0, 0) });
        var startNum = new NumericUpDown { Minimum = 1, Maximum = 999999, Value = 1, Width = 80, Margin = new Padding(0, 0, 14, 0) };
        numRow.Controls.Add(startNum);
        numRow.Controls.Add(new Label { Text = "Số chữ số:", AutoSize = true, Padding = new Padding(0, 5, 6, 0) });
        var digitsNum = new NumericUpDown { Minimum = 2, Maximum = 8, Value = 4, Width = 54 };
        numRow.Controls.Add(digitsNum);

        var posRow = new FlowLayoutPanel { Width = 390, Height = 30, WrapContents = false, Margin = new Padding(0, 0, 0, 14) };
        posRow.Controls.Add(new Label { Text = "Vị trí đặt mã:", Width = 140, Padding = new Padding(0, 5, 0, 0) });
        var posCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
        posCombo.Items.AddRange(new object[] { "Góc dưới phải", "Góc dưới trái", "Góc trên phải", "Góc trên trái" });
        posCombo.SelectedIndex = 0;
        posRow.Controls.Add(posCombo);

        layout.Controls.Add(prefixRow);
        layout.Controls.Add(numRow);
        layout.Controls.Add(posRow);
        layout.Controls.Add(new Label { Text = "Ví dụ: HS-2026-0001, HS-2026-0002... nối tiếp qua các tệp.", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = new Padding(0, 0, 0, 14) });

        var btns = new FlowLayoutPanel { Width = 390, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Chọn thư mục xuất & Đánh số", 206, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục lưu các tệp đã đánh số Bates" };
        if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            long counter = (long)startNum.Value;
            int digits = (int)digitsNum.Value;
            string prefix = prefixBox.Text;
            int posIdx = posCombo.SelectedIndex;
            var font = new XFont("Arial", 9.5, XFontStyleEx.Bold);
            var brush = new XSolidBrush(XColor.FromArgb(40, 40, 40));

            foreach (string srcPath in openDlg.FileNames)
            {
                using var doc = SharpPdfReader.Open(srcPath, SharpPdfOpenMode.Modify);
                for (int i = 0; i < doc.PageCount; i++)
                {
                    var p = doc.Pages[i];
                    double pw = p.Width.Point;
                    double ph = p.Height.Point;
                    string bates = $"{prefix}{counter.ToString().PadLeft(digits, '0')}";
                    counter++;

                    using var gfx = XGraphics.FromPdfPage(p, XGraphicsPdfPageOptions.Append);
                    var rect = new XRect(24, 18, Math.Max(20, pw - 48), Math.Max(20, ph - 36));
                    var fmt = posIdx switch
                    {
                        1 => XStringFormats.BottomLeft,
                        2 => XStringFormats.TopRight,
                        3 => XStringFormats.TopLeft,
                        _ => XStringFormats.BottomRight,
                    };
                    gfx.DrawString(bates, font, brush, rect, fmt);
                }
                string outPath = Path.Combine(folderDlg.SelectedPath, $"{Path.GetFileNameWithoutExtension(srcPath)}_bates.pdf");
                doc.Save(outPath);
            }

            long lastUsed = counter - 1;
            AppLogger.Info("Bates", $"Đã đánh số Bates {openDlg.FileNames.Length} tệp (tới {prefix}{lastUsed.ToString().PadLeft(digits, '0')}) -> '{folderDlg.SelectedPath}'");
            MessageBox.Show(
                this,
                $"Đã đánh số Bates xong {openDlg.FileNames.Length} tệp (mã cuối: {prefix}{lastUsed.ToString().PadLeft(digits, '0')}).\nLưu tại:\n{folderDlg.SelectedPath}",
                "Đánh số Bates",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Bates", "Đánh số Bates thất bại", ex);
            MessageBox.Show(this, $"Đánh số Bates thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 21. Tự động phát hiện & Xoá trang trắng (Remove Blank Pages)
    // ---------------------------------------------------------------
    private void RemoveBlankPages()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Cần mở tệp PDF có ít nhất 2 trang để quét trang trắng.", "Xoá trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var blankPages = new List<int>();
        Cursor = Cursors.WaitCursor;
        try
        {
            for (int i = 0; i < _pageCount; i++)
            {
                var sizePts = _document.PageSizes[i];
                int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72.0 * 50.0), 80, 500);
                int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72.0 * 50.0), 80, 700);
                using var bmp = (Bitmap)_document.Render(i, wPx, hPx, 50, 50, false);
                if (IsBitmapBlank(bmp))
                {
                    blankPages.Add(i + 1);
                }
            }
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        if (blankPages.Count == 0)
        {
            MessageBox.Show(this, "Không phát hiện trang trắng nào trong tài liệu này.", "Xoá trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (blankPages.Count >= _pageCount)
        {
            MessageBox.Show(this, "Tất cả các trang đều trắng nên không thể xoá hết.", "Xoá trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Phát hiện {blankPages.Count} trang trắng",
            Width = 360,
            Height = 320,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var lbl = new Label { Text = "Tick chọn các trang trắng muốn xoá:", Left = 14, Top = 12, AutoSize = true };
        var clb = new CheckedListBox { Left = 14, Top = 36, Width = 316, Height = 190, CheckOnClick = true, BackColor = UiTheme.SurfaceAlt, ForeColor = UiTheme.TextPrimary };
        foreach (int p in blankPages) clb.Items.Add($"Trang {p}", true);

        var okBtn = UiTheme.CreatePrimaryButton("Xoá & Lưu...", 120, 32);
        okBtn.Left = 122;
        okBtn.Top = 238;
        okBtn.DialogResult = DialogResult.OK;
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 80, 32);
        cancelBtn.Left = 250;
        cancelBtn.Top = 238;
        cancelBtn.DialogResult = DialogResult.Cancel;
        dlg.Controls.AddRange(new Control[] { lbl, clb, okBtn, cancelBtn });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var toDelete = new HashSet<int>();
        for (int i = 0; i < clb.Items.Count; i++)
        {
            if (clb.GetItemChecked(i)) toDelete.Add(blankPages[i]);
        }
        if (toDelete.Count == 0) return;
        if (toDelete.Count >= _pageCount)
        {
            MessageBox.Show(this, "Không thể xoá toàn bộ các trang của tài liệu.", "Xoá trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi xoá trang trắng",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_sach_trang_trang.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var outDoc = new SharpPdfDocument();
            for (int i = 0; i < src.PageCount; i++)
            {
                if (!toDelete.Contains(i + 1)) outDoc.AddPage(src.Pages[i]);
            }
            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("RemoveBlanks", $"Đã xoá {toDelete.Count} trang trắng -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã xoá {toDelete.Count} trang trắng và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Xoá trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("RemoveBlanks", "Xoá trang trắng thất bại", ex);
            MessageBox.Show(this, $"Xoá trang trắng thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static bool IsBitmapBlank(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            int w = bmp.Width;
            int h = bmp.Height;
            var buf = new byte[stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);

            long nonWhite = 0;
            long total = (long)w * h;
            for (int y = 0; y < h; y++)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < w; x++)
                {
                    int idx = rowOffset + x * 4;
                    if (buf[idx] < 240 || buf[idx + 1] < 240 || buf[idx + 2] < 240)
                    {
                        nonWhite++;
                    }
                }
            }
            return (nonWhite / (double)Math.Max(1, total)) < 0.0015; // < 0.15% điểm ảnh có mực
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    // ---------------------------------------------------------------
    // 22. In hoặc Trích nhanh Vùng chọn trên trang (Print / Export Selection)
    // ---------------------------------------------------------------
    private void OpenRegionPrintExportDialog()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chọn vùng in/trích.", "In / Trích vùng chọn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        int pageIdx = _selectedPage - 1;
        var sizePts = _document.PageSizes[pageIdx];
        bool swapped = _rotation == PdfRotation.Rotate90 || _rotation == PdfRotation.Rotate270;
        float pageW = swapped ? sizePts.Height : sizePts.Width;
        float pageH = swapped ? sizePts.Width : sizePts.Height;

        const float previewDpi = 144f;
        int bmpW = Math.Clamp((int)Math.Round(pageW / 72f * previewDpi), 200, 1800);
        int bmpH = Math.Clamp((int)Math.Round(pageH / 72f * previewDpi), 200, 2200);
        using var pageBmp = (Bitmap)_document.Render(pageIdx, bmpW, bmpH, previewDpi, previewDpi, _rotation, PdfRenderFlags.Annotations);

        using var dlg = new Form
        {
            Text = $"Kéo chuột chọn vùng trên Trang {_selectedPage} để In / Trích PDF",
            Width = 760,
            Height = 760,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = UiTheme.CanvasBg,
            ForeColor = UiTheme.TextPrimary,
        };

        var topBar = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = UiTheme.Surface, Padding = new Padding(12, 7, 12, 7) };
        var hintLbl = new Label { Text = "Kéo chuột trái trên trang để khoanh vùng cần in hoặc trích xuất:", AutoSize = true, Location = new Point(12, 14), ForeColor = UiTheme.TextSecondary };
        var printSelBtn = UiTheme.CreatePrimaryButton("In vùng chọn", 120, 30, UiIcons.IconKind.Print);
        printSelBtn.Dock = DockStyle.Right;
        printSelBtn.Enabled = false;
        var exportSelBtn = UiTheme.CreateSecondaryButton("Lưu thành PDF...", 130, 30);
        exportSelBtn.Dock = DockStyle.Right;
        exportSelBtn.Enabled = false;
        topBar.Controls.Add(hintLbl);
        topBar.Controls.Add(exportSelBtn);
        topBar.Controls.Add(printSelBtn);

        var host = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CanvasBg, Padding = new Padding(16) };
        var pic = new PictureBox
        {
            Dock = DockStyle.Fill,
            Image = pageBmp,
            SizeMode = PictureBoxSizeMode.Zoom,
            Cursor = Cursors.Cross,
        };
        host.Controls.Add(pic);
        dlg.Controls.Add(host);
        dlg.Controls.Add(topBar);

        bool dragging = false;
        Point dragStart = Point.Empty;
        Rectangle selControlRect = Rectangle.Empty;
        RectangleF? selNormRect = null;

        Rectangle GetDisplayedImageRect()
        {
            if (pic.ClientSize.Width <= 0 || pic.ClientSize.Height <= 0) return Rectangle.Empty;
            float imgRatio = (float)pageBmp.Width / pageBmp.Height;
            float boxRatio = (float)pic.ClientSize.Width / pic.ClientSize.Height;
            int w, h, x, y;
            if (boxRatio > imgRatio)
            {
                h = pic.ClientSize.Height;
                w = (int)Math.Round(h * imgRatio);
                x = (pic.ClientSize.Width - w) / 2;
                y = 0;
            }
            else
            {
                w = pic.ClientSize.Width;
                h = (int)Math.Round(w / imgRatio);
                x = 0;
                y = (pic.ClientSize.Height - h) / 2;
            }
            return new Rectangle(x, y, Math.Max(1, w), Math.Max(1, h));
        }

        pic.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            dragStart = e.Location;
            selControlRect = Rectangle.Empty;
            selNormRect = null;
            printSelBtn.Enabled = false;
            exportSelBtn.Enabled = false;
            pic.Invalidate();
        };
        pic.MouseMove += (_, e) =>
        {
            if (!dragging) return;
            int x = Math.Min(dragStart.X, e.X);
            int y = Math.Min(dragStart.Y, e.Y);
            int w = Math.Abs(e.X - dragStart.X);
            int h = Math.Abs(e.Y - dragStart.Y);
            selControlRect = new Rectangle(x, y, w, h);
            pic.Invalidate();
        };
        pic.MouseUp += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            var imgRect = GetDisplayedImageRect();
            var inter = Rectangle.Intersect(selControlRect, imgRect);
            if (inter.Width >= 10 && inter.Height >= 10)
            {
                selControlRect = inter;
                selNormRect = new RectangleF(
                    (inter.X - imgRect.X) / (float)imgRect.Width,
                    (inter.Y - imgRect.Y) / (float)imgRect.Height,
                    inter.Width / (float)imgRect.Width,
                    inter.Height / (float)imgRect.Height);
                printSelBtn.Enabled = true;
                exportSelBtn.Enabled = true;
            }
            else
            {
                selControlRect = Rectangle.Empty;
                selNormRect = null;
            }
            pic.Invalidate();
        };
        pic.Paint += (_, e) =>
        {
            if (selControlRect.Width > 0 && selControlRect.Height > 0)
            {
                using var fill = new SolidBrush(Color.FromArgb(45, 37, 99, 235));
                using var pen = new Pen(Color.FromArgb(37, 99, 235), 2f);
                e.Graphics.FillRectangle(fill, selControlRect);
                e.Graphics.DrawRectangle(pen, selControlRect);
            }
        };

        printSelBtn.Click += (_, _) =>
        {
            if (selNormRect == null) return;
            var nr = selNormRect.Value;
            const float printDpi = 300f;
            int fullW = Math.Max(10, (int)Math.Round(pageW / 72f * printDpi));
            int fullH = Math.Max(10, (int)Math.Round(pageH / 72f * printDpi));
            using var fullBmp = (Bitmap)_document.Render(pageIdx, fullW, fullH, printDpi, printDpi, _rotation, PdfRenderFlags.ForPrinting | PdfRenderFlags.Annotations);
            var cropRect = new Rectangle(
                Math.Clamp((int)Math.Round(nr.X * fullW), 0, fullW - 1),
                Math.Clamp((int)Math.Round(nr.Y * fullH), 0, fullH - 1),
                Math.Max(1, (int)Math.Round(nr.Width * fullW)),
                Math.Max(1, (int)Math.Round(nr.Height * fullH)));
            cropRect.Width = Math.Min(cropRect.Width, fullW - cropRect.X);
            cropRect.Height = Math.Min(cropRect.Height, fullH - cropRect.Y);
            using var croppedBmp = fullBmp.Clone(cropRect, fullBmp.PixelFormat);

            using var pd = new System.Drawing.Printing.PrintDocument { DocumentName = $"VungChon_Trang{_selectedPage}" };
            pd.PrintPage += (_, pe) =>
            {
                if (pe.Graphics == null) return;
                var b = pe.MarginBounds;
                float s = Math.Min(b.Width / (float)croppedBmp.Width, b.Height / (float)croppedBmp.Height);
                float dw = croppedBmp.Width * s;
                float dh = croppedBmp.Height * s;
                pe.Graphics.DrawImage(croppedBmp, b.X + (b.Width - dw) / 2f, b.Y + (b.Height - dh) / 2f, dw, dh);
            };
            using var printDlg = new PrintDialog { Document = pd, UseEXDialog = true };
            if (printDlg.ShowDialog(dlg) == DialogResult.OK)
            {
                pd.Print();
                AppLogger.Info("PrintRegion", $"Đã in vùng chọn trên trang {_selectedPage}");
            }
        };

        exportSelBtn.Click += (_, _) =>
        {
            if (selNormRect == null) return;
            var nr = selNormRect.Value;
            using var saveDlg = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu vùng chọn thành tệp PDF mới",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_vung_t{_selectedPage}.pdf",
            };
            if (saveDlg.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                using var outDoc = new SharpPdfDocument();
                using var form = XPdfForm.FromFile(_filePath);
                form.PageNumber = _selectedPage;
                double fw = form.PointWidth;
                double fh = form.PointHeight;
                double cx = nr.X * fw;
                double cy = nr.Y * fh;
                double cw = Math.Max(10, nr.Width * fw);
                double ch = Math.Max(10, nr.Height * fh);

                var outPage = outDoc.AddPage();
                outPage.Width = XUnit.FromPoint(cw);
                outPage.Height = XUnit.FromPoint(ch);
                using var gfx = XGraphics.FromPdfPage(outPage);
                gfx.DrawImage(form, -cx, -cy, fw, fh);
                outDoc.Save(saveDlg.FileName);

                AppLogger.Info("ExportRegion", $"Đã trích vùng chọn trang {_selectedPage} -> '{saveDlg.FileName}'");
                MessageBox.Show(dlg, $"Đã lưu vùng chọn thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Trích vùng chọn", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppLogger.Error("ExportRegion", "Trích vùng chọn thất bại", ex);
                MessageBox.Show(dlg, $"Lưu thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        dlg.ShowDialog(this);
    }

    // ---------------------------------------------------------------
    // 23. Chỉnh thẳng trang scan bị nghiêng (Auto-Deskew PDF)
    // ---------------------------------------------------------------
    private void AutoDeskewPdfPages()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chỉnh thẳng trang.", "Chỉnh thẳng trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã chỉnh thẳng trang nghiêng",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_deskew.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        try
        {
            using var outDoc = new SharpPdfDocument();
            using var form = XPdfForm.FromFile(_filePath);
            int deskewed = 0;

            for (int i = 0; i < form.PageCount; i++)
            {
                var sizePts = _document.PageSizes[i];
                int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72.0 * 110.0), 150, 1200);
                int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72.0 * 110.0), 150, 1600);

                double angle = 0;
                using (var bmp = (Bitmap)_document.Render(i, wPx, hPx, 110, 110, false))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    using var gray = Cv.Cv2.ImDecode(ms.ToArray(), Cv.ImreadModes.Grayscale);
                    if (!gray.Empty())
                    {
                        angle = DetectSkewAngle(gray);
                    }
                }

                form.PageNumber = i + 1;
                double pw = form.PointWidth;
                double ph = form.PointHeight;
                var page = outDoc.AddPage();
                page.Width = XUnit.FromPoint(pw);
                page.Height = XUnit.FromPoint(ph);

                using var gfx = XGraphics.FromPdfPage(page);
                if (Math.Abs(angle) > 0.2)
                {
                    gfx.TranslateTransform(pw / 2.0, ph / 2.0);
                    gfx.RotateTransform(-angle);
                    gfx.TranslateTransform(-pw / 2.0, -ph / 2.0);
                    deskewed++;
                }
                gfx.DrawImage(form, 0, 0, pw, ph);
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("AutoDeskew", $"Đã chỉnh thẳng {deskewed}/{form.PageCount} trang -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã chỉnh thẳng {deskewed}/{_pageCount} trang bị nghiêng và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Chỉnh thẳng trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("AutoDeskew", "Chỉnh thẳng trang thất bại", ex);
            MessageBox.Show(this, $"Chỉnh thẳng trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    // ---------------------------------------------------------------
    // 24. Tách nhanh theo nhiều khoảng trang đặt tên sẵn (Named Range Split)
    // ---------------------------------------------------------------
    private void SplitByNamedRanges()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Cần mở tệp PDF có ít nhất 2 trang để tách.", "Tách theo khoảng đặt tên", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Tách theo nhiều khoảng trang đặt tên sẵn ({_pageCount} trang)",
            Width = 460,
            Height = 330,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var lbl = new Label
        {
            Text = "Mỗi dòng nhập theo cú pháp: <khoảng trang>: <tên tệp>\nVí dụ: 1-3: Bia_MucLuc",
            Left = 14,
            Top = 12,
            Width = 416,
            Height = 36,
        };

        int mid = Math.Max(1, _pageCount / 2);
        var box = new TextBox
        {
            Left = 14,
            Top = 54,
            Width = 416,
            Height = 180,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = UiTheme.TextPrimary,
            Font = new Font("Consolas", 9.5f),
            Text = $"1-{mid}: Phan_1{Environment.NewLine}{Math.Min(_pageCount, mid + 1)}-{_pageCount}: Phan_2",
        };

        var okBtn = UiTheme.CreatePrimaryButton("Chọn thư mục & Tách...", 176, 32);
        okBtn.Left = 160;
        okBtn.Top = 248;
        okBtn.DialogResult = DialogResult.OK;
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.Left = 346;
        cancelBtn.Top = 248;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { lbl, box, okBtn, cancelBtn });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var rules = new List<(string Name, List<int> Pages)>();
        foreach (string rawLine in box.Text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string rangePart = line[..colon].Trim();
            string namePart = Regex.Replace(line[(colon + 1)..].Trim(), @"[\\/:*?""<>|]", "_");
            if (string.IsNullOrWhiteSpace(namePart)) continue;

            var pages = new List<int>();
            foreach (string token in rangePart.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int dash = token.IndexOf('-');
                if (dash < 0)
                {
                    if (int.TryParse(token, out int p) && p >= 1 && p <= _pageCount) pages.Add(p);
                }
                else if (int.TryParse(token[..dash].Trim(), out int s) && int.TryParse(token[(dash + 1)..].Trim(), out int e))
                {
                    if (s > e) (s, e) = (e, s);
                    s = Math.Clamp(s, 1, _pageCount);
                    e = Math.Clamp(e, 1, _pageCount);
                    for (int p = s; p <= e; p++) pages.Add(p);
                }
            }
            if (pages.Count > 0) rules.Add((namePart, pages));
        }

        if (rules.Count == 0)
        {
            MessageBox.Show(this, "Không có dòng hợp lệ nào (cú pháp đúng: 1-3: TenFile).", "Tách theo khoảng đặt tên", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục lưu các tệp PDF sau khi tách" };
        if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            foreach (var rule in rules)
            {
                using var outDoc = new SharpPdfDocument();
                foreach (int p in rule.Pages) outDoc.AddPage(src.Pages[p - 1]);
                outDoc.Save(Path.Combine(folderDlg.SelectedPath, $"{rule.Name}.pdf"));
            }

            AppLogger.Info("NamedSplit", $"Đã tách {rules.Count} tệp theo khoảng đặt tên -> '{folderDlg.SelectedPath}'");
            MessageBox.Show(this, $"Đã tạo {rules.Count} tệp PDF trong:\n{folderDlg.SelectedPath}", "Tách theo khoảng đặt tên", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("NamedSplit", "Tách theo khoảng đặt tên thất bại", ex);
            MessageBox.Show(this, $"Tách thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 25. Tạo nhanh Trang Bìa (Quick Cover Page)
    // ---------------------------------------------------------------
    private void InsertQuickCoverPage()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi tạo trang bìa.", "Tạo trang bìa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Tạo nhanh Trang Bìa A4 (ghép vào đầu tài liệu)",
            Width = 450,
            Height = 360,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };

        TextBox AddField(string label, string defaultVal)
        {
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 2, 0, 2) });
            var tb = new TextBox { Width = 400, Text = defaultVal, BackColor = UiTheme.SurfaceAlt, ForeColor = UiTheme.TextPrimary, Margin = new Padding(0, 0, 0, 8) };
            layout.Controls.Add(tb);
            return tb;
        }

        var titleBox = AddField("Tiêu đề chính:", Path.GetFileNameWithoutExtension(_filePath).Replace('_', ' ').ToUpperInvariant());
        var subBox = AddField("Phụ đề / Mô tả ngắn:", "Tài liệu lưu hành nội bộ");
        var authorBox = AddField("Đơn vị / Tác giả:", Environment.UserName);
        var dateBox = AddField("Ngày tháng / Ghi chú chân trang:", DateTime.Now.ToString("'Ngày' dd 'tháng' MM 'năm' yyyy"));

        layout.Controls.Add(new Label { Text = "Kiểu trang trí khung bìa:", AutoSize = true });
        var styleCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 400, Margin = new Padding(0, 4, 0, 12) };
        styleCombo.Items.AddRange(new object[] { "Khung đôi trang trọng (Xanh đậm)", "Đường kẻ hiện đại (Tối giản)", "Không khung (Trắng trơn)" });
        styleCombo.SelectedIndex = 0;
        layout.Controls.Add(styleCombo);

        var btns = new FlowLayoutPanel { Width = 400, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Tạo Bìa & Lưu...", 146, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã thêm Trang Bìa",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_co_bia.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var outDoc = new SharpPdfDocument();

            var cover = outDoc.AddPage();
            cover.Size = PageSize.A4;
            double pw = cover.Width.Point;
            double ph = cover.Height.Point;

            using (var gfx = XGraphics.FromPdfPage(cover))
            {
                var accent = XColor.FromArgb(24, 68, 140);
                int style = styleCombo.SelectedIndex;
                if (style == 0)
                {
                    gfx.DrawRectangle(new XPen(accent, 2.2), 36, 36, pw - 72, ph - 72);
                    gfx.DrawRectangle(new XPen(accent, 0.8), 42, 42, pw - 84, ph - 84);
                }
                else if (style == 1)
                {
                    gfx.DrawRectangle(new XSolidBrush(accent), 48, 180, 72, 5);
                }

                var titleFont = new XFont("Arial", 24, XFontStyleEx.Bold);
                var subFont = new XFont("Arial", 13, XFontStyleEx.Regular);
                var metaFont = new XFont("Arial", 11, XFontStyleEx.Bold);
                var dateFont = new XFont("Arial", 10, XFontStyleEx.Regular);

                gfx.DrawString(titleBox.Text.Trim(), titleFont, new XSolidBrush(accent), new XRect(60, 230, pw - 120, 120), XStringFormats.TopCenter);
                if (!string.IsNullOrWhiteSpace(subBox.Text))
                {
                    gfx.DrawString(subBox.Text.Trim(), subFont, new XSolidBrush(XColor.FromArgb(75, 75, 75)), new XRect(70, 320, pw - 140, 60), XStringFormats.TopCenter);
                }
                if (!string.IsNullOrWhiteSpace(authorBox.Text))
                {
                    gfx.DrawString(authorBox.Text.Trim(), metaFont, new XSolidBrush(XColor.FromArgb(45, 45, 45)), new XRect(60, ph - 170, pw - 120, 30), XStringFormats.TopCenter);
                }
                if (!string.IsNullOrWhiteSpace(dateBox.Text))
                {
                    gfx.DrawString(dateBox.Text.Trim(), dateFont, new XSolidBrush(XColor.FromArgb(100, 100, 100)), new XRect(60, ph - 110, pw - 120, 24), XStringFormats.TopCenter);
                }
            }

            for (int i = 0; i < src.PageCount; i++) outDoc.AddPage(src.Pages[i]);
            outDoc.Save(saveDlg.FileName);

            AppLogger.Info("QuickCover", $"Đã tạo trang bìa và ghép đầu tài liệu -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã tạo Trang Bìa và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Tạo trang bìa", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("QuickCover", "Tạo trang bìa thất bại", ex);
            MessageBox.Show(this, $"Tạo trang bìa thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 26. Hàng đợi In hàng loạt nhiều tệp (Batch Print Queue)
    // ---------------------------------------------------------------
    private void OpenBatchPrintQueue()
    {
        var files = new List<string>();
        using var openDlg = new OpenFileDialog
        {
            Title = "Chọn các tệp PDF đưa vào hàng đợi in",
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Multiselect = true,
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK || openDlg.FileNames.Length == 0) return;
        files.AddRange(openDlg.FileNames);

        using var dlg = new Form
        {
            Text = "Hàng đợi In hàng loạt (Batch Print Queue)",
            Width = 540,
            Height = 420,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var listBox = new ListBox
        {
            Left = 16,
            Top = 16,
            Width = 400,
            Height = 200,
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = UiTheme.TextPrimary,
        };
        void RefreshFiles(int sel = -1)
        {
            listBox.Items.Clear();
            foreach (var f in files) listBox.Items.Add(Path.GetFileName(f));
            if (sel >= 0 && sel < listBox.Items.Count) listBox.SelectedIndex = sel;
        }
        RefreshFiles(0);

        var upBtn = UiTheme.CreateSecondaryButton("Lên", 92, 28);
        upBtn.Left = 426; upBtn.Top = 16;
        upBtn.Click += (_, _) =>
        {
            int idx = listBox.SelectedIndex;
            if (idx > 0) { (files[idx - 1], files[idx]) = (files[idx], files[idx - 1]); RefreshFiles(idx - 1); }
        };
        var downBtn = UiTheme.CreateSecondaryButton("Xuống", 92, 28);
        downBtn.Left = 426; downBtn.Top = 50;
        downBtn.Click += (_, _) =>
        {
            int idx = listBox.SelectedIndex;
            if (idx >= 0 && idx < files.Count - 1) { (files[idx + 1], files[idx]) = (files[idx], files[idx + 1]); RefreshFiles(idx + 1); }
        };
        var delBtn = UiTheme.CreateSecondaryButton("Bỏ chọn", 92, 28);
        delBtn.Left = 426; delBtn.Top = 84;
        delBtn.Click += (_, _) =>
        {
            int idx = listBox.SelectedIndex;
            if (idx >= 0 && idx < files.Count) { files.RemoveAt(idx); RefreshFiles(Math.Min(idx, files.Count - 1)); }
        };

        dlg.Controls.Add(new Label { Text = "Máy in:", Left = 16, Top = 230, Width = 100 });
        var printerCombo = new ComboBox { Left = 120, Top = 227, Width = 398, DropDownStyle = ComboBoxStyle.DropDownList };
        string defaultPrinter = new System.Drawing.Printing.PrinterSettings().PrinterName;
        int defIdx = 0;
        foreach (string p in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
        {
            int idx = printerCombo.Items.Add(p);
            if (string.Equals(p, defaultPrinter, StringComparison.OrdinalIgnoreCase)) defIdx = idx;
        }
        if (printerCombo.Items.Count > 0) printerCombo.SelectedIndex = defIdx;

        dlg.Controls.Add(new Label { Text = "Chế độ in:", Left = 16, Top = 266, Width = 100 });
        var modeCombo = new ComboBox { Left = 120, Top = 263, Width = 398, DropDownStyle = ComboBoxStyle.DropDownList };
        modeCombo.Items.AddRange(new object[]
        {
            "A4 — 1 mặt — Đen trắng (Nhanh)",
            "A4 — 2 mặt (Lật cạnh dài) — Đen trắng",
            "A4 — 1 mặt — Màu (Color)",
            "A4 — 2 mặt (Lật cạnh dài) — Màu (Color)",
        });
        modeCombo.SelectedIndex = 0;

        var printAllBtn = UiTheme.CreatePrimaryButton($"In tất cả ({files.Count} tệp)", 160, 34, UiIcons.IconKind.Print);
        printAllBtn.Left = 264; printAllBtn.Top = 324;
        printAllBtn.Enabled = printerCombo.Items.Count > 0;
        printAllBtn.DialogResult = DialogResult.OK;

        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 34);
        cancelBtn.Left = 434; cancelBtn.Top = 324;
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { listBox, upBtn, downBtn, delBtn, printerCombo, modeCombo, printAllBtn, cancelBtn });
        dlg.AcceptButton = printAllBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK || files.Count == 0 || printerCombo.SelectedItem is not string printerName) return;

        int mode = modeCombo.SelectedIndex;
        bool useDuplex = mode == 1 || mode == 3;
        bool grayscale = mode == 0 || mode == 1;

        int printed = 0;
        Cursor = Cursors.WaitCursor;
        try
        {
            foreach (string path in files)
            {
                using var doc = PdfiumViewer.PdfDocument.Load(path);
                var ps = new System.Drawing.Printing.PrinterSettings { PrinterName = printerName };
                if (ps.CanDuplex)
                {
                    ps.Duplex = useDuplex ? System.Drawing.Printing.Duplex.Vertical : System.Drawing.Printing.Duplex.Simplex;
                }
                ps.DefaultPageSettings.Color = !grayscale;

                using var printDoc = new System.Drawing.Printing.PrintDocument
                {
                    DocumentName = Path.GetFileName(path),
                    PrinterSettings = ps,
                };
                int pageIdx = 0;
                int total = doc.PageCount;
                printDoc.QueryPageSettings += (_, e) =>
                {
                    if (pageIdx < total)
                    {
                        var sz = doc.PageSizes[pageIdx];
                        e.PageSettings.Landscape = sz.Width > sz.Height;
                        e.PageSettings.Color = !grayscale;
                    }
                };
                printDoc.PrintPage += (_, e) =>
                {
                    if (pageIdx >= total || e.Graphics == null) { e.HasMorePages = false; return; }
                    var sz = doc.PageSizes[pageIdx];
                    var b = e.MarginBounds;
                    float scale = Math.Min(b.Width / sz.Width, b.Height / sz.Height);
                    float dw = sz.Width * scale;
                    float dh = sz.Height * scale;
                    var dest = new RectangleF(b.X + (b.Width - dw) / 2f, b.Y + (b.Height - dh) / 2f, dw, dh);
                    int rw = Math.Max(1, (int)Math.Round(dw / 100f * 300f));
                    int rh = Math.Max(1, (int)Math.Round(dh / 100f * 300f));
                    var flags = PdfRenderFlags.ForPrinting | PdfRenderFlags.Annotations | (grayscale ? PdfRenderFlags.Grayscale : 0);
                    using var bmp = doc.Render(pageIdx++, rw, rh, 300f, 300f, flags);
                    e.Graphics.DrawImage(bmp, dest);
                    e.HasMorePages = pageIdx < total;
                };
                printDoc.Print();
                printed++;
            }

            AppLogger.Info("BatchPrint", $"Đã gửi {printed} tệp tới máy in '{printerName}'");
            MessageBox.Show(this, $"Đã gửi {printed}/{files.Count} tệp PDF tới máy in \"{printerName}\".", "Hàng đợi In", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("BatchPrint", "In hàng loạt thất bại", ex);
            MessageBox.Show(this, $"In hàng loạt thất bại (đã in {printed}/{files.Count} tệp):\n{ex.Message}", "Lỗi in", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    // ---------------------------------------------------------------
    // 27. Kiểm tra lỗi trước khi in (Print Preflight Check)
    // ---------------------------------------------------------------
    private void RunPrintPreflightCheck()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi kiểm tra lỗi in.", "Kiểm tra trước khi in", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var mixedSizePages = new List<int>();
        var nearEdgePages = new List<int>();
        var blankPages = new List<int>();

        var baseSize = _document.PageSizes[0];
        Cursor = Cursors.WaitCursor;
        try
        {
            for (int i = 0; i < _pageCount; i++)
            {
                var sz = _document.PageSizes[i];
                if (Math.Abs(sz.Width - baseSize.Width) > 8 || Math.Abs(sz.Height - baseSize.Height) > 8)
                {
                    mixedSizePages.Add(i + 1);
                }

                int wPx = Math.Clamp((int)Math.Round(sz.Width / 72.0 * 60.0), 80, 600);
                int hPx = Math.Clamp((int)Math.Round(sz.Height / 72.0 * 60.0), 80, 800);
                using var bmp = (Bitmap)_document.Render(i, wPx, hPx, 60, 60, false);

                if (IsBitmapBlank(bmp))
                {
                    blankPages.Add(i + 1);
                    continue;
                }

                var bounds = DetectContentBounds(bmp);
                if (bounds != null)
                {
                    var r = bounds.Value;
                    double minMarginPx = 4.0 / 25.4 * 60.0; // 4 mm
                    if (r.Left < minMarginPx || r.Top < minMarginPx || (bmp.Width - r.Right) < minMarginPx || (bmp.Height - r.Bottom) < minMarginPx)
                    {
                        nearEdgePages.Add(i + 1);
                    }
                }
            }
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        static string FmtPages(List<int> list)
        {
            if (list.Count == 0) return "Không có";
            return list.Count <= 12
                ? string.Join(", ", list)
                : $"{string.Join(", ", list.Take(12))}... (tổng {list.Count} trang)";
        }

        bool allGood = mixedSizePages.Count == 0 && nearEdgePages.Count == 0 && blankPages.Count == 0;
        string report = allGood
            ? $"Tài liệu ({_pageCount} trang) đạt chuẩn để in!\n• Khổ giấy đồng nhất\n• Không có trang trắng thừa\n• Nội dung nằm trong vùng lề an toàn (>= 4 mm)"
            : $"Báo cáo kiểm tra trước khi in ({_pageCount} trang):\n\n" +
              $"1. Trang khác khổ giấy so với Trang 1:\n   → {FmtPages(mixedSizePages)}\n   (Gợi ý: dùng 'Khổ A4' hoặc 'Căn lề')\n\n" +
              $"2. Trang có nội dung quá sát mép (< 4 mm, dễ mất chữ khi in):\n   → {FmtPages(nearEdgePages)}\n   (Gợi ý: dùng 'Thu phóng 92%' hoặc 'Căn lề')\n\n" +
              $"3. Trang trắng phát hiện:\n   → {FmtPages(blankPages)}\n   (Gợi ý: dùng 'Xoá trang trắng')";

        MessageBox.Show(
            this,
            report,
            "Kiểm tra trước khi in (Preflight)",
            MessageBoxButtons.OK,
            allGood ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    // ---------------------------------------------------------------
    // 28. Đổi khổ giấy tùy chỉnh (A5, B5, B4, Legal, hoặc mm tùy chọn)
    // ---------------------------------------------------------------
    private void ResizeToCustomPageSize()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi đổi khổ giấy.", "Đổi khổ giấy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Đổi khổ giấy tùy chỉnh (Resize PDF)",
            Width = 410,
            Height = 360,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };
        layout.Controls.Add(new Label { Text = "Chọn khổ giấy đích:", AutoSize = true });
        var sizeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, Margin = new Padding(0, 4, 0, 10) };
        sizeCombo.Items.AddRange(new object[]
        {
            "A3 (297 × 420 mm)",
            "A5 (148 × 210 mm)",
            "B5 (176 × 250 mm)",
            "B4 (250 × 353 mm)",
            "Letter (215.9 × 279.4 mm)",
            "Legal (215.9 × 355.6 mm)",
            "Nhập kích thước tùy chỉnh (mm)",
        });
        sizeCombo.SelectedIndex = 1;
        layout.Controls.Add(sizeCombo);

        var customRow = new FlowLayoutPanel { Width = 360, Height = 32, WrapContents = false, Enabled = false, Margin = new Padding(0, 0, 0, 10) };
        customRow.Controls.Add(new Label { Text = "Rộng (mm):", AutoSize = true, Padding = new Padding(0, 5, 4, 0) });
        var wNum = new NumericUpDown { Minimum = 30, Maximum = 2000, Value = 148, DecimalPlaces = 1, Width = 76, Margin = new Padding(0, 0, 14, 0) };
        customRow.Controls.Add(wNum);
        customRow.Controls.Add(new Label { Text = "Cao (mm):", AutoSize = true, Padding = new Padding(0, 5, 4, 0) });
        var hNum = new NumericUpDown { Minimum = 30, Maximum = 2000, Value = 210, DecimalPlaces = 1, Width = 76 };
        customRow.Controls.Add(hNum);
        layout.Controls.Add(customRow);

        var autoOrientCheck = new CheckBox { Text = "Tự động xoay khổ Ngang/Dọc theo trang gốc", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 10) };
        layout.Controls.Add(autoOrientCheck);

        layout.Controls.Add(new Label { Text = "— hoặc —", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = new Padding(0, 0, 0, 6) });

        var percentCheck = new CheckBox { Text = "Co giãn theo tỷ lệ % (giữ nguyên khổ gốc đã nhân tỷ lệ)", AutoSize = true, Checked = false, Margin = new Padding(0, 0, 0, 6) };
        layout.Controls.Add(percentCheck);

        var percentRow = new FlowLayoutPanel { Width = 360, Height = 32, WrapContents = false, Enabled = false, Margin = new Padding(0, 0, 0, 14) };
        percentRow.Controls.Add(new Label { Text = "Tỷ lệ phóng/thu (%):", AutoSize = true, Padding = new Padding(0, 5, 4, 0) });
        var percentNum = new NumericUpDown { Minimum = 10, Maximum = 500, Value = 100, DecimalPlaces = 1, Width = 76 };
        percentRow.Controls.Add(percentNum);
        layout.Controls.Add(percentRow);

        void SyncModeEnabled()
        {
            bool usePercent = percentCheck.Checked;
            percentRow.Enabled = usePercent;
            sizeCombo.Enabled = !usePercent;
            customRow.Enabled = !usePercent && sizeCombo.SelectedIndex == 6;
            autoOrientCheck.Enabled = !usePercent;
        }
        sizeCombo.SelectedIndexChanged += (_, _) => SyncModeEnabled();
        percentCheck.CheckedChanged += (_, _) => SyncModeEnabled();
        SyncModeEnabled();

        var btns = new FlowLayoutPanel { Width = 360, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Đổi khổ & Lưu...", 136, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        bool usePercent = percentCheck.Checked;
        double percent = (double)percentNum.Value;

        (double targetWmm, double targetHmm) = sizeCombo.SelectedIndex switch
        {
            0 => (297.0, 420.0),
            1 => (148.0, 210.0),
            2 => (176.0, 250.0),
            3 => (250.0, 353.0),
            4 => (215.9, 279.4),
            5 => (215.9, 355.6),
            _ => ((double)wNum.Value, (double)hNum.Value),
        };

        string sizeSuffix = usePercent ? $"{percent:0.#}pct" : $"{(int)targetWmm}x{(int)targetHmm}mm";
        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi đổi khổ giấy",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_{sizeSuffix}.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            const double mmToPt = 72.0 / 25.4;
            using var outDoc = new SharpPdfDocument();
            using var form = XPdfForm.FromFile(_filePath);

            for (int i = 0; i < form.PageCount; i++)
            {
                form.PageNumber = i + 1;
                double pw, ph, scale;

                if (usePercent)
                {
                    scale = percent / 100.0;
                    pw = form.PointWidth * scale;
                    ph = form.PointHeight * scale;
                }
                else
                {
                    bool srcLandscape = form.PointWidth > form.PointHeight;
                    pw = (autoOrientCheck.Checked && srcLandscape ? Math.Max(targetWmm, targetHmm) : targetWmm) * mmToPt;
                    ph = (autoOrientCheck.Checked && srcLandscape ? Math.Min(targetWmm, targetHmm) : targetHmm) * mmToPt;
                    if (autoOrientCheck.Checked && !srcLandscape && pw > ph) (pw, ph) = (ph, pw);
                    scale = Math.Min(pw / form.PointWidth, ph / form.PointHeight);
                }

                var page = outDoc.AddPage();
                page.Width = XUnit.FromPoint(pw);
                page.Height = XUnit.FromPoint(ph);

                double dw = form.PointWidth * scale;
                double dh = form.PointHeight * scale;
                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawImage(form, (pw - dw) / 2.0, (ph - dh) / 2.0, dw, dh);
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("ResizePdf", usePercent ? $"Đã co giãn {percent}% -> '{saveDlg.FileName}'" : $"Đã đổi khổ giấy {targetWmm}x{targetHmm}mm -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã đổi khổ giấy thành công -> \"{Path.GetFileName(saveDlg.FileName)}\".", "Đổi khổ giấy", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ResizePdf", "Đổi khổ giấy thất bại", ex);
            MessageBox.Show(this, $"Đổi khổ giấy thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 29. Chèn dòng kẻ / Ô lưới cho trang ghi chú (Ruled / Grid Paper)
    // ---------------------------------------------------------------
    private void AddRuledOrGridLines()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chèn dòng kẻ / ô lưới.", "Dòng kẻ & Ô lưới", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Chèn dòng kẻ / Ô lưới ghi chú",
            Width = 390,
            Height = 270,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };
        layout.Controls.Add(new Label { Text = "Kiểu kẻ:", AutoSize = true });
        var styleCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, Margin = new Padding(0, 4, 0, 10) };
        styleCombo.Items.AddRange(new object[] { "Dòng kẻ ngang (Lined Paper)", "Ô ly vuông (Grid Paper)", "Lưới chấm bi (Dot Grid)" });
        styleCombo.SelectedIndex = 0;
        layout.Controls.Add(styleCombo);

        var row = new FlowLayoutPanel { Width = 340, Height = 32, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        row.Controls.Add(new Label { Text = "Khoảng cách dòng/ô (mm):", AutoSize = true, Padding = new Padding(0, 5, 8, 0) });
        var spacingNum = new NumericUpDown { Minimum = 4, Maximum = 20, Value = 8, Width = 70 };
        row.Controls.Add(spacingNum);
        layout.Controls.Add(row);

        layout.Controls.Add(new Label { Text = "Phạm vi áp dụng:", AutoSize = true });
        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, Margin = new Padding(0, 4, 0, 12) };
        scopeCombo.Items.AddRange(new object[] { "Chỉ các trang trắng", $"Tất cả {_pageCount} trang", $"Chỉ trang đang xem (Trang {_selectedPage})" });
        scopeCombo.SelectedIndex = 0;
        layout.Controls.Add(scopeCombo);

        var btns = new FlowLayoutPanel { Width = 340, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Áp dụng & Lưu...", 136, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã kẻ dòng / ô lưới",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_ke_dong.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            int style = styleCombo.SelectedIndex;
            int scope = scopeCombo.SelectedIndex;
            double stepPt = (double)spacingNum.Value * 72.0 / 25.4;
            double marginPt = 28;
            var pen = new XPen(XColor.FromArgb(205, 213, 225), 0.55);
            var dotBrush = new XSolidBrush(XColor.FromArgb(180, 190, 205));

            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            int applied = 0;

            for (int i = 0; i < doc.PageCount; i++)
            {
                bool apply = scope switch
                {
                    1 => true,
                    2 => (i + 1) == _selectedPage,
                    _ => false,
                };

                if (scope == 0)
                {
                    var sz = _document.PageSizes[i];
                    int wPx = Math.Clamp((int)Math.Round(sz.Width / 72.0 * 50.0), 80, 400);
                    int hPx = Math.Clamp((int)Math.Round(sz.Height / 72.0 * 50.0), 80, 600);
                    using var bmp = (Bitmap)_document.Render(i, wPx, hPx, 50, 50, false);
                    apply = IsBitmapBlank(bmp);
                }

                if (!apply) continue;

                var page = doc.Pages[i];
                double pw = page.Width.Point;
                double ph = page.Height.Point;
                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Prepend);

                if (style == 0) // Lined
                {
                    for (double y = marginPt + stepPt; y <= ph - marginPt; y += stepPt)
                    {
                        gfx.DrawLine(pen, marginPt, y, pw - marginPt, y);
                    }
                }
                else if (style == 1) // Grid
                {
                    for (double y = marginPt; y <= ph - marginPt; y += stepPt)
                    {
                        gfx.DrawLine(pen, marginPt, y, pw - marginPt, y);
                    }
                    for (double x = marginPt; x <= pw - marginPt; x += stepPt)
                    {
                        gfx.DrawLine(pen, x, marginPt, x, ph - marginPt);
                    }
                }
                else // Dot grid
                {
                    for (double y = marginPt; y <= ph - marginPt; y += stepPt)
                    {
                        for (double x = marginPt; x <= pw - marginPt; x += stepPt)
                        {
                            gfx.DrawEllipse(dotBrush, x - 0.8, y - 0.8, 1.6, 1.6);
                        }
                    }
                }
                applied++;
            }

            doc.Save(saveDlg.FileName);
            AppLogger.Info("RuledGrid", $"Đã kẻ dòng/ô lưới {applied} trang -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã áp dụng kẻ dòng/ô lưới cho {applied} trang và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Dòng kẻ & Ô lưới", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("RuledGrid", "Chèn dòng kẻ thất bại", ex);
            MessageBox.Show(this, $"Thao tác thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 30. Tách PDF theo Từ khoá trên trang (Split by Keyword)
    // ---------------------------------------------------------------
    private void SplitByKeyword()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Cần mở tệp PDF có ít nhất 2 trang để tách theo từ khoá.", "Tách theo từ khoá", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? keyword = PromptInput("Tách PDF theo Từ khoá", "Nhập từ khoá đánh dấu trang bắt đầu mỗi tệp mới (vd: HÓA ĐƠN, CHƯƠNG):", "CHƯƠNG");
        if (string.IsNullOrWhiteSpace(keyword)) return;
        keyword = keyword.Trim();

        var splitStarts = new List<int>();
        Cursor = Cursors.WaitCursor;
        try
        {
            for (int i = 0; i < _pageCount; i++)
            {
                string txt = _document.GetPdfText(i) ?? string.Empty;
                if (txt.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    splitStarts.Add(i);
                }
            }
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        if (splitStarts.Count == 0)
        {
            MessageBox.Show(this, $"Không tìm thấy từ khoá \"{keyword}\" trong lớp văn bản của tệp PDF này.", "Tách theo từ khoá", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (splitStarts[0] != 0) splitStarts.Insert(0, 0);

        using var folderDlg = new FolderBrowserDialog { Description = $"Tìm thấy {splitStarts.Count} phần. Chọn thư mục lưu các tệp PDF" };
        if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            string baseName = Path.GetFileNameWithoutExtension(_filePath);
            int created = 0;

            for (int k = 0; k < splitStarts.Count; k++)
            {
                int start = splitStarts[k];
                int end = (k + 1 < splitStarts.Count) ? splitStarts[k + 1] - 1 : src.PageCount - 1;
                if (end < start) continue;

                using var outDoc = new SharpPdfDocument();
                for (int p = start; p <= end; p++) outDoc.AddPage(src.Pages[p]);
                string outPath = Path.Combine(folderDlg.SelectedPath, $"{baseName}_kw_{k + 1:D2}.pdf");
                outDoc.Save(outPath);
                created++;
            }

            AppLogger.Info("SplitKeyword", $"Đã tách {created} tệp theo từ khoá '{keyword}' -> '{folderDlg.SelectedPath}'");
            MessageBox.Show(this, $"Đã tách thành {created} tệp PDF theo từ khoá \"{keyword}\" trong:\n{folderDlg.SelectedPath}", "Tách theo từ khoá", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SplitKeyword", "Tách theo từ khoá thất bại", ex);
            MessageBox.Show(this, $"Tách theo từ khoá thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 31. Thay thế trang chỉ định bằng tệp PDF khác (Replace Pages)
    // ---------------------------------------------------------------
    private void ReplacePagesFromPdf(int? defaultPage = null)
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi thay thế trang.", "Thay thế trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string initialRange = (defaultPage ?? _selectedPage).ToString();
        string? rangeInput = PromptInput("Thay thế trang", $"Nhập trang hoặc khoảng trang cần thay thế (1 – {_pageCount}, vd: 3 hoặc 3-5):", initialRange);
        if (string.IsNullOrWhiteSpace(rangeInput)) return;

        int startPage, endPage;
        string trimmed = rangeInput.Trim();
        int dash = trimmed.IndexOf('-');
        if (dash < 0)
        {
            if (!int.TryParse(trimmed, out startPage) || startPage < 1 || startPage > _pageCount)
            {
                MessageBox.Show(this, "Số trang không hợp lệ.", "Thay thế trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            endPage = startPage;
        }
        else
        {
            if (!int.TryParse(trimmed[..dash].Trim(), out startPage) ||
                !int.TryParse(trimmed[(dash + 1)..].Trim(), out endPage))
            {
                MessageBox.Show(this, "Khoảng trang không hợp lệ.", "Thay thế trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (startPage > endPage) (startPage, endPage) = (endPage, startPage);
            startPage = Math.Clamp(startPage, 1, _pageCount);
            endPage = Math.Clamp(endPage, 1, _pageCount);
        }

        using var openDlg = new OpenFileDialog
        {
            Title = startPage == endPage
                ? $"Chọn tệp PDF dùng để thay thế cho Trang {startPage}"
                : $"Chọn tệp PDF dùng để thay thế cho Trang {startPage}–{endPage}",
            Filter = "Tệp PDF (*.pdf)|*.pdf",
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi thay thế trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_thay_trang.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var baseDoc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var repDoc = SharpPdfReader.Open(openDlg.FileName, SharpPdfOpenMode.Import);
            using var outDoc = new SharpPdfDocument();

            for (int i = 0; i < startPage - 1; i++) outDoc.AddPage(baseDoc.Pages[i]);
            for (int k = 0; k < repDoc.PageCount; k++) outDoc.AddPage(repDoc.Pages[k]);
            for (int i = endPage; i < baseDoc.PageCount; i++) outDoc.AddPage(baseDoc.Pages[i]);

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("ReplacePages", $"Đã thay thế trang {startPage}-{endPage} bằng '{openDlg.FileName}' ({repDoc.PageCount} trang) -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã thay thế thành công và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Thay thế trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ReplacePages", "Thay thế trang thất bại", ex);
            MessageBox.Show(this, $"Thay thế trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 32. Chuyển PDF sang PDF Trắng-Đen thuần để in (Grayscale Print PDF)
    // ---------------------------------------------------------------
    private void ConvertToGrayscalePrintPdf()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chuyển sang Trắng-Đen.", "PDF Trắng-Đen", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Chuyển sang PDF Trắng-Đen (Chuẩn in Laser / Photocopy)",
            Width = 400,
            Height = 230,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };
        layout.Controls.Add(new Label { Text = "Chế độ màu:", AutoSize = true });
        var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 350, Margin = new Padding(0, 4, 0, 10) };
        modeCombo.Items.AddRange(new object[]
        {
            "Thang xám chuẩn (Grayscale)",
            "Đen trắng nét đậm (Adaptive Threshold — siêu nét chữ scan)",
        });
        modeCombo.SelectedIndex = 0;
        layout.Controls.Add(modeCombo);

        layout.Controls.Add(new Label { Text = "Độ phân giải in (DPI):", AutoSize = true });
        var dpiCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 350, Margin = new Padding(0, 4, 0, 14) };
        dpiCombo.Items.AddRange(new object[] { "150 DPI (Nhẹ dung lượng)", "200 DPI (Cân bằng)", "300 DPI (Sắc nét in ấn)" });
        dpiCombo.SelectedIndex = 1;
        layout.Controls.Add(dpiCombo);

        var btns = new FlowLayoutPanel { Width = 350, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Chuyển & Lưu...", 136, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF Trắng-Đen chuẩn in",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_trang_den.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        float dpi = dpiCombo.SelectedIndex switch { 0 => 150f, 2 => 300f, _ => 200f };
        bool monochrome = modeCombo.SelectedIndex == 1;

        Cursor = Cursors.WaitCursor;
        try
        {
            using var outDoc = new SharpPdfDocument();
            for (int i = 0; i < _pageCount; i++)
            {
                var sz = _document.PageSizes[i];
                int wPx = Math.Max(100, (int)Math.Round(sz.Width / 72f * dpi));
                int hPx = Math.Max(100, (int)Math.Round(sz.Height / 72f * dpi));

                using var bmp = (Bitmap)_document.Render(i, wPx, hPx, dpi, dpi, false);
                using var ms = new MemoryStream();
                if (monochrome)
                {
                    bmp.Save(ms, ImageFormat.Png);
                    using var gray = Cv.Cv2.ImDecode(ms.ToArray(), Cv.ImreadModes.Grayscale);
                    using var bin = new CvMat();
                    Cv.Cv2.AdaptiveThreshold(gray, bin, 255, Cv.AdaptiveThresholdTypes.GaussianC, Cv.ThresholdTypes.Binary, 31, 12);
                    ms.SetLength(0);
                    Cv.Cv2.ImEncode(".png", bin, out byte[] pngBytes);
                    ms.Write(pngBytes, 0, pngBytes.Length);
                    ms.Position = 0;
                }
                else
                {
                    bmp.Save(ms, ImageFormat.Png);
                    using var gray = Cv.Cv2.ImDecode(ms.ToArray(), Cv.ImreadModes.Grayscale);
                    ms.SetLength(0);
                    Cv.Cv2.ImEncode(".jpg", gray, out byte[] jpgBytes, new[] { new Cv.ImageEncodingParam(Cv.ImwriteFlags.JpegQuality, 82) });
                    ms.Write(jpgBytes, 0, jpgBytes.Length);
                    ms.Position = 0;
                }

                var page = outDoc.AddPage();
                page.Width = XUnit.FromPoint(sz.Width);
                page.Height = XUnit.FromPoint(sz.Height);
                using var ximg = XImage.FromStream(ms);
                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawImage(ximg, 0, 0, sz.Width, sz.Height);
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("GrayscalePdf", $"Đã xuất PDF Trắng-Đen ({dpi} DPI, mono={monochrome}) -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã tạo PDF Trắng-Đen thành công -> \"{Path.GetFileName(saveDlg.FileName)}\".", "PDF Trắng-Đen", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("GrayscalePdf", "Chuyển PDF Trắng-Đen thất bại", ex);
            MessageBox.Show(this, $"Thao tác thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    // ---------------------------------------------------------------
    // 33. In Nhãn / Tem hàng loạt từ CSV (Mail Merge Label Print)
    // ---------------------------------------------------------------
    private void GenerateLabelsFromCsv()
    {
        using var openDlg = new OpenFileDialog
        {
            Title = "Chọn tệp CSV chứa danh sách nhãn / tem (UTF-8)",
            Filter = "Tệp CSV (*.csv)|*.csv|Tệp văn bản (*.txt)|*.txt",
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK) return;

        var rows = new List<string[]>();
        try
        {
            foreach (string raw in File.ReadAllLines(openDlg.FileName))
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                char sep = raw.Contains(';') && !raw.Contains(',') ? ';' : ',';
                var cols = raw.Split(sep).Select(c => c.Trim().Trim('"')).ToArray();
                if (cols.Any(c => !string.IsNullOrWhiteSpace(c))) rows.Add(cols);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không đọc được tệp CSV:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (rows.Count == 0)
        {
            MessageBox.Show(this, "Tệp CSV không có dữ liệu hợp lệ.", "In Nhãn CSV", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"In Nhãn / Tem từ CSV ({rows.Count} dòng)",
            Width = 390,
            Height = 250,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };
        layout.Controls.Add(new Label { Text = "Bố cục lưới nhãn trên tờ A4:", AutoSize = true });
        var gridCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, Margin = new Padding(0, 4, 0, 10) };
        gridCombo.Items.AddRange(new object[]
        {
            "2 × 5 (10 nhãn / tờ A4)",
            "3 × 7 (21 nhãn / tờ A4)",
            "2 × 4 (8 nhãn / tờ A4)",
        });
        gridCombo.SelectedIndex = 0;
        layout.Controls.Add(gridCombo);

        var skipHeaderCheck = new CheckBox { Text = "Bỏ qua dòng đầu tiên (Dòng tiêu đề cột)", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 6) };
        var borderCheck = new CheckBox { Text = "Vẽ đường viền cắt từng nhãn", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 14) };
        layout.Controls.Add(skipHeaderCheck);
        layout.Controls.Add(borderCheck);

        var btns = new FlowLayoutPanel { Width = 340, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Tạo PDF Nhãn...", 136, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var dataRows = skipHeaderCheck.Checked && rows.Count > 1 ? rows.Skip(1).ToList() : rows;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF Nhãn / Tem",
            FileName = $"{Path.GetFileNameWithoutExtension(openDlg.FileName)}_nhan.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            (int colsN, int rowsN) = gridCombo.SelectedIndex switch
            {
                1 => (3, 7),
                2 => (2, 4),
                _ => (2, 5),
            };
            int perPage = colsN * rowsN;
            bool drawBorder = borderCheck.Checked;

            using var outDoc = new SharpPdfDocument();
            var titleFont = new XFont("Arial", 10.5, XFontStyleEx.Bold);
            var bodyFont = new XFont("Arial", 9, XFontStyleEx.Regular);
            var brush = new XSolidBrush(XColor.FromArgb(30, 30, 30));
            var pen = new XPen(XColor.FromArgb(180, 180, 180), 0.6) { DashStyle = XDashStyle.Dash };

            for (int start = 0; start < dataRows.Count; start += perPage)
            {
                var page = outDoc.AddPage();
                page.Size = PageSize.A4;
                double pw = page.Width.Point;
                double ph = page.Height.Point;
                double margin = 24;
                double gap = 8;
                double cellW = (pw - margin * 2 - gap * (colsN - 1)) / colsN;
                double cellH = (ph - margin * 2 - gap * (rowsN - 1)) / rowsN;

                using var gfx = XGraphics.FromPdfPage(page);
                for (int k = 0; k < perPage && start + k < dataRows.Count; k++)
                {
                    int r = k / colsN;
                    int c = k % colsN;
                    double cx = margin + c * (cellW + gap);
                    double cy = margin + r * (cellH + gap);

                    if (drawBorder) gfx.DrawRectangle(pen, cx, cy, cellW, cellH);

                    var item = dataRows[start + k];
                    double textY = cy + 10;
                    if (item.Length > 0)
                    {
                        gfx.DrawString(item[0], titleFont, brush, new XRect(cx + 8, textY, cellW - 16, 18), XStringFormats.TopLeft);
                        textY += 18;
                    }
                    for (int f = 1; f < item.Length && textY + 14 < cy + cellH - 6; f++)
                    {
                        if (string.IsNullOrWhiteSpace(item[f])) continue;
                        gfx.DrawString(item[f], bodyFont, brush, new XRect(cx + 8, textY, cellW - 16, 15), XStringFormats.TopLeft);
                        textY += 14;
                    }
                }
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("CsvLabels", $"Đã tạo {dataRows.Count} nhãn ({outDoc.PageCount} tờ) -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã tạo {dataRows.Count} nhãn trên {outDoc.PageCount} trang -> \"{Path.GetFileName(saveDlg.FileName)}\".", "In Nhãn CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("CsvLabels", "Tạo PDF nhãn từ CSV thất bại", ex);
            MessageBox.Show(this, $"Tạo PDF nhãn thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
