using System.Net;
using System.Text;
using PdfiumViewer;

namespace PdfLiteTool;

public partial class MainForm
{
    internal enum DiffOp
    {
        Equal,
        Delete,
        Insert
    }

    internal sealed class DiffLineEntry
    {
        public DiffOp Op { get; init; }
        public int PageOld { get; init; }
        public int PageNew { get; init; }
        public string Text { get; init; } = "";
    }

    // ---------------------------------------------------------------
    // 4. So sánh khác biệt văn bản giữa 2 phiên bản PDF (Text Diff)
    // ---------------------------------------------------------------
    private void OpenTextDiffCompareDialog(string? preselectedRightPath = null, string? preselectedLeftPath = null)
    {
        string? leftPath = preselectedLeftPath ?? _filePath;
        if (string.IsNullOrEmpty(leftPath) || !File.Exists(leftPath))
        {
            using var ofd1 = new OpenFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Chọn tệp PDF bản CŨ (Gốc)",
            };
            if (ofd1.ShowDialog(this) != DialogResult.OK) return;
            leftPath = ofd1.FileName;
        }

        string? rightPath = preselectedRightPath;
        if (string.IsNullOrEmpty(rightPath) || !File.Exists(rightPath))
        {
            using var ofd2 = new OpenFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Chọn tệp PDF bản MỚI để đối chiếu khác biệt",
            };
            if (ofd2.ShowDialog(this) != DialogResult.OK) return;
            rightPath = ofd2.FileName;
        }

        var oldDoc = LoadPdfWithPasswordRetry(leftPath);
        if (oldDoc == null) return;
        var newDoc = LoadPdfWithPasswordRetry(rightPath);
        if (newDoc == null) { oldDoc.Dispose(); return; }

        using (oldDoc)
        using (newDoc)
        {
            Cursor = Cursors.WaitCursor;
            List<DiffLineEntry> diffEntries;
            try
            {
                var oldLines = ExtractTaggedLines(oldDoc);
                var newLines = ExtractTaggedLines(newDoc);
                diffEntries = ComputeLineDiff(oldLines, newLines);
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            int addedCount = diffEntries.Count(d => d.Op == DiffOp.Insert);
            int deletedCount = diffEntries.Count(d => d.Op == DiffOp.Delete);

            using var dlg = new Form
            {
                Text = $"So sánh văn bản PDF — {Path.GetFileName(leftPath)}  ↔  {Path.GetFileName(rightPath)}",
                Width = 1120,
                Height = 720,
                MinimumSize = new Size(860, 560),
                StartPosition = FormStartPosition.CenterParent,
            };

            var topBar = new Panel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(12, 8, 12, 6), BackColor = UiTheme.SurfaceAlt };
            var summaryLbl = new Label
            {
                Text = $"Phát hiện: +{addedCount} dòng thêm mới (Xanh)  |  -{deletedCount} dòng bị xoá/sửa (Đỏ)",
                AutoSize = true,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Dock = DockStyle.Left,
                TextAlign = ContentAlignment.MiddleLeft,
            };
            var onlyDiffChk = new CheckBox
            {
                Text = "Chỉ hiện các đoạn khác biệt",
                AutoSize = true,
                Checked = false,
                Dock = DockStyle.Right,
                Padding = new Padding(0, 4, 12, 0),
            };
            var exportBtn = new Button
            {
                Text = "Xuất báo cáo HTML...",
                Width = 155,
                Height = 30,
                Dock = DockStyle.Right,
            };
            topBar.Controls.Add(summaryLbl);
            topBar.Controls.Add(onlyDiffChk);
            topBar.Controls.Add(exportBtn);

            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterDistance = 320,
            };

            var diffListPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
            diffListPanel.Controls.Add(new Label
            {
                Text = "Danh sách các điểm khác biệt (bấm để nhảy tới):",
                Dock = DockStyle.Top,
                Height = 24,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            });
            var diffListBox = new ListBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.8f) };
            diffListPanel.Controls.Add(diffListBox);
            diffListBox.BringToFront();

            var rtb = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                Font = new Font("Consolas", 10f),
                WordWrap = true,
                DetectUrls = false,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.TextPrimary,
            };

            var diffCharPositions = new List<int>();

            void RenderDiffView()
            {
                rtb.Clear();
                diffListBox.Items.Clear();
                diffCharPositions.Clear();

                bool onlyDiff = onlyDiffChk.Checked;
                int lastPageShown = -1;

                foreach (var entry in diffEntries)
                {
                    if (onlyDiff && entry.Op == DiffOp.Equal) continue;

                    int pRef = entry.Op == DiffOp.Delete ? entry.PageOld : entry.PageNew;
                    if (pRef > 0 && pRef != lastPageShown)
                    {
                        lastPageShown = pRef;
                        rtb.SelectionStart = rtb.TextLength;
                        rtb.SelectionBackColor = UiTheme.SurfaceAlt;
                        rtb.SelectionColor = UiTheme.Accent;
                        rtb.SelectionFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
                        rtb.AppendText($"─── Trang {pRef} ───{Environment.NewLine}");
                    }

                    int startPos = rtb.TextLength;
                    rtb.SelectionStart = startPos;

                    if (entry.Op == DiffOp.Insert)
                    {
                        rtb.SelectionBackColor = Color.FromArgb(220, 252, 231);
                        rtb.SelectionColor = Color.FromArgb(22, 101, 52);
                        rtb.SelectionFont = new Font("Consolas", 10f, FontStyle.Bold);
                        rtb.AppendText($"+ {entry.Text}{Environment.NewLine}");

                        diffCharPositions.Add(startPos);
                        string preview = entry.Text.Length > 48 ? entry.Text[..48] + "..." : entry.Text;
                        diffListBox.Items.Add($"[+ Thêm | Tr.{entry.PageNew}] {preview}");
                    }
                    else if (entry.Op == DiffOp.Delete)
                    {
                        rtb.SelectionBackColor = Color.FromArgb(254, 226, 226);
                        rtb.SelectionColor = Color.FromArgb(153, 27, 27);
                        rtb.SelectionFont = new Font("Consolas", 10f, FontStyle.Strikeout);
                        rtb.AppendText($"- {entry.Text}{Environment.NewLine}");

                        diffCharPositions.Add(startPos);
                        string preview = entry.Text.Length > 48 ? entry.Text[..48] + "..." : entry.Text;
                        diffListBox.Items.Add($"[- Xoá  | Tr.{entry.PageOld}] {preview}");
                    }
                    else
                    {
                        rtb.SelectionBackColor = rtb.BackColor;
                        rtb.SelectionColor = rtb.ForeColor;
                        rtb.SelectionFont = new Font("Consolas", 10f, FontStyle.Regular);
                        rtb.AppendText($"  {entry.Text}{Environment.NewLine}");
                    }
                }

                if (diffListBox.Items.Count == 0 && addedCount == 0 && deletedCount == 0)
                {
                    rtb.AppendText("Hai tệp PDF có nội dung văn bản giống nhau hoàn toàn.");
                }
            }

            diffListBox.SelectedIndexChanged += (_, _) =>
            {
                int idx = diffListBox.SelectedIndex;
                if (idx < 0 || idx >= diffCharPositions.Count) return;
                rtb.SelectionStart = diffCharPositions[idx];
                rtb.SelectionLength = 0;
                rtb.ScrollToCaret();
                rtb.Focus();
            };

            onlyDiffChk.CheckedChanged += (_, _) => RenderDiffView();

            exportBtn.Click += (_, _) =>
            {
                using var sfd = new SaveFileDialog
                {
                    Filter = "Trang web HTML (*.html)|*.html",
                    Title = "Xuất báo cáo so sánh PDF",
                    FileName = $"SoSanh_{Path.GetFileNameWithoutExtension(leftPath)}_vs_{Path.GetFileNameWithoutExtension(rightPath)}.html",
                };
                if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

                var html = BuildDiffHtmlReport(leftPath, rightPath, diffEntries, addedCount, deletedCount);
                File.WriteAllText(sfd.FileName, html, Encoding.UTF8);
                AppLogger.Info("TextDiff", $"Đã xuất báo cáo so sánh '{leftPath}' vs '{rightPath}' -> '{sfd.FileName}'");
                MessageBox.Show(dlg, $"Đã xuất báo cáo so sánh:\n{sfd.FileName}", "So sánh văn bản PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            split.Panel1.Controls.Add(diffListPanel);
            split.Panel2.Controls.Add(rtb);

            dlg.Controls.Add(split);
            dlg.Controls.Add(topBar);
            UiTheme.StyleDialog(dlg);
            RenderDiffView();
            dlg.ShowDialog(this);
        }
    }

    private static List<(int Page, string Line)> ExtractTaggedLines(PdfDocument doc)
    {
        var result = new List<(int Page, string Line)>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            string raw = doc.GetPdfText(i) ?? string.Empty;
            var lines = raw.Replace("\r\n", "\n").Split('\n');
            foreach (var l in lines)
            {
                string trimmed = l.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    result.Add((i + 1, trimmed));
                }
            }
        }
        return result;
    }

    internal static List<DiffLineEntry> ComputeLineDiff(List<(int Page, string Line)> oldLines, List<(int Page, string Line)> newLines)
    {
        int n = oldLines.Count;
        int m = newLines.Count;

        // Nếu tài liệu quá dài (> 4000 dòng), dùng LCS theo block để giữ tốc độ mượt mà
        if (n * (long)m > 12_000_000)
        {
            return ComputeGreedyDiff(oldLines, newLines);
        }

        var dp = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
            {
                if (string.Equals(oldLines[i].Line, newLines[j].Line, StringComparison.Ordinal))
                    dp[i, j] = dp[i + 1, j + 1] + 1;
                else
                    dp[i, j] = Math.Max(dp[i + 1, j], dp[i, j + 1]);
            }
        }

        var result = new List<DiffLineEntry>(n + m);
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (string.Equals(oldLines[x].Line, newLines[y].Line, StringComparison.Ordinal))
            {
                result.Add(new DiffLineEntry { Op = DiffOp.Equal, PageOld = oldLines[x].Page, PageNew = newLines[y].Page, Text = oldLines[x].Line });
                x++;
                y++;
            }
            else if (dp[x + 1, y] >= dp[x, y + 1])
            {
                result.Add(new DiffLineEntry { Op = DiffOp.Delete, PageOld = oldLines[x].Page, Text = oldLines[x].Line });
                x++;
            }
            else
            {
                result.Add(new DiffLineEntry { Op = DiffOp.Insert, PageNew = newLines[y].Page, Text = newLines[y].Line });
                y++;
            }
        }
        while (x < n)
        {
            result.Add(new DiffLineEntry { Op = DiffOp.Delete, PageOld = oldLines[x].Page, Text = oldLines[x].Line });
            x++;
        }
        while (y < m)
        {
            result.Add(new DiffLineEntry { Op = DiffOp.Insert, PageNew = newLines[y].Page, Text = newLines[y].Line });
            y++;
        }

        return result;
    }

    private static List<DiffLineEntry> ComputeGreedyDiff(List<(int Page, string Line)> oldLines, List<(int Page, string Line)> newLines)
    {
        var result = new List<DiffLineEntry>();
        int x = 0, y = 0;
        const int lookahead = 40;
        while (x < oldLines.Count && y < newLines.Count)
        {
            if (string.Equals(oldLines[x].Line, newLines[y].Line, StringComparison.Ordinal))
            {
                result.Add(new DiffLineEntry { Op = DiffOp.Equal, PageOld = oldLines[x].Page, PageNew = newLines[y].Page, Text = oldLines[x].Line });
                x++;
                y++;
                continue;
            }

            int foundInNew = -1;
            for (int k = 1; k <= lookahead && y + k < newLines.Count; k++)
            {
                if (string.Equals(oldLines[x].Line, newLines[y + k].Line, StringComparison.Ordinal))
                {
                    foundInNew = y + k;
                    break;
                }
            }
            int foundInOld = -1;
            for (int k = 1; k <= lookahead && x + k < oldLines.Count; k++)
            {
                if (string.Equals(oldLines[x + k].Line, newLines[y].Line, StringComparison.Ordinal))
                {
                    foundInOld = x + k;
                    break;
                }
            }

            if (foundInNew >= 0 && (foundInOld < 0 || (foundInNew - y) <= (foundInOld - x)))
            {
                while (y < foundInNew)
                {
                    result.Add(new DiffLineEntry { Op = DiffOp.Insert, PageNew = newLines[y].Page, Text = newLines[y].Line });
                    y++;
                }
            }
            else if (foundInOld >= 0)
            {
                while (x < foundInOld)
                {
                    result.Add(new DiffLineEntry { Op = DiffOp.Delete, PageOld = oldLines[x].Page, Text = oldLines[x].Line });
                    x++;
                }
            }
            else
            {
                result.Add(new DiffLineEntry { Op = DiffOp.Delete, PageOld = oldLines[x].Page, Text = oldLines[x].Line });
                result.Add(new DiffLineEntry { Op = DiffOp.Insert, PageNew = newLines[y].Page, Text = newLines[y].Line });
                x++;
                y++;
            }
        }
        while (x < oldLines.Count) { result.Add(new DiffLineEntry { Op = DiffOp.Delete, PageOld = oldLines[x].Page, Text = oldLines[x].Line }); x++; }
        while (y < newLines.Count) { result.Add(new DiffLineEntry { Op = DiffOp.Insert, PageNew = newLines[y].Page, Text = newLines[y].Line }); y++; }
        return result;
    }

    private static string BuildDiffHtmlReport(string leftPath, string rightPath, List<DiffLineEntry> entries, int added, int deleted)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='vi'><head><meta charset='utf-8'>");
        sb.AppendLine("<title>Báo cáo So sánh Văn bản PDF</title>");
        sb.AppendLine("<style>body{font-family:'Segoe UI',sans-serif;margin:24px;background:#f8fafc;color:#1e293b}h2{margin-bottom:6px}.meta{color:#475569;margin-bottom:16px}.line{font-family:Consolas,monospace;padding:2px 8px;white-space:pre-wrap;border-radius:3px}.add{background:#dcfce7;color:#166534}.del{background:#fee2e2;color:#991b1b;text-decoration:line-through}.eq{color:#334155}</style></head><body>");
        sb.AppendLine($"<h2>So sánh khác biệt văn bản PDF</h2>");
        sb.AppendLine($"<div class='meta'><b>Bản cũ:</b> {WebUtility.HtmlEncode(Path.GetFileName(leftPath))} &nbsp;|&nbsp; <b>Bản mới:</b> {WebUtility.HtmlEncode(Path.GetFileName(rightPath))} &nbsp;|&nbsp; <span style='color:#166534'>+{added} thêm</span>, <span style='color:#991b1b'>-{deleted} xoá</span></div>");
        foreach (var e in entries)
        {
            string cls = e.Op == DiffOp.Insert ? "add" : e.Op == DiffOp.Delete ? "del" : "eq";
            string prefix = e.Op == DiffOp.Insert ? "+ " : e.Op == DiffOp.Delete ? "- " : "  ";
            sb.AppendLine($"<div class='line {cls}'>{prefix}{WebUtility.HtmlEncode(e.Text)}</div>");
        }
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }
}
