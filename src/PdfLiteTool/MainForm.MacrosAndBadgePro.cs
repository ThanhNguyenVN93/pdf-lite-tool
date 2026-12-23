using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json;
using PdfiumViewer;
using PdfSharp.Drawing;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private static readonly string MacrosJsonPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "macros.json");

    private sealed class WorkflowMacroPreset
    {
        public string Name { get; set; } = "";
        public bool Compress { get; set; } = true;
        public int JpegQuality { get; set; } = 70;
        public bool AddStamp { get; set; }
        public string StampText { get; set; } = "BẢN SAO";
        public bool AddWatermark { get; set; }
        public string WatermarkText { get; set; } = "CONFIDENTIAL";
        public bool AddPageNumbers { get; set; }
        public bool CleanMetadata { get; set; }
    }

    // ---------------------------------------------------------------
    // 3. Trình Lưu Quy trình 1-Bấm (Workflow Macro Presets)
    // ---------------------------------------------------------------
    private void OpenWorkflowMacrosDialog()
    {
        var macros = LoadWorkflowMacros();

        using var dlg = new Form
        {
            Text = "Quy trình 1-Bấm (Workflow Macro Presets)",
            Width = 760,
            Height = 480,
            MinimumSize = new Size(660, 420),
            StartPosition = FormStartPosition.CenterParent,
        };

        var leftPanel = new Panel { Dock = DockStyle.Left, Width = 300, Padding = new Padding(12), BackColor = UiTheme.SurfaceAlt };
        var listLabel = new Label { Text = "DANH SÁCH QUY TRÌNH ĐÃ LƯU", Dock = DockStyle.Top, Height = 24, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        var macroList = new ListBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5f) };
        var leftBtns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38, FlowDirection = FlowDirection.LeftToRight };
        var addBtn = new Button { Text = "+ Tạo mới", Width = 88, Height = 28 };
        var delBtn = new Button { Text = "Xoá", Width = 70, Height = 28 };
        leftBtns.Controls.AddRange(new Control[] { addBtn, delBtn });
        leftPanel.Controls.Add(macroList);
        leftPanel.Controls.Add(listLabel);
        leftPanel.Controls.Add(leftBtns);

        var rightFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
            AutoScroll = true,
        };

        rightFlow.Controls.Add(new Label { Text = "Tên quy trình:", AutoSize = true });
        var nameBox = new TextBox { Width = 385, Margin = new Padding(0, 2, 0, 8) };
        var chkCompress = new CheckBox { Text = "Nén dung lượng PDF (70% JPEG)", AutoSize = true };
        var chkCleanMeta = new CheckBox { Text = "Làm sạch siêu dữ liệu ẩn (Metadata)", AutoSize = true };
        var chkPageNum = new CheckBox { Text = "Đánh số trang tự động (góc dưới phải)", AutoSize = true };
        var chkStamp = new CheckBox { Text = "Đóng dấu văn bản:", AutoSize = true };
        var stampBox = new TextBox { Width = 385, Text = "BẢN SAO", Margin = new Padding(18, 2, 0, 6) };
        var chkWm = new CheckBox { Text = "Chèn Watermark chữ:", AutoSize = true };
        var wmBox = new TextBox { Width = 385, Text = "CONFIDENTIAL", Margin = new Padding(18, 2, 0, 12) };

        var savePresetBtn = new Button { Text = "💾 Lưu thay đổi Preset", Width = 165, Height = 30, Margin = new Padding(0, 0, 0, 12) };

        var runRow = new FlowLayoutPanel { Width = 400, Height = 40, FlowDirection = FlowDirection.LeftToRight };
        var runCurrentBtn = new Button { Text = "▶ Chạy trên PDF đang mở", Width = 185, Height = 34 };
        var runFolderBtn = new Button { Text = "📁 Chạy trên cả thư mục...", Width = 190, Height = 34 };
        runRow.Controls.AddRange(new Control[] { runCurrentBtn, runFolderBtn });

        rightFlow.Controls.AddRange(new Control[]
        {
            nameBox, chkCompress, chkCleanMeta, chkPageNum,
            chkStamp, stampBox, chkWm, wmBox,
            savePresetBtn, runRow
        });

        void RefreshList(int selIdx = 0)
        {
            macroList.Items.Clear();
            foreach (var m in macros) macroList.Items.Add(m.Name);
            if (macros.Count > 0) macroList.SelectedIndex = Math.Clamp(selIdx, 0, macros.Count - 1);
        }

        void BindSelected()
        {
            int idx = macroList.SelectedIndex;
            if (idx < 0 || idx >= macros.Count) return;
            var m = macros[idx];
            nameBox.Text = m.Name;
            chkCompress.Checked = m.Compress;
            chkCleanMeta.Checked = m.CleanMetadata;
            chkPageNum.Checked = m.AddPageNumbers;
            chkStamp.Checked = m.AddStamp;
            stampBox.Text = m.StampText;
            chkWm.Checked = m.AddWatermark;
            wmBox.Text = m.WatermarkText;
        }

        WorkflowMacroPreset ReadFromUi() => new()
        {
            Name = string.IsNullOrWhiteSpace(nameBox.Text) ? "Quy trình mới" : nameBox.Text.Trim(),
            Compress = chkCompress.Checked,
            JpegQuality = 70,
            CleanMetadata = chkCleanMeta.Checked,
            AddPageNumbers = chkPageNum.Checked,
            AddStamp = chkStamp.Checked,
            StampText = stampBox.Text.Trim(),
            AddWatermark = chkWm.Checked,
            WatermarkText = wmBox.Text.Trim(),
        };

        macroList.SelectedIndexChanged += (_, _) => BindSelected();

        addBtn.Click += (_, _) =>
        {
            macros.Add(new WorkflowMacroPreset { Name = $"Quy trình {macros.Count + 1}", Compress = true });
            SaveWorkflowMacros(macros);
            RefreshList(macros.Count - 1);
        };

        delBtn.Click += (_, _) =>
        {
            int idx = macroList.SelectedIndex;
            if (idx < 0 || macros.Count <= 1) return;
            macros.RemoveAt(idx);
            SaveWorkflowMacros(macros);
            RefreshList(idx - 1);
        };

        savePresetBtn.Click += (_, _) =>
        {
            int idx = macroList.SelectedIndex;
            if (idx < 0) return;
            macros[idx] = ReadFromUi();
            SaveWorkflowMacros(macros);
            RefreshList(idx);
            MessageBox.Show(dlg, "Đã lưu quy trình Preset.", "Workflow Macro", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        runCurrentBtn.Click += (_, _) =>
        {
            if (_document == null || _filePath == null)
            {
                MessageBox.Show(dlg, "Hãy mở một tệp PDF trước khi chạy quy trình.", "Workflow Macro", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var m = ReadFromUi();
            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = $"Lưu kết quả quy trình '{m.Name}'",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_macro.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            ApplyBatchPipelineToPdf(_filePath, sfd.FileName, new BatchPipelineOptions
            {
                Compress = m.Compress,
                JpegQuality = m.JpegQuality,
                CleanMetadata = m.CleanMetadata,
                AddPageNumbers = m.AddPageNumbers,
                AddStamp = m.AddStamp,
                StampText = m.StampText,
                AddWatermark = m.AddWatermark,
                WatermarkText = m.WatermarkText,
            });
            AppLogger.Info("WorkflowMacro", $"Chạy preset '{m.Name}' -> '{sfd.FileName}'");
            MessageBox.Show(dlg, $"Đã chạy xong quy trình '{m.Name}'!", "Workflow Macro", MessageBoxButtons.OK, MessageBoxIcon.Information);
            dlg.DialogResult = DialogResult.OK;
            LoadDocument(sfd.FileName);
        };

        runFolderBtn.Click += (_, _) =>
        {
            var m = ReadFromUi();
            using var fbdIn = new FolderBrowserDialog { Description = "Chọn thư mục chứa các tệp PDF cần áp dụng quy trình" };
            if (fbdIn.ShowDialog(dlg) != DialogResult.OK) return;

            string outDir = Path.Combine(fbdIn.SelectedPath, "_macro_output");
            Directory.CreateDirectory(outDir);
            var pdfs = Directory.EnumerateFiles(fbdIn.SelectedPath, "*.pdf").ToList();
            if (pdfs.Count == 0)
            {
                MessageBox.Show(dlg, "Thư mục không có tệp PDF nào.", "Workflow Macro", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var opts = new BatchPipelineOptions
            {
                Compress = m.Compress,
                JpegQuality = m.JpegQuality,
                CleanMetadata = m.CleanMetadata,
                AddPageNumbers = m.AddPageNumbers,
                AddStamp = m.AddStamp,
                StampText = m.StampText,
                AddWatermark = m.AddWatermark,
                WatermarkText = m.WatermarkText,
            };

            int ok = 0;
            foreach (string p in pdfs)
            {
                try
                {
                    ApplyBatchPipelineToPdf(p, Path.Combine(outDir, Path.GetFileName(p)), opts);
                    ok++;
                }
                catch { }
            }
            AppLogger.Info("WorkflowMacro", $"Chạy preset '{m.Name}' trên {ok}/{pdfs.Count} tệp -> '{outDir}'");
            MessageBox.Show(dlg, $"Đã xử lý {ok}/{pdfs.Count} tệp vào:\n{outDir}", "Workflow Macro", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{outDir}\"") { UseShellExecute = true });
        };

        dlg.Controls.Add(rightFlow);
        dlg.Controls.Add(leftPanel);
        UiTheme.StyleDialog(dlg);
        RefreshList(0);
        dlg.ShowDialog(this);
    }

    private static List<WorkflowMacroPreset> LoadWorkflowMacros()
    {
        try
        {
            if (File.Exists(MacrosJsonPath))
            {
                var list = JsonSerializer.Deserialize<List<WorkflowMacroPreset>>(File.ReadAllText(MacrosJsonPath));
                if (list is { Count: > 0 }) return list;
            }
        }
        catch { }

        return new List<WorkflowMacroPreset>
        {
            new() { Name = "Hồ sơ gửi khách (Nén + Sạch + Số trang)", Compress = true, CleanMetadata = true, AddPageNumbers = true },
            new() { Name = "Bản sao văn thư (Đóng dấu BẢN SAO + Nén)", Compress = true, AddStamp = true, StampText = "BẢN SAO" },
        };
    }

    private static void SaveWorkflowMacros(List<WorkflowMacroPreset> list)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MacrosJsonPath)!);
            File.WriteAllText(MacrosJsonPath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    // ---------------------------------------------------------------
    // 4. Tạo Thẻ nhân viên / Sự kiện hàng loạt kèm Ảnh chân dung
    // ---------------------------------------------------------------
    private sealed class BadgeElementPlacement
    {
        public string ColumnName { get; init; } = "";
        public bool IsPhoto { get; init; }
        public float NormX { get; init; }
        public float NormY { get; init; }
        public double FontSize { get; init; } = 12;
        public double PhotoWidthPt { get; init; } = 75;
        public double PhotoHeightPt { get; init; } = 95;
    }

    private void OpenPhotoBadgeMergeDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở tệp PDF mẫu thẻ (nhân viên/sự kiện) trước.", "Tạo thẻ kèm ảnh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var ofd = new OpenFileDialog
        {
            Filter = "Bảng dữ liệu Excel / CSV (*.xlsx;*.csv)|*.xlsx;*.csv",
            Title = "Chọn danh sách nhân sự / khách mời (.xlsx / .csv)",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        var (headers, rows) = LoadTabularData(ofd.FileName);
        if (headers.Count == 0 || rows.Count == 0)
        {
            MessageBox.Show(this, "Tệp dữ liệu trống.", "Tạo thẻ kèm ảnh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Tạo Thẻ kèm Ảnh chân dung ({rows.Count} thẻ) — {Path.GetFileName(_filePath)}",
            Width = 980,
            Height = 650,
            MinimumSize = new Size(840, 560),
            StartPosition = FormStartPosition.CenterParent,
        };

        var placements = new List<BadgeElementPlacement>();
        string photoFolder = Path.GetDirectoryName(ofd.FileName) ?? "";

        var leftPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 340,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(12),
            BackColor = UiTheme.SurfaceAlt,
        };

        leftPanel.Controls.Add(new Label { Text = "THƯ MỤC ẢNH CHÂN DUNG:", Font = new Font("Segoe UI", 8.8f, FontStyle.Bold), AutoSize = true });
        var folderRow = new FlowLayoutPanel { Width = 314, Height = 32, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        var folderBox = new TextBox { Text = photoFolder, Width = 228 };
        var folderBtn = new Button { Text = "Chọn...", Width = 76, Height = 26 };
        folderRow.Controls.AddRange(new Control[] { folderBox, folderBtn });
        folderBtn.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục chứa ảnh chân dung" };
            if (fbd.ShowDialog(dlg) == DialogResult.OK) folderBox.Text = fbd.SelectedPath;
        };

        leftPanel.Controls.Add(folderRow);
        leftPanel.Controls.Add(new Label { Text = "CHỌN LOẠI & CỘT RỒI BẤM LÊN MẪU THẺ:", Font = new Font("Segoe UI", 8.8f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 8, 0, 4) });

        var typeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 308 };
        typeCombo.Items.AddRange(new object[] { "Trường chữ (Họ tên, Chức vụ...)", "Khung Ảnh chân dung (cột chứa tên/đường dẫn ảnh)" });
        typeCombo.SelectedIndex = 0;

        var colCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 308, Margin = new Padding(0, 4, 0, 6) };
        colCombo.Items.AddRange(headers.Cast<object>().ToArray());
        colCombo.SelectedIndex = 0;

        var sizeRow = new FlowLayoutPanel { Width = 312, Height = 30, FlowDirection = FlowDirection.LeftToRight };
        var fontNum = new NumericUpDown { Minimum = 7, Maximum = 36, Value = 13, Width = 55 };
        var imgWNum = new NumericUpDown { Minimum = 24, Maximum = 300, Value = 75, Width = 55 };
        var imgHNum = new NumericUpDown { Minimum = 24, Maximum = 360, Value = 95, Width = 55 };
        sizeRow.Controls.AddRange(new Control[]
        {
            new Label { Text = "Cỡ chữ:", AutoSize = true, Margin = new Padding(0, 6, 2, 0) }, fontNum,
            new Label { Text = "Ảnh W×H:", AutoSize = true, Margin = new Padding(8, 6, 2, 0) }, imgWNum, imgHNum
        });

        var placedList = new ListBox { Width = 308, Height = 175, Margin = new Padding(0, 6, 0, 6) };
        var removeBtn = new Button { Text = "Xoá mục đang chọn", Width = 145, Height = 28, Margin = new Padding(0, 0, 0, 12) };
        var generateBtn = new Button { Text = $"🪪 Tạo {rows.Count} thẻ PDF (gộp in)...", Width = 308, Height = 36 };

        leftPanel.Controls.AddRange(new Control[] { typeCombo, colCombo, sizeRow, placedList, removeBtn, generateBtn });

        var previewBox = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = UiTheme.CanvasBg, Cursor = Cursors.Cross };

        void RenderPreview()
        {
            var sz = _document.PageSizes[0];
            int w = Math.Max(400, (int)(sz.Width * 1.4));
            int h = Math.Max(400, (int)(sz.Height * 1.4));
            var bmp = (Bitmap)_document.Render(0, w, h, 96, 96, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
            using (var g = Graphics.FromImage(bmp))
            {
                using var fnt = new Font("Segoe UI", 9.5f, FontStyle.Bold);
                foreach (var p in placements)
                {
                    float px = p.NormX * bmp.Width;
                    float py = p.NormY * bmp.Height;
                    if (p.IsPhoto)
                    {
                        float pw = (float)(p.PhotoWidthPt / sz.Width * bmp.Width);
                        float ph = (float)(p.PhotoHeightPt / sz.Height * bmp.Height);
                        using var br = new SolidBrush(Color.FromArgb(80, 16, 185, 129));
                        using var pen = new Pen(Color.FromArgb(220, 5, 150, 105), 2f);
                        g.FillRectangle(br, px, py, pw, ph);
                        g.DrawRectangle(pen, px, py, pw, ph);
                        g.DrawString($"[Ảnh: {p.ColumnName}]", fnt, Brushes.DarkGreen, px + 4, py + 4);
                    }
                    else
                    {
                        using var br = new SolidBrush(Color.FromArgb(200, 37, 99, 235));
                        string tag = $"{{{p.ColumnName}}}";
                        var tsz = g.MeasureString(tag, fnt);
                        g.FillRectangle(br, px, py - tsz.Height / 2, tsz.Width + 6, tsz.Height + 2);
                        g.DrawString(tag, fnt, Brushes.White, px + 3, py - tsz.Height / 2 + 1);
                    }
                }
            }
            var old = previewBox.Image;
            previewBox.Image = bmp;
            old?.Dispose();
        }

        void RefreshPlaced()
        {
            placedList.Items.Clear();
            foreach (var p in placements)
            {
                placedList.Items.Add(p.IsPhoto ? $"[Ảnh] {p.ColumnName} ({p.PhotoWidthPt}×{p.PhotoHeightPt}pt)" : $"[Chữ] {{{p.ColumnName}}}");
            }
        }

        previewBox.MouseClick += (_, me) =>
        {
            if (previewBox.Image == null) return;
            float imgRatio = previewBox.Image.Width / (float)previewBox.Image.Height;
            float boxRatio = previewBox.Width / (float)Math.Max(1, previewBox.Height);
            float drawW, drawH, offX, offY;
            if (imgRatio > boxRatio) { drawW = previewBox.Width; drawH = drawW / imgRatio; offX = 0; offY = (previewBox.Height - drawH) / 2f; }
            else { drawH = previewBox.Height; drawW = drawH * imgRatio; offX = (previewBox.Width - drawW) / 2f; offY = 0; }
            float nx = (me.X - offX) / drawW;
            float ny = (me.Y - offY) / drawH;
            if (nx < 0 || nx > 1 || ny < 0 || ny > 1) return;

            placements.Add(new BadgeElementPlacement
            {
                ColumnName = colCombo.Text,
                IsPhoto = typeCombo.SelectedIndex == 1,
                NormX = nx,
                NormY = ny,
                FontSize = (double)fontNum.Value,
                PhotoWidthPt = (double)imgWNum.Value,
                PhotoHeightPt = (double)imgHNum.Value,
            });
            RefreshPlaced();
            RenderPreview();
        };

        removeBtn.Click += (_, _) =>
        {
            int idx = placedList.SelectedIndex;
            if (idx < 0 || idx >= placements.Count) return;
            placements.RemoveAt(idx);
            RefreshPlaced();
            RenderPreview();
        };

        generateBtn.Click += (_, _) =>
        {
            if (placements.Count == 0) return;
            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu bộ thẻ nhân viên / sự kiện PDF",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_the_hang_loat.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            string basePhotoDir = folderBox.Text.Trim();
            Cursor = Cursors.WaitCursor;
            BeginProgress($"Đang tạo {rows.Count} thẻ...", rows.Count);
            try
            {
                using var output = new SharpPdfDocument();
                using var tmpl = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);

                for (int r = 0; r < rows.Count; r++)
                {
                    ReportProgress(r + 1, rows.Count, $"Tạo thẻ {r + 1}/{rows.Count}");
                    var page = output.AddPage(tmpl.Pages[0]);
                    using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);

                    foreach (var p in placements)
                    {
                        string val = rows[r].TryGetValue(p.ColumnName, out var v) ? v.Trim() : "";
                        if (string.IsNullOrEmpty(val)) continue;
                        double x = p.NormX * page.Width.Point;
                        double y = p.NormY * page.Height.Point;

                        if (p.IsPhoto)
                        {
                            string? resolved = ResolveBadgePhotoPath(val, basePhotoDir);
                            if (resolved != null)
                            {
                                using var img = Image.FromFile(resolved);
                                using var ms = new MemoryStream();
                                img.Save(ms, ImageFormat.Png);
                                ms.Position = 0;
                                using var xImg = XImage.FromStream(ms);
                                gfx.DrawImage(xImg, x, y, p.PhotoWidthPt, p.PhotoHeightPt);
                                gfx.DrawRectangle(new XPen(XColor.FromArgb(180, 148, 163, 184), 0.8), x, y, p.PhotoWidthPt, p.PhotoHeightPt);
                            }
                        }
                        else
                        {
                            var f = new XFont("Segoe UI", p.FontSize, XFontStyleEx.Bold);
                            gfx.DrawString(val, f, XBrushes.Black, new XPoint(x, y));
                        }
                    }
                }

                output.Save(sfd.FileName);
                AppLogger.Info("PhotoBadgeMerge", $"Đã tạo {rows.Count} thẻ -> '{sfd.FileName}'");
                MessageBox.Show(dlg, $"Đã tạo xong {rows.Count} thẻ PDF:\n{Path.GetFileName(sfd.FileName)}", "Tạo thẻ kèm ảnh", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                LoadDocument(sfd.FileName);
            }
            catch (Exception ex)
            {
                AppLogger.Error("PhotoBadgeMerge", "Tạo thẻ thất bại", ex);
                MessageBox.Show(dlg, $"Tạo thẻ thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                EndProgress();
                Cursor = Cursors.Default;
            }
        };

        dlg.Controls.Add(previewBox);
        dlg.Controls.Add(leftPanel);
        UiTheme.StyleDialog(dlg);
        RenderPreview();
        dlg.ShowDialog(this);
    }

    private static string? ResolveBadgePhotoPath(string rawValue, string baseFolder)
    {
        if (File.Exists(rawValue)) return rawValue;
        if (!string.IsNullOrEmpty(baseFolder))
        {
            string direct = Path.Combine(baseFolder, rawValue);
            if (File.Exists(direct)) return direct;
            foreach (string ext in new[] { ".jpg", ".jpeg", ".png", ".bmp" })
            {
                string withExt = Path.Combine(baseFolder, rawValue + ext);
                if (File.Exists(withExt)) return withExt;
            }
        }
        return null;
    }
}
