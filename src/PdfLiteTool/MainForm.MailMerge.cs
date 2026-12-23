using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using PdfiumViewer;
using PdfSharp.Drawing;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private sealed class MailMergeFieldPlacement
    {
        public string ColumnName { get; init; } = "";
        public int PageNumber { get; init; } = 1;
        public float NormX { get; init; }
        public float NormY { get; init; }
        public double FontSize { get; init; } = 12;
        public bool IsBold { get; init; } = true;
    }

    // ---------------------------------------------------------------
    // C. Trộn thư / Điền mẫu hàng loạt từ Excel (.xlsx) / CSV → PDF
    // ---------------------------------------------------------------
    private void OpenMailMergeDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở tệp PDF mẫu (ví dụ: Giấy chứng nhận, Hợp đồng, Thư mời) trước khi trộn dữ liệu.", "Trộn thư → PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var ofd = new OpenFileDialog
        {
            Filter = "Bảng dữ liệu Excel / CSV (*.xlsx;*.csv)|*.xlsx;*.csv|Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv",
            Title = "Chọn tệp danh sách Excel (.xlsx) hoặc CSV (.csv)",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        List<string> headers;
        List<Dictionary<string, string>> rows;
        try
        {
            (headers, rows) = LoadTabularData(ofd.FileName);
            if (headers.Count == 0 || rows.Count == 0)
            {
                MessageBox.Show(this, "Tệp dữ liệu trống hoặc không có dòng dữ liệu nào.", "Trộn thư → PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không đọc được tệp dữ liệu:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Trộn thư hàng loạt ({rows.Count} bản ghi) — {Path.GetFileName(_filePath)}",
            Width = 980,
            Height = 650,
            MinimumSize = new Size(840, 560),
            StartPosition = FormStartPosition.CenterParent,
        };

        var placements = new List<MailMergeFieldPlacement>();
        int previewPage = 1;

        var leftPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 340,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(12),
            BackColor = UiTheme.SurfaceAlt,
        };

        leftPanel.Controls.Add(new Label { Text = "1. CHỌN CỘT RỒI BẤM LÊN ẢNH MẪU BÊN PHẢI", Font = new Font("Segoe UI", 8.8f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 6) });
        var colCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 308, Margin = new Padding(0, 0, 0, 6) };
        colCombo.Items.AddRange(headers.Cast<object>().ToArray());
        colCombo.SelectedIndex = 0;

        var fontRow = new FlowLayoutPanel { Width = 312, Height = 30, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 0, 0, 8) };
        var fontNum = new NumericUpDown { Minimum = 7, Maximum = 42, Value = 13, Width = 60 };
        var boldChk = new CheckBox { Text = "In đậm", Checked = true, AutoSize = true, Margin = new Padding(10, 4, 0, 0) };
        fontRow.Controls.AddRange(new Control[] { new Label { Text = "Cỡ chữ:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) }, fontNum, boldChk });

        leftPanel.Controls.AddRange(new Control[] { colCombo, fontRow });

        leftPanel.Controls.Add(new Label { Text = "2. CÁC TRƯỜNG ĐÃ ĐẶT:", Font = new Font("Segoe UI", 8.8f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 4, 0, 4) });
        var placedList = new ListBox { Width = 308, Height = 160, Margin = new Padding(0, 0, 0, 6) };
        var removeFieldBtn = new Button { Text = "Xoá trường đang chọn", Width = 155, Height = 28, Margin = new Padding(0, 0, 0, 10) };

        leftPanel.Controls.AddRange(new Control[] { placedList, removeFieldBtn });

        leftPanel.Controls.Add(new Label { Text = "3. TUỲ CHỌN XUẤT:", Font = new Font("Segoe UI", 8.8f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 4, 0, 4) });
        var outModeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 308, Margin = new Padding(0, 0, 0, 6) };
        outModeCombo.Items.AddRange(new object[]
        {
            "Xuất từng tệp PDF riêng (1 bản ghi = 1 file)",
            "Gộp tất cả vào 1 tệp PDF duy nhất để in"
        });
        outModeCombo.SelectedIndex = 0;

        leftPanel.Controls.Add(new Label { Text = "Đặt tên file theo cột (khi xuất riêng):", AutoSize = true });
        var nameColCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 308, Margin = new Padding(0, 2, 0, 14) };
        nameColCombo.Items.AddRange(headers.Cast<object>().ToArray());
        nameColCombo.SelectedIndex = 0;

        var generateBtn = new Button { Text = $"▶ Tạo {rows.Count} tệp PDF ngay...", Width = 308, Height = 36 };
        leftPanel.Controls.AddRange(new Control[] { outModeCombo, nameColCombo, generateBtn });

        var rightPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), BackColor = UiTheme.CanvasBg };
        var pageNav = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, FlowDirection = FlowDirection.LeftToRight };
        var prevPageBtn = new Button { Text = "◀", Width = 36, Height = 26 };
        var nextPageBtn = new Button { Text = "▶", Width = 36, Height = 26 };
        var pageLbl = new Label { Text = $"Trang 1/{_pageCount} — Bấm chuột lên trang để đặt trường", AutoSize = true, Margin = new Padding(8, 5, 0, 0) };
        pageNav.Controls.AddRange(new Control[] { prevPageBtn, nextPageBtn, pageLbl });

        var previewBox = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = UiTheme.CanvasBg,
            Cursor = Cursors.Cross,
        };
        rightPanel.Controls.Add(previewBox);
        rightPanel.Controls.Add(pageNav);

        void RenderPreview()
        {
            pageLbl.Text = $"Trang {previewPage}/{_pageCount} — Bấm chuột lên trang để đặt {{{colCombo.Text}}}";
            var sz = _document.PageSizes[previewPage - 1];
            int w = Math.Max(400, (int)(sz.Width * 1.3));
            int h = Math.Max(400, (int)(sz.Height * 1.3));
            var bmp = (Bitmap)_document.Render(previewPage - 1, w, h, 96, 96, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
            using (var g = Graphics.FromImage(bmp))
            {
                using var badgeFont = new Font("Segoe UI", 10f, FontStyle.Bold);
                using var bgBrush = new SolidBrush(Color.FromArgb(210, 37, 99, 235));
                foreach (var p in placements.Where(x => x.PageNumber == previewPage))
                {
                    float px = p.NormX * bmp.Width;
                    float py = p.NormY * bmp.Height;
                    string tag = $"{{{p.ColumnName}}}";
                    var tsz = g.MeasureString(tag, badgeFont);
                    g.FillRectangle(bgBrush, px, py - tsz.Height / 2, tsz.Width + 8, tsz.Height + 2);
                    g.DrawString(tag, badgeFont, Brushes.White, px + 4, py - tsz.Height / 2 + 1);
                }
            }
            var old = previewBox.Image;
            previewBox.Image = bmp;
            old?.Dispose();
        }

        void RefreshPlacedList()
        {
            placedList.Items.Clear();
            foreach (var p in placements)
            {
                placedList.Items.Add($"Tr.{p.PageNumber} | {{{p.ColumnName}}} ({p.NormX:P0}, {p.NormY:P0})");
            }
        }

        previewBox.MouseClick += (_, me) =>
        {
            if (previewBox.Image == null || string.IsNullOrEmpty(colCombo.Text)) return;
            // Quy đổi toạ độ PictureBox Zoom sang toạ độ chuẩn hoá [0..1] của ảnh
            float imgRatio = previewBox.Image.Width / (float)previewBox.Image.Height;
            float boxRatio = previewBox.Width / (float)Math.Max(1, previewBox.Height);
            float drawW, drawH, offX, offY;
            if (imgRatio > boxRatio)
            {
                drawW = previewBox.Width;
                drawH = drawW / imgRatio;
                offX = 0;
                offY = (previewBox.Height - drawH) / 2f;
            }
            else
            {
                drawH = previewBox.Height;
                drawW = drawH * imgRatio;
                offX = (previewBox.Width - drawW) / 2f;
                offY = 0;
            }

            float nx = (me.X - offX) / drawW;
            float ny = (me.Y - offY) / drawH;
            if (nx < 0 || nx > 1 || ny < 0 || ny > 1) return;

            placements.Add(new MailMergeFieldPlacement
            {
                ColumnName = colCombo.Text,
                PageNumber = previewPage,
                NormX = nx,
                NormY = ny,
                FontSize = (double)fontNum.Value,
                IsBold = boldChk.Checked,
            });
            RefreshPlacedList();
            RenderPreview();
        };

        removeFieldBtn.Click += (_, _) =>
        {
            int idx = placedList.SelectedIndex;
            if (idx < 0 || idx >= placements.Count) return;
            placements.RemoveAt(idx);
            RefreshPlacedList();
            RenderPreview();
        };

        prevPageBtn.Click += (_, _) => { if (previewPage > 1) { previewPage--; RenderPreview(); } };
        nextPageBtn.Click += (_, _) => { if (previewPage < _pageCount) { previewPage++; RenderPreview(); } };
        colCombo.SelectedIndexChanged += (_, _) => pageLbl.Text = $"Trang {previewPage}/{_pageCount} — Bấm chuột lên trang để đặt {{{colCombo.Text}}}";

        generateBtn.Click += (_, _) =>
        {
            if (placements.Count == 0)
            {
                MessageBox.Show(dlg, "Hãy bấm lên trang mẫu để đặt ít nhất 1 trường dữ liệu.", "Trộn thư → PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool singleMerged = outModeCombo.SelectedIndex == 1;
            string? targetFolder = null;
            string? targetMergedFile = null;

            if (singleMerged)
            {
                using var sfd = new SaveFileDialog
                {
                    Filter = "Tệp PDF (*.pdf)|*.pdf",
                    Title = "Lưu tệp PDF gộp tất cả bản ghi",
                    FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_tron_gop.pdf",
                };
                if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
                targetMergedFile = sfd.FileName;
            }
            else
            {
                using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục lưu các tệp PDF sau khi trộn" };
                if (fbd.ShowDialog(dlg) != DialogResult.OK) return;
                targetFolder = fbd.SelectedPath;
            }

            Cursor = Cursors.WaitCursor;
            BeginProgress($"Đang trộn {rows.Count} bản ghi...", rows.Count);
            try
            {
                if (singleMerged && targetMergedFile != null)
                {
                    using var mergedDoc = new SharpPdfDocument();
                    using var tmpl = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);

                    for (int r = 0; r < rows.Count; r++)
                    {
                        ReportProgress(r + 1, rows.Count, $"Trộn bản ghi {r + 1}/{rows.Count}");
                        for (int p = 0; p < tmpl.PageCount; p++)
                        {
                            var added = mergedDoc.AddPage(tmpl.Pages[p]);
                            DrawMergeFieldsOnPage(added, p + 1, placements, rows[r]);
                        }
                    }
                    mergedDoc.Save(targetMergedFile);
                    AppLogger.Info("MailMerge", $"Đã trộn gộp {rows.Count} bản ghi -> '{targetMergedFile}'");
                    MessageBox.Show(dlg, $"Đã trộn {rows.Count} bản ghi thành 1 tệp PDF:\n{targetMergedFile}", "Trộn thư → PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    dlg.DialogResult = DialogResult.OK;
                    LoadDocument(targetMergedFile);
                }
                else if (targetFolder != null)
                {
                    string nameCol = nameColCombo.Text;
                    for (int r = 0; r < rows.Count; r++)
                    {
                        ReportProgress(r + 1, rows.Count, $"Xuất tệp {r + 1}/{rows.Count}");
                        string rawKey = rows[r].TryGetValue(nameCol, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : $"Record_{r + 1}";
                        foreach (char c in Path.GetInvalidFileNameChars()) rawKey = rawKey.Replace(c, '_');
                        string outPath = Path.Combine(targetFolder, $"{r + 1:000}_{rawKey}.pdf");

                        using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
                        for (int p = 0; p < doc.PageCount; p++)
                        {
                            DrawMergeFieldsOnPage(doc.Pages[p], p + 1, placements, rows[r]);
                        }
                        doc.Save(outPath);
                    }
                    AppLogger.Info("MailMerge", $"Đã xuất {rows.Count} tệp PDF -> '{targetFolder}'");
                    MessageBox.Show(dlg, $"Đã xuất thành công {rows.Count} tệp PDF vào:\n{targetFolder}", "Trộn thư → PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{targetFolder}\"") { UseShellExecute = true });
                    dlg.DialogResult = DialogResult.OK;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("MailMerge", "Trộn thư thất bại", ex);
                MessageBox.Show(dlg, $"Trộn thư thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                EndProgress();
                Cursor = Cursors.Default;
            }
        };

        dlg.Controls.Add(rightPanel);
        dlg.Controls.Add(leftPanel);
        UiTheme.StyleDialog(dlg);
        RenderPreview();
        dlg.ShowDialog(this);
    }

    private static void DrawMergeFieldsOnPage(
        PdfSharp.Pdf.PdfPage page,
        int pageNum,
        List<MailMergeFieldPlacement> placements,
        Dictionary<string, string> row)
    {
        var pageFields = placements.Where(f => f.PageNumber == pageNum).ToList();
        if (pageFields.Count == 0) return;

        using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
        foreach (var f in pageFields)
        {
            string val = row.TryGetValue(f.ColumnName, out var s) ? s : "";
            if (string.IsNullOrEmpty(val)) continue;
            var font = new XFont("Segoe UI", f.FontSize, f.IsBold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
            double x = f.NormX * page.Width.Point;
            double y = f.NormY * page.Height.Point;
            gfx.DrawString(val, font, XBrushes.Black, new XPoint(x, y));
        }
    }

    internal static (List<string> Headers, List<Dictionary<string, string>> Rows) LoadTabularData(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".csv")
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            if (lines.Count < 2) return (new List<string>(), new List<Dictionary<string, string>>());

            char sep = lines[0].Count(c => c == ';') > lines[0].Count(c => c == ',') ? ';' : ',';
            var headers = ParseCsvLine(lines[0], sep);
            var rows = new List<Dictionary<string, string>>();
            for (int i = 1; i < lines.Count; i++)
            {
                var cols = ParseCsvLine(lines[i], sep);
                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int c = 0; c < headers.Count; c++)
                {
                    dict[headers[c]] = c < cols.Count ? cols[c] : "";
                }
                rows.Add(dict);
            }
            return (headers, rows);
        }

        // Đọc .xlsx nhẹ bằng ZipArchive + XDocument
        using var zip = ZipFile.OpenRead(path);
        var sharedStrings = new List<string>();
        var ssEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (ssEntry != null)
        {
            using var s = ssEntry.Open();
            var xdoc = XDocument.Load(s);
            XNamespace ns = xdoc.Root!.Name.Namespace;
            foreach (var si in xdoc.Descendants(ns + "si"))
            {
                sharedStrings.Add(string.Concat(si.Descendants(ns + "t").Select(t => t.Value)));
            }
        }

        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidOperationException("Không tìm thấy sheet1.xml trong tệp Excel.");
        using var sheetStream = sheetEntry.Open();
        var sheetDoc = XDocument.Load(sheetStream);
        XNamespace sNs = sheetDoc.Root!.Name.Namespace;

        var table = new List<List<string>>();
        foreach (var rowEl in sheetDoc.Descendants(sNs + "row"))
        {
            var rowCells = new List<string>();
            foreach (var cell in rowEl.Elements(sNs + "c"))
            {
                string cellRef = cell.Attribute("r")?.Value ?? "";
                int colIdx = ColumnLettersToIndex(cellRef);
                while (rowCells.Count < colIdx) rowCells.Add("");

                string type = cell.Attribute("t")?.Value ?? "";
                string rawVal = cell.Element(sNs + "v")?.Value ?? "";
                string val = type == "s" && int.TryParse(rawVal, out int sIdx) && sIdx < sharedStrings.Count
                    ? sharedStrings[sIdx]
                    : (cell.Element(sNs + "is")?.Value ?? rawVal);
                rowCells.Add(val);
            }
            if (rowCells.Any(c => !string.IsNullOrWhiteSpace(c))) table.Add(rowCells);
        }

        if (table.Count < 2) return (new List<string>(), new List<Dictionary<string, string>>());
        var xHeaders = table[0].Select((h, i) => string.IsNullOrWhiteSpace(h) ? $"Cot_{i + 1}" : h.Trim()).ToList();
        var xRows = new List<Dictionary<string, string>>();
        for (int r = 1; r < table.Count; r++)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < xHeaders.Count; c++)
            {
                dict[xHeaders[c]] = c < table[r].Count ? table[r][c] : "";
            }
            xRows.Add(dict);
        }
        return (xHeaders, xRows);
    }

    private static int ColumnLettersToIndex(string cellRef)
    {
        int col = 0;
        foreach (char ch in cellRef)
        {
            if (!char.IsLetter(ch)) break;
            col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return Math.Max(0, col - 1);
    }

    private static List<string> ParseCsvLine(string line, char sep)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else inQuotes = !inQuotes;
            }
            else if (c == sep && !inQuotes)
            {
                list.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else sb.Append(c);
        }
        list.Add(sb.ToString().Trim());
        return list;
    }
}
