using System.Drawing.Imaging;
using PdfSharp;
using PdfSharp.Drawing;
using Cv = OpenCvSharp;
using CvMat = OpenCvSharp.Mat;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfPage = PdfSharp.Pdf.PdfPage;

namespace PdfLiteTool;

public partial class MainForm
{
    private sealed class ImageConvertItem
    {
        public string FilePath { get; init; } = "";
        public int RotationDegrees { get; set; } // 0, 90, 180, 270
    }

    private sealed class ImageConvertOptions
    {
        public List<ImageConvertItem> Items { get; init; } = new();
        public int PageSizeIndex { get; init; } // 0=A4 Auto, 1=A4 Portrait, 2=A4 Landscape, 3=Letter, 4=Original
        public int MarginIndex { get; init; }   // 0=0mm, 1=8mm, 2=15mm
        public int PerPage { get; init; }       // 1, 2, 4
        public int? JpegQuality { get; init; }  // null = original, else 90/75/55
        public bool ScanEnhance { get; init; }
    }

    private void ConvertImagesToPdf(string[]? initialFiles = null)
    {
        string[] selectedFiles;
        if (initialFiles is { Length: > 0 })
        {
            selectedFiles = initialFiles;
        }
        else
        {
            using var openDlg = new OpenFileDialog
            {
                Filter = "Tệp ảnh (*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif",
                Title = "Chọn ảnh cần chuyển thành PDF",
                Multiselect = true,
            };
            if (openDlg.ShowDialog(this) != DialogResult.OK || openDlg.FileNames.Length == 0) return;
            selectedFiles = openDlg.FileNames;
        }

        var opts = PromptForImageConvertOptions(selectedFiles);
        if (opts == null || opts.Items.Count == 0) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF",
            FileName = "anh_sang_pdf.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        BeginProgress($"Ảnh → PDF ({opts.Items.Count} ảnh)...", opts.Items.Count);
        AppLogger.Info("ImagesToPdf", $"Bắt đầu chuyển {opts.Items.Count} ảnh sang '{saveDlg.FileName}' (perPage={opts.PerPage}, scanEnhance={opts.ScanEnhance})");
        try
        {
            BuildPdfFromImages(opts, saveDlg.FileName);
            ReportProgress(opts.Items.Count, opts.Items.Count, "Hoàn tất tạo PDF");
            AppLogger.Info("ImagesToPdf", $"Thành công: '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã tạo PDF từ {opts.Items.Count} ảnh:\n{saveDlg.FileName}", "Ảnh → PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ImagesToPdf", $"Thất bại khi tạo '{saveDlg.FileName}'", ex);
            MessageBox.Show(this, $"Chuyển ảnh sang PDF thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    private ImageConvertOptions? PromptForImageConvertOptions(string[] initialFiles)
    {
        var items = initialFiles.Select(f => new ImageConvertItem { FilePath = f }).ToList();

        using var dlg = new Form
        {
            Text = "Chuyển Ảnh → PDF (Tuỳ chọn nâng cao)",
            Width = 860,
            Height = 560,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var listBox = new ListBox
        {
            Dock = DockStyle.Left,
            Width = 220,
            IntegralHeight = false,
        };

        var previewBox = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = UiTheme.CanvasBg,
        };

        var settingsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 260,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(12),
            BackColor = UiTheme.SurfaceAlt,
        };

        var actionRow = new FlowLayoutPanel
        {
            Width = 232,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 0, 0, 10),
        };
        var addBtn = new Button { Text = "+ Thêm", Width = 72 };
        var upBtn = new Button { Text = "↑", Width = 36 };
        var downBtn = new Button { Text = "↓", Width = 36 };
        var rotLeftBtn = new Button { Text = "⟲", Width = 36 };
        var rotRightBtn = new Button { Text = "⟳", Width = 36 };
        var removeBtn = new Button { Text = "Xoá", Width = 64 };
        actionRow.Controls.AddRange(new Control[] { addBtn, upBtn, downBtn, rotLeftBtn, rotRightBtn, removeBtn });

        var pageSizeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 232, Margin = new Padding(0, 4, 0, 8) };
        pageSizeCombo.Items.AddRange(new object[] { "A4 (Tự động Dọc/Ngang)", "A4 Dọc", "A4 Ngang", "Letter", "Kích thước gốc của ảnh" });
        pageSizeCombo.SelectedIndex = 0;

        var marginCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 232, Margin = new Padding(0, 4, 0, 8) };
        marginCombo.Items.AddRange(new object[] { "Không lề (0 mm)", "Lề hẹp (8 mm)", "Lề chuẩn (15 mm)" });
        marginCombo.SelectedIndex = 1;

