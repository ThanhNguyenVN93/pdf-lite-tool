using System.Drawing.Imaging;
using System.Text.RegularExpressions;
using PdfiumViewer;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private sealed class PatternMatchCandidate
    {
        public int PageNumber { get; init; }
        public string Category { get; init; } = "";
        public string MatchedText { get; init; } = "";
        public List<RectangleF> NormalizedBounds { get; init; } = new();
    }

    // ---------------------------------------------------------------
    // 2. Tìm & Che mờ tự động theo từ khóa / mẫu (Pattern Redaction)
    // ---------------------------------------------------------------
    private void OpenPatternRedactionDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi tìm & che thông tin tự động.", "Che mờ theo mẫu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Tìm & Che mờ tự động theo từ khóa / mẫu (Nghị định 13/2023)",
            Width = 860,
            Height = 600,
            MinimumSize = new Size(760, 520),
            StartPosition = FormStartPosition.CenterParent,
        };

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

        leftPanel.Controls.Add(new Label { Text = "MẪU DỮ LIỆU NHẠY CẢM CÓ SẴN", Font = new Font("Segoe UI", 9f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 6) });
        var cccdChk = new CheckBox { Text = "Số CCCD / CMND (9 hoặc 12 số)", Checked = true, AutoSize = true };
        var phoneChk = new CheckBox { Text = "Số điện thoại Việt Nam", Checked = true, AutoSize = true };
        var emailChk = new CheckBox { Text = "Địa chỉ Email", Checked = true, AutoSize = true };
        var bankChk = new CheckBox { Text = "Số tài khoản (8–16 chữ số)", Checked = false, AutoSize = true };
        var taxChk = new CheckBox { Text = "Mã số thuế (10 số / 10-3 số)", Checked = false, AutoSize = true };

        leftPanel.Controls.AddRange(new Control[] { cccdChk, phoneChk, emailChk, bankChk, taxChk });

        leftPanel.Controls.Add(new Label { Text = "Từ khoá / Cụm từ tuỳ chỉnh (mỗi dòng 1 từ):", AutoSize = true, Margin = new Padding(0, 12, 0, 4) });
        var keywordsBox = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Width = 306,
            Height = 110,
            PlaceholderText = "Ví dụ:\nNguyễn Văn A\nSố hợp đồng: 123\nBí mật kinh doanh",
        };
        leftPanel.Controls.Add(keywordsBox);

        leftPanel.Controls.Add(new Label { Text = "Kiểu che mờ:", AutoSize = true, Margin = new Padding(0, 10, 0, 4) });
        var styleCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 306 };
        styleCombo.Items.AddRange(new object[] { "Bôi đen vĩnh viễn (Black Box)", "Làm mờ (Gaussian Blur)", "Khảm ô vuông (Mosaic)" });
        styleCombo.SelectedIndex = (int)_redactStyle;
        leftPanel.Controls.Add(styleCombo);

        var scanBtn = new Button { Text = "🔍 Quét tìm trên toàn bộ trang", Width = 306, Height = 34, Margin = new Padding(0, 12, 0, 6) };
        leftPanel.Controls.Add(scanBtn);

        var rightPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        var resultHeader = new Label { Text = "Kết quả quét (tick chọn mục muốn che):", Dock = DockStyle.Top, Height = 24, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        var matchList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            GridLines = true,
        };
        matchList.Columns.Add("Trang", 60);
        matchList.Columns.Add("Loại mẫu", 125);
        matchList.Columns.Add("Nội dung tìm thấy", 280);

        var bottomBtns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        var saveNowBtn = new Button { Text = "Che vĩnh viễn & Lưu PDF...", Width = 185, Height = 32, Enabled = false };
        var stageBtn = new Button { Text = "Đưa lên trình xem", Width = 140, Height = 32, Enabled = false };
        var selAllBtn = new Button { Text = "Chọn tất cả", Width = 95, Height = 32 };
        var unselAllBtn = new Button { Text = "Bỏ chọn", Width = 80, Height = 32 };
        bottomBtns.Controls.AddRange(new Control[] { saveNowBtn, stageBtn, unselAllBtn, selAllBtn });

        rightPanel.Controls.Add(matchList);
        rightPanel.Controls.Add(resultHeader);
        rightPanel.Controls.Add(bottomBtns);

        var candidates = new List<PatternMatchCandidate>();

        selAllBtn.Click += (_, _) => { foreach (ListViewItem it in matchList.Items) it.Checked = true; };
        unselAllBtn.Click += (_, _) => { foreach (ListViewItem it in matchList.Items) it.Checked = false; };

        scanBtn.Click += (_, _) =>
        {
            candidates.Clear();
            matchList.Items.Clear();

            var patterns = new List<(string Name, Regex Rx)>();
            if (cccdChk.Checked) patterns.Add(("CCCD/CMND", new Regex(@"\b\d{12}\b|\b\d{9}\b", RegexOptions.Compiled)));
            if (phoneChk.Checked) patterns.Add(("Điện thoại", new Regex(@"(?:\+84|0)(?:3|5|7|8|9)\d{8}\b|(?:\+84|0)[\s.\-]?\d{2,3}[\s.\-]?\d{3}[\s.\-]?\d{3,4}\b", RegexOptions.Compiled)));
            if (emailChk.Checked) patterns.Add(("Email", new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled)));
            if (bankChk.Checked) patterns.Add(("Số tài khoản", new Regex(@"\b\d{8,16}\b", RegexOptions.Compiled)));
            if (taxChk.Checked) patterns.Add(("Mã số thuế", new Regex(@"\b\d{10}(?:-\d{3})?\b", RegexOptions.Compiled)));

            var customTerms = keywordsBox.Lines
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrEmpty(l))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (patterns.Count == 0 && customTerms.Count == 0)
            {
                MessageBox.Show(dlg, "Hãy chọn ít nhất 1 mẫu dữ liệu hoặc nhập từ khoá.", "Che mờ theo mẫu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Cursor = Cursors.WaitCursor;
            try
            {
                var foundPerPage = new Dictionary<(int Page, string Text), (string Cat, List<RectangleF> Bounds)>();

                // 1. Quét theo Regex trên từng trang
                for (int p = 0; p < _pageCount; p++)
                {
                    string pageText = _document.GetPdfText(p) ?? "";
                    if (string.IsNullOrWhiteSpace(pageText)) continue;

                    foreach (var (catName, rx) in patterns)
                    {
                        foreach (Match m in rx.Matches(pageText))
                        {
                            string val = m.Value.Trim();
                            if (val.Length < 3) continue;
                            var key = (p + 1, val);
                            if (foundPerPage.ContainsKey(key)) continue;

                            var searchRes = _document.Search(val, matchCase: false, wholeWord: false);
                            var bounds = ExtractNormalizedBoundsForPage(searchRes, p);
                            if (bounds.Count > 0)
                            {
                                foundPerPage[key] = (catName, bounds);
                            }
                        }
                    }
                }

                // 2. Quét từ khoá tuỳ chỉnh
                foreach (string term in customTerms)
                {
                    var searchRes = _document.Search(term, matchCase: false, wholeWord: false);
                    if (searchRes == null) continue;
                    for (int p = 0; p < _pageCount; p++)
                    {
                        var bounds = ExtractNormalizedBoundsForPage(searchRes, p);
                        if (bounds.Count > 0)
                        {
                            var key = (p + 1, term);
                            foundPerPage.TryAdd(key, ("Từ khoá", bounds));
                        }
                    }
                }

                foreach (var kv in foundPerPage.OrderBy(k => k.Key.Page).ThenBy(k => k.Value.Cat))
                {
                    var cand = new PatternMatchCandidate
                    {
                        PageNumber = kv.Key.Page,
                        Category = kv.Value.Cat,
                        MatchedText = kv.Key.Text,
                        NormalizedBounds = kv.Value.Bounds,
                    };
                    candidates.Add(cand);

                    var lv = new ListViewItem($"Trang {cand.PageNumber}") { Checked = true, Tag = cand };
                    lv.SubItems.Add(cand.Category);
                    lv.SubItems.Add(cand.MatchedText);
                    matchList.Items.Add(lv);
                }

                resultHeader.Text = $"Tìm thấy {candidates.Count} mục khớp trên tài liệu:";
                bool hasItems = candidates.Count > 0;
                saveNowBtn.Enabled = hasItems;
                stageBtn.Enabled = hasItems;
                if (!hasItems)
                {
                    MessageBox.Show(dlg, "Không tìm thấy nội dung nào khớp (lưu ý: nếu PDF là bản scan chưa OCR, hãy chạy 'PDF tìm kiếm' trước).", "Che mờ theo mẫu", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        };

        void CollectSelectedRedactions(Dictionary<int, List<RectangleF>> target)
        {
            foreach (ListViewItem item in matchList.Items)
            {
                if (!item.Checked || item.Tag is not PatternMatchCandidate cand) continue;
                if (!target.TryGetValue(cand.PageNumber, out var list))
                {
                    list = new List<RectangleF>();
                    target[cand.PageNumber] = list;
                }
                list.AddRange(cand.NormalizedBounds);
            }
        }

        stageBtn.Click += (_, _) =>
        {
            _redactStyle = (RedactStyle)styleCombo.SelectedIndex;
            CollectSelectedRedactions(_pendingRedactions);
            int firstPage = matchList.CheckedItems.Cast<ListViewItem>()
                .Select(i => (i.Tag as PatternMatchCandidate)?.PageNumber ?? 0)
                .FirstOrDefault(p => p > 0);
            if (!_redactMode) ToggleRedactMode();
            if (firstPage > 0) NavigateToPage(firstPage, recordHistory: true);
            _pageImage.Invalidate();
            dlg.DialogResult = DialogResult.OK;
        };

        saveNowBtn.Click += (_, _) =>
        {
            var toRedact = new Dictionary<int, List<RectangleF>>();
            CollectSelectedRedactions(toRedact);
            if (toRedact.Count == 0) return;

            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF đã che thông tin vĩnh viễn",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_che_tu_dong.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            var style = (RedactStyle)styleCombo.SelectedIndex;
            try
            {
                using var output = new SharpPdfDocument();
                using var srcDoc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);

                for (int i = 0; i < _pageCount; i++)
                {
                    int pageNum = i + 1;
                    if (!toRedact.TryGetValue(pageNum, out var rects) || rects.Count == 0)
                    {
                        output.AddPage(srcDoc.Pages[i]);
                        continue;
                    }

                    var sizePts = _document.PageSizes[i];
                    const float dpi = 200f;
                    int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
                    int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));
                    using var rendered = _document.Render(i, w, h, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                    foreach (var norm in rects)
                    {
                        AnnotationImageHelper.ApplyRedactEffect(rendered, norm, style);
                    }

                    using var ms = new MemoryStream();
                    rendered.Save(ms, ImageFormat.Png);
                    ms.Position = 0;

                    var newPage = output.AddPage();
                    newPage.Width = XUnit.FromPoint(sizePts.Width);
                    newPage.Height = XUnit.FromPoint(sizePts.Height);
                    using var xImg = XImage.FromStream(ms);
                    using var gfx = XGraphics.FromPdfPage(newPage);
                    gfx.DrawImage(xImg, 0, 0, newPage.Width.Point, newPage.Height.Point);
                }

                output.Save(sfd.FileName);
                int totalRegions = toRedact.Values.Sum(v => v.Count);
                AppLogger.Info("PatternRedact", $"Đã che {totalRegions} vùng trên '{_filePath}' -> '{sfd.FileName}'");
                MessageBox.Show(dlg, $"Đã che vĩnh viễn {totalRegions} vùng thông tin và lưu tại:\n{sfd.FileName}", "Che mờ tự động", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                LoadDocument(sfd.FileName);
            }
            catch (Exception ex)
            {
                AppLogger.Error("PatternRedact", "Che mờ tự động thất bại", ex);
                MessageBox.Show(dlg, $"Che mờ thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        dlg.Controls.Add(rightPanel);
        dlg.Controls.Add(leftPanel);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    private List<RectangleF> ExtractNormalizedBoundsForPage(PdfMatches? matches, int zeroBasedPage)
    {
        var list = new List<RectangleF>();
        if (_document == null || matches == null) return list;
        var sz = _document.PageSizes[zeroBasedPage];

        foreach (var m in matches.Items)
        {
            if (m.Page != zeroBasedPage) continue;
            var rects = _document.GetTextBounds(m.TextSpan);
            if (rects == null) continue;
            foreach (var pr in rects)
            {
                if (!pr.IsValid || pr.Page != zeroBasedPage) continue;
                float x1 = Math.Min(pr.Bounds.Left, pr.Bounds.Right) / sz.Width;
                float x2 = Math.Max(pr.Bounds.Left, pr.Bounds.Right) / sz.Width;
                float y1 = (sz.Height - Math.Max(pr.Bounds.Top, pr.Bounds.Bottom)) / sz.Height;
                float y2 = (sz.Height - Math.Min(pr.Bounds.Top, pr.Bounds.Bottom)) / sz.Height;
                // Mở rộng nhẹ 1 chút để che kín mép chữ
                float padX = 0.002f;
                float padY = 0.0015f;
                list.Add(new RectangleF(
                    Math.Max(0f, x1 - padX),
                    Math.Max(0f, y1 - padY),
                    Math.Min(1f, Math.Max(0.006f, x2 - x1 + padX * 2)),
                    Math.Min(1f, Math.Max(0.006f, y2 - y1 + padY * 2))));
            }
        }
        return list;
    }

    // ---------------------------------------------------------------
    // 3. Làm sạch siêu dữ liệu ẩn (Sanitize & Metadata Cleaner)
    // ---------------------------------------------------------------
    private void OpenSanitizePdfDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi làm sạch siêu dữ liệu ẩn.", "Làm sạch PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);

            // Quét các thành phần ẩn
            bool hasBasicInfo = !string.IsNullOrEmpty(doc.Info.Title) || !string.IsNullOrEmpty(doc.Info.Author) ||
                                !string.IsNullOrEmpty(doc.Info.Subject) || !string.IsNullOrEmpty(doc.Info.Keywords) ||
                                !string.IsNullOrEmpty(doc.Info.Creator) || !string.IsNullOrEmpty(doc.Info.Producer);
            bool hasXmp = doc.Internals.Catalog.Elements.ContainsKey("/Metadata");

            var namesDict = doc.Internals.Catalog.Elements.GetDictionary("/Names");
            bool hasJs = doc.Internals.Catalog.Elements.ContainsKey("/OpenAction") ||
                         doc.Internals.Catalog.Elements.ContainsKey("/AA") ||
                         (namesDict?.Elements.ContainsKey("/JavaScript") ?? false);
            bool hasEmbedded = (namesDict?.Elements.ContainsKey("/EmbeddedFiles") ?? false) ||
                               doc.Internals.Catalog.Elements.ContainsKey("/EmbeddedFiles");
            bool hasAcroForm = doc.Internals.Catalog.Elements.ContainsKey("/AcroForm");

            int annotCount = 0;
            int pageActionCount = 0;
            foreach (var page in doc.Pages)
            {
                if (page.Elements.GetArray("/Annots") is PdfArray annots) annotCount += annots.Elements.Count;
                if (page.Elements.ContainsKey("/AA")) pageActionCount++;
            }

            using var dlg = new Form
            {
                Text = "Làm sạch siêu dữ liệu ẩn (Sanitize PDF)",
                Width = 540,
                Height = 470,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
            };

            var layout = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(16),
            };

            layout.Controls.Add(new Label
            {
                Text = $"Kết quả quét tệp: {Path.GetFileName(_filePath)}",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
            });

            var summaryBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Width = 490,
                Height = 130,
                Text = string.Join(Environment.NewLine, new[]
                {
                    $"• Tác giả (Author): {(string.IsNullOrEmpty(doc.Info.Author) ? "(Trống)" : doc.Info.Author)}",
                    $"• Phần mềm tạo (Creator/Producer): {doc.Info.Creator} / {doc.Info.Producer}",
                    $"• Tiêu đề / Từ khoá: {doc.Info.Title} | {doc.Info.Keywords}",
                    $"• Siêu dữ liệu XMP ẩn: {(hasXmp ? "Có phát hiện" : "Không có")}",
                    $"• JavaScript / Hành động tự động: {(hasJs || pageActionCount > 0 ? $"Có phát hiện ({pageActionCount} trang)" : "Không có")}",
                    $"• Chú thích ẩn (Annotations): {annotCount} mục",
                    $"• Tệp đính kèm ẩn (EmbeddedFiles): {(hasEmbedded ? "Có phát hiện" : "Không có")}",
                    $"• Trường biểu mẫu (AcroForm): {(hasAcroForm ? "Có phát hiện" : "Không có")}",
                }),
            };
            layout.Controls.Add(summaryBox);

            layout.Controls.Add(new Label { Text = "Chọn các thành phần muốn xoá triệt để:", Font = new Font("Segoe UI", 9f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 10, 0, 4) });

            var chkInfo = new CheckBox { Text = "Xoá thông tin tài liệu (Tác giả, Máy/Phần mềm tạo, Tiêu đề, Từ khoá...)", Checked = true, AutoSize = true };
            var chkXmp = new CheckBox { Text = "Xoá luồng siêu dữ liệu XMP ẩn (/Metadata)", Checked = true, AutoSize = true };
            var chkJs = new CheckBox { Text = "Xoá toàn bộ JavaScript nhúng & hành động tự động (/OpenAction, /AA)", Checked = true, AutoSize = true };
            var chkAnnots = new CheckBox { Text = $"Xoá chú thích / bình luận ẩn trên các trang ({annotCount} mục)", Checked = annotCount > 0, AutoSize = true };
            var chkEmbedded = new CheckBox { Text = "Xoá tệp đính kèm ẩn trong PDF (/EmbeddedFiles)", Checked = hasEmbedded, AutoSize = true };
            var chkForms = new CheckBox { Text = "Xoá cấu trúc biểu mẫu ẩn (/AcroForm)", Checked = false, AutoSize = true };

            layout.Controls.AddRange(new Control[] { chkInfo, chkXmp, chkJs, chkAnnots, chkEmbedded, chkForms });

            var btns = new FlowLayoutPanel { Width = 490, Height = 44, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0, 12, 0, 0) };
            var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 32 };
            var cleanBtn = new Button { Text = "Làm sạch & Lưu PDF...", DialogResult = DialogResult.OK, Width = 175, Height = 32 };
            btns.Controls.AddRange(new Control[] { cancelBtn, cleanBtn });
            layout.Controls.Add(btns);

            dlg.Controls.Add(layout);
            dlg.AcceptButton = cleanBtn;
            dlg.CancelButton = cancelBtn;
            UiTheme.StyleDialog(dlg);

            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF đã làm sạch",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_sach.pdf",
            };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;

            if (chkInfo.Checked)
            {
                doc.Info.Title = string.Empty;
                doc.Info.Author = string.Empty;
                doc.Info.Subject = string.Empty;
                doc.Info.Keywords = string.Empty;
                doc.Info.Creator = string.Empty;
                doc.Info.Elements.Remove("/Producer");
                doc.Info.Elements.Remove("/CreationDate");
                doc.Info.Elements.Remove("/ModDate");
            }

            if (chkXmp.Checked)
            {
                doc.Internals.Catalog.Elements.Remove("/Metadata");
            }

            if (chkJs.Checked)
            {
                doc.Internals.Catalog.Elements.Remove("/OpenAction");
                doc.Internals.Catalog.Elements.Remove("/AA");
                namesDict?.Elements.Remove("/JavaScript");
                foreach (var page in doc.Pages) page.Elements.Remove("/AA");
            }

            if (chkAnnots.Checked)
            {
                foreach (var page in doc.Pages) page.Elements.Remove("/Annots");
            }

            if (chkEmbedded.Checked)
            {
                doc.Internals.Catalog.Elements.Remove("/EmbeddedFiles");
                namesDict?.Elements.Remove("/EmbeddedFiles");
            }

            if (chkForms.Checked)
            {
                doc.Internals.Catalog.Elements.Remove("/AcroForm");
            }

            doc.Save(sfd.FileName);
            AppLogger.Info("SanitizePdf", $"Đã làm sạch '{_filePath}' -> '{sfd.FileName}'");
            MessageBox.Show(this, $"Đã làm sạch siêu dữ liệu ẩn và lưu thành:\n{Path.GetFileName(sfd.FileName)}", "Làm sạch PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(sfd.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SanitizePdf", "Làm sạch PDF thất bại", ex);
            MessageBox.Show(this, $"Làm sạch PDF thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
