using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private static readonly string SnapshotsRootDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "snapshots");

    // ---------------------------------------------------------------
    // 1. Tự động tạo Cây Mục lục PDF theo Tiêu đề / Từ khóa (Auto-Bookmark)
    // ---------------------------------------------------------------
    private void OpenAutoBookmarkGeneratorDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi tạo cây mục lục tự động.", "Tạo Mục lục PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Tự động tạo Cây Mục lục PDF (Bookmarks) — {Path.GetFileName(_filePath)}",
            Width = 820,
            Height = 560,
            MinimumSize = new Size(700, 480),
            StartPosition = FormStartPosition.CenterParent,
        };

        var leftFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 310,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(12),
            BackColor = UiTheme.SurfaceAlt,
        };

        leftFlow.Controls.Add(new Label { Text = "MẪU NHẬN DIỆN TIÊU ĐỀ", Font = new Font("Segoe UI", 9f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 6) });
        var chkChuong = new CheckBox { Text = "Chương (vd: Chương 1, Chương I...)", Checked = true, AutoSize = true };
        var chkDieu = new CheckBox { Text = "Điều (vd: Điều 1., Điều 12:...)", Checked = true, AutoSize = true };
        var chkPhan = new CheckBox { Text = "Phần / Mục (vd: Phần I, Mục 2...)", Checked = true, AutoSize = true };
        var chkMucSo = new CheckBox { Text = "Đề mục đánh số (vd: 1. Tổng quan, 1.1...)", Checked = false, AutoSize = true };

        leftFlow.Controls.AddRange(new Control[] { chkChuong, chkDieu, chkPhan, chkMucSo });

        leftFlow.Controls.Add(new Label { Text = "Regex / Từ khoá tuỳ chỉnh (1 mẫu/dòng):", AutoSize = true, Margin = new Padding(0, 10, 0, 4) });
        var customBox = new TextBox
        {
            Multiline = true,
            Width = 280,
            Height = 85,
            ScrollBars = ScrollBars.Vertical,
            PlaceholderText = "Ví dụ:\nPhụ lục\n^BÀI\\s+\\d+",
        };
        leftFlow.Controls.Add(customBox);

        var scanBtn = new Button { Text = "🔍 Quét tìm đề mục", Width = 280, Height = 34, Margin = new Padding(0, 10, 0, 6) };
        var saveBtn = new Button { Text = "💾 Gắn Mục lục & Lưu PDF...", Width = 280, Height = 34, Enabled = false };
        leftFlow.Controls.AddRange(new Control[] { scanBtn, saveBtn });

        var listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            GridLines = true,
        };
        listView.Columns.Add("Trang", 65);
        listView.Columns.Add("Tiêu đề Mục lục", 410);

        var foundItems = new List<(int Page, string Title)>();

        scanBtn.Click += (_, _) =>
        {
            foundItems.Clear();
            listView.Items.Clear();

            var regexes = new List<Regex>();
            if (chkChuong.Checked) regexes.Add(new Regex(@"^(?:CHƯƠNG|Chương)\s+[IVXLCDM\d]+\b.*$", RegexOptions.Compiled));
            if (chkDieu.Checked) regexes.Add(new Regex(@"^(?:ĐIỀU|Điều)\s+\d+[\.:].*$", RegexOptions.Compiled));
            if (chkPhan.Checked) regexes.Add(new Regex(@"^(?:PHẦN|Phần|MỤC|Mục)\s+[IVXLCDM\d]+\b.*$", RegexOptions.Compiled));
            if (chkMucSo.Checked) regexes.Add(new Regex(@"^\d+(?:\.\d+){0,2}[\.\)]\s+\p{L}.*$", RegexOptions.Compiled));

            foreach (string line in customBox.Lines.Select(l => l.Trim()).Where(l => !string.IsNullOrEmpty(l)))
            {
                try { regexes.Add(new Regex(line, RegexOptions.IgnoreCase | RegexOptions.Compiled)); }
                catch { regexes.Add(new Regex(Regex.Escape(line), RegexOptions.IgnoreCase | RegexOptions.Compiled)); }
            }

            if (regexes.Count == 0) return;

            var seen = new HashSet<(int, string)>();
            for (int p = 0; p < _pageCount; p++)
            {
                string raw = _document.GetPdfText(p) ?? "";
                foreach (string rawLine in raw.Replace("\r\n", "\n").Split('\n'))
                {
                    string line = rawLine.Trim();
                    if (line.Length < 3 || line.Length > 120) continue;
                    if (regexes.Any(rx => rx.IsMatch(line)) && seen.Add((p + 1, line)))
                    {
                        foundItems.Add((p + 1, line));
                        var lv = new ListViewItem($"Tr.{p + 1}") { Checked = true, Tag = (p + 1, line) };
                        lv.SubItems.Add(line);
                        listView.Items.Add(lv);
                    }
                }
            }

            saveBtn.Enabled = listView.Items.Count > 0;
            if (listView.Items.Count == 0)
            {
                MessageBox.Show(dlg, "Không tìm thấy đề mục nào khớp.", "Tạo Mục lục PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };

        saveBtn.Click += (_, _) =>
        {
            var selected = listView.CheckedItems.Cast<ListViewItem>()
                .Select(i => ((int Page, string Title))i.Tag!)
                .ToList();
            if (selected.Count == 0) return;

            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF đã gắn cây Mục lục",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_mucluc.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
                foreach (var (pageNum, title) in selected)
                {
                    if (pageNum >= 1 && pageNum <= doc.PageCount)
                    {
                        doc.Outlines.Add(title, doc.Pages[pageNum - 1], true);
                    }
                }
                doc.Save(sfd.FileName);
                AppLogger.Info("AutoBookmark", $"Đã gắn {selected.Count} bookmark -> '{sfd.FileName}'");
                MessageBox.Show(dlg, $"Đã gắn {selected.Count} mục vào cây Mục lục PDF!", "Tạo Mục lục PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                LoadDocument(sfd.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(dlg, $"Gắn Mục lục thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        dlg.Controls.Add(listView);
        dlg.Controls.Add(leftFlow);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    // ---------------------------------------------------------------
    // 2. Chụp & Lưu Phiên bản dự phòng (Version Snapshots & Khôi phục)
    // ---------------------------------------------------------------
    private sealed class SnapshotMeta
    {
        public string Id { get; set; } = "";
        public string CreatedAt { get; set; } = "";
        public string Note { get; set; } = "";
        public long SizeBytes { get; set; }
        public string FileName { get; set; } = "";
    }

    private void OpenVersionSnapshotsDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi quản lý phiên bản dự phòng.", "Phiên bản dự phòng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_filePath.ToLowerInvariant())))[..16];
        string snapDir = Path.Combine(SnapshotsRootDir, keyHash);
        string indexFile = Path.Combine(snapDir, "index.json");

        List<SnapshotMeta> LoadMeta()
        {
            try
            {
                if (File.Exists(indexFile))
                    return JsonSerializer.Deserialize<List<SnapshotMeta>>(File.ReadAllText(indexFile)) ?? new();
            }
            catch { }
            return new();
        }

        void SaveMeta(List<SnapshotMeta> items)
        {
            Directory.CreateDirectory(snapDir);
            File.WriteAllText(indexFile, JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
        }

        using var dlg = new Form
        {
            Text = $"Phiên bản dự phòng (Snapshots) — {Path.GetFileName(_filePath)}",
            Width = 700,
            Height = 460,
            MinimumSize = new Size(600, 380),
            StartPosition = FormStartPosition.CenterParent,
        };

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(10, 8, 10, 6),
            BackColor = UiTheme.SurfaceAlt,
        };
        var takeBtn = new Button { Text = "📸 Chụp mốc dự phòng ngay", Width = 185, Height = 30 };
        var restoreBtn = new Button { Text = "↩ Khôi phục / Mở bản này", Width = 185, Height = 30, Enabled = false };
        var delBtn = new Button { Text = "Xoá mốc", Width = 85, Height = 30, Enabled = false };
        topBar.Controls.AddRange(new Control[] { takeBtn, restoreBtn, delBtn });

        var listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
        };
        listView.Columns.Add("Thời gian chụp", 165);
        listView.Columns.Add("Dung lượng", 100);
        listView.Columns.Add("Ghi chú phiên bản", 390);

        var snapshots = new List<SnapshotMeta>();

        void RefreshSnapshots()
        {
            snapshots = LoadMeta();
            listView.Items.Clear();
            foreach (var s in snapshots.OrderByDescending(x => x.CreatedAt))
            {
                var lv = new ListViewItem(s.CreatedAt) { Tag = s };
                lv.SubItems.Add(FormatFileSize(s.SizeBytes));
                lv.SubItems.Add(s.Note);
                listView.Items.Add(lv);
            }
            restoreBtn.Enabled = delBtn.Enabled = false;
        }

        listView.SelectedIndexChanged += (_, _) =>
        {
            bool has = listView.SelectedItems.Count > 0;
            restoreBtn.Enabled = delBtn.Enabled = has;
        };

        takeBtn.Click += (_, _) =>
        {
            string? note = PromptInput("Chụp mốc dự phòng", "Nhập ghi chú cho phiên bản này:", $"Trước khi chỉnh sửa ({DateTime.Now:HH:mm})");
            if (note == null) return;

            Directory.CreateDirectory(snapDir);
            string id = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            string snapFile = $"{id}.pdf";
            string fullSnapPath = Path.Combine(snapDir, snapFile);
            File.Copy(_filePath, fullSnapPath, overwrite: true);

            snapshots.Add(new SnapshotMeta
            {
                Id = id,
                CreatedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"),
                Note = note.Trim(),
                SizeBytes = new FileInfo(fullSnapPath).Length,
                FileName = snapFile,
            });
            SaveMeta(snapshots);
            RefreshSnapshots();
            AppLogger.Info("Snapshots", $"Đã chụp mốc '{id}' cho '{_filePath}'");
        };

        restoreBtn.Click += (_, _) =>
        {
            if (listView.SelectedItems.Count == 0) return;
            var meta = (SnapshotMeta)listView.SelectedItems[0].Tag!;
            string fullSnapPath = Path.Combine(snapDir, meta.FileName);
            if (!File.Exists(fullSnapPath))
            {
                MessageBox.Show(dlg, "Không tìm thấy tệp snapshot trên đĩa.", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu bản khôi phục",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_khoiphuc.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
            File.Copy(fullSnapPath, sfd.FileName, overwrite: true);
            dlg.DialogResult = DialogResult.OK;
            LoadDocument(sfd.FileName);
        };

        delBtn.Click += (_, _) =>
        {
            if (listView.SelectedItems.Count == 0) return;
            var meta = (SnapshotMeta)listView.SelectedItems[0].Tag!;
            string fullSnapPath = Path.Combine(snapDir, meta.FileName);
            try { if (File.Exists(fullSnapPath)) File.Delete(fullSnapPath); } catch { }
            snapshots.RemoveAll(s => s.Id == meta.Id);
            SaveMeta(snapshots);
            RefreshSnapshots();
        };

        dlg.Controls.Add(listView);
        dlg.Controls.Add(topBar);
        UiTheme.StyleDialog(dlg);
        RefreshSnapshots();
        dlg.ShowDialog(this);
    }

    // ---------------------------------------------------------------
    // 3. Bảng Tổng hợp Phím tắt toàn ứng dụng (F1 — Shortcut Cheat-Sheet)
    // ---------------------------------------------------------------
    private void OpenShortcutCheatSheetDialog()
    {
        var shortcuts = new (string Group, string Key, string Desc)[]
        {
            ("Tệp & Tab", "Ctrl + O", "Mở tệp PDF, Ảnh hoặc Văn bản"),
            ("Tệp & Tab", "Ctrl + S", "Lưu tệp PDF (áp dụng góc xoay hiện tại)"),
            ("Tệp & Tab", "Ctrl + P", "Mở hộp thoại In tài liệu hiện đại"),
            ("Tệp & Tab", "Ctrl + W", "Đóng tab tài liệu đang xem"),
            ("Tệp & Tab", "Ctrl + Tab / Ctrl + Shift + Tab", "Chuyển qua lại giữa các tab PDF đang mở"),
            ("Tệp & Tab", "Ctrl + V", "Dán ảnh từ Clipboard thành PDF mới"),

            ("Tìm kiếm & Điều hướng", "Ctrl + Shift + P", "Mở bảng tìm & chạy nhanh mọi công cụ (Command Palette)"),
            ("Tìm kiếm & Điều hướng", "Ctrl + F", "Tìm kiếm văn bản trong PDF"),
            ("Tìm kiếm & Điều hướng", "Ctrl + G", "Nhảy nhanh tới số trang"),
            ("Tìm kiếm & Điều hướng", "Ctrl + K", "Tìm nhanh Mục lục / Trang đã ghim / Tab"),
            ("Tìm kiếm & Điều hướng", "Ctrl + D", "Ghim trang hiện tại kèm ghi chú"),
            ("Tìm kiếm & Điều hướng", "Alt + ← / Alt + →", "Quay lại / Tiến tới vị trí trang trước đó"),

            ("Xem & Thu phóng", "Ctrl + 0", "Đưa tỉ lệ thu phóng về 100%"),
            ("Xem & Thu phóng", "Ctrl + Shift + F", "Thu phóng vừa khít cả trang (Fit Page)"),
            ("Xem & Thu phóng", "Ctrl + Shift + T", "Mở Lưới tổng quan các trang (Page Grid)"),
            ("Xem & Thu phóng", "F11", "Bật / tắt chế độ Toàn màn hình"),
            ("Xem & Thu phóng", "Giữ phím Z", "Kính lúp soi chi tiết vùng trỏ chuột"),
            ("Xem & Thu phóng", "Alt + Kéo chuột", "Khoanh vùng phóng to (Marquee Zoom)"),
            ("Xem & Thu phóng", "Shift + Space", "Bật / tắt tự động cuộn trang"),

            ("Âm thanh & Hệ thống", "Ctrl + Shift + B", "Ghim câu đang nghe trong TTS"),
            ("Âm thanh & Hệ thống", "F1", "Mở bảng tra cứu phím tắt này"),
            ("Sidebar Trang", "Delete", "Xoá trang đang chọn trên thanh thumbnail"),
        };

        using var dlg = new Form
        {
            Text = "Bảng Tổng hợp Phím tắt PDF-lite Tool (F1)",
            Width = 700,
            Height = 520,
            MinimumSize = new Size(580, 420),
            StartPosition = FormStartPosition.CenterParent,
        };

        var filterBox = new TextBox
        {
            Dock = DockStyle.Top,
            Font = new Font("Segoe UI", 10.5f),
            PlaceholderText = "Lọc phím tắt hoặc mô tả...",
        };

        var lv = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
        };
        lv.Columns.Add("Nhóm", 145);
        lv.Columns.Add("Phím tắt", 185);
        lv.Columns.Add("Chức năng", 340);

        void Populate(string q)
        {
            lv.Items.Clear();
            string normQ = RemoveVietnameseDiacritics(q.Trim());
            foreach (var s in shortcuts)
            {
                string hay = RemoveVietnameseDiacritics($"{s.Group} {s.Key} {s.Desc}");
                if (string.IsNullOrEmpty(normQ) || hay.Contains(normQ, StringComparison.OrdinalIgnoreCase))
                {
                    var item = new ListViewItem(s.Group);
                    item.SubItems.Add(s.Key);
                    item.SubItems.Add(s.Desc);
                    lv.Items.Add(item);
                }
            }
        }

        filterBox.TextChanged += (_, _) => Populate(filterBox.Text);
        dlg.KeyPreview = true;
        dlg.KeyDown += (_, ke) => { if (ke.KeyCode == Keys.Escape) dlg.Close(); };

        dlg.Controls.Add(lv);
        dlg.Controls.Add(filterBox);
        UiTheme.StyleDialog(dlg);
        Populate("");
        dlg.ShowDialog(this);
    }

    // ---------------------------------------------------------------
    // 4. Xuất Bảng / Văn bản PDF sang Markdown (.md) & JSON (.json)
    // ---------------------------------------------------------------
    private void OpenExportMarkdownJsonDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi xuất Markdown / JSON.", "Xuất Markdown / JSON", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Xuất Markdown & JSON cho Dev / Notion — {Path.GetFileName(_filePath)}",
            Width = 820,
            Height = 580,
            MinimumSize = new Size(700, 480),
            StartPosition = FormStartPosition.CenterParent,
        };

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(10, 8, 10, 6),
            BackColor = UiTheme.SurfaceAlt,
        };

        var formatCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 195 };
        formatCombo.Items.AddRange(new object[] { "Markdown (.md + tự nhận bảng)", "JSON có cấu trúc (.json)" });
        formatCombo.SelectedIndex = 0;

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 185 };
        scopeCombo.Items.AddRange(new object[] { $"Chỉ trang hiện tại (Tr.{_selectedPage})", "Toàn bộ các trang" });
        scopeCombo.SelectedIndex = 0;

        var copyBtn = new Button { Text = "📋 Copy Clipboard", Width = 130, Height = 30 };
        var saveBtn = new Button { Text = "💾 Lưu tệp...", Width = 115, Height = 30 };
        topBar.Controls.AddRange(new Control[] { formatCombo, scopeCombo, copyBtn, saveBtn });

        var previewBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            Font = new Font("Consolas", 10f),
            WordWrap = false,
        };

        string BuildOutput()
        {
            int startP = scopeCombo.SelectedIndex == 0 ? _selectedPage - 1 : 0;
            int endP = scopeCombo.SelectedIndex == 0 ? _selectedPage - 1 : _pageCount - 1;

            if (formatCombo.SelectedIndex == 1)
            {
                var pagesObj = new List<object>();
                for (int p = startP; p <= endP; p++)
                {
                    string txt = _document.GetPdfText(p) ?? "";
                    var lines = txt.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).Where(l => !string.IsNullOrEmpty(l)).ToArray();
                    pagesObj.Add(new { page = p + 1, lineCount = lines.Length, text = txt, lines });
                }
                return JsonSerializer.Serialize(new { file = Path.GetFileName(_filePath), pageCount = _pageCount, pages = pagesObj },
                    new JsonSerializerOptions { WriteIndented = true });
            }

            var md = new StringBuilder();
            md.AppendLine($"# {Path.GetFileNameWithoutExtension(_filePath)}");
            md.AppendLine();
            for (int p = startP; p <= endP; p++)
            {
                md.AppendLine($"## Trang {p + 1}");
                md.AppendLine();
                string raw = _document.GetPdfText(p) ?? "";
                var lines = raw.Replace("\r\n", "\n").Split('\n');
                var tableBuf = new List<string[]>();

                void FlushTable()
                {
                    if (tableBuf.Count == 0) return;
                    if (tableBuf.Count >= 2)
                    {
                        int cols = tableBuf.Max(r => r.Length);
                        md.AppendLine("| " + string.Join(" | ", tableBuf[0].Concat(Enumerable.Repeat("", cols - tableBuf[0].Length))) + " |");
                        md.AppendLine("| " + string.Join(" | ", Enumerable.Repeat("---", cols)) + " |");
                        for (int r = 1; r < tableBuf.Count; r++)
                        {
                            md.AppendLine("| " + string.Join(" | ", tableBuf[r].Concat(Enumerable.Repeat("", cols - tableBuf[r].Length))) + " |");
                        }
                        md.AppendLine();
                    }
                    else
                    {
                        md.AppendLine(string.Join("  ", tableBuf[0]));
                    }
                    tableBuf.Clear();
                }

                foreach (string rawLine in lines)
                {
                    string trimmed = rawLine.Trim();
                    if (string.IsNullOrEmpty(trimmed)) { FlushTable(); continue; }
                    var cells = Regex.Split(trimmed, @"\s{2,}|\t").Where(c => !string.IsNullOrWhiteSpace(c)).ToArray();
                    if (cells.Length >= 2)
                    {
                        tableBuf.Add(cells);
                    }
                    else
                    {
                        FlushTable();
                        md.AppendLine(trimmed);
                    }
                }
                FlushTable();
                md.AppendLine();
            }
            return md.ToString();
        }

        void RefreshPreview() => previewBox.Text = BuildOutput();

        formatCombo.SelectedIndexChanged += (_, _) => RefreshPreview();
        scopeCombo.SelectedIndexChanged += (_, _) => RefreshPreview();
        copyBtn.Click += (_, _) =>
        {
            Clipboard.SetText(previewBox.Text);
            MessageBox.Show(dlg, "Đã copy vào Clipboard.", "Xuất Markdown / JSON", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        saveBtn.Click += (_, _) =>
        {
            bool isJson = formatCombo.SelectedIndex == 1;
            using var sfd = new SaveFileDialog
            {
                Filter = isJson ? "JSON (*.json)|*.json" : "Markdown (*.md)|*.md",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}.{(isJson ? "json" : "md")}",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
            File.WriteAllText(sfd.FileName, previewBox.Text, Encoding.UTF8);
            MessageBox.Show(dlg, $"Đã lưu:\n{sfd.FileName}", "Xuất Markdown / JSON", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        dlg.Controls.Add(previewBox);
        dlg.Controls.Add(topBar);
        UiTheme.StyleDialog(dlg);
        RefreshPreview();
        dlg.ShowDialog(this);
    }
}
