using System.Globalization;
using System.Text;
using PdfiumViewer;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private sealed record PaletteCommand(string Category, string Title, string Keywords, Action Execute);

    // ---------------------------------------------------------------
    // 1. Bảng tìm & mở nhanh mọi công cụ (Ctrl+Shift+P)
    // ---------------------------------------------------------------
    private void OpenCommandPalette()
    {
        var commands = new List<PaletteCommand>
        {
            new("Trang chủ", "Mở tệp PDF / Ảnh / Văn bản", "open file mo tep", OpenFile),
            new("Trang chủ", "Lưu tệp PDF", "save luu", SaveCurrentDocument),
            new("Trang chủ", "In tài liệu", "print in", PrintCurrentDocument),
            new("Trang chủ", "Tìm kiếm văn bản trong PDF (Ctrl+F)", "search find tim kiem", OpenSearchBar),
            new("Trang chủ", "So sánh 2 tệp PDF cạnh nhau (Split View)", "compare split view so sanh", OpenComparePdfDialog),
            new("Trang chủ", "So sánh khác biệt văn bản (Text Diff)", "text diff so sanh chu", () => OpenTextDiffCompareDialog()),
            new("Trang chủ", "So sánh từng Pixel bằng OpenCV (Visual Diff)", "pixel visual diff opencv", OpenVisualPixelDiffDialog),
            new("Trang chủ", "So sánh hàng loạt nhiều cặp file (Batch Compare)", "batch compare so sanh hang loat", () => RunProFeature("So sánh hàng loạt (Batch Compare)", OpenBatchCompareDialog)),
            new("Trang chủ", "Tìm kiếm nâng cao nhiều tệp PDF (Multi-file Search)", "search tim kiem da file multi", () => RunProFeature("Tìm kiếm đa file (Multi-file Search)", OpenMultiFileSearchDialog)),
            new("Trang chủ", "Đánh số trang nâng cao theo Section (La Mã/Ả Rập)", "section page number danh so trang la ma", () => RunProFeature("Đánh số trang theo Section", OpenSectionedPageNumberingDialog)),
            new("Trang chủ", "Thiết kế Template trích xuất dữ liệu (vẽ vùng OCR)", "template field extraction ocr khoanh vung", () => RunProFeature("Thiết kế Template trích xuất", OpenTemplateFieldDesignerDialog)),
            new("Trang chủ", "Áp dụng Template trích xuất cho hàng loạt file", "template apply batch xuat excel hoa don", () => RunProFeature("Áp dụng Template trích xuất", OpenApplyFieldTemplateDialog)),

            new("Trang PDF", "Gộp nhiều tệp PDF", "merge gop pdf", MergePdfFiles),
            new("Trang PDF", "Đóng gói bộ hồ sơ có Mục lục tự động (Portfolio)", "portfolio muc luc auto toc", () => RunProFeature("Hồ sơ Mục lục (Portfolio)", OpenAutoTocPortfolioDialog)),
            new("Trang PDF", "Trình sắp xếp trang trực quan (Visual Storyboard)", "storyboard sap xep keo tha", OpenVisualStoryboardDialog),
            new("Trang PDF", "Tách / Gộp tem vận đơn in nhiệt (A4 ↔ A6)", "tem van don a4 a6 thermal", OpenThermalLabelSplitterDialog),
            new("Trang PDF", "Dàn trang Đóng sách in 2 mặt (Booklet)", "booklet dong sach 2 mat", OpenBookletImpositionDialog),
            new("Trang PDF", "Tự động phát hiện & Xoá trang trắng", "blank page xoa trang trang adf", OpenRemoveBlankPagesDialog),
            new("Trang PDF", "Ghép xen kẽ 2 tập Scan Chẵn & Lẻ (Interleave)", "interleave ghep chan le scan", OpenInterleaveOddEvenDialog),
            new("Trang PDF", "Cắt xén khung trang trực quan (Crop Margin)", "crop margin cat xen le", OpenVisualMarginCropperDialog),
            new("Trang PDF", "Tạo ô nhập liệu tương tác (AcroForm Builder)", "acroform tao form bieu mau", () => RunProFeature("Tạo ô nhập liệu AcroForm", OpenAcroFormBuilderDialog)),
            new("Trang PDF", "Xuất / Nhập dữ liệu Form hàng loạt (Excel / JSON)", "form data du lieu excel json", () => RunProFeature("Dữ liệu Form Excel/JSON", OpenAcroFormBatchDataDialog)),

            new("Bảo mật", "Chèn Watermark chữ", "watermark dau mo", AddWatermark),
            new("Bảo mật", "Đóng dấu nhanh (BẢN SAO, ĐÃ DUYỆT...)", "stamp dong dau ban sao", ApplyPresetStamp),
            new("Bảo mật", "Đánh số trang tự động", "page number danh so trang", AddPageNumbersToDocument),
            new("Bảo mật", "Chèn Header / Footer", "header footer dau trang chan trang", AddHeaderFooterToDocument),
            new("Bảo mật", "Nén dung lượng PDF", "compress nen pdf", CompressPdf),
            new("Bảo mật", "Phân tích dung lượng & Tối ưu hạ DPI sâu", "size inspector dpi toi uu sau", () => RunProFeature("Phân tích & Hạ DPI sâu", OpenPdfSizeInspectorDialog)),
            new("Bảo mật", "Đặt mật khẩu mở tệp / Phân quyền chi tiết", "password lock encrypt phan quyen", () => RunProFeature("Phân quyền chi tiết PDF", OpenPdfPermissionsDialog)),
            new("Bảo mật", "Gỡ mật khẩu PDF", "unlock go mat khau", UnlockPdfDocument),
            new("Bảo mật", "Ký số điện tử (.pfx / .p12) & Kiểm tra chữ ký", "digital signature ky so pfx", () => RunProFeature("Ký số điện tử (.pfx)", OpenDigitalSignatureDialog)),
            new("Bảo mật", "Tìm & Che mờ tự động theo từ khoá/mẫu (CCCD, SĐT...)", "pattern redaction che mo cccd sdt", () => RunProFeature("Che mờ tự động theo mẫu", OpenPatternRedactionDialog)),
            new("Bảo mật", "Làm sạch siêu dữ liệu ẩn (Sanitize PDF)", "sanitize metadata lam sach an", () => RunProFeature("Làm sạch siêu dữ liệu ẩn", OpenSanitizePdfDialog)),
            new("Bảo mật", "Chuyển chuẩn lưu trữ PDF/A (PDF/A-1b, PDF/A-2b)", "pdfa chuan luu tru archive", () => RunProFeature("Chuyển chuẩn PDF/A", OpenExportPdfADialog)),
            new("Bảo mật", "Nhật ký thao tác file (Audit Trail)", "audit trail nhat ky lich su", () => RunProFeature("Nhật ký thao tác file (Audit Trail)", OpenAuditTrailDialog)),
            new("Bảo mật", "Gắn / Tách tệp đính kèm trong PDF", "attachment dinh kem embed", () => RunProFeature("Tệp đính kèm PDF", OpenPdfAttachmentsDialog)),
            new("Bảo mật", "Tạo & Đóng mã QR / Barcode vector lên PDF", "qr barcode tao ma", OpenGenerateQrStampDialog),

            new("Chuyển đổi", "Ảnh → PDF", "image to pdf anh sang", () => ConvertImagesToPdf()),
            new("Chuyển đổi", "Office (Word / Excel / PowerPoint) → PDF", "office word excel powerpoint to pdf", () => ConvertOfficeToPdf()),
            new("Chuyển đổi", "Xuất PDF → Word (.docx)", "export word docx", ExportPdfToWord),
            new("Chuyển đổi", "Xuất PDF → Ảnh (.png / .jpg / ZIP)", "export image png jpg", ExportPdfToImages),
            new("Chuyển đổi", "Trích xuất toàn bộ ảnh gốc bên trong PDF", "extract raw images anh goc", OpenExtractRawImagesDialog),
            new("Chuyển đổi", "Xử lý hàng loạt theo thư mục (Batch Pipeline)", "batch pipeline hang loat thu muc", () => RunProFeature("Xử lý hàng loạt theo thư mục", OpenBatchPipelineDialog)),
            new("Chuyển đổi", "Thư mục theo dõi tự động (Watch Folder)", "watch folder theo doi tu dong", () => RunProFeature("Thư mục theo dõi tự động (Watch Folder)", OpenWatchFolderDialog)),
            new("Chuyển đổi", "Trộn thư hàng loạt từ Excel / CSV → PDF", "mail merge tron thu excel csv", () => RunProFeature("Trộn thư Excel → PDF", OpenMailMergeDialog)),
            new("Chuyển đổi", "Tạo Thẻ nhân viên / Sự kiện kèm Ảnh chân dung", "badge photo the nhan vien anh", () => RunProFeature("Tạo Thẻ kèm Ảnh", OpenPhotoBadgeMergeDialog)),
            new("Chuyển đổi", "Đọc & Hiển thị Hóa đơn điện tử VN (.xml + .pdf)", "einvoice hoa don dien tu xml", () => RunProFeature("Hóa đơn điện tử XML", OpenVietnamEInvoiceViewerDialog)),

            new("Scan & OCR", "Quét từ máy Scan (WIA / ADF)", "scan wia may quet", ScanFromWiaDevice),
            new("Scan & OCR", "Làm sạch & Căn thẳng trang scan (Deskew)", "clean deskew lam sach scan", CleanAndDeskewScanPages),
            new("Scan & OCR", "Tách đôi trang sách scan & Cắt viền (Book Split)", "book split tach sach cat vien", OpenBookSplitAndCropDialog),
            new("Scan & OCR", "Tạo PDF tìm kiếm được (Searchable PDF OCR)", "searchable ocr tim kiem", CreateSearchablePdf),
            new("Scan & OCR", "Trích xuất bảng biểu PDF → Excel (.xlsx)", "table excel trich xuat bang", ExportPdfTablesToExcel),
            new("Scan & OCR", "Quét mã QR / Barcode trên PDF", "qr barcode scan doc ma", ScanQrAndBarcodesInPdf),
            new("Scan & OCR", "Hỏi đáp & Rà soát tài liệu với AI (Ollama / Gemini)", "ai chat hoi dap tom tat", () => RunProFeature("Hỏi đáp tài liệu với AI", OpenAiChatPdfDialog)),

            new("Hệ thống", "Xem & Sửa Metadata PDF", "metadata tieu de tac gia", EditPdfMetadata),
            new("Hệ thống", "Kiểm tra Font nhúng & Liên kết hỏng (Print Auditor)", "font link audit kiem tra in", OpenPrintAndLinkAuditorDialog),
            new("Hệ thống", "Quy trình 1-Bấm (Workflow Macro Presets)", "macro preset quy trinh 1 bam", () => RunProFeature("Quy trình 1-Bấm (Macros)", OpenWorkflowMacrosDialog)),
            new("Trang PDF", "Tạo Mục lục tự động theo Chương/Điều/Từ khoá (Auto-Bookmark)", "auto bookmark muc luc chuong dieu", OpenAutoBookmarkGeneratorDialog),
            new("Chuyển đổi", "Xuất PDF sang Markdown / JSON cho Dev & Notion", "markdown json notion dev", OpenExportMarkdownJsonDialog),
            new("Hệ thống", "Phiên bản dự phòng & Khôi phục (Snapshots)", "snapshot phien ban du phong khoi phuc", OpenVersionSnapshotsDialog),
            new("Hệ thống", "Bảng Tổng hợp Phím tắt (F1)", "shortcut phim tat f1 help", OpenShortcutCheatSheetDialog),
            new("Hệ thống", "Thông tin, Cập nhật, Báo lỗi & Donate", "about update bug report donate thong tin cap nhat bao loi", OpenAboutAndSupportDialog),
            new("Hệ thống", "Mở thư mục Log", "log thu muc", AppLogger.OpenLogsFolder),
        };

        using var dlg = new Form
        {
            Text = "Tìm & Mở nhanh Công cụ (Ctrl+Shift+P)",
            Width = 620,
            Height = 450,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var searchBox = new TextBox
        {
            Dock = DockStyle.Top,
            Font = new Font("Segoe UI", 11.5f),
            PlaceholderText = "Gõ tên chức năng (ví dụ: ký số, xóa trang trắng, hóa đơn, trộn thư)...",
        };

        var listBox = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10f),
            IntegralHeight = false,
        };

        var filtered = new List<PaletteCommand>();

        void RefreshFilter()
        {
            string q = RemoveVietnameseDiacritics(searchBox.Text.Trim());
            filtered.Clear();
            listBox.Items.Clear();

            foreach (var c in commands)
            {
                string hay = RemoveVietnameseDiacritics($"{c.Category} {c.Title} {c.Keywords}");
                if (string.IsNullOrEmpty(q) || hay.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    filtered.Add(c);
                    listBox.Items.Add($"[{c.Category}]  {c.Title}");
                }
            }
            if (listBox.Items.Count > 0) listBox.SelectedIndex = 0;
        }

        void ExecuteSelected()
        {
            int idx = listBox.SelectedIndex;
            if (idx < 0 || idx >= filtered.Count) return;
            var cmd = filtered[idx];
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
            BeginInvoke(cmd.Execute);
        }

        searchBox.TextChanged += (_, _) => RefreshFilter();
        searchBox.KeyDown += (_, ke) =>
        {
            if (ke.KeyCode == Keys.Down && listBox.Items.Count > 0)
            {
                listBox.SelectedIndex = Math.Min(listBox.Items.Count - 1, listBox.SelectedIndex + 1);
                ke.Handled = true;
            }
            else if (ke.KeyCode == Keys.Up && listBox.Items.Count > 0)
            {
                listBox.SelectedIndex = Math.Max(0, listBox.SelectedIndex - 1);
                ke.Handled = true;
            }
            else if (ke.KeyCode == Keys.Enter)
            {
                ExecuteSelected();
                ke.Handled = true;
                ke.SuppressKeyPress = true;
            }
            else if (ke.KeyCode == Keys.Escape)
            {
                dlg.Close();
                ke.Handled = true;
            }
        };

        listBox.DoubleClick += (_, _) => ExecuteSelected();
        listBox.KeyDown += (_, ke) =>
        {
            if (ke.KeyCode == Keys.Enter) { ExecuteSelected(); ke.Handled = true; }
            else if (ke.KeyCode == Keys.Escape) { dlg.Close(); ke.Handled = true; }
        };

        dlg.Controls.Add(listBox);
        dlg.Controls.Add(searchBox);
        UiTheme.StyleDialog(dlg);
        RefreshFilter();
        dlg.Shown += (_, _) => searchBox.Focus();
        dlg.ShowDialog(this);
    }

    // ---------------------------------------------------------------
    // 2. Tự động phát hiện & Xoá trang trắng (Remove Blank Pages)
    // ---------------------------------------------------------------
    private void OpenRemoveBlankPagesDialog()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF có ít nhất 2 trang để lọc trang trắng.", "Xoá trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var blankPages = new List<int>();
        Cursor = Cursors.WaitCursor;
        BeginProgress("Đang quét tìm trang trắng...", _pageCount);
        try
        {
            for (int i = 0; i < _pageCount; i++)
            {
                ReportProgress(i + 1, _pageCount, $"Quét trang {i + 1}/{_pageCount}");
                string txt = _document.GetPdfText(i)?.Trim() ?? "";
                if (txt.Length > 8) continue;

                var sz = _document.PageSizes[i];
                int w = Math.Max(80, (int)(sz.Width * 0.6));
                int h = Math.Max(80, (int)(sz.Height * 0.6));
                using var bmp = (Bitmap)_document.Render(i, w, h, 72, 72, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                if (IsBitmapMostlyBlank(bmp))
                {
                    blankPages.Add(i + 1);
                }
            }
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }

        if (blankPages.Count == 0)
        {
            MessageBox.Show(this, "Không phát hiện trang trắng nào trong tài liệu này.", "Xoá trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (blankPages.Count >= _pageCount)
        {
            MessageBox.Show(this, "Tất cả các trang đều trắng nên không thể xoá hết.", "Xoá trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var res = MessageBox.Show(
            this,
            $"Phát hiện {blankPages.Count} trang trắng: Trang {string.Join(", ", blankPages.Take(20))}{(blankPages.Count > 20 ? "..." : "")}.\n\nBạn có muốn xoá các trang trắng này và lưu thành tệp PDF mới?",
            "Xoá trang trắng tự động",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (res != DialogResult.Yes) return;

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã xoá trang trắng",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_loc_trang_trang.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var blankSet = new HashSet<int>(blankPages);
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var output = new SharpPdfDocument();
            for (int i = 0; i < src.PageCount; i++)
            {
                if (!blankSet.Contains(i + 1)) output.AddPage(src.Pages[i]);
            }
            output.Save(sfd.FileName);
            AppLogger.Info("RemoveBlankPages", $"Đã xoá {blankPages.Count} trang trắng -> '{sfd.FileName}'");
            MessageBox.Show(this, $"Đã xoá {blankPages.Count} trang trắng, còn lại {output.PageCount} trang.", "Xoá trang trắng", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(sfd.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Xoá trang trắng thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 3. Ghép xen kẽ 2 tập Scan Chẵn & Lẻ (Interleave Odd + Even)
    // ---------------------------------------------------------------
    private void OpenInterleaveOddEvenDialog()
    {
        using var dlg = new Form
        {
            Text = "Ghép xen kẽ 2 tập Scan Chẵn & Lẻ (Interleave)",
            Width = 540,
            Height = 290,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        layout.Controls.Add(new Label { Text = "Tệp PDF chứa các trang LẺ (1, 3, 5...):", AutoSize = true });
        var oddRow = new FlowLayoutPanel { Width = 490, Height = 32, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        var oddBox = new TextBox { Width = 395, Text = _filePath ?? "" };
        var oddBtn = new Button { Text = "Chọn...", Width = 80, Height = 26 };
        oddRow.Controls.AddRange(new Control[] { oddBox, oddBtn });

        layout.Controls.Add(new Label { Text = "Tệp PDF chứa các trang CHẴN (2, 4, 6...):", AutoSize = true, Margin = new Padding(0, 6, 0, 0) });
        var evenRow = new FlowLayoutPanel { Width = 490, Height = 32, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        var evenBox = new TextBox { Width = 395 };
        var evenBtn = new Button { Text = "Chọn...", Width = 80, Height = 26 };
        evenRow.Controls.AddRange(new Control[] { evenBox, evenBtn });

        var reverseEvenChk = new CheckBox
        {
            Text = "Đảo ngược thứ tự tập CHẴN (dùng khi lật ngược xấp giấy để scan mặt sau)",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 14),
        };

        var btns = new FlowLayoutPanel { Width = 490, Height = 40, FlowDirection = FlowDirection.RightToLeft };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 30 };
        var runBtn = new Button { Text = "Ghép xen kẽ & Lưu...", DialogResult = DialogResult.OK, Width = 155, Height = 30 };
        btns.Controls.AddRange(new Control[] { cancelBtn, runBtn });

        oddBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Filter = "Tệp PDF (*.pdf)|*.pdf" };
            if (ofd.ShowDialog(dlg) == DialogResult.OK) oddBox.Text = ofd.FileName;
        };
        evenBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Filter = "Tệp PDF (*.pdf)|*.pdf" };
            if (ofd.ShowDialog(dlg) == DialogResult.OK) evenBox.Text = ofd.FileName;
        };

        layout.Controls.AddRange(new Control[] { oddRow, evenRow, reverseEvenChk, btns });
        dlg.Controls.Add(layout);
        dlg.AcceptButton = runBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (!File.Exists(oddBox.Text) || !File.Exists(evenBox.Text))
        {
            MessageBox.Show(dlg, "Vui lòng chọn đủ cả 2 tệp PDF Lẻ và Chẵn.", "Ghép xen kẽ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã ghép xen kẽ",
            FileName = "Ghep_Chan_Le.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var oddDoc = SharpPdfReader.Open(oddBox.Text, SharpPdfOpenMode.Import);
            using var evenDoc = SharpPdfReader.Open(evenBox.Text, SharpPdfOpenMode.Import);
            using var output = new SharpPdfDocument();

            int max = Math.Max(oddDoc.PageCount, evenDoc.PageCount);
            for (int i = 0; i < max; i++)
            {
                if (i < oddDoc.PageCount) output.AddPage(oddDoc.Pages[i]);
                if (i < evenDoc.PageCount)
                {
                    int evenIdx = reverseEvenChk.Checked ? (evenDoc.PageCount - 1 - i) : i;
                    output.AddPage(evenDoc.Pages[evenIdx]);
                }
            }

            output.Save(sfd.FileName);
            AppLogger.Info("Interleave", $"Ghép xen kẽ {oddDoc.PageCount} lẻ + {evenDoc.PageCount} chẵn -> '{sfd.FileName}'");
            MessageBox.Show(this, $"Đã ghép xen kẽ {output.PageCount} trang thành:\n{Path.GetFileName(sfd.FileName)}", "Ghép xen kẽ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(sfd.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Ghép xen kẽ thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 4. Cắt xén khung trang trực quan (Visual Margin Cropper)
    // ---------------------------------------------------------------
    private void OpenVisualMarginCropperDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi cắt xén khung trang.", "Cắt xén trang (Crop)", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Cắt xén khung trang trực quan (Giữ nguyên Vector) — {Path.GetFileName(_filePath)}",
            Width = 920,
            Height = 660,
            MinimumSize = new Size(760, 540),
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

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
        scopeCombo.Items.AddRange(new object[]
        {
            "Áp dụng cho tất cả các trang",
            $"Chỉ trang hiện tại (Trang {_selectedPage})",
            "Chỉ các trang LẺ",
            "Chỉ các trang CHẴN"
        });
        scopeCombo.SelectedIndex = 0;

        var infoLbl = new Label { Text = "Kéo chuột trên trang để chọn vùng giữ lại", AutoSize = true, Margin = new Padding(10, 7, 10, 0) };
        var resetBtn = new Button { Text = "Đặt lại", Width = 75, Height = 30 };
        var applyBtn = new Button { Text = "✂ Cắt xén & Lưu PDF...", Width = 165, Height = 30 };
        topBar.Controls.AddRange(new Control[] { scopeCombo, infoLbl, resetBtn, applyBtn });

        var previewBox = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = UiTheme.CanvasBg,
            Cursor = Cursors.Cross,
        };

        var sz = _document.PageSizes[_selectedPage - 1];
        int rw = Math.Max(500, (int)(sz.Width * 1.4));
        int rh = Math.Max(500, (int)(sz.Height * 1.4));
        using var baseBmp = (Bitmap)_document.Render(_selectedPage - 1, rw, rh, 96, 96, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
        previewBox.Image = (Bitmap)baseBmp.Clone();

        RectangleF normCrop = new(0.05f, 0.05f, 0.90f, 0.90f);
        bool dragging = false;
        Point dragStart = Point.Empty;

        (float offX, float offY, float drawW, float drawH) GetImageRect()
        {
            float imgRatio = baseBmp.Width / (float)baseBmp.Height;
            float boxRatio = previewBox.Width / (float)Math.Max(1, previewBox.Height);
            if (imgRatio > boxRatio)
            {
                float dw = previewBox.Width;
                float dh = dw / imgRatio;
                return (0, (previewBox.Height - dh) / 2f, dw, dh);
            }
            float dH = previewBox.Height;
            float dW = dH * imgRatio;
            return ((previewBox.Width - dW) / 2f, 0, dW, dH);
        }

        previewBox.Paint += (_, pe) =>
        {
            var (ox, oy, dw, dh) = GetImageRect();
            var cropPx = new RectangleF(ox + normCrop.X * dw, oy + normCrop.Y * dh, normCrop.Width * dw, normCrop.Height * dh);
            using var shade = new SolidBrush(Color.FromArgb(110, 0, 0, 0));
            pe.Graphics.FillRectangle(shade, ox, oy, dw, cropPx.Top - oy);
            pe.Graphics.FillRectangle(shade, ox, cropPx.Bottom, dw, (oy + dh) - cropPx.Bottom);
            pe.Graphics.FillRectangle(shade, ox, cropPx.Top, cropPx.Left - ox, cropPx.Height);
            pe.Graphics.FillRectangle(shade, cropPx.Right, cropPx.Top, (ox + dw) - cropPx.Right, cropPx.Height);
            using var pen = new Pen(Color.FromArgb(255, 37, 99, 235), 2f);
            pe.Graphics.DrawRectangle(pen, cropPx.X, cropPx.Y, cropPx.Width, cropPx.Height);
        };

        previewBox.MouseDown += (_, me) =>
        {
            if (me.Button != MouseButtons.Left) return;
            dragging = true;
            dragStart = me.Location;
        };
        previewBox.MouseMove += (_, me) =>
        {
            if (!dragging) return;
            var (ox, oy, dw, dh) = GetImageRect();
            float x1 = Math.Clamp((Math.Min(dragStart.X, me.X) - ox) / dw, 0f, 1f);
            float y1 = Math.Clamp((Math.Min(dragStart.Y, me.Y) - oy) / dh, 0f, 1f);
            float x2 = Math.Clamp((Math.Max(dragStart.X, me.X) - ox) / dw, 0f, 1f);
            float y2 = Math.Clamp((Math.Max(dragStart.Y, me.Y) - oy) / dh, 0f, 1f);
            if (x2 - x1 > 0.03f && y2 - y1 > 0.03f)
            {
                normCrop = new RectangleF(x1, y1, x2 - x1, y2 - y1);
                previewBox.Invalidate();
            }
        };
        previewBox.MouseUp += (_, _) => dragging = false;
        resetBtn.Click += (_, _) => { normCrop = new RectangleF(0.05f, 0.05f, 0.90f, 0.90f); previewBox.Invalidate(); };

        applyBtn.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF đã cắt xén",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_cropped.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
                int scope = scopeCombo.SelectedIndex;
                for (int i = 0; i < doc.PageCount; i++)
                {
                    int pNum = i + 1;
                    if (scope == 1 && pNum != _selectedPage) continue;
                    if (scope == 2 && pNum % 2 == 0) continue;
                    if (scope == 3 && pNum % 2 != 0) continue;

                    var page = doc.Pages[i];
                    double pw = page.Width.Point;
                    double ph = page.Height.Point;
                    double x1 = normCrop.X * pw;
                    double x2 = (normCrop.X + normCrop.Width) * pw;
                    double yTop = ph - normCrop.Y * ph;
                    double yBottom = ph - (normCrop.Y + normCrop.Height) * ph;
                    page.CropBox = new PdfSharp.Pdf.PdfRectangle(new XPoint(x1, yBottom), new XPoint(x2, yTop));
                }
                doc.Save(sfd.FileName);
                AppLogger.Info("VisualCrop", $"Đã cắt xén PDF (scope={scope}) -> '{sfd.FileName}'");
                MessageBox.Show(dlg, $"Đã cắt xén trang và lưu:\n{Path.GetFileName(sfd.FileName)}", "Cắt xén trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                LoadDocument(sfd.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(dlg, $"Cắt xén thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        dlg.Controls.Add(previewBox);
        dlg.Controls.Add(topBar);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }
}
