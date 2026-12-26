using System.Drawing.Drawing2D;
using System.Text.Json;
using Guna.UI2.WinForms;
using PdfiumViewer;

namespace PdfLiteTool;

public partial class MainForm
{
    private enum ReaderViewMode
    {
        SinglePage,
        TwoPage,
        ContinuousScroll,
    }

    private enum LeftSidebarTab
    {
        Thumbnails,
        Outline,
        Bookmarks,
    }

    private sealed class CustomBookmarkItem
    {
        public int Page { get; set; }
        public string Note { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    private sealed class ContinuousPdfCanvas : Control
    {
        private readonly MainForm _owner;
        private readonly VScrollBar _vScroll;
        private readonly HScrollBar _hScroll;
        private readonly Dictionary<int, Image> _pageCache = new();
        private readonly LinkedList<int> _lruOrder = new();
        private const int MaxCachedPages = 10;
        private const int PageGap = 16;
        private const int OuterPadding = 16;

        private readonly List<Rectangle> _pageRects = new();
        private int _totalHeight;
        private int _maxWidth;
        private int _scrollX;
        private int _scrollY;
        private bool _updatingScroll;

        private bool _isMarquee;
        private Point _marqueeStart;
        private Rectangle _marqueeRect;

        public ContinuousPdfCanvas(MainForm owner)
        {
            _owner = owner;
            SetStyle(ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.UserPaint
                   | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw, true);

            _vScroll = new VScrollBar { Dock = DockStyle.Right, Visible = false };
            _hScroll = new HScrollBar { Dock = DockStyle.Bottom, Visible = false };
            _vScroll.Scroll += (_, e) =>
            {
                if (_updatingScroll) return;
                _scrollY = e.NewValue;
                Invalidate();
                _owner.OnContinuousViewportChanged();
            };
            _hScroll.Scroll += (_, e) =>
            {
                if (_updatingScroll) return;
                _scrollX = e.NewValue;
                Invalidate();
            };

            Controls.Add(_vScroll);
            Controls.Add(_hScroll);
        }

        private Size ViewportSize => new(
            Math.Max(1, ClientSize.Width - (_vScroll.Visible ? _vScroll.Width : 0)),
            Math.Max(1, ClientSize.Height - (_hScroll.Visible ? _hScroll.Height : 0)));

        public void ClearCache()
        {
            foreach (var bmp in _pageCache.Values) bmp.Dispose();
            _pageCache.Clear();
            _lruOrder.Clear();
        }

        public void RebuildLayout(bool resetScroll = false)
        {
            _pageRects.Clear();
            _totalHeight = OuterPadding;
            _maxWidth = 0;

            if (_owner._document == null || _owner._pageCount <= 0)
            {
                _scrollX = 0;
                _scrollY = 0;
                UpdateScrollBars();
                Invalidate();
                return;
            }

            float dpi = BaseDpi * _owner._zoom;
            bool swapped = _owner._rotation == PdfRotation.Rotate90 || _owner._rotation == PdfRotation.Rotate270;

            for (int i = 0; i < _owner._pageCount; i++)
            {
                var sizePts = _owner._document.PageSizes[i];
                float wPts = swapped ? sizePts.Height : sizePts.Width;
                float hPts = swapped ? sizePts.Width : sizePts.Height;
                if (_owner._trimMarginsMode)
                {
                    var norm = _owner.GetNormalizedContentBounds(i);
                    wPts *= norm.Width;
                    hPts *= norm.Height;
                }
                int w = Math.Max(1, (int)Math.Round(wPts / 72f * dpi));
                int h = Math.Max(1, (int)Math.Round(hPts / 72f * dpi));

                _pageRects.Add(new Rectangle(0, _totalHeight, w, h));
                _totalHeight += h + PageGap;
                if (w > _maxWidth) _maxWidth = w;
            }

            _totalHeight = Math.Max(OuterPadding * 2, _totalHeight - PageGap + OuterPadding);
            if (resetScroll)
            {
                _scrollX = 0;
                _scrollY = 0;
            }

            UpdateScrollBars();
            Invalidate();
        }

        public void ScrollToPage(int pageNumber)
        {
            if (pageNumber < 1 || pageNumber > _pageRects.Count) return;
            int targetY = Math.Max(0, _pageRects[pageNumber - 1].Top - OuterPadding);
            int maxY = Math.Max(0, _totalHeight - ViewportSize.Height);
            _scrollY = Math.Clamp(targetY, 0, maxY);
            SyncScrollBarValues();
            Invalidate();
        }

        public void ScrollByDelta(int delta)
        {
            if (!_vScroll.Visible) return;
            int step = Math.Max(120, SystemInformation.MouseWheelScrollLines * 42);
            int maxY = Math.Max(0, _totalHeight - ViewportSize.Height);
            _scrollY = Math.Clamp(_scrollY + (delta < 0 ? step : -step), 0, maxY);
            SyncScrollBarValues();
            Invalidate();
            _owner.OnContinuousViewportChanged();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollByDelta(e.Delta);
        }

        public void PanBy(int dx, int dy)
        {
            var vp = ViewportSize;
            int maxX = Math.Max(0, (_maxWidth + OuterPadding * 2) - vp.Width);
            int maxY = Math.Max(0, _totalHeight - vp.Height);
            if (_hScroll.Visible) _scrollX = Math.Clamp(_scrollX + dx, 0, maxX);
            if (_vScroll.Visible) _scrollY = Math.Clamp(_scrollY + dy, 0, maxY);
            SyncScrollBarValues();
            Invalidate();
            _owner.OnContinuousViewportChanged();
        }

        public bool ScrollDownPixels(int px)
        {
            if (!_vScroll.Visible) return false;
            int maxY = Math.Max(0, _totalHeight - ViewportSize.Height);
            if (_scrollY >= maxY) return false;
            _scrollY = Math.Clamp(_scrollY + px, 0, maxY);
            SyncScrollBarValues();
            Invalidate();
            _owner.OnContinuousViewportChanged();
            return _scrollY < maxY;
        }

        public void ScrollToNormalizedPoint(int pageNumber, float normCenterX, float normCenterY)
        {
            if (pageNumber < 1 || pageNumber > _pageRects.Count) return;
            var rect = _pageRects[pageNumber - 1];
            var vp = ViewportSize;
            int pageLeft = Math.Max(OuterPadding, (vp.Width - rect.Width) / 2);

            int targetX = (int)Math.Round(pageLeft + rect.Width * normCenterX - vp.Width / 2f);
            int targetY = (int)Math.Round(rect.Top + rect.Height * normCenterY - vp.Height / 2f);

            int maxX = Math.Max(0, (_maxWidth + OuterPadding * 2) - vp.Width);
            int maxY = Math.Max(0, _totalHeight - vp.Height);
            _scrollX = Math.Clamp(targetX, 0, maxX);
            _scrollY = Math.Clamp(targetY, 0, maxY);
            SyncScrollBarValues();
            Invalidate();
            _owner.OnContinuousViewportChanged();
        }

        public int GetCurrentCenterPage()
        {
            if (_pageRects.Count == 0) return 0;
            int centerY = _scrollY + ViewportSize.Height / 2;
            for (int i = 0; i < _pageRects.Count; i++)
            {
                var r = _pageRects[i];
                if (centerY <= r.Bottom + PageGap / 2) return i + 1;
            }
            return _pageRects.Count;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollBars();
            Invalidate();
        }

        private void UpdateScrollBars()
        {
            _updatingScroll = true;
            try
            {
                int cw = Math.Max(1, ClientSize.Width);
                int ch = Math.Max(1, ClientSize.Height);
                bool needV = _totalHeight > ch;
                int availW = cw - (needV ? _vScroll.Width : 0);
                bool needH = _maxWidth + OuterPadding * 2 > availW;
                int availH = ch - (needH ? _hScroll.Height : 0);
                if (!needV && _totalHeight > availH)
                {
                    needV = true;
                    availW = cw - _vScroll.Width;
                    needH = _maxWidth + OuterPadding * 2 > availW;
                }

                _vScroll.Visible = needV;
                _hScroll.Visible = needH;

                if (needV)
                {
                    _vScroll.Minimum = 0;
                    _vScroll.LargeChange = Math.Max(1, availH);
                    _vScroll.SmallChange = 40;
                    _vScroll.Maximum = Math.Max(0, _totalHeight - 1);
                    int maxY = Math.Max(0, _totalHeight - availH);
                    _scrollY = Math.Clamp(_scrollY, 0, maxY);
                    _vScroll.Value = _scrollY;
                }
                else
                {
                    _scrollY = 0;
                }

                if (needH)
                {
                    int totalW = _maxWidth + OuterPadding * 2;
                    _hScroll.Minimum = 0;
                    _hScroll.LargeChange = Math.Max(1, availW);
                    _hScroll.SmallChange = 40;
                    _hScroll.Maximum = Math.Max(0, totalW - 1);
                    int maxX = Math.Max(0, totalW - availW);
                    _scrollX = Math.Clamp(_scrollX, 0, maxX);
                    _hScroll.Value = _scrollX;
                }
                else
                {
                    _scrollX = 0;
                }
            }
            finally
            {
                _updatingScroll = false;
            }
        }

        private void SyncScrollBarValues()
        {
            _updatingScroll = true;
            try
            {
                if (_vScroll.Visible)
                {
                    int maxVal = Math.Max(0, _vScroll.Maximum - _vScroll.LargeChange + 1);
                    _vScroll.Value = Math.Clamp(_scrollY, 0, maxVal);
                }
                if (_hScroll.Visible)
                {
                    int maxVal = Math.Max(0, _hScroll.Maximum - _hScroll.LargeChange + 1);
                    _hScroll.Value = Math.Clamp(_scrollX, 0, maxVal);
                }
            }
            finally
            {
                _updatingScroll = false;
            }
        }

        private Image? GetOrRenderPage(int pageIndex, int width, int height)
        {
            if (_pageCache.TryGetValue(pageIndex, out var cached))
            {
                _lruOrder.Remove(pageIndex);
                _lruOrder.AddFirst(pageIndex);
                return cached;
            }

            if (_owner._document == null) return null;
            float dpi = BaseDpi * _owner._zoom;
            Image rendered;
            try
            {
                rendered = _owner.RenderPageWithOptionalTrim(pageIndex, width, height, dpi);
                rendered = _owner.ApplyActiveColorFilter(rendered);
            }
            catch (Exception ex)
            {
                // Trang PDF lỗi/méo không được phép làm sập cả app đang cuộn xem —
                // bỏ qua trang này, các trang khác vẫn xem bình thường (giống Sumatra/MuPDF).
                AppLogger.Error("PdfRender", $"Lỗi render trang {pageIndex + 1} (cuộn liên tục)", ex);
                return null;
            }

            _pageCache[pageIndex] = rendered;
            _lruOrder.AddFirst(pageIndex);
            while (_lruOrder.Count > MaxCachedPages)
            {
                int oldest = _lruOrder.Last!.Value;
                _lruOrder.RemoveLast();
                if (_pageCache.Remove(oldest, out var oldBmp)) oldBmp.Dispose();
            }
            return rendered;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(BackColor);

            if (_owner._document == null || _pageRects.Count == 0) return;

            var vp = ViewportSize;
            int viewTop = _scrollY;
            int viewBottom = _scrollY + vp.Height;

            for (int i = 0; i < _pageRects.Count; i++)
            {
                var r = _pageRects[i];
                if (r.Bottom < viewTop - 200) continue;
                if (r.Top > viewBottom + 200) break;

                int x = Math.Max(OuterPadding, (vp.Width - r.Width) / 2) - _scrollX;
                int y = r.Top - _scrollY;

                // Bóng đổ nhẹ
                using (var shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
                {
                    g.FillRectangle(shadow, x + 3, y + 4, r.Width, r.Height);
                }

                if (r.Bottom >= viewTop && r.Top <= viewBottom)
                {
                    var bmp = GetOrRenderPage(i, r.Width, r.Height);
                    if (bmp != null)
                    {
                        g.DrawImage(bmp, x, y, r.Width, r.Height);
                    }
                }
                else
                {
                    g.FillRectangle(Brushes.White, x, y, r.Width, r.Height);
                }

                using var borderPen = new Pen(i + 1 == _owner._selectedPage ? AccentColor : Color.FromArgb(90, 128, 128, 128), i + 1 == _owner._selectedPage ? 2f : 1f);
                g.DrawRectangle(borderPen, x, y, r.Width, r.Height);

                // Nhãn số trang nhỏ ở góc trên phải để nhận biết rõ đang ở chế độ Cuộn liên tục
                string pBadge = $"Tr.{i + 1}";
                using (var badgeFont = new Font("Segoe UI", 7.5f, FontStyle.Bold))
                using (var badgeBg = new SolidBrush(Color.FromArgb(175, 30, 41, 59)))
                {
                    var bSz = g.MeasureString(pBadge, badgeFont);
                    float bx = x + r.Width - bSz.Width - 12;
                    float by = y + 6;
                    g.FillRectangle(badgeBg, bx, by, bSz.Width + 6, bSz.Height + 2);
                    g.DrawString(pBadge, badgeFont, Brushes.White, bx + 3, by + 1);
                }

                _owner.DrawSearchHighlightsForPage(g, i + 1, r.Size, x, y);
                _owner.DrawTtsHighlightForPage(g, i + 1, r.Size, x, y);
            }

            if (_isMarquee && _marqueeRect.Width > 2 && _marqueeRect.Height > 2)
            {
                _owner.DrawMarqueeOverlay(g, _marqueeRect);
            }
            _owner.DrawReaderSpicesOverlay(g, this);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && (ModifierKeys & Keys.Alt) == Keys.Alt && _owner._document != null)
            {
                _isMarquee = true;
                _marqueeStart = e.Location;
                _marqueeRect = Rectangle.Empty;
                Capture = true;
                Cursor = Cursors.Cross;
            }
            else if (e.Button == MouseButtons.Left && _owner._ttsPickStartMode && _owner._document != null)
            {
                if (TryHitContinuousPage(e.Location, out int hitPage, out Size pageSz, out Point localPt))
                {
                    _ = _owner.TryStartTtsAtClickAsync(hitPage, pageSz, localPt);
                }
                return;
            }
            else if (_owner.TryBeginPan(this, e))
            {
                return;
            }
            else if (e.Button == MouseButtons.Left && _owner._document != null)
            {
                if (TryHitContinuousPage(e.Location, out int hitPage, out Size pageSz, out Point localPt)
                    && _owner.TryActivatePdfLink(hitPage, pageSz, localPt))
                {
                    return;
                }
                if (_owner._isFullscreen && _owner._selectedPage < _owner._pageCount)
                {
                    _owner.NavigateToPage(_owner._selectedPage + 1, recordHistory: false);
                }
            }
        }

        private bool TryHitContinuousPage(Point pt, out int pageNumber, out Size pageSize, out Point localPt)
        {
            pageNumber = 0;
            pageSize = Size.Empty;
            localPt = Point.Empty;
            var vp = ViewportSize;
            int docY = pt.Y + _scrollY;
            for (int i = 0; i < _pageRects.Count; i++)
            {
                var r = _pageRects[i];
                if (docY >= r.Top && docY <= r.Bottom)
                {
                    int pageLeft = Math.Max(OuterPadding, (vp.Width - r.Width) / 2) - _scrollX;
                    if (pt.X >= pageLeft && pt.X <= pageLeft + r.Width)
                    {
                        pageNumber = i + 1;
                        pageSize = r.Size;
                        localPt = new Point(pt.X - pageLeft, docY - r.Top);
                        return true;
                    }
                    break;
                }
            }
            return false;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_isMarquee)
            {
                int x = Math.Clamp(Math.Min(_marqueeStart.X, e.X), 0, ViewportSize.Width);
                int y = Math.Clamp(Math.Min(_marqueeStart.Y, e.Y), 0, ViewportSize.Height);
                int r = Math.Clamp(Math.Max(_marqueeStart.X, e.X), 0, ViewportSize.Width);
                int b = Math.Clamp(Math.Max(_marqueeStart.Y, e.Y), 0, ViewportSize.Height);
                _marqueeRect = new Rectangle(x, y, r - x, b - y);
                Invalidate();
            }
            else if (_owner.TryMovePan(this, e))
            {
                return;
            }
            else
            {
                PdfPageLink? hoverLink = _owner._document != null
                    && TryHitContinuousPage(e.Location, out int p, out Size sz, out Point lp)
                    ? _owner.FindLinkAtPoint(p, sz, lp)
                    : null;
                Cursor = hoverLink != null ? Cursors.Hand : (_owner._handPanMode ? Cursors.Hand : Cursors.Default);
                _owner.UpdateLinkPeekHover(hoverLink, PointToScreen(e.Location));
                _owner.UpdateOverlayMousePosition(this, e.Location);
                if (_owner._isFullscreen) _owner.NotifyPresentationMouseMove(PointToScreen(e.Location));
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_isMarquee)
            {
                _isMarquee = false;
                Capture = false;
                Cursor = Cursors.Default;
                var rect = _marqueeRect;
                _marqueeRect = Rectangle.Empty;
                Invalidate();

                if (rect.Width >= 14 && rect.Height >= 14)
                {
                    ApplyMarqueeZoomOnContinuous(rect);
                }
            }
            else
            {
                int hitPage = 0;
                Size hitSz = Size.Empty;
                Point hitLocal = Point.Empty;
                TryHitContinuousPage(e.Location, out hitPage, out hitSz, out hitLocal);
                _owner.TryEndPan(this, e, hitPage, hitSz, hitLocal);
            }
        }

        private void ApplyMarqueeZoomOnContinuous(Rectangle rect)
        {
            var vp = ViewportSize;
            int centerScreenX = rect.X + rect.Width / 2;
            int centerScreenY = rect.Y + rect.Height / 2;
            int docY = centerScreenY + _scrollY;

            int targetPage = 1;
            float normX = 0.5f;
            float normY = 0.5f;
            for (int i = 0; i < _pageRects.Count; i++)
            {
                var r = _pageRects[i];
                if (docY <= r.Bottom + PageGap / 2 || i == _pageRects.Count - 1)
                {
                    targetPage = i + 1;
                    int pageLeft = Math.Max(OuterPadding, (vp.Width - r.Width) / 2) - _scrollX;
                    normX = Math.Clamp((centerScreenX - pageLeft) / (float)Math.Max(1, r.Width), 0f, 1f);
                    normY = Math.Clamp((docY - r.Top) / (float)Math.Max(1, r.Height), 0f, 1f);
                    break;
                }
            }

            float scale = Math.Min(vp.Width / (float)rect.Width, vp.Height / (float)rect.Height);
            _owner._zoom = Math.Clamp(_owner._zoom * scale, MinZoom, MaxZoom);
            ClearCache();
            RebuildLayout(resetScroll: false);
            ScrollToNormalizedPoint(targetPage, normX, normY);
            _owner.UpdateStatusBar();
        }
    }

