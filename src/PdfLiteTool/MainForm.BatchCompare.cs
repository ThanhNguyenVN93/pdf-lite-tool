using System.Net;
using System.Text;
using PdfiumViewer;
using Cv = OpenCvSharp;
using CvMat = OpenCvSharp.Mat;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 6.3.8 So sánh hàng loạt nhiều cặp file (Batch Compare)
    // ---------------------------------------------------------------
    internal sealed class BatchCompareRow
    {
        public string FileName { get; init; } = "";
        public string? OldPath { get; init; }
        public string? NewPath { get; init; }
        public string Status { get; init; } = "";
        public int Added { get; init; }
        public int Deleted { get; init; }
        public double? VisualDiffPct { get; init; }
        public string? Error { get; init; }
    }

    /// <summary>
    /// Ghép danh sách đường dẫn tệp theo tên file (không phân biệt hoa/thường). Khi quét đệ quy, nếu có
    /// 2 file trùng tên ở các thư mục con khác nhau thì chỉ giữ file xuất hiện đầu tiên để tránh crash
    /// do key trùng lặp (thay vì dùng ToDictionary trực tiếp, vốn sẽ ném ngoại lệ trong trường hợp này).
    /// </summary>
    private static Dictionary<string, string> BuildFileNameMap(string[] paths)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            map.TryAdd(Path.GetFileName(p), p);
        }
        return map;
    }

    private PdfDocument? TryLoadPdfSilent(string path, out string? error)
    {
        error = null;
        try
        {
            return PdfDocument.Load(path);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private void OpenBatchCompareDialog()
    {
        using var dlg = new Form
        {
            Text = "So sánh hàng loạt nhiều cặp file (Batch Compare)",
            Width = 560,
            Height = 330,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };

        var oldPathBox = new TextBox { Width = 400, ReadOnly = true };
        var oldBtn = new Button { Text = "Chọn thư mục CŨ...", Width = 130, Height = 28 };
        var oldRow = new FlowLayoutPanel { Width = 510, Height = 32, Margin = new Padding(0, 0, 0, 6) };
        oldRow.Controls.AddRange(new Control[] { oldPathBox, oldBtn });

        var newPathBox = new TextBox { Width = 400, ReadOnly = true };
        var newBtn = new Button { Text = "Chọn thư mục MỚI...", Width = 130, Height = 28 };
        var newRow = new FlowLayoutPanel { Width = 510, Height = 32, Margin = new Padding(0, 0, 0, 10) };
        newRow.Controls.AddRange(new Control[] { newPathBox, newBtn });

        layout.Controls.Add(new Label { Text = "Thư mục chứa các tệp PDF bản CŨ:", AutoSize = true });
        layout.Controls.Add(oldRow);
        layout.Controls.Add(new Label { Text = "Thư mục chứa các tệp PDF bản MỚI (ghép theo tên file trùng nhau):", AutoSize = true });
        layout.Controls.Add(newRow);

        var recursiveChk = new CheckBox { Text = "Bao gồm cả thư mục con", AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
        var visualChk = new CheckBox { Text = "Kèm % khác biệt hình ảnh trang đầu (chậm hơn)", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 14) };
        layout.Controls.Add(recursiveChk);
        layout.Controls.Add(visualChk);

        oldBtn.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục chứa các tệp PDF bản CŨ" };
            if (fbd.ShowDialog(dlg) == DialogResult.OK) oldPathBox.Text = fbd.SelectedPath;
        };
        newBtn.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục chứa các tệp PDF bản MỚI" };
            if (fbd.ShowDialog(dlg) == DialogResult.OK) newPathBox.Text = fbd.SelectedPath;
        };

        var btns = new FlowLayoutPanel { Width = 510, FlowDirection = FlowDirection.RightToLeft };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 32 };
        var runBtn = new Button { Text = "Bắt đầu so sánh...", DialogResult = DialogResult.OK, Width = 150, Height = 32 };
        btns.Controls.AddRange(new Control[] { cancelBtn, runBtn });
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = runBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (string.IsNullOrWhiteSpace(oldPathBox.Text) || string.IsNullOrWhiteSpace(newPathBox.Text))
        {
            MessageBox.Show(this, "Hãy chọn đủ cả 2 thư mục cần so sánh.", "Batch Compare", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var searchOpt = recursiveChk.Checked ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        Dictionary<string, string> oldFiles, newFiles;
        try
        {
            oldFiles = BuildFileNameMap(Directory.GetFiles(oldPathBox.Text, "*.pdf", searchOpt));
            newFiles = BuildFileNameMap(Directory.GetFiles(newPathBox.Text, "*.pdf", searchOpt));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không đọc được danh sách tệp trong thư mục:\n{ex.Message}", "Batch Compare", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var allNames = oldFiles.Keys.Union(newFiles.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        if (allNames.Count == 0)
        {
            MessageBox.Show(this, "Không tìm thấy tệp PDF nào trong 2 thư mục đã chọn.", "Batch Compare", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var rows = new List<BatchCompareRow>();
        bool wantVisual = visualChk.Checked;

        Cursor = Cursors.WaitCursor;
        BeginProgress("Đang so sánh hàng loạt...", allNames.Count);
        try
        {
            for (int i = 0; i < allNames.Count; i++)
            {
                string name = allNames[i];
                ReportProgress(i + 1, allNames.Count, $"Đang so sánh {name}");

                bool hasOld = oldFiles.TryGetValue(name, out string? oldP);
                bool hasNew = newFiles.TryGetValue(name, out string? newP);

                if (hasOld && !hasNew)
                {
                    rows.Add(new BatchCompareRow { FileName = name, OldPath = oldP, Status = "Chỉ có ở thư mục CŨ" });
                    continue;
                }
                if (!hasOld && hasNew)
                {
                    rows.Add(new BatchCompareRow { FileName = name, NewPath = newP, Status = "Chỉ có ở thư mục MỚI" });
                    continue;
                }

                var oldDoc = TryLoadPdfSilent(oldP!, out string? err1);
                if (oldDoc == null) { rows.Add(new BatchCompareRow { FileName = name, OldPath = oldP, NewPath = newP, Status = "Lỗi đọc tệp CŨ", Error = err1 }); continue; }
                var newDoc = TryLoadPdfSilent(newP!, out string? err2);
                if (newDoc == null) { oldDoc.Dispose(); rows.Add(new BatchCompareRow { FileName = name, OldPath = oldP, NewPath = newP, Status = "Lỗi đọc tệp MỚI", Error = err2 }); continue; }

                using (oldDoc)
                using (newDoc)
                {
                    try
                    {
                        var oldLines = ExtractTaggedLines(oldDoc);
                        var newLines = ExtractTaggedLines(newDoc);
                        var diffEntries = ComputeLineDiff(oldLines, newLines);
                        int added = diffEntries.Count(d => d.Op == DiffOp.Insert);
                        int deleted = diffEntries.Count(d => d.Op == DiffOp.Delete);

                        double? visualPct = null;
                        if (wantVisual)
                        {
                            try { visualPct = ComputeFirstPageVisualDiffPct(oldDoc, newDoc); }
                            catch { /* bỏ qua lỗi render, vẫn giữ kết quả text diff */ }
                        }

                        string status = added == 0 && deleted == 0 ? "Giống nhau" : "Có khác biệt";
                        rows.Add(new BatchCompareRow
                        {
                            FileName = name,
                            OldPath = oldP,
                            NewPath = newP,
                            Status = status,
                            Added = added,
                            Deleted = deleted,
                            VisualDiffPct = visualPct,
                        });
                    }
                    catch (Exception ex)
                    {
                        rows.Add(new BatchCompareRow { FileName = name, OldPath = oldP, NewPath = newP, Status = "Lỗi so sánh", Error = ex.Message });
                    }
                }
            }
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }

        ShowBatchCompareResults(rows);
    }

    private static double ComputeFirstPageVisualDiffPct(PdfDocument oldDoc, PdfDocument newDoc)
    {
        const float dpi = 96f;
        var sz = oldDoc.PageSizes[0];
        int w = Math.Max(50, (int)Math.Round(sz.Width / 72f * dpi));
        int h = Math.Max(50, (int)Math.Round(sz.Height / 72f * dpi));

        using var bmpL = (Bitmap)oldDoc.Render(0, w, h, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
        using var bmpR = (Bitmap)newDoc.Render(0, w, h, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
        using var matL = BitmapToCvMat(bmpL);
        using var matR = BitmapToCvMat(bmpR);
        if (matR.Size() != matL.Size()) Cv.Cv2.Resize(matR, matR, matL.Size());

        using var grayL = new CvMat();
        using var grayR = new CvMat();
        Cv.Cv2.CvtColor(matL, grayL, Cv.ColorConversionCodes.BGR2GRAY);
        Cv.Cv2.CvtColor(matR, grayR, Cv.ColorConversionCodes.BGR2GRAY);

        using var diff = new CvMat();
        Cv.Cv2.Absdiff(grayL, grayR, diff);
        using var mask = new CvMat();
        Cv.Cv2.Threshold(diff, mask, 30, 255, Cv.ThresholdTypes.Binary);

        int changed = Cv.Cv2.CountNonZero(mask);
        return (changed * 100.0) / Math.Max(1, mask.Rows * mask.Cols);
    }

    private void ShowBatchCompareResults(List<BatchCompareRow> rows)
    {
        using var dlg = new Form
        {
            Text = $"Kết quả so sánh hàng loạt ({rows.Count} tệp)",
            Width = 900,
            Height = 560,
            StartPosition = FormStartPosition.CenterParent,
            MinimumSize = new Size(640, 400),
        };

        var topBar = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10, 7, 10, 6) };
        var exportBtn = new Button { Text = "Xuất báo cáo tổng hợp...", Width = 180, Height = 30, Dock = DockStyle.Right };
        var hintLbl = new Label { Text = "Bấm đúp 1 dòng để xem chi tiết khác biệt văn bản.", AutoSize = true, Dock = DockStyle.Left, TextAlign = ContentAlignment.MiddleLeft };
        topBar.Controls.Add(hintLbl);
        topBar.Controls.Add(exportBtn);

        var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true };
        lv.Columns.Add("Tệp", 260);
        lv.Columns.Add("Trạng thái", 170);
        lv.Columns.Add("+ Thêm", 70);
        lv.Columns.Add("- Xoá", 70);
        lv.Columns.Add("% Khác biệt ảnh (trang 1)", 170);

        foreach (var r in rows)
        {
            var item = new ListViewItem(r.FileName);
            item.SubItems.Add(r.Error != null ? $"{r.Status} ({r.Error})" : r.Status);
            item.SubItems.Add(r.OldPath != null && r.NewPath != null ? r.Added.ToString() : "-");
            item.SubItems.Add(r.OldPath != null && r.NewPath != null ? r.Deleted.ToString() : "-");
            item.SubItems.Add(r.VisualDiffPct.HasValue ? $"{r.VisualDiffPct.Value:F2}%" : "-");
            if (r.Status == "Có khác biệt") item.ForeColor = Color.DarkOrange;
            else if (r.Status.StartsWith("Lỗi")) item.ForeColor = Color.Firebrick;
            else if (r.Status.StartsWith("Chỉ có")) item.ForeColor = Color.SteelBlue;
            item.Tag = r;
            lv.Items.Add(item);
        }

        lv.DoubleClick += (_, _) =>
        {
            if (lv.SelectedItems.Count == 0) return;
            if (lv.SelectedItems[0].Tag is not BatchCompareRow r) return;
            if (r.OldPath == null || r.NewPath == null)
            {
                MessageBox.Show(dlg, "Chỉ có thể xem chi tiết khi tệp tồn tại ở cả 2 thư mục.", "Batch Compare", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            OpenTextDiffCompareDialog(r.NewPath, r.OldPath);
        };

        exportBtn.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "Báo cáo HTML (*.html)|*.html|Bảng tính Excel (*.xlsx)|*.xlsx",
                Title = "Xuất báo cáo so sánh hàng loạt",
                FileName = $"BatchCompare_{DateTime.Now:yyyyMMdd_HHmmss}.html",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                if (sfd.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                {
                    var tableRows = new List<List<string>>
                    {
                        new() { "Tệp", "Trạng thái", "+ Thêm", "- Xoá", "% Khác biệt ảnh (trang 1)" }
                    };
                    tableRows.AddRange(rows.Select(r => new List<string>
                    {
                        r.FileName,
                        r.Error != null ? $"{r.Status} ({r.Error})" : r.Status,
                        r.OldPath != null && r.NewPath != null ? r.Added.ToString() : "-",
                        r.OldPath != null && r.NewPath != null ? r.Deleted.ToString() : "-",
                        r.VisualDiffPct.HasValue ? $"{r.VisualDiffPct.Value:F2}%" : "-",
                    }));
                    XlsxWriter.Save(sfd.FileName, new[] { new XlsxWriter.SheetData("BatchCompare", tableRows) });
                }
                else
                {
                    File.WriteAllText(sfd.FileName, BuildBatchCompareHtmlReport(rows), Encoding.UTF8);
                }
                AppLogger.Info("BatchCompare", $"Đã xuất báo cáo so sánh hàng loạt -> '{sfd.FileName}'");
                MessageBox.Show(dlg, $"Đã xuất báo cáo:\n{sfd.FileName}", "Batch Compare", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppLogger.Error("BatchCompare", "Xuất báo cáo thất bại", ex);
                MessageBox.Show(dlg, $"Xuất báo cáo thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        dlg.Controls.Add(lv);
        dlg.Controls.Add(topBar);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    private static string BuildBatchCompareHtmlReport(List<BatchCompareRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='vi'><head><meta charset='utf-8'>");
        sb.AppendLine("<title>Báo cáo So sánh Hàng loạt PDF</title>");
        sb.AppendLine("<style>body{font-family:'Segoe UI',sans-serif;margin:24px;background:#f8fafc;color:#1e293b}table{border-collapse:collapse;width:100%}th,td{border:1px solid #cbd5e1;padding:6px 10px;text-align:left}th{background:#e2e8f0}tr.diff{background:#fff7ed}tr.err{background:#fee2e2}tr.only{background:#eff6ff}</style></head><body>");
        sb.AppendLine("<h2>Báo cáo So sánh Hàng loạt PDF</h2>");
        sb.AppendLine($"<p>Tổng cộng: {rows.Count} tệp — {DateTime.Now:dd/MM/yyyy HH:mm}</p>");
        sb.AppendLine("<table><tr><th>Tệp</th><th>Trạng thái</th><th>+ Thêm</th><th>- Xoá</th><th>% Khác biệt ảnh (trang 1)</th></tr>");
        foreach (var r in rows)
        {
            string cls = r.Status.StartsWith("Lỗi") ? "err" : r.Status.StartsWith("Chỉ có") ? "only" : r.Status == "Có khác biệt" ? "diff" : "";
            string status = r.Error != null ? $"{r.Status} ({r.Error})" : r.Status;
            string added = r.OldPath != null && r.NewPath != null ? r.Added.ToString() : "-";
            string deleted = r.OldPath != null && r.NewPath != null ? r.Deleted.ToString() : "-";
            string pct = r.VisualDiffPct.HasValue ? $"{r.VisualDiffPct.Value:F2}%" : "-";
            sb.AppendLine($"<tr class='{cls}'><td>{WebUtility.HtmlEncode(r.FileName)}</td><td>{WebUtility.HtmlEncode(status)}</td><td>{added}</td><td>{deleted}</td><td>{pct}</td></tr>");
        }
        sb.AppendLine("</table></body></html>");
        return sb.ToString();
    }
}
