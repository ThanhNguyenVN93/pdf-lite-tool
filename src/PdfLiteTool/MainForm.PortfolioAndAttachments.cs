using System.Diagnostics;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.Filters;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private sealed class PortfolioEntry
    {
        public string FilePath { get; init; } = "";
        public string DisplayTitle { get; set; } = "";
        public int PageCount { get; set; }
        public int StartPage { get; set; }
    }

    // ---------------------------------------------------------------
    // 6. Đóng gói bộ hồ sơ có Mục lục tự động (Auto-TOC Portfolio)
    // ---------------------------------------------------------------
    private void OpenAutoTocPortfolioDialog()
    {
        using var dlg = new Form
        {
            Text = "Đóng gói bộ hồ sơ có Mục lục tự động (Auto-TOC Portfolio)",
            Width = 860,
            Height = 580,
            MinimumSize = new Size(760, 500),
            StartPosition = FormStartPosition.CenterParent,
        };

        var entries = new List<PortfolioEntry>();

        var topPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(12, 8, 12, 6),
            BackColor = UiTheme.SurfaceAlt,
        };
        var addBtn = new Button { Text = "+ Thêm tài liệu...", Width = 135, Height = 30 };
        var upBtn = new Button { Text = "↑ Lên", Width = 68, Height = 30 };
        var downBtn = new Button { Text = "↓ Xuống", Width = 76, Height = 30 };
        var renameBtn = new Button { Text = "Đổi tên mục", Width = 100, Height = 30 };
        var delBtn = new Button { Text = "Xoá mục", Width = 80, Height = 30 };
        topPanel.Controls.AddRange(new Control[] { addBtn, upBtn, downBtn, renameBtn, delBtn });

        var listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            AllowDrop = true,
        };
        listView.Columns.Add("STT", 45);
        listView.Columns.Add("Tên hiển thị trong Mục lục", 280);
        listView.Columns.Add("Tệp nguồn", 200);
        listView.Columns.Add("Định dạng", 75);

        var rightPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 275,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(12),
            BackColor = UiTheme.SurfaceAlt,
        };

        rightPanel.Controls.Add(new Label { Text = "THIẾT LẬP TRANG BÌA MỤC LỤC", Font = new Font("Segoe UI", 9f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 8) });
        rightPanel.Controls.Add(new Label { Text = "Tiêu đề bộ hồ sơ:", AutoSize = true });
        var titleBox = new TextBox { Text = "BỘ HỒ SƠ TÀI LIỆU", Width = 246, Margin = new Padding(0, 2, 0, 8) };

        rightPanel.Controls.Add(new Label { Text = "Phụ đề / Đơn vị / Ngày:", AutoSize = true });
        var subTitleBox = new TextBox { Text = $"Tổng hợp ngày {DateTime.Now:dd/MM/yyyy}", Width = 246, Margin = new Padding(0, 2, 0, 10) };

        var pageNumChk = new CheckBox { Text = "Đánh số trang toàn bộ hồ sơ", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        var bookmarkChk = new CheckBox { Text = "Tạo cây Mục lục (Bookmarks) trong PDF", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 0, 16) };

        var buildBtn = new Button { Text = "📦 Đóng gói & Xuất PDF...", Width = 246, Height = 36 };
        rightPanel.Controls.AddRange(new Control[] { titleBox, subTitleBox, pageNumChk, bookmarkChk, buildBtn });

        void RefreshList(int selectIdx = -1)
        {
            listView.Items.Clear();
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                var lv = new ListViewItem((i + 1).ToString());
                lv.SubItems.Add(e.DisplayTitle);
                lv.SubItems.Add(Path.GetFileName(e.FilePath));
                lv.SubItems.Add(Path.GetExtension(e.FilePath).TrimStart('.').ToUpperInvariant());
                listView.Items.Add(lv);
            }
            if (selectIdx >= 0 && selectIdx < listView.Items.Count)
            {
                listView.Items[selectIdx].Selected = true;
            }
        }

        void AddFiles(IEnumerable<string> paths)
        {
            foreach (string p in paths)
            {
                if (!File.Exists(p) || !BatchSupportedExtensions.Contains(Path.GetExtension(p))) continue;
                entries.Add(new PortfolioEntry
                {
                    FilePath = p,
                    DisplayTitle = Path.GetFileNameWithoutExtension(p),
                });
            }
            RefreshList(entries.Count - 1);
        }

        listView.DragEnter += (_, de) =>
        {
            if (de.Data?.GetDataPresent(DataFormats.FileDrop) == true) de.Effect = DragDropEffects.Copy;
        };
        listView.DragDrop += (_, de) =>
        {
            if (de.Data?.GetData(DataFormats.FileDrop) is string[] dropped) AddFiles(dropped);
        };

        addBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Multiselect = true,
                Filter = "Tài liệu hỗ trợ|*.pdf;*.docx;*.doc;*.xlsx;*.xls;*.pptx;*.ppt;*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.txt",
                Title = "Chọn các tệp đưa vào bộ hồ sơ",
            };
            if (ofd.ShowDialog(dlg) == DialogResult.OK) AddFiles(ofd.FileNames);
        };

        upBtn.Click += (_, _) =>
        {
            if (listView.SelectedIndices.Count == 0) return;
            int idx = listView.SelectedIndices[0];
            if (idx <= 0) return;
            (entries[idx - 1], entries[idx]) = (entries[idx], entries[idx - 1]);
            RefreshList(idx - 1);
        };

        downBtn.Click += (_, _) =>
        {
            if (listView.SelectedIndices.Count == 0) return;
            int idx = listView.SelectedIndices[0];
            if (idx >= entries.Count - 1) return;
            (entries[idx + 1], entries[idx]) = (entries[idx], entries[idx + 1]);
            RefreshList(idx + 1);
        };

        renameBtn.Click += (_, _) =>
        {
            if (listView.SelectedIndices.Count == 0) return;
            int idx = listView.SelectedIndices[0];
            string? newName = PromptInput("Đổi tên mục trong Mục lục", "Nhập tên hiển thị:", entries[idx].DisplayTitle);
            if (!string.IsNullOrWhiteSpace(newName))
            {
                entries[idx].DisplayTitle = newName.Trim();
                RefreshList(idx);
            }
        };

        delBtn.Click += (_, _) =>
        {
            if (listView.SelectedIndices.Count == 0) return;
            int idx = listView.SelectedIndices[0];
            entries.RemoveAt(idx);
            RefreshList(Math.Min(idx, entries.Count - 1));
        };

        buildBtn.Click += (_, _) =>
        {
            if (entries.Count == 0)
            {
                MessageBox.Show(dlg, "Vui lòng thêm ít nhất 1 tài liệu vào bộ hồ sơ.", "Đóng gói hồ sơ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu bộ hồ sơ PDF có Mục lục tự động",
                FileName = "BoHoSo_MucLuc.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            var tempPdfs = new List<string>();
            Cursor = Cursors.WaitCursor;
            BeginProgress($"Đang đóng gói {entries.Count} tài liệu...", entries.Count);
            try
            {
                // 1. Chuyển đổi từng tệp sang PDF tạm và đếm trang
                for (int i = 0; i < entries.Count; i++)
                {
                    ReportProgress(i + 1, entries.Count, $"Chuẩn bị: {entries[i].DisplayTitle}");
                    string tmp = Path.Combine(Path.GetTempPath(), $"pdflite_port_{Guid.NewGuid():N}.pdf");
                    ConvertAnyFileToPdfHeadless(entries[i].FilePath, tmp, out _);
                    tempPdfs.Add(tmp);

                    using var probe = SharpPdfReader.Open(tmp, SharpPdfOpenMode.Import);
                    entries[i].PageCount = probe.PageCount;
                }

                // 2. Tính số trang Mục lục cần thiết
                const int itemsFirstPage = 18;
                const int itemsNextPage = 25;
                int tocPages = 1;
                if (entries.Count > itemsFirstPage)
                {
                    tocPages += (int)Math.Ceiling((entries.Count - itemsFirstPage) / (double)itemsNextPage);
                }

                int runningPage = tocPages + 1;
                foreach (var e in entries)
                {
                    e.StartPage = runningPage;
                    runningPage += e.PageCount;
                }
                int totalPages = runningPage - 1;

                // 3. Tạo PDF đầu ra: các trang Mục lục trước, rồi ghép các tài liệu
                using var output = new SharpPdfDocument();
                output.Info.Title = titleBox.Text.Trim();

                var tocPageList = new List<PdfPage>();
                for (int t = 0; t < tocPages; t++)
                {
                    var tp = output.AddPage();
                    tp.Width = XUnit.FromPoint(595);
                    tp.Height = XUnit.FromPoint(842);
                    tocPageList.Add(tp);
                }

                // Ghép trang tài liệu
                var sectionFirstPages = new List<PdfPage>();
                for (int i = 0; i < tempPdfs.Count; i++)
                {
                    using var src = SharpPdfReader.Open(tempPdfs[i], SharpPdfOpenMode.Import);
                    for (int p = 0; p < src.PageCount; p++)
                    {
                        var added = output.AddPage(src.Pages[p]);
                        if (p == 0) sectionFirstPages.Add(added);
                    }
                }

                // Vẽ nội dung Trang Bìa Mục Lục + Link bấm nhảy thẳng
                DrawPortfolioTocPages(
                    output,
                    tocPageList,
                    entries,
                    sectionFirstPages,
                    titleBox.Text.Trim(),
                    subTitleBox.Text.Trim(),
                    totalPages,
                    bookmarkChk.Checked);

                // Đánh số trang toàn bộ nếu được chọn
                if (pageNumChk.Checked)
                {
                    var numFont = new XFont("Segoe UI", 9, XFontStyleEx.Regular);
                    var numBrush = new XSolidBrush(XColor.FromArgb(200, 71, 85, 105));
                    for (int p = 0; p < output.PageCount; p++)
                    {
                        var page = output.Pages[p];
                        using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                        string lbl = $"Trang {p + 1} / {output.PageCount}";
                        var sz = gfx.MeasureString(lbl, numFont);
                        gfx.DrawString(lbl, numFont, numBrush, new XPoint(page.Width.Point - sz.Width - 28, page.Height.Point - 20));
                    }
                }

                output.Save(sfd.FileName);
                AppLogger.Info("AutoTocPortfolio", $"Đã đóng gói {entries.Count} tài liệu ({totalPages} trang) -> '{sfd.FileName}'");
                MessageBox.Show(dlg, $"Đã đóng gói bộ hồ sơ ({entries.Count} tài liệu, {totalPages} trang) kèm Mục lục liên kết:\n{sfd.FileName}", "Đóng gói hồ sơ", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                LoadDocument(sfd.FileName);
            }
            catch (Exception ex)
            {
                AppLogger.Error("AutoTocPortfolio", "Đóng gói hồ sơ thất bại", ex);
                MessageBox.Show(dlg, $"Đóng gói hồ sơ thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                EndProgress();
                Cursor = Cursors.Default;
                foreach (var tmp in tempPdfs)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        };

        dlg.Controls.Add(listView);
        dlg.Controls.Add(rightPanel);
        dlg.Controls.Add(topPanel);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    private static void DrawPortfolioTocPages(
        SharpPdfDocument output,
        List<PdfPage> tocPages,
        List<PortfolioEntry> entries,
        List<PdfPage> sectionFirstPages,
        string mainTitle,
        string subTitle,
        int totalPages,
        bool addOutlines)
    {
        var titleFont = new XFont("Segoe UI", 20, XFontStyleEx.Bold);
        var subFont = new XFont("Segoe UI", 10.5, XFontStyleEx.Regular);
        var sectionHdrFont = new XFont("Segoe UI", 12, XFontStyleEx.Bold);
        var rowFont = new XFont("Segoe UI", 10.5, XFontStyleEx.Regular);
        var rowBoldFont = new XFont("Segoe UI", 10.5, XFontStyleEx.Bold);

        var accentBrush = new XSolidBrush(XColor.FromArgb(255, 37, 99, 235));
        var darkBrush = new XSolidBrush(XColor.FromArgb(255, 30, 41, 59));
        var mutedBrush = new XSolidBrush(XColor.FromArgb(255, 100, 116, 139));
        var linePen = new XPen(XColor.FromArgb(255, 226, 232, 240), 0.8);

        int entryIdx = 0;
        for (int t = 0; t < tocPages.Count; t++)
        {
            var page = tocPages[t];
            double pw = page.Width.Point;
            double ph = page.Height.Point;
            using var gfx = XGraphics.FromPdfPage(page);

            double y = 48;
            if (t == 0)
            {
                gfx.DrawRectangle(accentBrush, 42, y, 6, 46);
                gfx.DrawString(string.IsNullOrWhiteSpace(mainTitle) ? "BỘ HỒ SƠ TÀI LIỆU" : mainTitle, titleFont, darkBrush, new XPoint(58, y + 18));
                gfx.DrawString($"{subTitle}   •   {entries.Count} tài liệu   •   {totalPages} trang", subFont, mutedBrush, new XPoint(58, y + 40));
                y += 72;
                gfx.DrawString("MỤC LỤC TÀI LIỆU (Bấm vào từng dòng để nhảy tới)", sectionHdrFont, accentBrush, new XPoint(42, y));
                y += 22;
            }
            else
            {
                gfx.DrawString("MỤC LỤC TÀI LIỆU (Tiếp theo)", sectionHdrFont, accentBrush, new XPoint(42, y));
                y += 24;
            }

            // Tiêu đề cột
            gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(255, 241, 245, 249)), 42, y, pw - 84, 24);
            gfx.DrawString("STT", rowBoldFont, darkBrush, new XPoint(50, y + 16));
            gfx.DrawString("Tên tài liệu", rowBoldFont, darkBrush, new XPoint(90, y + 16));
            gfx.DrawString("Số trang", rowBoldFont, darkBrush, new XPoint(pw - 145, y + 16));
            gfx.DrawString("Trang", rowBoldFont, darkBrush, new XPoint(pw - 82, y + 16));
            y += 28;

            while (entryIdx < entries.Count && y + 26 < ph - 48)
            {
                var e = entries[entryIdx];
                string stt = $"{entryIdx + 1:00}";
                string titleText = e.DisplayTitle;
                if (titleText.Length > 52) titleText = titleText[..49] + "...";

                gfx.DrawString(stt, rowFont, mutedBrush, new XPoint(50, y + 15));
                gfx.DrawString(titleText, rowBoldFont, accentBrush, new XPoint(90, y + 15));
                gfx.DrawString($"{e.PageCount} tr.", rowFont, mutedBrush, new XPoint(pw - 140, y + 15));
                gfx.DrawString($"Tr. {e.StartPage}", rowBoldFont, darkBrush, new XPoint(pw - 82, y + 15));
                gfx.DrawLine(linePen, 42, y + 22, pw - 42, y + 22);

                // Tạo link bấm nhảy thẳng tới trang bắt đầu của tài liệu
                var linkRect = gfx.Transformer.WorldToDefaultPage(new XRect(42, y, pw - 84, 22));
                page.AddDocumentLink(new PdfRectangle(linkRect), e.StartPage - 1);

                if (addOutlines && entryIdx < sectionFirstPages.Count)
                {
                    output.Outlines.Add($"{stt}. {e.DisplayTitle}", sectionFirstPages[entryIdx], true);
                }

                y += 26;
                entryIdx++;
            }
        }
    }

    // ---------------------------------------------------------------
    // 7. Gắn / Tách tệp đính kèm trong PDF (PDF Attachments)
    // ---------------------------------------------------------------
    internal sealed class PdfAttachmentItem
    {
        public string Name { get; init; } = "";
        public string Description { get; init; } = "";
        public byte[] Data { get; init; } = Array.Empty<byte>();
        public PdfDictionary? FileSpecRef { get; init; }
    }

    private void OpenPdfAttachmentsDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi xem hoặc gắn tệp đính kèm.", "Tệp đính kèm PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Tệp đính kèm trong PDF — {Path.GetFileName(_filePath)}",
            Width = 720,
            Height = 460,
            MinimumSize = new Size(620, 380),
            StartPosition = FormStartPosition.CenterParent,
        };

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(12, 8, 12, 6),
            BackColor = UiTheme.SurfaceAlt,
        };
        var addAttachBtn = new Button { Text = "+ Gắn thêm tệp...", Width = 135, Height = 30 };
        var extractBtn = new Button { Text = "⬇ Trích xuất tệp...", Width = 135, Height = 30, Enabled = false };
        var extractAllBtn = new Button { Text = "⬇ Trích xuất tất cả...", Width = 145, Height = 30, Enabled = false };
        var removeBtn = new Button { Text = "Xoá tệp đính kèm", Width = 130, Height = 30, Enabled = false };
        topBar.Controls.AddRange(new Control[] { addAttachBtn, extractBtn, extractAllBtn, removeBtn });

        var listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
        };
        listView.Columns.Add("Tên tệp đính kèm", 260);
        listView.Columns.Add("Dung lượng", 100);
        listView.Columns.Add("Mô tả", 310);

        var statusLbl = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            Padding = new Padding(12, 4, 12, 4),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        var currentAttachments = new List<PdfAttachmentItem>();

        void ReloadAttachments()
        {
            currentAttachments.Clear();
            listView.Items.Clear();

            try
            {
                using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
                ExtractEmbeddedFilesFromPdf(doc, currentAttachments);
            }
            catch (Exception ex)
            {
                statusLbl.Text = $"Lỗi đọc tệp đính kèm: {ex.Message}";
            }

            foreach (var att in currentAttachments)
            {
                var lv = new ListViewItem(att.Name);
                lv.SubItems.Add(FormatFileSize(att.Data.Length));
                lv.SubItems.Add(att.Description);
                lv.Tag = att;
                listView.Items.Add(lv);
            }

            extractAllBtn.Enabled = currentAttachments.Count > 0;
            extractBtn.Enabled = removeBtn.Enabled = false;
            statusLbl.Text = currentAttachments.Count == 0
                ? "PDF này chưa có tệp đính kèm nào. Bấm '+ Gắn thêm tệp...' để nhúng file gốc (.docx, .xlsx, .xml...)."
                : $"Tìm thấy {currentAttachments.Count} tệp đính kèm bên trong PDF.";
        }

        listView.SelectedIndexChanged += (_, _) =>
        {
            bool hasSel = listView.SelectedItems.Count > 0;
            extractBtn.Enabled = hasSel;
            removeBtn.Enabled = hasSel;
        };

        extractBtn.Click += (_, _) =>
        {
            if (listView.SelectedItems.Count == 0) return;
            var att = (PdfAttachmentItem)listView.SelectedItems[0].Tag!;
            using var sfd = new SaveFileDialog
            {
                FileName = att.Name,
                Title = "Lưu tệp đính kèm ra ngoài",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
            File.WriteAllBytes(sfd.FileName, att.Data);
            AppLogger.Info("PdfAttachments", $"Đã trích xuất '{att.Name}' từ '{_filePath}' -> '{sfd.FileName}'");
            MessageBox.Show(dlg, $"Đã trích xuất tệp:\n{sfd.FileName}", "Tệp đính kèm PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        extractAllBtn.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục trích xuất toàn bộ tệp đính kèm" };
            if (fbd.ShowDialog(dlg) != DialogResult.OK) return;
            foreach (var att in currentAttachments)
            {
                string safeName = Path.GetFileName(att.Name);
                foreach (char c in Path.GetInvalidFileNameChars()) safeName = safeName.Replace(c, '_');
                File.WriteAllBytes(Path.Combine(fbd.SelectedPath, safeName), att.Data);
            }
            AppLogger.Info("PdfAttachments", $"Đã trích xuất {currentAttachments.Count} tệp -> '{fbd.SelectedPath}'");
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{fbd.SelectedPath}\"") { UseShellExecute = true });
        };

        addAttachBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Multiselect = true,
                Title = "Chọn tệp gốc (.docx, .xlsx, .xml, .zip...) để gắn vào PDF",
            };
            if (ofd.ShowDialog(dlg) != DialogResult.OK || ofd.FileNames.Length == 0) return;

            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF đã gắn tệp đính kèm",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_dinhkem.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
                foreach (string f in ofd.FileNames)
                {
                    EmbedFileIntoPdf(doc, f, $"Nhúng ngày {DateTime.Now:dd/MM/yyyy}");
                }
                doc.Save(sfd.FileName);
                AppLogger.Info("PdfAttachments", $"Đã gắn {ofd.FileNames.Length} tệp vào '{sfd.FileName}'");
                MessageBox.Show(dlg, $"Đã nhúng {ofd.FileNames.Length} tệp vào:\n{Path.GetFileName(sfd.FileName)}", "Tệp đính kèm PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                LoadDocument(sfd.FileName);
                ReloadAttachments();
            }
            catch (Exception ex)
            {
                AppLogger.Error("PdfAttachments", "Gắn tệp đính kèm thất bại", ex);
                MessageBox.Show(dlg, $"Gắn tệp đính kèm thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        removeBtn.Click += (_, _) =>
        {
            if (listView.SelectedItems.Count == 0) return;
            var target = (PdfAttachmentItem)listView.SelectedItems[0].Tag!;
            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF sau khi xoá tệp đính kèm",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_bot_dinhkem.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
                RemoveEmbeddedFileByName(doc, target.Name);
                doc.Save(sfd.FileName);
                AppLogger.Info("PdfAttachments", $"Đã xoá tệp đính kèm '{target.Name}' -> '{sfd.FileName}'");
                LoadDocument(sfd.FileName);
                ReloadAttachments();
            }
            catch (Exception ex)
            {
                AppLogger.Error("PdfAttachments", "Xoá tệp đính kèm thất bại", ex);
                MessageBox.Show(dlg, $"Xoá tệp đính kèm thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        dlg.Controls.Add(listView);
        dlg.Controls.Add(topBar);
        dlg.Controls.Add(statusLbl);
        UiTheme.StyleDialog(dlg);
        ReloadAttachments();
        dlg.ShowDialog(this);
    }

    internal static void ExtractEmbeddedFilesFromPdf(SharpPdfDocument doc, List<PdfAttachmentItem> output)
    {
        var namesDict = doc.Internals.Catalog.Elements.GetDictionary("/Names");
        var embTree = namesDict?.Elements.GetDictionary("/EmbeddedFiles");
        if (embTree != null)
        {
            TraverseEmbeddedNameTree(embTree, output);
        }
    }

    private static void TraverseEmbeddedNameTree(PdfDictionary node, List<PdfAttachmentItem> output)
    {
        if (node.Elements.GetArray("/Names") is PdfArray namesArr)
        {
            for (int i = 0; i + 1 < namesArr.Elements.Count; i += 2)
            {
                string keyName = namesArr.Elements.GetString(i);
                var spec = namesArr.Elements.GetDictionary(i + 1);
                if (spec == null) continue;

                string fileName = spec.Elements.GetString("/UF");
                if (string.IsNullOrEmpty(fileName)) fileName = spec.Elements.GetString("/F");
                if (string.IsNullOrEmpty(fileName)) fileName = keyName;
                string desc = spec.Elements.GetString("/Desc") ?? "";

                var ef = spec.Elements.GetDictionary("/EF");
                var streamDict = ef?.Elements.GetDictionary("/UF") ?? ef?.Elements.GetDictionary("/F");
                if (streamDict?.Stream != null)
                {
                    byte[] bytes = streamDict.Stream.UnfilteredValue ?? streamDict.Stream.Value ?? Array.Empty<byte>();
                    output.Add(new PdfAttachmentItem
                    {
                        Name = fileName,
                        Description = desc,
                        Data = bytes,
                        FileSpecRef = spec,
                    });
                }
            }
        }

        if (node.Elements.GetArray("/Kids") is PdfArray kidsArr)
        {
            for (int i = 0; i < kidsArr.Elements.Count; i++)
            {
                var child = kidsArr.Elements.GetDictionary(i);
                if (child != null) TraverseEmbeddedNameTree(child, output);
            }
        }
    }

    internal static void EmbedFileIntoPdf(SharpPdfDocument doc, string filePath, string description)
    {
        byte[] rawBytes = File.ReadAllBytes(filePath);
        byte[] compressed = Filtering.FlateDecode.Encode(rawBytes);
        string fileName = Path.GetFileName(filePath);

        var streamDict = new PdfDictionary(doc);
        doc.Internals.AddObject(streamDict);
        streamDict.Elements["/Type"] = new PdfName("/EmbeddedFile");
        streamDict.Elements["/Filter"] = new PdfName("/FlateDecode");
        var paramsDict = new PdfDictionary(doc);
        paramsDict.Elements["/Size"] = new PdfInteger(rawBytes.Length);
        streamDict.Elements["/Params"] = paramsDict;
        streamDict.CreateStream(compressed);

        var efDict = new PdfDictionary(doc);
        efDict.Elements["/F"] = streamDict.Reference!;
        efDict.Elements["/UF"] = streamDict.Reference!;

        var fileSpec = new PdfDictionary(doc);
        doc.Internals.AddObject(fileSpec);
        fileSpec.Elements["/Type"] = new PdfName("/Filespec");
        fileSpec.Elements["/F"] = new PdfString(fileName);
        fileSpec.Elements["/UF"] = new PdfString(fileName, PdfStringEncoding.Unicode);
        fileSpec.Elements["/Desc"] = new PdfString(description, PdfStringEncoding.Unicode);
        fileSpec.Elements["/EF"] = efDict;

        var namesDict = doc.Internals.Catalog.Elements.GetDictionary("/Names");
        if (namesDict == null)
        {
            namesDict = new PdfDictionary(doc);
            doc.Internals.Catalog.Elements["/Names"] = namesDict;
        }

        var embDict = namesDict.Elements.GetDictionary("/EmbeddedFiles");
        if (embDict == null)
        {
            embDict = new PdfDictionary(doc);
            namesDict.Elements["/EmbeddedFiles"] = embDict;
        }

        var namesArr = embDict.Elements.GetArray("/Names");
        if (namesArr == null)
        {
            namesArr = new PdfArray(doc);
            embDict.Elements["/Names"] = namesArr;
        }

        namesArr.Elements.Add(new PdfString(fileName, PdfStringEncoding.Unicode));
        namesArr.Elements.Add(fileSpec.Reference!);
    }

    internal static void RemoveEmbeddedFileByName(SharpPdfDocument doc, string targetName)
    {
        var namesDict = doc.Internals.Catalog.Elements.GetDictionary("/Names");
        var embDict = namesDict?.Elements.GetDictionary("/EmbeddedFiles");
        var namesArr = embDict?.Elements.GetArray("/Names");
        if (namesArr == null) return;

        for (int i = namesArr.Elements.Count - 2; i >= 0; i -= 2)
        {
            string keyName = namesArr.Elements.GetString(i);
            var spec = namesArr.Elements.GetDictionary(i + 1);
            string fName = spec?.Elements.GetString("/UF") ?? spec?.Elements.GetString("/F") ?? keyName;
            if (string.Equals(fName, targetName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(keyName, targetName, StringComparison.OrdinalIgnoreCase))
            {
                namesArr.Elements.RemoveAt(i + 1);
                namesArr.Elements.RemoveAt(i);
            }
        }
    }
}