    // ---------------------------------------------------------------
    // Fields cho Nhóm 1 (Đọc & Điều hướng)
    // ---------------------------------------------------------------
    private ReaderViewMode _viewMode = ReaderViewMode.SinglePage;
    private bool _twoPageCoverSeparate = false;

    private Guna2Panel _secondPageFrame = null!;
    private PictureBox _secondPageImage = null!;
    private ContinuousPdfCanvas _continuousCanvas = null!;

    private Guna2Button _readModeDropdownBtn = null!;
    private Guna2Button _navToolsDropdownBtn = null!;
    private Guna2Button _navBackBtn = null!;
    private Guna2Button _navForwardBtn = null!;

    // Status bar nâng cao
    private Panel _statusPageNavPanel = null!;
    private Guna2Button _statusPrevPageBtn = null!;
    private Guna2Button _statusNextPageBtn = null!;
    private TextBox _statusPageInput = null!;
    private Label _statusPagePrefixLabel = null!;
    private Label _statusPageTotalLabel = null!;
    private Guna2Button _statusViewSingleBtn = null!;
    private Guna2Button _statusViewTwoBtn = null!;
    private Guna2Button _statusViewContBtn = null!;

    // Sidebar trái 3 tab: Trang / Mục lục / Ghim
    private LeftSidebarTab _leftSidebarTab = LeftSidebarTab.Thumbnails;
    private Guna2Button _leftTabThumbBtn = null!;
    private Guna2Button _leftTabOutlineBtn = null!;
    private Guna2Button _leftTabPinBtn = null!;
    private TreeView _outlineTree = null!;
    private Label _emptyOutlineLabel = null!;
    private Panel _outlinePanel = null!;
    private Panel _bookmarkPanel = null!;
    private Guna2Button _addPinBtn = null!;
    private FlowLayoutPanel _bookmarkListFlow = null!;
    private Label _emptyBookmarkLabel = null!;

