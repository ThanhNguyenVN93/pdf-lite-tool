using System.Drawing.Imaging;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Guna.UI2.WinForms;
using PdfiumViewer;
using Tesseract;

namespace PdfLiteTool;

public partial class MainForm
{
    private static readonly HttpClient SmartHttpClient = new() { Timeout = TimeSpan.FromSeconds(18) };

    // ---------------------------------------------------------------
    // Nhóm 4.6: Đổi tên file thông minh theo nội dung (Smart Rename)
    // ---------------------------------------------------------------
    private void SmartRenamePdfDialog()
    {
        using var dlg = new Form
        {
            Text = "Đổi tên file thông minh theo nội dung (Smart Rename)",
            Width = 760,
            Height = 520,
            MinimumSize = new Size(640, 440),
            StartPosition = FormStartPosition.CenterParent,
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12),
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Hàng 1: Chọn nguồn & Mẫu tên
        var topBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(0, 0, 0, 6) };
        var addCurrentBtn = UiTheme.CreateSecondaryButton("Thêm tệp đang mở", 145, 30);
        addCurrentBtn.Enabled = _document != null && !string.IsNullOrEmpty(_filePath);
        var addFilesBtn = UiTheme.CreateSecondaryButton("Chọn nhiều PDF...", 145, 30, UiIcons.IconKind.Open);

