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
public partial class MainForm : Form, IMessageFilter
{
    // Bảng màu Fluent động (hỗ trợ Light / Dark mode từ UiTheme).
    private static Color AccentColor => UiTheme.Accent;
    private static Color DarkBarColor => UiTheme.DarkBar;
    private static Color PageBgColor => UiTheme.SurfaceAlt;
    private static Color ToolbarBgColor => UiTheme.TabStripBg;
    private static Color ViewerBgColor => UiTheme.CanvasBg;
    private static Color BorderColor => UiTheme.Border;
    private static Color TextColor => UiTheme.TextPrimary;
    private static Color MutedTextColor => UiTheme.TextMuted;
    private static Color RowLabelColor => UiTheme.TextSecondary;

    private const int PropertyRowWidth = 216;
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
    private Panel _leftCollapsedRail = null!;
    private Guna2Button _leftCollapseBtn = null!;
    private Guna2Button _leftExpandBtn = null!;
    private Guna2Panel _rightPanel = null!;
    private Panel _rightCollapsedRail = null!;
    private Guna2Button _rightCollapseBtn = null!;
    private Guna2Button _rightExpandBtn = null!;
    private FlowLayoutPanel _rightStack = null!;
    private Panel _viewerHost = null!;
    private Guna2Panel _pageFrame = null!;
    private PictureBox _pageImage = null!;
    private Guna2Panel _emptyViewerCard = null!;

    private FlowLayoutPanel _thumbnailList = null!;
    private System.Windows.Forms.Timer _thumbRenderTimer = null!;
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
    private Guna2ComboBox _ocrLanguageCombo = null!;
    private Guna2CheckBox _ocrDeskewCheck = null!;
    private Guna2CheckBox _ocrPerspectiveCheck = null!;
    private Guna2CheckBox _ocrShadowCheck = null!;
    private Guna2CheckBox _ocrBinarizeCheck = null!;
    private readonly Dictionary<int, string> _ocrTextCache = new();

    private Guna2Panel _statusBarPanel = null!;
    private Label _statusZoomLabel = null!;
    private readonly List<Control> _pdfRequiredControls = new();
    private readonly List<Control> _pdfRequiredEnabledControls = new();
    private readonly List<Guna2Button> _proRibbonButtons = new();
    private Guna2Button _toPdfMenuBtn = null!;
    private Guna2Button _fromPdfMenuBtn = null!;
    private Guna2Button _metadataBtn = null!;
    private FlowLayoutPanel _statusProgressPanel = null!;
    private Guna2ProgressBar _statusProgressBar = null!;
    private Label _statusProgressLabel = null!;
    private Label _statusSizeLabel = null!;
    private Label _toolbarZoomLabel = null!;

    private bool _leftOpen = true;
    private bool _rightOpen = true;
    private bool _ocrOn = false;

