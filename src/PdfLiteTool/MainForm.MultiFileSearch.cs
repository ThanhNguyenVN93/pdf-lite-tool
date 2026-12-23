using System.Text.RegularExpressions;
using PdfiumViewer;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 6.3.9 Tìm kiếm nâng cao đa file (Advanced Multi-file Search)
    // ---------------------------------------------------------------
    internal sealed class MultiSearchHit
    {
        public string FilePath { get; init; } = "";
        public string FileName { get; init; } = "";
        public int Page { get; init; }
        public string Snippet { get; init; } = "";
    }

    /// <summary>
    /// Tìm tất cả vị trí khớp của <paramref name="pattern"/> trong 1 trang và trả về đoạn trích kèm ngữ
    /// cảnh (±40 ký tự). Giới hạn tối đa 5 kết quả/trang để tránh tràn danh sách khi mẫu khớp quá nhiều lần.
    /// </summary>
    internal static List<MultiSearchHit> FindMatchesInPageText(string filePath, int pageNumber, string pageText, Regex pattern)
    {
        var hits = new List<MultiSearchHit>();
        if (string.IsNullOrEmpty(pageText)) return hits;

        foreach (Match m in pattern.Matches(pageText))
        {
            int ctxStart = Math.Max(0, m.Index - 40);
            int ctxEnd = Math.Min(pageText.Length, m.Index + m.Length + 40);
            string snippet = pageText[ctxStart..ctxEnd].Replace('\r', ' ').Replace('\n', ' ').Trim();
            hits.Add(new MultiSearchHit
            {
                FilePath = filePath,
                FileName = Path.GetFileName(filePath),
                Page = pageNumber,
                Snippet = (ctxStart > 0 ? "..." : "") + snippet + (ctxEnd < pageText.Length ? "..." : ""),
            });
            if (hits.Count >= 5) break;
        }
        return hits;
    }

    private void OpenMultiFileSearchDialog()
    {
        using var dlg = new Form
        {
            Text = "Tìm kiếm nâng cao nhiều tệp PDF",
            Width = 560,
            Height = 330,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };

        var folderBox = new TextBox { Width = 400, ReadOnly = true };
        var folderBtn = new Button { Text = "Chọn thư mục...", Width = 130, Height = 28 };
        var folderRow = new FlowLayoutPanel { Width = 510, Height = 32, Margin = new Padding(0, 0, 0, 10) };
        folderRow.Controls.AddRange(new Control[] { folderBox, folderBtn });
        folderBtn.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục chứa các tệp PDF cần tìm kiếm" };
            if (fbd.ShowDialog(dlg) == DialogResult.OK) folderBox.Text = fbd.SelectedPath;
        };

        layout.Controls.Add(new Label { Text = "Thư mục cần quét:", AutoSize = true });
        layout.Controls.Add(folderRow);

        var keywordBox = new TextBox { Width = 510, Margin = new Padding(0, 0, 0, 10) };
        layout.Controls.Add(new Label { Text = "Từ khoá hoặc mẫu Regex cần tìm:", AutoSize = true });
        layout.Controls.Add(keywordBox);

        var recursiveChk = new CheckBox { Text = "Bao gồm cả thư mục con", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 4) };
        var regexChk = new CheckBox { Text = "Mẫu tìm kiếm là Regex", AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        var caseChk = new CheckBox { Text = "Phân biệt chữ hoa/thường", AutoSize = true, Margin = new Padding(0, 0, 0, 14) };
        layout.Controls.Add(recursiveChk);
        layout.Controls.Add(regexChk);
        layout.Controls.Add(caseChk);

        var btns = new FlowLayoutPanel { Width = 510, FlowDirection = FlowDirection.RightToLeft };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 32 };
        var searchBtn = new Button { Text = "Tìm kiếm...", DialogResult = DialogResult.OK, Width = 120, Height = 32 };
        btns.Controls.AddRange(new Control[] { cancelBtn, searchBtn });
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = searchBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (string.IsNullOrWhiteSpace(folderBox.Text) || string.IsNullOrWhiteSpace(keywordBox.Text))
        {
            MessageBox.Show(this, "Hãy chọn thư mục và nhập từ khoá cần tìm.", "Tìm kiếm đa file", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Regex pattern;
        try
        {
            var opts = caseChk.Checked ? RegexOptions.None : RegexOptions.IgnoreCase;
            pattern = regexChk.Checked ? new Regex(keywordBox.Text, opts) : new Regex(Regex.Escape(keywordBox.Text), opts);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Mẫu Regex không hợp lệ:\n{ex.Message}", "Tìm kiếm đa file", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var searchOpt = recursiveChk.Checked ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        string[] files;
        try
        {
            files = Directory.GetFiles(folderBox.Text, "*.pdf", searchOpt);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không đọc được danh sách tệp trong thư mục:\n{ex.Message}", "Tìm kiếm đa file", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (files.Length == 0)
        {
            MessageBox.Show(this, "Không tìm thấy tệp PDF nào trong thư mục đã chọn.", "Tìm kiếm đa file", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var hits = new List<MultiSearchHit>();
        int filesWithError = 0;

        Cursor = Cursors.WaitCursor;
        BeginProgress($"Đang quét {files.Length} tệp PDF...", files.Length);
        try
        {
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                ReportProgress(i + 1, files.Length, $"Đang quét {Path.GetFileName(file)}");

                PdfDocument? doc = null;
                try
                {
                    doc = PdfDocument.Load(file);
                    for (int p = 0; p < doc.PageCount; p++)
                    {
                        string text = doc.GetPdfText(p) ?? string.Empty;
                        if (text.Length == 0) continue;
                        hits.AddRange(FindMatchesInPageText(file, p + 1, text, pattern));
                    }
                }
                catch
                {
                    filesWithError++;
                }
                finally
                {
                    doc?.Dispose();
                }
            }
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }

        ShowMultiSearchResults(hits, files.Length, filesWithError, keywordBox.Text);
    }

    private void ShowMultiSearchResults(List<MultiSearchHit> hits, int totalFiles, int filesWithError, string keyword)
    {
        using var dlg = new Form
        {
            Text = $"Kết quả tìm kiếm \"{keyword}\" — {hits.Count} kết quả trong {totalFiles} tệp",
            Width = 950,
            Height = 580,
            StartPosition = FormStartPosition.CenterParent,
            MinimumSize = new Size(640, 400),
        };

        var topBar = new Panel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(10, 6, 10, 4) };
        string errNote = filesWithError > 0 ? $"  (⚠ {filesWithError} tệp không đọc được, đã bỏ qua)" : "";
        topBar.Controls.Add(new Label
        {
            Text = $"Tìm thấy {hits.Count} kết quả trong {totalFiles} tệp đã quét.{errNote}  Bấm đúp để mở tệp tại đúng trang.",
            AutoSize = true,
            Dock = DockStyle.Left,
            TextAlign = ContentAlignment.MiddleLeft,
        });

        var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true };
        lv.Columns.Add("Tệp", 220);
        lv.Columns.Add("Trang", 60);
        lv.Columns.Add("Đoạn trích", 620);

        foreach (var h in hits)
        {
            var item = new ListViewItem(h.FileName);
            item.SubItems.Add(h.Page.ToString());
            item.SubItems.Add(h.Snippet);
            item.Tag = h;
            lv.Items.Add(item);
        }

        lv.DoubleClick += (_, _) =>
        {
            if (lv.SelectedItems.Count == 0) return;
            if (lv.SelectedItems[0].Tag is not MultiSearchHit h) return;
            LoadDocument(h.FilePath);
            NavigateToPage(h.Page);
        };

        dlg.Controls.Add(lv);
        dlg.Controls.Add(topBar);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }
}
