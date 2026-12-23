using System.Diagnostics;
using System.Text.Json;
using Guna.UI2.WinForms;
using PdfiumViewer;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 1. Nhớ vị trí đọc & mức zoom của từng file (reading_state.json)
    // ---------------------------------------------------------------
    private sealed class FileReadingState
    {
        public int Page { get; set; } = 1;
        public float Zoom { get; set; } = 1f;
        public ReaderViewMode ViewMode { get; set; } = ReaderViewMode.SinglePage;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
    }

    private static readonly string ReadingStatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "reading_state.json");
    private Dictionary<string, FileReadingState> _readingStates = new(StringComparer.OrdinalIgnoreCase);
    private bool _readingStatesLoaded;

    private void EnsureReadingStatesLoaded()
    {
        if (_readingStatesLoaded) return;
        _readingStatesLoaded = true;
        try
        {
            if (File.Exists(ReadingStatePath))
            {
                var json = File.ReadAllText(ReadingStatePath);
                var data = JsonSerializer.Deserialize<Dictionary<string, FileReadingState>>(json);
                if (data != null)
                {
                    _readingStates = new Dictionary<string, FileReadingState>(data, StringComparer.OrdinalIgnoreCase);
                }
            }
        }
        catch
        {
            _readingStates = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private bool TryApplySavedReadingState(string filePath)
    {
        EnsureReadingStatesLoaded();
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        var key = Path.GetFullPath(filePath);
        if (!_readingStates.TryGetValue(key, out var st)) return false;

        _selectedPage = Math.Clamp(st.Page, 1, Math.Max(1, _pageCount));
        _zoom = Math.Clamp(st.Zoom, MinZoom, MaxZoom);
        _viewMode = st.ViewMode;
        return true;
    }

    private void SaveCurrentFileReadingState()
    {
        if (_document == null || string.IsNullOrWhiteSpace(_filePath) || _pageCount <= 0) return;
        EnsureReadingStatesLoaded();
        try
        {
            var key = Path.GetFullPath(_filePath);
            _readingStates[key] = new FileReadingState
            {
                Page = Math.Clamp(_selectedPage, 1, _pageCount),
                Zoom = Math.Clamp(_zoom, MinZoom, MaxZoom),
                ViewMode = _viewMode,
                UpdatedAt = DateTime.Now,
            };

            if (_readingStates.Count > 200)
            {
                var oldest = _readingStates.OrderBy(kv => kv.Value.UpdatedAt).Take(_readingStates.Count - 200).Select(kv => kv.Key).ToList();
                foreach (var k in oldest) _readingStates.Remove(k);
            }

            var dir = Path.GetDirectoryName(ReadingStatePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ReadingStatePath, JsonSerializer.Serialize(_readingStates, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Best effort
        }
    }

    // ---------------------------------------------------------------
    // 2. Công cụ Bàn tay kéo trang (Pan / Hand Tool)
    // ---------------------------------------------------------------
    private bool _handPanMode;
    private bool _isPanning;
    private Point _panLastScreen;
    private Point _panStartScreen;

    private void ToggleHandPanMode()
    {
        _handPanMode = !_handPanMode;
        if (_handPanMode)
        {
            if (_highlightMode) ToggleHighlightMode();
            if (_redactMode) ToggleRedactMode();
        }
        UpdateHandPanButtonStyle();
    }

    private void UpdateHandPanButtonStyle()
    {
        if (_navToolsDropdownBtn == null) return;
        _navToolsDropdownBtn.FillColor = _handPanMode ? UiTheme.AccentSoft : RibbonBgColor;
        _navToolsDropdownBtn.BorderColor = _handPanMode ? UiTheme.AccentBorder : RibbonBgColor;
        _navToolsDropdownBtn.ForeColor = _handPanMode ? AccentColor : RowLabelColor;
    }

    private bool CanStartPan(MouseEventArgs e)
    {
        if (_document == null) return false;
        if (e.Button == MouseButtons.Middle) return true;
        if (e.Button == MouseButtons.Left && !_highlightMode && !_redactMode && (ModifierKeys & Keys.Alt) != Keys.Alt)
        {
            return _handPanMode || (_viewMode != ReaderViewMode.ContinuousScroll && _viewerHost.AutoScroll);
        }
        return false;
    }

    private bool TryBeginPan(Control ctrl, MouseEventArgs e)
    {
        if (!CanStartPan(e)) return false;
        _isPanning = true;
        _panLastScreen = ctrl.PointToScreen(e.Location);
        _panStartScreen = _panLastScreen;
        ctrl.Capture = true;
        ctrl.Cursor = Cursors.SizeAll;
        return true;
    }

    private bool TryMovePan(Control ctrl, MouseEventArgs e)
    {
        if (!_isPanning) return false;
        var cur = ctrl.PointToScreen(e.Location);
        int dx = cur.X - _panLastScreen.X;
        int dy = cur.Y - _panLastScreen.Y;
        _panLastScreen = cur;

        if (_viewMode == ReaderViewMode.ContinuousScroll)
        {
            _continuousCanvas.PanBy(-dx, -dy);
        }
        else if (_viewerHost.AutoScroll)
        {
            int nextX = Math.Max(0, -_viewerHost.AutoScrollPosition.X - dx);
            int nextY = Math.Max(0, -_viewerHost.AutoScrollPosition.Y - dy);
            _viewerHost.AutoScrollPosition = new Point(nextX, nextY);
        }
        return true;
    }

    private bool TryEndPan(Control ctrl, MouseEventArgs e, int pageNumber, Size pixelSize, Point? overrideLocalPt = null)
    {
        if (!_isPanning) return false;
        _isPanning = false;
        ctrl.Capture = false;
        ctrl.Cursor = _handPanMode ? Cursors.Hand : Cursors.Default;

        var endScreen = ctrl.PointToScreen(e.Location);
        bool wasClick = Math.Abs(endScreen.X - _panStartScreen.X) < 5 && Math.Abs(endScreen.Y - _panStartScreen.Y) < 5;
        if (wasClick && e.Button == MouseButtons.Left)
        {
            if (TryActivatePdfLink(pageNumber, pixelSize, overrideLocalPt ?? e.Location)) return true;
            if (_isFullscreen && _selectedPage < _pageCount) StepPage(1);
        }
        return true;
    }

    // ---------------------------------------------------------------
    // 3. Tự động cuộn (Auto-Scroll / Teleprompter - Shift+Space)
    // ---------------------------------------------------------------
    private bool _autoScrollActive;
    private float _autoScrollSpeed = 1f; // 0.5x, 1x, 2x, 3x
    private System.Windows.Forms.Timer _autoScrollTimer = null!;
    private Guna2Panel _autoScrollBar = null!;
    private Label _autoScrollSpeedLabel = null!;

    private void InitializeReaderUxPlusControls()
    {
        _autoScrollTimer = new System.Windows.Forms.Timer { Interval = 45 };
        _autoScrollTimer.Tick += (_, _) =>
        {
            if (!_autoScrollActive || _document == null)
            {
                StopAutoScroll();
                return;
            }
            if (_viewMode == ReaderViewMode.ContinuousScroll)
            {
                int px = Math.Max(1, (int)Math.Round(2f * _autoScrollSpeed));
                if (!_continuousCanvas.ScrollDownPixels(px))
                {
                    StopAutoScroll();
                }
            }
        };

        _autoScrollBar = new Guna2Panel
        {
            Size = new Size(268, 36),
            BorderRadius = 10,
            FillColor = Color.FromArgb(232, 30, 34, 46),
            BorderColor = Color.FromArgb(75, 255, 255, 255),
            BorderThickness = 1,
            Visible = false,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 10 },
        };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(8, 4, 6, 4),
        };
        Guna2Button MakeSpeedBtn(string text, string tip) => new()
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(30, 26),
            Height = 26,
            BorderRadius = 6,
            FillColor = Color.Transparent,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
            HoverState = { FillColor = Color.FromArgb(50, 255, 255, 255) },
            Margin = new Padding(2, 0, 2, 0),
            Cursor = Cursors.Hand,
        };
        var slowerBtn = MakeSpeedBtn("−", "Giảm tốc độ cuộn");
        slowerBtn.Click += (_, _) => ChangeAutoScrollSpeed(-0.5f);
        _autoScrollSpeedLabel = new Label
        {
            Text = "Tự cuộn 1.0x",
            AutoSize = false,
            Size = new Size(88, 26),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = ColorTranslator.FromHtml("#E2E8F0"),
            Font = new Font("Segoe UI", 8.25f, FontStyle.Bold),
            BackColor = Color.Transparent,
        };
        var fasterBtn = MakeSpeedBtn("+", "Tăng tốc độ cuộn");
        fasterBtn.Click += (_, _) => ChangeAutoScrollSpeed(0.5f);
        var stopBtn = MakeSpeedBtn("Dừng", "Dừng tự cuộn (Shift+Space)");
        stopBtn.ForeColor = ColorTranslator.FromHtml("#FCA5A5");
        stopBtn.Click += (_, _) => StopAutoScroll();

        flow.Controls.AddRange(new Control[] { slowerBtn, _autoScrollSpeedLabel, fasterBtn, stopBtn });
        _autoScrollBar.Controls.Add(flow);
        _viewerHost.Controls.Add(_autoScrollBar);

        InitializeSplitViewControls();
    }

    private void ToggleAutoScroll()
    {
        if (_document == null) return;
        if (_autoScrollActive)
        {
            StopAutoScroll();
            return;
        }
        if (_viewMode != ReaderViewMode.ContinuousScroll)
        {
            SetViewMode(ReaderViewMode.ContinuousScroll);
        }
        _autoScrollActive = true;
        _autoScrollBar.Visible = true;
        PositionAutoScrollBar();
        _autoScrollBar.BringToFront();
        _autoScrollTimer.Start();
        UpdateAutoScrollButtonStyle();
    }

    private void StopAutoScroll()
    {
        _autoScrollActive = false;
        _autoScrollTimer?.Stop();
        if (_autoScrollBar != null) _autoScrollBar.Visible = false;
        UpdateAutoScrollButtonStyle();
    }

    private void ChangeAutoScrollSpeed(float delta)
    {
        _autoScrollSpeed = Math.Clamp(_autoScrollSpeed + delta, 0.5f, 4f);
        _autoScrollSpeedLabel.Text = $"Tự cuộn {_autoScrollSpeed:0.0}x";
    }

    private void PositionAutoScrollBar()
    {
        if (_autoScrollBar == null) return;
        _autoScrollBar.Left = Math.Max(8, _viewerHost.ClientSize.Width - _autoScrollBar.Width - 28);
        _autoScrollBar.Top = Math.Max(8, _viewerHost.ClientSize.Height - _autoScrollBar.Height - 24);
    }

    private void UpdateAutoScrollButtonStyle()
    {
        UpdateViewModeButtons();
    }

    // ---------------------------------------------------------------
    // 4. Tô sáng vùng từ khóa tìm kiếm trực tiếp trên trang (Ctrl+F)
    // ---------------------------------------------------------------
    private readonly Dictionary<int, List<(RectangleF PdfBounds, bool IsCurrent)>> _searchBoundsByPage = new();

    private void RebuildSearchHighlightBounds()
    {
        _searchBoundsByPage.Clear();
        if (_document == null || _searchMatches.Count == 0)
        {
            InvalidateActiveViewer();
            return;
        }

        for (int i = 0; i < _searchMatches.Count; i++)
        {
            var m = _searchMatches[i];
            bool isCurrent = i == _searchMatchIndex;
            try
            {
                var rects = _document.GetTextBounds(m.TextSpan);
                if (rects == null) continue;
                foreach (var pr in rects)
                {
                    if (!pr.IsValid) continue;
                    int pageNum = pr.Page + 1;
                    if (!_searchBoundsByPage.TryGetValue(pageNum, out var list))
                    {
                        list = new List<(RectangleF, bool)>();
                        _searchBoundsByPage[pageNum] = list;
                    }
                    list.Add((pr.Bounds, isCurrent));
                }
            }
            catch
            {
                // Bỏ qua nếu span không lấy được bounds
            }
        }
        InvalidateActiveViewer();
    }

    private void ClearSearchHighlightBounds()
    {
        _searchBoundsByPage.Clear();
        InvalidateActiveViewer();
    }

    private void InvalidateActiveViewer()
    {
        _pageImage?.Invalidate();
        _secondPageImage?.Invalidate();
        _continuousCanvas?.Invalidate();
    }

    private RectangleF PdfBoundsToPixelRect(int pageNumber, RectangleF pdfBounds, Size pixelSize)
    {
        if (_document == null || pageNumber < 1 || pageNumber > _pageCount || pixelSize.Width <= 0 || pixelSize.Height <= 0)
            return RectangleF.Empty;

        var sizePts = _document.PageSizes[pageNumber - 1];
        float pw = sizePts.Width;
        float ph = sizePts.Height;
        if (pw <= 0 || ph <= 0) return RectangleF.Empty;

        float x1 = Math.Min(pdfBounds.Left, pdfBounds.Right) / pw;
        float x2 = Math.Max(pdfBounds.Left, pdfBounds.Right) / pw;
        // PDF coordinate origin is bottom-left; top-left Y is (ph - y)
        float yTop = (ph - Math.Max(pdfBounds.Top, pdfBounds.Bottom)) / ph;
        float yBot = (ph - Math.Min(pdfBounds.Top, pdfBounds.Bottom)) / ph;

        (float nx1, float ny1, float nx2, float ny2) = _rotation switch
        {
            PdfRotation.Rotate90 => (1f - yBot, x1, 1f - yTop, x2),
            PdfRotation.Rotate180 => (1f - x2, 1f - yBot, 1f - x1, 1f - yTop),
            PdfRotation.Rotate270 => (yTop, 1f - x2, yBot, 1f - x1),
            _ => (x1, yTop, x2, yBot),
        };

        return new RectangleF(
            nx1 * pixelSize.Width,
            ny1 * pixelSize.Height,
            Math.Max(2f, (nx2 - nx1) * pixelSize.Width),
            Math.Max(2f, (ny2 - ny1) * pixelSize.Height));
    }

    private void DrawSearchHighlightsForPage(Graphics g, int pageNumber, Size pixelSize, int offsetX = 0, int offsetY = 0)
    {
        if (!_searchBoundsByPage.TryGetValue(pageNumber, out var items) || items.Count == 0) return;

        using var otherFill = new SolidBrush(Color.FromArgb(95, 253, 224, 71));
        using var curFill = new SolidBrush(Color.FromArgb(145, 249, 115, 22));
        using var curPen = new Pen(Color.FromArgb(220, 234, 88, 12), 1.5f);

        foreach (var (pdfBounds, isCurrent) in items)
        {
            var r = PdfBoundsToPixelRect(pageNumber, pdfBounds, pixelSize);
            if (r.IsEmpty) continue;
            r.Offset(offsetX, offsetY);
            if (isCurrent)
            {
                g.FillRectangle(curFill, r);
                g.DrawRectangle(curPen, r.X, r.Y, r.Width, r.Height);
            }
            else
            {
                g.FillRectangle(otherFill, r);
            }
        }
    }

    // ---------------------------------------------------------------
    // 5. Click vào liên kết nội bộ / URL trong PDF (PdfPageLinks)
    // ---------------------------------------------------------------
    private readonly Dictionary<(int Page, int W, int H), IList<PdfPageLink>> _pageLinksCache = new();

    private void ClearPageLinksCache() => _pageLinksCache.Clear();

    private IList<PdfPageLink> GetOrFetchPageLinks(int pageNumber, Size pixelSize)
    {
        if (_document == null || pageNumber < 1 || pageNumber > _pageCount || pixelSize.Width <= 0 || pixelSize.Height <= 0)
            return Array.Empty<PdfPageLink>();

        var key = (pageNumber, pixelSize.Width, pixelSize.Height);
        if (_pageLinksCache.TryGetValue(key, out var cached)) return cached;

        try
        {
            var links = _document.GetPageLinks(pageNumber - 1, pixelSize)?.Links ?? Array.Empty<PdfPageLink>();
            if (_pageLinksCache.Count > 30) _pageLinksCache.Clear();
            _pageLinksCache[key] = links;
            return links;
        }
        catch
        {
            return Array.Empty<PdfPageLink>();
        }
    }

    private PdfPageLink? FindLinkAtPoint(int pageNumber, Size pixelSize, Point clientPt)
    {
        var links = GetOrFetchPageLinks(pageNumber, pixelSize);
        foreach (var link in links)
        {
            if (link.Bounds.Contains(clientPt)) return link;
        }
        return null;
    }

    private bool TryActivatePdfLink(int pageNumber, Size pixelSize, Point clientPt)
    {
        var link = FindLinkAtPoint(pageNumber, pixelSize, clientPt);
        if (link == null) return false;

        if (link.TargetPage.HasValue)
        {
            int target = link.TargetPage.Value + 1;
            if (target >= 1 && target <= _pageCount)
            {
                NavigateToPage(target, recordHistory: true);
                return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(link.Uri))
        {
            if (Uri.TryCreate(link.Uri, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeMailto))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                    return true;
                }
                catch
                {
                    // Bỏ qua nếu hệ thống không mở được URL
                }
            }
        }
        return false;
    }

    // ---------------------------------------------------------------
    // 6. Chia đôi khung nhìn đối chiếu (Split View cùng tài liệu)
    // ---------------------------------------------------------------
    private bool _splitViewActive;
    private int _splitPage = 1;
    private float _splitZoom = 0.9f;
    private Panel _splitPaneHost = null!;
    private Panel _splitToolbar = null!;
    private Panel _splitScrollPanel = null!;
    private Guna2Panel _splitPageFrame = null!;
    private PictureBox _splitPageImage = null!;
    private Label _splitPageLabel = null!;

    private void InitializeSplitViewControls()
    {
        _splitPaneHost = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 280,
            BackColor = ViewerBgColor,
            Visible = false,
        };
        var topSep = new Panel { Dock = DockStyle.Top, Height = 3, BackColor = BorderColor };

        _splitToolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = UiTheme.Surface,
            Padding = new Padding(10, 3, 10, 3),
        };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
        };
        Guna2Button MakeSplitBtn(string text, string tip)
        {
            var b = new Guna2Button
            {
                Text = text,
                AutoSize = true,
                MinimumSize = new Size(26, 22),
                Height = 22,
                BorderRadius = 5,
                FillColor = UiTheme.SurfaceAlt,
                ForeColor = TextColor,
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                HoverState = { FillColor = UiTheme.HoverFill },
                Margin = new Padding(0, 0, 4, 0),
                Cursor = Cursors.Hand,
            };
            _toolTip.SetToolTip(b, tip);
            return b;
        }
        var titleLbl = new Label
        {
            Text = "Khung đối chiếu:",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.25f, FontStyle.Bold),
            Margin = new Padding(0, 3, 8, 0),
        };
        var prevBtn = MakeSplitBtn("◀", "Trang trước (khung đối chiếu)");
        prevBtn.Click += (_, _) => SetSplitViewPage(_splitPage - 1);
        _splitPageLabel = new Label
        {
            Text = "1 / 1",
            AutoSize = true,
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 8.25f, FontStyle.Bold),
            Margin = new Padding(2, 3, 6, 0),
        };
        var nextBtn = MakeSplitBtn("▶", "Trang sau (khung đối chiếu)");
        nextBtn.Click += (_, _) => SetSplitViewPage(_splitPage + 1);
        var zoomOutBtn = MakeSplitBtn("−", "Thu nhỏ khung đối chiếu");
        zoomOutBtn.Click += (_, _) => { _splitZoom = Math.Clamp(_splitZoom - 0.1f, MinZoom, MaxZoom); RenderSplitViewPage(); };
        var zoomInBtn = MakeSplitBtn("+", "Phóng to khung đối chiếu");
        zoomInBtn.Click += (_, _) => { _splitZoom = Math.Clamp(_splitZoom + 0.1f, MinZoom, MaxZoom); RenderSplitViewPage(); };
        var syncBtn = MakeSplitBtn("Lấy trang đang xem", "Đồng bộ tới trang chính hiện tại");
        syncBtn.Click += (_, _) => SetSplitViewPage(_selectedPage);
        _splitSyncBtn = MakeSplitBtn("Đồng bộ cuộn", "Tự động cuộn khung đối chiếu theo trang chính");
        _splitSyncBtn.Click += (_, _) => ToggleSplitSyncScroll();

        var closeBtn = MakeSplitBtn("✕ Đóng", "Đóng khung đối chiếu (Ctrl+\\)");
        closeBtn.Dock = DockStyle.Right;
        closeBtn.ForeColor = Color.IndianRed;
        closeBtn.Click += (_, _) => ToggleSplitView();

        flow.Controls.AddRange(new Control[] { titleLbl, prevBtn, _splitPageLabel, nextBtn, zoomOutBtn, zoomInBtn, syncBtn, _splitSyncBtn });
        _splitToolbar.Controls.Add(flow);
        _splitToolbar.Controls.Add(closeBtn);

        _splitScrollPanel = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = ViewerBgColor,
        };
        _splitPageFrame = new Guna2Panel
        {
            FillColor = Color.White,
            BackColor = Color.White,
            BorderThickness = 0,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 8 },
        };
        _splitPageImage = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.StretchImage };
        _splitPageFrame.Controls.Add(_splitPageImage);
        _splitScrollPanel.Controls.Add(_splitPageFrame);
        _splitScrollPanel.Resize += (_, _) => CenterSplitPage();

        _splitPaneHost.Controls.Add(_splitScrollPanel);
        _splitPaneHost.Controls.Add(_splitToolbar);
        _splitPaneHost.Controls.Add(topSep);
        _viewerHost.Parent?.Controls.Add(_splitPaneHost);
    }

    private void ToggleSplitView()
    {
        if (_document == null) return;
        _splitViewActive = !_splitViewActive;
        if (_splitPaneHost.Parent == null && _viewerHost.Parent != null)
        {
            _viewerHost.Parent.Controls.Add(_splitPaneHost);
        }

        if (_splitViewActive)
        {
            _splitPaneHost.Height = Math.Max(220, (_viewerHost.Parent?.ClientSize.Height ?? 600) / 2 - 20);
            _splitPaneHost.Visible = true;
            _splitPage = Math.Clamp(_selectedPage, 1, _pageCount);
            RenderSplitViewPage();
        }
        else
        {
            _splitPaneHost.Visible = false;
        }
        UpdateSplitViewButtonStyle();
        CenterViewerContent();
    }

    private void SetSplitViewPage(int page)
    {
        if (_document == null || _pageCount <= 0) return;
        _splitPage = Math.Clamp(page, 1, _pageCount);
        RenderSplitViewPage();
    }

    private void RenderSplitViewPage()
    {
        if (!_splitViewActive || _document == null || _pageCount <= 0) return;
        _splitPage = Math.Clamp(_splitPage, 1, _pageCount);
        _splitPageLabel.Text = $"{_splitPage} / {_pageCount}";

        var idx = _splitPage - 1;
        var sizePts = _document.PageSizes[idx];
        float dpi = BaseDpi * _splitZoom;
        int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
        int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));

        var oldImg = _splitPageImage.Image;
        var rendered = _document.Render(idx, w, h, dpi, dpi, _rotation, PdfRenderFlags.Annotations);
        _splitPageImage.Image = ApplyActiveColorFilter(rendered);
        oldImg?.Dispose();
        _splitPageFrame.Size = new Size(w, h);
        CenterSplitPage();
    }

    private void CenterSplitPage()
    {
        if (_splitScrollPanel == null || _splitPageFrame == null) return;
        int scrollX = _splitScrollPanel.AutoScrollPosition.X;
        int scrollY = _splitScrollPanel.AutoScrollPosition.Y;
        _splitPageFrame.Left = Math.Max(16, (_splitScrollPanel.ClientSize.Width - _splitPageFrame.Width) / 2) + scrollX;
        _splitPageFrame.Top = Math.Max(12, (_splitScrollPanel.ClientSize.Height - _splitPageFrame.Height) / 2) + scrollY;
    }

    private void UpdateSplitViewButtonStyle()
    {
        UpdateViewModeButtons();
    }
}
