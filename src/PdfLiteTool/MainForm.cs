using Guna.UI2.WinForms;
using PdfiumViewer;
using PdfSharp.Drawing;
using System.Drawing.Imaging;
using Tesseract;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;
using Cv = OpenCvSharp;
using CvMat = OpenCvSharp.Mat;

namespace PdfLiteTool;

/// <summary>
/// Màn hình chính của PDF-lite Tool: menu + toolbar thao tác PDF,
/// sidebar thumbnail trang, vùng xem PDF (render thật bằng PDFium),
/// panel thuộc tính tài liệu + OCR, thanh trạng thái.
/// </summary>
public partial class MainForm : Form
{
    // Bảng màu lấy theo demo UI.
    private static readonly Color AccentColor = ColorTranslator.FromHtml("#3B6EF5");
    private static readonly Color DarkBarColor = ColorTranslator.FromHtml("#1B2030");
    private static readonly Color PageBgColor = ColorTranslator.FromHtml("#F4F5F7");
    private static readonly Color ToolbarBgColor = ColorTranslator.FromHtml("#FAFBFC");
    private static readonly Color ViewerBgColor = ColorTranslator.FromHtml("#E7E9EE");
    private static readonly Color BorderColor = ColorTranslator.FromHtml("#E3E5EA");
    private static readonly Color TextColor = ColorTranslator.FromHtml("#1F2430");
    private static readonly Color MutedTextColor = ColorTranslator.FromHtml("#8A8F9E");
    private static readonly Color RowLabelColor = ColorTranslator.FromHtml("#454A5C");

    private const int PropertyRowWidth = 204;
    private const float BaseDpi = 96f;
    private const float MinZoom = 0.25f;
    private const float MaxZoom = 4f;

    // Tài liệu đang mở (PDFium). null = chưa mở tệp nào.
    private PdfDocument? _document;
    private string? _filePath;
    private int _pageCount;
    private int _selectedPage;
    private float _zoom = 1f;
    private PdfRotation _rotation = PdfRotation.Rotate0;

    private Guna2Panel _leftPanel = null!;
    private Guna2Panel _rightPanel = null!;
    private Panel _viewerHost = null!;
    private Guna2Panel _pageFrame = null!;
    private PictureBox _pageImage = null!;
    private Label _emptyViewerLabel = null!;

    private FlowLayoutPanel _thumbnailList = null!;
    private Label _thumbHeaderLabel = null!;
    private Label _emptyThumbLabel = null!;
    private readonly List<Guna2Panel> _thumbnails = new();

    private PropertyRowPanel _propFileName = null!;
    private PropertyRowPanel _propFileSize = null!;
    private PropertyRowPanel _propPageCount = null!;
    private PropertyRowPanel _propCreated = null!;

    private Guna2Button _ocrToolbarButton = null!;
    private Guna2ToggleSwitch _ocrSwitch = null!;
    private Panel _ocrOptionsPanel = null!;
    private Label _ocrOffLabel = null!;
    private ComboBox _ocrLanguageCombo = null!;
    private Guna2CheckBox _ocrDeskewCheck = null!;
    private Guna2CheckBox _ocrPerspectiveCheck = null!;
    private Guna2CheckBox _ocrShadowCheck = null!;
    private Guna2CheckBox _ocrBinarizeCheck = null!;
    private readonly Dictionary<int, string> _ocrTextCache = new();

    private Label _statusPageLabel = null!;
    private Label _statusZoomLabel = null!;
    private Label _statusSizeLabel = null!;
    private Label _toolbarZoomLabel = null!;

    private bool _leftOpen = true;
    private bool _rightOpen = true;
    private bool _ocrOn = false;

    private readonly string? _startupFilePath;

    // ---------------------------------------------------------------
    // Tab tài liệu (giống SumatraPDF): mỗi tệp mở trong một tab riêng.
    // ---------------------------------------------------------------
    private sealed class DocTab
    {
        public PdfDocument Document = null!;
        public string FilePath = "";
        public int PageCount;
        public int SelectedPage;
        public float Zoom = 1f;
        public PdfRotation Rotation = PdfRotation.Rotate0;
        public readonly Dictionary<int, string> OcrTextCache = new();
        public string DisplayName => Path.GetFileName(FilePath);
    }

    private readonly List<DocTab> _tabs = new();
    private int _activeTabIndex = -1;
    private FlowLayoutPanel _tabStripFlow = null!;