    private readonly string? _startupFilePath;
    private int? _pendingGoToPage;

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
        public ReaderViewMode ViewMode = ReaderViewMode.SinglePage;
        public readonly List<int> NavBackHistory = new();
        public readonly List<int> NavForwardHistory = new();
        public readonly Dictionary<int, string> OcrTextCache = new();
        public List<PdfAnnotationItem> Annotations = new();
        public AnnotationCommandManager AnnotCmd = new();
        public FileSystemWatcher? Watcher;
        public System.Windows.Forms.Timer? ReloadDebounceTimer;
        public string DisplayName => Path.GetFileName(FilePath);
    }

    private readonly List<DocTab> _tabs = new();
    private int _activeTabIndex = -1;
    private FlowLayoutPanel _tabStripFlow = null!;

    private static readonly string RecentFilesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "recent.json");
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "settings.json");
    private const int MaxRecentFiles = 10;
    private readonly List<string> _recentFiles = new();
    private readonly ToolTip _toolTip = new();

    public MainForm(string? startupFilePath = null, int? startupPage = null)
    {
        _startupFilePath = startupFilePath;
        _pendingGoToPage = startupPage;
        InitializeComponent();
    }

    /// <summary>Dựng toàn bộ cây control của form.</summary>
    private void BuildUi()
    {
        LoadSettings();
        BackColor = PageBgColor;
        LoadRecentFiles();

        var appIco = UiIcons.GetAppIcon();
        if (appIco != null) Icon = appIco;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // ribbon
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // tab strip
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // body
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // status bar
        Controls.Add(root);

        root.Controls.Add(BuildRibbon(), 0, 0);
        root.Controls.Add(BuildTabStrip(), 0, 1);
        root.Controls.Add(BuildBody(), 0, 2);
        root.Controls.Add(BuildStatusBar(), 0, 3);

        FormClosing += (_, ce) =>
        {
            SyncActiveTabFields();
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (!PromptSaveAnnotationsBeforeClose(i))
                {
                    ce.Cancel = true;
                    return;
                }
            }
        };

        FormClosed += (_, _) =>
        {
            Application.RemoveMessageFilter(this);
            SaveCurrentFileReadingState();
            SaveCurrentAnnotationDraft();
            SaveSessionTabs();
            StopAutoScroll();
            StopTts();
            _ttsEngine.Dispose();
            _toolTip.Dispose();
            foreach (var tab in _tabs)
            {
                DetachFileWatcher(tab);
                tab.Document.Dispose();
            }
        };

        Application.AddMessageFilter(this);
        KeyPreview = true;
        KeyDown += MainForm_KeyDown;
        KeyUp += (_, ke) =>
        {
            if (ke.KeyCode == Keys.Z && _loupeKeyHeld)
            {
                _loupeKeyHeld = false;
                InvalidateActiveViewer();
            }
        };

        UpdateOcrVisualState();
        RenderCurrentPage();
        UpdateDocumentProperties();
        UpdateStatusBar();
        RebuildTabStrip();

        if (!string.IsNullOrEmpty(_startupFilePath) && File.Exists(_startupFilePath))
        {
            // Trì hoãn qua BeginInvoke: tại đây handle/SynchronizationContext của WinForms
            // có thể chưa được cài đặt (vòng lặp message loop chưa chạy), khiến các converter
            // dùng async/await (EPUB) resume sai thread sau await và lỗi "Controls created on
            // one thread cannot be parented to a control on a different thread".
            string startupPath = _startupFilePath;
            _ = Handle; // ép tạo handle ngay để BeginInvoke dùng được (cũng cài đặt SynchronizationContext)
            BeginInvoke(new Action(() => OpenSupportedFiles(new[] { startupPath })));
        }
        else
        {
            RestoreSessionTabs();
        }

        EnableDragDropEverywhere(this);
        CheckForUpdatesOnStartupAsync();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Shift | Keys.P))
        {
            OpenCommandPalette();
            return true;
        }
        if (keyData == Keys.F1)
        {
            OpenShortcutCheatSheetDialog();
            return true;
        }
        if (keyData == (Keys.Alt | Keys.Left))
        {
            NavigateBack();
            return true;
        }
        if (keyData == (Keys.Alt | Keys.Right))
        {
            NavigateForward();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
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
        else if (e.Control && e.KeyCode == Keys.O)
        {
            OpenFile();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.S)
        {
            SaveCurrentDocument();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.P)
        {
            PrintCurrentDocument();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.F)
        {
            OpenSearchBar();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.G)
        {
            FocusInlinePageInput();
            e.Handled = true;
        }
        else if (e.Shift && e.KeyCode == Keys.Space && ActiveControl is not TextBoxBase)
        {
            ToggleAutoScroll();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.MediaPlayPause)
        {
            ToggleTtsPauseResume();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.MediaNextTrack)
        {
            StepTtsSentence(1);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.MediaPreviousTrack)
        {
            StepTtsSentence(-1);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.MediaStop)
        {
            StopTts();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Z && !e.Control && !e.Alt && !e.Shift && _document != null && ActiveControl is not TextBoxBase)
        {
            if (!_loupeKeyHeld)
            {
                _loupeKeyHeld = true;
                InvalidateActiveViewer();
            }
            e.Handled = true;
        }
        else if (e.Control && e.Shift && e.KeyCode == Keys.T)
        {
            OpenPageGridOverview();
            e.Handled = true;
        }
        else if (e.Control && e.Shift && e.KeyCode == Keys.B)
        {
            PinCurrentTtsSentence();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.K)
        {
            OpenQuickJumpPalette();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.Oem5)
        {
            ToggleSplitView();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.D)
        {
            PromptPinCurrentPage();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.F11 || (e.KeyCode == Keys.Escape && _isFullscreen))
        {
            ToggleFullscreen();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.V && ActiveControl is not TextBoxBase)
        {
            CreatePdfFromClipboardImage();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.F3 && _searchMatches.Count > 0)
        {
            NavigateSearchMatch(e.Shift ? -1 : 1);
            e.Handled = true;
        }
        else if (e.Control && (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add))
        {
            ChangeZoom(0.1f);
            e.Handled = true;
        }
        else if (e.Control && (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract))
        {
            ChangeZoom(-0.1f);
            e.Handled = true;
        }
        else if (e.Control && e.Shift && (e.KeyCode == Keys.D0 || e.KeyCode == Keys.NumPad0))
        {
            FitToPage();
            e.Handled = true;
        }
        else if (e.Control && (e.KeyCode == Keys.D0 || e.KeyCode == Keys.NumPad0))
        {
            ResetZoom();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.Z && ActiveControl is not TextBoxBase)
        {
            UndoAnnotation();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.Y && ActiveControl is not TextBoxBase)
        {
            RedoAnnotation();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.C && ActiveControl is not TextBoxBase && _selectedAnnotId != null)
        {
            CopySelectedAnnotation();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.V && ActiveControl is not TextBoxBase && _copiedAnnotation != null)
        {
            PasteCopiedAnnotation();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter && _annotMode == AnnotationToolMode.MeasureArea && _currentAreaPoints.Count >= 3 && ActiveControl is not TextBoxBase)
        {
            CommitAreaPolygon();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Escape && (_annotMode != AnnotationToolMode.None || _inlineTextBox != null))
        {
            CancelInlineTextEditor();
            SetAnnotationMode(AnnotationToolMode.None);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Delete && ActiveControl is not TextBoxBase && _selectedAnnotId != null)
        {
            DeleteSelectedAnnotation();
            e.Handled = true;
        }
        else if (!e.Control && !e.Alt && _document != null && _pageCount > 1 && ActiveControl is not TextBoxBase && ActiveControl is not NumericUpDown)
        {
            if (e.KeyCode == Keys.PageDown || e.KeyCode == Keys.Right || (_isFullscreen && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down)))
            {
                StepPage(1);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.PageUp || e.KeyCode == Keys.Left || (_isFullscreen && (e.KeyCode == Keys.Back || e.KeyCode == Keys.Up)))
            {
                StepPage(-1);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Delete)
            {
                QuickDeleteSinglePage(_selectedPage);
                e.Handled = true;
            }
        }
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var doc = System.Text.Json.JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("isDark", out var prop))
                {
                    UiTheme.IsDark = prop.GetBoolean();
                }
            }
        }
        catch
        {
            // Bỏ qua nếu file settings bị hỏng.
        }
    }

    private static void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            var json = System.Text.Json.JsonSerializer.Serialize(new { isDark = UiTheme.IsDark });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Best effort.
        }
    }

    // ---------------------------------------------------------------
    // Tab strip: hiển thị các tệp đang mở, giống tab trình duyệt/SumatraPDF.
    // ---------------------------------------------------------------
    private Panel BuildTabStrip()
    {
        _tabStripHost = new Panel { Dock = DockStyle.Fill, Height = 40, BackColor = ToolbarBgColor };
        var bottomBorder = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = BorderColor };
        _borderLines.Add(bottomBorder);
        _tabStripHost.Controls.Add(bottomBorder);

        _tabStripFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = false,
            BackColor = Color.Transparent,
            Padding = new Padding(12, 5, 12, 5),
        };
        _tabStripHost.Controls.Add(_tabStripFlow);
        _tabStripFlow.BringToFront();

        return _tabStripHost;
    }

    private void RebuildTabStrip()
    {
        _tabStripFlow.SuspendLayout();
        foreach (Control c in _tabStripFlow.Controls)
        {
            DisposeChildImages(c);
            c.Dispose();
        }
        _tabStripFlow.Controls.Clear();
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabStripFlow.Controls.Add(MakeTabChip(i));
        }
        _tabStripFlow.ResumeLayout();
    }

    private static void DisposeChildImages(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (c is PictureBox pb && pb.Image != null)
            {
                pb.Image.Dispose();
                pb.Image = null;
            }
            if (c.HasChildren) DisposeChildImages(c);
        }
    }

    private Guna2Panel MakeTabChip(int index)
    {
        var tab = _tabs[index];
        var active = index == _activeTabIndex;

        var chipText = TruncateTabName(tab.DisplayName);
        var chipFont = new Font("Segoe UI", 8.5f, active ? FontStyle.Bold : FontStyle.Regular);
        var textWidth = TextRenderer.MeasureText(chipText, chipFont).Width;

        var chip = new Guna2Panel
        {
            Width = textWidth + 54,
            Height = 28,
            Padding = new Padding(8, 0, 6, 0),
            Margin = new Padding(0, 0, 6, 0),
            BorderRadius = 7,
            BorderThickness = active ? 1 : 0,
            BorderColor = UiTheme.AccentBorder,
            FillColor = active ? UiTheme.Surface : UiTheme.HoverFill,
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand,
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
        };

        var docIcon = new PictureBox
        {
            Image = UiIcons.Create(UiIcons.IconKind.PdfDoc, active ? AccentColor : MutedTextColor, 13),
            Size = new Size(13, 13),
            SizeMode = PictureBoxSizeMode.CenterImage,
            Margin = new Padding(0, 7, 5, 0),
            Cursor = Cursors.Hand,
        };

        var nameLabel = new Label
        {
            Text = chipText,
            AutoSize = true,
            Font = chipFont,
            ForeColor = active ? TextColor : RowLabelColor,
            Margin = new Padding(0, 6, 6, 0),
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

        flow.Controls.Add(docIcon);
        flow.Controls.Add(nameLabel);
        flow.Controls.Add(closeLabel);
        chip.Controls.Add(flow);

        void Activate() => ActivateTab(index);
        chip.Click += (_, _) => Activate();
        docIcon.Click += (_, _) => Activate();
        nameLabel.Click += (_, _) => Activate();
        _toolTip.SetToolTip(nameLabel, tab.FilePath);

        closeLabel.Click += (_, _) => CloseTab(index);
        closeLabel.MouseEnter += (_, _) => closeLabel.ForeColor = ColorTranslator.FromHtml("#DC2626");
        closeLabel.MouseLeave += (_, _) => closeLabel.ForeColor = MutedTextColor;
        _toolTip.SetToolTip(closeLabel, "Đóng tab (Ctrl+W)");

        return chip;
    }

    private static string TruncateTabName(string name) => name.Length > 24 ? name[..21] + "..." : name;

    /// <summary>Lưu trạng thái xem (trang/zoom/xoay) của tab đang hoạt động trước khi chuyển tab.</summary>
    private void SyncActiveTabFields()
    {
        if (_activeTabIndex < 0 || _activeTabIndex >= _tabs.Count) return;
        SaveCurrentFileReadingState();
        var tab = _tabs[_activeTabIndex];
        tab.PageCount = _pageCount;
        tab.SelectedPage = _selectedPage;
        tab.Zoom = _zoom;
        tab.Rotation = _rotation;
        tab.ViewMode = _viewMode;
        tab.NavBackHistory.Clear();
        tab.NavBackHistory.AddRange(_navBackStack.Reverse());
        tab.NavForwardHistory.Clear();
        tab.NavForwardHistory.AddRange(_navForwardStack.Reverse());
        tab.OcrTextCache.Clear();
        foreach (var kv in _ocrTextCache) tab.OcrTextCache[kv.Key] = kv.Value;
        tab.Annotations = _annotations;
        tab.AnnotCmd = _annotCmd;
        AnnotationDraftStore.SaveDraft(tab.FilePath, tab.Annotations);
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
        _viewMode = tab.ViewMode;
        _navBackStack.Clear();
        foreach (var p in tab.NavBackHistory) _navBackStack.Push(p);
        _navForwardStack.Clear();
        foreach (var p in tab.NavForwardHistory) _navForwardStack.Push(p);
        _ocrTextCache.Clear();
        foreach (var kv in tab.OcrTextCache) _ocrTextCache[kv.Key] = kv.Value;
        _annotations = tab.Annotations;
        _annotCmd = tab.AnnotCmd;
        _selectedAnnotId = null;
        CancelInlineTextEditor();
        UpdateAnnotationToolbarVisuals();
        RebuildStickyNotesSidebar();

        RebuildTabStrip();
        RebuildThumbnails();
        RebuildOutlineTree();
        RebuildCustomBookmarkList();
        ClearPageLinksCache();
        ClearSearchHighlightBounds();
        ClearContentBoundsCache();
        StopTts();
        RenderCurrentPage();
        if (_splitViewActive) RenderSplitViewPage();
        UpdateDocumentProperties();
        UpdateStatusBar();
        Text = $"PDF-lite Tool — {Path.GetFileName(_filePath)}";
    }

    private bool PromptSaveAnnotationsBeforeClose(int index)
    {
        if (index < 0 || index >= _tabs.Count) return true;
        var tab = _tabs[index];
        var list = index == _activeTabIndex ? _annotations : tab.Annotations;
        if (list.Count == 0) return true;

        var res = MessageBox.Show(
            this,
            $"Tệp \"{tab.DisplayName}\" có {list.Count} chú thích chưa ghi ra PDF.\nBạn có muốn lưu thành tệp PDF mới trước khi đóng không?\n(Nếu chọn Không, bản nháp vẫn được giữ tự động cho lần mở sau.)",
            "Chú thích chưa lưu",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);

        if (res == DialogResult.Cancel) return false;
        if (res == DialogResult.Yes)
        {
            if (index != _activeTabIndex) ActivateTab(index);
            return SaveAnnotationsToPdf(flatten: false);
        }
        return true;
    }

    private void CloseTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        if (!PromptSaveAnnotationsBeforeClose(index)) return;
        var closingActive = index == _activeTabIndex;

        if (closingActive)
        {
            SaveCurrentFileReadingState();
            SaveCurrentAnnotationDraft();
        }
        else
        {
            AnnotationDraftStore.SaveDraft(_tabs[index].FilePath, _tabs[index].Annotations);
        }
        DetachFileWatcher(_tabs[index]);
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
            _navBackStack.Clear();
            _navForwardStack.Clear();
            ClearPageLinksCache();
            ClearSearchHighlightBounds();
            ClearContentBoundsCache();
            StopAutoScroll();
            StopTts();
            if (_splitViewActive) ToggleSplitView();
            Text = "PDF-lite Tool";
            RebuildTabStrip();
            RebuildThumbnails();
            RebuildOutlineTree();
            RebuildCustomBookmarkList();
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

    private static readonly string[] SupportedImageExts = { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".gif" };
    private static readonly string[] SupportedTextExts = { ".txt", ".md", ".log", ".csv" };
    private static readonly string[] SupportedOfficeExts = { ".docx", ".doc", ".rtf", ".xlsx", ".xls", ".pptx", ".ppt" };
    private static readonly string[] SupportedMobiExts = { ".mobi", ".prc", ".azw" };
    private static readonly string[] SupportedCbzCbrExts = { ".cbz", ".cbr" };
    private static readonly string[] SupportedEpubExts = { ".epub" };

    private static bool IsSupportedOpenFile(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            || SupportedImageExts.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase))
            || SupportedTextExts.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase))
            || SupportedOfficeExts.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase))
            || SupportedMobiExts.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase))
            || SupportedCbzCbrExts.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase))
            || SupportedEpubExts.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    public void HandleExternalActivation(string? payload, int? gotoPage = null)
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        if (!string.IsNullOrWhiteSpace(payload) && payload != "__ACTIVATE__" && File.Exists(payload))
        {
            _pendingGoToPage = gotoPage;
            OpenSupportedFiles(new[] { payload });
        }
    }

    private void MainForm_DragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files &&
            files.Any(IsSupportedOpenFile))
        {
            e.Effect = DragDropEffects.Copy;
            return;
        }
        e.Effect = DragDropEffects.None;
    }

    private void MainForm_DragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data == null || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        OpenSupportedFiles(files);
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

    private void PopulateRecentFilesItems(ToolStripItemCollection items)
    {
        items.Clear();
        _recentFiles.RemoveAll(p => !File.Exists(p));
        if (_recentFiles.Count == 0)
        {
            items.Add(new ToolStripMenuItem("(Trống)") { Enabled = false });
            return;
        }

        foreach (var path in _recentFiles)
        {
            var item = new ToolStripMenuItem(path) { ToolTipText = path };
            item.Click += (_, _) => LoadDocument(path);
            items.Add(item);
        }
        items.Add(new ToolStripSeparator());
        var clearItem = new ToolStripMenuItem("Xóa danh sách");
        clearItem.Click += (_, _) =>
        {
            _recentFiles.Clear();
            SaveRecentFiles();
        };
        items.Add(clearItem);
    }

    // ---------------------------------------------------------------
    // Header + Command Bar (phong cách Fluent hiện đại, có icon vector)
    // ---------------------------------------------------------------
    private readonly List<Guna2Button> _ribbonTabButtons = new();
    private readonly List<Panel> _ribbonPages = new();
    private int _activeRibbonIndex;
    private Panel _ribbonBar = null!;
    private Panel _ribbonTopBar = null!;
    private Guna2Panel _ribbonSegHost = null!;
    private Guna2Button _themeToggleBtn = null!;
    private Panel _tabStripHost = null!;
    private Guna2Panel _emptyIconBg = null!;
    private PictureBox _emptyIconPic = null!;
    private Label _emptyTitleLabel = null!;
    private Label _emptySubtitleLabel = null!;
    private Guna2Button _emptyImgBtn = null!;
    private Guna2Panel _propsCard = null!;
    private Guna2Button _makeSearchableBtn = null!;
    private readonly List<Label> _rightSectionHeaders = new();
    private readonly List<Panel> _borderLines = new();

    private static Color RibbonBgColor => UiTheme.Surface;
    private static Color RibbonHeaderBgColor => UiTheme.SurfaceAlt;

    private Panel BuildRibbon()
    {
        _ribbonBar = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 92,
            BackColor = RibbonBgColor,
        };

        var bottomBorder = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = BorderColor };
        _borderLines.Add(bottomBorder);
        _ribbonBar.Controls.Add(bottomBorder);

        // Hàng trên: segmented pill switcher ("Trang chủ" | "Công cụ PDF") + nút Dark mode + nút mở nhanh
        _ribbonTopBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 40,
            BackColor = RibbonHeaderBgColor,
            Padding = new Padding(12, 5, 12, 5),
        };
        var topBorder = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = BorderColor };
        _borderLines.Add(topBorder);
        _ribbonTopBar.Controls.Add(topBorder);

        _ribbonSegHost = new Guna2Panel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Height = 30,
            FillColor = UiTheme.TabStripBg,
            BorderRadius = 8,
            BorderThickness = 1,
            BorderColor = BorderColor,
            Padding = new Padding(3),
        };
        var segFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Location = new Point(3, 3),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        _ribbonSegHost.Controls.Add(segFlow);

        var rightActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
        };

        _themeToggleBtn = new Guna2Button
        {
            Width = 32,
            Height = 28,
            BorderRadius = 7,
            FillColor = UiTheme.Surface,
            BorderThickness = 1,
            BorderColor = BorderColor,
            Image = UiIcons.Create(UiTheme.IsDark ? UiIcons.IconKind.Sun : UiIcons.IconKind.Moon, RowLabelColor, 15),
            ImageSize = new Size(15, 15),
            ImageAlign = HorizontalAlignment.Center,
            HoverState = { FillColor = UiTheme.HoverFill, BorderColor = AccentColor },
            PressedColor = UiTheme.PressedFill,
            Margin = new Padding(0, 0, 8, 0),
            Cursor = Cursors.Hand,
        };
        _themeToggleBtn.Click += (_, _) => ToggleDarkMode();
        _toolTip.SetToolTip(_themeToggleBtn, "Chuyển giao diện Tối / Sáng (Dark Mode)");

        var quickOpenBtn = UiTheme.CreatePrimaryButton("Mở tệp", 104, 28, UiIcons.IconKind.Open);
        quickOpenBtn.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        quickOpenBtn.Margin = Padding.Empty;
        quickOpenBtn.Click += (_, _) => OpenFile();
        _toolTip.SetToolTip(quickOpenBtn, "Mở tệp PDF, Ảnh hoặc Văn bản để xem / chuyển đổi");

        rightActions.Controls.Add(_themeToggleBtn);
        rightActions.Controls.Add(quickOpenBtn);

        _ribbonTopBar.Controls.Add(_ribbonSegHost);
        _ribbonTopBar.Controls.Add(rightActions);
        _ribbonBar.Controls.Add(_ribbonTopBar);

        // Hàng dưới: thanh công cụ icon + nhãn
        var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = RibbonBgColor };
        _ribbonBar.Controls.Add(contentHost);
        contentHost.BringToFront();

        contentHost.Controls.Add(BuildRibbonHomePage());
        contentHost.Controls.Add(BuildRibbonAnnotateTab());
        contentHost.Controls.Add(BuildRibbonPagesTab());
        contentHost.Controls.Add(BuildRibbonProtectTab());
        contentHost.Controls.Add(BuildRibbonConvertTab());
        contentHost.Controls.Add(BuildRibbonSmartTab());
        contentHost.Controls.Add(BuildRibbonSystemTab());
        for (int i = 1; i < _ribbonPages.Count; i++) _ribbonPages[i].Visible = false;

        AddRibbonTab(segFlow, "Trang chủ", 104, UiIcons.IconKind.Home);
        AddRibbonTab(segFlow, "Chú thích", 102, UiIcons.IconKind.Pen);
        AddRibbonTab(segFlow, "Trang PDF", 106, UiIcons.IconKind.PdfDoc);
        AddRibbonTab(segFlow, "Bảo mật", 100, UiIcons.IconKind.ShieldCheck);
        AddRibbonTab(segFlow, "Chuyển đổi", 112, UiIcons.IconKind.ExportImage);
        AddRibbonTab(segFlow, "Scan & OCR", 114, UiIcons.IconKind.Ocr);
        AddRibbonTab(segFlow, "Hệ thống", 104, UiIcons.IconKind.WorkflowMacro);
        SelectRibbonTab(0);

        return _ribbonBar;
    }

    private void AddRibbonTab(FlowLayoutPanel tabRow, string title, int width, UiIcons.IconKind iconKind)
    {
        var index = _ribbonTabButtons.Count;
        var btn = new Guna2Button
        {
            Text = title,
            Width = width,
            Height = 23,
            BorderRadius = 6,
            Margin = new Padding(0, 0, 2, 0),
            Font = new Font("Segoe UI", 8.4f, FontStyle.Bold),
            ForeColor = RowLabelColor,
            FillColor = Color.Transparent,
            Image = UiIcons.Create(iconKind, MutedTextColor, 13),
            ImageSize = new Size(13, 13),
            ImageOffset = new Point(2, 0),
            TextOffset = new Point(2, 0),
            Tag = iconKind,
            HoverState = { FillColor = Color.FromArgb(140, 255, 255, 255), ForeColor = TextColor },
            PressedColor = Color.White,
            Cursor = Cursors.Hand,
        };
        btn.Click += (_, _) => SelectRibbonTab(index);
        tabRow.Controls.Add(btn);
        _ribbonTabButtons.Add(btn);
    }

    private void SelectRibbonTab(int index)
    {
        _activeRibbonIndex = index;
        if (_ribbonBar != null)
        {
            _ribbonBar.Height = 92;
        }
        for (int i = 0; i < _ribbonTabButtons.Count; i++)
        {
            var selected = i == index;
            var tabBtn = _ribbonTabButtons[i];
            tabBtn.FillColor = selected ? UiTheme.Surface : Color.Transparent;
            tabBtn.ForeColor = selected ? AccentColor : MutedTextColor;
            tabBtn.BorderThickness = selected ? 1 : 0;
            tabBtn.BorderColor = selected ? BorderColor : Color.Transparent;
            if (tabBtn.Tag is UiIcons.IconKind kind)
            {
                var oldImg = tabBtn.Image;
                tabBtn.Image = UiIcons.Create(kind, selected ? AccentColor : MutedTextColor, 13);
                oldImg?.Dispose();
            }
            _ribbonPages[i].Visible = selected;
        }
    }

    private Panel BuildRibbonHomePage()
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = RibbonBgColor };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = RibbonBgColor,
            Padding = new Padding(12, 8, 12, 6),
        };
        page.Controls.Add(flow);

        // Tệp
        var recentBtn = MakeToolButton("Gần đây ▾", "Mở tệp đã mở gần đây", UiIcons.IconKind.Recent);
        var recentMenu = new ContextMenuStrip();
        recentBtn.Click += (_, _) =>
        {
            PopulateRecentFilesItems(recentMenu.Items);
            ApplyMenuTheme(recentMenu);
            recentMenu.Show(recentBtn, new Point(0, recentBtn.Height));
        };
        flow.Controls.Add(recentBtn);

        var saveBtn = MakeToolButton("Lưu", "Lưu tệp (áp dụng góc xoay hiện tại)", UiIcons.IconKind.Save);
        saveBtn.Click += (_, _) => SaveCurrentDocument();
        flow.Controls.Add(saveBtn);
        _pdfRequiredControls.Add(saveBtn);

        var printBtn = MakeToolButton("In", "In tài liệu (có xem trước)", UiIcons.IconKind.Print);
        printBtn.Click += (_, _) => PrintCurrentDocument();
        flow.Controls.Add(printBtn);
        _pdfRequiredControls.Add(printBtn);

        var sep1 = MakeRibbonSeparator();
        flow.Controls.Add(sep1);
        _pdfRequiredControls.Add(sep1);

        // Xem trang
        var rotateLeftBtn = MakeToolButton("", "Xoay trái (chỉ xem, chưa lưu vào tệp)", UiIcons.IconKind.RotateLeft);
        rotateLeftBtn.Click += (_, _) => RotateView(-1);
        flow.Controls.Add(rotateLeftBtn);
        _pdfRequiredControls.Add(rotateLeftBtn);

        var rotateRightBtn = MakeToolButton("", "Xoay phải (chỉ xem, chưa lưu vào tệp)", UiIcons.IconKind.RotateRight);
        rotateRightBtn.Click += (_, _) => RotateView(1);
        flow.Controls.Add(rotateRightBtn);
        _pdfRequiredControls.Add(rotateRightBtn);

        var zoomOutBtn = MakeToolButton("", "Thu nhỏ", UiIcons.IconKind.ZoomOut);
        zoomOutBtn.Click += (_, _) => ChangeZoom(-0.1f);
        flow.Controls.Add(zoomOutBtn);
        _pdfRequiredControls.Add(zoomOutBtn);

        _toolbarZoomLabel = new Label
        {
            Text = "100%",
            AutoSize = false,
            Width = 52,
            Height = 34,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = TextColor,
            BackColor = UiTheme.SurfaceAlt,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Margin = new Padding(2, 0, 2, 0),
            Cursor = Cursors.Hand,
        };
        _toolbarZoomLabel.Click += (_, _) => ResetZoom();
        _toolbarZoomLabel.MouseEnter += (_, _) => _toolbarZoomLabel.BackColor = UiTheme.HoverFill;
        _toolbarZoomLabel.MouseLeave += (_, _) => _toolbarZoomLabel.BackColor = UiTheme.SurfaceAlt;
        _toolTip.SetToolTip(_toolbarZoomLabel, "Bấm để hoàn nguyên về 100% (Ctrl+0)");
        flow.Controls.Add(_toolbarZoomLabel);
        _pdfRequiredControls.Add(_toolbarZoomLabel);

        var zoomInBtn = MakeToolButton("", "Phóng to", UiIcons.IconKind.ZoomIn);
        zoomInBtn.Click += (_, _) => ChangeZoom(0.1f);
        flow.Controls.Add(zoomInBtn);
        _pdfRequiredControls.Add(zoomInBtn);

        var fitMenuBtn = MakeDropdownToolButton("Vừa khung ▾", "Tùy chọn thu phóng vừa khung nhìn", UiIcons.IconKind.FitWidth, menu =>
        {
            menu.Items.Add(new ToolStripMenuItem("Vừa chiều rộng", null, (_, _) => FitToWidth())
                { ToolTipText = "Tự động zoom để chiều rộng trang vừa khít vùng xem." });
            menu.Items.Add(new ToolStripMenuItem("Vừa khít cả trang (Ctrl+Shift+0)", null, (_, _) => FitToPage())
                { ToolTipText = "Zoom để nhìn trọn vẹn 100% cả trang (hoặc 2 trang) trong màn hình." });
            menu.Items.Add(new ToolStripMenuItem("100% (Ctrl+0)", null, (_, _) => ResetZoom())
                { ToolTipText = "Đưa mức zoom về tỉ lệ gốc 100%." });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Kính lúp soi chi tiết (giữ Z)", null, (_, _) => ToggleLoupeMode())
                { Checked = _loupeToggleActive, ToolTipText = "Bật khung kính lúp 2.4x theo con trỏ chuột (hoặc giữ phím Z khi rê chuột)." });
            var hint = new ToolStripMenuItem("Mẹo: Giữ Alt + kéo chuột để khoanh vùng phóng to")
                { Enabled = false, ToolTipText = "Giữ Alt và kéo chuột trái khoanh một vùng nhỏ để phóng to khít màn hình." };
            menu.Items.Add(hint);
        });
        flow.Controls.Add(fitMenuBtn);
        _pdfRequiredControls.Add(fitMenuBtn);

        _readModeDropdownBtn = MakeDropdownToolButton("Chế độ đọc ▾", "Chuyển bố cục đọc, chia đôi khung nhìn, lọc màu và TTS", UiIcons.IconKind.ViewContinuous, menu =>
        {
            var m1 = new ToolStripMenuItem("1 trang", null, (_, _) => SetViewMode(ReaderViewMode.SinglePage))
                { Checked = _viewMode == ReaderViewMode.SinglePage, ToolTipText = "Hiển thị từng trang độc lập ở giữa màn hình." };
            var m2 = new ToolStripMenuItem("2 trang cạnh nhau (Book View)", null, (_, _) => SetViewMode(ReaderViewMode.TwoPage))
                { Checked = _viewMode == ReaderViewMode.TwoPage, ToolTipText = "Hiển thị 2 trang song song như đang mở sách." };
            var m3 = new ToolStripMenuItem("Cuộn liên tục", null, (_, _) => SetViewMode(ReaderViewMode.ContinuousScroll))
                { Checked = _viewMode == ReaderViewMode.ContinuousScroll, ToolTipText = "Nối tiếp các trang theo chiều dọc để cuộn mượt từ đầu tới cuối." };
            var mCover = new ToolStripMenuItem("2 trang: Bìa riêng (trang 1)", null, (_, _) =>
            {
                _twoPageCoverSeparate = !_twoPageCoverSeparate;
                if (_viewMode == ReaderViewMode.TwoPage) RenderCurrentPage();
            })
                { Checked = _twoPageCoverSeparate, ToolTipText = "Ở chế độ 2 trang, hiển thị trang 1 đứng riêng làm bìa rồi mới ghép 2-3, 4-5." };

            menu.Items.AddRange(new ToolStripItem[] { m1, m2, m3, mCover, new ToolStripSeparator() });

            var mTrim = new ToolStripMenuItem("Tự cắt lề trắng (Content-Fit)", null, (_, _) => ToggleTrimMarginsMode())
                { Checked = _trimMarginsMode, ToolTipText = "Tự loại bỏ phần lề trắng thừa quanh trang để chữ hiển thị to rõ hơn." };
            var mAuto = new ToolStripMenuItem("Tự động cuộn (Shift+Space)", null, (_, _) => ToggleAutoScroll())
                { Checked = _autoScrollActive, ToolTipText = "Tự động cuộn trang từ từ với tốc độ tùy chỉnh (0.5x – 4.0x)." };
            var mSplit = new ToolStripMenuItem("Chia đôi khung nhìn đối chiếu (Ctrl+\\)", null, (_, _) => ToggleSplitView())
                { Checked = _splitViewActive, ToolTipText = "Mở thêm khung nhìn phụ bên dưới để đối chiếu 2 vị trí trong cùng tài liệu." };
            var mGrid = new ToolStripMenuItem("Lưới tổng quan các trang (Ctrl+Shift+T)", null, (_, _) => OpenPageGridOverview())
                { ToolTipText = "Xem toàn bộ trang dạng lưới thumbnail nhiều cột để chọn nhanh trang cần nhảy tới." };
            var mRuler = new ToolStripMenuItem("Thước đọc dòng (Reading Ruler)", null, (_, _) => ToggleReadingRuler())
                { Checked = _readingRulerActive, ToolTipText = "Hiển thị dải dẫn hướng ngang đi theo con trỏ chuột giúp dò dòng không bị lệch." };

            var colorSub = new ToolStripMenuItem("Bộ lọc màu đọc êm mắt") { ToolTipText = "Đổi tông màu trang PDF để đọc ban ngày hoặc ban đêm dịu mắt hơn." };
            colorSub.DropDown.ShowItemToolTips = true;
            colorSub.DropDownItems.Add(new ToolStripMenuItem("Bình thường", null, (_, _) => SetPdfColorFilter(PdfColorFilter.Normal))
                { Checked = _pdfColorFilter == PdfColorFilter.Normal, ToolTipText = "Hiển thị màu gốc của tài liệu PDF." });
            colorSub.DropDownItems.Add(new ToolStripMenuItem("Giấy vàng ấm (Sepia)", null, (_, _) => SetPdfColorFilter(PdfColorFilter.SepiaPaper))
                { Checked = _pdfColorFilter == PdfColorFilter.SepiaPaper, ToolTipText = "Tông giấy vàng ấm giúp giảm ánh sáng xanh khi đọc lâu." });
            colorSub.DropDownItems.Add(new ToolStripMenuItem("Mực điện tử (E-Ink)", null, (_, _) => SetPdfColorFilter(PdfColorFilter.EInkGrayscale))
                { Checked = _pdfColorFilter == PdfColorFilter.EInkGrayscale, ToolTipText = "Chuyển sang thang xám tương phản dịu giống màn hình máy đọc sách." });
            colorSub.DropDownItems.Add(new ToolStripMenuItem("Đảo màu ban đêm", null, (_, _) => SetPdfColorFilter(PdfColorFilter.InvertNight))
                { Checked = _pdfColorFilter == PdfColorFilter.InvertNight, ToolTipText = "Đảo nền trắng thành đen và chữ đen thành trắng để đọc buổi tối." });

            menu.Items.Add(mTrim);
            menu.Items.Add(mAuto);
            menu.Items.Add(mSplit);
            menu.Items.Add(mGrid);
            menu.Items.Add(mRuler);
            menu.Items.Add(colorSub);
            menu.Items.Add(new ToolStripSeparator());

            var ttsSub = new ToolStripMenuItem("Đọc thành tiếng (TTS)") { ToolTipText = "Đọc văn bản PDF thành giọng nói (hỗ trợ cả tiếng Việt tự nhiên và OCR)." };
            ttsSub.DropDown.ShowItemToolTips = true;
            ttsSub.DropDownItems.Add(new ToolStripMenuItem(_ttsIsPlaying ? "Dừng đọc" : "Đọc từ trang này", null, (_, _) =>
            {
                if (_ttsIsPlaying) StopTts();
                else StartTtsFromCurrentPage(0);
            }) { ToolTipText = "Bắt đầu đọc từ đầu trang đang xem (hoặc dừng nếu đang đọc)." });
            var savedTts = GetSavedTtsPosition(_filePath);
            if (savedTts != null)
            {
                ttsSub.DropDownItems.Add(new ToolStripMenuItem($"Đọc tiếp từ lần trước (Tr.{savedTts.Page})", null, (_, _) => StartTtsFromSavedPosition())
                    { ToolTipText = "Tiếp tục nghe đúng trang và câu đang nghe dở ở lần mở trước." });
            }
            ttsSub.DropDownItems.Add(new ToolStripMenuItem("Chọn điểm bắt đầu đọc (Click trên trang)", null, (_, _) => ToggleTtsPickStartMode())
                { ToolTipText = "Click chuột vào bất kỳ dòng chữ nào trên trang để bắt đầu đọc ngay từ câu đó." });
            ttsSub.DropDownItems.Add(new ToolStripMenuItem("Khoanh vùng để đọc (Kéo chuột)", null, (_, _) => ToggleTtsRegionSelectMode())
                { ToolTipText = "Kéo chuột khoanh một vùng chữ trên trang để chỉ đọc nội dung trong vùng đó." });
            ttsSub.DropDownItems.Add(new ToolStripMenuItem("Chế độ Đọc lướt (chỉ câu đầu đoạn)", null, (_, _) =>
            {
                _ttsOptions.ReadingFilter = _ttsOptions.ReadingFilter == TtsReadingFilter.SkimFirstSentence
                    ? TtsReadingFilter.FullText : TtsReadingFilter.SkimFirstSentence;
            }) { Checked = _ttsOptions.ReadingFilter == TtsReadingFilter.SkimFirstSentence, ToolTipText = "Chỉ đọc câu đầu tiên của mỗi đoạn văn để nắm nhanh ý chính." });
            ttsSub.DropDownItems.Add(new ToolStripMenuItem("Chỉ đọc các vùng đã Highlight", null, (_, _) =>
            {
                _ttsOptions.ReadingFilter = _ttsOptions.ReadingFilter == TtsReadingFilter.HighlightsOnly
                    ? TtsReadingFilter.FullText : TtsReadingFilter.HighlightsOnly;
            }) { Checked = _ttsOptions.ReadingFilter == TtsReadingFilter.HighlightsOnly, ToolTipText = "Chỉ đọc những câu nằm trong vùng bạn đã bôi vàng Highlight." });
            ttsSub.DropDownItems.Add(new ToolStripSeparator());
            ttsSub.DropDownItems.Add(new ToolStripMenuItem("Xuất file Audio (.mp3 / .wav)...", null, (_, _) => OpenTtsExportAudioDialog())
                { ToolTipText = "Xuất khoảng trang hoặc từng chương theo Mục lục thành file sách nói + phụ đề .srt." });
            ttsSub.DropDownItems.Add(new ToolStripMenuItem("Cài đặt giọng đọc & Từ điển...", null, (_, _) => OpenTtsSettingsDialog())
                { ToolTipText = "Chỉnh giọng Hybrid/Offline, cao độ, nhịp nghỉ, vùng cấm đọc và từ điển phát âm." });
            menu.Items.Add(ttsSub);
        });
        flow.Controls.Add(_readModeDropdownBtn);
        _pdfRequiredControls.Add(_readModeDropdownBtn);

        _navToolsDropdownBtn = MakeDropdownToolButton("Điều hướng ▾", "Công cụ bàn tay, ghim trang, mục lục và tìm nhanh", UiIcons.IconKind.Pin, menu =>
        {
            var mPan = new ToolStripMenuItem("Bàn tay kéo trang", null, (_, _) => ToggleHandPanMode())
                { Checked = _handPanMode, ToolTipText = "Kéo chuột trái trực tiếp trên trang để trượt vùng nhìn theo mọi hướng." };
            var mPin = new ToolStripMenuItem("Ghim trang này (Ctrl+D)", null, (_, _) => PromptPinCurrentPage())
                { ToolTipText = "Đánh dấu trang hiện tại kèm ghi chú cá nhân để mở lại nhanh sau này." };
            var mGo = new ToolStripMenuItem("Nhảy tới trang (Ctrl+G)", null, (_, _) => FocusInlinePageInput())
                { ToolTipText = "Focus vào ô nhập số trang trên thanh trạng thái để nhảy nhanh." };
            var mQuick = new ToolStripMenuItem("Tìm nhanh Mục lục / Ghim / Tab (Ctrl+K)", null, (_, _) => OpenQuickJumpPalette())
                { ToolTipText = "Mở bảng tìm nhanh theo tên chương, ghi chú đã ghim, tab hoặc số trang." };
            menu.Items.AddRange(new ToolStripItem[] { mPan, mPin, mGo, mQuick, new ToolStripSeparator() });
            menu.Items.Add(new ToolStripMenuItem("Mở bảng Mục lục PDF", null, (_, _) =>
            {
                if (!_leftOpen) SetLeftPanelOpen(true);
                SwitchLeftSidebarTab(LeftSidebarTab.Outline);
            }) { ToolTipText = "Hiện cây mục lục nhúng sẵn trong file PDF ở thanh bên trái." });
            menu.Items.Add(new ToolStripMenuItem("Mở danh sách Trang đã ghim", null, (_, _) =>
            {
                if (!_leftOpen) SetLeftPanelOpen(true);
                SwitchLeftSidebarTab(LeftSidebarTab.Bookmarks);
            }) { ToolTipText = "Hiện danh sách các trang bạn đã tự đánh dấu cho file này." });
        });
        flow.Controls.Add(_navToolsDropdownBtn);
        _pdfRequiredControls.Add(_navToolsDropdownBtn);

        _navBackBtn = MakeToolButton("", "Quay lại vị trí trước (Alt+←)", UiIcons.IconKind.NavBack);
        _navBackBtn.Click += (_, _) => NavigateBack();
        flow.Controls.Add(_navBackBtn);
        _pdfRequiredControls.Add(_navBackBtn);

        _navForwardBtn = MakeToolButton("", "Tiến tới vị trí sau (Alt+→)", UiIcons.IconKind.NavForward);
        _navForwardBtn.Click += (_, _) => NavigateForward();
        flow.Controls.Add(_navForwardBtn);
        _pdfRequiredControls.Add(_navForwardBtn);

        var sep2 = MakeRibbonSeparator();
        flow.Controls.Add(sep2);
        _pdfRequiredControls.Add(sep2);

        // Hiển thị & OCR
        _ocrToolbarButton = MakeToolButton("OCR", "Bật/tắt bảng nhận dạng văn bản OCR", UiIcons.IconKind.Ocr);
        _ocrToolbarButton.Click += (_, _) => SetOcrOn(!_ocrOn);
        flow.Controls.Add(_ocrToolbarButton);
        _pdfRequiredControls.Add(_ocrToolbarButton);

        var toggleLeftBtn = MakeToolButton("", "Ẩn/hiện danh sách trang", UiIcons.IconKind.SidebarLeft);
        toggleLeftBtn.Click += (_, _) => SetLeftPanelOpen(!_leftOpen);
        flow.Controls.Add(toggleLeftBtn);

        var toggleRightBtn = MakeToolButton("", "Ẩn/hiện bảng thuộc tính", UiIcons.IconKind.SidebarRight);
        toggleRightBtn.Click += (_, _) => SetRightPanelOpen(!_rightOpen);
        flow.Controls.Add(toggleRightBtn);

        var searchBtn = MakeToolButton("Tìm", "Tìm kiếm văn bản trong PDF (Ctrl+F)", UiIcons.IconKind.Search);
        searchBtn.Click += (_, _) => OpenSearchBar();
        flow.Controls.Add(searchBtn);
        _pdfRequiredControls.Add(searchBtn);

        _highlightToolbarBtn = MakeToolButton("Highlight", "Bật/tắt chế độ bôi vàng trực tiếp lên PDF", UiIcons.IconKind.Highlight);
        _highlightToolbarBtn.Click += (_, _) => ToggleHighlightMode();
        flow.Controls.Add(_highlightToolbarBtn);
        _pdfRequiredControls.Add(_highlightToolbarBtn);

        _redactToolbarBtn = MakeToolButton("Che mờ", "Che thông tin nhạy cảm vĩnh viễn (Chuột phải: Bôi đen / Làm mờ / Khảm)", UiIcons.IconKind.Redact);
        _redactToolbarBtn.Click += (_, _) => ToggleRedactMode();
        _redactToolbarBtn.MouseUp += (_, me) =>
        {
            if (me.Button != MouseButtons.Right) return;
            var menu = new ContextMenuStrip();
            var m1 = new ToolStripMenuItem("Bôi đen (Mặc định)") { Checked = _redactStyle == RedactStyle.BlackBox };
            m1.Click += (_, _) => _redactStyle = RedactStyle.BlackBox;
            var m2 = new ToolStripMenuItem("Làm mờ (Gaussian Blur)") { Checked = _redactStyle == RedactStyle.GaussianBlur };
            m2.Click += (_, _) => _redactStyle = RedactStyle.GaussianBlur;
            var m3 = new ToolStripMenuItem("Khảm ô vuông (Mosaic)") { Checked = _redactStyle == RedactStyle.Pixelate };
            m3.Click += (_, _) => _redactStyle = RedactStyle.Pixelate;
            menu.Items.AddRange(new ToolStripItem[] { m1, m2, m3 });
            menu.Show(_redactToolbarBtn, new Point(0, _redactToolbarBtn.Height));
        };
        flow.Controls.Add(_redactToolbarBtn);
        _pdfRequiredControls.Add(_redactToolbarBtn);

        _editTextToolbarBtn = MakeToolButton("Sửa chữ", "Kéo khoanh vùng chữ cần sửa: tự che vùng cũ và vẽ đè chữ mới (Edit Text)", UiIcons.IconKind.Typewriter);
        _editTextToolbarBtn.Click += (_, _) => RunProFeature("Sửa chữ trực tiếp (Edit Text)", ToggleEditTextMode);
        flow.Controls.Add(_editTextToolbarBtn);
        _pdfRequiredControls.Add(_editTextToolbarBtn);
        MarkProButton(_editTextToolbarBtn);

        _invertToolbarBtn = MakeToolButton("Đảo màu", "Đảo màu trang PDF để đọc ban đêm dịu mắt", UiIcons.IconKind.Contrast);
        _invertToolbarBtn.Click += (_, _) => ToggleInvertPdfColors();
        flow.Controls.Add(_invertToolbarBtn);
        _pdfRequiredControls.Add(_invertToolbarBtn);

        var compareBtn = MakeDropdownToolButton(
            "So sánh ▾",
            "So sánh 2 tệp PDF cạnh nhau hoặc đối chiếu khác biệt văn bản",
            UiIcons.IconKind.SplitCompare,
            menu =>
            {
                menu.Items.Add("So sánh 2 tệp PDF cạnh nhau (Split View)...", null, (_, _) => OpenComparePdfDialog());
                menu.Items.Add("So sánh khác biệt văn bản (Text Diff)...", null, (_, _) => OpenTextDiffCompareDialog());
                menu.Items.Add("So sánh từng Pixel bằng OpenCV (Visual Diff)...", null, (_, _) => OpenVisualPixelDiffDialog());
                menu.Items.Add("So sánh hàng loạt nhiều cặp file (Batch Compare)...", null, (_, _) => RunProFeature("So sánh hàng loạt (Batch Compare)", OpenBatchCompareDialog));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Tìm kiếm nâng cao nhiều tệp PDF (Multi-file Search)...", null, (_, _) => RunProFeature("Tìm kiếm đa file (Multi-file Search)", OpenMultiFileSearchDialog));
            });
        flow.Controls.Add(compareBtn);
        MarkProButton(compareBtn);

        var cmdPaletteBtn = MakeToolButton("Tìm lệnh", "Mở bảng tìm & chạy nhanh mọi công cụ (Ctrl+Shift+P)", UiIcons.IconKind.CommandPalette);
        cmdPaletteBtn.Click += (_, _) => OpenCommandPalette();
        flow.Controls.Add(cmdPaletteBtn);

        var copyTextBtn = MakeToolButton("Copy chữ", "Copy toàn bộ chữ trên trang đang xem", UiIcons.IconKind.CopyText);
        copyTextBtn.Click += (_, _) => CopyCurrentPageText();
        flow.Controls.Add(copyTextBtn);
        _pdfRequiredControls.Add(copyTextBtn);

        var fullscreenBtn = MakeToolButton("", "Toàn màn hình (F11)", UiIcons.IconKind.Fullscreen);
        fullscreenBtn.Click += (_, _) => ToggleFullscreen();
        flow.Controls.Add(fullscreenBtn);
        _pdfRequiredControls.Add(fullscreenBtn);

        _ribbonPages.Add(page);
        return page;
    }

    private Panel BuildRibbonPagesTab()
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = RibbonBgColor };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
            BackColor = RibbonBgColor,
            Padding = new Padding(12, 8, 12, 6),
        };
        page.Controls.Add(flow);

        var mergeBtn = MakeToolButton("Gộp PDF", "Gộp nhiều tệp PDF thành một", UiIcons.IconKind.Merge);
        mergeBtn.Click += (_, _) => MergePdfFiles();
        flow.Controls.Add(mergeBtn);

        var splitMenuBtn = MakeDropdownToolButton(
            "Tách PDF ▾",
            "Tách trang, tách nhóm N trang, tách theo MB/Mục lục hoặc trích trang",
            UiIcons.IconKind.Split,
            menu =>
            {
                menu.Items.Add("Tách từng trang thành PDF riêng...", null, (_, _) => SplitCurrentDocument());
                menu.Items.Add("Tách nhóm mỗi tệp N trang...", null, (_, _) => SplitEveryNPages());
                menu.Items.Add("Tách nâng cao (theo MB hoặc Mục lục)...", null, (_, _) => SplitPdfAdvanced());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Trích xuất các trang chọn lọc...", null, (_, _) => ExtractPages());
            });
        flow.Controls.Add(splitMenuBtn);
        _pdfRequiredControls.Add(splitMenuBtn);

        var storyboardBtn = MakeToolButton("Storyboard", "Sắp xếp, xoay, nhân bản, kéo thả trang trực quan trên lưới lớn", UiIcons.IconKind.Reorder);
        storyboardBtn.Click += (_, _) => OpenVisualStoryboardDialog();
        flow.Controls.Add(storyboardBtn);

        var organizeMenuBtn = MakeDropdownToolButton(
            "Trang & Lọc ▾",
            "Sắp xếp thứ tự, xoá trang, chèn trang trắng, ghép chẵn/lẻ hoặc lọc trang trắng",
            UiIcons.IconKind.Trash,
            menu =>
            {
                menu.Items.Add("Sắp xếp thứ tự trang...", null, (_, _) => OpenReorderDialog());
                menu.Items.Add("Xoá các trang chọn lọc...", null, (_, _) => DeletePagesFromDocument());
                menu.Items.Add("Chèn 1 trang trắng sau trang đang xem", null, (_, _) => InsertBlankPageAfterCurrent());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Ghép xen kẽ 2 tập Scan Chẵn & Lẻ (Interleave)...", null, (_, _) => OpenInterleaveOddEvenDialog());
                menu.Items.Add("Tự động phát hiện & Xoá trang trắng...", null, (_, _) => OpenRemoveBlankPagesDialog());
            });
        flow.Controls.Add(organizeMenuBtn);

        var portfolioMenuBtn = MakeDropdownToolButton(
            "Mục lục & In ▾",
            "Đóng gói hồ sơ có Mục lục, tạo Bookmarks, dàn trang đóng sách hoặc tem vận đơn",
            UiIcons.IconKind.Booklet,
            menu =>
            {
                bool hasOpen = _document != null;
                menu.Items.Add("Đóng gói bộ hồ sơ có Mục lục tự động (Portfolio)...", null, (_, _) => RunProFeature("Hồ sơ Mục lục (Portfolio)", OpenAutoTocPortfolioDialog));
                var bmItem = new ToolStripMenuItem("Tạo cây Mục lục PDF tự động (Auto-Bookmark)...", null, (_, _) => OpenAutoBookmarkGeneratorDialog()) { Enabled = hasOpen };
                var bookItem = new ToolStripMenuItem("Dàn trang Đóng sách in 2 mặt (Booklet)...", null, (_, _) => OpenBookletImpositionDialog()) { Enabled = hasOpen };
                var thermItem = new ToolStripMenuItem("Tách / Gộp tem vận đơn in nhiệt (A4 ↔ A6)...", null, (_, _) => OpenThermalLabelSplitterDialog()) { Enabled = hasOpen };
                menu.Items.Add(bmItem);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(bookItem);
                menu.Items.Add(thermItem);
            });
        flow.Controls.Add(portfolioMenuBtn);
        MarkProButton(portfolioMenuBtn);

        var formCropMenuBtn = MakeDropdownToolButton(
            "Cắt & Form ▾",
            "Cắt khung trang trực quan và tạo / xuất dữ liệu biểu mẫu AcroForm",
            UiIcons.IconKind.FormFill,
            menu =>
            {
                bool hasOpen = _document != null;
                var cropVisItem = new ToolStripMenuItem("Cắt xén khung trang trực quan (giữ Vector)...", null, (_, _) => OpenVisualMarginCropperDialog()) { Enabled = hasOpen };
                var acroBuildItem = new ToolStripMenuItem("Tạo ô nhập liệu PDF tương tác (AcroForm)...", null, (_, _) => RunProFeature("Tạo ô nhập liệu AcroForm", OpenAcroFormBuilderDialog)) { Enabled = hasOpen };
                menu.Items.Add(cropVisItem);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(acroBuildItem);
                menu.Items.Add("Xuất / Nhập dữ liệu Form hàng loạt (Excel / JSON)...", null, (_, _) => RunProFeature("Dữ liệu Form Excel/JSON", OpenAcroFormBatchDataDialog));
            });
        flow.Controls.Add(formCropMenuBtn);
        MarkProButton(formCropMenuBtn);

        var pageSep1 = MakeRibbonSeparator();
        flow.Controls.Add(pageSep1);
        _pdfRequiredControls.Add(pageSep1);

        var insertHereBtn = MakeDropdownToolButton("Chèn trang ▾", "Chèn PDF hoặc Ảnh vào trước / sau trang đang xem", UiIcons.IconKind.Merge, menu =>
        {
            var beforeItem = new ToolStripMenuItem($"Chèn vào TRƯỚC Trang {_selectedPage}...");
            beforeItem.Click += (_, _) => InsertFromFileAtPage(_selectedPage, insertAfter: false);
            var afterItem = new ToolStripMenuItem($"Chèn vào SAU Trang {_selectedPage}...");
            afterItem.Click += (_, _) => InsertFromFileAtPage(_selectedPage, insertAfter: true);
            menu.Items.Add(beforeItem);
            menu.Items.Add(afterItem);
        });
        flow.Controls.Add(insertHereBtn);
        _pdfRequiredControls.Add(insertHereBtn);

        var pageSep2 = MakeRibbonSeparator();
        flow.Controls.Add(pageSep2);
        _pdfRequiredControls.Add(pageSep2);

        var cropBtn = MakeToolButton("Cắt lề", "Cắt bớt viền/lề thừa của trang PDF", UiIcons.IconKind.Crop);
        cropBtn.Click += (_, _) => CropPdfPages();
        flow.Controls.Add(cropBtn);
        _pdfRequiredControls.Add(cropBtn);

        var autoCropBtn = MakeToolButton("Cắt viền", "Tự động dò và cắt bỏ viền trắng thừa quanh nội dung", UiIcons.IconKind.Crop);
        autoCropBtn.Click += (_, _) => AutoCropWhitespace();
        flow.Controls.Add(autoCropBtn);
        _pdfRequiredControls.Add(autoCropBtn);

        var normalizeA4Btn = MakeToolButton("Khổ A4", "Chuẩn hoá toàn bộ trang về khổ A4 chuẩn", UiIcons.IconKind.NormalizeA4);
        normalizeA4Btn.Click += (_, _) => NormalizePagesToA4();
        flow.Controls.Add(normalizeA4Btn);
        _pdfRequiredControls.Add(normalizeA4Btn);

        var uniformMarginBtn = MakeToolButton("Căn lề", "Cân bằng kích thước, căn lề đồng bộ & bù lề đóng gáy (Gutter)", UiIcons.IconKind.NormalizeA4);
        uniformMarginBtn.Click += (_, _) => NormalizeWithUniformMargins();
        flow.Controls.Add(uniformMarginBtn);
        _pdfRequiredControls.Add(uniformMarginBtn);

        var splitHalfBtn = MakeToolButton("Chia đôi", "Cắt đôi mỗi trang theo chiều dọc hoặc ngang", UiIcons.IconKind.Split);
        splitHalfBtn.Click += (_, _) => SplitHalfPages();
        flow.Controls.Add(splitHalfBtn);
        _pdfRequiredControls.Add(splitHalfBtn);

        var bookmarkEditBtn = MakeToolButton("Mục lục", "Tạo và chỉnh sửa Mục lục (Bookmarks) của PDF", UiIcons.IconKind.Pin);
        bookmarkEditBtn.Click += (_, _) => OpenBookmarkEditor();
        flow.Controls.Add(bookmarkEditBtn);
        _pdfRequiredControls.Add(bookmarkEditBtn);

        var batchBtn = MakeToolButton("Hàng loạt", "Xử lý hàng loạt nhiều tệp PDF (Chuẩn hoá A4 / Footer)", UiIcons.IconKind.Merge);
        batchBtn.Click += (_, _) => OpenBatchProcessor();
        flow.Controls.Add(batchBtn);

        var pageProBtn = MakeDropdownToolButton("Trang Pro ▾", "Các công cụ xử lý trang & in ấn nâng cao", UiIcons.IconKind.Sparkles, menu =>
        {
            menu.ShowItemToolTips = true;
            var interleaveItem = new ToolStripMenuItem("Ghép xen kẽ 2 tệp PDF (Mặt trước + Mặt sau)...") { ToolTipText = "Ghép trang lẻ từ tệp A và trang chẵn từ tệp B (có đảo ngược) thành 1 tệp đúng thứ tự." };
            interleaveItem.Click += (_, _) => InterleaveTwoPdfs();
            var reverseItem = new ToolStripMenuItem("Đảo ngược thứ tự toàn bộ trang...") { ToolTipText = "Đảo ngược thứ tự toàn bộ trang từ cuối lên đầu (N → 1)." };
            reverseItem.Click += (_, _) => ReverseAllPages();
            var dupItem = new ToolStripMenuItem($"Nhân bản Trang {_selectedPage}...") { ToolTipText = "Tạo nhiều bản sao của trang đang xem (tiện in tem/phiếu N-up)." };
            dupItem.Click += (_, _) => DuplicateCurrentPage();
            var duplexBlankItem = new ToolStripMenuItem("Chèn trang trắng tự động cho in 2 mặt...") { ToolTipText = "Chèn trang trắng sau mỗi trang hoặc cuối các chương có số trang lẻ." };
            duplexBlankItem.Click += (_, _) => InsertBlankPagesForDuplex();
            var smartRotItem = new ToolStripMenuItem("Xoay trang thông minh (Ngang↔Dọc / 180°)...") { ToolTipText = "Tự động xoay đồng loạt trang Ngang→Dọc, Dọc→Ngang hoặc xoay 180° trang chẵn/lẻ." };
            smartRotItem.Click += (_, _) => SmartAutoRotatePages();
            var splitOrientItem = new ToolStripMenuItem("Tách riêng trang Dọc & trang Ngang...") { ToolTipText = "Tách riêng các trang Dọc và trang Ngang thành 2 tệp để in đúng khay giấy." };
            splitOrientItem.Click += (_, _) => SplitByOrientation();

            var contactSheetItem = new ToolStripMenuItem("Tạo Bảng tổng quan Thumbnail (Contact Sheet)...") { ToolTipText = "Xếp lưới thu nhỏ toàn bộ trang (3×4, 4×5...) kèm số trang bên dưới." };
            contactSheetItem.Click += (_, _) => CreateContactSheetPdf();
            var scaleShiftItem = new ToolStripMenuItem("Thu phóng & Dịch chuyển nội dung (In phôi / % / mm)...") { ToolTipText = "Co nội dung theo % chống mất mép hoặc dịch X/Y mm để in lên phôi có sẵn." };
            scaleShiftItem.Click += (_, _) => ScaleAndShiftContent();
            var batesItem = new ToolStripMenuItem("Đánh số hồ sơ liên hoàn (Bates Numbering)...") { ToolTipText = "Đánh mã tự tăng (vd: HS-2026-0001) nối tiếp xuyên suốt nhiều tệp PDF." };
            batesItem.Click += (_, _) => ApplyBatesNumbering();
            var removeBlankItem = new ToolStripMenuItem("Tự động phát hiện & Xoá trang trắng...") { ToolTipText = "Quét tìm các trang trắng thừa (mực < 0.15%) để xác nhận và xoá sạch." };
            removeBlankItem.Click += (_, _) => RemoveBlankPages();
            var regionPrintItem = new ToolStripMenuItem($"In / Trích nhanh Vùng chọn (Trang {_selectedPage})...") { ToolTipText = "Kéo chuột khoanh 1 vùng trên trang để in trực tiếp hoặc lưu thành PDF mới." };
            regionPrintItem.Click += (_, _) => OpenRegionPrintExportDialog();
            var deskewItem = new ToolStripMenuItem("Chỉnh thẳng trang scan bị nghiêng (Auto-Deskew)...") { ToolTipText = "Tự động đo góc nghiêng trang scan và xoay thẳng lại giữ nét vector." };
            deskewItem.Click += (_, _) => AutoDeskewPdfPages();
            var namedSplitItem = new ToolStripMenuItem("Tách theo nhiều khoảng trang đặt tên sẵn...") { ToolTipText = "Nhập nhiều dòng dạng '1-3: TenFile' để tách hàng loạt trong 1 lượt." };
            namedSplitItem.Click += (_, _) => SplitByNamedRanges();
            var keywordSplitItem = new ToolStripMenuItem("Tách PDF theo Từ khoá trên trang...") { ToolTipText = "Quét lớp chữ và tự động ngắt sang tệp mới mỗi khi gặp từ khoá chỉ định." };
            keywordSplitItem.Click += (_, _) => SplitByKeyword();
            var coverPageItem = new ToolStripMenuItem("Tạo nhanh Trang Bìa A4 ghép đầu tài liệu...") { ToolTipText = "Tạo nhanh trang bìa A4 có khung, tiêu đề, tác giả, ngày tháng ghép vào trang 1." };
            coverPageItem.Click += (_, _) => InsertQuickCoverPage();
            var ruledGridItem = new ToolStripMenuItem("Chèn dòng kẻ / Ô lưới ghi chú (Lined / Grid)...") { ToolTipText = "Phủ dòng kẻ ngang, ô ly vuông hoặc chấm bi lên các trang trắng để ghi chú." };
            ruledGridItem.Click += (_, _) => AddRuledOrGridLines();
            var customSizeItem = new ToolStripMenuItem("Đổi khổ giấy tùy chỉnh (A3, A5, B5, B4, Legal, mm, %)...") { ToolTipText = "Chuẩn hoá kích thước trang sang A3, A5, B5, B4, Legal, Rộng × Cao (mm) tùy chọn, hoặc co giãn theo tỷ lệ % tuỳ ý." };
            customSizeItem.Click += (_, _) => ResizeToCustomPageSize();
            var sectionPageNumItem = new ToolStripMenuItem("Đánh số trang nâng cao theo Section (La Mã/Ả Rập)...") { ToolTipText = "Khai báo nhiều dải trang với kiểu số (La Mã/Ả Rập) và điểm bắt đầu riêng, vd: i,ii,iii cho mục lục rồi 1,2,3 cho nội dung." };
            sectionPageNumItem.Click += (_, _) => RunProFeature("Đánh số trang theo Section", OpenSectionedPageNumberingDialog);
            var templateDesignItem = new ToolStripMenuItem("Thiết kế Template trích xuất dữ liệu (vẽ vùng OCR)...") { ToolTipText = "Khoanh vùng cố định trên trang mẫu (Số hoá đơn, Ngày, Tổng tiền...) và lưu thành Template." };
            templateDesignItem.Click += (_, _) => RunProFeature("Thiết kế Template trích xuất", OpenTemplateFieldDesignerDialog);
            var templateApplyItem = new ToolStripMenuItem("Áp dụng Template trích xuất cho hàng loạt file -> Excel...") { ToolTipText = "Chọn Template đã lưu và áp dụng hàng loạt lên các PDF cùng bố cục, xuất kết quả ra Excel." };
            templateApplyItem.Click += (_, _) => RunProFeature("Áp dụng Template trích xuất", OpenApplyFieldTemplateDialog);
            var preflightItem = new ToolStripMenuItem("Kiểm tra lỗi trước khi in (Print Preflight)...") { ToolTipText = "Kiểm tra lẫn khổ giấy, nội dung sát mép < 4 mm và trang trắng trước khi in." };
            preflightItem.Click += (_, _) => RunPrintPreflightCheck();
            var batchPrintItem = new ToolStripMenuItem("Hàng đợi In hàng loạt nhiều tệp (Batch Print)...") { ToolTipText = "Chọn nhiều PDF, sắp xếp thứ tự và gửi in tất cả trong 1 lượt." };
            batchPrintItem.Click += (_, _) => OpenBatchPrintQueue();
            var replacePagesItem = new ToolStripMenuItem("Thay thế trang chỉ định bằng tệp PDF khác...") { ToolTipText = "Thay thế 1 trang hoặc khoảng trang (vd: 3-5) bằng nội dung từ tệp PDF khác." };
            replacePagesItem.Click += (_, _) => ReplacePagesFromPdf();
            var grayscalePdfItem = new ToolStripMenuItem("Chuyển sang PDF Trắng-Đen chuẩn in (Grayscale)...") { ToolTipText = "Chuyển PDF màu sang thang xám hoặc đen trắng nét đậm cho máy in laser / photocopy." };
            grayscalePdfItem.Click += (_, _) => ConvertToGrayscalePrintPdf();
            var csvLabelItem = new ToolStripMenuItem("In Nhãn / Tem hàng loạt từ tệp CSV...") { ToolTipText = "Đọc danh sách từ CSV và dàn thành lưới nhãn A4 (2×5, 3×7, 2×4) để in." };
            csvLabelItem.Click += (_, _) => GenerateLabelsFromCsv();

            menu.Items.AddRange(new ToolStripItem[]
            {
                interleaveItem,
                replacePagesItem,
                new ToolStripSeparator(),
                reverseItem,
                dupItem,
                duplexBlankItem,
                removeBlankItem,
                coverPageItem,
                ruledGridItem,
                new ToolStripSeparator(),
                smartRotItem,
                deskewItem,
                splitOrientItem,
                namedSplitItem,
                keywordSplitItem,
                customSizeItem,
                scaleShiftItem,
                grayscalePdfItem,
                new ToolStripSeparator(),
                contactSheetItem,
                batesItem,
                csvLabelItem,
                regionPrintItem,
                preflightItem,
                batchPrintItem,
                new ToolStripSeparator(),
                sectionPageNumItem,
                templateDesignItem,
                templateApplyItem,
            });
        });
        flow.Controls.Add(pageProBtn);
        MarkProButton(pageProBtn);

        _ribbonPages.Add(page);
        return page;
    }

    private Panel BuildRibbonProtectTab()
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = RibbonBgColor };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
            BackColor = RibbonBgColor,
            Padding = new Padding(12, 8, 12, 6),
        };
        page.Controls.Add(flow);

        var watermarkBtn = MakeToolButton("Watermark", "Chèn watermark chữ vào mọi trang", UiIcons.IconKind.Watermark);
        watermarkBtn.Click += (_, _) => AddWatermark();
        flow.Controls.Add(watermarkBtn);
        _pdfRequiredEnabledControls.Add(watermarkBtn);

        var stampBtn = MakeToolButton("Đóng dấu", "Đóng dấu nhanh (ĐÃ DUYỆT, BẢN NHÁP, BÍ MẬT...)", UiIcons.IconKind.Stamp);
        stampBtn.Click += (_, _) => ApplyPresetStamp();
        flow.Controls.Add(stampBtn);
        _pdfRequiredEnabledControls.Add(stampBtn);

        var pageNumBtn = MakeToolButton("Đánh số", "Đánh số trang tự động lên mọi trang", UiIcons.IconKind.PageNumber);
        pageNumBtn.Click += (_, _) => AddPageNumbersToDocument();
        flow.Controls.Add(pageNumBtn);
        _pdfRequiredEnabledControls.Add(pageNumBtn);

        var headerFooterBtn = MakeToolButton("Header/Footer", "Chèn tiêu đề đầu trang & chân trang ({TenFile}, {Ngay}, {Trang}/{TongTrang})", UiIcons.IconKind.PageNumber);
        headerFooterBtn.Click += (_, _) => AddHeaderFooterToDocument();
        flow.Controls.Add(headerFooterBtn);
        _pdfRequiredEnabledControls.Add(headerFooterBtn);

        var signatureBtn = MakeToolButton("Chữ ký", "Chèn ảnh chữ ký hoặc con dấu lên PDF", UiIcons.IconKind.Signature);
        signatureBtn.Click += (_, _) => InsertSignatureToDocument();
        flow.Controls.Add(signatureBtn);
        _pdfRequiredEnabledControls.Add(signatureBtn);

        flow.Controls.Add(MakeRibbonSeparator());

        var compressMenuBtn = MakeDropdownToolButton(
            "Nén & Tối ưu ▾",
            "Nén dung lượng PDF hoặc phân tích chi tiết & hạ DPI ảnh sâu",
            UiIcons.IconKind.Compress,
            menu =>
            {
                menu.Items.Add("Nén PDF nhanh (nén luồng + ảnh JPEG)...", null, (_, _) => CompressPdf());
                menu.Items.Add("Phân tích dung lượng & Hạ DPI sâu (150/110/85 DPI)...", null, (_, _) => RunProFeature("Phân tích & Hạ DPI sâu", OpenPdfSizeInspectorDialog));
            });
        flow.Controls.Add(compressMenuBtn);
        _pdfRequiredEnabledControls.Add(compressMenuBtn);
        MarkProButton(compressMenuBtn);

        var secMenuBtn = MakeDropdownToolButton(
            "Ký số & Mật khẩu ▾",
            "Ký số .pfx, đặt mật khẩu mở tệp, phân quyền chi tiết hoặc gỡ mật khẩu",
            UiIcons.IconKind.ShieldCheck,
            menu =>
            {
                menu.Items.Add("Ký số điện tử (.pfx / .p12) & Kiểm tra chữ ký...", null, (_, _) => RunProFeature("Ký số điện tử (.pfx)", OpenDigitalSignatureDialog));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Đặt mật khẩu mở tệp (Mã hoá PDF)...", null, (_, _) => EncryptPdf());
                menu.Items.Add("Phân quyền chi tiết (Owner Password: In / Copy / Sửa)...", null, (_, _) => RunProFeature("Phân quyền chi tiết PDF", OpenPdfPermissionsDialog));
                menu.Items.Add("Gỡ mật khẩu PDF...", null, (_, _) => UnlockPdfDocument());
            });
        flow.Controls.Add(secMenuBtn);
        _pdfRequiredEnabledControls.Add(secMenuBtn);
        MarkProButton(secMenuBtn);

        var privacyMenuBtn = MakeDropdownToolButton(
            "Che mờ & Đính kèm ▾",
            "Che mờ theo mẫu CCCD/SĐT, làm sạch Metadata, tệp đính kèm và mã QR",
            UiIcons.IconKind.Redact,
            menu =>
            {
                menu.Items.Add("Tìm & Che mờ tự động theo mẫu (CCCD, SĐT, Email, Từ khoá)...", null, (_, _) => RunProFeature("Che mờ tự động theo mẫu", OpenPatternRedactionDialog));
                menu.Items.Add("Làm sạch siêu dữ liệu ẩn (Sanitize PDF)...", null, (_, _) => RunProFeature("Làm sạch siêu dữ liệu ẩn", OpenSanitizePdfDialog));
                menu.Items.Add("Chuyển chuẩn lưu trữ PDF/A (PDF/A-1b, PDF/A-2b)...", null, (_, _) => RunProFeature("Chuyển chuẩn PDF/A", OpenExportPdfADialog));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Gắn / Tách tệp đính kèm trong PDF (.docx, .xlsx, .xml)...", null, (_, _) => RunProFeature("Tệp đính kèm PDF", OpenPdfAttachmentsDialog));
                menu.Items.Add("Tạo & Đóng mã QR / Barcode vector lên PDF...", null, (_, _) => OpenGenerateQrStampDialog());
            });
        flow.Controls.Add(privacyMenuBtn);
        _pdfRequiredEnabledControls.Add(privacyMenuBtn);
        MarkProButton(privacyMenuBtn);

        _ribbonPages.Add(page);
        return page;
    }

    private Panel BuildRibbonConvertTab()
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = RibbonBgColor };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = RibbonBgColor,
            Padding = new Padding(12, 8, 12, 6),
        };
        page.Controls.Add(flow);

        _toPdfMenuBtn = MakeDropdownToolButton(
            "Chuyển sang PDF ▾",
            "Chuyển ảnh, Word, văn bản hoặc clipboard thành tệp PDF",
            UiIcons.IconKind.ImagePdf,
            menu =>
            {
                menu.Items.Add("Ảnh → PDF (chọn ảnh, ghép, nén, scan)...", null, (_, _) => ConvertImagesToPdf());
                menu.Items.Add("Office (Word / Excel / PowerPoint) → PDF...", null, (_, _) => ConvertOfficeToPdf());
                menu.Items.Add("Dán ảnh từ Clipboard → PDF (Ctrl+V)", null, (_, _) => CreatePdfFromClipboardImage());
                menu.Items.Add("TXT / Văn bản → PDF...", null, (_, _) => ConvertTextToPdf());
            });
        flow.Controls.Add(_toPdfMenuBtn);

        _fromPdfMenuBtn = MakeDropdownToolButton(
            "Chuyển PDF sang... ▾",
            "Xuất tệp PDF đang mở sang Word, Ảnh, TXT, HTML hoặc làm phẳng",
            UiIcons.IconKind.ExportImage,
            menu =>
            {
                menu.Items.Add("Word (.docx) — chỉnh sửa / giữ bố cục...", null, (_, _) => ExportPdfToWord());
                menu.Items.Add("Ảnh (PNG, JPG, Ảnh dài, ZIP)...", null, (_, _) => ExportPdfToImages());
                menu.Items.Add("Văn bản (.txt / .md) — tự động OCR...", null, (_, _) => ExportPdfToTxt());
                menu.Items.Add("Trang web HTML (.html)...", null, (_, _) => ExportPdfToHtml());
                menu.Items.Add("Markdown / JSON cho Dev & Notion...", null, (_, _) => OpenExportMarkdownJsonDialog());
                menu.Items.Add("Trích xuất toàn bộ ảnh gốc bên trong PDF...", null, (_, _) => OpenExtractRawImagesDialog());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Truyện tranh CBZ (.cbz)...", null, (_, _) => ExportPdfToCbz());
                menu.Items.Add("Sách EPUB (.epub)...", null, (_, _) => ExportPdfToEpub());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Làm phẳng PDF (PDF ảnh chống sửa / lỗi font)...", null, (_, _) => FlattenPdfToImagePdf());
            });
        flow.Controls.Add(_fromPdfMenuBtn);

        var batchMenuBtn = MakeDropdownToolButton(
            "Hàng loạt ▾",
            "Xử lý hàng loạt theo thư mục, chuyển đổi hoặc đóng gói hồ sơ",
            UiIcons.IconKind.Merge,
            menu =>
            {
                menu.Items.Add("Xử lý hàng loạt theo thư mục (Nén / Đóng dấu / Watermark / Số trang)...", null, (_, _) => RunProFeature("Xử lý hàng loạt theo thư mục", OpenBatchPipelineDialog));
                menu.Items.Add("Chuyển đổi định dạng hàng loạt (Word / TXT / Ảnh)...", null, (_, _) => BatchConvertPdfs());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Đóng gói bộ hồ sơ có Mục lục tự động (Portfolio)...", null, (_, _) => RunProFeature("Hồ sơ Mục lục (Portfolio)", OpenAutoTocPortfolioDialog));
                menu.Items.Add("Quy trình 1-Bấm (Workflow Macro Presets)...", null, (_, _) => RunProFeature("Quy trình 1-Bấm (Macros)", OpenWorkflowMacrosDialog));
            });
        flow.Controls.Add(batchMenuBtn);
        MarkProButton(batchMenuBtn);

        var watchBtn = MakeToolButton("Watch Folder", "Theo dõi thư mục nguồn để tự động chuyển sang PDF, nén & đóng dấu", UiIcons.IconKind.FolderWatch);
        watchBtn.Click += (_, _) => RunProFeature("Thư mục theo dõi tự động (Watch Folder)", OpenWatchFolderDialog);
        flow.Controls.Add(watchBtn);
        MarkProButton(watchBtn);

        var officeInvoiceBtn = MakeDropdownToolButton(
            "Biểu mẫu & Hóa đơn ▾",
            "Trộn thư Excel, tạo thẻ nhân viên kèm ảnh hoặc đọc hóa đơn điện tử XML",
            UiIcons.IconKind.TableExcel,
            menu =>
            {
                menu.Items.Add("Trộn thư hàng loạt từ Excel (.xlsx) / CSV → PDF...", null, (_, _) => RunProFeature("Trộn thư Excel → PDF", OpenMailMergeDialog));
                menu.Items.Add("Tạo Thẻ nhân viên / Sự kiện kèm Ảnh chân dung...", null, (_, _) => RunProFeature("Tạo Thẻ kèm Ảnh", OpenPhotoBadgeMergeDialog));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Đọc & Hiển thị Hóa đơn điện tử VN (.xml + .pdf)...", null, (_, _) => RunProFeature("Hóa đơn điện tử XML", OpenVietnamEInvoiceViewerDialog));
            });
        flow.Controls.Add(officeInvoiceBtn);
        MarkProButton(officeInvoiceBtn);

        _ribbonPages.Add(page);
        return page;
    }

    private Panel BuildRibbonSmartTab()
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = RibbonBgColor };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = RibbonBgColor,
            Padding = new Padding(12, 8, 12, 6),
        };
        page.Controls.Add(flow);

        var scanWiaBtn = MakeToolButton("Máy Scan", "Quét tài liệu trực tiếp từ máy Scan / ADF (Windows WIA)", UiIcons.IconKind.Scan);
        scanWiaBtn.Click += (_, _) => ScanFromWiaDevice();
        flow.Controls.Add(scanWiaBtn);

        var cleanScanBtn = MakeToolButton("Làm sạch", "Căn thẳng (Deskew), tẩy nền xám/vàng, xóa bóng gáy sách", UiIcons.IconKind.CleanScan);
        cleanScanBtn.Click += (_, _) => CleanAndDeskewScanPages();
        flow.Controls.Add(cleanScanBtn);
        _pdfRequiredControls.Add(cleanScanBtn);

        var bookSplitBtn = MakeToolButton("Tách sách", "Tách đôi trang sách scan 2 mặt & tự động cắt viền thừa (OpenCV)", UiIcons.IconKind.Crop);
        bookSplitBtn.Click += (_, _) => OpenBookSplitAndCropDialog();
        flow.Controls.Add(bookSplitBtn);
        _pdfRequiredControls.Add(bookSplitBtn);

        var searchableBtn = MakeToolButton("PDF tìm kiếm", "Nhúng lớp chữ ẩn (OCR) để Ctrl+F và copy trên bản scan", UiIcons.IconKind.Ocr);
        searchableBtn.Click += (_, _) => CreateSearchablePdf();
        flow.Controls.Add(searchableBtn);
        _pdfRequiredControls.Add(searchableBtn);

        var smartSep1 = MakeRibbonSeparator();
        flow.Controls.Add(smartSep1);

        var tableExcelBtn = MakeToolButton("Bảng → Excel", "Trích xuất bảng biểu PDF sang tệp Excel (.xlsx) chuẩn cột/dòng", UiIcons.IconKind.TableExcel);
        tableExcelBtn.Click += (_, _) => ExportPdfTablesToExcel();
        flow.Controls.Add(tableExcelBtn);
        _pdfRequiredControls.Add(tableExcelBtn);

        var qrBarcodeBtn = MakeToolButton("QR / Barcode", "Quét và giải mã QR Code / Mã vạch trên trang PDF", UiIcons.IconKind.QrCode);
        qrBarcodeBtn.Click += (_, _) => ScanQrAndBarcodesInPdf();
        flow.Controls.Add(qrBarcodeBtn);
        _pdfRequiredControls.Add(qrBarcodeBtn);

        _smartSnipToolbarBtn = MakeToolButton("Khoanh vùng", "Kéo khoanh vùng bất kỳ trên trang để OCR, dịch, tách bảng hoặc quét QR", UiIcons.IconKind.Crop);
        _smartSnipToolbarBtn.Click += (_, _) => ToggleSmartSnipMode();
        flow.Controls.Add(_smartSnipToolbarBtn);
        _pdfRequiredControls.Add(_smartSnipToolbarBtn);

        var smartSep2 = MakeRibbonSeparator();
        flow.Controls.Add(smartSep2);

        var smartRenameBtn = MakeToolButton("Đổi tên AI", "Gợi ý đổi tên tệp thông minh theo tiêu đề, số hiệu và ngày tháng", UiIcons.IconKind.SmartRename);
        smartRenameBtn.Click += (_, _) => SmartRenamePdfDialog();
        flow.Controls.Add(smartRenameBtn);

        var translateBtn = MakeToolButton("Dịch & Tóm tắt", "Dịch nhanh Anh ↔ Việt và tóm tắt ý chính đoạn văn bản", UiIcons.IconKind.Translate);
        translateBtn.Click += (_, _) => OpenTranslateAndSummaryTool();
        flow.Controls.Add(translateBtn);

        var aiChatBtn = MakeToolButton("Hỏi đáp AI", "Hỏi đáp, tóm tắt & rà soát rủi ro tài liệu qua Ollama / Gemini / OpenAI", UiIcons.IconKind.Sparkles);
        aiChatBtn.Click += (_, _) => RunProFeature("Hỏi đáp tài liệu với AI", OpenAiChatPdfDialog);
        flow.Controls.Add(aiChatBtn);
        _pdfRequiredEnabledControls.Add(aiChatBtn);
        MarkProButton(aiChatBtn);

        _ribbonPages.Add(page);
        return page;
    }

    private Panel BuildRibbonSystemTab()
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = RibbonBgColor };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = RibbonBgColor,
            Padding = new Padding(12, 8, 12, 6),
        };
        page.Controls.Add(flow);

        _metadataBtn = MakeToolButton("Metadata", "Xem và sửa Tiêu đề, Tác giả, Từ khoá của PDF", UiIcons.IconKind.Info);
        _metadataBtn.Click += (_, _) => EditPdfMetadata();
        flow.Controls.Add(_metadataBtn);

        var auditBtn = MakeToolButton("Kiểm tra In/Link", "Kiểm tra Font nhúng trước khi gửi in & quét liên kết hỏng trong PDF", UiIcons.IconKind.CheckMark);
        auditBtn.Click += (_, _) => OpenPrintAndLinkAuditorDialog();
        flow.Controls.Add(auditBtn);
        _pdfRequiredEnabledControls.Add(auditBtn);

        var macroBtn = MakeToolButton("Macro 1-Bấm", "Quản lý & chạy nhanh các quy trình xử lý PDF lưu sẵn", UiIcons.IconKind.WorkflowMacro);
        macroBtn.Click += (_, _) => RunProFeature("Quy trình 1-Bấm (Macros)", OpenWorkflowMacrosDialog);
        flow.Controls.Add(macroBtn);
        MarkProButton(macroBtn);

        var snapBtn = MakeToolButton("Snapshots", "Chụp & khôi phục các phiên bản dự phòng của tệp PDF", UiIcons.IconKind.Recent);
        snapBtn.Click += (_, _) => OpenVersionSnapshotsDialog();
        flow.Controls.Add(snapBtn);
        _pdfRequiredEnabledControls.Add(snapBtn);

        if (LicenseManager.IsCommercialBuild)
        {
            var licenseBtn = MakeToolButton(
                LicenseManager.IsProUnlocked ? "PRO Đã mở" : "Kích hoạt PRO",
                "Nhập License Key để mở khóa toàn bộ tính năng PRO",
                UiIcons.IconKind.ShieldCheck);
            licenseBtn.Click += (_, _) =>
            {
                if (LicenseManager.ShowUpgradeDialog(this, "PDF-lite Tool PRO"))
                {
                    foreach (var pb in _proRibbonButtons) pb.Invalidate();
                }
            };
            flow.Controls.Add(licenseBtn);
        }

        var shortcutBtn = MakeToolButton("Phím tắt", "Xem bảng tổng hợp toàn bộ phím tắt (F1)", UiIcons.IconKind.Info);
        shortcutBtn.Click += (_, _) => OpenShortcutCheatSheetDialog();
        flow.Controls.Add(shortcutBtn);

        var aboutBtn = MakeToolButton("Thông tin", "Giới thiệu, Kiểm tra cập nhật, Báo lỗi (GitHub) & Donate", UiIcons.IconKind.Home);
        aboutBtn.Click += (_, _) => OpenAboutAndSupportDialog();
        flow.Controls.Add(aboutBtn);

        var winShellBtn = MakeToolButton("Menu Win", "Gắn / gỡ 'Mở bằng PDF-lite Tool' vào chuột phải Windows", UiIcons.IconKind.WindowsShell);
        winShellBtn.Click += (_, _) => ToggleWindowsContextMenu();
        flow.Controls.Add(winShellBtn);

        var logsBtn = MakeToolButton("Thư mục Log", "Mở thư mục chứa log riêng của từng chức năng", UiIcons.IconKind.Recent);
        logsBtn.Click += (_, _) => AppLogger.OpenLogsFolder();
        flow.Controls.Add(logsBtn);

        var auditTrailBtn = MakeToolButton("Nhật ký file", "Xem lịch sử mở/sửa/ký số từng tệp PDF (theo dõi theo nội dung file, kể cả khi đổi tên)", UiIcons.IconKind.Recent);
        auditTrailBtn.Click += (_, _) => RunProFeature("Nhật ký thao tác file (Audit Trail)", OpenAuditTrailDialog);
        flow.Controls.Add(auditTrailBtn);
        MarkProButton(auditTrailBtn);

        var cliBtn = MakeToolButton("Lệnh CLI", "Xem hướng dẫn chạy tự động qua dòng lệnh / Task Scheduler", UiIcons.IconKind.CopyText);
        cliBtn.Click += (_, _) => MessageBox.Show(this, CliRunner.GetUsageText(), "CLI Automation", MessageBoxButtons.OK, MessageBoxIcon.Information);
        flow.Controls.Add(cliBtn);

        _ribbonPages.Add(page);
        return page;
    }

    private Guna2Button MakeDropdownToolButton(string text, string tooltip, UiIcons.IconKind icon, Action<ContextMenuStrip> populate)
    {
        var btn = MakeToolButton(text, tooltip, icon);
        var menu = new ContextMenuStrip { ShowItemToolTips = true };
        btn.Click += (_, _) =>
        {
            menu.Items.Clear();
            populate(menu);
            ApplyMenuTheme(menu);
            menu.Show(btn, new Point(0, btn.Height));
        };
        return btn;
    }

    private void ApplyMenuTheme(ContextMenuStrip menu)
    {
        menu.BackColor = UiTheme.Surface;
        menu.ForeColor = TextColor;
        foreach (ToolStripItem item in menu.Items)
        {
            item.BackColor = UiTheme.Surface;
            item.ForeColor = TextColor;
        }
    }

    private Panel MakeRibbonSeparator()
    {
        var sep = new Panel
        {
            Width = 1,
            Height = 24,
            Margin = new Padding(8, 5, 8, 5),
            BackColor = BorderColor,
        };
        _borderLines.Add(sep);
        return sep;
    }

    private Guna2Button MakeToolButton(string text, string tooltip, UiIcons.IconKind icon)
    {
        var iconOnly = string.IsNullOrEmpty(text);
        var btn = new Guna2Button
        {
            Text = text,
            Tag = icon,
            AutoSize = !iconOnly,
            Width = iconOnly ? 34 : 0,
            Height = 34,
            MinimumSize = new Size(0, 34),
            MaximumSize = new Size(0, 34),
            Padding = iconOnly ? Padding.Empty : new Padding(8, 0, 10, 0),
            Margin = new Padding(2, 0, 2, 0),
            Font = new Font("Segoe UI", 8.75f),
            ForeColor = RowLabelColor,
            FillColor = RibbonBgColor,
            BorderThickness = 1,
            BorderColor = RibbonBgColor,
            FocusedColor = Color.Transparent,
            Image = UiIcons.Create(icon, RowLabelColor, 15),
            ImageSize = new Size(15, 15),
            ImageAlign = iconOnly ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            ImageOffset = iconOnly ? Point.Empty : new Point(-2, 0),
            TextOffset = iconOnly ? Point.Empty : new Point(2, 0),
            HoverState =
            {
                FillColor = UiTheme.HoverFill,
                BorderColor = BorderColor,
                ForeColor = TextColor,
            },
            PressedColor = UiTheme.PressedFill,
            BorderRadius = 7,
            Cursor = Cursors.Hand,
        };
        _toolTip.SetToolTip(btn, tooltip);
        return btn;
    }

    // ---------------------------------------------------------------
    // Body: sidebar trái (thumbnail) + viewer + panel phải (thuộc tính/OCR)
    // ---------------------------------------------------------------
    private Panel BuildBody()
    {
        var body = new Panel { Dock = DockStyle.Fill };

        _rightPanel = BuildRightPanel();
        _rightPanel.Dock = DockStyle.Right;
        body.Controls.Add(_rightPanel);

        _rightCollapsedRail = BuildCollapsedRail(isLeft: false);
        _rightCollapsedRail.Dock = DockStyle.Right;
        _rightCollapsedRail.Visible = false;
        body.Controls.Add(_rightCollapsedRail);

        _leftPanel = BuildLeftPanel();
        _leftPanel.Dock = DockStyle.Left;
        body.Controls.Add(_leftPanel);

        _leftCollapsedRail = BuildCollapsedRail(isLeft: true);
        _leftCollapsedRail.Dock = DockStyle.Left;
        _leftCollapsedRail.Visible = false;
        body.Controls.Add(_leftCollapsedRail);

        _viewerHost = BuildViewer();
        _viewerHost.Dock = DockStyle.Fill;
        body.Controls.Add(_viewerHost);

        return body;
    }

    private Panel BuildCollapsedRail(bool isLeft)
    {
        var rail = new Panel
        {
            Width = 30,
            BackColor = UiTheme.Surface,
            Padding = new Padding(3, 10, 3, 10),
        };
        var border = new Panel { Dock = isLeft ? DockStyle.Right : DockStyle.Left, Width = 1, BackColor = BorderColor };
        _borderLines.Add(border);
        rail.Controls.Add(border);

        var btn = new Guna2Button
        {
            Text = isLeft ? "▶" : "◀",
            Size = new Size(22, 28),
            Location = new Point(isLeft ? 3 : 5, 10),
            BorderRadius = 6,
            FillColor = UiTheme.SurfaceAlt,
            BorderThickness = 1,
            BorderColor = BorderColor,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
            HoverState = { FillColor = UiTheme.HoverFill, BorderColor = AccentColor, ForeColor = AccentColor },
            PressedColor = UiTheme.PressedFill,
            Cursor = Cursors.Hand,
        };
        if (isLeft)
        {
            _leftExpandBtn = btn;
            btn.Click += (_, _) => SetLeftPanelOpen(true);
            _toolTip.SetToolTip(btn, "Mở danh sách trang");
        }
        else
        {
            _rightExpandBtn = btn;
            btn.Click += (_, _) => SetRightPanelOpen(true);
            _toolTip.SetToolTip(btn, "Mở bảng thuộc tính & OCR");
        }
        rail.Controls.Add(btn);
        return rail;
    }

    private Guna2Panel BuildLeftPanel()
    {
        var panel = new Guna2Panel
        {
            Width = 220,
            FillColor = UiTheme.Surface,
            BackColor = UiTheme.Surface,
            BorderThickness = 0,
            Padding = new Padding(10, 8, 10, 10),
        };
        var leftBorder = new Panel { Dock = DockStyle.Right, Width = 1, BackColor = BorderColor };
        _borderLines.Add(leftBorder);
        panel.Controls.Add(leftBorder);

        var headerRow = new Panel
        {
            Dock = DockStyle.Top,
            Height = 28,
            BackColor = Color.Transparent,
        };
        _thumbHeaderLabel = new Label
        {
            Text = "TRANG (0)",
            AutoSize = true,
            Location = new Point(0, 5),
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
        };
        _leftCollapseBtn = new Guna2Button
        {
            Text = "◀",
            Size = new Size(22, 22),
            Dock = DockStyle.Right,
            BorderRadius = 5,
            FillColor = Color.Transparent,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            HoverState = { FillColor = UiTheme.HoverFill, ForeColor = TextColor },
            PressedColor = UiTheme.PressedFill,
            Cursor = Cursors.Hand,
        };
        _leftCollapseBtn.Click += (_, _) => SetLeftPanelOpen(false);
        _toolTip.SetToolTip(_leftCollapseBtn, "Thu gọn danh sách bên trái");
        headerRow.Controls.Add(_thumbHeaderLabel);
        headerRow.Controls.Add(_leftCollapseBtn);
        panel.Controls.Add(headerRow);

        var tabBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 28,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 2, 0, 2),
        };
        Guna2Button MakeSidebarTabBtn(string text, LeftSidebarTab tab)
        {
            var btn = new Guna2Button
            {
                Text = text,
                Width = 64,
                Height = 24,
                BorderRadius = 6,
                FillColor = tab == LeftSidebarTab.Thumbnails ? UiTheme.AccentSoft : Color.Transparent,
                ForeColor = tab == LeftSidebarTab.Thumbnails ? AccentColor : MutedTextColor,
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                HoverState = { FillColor = UiTheme.HoverFill, ForeColor = TextColor },
                Margin = new Padding(0, 0, 2, 0),
                Cursor = Cursors.Hand,
            };
            btn.Click += (_, _) => SwitchLeftSidebarTab(tab);
            return btn;
        }
        _leftTabThumbBtn = MakeSidebarTabBtn("Trang", LeftSidebarTab.Thumbnails);
        _leftTabOutlineBtn = MakeSidebarTabBtn("Mục lục", LeftSidebarTab.Outline);
        _leftTabPinBtn = MakeSidebarTabBtn("Ghim", LeftSidebarTab.Bookmarks);
        _toolTip.SetToolTip(_leftTabThumbBtn, "Xem danh sách hình thu nhỏ các trang");
        _toolTip.SetToolTip(_leftTabOutlineBtn, "Xem cây mục lục (Bookmarks) nhúng sẵn trong PDF");
        _toolTip.SetToolTip(_leftTabPinBtn, "Xem và quản lý các trang đã ghim cá nhân (Ctrl+D)");
        tabBar.Controls.AddRange(new Control[] { _leftTabThumbBtn, _leftTabOutlineBtn, _leftTabPinBtn });
        panel.Controls.Add(tabBar);

        _thumbnailList = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = false,
            BackColor = Color.Transparent,
            Padding = new Padding(14, 4, 0, 0),
        };
        _thumbnailList.Resize += (_, _) => { UpdateThumbnailScrollbar(); EnsureThumbnailsRendered(); };
        _thumbnailList.Scroll += (_, _) => EnsureThumbnailsRendered();
        // Cuộn bằng lăn chuột không phát sinh sự kiện Scroll chuẩn của WinForms,
        // nên bắt luôn ở Paint (chạy sau mọi kiểu cuộn/resize) để không bị "trắng" thumbnail.
        _thumbnailList.Paint += (_, _) => EnsureThumbnailsRendered();
        panel.Controls.Add(_thumbnailList);

        // Lưới an toàn: các sự kiện Scroll/Paint của WinForms không phải lúc nào cũng phát sinh
        // đáng tin cậy khi cuộn bằng lăn chuột (đặc biệt với control Guna tuỳ biến), nên dùng
        // thêm Timer định kỳ kiểm tra để đảm bảo thumbnail không bao giờ bị "trắng" lâu dài.
        _thumbRenderTimer = new System.Windows.Forms.Timer { Interval = 200 };
        _thumbRenderTimer.Tick += (_, _) =>
        {
            if (_leftSidebarTab == LeftSidebarTab.Thumbnails && _thumbnailList.Visible)
                EnsureThumbnailsRendered();
        };
        _thumbRenderTimer.Start();

        _emptyThumbLabel = new Label
        {
            Text = "Chưa có trang nào.",
            Dock = DockStyle.Top,
            Height = 36,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.5f),
        };
        panel.Controls.Add(_emptyThumbLabel);

        // Panel Mục lục PDF (Bookmarks Tree)
        _outlinePanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Visible = false,
            Padding = new Padding(0, 4, 0, 0),
        };
        _outlineFilterBox = new TextBox
        {
            Dock = DockStyle.Top,
            Font = new Font("Segoe UI", 8.5f),
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = TextColor,
            PlaceholderText = "Lọc mục lục...",
        };
        _outlineFilterBox.TextChanged += (_, _) => FilterOutlineTree(_outlineFilterBox.Text);
        _emptyOutlineLabel = new Label
        {
            Text = "Tài liệu này chưa có mục lục nhúng sẵn.",
            Dock = DockStyle.Top,
            Height = 42,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.5f),
        };
        _outlineTree = new TreeView
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.Surface,
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 8.5f),
            ShowLines = true,
            FullRowSelect = true,
            HideSelection = false,
            Visible = false,
        };
        _outlineTree.NodeMouseClick += (_, e) =>
        {
            if (e.Node?.Tag is int targetPage && targetPage >= 1 && targetPage <= _pageCount)
            {
                NavigateToPage(targetPage, recordHistory: true);
            }
        };
        _outlinePanel.Controls.Add(_outlineTree);
        _outlinePanel.Controls.Add(_emptyOutlineLabel);
        _outlinePanel.Controls.Add(_outlineFilterBox);
        panel.Controls.Add(_outlinePanel);

        // Panel Đánh dấu cá nhân (Custom Bookmarks)
        _bookmarkPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Visible = false,
            Padding = new Padding(0, 4, 0, 0),
        };
        _addPinBtn = UiTheme.CreateSecondaryButton("+ Ghim trang này", 192, 28, UiIcons.IconKind.Pin);
        _addPinBtn.Dock = DockStyle.Top;
        _addPinBtn.Enabled = false;
        _addPinBtn.Click += (_, _) => PromptPinCurrentPage();

        _emptyBookmarkLabel = new Label
        {
            Text = "Mở tệp để ghim trang.",
            Dock = DockStyle.Top,
            Height = 44,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.25f),
            Padding = new Padding(0, 8, 0, 0),
        };
        _bookmarkListFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 8, 0, 0),
        };
        _bookmarkPanel.Controls.Add(_bookmarkListFlow);
        _bookmarkPanel.Controls.Add(_emptyBookmarkLabel);
        _bookmarkPanel.Controls.Add(_addPinBtn);
        panel.Controls.Add(_bookmarkPanel);

        headerRow.BringToFront();
        tabBar.BringToFront();
        _emptyThumbLabel.BringToFront();
        _thumbnailList.BringToFront();
        return panel;
    }

    private void UpdateThumbnailScrollbar()
    {
        if (_thumbnails.Count == 0)
        {
            _thumbnailList.AutoScroll = false;
            return;
        }
        int totalHeight = _thumbnailList.Padding.Vertical;
        foreach (var t in _thumbnails) totalHeight += t.Height + t.Margin.Vertical;
        _thumbnailList.AutoScroll = totalHeight > _thumbnailList.ClientSize.Height;
    }

    private void RebuildThumbnails()
    {
        // SuspendLayout/ResumeLayout: với tài liệu nhiều trang (vd. MOBI chuyển đổi hàng nghìn
        // trang), dọn dẹp từng control một mà không gộp layout sẽ khiến panel vẽ lại liên tục,
        // trông như đang "đóng từng trang" một cách chậm chạp.
        _thumbnailList.SuspendLayout();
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
            _thumbnailList.ResumeLayout(false);
            return;
        }

        _emptyThumbLabel.Visible = false;
        for (int i = 1; i <= _pageCount; i++)
        {
            _thumbnailList.Controls.Add(MakeThumbnail(i));
        }
        _thumbnailList.ResumeLayout(false);
        UpdateThumbnailScrollbar();
        _thumbnailList.PerformLayout();
        EnsureThumbnailsRendered();
    }

    /// <summary>
    /// Chỉ render ảnh cho các thumbnail đang (hoặc sắp) lọt vào khung nhìn của sidebar,
    /// thay vì render toàn bộ ngay khi mở file — quan trọng với tài liệu hàng nghìn trang
    /// (vd. truyện tranh MOBI chuyển thành PDF 1 ảnh/trang) để tránh đứng app lúc mở.
    /// </summary>
    private void EnsureThumbnailsRendered()
    {
        if (_document == null || _thumbnails.Count == 0) return;

        var viewport = _thumbnailList.ClientRectangle;
        int buffer = Math.Max(viewport.Height, 200);
        var expanded = new Rectangle(viewport.X, viewport.Y - buffer, viewport.Width, viewport.Height + buffer * 2);

        foreach (var thumb in _thumbnails)
        {
            // Không dùng Controls[0]: pageLabel.BringToFront() trong MakeThumbnail làm label
            // trở thành Controls[0] (index 0 = control trên cùng z-order trong WinForms),
            // khiến PictureBox luôn bị bỏ qua nếu giả định sai vị trí.
            var pb = thumb.Controls.OfType<PictureBox>().FirstOrDefault();
            if (pb == null) continue;
            if (pb.Image != null) continue; // đã render rồi
            if (!thumb.Bounds.IntersectsWith(expanded)) continue;

            int pageNumber = (int)thumb.Tag!;
            try
            {
                pb.Image = _document.Render(pageNumber - 1, thumb.Width, thumb.Height, BaseDpi, BaseDpi, false);
            }
            catch
            {
                // Bỏ qua trang lỗi, không chặn các thumbnail khác.
            }
        }
    }

    private Guna2Panel MakeThumbnail(int pageNumber)
    {
        var idx = pageNumber - 1;
        var sizePts = _document!.PageSizes[idx];
        const int thumbWidth = 136;
        int thumbHeight = Math.Max(80, (int)Math.Round(thumbWidth * (sizePts.Height / sizePts.Width)));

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
            Image = null, // render lười: chỉ dựng khi thumbnail lọt vào khung nhìn (xem EnsureThumbnailsRendered)
            SizeMode = PictureBoxSizeMode.StretchImage,
            Cursor = Cursors.Hand,
        };

        var pageLabel = new Label
        {
            Text = pageNumber.ToString(),
            AutoSize = true,
            BackColor = Color.FromArgb(215, 255, 255, 255),
            ForeColor = RowLabelColor,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            Padding = new Padding(4, 1, 4, 1),
            Cursor = Cursors.Hand,
        };

        thumb.Controls.Add(picture);
        thumb.Controls.Add(pageLabel);
        pageLabel.BringToFront();
        pageLabel.Location = new Point(thumb.Width - pageLabel.PreferredWidth - 6, thumb.Height - pageLabel.PreferredHeight - 4);

        void Select() => NavigateToPage(pageNumber, recordHistory: Math.Abs(pageNumber - _selectedPage) > 1);
        thumb.Click += (_, _) => Select();
        picture.Click += (_, _) => Select();
        pageLabel.Click += (_, _) => Select();
        AttachThumbnailContextMenu(thumb, pageNumber);

        _thumbnails.Add(thumb);
        return thumb;
    }

    private Panel BuildViewer()
    {
        var host = new Panel { BackColor = ViewerBgColor };

        _pageFrame = new Guna2Panel
        {
            FillColor = Color.White,
            BackColor = Color.White,
            BorderThickness = 0,
            Visible = false,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 10 },
        };
        _pageImage = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.StretchImage,
        };
        _pageImage.MouseDown += PageImage_MouseDown;
        _pageImage.MouseDoubleClick += PageImage_MouseDoubleClick;
        _pageImage.MouseMove += PageImage_MouseMove;
        _pageImage.MouseUp += PageImage_MouseUp;
        _pageImage.Paint += PageImage_Paint;
        _pageFrame.Controls.Add(_pageImage);

        _emptyViewerCard = new Guna2Panel
        {
            Size = new Size(380, 236),
            FillColor = UiTheme.Surface,
            BorderRadius = 14,
            BorderThickness = 1,
            BorderColor = BorderColor,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 8 },
        };

        _emptyIconBg = new Guna2Panel
        {
            Size = new Size(56, 56),
            BorderRadius = 14,
            FillColor = UiTheme.AccentSoft,
            Location = new Point(162, 28),
        };
        _emptyIconPic = new PictureBox
        {
            Image = UiIcons.Create(UiIcons.IconKind.PdfDoc, AccentColor, 28),
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.CenterImage,
        };
        _emptyIconBg.Controls.Add(_emptyIconPic);
        _emptyViewerCard.Controls.Add(_emptyIconBg);

        _emptyTitleLabel = new Label
        {
            Text = "Chưa có tài liệu nào đang mở",
            AutoSize = false,
            Size = new Size(340, 26),
            Location = new Point(20, 96),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
        };
        _emptySubtitleLabel = new Label
        {
            Text = "Kéo thả tệp PDF, Ảnh, Văn bản, MOBI, CBZ/CBR hoặc EPUB vào cửa sổ hoặc chọn thao tác bên dưới.",
            AutoSize = false,
            Size = new Size(340, 34),
            Location = new Point(20, 124),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 9f),
        };
        _emptyViewerCard.Controls.Add(_emptyTitleLabel);
        _emptyViewerCard.Controls.Add(_emptySubtitleLabel);

        var emptyOpenBtn = UiTheme.CreatePrimaryButton("Mở tệp", 136, 36, UiIcons.IconKind.Open);
        emptyOpenBtn.Location = new Point(48, 174);
        emptyOpenBtn.Click += (_, _) => OpenFile();
        _emptyViewerCard.Controls.Add(emptyOpenBtn);

        _emptyImgBtn = UiTheme.CreateSecondaryButton("Ảnh → PDF", 136, 36, UiIcons.IconKind.ImagePdf);
        _emptyImgBtn.Location = new Point(196, 174);
        _emptyImgBtn.Click += (_, _) => ConvertImagesToPdf();
        _emptyViewerCard.Controls.Add(_emptyImgBtn);

        host.Controls.Add(_pageFrame);
        host.Controls.Add(_emptyViewerCard);
        _searchBar = BuildSearchBar();
        host.Controls.Add(_searchBar);
        _searchBar.BringToFront();
        host.Resize += (_, _) => CenterViewerContent();
        host.HandleCreated += (_, _) => CenterViewerContent();

        _viewerHost = host;
        InitializeReaderUxControls();
        return host;
    }

    public bool PreFilterMessage(ref Message m)
    {
        const int WM_MOUSEWHEEL = 0x020A;
        if (m.Msg != WM_MOUSEWHEEL || _document == null || !_viewerHost.Visible || Form.ActiveForm != this)
        {
            return false;
        }

        if (!_viewerHost.RectangleToScreen(_viewerHost.ClientRectangle).Contains(Control.MousePosition))
        {
            return false;
        }

        int delta = (short)((long)m.WParam >> 16);
        bool ctrl = (ModifierKeys & Keys.Control) == Keys.Control;
        return HandleViewerWheel(delta, ctrl);
    }

    private bool HandleViewerWheel(int delta, bool ctrl)
    {
        if (delta == 0) return false;
        if (ctrl)
        {
            ChangeZoom(delta > 0 ? 0.1f : -0.1f);
            return true;
        }

        if (_viewMode == ReaderViewMode.ContinuousScroll)
        {
            _continuousCanvas.ScrollByDelta(delta);
            return true;
        }

        bool canScrollVertically = _viewerHost.AutoScroll && _viewerHost.VerticalScroll.Visible;
        if (!canScrollVertically)
        {
            if (_pageCount <= 1) return false;
            if (delta < 0 && _selectedPage < _pageCount)
            {
                SetSelectedPage(_selectedPage + 1);
                return true;
            }
            if (delta > 0 && _selectedPage > 1)
            {
                SetSelectedPage(_selectedPage - 1);
                return true;
            }
            return false;
        }

        int val = _viewerHost.VerticalScroll.Value;
        int maxVal = Math.Max(0, _viewerHost.VerticalScroll.Maximum - _viewerHost.VerticalScroll.LargeChange + 1);

        if (delta < 0 && val >= maxVal - 4 && _selectedPage < _pageCount)
        {
            _viewerHost.AutoScrollPosition = new Point(-_viewerHost.AutoScrollPosition.X, 0);
            SetSelectedPage(_selectedPage + 1);
            return true;
        }

        if (delta > 0 && val <= 2 && _selectedPage > 1)
        {
            _viewerHost.AutoScrollPosition = new Point(-_viewerHost.AutoScrollPosition.X, 0);
            SetSelectedPage(_selectedPage - 1);
            int prevMax = Math.Max(0, _viewerHost.VerticalScroll.Maximum - _viewerHost.VerticalScroll.LargeChange + 1);
            _viewerHost.AutoScrollPosition = new Point(-_viewerHost.AutoScrollPosition.X, prevMax);
            return true;
        }

        int step = SystemInformation.MouseWheelScrollLines * 24;
        int nextVal = Math.Clamp(val + (delta < 0 ? step : -step), 0, maxVal);
        _viewerHost.AutoScrollPosition = new Point(-_viewerHost.AutoScrollPosition.X, nextVal);
        return true;
    }

    private void CenterViewerContent()
    {
        if (_viewMode == ReaderViewMode.ContinuousScroll && _document != null)
        {
            if (_viewerHost.AutoScroll)
            {
                _viewerHost.AutoScroll = false;
                _viewerHost.AutoScrollPosition = Point.Empty;
            }
            _emptyViewerCard.Left = Math.Max(0, (_viewerHost.ClientSize.Width - _emptyViewerCard.Width) / 2);
            _emptyViewerCard.Top = Math.Max(0, (_viewerHost.ClientSize.Height - _emptyViewerCard.Height) / 2);
            PositionSearchBar();
            PositionPresentationBar();
            PositionAutoScrollBar();
            PositionTtsPlayerBar();
            return;
        }

        const int pageGap = 16;
        bool hasTwo = _viewMode == ReaderViewMode.TwoPage && _secondPageFrame.Visible;
        int totalW = _pageFrame.Visible ? _pageFrame.Width + (hasTwo ? pageGap + _secondPageFrame.Width : 0) : 0;
        int maxH = _pageFrame.Visible ? Math.Max(_pageFrame.Height, hasTwo ? _secondPageFrame.Height : 0) : 0;

        if (_pageFrame.Visible)
        {
            var needScroll = totalW > _viewerHost.ClientSize.Width - 16
                             || maxH > _viewerHost.ClientSize.Height - 16;
            if (_viewerHost.AutoScroll != needScroll)
            {
                _viewerHost.AutoScroll = needScroll;
                if (!needScroll) _viewerHost.AutoScrollPosition = Point.Empty;
            }
        }
        else if (_viewerHost.AutoScroll)
        {
            _viewerHost.AutoScroll = false;
            _viewerHost.AutoScrollPosition = Point.Empty;
        }

        int scrollX = _viewerHost.AutoScroll ? _viewerHost.AutoScrollPosition.X : 0;
        int scrollY = _viewerHost.AutoScroll ? _viewerHost.AutoScrollPosition.Y : 0;
        int startLeft = Math.Max(16, (_viewerHost.ClientSize.Width - totalW) / 2) + scrollX;
        int startTop = Math.Max(16, (_viewerHost.ClientSize.Height - maxH) / 2) + scrollY;
        _pageFrame.Left = startLeft;
        _pageFrame.Top = startTop + Math.Max(0, (maxH - _pageFrame.Height) / 2);
        if (hasTwo)
        {
            _secondPageFrame.Left = startLeft + _pageFrame.Width + pageGap;
            _secondPageFrame.Top = startTop + Math.Max(0, (maxH - _secondPageFrame.Height) / 2);
        }
        _emptyViewerCard.Left = Math.Max(0, (_viewerHost.ClientSize.Width - _emptyViewerCard.Width) / 2);
        _emptyViewerCard.Top = Math.Max(0, (_viewerHost.ClientSize.Height - _emptyViewerCard.Height) / 2);
        PositionSearchBar();
        PositionPresentationBar();
        PositionAutoScrollBar();
        PositionTtsPlayerBar();
    }

    private Guna2Panel BuildRightPanel()
    {
        var panel = new Guna2Panel
        {
            Width = 248,
            FillColor = UiTheme.Surface,
            BackColor = UiTheme.Surface,
            BorderThickness = 0,
            Padding = new Padding(14, 10, 14, 14),
            AutoScroll = false,
        };
        var rightBorder = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = BorderColor };
        _borderLines.Add(rightBorder);
        panel.Controls.Add(rightBorder);

        _rightStack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
        };
        var stack = _rightStack;

        var topHeaderRow = new Panel
        {
            Width = PropertyRowWidth,
            Height = 24,
            Margin = new Padding(0, 0, 0, 6),
            BackColor = Color.Transparent,
        };
        var propHeader = new Label
        {
            Text = "THUỘC TÍNH TÀI LIỆU",
            AutoSize = true,
            Location = new Point(0, 4),
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
        };
        _rightSectionHeaders.Add(propHeader);
        _rightCollapseBtn = new Guna2Button
        {
            Text = "▶",
            Size = new Size(22, 22),
            Location = new Point(PropertyRowWidth - 22, 1),
            BorderRadius = 5,
            FillColor = Color.Transparent,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            HoverState = { FillColor = UiTheme.HoverFill, ForeColor = TextColor },
            PressedColor = UiTheme.PressedFill,
            Cursor = Cursors.Hand,
        };
        _rightCollapseBtn.Click += (_, _) => SetRightPanelOpen(false);
        _toolTip.SetToolTip(_rightCollapseBtn, "Thu gọn bảng thuộc tính");
        topHeaderRow.Controls.Add(propHeader);
        topHeaderRow.Controls.Add(_rightCollapseBtn);
        stack.Controls.Add(topHeaderRow);
        _propsCard = new Guna2Panel
        {
            Width = PropertyRowWidth,
            AutoSize = true,
            FillColor = UiTheme.SurfaceAlt,
            BorderRadius = 8,
            BorderThickness = 1,
            BorderColor = BorderColor,
            Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(0, 0, 0, 14),
        };
        var propsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
        };
        _propFileName = PropertyRow("Tên tệp", "—", PropertyRowWidth - 22);
        _propFileSize = PropertyRow("Kích thước", "—", PropertyRowWidth - 22);
        _propPageCount = PropertyRow("Số trang", "—", PropertyRowWidth - 22);
        _propCreated = PropertyRow("Ngày tạo", "—", PropertyRowWidth - 22);
        propsFlow.Controls.Add(_propFileName);
        propsFlow.Controls.Add(_propFileSize);
        propsFlow.Controls.Add(_propPageCount);
        propsFlow.Controls.Add(_propCreated);
        _propsCard.Controls.Add(propsFlow);
        stack.Controls.Add(_propsCard);

        var ocrHeaderRow = new Panel
        {
            Width = PropertyRowWidth,
            Height = 24,
            Margin = new Padding(0, 0, 0, 8),
            BackColor = Color.Transparent,
        };
        var ocrHeaderLabel = new Label
        {
            Text = "OCR",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
            Location = new Point(0, 4),
        };
        _rightSectionHeaders.Add(ocrHeaderLabel);
        ocrHeaderRow.Controls.Add(ocrHeaderLabel);
        _ocrSwitch = new Guna2ToggleSwitch
        {
            Width = 40,
            Height = 20,
            CheckedState = { FillColor = AccentColor },
            Location = new Point(PropertyRowWidth - 40, 2),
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
        _ocrLanguageCombo = new Guna2ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 148,
            Height = 30,
            BorderRadius = 6,
            BorderColor = UiTheme.BorderStrong,
            FillColor = UiTheme.SurfaceAlt,
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 8.5f),
            FocusedState = { BorderColor = AccentColor },
        };
        _ocrLanguageCombo.Items.AddRange(new object[] { "Tự động (Việt + Anh)", "Chỉ Tiếng Việt (vie)", "Chỉ Tiếng Anh (eng)" });
        _ocrLanguageCombo.SelectedIndex = 0;
        langRow.Controls.Add(_ocrLanguageCombo);
        _ocrOptionsPanel.Controls.Add(langRow);

        var runOcrBtn = UiTheme.CreatePrimaryButton("Nhận dạng trang này", PropertyRowWidth, 35, UiIcons.IconKind.Sparkles);
        runOcrBtn.Margin = new Padding(0, 8, 0, 6);
        runOcrBtn.Click += (_, _) => RunOcrOnCurrentPage();
        _ocrOptionsPanel.Controls.Add(runOcrBtn);

        _makeSearchableBtn = UiTheme.CreateSecondaryButton("Tạo PDF tìm kiếm...", PropertyRowWidth, 34, UiIcons.IconKind.Ocr);
        _makeSearchableBtn.ForeColor = AccentColor;
        _makeSearchableBtn.BorderColor = UiTheme.AccentBorder;
        _makeSearchableBtn.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        _makeSearchableBtn.Margin = new Padding(0, 0, 0, 8);
        _makeSearchableBtn.Click += (_, _) => CreateSearchablePdf();
        _ocrOptionsPanel.Controls.Add(_makeSearchableBtn);
        stack.Controls.Add(_ocrOptionsPanel);

        _ocrOffLabel = new Label
        {
            Text = "Chưa bật OCR cho tài liệu này.",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.5f),
        };
        stack.Controls.Add(_ocrOffLabel);

        _notesSectionHeader = SectionHeader("GHI CHÚ DÁN");
        _notesSectionHeader.Margin = new Padding(0, 14, 0, 6);
        _rightSectionHeaders.Add(_notesSectionHeader);
        stack.Controls.Add(_notesSectionHeader);

        _notesCard = new Guna2Panel
        {
            Width = PropertyRowWidth,
            AutoSize = true,
            FillColor = UiTheme.SurfaceAlt,
            BorderRadius = 8,
            BorderThickness = 1,
            BorderColor = BorderColor,
            Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(0, 0, 0, 12),
        };
        _notesListFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
        };
        _notesCard.Controls.Add(_notesListFlow);
        stack.Controls.Add(_notesCard);
        RebuildStickyNotesSidebar();

        panel.Controls.Add(stack);
        return panel;
    }

    private static Label SectionHeader(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = MutedTextColor,
        Font = new Font("Segoe UI", 8f, FontStyle.Bold),
        Margin = new Padding(0, 0, 0, 6),
    };

    /// <summary>Một dòng "nhãn: giá trị" trong panel thuộc tính; giữ lại Label giá trị để cập nhật sau.</summary>
    private sealed class PropertyRowPanel : Panel
    {
        public Label ValueLabel = null!;
    }

    private static PropertyRowPanel PropertyRow(string label, string value, int rowWidth = PropertyRowWidth)
    {
        var row = new PropertyRowPanel { Width = rowWidth, Height = 22, Margin = new Padding(0, 2, 0, 2), BackColor = Color.Transparent };

        var labelCtrl = new Label
        {
            Text = label,
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.5f),
            Location = new Point(0, 3),
        };
        var valueLeft = labelCtrl.PreferredWidth + 8;
        var valueCtrl = new Label
        {
            Text = value,
            AutoSize = false,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Location = new Point(valueLeft, 1),
            Size = new Size(Math.Max(40, rowWidth - valueLeft), 20),
        };
        row.Controls.Add(labelCtrl);
        row.Controls.Add(valueCtrl);
        row.ValueLabel = valueCtrl;
        return row;
    }

    private static void SetPropertyValue(PropertyRowPanel row, string value)
    {
        row.ValueLabel.Text = value;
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
            Height = 28,
            FillColor = DarkBarColor,
            BackColor = DarkBarColor,
            BorderThickness = 0,
        };
        _statusBarPanel = bar;

        _statusPageNavPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = 220,
            BackColor = Color.Transparent,
            Padding = new Padding(10, 3, 0, 3),
        };
        var navFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
        };
        Guna2Button MakeNavStepBtn(string text, string tip) => new()
        {
            Text = text,
            Size = new Size(22, 22),
            BorderRadius = 4,
            FillColor = Color.Transparent,
            ForeColor = ColorTranslator.FromHtml("#B8BCCB"),
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            HoverState = { FillColor = Color.FromArgb(45, 255, 255, 255), ForeColor = Color.White },
            Margin = new Padding(0, 0, 4, 0),
            Cursor = Cursors.Hand,
        };
        _statusPrevPageBtn = MakeNavStepBtn("◀", "Trang trước (PageUp / ←)");
        _statusPrevPageBtn.Click += (_, _) => StepPage(-1);
        _toolTip.SetToolTip(_statusPrevPageBtn, "Trang trước (PageUp / ←)");

        _statusPagePrefixLabel = new Label
        {
            Text = "Trang",
            AutoSize = true,
            ForeColor = ColorTranslator.FromHtml("#B8BCCB"),
            Font = new Font("Segoe UI", 8.5f),
            Margin = new Padding(0, 3, 4, 0),
        };

        _statusPageInput = new TextBox
        {
            Width = 38,
            Height = 20,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(44, 49, 62),
            ForeColor = Color.White,
            TextAlign = HorizontalAlignment.Center,
            Font = new Font("Segoe UI", 8.25f, FontStyle.Bold),
            Margin = new Padding(0, 1, 4, 0),
            Text = "0",
        };
        _statusPageInput.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                CommitInlinePageInput();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                _statusPageInput.Text = _selectedPage.ToString();
                _viewerHost.Focus();
            }
        };
        _statusPageInput.LostFocus += (_, _) => _statusPageInput.Text = _pageCount > 0 ? _selectedPage.ToString() : "0";
        _toolTip.SetToolTip(_statusPageInput, "Nhập số trang rồi nhấn Enter (Ctrl+G)");

        _statusPageTotalLabel = new Label
        {
            Text = "/ 0",
            AutoSize = true,
            ForeColor = ColorTranslator.FromHtml("#B8BCCB"),
            Font = new Font("Segoe UI", 8.5f),
            Margin = new Padding(0, 3, 6, 0),
            Cursor = Cursors.Hand,
        };
        _statusPageTotalLabel.Click += (_, _) => FocusInlinePageInput();

        _statusNextPageBtn = MakeNavStepBtn("▶", "Trang sau (PageDown / →)");
        _statusNextPageBtn.Click += (_, _) => StepPage(1);
        _toolTip.SetToolTip(_statusNextPageBtn, "Trang sau (PageDown / →)");

        navFlow.Controls.AddRange(new Control[]
        {
            _statusPrevPageBtn, _statusPagePrefixLabel, _statusPageInput, _statusPageTotalLabel, _statusNextPageBtn
        });
        _statusPageNavPanel.Controls.Add(navFlow);

        var rightFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 3, 14, 0),
        };

        Guna2Button MakeStatusViewBtn(string text, string tip, ReaderViewMode mode)
        {
            var btn = new Guna2Button
            {
                Text = text,
                AutoSize = true,
                MinimumSize = new Size(34, 21),
                Height = 21,
                BorderRadius = 5,
                FillColor = Color.Transparent,
                ForeColor = ColorTranslator.FromHtml("#B8BCCB"),
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                HoverState = { FillColor = Color.FromArgb(45, 255, 255, 255), ForeColor = Color.White },
                Margin = new Padding(0, 0, 4, 0),
                Cursor = Cursors.Hand,
            };
            btn.Click += (_, _) => SetViewMode(mode);
            _toolTip.SetToolTip(btn, tip);
            return btn;
        }
        _statusViewSingleBtn = MakeStatusViewBtn("1 trang", "Chế độ 1 trang", ReaderViewMode.SinglePage);
        _statusViewTwoBtn = MakeStatusViewBtn("2 trang", "Chế độ 2 trang cạnh nhau", ReaderViewMode.TwoPage);
        _statusViewContBtn = MakeStatusViewBtn("Cuộn", "Chế độ cuộn liên tục", ReaderViewMode.ContinuousScroll);

        Label MakeStatusLabel(string text) => new()
        {
            Text = text,
            AutoSize = true,
            ForeColor = ColorTranslator.FromHtml("#B8BCCB"),
            Font = new Font("Segoe UI", 8.5f),
            Margin = new Padding(8, 3, 12, 0),
        };

        _statusReadProgressLabel = MakeStatusLabel("");
        _statusZoomLabel = MakeStatusLabel("100%");
        var engineLabel = MakeStatusLabel("PDFium • Nét ở mọi mức zoom");
        _statusSizeLabel = MakeStatusLabel("—");
        rightFlow.Controls.Add(_statusReadProgressLabel);
        rightFlow.Controls.Add(_statusViewSingleBtn);
        rightFlow.Controls.Add(_statusViewTwoBtn);
        rightFlow.Controls.Add(_statusViewContBtn);
        rightFlow.Controls.Add(_statusZoomLabel);
        rightFlow.Controls.Add(engineLabel);
        rightFlow.Controls.Add(_statusSizeLabel);

        _statusProgressPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(12, 5, 12, 0),
            Visible = false,
        };
        _statusProgressBar = new Guna2ProgressBar
        {
            Width = 190,
            Height = 10,
            BorderRadius = 5,
            FillColor = Color.FromArgb(46, 54, 70),
            ProgressColor = AccentColor,
            ProgressColor2 = UiTheme.AccentHover,
            Margin = new Padding(0, 4, 10, 0),
            Minimum = 0,
            Maximum = 100,
            Value = 0,
        };
        _statusProgressLabel = new Label
        {
            AutoSize = true,
            ForeColor = ColorTranslator.FromHtml("#D8DCE8"),
            Font = new Font("Segoe UI", 8.25f),
            Margin = new Padding(0, 1, 0, 0),
            Text = string.Empty,
        };
        _statusProgressPanel.Controls.Add(_statusProgressBar);
        _statusProgressPanel.Controls.Add(_statusProgressLabel);

        bar.Controls.Add(_statusProgressPanel);
        bar.Controls.Add(rightFlow);
        bar.Controls.Add(_statusPageNavPanel);
        InitializeReadingProgressControls();
        return bar;
    }

    private void BeginProgress(string statusText, int maximum)
    {
        if (_ribbonBar != null) _ribbonBar.Enabled = false;
        _statusProgressBar.Minimum = 0;
        _statusProgressBar.Maximum = Math.Max(1, maximum);
        _statusProgressBar.Value = 0;
        _statusProgressLabel.Text = statusText;
        _statusProgressPanel.Visible = true;
        _statusBarPanel.Refresh();
        Application.DoEvents();
    }

    private void ReportProgress(int current, int maximum, string statusText)
    {
        int safeMax = Math.Max(1, maximum);
        int safeVal = Math.Clamp(current, 0, safeMax);
        int pct = (int)Math.Round(safeVal * 100.0 / safeMax);
        _statusProgressBar.Maximum = safeMax;
        _statusProgressBar.Value = safeVal;
        _statusProgressLabel.Text = $"{statusText} ({pct}%)";
        _statusProgressBar.Refresh();
        _statusProgressLabel.Refresh();
        Application.DoEvents();
    }

    private void EndProgress()
    {
        if (_ribbonBar != null) _ribbonBar.Enabled = true;
        _statusProgressPanel.Visible = false;
        _statusProgressBar.Value = 0;
        _statusProgressLabel.Text = string.Empty;
        _statusBarPanel.Refresh();
    }

    // ---------------------------------------------------------------
    // Mở tệp / render trang bằng PDFium
    // ---------------------------------------------------------------
    private void OpenFile()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Tệp hỗ trợ (PDF, Office, Ảnh, Văn bản, MOBI, CBZ/CBR, EPUB)|*.pdf;*.docx;*.doc;*.rtf;*.xlsx;*.xls;*.pptx;*.ppt;*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif;*.txt;*.md;*.log;*.csv;*.mobi;*.prc;*.azw;*.cbz;*.cbr;*.epub|Tệp PDF (*.pdf)|*.pdf|Office (Word/Excel/PowerPoint)|*.docx;*.doc;*.rtf;*.xlsx;*.xls;*.pptx;*.ppt|Tệp ảnh (*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif|Văn bản (*.txt;*.md;*.log;*.csv)|*.txt;*.md;*.log;*.csv|Sách/Truyện MOBI (*.mobi;*.prc;*.azw)|*.mobi;*.prc;*.azw|Truyện tranh CBZ/CBR (*.cbz;*.cbr)|*.cbz;*.cbr|Sách EPUB (*.epub)|*.epub|Tất cả tệp (*.*)|*.*",
            Title = "Mở tệp (PDF, Office, Ảnh, Văn bản, MOBI, CBZ/CBR hoặc EPUB)",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.FileNames.Length == 0) return;
        OpenSupportedFiles(dlg.FileNames);
    }

    private void OpenSupportedFiles(string[] files)
    {
        int? gotoPage = _pendingGoToPage;
        _pendingGoToPage = null;

        var pdfs = files.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (pdfs.Length > 0)
        {
            AppLogger.Info("OpenFile", $"Mở PDF: {string.Join(", ", pdfs)}");
            foreach (var p in pdfs) LoadDocument(p);
            if (gotoPage is int page) NavigateToPage(page, recordHistory: false);
            return;
        }

        var mobiFiles = files.Where(f => SupportedMobiExts.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (mobiFiles.Length > 0)
        {
            AppLogger.Info("OpenFile", $"Mở MOBI: {mobiFiles[0]}");
            OpenMobiNative(mobiFiles[0]);
            return;
        }

        var cbzCbrFiles = files.Where(f => SupportedCbzCbrExts.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (cbzCbrFiles.Length > 0)
        {
            AppLogger.Info("OpenFile", $"Mở CBZ/CBR: {cbzCbrFiles[0]}");
            OpenCbzCbrFile(cbzCbrFiles[0]);
            return;
        }

        var epubFiles = files.Where(f => SupportedEpubExts.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (epubFiles.Length > 0)
        {
            AppLogger.Info("OpenFile", $"Mở EPUB: {epubFiles[0]}");
            OpenEpubNative(epubFiles[0]);
            return;
        }

        var officeFiles = files.Where(f => SupportedOfficeExts.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (officeFiles.Length > 0)
        {
            AppLogger.Info("OpenFile", $"Mở Office để chuyển PDF: {officeFiles[0]}");
            ConvertOfficeToPdf(officeFiles[0]);
            return;
        }

        var imgs = files.Where(f => SupportedImageExts.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (imgs.Length > 0)
        {
            AppLogger.Info("OpenFile", $"Mở ảnh để chuyển PDF: {string.Join(", ", imgs)}");
            ConvertImagesToPdf(imgs);
            return;
        }

        var txts = files.Where(f => SupportedTextExts.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (txts.Length > 0)
        {
            AppLogger.Info("OpenFile", $"Mở văn bản để chuyển PDF: {txts[0]}");
            ConvertTextToPdf(txts[0]);
            return;
        }

        AppLogger.Warn("OpenFile", $"Định dạng chưa được hỗ trợ: {string.Join(", ", files)}");
        MessageBox.Show(
            this,
            "Định dạng tệp này chưa được hỗ trợ.\nApp hỗ trợ: PDF, Word (.docx), Ảnh (JPG/PNG/BMP/TIF/GIF), Văn bản (TXT/MD/LOG/CSV), MOBI (.mobi/.prc/.azw), CBZ/CBR và EPUB.",
            "Mở tệp",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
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

            AuditTrail.RecordEvent("Mở file", path);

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
            AttachFileWatcher(tab);

            _document = tab.Document;
            _filePath = tab.FilePath;
            _pageCount = tab.PageCount;
            _selectedPage = tab.SelectedPage;
            _rotation = tab.Rotation;
            _zoom = tab.Zoom;
            _viewMode = tab.ViewMode;
            _navBackStack.Clear();
            _navForwardStack.Clear();
            _ocrTextCache.Clear();
            _annotations = tab.Annotations;
            _annotCmd = tab.AnnotCmd;
            _selectedAnnotId = null;
            CancelInlineTextEditor();
            TryRestoreAnnotationDraft(path);
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();

            RebuildTabStrip();
            RebuildThumbnails();
            RebuildOutlineTree();
            RebuildCustomBookmarkList();
            ClearPageLinksCache();
            ClearSearchHighlightBounds();
            ClearContentBoundsCache();
            if (TryApplySavedReadingState(path))
            {
                HighlightSelectedThumbnail();
                RenderCurrentPage();
            }
            else
            {
                FitToWidth(maxZoom: 1f);
            }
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

    /// <summary>
    /// Mở file PDF ở chế độ chia sẻ đọc/ghi/xóa (FileShare.ReadWrite | Delete) thay vì khóa độc
    /// quyền — giống cách SumatraPDF mở file, để công cụ khác (LaTeX, script xuất PDF...) vẫn
    /// ghi đè/xóa được file này trong lúc đang mở xem. PdfDocument sở hữu stream và tự đóng khi
    /// Dispose().
    /// </summary>
    private static FileStream OpenPdfSharedStream(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private PdfDocument? LoadPdfWithPasswordRetry(string path)
    {
        try
        {
            return PdfDocument.Load(OpenPdfSharedStream(path));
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
                    return PdfDocument.Load(OpenPdfSharedStream(path), password);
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
        UiTheme.StyleDialog(dlg);

        return dlg.ShowDialog(this) == DialogResult.OK ? passwordBox.Text : null;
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
            AppLogger.Info("MergePdf", $"Đã gộp {openDlg.FileNames.Length} tệp -> '{saveDlg.FileName}'");

            MessageBox.Show(this, $"Đã gộp {openDlg.FileNames.Length} tệp thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Gộp PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("MergePdf", "Gộp PDF thất bại", ex);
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

            AppLogger.Info("SplitPdf", $"Đã tách {input.PageCount} trang từ '{_filePath}' vào '{folderDlg.SelectedPath}'");
            MessageBox.Show(this, $"Đã tách {input.PageCount} trang vào thư mục:\n{folderDlg.SelectedPath}", "Tách trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SplitPdf", "Tách trang thất bại", ex);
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
        UiTheme.StyleDialog(dlg);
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
            AppLogger.Info("ExtractPages", $"Đã trích {pages.Count} trang từ '{_filePath}' -> '{saveDlg.FileName}'");

            MessageBox.Show(this, $"Đã trích {pages.Count} trang vào \"{Path.GetFileName(saveDlg.FileName)}\".", "Trích trang", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ExtractPages", "Trích trang thất bại", ex);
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
            AppLogger.Info("SavePdf", $"Đã lưu '{saveDlg.FileName}' (rotationDelta={rotationDelta})");

            MessageBox.Show(this, $"Đã lưu \"{Path.GetFileName(saveDlg.FileName)}\".", "Lưu", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SavePdf", "Lưu tệp thất bại", ex);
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
            AppLogger.Info("Watermark", $"Đã chèn watermark '{text}' vào '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã chèn watermark vào \"{Path.GetFileName(saveDlg.FileName)}\".", "Watermark", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Watermark", "Chèn watermark thất bại", ex);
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
            AppLogger.Info("CompressPdf", $"Nén '{_filePath}' -> '{saveDlg.FileName}': {FormatFileSize(before)} -> {FormatFileSize(after)} (jpeg={imagesRecompressed}, quality={quality}%)");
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
            AppLogger.Error("CompressPdf", "Nén PDF thất bại", ex);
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
        UiTheme.StyleDialog(dlg);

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
            AppLogger.Info("EncryptPdf", $"Đã đặt mật khẩu cho '{_filePath}' -> '{saveDlg.FileName}'");

            MessageBox.Show(this, $"Đã tạo PDF có mật khẩu:\n{saveDlg.FileName}", "Hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("EncryptPdf", "Đặt mật khẩu thất bại", ex);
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
        UiTheme.StyleDialog(dlg);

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

        try
        {
            AppLogger.Info("PrintPdf", $"Mở hộp thoại in '{_filePath}'");
            using var dlg = new ModernPrintDialog(_document, _pageCount, _selectedPage, _rotation, _filePath);
            dlg.ShowDialog(this);
            if (!string.IsNullOrWhiteSpace(dlg.ExportedPdfPath) && File.Exists(dlg.ExportedPdfPath))
            {
                LoadDocument(dlg.ExportedPdfPath);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("PrintPdf", "In tài liệu thất bại", ex);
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

        var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        var langCode = GetSelectedOcrLangCode(tessdataPath);
        if (string.IsNullOrEmpty(langCode))
        {
            MessageBox.Show(this, "Thiếu dữ liệu ngôn ngữ OCR (vie.traineddata / eng.traineddata) trong thư mục \"tessdata\" cạnh tệp chạy.", "OCR", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            AppLogger.Info("OcrPage", $"OCR trang {_selectedPage} của '{_filePath}' (lang={langCode}, conf={confidence:P0})");
            ShowOcrResultDialog(_selectedPage, text, confidence);
        }
        catch (Exception ex)
        {
            AppLogger.Error("OcrPage", $"OCR trang {_selectedPage} thất bại", ex);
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

        var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        var langCode = GetSelectedOcrLangCode(tessdataPath);
        if (string.IsNullOrEmpty(langCode))
        {
            MessageBox.Show(this, "Thiếu dữ liệu ngôn ngữ OCR (vie.traineddata / eng.traineddata) trong thư mục \"tessdata\" cạnh tệp chạy.", "OCR", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
        UiTheme.StyleDialog(progressForm);

        Exception? workError = null;
        var pageCount = _pageCount;
        var pdfiumDoc = _document;
        var srcPath = _filePath;
        bool prepShadow = _ocrShadowCheck.Checked;
        bool prepDeskew = _ocrDeskewCheck.Checked;
        bool prepPerspective = _ocrPerspectiveCheck.Checked;
        bool prepBinarize = _ocrBinarizeCheck.Checked;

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

                            PreprocessImageForOcrCore(tempPng, prepShadow, prepDeskew, prepPerspective, prepBinarize);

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
            AppLogger.Error("SearchablePdf", $"Tạo PDF tìm kiếm thất bại cho '{_filePath}'", workError);
            MessageBox.Show(this, $"Tạo PDF có thể tìm kiếm thất bại:\n{workError.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        AppLogger.Info("SearchablePdf", $"Đã tạo PDF tìm kiếm '{outPath}' từ '{_filePath}' (lang={langCode})");

        var openResult = MessageBox.Show(this, $"Đã tạo PDF có thể tìm kiếm:\n{outPath}\n\nMở tệp này ngay?", "Hoàn tất", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (openResult == DialogResult.Yes)
            LoadDocument(outPath);
    }

    /// <summary>Áp các bước tiền xử lý ảnh (nếu được tick) trực tiếp lên tệp PNG tại chỗ, trước khi đưa vào Tesseract.</summary>
    private void PreprocessImageForOcr(string imagePath) =>
        PreprocessImageForOcrCore(imagePath, _ocrShadowCheck.Checked, _ocrDeskewCheck.Checked, _ocrPerspectiveCheck.Checked, _ocrBinarizeCheck.Checked);

    private static void PreprocessImageForOcrCore(string imagePath, bool shadow, bool deskew, bool perspective, bool binarize)
    {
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
        UiTheme.StyleDialog(dlg);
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
        UiTheme.StyleDialog(dlg);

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
            AppLogger.Info("ReorderPages", $"Đã lưu thứ tự trang mới '{saveDlg.FileName}'");

            MessageBox.Show(this, $"Đã lưu thứ tự trang mới vào \"{Path.GetFileName(saveDlg.FileName)}\".", "Sắp xếp lại", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ReorderPages", "Sắp xếp trang thất bại", ex);
            MessageBox.Show(this, $"Lưu thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RenderCurrentPage()
    {
        RenderCurrentPageWithViewMode();
    }

    private void ResetZoom()
    {
        if (_document == null) return;
        _zoom = 1f;
        RenderCurrentPage();
    }

    private void ChangeZoom(float delta)
    {
        if (_document == null) return;
        _zoom = Math.Clamp(_zoom + delta, MinZoom, MaxZoom);
        RenderCurrentPage();
    }

    private void FitToWidth(float maxZoom = MaxZoom)
    {
        if (_document == null || _selectedPage < 1) return;
        var sizePts = _document.PageSizes[_selectedPage - 1];
        bool swapped = _rotation == PdfRotation.Rotate90 || _rotation == PdfRotation.Rotate270;
        float pageWidthPts = swapped ? sizePts.Height : sizePts.Width;
        float availableWidth = Math.Max(120, _viewerHost.ClientSize.Width - 40);
        if (_viewMode == ReaderViewMode.TwoPage)
        {
            var (_, rightPage) = GetTwoPagePair(_selectedPage);
            if (rightPage > 0)
            {
                var size2Pts = _document.PageSizes[rightPage - 1];
                pageWidthPts += swapped ? size2Pts.Height : size2Pts.Width;
                availableWidth = Math.Max(120, availableWidth - 16);
            }
        }
        float neededDpi = availableWidth / (pageWidthPts / 72f);
        _zoom = Math.Clamp(neededDpi / BaseDpi, MinZoom, maxZoom);
        RenderCurrentPage();
    }

    private void RotateView(int direction)
    {
        if (_document == null) return;
        int current = ((int)_rotation + direction) % 4;
        if (current < 0) current += 4;
        _rotation = (PdfRotation)current;
        _continuousCanvas.ClearCache();
        ClearContentBoundsCache();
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
        if (_viewerHost.AutoScroll) _viewerHost.AutoScrollPosition = new Point(0, 0);
        HighlightSelectedThumbnail();
        SyncSplitViewFromMainPage();
        if (_viewMode == ReaderViewMode.ContinuousScroll && _document != null)
        {
            _suppressContinuousSync = true;
            try
            {
                _continuousCanvas.ScrollToPage(pageNumber);
            }
            finally
            {
                _suppressContinuousSync = false;
            }
            UpdateStatusBar();
            UpdatePresentationLabel();
            return;
        }
        RenderCurrentPage();
        UpdatePresentationLabel();
    }

    private void SetLeftPanelOpen(bool open)
    {
        _leftOpen = open;
        _leftPanel.Visible = open;
        _leftCollapsedRail.Visible = !open;
        CenterViewerContent();
        if (open && _leftSidebarTab == LeftSidebarTab.Thumbnails) EnsureThumbnailsRendered();
    }

    private void SetRightPanelOpen(bool open)
    {
        _rightOpen = open;
        _rightPanel.Visible = open;
        _rightCollapsedRail.Visible = !open;
        CenterViewerContent();
    }

    private void SetOcrOn(bool on)
    {
        _ocrOn = on;
        UpdateOcrVisualState();
        _rightPanel.AutoScroll = _ocrOn && _rightStack.Height > _rightPanel.ClientSize.Height;
    }

    private void UpdateOcrVisualState()
    {
        _ocrSwitch.Checked = _ocrOn;
        _ocrOptionsPanel.Visible = _ocrOn;
        _ocrOffLabel.Visible = !_ocrOn;
        _ocrToolbarButton.FillColor = _ocrOn ? UiTheme.AccentSoft : RibbonBgColor;
        _ocrToolbarButton.BorderColor = _ocrOn ? UiTheme.AccentBorder : RibbonBgColor;
        _ocrToolbarButton.ForeColor = _ocrOn ? AccentColor : RowLabelColor;
        var oldOcrImg = _ocrToolbarButton.Image;
        _ocrToolbarButton.Image = UiIcons.Create(UiIcons.IconKind.Ocr, _ocrOn ? AccentColor : RowLabelColor, 15);
        oldOcrImg?.Dispose();
    }

    private void UpdateContextMenuVisibility()
    {
        bool hasPdf = _document != null
            && _pageCount > 0
            && !string.IsNullOrEmpty(_filePath)
            && _filePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

        foreach (var ctrl in _pdfRequiredControls)
        {
            ctrl.Visible = hasPdf;
        }
        foreach (var ctrl in _pdfRequiredEnabledControls)
        {
            ctrl.Enabled = hasPdf;
        }
        if (_toPdfMenuBtn != null) _toPdfMenuBtn.Visible = !hasPdf;
        if (_fromPdfMenuBtn != null) _fromPdfMenuBtn.Visible = hasPdf;
        if (_metadataBtn != null) _metadataBtn.Visible = hasPdf;
    }

    private void MarkProButton(Guna2Button btn)
    {
        if (!LicenseManager.IsCommercialBuild) return;
        _proRibbonButtons.Add(btn);
        btn.Paint += (_, pe) =>
        {
            if (LicenseManager.IsProUnlocked) return;
            var g = pe.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var badgeRect = new RectangleF(btn.Width - 26, 2, 24, 12);
            using var bg = new SolidBrush(Color.FromArgb(230, 217, 119, 6));
            g.FillRectangle(bg, badgeRect);
            using var f = new Font("Segoe UI", 6.2f, FontStyle.Bold);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("PRO", f, Brushes.White, badgeRect, sf);
        };
    }

    private void RunProFeature(string featureName, Action action)
    {
        if (!LicenseManager.EnsureProAccess(this, featureName)) return;
        foreach (var pb in _proRibbonButtons) pb.Invalidate();
        action();
    }

    private void UpdateStatusBar()
    {
        bool hasDoc = _document != null && _pageCount > 0;
        _statusPagePrefixLabel.Text = hasDoc ? "Trang" : "Không có tệp";
        _statusPageInput.Visible = hasDoc;
        _statusPageTotalLabel.Visible = hasDoc;
        _statusPrevPageBtn.Visible = hasDoc;
        _statusNextPageBtn.Visible = hasDoc;
        if (hasDoc && !_statusPageInput.Focused)
        {
            _statusPageInput.Text = _selectedPage.ToString();
        }
        _statusPageTotalLabel.Text = hasDoc ? $"/ {_pageCount}" : "";
        _statusPrevPageBtn.Enabled = hasDoc && _selectedPage > 1;
        _statusNextPageBtn.Enabled = hasDoc && _selectedPage < _pageCount;

        var zoomText = $"{Math.Round(_zoom * 100)}%";
        _statusZoomLabel.Text = zoomText;
        _toolbarZoomLabel.Text = zoomText;
        _statusSizeLabel.Text = _filePath != null ? FormatFileSize(new FileInfo(_filePath).Length) : "—";
        UpdateViewModeButtons();
        UpdateNavigationHistoryButtons();
        UpdatePresentationLabel();
        UpdateReadingProgress();
        UpdateContextMenuVisibility();
    }

    private void ToggleDarkMode()
    {
        UiTheme.IsDark = !UiTheme.IsDark;
        SaveSettings();
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        SuspendLayout();

        BackColor = PageBgColor;
        _ribbonBar.BackColor = RibbonBgColor;
        _ribbonTopBar.BackColor = RibbonHeaderBgColor;
        _ribbonSegHost.FillColor = UiTheme.TabStripBg;
        _ribbonSegHost.BorderColor = BorderColor;

        _themeToggleBtn.FillColor = UiTheme.Surface;
        _themeToggleBtn.BorderColor = BorderColor;
        _themeToggleBtn.HoverState.FillColor = UiTheme.HoverFill;
        _themeToggleBtn.PressedColor = UiTheme.PressedFill;
        var oldThemeImg = _themeToggleBtn.Image;
        _themeToggleBtn.Image = UiIcons.Create(UiTheme.IsDark ? UiIcons.IconKind.Sun : UiIcons.IconKind.Moon, RowLabelColor, 15);
        oldThemeImg?.Dispose();

        SelectRibbonTab(_activeRibbonIndex);

        foreach (var page in _ribbonPages)
        {
            page.BackColor = RibbonBgColor;
            foreach (Control child in page.Controls)
            {
                child.BackColor = RibbonBgColor;
                if (child is FlowLayoutPanel flow)
                {
                    foreach (Control c in flow.Controls)
                    {
                        if (c is Guna2Button btn && btn.Tag is UiIcons.IconKind kind)
                        {
                            ApplyThemeToRibbonButton(btn, kind, RibbonBgColor);
                        }
                        else if (c is Guna2Panel grp && Equals(grp.Tag, "ToolGroup"))
                        {
                            grp.FillColor = UiTheme.SurfaceAlt;
                            grp.BorderColor = BorderColor;
                            foreach (Control innerCtrl in grp.Controls)
                            {
                                if (innerCtrl is FlowLayoutPanel innerFlow)
                                {
                                    foreach (Control gc in innerFlow.Controls)
                                    {
                                        if (gc is Label gl) gl.ForeColor = MutedTextColor;
                                        else if (gc is Guna2Button gb && gb.Tag is UiIcons.IconKind gkind)
                                            ApplyThemeToRibbonButton(gb, gkind, UiTheme.SurfaceAlt);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        _toolbarZoomLabel.BackColor = UiTheme.SurfaceAlt;
        _toolbarZoomLabel.ForeColor = TextColor;

        _tabStripHost.BackColor = ToolbarBgColor;
        RebuildTabStrip();

        _leftPanel.FillColor = UiTheme.Surface;
        _leftPanel.BackColor = UiTheme.Surface;
        _leftCollapsedRail.BackColor = UiTheme.Surface;
        _leftCollapseBtn.ForeColor = MutedTextColor;
        _leftCollapseBtn.HoverState.FillColor = UiTheme.HoverFill;
        _leftCollapseBtn.HoverState.ForeColor = TextColor;
        _leftExpandBtn.FillColor = UiTheme.SurfaceAlt;
        _leftExpandBtn.BorderColor = BorderColor;
        _leftExpandBtn.ForeColor = MutedTextColor;
        _leftExpandBtn.HoverState.FillColor = UiTheme.HoverFill;
        _thumbHeaderLabel.ForeColor = MutedTextColor;
        _emptyThumbLabel.ForeColor = MutedTextColor;
        foreach (var thumb in _thumbnails)
        {
            var n = (int)thumb.Tag!;
            thumb.BorderColor = n == _selectedPage ? AccentColor : BorderColor;
        }

        _viewerHost.BackColor = _isFullscreen ? ColorTranslator.FromHtml("#111318") : ViewerBgColor;
        _continuousCanvas.BackColor = _viewerHost.BackColor;
        _outlineTree.BackColor = UiTheme.Surface;
        _outlineTree.ForeColor = TextColor;
        _outlineFilterBox.BackColor = UiTheme.SurfaceAlt;
        _outlineFilterBox.ForeColor = TextColor;
        if (_linkPeekPopup != null)
        {
            _linkPeekPopup.FillColor = UiTheme.Surface;
            _linkPeekPopup.BorderColor = UiTheme.BorderStrong;
            _linkPeekTitle.ForeColor = AccentColor;
        }
        _emptyOutlineLabel.ForeColor = MutedTextColor;
        _emptyBookmarkLabel.ForeColor = MutedTextColor;
        _addPinBtn.FillColor = UiTheme.Surface;
        _addPinBtn.BorderColor = UiTheme.BorderStrong;
        _addPinBtn.ForeColor = RowLabelColor;
        SwitchLeftSidebarTab(_leftSidebarTab);
        RebuildCustomBookmarkList();
        UpdateViewModeButtons();
        UpdateHandPanButtonStyle();
        UpdateAutoScrollButtonStyle();
        UpdateSplitViewButtonStyle();
        if (_splitPaneHost != null)
        {
            _splitPaneHost.BackColor = ViewerBgColor;
            _splitToolbar.BackColor = UiTheme.Surface;
            _splitScrollPanel.BackColor = ViewerBgColor;
        }
        _emptyViewerCard.FillColor = UiTheme.Surface;
        _emptyViewerCard.BorderColor = BorderColor;
        _emptyIconBg.FillColor = UiTheme.AccentSoft;
        _emptyIconPic.Image = UiIcons.Create(UiIcons.IconKind.PdfDoc, AccentColor, 28);
        _emptyTitleLabel.ForeColor = TextColor;
        _emptySubtitleLabel.ForeColor = MutedTextColor;
        _emptyImgBtn.FillColor = UiTheme.Surface;
        _emptyImgBtn.BorderColor = UiTheme.BorderStrong;
        _emptyImgBtn.ForeColor = RowLabelColor;
        _emptyImgBtn.HoverState.FillColor = UiTheme.HoverFill;
        _emptyImgBtn.HoverState.ForeColor = TextColor;
        _emptyImgBtn.Image = UiIcons.Create(UiIcons.IconKind.ImagePdf, RowLabelColor, 15);

        _rightPanel.FillColor = UiTheme.Surface;
        _rightPanel.BackColor = UiTheme.Surface;
        _rightCollapsedRail.BackColor = UiTheme.Surface;
        _rightCollapseBtn.ForeColor = MutedTextColor;
        _rightCollapseBtn.HoverState.FillColor = UiTheme.HoverFill;
        _rightCollapseBtn.HoverState.ForeColor = TextColor;
        _rightExpandBtn.FillColor = UiTheme.SurfaceAlt;
        _rightExpandBtn.BorderColor = BorderColor;
        _rightExpandBtn.ForeColor = MutedTextColor;
        _rightExpandBtn.HoverState.FillColor = UiTheme.HoverFill;
        _propsCard.FillColor = UiTheme.SurfaceAlt;
        _propsCard.BorderColor = BorderColor;
        if (_notesCard != null)
        {
            _notesCard.FillColor = UiTheme.SurfaceAlt;
            _notesCard.BorderColor = BorderColor;
        }
        RebuildStickyNotesSidebar();
        foreach (var h in _rightSectionHeaders) h.ForeColor = MutedTextColor;
        foreach (var row in new[] { _propFileName, _propFileSize, _propPageCount, _propCreated })
        {
            foreach (Control c in row.Controls)
            {
                if (c is Label lbl)
                {
                    lbl.ForeColor = lbl == row.ValueLabel ? TextColor : MutedTextColor;
                }
            }
        }

        _ocrOffLabel.ForeColor = MutedTextColor;
        foreach (var chk in new[] { _ocrDeskewCheck, _ocrPerspectiveCheck, _ocrShadowCheck, _ocrBinarizeCheck })
        {
            chk.ForeColor = RowLabelColor;
        }
        foreach (Control c in _ocrOptionsPanel.Controls)
        {
            if (c is FlowLayoutPanel fl)
            {
                foreach (Control sub in fl.Controls)
                {
                    if (sub is Label lbl) lbl.ForeColor = RowLabelColor;
                }
            }
        }
        _ocrLanguageCombo.FillColor = UiTheme.SurfaceAlt;
        _ocrLanguageCombo.BorderColor = UiTheme.BorderStrong;
        _ocrLanguageCombo.ForeColor = TextColor;

        _makeSearchableBtn.FillColor = UiTheme.Surface;
        _makeSearchableBtn.BorderColor = UiTheme.AccentBorder;
        _makeSearchableBtn.HoverState.FillColor = UiTheme.HoverFill;

        foreach (var line in _borderLines)
        {
            line.BackColor = BorderColor;
        }

        UpdateOcrVisualState();
        ApplySearchBarTheme();
        ResumeLayout(true);
    }

    private string GetSelectedOcrLangCode(string tessdataPath)
    {
        string? preferred = _ocrLanguageCombo.SelectedIndex switch
        {
            1 => "vie",
            2 => "eng",
            _ => null,
        };
        return ResolveOcrLangCode(tessdataPath, preferred);
    }

    private static string ResolveOcrLangCode(string tessdataPath, string? preferred = null)
    {
        bool hasVie = File.Exists(Path.Combine(tessdataPath, "vie.traineddata"));
        bool hasEng = File.Exists(Path.Combine(tessdataPath, "eng.traineddata"));
        if (preferred == "vie" && hasVie) return "vie";
        if (preferred == "eng" && hasEng) return "eng";
        if (hasVie && hasEng) return "vie+eng";
        if (hasVie) return "vie";
        if (hasEng) return "eng";
        return string.Empty;
    }

    private void ApplyThemeToRibbonButton(Guna2Button btn, UiIcons.IconKind kind, Color fill)
    {
        btn.FillColor = fill;
        btn.BorderColor = fill;
        btn.ForeColor = RowLabelColor;
        btn.HoverState.FillColor = UiTheme.HoverFill;
        btn.HoverState.BorderColor = BorderColor;
        btn.HoverState.ForeColor = TextColor;
        btn.PressedColor = UiTheme.PressedFill;
        var oldBtnImg = btn.Image;
        btn.Image = UiIcons.Create(kind, RowLabelColor, 15);
        oldBtnImg?.Dispose();
    }
}