        var perPageCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 232, Margin = new Padding(0, 4, 0, 8) };
        perPageCombo.Items.AddRange(new object[] { "1 ảnh / trang", "2 ảnh / trang", "4 ảnh / trang (2×2)" });
        perPageCombo.SelectedIndex = 0;

        var qualityCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 232, Margin = new Padding(0, 4, 0, 10) };
        qualityCombo.Items.AddRange(new object[] { "Gốc (không nén lại)", "Chất lượng cao (90%)", "Cân bằng (75%)", "Siêu nhẹ (55%)" });
        qualityCombo.SelectedIndex = 2;

        var scanCheck = new CheckBox
        {
            Text = "Làm sạch nền như máy Scan\n(khử bóng + tăng tương phản)",
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 8),
        };

        settingsPanel.Controls.Add(new Label { Text = "Chỉnh sửa danh sách:", AutoSize = true, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) });
        settingsPanel.Controls.Add(actionRow);
        settingsPanel.Controls.Add(new Label { Text = "Khổ giấy:", AutoSize = true });
        settingsPanel.Controls.Add(pageSizeCombo);
        settingsPanel.Controls.Add(new Label { Text = "Căn lề:", AutoSize = true });
        settingsPanel.Controls.Add(marginCombo);
        settingsPanel.Controls.Add(new Label { Text = "Bố cục:", AutoSize = true });
        settingsPanel.Controls.Add(perPageCombo);
        settingsPanel.Controls.Add(new Label { Text = "Chất lượng / Nén ảnh:", AutoSize = true });
        settingsPanel.Controls.Add(qualityCombo);
        settingsPanel.Controls.Add(scanCheck);

        void UpdatePreview()
        {
            previewBox.Image?.Dispose();
            previewBox.Image = null;
            if (listBox.SelectedIndex < 0 || listBox.SelectedIndex >= items.Count) return;

            var item = items[listBox.SelectedIndex];
            try
            {
                var img = Image.FromFile(item.FilePath);
                ApplyRotation(img, item.RotationDegrees);
                previewBox.Image = img;
            }
            catch
            {
                // Bỏ qua lỗi đọc ảnh xem trước.
            }
        }

        void RefreshList(int selectIndex)
        {
            listBox.Items.Clear();
            foreach (var it in items)
            {
                var rot = it.RotationDegrees == 0 ? "" : $" ({it.RotationDegrees}°)";
                listBox.Items.Add(Path.GetFileName(it.FilePath) + rot);
            }
            if (items.Count > 0) listBox.SelectedIndex = Math.Clamp(selectIndex, 0, items.Count - 1);
            else UpdatePreview();
        }

        listBox.SelectedIndexChanged += (_, _) => UpdatePreview();

        addBtn.Click += (_, _) =>
        {
            using var addDlg = new OpenFileDialog
            {
                Filter = "Tệp ảnh (*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif",
                Title = "Thêm ảnh vào danh sách",
                Multiselect = true,
            };
            if (addDlg.ShowDialog(dlg) != DialogResult.OK) return;
            foreach (var f in addDlg.FileNames) items.Add(new ImageConvertItem { FilePath = f });
            RefreshList(items.Count - 1);
        };
        upBtn.Click += (_, _) =>
        {
            int i = listBox.SelectedIndex;
            if (i > 0) { (items[i - 1], items[i]) = (items[i], items[i - 1]); RefreshList(i - 1); }
        };
        downBtn.Click += (_, _) =>
        {
            int i = listBox.SelectedIndex;
            if (i >= 0 && i < items.Count - 1) { (items[i + 1], items[i]) = (items[i], items[i + 1]); RefreshList(i + 1); }
        };
        rotLeftBtn.Click += (_, _) =>
        {
            int i = listBox.SelectedIndex;
            if (i >= 0) { items[i].RotationDegrees = (items[i].RotationDegrees + 270) % 360; RefreshList(i); }
        };
        rotRightBtn.Click += (_, _) =>
        {
            int i = listBox.SelectedIndex;
            if (i >= 0) { items[i].RotationDegrees = (items[i].RotationDegrees + 90) % 360; RefreshList(i); }
        };
        removeBtn.Click += (_, _) =>
        {
            int i = listBox.SelectedIndex;
            if (i < 0 || items.Count <= 1) return;
            items.RemoveAt(i);
            RefreshList(Math.Min(i, items.Count - 1));
        };

        var bottomPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 8, 12, 8),
        };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84 };
        var okBtn = new Button { Text = "Tạo PDF...", DialogResult = DialogResult.OK, Width = 112 };
        bottomPanel.Controls.Add(cancelBtn);
        bottomPanel.Controls.Add(okBtn);

        dlg.Controls.Add(previewBox);
        dlg.Controls.Add(settingsPanel);
        dlg.Controls.Add(listBox);
        dlg.Controls.Add(bottomPanel);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        RefreshList(0);

        try
        {
            if (dlg.ShowDialog(this) != DialogResult.OK) return null;
            return new ImageConvertOptions
            {
                Items = items,
                PageSizeIndex = pageSizeCombo.SelectedIndex,
                MarginIndex = marginCombo.SelectedIndex,
                PerPage = perPageCombo.SelectedIndex switch { 1 => 2, 2 => 4, _ => 1 },
                JpegQuality = qualityCombo.SelectedIndex switch { 1 => 90, 2 => 75, 3 => 55, _ => null },
                ScanEnhance = scanCheck.Checked,
            };
        }
        finally
        {
            previewBox.Image?.Dispose();
        }
    }

    private void BuildPdfFromImages(ImageConvertOptions opts, string outPath)
    {
        const double mmToPt = 72.0 / 25.4;
        double marginPt = opts.MarginIndex switch { 1 => 8 * mmToPt, 2 => 15 * mmToPt, _ => 0 };

        using var output = new SharpPdfDocument();

        for (int i = 0; i < opts.Items.Count; i += opts.PerPage)
        {
            var chunk = opts.Items.Skip(i).Take(opts.PerPage).ToList();
            var prepared = new List<(MemoryStream Stream, XImage Img)>();

            try
            {
                foreach (var item in chunk)
                {
                    var ms = PrepareImageStream(item, opts.ScanEnhance, opts.JpegQuality);
                    prepared.Add((ms, XImage.FromStream(ms)));
                }

                var page = CreateTargetPage(output, opts.PageSizeIndex, opts.PerPage, prepared[0].Img);
                using var gfx = XGraphics.FromPdfPage(page);

                double usableW = Math.Max(40, page.Width.Point - marginPt * 2);
                double usableH = Math.Max(40, page.Height.Point - marginPt * 2);
                double gap = opts.PerPage > 1 ? 6 * mmToPt : 0;

                int cols = opts.PerPage == 4 ? 2 : (opts.PerPage == 2 && page.Width.Point > page.Height.Point ? 2 : 1);
                int rows = (int)Math.Ceiling(opts.PerPage / (double)cols);
                double cellW = (usableW - gap * (cols - 1)) / cols;
                double cellH = (usableH - gap * (rows - 1)) / rows;

                for (int idx = 0; idx < prepared.Count; idx++)
                {
                    int col = idx % cols;
                    int row = idx / cols;
                    double cellX = marginPt + col * (cellW + gap);
                    double cellY = marginPt + row * (cellH + gap);

                    var xImg = prepared[idx].Img;
                    double scale = Math.Min(cellW / xImg.PointWidth, cellH / xImg.PointHeight);
                    double drawW = xImg.PointWidth * scale;
                    double drawH = xImg.PointHeight * scale;
                    double x = cellX + (cellW - drawW) / 2;
                    double y = cellY + (cellH - drawH) / 2;
                    gfx.DrawImage(xImg, x, y, drawW, drawH);
                }
            }
            finally
            {
                foreach (var (ms, xImg) in prepared)
                {
                    xImg.Dispose();
                    ms.Dispose();
                }
            }
        }

        output.Save(outPath);
    }

    private static SharpPdfPage CreateTargetPage(SharpPdfDocument doc, int pageSizeIndex, int perPage, XImage firstImg)
    {
        var page = doc.AddPage();
        if (perPage == 1 && pageSizeIndex == 4)
        {
            page.Width = XUnit.FromPoint(firstImg.PointWidth);
            page.Height = XUnit.FromPoint(firstImg.PointHeight);
            return page;
        }

        page.Size = pageSizeIndex == 3 ? PageSize.Letter : PageSize.A4;
        if (pageSizeIndex == 2 || (pageSizeIndex == 0 && perPage == 1 && firstImg.PointWidth > firstImg.PointHeight))
        {
            page.Orientation = PageOrientation.Landscape;
        }
        return page;
    }

    private static MemoryStream PrepareImageStream(ImageConvertItem item, bool scanEnhance, int? jpegQuality)
    {
        using var srcBmp = new Bitmap(item.FilePath);
        ApplyRotation(srcBmp, item.RotationDegrees);

        Bitmap working = srcBmp;
        Bitmap? enhanced = null;

        if (scanEnhance)
        {
            using var rawMs = new MemoryStream();
            srcBmp.Save(rawMs, ImageFormat.Png);
            using var mat = Cv.Cv2.ImDecode(rawMs.ToArray(), Cv.ImreadModes.Grayscale);
            using var noShadow = RemoveShadow(mat);
            using var clahe = Cv.Cv2.CreateCLAHE(2.0, new Cv.Size(8, 8));
            using var crisp = new CvMat();
            clahe.Apply(noShadow, crisp);
            Cv.Cv2.ImEncode(".png", crisp, out byte[] pngBytes);
            using var enhMs = new MemoryStream(pngBytes);
            enhanced = new Bitmap(enhMs);
            working = enhanced;
        }

        try
        {
            var outMs = new MemoryStream();
            if (jpegQuality.HasValue)
            {
                var encoder = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using var ep = new EncoderParameters(1);
                ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)jpegQuality.Value);
                working.Save(outMs, encoder, ep);
            }
            else
            {
                working.Save(outMs, ImageFormat.Png);
            }
            outMs.Position = 0;
            return outMs;
        }
        finally
        {
            enhanced?.Dispose();
        }
    }

    private static void ApplyRotation(Image img, int degrees)
    {
        var flip = degrees switch
        {
            90 => RotateFlipType.Rotate90FlipNone,
            180 => RotateFlipType.Rotate180FlipNone,
            270 => RotateFlipType.Rotate270FlipNone,
            _ => RotateFlipType.RotateNoneFlipNone,
        };
        if (flip != RotateFlipType.RotateNoneFlipNone) img.RotateFlip(flip);
    }
}