    private static readonly string RecentFilesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "recent.json");
    private const int MaxRecentFiles = 10;
    private readonly List<string> _recentFiles = new();

    public MainForm(string? startupFilePath = null)
    {
        _startupFilePath = startupFilePath;
        InitializeComponent();
    }

    /// <summary>Dựng toàn bộ cây control của form.</summary>
    private void BuildUi()
    {
        BackColor = PageBgColor;
        LoadRecentFiles();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // menu
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // toolbar
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // tab strip
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // body
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // status bar
        Controls.Add(root);

        root.Controls.Add(BuildMenuBar(), 0, 0);
        root.Controls.Add(BuildToolbar(), 0, 1);
        root.Controls.Add(BuildTabStrip(), 0, 2);
        root.Controls.Add(BuildBody(), 0, 3);
        root.Controls.Add(BuildStatusBar(), 0, 4);

        FormClosed += (_, _) =>
        {
            foreach (var tab in _tabs) tab.Document.Dispose();
        };

        KeyPreview = true;
        KeyDown += MainForm_KeyDown;

        UpdateOcrVisualState();
        RenderCurrentPage();
        UpdateDocumentProperties();
        UpdateStatusBar();
        RebuildTabStrip();

        if (!string.IsNullOrEmpty(_startupFilePath) && File.Exists(_startupFilePath))
        {
            LoadDocument(_startupFilePath);
        }

        EnableDragDropEverywhere(this);
    }

    private void MainForm_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.Tab)
        {
            if (_tabs.Count > 1)
            {
                var dir = e.Shift ? -1 : 1;
                var next = (_activeTabIndex + dir + _tabs.Count) % _tabs.Count;
                ActivateTab(next);
            }
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.W)
        {
            if (_activeTabIndex >= 0) CloseTab(_activeTabIndex);
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------
    // Tab strip: hiển thị các tệp đang mở, giống tab trình duyệt/SumatraPDF.
    // ---------------------------------------------------------------
    private Panel BuildTabStrip()
    {
        var host = new Panel { Dock = DockStyle.Fill, Height = 34, BackColor = ToolbarBgColor };
        host.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = BorderColor });

        _tabStripFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Padding = new Padding(6, 3, 6, 2),
        };
        host.Controls.Add(_tabStripFlow);
        _tabStripFlow.BringToFront();

        return host;
    }

    private void RebuildTabStrip()
    {
        _tabStripFlow.SuspendLayout();
        _tabStripFlow.Controls.Clear();
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabStripFlow.Controls.Add(MakeTabChip(i));
        }
        _tabStripFlow.ResumeLayout();
    }

    private Guna2Panel MakeTabChip(int index)
    {
        var tab = _tabs[index];
        var active = index == _activeTabIndex;

        var chip = new Guna2Panel
        {
            Height = 28,
            AutoSize = true,
            Padding = new Padding(10, 0, 8, 0),
            Margin = new Padding(0, 0, 4, 0),
            BorderRadius = 6,
            BorderThickness = active ? 1 : 0,
            BorderColor = AccentColor,
            BackColor = active ? Color.White : Color.Transparent,
            Cursor = Cursors.Hand,
        };

        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
        };

        var nameLabel = new Label
        {
            Text = TruncateTabName(tab.DisplayName),
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5f, active ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = active ? TextColor : RowLabelColor,
            Margin = new Padding(0, 6, 8, 0),
            Cursor = Cursors.Hand,
        };
        var closeLabel = new Label
        {
            Text = "✕",
            AutoSize = true,
            Font = new Font("Segoe UI", 8f),
            ForeColor = MutedTextColor,
            Margin = new Padding(0, 6, 0, 0),
            Cursor = Cursors.Hand,
        };

        flow.Controls.Add(nameLabel);
        flow.Controls.Add(closeLabel);
        chip.Controls.Add(flow);

        void Activate() => ActivateTab(index);
        chip.Click += (_, _) => Activate();
        nameLabel.Click += (_, _) => Activate();
        new ToolTip().SetToolTip(nameLabel, tab.FilePath);

        closeLabel.Click += (_, _) => CloseTab(index);
        closeLabel.MouseEnter += (_, _) => closeLabel.ForeColor = Color.Firebrick;
        closeLabel.MouseLeave += (_, _) => closeLabel.ForeColor = MutedTextColor;
        new ToolTip().SetToolTip(closeLabel, "Đóng tab (Ctrl+W)");

        return chip;
    }

    private static string TruncateTabName(string name) => name.Length > 24 ? name[..21] + "..." : name;

    /// <summary>Lưu trạng thái xem (trang/zoom/xoay) của tab đang hoạt động trước khi chuyển tab.</summary>
    private void SyncActiveTabFields()
    {
        if (_activeTabIndex < 0 || _activeTabIndex >= _tabs.Count) return;
        var tab = _tabs[_activeTabIndex];
        tab.PageCount = _pageCount;
        tab.SelectedPage = _selectedPage;
        tab.Zoom = _zoom;
        tab.Rotation = _rotation;
        tab.OcrTextCache.Clear();
        foreach (var kv in _ocrTextCache) tab.OcrTextCache[kv.Key] = kv.Value;
    }

    private void ActivateTab(int index)
    {
        if (index < 0 || index >= _tabs.Count || index == _activeTabIndex) return;
        SyncActiveTabFields();

        _activeTabIndex = index;
        var tab = _tabs[index];
        _document = tab.Document;
        _filePath = tab.FilePath;
        _pageCount = tab.PageCount;
        _selectedPage = tab.SelectedPage;
        _zoom = tab.Zoom;
        _rotation = tab.Rotation;
        _ocrTextCache.Clear();
        foreach (var kv in tab.OcrTextCache) _ocrTextCache[kv.Key] = kv.Value;

        RebuildTabStrip();
        RebuildThumbnails();
        RenderCurrentPage();
        UpdateDocumentProperties();
        UpdateStatusBar();
        Text = $"PDF-lite Tool — {Path.GetFileName(_filePath)}";
    }

    private void CloseTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        var closingActive = index == _activeTabIndex;

        _tabs[index].Document.Dispose();
        _tabs.RemoveAt(index);

        if (_tabs.Count == 0)
        {
            _activeTabIndex = -1;
            _document = null;
            _filePath = null;
            _pageCount = 0;
            _selectedPage = 0;
            _zoom = 1f;
            _rotation = PdfRotation.Rotate0;
            _ocrTextCache.Clear();
            Text = "PDF-lite Tool";
            RebuildTabStrip();
            RebuildThumbnails();
            RenderCurrentPage();
            UpdateDocumentProperties();
            UpdateStatusBar();
            return;
        }

        if (closingActive)
        {
            var newIndex = Math.Min(index, _tabs.Count - 1);
            _activeTabIndex = -1; // tab vừa đóng đã dispose, không lưu lại trạng thái cũ
            ActivateTab(newIndex);
        }
        else
        {
            if (index < _activeTabIndex) _activeTabIndex--;
            RebuildTabStrip();
        }
    }

    /// <summary>Bật kéo-thả tệp PDF trên toàn bộ cửa sổ (Form + mọi control con).</summary>
    private void EnableDragDropEverywhere(Control root)
    {
        root.AllowDrop = true;
        root.DragEnter += MainForm_DragEnter;
        root.DragDrop += MainForm_DragDrop;
        foreach (Control child in root.Controls)
        {
            EnableDragDropEverywhere(child);
        }
    }

    private void MainForm_DragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files &&
            files[0].EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            e.Effect = DragDropEffects.Copy;
            return;
        }
        e.Effect = DragDropEffects.None;
    }

    private void MainForm_DragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data == null || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        var pdfPath = files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (pdfPath != null) LoadDocument(pdfPath);
    }

    // ---------------------------------------------------------------
    // Danh sách tệp gần đây (lưu trong %AppData%/PdfLiteTool/recent.json)
    // ---------------------------------------------------------------
    private void LoadRecentFiles()
    {
        try
        {
            if (File.Exists(RecentFilesPath))
            {
                var json = File.ReadAllText(RecentFilesPath);
                var list = System.Text.Json.JsonSerializer.Deserialize<List<string>>(json);
                if (list != null)
                    _recentFiles.AddRange(list.Where(File.Exists));
            }
        }
        catch
        {
            // Bỏ qua cache tệp gần đây bị hỏng - không ảnh hưởng chức năng chính.
        }
    }

    private void SaveRecentFiles()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RecentFilesPath)!);
            File.WriteAllText(RecentFilesPath, System.Text.Json.JsonSerializer.Serialize(_recentFiles));
        }
        catch
        {
            // Best effort - không chặn luồng chính nếu không ghi được.
        }
    }

    private void AddRecentFile(string path)
    {
        _recentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        _recentFiles.Insert(0, path);
        while (_recentFiles.Count > MaxRecentFiles) _recentFiles.RemoveAt(_recentFiles.Count - 1);
        SaveRecentFiles();
    }

    private void PopulateRecentFilesMenu(ToolStripMenuItem menu)
    {
        menu.DropDownItems.Clear();
        _recentFiles.RemoveAll(p => !File.Exists(p));
        if (_recentFiles.Count == 0)
        {
            menu.DropDownItems.Add(new ToolStripMenuItem("(Trống)") { Enabled = false });
            return;
        }

        foreach (var path in _recentFiles)
        {
            var item = new ToolStripMenuItem(path) { ToolTipText = path };
            item.Click += (_, _) => LoadDocument(path);
            menu.DropDownItems.Add(item);
        }
        menu.DropDownItems.Add(new ToolStripSeparator());
        var clearItem = new ToolStripMenuItem("Xóa danh sách");
        clearItem.Click += (_, _) =>
        {
            _recentFiles.Clear();
            SaveRecentFiles();
        };
        menu.DropDownItems.Add(clearItem);
    }

    // ---------------------------------------------------------------
    // Menu bar
    // ---------------------------------------------------------------
    private Panel BuildMenuBar()
    {
        var menu = new MenuStrip
        {
            Dock = DockStyle.Top,
            BackColor = Color.White,
            Renderer = new ToolStripProfessionalRenderer(new FlatMenuColorTable()),
            Font = new Font("Segoe UI", 9.5f),
            Padding = new Padding(8, 4, 0, 4),
        };

        var fileMenu = new ToolStripMenuItem("Tệp");
        var openItem = new ToolStripMenuItem("Mở...");
        openItem.Click += (_, _) => OpenFile();
        fileMenu.DropDownItems.Add(openItem);

        var recentMenu = new ToolStripMenuItem("Tệp gần đây");
        recentMenu.DropDownOpening += (_, _) => PopulateRecentFilesMenu(recentMenu);
        fileMenu.DropDownItems.Add(recentMenu);
        menu.Items.Add(fileMenu);

        foreach (var text in new[] { "Sửa", "Xem", "Công cụ", "Trợ giúp" })
        {
            menu.Items.Add(new ToolStripMenuItem(text) { ForeColor = RowLabelColor });
        }

        var wrapper = new Panel { Dock = DockStyle.Fill, AutoSize = true, BackColor = Color.White };
        wrapper.Controls.Add(menu);
        wrapper.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = BorderColor });
        return wrapper;
    }

    private sealed class FlatMenuColorTable : ProfessionalColorTable
    {
        public override Color MenuItemSelected => ColorTranslator.FromHtml("#EEF1F6");
        public override Color MenuItemSelectedGradientBegin => MenuItemSelected;
        public override Color MenuItemSelectedGradientEnd => MenuItemSelected;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuStripGradientBegin => Color.White;
        public override Color MenuStripGradientEnd => Color.White;
        public override Color ToolStripDropDownBackground => Color.White;
    }

    // ---------------------------------------------------------------
    // Toolbar
    // ---------------------------------------------------------------
    private Guna2Panel BuildToolbar()
    {
        var bar = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            Height = 52,
            BackColor = ToolbarBgColor,
            BorderColor = BorderColor,
            BorderThickness = 0,
        };
        bar.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = BorderColor });

        var leftFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(8, 8, 0, 8),
        };

        var openBtn = MakeToolButton("Mở", "Mở tệp PDF");
        openBtn.Click += (_, _) => OpenFile();
        leftFlow.Controls.Add(openBtn);

        var saveBtn = MakeToolButton("Lưu", "Lưu tệp (áp dụng góc xoay hiện tại)");
        saveBtn.Click += (_, _) => SaveCurrentDocument();
        leftFlow.Controls.Add(saveBtn);

        var printBtn = MakeToolButton("In", "In tài liệu (có xem trước)");
        printBtn.Click += (_, _) => PrintCurrentDocument();
        leftFlow.Controls.Add(printBtn);
        leftFlow.Controls.Add(MakeSeparator());

        var rotateLeftBtn = MakeToolButton("⟲ Trái", "Xoay trái (chỉ xem, chưa lưu vào tệp)");
        rotateLeftBtn.Click += (_, _) => RotateView(-1);
        leftFlow.Controls.Add(rotateLeftBtn);

        var rotateRightBtn = MakeToolButton("⟳ Phải", "Xoay phải (chỉ xem, chưa lưu vào tệp)");
        rotateRightBtn.Click += (_, _) => RotateView(1);
        leftFlow.Controls.Add(rotateRightBtn);
        leftFlow.Controls.Add(MakeSeparator());

        var mergeBtn = MakeToolButton("Gộp PDF", "Gộp nhiều tệp PDF thành một");
        mergeBtn.Click += (_, _) => MergePdfFiles();
        leftFlow.Controls.Add(mergeBtn);

        var imagesToPdfBtn = MakeToolButton("Ảnh → PDF", "Chuyển một hoặc nhiều ảnh thành tệp PDF");
        imagesToPdfBtn.Click += (_, _) => ConvertImagesToPdf();
        leftFlow.Controls.Add(imagesToPdfBtn);

        var splitBtn = MakeToolButton("Tách trang", "Tách mỗi trang của tệp đang mở thành một tệp PDF riêng");
        splitBtn.Click += (_, _) => SplitCurrentDocument();
        leftFlow.Controls.Add(splitBtn);

        var extractBtn = MakeToolButton("Trích trang", "Trích xuất trang thành tệp mới");
        extractBtn.Click += (_, _) => ExtractPages();
        leftFlow.Controls.Add(extractBtn);

        var reorderBtn = MakeToolButton("Sắp xếp lại", "Đổi thứ tự trang và lưu thành tệp mới");
        reorderBtn.Click += (_, _) => OpenReorderDialog();
        leftFlow.Controls.Add(reorderBtn);

        var watermarkBtn = MakeToolButton("Watermark", "Chèn watermark chữ vào mọi trang");
        watermarkBtn.Click += (_, _) => AddWatermark();
        leftFlow.Controls.Add(watermarkBtn);

        var compressBtn = MakeToolButton("Nén PDF", "Nén lại luồng dữ liệu để giảm dung lượng");
        compressBtn.Click += (_, _) => CompressPdf();
        leftFlow.Controls.Add(compressBtn);

        var encryptBtn = MakeToolButton("Mật khẩu", "Đặt mật khẩu mở tệp (mã hoá PDF)");
        encryptBtn.Click += (_, _) => EncryptPdf();
        leftFlow.Controls.Add(encryptBtn);
        leftFlow.Controls.Add(MakeSeparator());

        var zoomOutBtn = MakeToolButton("−", "Thu nhỏ");
        zoomOutBtn.Click += (_, _) => ChangeZoom(-0.1f);
        leftFlow.Controls.Add(zoomOutBtn);

        _toolbarZoomLabel = new Label
        {
            Text = "100%",
            AutoSize = false,
            Width = 44,
            Height = 34,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = RowLabelColor,
            Font = new Font("Segoe UI", 9f),
        };
        leftFlow.Controls.Add(_toolbarZoomLabel);

        var zoomInBtn = MakeToolButton("+", "Phóng to");
        zoomInBtn.Click += (_, _) => ChangeZoom(0.1f);
        leftFlow.Controls.Add(zoomInBtn);

        var fitWidthBtn = MakeToolButton("Vừa chiều rộng", "Fit width");
        fitWidthBtn.Click += (_, _) => FitToWidth();
        leftFlow.Controls.Add(fitWidthBtn);

        var rightFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 8, 10, 8),
        };

        _ocrToolbarButton = MakeToolButton("OCR", "Bật/tắt OCR cho tài liệu (bản xem trước giao diện)");
        _ocrToolbarButton.Click += (_, _) => SetOcrOn(!_ocrOn);
        rightFlow.Controls.Add(_ocrToolbarButton);
        rightFlow.Controls.Add(MakeSeparator());

        var toggleLeftBtn = MakeToolButton("☰ Trang", "Ẩn/hiện danh sách trang");
        toggleLeftBtn.Click += (_, _) => SetLeftPanelOpen(!_leftOpen);
        rightFlow.Controls.Add(toggleLeftBtn);

        var toggleRightBtn = MakeToolButton("☰ Thuộc tính", "Ẩn/hiện bảng thuộc tính");
        toggleRightBtn.Click += (_, _) => SetRightPanelOpen(!_rightOpen);
        rightFlow.Controls.Add(toggleRightBtn);

        bar.Controls.Add(leftFlow);
        bar.Controls.Add(rightFlow);
        return bar;
    }

    private Guna2Button MakeToolButton(string text, string tooltip)
    {
        var btn = new Guna2Button
        {
            Text = text,
            AutoSize = true,
            Height = 34,
            Padding = new Padding(10, 0, 10, 0),
            Margin = new Padding(2, 0, 2, 0),
            Font = new Font("Segoe UI", 9f),
            ForeColor = RowLabelColor,
            FillColor = ToolbarBgColor,
            BorderThickness = 0,
            FocusedColor = Color.Transparent,
            HoverState = { FillColor = ColorTranslator.FromHtml("#EEF1F6"), ForeColor = TextColor },
            PressedColor = ColorTranslator.FromHtml("#E3E7F2"),
            BorderRadius = 8,
            Cursor = Cursors.Hand,
        };
        new ToolTip().SetToolTip(btn, tooltip);
        return btn;
    }

    /// <summary>Nút cho thao tác cấu trúc PDF (gộp/tách/nén...) chưa triển khai ở bước này.</summary>
    private Guna2Button MakeNotImplementedButton(string text, string tooltip)
    {
        var btn = MakeToolButton(text, tooltip);
        btn.Click += (_, _) => MessageBox.Show(
            this,
            $"\"{text}\" chưa được triển khai. Bước này mới nối PDFium để mở và xem PDF thật.",
            "Chưa hỗ trợ",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
        return btn;
    }

    private static Panel MakeSeparator() => new()
    {
        Width = 1,
        Height = 26,
        Margin = new Padding(6, 4, 6, 4),
        BackColor = BorderColor,
    };

    // ---------------------------------------------------------------
    // Body: sidebar trái (thumbnail) + viewer + panel phải (thuộc tính/OCR)
    // ---------------------------------------------------------------
    private Panel BuildBody()
    {
        var body = new Panel { Dock = DockStyle.Fill };

        _rightPanel = BuildRightPanel();
        _rightPanel.Dock = DockStyle.Right;
        body.Controls.Add(_rightPanel);

        _leftPanel = BuildLeftPanel();
        _leftPanel.Dock = DockStyle.Left;
        body.Controls.Add(_leftPanel);

        _viewerHost = BuildViewer();
        _viewerHost.Dock = DockStyle.Fill;
        body.Controls.Add(_viewerHost);

        return body;
    }

    private Guna2Panel BuildLeftPanel()
    {
        var panel = new Guna2Panel
        {
            Width = 176,
            BackColor = Color.White,
            BorderThickness = 0,
            Padding = new Padding(14, 12, 14, 12),
        };
        panel.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 1, BackColor = BorderColor });

        _thumbHeaderLabel = new Label
        {
            Text = "TRANG (0)",
            Dock = DockStyle.Top,
            Height = 22,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8f, FontStyle.Regular),
        };
        panel.Controls.Add(_thumbHeaderLabel);

        _thumbnailList = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.Transparent,
        };
        panel.Controls.Add(_thumbnailList);

        _emptyThumbLabel = new Label
        {
            Text = "Chưa có trang nào.",
            Dock = DockStyle.Top,
            Height = 40,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.5f),
        };
        panel.Controls.Add(_emptyThumbLabel);

        _thumbHeaderLabel.BringToFront();
        _emptyThumbLabel.BringToFront();
        return panel;
    }

    private void RebuildThumbnails()
    {
        foreach (var thumb in _thumbnails)
        {
            foreach (Control child in thumb.Controls)
            {
                if (child is PictureBox pb) pb.Image?.Dispose();
            }
            thumb.Dispose();
        }
        _thumbnails.Clear();
        _thumbnailList.Controls.Clear();

        _thumbHeaderLabel.Text = $"TRANG ({_pageCount})";

        if (_document == null || _pageCount == 0)
        {
            _emptyThumbLabel.Visible = true;
            return;
        }

        _emptyThumbLabel.Visible = false;
        for (int i = 1; i <= _pageCount; i++)
        {
            _thumbnailList.Controls.Add(MakeThumbnail(i));
        }
    }

    private Guna2Panel MakeThumbnail(int pageNumber)
    {
        var idx = pageNumber - 1;
        var sizePts = _document!.PageSizes[idx];
        const int thumbWidth = 148;
        int thumbHeight = Math.Max(80, (int)Math.Round(thumbWidth * (sizePts.Height / sizePts.Width)));
        var thumbImage = _document.Render(idx, thumbWidth, thumbHeight, BaseDpi, BaseDpi, false);

        var thumb = new Guna2Panel
        {
            Width = thumbWidth,
            Height = thumbHeight,
            Margin = new Padding(0, 0, 0, 10),
            BorderThickness = 2,
            BorderColor = pageNumber == _selectedPage ? AccentColor : BorderColor,
            BorderRadius = 6,
            BackColor = Color.White,
            Cursor = Cursors.Hand,
            Tag = pageNumber,
        };

        var picture = new PictureBox
        {
            Dock = DockStyle.Fill,
            Image = thumbImage,
            SizeMode = PictureBoxSizeMode.StretchImage,
            Cursor = Cursors.Hand,
        };

        var pageLabel = new Label
        {
            Text = pageNumber.ToString(),
            AutoSize = true,
            BackColor = Color.FromArgb(180, 255, 255, 255),
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 7.5f),
            Cursor = Cursors.Hand,
        };

        thumb.Controls.Add(picture);
        thumb.Controls.Add(pageLabel);
        pageLabel.BringToFront();
        pageLabel.Location = new Point(thumb.Width - pageLabel.PreferredWidth - 6, thumb.Height - pageLabel.PreferredHeight - 4);

        void Select() => SetSelectedPage(pageNumber);
        thumb.Click += (_, _) => Select();
        picture.Click += (_, _) => Select();
        pageLabel.Click += (_, _) => Select();

        _thumbnails.Add(thumb);
        return thumb;
    }

    private Panel BuildViewer()
    {
        var host = new Panel { BackColor = ViewerBgColor };

        _pageFrame = new Guna2Panel
        {
            BackColor = Color.White,
            BorderThickness = 0,
            Visible = false,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 14 },
        };
        _pageImage = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.StretchImage,
        };
        _pageFrame.Controls.Add(_pageImage);

        _emptyViewerLabel = new Label
        {
            Text = "Chưa mở tệp PDF nào.\nBấm \"Mở\" trên thanh công cụ để chọn tệp.",
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 10f),
        };

        host.Controls.Add(_pageFrame);
        host.Controls.Add(_emptyViewerLabel);
        host.Resize += (_, _) => CenterViewerContent();
        host.HandleCreated += (_, _) => CenterViewerContent();

        return host;
    }

    private void CenterViewerContent()
    {
        _pageFrame.Left = Math.Max(0, (_viewerHost.Width - _pageFrame.Width) / 2);
        _pageFrame.Top = Math.Max(0, (_viewerHost.Height - _pageFrame.Height) / 2);
        _emptyViewerLabel.Left = Math.Max(0, (_viewerHost.Width - _emptyViewerLabel.Width) / 2);
        _emptyViewerLabel.Top = Math.Max(0, (_viewerHost.Height - _emptyViewerLabel.Height) / 2);
    }

    private Guna2Panel BuildRightPanel()
    {
        var panel = new Guna2Panel
        {
            Width = 232,
            BackColor = Color.White,
            BorderThickness = 0,
            Padding = new Padding(14),
            AutoScroll = true,
        };
        panel.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 1, BackColor = BorderColor });

        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
        };

        stack.Controls.Add(SectionHeader("THUỘC TÍNH TÀI LIỆU"));
        _propFileName = PropertyRow("Tên tệp", "—");
        _propFileSize = PropertyRow("Kích thước", "—");
        _propPageCount = PropertyRow("Số trang", "—");
        _propCreated = PropertyRow("Ngày tạo", "—");
        stack.Controls.Add(_propFileName);
        stack.Controls.Add(_propFileSize);
        stack.Controls.Add(_propPageCount);
        stack.Controls.Add(_propCreated);
        stack.Controls.Add(new Panel { Width = 200, Height = 1, Margin = new Padding(0, 12, 0, 12), BackColor = BorderColor });

        var ocrHeaderRow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 8),
        };
        ocrHeaderRow.Controls.Add(new Label
        {
            Text = "OCR",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8f),
            Margin = new Padding(0, 6, 0, 0),
        });
        ocrHeaderRow.Controls.Add(new Panel { Width = 110, Height = 1 });
        _ocrSwitch = new Guna2ToggleSwitch
        {
            Width = 40,
            Height = 20,
            CheckedState = { FillColor = AccentColor },
            Margin = new Padding(0),
        };
        _ocrSwitch.CheckedChanged += (_, _) => SetOcrOn(_ocrSwitch.Checked);
        ocrHeaderRow.Controls.Add(_ocrSwitch);
        stack.Controls.Add(ocrHeaderRow);

        _ocrOptionsPanel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
        };
        _ocrDeskewCheck = OcrCheckRow("Khử nghiêng (deskew)");
        _ocrPerspectiveCheck = OcrCheckRow("Hiệu chỉnh phối cảnh");
        _ocrShadowCheck = OcrCheckRow("Khử bóng");
        _ocrBinarizeCheck = OcrCheckRow("Nhị phân hóa");
        _ocrOptionsPanel.Controls.Add(_ocrDeskewCheck);
        _ocrOptionsPanel.Controls.Add(_ocrPerspectiveCheck);
        _ocrOptionsPanel.Controls.Add(_ocrShadowCheck);
        _ocrOptionsPanel.Controls.Add(_ocrBinarizeCheck);

        var langRow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 8, 0, 4),
        };
        langRow.Controls.Add(new Label
        {
            Text = "Ngôn ngữ:",
            AutoSize = true,
            ForeColor = RowLabelColor,
            Font = new Font("Segoe UI", 8.5f),
            Margin = new Padding(0, 4, 6, 0),
        });
        _ocrLanguageCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 130,
            Font = new Font("Segoe UI", 8.5f),
        };
        _ocrLanguageCombo.Items.AddRange(new object[] { "Tiếng Việt (vie)", "Tiếng Anh (eng)" });
        _ocrLanguageCombo.SelectedIndex = 0;
        langRow.Controls.Add(_ocrLanguageCombo);
        _ocrOptionsPanel.Controls.Add(langRow);

        var runOcrBtn = new Button { Text = "Nhận dạng trang này", AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        runOcrBtn.Click += (_, _) => RunOcrOnCurrentPage();
        _ocrOptionsPanel.Controls.Add(runOcrBtn);

        var makeSearchableBtn = new Button { Text = "Tạo PDF có thể tìm kiếm...", AutoSize = true, Margin = new Padding(0, 2, 0, 8) };
        makeSearchableBtn.Click += (_, _) => CreateSearchablePdf();
        _ocrOptionsPanel.Controls.Add(makeSearchableBtn);
        stack.Controls.Add(_ocrOptionsPanel);

        _ocrOffLabel = new Label
        {
            Text = "Chưa bật OCR cho tài liệu này.",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.5f),
        };
        stack.Controls.Add(_ocrOffLabel);

        panel.Controls.Add(stack);
        return panel;
    }

    private static Label SectionHeader(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = MutedTextColor,
        Font = new Font("Segoe UI", 8f),
        Margin = new Padding(0, 0, 0, 6),
    };

    /// <summary>Một dòng "nhãn: giá trị" trong panel thuộc tính; giữ lại Label giá trị để cập nhật sau.</summary>
    private sealed class PropertyRowPanel : Panel
    {
        public Label ValueLabel = null!;
    }

    private static PropertyRowPanel PropertyRow(string label, string value)
    {
        var row = new PropertyRowPanel { Width = PropertyRowWidth, Height = 20, Margin = new Padding(0, 3, 0, 3) };

        var labelCtrl = new Label
        {
            Text = label,
            AutoSize = true,
            ForeColor = RowLabelColor,
            Font = new Font("Segoe UI", 8.5f),
            Location = new Point(0, 2),
        };
        var valueCtrl = new Label
        {
            Text = value,
            AutoSize = true,
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Location = new Point(0, 2),
        };
        row.Controls.Add(labelCtrl);
        row.Controls.Add(valueCtrl);
        valueCtrl.Left = Math.Max(labelCtrl.Right + 6, PropertyRowWidth - valueCtrl.PreferredWidth);
        row.ValueLabel = valueCtrl;
        return row;
    }

    private static void SetPropertyValue(PropertyRowPanel row, string value)
    {
        row.ValueLabel.Text = value;
        row.ValueLabel.Left = PropertyRowWidth - row.ValueLabel.PreferredWidth;
    }

    private Guna2CheckBox OcrCheckRow(string text) => new()
    {
        Text = text,
        Checked = true,
        AutoSize = true,
        Font = new Font("Segoe UI", 8.5f),
        ForeColor = RowLabelColor,
        CheckedState = { BorderColor = AccentColor, FillColor = AccentColor },
        Margin = new Padding(0, 3, 0, 3),
    };

    // ---------------------------------------------------------------
    // Status bar
    // ---------------------------------------------------------------
    private Guna2Panel BuildStatusBar()
    {
        var bar = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            Height = 26,
            BackColor = DarkBarColor,
            BorderThickness = 0,
        };

        _statusPageLabel = new Label
        {
            Dock = DockStyle.Left,
            AutoSize = false,
            Width = 160,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = ColorTranslator.FromHtml("#B8BCCB"),
            Font = new Font("Segoe UI", 8.5f),
            Padding = new Padding(14, 0, 0, 0),
        };

        var rightFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 14, 0),
        };

        Label MakeStatusLabel(string text) => new()
        {
            Text = text,
            AutoSize = true,
            ForeColor = ColorTranslator.FromHtml("#B8BCCB"),
            Font = new Font("Segoe UI", 8.5f),
            Margin = new Padding(0, 2, 18, 0),
        };

        _statusZoomLabel = MakeStatusLabel("100%");
        var engineLabel = MakeStatusLabel("PDFium • Nét ở mọi mức zoom");
        _statusSizeLabel = MakeStatusLabel("—");
        rightFlow.Controls.Add(_statusZoomLabel);
        rightFlow.Controls.Add(engineLabel);
        rightFlow.Controls.Add(_statusSizeLabel);

        bar.Controls.Add(rightFlow);
        bar.Controls.Add(_statusPageLabel);
        return bar;
    }

    // ---------------------------------------------------------------
    // Mở tệp / render trang bằng PDFium
    // ---------------------------------------------------------------
    private void OpenFile()
    {
        using var dlg = new OpenFileDialog { Filter = "Tệp PDF (*.pdf)|*.pdf", Title = "Mở tệp PDF" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        LoadDocument(dlg.FileName);
    }

    private void LoadDocument(string path)
    {
        try
        {
            var existingIndex = _tabs.FindIndex(t => string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                ActivateTab(existingIndex);
                AddRecentFile(path);
                return;
            }

            var doc = LoadPdfWithPasswordRetry(path);
            if (doc == null) return;

            SyncActiveTabFields();

            var tab = new DocTab
            {
                Document = doc,
                FilePath = path,
                PageCount = doc.PageCount,
                SelectedPage = doc.PageCount > 0 ? 1 : 0,
                Zoom = 1f,
                Rotation = PdfRotation.Rotate0,
            };
            _tabs.Add(tab);
            _activeTabIndex = _tabs.Count - 1;

            _document = tab.Document;
            _filePath = tab.FilePath;
            _pageCount = tab.PageCount;
            _selectedPage = tab.SelectedPage;
            _rotation = tab.Rotation;
            _zoom = tab.Zoom;
            _ocrTextCache.Clear();

            RebuildTabStrip();
            RebuildThumbnails();
            RenderCurrentPage();
            UpdateDocumentProperties();
            UpdateStatusBar();
            Text = $"PDF-lite Tool — {Path.GetFileName(path)}";
            AddRecentFile(path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không mở được tệp PDF:\n{ex.Message}", "Lỗi mở tệp", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private PdfDocument? LoadPdfWithPasswordRetry(string path)
    {
        try
        {
            return PdfDocument.Load(path);
        }
        catch (PdfException ex) when (ex.Error == PdfError.PasswordProtected)
        {
            string? errorMessage = null;
            while (true)
            {
                var password = PromptForOpenPassword(Path.GetFileName(path), errorMessage);
                if (password == null) return null;

                try
                {
                    return PdfDocument.Load(path, password);
                }
                catch (PdfException retryEx) when (retryEx.Error == PdfError.PasswordProtected)
                {
                    errorMessage = "Mật khẩu không đúng. Vui lòng thử lại.";
                }
            }
        }
    }

    private string? PromptForOpenPassword(string fileName, string? errorMessage)
    {
        using var dlg = new Form
        {
            Text = "Tệp PDF có mật khẩu",
            Width = 380,
            Height = errorMessage == null ? 180 : 210,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16) };
        layout.Controls.Add(new Label { Text = $"Tệp \"{fileName}\" được bảo vệ bằng mật khẩu.\nNhập mật khẩu để mở:", AutoSize = true, Margin = new Padding(0, 0, 0, 8) });
        var passwordBox = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true, Margin = new Padding(0, 0, 0, 8) };
        layout.Controls.Add(passwordBox);
        if (errorMessage != null)
        {
            layout.Controls.Add(new Label { Text = errorMessage, AutoSize = true, ForeColor = Color.Firebrick, Margin = new Padding(0, 0, 0, 8) });
        }

        var buttonPanel = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel };
        var okBtn = new Button { Text = "Mở tệp", DialogResult = DialogResult.OK };
        buttonPanel.Controls.Add(cancelBtn);
        buttonPanel.Controls.Add(okBtn);
        layout.Controls.Add(buttonPanel);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        return dlg.ShowDialog(this) == DialogResult.OK ? passwordBox.Text : null;
    }

    private void ConvertImagesToPdf()
    {
        using var openDlg = new OpenFileDialog
        {
            Filter = "Tệp ảnh (*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif",
            Title = "Chọn ảnh cần chuyển thành PDF (theo đúng thứ tự)",
            Multiselect = true,
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK) return;
        if (openDlg.FileNames.Length == 0) return;

        var orderedPaths = PromptForImageOrder(openDlg.FileNames);
        if (orderedPaths == null) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF",
            FileName = "anh_sang_pdf.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var output = new SharpPdfDocument();
            foreach (var imgPath in orderedPaths)
            {
                using var img = XImage.FromFile(imgPath);
                var page = output.AddPage();
                page.Width = XUnit.FromPoint(img.PointWidth);
                page.Height = XUnit.FromPoint(img.PointHeight);
                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawImage(img, 0, 0, page.Width.Point, page.Height.Point);
            }
            output.Save(saveDlg.FileName);

            MessageBox.Show(this, $"Đã tạo PDF từ {orderedPaths.Length} ảnh:\n{saveDlg.FileName}", "Hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Chuyển ảnh sang PDF thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private string[]? PromptForImageOrder(string[] filePaths)
    {
        var items = new List<string>(filePaths);

        using var dlg = new Form
        {
            Text = "Xem trước và sắp xếp ảnh",
            Width = 720,
            Height = 520,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var listBox = new ListBox
        {
            Dock = DockStyle.Left,
            Width = 260,
            IntegralHeight = false,
        };

        var previewBox = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Black,
        };

        void UpdatePreview()
        {
            previewBox.Image?.Dispose();
            previewBox.Image = null;
            if (listBox.SelectedIndex >= 0 && listBox.SelectedIndex < items.Count)
            {
                try { previewBox.Image = Image.FromFile(items[listBox.SelectedIndex]); }
                catch { /* bỏ qua nếu không đọc được ảnh để xem trước */ }
            }
        }

        void RefreshList(int selectIndex)
        {
            listBox.Items.Clear();
            foreach (var path in items) listBox.Items.Add(Path.GetFileName(path));
            if (items.Count > 0) listBox.SelectedIndex = Math.Max(0, Math.Min(selectIndex, items.Count - 1));
        }

        listBox.SelectedIndexChanged += (_, _) => UpdatePreview();

        var buttonColumn = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 120,
            FlowDirection = FlowDirection.TopDown,
            Padding = new Padding(8),
        };
        var upBtn = new Button { Text = "↑ Lên", Width = 100 };
        var downBtn = new Button { Text = "↓ Xuống", Width = 100, Margin = new Padding(0, 8, 0, 0) };
        var removeBtn = new Button { Text = "Xoá", Width = 100, Margin = new Padding(0, 8, 0, 0) };
        upBtn.Click += (_, _) =>
        {
            var i = listBox.SelectedIndex;
            if (i > 0)
            {
                (items[i - 1], items[i]) = (items[i], items[i - 1]);
                RefreshList(i - 1);
            }
        };
        downBtn.Click += (_, _) =>
        {
            var i = listBox.SelectedIndex;
            if (i >= 0 && i < items.Count - 1)
            {
                (items[i + 1], items[i]) = (items[i], items[i + 1]);
                RefreshList(i + 1);
            }
        };
        removeBtn.Click += (_, _) =>
        {
            var i = listBox.SelectedIndex;
            if (i < 0) return;
            if (items.Count <= 1)
            {
                MessageBox.Show(dlg, "Phải còn ít nhất 1 ảnh.", "Xem trước ảnh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            items.RemoveAt(i);
            RefreshList(Math.Min(i, items.Count - 1));
        };
        buttonColumn.Controls.Add(upBtn);
        buttonColumn.Controls.Add(downBtn);
        buttonColumn.Controls.Add(removeBtn);

        var bottomPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8),
        };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel };
        var okBtn = new Button { Text = "Tạo PDF", DialogResult = DialogResult.OK };
        bottomPanel.Controls.Add(cancelBtn);
        bottomPanel.Controls.Add(okBtn);

        dlg.Controls.Add(previewBox);
        dlg.Controls.Add(buttonColumn);
        dlg.Controls.Add(listBox);
        dlg.Controls.Add(bottomPanel);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        RefreshList(0);

        try
        {
            var result = dlg.ShowDialog(this);
            return result == DialogResult.OK ? items.ToArray() : null;
        }
        finally
        {
            previewBox.Image?.Dispose();
        }
    }

    private void MergePdfFiles()
    {
        using var openDlg = new OpenFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Chọn các tệp PDF cần gộp (theo đúng thứ tự)",
            Multiselect = true,
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK) return;
        if (openDlg.FileNames.Length < 2)
        {
            MessageBox.Show(this, "Hãy chọn từ 2 tệp PDF trở lên để gộp.", "Gộp PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã gộp",
            FileName = "gop.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var output = new SharpPdfDocument();
            foreach (var path in openDlg.FileNames)
            {
                using var input = SharpPdfReader.Open(path, SharpPdfOpenMode.Import);
                foreach (var page in input.Pages)
                {
                    output.AddPage(page);
                }
            }
            output.Save(saveDlg.FileName);

            MessageBox.Show(this, $"Đã gộp {openDlg.FileNames.Length} tệp thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Gộp PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Gộp PDF thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SplitCurrentDocument()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi tách trang.", "Tách trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var folderDlg = new FolderBrowserDialog
        {
            Description = "Chọn thư mục để lưu các trang đã tách",
        };
        if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var baseName = Path.GetFileNameWithoutExtension(_filePath);
            using var input = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            int digits = _pageCount.ToString().Length;

            for (int i = 0; i < input.PageCount; i++)
            {
                using var single = new SharpPdfDocument();
                single.AddPage(input.Pages[i]);
                var outPath = Path.Combine(folderDlg.SelectedPath, $"{baseName}_trang{(i + 1).ToString().PadLeft(digits, '0')}.pdf");
                single.Save(outPath);
            }

            MessageBox.Show(this, $"Đã tách {input.PageCount} trang vào thư mục:\n{folderDlg.SelectedPath}", "Tách trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Tách trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Hộp thoại nhập một dòng văn bản, dùng cho watermark/khoảng trang.</summary>
    private string? PromptInput(string title, string label, string defaultValue)
    {
        using var dlg = new Form
        {
            Width = 420,
            Height = 150,
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        var lbl = new Label { Left = 12, Top = 15, Width = 380, Text = label };
        var txt = new TextBox { Left = 12, Top = 40, Width = 380, Text = defaultValue };
        var okBtn = new Button { Text = "OK", Left = 228, Width = 75, Top = 72, DialogResult = DialogResult.OK };
        var cancelBtn = new Button { Text = "Hủy", Left = 315, Width = 75, Top = 72, DialogResult = DialogResult.Cancel };
        dlg.Controls.Add(lbl);
        dlg.Controls.Add(txt);
        dlg.Controls.Add(okBtn);
        dlg.Controls.Add(cancelBtn);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        return dlg.ShowDialog(this) == DialogResult.OK ? txt.Text : null;
    }

    /// <summary>Phân tích chuỗi khoảng trang kiểu "1-3,5,7-8" thành danh sách số trang (1-based).</summary>
    private static List<int> ParsePageRanges(string input, int maxPage)
    {
        var result = new List<int>();
        var tokens = input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) throw new FormatException("Chưa nhập số trang nào.");

        foreach (var token in tokens)
        {
            if (token.Contains('-'))
            {
                var parts = token.Split('-', 2);
                if (!int.TryParse(parts[0].Trim(), out var a) || !int.TryParse(parts[1].Trim(), out var b))
                    throw new FormatException($"Khoảng trang không hợp lệ: \"{token}\".");
                if (a > b) (a, b) = (b, a);
                for (int p = a; p <= b; p++) result.Add(p);
            }
            else
            {
                if (!int.TryParse(token, out var p))
                    throw new FormatException($"Số trang không hợp lệ: \"{token}\".");
                result.Add(p);
            }
        }

        foreach (var p in result)
        {
            if (p < 1 || p > maxPage)
                throw new FormatException($"Trang {p} không hợp lệ (tài liệu có {maxPage} trang).");
        }

        return result.Distinct().ToList();
    }

    private void ExtractPages()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi trích trang.", "Trích trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var input = PromptInput("Trích trang", $"Nhập số trang cần trích (1-{_pageCount}), ví dụ: 1-3,5", _selectedPage.ToString());
        if (string.IsNullOrWhiteSpace(input)) return;

        List<int> pages;
        try
        {
            pages = ParsePageRanges(input, _pageCount);
        }
        catch (FormatException ex)
        {
            MessageBox.Show(this, ex.Message, "Trích trang", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu trang đã trích",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_trich.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var output = new SharpPdfDocument();
            foreach (var p in pages)
            {
                output.AddPage(src.Pages[p - 1]);
            }
            output.Save(saveDlg.FileName);

            MessageBox.Show(this, $"Đã trích {pages.Count} trang vào \"{Path.GetFileName(saveDlg.FileName)}\".", "Trích trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Trích trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveCurrentDocument()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Chưa có tệp nào để lưu.", "Lưu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF",
            FileName = Path.GetFileName(_filePath),
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            int rotationDelta = (int)_rotation * 90;
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var output = new SharpPdfDocument();
            foreach (var srcPage in src.Pages)
            {
                var newPage = output.AddPage(srcPage);
                if (rotationDelta != 0)
                {
                    newPage.Rotate = (newPage.Rotate + rotationDelta) % 360;
                }
            }
            output.Save(saveDlg.FileName);

            MessageBox.Show(this, $"Đã lưu \"{Path.GetFileName(saveDlg.FileName)}\".", "Lưu", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Lưu tệp thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void AddWatermark()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chèn watermark.", "Watermark", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var text = PromptInput("Watermark", "Nhập nội dung watermark:", "CONFIDENTIAL");
        if (string.IsNullOrWhiteSpace(text)) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp đã chèn watermark",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_watermark.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            var font = new XFont("Segoe UI", 54, XFontStyleEx.Bold);
            var brush = new XSolidBrush(XColor.FromArgb(60, 120, 120, 120));

            foreach (var page in src.Pages)
            {
                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                gfx.TranslateTransform(page.Width.Point / 2, page.Height.Point / 2);
                gfx.RotateTransform(-45);
                var size = gfx.MeasureString(text, font);
                gfx.DrawString(text, font, brush, -size.Width / 2, -size.Height / 2);
            }

            src.Save(saveDlg.FileName);
            MessageBox.Show(this, $"Đã chèn watermark vào \"{Path.GetFileName(saveDlg.FileName)}\".", "Watermark", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Chèn watermark thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void CompressPdf()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi nén.", "Nén PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var quality = PromptForImageQuality();
        if (quality == null) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp đã nén",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_nen.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            src.Options.CompressContentStreams = true;
            src.Options.NoCompression = false;

            var imagesRecompressed = 0;
            foreach (var page in src.Pages)
            {
                var resources = page.Elements.GetDictionary("/Resources");
                var xObjects = resources?.Elements.GetDictionary("/XObject");
                if (xObjects == null) continue;

                foreach (var key in xObjects.Elements.Keys.ToList())
                {
                    var xObject = xObjects.Elements.GetDictionary(key);
                    if (xObject == null || !IsJpegImage(xObject)) continue;

                    var original = xObject.Stream.Value;
                    var recompressed = RecompressJpeg(original, quality.Value);
                    if (recompressed != null && recompressed.Length < original.Length)
                    {
                        xObject.Stream.Value = recompressed;
                        xObject.Elements.SetInteger("/Length", recompressed.Length);
                        imagesRecompressed++;
                    }
                }
            }

            src.Save(saveDlg.FileName);

            var before = new FileInfo(_filePath).Length;
            var after = new FileInfo(saveDlg.FileName).Length;
            var imageNote = imagesRecompressed > 0
                ? $" Đã nén lại {imagesRecompressed} ảnh JPEG với chất lượng {quality}%."
                : " Không tìm thấy ảnh JPEG nào để nén sâu hơn (ảnh PNG/bitmap chưa được hỗ trợ nén sâu).";
            MessageBox.Show(
                this,
                $"Đã lưu bản nén: {FormatFileSize(before)} → {FormatFileSize(after)}.\n{imageNote}",
                "Nén PDF",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Nén PDF thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static bool IsJpegImage(PdfSharp.Pdf.PdfDictionary xObject)
    {
        if (xObject.Elements.GetName("/Subtype") != "/Image") return false;
        return xObject.Elements.GetName("/Filter") == "/DCTDecode";
    }

    private static byte[]? RecompressJpeg(byte[] original, int quality)
    {
        try
        {
            using var inputStream = new MemoryStream(original);
            using var image = Image.FromStream(inputStream);
            var jpegEncoder = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
            if (jpegEncoder == null) return null;

            using var encoderParams = new EncoderParameters(1);
            encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
            using var outputStream = new MemoryStream();
            image.Save(outputStream, jpegEncoder, encoderParams);
            return outputStream.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private int? PromptForImageQuality()
    {
        using var dlg = new Form
        {
            Text = "Nén PDF",
            Width = 400,
            Height = 200,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16) };
        layout.Controls.Add(new Label
        {
            Text = "Chất lượng ảnh JPEG sau khi nén (10–95%):\nGiá trị càng thấp, dung lượng càng giảm nhưng ảnh càng mờ hơn.",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
        });
        var qualityUpDown = new NumericUpDown
        {
            Minimum = 10,
            Maximum = 95,
            Value = 60,
            Width = 100,
            Margin = new Padding(0, 0, 0, 12),
        };
        layout.Controls.Add(qualityUpDown);

        var buttonPanel = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel };
        var okBtn = new Button { Text = "Nén PDF", DialogResult = DialogResult.OK };
        buttonPanel.Controls.Add(cancelBtn);
        buttonPanel.Controls.Add(okBtn);
        layout.Controls.Add(buttonPanel);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        return dlg.ShowDialog(this) == DialogResult.OK ? (int)qualityUpDown.Value : null;
    }

    private void EncryptPdf()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi đặt mật khẩu.", "Mật khẩu PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var password = PromptForPassword();
        if (string.IsNullOrEmpty(password)) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã đặt mật khẩu",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_co_mat_khau.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            doc.SecuritySettings.UserPassword = password;
            doc.SecuritySettings.OwnerPassword = password;
            doc.Save(saveDlg.FileName);

            MessageBox.Show(this, $"Đã tạo PDF có mật khẩu:\n{saveDlg.FileName}", "Hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Đặt mật khẩu thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Hộp thoại nhỏ yêu cầu nhập + xác nhận mật khẩu. Trả về null nếu người dùng huỷ hoặc nhập không hợp lệ.</summary>
    private string? PromptForPassword()
    {
        using var dlg = new Form
        {
            Text = "Đặt mật khẩu PDF",
            Width = 360,
            Height = 220,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16) };
        layout.Controls.Add(new Label { Text = "Mật khẩu mở tệp:", AutoSize = true });
        var passwordBox = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true, Margin = new Padding(0, 4, 0, 12) };
        layout.Controls.Add(passwordBox);
        layout.Controls.Add(new Label { Text = "Xác nhận mật khẩu:", AutoSize = true });
        var confirmBox = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true, Margin = new Padding(0, 4, 0, 12) };
        layout.Controls.Add(confirmBox);

        var buttonPanel = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel };
        var okBtn = new Button { Text = "Đặt mật khẩu", DialogResult = DialogResult.OK };
        buttonPanel.Controls.Add(cancelBtn);
        buttonPanel.Controls.Add(okBtn);
        layout.Controls.Add(buttonPanel);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        while (true)
        {
            if (dlg.ShowDialog(this) != DialogResult.OK) return null;

            if (string.IsNullOrEmpty(passwordBox.Text))
            {
                MessageBox.Show(this, "Mật khẩu không được để trống.", "Mật khẩu PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                continue;
            }
            if (passwordBox.Text != confirmBox.Text)
            {
                MessageBox.Show(this, "Hai mật khẩu không khớp.", "Mật khẩu PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                confirmBox.Clear();
                continue;
            }
            return passwordBox.Text;
        }
    }

    private void PrintCurrentDocument()
    {
        if (_document == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi in.", "In tài liệu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var printDoc = _document.CreatePrintDocument(PdfPrintMode.CutMargin);

        using var printDlg = new PrintDialog
        {
            Document = printDoc,
            AllowSomePages = true,
            UseEXDialog = true,
        };
        if (printDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            // PrintPreviewDialog có sẵn nút "In" trên thanh công cụ của nó, dùng luôn
            // printDoc với PrinterSettings đã chọn ở PrintDialog phía trên.
            using var previewDlg = new PrintPreviewDialog
            {
                Document = printDoc,
                Width = 900,
                Height = 700,
                StartPosition = FormStartPosition.CenterParent,
            };
            previewDlg.ShowDialog(this);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"In tài liệu thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RunOcrOnCurrentPage()
    {
        if (_document == null || _selectedPage < 1 || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF và chọn trang trước khi nhận dạng.", "OCR", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_ocrTextCache.TryGetValue(_selectedPage, out var cachedText))
        {
            ShowOcrResultDialog(_selectedPage, cachedText, null);
            return;
        }

        var langLabel = _ocrLanguageCombo.SelectedItem?.ToString() ?? "vie";
        var langCode = langLabel.Contains("eng") ? "eng" : "vie";
        var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");

        if (!File.Exists(Path.Combine(tessdataPath, $"{langCode}.traineddata")))
        {
            MessageBox.Show(this, $"Thiếu dữ liệu ngôn ngữ OCR ({langCode}.traineddata) trong thư mục \"tessdata\" cạnh tệp chạy.", "OCR", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        Cursor = Cursors.WaitCursor;
        string? tempImagePath = null;
        try
        {
            var idx = _selectedPage - 1;
            var sizePts = _document.PageSizes[idx];
            const float ocrDpi = 300f;
            int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * ocrDpi));
            int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * ocrDpi));
            using var renderImage = _document.Render(idx, w, h, ocrDpi, ocrDpi, _rotation, PdfRenderFlags.Annotations);

            tempImagePath = Path.Combine(Path.GetTempPath(), $"pdflitetool_ocr_{Guid.NewGuid():N}.png");
            renderImage.Save(tempImagePath, System.Drawing.Imaging.ImageFormat.Png);

            PreprocessImageForOcr(tempImagePath);

            using var engine = new TesseractEngine(tessdataPath, langCode, EngineMode.Default);
            using var pix = Pix.LoadFromFile(tempImagePath);
            using var ocrPage = engine.Process(pix);
            var text = ocrPage.GetText();
            var confidence = ocrPage.GetMeanConfidence();

            _ocrTextCache[_selectedPage] = text;
            ShowOcrResultDialog(_selectedPage, text, confidence);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Nhận dạng văn bản thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
            if (tempImagePath != null && File.Exists(tempImagePath))
            {
                try { File.Delete(tempImagePath); } catch { /* best effort dọn file tạm */ }
            }
        }
    }

    /// <summary>OCR toàn bộ tài liệu rồi nhúng lớp text ẩn (có thể chọn/tìm kiếm) đè lên từng trang gốc, lưu thành tệp PDF mới.</summary>
    private void CreateSearchablePdf()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi tạo PDF có thể tìm kiếm.", "OCR", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var langLabel = _ocrLanguageCombo.SelectedItem?.ToString() ?? "vie";
        var langCode = langLabel.Contains("eng") ? "eng" : "vie";
        var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        if (!File.Exists(Path.Combine(tessdataPath, $"{langCode}.traineddata")))
        {
            MessageBox.Show(this, $"Thiếu dữ liệu ngôn ngữ OCR ({langCode}.traineddata) trong thư mục \"tessdata\" cạnh tệp chạy.", "OCR", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_tim_kiem_duoc.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;
        var outPath = saveDlg.FileName;

        var statusLabel = new Label { Dock = DockStyle.Top, Height = 30, Text = "Đang chuẩn bị...", TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 12, 0) };
        var progressBar = new Guna2ProgressBar { Dock = DockStyle.Top, Height = 24, Minimum = 0, Maximum = Math.Max(1, _pageCount), Margin = new Padding(12) };
        using var progressForm = new Form
        {
            Text = "Đang tạo PDF có thể tìm kiếm...",
            Width = 420,
            Height = 150,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ControlBox = false,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        var contentPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        contentPanel.Controls.Add(progressBar);
        contentPanel.Controls.Add(statusLabel);
        progressForm.Controls.Add(contentPanel);

        Exception? workError = null;
        var pageCount = _pageCount;
        var pdfiumDoc = _document;
        var srcPath = _filePath;

        progressForm.Shown += (_, _) => Task.Run(() =>
        {
            try
            {
                var perPageWords = new List<(string Text, int Left, int Top, int Right, int Bottom)>[pageCount];
                using (var engine = new TesseractEngine(tessdataPath, langCode, EngineMode.Default))
                {
                    for (int i = 0; i < pageCount; i++)
                    {
                        int pageNo = i + 1;
                        progressForm.Invoke(() => { statusLabel.Text = $"Đang nhận dạng trang {pageNo}/{pageCount}..."; progressBar.Value = i; });

                        var sizePts = pdfiumDoc.PageSizes[i];
                        const float ocrDpi = 300f;
                        int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * ocrDpi));
                        int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * ocrDpi));
                        var tempPng = Path.Combine(Path.GetTempPath(), $"pdflitetool_searchable_{Guid.NewGuid():N}.png");
                        try
                        {
                            using (var renderImage = pdfiumDoc.Render(i, w, h, ocrDpi, ocrDpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations))
                                renderImage.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);

                            var words = new List<(string Text, int Left, int Top, int Right, int Bottom)>();
                            using (var pix = Pix.LoadFromFile(tempPng))
                            using (var ocrPage = engine.Process(pix))
                            using (var iter = ocrPage.GetIterator())
                            {
                                iter.Begin();
                                do
                                {
                                    if (iter.TryGetBoundingBox(PageIteratorLevel.Word, out var rect))
                                    {
                                        var text = iter.GetText(PageIteratorLevel.Word)?.Trim();
                                        if (!string.IsNullOrEmpty(text))
                                            words.Add((text, rect.X1, rect.Y1, rect.X2, rect.Y2));
                                    }
                                } while (iter.Next(PageIteratorLevel.Word));
                            }
                            perPageWords[i] = words;
                        }
                        finally
                        {
                            if (File.Exists(tempPng)) { try { File.Delete(tempPng); } catch { /* best effort */ } }
                        }
                    }
                }

                progressForm.Invoke(() => { statusLabel.Text = "Đang ghi tệp PDF..."; progressBar.Value = progressBar.Maximum; });

                using var outDoc = SharpPdfReader.Open(srcPath, SharpPdfOpenMode.Modify);
                var invisibleBrush = new XSolidBrush(XColor.FromArgb(0, 0, 0, 0));
                const double pxToPt = 72.0 / 300.0;
                for (int i = 0; i < outDoc.PageCount && i < pageCount; i++)
                {
                    var pdfPage = outDoc.Pages[i];
                    using var gfx = XGraphics.FromPdfPage(pdfPage, XGraphicsPdfPageOptions.Append);
                    foreach (var wd in perPageWords[i] ?? new List<(string Text, int Left, int Top, int Right, int Bottom)>())
                    {
                        double leftPt = wd.Left * pxToPt;
                        double topPt = wd.Top * pxToPt;
                        double widthPt = (wd.Right - wd.Left) * pxToPt;
                        double heightPt = (wd.Bottom - wd.Top) * pxToPt;
                        if (widthPt <= 0 || heightPt <= 0) continue;
                        var rect = new XRect(leftPt, topPt, widthPt, heightPt);
                        double fontSize = Math.Clamp(heightPt * 0.85, 4, 72);
                        var font = new XFont("Segoe UI", fontSize);
                        gfx.DrawString(wd.Text, font, invisibleBrush, rect, XStringFormats.TopLeft);
                    }
                }
                outDoc.Save(outPath);
            }
            catch (Exception ex)
            {
                workError = ex;
            }
            finally
            {
                progressForm.Invoke(progressForm.Close);
            }
        });

        progressForm.ShowDialog(this);

        if (workError != null)
        {
            MessageBox.Show(this, $"Tạo PDF có thể tìm kiếm thất bại:\n{workError.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var openResult = MessageBox.Show(this, $"Đã tạo PDF có thể tìm kiếm:\n{outPath}\n\nMở tệp này ngay?", "Hoàn tất", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (openResult == DialogResult.Yes)
            LoadDocument(outPath);
    }

    /// <summary>Áp các bước tiền xử lý ảnh (nếu được tick) trực tiếp lên tệp PNG tại chỗ, trước khi đưa vào Tesseract.</summary>
    private void PreprocessImageForOcr(string imagePath)
    {
        bool shadow = _ocrShadowCheck.Checked;
        bool deskew = _ocrDeskewCheck.Checked;
        bool perspective = _ocrPerspectiveCheck.Checked;
        bool binarize = _ocrBinarizeCheck.Checked;
        if (!shadow && !deskew && !perspective && !binarize) return;

        using var src = Cv.Cv2.ImRead(imagePath, Cv.ImreadModes.Color);
        if (src.Empty()) return;

        using var working = src.Clone();

        if (perspective)
        {
            var quad = FindPageQuad(working);
            if (quad != null)
            {
                using var warped = WarpToQuad(working, quad);
                warped.CopyTo(working);
            }
        }

        using var gray = new CvMat();
        Cv.Cv2.CvtColor(working, gray, Cv.ColorConversionCodes.BGR2GRAY);
        CvMat current = gray;

        CvMat? shadowResult = null;
        if (shadow)
        {
            shadowResult = RemoveShadow(current);
            current = shadowResult;
        }

        CvMat? deskewResult = null;
        if (deskew)
        {
            double angle = DetectSkewAngle(current);
            if (Math.Abs(angle) > 0.1)
            {
                deskewResult = new CvMat();
                var center = new Cv.Point2f(current.Width / 2f, current.Height / 2f);
                using var rotMat = Cv.Cv2.GetRotationMatrix2D(center, angle, 1.0);
                Cv.Cv2.WarpAffine(current, deskewResult, rotMat, current.Size(), Cv.InterpolationFlags.Cubic, Cv.BorderTypes.Replicate, Cv.Scalar.White);
                current = deskewResult;
            }
        }

        CvMat? binResult = null;
        if (binarize)
        {
            binResult = new CvMat();
            Cv.Cv2.AdaptiveThreshold(current, binResult, 255, Cv.AdaptiveThresholdTypes.GaussianC, Cv.ThresholdTypes.Binary, 31, 15);
            current = binResult;
        }

        Cv.Cv2.ImWrite(imagePath, current);

        shadowResult?.Dispose();
        deskewResult?.Dispose();
        binResult?.Dispose();
    }

    private static double DetectSkewAngle(CvMat grayImg)
    {
        using var edges = new CvMat();
        Cv.Cv2.Canny(grayImg, edges, 50, 150, 3, true);
        var lines = Cv.Cv2.HoughLinesP(edges, 1, Math.PI / 180, threshold: 150, minLineLength: grayImg.Width / 4, maxLineGap: 20);
        if (lines.Length == 0) return 0;

        var angles = new List<double>();
        foreach (var l in lines)
        {
            double dx = l.P2.X - l.P1.X;
            double dy = l.P2.Y - l.P1.Y;
            double ang = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            if (Math.Abs(ang) < 20) angles.Add(ang);
        }
        if (angles.Count == 0) return 0;
        angles.Sort();
        return angles[angles.Count / 2];
    }

    private static CvMat RemoveShadow(CvMat gray)
    {
        using var dilated = new CvMat();
        using var kernel = Cv.Cv2.GetStructuringElement(Cv.MorphShapes.Ellipse, new Cv.Size(15, 15));
        Cv.Cv2.Dilate(gray, dilated, kernel);
        using var bg = new CvMat();
        Cv.Cv2.MedianBlur(dilated, bg, 21);
        var diff = new CvMat();
        Cv.Cv2.Absdiff(gray, bg, diff);
        Cv.Cv2.BitwiseNot(diff, diff);
        var result = new CvMat();
        Cv.Cv2.Normalize(diff, result, 0, 255, Cv.NormTypes.MinMax);
        diff.Dispose();
        return result;
    }

    private static Cv.Point2f[]? FindPageQuad(CvMat colorImg)
    {
        using var gray = new CvMat();
        Cv.Cv2.CvtColor(colorImg, gray, Cv.ColorConversionCodes.BGR2GRAY);
        Cv.Cv2.GaussianBlur(gray, gray, new Cv.Size(5, 5), 0);
        using var edges = new CvMat();
        Cv.Cv2.Canny(gray, edges, 50, 150);
        Cv.Cv2.FindContours(edges, out Cv.Point[][] contours, out _, Cv.RetrievalModes.List, Cv.ContourApproximationModes.ApproxSimple);

        double imgArea = colorImg.Width * (double)colorImg.Height;
        Cv.Point[]? best = null;
        double bestArea = 0;
        foreach (var c in contours)
        {
            double area = Cv.Cv2.ContourArea(c);
            if (area < imgArea * 0.5 || area >= imgArea * 0.98) continue;
            double peri = Cv.Cv2.ArcLength(c, true);
            var approx = Cv.Cv2.ApproxPolyDP(c, 0.02 * peri, true);
            if (approx.Length == 4 && area > bestArea)
            {
                bestArea = area;
                best = approx;
            }
        }
        return best == null ? null : Array.ConvertAll(best, p => new Cv.Point2f(p.X, p.Y));
    }

    private static CvMat WarpToQuad(CvMat src, Cv.Point2f[] quad)
    {
        var ordered = OrderQuadPoints(quad);
        double widthTop = Distance(ordered[0], ordered[1]);
        double widthBottom = Distance(ordered[3], ordered[2]);
        double heightLeft = Distance(ordered[0], ordered[3]);
        double heightRight = Distance(ordered[1], ordered[2]);
        int outW = (int)Math.Max(widthTop, widthBottom);
        int outH = (int)Math.Max(heightLeft, heightRight);

        var dst = new[]
        {
            new Cv.Point2f(0, 0),
            new Cv.Point2f(outW - 1, 0),
            new Cv.Point2f(outW - 1, outH - 1),
            new Cv.Point2f(0, outH - 1),
        };

        using var transform = Cv.Cv2.GetPerspectiveTransform(ordered, dst);
        var result = new CvMat();
        Cv.Cv2.WarpPerspective(src, result, transform, new Cv.Size(outW, outH));
        return result;
    }

    private static double Distance(Cv.Point2f a, Cv.Point2f b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    /// <summary>Sắp 4 điểm theo thứ tự trên-trái, trên-phải, dưới-phải, dưới-trái.</summary>
    private static Cv.Point2f[] OrderQuadPoints(Cv.Point2f[] pts)
    {
        var sums = Array.ConvertAll(pts, p => p.X + p.Y);
        var diffs = Array.ConvertAll(pts, p => p.Y - p.X);
        var topLeft = pts[Array.IndexOf(sums, sums.Min())];
        var bottomRight = pts[Array.IndexOf(sums, sums.Max())];
        var topRight = pts[Array.IndexOf(diffs, diffs.Min())];
        var bottomLeft = pts[Array.IndexOf(diffs, diffs.Max())];
        return new[] { topLeft, topRight, bottomRight, bottomLeft };
    }

    private void ShowOcrResultDialog(int pageNumber, string text, float? confidence)
    {
        using var dlg = new Form
        {
            Text = confidence.HasValue
                ? $"Kết quả OCR — Trang {pageNumber} (độ tin cậy {confidence.Value * 100:0}%)"
                : $"Kết quả OCR — Trang {pageNumber}",
            Width = 560,
            Height = 520,
            StartPosition = FormStartPosition.CenterParent,
        };

        var textBox = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            Text = text,
            Font = new Font("Consolas", 9.5f),
            ReadOnly = true,
        };

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 44,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8),
        };
        var closeBtn = new Button { Text = "Đóng", DialogResult = DialogResult.Cancel, Width = 90 };
        var saveBtn = new Button { Text = "Lưu ra .txt...", Width = 120 };
        saveBtn.Click += (_, _) =>
        {
            using var saveDlg = new SaveFileDialog
            {
                Filter = "Tệp văn bản (*.txt)|*.txt",
                FileName = $"{(_filePath != null ? Path.GetFileNameWithoutExtension(_filePath) : "ocr")}_trang{pageNumber}.txt",
            };
            if (saveDlg.ShowDialog(dlg) == DialogResult.OK)
            {
                File.WriteAllText(saveDlg.FileName, text);
            }
        };
        buttonPanel.Controls.Add(closeBtn);
        buttonPanel.Controls.Add(saveBtn);

        dlg.Controls.Add(textBox);
        dlg.Controls.Add(buttonPanel);
        dlg.CancelButton = closeBtn;
        dlg.ShowDialog(this);
    }

    private void OpenReorderDialog()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Cần mở tệp PDF có từ 2 trang trở lên để sắp xếp lại.", "Sắp xếp lại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var thumbs = new Image[_pageCount];
        for (int i = 0; i < _pageCount; i++)
        {
            var sizePts = _document.PageSizes[i];
            const int w = 90;
            int h = Math.Max(50, (int)Math.Round(w * (sizePts.Height / sizePts.Width)));
            thumbs[i] = _document.Render(i, w, h, BaseDpi, BaseDpi, false);
        }

        using var dlg = new Form
        {
            Text = "Sắp xếp lại trang",
            Width = 420,
            Height = 560,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var list = new ListBox
        {
            Left = 12,
            Top = 12,
            Width = 380,
            Height = 440,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 70,
            IntegralHeight = false,
        };
        for (int i = 0; i < _pageCount; i++) list.Items.Add(i);

        list.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            e.DrawBackground();
            int originalIndex = (int)list.Items[e.Index];
            var thumbRect = new Rectangle(e.Bounds.Left + 4, e.Bounds.Top + 4, 50, e.Bounds.Height - 8);
            e.Graphics.DrawImage(thumbs[originalIndex], thumbRect);
            using var textBrush = new SolidBrush(e.ForeColor);
            e.Graphics.DrawString(
                $"Vị trí {e.Index + 1}  —  Trang gốc {originalIndex + 1}",
                e.Font ?? Font,
                textBrush,
                thumbRect.Right + 10,
                e.Bounds.Top + e.Bounds.Height / 2 - 8);
            e.DrawFocusRectangle();
        };

        var upBtn = new Button { Text = "▲ Lên", Left = 12, Top = 462, Width = 90 };
        var downBtn = new Button { Text = "▼ Xuống", Left = 108, Top = 462, Width = 90 };
        var saveBtn = new Button { Text = "Lưu thành tệp mới...", Left = 204, Top = 462, Width = 188, DialogResult = DialogResult.OK };
        var cancelBtn = new Button { Text = "Hủy", Left = 204, Top = 494, Width = 188, DialogResult = DialogResult.Cancel };

        upBtn.Click += (_, _) =>
        {
            int i = list.SelectedIndex;
            if (i <= 0) return;
            var item = list.Items[i];
            list.Items.RemoveAt(i);
            list.Items.Insert(i - 1, item);
            list.SelectedIndex = i - 1;
        };
        downBtn.Click += (_, _) =>
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= list.Items.Count - 1) return;
            var item = list.Items[i];
            list.Items.RemoveAt(i);
            list.Items.Insert(i + 1, item);
            list.SelectedIndex = i + 1;
        };

        dlg.Controls.Add(list);
        dlg.Controls.Add(upBtn);
        dlg.Controls.Add(downBtn);
        dlg.Controls.Add(saveBtn);
        dlg.Controls.Add(cancelBtn);
        dlg.CancelButton = cancelBtn;

        var result = dlg.ShowDialog(this);
        var newOrder = list.Items.Cast<int>().ToList();

        foreach (var img in thumbs) img.Dispose();

        if (result != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp đã sắp xếp lại",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_sapxep.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var src = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var output = new SharpPdfDocument();
            foreach (var idx in newOrder)
            {
                output.AddPage(src.Pages[idx]);
            }
            output.Save(saveDlg.FileName);

            MessageBox.Show(this, $"Đã lưu thứ tự trang mới vào \"{Path.GetFileName(saveDlg.FileName)}\".", "Sắp xếp lại", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Lưu thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RenderCurrentPage()
    {
        if (_document == null || _selectedPage < 1 || _selectedPage > _pageCount)
        {
            _pageFrame.Visible = false;
            _emptyViewerLabel.Visible = true;
            CenterViewerContent();
            return;
        }

        var idx = _selectedPage - 1;
        var sizePts = _document.PageSizes[idx];
        float dpi = BaseDpi * _zoom;
        int width = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
        int height = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));

        var oldImage = _pageImage.Image;
        _pageImage.Image = _document.Render(idx, width, height, dpi, dpi, _rotation, PdfRenderFlags.Annotations);
        oldImage?.Dispose();

        _pageFrame.Size = new Size(width, height);
        _pageFrame.Visible = true;
        _emptyViewerLabel.Visible = false;
        CenterViewerContent();
        UpdateStatusBar();
    }

    private void ChangeZoom(float delta)
    {
        if (_document == null) return;
        _zoom = Math.Clamp(_zoom + delta, MinZoom, MaxZoom);
        RenderCurrentPage();
    }

    private void FitToWidth()
    {
        if (_document == null || _selectedPage < 1) return;
        var sizePts = _document.PageSizes[_selectedPage - 1];
        float availableWidth = Math.Max(100, _viewerHost.Width - 48);
        float neededDpi = availableWidth / (sizePts.Width / 72f);
        _zoom = Math.Clamp(neededDpi / BaseDpi, MinZoom, MaxZoom);
        RenderCurrentPage();
    }

    private void RotateView(int direction)
    {
        if (_document == null) return;
        int current = ((int)_rotation + direction) % 4;
        if (current < 0) current += 4;
        _rotation = (PdfRotation)current;
        RenderCurrentPage();
    }

    private void UpdateDocumentProperties()
    {
        if (_document == null || _filePath == null)
        {
            SetPropertyValue(_propFileName, "—");
            SetPropertyValue(_propFileSize, "—");
            SetPropertyValue(_propPageCount, "—");
            SetPropertyValue(_propCreated, "—");
            return;
        }

        var info = new FileInfo(_filePath);
        SetPropertyValue(_propFileName, info.Name);
        SetPropertyValue(_propFileSize, FormatFileSize(info.Length));
        SetPropertyValue(_propPageCount, _pageCount.ToString());
        SetPropertyValue(_propCreated, info.CreationTime.ToString("dd/MM/yyyy"));
    }

    private static string FormatFileSize(long bytes)
    {
        double mb = bytes / 1024.0 / 1024.0;
        if (mb >= 1) return $"{mb:0.0} MB";
        double kb = bytes / 1024.0;
        return $"{kb:0} KB";
    }

    // ---------------------------------------------------------------
    // State
    // ---------------------------------------------------------------
    private void SetSelectedPage(int pageNumber)
    {
        _selectedPage = pageNumber;
        foreach (var thumb in _thumbnails)
        {
            var n = (int)thumb.Tag!;
            thumb.BorderColor = n == _selectedPage ? AccentColor : BorderColor;
        }
        RenderCurrentPage();
    }

    private void SetLeftPanelOpen(bool open)
    {
        _leftOpen = open;
        _leftPanel.Visible = open;
    }

    private void SetRightPanelOpen(bool open)
    {
        _rightOpen = open;
        _rightPanel.Visible = open;
    }

    private void SetOcrOn(bool on)
    {
        _ocrOn = on;
        UpdateOcrVisualState();
    }

    private void UpdateOcrVisualState()
    {
        _ocrSwitch.Checked = _ocrOn;
        _ocrOptionsPanel.Visible = _ocrOn;
        _ocrOffLabel.Visible = !_ocrOn;
        _ocrToolbarButton.FillColor = _ocrOn ? ColorTranslator.FromHtml("#E3E9FC") : ToolbarBgColor;
        _ocrToolbarButton.ForeColor = _ocrOn ? AccentColor : RowLabelColor;
    }

    private void UpdateStatusBar()
    {
        _statusPageLabel.Text = _pageCount > 0 ? $"Trang {_selectedPage} / {_pageCount}" : "Không có tệp";
        var zoomText = $"{Math.Round(_zoom * 100)}%";
        _statusZoomLabel.Text = zoomText;
        _toolbarZoomLabel.Text = zoomText;
        _statusSizeLabel.Text = _filePath != null ? FormatFileSize(new FileInfo(_filePath).Length) : "—";
    }
}
