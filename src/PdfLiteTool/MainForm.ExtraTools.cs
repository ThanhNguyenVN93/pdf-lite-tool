using System.Drawing.Imaging;
using Guna.UI2.WinForms;
using PdfiumViewer;
using PdfSharp.Drawing;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private Guna2Panel _searchBar = null!;
    private TextBox _searchBox = null!;
    private Label _searchCountLabel = null!;
    private readonly List<PdfMatch> _searchMatches = new();
    private int _searchMatchIndex = -1;
    private string _lastSearchQuery = "";

    private static readonly string SessionPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "session.json");

    // ---------------------------------------------------------------
    // Tìm kiếm văn bản trong PDF (Ctrl+F)
    // ---------------------------------------------------------------
    private Guna2Panel BuildSearchBar()
    {
        var bar = new Guna2Panel
        {
            Size = new Size(340, 40),
            FillColor = UiTheme.Surface,
            BorderRadius = 9,
            BorderThickness = 1,
            BorderColor = UiTheme.BorderStrong,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 8 },
            Padding = new Padding(10, 6, 8, 6),
            Visible = false,
        };

        _searchBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Width = 175,
            Location = new Point(12, 11),
            Font = new Font("Segoe UI", 9.5f),
            BackColor = UiTheme.Surface,
            ForeColor = TextColor,
            PlaceholderText = "Tìm trong PDF...",
        };
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                if (_searchBox.Text != _lastSearchQuery) RunTextSearch(_searchBox.Text);
                else NavigateSearchMatch(e.Shift ? -1 : 1);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                CloseSearchBar();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };

        _searchCountLabel = new Label
        {
            Text = "",
            AutoSize = false,
            Size = new Size(54, 24),
            Location = new Point(190, 8),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8f),
        };

        Guna2Button MakeMiniBtn(string text, int x, string tip, Action onClick)
        {
            var b = new Guna2Button
            {
                Text = text,
                Size = new Size(24, 24),
                Location = new Point(x, 8),
                BorderRadius = 5,
                FillColor = Color.Transparent,
                ForeColor = RowLabelColor,
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                HoverState = { FillColor = UiTheme.HoverFill, ForeColor = TextColor },
                Cursor = Cursors.Hand,
            };
            b.Click += (_, _) => onClick();
            _toolTip.SetToolTip(b, tip);
            return b;
        }

        var prevBtn = MakeMiniBtn("▲", 250, "Kết quả trước (Shift+Enter)", () =>
        {
            if (_searchBox.Text != _lastSearchQuery) RunTextSearch(_searchBox.Text);
            else NavigateSearchMatch(-1);
        });
        var nextBtn = MakeMiniBtn("▼", 276, "Kết quả tiếp theo (Enter)", () =>
        {
            if (_searchBox.Text != _lastSearchQuery) RunTextSearch(_searchBox.Text);
            else NavigateSearchMatch(1);
        });
        var closeBtn = MakeMiniBtn("✕", 304, "Đóng tìm kiếm (Esc)", CloseSearchBar);

        bar.Controls.Add(_searchBox);
        bar.Controls.Add(_searchCountLabel);
        bar.Controls.Add(prevBtn);
        bar.Controls.Add(nextBtn);
        bar.Controls.Add(closeBtn);
        return bar;
    }

    private void PositionSearchBar()
    {
        if (_searchBar == null || _viewerHost == null) return;
        _searchBar.Left = Math.Max(12, _viewerHost.ClientSize.Width - _searchBar.Width - 18);
        _searchBar.Top = 12;
    }

    private void OpenSearchBar()
    {
        if (_document == null) return;
        ApplySearchBarTheme();
        PositionSearchBar();
        _searchBar.Visible = true;
        _searchBar.BringToFront();
        _searchBox.Focus();
        _searchBox.SelectAll();
    }

    private void CloseSearchBar()
    {
        _searchBar.Visible = false;
        _searchMatches.Clear();
        _searchMatchIndex = -1;
        _lastSearchQuery = "";
        _searchCountLabel.Text = "";
    }

    private void ApplySearchBarTheme()
    {
        if (_searchBar == null) return;
        _searchBar.FillColor = UiTheme.Surface;
        _searchBar.BorderColor = UiTheme.BorderStrong;
        _searchBox.BackColor = UiTheme.Surface;
        _searchBox.ForeColor = TextColor;
        _searchCountLabel.ForeColor = MutedTextColor;
        foreach (Control c in _searchBar.Controls)
        {
            if (c is Guna2Button b)
            {
                b.ForeColor = RowLabelColor;
                b.HoverState.FillColor = UiTheme.HoverFill;
                b.HoverState.ForeColor = TextColor;
            }
        }
    }

    private void RunTextSearch(string query)
    {
        _searchMatches.Clear();
        _searchMatchIndex = -1;
        _lastSearchQuery = query;

        if (_document == null || string.IsNullOrWhiteSpace(query))
        {
            _searchCountLabel.Text = "";
            return;
        }

        var result = _document.Search(query.Trim(), matchCase: false, wholeWord: false);
        if (result?.Items != null)
        {
            foreach (var item in result.Items) _searchMatches.Add(item);
        }

        if (_searchMatches.Count == 0)
        {
            _searchCountLabel.Text = "0 / 0";
            return;
        }

        // Ưu tiên kết quả đầu tiên từ trang hiện tại trở đi
        int startIdx = _searchMatches.FindIndex(m => m.Page >= _selectedPage - 1);
        _searchMatchIndex = startIdx >= 0 ? startIdx : 0;
        JumpToCurrentSearchMatch();
    }

    private void NavigateSearchMatch(int delta)
    {
        if (_searchMatches.Count == 0) return;
        _searchMatchIndex = (_searchMatchIndex + delta + _searchMatches.Count) % _searchMatches.Count;
        JumpToCurrentSearchMatch();
    }

    private void JumpToCurrentSearchMatch()
    {
        if (_searchMatchIndex < 0 || _searchMatchIndex >= _searchMatches.Count) return;
        var match = _searchMatches[_searchMatchIndex];
        _searchCountLabel.Text = $"{_searchMatchIndex + 1} / {_searchMatches.Count}";
        SetSelectedPage(match.Page + 1);
    }

    // ---------------------------------------------------------------
    // Nhảy nhanh tới trang (Ctrl+G hoặc bấm vào thanh trạng thái)
    // ---------------------------------------------------------------
    private void PromptGoToPage()
    {
        if (_document == null || _pageCount <= 1) return;

        using var dlg = new Form
        {
            Text = "Đi tới trang",
            Width = 300,
            Height = 148,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(14),
        };
        layout.Controls.Add(new Label
        {
            Text = $"Nhập số trang (1 – {_pageCount}):",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
        });
        var pageInput = new NumericUpDown
        {
            Minimum = 1,
            Maximum = _pageCount,
            Value = Math.Clamp(_selectedPage, 1, _pageCount),
            Width = 250,
            Margin = new Padding(0, 0, 0, 12),
        };
        layout.Controls.Add(pageInput);

        var btns = new FlowLayoutPanel { Width = 250, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 76 };
        var okBtn = new Button { Text = "Đi tới", DialogResult = DialogResult.OK, Width = 84 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            SetSelectedPage((int)pageInput.Value);
        }
    }

    // ---------------------------------------------------------------
    // Xuất PDF → Ảnh (PNG / JPG)
    // ---------------------------------------------------------------
    private void ExportPdfToImages()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi xuất ra ảnh.", "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Xuất PDF ra ảnh",
            Width = 360,
            Height = 230,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(14),
        };

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 310, Margin = new Padding(0, 4, 0, 10) };
        scopeCombo.Items.Add($"Chỉ trang hiện tại (Trang {_selectedPage})");
        scopeCombo.Items.Add($"Tất cả {_pageCount} trang");
        scopeCombo.SelectedIndex = 0;

        var formatCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
        formatCombo.Items.AddRange(new object[] { "PNG (nét)", "JPG (nhẹ)" });
        formatCombo.SelectedIndex = 0;

        var dpiCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145, Margin = new Padding(14, 0, 0, 0) };
        dpiCombo.Items.AddRange(new object[] { "150 DPI", "200 DPI", "300 DPI" });
        dpiCombo.SelectedIndex = 1;

        var optRow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 0, 0, 14) };
        optRow.Controls.Add(formatCombo);
        optRow.Controls.Add(dpiCombo);

        layout.Controls.Add(new Label { Text = "Phạm vi xuất:", AutoSize = true });
        layout.Controls.Add(scopeCombo);
        layout.Controls.Add(new Label { Text = "Định dạng & độ phân giải:", AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        layout.Controls.Add(optRow);

        var btns = new FlowLayoutPanel { Width = 310, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80 };
        var okBtn = new Button { Text = "Xuất ảnh...", DialogResult = DialogResult.OK, Width = 104 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        bool exportAll = scopeCombo.SelectedIndex == 1;
        bool isPng = formatCombo.SelectedIndex == 0;
        float dpi = dpiCombo.SelectedIndex switch { 0 => 150f, 2 => 300f, _ => 200f };
        string ext = isPng ? "png" : "jpg";
        ImageFormat fmt = isPng ? ImageFormat.Png : ImageFormat.Jpeg;
        string baseName = Path.GetFileNameWithoutExtension(_filePath);

        try
        {
            if (!exportAll)
            {
                using var saveDlg = new SaveFileDialog
                {
                    Filter = isPng ? "Ảnh PNG (*.png)|*.png" : "Ảnh JPEG (*.jpg)|*.jpg",
                    FileName = $"{baseName}_trang_{_selectedPage}.{ext}",
                    Title = "Lưu ảnh trang PDF",
                };
                if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

                RenderPageToFile(_selectedPage - 1, dpi, saveDlg.FileName, fmt);
                MessageBox.Show(this, $"Đã xuất trang {_selectedPage} ra \"{Path.GetFileName(saveDlg.FileName)}\".", "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục lưu các ảnh trang PDF" };
                if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

                for (int i = 0; i < _pageCount; i++)
                {
                    string outPath = Path.Combine(folderDlg.SelectedPath, $"{baseName}_trang_{i + 1:D3}.{ext}");
                    RenderPageToFile(i, dpi, outPath, fmt);
                }
                MessageBox.Show(this, $"Đã xuất {_pageCount} ảnh vào:\n{folderDlg.SelectedPath}", "PDF → Ảnh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Xuất ảnh thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RenderPageToFile(int pageIndex, float dpi, string outPath, ImageFormat fmt)
    {
        var sizePts = _document!.PageSizes[pageIndex];
        int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
        int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));
        using var img = _document.Render(pageIndex, w, h, dpi, dpi, _rotation, PdfRenderFlags.Annotations);
        img.Save(outPath, fmt);
    }

    // ---------------------------------------------------------------
    // Xoá trang khỏi PDF
    // ---------------------------------------------------------------
    private void DeletePagesFromDocument()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Cần mở tệp PDF có ít nhất 2 trang để xoá trang.", "Xoá trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? rangeText = PromptInput(
            "Xoá trang",
            $"Nhập số trang hoặc khoảng trang cần XOÁ (1–{_pageCount}, ví dụ: {_selectedPage} hoặc 2-4,6):",
            _selectedPage.ToString());
        if (string.IsNullOrWhiteSpace(rangeText)) return;

        List<int> toDelete;
        try
        {
            toDelete = ParsePageRanges(rangeText, _pageCount);
        }
        catch (FormatException ex)
        {
            MessageBox.Show(this, ex.Message, "Xoá trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (toDelete.Count == 0)
        {
            MessageBox.Show(this, "Khoảng trang không hợp lệ.", "Xoá trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (toDelete.Count >= _pageCount)
        {
            MessageBox.Show(this, "Không thể xoá toàn bộ các trang của tài liệu.", "Xoá trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi xoá trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_da_xoa_trang.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var deleteSet = new HashSet<int>(toDelete);
            using var input = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var output = new SharpPdfDocument();
            for (int i = 0; i < input.PageCount; i++)
            {
                if (!deleteSet.Contains(i + 1)) output.AddPage(input.Pages[i]);
            }
            output.Save(saveDlg.FileName);

            MessageBox.Show(this, $"Đã xoá {deleteSet.Count} trang và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Xoá trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Xoá trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // Đánh số trang PDF
    // ---------------------------------------------------------------
    private void AddPageNumbersToDocument()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi đánh số trang.", "Đánh số trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Đánh số trang PDF",
            Width = 340,
            Height = 225,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(14),
        };

        var posCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290, Margin = new Padding(0, 4, 0, 10) };
        posCombo.Items.AddRange(new object[] { "Dưới giữa", "Dưới phải", "Dưới trái" });
        posCombo.SelectedIndex = 0;

        var fmtCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290, Margin = new Padding(0, 4, 0, 14) };
        fmtCombo.Items.AddRange(new object[] { "Chỉ số trang (1, 2, 3...)", "Số / Tổng (1 / N)", "Chữ Việt (Trang 1 / N)" });
        fmtCombo.SelectedIndex = 1;

        layout.Controls.Add(new Label { Text = "Vị trí đánh số:", AutoSize = true });
        layout.Controls.Add(posCombo);
        layout.Controls.Add(new Label { Text = "Kiểu hiển thị:", AutoSize = true });
        layout.Controls.Add(fmtCombo);

        var btns = new FlowLayoutPanel { Width = 290, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80 };
        var okBtn = new Button { Text = "Áp dụng...", DialogResult = DialogResult.OK, Width = 104 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã đánh số trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_danh_so.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            var font = new XFont("Segoe UI", 10, XFontStyleEx.Regular);
            var brush = new XSolidBrush(XColor.FromArgb(200, 60, 60, 60));
            int total = doc.PageCount;

            for (int i = 0; i < total; i++)
            {
                var page = doc.Pages[i];
                int n = i + 1;
                string label = fmtCombo.SelectedIndex switch
                {
                    0 => $"{n}",
                    2 => $"Trang {n} / {total}",
                    _ => $"{n} / {total}",
                };

                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                double y = page.Height.Point - 24;
                double x = posCombo.SelectedIndex switch
                {
                    1 => page.Width.Point - 36,
                    2 => 36,
                    _ => page.Width.Point / 2,
                };
                var align = posCombo.SelectedIndex switch
                {
                    1 => XStringFormats.BottomRight,
                    2 => XStringFormats.BottomLeft,
                    _ => XStringFormats.BottomCenter,
                };
                gfx.DrawString(label, font, brush, new XPoint(x, y), align);
            }

            doc.Save(saveDlg.FileName);
            MessageBox.Show(this, $"Đã đánh số {total} trang và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Đánh số trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Đánh số trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // Chèn chữ ký / con dấu ảnh (PNG/JPG) lên PDF
    // ---------------------------------------------------------------
    private void InsertSignatureToDocument()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chèn chữ ký.", "Chèn chữ ký", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var imgDlg = new OpenFileDialog
        {
            Filter = "Ảnh chữ ký / con dấu (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            Title = "Chọn ảnh chữ ký hoặc con dấu",
        };
        if (imgDlg.ShowDialog(this) != DialogResult.OK) return;

        using var dlg = new Form
        {
            Text = "Tuỳ chọn chèn chữ ký",
            Width = 340,
            Height = 265,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(14),
        };

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290, Margin = new Padding(0, 4, 0, 8) };
        scopeCombo.Items.Add($"Chỉ trang hiện tại (Trang {_selectedPage})");
        scopeCombo.Items.Add($"Tất cả {_pageCount} trang");
        scopeCombo.SelectedIndex = 0;

        var cornerCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290, Margin = new Padding(0, 4, 0, 8) };
        cornerCombo.Items.AddRange(new object[] { "Góc dưới phải", "Góc dưới trái", "Góc dưới giữa", "Giữa trang" });
        cornerCombo.SelectedIndex = 0;

        var widthUpDown = new NumericUpDown { Minimum = 10, Maximum = 50, Value = 22, Width = 100, Margin = new Padding(0, 4, 0, 12) };

        layout.Controls.Add(new Label { Text = "Áp dụng cho:", AutoSize = true });
        layout.Controls.Add(scopeCombo);
        layout.Controls.Add(new Label { Text = "Vị trí đặt:", AutoSize = true });
        layout.Controls.Add(cornerCombo);
        layout.Controls.Add(new Label { Text = "Kích thước (% chiều rộng trang):", AutoSize = true });
        layout.Controls.Add(widthUpDown);

        var btns = new FlowLayoutPanel { Width = 290, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80 };
        var okBtn = new Button { Text = "Chèn & Lưu...", DialogResult = DialogResult.OK, Width = 112 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã chèn chữ ký",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_da_ky.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            bool allPages = scopeCombo.SelectedIndex == 1;
            double widthRatio = (double)widthUpDown.Value / 100.0;

            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            using var xImg = XImage.FromFile(imgDlg.FileName);
            double aspect = xImg.PixelHeight / (double)Math.Max(1, xImg.PixelWidth);

            int start = allPages ? 0 : _selectedPage - 1;
            int end = allPages ? doc.PageCount - 1 : _selectedPage - 1;

            for (int i = start; i <= end; i++)
            {
                var page = doc.Pages[i];
                double pw = page.Width.Point;
                double ph = page.Height.Point;
                double drawW = pw * widthRatio;
                double drawH = drawW * aspect;
                const double margin = 36;

                double x = cornerCombo.SelectedIndex switch
                {
                    1 => margin,
                    2 or 3 => (pw - drawW) / 2,
                    _ => pw - drawW - margin,
                };
                double y = cornerCombo.SelectedIndex == 3
                    ? (ph - drawH) / 2
                    : ph - drawH - margin;

                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                gfx.DrawImage(xImg, x, y, drawW, drawH);
            }

            doc.Save(saveDlg.FileName);
            MessageBox.Show(this, $"Đã chèn ảnh chữ ký và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Chèn chữ ký", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Chèn chữ ký thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // Nhớ các tab đang mở giữa các lần chạy (session.json)
    // ---------------------------------------------------------------
    private sealed class SessionData
    {
        public List<string> Files { get; set; } = new();
        public int ActiveIndex { get; set; }
    }

    private void SaveSessionTabs()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SessionPath)!);
            var data = new SessionData
            {
                Files = _tabs.Select(t => t.FilePath).Where(File.Exists).ToList(),
                ActiveIndex = _activeTabIndex,
            };
            File.WriteAllText(SessionPath, System.Text.Json.JsonSerializer.Serialize(data));
        }
        catch
        {
            // Best effort.
        }
    }

    private void RestoreSessionTabs()
    {
        try
        {
            if (!File.Exists(SessionPath)) return;
            var data = System.Text.Json.JsonSerializer.Deserialize<SessionData>(File.ReadAllText(SessionPath));
            if (data == null || data.Files.Count == 0) return;

            foreach (var path in data.Files)
            {
                if (File.Exists(path)) LoadDocument(path);
            }
            if (data.ActiveIndex >= 0 && data.ActiveIndex < _tabs.Count)
            {
                ActivateTab(data.ActiveIndex);
            }
        }
        catch
        {
            // Bỏ qua nếu session.json bị hỏng.
        }
    }
}
