using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Guna.UI2.WinForms;
using PdfiumViewer;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.AcroForms;
using PdfSharp.Pdf.Annotations;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private AnnotationToolMode _annotMode = AnnotationToolMode.None;
    private List<PdfAnnotationItem> _annotations = new();
    private AnnotationCommandManager _annotCmd = new();
    private Guid? _selectedAnnotId;

    // Active style settings for annotations
    private string _annotFontName = "Segoe UI";
    private float _annotFontSize = 13f;
    private bool _annotFontBold;
    private bool _annotFontItalic;
    private Color _annotStrokeColor = Color.FromArgb(220, 38, 38);
    private Color _annotFillColor = Color.FromArgb(253, 224, 71);
    private int _annotFillOpacity; // 0..255
    private float _annotStrokeWidth = 2.4f;

    // Dragging / drawing state
    private bool _isDrawingAnnot;
    private Point _annotDragStart;
    private Rectangle _annotDragRect;
    private Point _annotDragCurrent;
    private readonly List<PointF> _currentInkPoints = new();

    // Moving / resizing an existing annotation
    private enum ResizeCorner { None, TopLeft, TopRight, BottomLeft, BottomRight }
    private bool _isMovingAnnot;
    private bool _isRotatingAnnot;
    private float _rotateOrigDeg;
    private ResizeCorner _activeResizeCorner = ResizeCorner.None;
    private PointF _moveStartNorm;
    private RectangleF _moveOrigBounds;
    private List<PointF> _moveOrigPoints = new();

    // Quick date / dynamic stamp text
    private string? _pendingQuickStampText;

    // Inline text editor
    private TextBox? _inlineTextBox;
    private PointF _inlineTextNormPos;
    private Guid? _editingTextAnnotId;

    // Signature & image stamp placement
    private SignatureTemplate? _pendingSignatureTemplate;
    private byte[]? _pendingImageStampBytes;

    // Counter stamp & Measure tool
    private int _counterNextValue = 1;
    private bool _counterUseLetters;
    private double _measureScaleDenominator = 1.0;

    // Mini Quick Bar (1-click color, stroke width & opacity)
    private Guna2Panel? _annotQuickBar;
    private readonly List<Guna2Button> _quickColorBtns = new();
    private readonly List<(float Width, Guna2Button Btn)> _quickWidthBtns = new();
    private readonly List<(int Opacity, Guna2Button Btn)> _quickOpacityBtns = new();
    private int _annotItemOpacity = 255;

    // Redact style (BlackBox / GaussianBlur / Pixelate)
    private RedactStyle _redactStyle = RedactStyle.BlackBox;

    // Copy/Paste, Eraser & Sidebar Filter
    private PdfAnnotationItem? _copiedAnnotation;
    private bool _isErasingAnnot;
    private ComboBox? _annotFilterCombo;

    // Area measurement & Custom stamp
    private readonly List<PointF> _currentAreaPoints = new();
    private PointF? _areaHoverPoint;
    private CustomStampPreset? _pendingCustomStamp;

    // Sticky notes sidebar UI
    private Label? _notesSectionHeader;
    private Guna2Panel? _notesCard;
    private FlowLayoutPanel? _notesListFlow;
    private Guid? _hoveredStickyNoteId;

    // Ribbon buttons for Group 2
    private readonly Dictionary<AnnotationToolMode, Guna2Button> _annotToolButtons = new();
    private Guna2Button _annotUndoBtn = null!;
    private Guna2Button _annotRedoBtn = null!;
    private Guna2Button _annotSaveBtn = null!;
    private Guna2Button _annotFlattenBtn = null!;

    private Panel BuildRibbonAnnotateTab()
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

        void AddTool(AnnotationToolMode mode, string label, string tip, UiIcons.IconKind icon)
        {
            var btn = MakeToolButton(label, tip, icon);
            btn.Click += (_, _) => SetAnnotationMode(mode == _annotMode ? AnnotationToolMode.None : mode);
            flow.Controls.Add(btn);
            _pdfRequiredControls.Add(btn);
            _annotToolButtons[mode] = btn;
        }

        AddTool(AnnotationToolMode.Select, "Chọn", "Chọn, di chuyển, co giãn hoặc xoá chú thích (Del)", UiIcons.IconKind.CursorSelect);
        AddTool(AnnotationToolMode.Eraser, "Tẩy", "Click hoặc kéo qua chú thích / nét vẽ để xoá", UiIcons.IconKind.Eraser);

        flow.Controls.Add(MakeRibbonSeparator());

        AddTool(AnnotationToolMode.AddText, "Chèn chữ", "Click lên trang PDF để gõ chữ trực tiếp", UiIcons.IconKind.Typewriter);
        AddTool(AnnotationToolMode.FreehandPen, "Bút vẽ", "Vẽ tự do mượt nét trực tiếp lên trang", UiIcons.IconKind.Pen);

        var shapeBtn = MakeToolButton("Hình & Đánh dấu ▾", "Chữ nhật, Elip, Mũi tên, Đường thẳng, Highlight/Gạch chân/Gạch ngang bắt dòng", UiIcons.IconKind.Shapes);
        shapeBtn.Click += (_, _) => ShowShapesMenu(shapeBtn);
        flow.Controls.Add(shapeBtn);
        _pdfRequiredControls.Add(shapeBtn);

        flow.Controls.Add(MakeRibbonSeparator());

        var signStampBtn = MakeToolButton("Ký & Dấu ▾", "Ký tay, Dấu ảnh tách nền, Dấu ✓/✗, Ngày / Ký, Thư viện con dấu", UiIcons.IconKind.Signature);
        signStampBtn.Click += (_, _) => ShowSignAndStampMenu(signStampBtn);
        flow.Controls.Add(signStampBtn);
        _pdfRequiredControls.Add(signStampBtn);

        var noteMeasureBtn = MakeToolButton("Ghi chú & Đo ▾", "Ghi chú dán, Đánh số ①②③, Thước đo mm/cm, Đo diện tích đa giác", UiIcons.IconKind.StickyNote);
        noteMeasureBtn.Click += (_, _) => ShowNotesAndMeasureMenu(noteMeasureBtn);
        flow.Controls.Add(noteMeasureBtn);
        _pdfRequiredControls.Add(noteMeasureBtn);

        flow.Controls.Add(MakeRibbonSeparator());

        var styleBtn = MakeToolButton("Màu / Cỡ", "Tuỳ chỉnh font chữ, màu mực, độ dày nét & độ mờ nền", UiIcons.IconKind.Info);
        styleBtn.Click += (_, _) => OpenAnnotationStyleDialog();
        flow.Controls.Add(styleBtn);

        _annotUndoBtn = MakeToolButton("Hoàn tác", "Hoàn tác thao tác vừa rồi (Ctrl+Z)", UiIcons.IconKind.Undo);
        _annotUndoBtn.Click += (_, _) => UndoAnnotation();
        flow.Controls.Add(_annotUndoBtn);

        _annotRedoBtn = MakeToolButton("Làm lại", "Làm lại thao tác vừa hoàn tác (Ctrl+Y)", UiIcons.IconKind.Redo);
        _annotRedoBtn.Click += (_, _) => RedoAnnotation();
        flow.Controls.Add(_annotRedoBtn);

        flow.Controls.Add(MakeRibbonSeparator());

        var utilBtn = MakeToolButton("Tiện ích ▾", "Điền Form (AcroForm), Chụp vùng 300 DPI, Xuất/Nhập JSON", UiIcons.IconKind.FormFill);
        utilBtn.Click += (_, _) => ShowAnnotUtilitiesMenu(utilBtn);
        flow.Controls.Add(utilBtn);
        _pdfRequiredControls.Add(utilBtn);

        _annotSaveBtn = MakeToolButton("Lưu chú thích", "Ghi toàn bộ chú thích vào tệp PDF mới", UiIcons.IconKind.Save);
        _annotSaveBtn.Click += (_, _) => SaveAnnotationsToPdf(flatten: false);
        flow.Controls.Add(_annotSaveBtn);
        _pdfRequiredControls.Add(_annotSaveBtn);

        _annotFlattenBtn = MakeToolButton("Gộp phẳng", "Gộp phẳng toàn bộ chú thích & chữ ký để không thể sửa/xoá", UiIcons.IconKind.Flatten);
        _annotFlattenBtn.Click += (_, _) => SaveAnnotationsToPdf(flatten: true);
        flow.Controls.Add(_annotFlattenBtn);
        _pdfRequiredControls.Add(_annotFlattenBtn);

        UpdateAnnotationToolbarVisuals();
        _ribbonPages.Add(page);
        return page;
    }

    private void SetAnnotationMode(AnnotationToolMode mode)
    {
        CommitInlineTextEditor();
        _pendingQuickStampText = null;
        if (mode != AnnotationToolMode.MeasureArea)
        {
            _currentAreaPoints.Clear();
            _areaHoverPoint = null;
        }

        if (mode != AnnotationToolMode.Highlight && _highlightMode) ToggleHighlightMode();
        if (mode != AnnotationToolMode.Redact && _redactMode) ToggleRedactMode();

        _annotMode = mode;
        if (mode != AnnotationToolMode.Select)
        {
            _selectedAnnotId = null;
        }

        _pageImage.Cursor = mode switch
        {
            AnnotationToolMode.AddText => Cursors.IBeam,
            AnnotationToolMode.Select => Cursors.Default,
            AnnotationToolMode.None => _handPanMode ? Cursors.Hand : Cursors.Default,
            _ => Cursors.Cross,
        };

        UpdateAnnotationToolbarVisuals();
        UpdateAnnotQuickBar();
        _pageImage.Invalidate();
    }

    private void EnsureAnnotQuickBar()
    {
        if (_annotQuickBar != null || _viewerHost == null) return;

        _annotQuickBar = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 36,
            FillColor = UiTheme.SurfaceAlt,
            BorderColor = BorderColor,
            BorderThickness = 1,
            Padding = new Padding(12, 4, 12, 4),
            Visible = false,
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
        };

        flow.Controls.Add(new Label
        {
            Text = "Màu nhanh:",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            Margin = new Padding(0, 5, 6, 0),
        });

        (Color Color, string Name)[] quickColors =
        {
            (Color.FromArgb(220, 38, 38), "Đỏ"),
            (Color.FromArgb(37, 99, 235), "Xanh dương"),
            (Color.FromArgb(17, 24, 39), "Đen"),
            (Color.FromArgb(22, 163, 74), "Xanh lá"),
            (Color.FromArgb(234, 179, 8), "Vàng"),
        };

        foreach (var (c, name) in quickColors)
        {
            var col = c;
            var btn = new Guna2Button
            {
                Width = 20,
                Height = 20,
                BorderRadius = 10,
                FillColor = col,
                BorderThickness = 2,
                BorderColor = Color.White,
                Margin = new Padding(2, 3, 2, 0),
                Cursor = Cursors.Hand,
            };
            btn.Click += (_, _) => ApplyQuickStrokeColor(col);
            _toolTip.SetToolTip(btn, $"Đổi nhanh màu mực / viền: {name}");
            _quickColorBtns.Add(btn);
            flow.Controls.Add(btn);
        }

        flow.Controls.Add(new Label
        {
            Text = "Nét:",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            Margin = new Padding(14, 5, 6, 0),
        });

        (string Label, float Width)[] widths = { ("Mỏng", 1.5f), ("Vừa", 2.5f), ("Dày", 4.5f) };
        foreach (var (lbl, wVal) in widths)
        {
            var capturedW = wVal;
            var wBtn = new Guna2Button
            {
                Text = lbl,
                Width = 46,
                Height = 24,
                BorderRadius = 6,
                FillColor = UiTheme.Surface,
                BorderThickness = 1,
                BorderColor = BorderColor,
                ForeColor = TextColor,
                Font = new Font("Segoe UI", 8f),
                Margin = new Padding(2, 1, 2, 0),
                Cursor = Cursors.Hand,
            };
            wBtn.Click += (_, _) => ApplyQuickStrokeWidth(capturedW);
            _toolTip.SetToolTip(wBtn, $"Độ dày nét {lbl.ToLowerInvariant()} ({wVal:0.0} px)");
            _quickWidthBtns.Add((wVal, wBtn));
            flow.Controls.Add(wBtn);
        }

        flow.Controls.Add(new Label
        {
            Text = "Mờ:",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            Margin = new Padding(12, 5, 6, 0),
        });

        (string Label, int Opacity)[] opacities = { ("100%", 255), ("70%", 178), ("40%", 102) };
        foreach (var (lbl, opVal) in opacities)
        {
            var capturedOp = opVal;
            var oBtn = new Guna2Button
            {
                Text = lbl,
                Width = 44,
                Height = 24,
                BorderRadius = 6,
                FillColor = UiTheme.Surface,
                BorderThickness = 1,
                BorderColor = BorderColor,
                ForeColor = TextColor,
                Font = new Font("Segoe UI", 8f),
                Margin = new Padding(2, 1, 2, 0),
                Cursor = Cursors.Hand,
            };
            oBtn.Click += (_, _) => ApplyQuickItemOpacity(capturedOp);
            _toolTip.SetToolTip(oBtn, $"Độ đậm / trong suốt chú thích: {lbl}");
            _quickOpacityBtns.Add((opVal, oBtn));
            flow.Controls.Add(oBtn);
        }

        flow.Controls.Add(new Label
        {
            Text = "  (Shift: vuông/tròn/thẳng)",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8f, FontStyle.Italic),
            Margin = new Padding(8, 6, 0, 0),
        });

        _annotQuickBar.Controls.Add(flow);
        _viewerHost.Controls.Add(_annotQuickBar);
    }

    private void UpdateAnnotQuickBar()
    {
        EnsureAnnotQuickBar();
        if (_annotQuickBar == null) return;

        bool show = _document != null && (_annotMode != AnnotationToolMode.None || _selectedAnnotId != null);
        _annotQuickBar.Visible = show;
        if (!show) return;

        _annotQuickBar.FillColor = UiTheme.SurfaceAlt;
        _annotQuickBar.BorderColor = BorderColor;

        var activeColor = _annotStrokeColor;
        float activeWidth = _annotStrokeWidth;
        int activeOpacity = _annotItemOpacity;
        if (_selectedAnnotId != null)
        {
            var sel = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (sel != null)
            {
                activeColor = sel.StrokeColor;
                activeWidth = sel.StrokeWidth;
                activeOpacity = sel.ItemOpacity;
            }
        }

        foreach (var btn in _quickColorBtns)
        {
            bool match = btn.FillColor.ToArgb() == activeColor.ToArgb();
            btn.BorderColor = match ? AccentColor : UiTheme.Surface;
        }

        foreach (var (wVal, btn) in _quickWidthBtns)
        {
            bool match = Math.Abs(wVal - activeWidth) < 0.3f;
            btn.FillColor = match ? ColorTranslator.FromHtml("#DBEAFE") : UiTheme.Surface;
            btn.BorderColor = match ? AccentColor : BorderColor;
            btn.ForeColor = match ? AccentColor : TextColor;
        }

        foreach (var (opVal, btn) in _quickOpacityBtns)
        {
            bool match = Math.Abs(opVal - activeOpacity) <= 10;
            btn.FillColor = match ? ColorTranslator.FromHtml("#DBEAFE") : UiTheme.Surface;
            btn.BorderColor = match ? AccentColor : BorderColor;
            btn.ForeColor = match ? AccentColor : TextColor;
        }
    }

    private void ApplyQuickItemOpacity(int opacity)
    {
        _annotItemOpacity = opacity;
        if (_selectedAnnotId != null)
        {
            var sel = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (sel != null)
            {
                sel.ItemOpacity = opacity;
                _pageImage.Invalidate();
            }
        }
        UpdateAnnotQuickBar();
    }

    private void ApplyQuickStrokeColor(Color color)
    {
        _annotStrokeColor = color;
        _annotFillColor = color;
        if (_selectedAnnotId != null)
        {
            var sel = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (sel != null && sel.Kind != AnnotationKind.StickyNote)
            {
                _annotCmd.Execute(new ChangeAnnotationColorCommand(sel.Id, sel.StrokeColor, color, sel.FillColor, color), _annotations);
                UpdateAnnotationToolbarVisuals();
                _pageImage.Invalidate();
            }
        }
        UpdateAnnotQuickBar();
    }

    private void ApplyQuickStrokeWidth(float width)
    {
        _annotStrokeWidth = width;
        if (_selectedAnnotId != null)
        {
            var sel = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (sel != null)
            {
                sel.StrokeWidth = width;
                _pageImage.Invalidate();
            }
        }
        UpdateAnnotQuickBar();
    }

    private void UpdateAnnotationToolbarVisuals()
    {
        foreach (var kvp in _annotToolButtons)
        {
            bool active = kvp.Key == _annotMode;
            var btn = kvp.Value;
            btn.FillColor = active ? ColorTranslator.FromHtml("#DBEAFE") : RibbonBgColor;
            btn.BorderColor = active ? AccentColor : RibbonBgColor;
            btn.ForeColor = active ? AccentColor : RowLabelColor;
        }

        bool isShapeActive = _annotMode is AnnotationToolMode.ShapeRect
            or AnnotationToolMode.ShapeEllipse
            or AnnotationToolMode.ShapeLine
            or AnnotationToolMode.ShapeArrow
            or AnnotationToolMode.Underline
            or AnnotationToolMode.Strikethrough;

        if (_annotUndoBtn != null) _annotUndoBtn.Enabled = _annotCmd.CanUndo;
        if (_annotRedoBtn != null) _annotRedoBtn.Enabled = _annotCmd.CanRedo;
        if (_annotSaveBtn != null) _annotSaveBtn.Enabled = _document != null && (_annotations.Count > 0 || _pendingHighlights.Values.Sum(l => l.Count) > 0 || _pendingRedactions.Values.Sum(l => l.Count) > 0);
        if (_annotFlattenBtn != null) _annotFlattenBtn.Enabled = _document != null;
        _ = isShapeActive;
    }

    private void ShowSignAndStampMenu(Control anchor)
    {
        var now = DateTime.Now;
        var menu = new ContextMenuStrip { ShowItemToolTips = true };
        menu.Items.Add("Khung ký tay & Mẫu chữ ký...", null, (_, _) => OpenSignaturePadDialog()).ToolTipText = "Vẽ chữ ký mượt và lưu mẫu dùng lại nhiều lần";
        menu.Items.Add("Chèn ảnh dấu / chữ ký (tách nền trắng)...", null, (_, _) => OpenImageStampPicker()).ToolTipText = "Chọn ảnh PNG/JPG, tự tách nền trắng thành trong suốt";
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Đặt dấu ✓ (Checkmark)", null, (_, _) => SetAnnotationMode(AnnotationToolMode.PlaceCheckMark)).ToolTipText = "Click lên ô vuông/bảng để tick dấu ✓ màu xanh";
        menu.Items.Add("Đặt dấu ✗ (Cross)", null, (_, _) => SetAnnotationMode(AnnotationToolMode.PlaceCrossMark)).ToolTipText = "Click lên trang để đặt dấu ✗ màu đỏ";
        menu.Items.Add(new ToolStripSeparator());

        void AddQuickDate(string text)
        {
            var mi = menu.Items.Add($"Chèn nhanh: {text}", null, (_, _) =>
            {
                SetAnnotationMode(AnnotationToolMode.None);
                _pendingQuickStampText = text;
                _pageImage.Cursor = Cursors.Cross;
                _statusReadProgressLabel.Text = $"Click lên trang PDF để chèn: \"{text}\"";
            });
            mi.ToolTipText = "Click lên vị trí bất kỳ trên trang để chèn ngay ngày/dấu này";
        }
        AddQuickDate(now.ToString("dd/MM/yyyy"));
        AddQuickDate($"Ngày {now:dd} tháng {now:MM} năm {now:yyyy}");
        AddQuickDate($"ĐÃ KÝ • {now:dd/MM/yyyy}");
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Thư viện con dấu văn phòng tuỳ chỉnh...", null, (_, _) => OpenCustomStampLibraryDialog()).ToolTipText = "Tạo và lưu mẫu con dấu đóng khung của riêng bạn";
        menu.Items.Add("Mẫu chữ hay dùng (Snippets)...", null, (_, _) => OpenTextSnippetsDialog()).ToolTipText = "Lưu sẵn Họ tên, MST, STK… để chèn 1-click";
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void ShowNotesAndMeasureMenu(Control anchor)
    {
        var menu = new ContextMenuStrip { ShowItemToolTips = true };
        menu.Items.Add("Gắn ghi chú dán (Sticky Note)", null, (_, _) => SetAnnotationMode(AnnotationToolMode.StickyNote)).ToolTipText = "Click lên trang để gắn ghi chú góp ý (xuất ra PDF dạng Popup)";
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add($"Đánh số thứ tự ({(_counterUseLetters ? "A, B, C" : "1, 2, 3")} — tiếp: {_counterNextValue})", null, (_, _) => SetAnnotationMode(AnnotationToolMode.CounterStamp)).ToolTipText = "Click đâu đánh số tăng dần đó trên trang";
        menu.Items.Add("Đặt lại bộ đếm về 1", null, (_, _) => _counterNextValue = 1).ToolTipText = "Reset số thứ tự về 1 (hoặc A)";
        menu.Items.Add(_counterUseLetters ? "Đổi sang số (1, 2, 3...)" : "Đổi sang chữ cái (A, B, C...)", null, (_, _) =>
        {
            _counterUseLetters = !_counterUseLetters;
            _counterNextValue = 1;
        }).ToolTipText = "Chuyển đổi giữa đánh số 1, 2, 3 và A, B, C";
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add($"Thước đo khoảng cách (Tỉ lệ 1:{_measureScaleDenominator:0})", null, (_, _) => SetAnnotationMode(AnnotationToolMode.MeasureDistance)).ToolTipText = "Kéo đoạn thẳng để đo mm/cm/m (giữ Shift để bắt góc 45°)";
        menu.Items.Add($"Đo diện tích đa giác (Tỉ lệ 1:{_measureScaleDenominator:0})", null, (_, _) => SetAnnotationMode(AnnotationToolMode.MeasureArea)).ToolTipText = "Click từng đỉnh đa giác; click đúp, chuột phải hoặc Enter để chốt diện tích";

        var scaleMenu = new ToolStripMenuItem("Chọn tỉ lệ bản vẽ") { ToolTipText = "Áp dụng tỉ lệ bản vẽ kỹ thuật khi đo khoảng cách & diện tích" };
        foreach (double scale in new[] { 1.0, 20.0, 50.0, 100.0, 200.0, 500.0 })
        {
            var s = scale;
            var si = new ToolStripMenuItem($"1:{s:0}") { Checked = Math.Abs(_measureScaleDenominator - s) < 0.01 };
            si.Click += (_, _) => _measureScaleDenominator = s;
            scaleMenu.DropDownItems.Add(si);
        }
        menu.Items.Add(scaleMenu);
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void ShowAnnotUtilitiesMenu(Control anchor)
    {
        var menu = new ContextMenuStrip { ShowItemToolTips = true };
        menu.Items.Add("Tìm & Che mờ / Highlight hàng loạt...", null, (_, _) => OpenSearchAndBatchMarkDialog()).ToolTipText = "Quét từ khoá trên toàn bộ các trang để che mờ hoặc highlight đồng loạt";
        menu.Items.Add("Điền biểu mẫu PDF có sẵn (AcroForm)...", null, (_, _) => OpenAcroFormFillerDialog()).ToolTipText = "Nhận diện và điền các trường TextBox/CheckBox/ComboBox có sẵn trong PDF";
        menu.Items.Add("Chụp vùng ảnh nét cao (300 DPI -> Clipboard)", null, (_, _) => SetAnnotationMode(AnnotationToolMode.Snapshot)).ToolTipText = "Kéo chọn vùng bất kỳ để copy vào Clipboard hoặc lưu PNG";
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Xuất lớp chú thích (.pdfann.json)...", null, (_, _) => ExportAnnotationsJson()).ToolTipText = "Lưu riêng lớp chú thích để sửa tiếp hoặc gửi review";
        menu.Items.Add("Nhập lớp chú thích (.pdfann.json)...", null, (_, _) => ImportAnnotationsJson()).ToolTipText = "Nạp lại lớp chú thích từ tệp .pdfann.json";
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void ShowQuickDateMenu(Control anchor)
    {
        var now = DateTime.Now;
        var menu = new ContextMenuStrip();
        void AddPreset(string text)
        {
            menu.Items.Add(text, null, (_, _) =>
            {
                SetAnnotationMode(AnnotationToolMode.None);
                _pendingQuickStampText = text;
                _pageImage.Cursor = Cursors.Cross;
                _statusReadProgressLabel.Text = $"Click lên trang PDF để chèn: \"{text}\"";
            });
        }
        AddPreset(now.ToString("dd/MM/yyyy"));
        AddPreset($"Ngày {now:dd} tháng {now:MM} năm {now:yyyy}");
        AddPreset($"ĐÃ KÝ • {now:dd/MM/yyyy}");
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void ShowShapesMenu(Control anchor)
    {
        var menu = new ContextMenuStrip { ShowItemToolTips = true };
        menu.Items.Add("Khung chữ nhật", null, (_, _) => SetAnnotationMode(AnnotationToolMode.ShapeRect)).ToolTipText = "Kéo để vẽ khung chữ nhật (giữ Shift để vẽ hình vuông)";
        menu.Items.Add("Hình tròn / Elip", null, (_, _) => SetAnnotationMode(AnnotationToolMode.ShapeEllipse)).ToolTipText = "Kéo để vẽ elip (giữ Shift để vẽ hình tròn chuẩn)";
        menu.Items.Add("Mũi tên chỉ dẫn", null, (_, _) => SetAnnotationMode(AnnotationToolMode.ShapeArrow)).ToolTipText = "Kéo để vẽ mũi tên (giữ Shift để bắt góc 45°/90°)";
        menu.Items.Add("Đường thẳng", null, (_, _) => SetAnnotationMode(AnnotationToolMode.ShapeLine)).ToolTipText = "Kéo để vẽ đường thẳng (giữ Shift để bắt góc 45°/90°)";
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Highlight chữ (bắt dòng)", null, (_, _) => SetAnnotationMode(AnnotationToolMode.Highlight)).ToolTipText = "Kéo qua vùng chữ để bôi vàng khớp từng dòng";
        menu.Items.Add("Gạch chân (Underline, bắt dòng)", null, (_, _) => SetAnnotationMode(AnnotationToolMode.Underline)).ToolTipText = "Kéo qua vùng chữ để gạch chân khớp từng dòng";
        menu.Items.Add("Gạch ngang (Strikethrough, bắt dòng)", null, (_, _) => SetAnnotationMode(AnnotationToolMode.Strikethrough)).ToolTipText = "Kéo qua vùng chữ để gạch ngang khớp từng dòng";
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void UndoAnnotation()
    {
        CommitInlineTextEditor();
        if (_annotCmd.Undo(_annotations))
        {
            _selectedAnnotId = null;
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();
            _pageImage.Invalidate();
        }
    }

    private void RedoAnnotation()
    {
        CommitInlineTextEditor();
        if (_annotCmd.Redo(_annotations))
        {
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();
            _pageImage.Invalidate();
        }
    }

    private void DeleteSelectedAnnotation()
    {
        if (_selectedAnnotId == null) return;
        var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
        if (item == null) return;
        if (item.IsLocked)
        {
            _statusReadProgressLabel.Text = "Chú thích đang bị khoá — chuột phải để mở khoá.";
            return;
        }
        _annotCmd.Execute(new RemoveAnnotationCommand(item, "Xoá chú thích"), _annotations);
        _selectedAnnotId = null;
        UpdateAnnotationToolbarVisuals();
        RebuildStickyNotesSidebar();
        _pageImage.Invalidate();
    }

    // ---------------------------------------------------------------
    // Mouse & Paint Routing for Annotations
    // ---------------------------------------------------------------
    private bool TryAnnotateMouseDown(MouseEventArgs e)
    {
        if (_document == null || _pageImage.Width <= 0 || _pageImage.Height <= 0) return false;

        var normPt = new PointF(
            Math.Clamp(e.X / (float)_pageImage.Width, 0f, 1f),
            Math.Clamp(e.Y / (float)_pageImage.Height, 0f, 1f));

        if (e.Button == MouseButtons.Right && _annotMode == AnnotationToolMode.MeasureArea && _currentAreaPoints.Count >= 3)
        {
            CommitAreaPolygon();
            return true;
        }

        if (e.Button == MouseButtons.Right && (_annotMode == AnnotationToolMode.Select || _annotMode == AnnotationToolMode.None))
        {
            var rightHit = HitTestAnnotation(normPt);
            if (rightHit != null)
            {
                _selectedAnnotId = rightHit.Id;
                _pageImage.Invalidate();
                ShowAnnotationContextMenu(rightHit, e.Location);
                return true;
            }
            return false;
        }

        if (e.Button != MouseButtons.Left) return false;

        // If clicking outside inline textbox, commit it
        if (_inlineTextBox != null)
        {
            CommitInlineTextEditor();
        }

        if (!string.IsNullOrEmpty(_pendingQuickStampText))
        {
            string stamp = _pendingQuickStampText;
            _pendingQuickStampText = null;
            _pageImage.Cursor = _handPanMode ? Cursors.Hand : Cursors.Default;
            var item = new PdfAnnotationItem
            {
                PageNumber = _selectedPage,
                Kind = AnnotationKind.Text,
                Bounds = new RectangleF(normPt.X, normPt.Y, 0.22f, 0.04f),
                Text = stamp,
                FontName = _annotFontName,
                FontSize = _annotFontSize,
                Bold = true,
                Italic = false,
                StrokeColor = _annotStrokeColor,
            };
            _annotCmd.Execute(new AddAnnotationCommand(item, "Chèn ngày / dấu nhanh"), _annotations);
            _selectedAnnotId = item.Id;
            UpdateAnnotationToolbarVisuals();
            _pageImage.Invalidate();
            return true;
        }

        // Clicking an existing sticky note in None/Select/StickyNote mode
        if (_annotMode is AnnotationToolMode.None or AnnotationToolMode.Select or AnnotationToolMode.StickyNote)
        {
            var hitNote = HitTestAnnotation(normPt, AnnotationKind.StickyNote);
            if (hitNote != null)
            {
                _selectedAnnotId = hitNote.Id;
                if (_annotMode == AnnotationToolMode.Select)
                {
                    _isMovingAnnot = true;
                    _moveStartNorm = normPt;
                    _moveOrigBounds = hitNote.Bounds;
                    _moveOrigPoints = new List<PointF>(hitNote.Points);
                }
                else
                {
                    OpenStickyNoteEditor(hitNote);
                }
                _pageImage.Invalidate();
                return true;
            }
        }

        if (_annotMode == AnnotationToolMode.None) return false;

        if (_annotMode == AnnotationToolMode.Select)
        {
            if (_selectedAnnotId != null)
            {
                var rotSelItem = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
                if (rotSelItem != null && !rotSelItem.IsLocked && HitTestRotateHandle(e.Location))
                {
                    _isRotatingAnnot = true;
                    _rotateOrigDeg = rotSelItem.RotationDeg;
                    return true;
                }

                var corner = HitTestResizeHandle(e.Location);
                if (corner != ResizeCorner.None)
                {
                    var selItem = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
                    if (selItem != null && !selItem.IsLocked)
                    {
                        _activeResizeCorner = corner;
                        _moveStartNorm = normPt;
                        _moveOrigBounds = selItem.Bounds;
                        _moveOrigPoints = new List<PointF>(selItem.Points);
                        return true;
                    }
                }
            }

            var hit = HitTestAnnotation(normPt);
            _selectedAnnotId = hit?.Id;
            if (hit != null && !hit.IsLocked)
            {
                _isMovingAnnot = true;
                _moveStartNorm = normPt;
                _moveOrigBounds = hit.Bounds;
                _moveOrigPoints = new List<PointF>(hit.Points);
            }
            UpdateAnnotQuickBar();
            _pageImage.Invalidate();
            return true;
        }

        if (_annotMode == AnnotationToolMode.AddText)
        {
            StartInlineTextEditor(e.Location, normPt, existingItem: null);
            return true;
        }

        if (_annotMode == AnnotationToolMode.StickyNote)
        {
            CreateStickyNoteAt(normPt);
            return true;
        }

        if (_annotMode == AnnotationToolMode.CounterStamp)
        {
            PlaceCounterBadgeAt(normPt);
            return true;
        }

        if (_annotMode is AnnotationToolMode.PlaceCheckMark or AnnotationToolMode.PlaceCrossMark)
        {
            var kind = _annotMode == AnnotationToolMode.PlaceCrossMark ? AnnotationKind.CrossMark : AnnotationKind.CheckMark;
            var item = new PdfAnnotationItem
            {
                PageNumber = _selectedPage,
                Kind = kind,
                Bounds = new RectangleF(Math.Clamp(normPt.X - 0.013f, 0f, 0.97f), Math.Clamp(normPt.Y - 0.013f, 0f, 0.97f), 0.026f, 0.026f),
                StrokeColor = kind == AnnotationKind.CheckMark ? Color.FromArgb(22, 163, 74) : Color.FromArgb(220, 38, 38),
                StrokeWidth = 2.6f,
            };
            _annotCmd.Execute(new AddAnnotationCommand(item, kind == AnnotationKind.CheckMark ? "Đặt dấu ✓" : "Đặt dấu ✗"), _annotations);
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();
            _pageImage.Invalidate();
            return true;
        }

        if (_annotMode == AnnotationToolMode.Eraser)
        {
            _isErasingAnnot = true;
            TryEraseAnnotationAt(normPt);
            return true;
        }

        if (_annotMode == AnnotationToolMode.PlaceCustomStamp && _pendingCustomStamp != null)
        {
            string stampText = _pendingCustomStamp.IncludeDate
                ? $"{_pendingCustomStamp.Text}\n{DateTime.Now:dd/MM/yyyy}"
                : _pendingCustomStamp.Text;
            var item = new PdfAnnotationItem
            {
                PageNumber = _selectedPage,
                Kind = AnnotationKind.CustomStamp,
                Bounds = new RectangleF(Math.Clamp(normPt.X - 0.11f, 0f, 0.78f), Math.Clamp(normPt.Y - 0.035f, 0f, 0.93f), 0.22f, 0.07f),
                Text = stampText,
                StrokeColor = Color.FromArgb(_pendingCustomStamp.ColorArgb),
                StrokeWidth = 2.2f,
            };
            _annotCmd.Execute(new AddAnnotationCommand(item, "Đóng dấu tuỳ chỉnh"), _annotations);
            _selectedAnnotId = item.Id;
            SetAnnotationMode(AnnotationToolMode.Select);
            RebuildStickyNotesSidebar();
            return true;
        }

        if (_annotMode == AnnotationToolMode.MeasureArea)
        {
            _currentAreaPoints.Add(normPt);
            _statusReadProgressLabel.Text = $"Đo diện tích: {_currentAreaPoints.Count} đỉnh (Click đúp, chuột phải hoặc Enter để chốt).";
            _pageImage.Invalidate();
            return true;
        }

        if (_annotMode == AnnotationToolMode.Highlight)
        {
            _isDrawingAnnot = true;
            _annotDragStart = e.Location;
            _annotDragCurrent = e.Location;
            _annotDragRect = Rectangle.Empty;
            return true;
        }

        if (_annotMode == AnnotationToolMode.FreehandPen)
        {
            _isDrawingAnnot = true;
            _currentInkPoints.Clear();
            _currentInkPoints.Add(normPt);
            return true;
        }

        if (_annotMode == AnnotationToolMode.PlaceSignature
            || _annotMode == AnnotationToolMode.PlaceImageStamp
            || _annotMode == AnnotationToolMode.ShapeRect
            || _annotMode == AnnotationToolMode.ShapeEllipse
            || _annotMode == AnnotationToolMode.ShapeLine
            || _annotMode == AnnotationToolMode.ShapeArrow
            || _annotMode == AnnotationToolMode.Underline
            || _annotMode == AnnotationToolMode.Strikethrough
            || _annotMode == AnnotationToolMode.MeasureDistance
            || _annotMode == AnnotationToolMode.Snapshot)
        {
            _isDrawingAnnot = true;
            _annotDragStart = e.Location;
            _annotDragCurrent = e.Location;
            _annotDragRect = Rectangle.Empty;
            return true;
        }

        return false;
    }

    private bool TryAnnotateMouseDoubleClick(MouseEventArgs e)
    {
        if (_document == null || _pageImage.Width <= 0 || _pageImage.Height <= 0) return false;
        if (e.Button != MouseButtons.Left) return false;

        if (_annotMode == AnnotationToolMode.MeasureArea && _currentAreaPoints.Count >= 3)
        {
            CommitAreaPolygon();
            return true;
        }

        if (_annotMode is not (AnnotationToolMode.Select or AnnotationToolMode.None or AnnotationToolMode.AddText)) return false;

        var normPt = new PointF(
            Math.Clamp(e.X / (float)_pageImage.Width, 0f, 1f),
            Math.Clamp(e.Y / (float)_pageImage.Height, 0f, 1f));

        var hit = HitTestAnnotation(normPt);
        if (hit == null) return false;

        if (hit.Kind == AnnotationKind.Text)
        {
            _selectedAnnotId = hit.Id;
            var loc = new Point((int)(hit.Bounds.X * _pageImage.Width), (int)(hit.Bounds.Y * _pageImage.Height));
            StartInlineTextEditor(loc, hit.Bounds.Location, hit);
            return true;
        }
        if (hit.Kind == AnnotationKind.StickyNote)
        {
            _selectedAnnotId = hit.Id;
            OpenStickyNoteEditor(hit);
            return true;
        }
        return false;
    }

    private void ShowAnnotationContextMenu(PdfAnnotationItem item, Point location)
    {
        var menu = new ContextMenuStrip();
        if (item.Kind == AnnotationKind.Text)
        {
            menu.Items.Add("Sửa nội dung chữ...", null, (_, _) =>
            {
                var loc = new Point((int)(item.Bounds.X * _pageImage.Width), (int)(item.Bounds.Y * _pageImage.Height));
                StartInlineTextEditor(loc, item.Bounds.Location, item);
            });
        }
        else if (item.Kind == AnnotationKind.StickyNote)
        {
            menu.Items.Add("Sửa nội dung ghi chú...", null, (_, _) => OpenStickyNoteEditor(item));
        }

        menu.Items.Add("Sao chép (Ctrl+C)", null, (_, _) =>
        {
            _selectedAnnotId = item.Id;
            CopySelectedAnnotation();
        });

        menu.Items.Add("Nhân đôi (Duplicate)", null, (_, _) =>
        {
            var copy = new PdfAnnotationItem
            {
                PageNumber = item.PageNumber,
                Kind = item.Kind,
                Bounds = item.Bounds,
                Points = new List<PointF>(item.Points),
                Strokes = item.Strokes.Select(s => new List<PointF>(s)).ToList(),
                Text = item.Text,
                FontName = item.FontName,
                FontSize = item.FontSize,
                Bold = item.Bold,
                Italic = item.Italic,
                StrokeColor = item.StrokeColor,
                FillColor = item.FillColor,
                FillOpacity = item.FillOpacity,
                StrokeWidth = item.StrokeWidth,
            };
            copy.Offset(0.02f, 0.02f);
            _annotCmd.Execute(new AddAnnotationCommand(copy, "Nhân đôi chú thích"), _annotations);
            _selectedAnnotId = copy.Id;
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();
            _pageImage.Invalidate();
        });

        if (item.Kind != AnnotationKind.StickyNote)
        {
            menu.Items.Add("Đổi màu mực / viền...", null, (_, _) =>
            {
                using var cd = new ColorDialog { Color = item.StrokeColor, FullOpen = true };
                if (cd.ShowDialog(this) == DialogResult.OK)
                {
                    _annotCmd.Execute(new ChangeAnnotationColorCommand(item.Id, item.StrokeColor, cd.Color, item.FillColor, cd.Color), _annotations);
                    UpdateAnnotationToolbarVisuals();
                    _pageImage.Invalidate();
                }
            });
        }

        var alignMenu = new ToolStripMenuItem("Gióng hàng trên trang");
        alignMenu.DropDownItems.Add("Căn giữa trang (Ngang)", null, (_, _) => AlignAnnotation(item, 1));
        alignMenu.DropDownItems.Add("Căn lề trái", null, (_, _) => AlignAnnotation(item, 0));
        alignMenu.DropDownItems.Add("Căn lề phải", null, (_, _) => AlignAnnotation(item, 2));
        menu.Items.Add(alignMenu);

        var lockMenu = new ToolStripMenuItem(item.IsLocked ? "Mở khoá vị trí" : "Khoá vị trí (chống kéo/xoá nhầm)")
        {
            Checked = item.IsLocked,
        };
        lockMenu.Click += (_, _) =>
        {
            item.IsLocked = !item.IsLocked;
            _pageImage.Invalidate();
        };
        menu.Items.Add(lockMenu);

        var orderMenu = new ToolStripMenuItem("Thứ tự lớp");
        orderMenu.DropDownItems.Add("Đưa lên trên cùng", null, (_, _) =>
        {
            _annotations.Remove(item);
            _annotations.Add(item);
            _pageImage.Invalidate();
        });
        orderMenu.DropDownItems.Add("Đưa xuống dưới cùng", null, (_, _) =>
        {
            _annotations.Remove(item);
            _annotations.Insert(0, item);
            _pageImage.Invalidate();
        });
        menu.Items.Add(orderMenu);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Xoá chú thích (Del)", null, (_, _) =>
        {
            _selectedAnnotId = item.Id;
            DeleteSelectedAnnotation();
        });

        menu.Show(_pageImage, location);
    }

    private bool TryAnnotateMouseMove(MouseEventArgs e)
    {
        if (_pageImage.Width <= 0 || _pageImage.Height <= 0) return false;

        if (_annotMode == AnnotationToolMode.MeasureArea && _currentAreaPoints.Count > 0)
        {
            _areaHoverPoint = new PointF(Math.Clamp(e.X / (float)_pageImage.Width, 0f, 1f), Math.Clamp(e.Y / (float)_pageImage.Height, 0f, 1f));
            _pageImage.Invalidate();
            return false;
        }

        if (_isErasingAnnot && _annotMode == AnnotationToolMode.Eraser)
        {
            var pt = new PointF(Math.Clamp(e.X / (float)_pageImage.Width, 0f, 1f), Math.Clamp(e.Y / (float)_pageImage.Height, 0f, 1f));
            TryEraseAnnotationAt(pt);
            return true;
        }

        if (_isRotatingAnnot && _selectedAnnotId != null)
        {
            _isRotatingAnnot = false;
            var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (item != null && Math.Abs(item.RotationDeg - _rotateOrigDeg) > 0.2f)
            {
                _annotCmd.Execute(new RotateAnnotationCommand(item.Id, _rotateOrigDeg, item.RotationDeg), _annotations);
                UpdateAnnotationToolbarVisuals();
            }
            _pageImage.Invalidate();
            return true;
        }

        if (_activeResizeCorner != ResizeCorner.None && _selectedAnnotId != null)
        {
            var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (item != null)
            {
                var curNorm = new PointF(
                    Math.Clamp(e.X / (float)_pageImage.Width, 0f, 1f),
                    Math.Clamp(e.Y / (float)_pageImage.Height, 0f, 1f));
                const float minW = 0.02f;
                const float minH = 0.015f;
                float left = _moveOrigBounds.Left;
                float top = _moveOrigBounds.Top;
                float right = _moveOrigBounds.Right;
                float bottom = _moveOrigBounds.Bottom;

                switch (_activeResizeCorner)
                {
                    case ResizeCorner.TopLeft:
                        left = Math.Min(curNorm.X, right - minW);
                        top = Math.Min(curNorm.Y, bottom - minH);
                        break;
                    case ResizeCorner.TopRight:
                        right = Math.Max(curNorm.X, left + minW);
                        top = Math.Min(curNorm.Y, bottom - minH);
                        break;
                    case ResizeCorner.BottomLeft:
                        left = Math.Min(curNorm.X, right - minW);
                        bottom = Math.Max(curNorm.Y, top + minH);
                        break;
                    case ResizeCorner.BottomRight:
                        right = Math.Max(curNorm.X, left + minW);
                        bottom = Math.Max(curNorm.Y, top + minH);
                        break;
                }

                item.ScaleToBounds(_moveOrigBounds, new RectangleF(left, top, right - left, bottom - top));
                _pageImage.Invalidate();
            }
            return true;
        }

        if (_isRotatingAnnot && _selectedAnnotId != null)
        {
            var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (item != null)
            {
                float cx = (item.Bounds.X + item.Bounds.Width / 2f) * _pageImage.Width;
                float cy = (item.Bounds.Y + item.Bounds.Height / 2f) * _pageImage.Height;
                float deg = (float)(Math.Atan2(e.Y - cy, e.X - cx) * 180.0 / Math.PI) + 90f;
                if ((Control.ModifierKeys & Keys.Shift) != 0)
                    deg = (float)(Math.Round(deg / 15.0) * 15.0);
                while (deg > 180f) deg -= 360f;
                while (deg < -180f) deg += 360f;
                item.RotationDeg = deg;
                _statusReadProgressLabel.Text = $"Góc xoay: {deg:0}°";
                _pageImage.Invalidate();
            }
            return true;
        }

        if (_isMovingAnnot && _selectedAnnotId != null)
        {
            var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (item != null)
            {
                var curNorm = new PointF(
                    Math.Clamp(e.X / (float)_pageImage.Width, 0f, 1f),
                    Math.Clamp(e.Y / (float)_pageImage.Height, 0f, 1f));
                float dx = curNorm.X - _moveStartNorm.X;
                float dy = curNorm.Y - _moveStartNorm.Y;
                item.Bounds = _moveOrigBounds;
                item.Points = new List<PointF>(_moveOrigPoints);
                item.Offset(dx, dy);
                _pageImage.Invalidate();
            }
            return true;
        }

        if (_isDrawingAnnot)
        {
            if (_annotMode == AnnotationToolMode.FreehandPen)
            {
                var pt = new PointF(
                    Math.Clamp(e.X / (float)_pageImage.Width, 0f, 1f),
                    Math.Clamp(e.Y / (float)_pageImage.Height, 0f, 1f));
                if (_currentInkPoints.Count == 0 ||
                    Math.Sqrt(Math.Pow((pt.X - _currentInkPoints[^1].X) * _pageImage.Width, 2) + Math.Pow((pt.Y - _currentInkPoints[^1].Y) * _pageImage.Height, 2)) >= 3.0)
                {
                    _currentInkPoints.Add(pt);
                    _pageImage.Invalidate();
                }
                return true;
            }

            var curX = Math.Clamp(e.X, 0, _pageImage.Width);
            var curY = Math.Clamp(e.Y, 0, _pageImage.Height);
            bool shiftHeld = (Control.ModifierKeys & Keys.Shift) != 0;

            if (shiftHeld && _annotMode is AnnotationToolMode.ShapeLine or AnnotationToolMode.ShapeArrow or AnnotationToolMode.MeasureDistance)
            {
                double dx = curX - _annotDragStart.X;
                double dy = curY - _annotDragStart.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                double snappedAngle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4.0)) * (Math.PI / 4.0);
                curX = Math.Clamp((int)Math.Round(_annotDragStart.X + len * Math.Cos(snappedAngle)), 0, _pageImage.Width);
                curY = Math.Clamp((int)Math.Round(_annotDragStart.Y + len * Math.Sin(snappedAngle)), 0, _pageImage.Height);
            }

            _annotDragCurrent = new Point(curX, curY);

            if (shiftHeld && _annotMode is AnnotationToolMode.ShapeRect or AnnotationToolMode.ShapeEllipse)
            {
                int side = Math.Max(Math.Abs(curX - _annotDragStart.X), Math.Abs(curY - _annotDragStart.Y));
                int sx = curX >= _annotDragStart.X ? _annotDragStart.X : _annotDragStart.X - side;
                int sy = curY >= _annotDragStart.Y ? _annotDragStart.Y : _annotDragStart.Y - side;
                int x = Math.Clamp(sx, 0, _pageImage.Width);
                int y = Math.Clamp(sy, 0, _pageImage.Height);
                int wSide = Math.Min(side, Math.Min(_pageImage.Width - x, _pageImage.Height - y));
                _annotDragRect = new Rectangle(x, y, Math.Max(0, wSide), Math.Max(0, wSide));
            }
            else
            {
                int x = Math.Clamp(Math.Min(_annotDragStart.X, curX), 0, _pageImage.Width);
                int y = Math.Clamp(Math.Min(_annotDragStart.Y, curY), 0, _pageImage.Height);
                int r = Math.Clamp(Math.Max(_annotDragStart.X, curX), 0, _pageImage.Width);
                int b = Math.Clamp(Math.Max(_annotDragStart.Y, curY), 0, _pageImage.Height);
                _annotDragRect = new Rectangle(x, y, r - x, b - y);
            }
            _pageImage.Invalidate();
            return true;
        }

        if (_annotMode == AnnotationToolMode.Select && _selectedAnnotId != null)
        {
            if (HitTestRotateHandle(e.Location))
            {
                _pageImage.Cursor = Cursors.Hand;
                return false;
            }
            var corner = HitTestResizeHandle(e.Location);
            if (corner is ResizeCorner.TopLeft or ResizeCorner.BottomRight)
            {
                _pageImage.Cursor = Cursors.SizeNWSE;
                return false;
            }
            if (corner is ResizeCorner.TopRight or ResizeCorner.BottomLeft)
            {
                _pageImage.Cursor = Cursors.SizeNESW;
                return false;
            }
        }

        // Hover tooltip for sticky notes
        var hoverNorm = new PointF(e.X / (float)_pageImage.Width, e.Y / (float)_pageImage.Height);
        var hoverNote = HitTestAnnotation(hoverNorm, AnnotationKind.StickyNote);
        if (hoverNote != null)
        {
            if (_hoveredStickyNoteId != hoverNote.Id)
            {
                _hoveredStickyNoteId = hoverNote.Id;
                _toolTip.SetToolTip(_pageImage, string.IsNullOrWhiteSpace(hoverNote.Text) ? "(Ghi chú trống — click để sửa)" : hoverNote.Text);
            }
            _pageImage.Cursor = Cursors.Hand;
        }
        else if (_hoveredStickyNoteId != null)
        {
            _hoveredStickyNoteId = null;
            _toolTip.SetToolTip(_pageImage, "");
            _pageImage.Cursor = _annotMode switch
            {
                AnnotationToolMode.AddText => Cursors.IBeam,
                AnnotationToolMode.Select => Cursors.Default,
                AnnotationToolMode.None => _handPanMode ? Cursors.Hand : Cursors.Default,
                _ => Cursors.Cross,
            };
        }

        return false;
    }

    private bool TryAnnotateMouseUp(MouseEventArgs e)
    {
        if (_isErasingAnnot)
        {
            _isErasingAnnot = false;
            return true;
        }

        if (_isRotatingAnnot && _selectedAnnotId != null)
        {
            _isRotatingAnnot = false;
            var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (item != null && Math.Abs(item.RotationDeg - _rotateOrigDeg) > 0.2f)
            {
                _annotCmd.Execute(new RotateAnnotationCommand(item.Id, _rotateOrigDeg, item.RotationDeg), _annotations);
                UpdateAnnotationToolbarVisuals();
            }
            _pageImage.Invalidate();
            return true;
        }

        if (_activeResizeCorner != ResizeCorner.None && _selectedAnnotId != null)
        {
            _activeResizeCorner = ResizeCorner.None;
            var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (item != null && (item.Bounds != _moveOrigBounds || !item.Points.SequenceEqual(_moveOrigPoints)))
            {
                _annotCmd.Execute(new MoveAnnotationCommand(item.Id, _moveOrigBounds, item.Bounds, _moveOrigPoints, item.Points), _annotations);
                UpdateAnnotationToolbarVisuals();
            }
            _pageImage.Invalidate();
            return true;
        }

        if (_isRotatingAnnot && _selectedAnnotId != null)
        {
            var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (item != null)
            {
                float cx = (item.Bounds.X + item.Bounds.Width / 2f) * _pageImage.Width;
                float cy = (item.Bounds.Y + item.Bounds.Height / 2f) * _pageImage.Height;
                float deg = (float)(Math.Atan2(e.Y - cy, e.X - cx) * 180.0 / Math.PI) + 90f;
                if ((Control.ModifierKeys & Keys.Shift) != 0)
                    deg = (float)(Math.Round(deg / 15.0) * 15.0);
                while (deg > 180f) deg -= 360f;
                while (deg < -180f) deg += 360f;
                item.RotationDeg = deg;
                _statusReadProgressLabel.Text = $"Góc xoay: {deg:0}°";
                _pageImage.Invalidate();
            }
            return true;
        }

        if (_isMovingAnnot && _selectedAnnotId != null)
        {
            _isMovingAnnot = false;
            var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
            if (item != null && (item.Bounds != _moveOrigBounds || !item.Points.SequenceEqual(_moveOrigPoints)))
            {
                _annotCmd.Execute(new MoveAnnotationCommand(item.Id, _moveOrigBounds, item.Bounds, _moveOrigPoints, item.Points), _annotations);
                UpdateAnnotationToolbarVisuals();
                RebuildStickyNotesSidebar();
            }
            _pageImage.Invalidate();
            return true;
        }

        if (!_isDrawingAnnot) return false;
        _isDrawingAnnot = false;

        if (_pageImage.Width <= 0 || _pageImage.Height <= 0) return true;

        if (_annotMode == AnnotationToolMode.FreehandPen)
        {
            if (_currentInkPoints.Count >= 2)
            {
                float minX = _currentInkPoints.Min(p => p.X);
                float minY = _currentInkPoints.Min(p => p.Y);
                float maxX = _currentInkPoints.Max(p => p.X);
                float maxY = _currentInkPoints.Max(p => p.Y);
                var item = new PdfAnnotationItem
                {
                    PageNumber = _selectedPage,
                    Kind = AnnotationKind.Ink,
                    Bounds = new RectangleF(minX, minY, Math.Max(0.01f, maxX - minX), Math.Max(0.01f, maxY - minY)),
                    Points = new List<PointF>(_currentInkPoints),
                    StrokeColor = _annotStrokeColor,
                    StrokeWidth = _annotStrokeWidth,
                };
                _annotCmd.Execute(new AddAnnotationCommand(item, "Vẽ nét bút"), _annotations);
                UpdateAnnotationToolbarVisuals();
            }
            _currentInkPoints.Clear();
            _pageImage.Invalidate();
            return true;
        }

        if (_annotMode == AnnotationToolMode.PlaceSignature && _pendingSignatureTemplate != null)
        {
            RectangleF normBounds;
            if (_annotDragRect.Width >= 20 && _annotDragRect.Height >= 12)
            {
                normBounds = ToNormRect(_annotDragRect);
            }
            else
            {
                // Single click places default size 18% x 7%
                float w = 0.18f;
                float h = 0.07f;
                float nx = Math.Clamp(e.X / (float)_pageImage.Width - w / 2f, 0f, 1f - w);
                float ny = Math.Clamp(e.Y / (float)_pageImage.Height - h / 2f, 0f, 1f - h);
                normBounds = new RectangleF(nx, ny, w, h);
            }

            var sigItem = new PdfAnnotationItem
            {
                PageNumber = _selectedPage,
                Kind = AnnotationKind.Signature,
                Bounds = normBounds,
                Strokes = _pendingSignatureTemplate.ToPointStrokes(),
                StrokeColor = Color.FromArgb(_pendingSignatureTemplate.ColorArgb),
                StrokeWidth = _pendingSignatureTemplate.StrokeWidth,
            };
            _annotCmd.Execute(new AddAnnotationCommand(sigItem, "Chèn chữ ký"), _annotations);
            _selectedAnnotId = sigItem.Id;
            SetAnnotationMode(AnnotationToolMode.Select);
            return true;
        }

        if (_annotMode == AnnotationToolMode.PlaceImageStamp && _pendingImageStampBytes != null)
        {
            RectangleF normBounds;
            if (_annotDragRect.Width >= 20 && _annotDragRect.Height >= 20)
            {
                normBounds = ToNormRect(_annotDragRect);
            }
            else
            {
                float w = 0.16f;
                float h = 0.12f;
                float nx = Math.Clamp(e.X / (float)_pageImage.Width - w / 2f, 0f, 1f - w);
                float ny = Math.Clamp(e.Y / (float)_pageImage.Height - h / 2f, 0f, 1f - h);
                normBounds = new RectangleF(nx, ny, w, h);
            }

            var stampItem = new PdfAnnotationItem
            {
                PageNumber = _selectedPage,
                Kind = AnnotationKind.ImageStamp,
                Bounds = normBounds,
                ImageBytes = _pendingImageStampBytes,
            };
            _annotCmd.Execute(new AddAnnotationCommand(stampItem, "Chèn dấu ảnh"), _annotations);
            _selectedAnnotId = stampItem.Id;
            SetAnnotationMode(AnnotationToolMode.Select);
            return true;
        }

        if (_annotMode == AnnotationToolMode.Snapshot)
        {
            if (_annotDragRect.Width >= 10 && _annotDragRect.Height >= 10)
            {
                CaptureRegionSnapshot(ToNormRect(_annotDragRect));
            }
            _annotDragRect = Rectangle.Empty;
            _pageImage.Invalidate();
            return true;
        }

        if (_annotMode is AnnotationToolMode.ShapeLine or AnnotationToolMode.ShapeArrow or AnnotationToolMode.MeasureDistance)
        {
            var p1 = new PointF(Math.Clamp(_annotDragStart.X / (float)_pageImage.Width, 0f, 1f), Math.Clamp(_annotDragStart.Y / (float)_pageImage.Height, 0f, 1f));
            var p2 = new PointF(Math.Clamp(_annotDragCurrent.X / (float)_pageImage.Width, 0f, 1f), Math.Clamp(_annotDragCurrent.Y / (float)_pageImage.Height, 0f, 1f));
            if (Math.Sqrt(Math.Pow((p2.X - p1.X) * _pageImage.Width, 2) + Math.Pow((p2.Y - p1.Y) * _pageImage.Height, 2)) >= 8)
            {
                var kind = _annotMode switch
                {
                    AnnotationToolMode.ShapeArrow => AnnotationKind.Arrow,
                    AnnotationToolMode.MeasureDistance => AnnotationKind.Measure,
                    _ => AnnotationKind.Line,
                };
                string measureText = kind == AnnotationKind.Measure ? ComputeMeasureLabel(p1, p2) : "";
                var item = new PdfAnnotationItem
                {
                    PageNumber = _selectedPage,
                    Kind = kind,
                    Bounds = new RectangleF(Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y), Math.Max(0.01f, Math.Abs(p2.X - p1.X)), Math.Max(0.01f, Math.Abs(p2.Y - p1.Y))),
                    Points = new List<PointF> { p1, p2 },
                    Text = measureText,
                    StrokeColor = _annotStrokeColor,
                    StrokeWidth = _annotStrokeWidth,
                };
                _annotCmd.Execute(new AddAnnotationCommand(item, kind == AnnotationKind.Measure ? $"Đo: {measureText}" : (kind == AnnotationKind.Arrow ? "Vẽ mũi tên" : "Vẽ đường thẳng")), _annotations);
                UpdateAnnotationToolbarVisuals();
            }
            _annotDragRect = Rectangle.Empty;
            _pageImage.Invalidate();
            return true;
        }

        if (_annotMode is AnnotationToolMode.ShapeRect or AnnotationToolMode.ShapeEllipse or AnnotationToolMode.Underline or AnnotationToolMode.Strikethrough or AnnotationToolMode.Highlight)
        {
            if (_annotDragRect.Width >= 8 && _annotDragRect.Height >= 4)
            {
                var kind = _annotMode switch
                {
                    AnnotationToolMode.ShapeEllipse => AnnotationKind.Ellipse,
                    AnnotationToolMode.Underline => AnnotationKind.Underline,
                    AnnotationToolMode.Strikethrough => AnnotationKind.Strikethrough,
                    AnnotationToolMode.Highlight => AnnotationKind.Highlight,
                    _ => AnnotationKind.Rect,
                };
                var rawNorm = ToNormRect(_annotDragRect);
                if (kind is AnnotationKind.Underline or AnnotationKind.Strikethrough or AnnotationKind.Highlight)
                {
                    var snappedRects = SnapMarkupToTextLines(rawNorm);
                    foreach (var sr in snappedRects)
                    {
                        var item = new PdfAnnotationItem
                        {
                            PageNumber = _selectedPage,
                            Kind = kind,
                            Bounds = sr,
                            StrokeColor = kind == AnnotationKind.Highlight ? Color.FromArgb(253, 224, 71) : _annotStrokeColor,
                            FillColor = kind == AnnotationKind.Highlight ? Color.FromArgb(253, 224, 71) : _annotFillColor,
                            FillOpacity = kind == AnnotationKind.Highlight ? 95 : _annotFillOpacity,
                            StrokeWidth = _annotStrokeWidth,
                        };
                        _annotCmd.Execute(new AddAnnotationCommand(item, $"Đánh dấu {kind}"), _annotations);
                    }
                }
                else
                {
                    var item = new PdfAnnotationItem
                    {
                        PageNumber = _selectedPage,
                        Kind = kind,
                        Bounds = rawNorm,
                        StrokeColor = _annotStrokeColor,
                        FillColor = _annotFillColor,
                        FillOpacity = _annotFillOpacity,
                        StrokeWidth = _annotStrokeWidth,
                    };
                    _annotCmd.Execute(new AddAnnotationCommand(item, $"Vẽ {kind}"), _annotations);
                }
                UpdateAnnotationToolbarVisuals();
                RebuildStickyNotesSidebar();
            }
            _annotDragRect = Rectangle.Empty;
            _pageImage.Invalidate();
            return true;
        }

        return false;
    }

    private RectangleF ToNormRect(Rectangle r) => new(
        r.X / (float)_pageImage.Width,
        r.Y / (float)_pageImage.Height,
        r.Width / (float)_pageImage.Width,
        r.Height / (float)_pageImage.Height);

    private PdfAnnotationItem? HitTestAnnotation(PointF normPt, AnnotationKind? filterKind = null)
    {
        for (int i = _annotations.Count - 1; i >= 0; i--)
        {
            var a = _annotations[i];
            if (a.PageNumber != _selectedPage) continue;
            if (filterKind != null && a.Kind != filterKind.Value) continue;

            var hitRect = a.Kind == AnnotationKind.StickyNote
                ? new RectangleF(a.Bounds.X - 0.018f, a.Bounds.Y - 0.018f, 0.036f, 0.036f)
                : new RectangleF(a.Bounds.X - 0.01f, a.Bounds.Y - 0.01f, Math.Max(0.03f, a.Bounds.Width + 0.02f), Math.Max(0.03f, a.Bounds.Height + 0.02f));

            if (hitRect.Contains(normPt)) return a;
        }
        return null;
    }

    private void DrawAnnotationsOnPageImage(Graphics g)
    {
        if (_pageImage.Width <= 0 || _pageImage.Height <= 0) return;
        var prevSmooth = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float w = _pageImage.Width;
        float h = _pageImage.Height;

        foreach (var item in _annotations)
        {
            if (item.PageNumber != _selectedPage) continue;
            DrawSingleAnnotationGdi(g, item, w, h);

            if (_selectedAnnotId == item.Id)
            {
                var sel = new RectangleF(item.Bounds.X * w - 3, item.Bounds.Y * h - 3, Math.Max(16, item.Bounds.Width * w + 6), Math.Max(16, item.Bounds.Height * h + 6));
                using var selPen = new Pen(item.IsLocked ? Color.Gray : AccentColor, 1.5f) { DashStyle = DashStyle.Dash };
                g.DrawRectangle(selPen, sel.X, sel.Y, sel.Width, sel.Height);

                if (item.Kind != AnnotationKind.StickyNote && !item.IsLocked)
                {
                    using var handlePen = new Pen(AccentColor, 1.4f);
                    foreach (var hr in GetResizeHandles(sel))
                    {
                        g.FillRectangle(Brushes.White, hr);
                        g.DrawRectangle(handlePen, hr.X, hr.Y, hr.Width, hr.Height);
                    }
                    if (CanRotateKind(item.Kind))
                    {
                        var rc = GetRotateHandleCenter(sel);
                        g.DrawLine(handlePen, sel.Left + sel.Width / 2f, sel.Top, rc.X, rc.Y + 4.5f);
                        g.FillEllipse(Brushes.White, rc.X - 4.5f, rc.Y - 4.5f, 9f, 9f);
                        g.DrawEllipse(handlePen, rc.X - 4.5f, rc.Y - 4.5f, 9f, 9f);
                    }
                }
            }
        }

        if (_annotMode == AnnotationToolMode.MeasureArea && _currentAreaPoints.Count >= 1)
        {
            var pts = _currentAreaPoints.Select(p => new PointF(p.X * w, p.Y * h)).ToList();
            if (_areaHoverPoint != null) pts.Add(new PointF(_areaHoverPoint.Value.X * w, _areaHoverPoint.Value.Y * h));
            using var polyPen = new Pen(_annotStrokeColor, _annotStrokeWidth) { DashStyle = DashStyle.Dash };
            if (pts.Count >= 2) g.DrawLines(polyPen, pts.ToArray());
            foreach (var p in pts) g.FillEllipse(Brushes.White, p.X - 3.5f, p.Y - 3.5f, 7f, 7f);
            if (_currentAreaPoints.Count >= 3)
            {
                var allPts = new List<PointF>(_currentAreaPoints);
                var centroid = new PointF(pts.Average(p => p.X), pts.Average(p => p.Y));
                DrawMeasureLabelGdi(g, centroid, centroid, ComputeAreaLabel(allPts), _annotStrokeColor);
            }
        }

        // Live preview while drawing
        if (_isDrawingAnnot)
        {
            if (_annotMode == AnnotationToolMode.FreehandPen && _currentInkPoints.Count >= 2)
            {
                var pts = _currentInkPoints.Select(p => new PointF(p.X * w, p.Y * h)).ToList();
                using var path = StrokeSmoother.BuildSmoothPath(pts);
                using var pen = new Pen(_annotStrokeColor, _annotStrokeWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawPath(pen, path);
            }
            else if (_annotMode is AnnotationToolMode.ShapeLine or AnnotationToolMode.ShapeArrow or AnnotationToolMode.MeasureDistance)
            {
                using var pen = new Pen(_annotStrokeColor, _annotStrokeWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                if (_annotMode == AnnotationToolMode.ShapeArrow)
                {
                    pen.CustomEndCap = new AdjustableArrowCap(4.5f, 5.5f);
                }
                g.DrawLine(pen, _annotDragStart, _annotDragCurrent);
                if (_annotMode == AnnotationToolMode.MeasureDistance)
                {
                    var p1 = new PointF(_annotDragStart.X / w, _annotDragStart.Y / h);
                    var p2 = new PointF(_annotDragCurrent.X / w, _annotDragCurrent.Y / h);
                    DrawMeasureLabelGdi(g, _annotDragStart, _annotDragCurrent, ComputeMeasureLabel(p1, p2), _annotStrokeColor);
                }
            }
            else if (_annotDragRect.Width > 2 && _annotDragRect.Height > 2)
            {
                if (_annotMode == AnnotationToolMode.Snapshot)
                {
                    using var snapPen = new Pen(AccentColor, 1.8f) { DashStyle = DashStyle.Dash };
                    using var snapBrush = new SolidBrush(Color.FromArgb(40, 37, 99, 235));
                    g.FillRectangle(snapBrush, _annotDragRect);
                    g.DrawRectangle(snapPen, _annotDragRect);
                }
                else if (_annotMode == AnnotationToolMode.Highlight)
                {
                    using var hlBrush = new SolidBrush(Color.FromArgb(95, 253, 224, 71));
                    g.FillRectangle(hlBrush, _annotDragRect);
                }
                else
                {
                    using var pen = new Pen(_annotStrokeColor, _annotStrokeWidth);
                    if (_annotMode == AnnotationToolMode.ShapeEllipse)
                        g.DrawEllipse(pen, _annotDragRect);
                    else if (_annotMode == AnnotationToolMode.Underline)
                        g.DrawLine(pen, _annotDragRect.Left, _annotDragRect.Bottom, _annotDragRect.Right, _annotDragRect.Bottom);
                    else if (_annotMode == AnnotationToolMode.Strikethrough)
                        g.DrawLine(pen, _annotDragRect.Left, _annotDragRect.Top + _annotDragRect.Height / 2f, _annotDragRect.Right, _annotDragRect.Top + _annotDragRect.Height / 2f);
                    else
                        g.DrawRectangle(pen, _annotDragRect);
                }
            }
        }

        g.SmoothingMode = prevSmooth;
    }

    private static RectangleF[] GetResizeHandles(RectangleF sel)
    {
        const float hs = 8f;
        float half = hs / 2f;
        return new[]
        {
            new RectangleF(sel.Left - half, sel.Top - half, hs, hs),
            new RectangleF(sel.Right - half, sel.Top - half, hs, hs),
            new RectangleF(sel.Left - half, sel.Bottom - half, hs, hs),
            new RectangleF(sel.Right - half, sel.Bottom - half, hs, hs),
        };
    }

    private ResizeCorner HitTestResizeHandle(Point mouseLoc)
    {
        if (_selectedAnnotId == null || _pageImage.Width <= 0 || _pageImage.Height <= 0) return ResizeCorner.None;
        var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
        if (item == null || item.Kind == AnnotationKind.StickyNote) return ResizeCorner.None;

        float w = _pageImage.Width;
        float h = _pageImage.Height;
        var sel = new RectangleF(item.Bounds.X * w - 3, item.Bounds.Y * h - 3, Math.Max(16, item.Bounds.Width * w + 6), Math.Max(16, item.Bounds.Height * h + 6));
        var handles = GetResizeHandles(sel);
        for (int i = 0; i < handles.Length; i++)
        {
            var expanded = RectangleF.Inflate(handles[i], 3f, 3f);
            if (expanded.Contains(mouseLoc))
            {
                return (ResizeCorner)(i + 1);
            }
        }
        return ResizeCorner.None;
    }

    private static bool CanRotateKind(AnnotationKind kind) => kind is
        AnnotationKind.Text or
        AnnotationKind.Signature or
        AnnotationKind.ImageStamp or
        AnnotationKind.CustomStamp or
        AnnotationKind.Rect or
        AnnotationKind.Ellipse or
        AnnotationKind.CheckMark or
        AnnotationKind.CrossMark;

    private static PointF GetRotateHandleCenter(RectangleF sel) =>
        new(sel.Left + sel.Width / 2f, sel.Top - 18f);

    private bool HitTestRotateHandle(Point mouseLoc)
    {
        if (_selectedAnnotId == null || _pageImage.Width <= 0 || _pageImage.Height <= 0) return false;
        var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
        if (item == null || !CanRotateKind(item.Kind)) return false;

        float w = _pageImage.Width;
        float h = _pageImage.Height;
        var sel = new RectangleF(item.Bounds.X * w - 3, item.Bounds.Y * h - 3, Math.Max(16, item.Bounds.Width * w + 6), Math.Max(16, item.Bounds.Height * h + 6));
        var rc = GetRotateHandleCenter(sel);
        return Math.Sqrt(Math.Pow(mouseLoc.X - rc.X, 2) + Math.Pow(mouseLoc.Y - rc.Y, 2)) <= 8.5;
    }

    private void DrawSingleAnnotationGdi(Graphics g, PdfAnnotationItem item, float w, float h)
    {
        var rect = new RectangleF(item.Bounds.X * w, item.Bounds.Y * h, item.Bounds.Width * w, item.Bounds.Height * h);
        GraphicsState? rotState = null;
        if (Math.Abs(item.RotationDeg) > 0.1f && CanRotateKind(item.Kind))
        {
            rotState = g.Save();
            float cx = rect.X + rect.Width / 2f;
            float cy = rect.Y + rect.Height / 2f;
            g.TranslateTransform(cx, cy);
            g.RotateTransform(item.RotationDeg);
            g.TranslateTransform(-cx, -cy);
        }
        try
        {
        var effectiveStroke = Color.FromArgb(Math.Clamp(item.ItemOpacity, 10, 255), item.StrokeColor);
        switch (item.Kind)
        {
            case AnnotationKind.Text:
            {
                var style = (item.Bold ? FontStyle.Bold : FontStyle.Regular) | (item.Italic ? FontStyle.Italic : FontStyle.Regular);
                float pxSize = Math.Max(8f, item.FontSize * (h / 842f));
                using var font = new Font(item.FontName, pxSize, style, GraphicsUnit.Pixel);
                using var brush = new SolidBrush(effectiveStroke);
                g.DrawString(item.Text, font, brush, rect.Location);
                break;
            }
            case AnnotationKind.Ink:
            {
                if (item.Points.Count < 2) break;
                var pts = item.Points.Select(p => new PointF(p.X * w, p.Y * h)).ToList();
                using var path = StrokeSmoother.BuildSmoothPath(pts);
                using var pen = new Pen(effectiveStroke, item.StrokeWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawPath(pen, path);
                break;
            }
            case AnnotationKind.Signature:
            {
                using var pen = new Pen(effectiveStroke, item.StrokeWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                foreach (var stroke in item.Strokes)
                {
                    if (stroke.Count < 2) continue;
                    var pts = stroke.Select(p => new PointF(rect.X + p.X * rect.Width, rect.Y + p.Y * rect.Height)).ToList();
                    using var path = StrokeSmoother.BuildSmoothPath(pts);
                    g.DrawPath(pen, path);
                }
                break;
            }
            case AnnotationKind.Rect:
            {
                if (item.FillOpacity > 0)
                {
                    using var fill = new SolidBrush(Color.FromArgb(item.FillOpacity, item.FillColor));
                    g.FillRectangle(fill, rect);
                }
                using var pen = new Pen(item.StrokeColor, item.StrokeWidth);
                g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
                break;
            }
            case AnnotationKind.Ellipse:
            {
                if (item.FillOpacity > 0)
                {
                    using var fill = new SolidBrush(Color.FromArgb(item.FillOpacity, item.FillColor));
                    g.FillEllipse(fill, rect);
                }
                using var pen = new Pen(item.StrokeColor, item.StrokeWidth);
                g.DrawEllipse(pen, rect);
                break;
            }
            case AnnotationKind.Line:
            case AnnotationKind.Arrow:
            {
                if (item.Points.Count < 2) break;
                var p1 = new PointF(item.Points[0].X * w, item.Points[0].Y * h);
                var p2 = new PointF(item.Points[1].X * w, item.Points[1].Y * h);
                using var pen = new Pen(item.StrokeColor, item.StrokeWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                if (item.Kind == AnnotationKind.Arrow)
                    pen.CustomEndCap = new AdjustableArrowCap(4.5f, 5.5f);
                g.DrawLine(pen, p1, p2);
                break;
            }
            case AnnotationKind.Underline:
            {
                using var pen = new Pen(item.StrokeColor, item.StrokeWidth);
                g.DrawLine(pen, rect.Left, rect.Bottom, rect.Right, rect.Bottom);
                break;
            }
            case AnnotationKind.Strikethrough:
            {
                using var pen = new Pen(item.StrokeColor, item.StrokeWidth);
                float cy = rect.Top + rect.Height / 2f;
                g.DrawLine(pen, rect.Left, cy, rect.Right, cy);
                break;
            }
            case AnnotationKind.StickyNote:
            {
                float s = 22f;
                var badge = new RectangleF(rect.X - s / 2f, rect.Y - s / 2f, s, s);
                using var fill = new SolidBrush(Color.FromArgb(254, 240, 138));
                using var border = new Pen(Color.FromArgb(202, 138, 4), 1.6f);
                using var linePen = new Pen(Color.FromArgb(161, 98, 7), 1.4f);
                g.FillRectangle(fill, badge);
                g.DrawRectangle(border, badge.X, badge.Y, badge.Width, badge.Height);
                g.DrawLine(linePen, badge.X + 5, badge.Y + 8, badge.Right - 5, badge.Y + 8);
                g.DrawLine(linePen, badge.X + 5, badge.Y + 13, badge.Right - 7, badge.Y + 13);
                break;
            }
            case AnnotationKind.ImageStamp:
            {
                if (item.ImageBytes == null || item.ImageBytes.Length == 0) break;
                using var ms = new MemoryStream(item.ImageBytes);
                using var img = Image.FromStream(ms);
                if (item.ItemOpacity < 250)
                {
                    using var attrs = new ImageAttributes();
                    var cm = new ColorMatrix { Matrix33 = Math.Clamp(item.ItemOpacity / 255f, 0.05f, 1f) };
                    attrs.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                    g.DrawImage(img, Rectangle.Round(rect), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attrs);
                }
                else
                {
                    g.DrawImage(img, rect);
                }
                break;
            }
            case AnnotationKind.CounterBadge:
            {
                float d = Math.Max(20f, Math.Min(rect.Width, rect.Height));
                var circle = new RectangleF(rect.X, rect.Y, d, d);
                using var fill = new SolidBrush(item.StrokeColor);
                using var ring = new Pen(Color.White, 1.8f);
                using var font = new Font("Segoe UI", d * 0.46f, FontStyle.Bold, GraphicsUnit.Pixel);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.FillEllipse(fill, circle);
                g.DrawEllipse(ring, circle);
                g.DrawString(item.Text, font, Brushes.White, circle, sf);
                break;
            }
            case AnnotationKind.Measure:
            {
                if (item.Points.Count < 2) break;
                var p1 = new PointF(item.Points[0].X * w, item.Points[0].Y * h);
                var p2 = new PointF(item.Points[1].X * w, item.Points[1].Y * h);
                using var pen = new Pen(item.StrokeColor, item.StrokeWidth);
                g.DrawLine(pen, p1, p2);
                DrawMeasureLabelGdi(g, p1, p2, item.Text, item.StrokeColor);
                break;
            }
            case AnnotationKind.Highlight:
            {
                using var fill = new SolidBrush(Color.FromArgb(95, item.FillColor));
                g.FillRectangle(fill, rect);
                break;
            }
            case AnnotationKind.CheckMark:
            {
                using var pen = new Pen(item.StrokeColor, Math.Max(2.2f, item.StrokeWidth)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(pen, new[]
                {
                    new PointF(rect.X + rect.Width * 0.15f, rect.Y + rect.Height * 0.55f),
                    new PointF(rect.X + rect.Width * 0.42f, rect.Y + rect.Height * 0.82f),
                    new PointF(rect.X + rect.Width * 0.88f, rect.Y + rect.Height * 0.18f),
                });
                break;
            }
            case AnnotationKind.CrossMark:
            {
                using var pen = new Pen(item.StrokeColor, Math.Max(2.2f, item.StrokeWidth)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, rect.X + rect.Width * 0.2f, rect.Y + rect.Height * 0.2f, rect.X + rect.Width * 0.8f, rect.Y + rect.Height * 0.8f);
                g.DrawLine(pen, rect.X + rect.Width * 0.8f, rect.Y + rect.Height * 0.2f, rect.X + rect.Width * 0.2f, rect.Y + rect.Height * 0.8f);
                break;
            }
            case AnnotationKind.MeasureArea:
            {
                if (item.Points.Count < 3) break;
                var pts = item.Points.Select(p => new PointF(p.X * w, p.Y * h)).ToArray();
                using var fill = new SolidBrush(Color.FromArgb(45, item.StrokeColor));
                using var pen = new Pen(item.StrokeColor, item.StrokeWidth);
                g.FillPolygon(fill, pts);
                g.DrawPolygon(pen, pts);
                var cx = pts.Average(p => p.X);
                var cy = pts.Average(p => p.Y);
                DrawMeasureLabelGdi(g, new PointF(cx, cy), new PointF(cx, cy), item.Text, item.StrokeColor);
                break;
            }
            case AnnotationKind.CustomStamp:
            {
                using var pen = new Pen(item.StrokeColor, Math.Max(2f, item.StrokeWidth));
                using var bg = new SolidBrush(Color.FromArgb(20, item.StrokeColor));
                using var brush = new SolidBrush(item.StrokeColor);
                using var font = new Font("Segoe UI", Math.Max(9f, rect.Height * 0.28f), FontStyle.Bold, GraphicsUnit.Pixel);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.FillRectangle(bg, rect);
                g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
                g.DrawString(item.Text, font, brush, rect, sf);
                break;
            }
        }
        }
        finally
        {
            if (rotState != null) g.Restore(rotState);
        }
    }

    private void AlignAnnotation(PdfAnnotationItem item, int alignMode)
    {
        var oldB = item.Bounds;
        var oldPts = new List<PointF>(item.Points);
        float targetX = alignMode switch
        {
            0 => 0.04f,
            2 => Math.Max(0f, 0.96f - item.Bounds.Width),
            _ => Math.Max(0f, (1f - item.Bounds.Width) / 2f),
        };
        float dx = targetX - item.Bounds.X;
        item.Offset(dx, 0f);
        _annotCmd.Execute(new MoveAnnotationCommand(item.Id, oldB, item.Bounds, oldPts, item.Points), _annotations);
        UpdateAnnotationToolbarVisuals();
        _pageImage.Invalidate();
    }

    private string ComputeAreaLabel(IReadOnlyList<PointF> pts)
    {
        if (_document == null || _selectedPage < 1 || _selectedPage > _pageCount || pts.Count < 3) return "";
        var sz = _document.PageSizes[_selectedPage - 1];
        double sum = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            double ax = a.X * sz.Width;
            double ay = a.Y * sz.Height;
            double bx = b.X * sz.Width;
            double by = b.Y * sz.Height;
            sum += ax * by - bx * ay;
        }
        double areaPts2 = Math.Abs(sum) * 0.5;
        double mmPerPt = (25.4 / 72.0) * _measureScaleDenominator;
        double areaMm2 = areaPts2 * mmPerPt * mmPerPt;
        double areaCm2 = areaMm2 / 100.0;
        double areaM2 = areaMm2 / 1_000_000.0;
        if (areaM2 >= 0.1) return $"{areaM2:0.00} m²";
        if (areaCm2 >= 1.0) return $"{areaCm2:0.0} cm²";
        return $"{areaMm2:0.0} mm²";
    }

    private void CommitAreaPolygon()
    {
        if (_currentAreaPoints.Count < 3) return;
        float minX = _currentAreaPoints.Min(p => p.X);
        float minY = _currentAreaPoints.Min(p => p.Y);
        float maxX = _currentAreaPoints.Max(p => p.X);
        float maxY = _currentAreaPoints.Max(p => p.Y);
        string areaLabel = ComputeAreaLabel(_currentAreaPoints);
        var item = new PdfAnnotationItem
        {
            PageNumber = _selectedPage,
            Kind = AnnotationKind.MeasureArea,
            Bounds = new RectangleF(minX, minY, Math.Max(0.01f, maxX - minX), Math.Max(0.01f, maxY - minY)),
            Points = new List<PointF>(_currentAreaPoints),
            Text = areaLabel,
            StrokeColor = _annotStrokeColor,
            StrokeWidth = _annotStrokeWidth,
        };
        _currentAreaPoints.Clear();
        _areaHoverPoint = null;
        _annotCmd.Execute(new AddAnnotationCommand(item, $"Đo diện tích: {areaLabel}"), _annotations);
        UpdateAnnotationToolbarVisuals();
        RebuildStickyNotesSidebar();
        _pageImage.Invalidate();
    }

    private void OpenCustomStampLibraryDialog()
    {
        if (_document == null) return;
        var presets = CustomStampStore.LoadAll();

        using var dlg = new Form
        {
            Text = "Thư viện con dấu văn phòng tuỳ chỉnh",
            Width = 440,
            Height = 360,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
        };

        var list = new ListBox { Location = new Point(14, 14), Size = new Size(396, 175) };
        void Refresh()
        {
            list.Items.Clear();
            foreach (var p in presets)
                list.Items.Add(p.IncludeDate ? $"{p.Text} (+ Ngày)" : p.Text);
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        Refresh();

        var newTxt = new TextBox { Location = new Point(14, 198), Width = 220, PlaceholderText = "Nội dung con dấu mới..." };
        var dateChk = new CheckBox { Text = "Kèm ngày", Checked = true, Location = new Point(242, 200), AutoSize = true };
        var addBtn = new Button { Text = "Thêm", Location = new Point(332, 196), Width = 78, Height = 26 };
        addBtn.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(newTxt.Text)) return;
            presets.Add(new CustomStampPreset { Text = newTxt.Text.Trim().ToUpperInvariant(), ColorArgb = _annotStrokeColor.ToArgb(), IncludeDate = dateChk.Checked });
            CustomStampStore.SaveAll(presets);
            newTxt.Clear();
            Refresh();
        };

        var delBtn = new Button { Text = "Xoá mẫu", Location = new Point(14, 234), Width = 86, Height = 28 };
        delBtn.Click += (_, _) =>
        {
            if (list.SelectedIndex < 0 || list.SelectedIndex >= presets.Count) return;
            presets.RemoveAt(list.SelectedIndex);
            CustomStampStore.SaveAll(presets);
            Refresh();
        };

        var okBtn = new Button { Text = "Đặt lên trang", DialogResult = DialogResult.OK, Location = new Point(290, 278), Width = 120, Height = 32 };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Location = new Point(202, 278), Width = 80, Height = 32 };

        dlg.Controls.AddRange(new Control[] { list, newTxt, dateChk, addBtn, delBtn, okBtn, cancelBtn });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK || list.SelectedIndex < 0 || list.SelectedIndex >= presets.Count) return;
        _pendingCustomStamp = presets[list.SelectedIndex];
        SetAnnotationMode(AnnotationToolMode.PlaceCustomStamp);
        _statusReadProgressLabel.Text = $"Click lên trang PDF để đóng dấu \"{_pendingCustomStamp.Text}\".";
    }

    private void SaveCurrentAnnotationDraft()
    {
        if (!string.IsNullOrEmpty(_filePath))
            AnnotationDraftStore.SaveDraft(_filePath, _annotations);
    }

    private void TryRestoreAnnotationDraft(string path)
    {
        if (_annotations.Count > 0) return;
        var draft = AnnotationDraftStore.LoadDraft(path);
        if (draft.Count == 0) return;
        foreach (var item in draft)
        {
            if (item.PageNumber >= 1 && item.PageNumber <= _pageCount)
                _annotations.Add(item);
        }
        if (_annotations.Count > 0)
        {
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();
            _statusReadProgressLabel.Text = $"Đã khôi phục {_annotations.Count} chú thích nháp chưa lưu.";
        }
    }

    private void TryEraseAnnotationAt(PointF normPt)
    {
        var hit = HitTestAnnotation(normPt);
        if (hit == null || hit.IsLocked) return;
        _annotCmd.Execute(new RemoveAnnotationCommand(hit, "Tẩy chú thích"), _annotations);
        if (_selectedAnnotId == hit.Id) _selectedAnnotId = null;
        UpdateAnnotationToolbarVisuals();
        RebuildStickyNotesSidebar();
        _pageImage.Invalidate();
    }

    private void CopySelectedAnnotation()
    {
        if (_selectedAnnotId == null) return;
        var item = _annotations.FirstOrDefault(a => a.Id == _selectedAnnotId.Value);
        if (item == null) return;
        _copiedAnnotation = item.Clone();
        _statusReadProgressLabel.Text = "Đã sao chép chú thích (Ctrl+V để dán).";
    }

    private void PasteCopiedAnnotation()
    {
        if (_document == null || _copiedAnnotation == null) return;
        var copy = new PdfAnnotationItem
        {
            PageNumber = _selectedPage,
            Kind = _copiedAnnotation.Kind,
            Bounds = _copiedAnnotation.Bounds,
            Points = new List<PointF>(_copiedAnnotation.Points),
            Strokes = _copiedAnnotation.Strokes.Select(s => new List<PointF>(s)).ToList(),
            Text = _copiedAnnotation.Text,
            FontName = _copiedAnnotation.FontName,
            FontSize = _copiedAnnotation.FontSize,
            Bold = _copiedAnnotation.Bold,
            Italic = _copiedAnnotation.Italic,
            StrokeColor = _copiedAnnotation.StrokeColor,
            FillColor = _copiedAnnotation.FillColor,
            FillOpacity = _copiedAnnotation.FillOpacity,
            StrokeWidth = _copiedAnnotation.StrokeWidth,
            ImageBytes = _copiedAnnotation.ImageBytes != null ? (byte[])_copiedAnnotation.ImageBytes.Clone() : null,
        };
        if (_copiedAnnotation.PageNumber == _selectedPage)
            copy.Offset(0.02f, 0.02f);

        _annotCmd.Execute(new AddAnnotationCommand(copy, "Dán chú thích"), _annotations);
        _selectedAnnotId = copy.Id;
        UpdateAnnotationToolbarVisuals();
        RebuildStickyNotesSidebar();
        _pageImage.Invalidate();
    }

    private List<RectangleF> SnapMarkupToTextLines(RectangleF draggedNorm)
    {
        var results = new List<RectangleF>();
        if (_document == null || _selectedPage < 1 || _selectedPage > _pageCount)
        {
            results.Add(draggedNorm);
            return results;
        }

        try
        {
            int pageIdx = _selectedPage - 1;
            string pageText = _document.GetPdfText(pageIdx);
            if (string.IsNullOrEmpty(pageText))
            {
                results.Add(draggedNorm);
                return results;
            }

            var sizePts = _document.PageSizes[pageIdx];
            float pw = sizePts.Width;
            float ph = sizePts.Height;
            if (pw <= 0 || ph <= 0)
            {
                results.Add(draggedNorm);
                return results;
            }

            var boundsList = _document.GetTextBounds(new PdfTextSpan(pageIdx, 0, pageText.Length));
            if (boundsList != null)
            {
                foreach (var pr in boundsList)
                {
                    if (!pr.IsValid) continue;
                    float x1 = Math.Min(pr.Bounds.Left, pr.Bounds.Right) / pw;
                    float x2 = Math.Max(pr.Bounds.Left, pr.Bounds.Right) / pw;
                    float y1 = (ph - Math.Max(pr.Bounds.Top, pr.Bounds.Bottom)) / ph;
                    float y2 = (ph - Math.Min(pr.Bounds.Top, pr.Bounds.Bottom)) / ph;
                    var lineNorm = new RectangleF(x1, y1, Math.Max(0.002f, x2 - x1), Math.Max(0.002f, y2 - y1));

                    if (lineNorm.IntersectsWith(draggedNorm))
                    {
                        float sx1 = Math.Max(lineNorm.Left, draggedNorm.Left);
                        float sx2 = Math.Min(lineNorm.Right, draggedNorm.Right);
                        if (sx2 - sx1 >= 0.008f)
                        {
                            results.Add(new RectangleF(sx1, lineNorm.Top, sx2 - sx1, lineNorm.Height));
                        }
                    }
                }
            }
        }
        catch { }

        if (results.Count == 0) results.Add(draggedNorm);
        return results;
    }

    private static void DrawMeasureLabelGdi(Graphics g, PointF p1, PointF p2, string label, Color color)
    {
        if (string.IsNullOrEmpty(label)) return;
        float mx = (p1.X + p2.X) / 2f;
        float my = (p1.Y + p2.Y) / 2f;
        using var font = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        var sz = g.MeasureString(label, font);
        var pill = new RectangleF(mx - sz.Width / 2f - 5, my - sz.Height / 2f - 2, sz.Width + 10, sz.Height + 4);
        using var bg = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
        using var border = new Pen(color, 1.2f);
        using var txtBrush = new SolidBrush(color);
        g.FillRectangle(bg, pill);
        g.DrawRectangle(border, pill.X, pill.Y, pill.Width, pill.Height);
        g.DrawString(label, font, txtBrush, pill.X + 5, pill.Y + 2);
    }

    private string ComputeMeasureLabel(PointF p1, PointF p2)
    {
        if (_document == null || _selectedPage < 1 || _selectedPage > _pageCount) return "";
        var sz = _document.PageSizes[_selectedPage - 1];
        double dxPts = (p2.X - p1.X) * sz.Width;
        double dyPts = (p2.Y - p1.Y) * sz.Height;
        double distPts = Math.Sqrt(dxPts * dxPts + dyPts * dyPts);
        double mm = distPts * (25.4 / 72.0) * _measureScaleDenominator;
        if (mm >= 1000) return $"{mm / 1000.0:0.00} m";
        if (mm >= 100) return $"{mm / 10.0:0.0} cm";
        return $"{mm:0.0} mm";
    }

    private void PlaceCounterBadgeAt(PointF normPt)
    {
        string label = _counterUseLetters
            ? ((char)('A' + ((_counterNextValue - 1) % 26))).ToString()
            : _counterNextValue.ToString();
        _counterNextValue++;

        var item = new PdfAnnotationItem
        {
            PageNumber = _selectedPage,
            Kind = AnnotationKind.CounterBadge,
            Bounds = new RectangleF(Math.Clamp(normPt.X - 0.015f, 0f, 0.96f), Math.Clamp(normPt.Y - 0.015f, 0f, 0.96f), 0.032f, 0.032f),
            Text = label,
            StrokeColor = _annotStrokeColor,
        };
        _annotCmd.Execute(new AddAnnotationCommand(item, $"Đánh số {label}"), _annotations);
        UpdateAnnotationToolbarVisuals();
        _pageImage.Invalidate();
    }

    private void ShowCounterMenu(Control anchor)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add($"Đặt lại bộ đếm về 1 (hiện tại: {_counterNextValue})", null, (_, _) => _counterNextValue = 1);
        menu.Items.Add(_counterUseLetters ? "Chuyển sang số (1, 2, 3...)" : "Chuyển sang chữ cái (A, B, C...)", null, (_, _) =>
        {
            _counterUseLetters = !_counterUseLetters;
            _counterNextValue = 1;
        });
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void ShowMeasureScaleMenu(Control anchor)
    {
        var menu = new ContextMenuStrip();
        foreach (double scale in new[] { 1.0, 20.0, 50.0, 100.0, 200.0, 500.0 })
        {
            var s = scale;
            var item = new ToolStripMenuItem($"Tỉ lệ 1:{s:0}") { Checked = Math.Abs(_measureScaleDenominator - s) < 0.01 };
            item.Click += (_, _) => _measureScaleDenominator = s;
            menu.Items.Add(item);
        }
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void OpenImageStampPicker()
    {
        if (_document == null) return;
        using var ofd = new OpenFileDialog
        {
            Filter = "Ảnh dấu / chữ ký (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            Title = "Chọn ảnh chữ ký hoặc con dấu",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        var res = MessageBox.Show(
            this,
            "Bạn có muốn tự động tách nền trắng thành trong suốt để đè mượt lên văn bản không?",
            "Tách nền ảnh dấu / chữ ký",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);
        if (res == DialogResult.Cancel) return;

        try
        {
            _pendingImageStampBytes = AnnotationImageHelper.LoadStampAsPng(ofd.FileName, removeWhiteBg: res == DialogResult.Yes);
            SetAnnotationMode(AnnotationToolMode.PlaceImageStamp);
            _statusReadProgressLabel.Text = "Click hoặc kéo thả trên trang PDF để đặt dấu ảnh.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không xử lý được ảnh:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowAnnotationJsonMenu(Control anchor)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Xuất lớp chú thích (.pdfann.json)...", null, (_, _) => ExportAnnotationsJson());
        menu.Items.Add("Nhập lớp chú thích (.pdfann.json)...", null, (_, _) => ImportAnnotationsJson());
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void ExportAnnotationsJson()
    {
        if (_annotations.Count == 0)
        {
            MessageBox.Show(this, "Chưa có chú thích nào để xuất.", "Xuất JSON", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp chú thích PDF (*.pdfann.json)|*.pdfann.json",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath ?? "document")}.pdfann.json",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        AnnotationSerializer.SaveToFile(sfd.FileName, _annotations);
        MessageBox.Show(this, $"Đã xuất {_annotations.Count} chú thích ra tệp JSON.", "Xuất JSON", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ImportAnnotationsJson()
    {
        if (_document == null) return;
        using var ofd = new OpenFileDialog
        {
            Filter = "Tệp chú thích PDF (*.pdfann.json)|*.pdfann.json",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var loaded = AnnotationSerializer.LoadFromFile(ofd.FileName);
            foreach (var item in loaded)
            {
                if (item.PageNumber >= 1 && item.PageNumber <= _pageCount)
                    _annotations.Add(item);
            }
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();
            _pageImage.Invalidate();
            MessageBox.Show(this, $"Đã nhập {loaded.Count} chú thích vào tài liệu.", "Nhập JSON", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không đọc được tệp chú thích:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 1. Inline Text Editor (Typewriter)
    // ---------------------------------------------------------------
    private void StartInlineTextEditor(Point clickLoc, PointF normPt, PdfAnnotationItem? existingItem)
    {
        CommitInlineTextEditor();

        _inlineTextNormPos = existingItem?.Bounds.Location ?? normPt;
        _editingTextAnnotId = existingItem?.Id;

        var fontName = existingItem?.FontName ?? _annotFontName;
        var fontSize = existingItem?.FontSize ?? _annotFontSize;
        var bold = existingItem?.Bold ?? _annotFontBold;
        var italic = existingItem?.Italic ?? _annotFontItalic;
        var color = existingItem?.StrokeColor ?? _annotStrokeColor;

        float pxSize = Math.Max(10f, fontSize * (_pageImage.Height / 842f));
        var style = (bold ? FontStyle.Bold : FontStyle.Regular) | (italic ? FontStyle.Italic : FontStyle.Regular);

        _inlineTextBox = new TextBox
        {
            Multiline = true,
            AcceptsReturn = true,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font(fontName, pxSize, style, GraphicsUnit.Pixel),
            ForeColor = color,
            BackColor = Color.FromArgb(255, 255, 245),
            Location = clickLoc,
            Size = new Size(Math.Max(180, (int)(_pageImage.Width * 0.28f)), Math.Max(34, (int)(pxSize * 2.4f))),
            Text = existingItem?.Text ?? "",
        };

        _inlineTextBox.KeyDown += (_, ke) =>
        {
            if (ke.KeyCode == Keys.Escape)
            {
                CancelInlineTextEditor();
                ke.Handled = true;
                ke.SuppressKeyPress = true;
            }
            else if (ke.Control && ke.KeyCode == Keys.Enter)
            {
                CommitInlineTextEditor();
                ke.Handled = true;
                ke.SuppressKeyPress = true;
            }
        };

        _pageImage.Controls.Add(_inlineTextBox);
        _inlineTextBox.Focus();
    }

    private void CommitInlineTextEditor()
    {
        if (_inlineTextBox == null) return;
        var tb = _inlineTextBox;
        _inlineTextBox = null;
        string text = tb.Text.TrimEnd('\r', '\n');
        var size = tb.Size;
        _pageImage.Controls.Remove(tb);
        tb.Dispose();

        if (string.IsNullOrWhiteSpace(text)) return;

        if (_editingTextAnnotId != null)
        {
            var existing = _annotations.FirstOrDefault(a => a.Id == _editingTextAnnotId.Value);
            if (existing != null && existing.Text != text)
            {
                _annotCmd.Execute(new EditAnnotationTextCommand(existing.Id, existing.Text, text), _annotations);
            }
            _editingTextAnnotId = null;
        }
        else
        {
            float nw = Math.Clamp(size.Width / (float)Math.Max(1, _pageImage.Width), 0.05f, 0.9f);
            float nh = Math.Clamp(size.Height / (float)Math.Max(1, _pageImage.Height), 0.03f, 0.5f);
            var item = new PdfAnnotationItem
            {
                PageNumber = _selectedPage,
                Kind = AnnotationKind.Text,
                Bounds = new RectangleF(_inlineTextNormPos.X, _inlineTextNormPos.Y, nw, nh),
                Text = text,
                FontName = _annotFontName,
                FontSize = _annotFontSize,
                Bold = _annotFontBold,
                Italic = _annotFontItalic,
                StrokeColor = _annotStrokeColor,
            };
            _annotCmd.Execute(new AddAnnotationCommand(item, "Chèn chữ"), _annotations);
        }

        UpdateAnnotationToolbarVisuals();
        UpdateAnnotQuickBar();
        _pageImage.Invalidate();
    }

    private void CancelInlineTextEditor()
    {
        if (_inlineTextBox == null) return;
        _pageImage.Controls.Remove(_inlineTextBox);
        _inlineTextBox.Dispose();
        _inlineTextBox = null;
        _editingTextAnnotId = null;
    }

    // ---------------------------------------------------------------
    // 2. Signature Pad Dialog (Freehand + Saved Templates)
    // ---------------------------------------------------------------
    private void OpenSignaturePadDialog()
    {
        if (_document == null) return;

        using var dlg = new Form
        {
            Text = "Khung ký tay & Mẫu chữ ký",
            Width = 640,
            Height = 420,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
        };

        var strokes = new List<List<PointF>>();
        List<PointF>? activeStroke = null;
        Color inkColor = Color.FromArgb(29, 78, 216);
        float strokeWidth = 2.6f;

        var pad = new PictureBox
        {
            Location = new Point(14, 14),
            Size = new Size(410, 240),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Cursor = Cursors.Cross,
        };

        pad.Paint += (_, pe) =>
        {
            pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var guidePen = new Pen(Color.FromArgb(226, 232, 240), 1f) { DashStyle = DashStyle.Dot };
            pe.Graphics.DrawLine(guidePen, 20, pad.Height - 44, pad.Width - 20, pad.Height - 44);
            using var pen = new Pen(inkColor, strokeWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            foreach (var s in strokes)
            {
                if (s.Count < 2) continue;
                var pts = s.Select(p => new PointF(p.X * pad.Width, p.Y * pad.Height)).ToList();
                using var path = StrokeSmoother.BuildSmoothPath(pts);
                pe.Graphics.DrawPath(pen, path);
            }
        };

        pad.MouseDown += (_, me) =>
        {
            if (me.Button != MouseButtons.Left) return;
            activeStroke = new List<PointF> { new(Math.Clamp(me.X / (float)pad.Width, 0f, 1f), Math.Clamp(me.Y / (float)pad.Height, 0f, 1f)) };
            strokes.Add(activeStroke);
        };
        pad.MouseMove += (_, me) =>
        {
            if (activeStroke == null) return;
            var pt = new PointF(Math.Clamp(me.X / (float)pad.Width, 0f, 1f), Math.Clamp(me.Y / (float)pad.Height, 0f, 1f));
            if (Math.Sqrt(Math.Pow((pt.X - activeStroke[^1].X) * pad.Width, 2) + Math.Pow((pt.Y - activeStroke[^1].Y) * pad.Height, 2)) >= 2.5)
            {
                activeStroke.Add(pt);
                pad.Invalidate();
            }
        };
        pad.MouseUp += (_, _) => activeStroke = null;

        var savedList = new ListBox
        {
            Location = new Point(436, 36),
            Size = new Size(176, 182),
        };
        var templates = SignatureTemplateStore.LoadAll();
        void RefreshTemplates()
        {
            templates = SignatureTemplateStore.LoadAll();
            savedList.Items.Clear();
            foreach (var t in templates) savedList.Items.Add(t.Template.Name);
        }
        RefreshTemplates();

        savedList.SelectedIndexChanged += (_, _) =>
        {
            if (savedList.SelectedIndex < 0 || savedList.SelectedIndex >= templates.Count) return;
            var tpl = templates[savedList.SelectedIndex].Template;
            strokes.Clear();
            strokes.AddRange(tpl.ToPointStrokes());
            inkColor = Color.FromArgb(tpl.ColorArgb);
            strokeWidth = tpl.StrokeWidth;
            pad.Invalidate();
        };

        var savedLbl = new Label { Text = "Mẫu đã lưu:", Location = new Point(436, 14), AutoSize = true };
        var delTplBtn = new Button { Text = "Xoá mẫu", Location = new Point(436, 224), Width = 84, Height = 28 };
        delTplBtn.Click += (_, _) =>
        {
            if (savedList.SelectedIndex < 0 || savedList.SelectedIndex >= templates.Count) return;
            SignatureTemplateStore.Delete(templates[savedList.SelectedIndex].FilePath);
            RefreshTemplates();
        };

        var colorCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(14, 268), Width = 130 };
        colorCombo.Items.AddRange(new object[] { "Xanh mực ký", "Đen", "Đỏ dấu" });
        colorCombo.SelectedIndex = 0;
        colorCombo.SelectedIndexChanged += (_, _) =>
        {
            inkColor = colorCombo.SelectedIndex switch
            {
                1 => Color.FromArgb(17, 24, 39),
                2 => Color.FromArgb(220, 38, 38),
                _ => Color.FromArgb(29, 78, 216),
            };
            pad.Invalidate();
        };

        var clearBtn = new Button { Text = "Xoá nét", Location = new Point(154, 266), Width = 80, Height = 28 };
        clearBtn.Click += (_, _) => { strokes.Clear(); pad.Invalidate(); };

        var saveTplBtn = new Button { Text = "Lưu làm mẫu", Location = new Point(242, 266), Width = 104, Height = 28 };
        saveTplBtn.Click += (_, _) =>
        {
            if (strokes.Count == 0) return;
            string? name = PromptInput("Lưu mẫu chữ ký", "Nhập tên mẫu chữ ký:", $"Chữ ký {templates.Count + 1}");
            if (string.IsNullOrWhiteSpace(name)) return;
            SignatureTemplateStore.Save(SignatureTemplate.FromPointStrokes(name.Trim(), inkColor, strokeWidth, strokes));
            RefreshTemplates();
        };

        var okBtn = new Button { Text = "Đặt lên trang PDF", DialogResult = DialogResult.OK, Location = new Point(448, 330), Width = 164, Height = 34 };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Location = new Point(358, 330), Width = 82, Height = 34 };

        dlg.Controls.AddRange(new Control[] { pad, savedLbl, savedList, delTplBtn, colorCombo, clearBtn, saveTplBtn, okBtn, cancelBtn });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK || strokes.Count == 0) return;

        _pendingSignatureTemplate = SignatureTemplate.FromPointStrokes("Signature", inkColor, strokeWidth, strokes);
        SetAnnotationMode(AnnotationToolMode.PlaceSignature);
        _statusReadProgressLabel.Text = "Click hoặc kéo thả trên trang PDF để đặt chữ ký.";
    }

    // ---------------------------------------------------------------
    // 3. Annotation Style Dialog (Font, Size, Color, Opacity, Thickness)
    // ---------------------------------------------------------------
    private void OpenAnnotationStyleDialog()
    {
        using var dlg = new Form
        {
            Text = "Tuỳ chỉnh chữ & nét vẽ",
            Width = 360,
            Height = 350,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };

        var fontCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 312 };
        fontCombo.Items.AddRange(new object[] { "Segoe UI", "Arial", "Times New Roman", "Tahoma" });
        fontCombo.SelectedItem = _annotFontName;

        var sizeNum = new NumericUpDown { Minimum = 8, Maximum = 72, Value = (decimal)_annotFontSize, Width = 90 };
        var boldChk = new CheckBox { Text = "In đậm (Bold)", Checked = _annotFontBold, AutoSize = true };
        var italicChk = new CheckBox { Text = "In nghiêng (Italic)", Checked = _annotFontItalic, AutoSize = true };

        var strokeNum = new NumericUpDown { Minimum = 1, Maximum = 12, DecimalPlaces = 1, Increment = 0.5m, Value = (decimal)_annotStrokeWidth, Width = 90 };
        var opacityCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 312 };
        opacityCombo.Items.AddRange(new object[] { "Không tô nền (0%)", "Mờ nhẹ (25%)", "Trung bình (50%)", "Đậm (85%)" });
        opacityCombo.SelectedIndex = _annotFillOpacity switch
        {
            <= 0 => 0,
            <= 80 => 1,
            <= 160 => 2,
            _ => 3,
        };

        Color chosenStroke = _annotStrokeColor;
        var colorBtn = new Button { Text = "Chọn màu mực / viền...", Width = 180, Height = 28, BackColor = chosenStroke, ForeColor = Color.White };
        colorBtn.Click += (_, _) =>
        {
            using var cd = new ColorDialog { Color = chosenStroke, FullOpen = true };
            if (cd.ShowDialog(dlg) == DialogResult.OK)
            {
                chosenStroke = cd.Color;
                colorBtn.BackColor = chosenStroke;
            }
        };

        var okBtn = new Button { Text = "Áp dụng", DialogResult = DialogResult.OK, Width = 100, Height = 30 };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80, Height = 30 };
        var btns = new FlowLayoutPanel { Width = 312, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = new Padding(0, 12, 0, 0) };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);

        layout.Controls.Add(new Label { Text = "Font chữ (Unicode tiếng Việt):", AutoSize = true });
        layout.Controls.Add(fontCombo);
        layout.Controls.Add(new Label { Text = "Cỡ chữ (pt):", AutoSize = true });
        layout.Controls.Add(sizeNum);
        layout.Controls.Add(boldChk);
        layout.Controls.Add(italicChk);
        layout.Controls.Add(new Label { Text = "Độ dày nét vẽ (px):", AutoSize = true });
        layout.Controls.Add(strokeNum);
        layout.Controls.Add(new Label { Text = "Độ mờ nền hình khối:", AutoSize = true });
        layout.Controls.Add(opacityCombo);
        layout.Controls.Add(colorBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        _annotFontName = fontCombo.SelectedItem?.ToString() ?? "Segoe UI";
        _annotFontSize = (float)sizeNum.Value;
        _annotFontBold = boldChk.Checked;
        _annotFontItalic = italicChk.Checked;
        _annotStrokeWidth = (float)strokeNum.Value;
        _annotStrokeColor = chosenStroke;
        _annotFillColor = chosenStroke;
        _annotFillOpacity = opacityCombo.SelectedIndex switch
        {
            1 => 64,
            2 => 128,
            3 => 215,
            _ => 0,
        };
    }

    // ---------------------------------------------------------------
    // 4. Sticky Notes & Sidebar List
    // ---------------------------------------------------------------
    private void CreateStickyNoteAt(PointF normPt)
    {
        string? note = PromptInput("Thêm ghi chú dán", "Nhập nội dung ghi chú:", "");
        if (string.IsNullOrWhiteSpace(note)) return;

        var item = new PdfAnnotationItem
        {
            PageNumber = _selectedPage,
            Kind = AnnotationKind.StickyNote,
            Bounds = new RectangleF(normPt.X, normPt.Y, 0.025f, 0.025f),
            Text = note.Trim(),
        };
        _annotCmd.Execute(new AddAnnotationCommand(item, "Thêm ghi chú dán"), _annotations);
        _selectedAnnotId = item.Id;
        UpdateAnnotationToolbarVisuals();
        RebuildStickyNotesSidebar();
        _pageImage.Invalidate();
    }

    private void OpenStickyNoteEditor(PdfAnnotationItem note)
    {
        string? edited = PromptInput($"Ghi chú dán (Trang {note.PageNumber})", "Nội dung ghi chú:", note.Text);
        if (edited == null) return;
        string trimmed = edited.Trim();
        if (trimmed != note.Text)
        {
            _annotCmd.Execute(new EditAnnotationTextCommand(note.Id, note.Text, trimmed), _annotations);
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();
            _pageImage.Invalidate();
        }
    }

    private void RebuildStickyNotesSidebar()
    {
        if (_notesListFlow == null || _notesCard == null || _notesSectionHeader == null) return;

        _notesSectionHeader.Text = $"DANH SÁCH CHÚ THÍCH ({_annotations.Count})";

        if (_annotFilterCombo == null)
        {
            _annotFilterCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = PropertyRowWidth - 24,
                Font = new Font("Segoe UI", 8f),
                Margin = new Padding(0, 0, 0, 6),
            };
            _annotFilterCombo.Items.AddRange(new object[]
            {
                "Tất cả chú thích",
                "Ghi chú dán",
                "Chữ (Typewriter)",
                "Chữ ký & Dấu",
                "Hình khối & Đánh dấu",
                "Đo đạc & Đánh số",
            });
            _annotFilterCombo.SelectedIndex = 0;
            _annotFilterCombo.SelectedIndexChanged += (_, _) => RebuildStickyNotesSidebar();
            _toolTip.SetToolTip(_annotFilterCombo, "Lọc danh sách chú thích theo loại");
        }

        int filterIdx = _annotFilterCombo.SelectedIndex;
        var filtered = _annotations.Where(a => filterIdx switch
        {
            1 => a.Kind == AnnotationKind.StickyNote,
            2 => a.Kind == AnnotationKind.Text,
            3 => a.Kind is AnnotationKind.Signature or AnnotationKind.ImageStamp or AnnotationKind.CheckMark or AnnotationKind.CrossMark,
            4 => a.Kind is AnnotationKind.Rect or AnnotationKind.Ellipse or AnnotationKind.Line or AnnotationKind.Arrow or AnnotationKind.Underline or AnnotationKind.Strikethrough or AnnotationKind.Highlight or AnnotationKind.Ink,
            5 => a.Kind is AnnotationKind.Measure or AnnotationKind.CounterBadge,
            _ => true,
        }).OrderBy(a => a.PageNumber).ToList();

        _notesListFlow.SuspendLayout();
        _notesListFlow.Controls.Clear();
        _notesListFlow.Controls.Add(_annotFilterCombo);

        if (filtered.Count == 0)
        {
            var empty = new Label
            {
                Text = "Chưa có chú thích phù hợp.",
                AutoSize = true,
                ForeColor = MutedTextColor,
                Font = new Font("Segoe UI", 8.2f),
            };
            _notesListFlow.Controls.Add(empty);
        }
        else
        {
            foreach (var a in filtered)
            {
                string kindTag = a.Kind switch
                {
                    AnnotationKind.StickyNote => "Ghi chú",
                    AnnotationKind.Text => "Chữ",
                    AnnotationKind.Signature => "Chữ ký",
                    AnnotationKind.ImageStamp => "Dấu ảnh",
                    AnnotationKind.CheckMark => "Dấu ✓",
                    AnnotationKind.CrossMark => "Dấu ✗",
                    AnnotationKind.CounterBadge => "Số",
                    AnnotationKind.Measure => "Đo",
                    AnnotationKind.Highlight => "Highlight",
                    AnnotationKind.Ink => "Bút vẽ",
                    _ => a.Kind.ToString(),
                };
                string preview = string.IsNullOrWhiteSpace(a.Text) ? kindTag : $"{kindTag}: {a.Text.Replace("\r", " ").Replace("\n", " ")}";
                if (preview.Length > 26) preview = preview[..26] + "…";

                var row = new Panel { Width = PropertyRowWidth - 24, Height = 26, Margin = new Padding(0, 0, 0, 4) };
                var captured = a;
                var btn = new Guna2Button
                {
                    Text = $"Tr.{a.PageNumber} • {preview}",
                    Width = row.Width - 26,
                    Height = 26,
                    Location = new Point(0, 0),
                    BorderRadius = 5,
                    FillColor = UiTheme.Surface,
                    BorderThickness = 1,
                    BorderColor = BorderColor,
                    ForeColor = TextColor,
                    Font = new Font("Segoe UI", 7.8f),
                    TextAlign = HorizontalAlignment.Left,
                    Cursor = Cursors.Hand,
                };
                btn.Click += (_, _) =>
                {
                    NavigateToPage(captured.PageNumber, recordHistory: true);
                    _selectedAnnotId = captured.Id;
                    UpdateAnnotQuickBar();
                    _pageImage.Invalidate();
                };
                _toolTip.SetToolTip(btn, $"Nhảy tới Trang {a.PageNumber} và chọn chú thích này");

                var delBtn = new Guna2Button
                {
                    Text = "×",
                    Width = 24,
                    Height = 26,
                    Location = new Point(row.Width - 24, 0),
                    BorderRadius = 5,
                    FillColor = UiTheme.Surface,
                    BorderThickness = 1,
                    BorderColor = BorderColor,
                    ForeColor = MutedTextColor,
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand,
                };
                delBtn.Click += (_, _) =>
                {
                    _annotCmd.Execute(new RemoveAnnotationCommand(captured, "Xoá chú thích"), _annotations);
                    if (_selectedAnnotId == captured.Id) _selectedAnnotId = null;
                    UpdateAnnotationToolbarVisuals();
                    RebuildStickyNotesSidebar();
                    _pageImage.Invalidate();
                };
                _toolTip.SetToolTip(delBtn, "Xoá nhanh chú thích này");

                row.Controls.Add(btn);
                row.Controls.Add(delBtn);
                _notesListFlow.Controls.Add(row);
            }
        }

        _notesListFlow.ResumeLayout();
    }

    // ---------------------------------------------------------------
    // 6. Fillable AcroForms
    // ---------------------------------------------------------------
    private void OpenAcroFormFillerDialog()
    {
        if (_document == null || _filePath == null) return;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            var acro = doc.AcroForm;
            if (acro == null || acro.Fields.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "Tệp PDF này không có biểu mẫu tương tác (AcroForm).\nBạn có thể dùng công cụ \"Chèn chữ\" trên thanh Chú thích để điền trực tiếp lên trang.",
                    "Điền Form (AcroForm)",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var fields = new List<(string Name, PdfAcroField Field)>();
            void CollectFields(PdfAcroField.PdfAcroFieldCollection col)
            {
                foreach (var name in col.Names)
                {
                    var f = col[name];
                    if (f == null) continue;
                    if (f.HasKids)
                        CollectFields(f.Fields);
                    else
                        fields.Add((name, f));
                }
            }
            CollectFields(acro.Fields);

            if (fields.Count == 0)
            {
                MessageBox.Show(this, "Không tìm thấy trường nhập liệu nào trong biểu mẫu.", "Điền Form", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dlg = new Form
            {
                Text = $"Điền biểu mẫu PDF ({fields.Count} trường)",
                Width = 520,
                Height = 520,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                FormBorderStyle = FormBorderStyle.FixedDialog,
            };

            var scroll = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(14),
            };

            var applyActions = new List<Action>();

            foreach (var (name, field) in fields)
            {
                var lbl = new Label { Text = name, AutoSize = true, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Margin = new Padding(0, 6, 0, 2) };
                scroll.Controls.Add(lbl);

                if (field is PdfCheckBoxField chkField)
                {
                    var chk = new CheckBox { Text = "Đã chọn", Checked = chkField.Checked, AutoSize = true };
                    scroll.Controls.Add(chk);
                    applyActions.Add(() => chkField.Checked = chk.Checked);
                }
                else if (field is PdfComboBoxField comboField)
                {
                    var tb = new TextBox { Width = 450, Text = comboField.Value?.ToString()?.Trim('(', ')') ?? "" };
                    scroll.Controls.Add(tb);
                    applyActions.Add(() => comboField.Value = new PdfString(tb.Text));
                }
                else
                {
                    string val = (field as PdfTextField)?.Text ?? field.Value?.ToString()?.Trim('(', ')') ?? "";
                    var tb = new TextBox { Width = 450, Text = val };
                    scroll.Controls.Add(tb);
                    applyActions.Add(() =>
                    {
                        if (field is PdfTextField tf) tf.Text = tb.Text;
                        else field.Value = new PdfString(tb.Text);
                    });
                }
            }

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8) };
            var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80, Height = 30 };
            var saveBtn = new Button { Text = "Lưu biểu mẫu...", DialogResult = DialogResult.OK, Width = 130, Height = 30 };
            bottom.Controls.Add(cancelBtn);
            bottom.Controls.Add(saveBtn);

            dlg.Controls.Add(scroll);
            dlg.Controls.Add(bottom);
            dlg.AcceptButton = saveBtn;
            dlg.CancelButton = cancelBtn;
            UiTheme.StyleDialog(dlg);

            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            using var saveDlg = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu biểu mẫu PDF đã điền",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_da_dien.pdf",
            };
            if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

            foreach (var act in applyActions) act();
            acro.Elements.SetBoolean("/NeedAppearances", true);
            doc.Save(saveDlg.FileName);

            AppLogger.Info("AcroForm", $"Đã điền {fields.Count} trường form -> '{saveDlg.FileName}'");
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("AcroForm", "Điền biểu mẫu thất bại", ex);
            MessageBox.Show(this, $"Không thể xử lý biểu mẫu PDF:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 8. Snapshot / Capture Area (300 DPI -> Clipboard / PNG)
    // ---------------------------------------------------------------
    private void CaptureRegionSnapshot(RectangleF normRect)
    {
        if (_document == null) return;
        try
        {
            var sizePts = _document.PageSizes[_selectedPage - 1];
            const float dpi = 300f;
            int fullW = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
            int fullH = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));
            using var fullBmp = _document.Render(_selectedPage - 1, fullW, fullH, dpi, dpi, _rotation, PdfRenderFlags.Annotations);

            int cx = Math.Clamp((int)Math.Round(normRect.X * fullW), 0, fullW - 1);
            int cy = Math.Clamp((int)Math.Round(normRect.Y * fullH), 0, fullH - 1);
            int cw = Math.Clamp((int)Math.Round(normRect.Width * fullW), 1, fullW - cx);
            int ch = Math.Clamp((int)Math.Round(normRect.Height * fullH), 1, fullH - cy);

            using var crop = new Bitmap(cw, ch);
            using (var g = Graphics.FromImage(crop))
            {
                g.DrawImage(fullBmp, new Rectangle(0, 0, cw, ch), new Rectangle(cx, cy, cw, ch), GraphicsUnit.Pixel);
            }

            Clipboard.SetImage(crop);
            _statusReadProgressLabel.Text = $"Đã copy vùng ảnh ({cw}×{ch} px @ 300 DPI) vào Clipboard!";

            var res = MessageBox.Show(
                this,
                $"Đã sao chép vùng ảnh nét cao ({cw}×{ch} px @ 300 DPI) vào Clipboard!\nBạn có muốn lưu thêm thành tệp ảnh PNG không?",
                "Chụp vùng ảnh",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);

            if (res == DialogResult.Yes)
            {
                using var sfd = new SaveFileDialog
                {
                    Filter = "Ảnh PNG (*.png)|*.png",
                    FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_trang{_selectedPage}.png",
                };
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    crop.Save(sfd.FileName, ImageFormat.Png);
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Snapshot", "Chụp vùng ảnh thất bại", ex);
            MessageBox.Show(this, $"Không thể chụp vùng ảnh:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 7. Save & Flatten Annotations
    // ---------------------------------------------------------------
    private bool SaveAnnotationsToPdf(bool flatten)
    {
        if (_document == null || _filePath == null) return false;
        CommitInlineTextEditor();

        bool hasAnyPending = _annotations.Count > 0
            || _pendingHighlights.Values.Sum(l => l.Count) > 0
            || _pendingRedactions.Values.Sum(l => l.Count) > 0;

        if (!flatten && !hasAnyPending)
        {
            MessageBox.Show(this, "Chưa có chú thích mới nào để lưu.", "Lưu chú thích", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = flatten ? "Gộp phẳng chú thích (Flatten PDF)" : "Lưu tệp PDF kèm chú thích",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}{(flatten ? "_flatten" : "_chu_thich")}.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return false;

        try
        {
            if (flatten)
            {
                using var output = new SharpPdfDocument();
                const float dpi = 220f;

                for (int i = 0; i < _pageCount; i++)
                {
                    int pageNum = i + 1;
                    var sizePts = _document.PageSizes[i];
                    int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
                    int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));
                    using var rendered = _document.Render(i, w, h, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                    using (var g = Graphics.FromImage(rendered))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        if (_pendingHighlights.TryGetValue(pageNum, out var hlList))
                        {
                            using var hlBrush = new SolidBrush(Color.FromArgb(95, 253, 224, 71));
                            foreach (var r in hlList)
                                g.FillRectangle(hlBrush, r.X * w, r.Y * h, r.Width * w, r.Height * h);
                        }
                        if (_pendingRedactions.TryGetValue(pageNum, out var redList))
                        {
                            foreach (var r in redList)
                                AnnotationImageHelper.ApplyRedactEffect(rendered, r, _redactStyle);
                        }
                        foreach (var item in _annotations.Where(a => a.PageNumber == pageNum))
                        {
                            DrawSingleAnnotationGdi(g, item, w, h);
                        }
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

                output.Save(saveDlg.FileName);
            }
            else
            {
                using var output = new SharpPdfDocument();
                using var srcDoc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
                for (int i = 0; i < srcDoc.PageCount; i++)
                {
                    int pageNum = i + 1;
                    var pageAnnots = _annotations.Where(a => a.PageNumber == pageNum).ToList();
                    _pendingHighlights.TryGetValue(pageNum, out var hlList);
                    _pendingRedactions.TryGetValue(pageNum, out var redList);

                    if (redList != null && redList.Count > 0)
                    {
                        var sizePts = _document.PageSizes[i];
                        const float dpi = 200f;
                        int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
                        int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));
                        using var rendered = _document.Render(i, w, h, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                        foreach (var r in redList)
                            AnnotationImageHelper.ApplyRedactEffect(rendered, r, _redactStyle);
                        using var ms = new MemoryStream();
                        rendered.Save(ms, ImageFormat.Png);
                        ms.Position = 0;
                        var newPage = output.AddPage();
                        newPage.Width = XUnit.FromPoint(sizePts.Width);
                        newPage.Height = XUnit.FromPoint(sizePts.Height);
                        using var xImg = XImage.FromStream(ms);
                        using var gfx = XGraphics.FromPdfPage(newPage);
                        gfx.DrawImage(xImg, 0, 0, newPage.Width.Point, newPage.Height.Point);
                        if (hlList != null)
                        {
                            var hlBrush = new XSolidBrush(XColor.FromArgb(95, 253, 224, 71));
                            foreach (var r in hlList)
                                gfx.DrawRectangle(hlBrush, r.X * newPage.Width.Point, r.Y * newPage.Height.Point, r.Width * newPage.Width.Point, r.Height * newPage.Height.Point);
                        }
                        foreach (var item in pageAnnots)
                            DrawAnnotationToXGraphics(gfx, item, newPage.Width.Point, newPage.Height.Point);
                        continue;
                    }

                    var page = output.AddPage(srcDoc.Pages[i]);
                    if (pageAnnots.Count == 0 && (hlList == null || hlList.Count == 0)) continue;

                    double pw = page.Width.Point;
                    double ph = page.Height.Point;
                    using var pageGfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);

                    if (hlList != null)
                    {
                        var hlBrush = new XSolidBrush(XColor.FromArgb(95, 253, 224, 71));
                        foreach (var r in hlList)
                            pageGfx.DrawRectangle(hlBrush, r.X * pw, r.Y * ph, r.Width * pw, r.Height * ph);
                    }

                    foreach (var item in pageAnnots)
                    {
                        if (item.Kind == AnnotationKind.StickyNote)
                        {
                            double pdfX = item.Bounds.X * pw;
                            double pdfY = ph - (item.Bounds.Y * ph);
                            var pdfNote = new PdfTextAnnotation
                            {
                                Title = "PDF-lite Tool",
                                Subject = "Ghi chú dán",
                                Contents = item.Text,
                                Icon = PdfTextAnnotationIcon.Note,
                                Color = XColors.Gold,
                                Rectangle = new PdfSharp.Pdf.PdfRectangle(new XPoint(pdfX, pdfY - 22), new XPoint(pdfX + 22, pdfY)),
                            };
                            page.Annotations.Add(pdfNote);
                        }
                        else
                        {
                            DrawAnnotationToXGraphics(pageGfx, item, pw, ph);
                        }
                    }
                }
                output.Save(saveDlg.FileName);
            }

            _annotations.Clear();
            _annotCmd.Clear();
            _pendingHighlights.Clear();
            _pendingRedactions.Clear();
            _selectedAnnotId = null;
            AnnotationDraftStore.DeleteDraft(_filePath);
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();

            AppLogger.Info("Annotate", $"Đã {(flatten ? "gộp phẳng" : "lưu")} chú thích -> '{saveDlg.FileName}'");
            MessageBox.Show(
                this,
                $"Đã {(flatten ? "gộp phẳng" : "lưu")} chú thích thành công vào:\n{Path.GetFileName(saveDlg.FileName)}",
                flatten ? "Gộp phẳng PDF" : "Lưu chú thích",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Error("Annotate", "Lưu chú thích thất bại", ex);
            MessageBox.Show(this, $"Lưu chú thích thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private static void DrawAnnotationToXGraphics(XGraphics gfx, PdfAnnotationItem item, double pw, double ph)
    {
        double rx = item.Bounds.X * pw;
        double ry = item.Bounds.Y * ph;
        double rw = item.Bounds.Width * pw;
        double rh = item.Bounds.Height * ph;
        var stroke = XColor.FromArgb(Math.Clamp(item.ItemOpacity, 10, 255), item.StrokeColor.R, item.StrokeColor.G, item.StrokeColor.B);
        var pen = new XPen(stroke, item.StrokeWidth * 0.75);

        XGraphicsState? rotState = null;
        if (Math.Abs(item.RotationDeg) > 0.1f && CanRotateKind(item.Kind))
        {
            rotState = gfx.Save();
            double cx = rx + rw / 2.0;
            double cy = ry + rh / 2.0;
            gfx.TranslateTransform(cx, cy);
            gfx.RotateTransform(item.RotationDeg);
            gfx.TranslateTransform(-cx, -cy);
        }
        try
        {
        switch (item.Kind)
        {
            case AnnotationKind.Text:
            {
                var style = XFontStyleEx.Regular;
                if (item.Bold && item.Italic) style = XFontStyleEx.BoldItalic;
                else if (item.Bold) style = XFontStyleEx.Bold;
                else if (item.Italic) style = XFontStyleEx.Italic;

                var font = new XFont(item.FontName, item.FontSize, style);
                var brush = new XSolidBrush(stroke);
                double lineY = ry + item.FontSize * 0.9;
                foreach (var line in item.Text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
                {
                    gfx.DrawString(line, font, brush, new XPoint(rx, lineY));
                    lineY += item.FontSize * 1.25;
                }
                break;
            }
            case AnnotationKind.Ink:
            {
                if (item.Points.Count < 2) break;
                var sampled = StrokeSmoother.SampleCatmullRom(item.Points);
                var xPts = sampled.Select(p => new XPoint(p.X * pw, p.Y * ph)).ToArray();
                gfx.DrawLines(pen, xPts);
                break;
            }
            case AnnotationKind.Signature:
            {
                foreach (var s in item.Strokes)
                {
                    if (s.Count < 2) continue;
                    var sampled = StrokeSmoother.SampleCatmullRom(s);
                    var xPts = sampled.Select(p => new XPoint(rx + p.X * rw, ry + p.Y * rh)).ToArray();
                    gfx.DrawLines(pen, xPts);
                }
                break;
            }
            case AnnotationKind.Rect:
            {
                if (item.FillOpacity > 0)
                {
                    var fill = new XSolidBrush(XColor.FromArgb(item.FillOpacity, item.FillColor.R, item.FillColor.G, item.FillColor.B));
                    gfx.DrawRectangle(pen, fill, rx, ry, rw, rh);
                }
                else
                {
                    gfx.DrawRectangle(pen, rx, ry, rw, rh);
                }
                break;
            }
            case AnnotationKind.Ellipse:
            {
                if (item.FillOpacity > 0)
                {
                    var fill = new XSolidBrush(XColor.FromArgb(item.FillOpacity, item.FillColor.R, item.FillColor.G, item.FillColor.B));
                    gfx.DrawEllipse(pen, fill, rx, ry, rw, rh);
                }
                else
                {
                    gfx.DrawEllipse(pen, rx, ry, rw, rh);
                }
                break;
            }
            case AnnotationKind.Line:
            case AnnotationKind.Arrow:
            {
                if (item.Points.Count < 2) break;
                var p1 = new XPoint(item.Points[0].X * pw, item.Points[0].Y * ph);
                var p2 = new XPoint(item.Points[1].X * pw, item.Points[1].Y * ph);
                gfx.DrawLine(pen, p1, p2);
                if (item.Kind == AnnotationKind.Arrow)
                {
                    double angle = Math.Atan2(p2.Y - p1.Y, p2.X - p1.X);
                    double headLen = 8 + item.StrokeWidth * 1.4;
                    var a1 = new XPoint(p2.X - headLen * Math.Cos(angle - Math.PI / 6), p2.Y - headLen * Math.Sin(angle - Math.PI / 6));
                    var a2 = new XPoint(p2.X - headLen * Math.Cos(angle + Math.PI / 6), p2.Y - headLen * Math.Sin(angle + Math.PI / 6));
                    gfx.DrawLine(pen, p2, a1);
                    gfx.DrawLine(pen, p2, a2);
                }
                break;
            }
            case AnnotationKind.Underline:
                gfx.DrawLine(pen, rx, ry + rh, rx + rw, ry + rh);
                break;
            case AnnotationKind.Strikethrough:
                gfx.DrawLine(pen, rx, ry + rh / 2.0, rx + rw, ry + rh / 2.0);
                break;
            case AnnotationKind.StickyNote:
            {
                var bg = new XSolidBrush(XColor.FromArgb(240, 254, 240, 138));
                var border = new XPen(XColor.FromArgb(202, 138, 4), 1.0);
                var font = new XFont("Segoe UI", 8.5, XFontStyleEx.Regular);
                var textBrush = new XSolidBrush(XColors.Black);
                double boxW = Math.Min(180, pw - rx - 10);
                double boxH = 26;
                gfx.DrawRoundedRectangle(border, bg, rx, ry, Math.Max(80, boxW), boxH, 4, 4);
                gfx.DrawString(item.Text, font, textBrush, new XRect(rx + 4, ry + 4, Math.Max(72, boxW - 8), boxH - 8), XStringFormats.TopLeft);
                break;
            }
            case AnnotationKind.ImageStamp:
            {
                if (item.ImageBytes == null || item.ImageBytes.Length == 0) break;
                using var ms = new MemoryStream(item.ImageBytes);
                using var xImg = XImage.FromStream(ms);
                gfx.DrawImage(xImg, rx, ry, rw, rh);
                break;
            }
            case AnnotationKind.CounterBadge:
            {
                double d = Math.Max(16, Math.Min(rw, rh));
                var fill = new XSolidBrush(stroke);
                var ring = new XPen(XColors.White, 1.2);
                var font = new XFont("Segoe UI", d * 0.55, XFontStyleEx.Bold);
                gfx.DrawEllipse(ring, fill, rx, ry, d, d);
                gfx.DrawString(item.Text, font, XBrushes.White, new XRect(rx, ry, d, d), XStringFormats.Center);
                break;
            }
            case AnnotationKind.Measure:
            {
                if (item.Points.Count < 2) break;
                var p1 = new XPoint(item.Points[0].X * pw, item.Points[0].Y * ph);
                var p2 = new XPoint(item.Points[1].X * pw, item.Points[1].Y * ph);
                gfx.DrawLine(pen, p1, p2);
                if (!string.IsNullOrEmpty(item.Text))
                {
                    var font = new XFont("Segoe UI", 8.5, XFontStyleEx.Bold);
                    double mx = (p1.X + p2.X) / 2.0;
                    double my = (p1.Y + p2.Y) / 2.0;
                    var sz = gfx.MeasureString(item.Text, font);
                    var pill = new XRect(mx - sz.Width / 2 - 4, my - sz.Height / 2 - 2, sz.Width + 8, sz.Height + 4);
                    gfx.DrawRectangle(pen, new XSolidBrush(XColor.FromArgb(235, 255, 255, 255)), pill);
                    gfx.DrawString(item.Text, font, new XSolidBrush(stroke), pill, XStringFormats.Center);
                }
                break;
            }
            case AnnotationKind.Highlight:
            {
                var hlBrush = new XSolidBrush(XColor.FromArgb(95, item.FillColor.R, item.FillColor.G, item.FillColor.B));
                gfx.DrawRectangle(hlBrush, rx, ry, rw, rh);
                break;
            }
            case AnnotationKind.CheckMark:
            {
                var cPen = new XPen(stroke, Math.Max(1.6, item.StrokeWidth * 0.75)) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round };
                gfx.DrawLines(cPen, new[]
                {
                    new XPoint(rx + rw * 0.15, ry + rh * 0.55),
                    new XPoint(rx + rw * 0.42, ry + rh * 0.82),
                    new XPoint(rx + rw * 0.88, ry + rh * 0.18),
                });
                break;
            }
            case AnnotationKind.CrossMark:
            {
                var xPen = new XPen(stroke, Math.Max(1.6, item.StrokeWidth * 0.75)) { LineCap = XLineCap.Round };
                gfx.DrawLine(xPen, rx + rw * 0.2, ry + rh * 0.2, rx + rw * 0.8, ry + rh * 0.8);
                gfx.DrawLine(xPen, rx + rw * 0.8, ry + rh * 0.2, rx + rw * 0.2, ry + rh * 0.8);
                break;
            }
            case AnnotationKind.MeasureArea:
            {
                if (item.Points.Count < 3) break;
                var xPts = item.Points.Select(p => new XPoint(p.X * pw, p.Y * ph)).ToArray();
                var fill = new XSolidBrush(XColor.FromArgb(45, item.StrokeColor.R, item.StrokeColor.G, item.StrokeColor.B));
                gfx.DrawPolygon(pen, fill, xPts, XFillMode.Winding);
                if (!string.IsNullOrEmpty(item.Text))
                {
                    var font = new XFont("Segoe UI", 8.5, XFontStyleEx.Bold);
                    double cx = xPts.Average(p => p.X);
                    double cy = xPts.Average(p => p.Y);
                    var sz = gfx.MeasureString(item.Text, font);
                    var pill = new XRect(cx - sz.Width / 2 - 4, cy - sz.Height / 2 - 2, sz.Width + 8, sz.Height + 4);
                    gfx.DrawRectangle(pen, new XSolidBrush(XColor.FromArgb(235, 255, 255, 255)), pill);
                    gfx.DrawString(item.Text, font, new XSolidBrush(stroke), pill, XStringFormats.Center);
                }
                break;
            }
            case AnnotationKind.CustomStamp:
            {
                var bg = new XSolidBrush(XColor.FromArgb(20, item.StrokeColor.R, item.StrokeColor.G, item.StrokeColor.B));
                var boxPen = new XPen(stroke, Math.Max(1.6, item.StrokeWidth * 0.8));
                var font = new XFont("Segoe UI", Math.Max(8.5, rh * 0.28), XFontStyleEx.Bold);
                gfx.DrawRectangle(boxPen, bg, rx, ry, rw, rh);
                gfx.DrawString(item.Text, font, new XSolidBrush(stroke), new XRect(rx, ry, rw, rh), XStringFormats.Center);
                break;
            }
        }
        }
        finally
        {
            if (rotState != null) gfx.Restore(rotState);
        }
    }

    private void OpenTextSnippetsDialog()
    {
        if (_document == null) return;
        var snippets = TextSnippetStore.LoadAll();

        using var dlg = new Form
        {
            Text = "Mẫu chữ hay dùng (Text Snippets)",
            Width = 420,
            Height = 350,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
        };

        var list = new ListBox { Location = new Point(14, 14), Size = new Size(376, 170) };
        void Refresh()
        {
            list.Items.Clear();
            foreach (var s in snippets) list.Items.Add(s);
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        Refresh();

        var newTxt = new TextBox { Location = new Point(14, 194), Width = 290, PlaceholderText = "Thêm mẫu chữ mới (Họ tên, MST, STK...)" };
        var addBtn = new Button { Text = "Thêm", Location = new Point(312, 192), Width = 78, Height = 26 };
        addBtn.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(newTxt.Text)) return;
            snippets.Add(newTxt.Text.Trim());
            TextSnippetStore.SaveAll(snippets);
            newTxt.Clear();
            Refresh();
        };

        var delBtn = new Button { Text = "Xoá mẫu", Location = new Point(14, 228), Width = 84, Height = 28 };
        delBtn.Click += (_, _) =>
        {
            if (list.SelectedIndex < 0 || list.SelectedIndex >= snippets.Count) return;
            snippets.RemoveAt(list.SelectedIndex);
            TextSnippetStore.SaveAll(snippets);
            Refresh();
        };

        var okBtn = new Button { Text = "Chèn lên trang", DialogResult = DialogResult.OK, Location = new Point(268, 270), Width = 122, Height = 32 };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Location = new Point(180, 270), Width = 80, Height = 32 };

        dlg.Controls.AddRange(new Control[] { list, newTxt, addBtn, delBtn, okBtn, cancelBtn });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK || list.SelectedIndex < 0 || list.SelectedIndex >= snippets.Count) return;
        SetAnnotationMode(AnnotationToolMode.None);
        _pendingQuickStampText = snippets[list.SelectedIndex];
        _pageImage.Cursor = Cursors.Cross;
        _statusReadProgressLabel.Text = $"Click lên trang PDF để chèn: \"{_pendingQuickStampText}\"";
    }

    private void OpenSearchAndBatchMarkDialog()
    {
        if (_document == null) return;

        using var dlg = new Form
        {
            Text = "Tìm & Che mờ / Highlight hàng loạt",
            Width = 420,
            Height = 250,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };
        var queryBox = new TextBox { Width = 372, PlaceholderText = "Nhập từ khoá cần tìm trên toàn bộ các trang..." };
        var matchCaseChk = new CheckBox { Text = "Phân biệt chữ HOA / thường", AutoSize = true };
        var wholeWordChk = new CheckBox { Text = "Chỉ khớp nguyên từ", AutoSize = true };

        var actionCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 372 };
        actionCombo.Items.AddRange(new object[]
        {
            "Che mờ tất cả kết quả (theo kiểu Che mờ hiện tại)",
            "Highlight vàng tất cả kết quả",
        });
        actionCombo.SelectedIndex = 0;

        var btns = new FlowLayoutPanel { Width = 372, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80, Height = 30 };
        var okBtn = new Button { Text = "Tìm & Áp dụng", DialogResult = DialogResult.OK, Width = 128, Height = 30 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);

        layout.Controls.Add(new Label { Text = "Từ khoá:", AutoSize = true });
        layout.Controls.Add(queryBox);
        layout.Controls.Add(matchCaseChk);
        layout.Controls.Add(wholeWordChk);
        layout.Controls.Add(new Label { Text = "Hành động:", AutoSize = true, Margin = new Padding(0, 6, 0, 2) });
        layout.Controls.Add(actionCombo);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(queryBox.Text)) return;

        try
        {
            var matches = _document.Search(queryBox.Text.Trim(), matchCaseChk.Checked, wholeWordChk.Checked);
            if (matches == null || matches.Items.Count == 0)
            {
                MessageBox.Show(this, $"Không tìm thấy \"{queryBox.Text.Trim()}\" trong tài liệu.", "Tìm & Đánh dấu", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool isHighlight = actionCombo.SelectedIndex == 1;
            int count = 0;
            int firstPage = -1;

            foreach (var m in matches.Items)
            {
                var rects = _document.GetTextBounds(m.TextSpan);
                if (rects == null) continue;
                foreach (var pr in rects)
                {
                    if (!pr.IsValid) continue;
                    int pageNum = pr.Page + 1;
                    if (pageNum < 1 || pageNum > _pageCount) continue;
                    var sz = _document.PageSizes[pr.Page];
                    float x1 = Math.Min(pr.Bounds.Left, pr.Bounds.Right) / sz.Width;
                    float x2 = Math.Max(pr.Bounds.Left, pr.Bounds.Right) / sz.Width;
                    float y1 = (sz.Height - Math.Max(pr.Bounds.Top, pr.Bounds.Bottom)) / sz.Height;
                    float y2 = (sz.Height - Math.Min(pr.Bounds.Top, pr.Bounds.Bottom)) / sz.Height;
                    var norm = new RectangleF(x1, y1, Math.Max(0.004f, x2 - x1), Math.Max(0.004f, y2 - y1));

                    if (firstPage < 0) firstPage = pageNum;
                    if (isHighlight)
                    {
                        var hl = new PdfAnnotationItem
                        {
                            PageNumber = pageNum,
                            Kind = AnnotationKind.Highlight,
                            Bounds = norm,
                            FillColor = Color.FromArgb(253, 224, 71),
                            StrokeColor = Color.FromArgb(253, 224, 71),
                            FillOpacity = 95,
                        };
                        _annotCmd.Execute(new AddAnnotationCommand(hl, $"Highlight \"{queryBox.Text.Trim()}\""), _annotations);
                    }
                    else
                    {
                        if (!_pendingRedactions.TryGetValue(pageNum, out var list))
                        {
                            list = new List<RectangleF>();
                            _pendingRedactions[pageNum] = list;
                        }
                        list.Add(norm);
                    }
                    count++;
                }
            }

            if (firstPage > 0) NavigateToPage(firstPage, recordHistory: true);
            UpdateAnnotationToolbarVisuals();
            RebuildStickyNotesSidebar();
            _pageImage.Invalidate();

            MessageBox.Show(
                this,
                $"Đã {(isHighlight ? "highlight" : "đánh dấu che mờ")} {count} vị trí khớp \"{queryBox.Text.Trim()}\".\n{(isHighlight ? "Bấm \"Lưu chú thích\" để ghi ra PDF." : "Bấm \"Lưu chú thích\" hoặc \"Gộp phẳng\" để xoá vĩnh viễn dữ liệu bên dưới.")}",
                "Tìm & Đánh dấu hàng loạt",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Tìm kiếm thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
