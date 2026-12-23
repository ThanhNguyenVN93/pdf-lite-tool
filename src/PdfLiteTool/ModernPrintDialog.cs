using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Text.Json;
using Guna.UI2.WinForms;
using PdfiumViewer;
using PdfSharp;
using PdfSharp.Drawing;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;

namespace PdfLiteTool;

/// <summary>
/// Hộp thoại in PDF hiện đại: xem trước sắc nét (render PDFium DPI cao),
/// hỗ trợ N-up (2/4/6 trang/tờ), In đóng quyển (Booklet), Cấu hình In (Print Profiles)
/// và xuất trực tiếp ra tệp PDF N-up / Booklet.
/// </summary>
internal sealed class ModernPrintDialog : Form
{
    private sealed class PrintProfile
    {
        public string Name { get; set; } = "";
        public string? PrinterName { get; set; }
        public int DuplexIndex { get; set; }
        public int OrientationIndex { get; set; }
        public string? PaperName { get; set; }
        public int ScaleIndex { get; set; }
        public int ColorIndex { get; set; }
        public int NupIndex { get; set; }
        public int NupOrderIndex { get; set; }
        public bool NupDrawBorder { get; set; }
        public bool IsBooklet { get; set; }
        public bool IsBuiltIn { get; set; }
    }

    private sealed record PrintSheet(
        int[] Pages,
        int Cols,
        int Rows,
        bool DrawBorders,
        bool IsBooklet,
        string Description,
        bool IsPoster = false,
        int PosterCol = 0,
        int PosterRow = 0,
        bool DrawCropMarks = false);