    // Đánh dấu cá nhân (lưu JSON theo file)
    private static readonly string CustomBookmarksPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "bookmarks.json");
    private Dictionary<string, List<CustomBookmarkItem>> _allCustomBookmarks = new(StringComparer.OrdinalIgnoreCase);
    private bool _customBookmarksLoaded;

    // Lịch sử điều hướng (theo từng tab hoặc hiện tại)
    private readonly Stack<int> _navBackStack = new();
    private readonly Stack<int> _navForwardStack = new();

    // Marquee Zoom (Alt + kéo chuột)
    private bool _isMarqueeZoom;
    private PictureBox? _marqueeTargetPic;
    private Point _marqueeStart;
    private Rectangle _marqueeRect;

    // Presentation / Focus Mode floating bar
    private Guna2Panel _presentationBar = null!;
    private Label _presentationPageLabel = null!;
    private System.Windows.Forms.Timer _presentationHideTimer = null!;
    private bool _suppressContinuousSync;

    // ---------------------------------------------------------------
    // Khởi tạo & Điều phối chế độ xem
    // ---------------------------------------------------------------
    private void InitializeReaderUxControls()
    {
        _secondPageFrame = new Guna2Panel
        {
            FillColor = Color.White,
            BackColor = Color.White,
            BorderThickness = 0,
            Visible = false,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 10 },
        };
        _secondPageImage = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.StretchImage,
        };
        _secondPageImage.MouseDown += SecondPageImage_MouseDown;
        _secondPageImage.MouseMove += SecondPageImage_MouseMove;
        _secondPageImage.MouseUp += SecondPageImage_MouseUp;
        _secondPageImage.Paint += SecondPageImage_Paint;
        _secondPageFrame.Controls.Add(_secondPageImage);
        _viewerHost.Controls.Add(_secondPageFrame);

        _continuousCanvas = new ContinuousPdfCanvas(this)
        {
            Dock = DockStyle.Fill,
            BackColor = ViewerBgColor,
            Visible = false,
        };
        _viewerHost.Controls.Add(_continuousCanvas);

        BuildPresentationBar();
        InitializeReaderUxPlusControls();
        InitializeLinkPeekControls();
        InitializeTtsControls();
    }

    private void SetViewMode(ReaderViewMode mode)
    {
        if (_viewMode == mode) return;
        _viewMode = mode;
        UpdateViewModeButtons();

        if (_document == null)
        {
            _continuousCanvas.Visible = false;
            _secondPageFrame.Visible = false;
            return;
        }

        if (_viewMode == ReaderViewMode.ContinuousScroll)
        {
            _viewerHost.SuspendLayout();
            _pageFrame.Visible = false;
            _secondPageFrame.Visible = false;
            _viewerHost.AutoScroll = false;
            _viewerHost.AutoScrollPosition = Point.Empty;
            _continuousCanvas.Visible = true;
            _continuousCanvas.BringToFront();
            _searchBar.BringToFront();
            if (_presentationBar.Visible) _presentationBar.BringToFront();
            _viewerHost.ResumeLayout(performLayout: true);
            _continuousCanvas.PerformLayout();
            _continuousCanvas.ClearCache();
            _continuousCanvas.RebuildLayout(resetScroll: false);
            _continuousCanvas.ScrollToPage(_selectedPage);
            _continuousCanvas.Refresh();
            UpdateStatusBar();
        }
        else
        {
            _continuousCanvas.Visible = false;
            _continuousCanvas.ClearCache();
            if (_viewMode == ReaderViewMode.TwoPage)
            {
                // Tự căn vừa 2 trang cạnh nhau nếu zoom hiện tại quá rộng so với khung nhìn
                var sz = _document.PageSizes[Math.Clamp(_selectedPage - 1, 0, _pageCount - 1)];
                float twoW = (sz.Width * 2f / 72f * BaseDpi * _zoom) + 48f;
                if (twoW > _viewerHost.ClientSize.Width)
                {
                    FitToPage();
                    return;
                }
            }
            RenderCurrentPage();
        }
        AppLogger.Info("ViewMode", $"Chuyển chế độ xem -> {_viewMode} (Page={_selectedPage}/{_pageCount})");
        UpdateStatusBar();
    }

    private void UpdateViewModeButtons()
    {
        if (_readModeDropdownBtn != null)
        {
            bool active = _autoScrollActive || _splitViewActive || _viewMode != ReaderViewMode.SinglePage;
            _readModeDropdownBtn.FillColor = active ? UiTheme.AccentSoft : RibbonBgColor;
            _readModeDropdownBtn.BorderColor = active ? UiTheme.AccentBorder : RibbonBgColor;
            _readModeDropdownBtn.ForeColor = active ? AccentColor : RowLabelColor;
        }

        void StyleStatusToggle(Guna2Button? btn, bool active)
        {
            if (btn == null) return;
            btn.FillColor = active ? AccentColor : Color.Transparent;
            btn.ForeColor = active ? Color.White : ColorTranslator.FromHtml("#B8BCCB");
        }
        StyleStatusToggle(_statusViewSingleBtn, _viewMode == ReaderViewMode.SinglePage);
        StyleStatusToggle(_statusViewTwoBtn, _viewMode == ReaderViewMode.TwoPage);
        StyleStatusToggle(_statusViewContBtn, _viewMode == ReaderViewMode.ContinuousScroll);
    }

    private (int LeftPage, int RightPage) GetTwoPagePair(int pageNumber)
    {
        if (_pageCount <= 0) return (0, 0);
        if (_twoPageCoverSeparate)
        {
            if (pageNumber <= 1) return (1, 0);
            int left = pageNumber % 2 == 0 ? pageNumber : pageNumber - 1;
            int right = left + 1 <= _pageCount ? left + 1 : 0;
            return (left, right);
        }
        else
        {
            int left = pageNumber % 2 == 1 ? pageNumber : pageNumber - 1;
            int right = left + 1 <= _pageCount ? left + 1 : 0;
            return (left, right);
        }
    }

    private void RenderCurrentPageWithViewMode()
    {
        if (_document == null || _selectedPage < 1 || _selectedPage > _pageCount)
        {
            _pageFrame.Visible = false;
            _secondPageFrame.Visible = false;
            _continuousCanvas.Visible = false;
            _continuousCanvas.ClearCache();
            _emptyViewerCard.Visible = true;
            CenterViewerContent();
            UpdateStatusBar();
            return;
        }

        _emptyViewerCard.Visible = false;

        if (_viewMode == ReaderViewMode.ContinuousScroll)
        {
            _pageFrame.Visible = false;
            _secondPageFrame.Visible = false;
            _viewerHost.AutoScroll = false;
            _viewerHost.AutoScrollPosition = Point.Empty;
            _continuousCanvas.Visible = true;
            _continuousCanvas.BringToFront();
            _searchBar.BringToFront();
            if (_presentationBar.Visible) _presentationBar.BringToFront();
            _viewerHost.PerformLayout();
            _continuousCanvas.PerformLayout();
            _continuousCanvas.ClearCache();
            _continuousCanvas.RebuildLayout(resetScroll: false);
            _continuousCanvas.ScrollToPage(_selectedPage);
            UpdateStatusBar();
            return;
        }

        _continuousCanvas.Visible = false;

        if (_viewMode == ReaderViewMode.TwoPage)
        {
            var (leftPage, rightPage) = GetTwoPagePair(_selectedPage);
            RenderSingleFrame(leftPage, _pageFrame, _pageImage);
            if (rightPage > 0)
            {
                RenderSingleFrame(rightPage, _secondPageFrame, _secondPageImage);
            }
            else
            {
                _secondPageFrame.Visible = false;
            }
            CenterViewerContent();
            UpdateStatusBar();
            return;
        }

        // SinglePage
        _secondPageFrame.Visible = false;
        RenderSingleFrame(_selectedPage, _pageFrame, _pageImage);
        CenterViewerContent();
        UpdateStatusBar();
    }

    private void RenderSingleFrame(int pageNumber, Guna2Panel frame, PictureBox targetPic)
    {
        if (_document == null || pageNumber < 1 || pageNumber > _pageCount)
        {
            frame.Visible = false;
            return;
        }

        var idx = pageNumber - 1;
        var sizePts = _document.PageSizes[idx];
        float dpi = BaseDpi * _zoom;
        bool swapped = _rotation == PdfRotation.Rotate90 || _rotation == PdfRotation.Rotate270;
        float wPts = swapped ? sizePts.Height : sizePts.Width;
        float hPts = swapped ? sizePts.Width : sizePts.Height;
        if (_trimMarginsMode)
        {
            var norm = GetNormalizedContentBounds(idx);
            wPts *= norm.Width;
            hPts *= norm.Height;
        }
        int width = Math.Max(1, (int)Math.Round(wPts / 72f * dpi));
        int height = Math.Max(1, (int)Math.Round(hPts / 72f * dpi));

        var oldImage = targetPic.Image;
        var rendered = RenderPageWithOptionalTrim(idx, width, height, dpi);
        targetPic.Image = ApplyActiveColorFilter(rendered);
        oldImage?.Dispose();

        frame.Size = new Size(width, height);
        frame.Visible = true;
    }

    private void OnContinuousViewportChanged()
    {
        if (_suppressContinuousSync || _document == null || _viewMode != ReaderViewMode.ContinuousScroll) return;
        int centerPage = _continuousCanvas.GetCurrentCenterPage();
        if (centerPage >= 1 && centerPage <= _pageCount && centerPage != _selectedPage)
        {
            _selectedPage = centerPage;
            HighlightSelectedThumbnail();
            SyncSplitViewFromMainPage();
            UpdateStatusBar();
            UpdatePresentationLabel();
        }
    }

    private void HighlightSelectedThumbnail()
    {
        foreach (var thumb in _thumbnails)
        {
            var n = (int)thumb.Tag!;
            bool selected = n == _selectedPage;
            thumb.BorderColor = selected ? AccentColor : BorderColor;
            if (selected && _leftSidebarTab == LeftSidebarTab.Thumbnails && _leftOpen)
            {
                _thumbnailList.ScrollControlIntoView(thumb);
            }
        }
        EnsureThumbnailsRendered();
    }

    // ---------------------------------------------------------------
    // Fit Page & Marquee Zoom
    // ---------------------------------------------------------------
    private void FitToPage(float maxZoom = MaxZoom)
    {
        if (_document == null || _selectedPage < 1) return;
        var sizePts = _document.PageSizes[_selectedPage - 1];
        bool swapped = _rotation == PdfRotation.Rotate90 || _rotation == PdfRotation.Rotate270;
        float pageWidthPts = swapped ? sizePts.Height : sizePts.Width;
        float pageHeightPts = swapped ? sizePts.Width : sizePts.Height;

        float availW = Math.Max(120, _viewerHost.ClientSize.Width - 40);
        float availH = Math.Max(120, _viewerHost.ClientSize.Height - 40);

        if (_viewMode == ReaderViewMode.TwoPage)
        {
            var (_, rightPage) = GetTwoPagePair(_selectedPage);
            if (rightPage > 0)
            {
                var size2Pts = _document.PageSizes[rightPage - 1];
                float w2 = swapped ? size2Pts.Height : size2Pts.Width;
                float h2 = swapped ? size2Pts.Width : size2Pts.Height;
                pageWidthPts += w2;
                pageHeightPts = Math.Max(pageHeightPts, h2);
                availW = Math.Max(120, availW - 16);
            }
        }

        float zoomW = (availW / (pageWidthPts / 72f)) / BaseDpi;
        float zoomH = (availH / (pageHeightPts / 72f)) / BaseDpi;
        _zoom = Math.Clamp(Math.Min(zoomW, zoomH), MinZoom, maxZoom);
        RenderCurrentPage();
    }

    private void DrawMarqueeOverlay(Graphics g, Rectangle rect)
    {
        using var fill = new SolidBrush(Color.FromArgb(45, AccentColor));
        using var pen = new Pen(AccentColor, 1.8f) { DashStyle = DashStyle.Dash };
        g.FillRectangle(fill, rect);
        g.DrawRectangle(pen, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
    }

    private bool TryBeginMarqueeZoom(PictureBox pic, MouseEventArgs e)
    {
        if (_document == null || e.Button != MouseButtons.Left) return false;
        if ((ModifierKeys & Keys.Alt) != Keys.Alt) return false;
        if (_highlightMode || _redactMode) return false;

        _isMarqueeZoom = true;
        _marqueeTargetPic = pic;
        _marqueeStart = e.Location;
        _marqueeRect = Rectangle.Empty;
        pic.Capture = true;
        pic.Cursor = Cursors.Cross;
        return true;
    }

    private bool TryMoveMarqueeZoom(PictureBox pic, MouseEventArgs e)
    {
        if (!_isMarqueeZoom || _marqueeTargetPic != pic) return false;
        int x = Math.Clamp(Math.Min(_marqueeStart.X, e.X), 0, pic.Width);
        int y = Math.Clamp(Math.Min(_marqueeStart.Y, e.Y), 0, pic.Height);
        int r = Math.Clamp(Math.Max(_marqueeStart.X, e.X), 0, pic.Width);
        int b = Math.Clamp(Math.Max(_marqueeStart.Y, e.Y), 0, pic.Height);
        _marqueeRect = new Rectangle(x, y, r - x, b - y);
        pic.Invalidate();
        return true;
    }

    private bool TryEndMarqueeZoom(PictureBox pic)
    {
        if (!_isMarqueeZoom || _marqueeTargetPic != pic) return false;
        _isMarqueeZoom = false;
        _marqueeTargetPic = null;
        pic.Capture = false;
        pic.Cursor = Cursors.Default;
        var rect = _marqueeRect;
        _marqueeRect = Rectangle.Empty;
        pic.Invalidate();

        if (rect.Width >= 12 && rect.Height >= 12 && pic.Width > 0 && pic.Height > 0)
        {
            float vpW = Math.Max(120, _viewerHost.ClientSize.Width - 20);
            float vpH = Math.Max(120, _viewerHost.ClientSize.Height - 20);
            float scale = Math.Min(vpW / rect.Width, vpH / rect.Height);
            float normCx = (rect.X + rect.Width / 2f) / pic.Width;
            float normCy = (rect.Y + rect.Height / 2f) / pic.Height;

            _zoom = Math.Clamp(_zoom * scale, MinZoom, MaxZoom);
            RenderCurrentPage();

            if (_viewerHost.AutoScroll)
            {
                var frame = pic == _secondPageImage ? _secondPageFrame : _pageFrame;
                int targetX = (int)Math.Round(frame.Left - _viewerHost.AutoScrollPosition.X + frame.Width * normCx - _viewerHost.ClientSize.Width / 2f);
                int targetY = (int)Math.Round(frame.Top - _viewerHost.AutoScrollPosition.Y + frame.Height * normCy - _viewerHost.ClientSize.Height / 2f);
                _viewerHost.AutoScrollPosition = new Point(Math.Max(0, targetX), Math.Max(0, targetY));
            }
        }
        return true;
    }

    private void SecondPageImage_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _ttsPickStartMode)
        {
            var (_, rPage) = GetTwoPagePair(_selectedPage);
            if (rPage > 0) _ = TryStartTtsAtClickAsync(rPage, _secondPageImage.Size, e.Location);
            return;
        }
        if (TryBeginTtsRegionSelect(_secondPageImage, e)) return;
        if (TryBeginMarqueeZoom(_secondPageImage, e)) return;
        if (TryBeginPan(_secondPageImage, e)) return;
        if (e.Button == MouseButtons.Left)
        {
            var (_, rightPage) = GetTwoPagePair(_selectedPage);
            if (rightPage > 0 && TryActivatePdfLink(rightPage, _secondPageImage.Size, e.Location)) return;
            if (_isFullscreen && _selectedPage < _pageCount) StepPage(1);
        }
    }

    private void SecondPageImage_MouseMove(object? sender, MouseEventArgs e)
    {
        if (TryMoveTtsRegionSelect(_secondPageImage, e)) return;
        if (TryMoveMarqueeZoom(_secondPageImage, e)) return;
        if (TryMovePan(_secondPageImage, e)) return;
        var (_, rightPage) = GetTwoPagePair(_selectedPage);
        var hoverLink = rightPage > 0 ? FindLinkAtPoint(rightPage, _secondPageImage.Size, e.Location) : null;
        _secondPageImage.Cursor = hoverLink != null ? Cursors.Hand : (_handPanMode ? Cursors.Hand : Cursors.Default);
        UpdateLinkPeekHover(hoverLink, _secondPageImage.PointToScreen(e.Location));
        UpdateOverlayMousePosition(_secondPageImage, e.Location);
        if (_isFullscreen) NotifyPresentationMouseMove(_secondPageImage.PointToScreen(e.Location));
    }

    private void SecondPageImage_MouseUp(object? sender, MouseEventArgs e)
    {
        var (_, rightPage) = GetTwoPagePair(_selectedPage);
        if (rightPage > 0 && TryEndTtsRegionSelect(_secondPageImage, rightPage)) return;
        if (TryEndMarqueeZoom(_secondPageImage)) return;
        TryEndPan(_secondPageImage, e, rightPage, _secondPageImage.Size);
    }

    private void SecondPageImage_Paint(object? sender, PaintEventArgs e)
    {
        var (_, rightPage) = GetTwoPagePair(_selectedPage);
        if (rightPage > 0)
        {
            DrawSearchHighlightsForPage(e.Graphics, rightPage, _secondPageImage.Size);
            DrawTtsHighlightForPage(e.Graphics, rightPage, _secondPageImage.Size);
        }
        if (_isMarqueeZoom && _marqueeTargetPic == _secondPageImage && _marqueeRect.Width > 2 && _marqueeRect.Height > 2)
        {
            DrawMarqueeOverlay(e.Graphics, _marqueeRect);
        }
        DrawTtsRegionOverlay(e.Graphics, _secondPageImage);
        DrawReaderSpicesOverlay(e.Graphics, _secondPageImage, _secondPageImage.Image);
    }

    // ---------------------------------------------------------------
    // Sidebar trái 3 tab: Trang / Mục lục / Ghim
    // ---------------------------------------------------------------
    private void SwitchLeftSidebarTab(LeftSidebarTab tab)
    {
        _leftSidebarTab = tab;
        _thumbnailList.Visible = tab == LeftSidebarTab.Thumbnails;
        _emptyThumbLabel.Visible = tab == LeftSidebarTab.Thumbnails && (_document == null || _pageCount == 0);

        _outlinePanel.Visible = tab == LeftSidebarTab.Outline;
        _bookmarkPanel.Visible = tab == LeftSidebarTab.Bookmarks;

        void StyleTab(Guna2Button btn, bool active)
        {
            btn.FillColor = active ? UiTheme.AccentSoft : Color.Transparent;
            btn.ForeColor = active ? AccentColor : MutedTextColor;
        }
        StyleTab(_leftTabThumbBtn, tab == LeftSidebarTab.Thumbnails);
        StyleTab(_leftTabOutlineBtn, tab == LeftSidebarTab.Outline);
        StyleTab(_leftTabPinBtn, tab == LeftSidebarTab.Bookmarks);

        if (tab == LeftSidebarTab.Thumbnails) { _thumbnailList.BringToFront(); EnsureThumbnailsRendered(); }
        else if (tab == LeftSidebarTab.Outline) _outlinePanel.BringToFront();
        else _bookmarkPanel.BringToFront();
    }

    private void RebuildOutlineTree()
    {
        _outlineTree.BeginUpdate();
        _outlineTree.Nodes.Clear();

        if (_document == null || _document.Bookmarks == null || _document.Bookmarks.Count == 0)
        {
            _outlineTree.EndUpdate();
            _outlineTree.Visible = false;
            _emptyOutlineLabel.Visible = true;
            return;
        }

        void AddNodes(PdfBookmarkCollection bookmarks, TreeNodeCollection target)
        {
            foreach (PdfBookmark bm in bookmarks)
            {
                var node = new TreeNode(string.IsNullOrWhiteSpace(bm.Title) ? $"Trang {bm.PageIndex + 1}" : bm.Title.Trim())
                {
                    Tag = bm.PageIndex + 1,
                };
                target.Add(node);
                if (bm.Children != null && bm.Children.Count > 0)
                {
                    AddNodes(bm.Children, node.Nodes);
                }
            }
        }

        AddNodes(_document.Bookmarks, _outlineTree.Nodes);
        _outlineTree.EndUpdate();
        _emptyOutlineLabel.Visible = false;
        _outlineTree.Visible = true;
    }

    // ---------------------------------------------------------------
    // Đánh dấu trang cá nhân (Custom Bookmarks)
    // ---------------------------------------------------------------
    private void EnsureCustomBookmarksLoaded()
    {
        if (_customBookmarksLoaded) return;
        _customBookmarksLoaded = true;
        try
        {
            if (File.Exists(CustomBookmarksPath))
            {
                var json = File.ReadAllText(CustomBookmarksPath);
                var loaded = JsonSerializer.Deserialize<Dictionary<string, List<CustomBookmarkItem>>>(json);
                if (loaded != null)
                {
                    _allCustomBookmarks = new Dictionary<string, List<CustomBookmarkItem>>(loaded, StringComparer.OrdinalIgnoreCase);
                }
            }
        }
        catch
        {
            _allCustomBookmarks = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveCustomBookmarks()
    {
        try
        {
            var dir = Path.GetDirectoryName(CustomBookmarksPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(_allCustomBookmarks, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(CustomBookmarksPath, json);
        }
        catch
        {
            // Bỏ qua lỗi ghi file cấu hình phụ
        }
    }

    private string GetCurrentBookmarkKey()
        => string.IsNullOrWhiteSpace(_filePath) ? "" : Path.GetFullPath(_filePath);

    private List<CustomBookmarkItem> GetCurrentFileBookmarks()
    {
        EnsureCustomBookmarksLoaded();
        var key = GetCurrentBookmarkKey();
        if (string.IsNullOrEmpty(key)) return new List<CustomBookmarkItem>();
        if (!_allCustomBookmarks.TryGetValue(key, out var list))
        {
            list = new List<CustomBookmarkItem>();
            _allCustomBookmarks[key] = list;
        }
        return list;
    }

    private void PromptPinCurrentPage()
    {
        if (_document == null || _selectedPage < 1 || string.IsNullOrEmpty(_filePath)) return;
        var list = GetCurrentFileBookmarks();
        var existing = list.FirstOrDefault(b => b.Page == _selectedPage);

        using var dlg = new Form
        {
            Text = existing == null ? $"Ghim trang {_selectedPage}" : $"Sửa ghi chú trang {_selectedPage}",
            ClientSize = new Size(340, 128),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = UiTheme.Surface,
            ForeColor = TextColor,
        };
        var lbl = new Label
        {
            Text = $"Ghi chú cho trang {_selectedPage}:",
            Location = new Point(14, 14),
            AutoSize = true,
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 9f),
        };
        var txt = new TextBox
        {
            Location = new Point(14, 38),
            Width = 312,
            Text = existing?.Note ?? $"Trang {_selectedPage}",
            Font = new Font("Segoe UI", 9.5f),
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = TextColor,
        };
        txt.SelectAll();

        var okBtn = UiTheme.CreatePrimaryButton("Lưu ghim", 96, 30);
        okBtn.Location = new Point(230, 82);
        okBtn.DialogResult = DialogResult.OK;
        var cancelBtn = UiTheme.CreateSecondaryButton("Hủy", 76, 30);
        cancelBtn.Location = new Point(146, 82);
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { lbl, txt, okBtn, cancelBtn });
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var note = string.IsNullOrWhiteSpace(txt.Text) ? $"Trang {_selectedPage}" : txt.Text.Trim();
        if (existing != null)
        {
            existing.Note = note;
        }
        else
        {
            list.Add(new CustomBookmarkItem { Page = _selectedPage, Note = note, CreatedAt = DateTime.Now });
            list.Sort((a, b) => a.Page.CompareTo(b.Page));
        }

        SaveCustomBookmarks();
        RebuildCustomBookmarkList();
        if (!_leftOpen) SetLeftPanelOpen(true);
        SwitchLeftSidebarTab(LeftSidebarTab.Bookmarks);
    }

    private void RebuildCustomBookmarkList()
    {
        _bookmarkListFlow.SuspendLayout();
        foreach (Control c in _bookmarkListFlow.Controls) c.Dispose();
        _bookmarkListFlow.Controls.Clear();

        if (_document == null || string.IsNullOrEmpty(_filePath))
        {
            _emptyBookmarkLabel.Text = "Mở tệp để ghim trang.";
            _emptyBookmarkLabel.Visible = true;
            _addPinBtn.Enabled = false;
            _bookmarkListFlow.ResumeLayout();
            return;
        }

        _addPinBtn.Enabled = true;
        var list = GetCurrentFileBookmarks();
        if (list.Count == 0)
        {
            _emptyBookmarkLabel.Text = "Chưa có trang nào được ghim.\nBấm '+ Ghim trang này' hoặc Ctrl+D.";
            _emptyBookmarkLabel.Visible = true;
            _bookmarkListFlow.ResumeLayout();
            return;
        }

        _emptyBookmarkLabel.Visible = false;
        foreach (var item in list)
        {
            var card = new Guna2Panel
            {
                Width = 186,
                Height = 46,
                BorderRadius = 8,
                BorderThickness = 1,
                BorderColor = BorderColor,
                FillColor = UiTheme.SurfaceAlt,
                Margin = new Padding(0, 0, 0, 6),
                Cursor = Cursors.Hand,
            };

            var pageBadge = new Label
            {
                Text = $"Tr.{item.Page}",
                Location = new Point(8, 6),
                AutoSize = true,
                ForeColor = AccentColor,
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                BackColor = Color.Transparent,
            };
            var noteLbl = new Label
            {
                Text = item.Note,
                Location = new Point(8, 23),
                Size = new Size(146, 18),
                AutoEllipsis = true,
                ForeColor = TextColor,
                Font = new Font("Segoe UI", 8.5f),
                BackColor = Color.Transparent,
            };
            var delBtn = new Guna2Button
            {
                Text = "✕",
                Size = new Size(20, 20),
                Location = new Point(160, 4),
                BorderRadius = 4,
                FillColor = Color.Transparent,
                ForeColor = MutedTextColor,
                Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
                HoverState = { FillColor = UiTheme.HoverFill, ForeColor = Color.IndianRed },
            };
            int targetPage = item.Page;
            delBtn.Click += (_, _) =>
            {
                list.RemoveAll(b => b.Page == targetPage);
                SaveCustomBookmarks();
                RebuildCustomBookmarkList();
            };

            void Jump(object? s, EventArgs e) => NavigateToPage(targetPage, recordHistory: true);
            card.Click += Jump;
            pageBadge.Click += Jump;
            noteLbl.Click += Jump;

            card.Controls.Add(pageBadge);
            card.Controls.Add(noteLbl);
            card.Controls.Add(delBtn);
            _bookmarkListFlow.Controls.Add(card);
        }
        _bookmarkListFlow.ResumeLayout();
    }

    // ---------------------------------------------------------------
    // Lịch sử điều hướng (Back / Forward) & Ô nhảy nhanh số trang
    // ---------------------------------------------------------------
    private void NavigateToPage(int pageNumber, bool recordHistory = true)
    {
        if (_document == null || _pageCount <= 0) return;
        int clamped = Math.Clamp(pageNumber, 1, _pageCount);
        if (recordHistory && _selectedPage >= 1 && clamped != _selectedPage)
        {
            if (_navBackStack.Count == 0 || _navBackStack.Peek() != _selectedPage)
            {
                _navBackStack.Push(_selectedPage);
            }
            _navForwardStack.Clear();
        }
        SetSelectedPage(clamped);
        UpdateNavigationHistoryButtons();
    }

    private void NavigateBack()
    {
        if (_document == null || _navBackStack.Count == 0) return;
        int target = _navBackStack.Pop();
        if (_selectedPage >= 1 && _selectedPage <= _pageCount)
        {
            _navForwardStack.Push(_selectedPage);
        }
        SetSelectedPage(Math.Clamp(target, 1, _pageCount));
        UpdateNavigationHistoryButtons();
    }

    private void NavigateForward()
    {
        if (_document == null || _navForwardStack.Count == 0) return;
        int target = _navForwardStack.Pop();
        if (_selectedPage >= 1 && _selectedPage <= _pageCount)
        {
            _navBackStack.Push(_selectedPage);
        }
        SetSelectedPage(Math.Clamp(target, 1, _pageCount));
        UpdateNavigationHistoryButtons();
    }

    private void UpdateNavigationHistoryButtons()
    {
        if (_navBackBtn != null) _navBackBtn.Enabled = _document != null && _navBackStack.Count > 0;
        if (_navForwardBtn != null) _navForwardBtn.Enabled = _document != null && _navForwardStack.Count > 0;
    }

    private void StepPage(int direction)
    {
        if (_document == null || _pageCount <= 0) return;
        int step = _viewMode == ReaderViewMode.TwoPage ? 2 : 1;
        int next = Math.Clamp(_selectedPage + direction * step, 1, _pageCount);
        if (next != _selectedPage) SetSelectedPage(next);
    }

    private void FocusInlinePageInput()
    {
        if (_document == null || _pageCount <= 0) return;
        if (_statusBarPanel.Visible && _statusPageInput.Visible)
        {
            _statusPageInput.Focus();
            _statusPageInput.SelectAll();
        }
        else
        {
            PromptGoToPage();
        }
    }

    private void CommitInlinePageInput()
    {
        if (_document == null || _pageCount <= 0) return;
        if (int.TryParse(_statusPageInput.Text.Trim(), out int target) && target >= 1 && target <= _pageCount)
        {
            NavigateToPage(target, recordHistory: true);
            _viewerHost.Focus();
        }
        else
        {
            _statusPageInput.Text = _selectedPage.ToString();
        }
    }

    // ---------------------------------------------------------------
    // Chế độ trình chiếu / Đọc tập trung (Presentation / Focus Mode)
    // ---------------------------------------------------------------
    private void BuildPresentationBar()
    {
        _presentationBar = new Guna2Panel
        {
            Size = new Size(410, 42),
            BorderRadius = 12,
            FillColor = Color.FromArgb(228, 28, 32, 42),
            BorderColor = Color.FromArgb(75, 255, 255, 255),
            BorderThickness = 1,
            Visible = false,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 12 },
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(8, 5, 8, 5),
        };

        Guna2Button MakePresBtn(string text, string tip) => new()
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(32, 30),
            Height = 30,
            BorderRadius = 7,
            FillColor = Color.Transparent,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            HoverState = { FillColor = Color.FromArgb(50, 255, 255, 255) },
            Margin = new Padding(2, 0, 2, 0),
            Cursor = Cursors.Hand,
        };

        var prevBtn = MakePresBtn("◀ Trước", "Trang trước (← / PageUp)");
        prevBtn.Click += (_, _) => StepPage(-1);
        _toolTip.SetToolTip(prevBtn, "Trang trước (← / PageUp)");

        _presentationPageLabel = new Label
        {
            Text = "1 / 1",
            AutoSize = false,
            Size = new Size(74, 30),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = ColorTranslator.FromHtml("#D8DCE8"),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            BackColor = Color.Transparent,
        };

        var nextBtn = MakePresBtn("Sau ▶", "Trang sau (→ / Space)");
        nextBtn.Click += (_, _) => StepPage(1);
        _toolTip.SetToolTip(nextBtn, "Trang sau (→ / Space)");

        var fitPageBtn = MakePresBtn("Vừa trang", "Vừa khít cả trang");
        fitPageBtn.Click += (_, _) => FitToPage();

        var fitWidthBtn = MakePresBtn("Vừa rộng", "Vừa chiều rộng");
        fitWidthBtn.Click += (_, _) => FitToWidth(maxZoom: 1.8f);

        var exitBtn = MakePresBtn("Thoát (Esc)", "Thoát trình chiếu");
        exitBtn.ForeColor = ColorTranslator.FromHtml("#FCA5A5");
        exitBtn.Click += (_, _) => ToggleFullscreen();

        flow.Controls.AddRange(new Control[] { prevBtn, _presentationPageLabel, nextBtn, fitPageBtn, fitWidthBtn, exitBtn });
        _presentationBar.Controls.Add(flow);
        _viewerHost.Controls.Add(_presentationBar);

        _presentationHideTimer = new System.Windows.Forms.Timer { Interval = 2400 };
        _presentationHideTimer.Tick += (_, _) =>
        {
            _presentationHideTimer.Stop();
            if (_isFullscreen && !_presentationBar.RectangleToScreen(_presentationBar.ClientRectangle).Contains(Control.MousePosition))
            {
                _presentationBar.Visible = false;
            }
        };
    }

    private void PositionPresentationBar()
    {
        if (_presentationBar == null) return;
        _presentationBar.Left = Math.Max(8, (_viewerHost.ClientSize.Width - _presentationBar.Width) / 2);
        _presentationBar.Top = Math.Max(8, _viewerHost.ClientSize.Height - _presentationBar.Height - 18);
        _presentationBar.BringToFront();
    }

    private void UpdatePresentationLabel()
    {
        if (_presentationPageLabel != null)
        {
            _presentationPageLabel.Text = _pageCount > 0 ? $"{_selectedPage} / {_pageCount}" : "0 / 0";
        }
    }

    private void NotifyPresentationMouseMove(Point screenPos)
    {
        if (!_isFullscreen) return;
        var clientPos = _viewerHost.PointToClient(screenPos);
        if (clientPos.Y >= _viewerHost.ClientSize.Height - 85)
        {
            PositionPresentationBar();
            _presentationBar.Visible = true;
            _presentationBar.BringToFront();
            _presentationHideTimer.Stop();
            _presentationHideTimer.Start();
        }
    }
}