        var patternLbl = new Label { Text = "Mẫu tên:", AutoSize = true, Margin = new Padding(12, 7, 4, 0) };
        var patternCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 225, Margin = new Padding(0, 4, 8, 0) };
        patternCombo.Items.AddRange(new object[]
        {
            "{Ngay}_{TieuDe}",
            "{Ngay}_{SoHieu}_{TieuDe}",
            "{SoHieu}_{TieuDe}",
            "{TieuDe}",
            "{YYYY}-{MM}_{TieuDe}",
        });
        patternCombo.SelectedIndex = 0;
        _toolTip.SetToolTip(patternCombo, "Có thể tự gõ mẫu với: {Ngay}, {YYYY}, {MM}, {DD}, {SoHieu}, {TieuDe}");

        var noAccentCheck = new CheckBox { Text = "Không dấu (gạch ngang)", AutoSize = true, Checked = true, Margin = new Padding(6, 7, 0, 0) };
        topBar.Controls.AddRange(new Control[] { addCurrentBtn, addFilesBtn, patternLbl, patternCombo, noAccentCheck });

        // Hàng 2: Nút phân tích & trạng thái
        var midBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(0, 0, 0, 6) };
        var analyzeBtn = UiTheme.CreatePrimaryButton("Phân tích nội dung trang 1", 195, 30, UiIcons.IconKind.SmartRename);
        var statusLbl = new Label { Text = "Thêm tệp PDF rồi bấm 'Phân tích nội dung trang 1' để gợi ý tên chuẩn.", AutoSize = true, Margin = new Padding(10, 7, 0, 0), ForeColor = UiTheme.TextMuted };
        midBar.Controls.AddRange(new Control[] { analyzeBtn, statusLbl });

        // Hàng 3: Bảng tên cũ -> tên mới (cho phép sửa trực tiếp)
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = UiTheme.Surface,
            BorderStyle = BorderStyle.FixedSingle,
            RowHeadersVisible = false,
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "OldName", HeaderText = "Tên hiện tại", ReadOnly = true, FillWeight = 38 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "NewName", HeaderText = "Tên gợi ý (có thể sửa trực tiếp)", ReadOnly = false, FillWeight = 47 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Trạng thái", ReadOnly = true, FillWeight = 15 });
        var fullPaths = new List<string>();
        var undoRenameHistory = new List<(string NewPath, string OldPath)>();

        // Hàng 4: Đổi tên & Hoàn tác
        var bottomBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        var closeBtn = UiTheme.CreateSecondaryButton("Đóng", 85, 32);
        var renameBtn = UiTheme.CreatePrimaryButton("Thực hiện đổi tên", 160, 32, UiIcons.IconKind.CheckMark);
        renameBtn.Enabled = false;
        var undoBtn = UiTheme.CreateSecondaryButton("Hoàn tác đổi tên", 140, 32, UiIcons.IconKind.Undo);
        undoBtn.Enabled = false;
        bottomBar.Controls.AddRange(new Control[] { closeBtn, renameBtn, undoBtn });

        root.Controls.Add(topBar, 0, 0);
        root.Controls.Add(midBar, 0, 1);
        root.Controls.Add(grid, 0, 2);
        root.Controls.Add(bottomBar, 0, 3);
        dlg.Controls.Add(root);

        void AddFilePaths(IEnumerable<string> paths)
        {
            foreach (var p in paths)
            {
                if (!File.Exists(p) || fullPaths.Contains(p, StringComparer.OrdinalIgnoreCase)) continue;
                fullPaths.Add(p);
                grid.Rows.Add(Path.GetFileName(p), Path.GetFileName(p), "Chờ phân tích");
            }
        }

        if (_document != null && !string.IsNullOrEmpty(_filePath))
        {
            AddFilePaths(new[] { _filePath });
        }

        addCurrentBtn.Click += (_, _) =>
        {
            if (_filePath != null) AddFilePaths(new[] { _filePath });
        };

        addFilesBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Multiselect = true,
                Title = "Chọn các tệp PDF cần đổi tên thông minh",
            };
            if (ofd.ShowDialog(dlg) == DialogResult.OK)
                AddFilePaths(ofd.FileNames);
        };

        closeBtn.Click += (_, _) => dlg.Close();

        analyzeBtn.Click += async (_, _) =>
        {
            if (fullPaths.Count == 0)
            {
                MessageBox.Show(dlg, "Hãy thêm ít nhất một tệp PDF.", "Smart Rename", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string patternTemplate = string.IsNullOrWhiteSpace(patternCombo.Text) ? "{Ngay}_{TieuDe}" : patternCombo.Text.Trim();
            bool stripAccents = noAccentCheck.Checked;
            var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
            var langCode = GetSelectedOcrLangCode(tessdataPath);

            analyzeBtn.Enabled = false;
            renameBtn.Enabled = false;
            dlg.Cursor = Cursors.WaitCursor;
            statusLbl.Text = $"Đang đọc tiêu đề & ngày tháng của {fullPaths.Count} tệp...";

            try
            {
                var snapshotPaths = fullPaths.ToList();
                var suggestions = await Task.Run(() =>
                {
                    var list = new List<string>(snapshotPaths.Count);
                    foreach (var p in snapshotPaths)
                    {
                        string text = ExtractFirstPageTextForRename(p, tessdataPath, langCode);
                        list.Add(SuggestSmartFileName(text, Path.GetFileNameWithoutExtension(p), patternTemplate, stripAccents));
                    }
                    return list;
                });

                for (int i = 0; i < suggestions.Count && i < grid.Rows.Count; i++)
                {
                    grid.Rows[i].Cells[1].Value = suggestions[i];
                    grid.Rows[i].Cells[2].Value = "Sẵn sàng";
                }
                renameBtn.Enabled = suggestions.Count > 0;
                statusLbl.Text = "Đã gợi ý tên xong. Bạn có thể bấm vào ô 'Tên gợi ý' để chỉnh lại trước khi đổi.";
            }
            catch (Exception ex)
            {
                AppLogger.Error("SmartRename", "Phân tích nội dung thất bại", ex);
                statusLbl.Text = $"Lỗi: {ex.Message}";
            }
            finally
            {
                analyzeBtn.Enabled = true;
                dlg.Cursor = Cursors.Default;
            }
        };

        renameBtn.Click += (_, _) =>
        {
            int renamedCount = 0;
            string? reopenedActivePath = null;
            int savedPage = _selectedPage;
            float savedZoom = _zoom;
            PdfRotation savedRot = _rotation;
            undoRenameHistory.Clear();

            for (int i = 0; i < grid.Rows.Count && i < fullPaths.Count; i++)
            {
                string oldPath = fullPaths[i];
                string? newName = grid.Rows[i].Cells[1].Value?.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(newName)) continue;
                if (!newName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) newName += ".pdf";
                newName = SanitizeFileNameChars(newName);

                string dir = Path.GetDirectoryName(oldPath) ?? "";
                string newPath = Path.Combine(dir, newName);

                if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
                {
                    grid.Rows[i].Cells[2].Value = "Giữ nguyên";
                    continue;
                }

                // Tránh trùng tên file đã tồn tại
                if (File.Exists(newPath))
                {
                    string stem = Path.GetFileNameWithoutExtension(newName);
                    int n = 2;
                    while (File.Exists(Path.Combine(dir, $"{stem}_{n}.pdf"))) n++;
                    newPath = Path.Combine(dir, $"{stem}_{n}.pdf");
                }

                try
                {
                    bool isCurrentlyOpen = string.Equals(oldPath, _filePath, StringComparison.OrdinalIgnoreCase);
                    if (isCurrentlyOpen && _activeTabIndex >= 0 && _activeTabIndex < _tabs.Count)
                    {
                        _tabs[_activeTabIndex].Document.Dispose();
                        _document = null;
                    }

                    File.Move(oldPath, newPath);
                    undoRenameHistory.Add((newPath, oldPath));
                    fullPaths[i] = newPath;
                    grid.Rows[i].Cells[0].Value = Path.GetFileName(newPath);
                    grid.Rows[i].Cells[1].Value = Path.GetFileName(newPath);
                    grid.Rows[i].Cells[2].Value = "Đã đổi tên";
                    renamedCount++;

                    if (isCurrentlyOpen)
                    {
                        reopenedActivePath = newPath;
                    }
                    _recentFiles.RemoveAll(p => string.Equals(p, oldPath, StringComparison.OrdinalIgnoreCase) || string.Equals(p, newPath, StringComparison.OrdinalIgnoreCase));
                    _recentFiles.Insert(0, newPath);
                    if (_recentFiles.Count > MaxRecentFiles) _recentFiles.RemoveRange(MaxRecentFiles, _recentFiles.Count - MaxRecentFiles);
                    SaveRecentFiles();
                }
                catch (Exception ex)
                {
                    grid.Rows[i].Cells[2].Value = $"Lỗi: {ex.Message}";
                }
            }

            if (!string.IsNullOrEmpty(reopenedActivePath) && File.Exists(reopenedActivePath))
            {
                if (_activeTabIndex >= 0 && _activeTabIndex < _tabs.Count)
                {
                    _tabs[_activeTabIndex].FilePath = reopenedActivePath;
                    _tabs[_activeTabIndex].Document = PdfDocument.Load(OpenPdfSharedStream(reopenedActivePath));
                    _document = _tabs[_activeTabIndex].Document;
                    _filePath = reopenedActivePath;
                    _selectedPage = Math.Clamp(savedPage, 0, Math.Max(0, _pageCount - 1));
                    _zoom = savedZoom;
                    _rotation = savedRot;
                    UpdateDocumentProperties();
                    RebuildTabStrip();
                    RenderCurrentPage();
                }
                else
                {
                    LoadDocument(reopenedActivePath);
                }
            }

            undoBtn.Enabled = undoRenameHistory.Count > 0;
            statusLbl.Text = $"Đã đổi tên thành công {renamedCount} tệp.";
            AppLogger.Info("SmartRename", $"Đã đổi tên {renamedCount} tệp PDF.");
        };

        undoBtn.Click += (_, _) =>
        {
            if (undoRenameHistory.Count == 0) return;
            int restored = 0;
            string? reopenedActivePath = null;
            int savedPage = _selectedPage;
            float savedZoom = _zoom;
            PdfRotation savedRot = _rotation;

            foreach (var (curPath, origPath) in undoRenameHistory)
            {
                if (!File.Exists(curPath) || File.Exists(origPath)) continue;
                try
                {
                    bool isOpen = string.Equals(curPath, _filePath, StringComparison.OrdinalIgnoreCase);
                    if (isOpen && _activeTabIndex >= 0 && _activeTabIndex < _tabs.Count)
                    {
                        _tabs[_activeTabIndex].Document.Dispose();
                        _document = null;
                    }
                    File.Move(curPath, origPath);
                    int idx = fullPaths.FindIndex(p => string.Equals(p, curPath, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0 && idx < grid.Rows.Count)
                    {
                        fullPaths[idx] = origPath;
                        grid.Rows[idx].Cells[0].Value = Path.GetFileName(origPath);
                        grid.Rows[idx].Cells[1].Value = Path.GetFileName(origPath);
                        grid.Rows[idx].Cells[2].Value = "Đã hoàn tác";
                    }
                    if (isOpen) reopenedActivePath = origPath;
                    restored++;
                }
                catch { /* bỏ qua file đang bận */ }
            }

            if (!string.IsNullOrEmpty(reopenedActivePath) && File.Exists(reopenedActivePath) && _activeTabIndex >= 0 && _activeTabIndex < _tabs.Count)
            {
                _tabs[_activeTabIndex].FilePath = reopenedActivePath;
                _tabs[_activeTabIndex].Document = PdfDocument.Load(OpenPdfSharedStream(reopenedActivePath));
                _document = _tabs[_activeTabIndex].Document;
                _filePath = reopenedActivePath;
                _selectedPage = Math.Clamp(savedPage, 0, Math.Max(0, _pageCount - 1));
                _zoom = savedZoom;
                _rotation = savedRot;
                UpdateDocumentProperties();
                RebuildTabStrip();
                RenderCurrentPage();
            }

            undoRenameHistory.Clear();
            undoBtn.Enabled = false;
            statusLbl.Text = $"Đã hoàn tác {restored} tệp về tên ban đầu.";
        };

        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    private static string ExtractFirstPageTextForRename(string pdfPath, string tessdataPath, string? langCode)
    {
        try
        {
            using var doc = PdfDocument.Load(pdfPath);
            if (doc.PageCount == 0) return "";

            string text = doc.GetPdfText(0)?.Trim() ?? "";
            if (text.Length >= 40) return text;

            if (string.IsNullOrEmpty(langCode) || !Directory.Exists(tessdataPath)) return text;

            var sizePts = doc.PageSizes[0];
            const float dpi = 180f;
            int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72f * dpi), 300, 2400);
            int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72f * dpi), 300, 3200);
            using var bmp = (Bitmap)doc.Render(0, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
            var tempPng = Path.Combine(Path.GetTempPath(), $"pdflitetool_rename_{Guid.NewGuid():N}.png");
            try
            {
                bmp.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);
                using var engine = new TesseractEngine(tessdataPath, langCode, EngineMode.Default);
                using var pix = Pix.LoadFromFile(tempPng);
                using var page = engine.Process(pix);
                return page.GetText()?.Trim() ?? text;
            }
            finally
            {
                if (File.Exists(tempPng)) { try { File.Delete(tempPng); } catch { } }
            }
        }
        catch
        {
            return "";
        }
    }

    private static string SuggestSmartFileName(string pageText, string fallbackStem, string patternTemplate, bool stripAccents)
    {
        string datePart = ExtractDateForFileName(pageText) ?? DateTime.Now.ToString("yyyy-MM-dd");
        string[] dateParts = datePart.Split('-');
        string yyyy = dateParts.Length == 3 ? dateParts[0] : DateTime.Now.ToString("yyyy");
        string mm = dateParts.Length == 3 ? dateParts[1] : DateTime.Now.ToString("MM");
        string dd = dateParts.Length == 3 ? dateParts[2] : DateTime.Now.ToString("dd");

        string docNumPart = ExtractDocNumberForFileName(pageText) ?? "";
        string titlePart = ExtractTitleForFileName(pageText);

        if (string.IsNullOrWhiteSpace(titlePart))
            titlePart = fallbackStem;

        string FormatSlug(string s)
        {
            string baseStr = stripAccents ? RemoveVietnameseDiacritics(s) : s;
            baseStr = Regex.Replace(baseStr, @"[^\p{L}\p{N}\s_-]", " ");
            baseStr = Regex.Replace(baseStr, @"\s+", "-").Trim('-', '_');
            if (baseStr.Length > 72) baseStr = baseStr[..72].TrimEnd('-');
            return string.IsNullOrEmpty(baseStr) ? "Tai-lieu" : baseStr;
        }

        string titleSlug = FormatSlug(titlePart);
        string numSlug = string.IsNullOrEmpty(docNumPart) ? "" : FormatSlug(docNumPart);

        string stem = patternTemplate
            .Replace("{Ngay}", datePart, StringComparison.OrdinalIgnoreCase)
            .Replace("{Ngày}", datePart, StringComparison.OrdinalIgnoreCase)
            .Replace("{YYYY}", yyyy, StringComparison.OrdinalIgnoreCase)
            .Replace("{MM}", mm, StringComparison.OrdinalIgnoreCase)
            .Replace("{DD}", dd, StringComparison.OrdinalIgnoreCase)
            .Replace("{SoHieu}", numSlug, StringComparison.OrdinalIgnoreCase)
            .Replace("{Số-hiệu}", numSlug, StringComparison.OrdinalIgnoreCase)
            .Replace("{TieuDe}", titleSlug, StringComparison.OrdinalIgnoreCase)
            .Replace("{Tiêu-đề}", titleSlug, StringComparison.OrdinalIgnoreCase);

        stem = Regex.Replace(stem, @"[_-]{2,}", "_").Trim('_', '-', ' ');
        if (string.IsNullOrWhiteSpace(stem)) stem = titleSlug;

        return SanitizeFileNameChars(stem) + ".pdf";
    }

    private static string? ExtractDateForFileName(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        // "ngày 23 tháng 12 năm 2026"
        var vnMatch = Regex.Match(text, @"ng[aà]y\s+(\d{1,2})\s+th[aá]ng\s+(\d{1,2})\s+n[aă]m\s+(\d{4})", RegexOptions.IgnoreCase);
        if (vnMatch.Success &&
            int.TryParse(vnMatch.Groups[1].Value, out int d1) &&
            int.TryParse(vnMatch.Groups[2].Value, out int m1) &&
            int.TryParse(vnMatch.Groups[3].Value, out int y1) &&
            d1 is >= 1 and <= 31 && m1 is >= 1 and <= 12 && y1 is >= 1990 and <= 2100)
        {
            return $"{y1:D4}-{m1:D2}-{d1:D2}";
        }

        // dd/MM/yyyy hoặc dd-MM-yyyy
        var dmyMatch = Regex.Match(text, @"\b(\d{1,2})[/.-](\d{1,2})[/.-](20\d{2}|19\d{2})\b");
        if (dmyMatch.Success &&
            int.TryParse(dmyMatch.Groups[1].Value, out int d2) &&
            int.TryParse(dmyMatch.Groups[2].Value, out int m2) &&
            int.TryParse(dmyMatch.Groups[3].Value, out int y2) &&
            d2 is >= 1 and <= 31 && m2 is >= 1 and <= 12)
        {
            return $"{y2:D4}-{m2:D2}-{d2:D2}";
        }

        // yyyy-MM-dd
        var ymdMatch = Regex.Match(text, @"\b(20\d{2}|19\d{2})[-/](\d{1,2})[-/](\d{1,2})\b");
        if (ymdMatch.Success &&
            int.TryParse(ymdMatch.Groups[1].Value, out int y3) &&
            int.TryParse(ymdMatch.Groups[2].Value, out int m3) &&
            int.TryParse(ymdMatch.Groups[3].Value, out int d3) &&
            d3 is >= 1 and <= 31 && m3 is >= 1 and <= 12)
        {
            return $"{y3:D4}-{m3:D2}-{d3:D2}";
        }

        return null;
    }

    private static string? ExtractDocNumberForFileName(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Regex.Match(text, @"(?:S[ốo]|No\.?|Ref)[:\s]+([0-9]{1,5}[A-Za-zÀ-ỹ0-9/_-]{1,20})", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static string ExtractTitleForFileName(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var rawLine in lines)
        {
            string line = Regex.Replace(rawLine, @"\s+", " ").Trim();
            if (line.Length < 6) continue;
            string upper = line.ToUpperInvariant();
            if (upper.Contains("CỘNG HÒA XÃ HỘI") ||
                upper.Contains("ĐỘC LẬP - TỰ DO") ||
                upper.StartsWith("SỐ:") ||
                upper.StartsWith("SỐ ") ||
                upper.StartsWith("NGÀY ") ||
                upper.StartsWith("V/V:") ||
                upper.StartsWith("KÍNH GỬI"))
                continue;

            return line;
        }
        return lines.FirstOrDefault() ?? "";
    }

    private static string RemoveVietnameseDiacritics(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c switch
                {
                    'đ' => 'd',
                    'Đ' => 'D',
                    _ => c,
                });
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string SanitizeFileNameChars(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }
        return sb.ToString().Trim();
    }

    private sealed class SmartAiConfig
    {
        public string Provider { get; set; } = "Gemini";
        public string ApiKey { get; set; } = "";
        public string Endpoint { get; set; } = "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.0-flash:generateContent";
        public string Model { get; set; } = "gemini-2.0-flash";
    }

    private static readonly string SmartAiConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "smart_ai.json");

    private static SmartAiConfig LoadSmartAiConfig()
    {
        try
        {
            if (File.Exists(SmartAiConfigPath))
            {
                var cfg = JsonSerializer.Deserialize<SmartAiConfig>(File.ReadAllText(SmartAiConfigPath));
                if (cfg != null) return cfg;
            }
        }
        catch { }
        return new SmartAiConfig();
    }

    private static void SaveSmartAiConfig(SmartAiConfig cfg)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SmartAiConfigPath)!);
            File.WriteAllText(SmartAiConfigPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    // ---------------------------------------------------------------
    // Nhóm 4.7: Dịch nhanh & Tóm tắt đoạn văn bản (Translate / Quick Summary)
    // ---------------------------------------------------------------
    private void OpenTranslateAndSummaryTool(string? initialText = null)
    {
        var aiCfg = LoadSmartAiConfig();
        CancellationTokenSource? speakCts = null;

        using var dlg = new Form
        {
            Text = "Dịch nhanh & Tóm tắt thông minh (Anh ↔ Việt)",
            Width = 940,
            Height = 640,
            MinimumSize = new Size(760, 500),
            StartPosition = FormStartPosition.CenterParent,
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12),
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Thanh công cụ trên cùng
        var topBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };

        var pullPageBtn = UiTheme.CreateSecondaryButton("Lấy text trang hiện tại (OCR nếu scan)", 245, 30, UiIcons.IconKind.Ocr);
        pullPageBtn.Enabled = _document != null && _pageCount > 0;

        var dirLbl = new Label { Text = "Hướng dịch:", AutoSize = true, Margin = new Padding(10, 7, 4, 0) };
        var dirCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145, Margin = new Padding(0, 4, 8, 0) };
        dirCombo.Items.AddRange(new object[] { "Anh → Việt", "Việt → Anh", "Tự nhận → Việt", "Tự nhận → Anh" });
        dirCombo.SelectedIndex = 0;

        var translateBtn = UiTheme.CreatePrimaryButton("Dịch nhanh", 115, 30, UiIcons.IconKind.Translate);
        var summaryCountCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 72, Margin = new Padding(8, 4, 4, 0) };
        summaryCountCombo.Items.AddRange(new object[] { "3 ý", "5 ý", "7 ý" });
        summaryCountCombo.SelectedIndex = 1;
        var summaryBtn = UiTheme.CreatePrimaryButton("Tóm tắt ý chính", 130, 30, UiIcons.IconKind.Sparkles);
        var useAiCheck = new CheckBox
        {
            Text = "Dùng AI API",
            AutoSize = true,
            Checked = !string.IsNullOrWhiteSpace(aiCfg.ApiKey),
            Enabled = !string.IsNullOrWhiteSpace(aiCfg.ApiKey),
            Margin = new Padding(8, 7, 4, 0),
        };
        var aiConfigBtn = UiTheme.CreateSecondaryButton("Cấu hình AI", 98, 30);
        _toolTip.SetToolTip(useAiCheck, "Bật để dùng Gemini hoặc OpenAI-Compatible API cho Dịch & Tóm tắt sâu hơn");
        _toolTip.SetToolTip(aiConfigBtn, "Nhập API Key (tùy chọn) + xem hướng dẫn lấy key miễn phí");

        topBar.Controls.AddRange(new Control[] { pullPageBtn, dirLbl, dirCombo, translateBtn, summaryCountCombo, summaryBtn, useAiCheck, aiConfigBtn });

        // Hai khung văn bản: Nguồn (trái) & Kết quả (phải)
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = System.Windows.Forms.Orientation.Vertical,
            SplitterDistance = 425,
        };

        var srcPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 6, 0) };
        var srcHeader = new Label { Text = "Văn bản nguồn (dán hoặc lấy từ trang PDF):", Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        var srcBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Segoe UI", 10f),
            AcceptsReturn = true,
        };
        srcPanel.Controls.Add(srcBox);
        srcPanel.Controls.Add(srcHeader);

        var dstPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0) };
        var dstHeader = new Label { Text = "Kết quả dịch / Tóm tắt:", Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = AccentColor };
        var dstBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            ReadOnly = true,
            Font = new Font("Segoe UI", 10f),
        };
        dstPanel.Controls.Add(dstBox);
        dstPanel.Controls.Add(dstHeader);

        split.Panel1.Controls.Add(srcPanel);
        split.Panel2.Controls.Add(dstPanel);

        // Thanh dưới
        var bottomBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        var closeBtn = UiTheme.CreateSecondaryButton("Đóng", 85, 30);
        var copyBtn = UiTheme.CreateSecondaryButton("Sao chép kết quả", 140, 30, UiIcons.IconKind.CopyText);
        var saveTxtBtn = UiTheme.CreateSecondaryButton("Lưu .txt...", 95, 30);
        var speakBtn = UiTheme.CreateSecondaryButton("Đọc kết quả (TTS)", 140, 30);
        var statusLbl = new Label
        {
            Text = "Hỗ trợ dịch trực tuyến / AI API (fallback từ điển offline) và tóm tắt trích xuất.",
            AutoSize = true,
            Margin = new Padding(0, 7, 12, 0),
            ForeColor = UiTheme.TextMuted,
        };
        bottomBar.Controls.AddRange(new Control[] { closeBtn, copyBtn, saveTxtBtn, speakBtn, statusLbl });

        root.Controls.Add(topBar, 0, 0);
        root.Controls.Add(split, 0, 1);
        root.Controls.Add(bottomBar, 0, 2);
        dlg.Controls.Add(root);

        if (!string.IsNullOrWhiteSpace(initialText))
        {
            srcBox.Text = initialText;
        }
        else if (_document != null && _pageCount > 0)
        {
            if (_ocrTextCache.TryGetValue(_selectedPage, out var cachedOcr) && !string.IsNullOrWhiteSpace(cachedOcr))
                srcBox.Text = cachedOcr;
            else
            {
                string pageTxt = _document.GetPdfText(_selectedPage)?.Trim() ?? "";
                if (!string.IsNullOrWhiteSpace(pageTxt)) srcBox.Text = pageTxt;
            }
        }

        pullPageBtn.Click += async (_, _) =>
        {
            if (_document == null || _pageCount == 0) return;
            pullPageBtn.Enabled = false;
            dlg.Cursor = Cursors.WaitCursor;
            statusLbl.Text = $"Đang trích xuất văn bản trang {_selectedPage + 1}...";
            try
            {
                string text = _document.GetPdfText(_selectedPage)?.Trim() ?? "";
                if (text.Length < 25)
                {
                    var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
                    var langCode = GetSelectedOcrLangCode(tessdataPath);
                    if (!string.IsNullOrEmpty(langCode))
                    {
                        var pdfDoc = _document;
                        int pageIdx = _selectedPage;
                        text = await Task.Run(() => RunOcrSinglePageText(pdfDoc, pageIdx, tessdataPath, langCode));
                        if (!string.IsNullOrWhiteSpace(text)) _ocrTextCache[_selectedPage] = text;
                    }
                }
                srcBox.Text = text;
                statusLbl.Text = string.IsNullOrWhiteSpace(text)
                    ? "Trang này không có chữ hoặc OCR chưa nhận dạng được."
                    : $"Đã lấy {text.Length} ký tự từ trang {_selectedPage + 1}.";
            }
            catch (Exception ex)
            {
                statusLbl.Text = $"Lỗi lấy text: {ex.Message}";
            }
            finally
            {
                pullPageBtn.Enabled = true;
                dlg.Cursor = Cursors.Default;
            }
        };

        aiConfigBtn.Click += (_, _) =>
        {
            if (ShowSmartAiConfigDialog(dlg, aiCfg))
            {
                SaveSmartAiConfig(aiCfg);
                bool hasKey = !string.IsNullOrWhiteSpace(aiCfg.ApiKey);
                useAiCheck.Enabled = hasKey;
                useAiCheck.Checked = hasKey;
                statusLbl.Text = hasKey ? $"Đã lưu cấu hình {aiCfg.Provider} API." : "Đã xóa API Key, dùng chế độ miễn phí/offline.";
            }
        };

        translateBtn.Click += async (_, _) =>
        {
            string input = srcBox.Text.Trim();
            if (string.IsNullOrEmpty(input))
            {
                MessageBox.Show(dlg, "Hãy nhập hoặc lấy văn bản cần dịch trước.", "Dịch nhanh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            (string sl, string tl) = dirCombo.SelectedIndex switch
            {
                1 => ("vi", "en"),
                2 => ("auto", "vi"),
                3 => ("auto", "en"),
                _ => ("en", "vi"),
            };

            translateBtn.Enabled = false;
            summaryBtn.Enabled = false;
            dlg.Cursor = Cursors.WaitCursor;
            statusLbl.Text = "Đang dịch văn bản...";

            try
            {
                if (useAiCheck.Checked && !string.IsNullOrWhiteSpace(aiCfg.ApiKey))
                {
                    string targetName = tl == "vi" ? "tiếng Việt tự nhiên, chuẩn chuyên ngành" : "tiếng Anh chuyên nghiệp";
                    string prompt = $"Dịch đoạn văn bản sau sang {targetName}. Chỉ trả về bản dịch:\n\n{input}";
                    string? aiRes = await CallSmartAiApiAsync(aiCfg, prompt);
                    if (!string.IsNullOrWhiteSpace(aiRes))
                    {
                        dstBox.Text = aiRes.Trim();
                        statusLbl.Text = $"Đã dịch xong ({aiCfg.Provider} AI).";
                        return;
                    }
                }

                var (translated, engineName) = await TranslateTextSmartAsync(input, sl, tl);
                dstBox.Text = translated;
                statusLbl.Text = $"Đã dịch xong ({engineName}).";
            }
            catch (Exception ex)
            {
                statusLbl.Text = $"Dịch thất bại: {ex.Message}";
            }
            finally
            {
                translateBtn.Enabled = true;
                summaryBtn.Enabled = true;
                dlg.Cursor = Cursors.Default;
            }
        };

        summaryBtn.Click += async (_, _) =>
        {
            string input = srcBox.Text.Trim();
            if (string.IsNullOrEmpty(input))
            {
                MessageBox.Show(dlg, "Hãy nhập hoặc lấy văn bản cần tóm tắt trước.", "Tóm tắt ý chính", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int maxBullets = summaryCountCombo.SelectedIndex switch { 0 => 3, 2 => 7, _ => 5 };
            if (useAiCheck.Checked && !string.IsNullOrWhiteSpace(aiCfg.ApiKey))
            {
                translateBtn.Enabled = false;
                summaryBtn.Enabled = false;
                dlg.Cursor = Cursors.WaitCursor;
                statusLbl.Text = $"Đang tóm tắt bằng {aiCfg.Provider} AI...";
                try
                {
                    string prompt = $"Tóm tắt ngắn gọn văn bản sau thành {maxBullets} gạch đầu dòng ý chính bằng tiếng Việt:\n\n{input}";
                    string? aiRes = await CallSmartAiApiAsync(aiCfg, prompt);
                    if (!string.IsNullOrWhiteSpace(aiRes))
                    {
                        dstBox.Text = aiRes.Trim();
                        statusLbl.Text = $"Đã tóm tắt {maxBullets} ý chính ({aiCfg.Provider} AI).";
                        return;
                    }
                }
                finally
                {
                    translateBtn.Enabled = true;
                    summaryBtn.Enabled = true;
                    dlg.Cursor = Cursors.Default;
                }
            }

            dstBox.Text = SummarizeExtractiveOffline(input, maxBullets);
            statusLbl.Text = $"Đã tóm tắt {maxBullets} ý chính nổi bật (xử lý offline tức thì).";
        };

        speakBtn.Click += async (_, _) =>
        {
            if (speakCts != null)
            {
                speakCts.Cancel();
                speakCts.Dispose();
                speakCts = null;
                _ttsEngine.StopCurrentAudio();
                speakBtn.Text = "Đọc kết quả (TTS)";
                statusLbl.Text = "Đã dừng đọc.";
                return;
            }

            string toSpeak = !string.IsNullOrWhiteSpace(dstBox.Text) ? dstBox.Text : srcBox.Text;
            if (string.IsNullOrWhiteSpace(toSpeak)) return;

            speakCts = new CancellationTokenSource();
            var ct = speakCts.Token;
            speakBtn.Text = "Dừng đọc";
            statusLbl.Text = "Đang đọc kết quả...";

            try
            {
                var sentences = TtsTextProcessor.ExtractSentences(toSpeak, 1, _ttsOptions);
                foreach (var s in sentences)
                {
                    if (ct.IsCancellationRequested) break;
                    await _ttsEngine.SpeakSentenceAsync(s, _ttsOptions, ct);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                speakCts?.Dispose();
                speakCts = null;
                if (!dlg.IsDisposed)
                {
                    speakBtn.Text = "Đọc kết quả (TTS)";
                    statusLbl.Text = "Đã đọc xong.";
                }
            }
        };

        dlg.FormClosed += (_, _) =>
        {
            speakCts?.Cancel();
            speakCts?.Dispose();
            _ttsEngine.StopCurrentAudio();
        };

        copyBtn.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(dstBox.Text)) return;
            Clipboard.SetText(dstBox.Text);
            statusLbl.Text = "Đã sao chép kết quả vào Clipboard.";
        };

        saveTxtBtn.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(dstBox.Text)) return;
            using var sfd = new SaveFileDialog { Filter = "Văn bản (*.txt)|*.txt", FileName = "ket_qua_dich_tom_tat.txt" };
            if (sfd.ShowDialog(dlg) == DialogResult.OK)
            {
                File.WriteAllText(sfd.FileName, dstBox.Text, new UTF8Encoding(true));
                statusLbl.Text = "Đã lưu kết quả ra tệp TXT.";
            }
        };

        closeBtn.Click += (_, _) => dlg.Close();
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    private static string RunOcrSinglePageText(PdfDocument pdfDoc, int pageIdx, string tessdataPath, string langCode)
    {
        var sizePts = pdfDoc.PageSizes[pageIdx];
        const float dpi = 220f;
        int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72f * dpi), 300, 3000);
        int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72f * dpi), 300, 4000);
        using var bmp = (Bitmap)pdfDoc.Render(pageIdx, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
        var tempPng = Path.Combine(Path.GetTempPath(), $"pdflitetool_tr_{Guid.NewGuid():N}.png");
        try
        {
            bmp.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);
            using var engine = new TesseractEngine(tessdataPath, langCode, EngineMode.Default);
            using var pix = Pix.LoadFromFile(tempPng);
            using var page = engine.Process(pix);
            return page.GetText()?.Trim() ?? "";
        }
        finally
        {
            if (File.Exists(tempPng)) { try { File.Delete(tempPng); } catch { } }
        }
    }

    private static async Task<(string Text, string Engine)> TranslateTextSmartAsync(string text, string sourceLang, string targetLang)
    {
        var chunks = SplitTextIntoChunks(text, 1600);
        var sb = new StringBuilder();
        string usedEngine = "Google Translate";

        foreach (var chunk in chunks)
        {
            string? translated = await TryTranslateGoogleGtxAsync(chunk, sourceLang, targetLang);
            if (translated == null)
            {
                string mmSource = sourceLang == "auto" ? (targetLang == "vi" ? "en" : "vi") : sourceLang;
                translated = await TryTranslateMyMemoryAsync(chunk, mmSource, targetLang);
                if (translated != null) usedEngine = "MyMemory";
            }

            if (translated == null)
            {
                translated = TranslateWithOfflineGlossary(chunk, targetLang);
                usedEngine = "Từ điển thuật ngữ Offline";
            }

            if (sb.Length > 0) sb.AppendLine();
            sb.Append(translated);
        }

        return (sb.ToString(), usedEngine);
    }

    private static async Task<string?> TryTranslateGoogleGtxAsync(string text, string sl, string tl)
    {
        try
        {
            string url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={sl}&tl={tl}&dt=t&q={Uri.EscapeDataString(text)}";
            using var resp = await SmartHttpClient.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return null;

            var sentences = doc.RootElement[0];
            if (sentences.ValueKind != JsonValueKind.Array) return null;

            var sb = new StringBuilder();
            foreach (var item in sentences.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() > 0 && item[0].ValueKind == JsonValueKind.String)
                    sb.Append(item[0].GetString());
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> TryTranslateMyMemoryAsync(string text, string sl, string tl)
    {
        try
        {
            if (text.Length > 480) text = text[..480];
            string url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={sl}|{tl}";
            using var resp = await SmartHttpClient.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("responseData", out var data) &&
                data.TryGetProperty("translatedText", out var tt))
            {
                return tt.GetString();
            }
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static string TranslateWithOfflineGlossary(string text, string targetLang)
    {
        var enToVi = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["invoice"] = "hóa đơn",
            ["contract"] = "hợp đồng",
            ["agreement"] = "thỏa thuận",
            ["report"] = "báo cáo",
            ["summary"] = "tóm tắt",
            ["total"] = "tổng cộng",
            ["subtotal"] = "tạm tính",
            ["tax"] = "thuế",
            ["amount"] = "số tiền",
            ["date"] = "ngày",
            ["signature"] = "chữ ký",
            ["approved"] = "đã duyệt",
            ["confidential"] = "bảo mật",
            ["appendix"] = "phụ lục",
            ["chapter"] = "chương",
            ["section"] = "mục",
            ["table of contents"] = "mục lục",
            ["payment"] = "thanh toán",
            ["customer"] = "khách hàng",
            ["company"] = "công ty",
        };

        string result = text;
        if (targetLang == "vi")
        {
            foreach (var kv in enToVi)
            {
                result = Regex.Replace(result, $@"\b{Regex.Escape(kv.Key)}\b", kv.Value, RegexOptions.IgnoreCase);
            }
        }
        return "[Chế độ Offline - không có kết nối mạng]\r\n" + result;
    }

    private static List<string> SplitTextIntoChunks(string text, int maxLen)
    {
        var chunks = new List<string>();
        if (text.Length <= maxLen) { chunks.Add(text); return chunks; }

        int pos = 0;
        while (pos < text.Length)
        {
            int len = Math.Min(maxLen, text.Length - pos);
            if (pos + len < text.Length)
            {
                int cut = text.LastIndexOfAny(new[] { '\n', '.', '!', '?' }, pos + len - 1, len);
                if (cut > pos + maxLen / 2) len = cut - pos + 1;
            }
            chunks.Add(text.Substring(pos, len));
            pos += len;
        }
        return chunks;
    }

    private static string SummarizeExtractiveOffline(string text, int maxSentences)
    {
        string normalized = Regex.Replace(text, @"\r\n|\r", "\n");
        var rawSentences = Regex.Split(normalized, @"(?<=[.!?])\s+|\n{2,}")
            .Select(s => Regex.Replace(s, @"\s+", " ").Trim())
            .Where(s => s.Length >= 18)
            .ToList();

        if (rawSentences.Count == 0) return text;
        if (rawSentences.Count <= maxSentences)
            return string.Join("\r\n", rawSentences.Select(s => $"• {s}"));

        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "for", "that", "this", "with", "from", "are", "was", "were", "have", "has", "not", "but",
            "của", "và", "các", "những", "trong", "cho", "với", "được", "là", "có", "không", "này", "đó", "từ", "đến",
            "một", "hai", "theo", "trên", "dưới", "khi", "nếu", "thì", "về", "như", "tại", "bởi", "cùng",
        };

        var wordFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in rawSentences)
        {
            foreach (Match m in Regex.Matches(s, @"\p{L}{2,}"))
            {
                string w = m.Value.ToLowerInvariant();
                if (!stopWords.Contains(w))
                    wordFreq[w] = wordFreq.TryGetValue(w, out int cnt) ? cnt + 1 : 1;
            }
        }

        var scored = new List<(int Index, double Score, string Sentence)>();
        for (int i = 0; i < rawSentences.Count; i++)
        {
            string s = rawSentences[i];
            var words = Regex.Matches(s, @"\p{L}{2,}").Select(m => m.Value.ToLowerInvariant()).ToList();
            if (words.Count == 0) continue;

            double sum = words.Where(w => !stopWords.Contains(w)).Sum(w => wordFreq.GetValueOrDefault(w, 0));
            double avgScore = sum / Math.Sqrt(words.Count + 1);
            if (i == 0) avgScore *= 1.25;
            if (Regex.IsMatch(s, @"\d")) avgScore *= 1.12;
            scored.Add((i, avgScore, s));
        }

        var top = scored
            .OrderByDescending(x => x.Score)
            .Take(maxSentences)
            .OrderBy(x => x.Index)
            .Select(x => $"• {x.Sentence}");

        return string.Join("\r\n", top);
    }

    private static bool ShowSmartAiConfigDialog(Form owner, SmartAiConfig cfg)
    {
        using var dlg = new Form
        {
            Text = "Cấu hình AI API (Tùy chọn cho Dịch & Tóm tắt)",
            Width = 490,
            Height = 425,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };

        var guideLbl = new Label
        {
            Text = "Hướng dẫn nhanh (không bắt buộc — bỏ trống vẫn dịch & tóm tắt được):\n" +
                   "1. Gemini (miễn phí): Mở Google AI Studio → Create API key → dán vào ô API Key.\n" +
                   "2. OpenAI / Groq / Ollama local: Chọn 'OpenAI-Compatible', nhập Endpoint & Model.\n" +
                   "• Key chỉ lưu cục bộ trên máy bạn (%AppData%\\PdfLiteTool\\smart_ai.json).",
            Width = 445,
            Height = 76,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 4),
        };
        var linkLbl = new LinkLabel
        {
            Text = "Mở trang lấy Gemini API Key miễn phí (aistudio.google.com)",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10),
        };
        linkLbl.LinkClicked += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true }); }
            catch { }
        };

        var provCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 445, Margin = new Padding(0, 2, 0, 8) };
        provCombo.Items.AddRange(new object[] { "Gemini", "OpenAI-Compatible" });
        provCombo.SelectedIndex = string.Equals(cfg.Provider, "OpenAI-Compatible", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        var keyBox = new TextBox { Width = 445, UseSystemPasswordChar = true, Text = cfg.ApiKey, Margin = new Padding(0, 2, 0, 8) };
        var modelBox = new TextBox { Width = 445, Text = cfg.Model, Margin = new Padding(0, 2, 0, 8) };
        var endpointBox = new TextBox { Width = 445, Text = cfg.Endpoint, Margin = new Padding(0, 2, 0, 12) };

        provCombo.SelectedIndexChanged += (_, _) =>
        {
            if (provCombo.SelectedIndex == 0)
            {
                modelBox.Text = "gemini-2.0-flash";
                endpointBox.Text = "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.0-flash:generateContent";
            }
            else
            {
                modelBox.Text = "gpt-4o-mini";
                endpointBox.Text = "https://api.openai.com/v1/chat/completions";
            }
        };

        var btns = new FlowLayoutPanel { Width = 445, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Hủy", DialogResult = DialogResult.Cancel, Width = 80 };
        var okBtn = new Button { Text = "Lưu cấu hình", DialogResult = DialogResult.OK, Width = 110 };
        btns.Controls.AddRange(new Control[] { cancelBtn, okBtn });

        stack.Controls.AddRange(new Control[]
        {
            guideLbl, linkLbl,
            new Label { Text = "Nhà cung cấp AI:", AutoSize = true }, provCombo,
            new Label { Text = "API Key (để trống nếu dùng miễn phí/offline):", AutoSize = true }, keyBox,
            new Label { Text = "Model:", AutoSize = true }, modelBox,
            new Label { Text = "Endpoint URL:", AutoSize = true }, endpointBox,
            btns,
        });

        dlg.Controls.Add(stack);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(owner) != DialogResult.OK) return false;

        cfg.Provider = provCombo.SelectedItem?.ToString() ?? "Gemini";
        cfg.ApiKey = keyBox.Text.Trim();
        cfg.Model = modelBox.Text.Trim();
        cfg.Endpoint = endpointBox.Text.Trim();
        return true;
    }

    private static async Task<string?> CallSmartAiApiAsync(SmartAiConfig cfg, string prompt)
    {
        try
        {
            if (string.Equals(cfg.Provider, "OpenAI-Compatible", StringComparison.OrdinalIgnoreCase))
            {
                var payload = JsonSerializer.Serialize(new
                {
                    model = string.IsNullOrWhiteSpace(cfg.Model) ? "gpt-4o-mini" : cfg.Model,
                    messages = new[] { new { role = "user", content = prompt } },
                    temperature = 0.2,
                });
                using var req = new HttpRequestMessage(HttpMethod.Post, cfg.Endpoint);
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", cfg.ApiKey);
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await SmartHttpClient.SendAsync(req);
                if (!resp.IsSuccessStatusCode) return null;

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            }
            else
            {
                string url = cfg.Endpoint.Contains("key=", StringComparison.OrdinalIgnoreCase)
                    ? cfg.Endpoint
                    : $"{cfg.Endpoint}{(cfg.Endpoint.Contains('?') ? "&" : "?")}key={Uri.EscapeDataString(cfg.ApiKey)}";

                var payload = JsonSerializer.Serialize(new
                {
                    contents = new[] { new { parts = new[] { new { text = prompt } } } },
                });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await SmartHttpClient.PostAsync(url, content);
                if (!resp.IsSuccessStatusCode) return null;

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                return doc.RootElement.GetProperty("candidates")[0]
                    .GetProperty("content")
                    .GetProperty("parts")[0]
                    .GetProperty("text")
                    .GetString();
            }
        }
        catch
        {
            return null;
        }
    }
}