    private static readonly string ProfilesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PdfLiteTool",
        "print_profiles.json");

    private readonly PdfDocument _document;
    private readonly PdfRotation _viewRotation;
    private readonly int _totalPages;
    private readonly int _currentPage;
    private readonly string? _filePath;
    private readonly string _documentName;

    private readonly PrinterSettings _printerSettings = new();
    private readonly List<PaperSize> _paperSizes = new();
    private readonly List<PrintProfile> _profiles = new();
    private readonly ToolTip _toolTip = new()
    {
        InitialDelay = 350,
        ReshowDelay = 150,
        AutoPopDelay = 7000,
    };

    private ComboBox _profileCombo = null!;
    private Guna2Button _saveProfileBtn = null!;
    private Guna2Button _deleteProfileBtn = null!;

    private ComboBox _printerCombo = null!;
    private Guna2Button _printerPropsBtn = null!;
    private ComboBox _rangeModeCombo = null!;
    private TextBox _customRangeBox = null!;
    private ComboBox _parityCombo = null!;
    private CheckBox _reverseOrderCheck = null!;
    private NumericUpDown _copiesNumeric = null!;
    private CheckBox _collateCheck = null!;
    private ComboBox _duplexCombo = null!;
    private Label _duplexHintLabel = null!;
    private ComboBox _orientationCombo = null!;
    private ComboBox _paperSizeCombo = null!;
    private ComboBox _scaleCombo = null!;
    private ComboBox _colorCombo = null!;

    private ComboBox _nupCombo = null!;
    private Panel _nupCustomRow = null!;
    private NumericUpDown _nupColsNum = null!;
    private NumericUpDown _nupRowsNum = null!;
    private ComboBox _nupOrderCombo = null!;
    private CheckBox _nupBorderCheck = null!;
    private CheckBox _cropMarksCheck = null!;
    private CheckBox _safeZonePreviewCheck = null!;
    private CheckBox _bookletCheck = null!;
    private Label _layoutHintLabel = null!;

    private Guna2Button _printBtn = null!;
    private Guna2Button _exportPdfBtn = null!;
    private Guna2Button _prevPreviewBtn = null!;
    private Guna2Button _nextPreviewBtn = null!;
    private Label _previewPageLabel = null!;
    private Label _previewSummaryLabel = null!;
    private Panel _previewHost = null!;
    private Guna2Panel _paperFrame = null!;
    private PictureBox _previewPicture = null!;

    private List<int> _resolvedPages = new();
    private List<PrintSheet> _printSheets = new();
    private int _previewListIndex;
    private bool _suppressUpdates;

    public string? ExportedPdfPath { get; private set; }

    public ModernPrintDialog(
        PdfDocument document,
        int totalPages,
        int currentPage,
        PdfRotation viewRotation,
        string? filePath)
    {
        _document = document;
        _totalPages = Math.Max(1, totalPages);
        _currentPage = Math.Clamp(currentPage, 1, _totalPages);
        _viewRotation = viewRotation;
        _filePath = filePath;
        _documentName = string.IsNullOrWhiteSpace(filePath)
            ? "TaiLieu.pdf"
            : Path.GetFileName(filePath);

        Text = $"In tài liệu — {_documentName}";
        Size = new Size(1120, 780);
        MinimumSize = new Size(920, 620);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = UiTheme.Surface;
        ForeColor = UiTheme.TextPrimary;
        Font = new Font("Segoe UI", 9f);

        BuildLayout();
        LoadPrinters();
        LoadProfiles();
        UpdateResolvedPagesAndPreview();
    }

    private void BuildLayout()
    {
        // Cột trái: bảng tùy chọn in
        var sidebar = new Panel
        {
            Dock = DockStyle.Left,
            Width = 364,
            BackColor = UiTheme.Surface,
            Padding = new Padding(16, 14, 16, 12),
        };
        var sidebarBorder = new Panel
        {
            Dock = DockStyle.Right,
            Width = 1,
            BackColor = UiTheme.Border,
        };
        sidebar.Controls.Add(sidebarBorder);

        var bottomBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 54,
            BackColor = UiTheme.Surface,
            Padding = new Padding(0, 10, 0, 0),
        };
        var bottomTopBorder = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = UiTheme.Border };
        bottomBar.Controls.Add(bottomTopBorder);

        _printBtn = UiTheme.CreatePrimaryButton("In ngay", 146, 36, UiIcons.IconKind.Print);
        _printBtn.Dock = DockStyle.Left;
        _printBtn.Click += (_, _) => ExecutePrint();

        _exportPdfBtn = UiTheme.CreateSecondaryButton("Xuất PDF", 96, 36);
        _exportPdfBtn.Location = new Point(154, 11);
        _exportPdfBtn.Enabled = !string.IsNullOrWhiteSpace(_filePath) && File.Exists(_filePath);
        _exportPdfBtn.Click += (_, _) => ExportLayoutToPdf();

        var cancelBtn = UiTheme.CreateSecondaryButton("Hủy", 76, 36);
        cancelBtn.Dock = DockStyle.Right;
        cancelBtn.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        bottomBar.Controls.Add(_printBtn);
        bottomBar.Controls.Add(_exportPdfBtn);
        bottomBar.Controls.Add(cancelBtn);
        sidebar.Controls.Add(bottomBar);

        var scrollOptions = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = UiTheme.Surface,
        };
        sidebar.Controls.Add(scrollOptions);
        scrollOptions.BringToFront();

        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = UiTheme.Surface,
            Padding = new Padding(0, 0, 6, 8),
        };
        scrollOptions.Controls.Add(stack);

        var titleLbl = new Label
        {
            Text = "Thiết lập in",
            AutoSize = true,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            Margin = new Padding(0, 0, 0, 2),
        };
        var subLbl = new Label
        {
            Text = $"{_documentName}  •  {_totalPages} trang",
            AutoSize = false,
            Width = 316,
            Height = 20,
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 10),
        };
        stack.Controls.Add(titleLbl);
        stack.Controls.Add(subLbl);

        // 0. Cấu hình in (Print Profiles)
        stack.Controls.Add(MakeSectionLabel("Cấu hình in nhanh (Preset)"));
        var profileRow = new Panel { Width = 316, Height = 30, Margin = new Padding(0, 0, 0, 10) };
        _profileCombo = MakeComboBox(212);
        _profileCombo.Location = new Point(0, 2);
        _profileCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressUpdates) return;
            OnProfileSelected();
        };
        _saveProfileBtn = UiTheme.CreateSecondaryButton("Lưu", 48, 28);
        _saveProfileBtn.Location = new Point(218, 1);
        _saveProfileBtn.Font = new Font("Segoe UI", 8.25f);
        _saveProfileBtn.Click += (_, _) => SaveCurrentAsProfile();

        _deleteProfileBtn = UiTheme.CreateSecondaryButton("Xoá", 46, 28);
        _deleteProfileBtn.Location = new Point(270, 1);
        _deleteProfileBtn.Font = new Font("Segoe UI", 8.25f);
        _deleteProfileBtn.Enabled = false;
        _deleteProfileBtn.Click += (_, _) => DeleteSelectedProfile();

        profileRow.Controls.Add(_profileCombo);
        profileRow.Controls.Add(_saveProfileBtn);
        profileRow.Controls.Add(_deleteProfileBtn);
        stack.Controls.Add(profileRow);

        // 1. Máy in
        stack.Controls.Add(MakeSectionLabel("Máy in"));
        var printerRow = new Panel { Width = 316, Height = 30, Margin = new Padding(0, 0, 0, 10) };
        _printerCombo = MakeComboBox(220);
        _printerCombo.Location = new Point(0, 2);
        _printerCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressUpdates) return;
            OnPrinterChanged();
        };
        _printerPropsBtn = UiTheme.CreateSecondaryButton("Thuộc tính", 88, 28);
        _printerPropsBtn.Location = new Point(228, 1);
        _printerPropsBtn.Font = new Font("Segoe UI", 8.25f);
        _printerPropsBtn.Click += (_, _) => OpenNativePrinterProperties();
        printerRow.Controls.Add(_printerCombo);
        printerRow.Controls.Add(_printerPropsBtn);
        stack.Controls.Add(printerRow);

        // 2. Phạm vi trang
        stack.Controls.Add(MakeSectionLabel("Phạm vi trang"));
        _rangeModeCombo = MakeComboBox(316);
        _rangeModeCombo.Items.AddRange(new object[]
        {
            $"Tất cả trang (1–{_totalPages})",
            $"Trang hiện tại (Trang {_currentPage})",
            "Tùy chọn (vd: 1-3, 5)",
        });
        _rangeModeCombo.SelectedIndex = 0;
        _rangeModeCombo.Margin = new Padding(0, 0, 0, 6);
        _rangeModeCombo.SelectedIndexChanged += (_, _) =>
        {
            _customRangeBox.Visible = _rangeModeCombo.SelectedIndex == 2;
            if (_customRangeBox.Visible) _customRangeBox.Focus();
            UpdateResolvedPagesAndPreview();
        };
        stack.Controls.Add(_rangeModeCombo);

        _customRangeBox = new TextBox
        {
            Width = 316,
            Height = 26,
            Visible = false,
            PlaceholderText = $"Nhập số trang (vd: 1-3, 5, {_totalPages})",
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 6),
        };
        _customRangeBox.TextChanged += (_, _) => UpdateResolvedPagesAndPreview();
        stack.Controls.Add(_customRangeBox);

        _parityCombo = MakeComboBox(316);
        _parityCombo.Items.AddRange(new object[]
        {
            "In cả trang chẵn & lẻ",
            "Chỉ in trang lẻ (1, 3, 5...)",
            "Chỉ in trang chẵn (2, 4, 6...)",
        });
        _parityCombo.SelectedIndex = 0;
        _parityCombo.Margin = new Padding(0, 0, 0, 4);
        _parityCombo.SelectedIndexChanged += (_, _) => UpdateResolvedPagesAndPreview();
        stack.Controls.Add(_parityCombo);

        _reverseOrderCheck = new CheckBox
        {
            Text = "In ngược thứ tự (từ cuối lên đầu)",
            AutoSize = true,
            Checked = false,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 0, 0, 10),
        };
        _reverseOrderCheck.CheckedChanged += (_, _) =>
        {
            if (!_suppressUpdates) UpdateResolvedPagesAndPreview();
        };
        stack.Controls.Add(_reverseOrderCheck);

        // 3. Số bản & Đóng bộ
        stack.Controls.Add(MakeSectionLabel("Số bản & In 2 mặt"));
        var copiesRow = new Panel { Width = 316, Height = 30, Margin = new Padding(0, 0, 0, 6) };
        var copiesLbl = new Label
        {
            Text = "Số bản:",
            AutoSize = false,
            Width = 64,
            Height = 26,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiTheme.TextSecondary,
            Location = new Point(0, 2),
        };
        _copiesNumeric = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 999,
            Value = 1,
            Width = 72,
            Location = new Point(66, 3),
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = UiTheme.TextPrimary,
        };
        _copiesNumeric.ValueChanged += (_, _) =>
        {
            _collateCheck.Enabled = _copiesNumeric.Value > 1;
        };
        _collateCheck = new CheckBox
        {
            Text = "Đóng bộ (1-2-3, 1-2-3)",
            AutoSize = true,
            Checked = true,
            Enabled = false,
            ForeColor = UiTheme.TextSecondary,
            Location = new Point(150, 5),
        };
        copiesRow.Controls.Add(copiesLbl);
        copiesRow.Controls.Add(_copiesNumeric);
        copiesRow.Controls.Add(_collateCheck);
        stack.Controls.Add(copiesRow);

        _duplexCombo = MakeComboBox(316);
        _duplexCombo.Items.AddRange(new object[]
        {
            "In 1 mặt (Simplex)",
            "In 2 mặt — Lật cạnh dài",
            "In 2 mặt — Lật cạnh ngắn",
            "In 2 mặt thủ công (Hướng dẫn lật giấy)",
        });
        _duplexCombo.SelectedIndex = 0;
        _duplexCombo.Margin = new Padding(0, 0, 0, 2);
        stack.Controls.Add(_duplexCombo);

        _duplexHintLabel = new Label
        {
            Text = "",
            AutoSize = false,
            Width = 316,
            Height = 16,
            Font = new Font("Segoe UI", 7.75f),
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 8),
        };
        stack.Controls.Add(_duplexHintLabel);

        // 4. Nhiều trang / tờ (N-up) & In đóng quyển (Booklet)
        stack.Controls.Add(MakeSectionLabel("Gộp trang (N-up) & Đóng quyển"));
        stack.Controls.Add(MakeRow("Số trang / tờ", _nupCombo = MakeComboBox(206)));
        _nupCombo.Items.AddRange(new object[]
        {
            "1 trang / tờ (Mặc định)",
            "2 trang / tờ (2-in-1)",
            "4 trang / tờ (4-in-1)",
            "6 trang / tờ (6-in-1)",
            "Poster 2×2 (Ghép 4 tờ)",
            "Poster 3×3 (Ghép 9 tờ)",
            "Tuỳ chỉnh lưới M × N...",
        });
        _nupCombo.SelectedIndex = 0;
        _nupCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressUpdates) return;
            UpdateNupControlsState();
            RebuildPrintSheetsAndPreview();
        };

        _nupCustomRow = new Panel { Width = 316, Height = 30, Visible = false, Margin = new Padding(0, 0, 0, 4) };
        var cLbl = new Label { Text = "Cột:", Left = 110, Top = 6, Width = 32, ForeColor = UiTheme.TextSecondary };
        _nupColsNum = new NumericUpDown { Left = 144, Top = 3, Width = 54, Minimum = 1, Maximum = 6, Value = 3 };
        var rLbl = new Label { Text = "Dòng:", Left = 208, Top = 6, Width = 40, ForeColor = UiTheme.TextSecondary };
        _nupRowsNum = new NumericUpDown { Left = 250, Top = 3, Width = 54, Minimum = 1, Maximum = 6, Value = 3 };
        _nupColsNum.ValueChanged += (_, _) => { if (!_suppressUpdates) RebuildPrintSheetsAndPreview(); };
        _nupRowsNum.ValueChanged += (_, _) => { if (!_suppressUpdates) RebuildPrintSheetsAndPreview(); };
        _nupCustomRow.Controls.AddRange(new Control[] { cLbl, _nupColsNum, rLbl, _nupRowsNum });
        stack.Controls.Add(_nupCustomRow);

        stack.Controls.Add(MakeRow("Thứ tự dàn", _nupOrderCombo = MakeComboBox(206)));
        _nupOrderCombo.Items.AddRange(new object[]
        {
            "Ngang trước (Trái → Phải)",
            "Dọc trước (Trên → Dưới)",
        });
        _nupOrderCombo.SelectedIndex = 0;
        _nupOrderCombo.Enabled = false;
        _nupOrderCombo.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressUpdates) RebuildPrintSheetsAndPreview();
        };

        _nupBorderCheck = new CheckBox
        {
            Text = "Vẽ đường viền ngăn cách / gáy gấp",
            AutoSize = true,
            Checked = false,
            Enabled = false,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 0, 0, 2),
        };
        _nupBorderCheck.CheckedChanged += (_, _) =>
        {
            if (!_suppressUpdates) RebuildPrintSheetsAndPreview();
        };
        stack.Controls.Add(_nupBorderCheck);

        _cropMarksCheck = new CheckBox
        {
            Text = "Vẽ dấu cắt xén 4 góc (Crop Marks)",
            AutoSize = true,
            Checked = false,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 0, 0, 4),
        };
        _cropMarksCheck.CheckedChanged += (_, _) =>
        {
            if (!_suppressUpdates) RebuildPrintSheetsAndPreview();
        };
        stack.Controls.Add(_cropMarksCheck);

        _safeZonePreviewCheck = new CheckBox
        {
            Text = "Hiện khung vùng an toàn 5 mm (chỉ xem trước)",
            AutoSize = true,
            Checked = false,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 0, 0, 4),
        };
        _safeZonePreviewCheck.CheckedChanged += (_, _) =>
        {
            if (!_suppressUpdates) RenderPreviewPage();
        };
        stack.Controls.Add(_safeZonePreviewCheck);

        _bookletCheck = new CheckBox
        {
            Text = "In đóng quyển (Booklet — gấp đôi A4 → A5)",
            AutoSize = true,
            Checked = false,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 0, 0, 2),
        };
        _bookletCheck.CheckedChanged += (_, _) =>
        {
            if (_suppressUpdates) return;
            if (_bookletCheck.Checked && _printerSettings.CanDuplex && _duplexCombo.SelectedIndex == 0)
            {
                // Booklet thường in 2 mặt lật cạnh ngắn
                _duplexCombo.SelectedIndex = 2;
            }
            UpdateNupControlsState();
            RebuildPrintSheetsAndPreview();
        };
        stack.Controls.Add(_bookletCheck);

        _layoutHintLabel = new Label
        {
            Text = "",
            AutoSize = false,
            Width = 316,
            Height = 16,
            Font = new Font("Segoe UI", 7.75f),
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 8),
        };
        stack.Controls.Add(_layoutHintLabel);

        // 5. Bố cục & Khổ giấy
        stack.Controls.Add(MakeSectionLabel("Bố cục & Khổ giấy"));
        stack.Controls.Add(MakeRow("Hướng giấy", _orientationCombo = MakeComboBox(206)));
        _orientationCombo.Items.AddRange(new object[] { "Tự động theo trang", "Dọc (Portrait)", "Ngang (Landscape)" });
        _orientationCombo.SelectedIndex = 0;
        _orientationCombo.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressUpdates) RebuildPrintSheetsAndPreview();
        };

        stack.Controls.Add(MakeRow("Khổ giấy", _paperSizeCombo = MakeComboBox(206)));
        _paperSizeCombo.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressUpdates) RenderPreviewPage();
        };

        stack.Controls.Add(MakeRow("Tỉ lệ in", _scaleCombo = MakeComboBox(206)));
        _scaleCombo.Items.AddRange(new object[] { "Vừa trang in", "Kích thước thật (Cắt lề)" });
        _scaleCombo.SelectedIndex = 0;
        _scaleCombo.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressUpdates) RenderPreviewPage();
        };

        stack.Controls.Add(MakeRow("Màu sắc", _colorCombo = MakeComboBox(206)));
        _colorCombo.Items.AddRange(new object[]
        {
            "Màu (Color)",
            "Đen trắng (Grayscale)",
            "Tiết kiệm mực (Toner Saver)",
            "Tăng đậm nét chữ (Contrast Boost)",
        });
        _colorCombo.SelectedIndex = 0;
        _colorCombo.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressUpdates) RenderPreviewPage();
        };

        // Khu vực phải: Thanh điều hướng preview + khung giấy xem trước sắc nét
        var rightArea = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.CanvasBg,
        };

        var previewToolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 44,
            BackColor = UiTheme.TabStripBg,
            Padding = new Padding(14, 6, 14, 6),
        };
        var previewToolbarBorder = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = UiTheme.Border };
        previewToolbar.Controls.Add(previewToolbarBorder);

        _prevPreviewBtn = UiTheme.CreateSecondaryButton("◀", 34, 30);
        _prevPreviewBtn.Location = new Point(14, 7);
        _prevPreviewBtn.Click += (_, _) => StepPreviewPage(-1);

        _previewPageLabel = new Label
        {
            Text = "Trang 1 / 1",
            AutoSize = false,
            Width = 190,
            Height = 30,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            Location = new Point(52, 7),
        };

        _nextPreviewBtn = UiTheme.CreateSecondaryButton("▶", 34, 30);
        _nextPreviewBtn.Location = new Point(246, 7);
        _nextPreviewBtn.Click += (_, _) => StepPreviewPage(1);

        _previewSummaryLabel = new Label
        {
            Text = "",
            AutoSize = false,
            Dock = DockStyle.Right,
            Width = 360,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = UiTheme.TextMuted,
        };

        previewToolbar.Controls.Add(_prevPreviewBtn);
        previewToolbar.Controls.Add(_previewPageLabel);
        previewToolbar.Controls.Add(_nextPreviewBtn);
        previewToolbar.Controls.Add(_previewSummaryLabel);
        rightArea.Controls.Add(previewToolbar);

        _previewHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.CanvasBg,
        };
        _previewHost.Resize += (_, _) => LayoutPreviewPaper();
        _previewHost.MouseWheel += PreviewHost_MouseWheel;

        _paperFrame = new Guna2Panel
        {
            FillColor = Color.White,
            BackColor = Color.White,
            BorderThickness = 0,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 12 },
        };
        _previewPicture = new PictureBox
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            SizeMode = PictureBoxSizeMode.Zoom,
        };
        _previewPicture.MouseWheel += PreviewHost_MouseWheel;
        _paperFrame.Controls.Add(_previewPicture);
        _previewHost.Controls.Add(_paperFrame);

        rightArea.Controls.Add(_previewHost);
        _previewHost.BringToFront();

        Controls.Add(rightArea);
        Controls.Add(sidebar);
        AttachPrintTooltips();
    }

    private void AttachPrintTooltips()
    {
        _toolTip.SetToolTip(_profileCombo, "Chọn nhanh bộ cấu hình in đã lưu sẵn (khổ giấy, 2 mặt, màu, N-up, Booklet).");
        _toolTip.SetToolTip(_saveProfileBtn, "Lưu toàn bộ thiết lập hiện tại thành một cấu hình in nhanh.");
        _toolTip.SetToolTip(_deleteProfileBtn, "Xoá cấu hình in tùy chỉnh đang chọn.");
        _toolTip.SetToolTip(_printerCombo, "Chọn máy in vật lý hoặc máy in PDF ảo.");
        _toolTip.SetToolTip(_printerPropsBtn, "Mở hộp thoại thuộc tính gốc của driver máy in.");
        _toolTip.SetToolTip(_rangeModeCombo, "Chọn phạm vi trang cần in: tất cả, trang hiện tại hoặc nhập tùy chọn.");
        _toolTip.SetToolTip(_parityCombo, "Lọc chỉ in trang lẻ hoặc trang chẵn (hữu ích khi in 2 mặt thủ công).");
        _toolTip.SetToolTip(_reverseOrderCheck, "In từ trang cuối về trang đầu — giúp xấp giấy ra từ máy in ngửa mặt tự đúng thứ tự.");
        _toolTip.SetToolTip(_duplexCombo, "Chọn in 1 mặt, in 2 mặt tự động, hoặc 'In 2 mặt thủ công' có hướng dẫn lật giấy.");
        _toolTip.SetToolTip(_nupCombo, "Gộp 2/4/6/M×N trang lên 1 tờ, hoặc phóng đại Poster ghép nhiều tờ 2×2 / 3×3.");
        _toolTip.SetToolTip(_nupOrderCombo, "Thứ tự sắp xếp các trang con trên cùng 1 tờ (Ngang trước hoặc Dọc trước).");
        _toolTip.SetToolTip(_nupBorderCheck, "Vẽ khung viền ngăn cách giữa các ô N-up hoặc đường gấp ở giữa khi in Booklet.");
        _toolTip.SetToolTip(_cropMarksCheck, "Vẽ dấu cắt chữ thập ở 4 góc giấy (hỗ trợ cắt xén sau khi in).");
        _toolTip.SetToolTip(_safeZonePreviewCheck, "Hiện khung nét đứt 5 mm cách mép giấy trên bản xem trước để kiểm tra chữ sát mép (không in ra giấy).");
        _toolTip.SetToolTip(_bookletCheck, "Tự động sắp xếp thứ tự trang đóng quyển (8 | 1, 2 | 7...) để in 2 mặt rồi gấp đôi.");
        _toolTip.SetToolTip(_orientationCombo, "Tự động xoay theo từng trang hoặc ép toàn bộ Dọc / Ngang.");
        _toolTip.SetToolTip(_scaleCombo, "Vừa trang in (co giãn gọn trong lề) hoặc Kích thước thật 100%.");
        _toolTip.SetToolTip(_colorCombo, "Chọn In màu, Đen trắng, Tiết kiệm mực (làm nhạt 35%) hoặc Tăng đậm nét chữ mờ.");
        _toolTip.SetToolTip(_exportPdfBtn, "Xuất bố cục hiện tại (N-up / Booklet / Poster / Crop Marks) thành tệp PDF mới.");
    }

    private void UpdateNupControlsState()
    {
        bool booklet = _bookletCheck.Checked;
        _nupCombo.Enabled = !booklet;
        bool isPoster = !booklet && (_nupCombo.SelectedIndex == 4 || _nupCombo.SelectedIndex == 5);
        bool isCustomGrid = !booklet && _nupCombo.SelectedIndex == 6;
        _nupCustomRow.Visible = isCustomGrid;
        bool multi = booklet || _nupCombo.SelectedIndex > 0;
        _nupOrderCombo.Enabled = !booklet && (_nupCombo.SelectedIndex is >= 1 and <= 3 || isCustomGrid);
        _nupBorderCheck.Enabled = multi || isPoster;
    }

    private void PreviewHost_MouseWheel(object? sender, MouseEventArgs e)
    {
        if (e.Delta < 0) StepPreviewPage(1);
        else if (e.Delta > 0) StepPreviewPage(-1);
    }

    private void StepPreviewPage(int delta)
    {
        if (_printSheets.Count == 0) return;
        int next = Math.Clamp(_previewListIndex + delta, 0, _printSheets.Count - 1);
        if (next == _previewListIndex) return;
        _previewListIndex = next;
        RenderPreviewPage();
    }

    private static Label MakeSectionLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font("Segoe UI", 9f, FontStyle.Bold),
        ForeColor = UiTheme.TextPrimary,
        Margin = new Padding(0, 2, 0, 5),
    };

    private static ComboBox MakeComboBox(int width) => new()
    {
        Width = width,
        DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = UiTheme.SurfaceAlt,
        ForeColor = UiTheme.TextPrimary,
        FlatStyle = FlatStyle.Flat,
    };

    private static Panel MakeRow(string labelText, Control control)
    {
        var row = new Panel { Width = 316, Height = 30, Margin = new Padding(0, 0, 0, 6) };
        var lbl = new Label
        {
            Text = labelText,
            AutoSize = false,
            Width = 104,
            Height = 26,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiTheme.TextSecondary,
            Location = new Point(0, 2),
        };
        control.Location = new Point(110, 2);
        row.Controls.Add(lbl);
        row.Controls.Add(control);
        return row;
    }

    // ---------------------------------------------------------------
    // Print Profiles (Presets)
    // ---------------------------------------------------------------
    private void LoadProfiles()
    {
        _profiles.Clear();
        _profiles.Add(new PrintProfile
        {
            Name = "(Tuỳ chỉnh hiện tại)",
            IsBuiltIn = true,
        });
        _profiles.Add(new PrintProfile
        {
            Name = "A4 - 2 mặt - Đen trắng",
            PaperName = "A4",
            DuplexIndex = 1,
            ColorIndex = 1,
            OrientationIndex = 0,
            ScaleIndex = 0,
            NupIndex = 0,
            IsBuiltIn = true,
        });
        _profiles.Add(new PrintProfile
        {
            Name = "A4 - 1 mặt - Ngang - Màu",
            PaperName = "A4",
            DuplexIndex = 0,
            ColorIndex = 0,
            OrientationIndex = 2,
            ScaleIndex = 0,
            NupIndex = 0,
            IsBuiltIn = true,
        });
        _profiles.Add(new PrintProfile
        {
            Name = "A4 - 2 trang/tờ - Đen trắng",
            PaperName = "A4",
            DuplexIndex = 0,
            ColorIndex = 1,
            OrientationIndex = 2,
            ScaleIndex = 0,
            NupIndex = 1,
            NupOrderIndex = 0,
            NupDrawBorder = true,
            IsBuiltIn = true,
        });
        _profiles.Add(new PrintProfile
        {
            Name = "Đóng quyển A4 → A5 (Booklet)",
            PaperName = "A4",
            DuplexIndex = 2,
            ColorIndex = 0,
            OrientationIndex = 2,
            ScaleIndex = 0,
            IsBooklet = true,
            NupDrawBorder = true,
            IsBuiltIn = true,
        });

        try
        {
            if (File.Exists(ProfilesPath))
            {
                var json = File.ReadAllText(ProfilesPath);
                var custom = JsonSerializer.Deserialize<List<PrintProfile>>(json);
                if (custom != null)
                {
                    foreach (var p in custom)
                    {
                        if (!string.IsNullOrWhiteSpace(p.Name))
                        {
                            p.IsBuiltIn = false;
                            _profiles.Add(p);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("PrintProfiles", $"Không đọc được cấu hình in: {ex.Message}");
        }

        RefreshProfileCombo(0);
    }

    private void RefreshProfileCombo(int selectIndex)
    {
        _suppressUpdates = true;
        try
        {
            _profileCombo.Items.Clear();
            foreach (var p in _profiles)
            {
                _profileCombo.Items.Add(p.IsBuiltIn ? p.Name : $"★ {p.Name}");
            }
            if (_profileCombo.Items.Count > 0)
            {
                _profileCombo.SelectedIndex = Math.Clamp(selectIndex, 0, _profileCombo.Items.Count - 1);
            }
            UpdateProfileButtons();
        }
        finally
        {
            _suppressUpdates = false;
        }
    }

    private void UpdateProfileButtons()
    {
        int idx = _profileCombo.SelectedIndex;
        _deleteProfileBtn.Enabled = idx >= 0 && idx < _profiles.Count && !_profiles[idx].IsBuiltIn;
    }

    private void OnProfileSelected()
    {
        UpdateProfileButtons();
        int idx = _profileCombo.SelectedIndex;
        if (idx <= 0 || idx >= _profiles.Count) return;

        var p = _profiles[idx];
        _suppressUpdates = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(p.PrinterName))
            {
                for (int i = 0; i < _printerCombo.Items.Count; i++)
                {
                    if (string.Equals(_printerCombo.Items[i]?.ToString(), p.PrinterName, StringComparison.OrdinalIgnoreCase))
                    {
                        _printerCombo.SelectedIndex = i;
                        _printerSettings.PrinterName = p.PrinterName;
                        SyncControlsFromPrinterSettings();
                        break;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(p.PaperName))
            {
                for (int i = 0; i < _paperSizes.Count; i++)
                {
                    if (_paperSizes[i].PaperName.Contains(p.PaperName, StringComparison.OrdinalIgnoreCase))
                    {
                        _paperSizeCombo.SelectedIndex = i;
                        break;
                    }
                }
            }

            if (_duplexCombo.Enabled)
            {
                _duplexCombo.SelectedIndex = Math.Clamp(p.DuplexIndex, 0, _duplexCombo.Items.Count - 1);
            }
            _orientationCombo.SelectedIndex = Math.Clamp(p.OrientationIndex, 0, _orientationCombo.Items.Count - 1);
            _scaleCombo.SelectedIndex = Math.Clamp(p.ScaleIndex, 0, _scaleCombo.Items.Count - 1);
            _colorCombo.SelectedIndex = Math.Clamp(p.ColorIndex, 0, _colorCombo.Items.Count - 1);
            _bookletCheck.Checked = p.IsBooklet;
            _nupCombo.SelectedIndex = Math.Clamp(p.NupIndex, 0, _nupCombo.Items.Count - 1);
            _nupOrderCombo.SelectedIndex = Math.Clamp(p.NupOrderIndex, 0, _nupOrderCombo.Items.Count - 1);
            _nupBorderCheck.Checked = p.NupDrawBorder;
            UpdateNupControlsState();
        }
        finally
        {
            _suppressUpdates = false;
        }

        RebuildPrintSheetsAndPreview();
    }

    private void SaveCurrentAsProfile()
    {
        using var prompt = new Form
        {
            Text = "Lưu cấu hình in",
            Width = 360,
            Height = 155,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };
        var lbl = new Label { Text = "Tên cấu hình in:", Left = 14, Top = 14, AutoSize = true };
        var box = new TextBox { Left = 14, Top = 38, Width = 316, BackColor = UiTheme.SurfaceAlt, ForeColor = UiTheme.TextPrimary };
        if (_profileCombo.SelectedIndex > 0 && !_profiles[_profileCombo.SelectedIndex].IsBuiltIn)
        {
            box.Text = _profiles[_profileCombo.SelectedIndex].Name;
        }
        var okBtn = UiTheme.CreatePrimaryButton("Lưu", 86, 30);
        okBtn.Left = 156;
        okBtn.Top = 76;
        okBtn.DialogResult = DialogResult.OK;
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 80, 30);
        cancelBtn.Left = 250;
        cancelBtn.Top = 76;
        cancelBtn.DialogResult = DialogResult.Cancel;
        prompt.Controls.AddRange(new Control[] { lbl, box, okBtn, cancelBtn });
        prompt.AcceptButton = okBtn;
        prompt.CancelButton = cancelBtn;

        if (prompt.ShowDialog(this) != DialogResult.OK) return;
        string name = box.Text.Trim();
        if (string.IsNullOrEmpty(name)) return;

        var profile = new PrintProfile
        {
            Name = name,
            PrinterName = _printerCombo.SelectedItem?.ToString(),
            DuplexIndex = _duplexCombo.SelectedIndex,
            OrientationIndex = _orientationCombo.SelectedIndex,
            PaperName = GetSelectedPaperSize().PaperName,
            ScaleIndex = _scaleCombo.SelectedIndex,
            ColorIndex = _colorCombo.SelectedIndex,
            NupIndex = _nupCombo.SelectedIndex,
            NupOrderIndex = _nupOrderCombo.SelectedIndex,
            NupDrawBorder = _nupBorderCheck.Checked,
            IsBooklet = _bookletCheck.Checked,
            IsBuiltIn = false,
        };

        int existingIdx = _profiles.FindIndex(x => !x.IsBuiltIn && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
        {
            _profiles[existingIdx] = profile;
        }
        else
        {
            _profiles.Add(profile);
            existingIdx = _profiles.Count - 1;
        }

        PersistCustomProfiles();
        RefreshProfileCombo(existingIdx);
    }

    private void DeleteSelectedProfile()
    {
        int idx = _profileCombo.SelectedIndex;
        if (idx <= 0 || idx >= _profiles.Count || _profiles[idx].IsBuiltIn) return;
        _profiles.RemoveAt(idx);
        PersistCustomProfiles();
        RefreshProfileCombo(0);
    }

    private void PersistCustomProfiles()
    {
        try
        {
            var dir = Path.GetDirectoryName(ProfilesPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var custom = _profiles.Where(p => !p.IsBuiltIn).ToList();
            File.WriteAllText(ProfilesPath, JsonSerializer.Serialize(custom, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            AppLogger.Warn("PrintProfiles", $"Không lưu được cấu hình in: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------
    // Máy in & Khổ giấy
    // ---------------------------------------------------------------
    private void LoadPrinters()
    {
        _suppressUpdates = true;
        try
        {
            _printerCombo.Items.Clear();
            string defaultName = new PrinterSettings().PrinterName;
            int defaultIdx = 0;

            foreach (string name in PrinterSettings.InstalledPrinters)
            {
                int idx = _printerCombo.Items.Add(name);
                if (string.Equals(name, defaultName, StringComparison.OrdinalIgnoreCase))
                {
                    defaultIdx = idx;
                }
            }

            if (_printerCombo.Items.Count > 0)
            {
                _printerCombo.SelectedIndex = defaultIdx;
                _printerSettings.PrinterName = _printerCombo.SelectedItem?.ToString() ?? string.Empty;
            }
            else
            {
                _printerPropsBtn.Enabled = false;
                _printBtn.Enabled = false;
            }
        }
        finally
        {
            _suppressUpdates = false;
        }

        SyncControlsFromPrinterSettings();
    }

    private void OnPrinterChanged()
    {
        if (_printerCombo.SelectedItem is not string printerName) return;
        _printerSettings.PrinterName = printerName;
        SyncControlsFromPrinterSettings();
        RenderPreviewPage();
    }

    private void SyncControlsFromPrinterSettings()
    {
        _suppressUpdates = true;
        try
        {
            _paperSizes.Clear();
            _paperSizeCombo.Items.Clear();
            int selectedPaperIdx = 0;
            PaperKind preferredKind = _printerSettings.DefaultPageSettings.PaperSize.Kind;
            int a4Idx = -1;

            foreach (PaperSize ps in _printerSettings.PaperSizes)
            {
                int idx = _paperSizes.Count;
                _paperSizes.Add(ps);
                _paperSizeCombo.Items.Add(ps.PaperName);
                if (ps.Kind == preferredKind) selectedPaperIdx = idx;
                if (a4Idx < 0 && ps.Kind == PaperKind.A4) a4Idx = idx;
            }

            if (_paperSizeCombo.Items.Count > 0)
            {
                _paperSizeCombo.SelectedIndex = selectedPaperIdx >= 0 ? selectedPaperIdx : (a4Idx >= 0 ? a4Idx : 0);
            }

            bool canDuplex = _printerSettings.CanDuplex;
            _duplexCombo.Enabled = true; // Luôn cho phép chọn In 2 mặt thủ công
            _duplexHintLabel.Text = canDuplex
                ? "Máy in hỗ trợ in 2 mặt tự động (hoặc chọn thủ công)."
                : "Máy in không có 2 mặt tự động — hãy dùng 'In 2 mặt thủ công'.";
            if (!canDuplex)
            {
                if (_duplexCombo.SelectedIndex is 1 or 2) _duplexCombo.SelectedIndex = 0;
            }
            else
            {
                _duplexCombo.SelectedIndex = _printerSettings.Duplex switch
                {
                    Duplex.Vertical => 1,
                    Duplex.Horizontal => 2,
                    _ => 0,
                };
            }

            _colorCombo.SelectedIndex = _printerSettings.DefaultPageSettings.Color ? 0 : 1;
        }
        catch
        {
            // Bỏ qua nếu driver máy in offline không trả về đầy đủ thông số
        }
        finally
        {
            _suppressUpdates = false;
        }
    }

    private void UpdateResolvedPagesAndPreview()
    {
        var basePages = new List<int>();
        switch (_rangeModeCombo.SelectedIndex)
        {
            case 0:
                for (int i = 1; i <= _totalPages; i++) basePages.Add(i);
                break;
            case 1:
                basePages.Add(_currentPage);
                break;
            default:
                basePages.AddRange(ParsePageRange(_customRangeBox.Text, _totalPages));
                break;
        }

        int parity = _parityCombo.SelectedIndex;
        _resolvedPages = parity switch
        {
            1 => basePages.Where(p => p % 2 == 1).ToList(),
            2 => basePages.Where(p => p % 2 == 0).ToList(),
            _ => basePages,
        };
        if (_reverseOrderCheck != null && _reverseOrderCheck.Checked)
        {
            _resolvedPages.Reverse();
        }

        RebuildPrintSheetsAndPreview();
    }

    private void RebuildPrintSheetsAndPreview()
    {
        _printSheets.Clear();
        if (_resolvedPages.Count > 0)
        {
            if (_bookletCheck.Checked)
            {
                var padded = new List<int>(_resolvedPages);
                while (padded.Count % 4 != 0) padded.Add(0);
                int sheetCount = padded.Count / 4;
                bool drawBorders = _nupBorderCheck.Checked;
                bool drawCrop = _cropMarksCheck.Checked;
                for (int s = 0; s < sheetCount; s++)
                {
                    int fLeft = padded[padded.Count - 1 - 2 * s];
                    int fRight = padded[2 * s];
                    _printSheets.Add(new PrintSheet(
                        new[] { fLeft, fRight },
                        2,
                        1,
                        drawBorders,
                        true,
                        $"Tờ {s + 1} (Trước): {FmtPage(fLeft)} | {FmtPage(fRight)}",
                        DrawCropMarks: drawCrop));

                    int bLeft = padded[2 * s + 1];
                    int bRight = padded[padded.Count - 2 - 2 * s];
                    _printSheets.Add(new PrintSheet(
                        new[] { bLeft, bRight },
                        2,
                        1,
                        drawBorders,
                        true,
                        $"Tờ {s + 1} (Sau): {FmtPage(bLeft)} | {FmtPage(bRight)}",
                        DrawCropMarks: drawCrop));
                }
                _layoutHintLabel.Text = $"Đóng quyển: {sheetCount} tờ giấy ({_printSheets.Count} mặt in).";
            }
            else if (_nupCombo.SelectedIndex == 4 || _nupCombo.SelectedIndex == 5)
            {
                int gridN = _nupCombo.SelectedIndex == 4 ? 2 : 3;
                bool drawBorders = _nupBorderCheck.Checked;
                bool drawCrop = _cropMarksCheck.Checked;
                foreach (int p in _resolvedPages)
                {
                    for (int r = 0; r < gridN; r++)
                    {
                        for (int c = 0; c < gridN; c++)
                        {
                            _printSheets.Add(new PrintSheet(
                                new[] { p },
                                gridN,
                                gridN,
                                drawBorders,
                                false,
                                $"Trang {p} — Mảnh [{r + 1},{c + 1}]",
                                IsPoster: true,
                                PosterCol: c,
                                PosterRow: r,
                                DrawCropMarks: drawCrop));
                        }
                    }
                }
                _layoutHintLabel.Text = $"Poster {gridN}×{gridN}: {_resolvedPages.Count} trang → {_printSheets.Count} tờ ghép.";
            }
            else if (_nupCombo.SelectedIndex > 0)
            {
                bool isCustomGrid = _nupCombo.SelectedIndex == 6;
                int cols, rows, n;
                if (isCustomGrid)
                {
                    cols = (int)_nupColsNum.Value;
                    rows = (int)_nupRowsNum.Value;
                    n = cols * rows;
                }
                else
                {
                    n = _nupCombo.SelectedIndex switch { 1 => 2, 2 => 4, 3 => 6, _ => 1 };
                    bool landscape = ResolveLandscapeForMultiPage(n);
                    (cols, rows) = GetNupGrid(n, landscape);
                }
                bool verticalOrder = _nupOrderCombo.SelectedIndex == 1;
                bool drawBorders = _nupBorderCheck.Checked;
                bool drawCrop = _cropMarksCheck.Checked;

                for (int i = 0; i < _resolvedPages.Count; i += n)
                {
                    var grid = new int[cols * rows];
                    for (int k = 0; k < n && i + k < _resolvedPages.Count; k++)
                    {
                        int cellIdx;
                        if (verticalOrder)
                        {
                            int c = k / rows;
                            int r = k % rows;
                            cellIdx = r * cols + c;
                        }
                        else
                        {
                            cellIdx = k;
                        }
                        grid[cellIdx] = _resolvedPages[i + k];
                    }
                    int sheetNum = (i / n) + 1;
                    _printSheets.Add(new PrintSheet(
                        grid,
                        cols,
                        rows,
                        drawBorders,
                        false,
                        $"Tờ {sheetNum} ({n}-in-1)",
                        DrawCropMarks: drawCrop));
                }
                _layoutHintLabel.Text = $"Gộp {n} trang/tờ → {_printSheets.Count} mặt giấy.";
            }
            else
            {
                bool drawCrop = _cropMarksCheck.Checked;
                foreach (int p in _resolvedPages)
                {
                    _printSheets.Add(new PrintSheet(new[] { p }, 1, 1, false, false, $"Trang {p}", DrawCropMarks: drawCrop));
                }
                _layoutHintLabel.Text = "";
            }
        }
        else
        {
            _layoutHintLabel.Text = "";
        }

        _previewListIndex = Math.Clamp(_previewListIndex, 0, Math.Max(0, _printSheets.Count - 1));
        _printBtn.Enabled = _printSheets.Count > 0 && _printerCombo.Items.Count > 0;
        _printBtn.Text = _printSheets.Count > 0
            ? $"In ngay ({_printSheets.Count} mặt)"
            : "Không có trang";

        if (_exportPdfBtn != null)
        {
            _exportPdfBtn.Enabled = _printSheets.Count > 0 && !string.IsNullOrWhiteSpace(_filePath) && File.Exists(_filePath);
        }

        RenderPreviewPage();
    }

    private static string FmtPage(int p) => p > 0 ? p.ToString() : "Trắng";

    private static (int cols, int rows) GetNupGrid(int n, bool landscape) => n switch
    {
        2 => landscape ? (2, 1) : (1, 2),
        4 => (2, 2),
        6 => landscape ? (3, 2) : (2, 3),
        _ => (1, 1),
    };

    private bool ResolveLandscapeForMultiPage(int n)
    {
        if (_orientationCombo.SelectedIndex == 1) return false;
        if (_orientationCombo.SelectedIndex == 2) return true;
        return n == 2 || n == 6; // 2-in-1 & 6-in-1 đẹp nhất ở khổ ngang; 4-in-1 ở khổ dọc
    }

    private static List<int> ParsePageRange(string input, int maxPage)
    {
        var result = new List<int>();
        if (string.IsNullOrWhiteSpace(input)) return result;

        var seen = new HashSet<int>();
        foreach (string part in input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = part.IndexOf('-');
            if (dash < 0)
            {
                if (int.TryParse(part, out int single) && single >= 1 && single <= maxPage && seen.Add(single))
                {
                    result.Add(single);
                }
            }
            else
            {
                string left = part[..dash].Trim();
                string right = part[(dash + 1)..].Trim();
                if (int.TryParse(left, out int start) && int.TryParse(right, out int end))
                {
                    if (start > end) (start, end) = (end, start);
                    start = Math.Clamp(start, 1, maxPage);
                    end = Math.Clamp(end, 1, maxPage);
                    for (int p = start; p <= end; p++)
                    {
                        if (seen.Add(p)) result.Add(p);
                    }
                }
            }
        }
        return result;
    }

    private PaperSize GetSelectedPaperSize()
    {
        if (_paperSizeCombo.SelectedIndex >= 0 && _paperSizeCombo.SelectedIndex < _paperSizes.Count)
        {
            return _paperSizes[_paperSizeCombo.SelectedIndex];
        }
        return new PaperSize("A4", 827, 1169);
    }

    private bool ResolveLandscapeForSheet(PrintSheet sheet)
    {
        if (_orientationCombo.SelectedIndex == 1) return false;
        if (_orientationCombo.SelectedIndex == 2) return true;

        if (sheet.IsBooklet) return true;
        if (!sheet.IsPoster && sheet.Cols * sheet.Rows > 1) return ResolveLandscapeForMultiPage(sheet.Cols * sheet.Rows);

        int pageNumber = sheet.Pages[0];
        if (pageNumber <= 0) return false;
        var sizePts = _document.PageSizes[pageNumber - 1];
        bool swapped = _viewRotation == PdfRotation.Rotate90 || _viewRotation == PdfRotation.Rotate270;
        float w = swapped ? sizePts.Height : sizePts.Width;
        float h = swapped ? sizePts.Width : sizePts.Height;
        return w > h;
    }

    private void RenderPreviewPage()
    {
        if (_printSheets.Count == 0)
        {
            var old = _previewPicture.Image;
            _previewPicture.Image = null;
            old?.Dispose();
            _previewPageLabel.Text = "0 / 0";
            _prevPreviewBtn.Enabled = false;
            _nextPreviewBtn.Enabled = false;
            _previewSummaryLabel.Text = "Kiểm tra lại phạm vi trang cần in";
            return;
        }

        var sheet = _printSheets[_previewListIndex];
        _previewPageLabel.Text = $"{sheet.Description} ({_previewListIndex + 1}/{_printSheets.Count})";
        _prevPreviewBtn.Enabled = _previewListIndex > 0;
        _nextPreviewBtn.Enabled = _previewListIndex < _printSheets.Count - 1;

        var paper = GetSelectedPaperSize();
        bool landscape = ResolveLandscapeForSheet(sheet);
        float paperWIn = (landscape ? paper.Height : paper.Width) / 100f;
        float paperHIn = (landscape ? paper.Width : paper.Height) / 100f;
        bool cutMargin = _scaleCombo.SelectedIndex == 1;
        bool grayscale = _colorCombo.SelectedIndex >= 1;
        bool tonerSaver = _colorCombo.SelectedIndex == 2;
        bool contrastBoost = _colorCombo.SelectedIndex == 3;

        const float previewDpi = 180f;
        int canvasW = Math.Max(100, (int)Math.Round(paperWIn * previewDpi));
        int canvasH = Math.Max(100, (int)Math.Round(paperHIn * previewDpi));

        var canvas = new Bitmap(canvasW, canvasH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.White);
            float marginPx = cutMargin ? 0f : 0.25f * previewDpi;
            var targetRect = new RectangleF(
                marginPx,
                marginPx,
                Math.Max(10, canvasW - marginPx * 2),
                Math.Max(10, canvasH - marginPx * 2));

            RenderSheetToGraphics(g, sheet, targetRect, previewDpi, cutMargin, grayscale, tonerSaver, contrastBoost, unitsPerInch: previewDpi);

            if (_safeZonePreviewCheck.Checked)
            {
                float safePx = (float)(5.0 / 25.4 * previewDpi);
                using var safePen = new Pen(Color.FromArgb(190, 14, 165, 233), 1.5f)
                {
                    DashStyle = DashStyle.Dash,
                };
                g.DrawRectangle(safePen, safePx, safePx, Math.Max(4, canvasW - safePx * 2), Math.Max(4, canvasH - safePx * 2));
            }
        }

        var oldImg = _previewPicture.Image;
        _previewPicture.Image = canvas;
        oldImg?.Dispose();

        string colorLabel = _colorCombo.SelectedIndex switch
        {
            1 => "Đen trắng",
            2 => "Tiết kiệm mực",
            3 => "Tăng đậm nét",
            _ => "Màu",
        };
        _previewSummaryLabel.Text =
            $"{paper.PaperName}  •  {(landscape ? "Ngang" : "Dọc")}  •  {(cutMargin ? "Kích thước thật" : "Vừa trang")}  •  {colorLabel}";

        LayoutPreviewPaper();
    }

    private void RenderSheetToGraphics(
        Graphics g,
        PrintSheet sheet,
        RectangleF bounds,
        float renderDpi,
        bool cutMargin,
        bool grayscale,
        bool tonerSaver,
        bool contrastBoost,
        float unitsPerInch)
    {
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        var flags = PdfRenderFlags.ForPrinting | PdfRenderFlags.Annotations;
        if (grayscale) flags |= PdfRenderFlags.Grayscale;

        static void DrawPageBitmap(Graphics gfx, Image bmp, RectangleF dest, bool lighten, bool boost)
        {
            if (boost)
            {
                // Tăng tương phản: làm đậm chữ mờ trong khi giữ nguyên nền trắng
                const float c = 1.85f;
                const float t = -0.60f;
                var cm = new ColorMatrix(new[]
                {
                    new[] { c, 0, 0, 0, 0 },
                    new[] { 0, c, 0, 0, 0 },
                    new[] { 0, 0, c, 0, 0 },
                    new[] { 0, 0, 0, 1f, 0 },
                    new[] { t, t, t, 0, 1f },
                });
                using var ia = new ImageAttributes();
                ia.SetColorMatrix(cm);
                var pts = new[]
                {
                    new PointF(dest.Left, dest.Top),
                    new PointF(dest.Right, dest.Top),
                    new PointF(dest.Left, dest.Bottom),
                };
                gfx.DrawImage(bmp, pts, new RectangleF(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel, ia);
            }
            else
            {
                gfx.DrawImage(bmp, dest);
                if (lighten)
                {
                    using var wash = new SolidBrush(Color.FromArgb(90, 255, 255, 255));
                    gfx.FillRectangle(wash, dest);
                }
            }
        }

        if (sheet.IsPoster)
        {
            int pageNum = sheet.Pages[0];
            if (pageNum <= 0) return;

            var sizePts = _document.PageSizes[pageNum - 1];
            bool swapped = _viewRotation == PdfRotation.Rotate90 || _viewRotation == PdfRotation.Rotate270;
            float pageW = swapped ? sizePts.Height : sizePts.Width;
            float pageH = swapped ? sizePts.Width : sizePts.Height;

            float totalW = bounds.Width * sheet.Cols;
            float totalH = bounds.Height * sheet.Rows;
            float scale = Math.Min(totalW / pageW, totalH / pageH);
            float fullDrawW = pageW * scale;
            float fullDrawH = pageH * scale;
            float originX = bounds.X + (totalW - fullDrawW) / 2f - sheet.PosterCol * bounds.Width;
            float originY = bounds.Y + (totalH - fullDrawH) / 2f - sheet.PosterRow * bounds.Height;

            int bmpW = Math.Max(1, (int)Math.Round(fullDrawW / unitsPerInch * renderDpi));
            int bmpH = Math.Max(1, (int)Math.Round(fullDrawH / unitsPerInch * renderDpi));
            bmpW = Math.Min(bmpW, 7200);
            bmpH = Math.Min(bmpH, 7200);

            var prevClip = g.Clip;
            g.SetClip(bounds);
            using var pageImg = _document.Render(pageNum - 1, bmpW, bmpH, renderDpi, renderDpi, _viewRotation, flags);
            DrawPageBitmap(g, pageImg, new RectangleF(originX, originY, fullDrawW, fullDrawH), tonerSaver, contrastBoost);
            g.Clip = prevClip;

            if (sheet.DrawBorders)
            {
                using var cropPen = new Pen(Color.FromArgb(140, 140, 140), Math.Max(1f, unitsPerInch / 150f))
                {
                    DashStyle = DashStyle.Dash,
                };
                g.DrawRectangle(cropPen, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            }
            return;
        }

        int cols = Math.Max(1, sheet.Cols);
        int rows = Math.Max(1, sheet.Rows);
        bool isMulti = cols * rows > 1;

        float gap = isMulti ? 0.08f * unitsPerInch : 0f;
        float cellW = (bounds.Width - gap * (cols - 1)) / cols;
        float cellH = (bounds.Height - gap * (rows - 1)) / rows;

        using var borderPen = new Pen(Color.FromArgb(185, 185, 185), Math.Max(1f, unitsPerInch / 150f));
        using var foldPen = new Pen(Color.FromArgb(150, 150, 150), Math.Max(1f, unitsPerInch / 150f))
        {
            DashStyle = DashStyle.Dash,
        };

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int idx = r * cols + c;
                var cellRect = new RectangleF(
                    bounds.X + c * (cellW + gap),
                    bounds.Y + r * (cellH + gap),
                    cellW,
                    cellH);

                if (sheet.DrawBorders && isMulti)
                {
                    g.DrawRectangle(borderPen, cellRect.X, cellRect.Y, cellRect.Width, cellRect.Height);
                }

                if (idx >= sheet.Pages.Length) continue;
                int pageNum = sheet.Pages[idx];
                if (pageNum <= 0) continue;

                var sizePts = _document.PageSizes[pageNum - 1];
                bool swapped = _viewRotation == PdfRotation.Rotate90 || _viewRotation == PdfRotation.Rotate270;
                float pageW = swapped ? sizePts.Height : sizePts.Width;
                float pageH = swapped ? sizePts.Width : sizePts.Height;

                RectangleF drawRect;
                if (cutMargin && !isMulti)
                {
                    float actualW = pageW / 72f * unitsPerInch;
                    float actualH = pageH / 72f * unitsPerInch;
                    drawRect = new RectangleF(
                        cellRect.X + (cellRect.Width - actualW) / 2f,
                        cellRect.Y + (cellRect.Height - actualH) / 2f,
                        actualW,
                        actualH);
                }
                else
                {
                    float scale = Math.Min(cellRect.Width / pageW, cellRect.Height / pageH);
                    float drawW = pageW * scale;
                    float drawH = pageH * scale;
                    drawRect = new RectangleF(
                        cellRect.X + (cellRect.Width - drawW) / 2f,
                        cellRect.Y + (cellRect.Height - drawH) / 2f,
                        drawW,
                        drawH);
                }

                int bmpW = Math.Max(1, (int)Math.Round(drawRect.Width / unitsPerInch * renderDpi));
                int bmpH = Math.Max(1, (int)Math.Round(drawRect.Height / unitsPerInch * renderDpi));

                using var pageImg = _document.Render(
                    pageNum - 1,
                    bmpW,
                    bmpH,
                    renderDpi,
                    renderDpi,
                    _viewRotation,
                    flags);

                DrawPageBitmap(g, pageImg, drawRect, tonerSaver, contrastBoost);
            }
        }

        if (sheet.IsBooklet && sheet.DrawBorders)
        {
            float midX = bounds.X + bounds.Width / 2f;
            g.DrawLine(foldPen, midX, bounds.Y, midX, bounds.Bottom);
        }

        if (sheet.DrawCropMarks)
        {
            float tick = 0.14f * unitsPerInch;
            using var markPen = new Pen(Color.FromArgb(60, 60, 60), Math.Max(1f, unitsPerInch / 140f));
            DrawCornerCropMarks(g, markPen, bounds, tick);
        }
    }

    private static void DrawCornerCropMarks(Graphics g, Pen pen, RectangleF r, float tick)
    {
        // Top-left
        g.DrawLine(pen, r.Left - tick, r.Top, r.Left, r.Top);
        g.DrawLine(pen, r.Left, r.Top - tick, r.Left, r.Top);
        // Top-right
        g.DrawLine(pen, r.Right, r.Top, r.Right + tick, r.Top);
        g.DrawLine(pen, r.Right, r.Top - tick, r.Right, r.Top);
        // Bottom-left
        g.DrawLine(pen, r.Left - tick, r.Bottom, r.Left, r.Bottom);
        g.DrawLine(pen, r.Left, r.Bottom, r.Left, r.Bottom + tick);
        // Bottom-right
        g.DrawLine(pen, r.Right, r.Bottom, r.Right + tick, r.Bottom);
        g.DrawLine(pen, r.Right, r.Bottom, r.Right, r.Bottom + tick);
    }

    private void LayoutPreviewPaper()
    {
        if (_previewPicture.Image == null || _previewHost.ClientSize.Width <= 40 || _previewHost.ClientSize.Height <= 40)
            return;

        int maxW = _previewHost.ClientSize.Width - 48;
        int maxH = _previewHost.ClientSize.Height - 40;
        float ratio = (float)_previewPicture.Image.Width / _previewPicture.Image.Height;

        int w = maxW;
        int h = (int)Math.Round(w / ratio);
        if (h > maxH)
        {
            h = maxH;
            w = (int)Math.Round(h * ratio);
        }

        _paperFrame.Size = new Size(Math.Max(60, w), Math.Max(60, h));
        _paperFrame.Location = new Point(
            (_previewHost.ClientSize.Width - _paperFrame.Width) / 2,
            (_previewHost.ClientSize.Height - _paperFrame.Height) / 2);
    }

    private void ExecutePrint()
    {
        if (_printSheets.Count == 0) return;

        try
        {
            bool manualDuplex = _duplexCombo.SelectedIndex == 3;
            _printerSettings.Copies = (short)_copiesNumeric.Value;
            _printerSettings.Collate = _collateCheck.Checked;
            if (_printerSettings.CanDuplex)
            {
                _printerSettings.Duplex = _duplexCombo.SelectedIndex switch
                {
                    1 => Duplex.Vertical,
                    2 => Duplex.Horizontal,
                    _ => Duplex.Simplex,
                };
            }

            var paper = GetSelectedPaperSize();
            bool cutMargin = _scaleCombo.SelectedIndex == 1;
            bool grayscale = _colorCombo.SelectedIndex >= 1;
            bool tonerSaver = _colorCombo.SelectedIndex == 2;
            bool contrastBoost = _colorCombo.SelectedIndex == 3;

            _printerSettings.DefaultPageSettings.PaperSize = paper;
            _printerSettings.DefaultPageSettings.Color = !grayscale;

            void PrintSheetList(List<PrintSheet> sheets, string jobSuffix)
            {
                using var printDoc = new PrintDocument
                {
                    DocumentName = string.IsNullOrEmpty(jobSuffix) ? _documentName : $"{_documentName} ({jobSuffix})",
                    PrinterSettings = _printerSettings,
                };
                printDoc.DefaultPageSettings.PaperSize = paper;
                printDoc.DefaultPageSettings.Color = !grayscale;

                int printIdx = 0;
                printDoc.QueryPageSettings += (_, e) =>
                {
                    if (printIdx < sheets.Count)
                    {
                        var sheet = sheets[printIdx];
                        e.PageSettings.PaperSize = paper;
                        e.PageSettings.Landscape = ResolveLandscapeForSheet(sheet);
                        e.PageSettings.Color = !grayscale;
                    }
                };

                printDoc.PrintPage += (_, e) =>
                {
                    if (printIdx >= sheets.Count || e.Graphics == null)
                    {
                        e.HasMorePages = false;
                        return;
                    }

                    var sheet = sheets[printIdx++];
                    Rectangle bounds = cutMargin ? e.PageBounds : e.MarginBounds;
                    RenderSheetToGraphics(e.Graphics, sheet, bounds, renderDpi: 300f, cutMargin, grayscale, tonerSaver, contrastBoost, unitsPerInch: 100f);
                    e.HasMorePages = printIdx < sheets.Count;
                };

                printDoc.Print();
            }

            if (manualDuplex && _printSheets.Count > 1)
            {
                var oddSheets = _printSheets.Where((_, idx) => idx % 2 == 0).ToList();
                var evenSheets = _printSheets.Where((_, idx) => idx % 2 == 1).ToList();

                AppLogger.Info("PrintPdf", $"In 2 mặt thủ công lượt 1 ({oddSheets.Count} mặt lẻ) '{_documentName}'");
                PrintSheetList(oddSheets, "Mặt lẻ");

                using var wizard = new Form
                {
                    Text = "Hướng dẫn In 2 mặt thủ công — Lượt 2",
                    Width = 440,
                    Height = 230,
                    FormBorderStyle = FormBorderStyle.FixedDialog,
                    StartPosition = FormStartPosition.CenterParent,
                    MinimizeBox = false,
                    MaximizeBox = false,
                    BackColor = UiTheme.Surface,
                    ForeColor = UiTheme.TextPrimary,
                };
                var msg = new Label
                {
                    Text = $"Đã gửi {oddSheets.Count} mặt lẻ tới máy in.\n\n" +
                           "1. Chờ máy in in xong toàn bộ lượt 1.\n" +
                           "2. Lấy xấp giấy ra, lật mặt và đặt lại vào khay giấy.\n" +
                           "3. Nhấn 'In lượt 2' để in các mặt chẵn còn lại.",
                    Left = 16,
                    Top = 16,
                    Width = 400,
                    Height = 96,
                };
                var reverseCheck = new CheckBox
                {
                    Text = "Đảo ngược thứ tự mặt chẵn (khuyên dùng cho máy in úp mặt)",
                    Left = 16,
                    Top = 116,
                    Width = 400,
                    Checked = true,
                };
                var okBtn = UiTheme.CreatePrimaryButton($"In lượt 2 ({evenSheets.Count} mặt)", 150, 32);
                okBtn.Left = 176;
                okBtn.Top = 152;
                okBtn.DialogResult = DialogResult.OK;
                var cancelBtn = UiTheme.CreateSecondaryButton("Dừng", 84, 32);
                cancelBtn.Left = 334;
                cancelBtn.Top = 152;
                cancelBtn.DialogResult = DialogResult.Cancel;
                wizard.Controls.AddRange(new Control[] { msg, reverseCheck, okBtn, cancelBtn });
                wizard.AcceptButton = okBtn;
                wizard.CancelButton = cancelBtn;

                if (wizard.ShowDialog(this) == DialogResult.OK)
                {
                    if (reverseCheck.Checked) evenSheets.Reverse();
                    AppLogger.Info("PrintPdf", $"In 2 mặt thủ công lượt 2 ({evenSheets.Count} mặt chẵn) '{_documentName}'");
                    PrintSheetList(evenSheets, "Mặt chẵn");
                }
            }
            else
            {
                AppLogger.Info("PrintPdf", $"In '{_documentName}' ({_printSheets.Count} mặt, máy in '{_printerSettings.PrinterName}')");
                PrintSheetList(_printSheets, string.Empty);
            }

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            AppLogger.Error("PrintPdf", "In tài liệu thất bại", ex);
            MessageBox.Show(this, $"In tài liệu thất bại:\n{ex.Message}", "Lỗi in", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ExportLayoutToPdf()
    {
        if (_printSheets.Count == 0 || string.IsNullOrWhiteSpace(_filePath) || !File.Exists(_filePath)) return;

        string suffix = _bookletCheck.Checked
            ? "booklet"
            : _nupCombo.SelectedIndex switch
            {
                1 => "2in1",
                2 => "4in1",
                3 => "6in1",
                4 => "poster_2x2",
                5 => "poster_3x3",
                _ => "in",
            };

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Xuất bố cục in ra tệp PDF mới",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_{suffix}.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var paper = GetSelectedPaperSize();
            using var outDoc = new SharpPdfDocument();
            using var form = XPdfForm.FromFile(_filePath);

            foreach (var sheet in _printSheets)
            {
                bool landscape = ResolveLandscapeForSheet(sheet);
                var page = outDoc.AddPage();
                page.Width = XUnit.FromPoint(paper.Width * 72.0 / 100.0);
                page.Height = XUnit.FromPoint(paper.Height * 72.0 / 100.0);
                if (landscape) page.Orientation = PageOrientation.Landscape;

                double pw = page.Width.Point;
                double ph = page.Height.Point;
                double margin = _scaleCombo.SelectedIndex == 1 ? 0 : 18; // 0.25 inch = 18 pt
                double availW = Math.Max(10, pw - margin * 2);
                double availH = Math.Max(10, ph - margin * 2);

                int cols = Math.Max(1, sheet.Cols);
                int rows = Math.Max(1, sheet.Rows);
                bool isMulti = cols * rows > 1;
                double gap = isMulti ? 6 : 0;
                double cellW = (availW - gap * (cols - 1)) / cols;
                double cellH = (availH - gap * (rows - 1)) / rows;

                using var gfx = XGraphics.FromPdfPage(page);
                var borderPen = new XPen(XColor.FromArgb(185, 185, 185), 0.75);
                var foldPen = new XPen(XColor.FromArgb(150, 150, 150), 0.75) { DashStyle = XDashStyle.Dash };

                if (sheet.IsPoster)
                {
                    int pageNum = sheet.Pages[0];
                    if (pageNum >= 1 && pageNum <= form.PageCount)
                    {
                        form.PageNumber = pageNum;
                        double totalW = availW * sheet.Cols;
                        double totalH = availH * sheet.Rows;
                        double scale = Math.Min(totalW / form.PointWidth, totalH / form.PointHeight);
                        double fullW = form.PointWidth * scale;
                        double fullH = form.PointHeight * scale;
                        double ox = margin + (totalW - fullW) / 2.0 - sheet.PosterCol * availW;
                        double oy = margin + (totalH - fullH) / 2.0 - sheet.PosterRow * availH;

                        gfx.Save();
                        gfx.IntersectClip(new XRect(margin, margin, availW, availH));
                        gfx.DrawImage(form, ox, oy, fullW, fullH);
                        gfx.Restore();

                        if (sheet.DrawBorders)
                        {
                            gfx.DrawRectangle(foldPen, margin, margin, availW, availH);
                        }
                    }
                    continue;
                }

                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        int idx = r * cols + c;
                        double cx = margin + c * (cellW + gap);
                        double cy = margin + r * (cellH + gap);

                        if (sheet.DrawBorders && isMulti)
                        {
                            gfx.DrawRectangle(borderPen, cx, cy, cellW, cellH);
                        }

                        if (idx >= sheet.Pages.Length) continue;
                        int pageNum = sheet.Pages[idx];
                        if (pageNum <= 0 || pageNum > form.PageCount) continue;

                        form.PageNumber = pageNum;
                        double scale = Math.Min(cellW / form.PointWidth, cellH / form.PointHeight);
                        double drawW = form.PointWidth * scale;
                        double drawH = form.PointHeight * scale;
                        double dx = cx + (cellW - drawW) / 2.0;
                        double dy = cy + (cellH - drawH) / 2.0;

                        gfx.DrawImage(form, dx, dy, drawW, drawH);
                    }
                }

                if (sheet.IsBooklet && sheet.DrawBorders)
                {
                    gfx.DrawLine(foldPen, pw / 2.0, margin, pw / 2.0, ph - margin);
                }

                if (sheet.DrawCropMarks)
                {
                    var markPen = new XPen(XColor.FromArgb(60, 60, 60), 0.6);
                    double tick = 10;
                    double l = margin, t = margin, r = pw - margin, b = ph - margin;
                    gfx.DrawLine(markPen, l - tick, t, l, t);
                    gfx.DrawLine(markPen, l, t - tick, l, t);
                    gfx.DrawLine(markPen, r, t, r + tick, t);
                    gfx.DrawLine(markPen, r, t - tick, r, t);
                    gfx.DrawLine(markPen, l - tick, b, l, b);
                    gfx.DrawLine(markPen, l, b, l, b + tick);
                    gfx.DrawLine(markPen, r, b, r + tick, b);
                    gfx.DrawLine(markPen, r, b, r, b + tick);
                }
            }

            outDoc.Save(saveDlg.FileName);
            ExportedPdfPath = saveDlg.FileName;
            AppLogger.Info("PrintExportPdf", $"Đã xuất PDF bố cục in '{saveDlg.FileName}' ({_printSheets.Count} trang)");
            MessageBox.Show(
                this,
                $"Đã xuất tệp PDF ({_printSheets.Count} trang) thành công:\n{Path.GetFileName(saveDlg.FileName)}",
                "Xuất PDF",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("PrintExportPdf", "Xuất PDF bố cục in thất bại", ex);
            MessageBox.Show(this, $"Xuất PDF thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenNativePrinterProperties()
    {
        try
        {
            IntPtr hDevMode = _printerSettings.GetHdevmode();
            IntPtr pDevMode = GlobalLock(hDevMode);
            try
            {
                int size = DocumentProperties(Handle, IntPtr.Zero, _printerSettings.PrinterName, pDevMode, pDevMode, 14);
                if (size == 1)
                {
                    _printerSettings.SetHdevmode(hDevMode);
                }
            }
            finally
            {
                GlobalUnlock(hDevMode);
                GlobalFree(hDevMode);
            }
            SyncControlsFromPrinterSettings();
            RenderPreviewPage();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("PrintPdf", $"Không mở được hộp thoại thuộc tính máy in: {ex.Message}");
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        var img = _previewPicture.Image;
        _previewPicture.Image = null;
        img?.Dispose();
        base.OnFormClosed(e);
    }

    [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern int DocumentProperties(
        IntPtr hwnd,
        IntPtr hPrinter,
        string pDeviceName,
        IntPtr pDevModeOutput,
        IntPtr pDevModeInput,
        int fMode);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr hMem);
}
