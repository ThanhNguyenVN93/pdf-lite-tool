using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text;
using PdfiumViewer;
using PdfSharp.Drawing;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private static readonly HashSet<string> BatchSupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".doc", ".rtf", ".xlsx", ".xls", ".pptx", ".ppt",
        ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".gif", ".txt", ".md"
    };

    private Form? _watchFolderForm;

    // ---------------------------------------------------------------
    // Helper dùng chung: Chuyển bất kỳ tệp được hỗ trợ nào sang PDF (thread-safe)
    // ---------------------------------------------------------------
    private bool ConvertAnyFileToPdfHeadless(string inputPath, string outputPdfPath, out string? note)
    {
        note = null;
        string ext = Path.GetExtension(inputPath).ToLowerInvariant();

        if (ext == ".pdf")
        {
            File.Copy(inputPath, outputPdfPath, overwrite: true);
            return true;
        }

        if (ext is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".tif" or ".tiff" or ".gif")
        {
            using var doc = new SharpPdfDocument();
            using var img = Image.FromFile(inputPath);
            bool landscape = img.Width > img.Height;
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(landscape ? 842 : 595);
            page.Height = XUnit.FromPoint(landscape ? 595 : 842);

            using var ms = new MemoryStream();
            img.Save(ms, ImageFormat.Png);
            ms.Position = 0;

            using var xImg = XImage.FromStream(ms);
            using var gfx = XGraphics.FromPdfPage(page);
            double margin = 20;
            double maxW = page.Width.Point - margin * 2;
            double maxH = page.Height.Point - margin * 2;
            double ratio = Math.Min(maxW / img.Width, maxH / img.Height);
            double drawW = img.Width * ratio;
            double drawH = img.Height * ratio;
            double x = (page.Width.Point - drawW) / 2;
            double y = (page.Height.Point - drawH) / 2;
            gfx.DrawImage(xImg, x, y, drawW, drawH);
            doc.Save(outputPdfPath);
            return true;
        }

        if (ext is ".txt" or ".md")
        {
            string text = File.ReadAllText(inputPath, Encoding.UTF8);
            WritePlainTextToPdf(text, outputPdfPath);
            return true;
        }

        if (ext is ".docx" or ".doc" or ".rtf" or ".xlsx" or ".xls" or ".pptx" or ".ppt")
        {
            bool comOk = false;
            string? comErr = null;
            var staThread = new Thread(() =>
            {
                comOk = TryExportOfficeComHeadless(inputPath, outputPdfPath, ext, out comErr);
            });
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            staThread.Join();

            if (comOk && File.Exists(outputPdfPath))
            {
                return true;
            }

            if (ext == ".docx")
            {
                ConvertDocxFallbackToPdf(inputPath, outputPdfPath);
                note = "Dùng bộ đọc .docx nhẹ";
                return true;
            }

            throw new InvalidOperationException(comErr ?? $"Không thể chuyển tệp '{Path.GetFileName(inputPath)}' (cần cài Microsoft Office).");
        }

        throw new NotSupportedException($"Định dạng '{ext}' chưa được hỗ trợ.");
    }

    private static bool TryExportOfficeComHeadless(string inputPath, string outputPath, string ext, out string? error)
    {
        error = null;
        string progId = ext switch
        {
            ".doc" or ".docx" or ".rtf" => "Word.Application",
            ".xls" or ".xlsx" => "Excel.Application",
            ".ppt" or ".pptx" => "PowerPoint.Application",
            _ => string.Empty,
        };
        if (string.IsNullOrEmpty(progId))
        {
            error = $"Định dạng '{ext}' không hỗ trợ Office COM.";
            return false;
        }

        Type? appType = Type.GetTypeFromProgID(progId);
        if (appType == null)
        {
            error = $"Không tìm thấy {progId}.";
            return false;
        }

        dynamic? app = null;
        dynamic? docOrWb = null;
        try
        {
            app = Activator.CreateInstance(appType);
            if (app == null) { error = $"Không khởi chạy được {progId}."; return false; }

            if (progId == "Word.Application")
            {
                app.Visible = false;
                app.DisplayAlerts = 0;
                docOrWb = app.Documents.Open(inputPath, ReadOnly: true, Visible: false);
                docOrWb.ExportAsFixedFormat(outputPath, 17); // wdExportFormatPDF
                docOrWb.Close(false);
            }
            else if (progId == "Excel.Application")
            {
                app.Visible = false;
                app.DisplayAlerts = false;
                docOrWb = app.Workbooks.Open(inputPath, ReadOnly: true);
                docOrWb.ExportAsFixedFormat(0, outputPath); // xlTypePDF
                docOrWb.Close(false);
            }
            else
            {
                docOrWb = app.Presentations.Open(inputPath, -1, 0, 0);
                docOrWb.SaveAs(outputPath, 32); // ppSaveAsPDF
                docOrWb.Close();
            }
            return File.Exists(outputPath);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            try { if (docOrWb != null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(docOrWb); } catch { }
            try { if (app != null) { app.Quit(); System.Runtime.InteropServices.Marshal.FinalReleaseComObject(app); } } catch { }
        }
    }

    private static void WritePlainTextToPdf(string text, string outputPdfPath)
    {
        using var doc = new SharpPdfDocument();
        var font = new XFont("Segoe UI", 10.5, XFontStyleEx.Regular);
        double margin = 42;
        double lineHeight = 15.5;

        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(595);
        page.Height = XUnit.FromPoint(842);
        var gfx = XGraphics.FromPdfPage(page);
        double maxWidth = page.Width.Point - margin * 2;
        double y = margin;

        string[] rawLines = text.Replace("\r\n", "\n").Split('\n');
        foreach (string raw in rawLines)
        {
            var words = raw.Split(' ');
            var line = new StringBuilder();
            foreach (string word in words)
            {
                string candidate = line.Length == 0 ? word : $"{line} {word}";
                if (gfx.MeasureString(candidate, font).Width > maxWidth && line.Length > 0)
                {
                    if (y + lineHeight > page.Height.Point - margin)
                    {
                        gfx.Dispose();
                        page = doc.AddPage();
                        page.Width = XUnit.FromPoint(595);
                        page.Height = XUnit.FromPoint(842);
                        gfx = XGraphics.FromPdfPage(page);
                        y = margin;
                    }
                    gfx.DrawString(line.ToString(), font, XBrushes.Black, new XPoint(margin, y));
                    y += lineHeight;
                    line.Clear();
                    line.Append(word);
                }
                else
                {
                    line.Clear();
                    line.Append(candidate);
                }
            }

            if (y + lineHeight > page.Height.Point - margin)
            {
                gfx.Dispose();
                page = doc.AddPage();
                page.Width = XUnit.FromPoint(595);
                page.Height = XUnit.FromPoint(842);
                gfx = XGraphics.FromPdfPage(page);
                y = margin;
            }
            gfx.DrawString(line.ToString(), font, XBrushes.Black, new XPoint(margin, y));
            y += lineHeight;
        }
        gfx.Dispose();
        doc.Save(outputPdfPath);
    }

    private sealed class BatchPipelineOptions
    {
        public bool Compress { get; set; }
        public int JpegQuality { get; set; } = 70;
        public bool AddStamp { get; set; }
        public string StampText { get; set; } = "BẢN SAO";
        public bool AddWatermark { get; set; }
        public string WatermarkText { get; set; } = "CONFIDENTIAL";
        public bool AddPageNumbers { get; set; }
        public int PageNumberPosition { get; set; } // 0=Dưới phải, 1=Dưới giữa, 2=Trên phải
        public bool CleanMetadata { get; set; }
        public int ExtraExportMode { get; set; } // 0=Không, 1=DOCX, 2=TXT, 3=PNG
    }

    private void ApplyBatchPipelineToPdf(string inputPdfPath, string outputPdfPath, BatchPipelineOptions opts)
    {
        using var doc = SharpPdfReader.Open(inputPdfPath, SharpPdfOpenMode.Modify);

        if (opts.CleanMetadata)
        {
            doc.Info.Title = string.Empty;
            doc.Info.Author = string.Empty;
            doc.Info.Subject = string.Empty;
            doc.Info.Keywords = string.Empty;
            doc.Info.Creator = string.Empty;
        }

        if (opts.Compress)
        {
            doc.Options.CompressContentStreams = true;
            doc.Options.NoCompression = false;
            foreach (var page in doc.Pages)
            {
                var resources = page.Elements.GetDictionary("/Resources");
                var xObjects = resources?.Elements.GetDictionary("/XObject");
                if (xObjects == null) continue;
                foreach (var key in xObjects.Elements.Keys.ToList())
                {
                    var xObject = xObjects.Elements.GetDictionary(key);
                    if (xObject == null || !IsJpegImage(xObject)) continue;
                    var original = xObject.Stream.Value;
                    var recompressed = RecompressJpeg(original, opts.JpegQuality);
                    if (recompressed != null && recompressed.Length < original.Length)
                    {
                        xObject.Stream.Value = recompressed;
                        xObject.Elements.SetInteger("/Length", recompressed.Length);
                    }
                }
            }
        }

        int totalPages = doc.PageCount;
        for (int i = 0; i < totalPages; i++)
        {
            var page = doc.Pages[i];
            if (!opts.AddStamp && !opts.AddWatermark && !opts.AddPageNumbers) continue;

            using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            double pw = page.Width.Point;
            double ph = page.Height.Point;

            if (opts.AddWatermark && !string.IsNullOrWhiteSpace(opts.WatermarkText))
            {
                var wmFont = new XFont("Segoe UI", 48, XFontStyleEx.Bold);
                var wmBrush = new XSolidBrush(XColor.FromArgb(55, 120, 120, 120));
                var state = gfx.Save();
                gfx.TranslateTransform(pw / 2, ph / 2);
                gfx.RotateTransform(-45);
                var sz = gfx.MeasureString(opts.WatermarkText, wmFont);
                gfx.DrawString(opts.WatermarkText, wmFont, wmBrush, -sz.Width / 2, -sz.Height / 2);
                gfx.Restore(state);
            }

            if (opts.AddStamp && !string.IsNullOrWhiteSpace(opts.StampText))
            {
                var stampFont = new XFont("Segoe UI", 16, XFontStyleEx.Bold);
                var sz = gfx.MeasureString(opts.StampText, stampFont);
                double boxW = sz.Width + 24;
                double boxH = sz.Height + 12;
                var state = gfx.Save();
                gfx.TranslateTransform(pw - boxW / 2 - 36, 48 + boxH / 2);
                gfx.RotateTransform(-12);
                var pen = new XPen(XColor.FromArgb(195, 220, 38, 38), 2.2);
                var brush = new XSolidBrush(XColor.FromArgb(205, 220, 38, 38));
                gfx.DrawRectangle(pen, -boxW / 2, -boxH / 2, boxW, boxH);
                gfx.DrawString(opts.StampText, stampFont, brush, new XRect(-boxW / 2, -boxH / 2, boxW, boxH), XStringFormats.Center);
                gfx.Restore(state);
            }

            if (opts.AddPageNumbers)
            {
                var numFont = new XFont("Segoe UI", 9.5, XFontStyleEx.Regular);
                var numBrush = new XSolidBrush(XColor.FromArgb(210, 55, 65, 81));
                string label = $"Trang {i + 1} / {totalPages}";
                var sz = gfx.MeasureString(label, numFont);
                double x = opts.PageNumberPosition switch
                {
                    1 => (pw - sz.Width) / 2,
                    _ => pw - sz.Width - 28,
                };
                double y = opts.PageNumberPosition == 2 ? 24 : ph - 20;
                gfx.DrawString(label, numFont, numBrush, new XPoint(x, y));
            }
        }

        doc.Save(outputPdfPath);
    }

    // ---------------------------------------------------------------
    // 1. Xử lý hàng loạt theo thư mục (Batch Processing Pipeline)
    // ---------------------------------------------------------------
    private void OpenBatchPipelineDialog()
    {
        using var dlg = new Form
        {
            Text = "Xử lý hàng loạt theo thư mục (Batch Pipeline)",
            Width = 940,
            Height = 650,
            MinimumSize = new Size(820, 560),
            StartPosition = FormStartPosition.CenterParent,
        };

        var filePaths = new List<string>();
        CancellationTokenSource? cts = null;

        var topPanel = new Panel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(12, 8, 12, 6), BackColor = UiTheme.SurfaceAlt };
        var addFolderBtn = new Button { Text = "📁 Chọn thư mục...", Width = 135, Height = 30, Dock = DockStyle.Left };
        var subDirChk = new CheckBox { Text = "Gồm thư mục con", AutoSize = true, Checked = false, Padding = new Padding(10, 6, 10, 0), Dock = DockStyle.Left };
        var addFilesBtn = new Button { Text = "+ Thêm tệp...", Width = 108, Height = 30, Dock = DockStyle.Left };
        var clearBtn = new Button { Text = "Xoá danh sách", Width = 105, Height = 30, Dock = DockStyle.Right };
        var countLbl = new Label { Text = "0 tệp (có thể kéo thả thư mục hoặc nhiều tệp vào bảng)", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0) };

        topPanel.Controls.Add(countLbl);
        topPanel.Controls.Add(clearBtn);
        topPanel.Controls.Add(addFilesBtn);
        topPanel.Controls.Add(subDirChk);
        topPanel.Controls.Add(addFolderBtn);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterDistance = 540,
            Padding = new Padding(10, 6, 10, 6),
        };

        var listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            AllowDrop = true,
        };
        listView.Columns.Add("Tên tệp", 210);
        listView.Columns.Add("Loại", 55);
        listView.Columns.Add("Trạng thái", 110);
        listView.Columns.Add("Ghi chú", 145);
        split.Panel1.Controls.Add(listView);

        var rightPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(10, 4, 10, 4),
            BackColor = UiTheme.SurfaceAlt,
        };

        rightPanel.Controls.Add(new Label { Text = "CHUỖI TÁC VỤ TỰ ĐỘNG", Font = new Font("Segoe UI", 9f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 4, 0, 8) });

        var compressChk = new CheckBox { Text = "Nén dung lượng PDF", Checked = true, AutoSize = true };
        var compressCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 310, Margin = new Padding(18, 2, 0, 8) };
        compressCombo.Items.AddRange(new object[] { "Nhẹ — Chất lượng cao (85%)", "Cân bằng (70%)", "Nén sâu (50%)" });
        compressCombo.SelectedIndex = 1;

        var stampChk = new CheckBox { Text = "Đóng dấu văn bản", Checked = true, AutoSize = true };
        var stampCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 310, Margin = new Padding(18, 2, 0, 8) };
        stampCombo.Items.AddRange(new object[] { "BẢN SAO", "ĐÃ DUYỆT", "BẢN NHÁP", "BÍ MẬT", "TÀI LIỆU NỘI BỘ" });
        stampCombo.SelectedIndex = 0;

        var wmChk = new CheckBox { Text = "Chèn Watermark chữ chéo", Checked = false, AutoSize = true };
        var wmBox = new TextBox { Text = "CONFIDENTIAL", Width = 310, Margin = new Padding(18, 2, 0, 8), Enabled = false };
        wmChk.CheckedChanged += (_, _) => wmBox.Enabled = wmChk.Checked;

        var pageNumChk = new CheckBox { Text = "Đánh số trang tự động", Checked = false, AutoSize = true };
        var pageNumCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 310, Margin = new Padding(18, 2, 0, 8), Enabled = false };
        pageNumCombo.Items.AddRange(new object[] { "Góc dưới bên phải", "Giữa chân trang", "Góc trên bên phải" });
        pageNumCombo.SelectedIndex = 0;
        pageNumChk.CheckedChanged += (_, _) => pageNumCombo.Enabled = pageNumChk.Checked;

        var cleanMetaChk = new CheckBox { Text = "Làm sạch Metadata ẩn (Tác giả, Từ khoá...)", Checked = false, AutoSize = true, Margin = new Padding(0, 2, 0, 8) };

        rightPanel.Controls.Add(new Label { Text = "Xuất thêm định dạng (tuỳ chọn):", AutoSize = true, Margin = new Padding(0, 4, 0, 2) });
        var extraExportCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 328, Margin = new Padding(0, 0, 0, 10) };
        extraExportCombo.Items.AddRange(new object[] { "Chỉ xuất PDF kết quả", "Xuất PDF + Word (.docx)", "Xuất PDF + Văn bản (.txt)", "Xuất PDF + Ảnh (.png)" });
        extraExportCombo.SelectedIndex = 0;

        rightPanel.Controls.AddRange(new Control[]
        {
            compressChk, compressCombo,
            stampChk, stampCombo,
            wmChk, wmBox,
            pageNumChk, pageNumCombo,
            cleanMetaChk,
            extraExportCombo
        });

        rightPanel.Controls.Add(new Label { Text = "Thư mục lưu kết quả:", AutoSize = true, Margin = new Padding(0, 4, 0, 2) });
        var outRow = new FlowLayoutPanel { Width = 334, Height = 32, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        string defaultOut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PdfLiteTool_Batch");
        var outBox = new TextBox { Text = defaultOut, Width = 248 };
        var outBrowseBtn = new Button { Text = "Chọn...", Width = 76, Height = 26 };
        outRow.Controls.Add(outBox);
        outRow.Controls.Add(outBrowseBtn);
        rightPanel.Controls.Add(outRow);

        split.Panel2.Controls.Add(rightPanel);

        var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(12, 8, 12, 8), BackColor = UiTheme.SurfaceAlt };
        var progressBar = new ProgressBar { Dock = DockStyle.Top, Height = 10 };
        var statusLbl = new Label { Text = "Sẵn sàng.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        var runBtn = new Button { Text = "▶ Bắt đầu xử lý", Width = 140, Height = 30, Dock = DockStyle.Right };
        var openOutBtn = new Button { Text = "Mở thư mục", Width = 105, Height = 30, Dock = DockStyle.Right, Enabled = false };
        var openLogBtn = new Button { Text = "Xem Log", Width = 85, Height = 30, Dock = DockStyle.Right };

        var btnHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
        btnHost.Controls.Add(statusLbl);
        btnHost.Controls.Add(openLogBtn);
        btnHost.Controls.Add(openOutBtn);
        btnHost.Controls.Add(runBtn);
        bottomBar.Controls.Add(btnHost);
        bottomBar.Controls.Add(progressBar);

        void AddInputPaths(IEnumerable<string> inputs)
        {
            var existing = new HashSet<string>(filePaths, StringComparer.OrdinalIgnoreCase);
            foreach (string p in inputs)
            {
                if (Directory.Exists(p))
                {
                    var opt = subDirChk.Checked ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                    foreach (string f in Directory.EnumerateFiles(p, "*.*", opt))
                    {
                        if (BatchSupportedExtensions.Contains(Path.GetExtension(f)) && existing.Add(f))
                        {
                            filePaths.Add(f);
                            var item = new ListViewItem(Path.GetFileName(f));
                            item.SubItems.Add(Path.GetExtension(f).TrimStart('.').ToUpperInvariant());
                            item.SubItems.Add("Chờ xử lý");
                            item.SubItems.Add(Path.GetDirectoryName(f) ?? "");
                            item.Tag = f;
                            listView.Items.Add(item);
                        }
                    }
                }
                else if (File.Exists(p) && BatchSupportedExtensions.Contains(Path.GetExtension(p)) && existing.Add(p))
                {
                    filePaths.Add(p);
                    var item = new ListViewItem(Path.GetFileName(p));
                    item.SubItems.Add(Path.GetExtension(p).TrimStart('.').ToUpperInvariant());
                    item.SubItems.Add("Chờ xử lý");
                    item.SubItems.Add(Path.GetDirectoryName(p) ?? "");
                    item.Tag = p;
                    listView.Items.Add(item);
                }
            }
            countLbl.Text = $"{filePaths.Count} tệp trong hàng đợi";
        }

        listView.DragEnter += (_, de) =>
        {
            if (de.Data?.GetDataPresent(DataFormats.FileDrop) == true) de.Effect = DragDropEffects.Copy;
        };
        listView.DragDrop += (_, de) =>
        {
            if (de.Data?.GetData(DataFormats.FileDrop) is string[] dropped) AddInputPaths(dropped);
        };
        addFolderBtn.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục chứa tài liệu cần xử lý hàng loạt" };
            if (fbd.ShowDialog(dlg) == DialogResult.OK) AddInputPaths(new[] { fbd.SelectedPath });
        };
        addFilesBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Multiselect = true,
                Filter = "Tài liệu hỗ trợ|*.pdf;*.docx;*.doc;*.xlsx;*.xls;*.pptx;*.ppt;*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.txt",
                Title = "Chọn nhiều tệp để xử lý hàng loạt",
            };
            if (ofd.ShowDialog(dlg) == DialogResult.OK) AddInputPaths(ofd.FileNames);
        };
        clearBtn.Click += (_, _) =>
        {
            filePaths.Clear();
            listView.Items.Clear();
            countLbl.Text = "0 tệp";
        };
        outBrowseBtn.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục lưu kết quả" };
            if (fbd.ShowDialog(dlg) == DialogResult.OK) outBox.Text = fbd.SelectedPath;
        };
        openLogBtn.Click += (_, _) => AppLogger.OpenLogsFolder();
        openOutBtn.Click += (_, _) =>
        {
            if (Directory.Exists(outBox.Text))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{outBox.Text}\"") { UseShellExecute = true });
        };

        runBtn.Click += async (_, _) =>
        {
            if (cts != null)
            {
                cts.Cancel();
                runBtn.Enabled = false;
                statusLbl.Text = "Đang huỷ...";
                return;
            }
            if (filePaths.Count == 0)
            {
                MessageBox.Show(dlg, "Vui lòng thêm ít nhất 1 tệp hoặc thư mục.", "Xử lý hàng loạt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string outDir = outBox.Text.Trim();
            Directory.CreateDirectory(outDir);
            var opts = new BatchPipelineOptions
            {
                Compress = compressChk.Checked,
                JpegQuality = compressCombo.SelectedIndex switch { 0 => 85, 2 => 50, _ => 70 },
                AddStamp = stampChk.Checked,
                StampText = stampCombo.Text.Trim(),
                AddWatermark = wmChk.Checked,
                WatermarkText = wmBox.Text.Trim(),
                AddPageNumbers = pageNumChk.Checked,
                PageNumberPosition = pageNumCombo.SelectedIndex,
                CleanMetadata = cleanMetaChk.Checked,
                ExtraExportMode = extraExportCombo.SelectedIndex,
            };

            cts = new CancellationTokenSource();
            var token = cts.Token;
            runBtn.Text = "⏹ Dừng lại";
            progressBar.Minimum = 0;
            progressBar.Maximum = filePaths.Count;
            progressBar.Value = 0;
            openOutBtn.Enabled = true;

            int okCount = 0;
            int errCount = 0;
            AppLogger.Info("BatchPipeline", $"Bắt đầu Batch Pipeline ({filePaths.Count} tệp) -> '{outDir}'");

            await Task.Run(() =>
            {
                string tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
                string langCode = ResolveOcrLangCode(tessdataPath);

                for (int i = 0; i < filePaths.Count; i++)
                {
                    if (token.IsCancellationRequested) break;
                    string src = filePaths[i];
                    string baseName = Path.GetFileNameWithoutExtension(src);
                    string tempPdf = Path.Combine(Path.GetTempPath(), $"pdflite_batch_{Guid.NewGuid():N}.pdf");
                    string destPdf = Path.Combine(outDir, $"{baseName}_xuly.pdf");

                    dlg.BeginInvoke(() =>
                    {
                        listView.Items[i].SubItems[2].Text = "Đang chạy...";
                        statusLbl.Text = $"Đang xử lý ({i + 1}/{filePaths.Count}): {Path.GetFileName(src)}";
                    });

                    try
                    {
                        ConvertAnyFileToPdfHeadless(src, tempPdf, out string? note);
                        ApplyBatchPipelineToPdf(tempPdf, destPdf, opts);

                        if (opts.ExtraExportMode > 0)
                        {
                            using var pDoc = PdfDocument.Load(destPdf);
                            var pages = Enumerable.Range(1, pDoc.PageCount).ToList();
                            if (opts.ExtraExportMode == 1)
                            {
                                WritePdfPagesToDocx(pDoc, PdfRotation.Rotate0, pages, false, !string.IsNullOrEmpty(langCode), tessdataPath, langCode, Path.Combine(outDir, $"{baseName}_xuly.docx"));
                            }
                            else if (opts.ExtraExportMode == 2)
                            {
                                var sb = new StringBuilder();
                                for (int p = 0; p < pDoc.PageCount; p++) sb.AppendLine(pDoc.GetPdfText(p) ?? "");
                                File.WriteAllText(Path.Combine(outDir, $"{baseName}_xuly.txt"), sb.ToString(), Encoding.UTF8);
                            }
                            else if (opts.ExtraExportMode == 3)
                            {
                                string imgSub = Path.Combine(outDir, $"{baseName}_pages");
                                Directory.CreateDirectory(imgSub);
                                for (int p = 0; p < pDoc.PageCount; p++)
                                {
                                    var sz = pDoc.PageSizes[p];
                                    using var bmp = pDoc.Render(p, (int)(sz.Width / 72f * 150), (int)(sz.Height / 72f * 150), 150, 150, false);
                                    bmp.Save(Path.Combine(imgSub, $"page_{p + 1:000}.png"), ImageFormat.Png);
                                }
                            }
                        }

                        long beforeSize = new FileInfo(src).Length;
                        long afterSize = new FileInfo(destPdf).Length;
                        string info = $"{FormatFileSize(beforeSize)} → {FormatFileSize(afterSize)}";
                        if (!string.IsNullOrEmpty(note)) info += $" ({note})";
                        okCount++;
                        AppLogger.Info("BatchPipeline", $"OK: '{src}' -> '{destPdf}' ({info})");

                        dlg.BeginInvoke(() =>
                        {
                            listView.Items[i].SubItems[2].Text = "✓ Thành công";
                            listView.Items[i].SubItems[3].Text = info;
                            progressBar.Value = i + 1;
                        });
                    }
                    catch (Exception ex)
                    {
                        errCount++;
                        AppLogger.Error("BatchPipeline", $"FAIL: '{src}'", ex);
                        dlg.BeginInvoke(() =>
                        {
                            listView.Items[i].SubItems[2].Text = "✗ Lỗi";
                            listView.Items[i].SubItems[3].Text = ex.Message;
                            progressBar.Value = i + 1;
                        });
                    }
                    finally
                    {
                        try { if (File.Exists(tempPdf)) File.Delete(tempPdf); } catch { }
                    }
                }
            });

            bool cancelled = cts.IsCancellationRequested;
            cts.Dispose();
            cts = null;
            runBtn.Text = "▶ Bắt đầu xử lý";
            runBtn.Enabled = true;
            statusLbl.Text = cancelled
                ? $"Đã dừng: {okCount} thành công, {errCount} lỗi."
                : $"Hoàn tất: {okCount} thành công, {errCount} lỗi.";
            AppLogger.Info("BatchPipeline", statusLbl.Text);
        };

        dlg.Controls.Add(split);
        dlg.Controls.Add(topPanel);
        dlg.Controls.Add(bottomBar);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    // ---------------------------------------------------------------
    // 5. Thư mục theo dõi tự động (Watch Folder / Auto-Convert)
    // ---------------------------------------------------------------
    private void OpenWatchFolderDialog()
    {
        if (_watchFolderForm != null && !_watchFolderForm.IsDisposed)
        {
            _watchFolderForm.Activate();
            return;
        }

        var dlg = new Form
        {
            Text = "Thư mục theo dõi tự động (Watch Folder)",
            Width = 720,
            Height = 520,
            MinimumSize = new Size(640, 460),
            StartPosition = FormStartPosition.CenterParent,
        };
        _watchFolderForm = dlg;

        string defaultIn = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PdfLiteTool_WatchIn");
        string defaultOut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PdfLiteTool_WatchOut");

        var topGrid = new TableLayoutPanel { Dock = DockStyle.Top, Height = 195, ColumnCount = 3, RowCount = 5, Padding = new Padding(12) };
        topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));

        var srcBox = new TextBox { Text = defaultIn, Dock = DockStyle.Fill };
        var srcBrowse = new Button { Text = "Chọn...", Dock = DockStyle.Fill };
        var dstBox = new TextBox { Text = defaultOut, Dock = DockStyle.Fill };
        var dstBrowse = new Button { Text = "Chọn...", Dock = DockStyle.Fill };

        var moveOrigChk = new CheckBox { Text = "Di chuyển tệp gốc vào thư mục '_processed' sau khi xong", Checked = true, AutoSize = true };
        var compressChk = new CheckBox { Text = "Nén PDF (70%)", Checked = true, AutoSize = true };
        var stampChk = new CheckBox { Text = "Đóng dấu:", Checked = false, AutoSize = true };
        var stampCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 140, Enabled = false };
        stampCombo.Items.AddRange(new object[] { "BẢN SAO", "ĐÃ DUYỆT", "BẢN NHÁP", "BÍ MẬT" });
        stampCombo.SelectedIndex = 0;
        stampChk.CheckedChanged += (_, _) => stampCombo.Enabled = stampChk.Checked;

        var pageNumChk = new CheckBox { Text = "Đánh số trang", Checked = false, AutoSize = true };

        var optsFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = true };
        optsFlow.Controls.AddRange(new Control[] { compressChk, stampChk, stampCombo, pageNumChk });

        topGrid.Controls.Add(new Label { Text = "Thư mục nguồn:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 0);
        topGrid.Controls.Add(srcBox, 1, 0);
        topGrid.Controls.Add(srcBrowse, 2, 0);
        topGrid.Controls.Add(new Label { Text = "Thư mục đích:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 1);
        topGrid.Controls.Add(dstBox, 1, 1);
        topGrid.Controls.Add(dstBrowse, 2, 1);
        topGrid.Controls.Add(new Label { Text = "Tác vụ tự động:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 2);
        topGrid.Controls.Add(optsFlow, 1, 2);
        topGrid.SetColumnSpan(optsFlow, 2);
        topGrid.Controls.Add(moveOrigChk, 1, 3);
        topGrid.SetColumnSpan(moveOrigChk, 2);

        var startStopBtn = new Button { Text = "▶ Bắt đầu theo dõi", Width = 155, Height = 30 };
        var statusLbl = new Label { Text = "Trạng thái: Đang dừng", AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Margin = new Padding(12, 7, 0, 0) };
        var openDstBtn = new Button { Text = "Mở thư mục đích", Width = 120, Height = 30 };
        var ctrlFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };
        ctrlFlow.Controls.AddRange(new Control[] { startStopBtn, openDstBtn, statusLbl });
        topGrid.Controls.Add(ctrlFlow, 0, 4);
        topGrid.SetColumnSpan(ctrlFlow, 3);

        var logBox = new ListBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 9f) };

        FileSystemWatcher? watcher = null;
        var queue = new ConcurrentQueue<string>();
        var pendingSet = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        CancellationTokenSource? workerCts = null;

        void AppendLog(string msg)
        {
            if (dlg.IsDisposed) return;
            dlg.BeginInvoke(() =>
            {
                logBox.Items.Insert(0, $"[{DateTime.Now:HH:mm:ss}] {msg}");
                if (logBox.Items.Count > 300) logBox.Items.RemoveAt(logBox.Items.Count - 1);
            });
        }

        void EnqueueIfValid(string path)
        {
            if (!BatchSupportedExtensions.Contains(Path.GetExtension(path))) return;
            if (path.Contains($"{Path.DirectorySeparatorChar}_processed{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)) return;
            if (pendingSet.TryAdd(path, 1))
            {
                queue.Enqueue(path);
            }
        }

        void StopWatcher()
        {
            watcher?.Dispose();
            watcher = null;
            workerCts?.Cancel();
            workerCts?.Dispose();
            workerCts = null;
            startStopBtn.Text = "▶ Bắt đầu theo dõi";
            statusLbl.Text = "Trạng thái: Đã dừng";
            srcBox.Enabled = dstBox.Enabled = srcBrowse.Enabled = dstBrowse.Enabled = true;
            AppendLog("Đã dừng theo dõi thư mục.");
        }

        void StartWatcher()
        {
            string inDir = srcBox.Text.Trim();
            string outDir = dstBox.Text.Trim();
            Directory.CreateDirectory(inDir);
            Directory.CreateDirectory(outDir);

            var opts = new BatchPipelineOptions
            {
                Compress = compressChk.Checked,
                JpegQuality = 70,
                AddStamp = stampChk.Checked,
                StampText = stampCombo.Text.Trim(),
                AddPageNumbers = pageNumChk.Checked,
            };
            bool moveOrig = moveOrigChk.Checked;

            workerCts = new CancellationTokenSource();
            var token = workerCts.Token;

            watcher = new FileSystemWatcher(inDir)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.LastWrite,
                EnableRaisingEvents = true,
            };
            watcher.Created += (_, e) => EnqueueIfValid(e.FullPath);
            watcher.Renamed += (_, e) => EnqueueIfValid(e.FullPath);

            // Quét các tệp đã có sẵn trong thư mục nguồn
            foreach (var existing in Directory.EnumerateFiles(inDir)) EnqueueIfValid(existing);

            _ = Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    if (queue.TryDequeue(out string? file))
                    {
                        try
                        {
                            // Đợi tệp được ghi xong hoàn toàn
                            bool ready = false;
                            for (int retry = 0; retry < 15 && !token.IsCancellationRequested; retry++)
                            {
                                try
                                {
                                    using var fs = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
                                    ready = true;
                                    break;
                                }
                                catch
                                {
                                    await Task.Delay(350, token);
                                }
                            }

                            if (!ready || !File.Exists(file)) continue;

                            string baseName = Path.GetFileNameWithoutExtension(file);
                            string tempPdf = Path.Combine(Path.GetTempPath(), $"pdflite_watch_{Guid.NewGuid():N}.pdf");
                            string outPdf = Path.Combine(outDir, $"{baseName}.pdf");
                            if (File.Exists(outPdf))
                            {
                                outPdf = Path.Combine(outDir, $"{baseName}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
                            }

                            try
                            {
                                ConvertAnyFileToPdfHeadless(file, tempPdf, out _);
                                ApplyBatchPipelineToPdf(tempPdf, outPdf, opts);

                                if (moveOrig)
                                {
                                    string procDir = Path.Combine(inDir, "_processed");
                                    Directory.CreateDirectory(procDir);
                                    string movedPath = Path.Combine(procDir, Path.GetFileName(file));
                                    if (File.Exists(movedPath))
                                    {
                                        movedPath = Path.Combine(procDir, $"{baseName}_{DateTime.Now:HHmmss}{Path.GetExtension(file)}");
                                    }
                                    File.Move(file, movedPath);
                                }

                                AppLogger.Info("WatchFolder", $"Đã xử lý '{file}' -> '{outPdf}'");
                                AppendLog($"✓ {Path.GetFileName(file)} → {Path.GetFileName(outPdf)}");
                            }
                            finally
                            {
                                try { if (File.Exists(tempPdf)) File.Delete(tempPdf); } catch { }
                            }
                        }
                        catch (Exception ex)
                        {
                            AppLogger.Error("WatchFolder", $"Lỗi xử lý '{file}'", ex);
                            AppendLog($"✗ {Path.GetFileName(file)}: {ex.Message}");
                        }
                        finally
                        {
                            pendingSet.TryRemove(file, out _);
                        }
                    }
                    else
                    {
                        await Task.Delay(400, token);
                    }
                }
            }, token);

            startStopBtn.Text = "⏹ Dừng theo dõi";
            statusLbl.Text = "Trạng thái: Đang theo dõi...";
            srcBox.Enabled = dstBox.Enabled = srcBrowse.Enabled = dstBrowse.Enabled = false;
            AppendLog($"Bắt đầu theo dõi: {inDir}");
        }

        srcBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục nguồn" };
            if (fbd.ShowDialog(dlg) == DialogResult.OK) srcBox.Text = fbd.SelectedPath;
        };
        dstBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục đích" };
            if (fbd.ShowDialog(dlg) == DialogResult.OK) dstBox.Text = fbd.SelectedPath;
        };
        openDstBtn.Click += (_, _) =>
        {
            Directory.CreateDirectory(dstBox.Text);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dstBox.Text}\"") { UseShellExecute = true });
        };
        startStopBtn.Click += (_, _) =>
        {
            if (watcher != null) StopWatcher();
            else StartWatcher();
        };
        dlg.FormClosing += (_, _) =>
        {
            if (watcher != null) StopWatcher();
            _watchFolderForm = null;
        };

        dlg.Controls.Add(logBox);
        dlg.Controls.Add(topGrid);
        UiTheme.StyleDialog(dlg);
        dlg.Show(this);
    }
}
