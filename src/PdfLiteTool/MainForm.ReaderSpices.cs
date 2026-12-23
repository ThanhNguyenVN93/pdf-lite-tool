using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Guna.UI2.WinForms;
using PdfiumViewer;

namespace PdfLiteTool;

public partial class MainForm
{
    private enum PdfColorFilter
    {
        Normal,
        InvertNight,
        SepiaPaper,
        EInkGrayscale,
    }

    // ---------------------------------------------------------------
    // 1. Bộ lọc màu đọc êm mắt (Normal / Invert / Sepia / E-Ink)
    // ---------------------------------------------------------------
    private PdfColorFilter _pdfColorFilter = PdfColorFilter.Normal;

    private void SetPdfColorFilter(PdfColorFilter filter)
    {
        _pdfColorFilter = filter;
        _invertPdfColors = filter == PdfColorFilter.InvertNight;
        _continuousCanvas?.ClearCache();
        RenderCurrentPage();
        if (_splitViewActive) RenderSplitViewPage();
        UpdateInvertButtonVisual();
    }

    private void UpdateInvertButtonVisual()
    {
        if (_invertToolbarBtn == null) return;
        bool active = _pdfColorFilter != PdfColorFilter.Normal;
        _invertToolbarBtn.FillColor = active ? UiTheme.AccentSoft : RibbonBgColor;
        _invertToolbarBtn.BorderColor = active ? UiTheme.AccentBorder : RibbonBgColor;
        _invertToolbarBtn.ForeColor = active ? AccentColor : RowLabelColor;
    }

    private Image ApplyActiveColorFilter(Image source)
    {
        if (_pdfColorFilter == PdfColorFilter.Normal) return source;
        if (_pdfColorFilter == PdfColorFilter.InvertNight)
        {
            var inv = InvertBitmap(source);
            source.Dispose();
            return inv;
        }

        ColorMatrix cm = _pdfColorFilter == PdfColorFilter.SepiaPaper
            ? new ColorMatrix(new[]
            {
                new[] { 0.96f, 0.00f, 0.00f, 0f, 0f },
                new[] { 0.00f, 0.91f, 0.00f, 0f, 0f },
                new[] { 0.00f, 0.00f, 0.78f, 0f, 0f },
                new[] { 0.00f, 0.00f, 0.00f, 1f, 0f },
                new[] { 0.02f, 0.01f, -0.02f, 0f, 1f },
            })
            : new ColorMatrix(new[] // E-Ink Grayscale + slight contrast boost
            {
                new[] { 0.33f, 0.33f, 0.33f, 0f, 0f },
                new[] { 0.59f, 0.59f, 0.59f, 0f, 0f },
                new[] { 0.11f, 0.11f, 0.11f, 0f, 0f },
                new[] { 0.00f, 0.00f, 0.00f, 1f, 0f },
                new[] { -0.02f, -0.02f, -0.02f, 0f, 1f },
            });

        var result = new Bitmap(source.Width, source.Height);
        using (var g = Graphics.FromImage(result))
        using (var attrs = new ImageAttributes())
        {
            attrs.SetColorMatrix(cm);
            g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height),
                0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attrs);
        }
        source.Dispose();
        return result;
    }

    // ---------------------------------------------------------------
    // 2. Thước đọc dòng (Reading Ruler) & Kính lúp (Loupe - giữ phím Z)
    // ---------------------------------------------------------------
    private bool _readingRulerActive;
    private bool _loupeToggleActive;
    private bool _loupeKeyHeld;
    private Control? _activeOverlayHost;
    private Point _activeOverlayMousePt;

    private bool IsLoupeVisible => _loupeToggleActive || _loupeKeyHeld;

    private void ToggleReadingRuler()
    {
        _readingRulerActive = !_readingRulerActive;
        InvalidateActiveViewer();
    }

    private void ToggleLoupeMode()
    {
        _loupeToggleActive = !_loupeToggleActive;
        InvalidateActiveViewer();
    }

    private void UpdateOverlayMousePosition(Control host, Point clientPt)
    {
        if (!_readingRulerActive && !IsLoupeVisible) return;
        _activeOverlayHost = host;
        _activeOverlayMousePt = clientPt;
        host.Invalidate();
    }

    private void DrawReaderSpicesOverlay(Graphics g, Control host, Image? pageImage = null)
    {
        if (_activeOverlayHost != host) return;

        if (_readingRulerActive)
        {
            int y = _activeOverlayMousePt.Y;
            const int bandHalf = 14;
            using var dim = new SolidBrush(Color.FromArgb(42, 0, 0, 0));
            if (y - bandHalf > 0)
            {
                g.FillRectangle(dim, 0, 0, host.Width, y - bandHalf);
            }
            if (y + bandHalf < host.Height)
            {
                g.FillRectangle(dim, 0, y + bandHalf, host.Width, host.Height - (y + bandHalf));
            }
            using var linePen = new Pen(Color.FromArgb(170, AccentColor), 1.5f);
            g.DrawLine(linePen, 0, y - bandHalf, host.Width, y - bandHalf);
            g.DrawLine(linePen, 0, y + bandHalf, host.Width, y + bandHalf);
        }

        if (IsLoupeVisible && pageImage != null && host.Width > 0 && host.Height > 0)
        {
            const int radius = 84;
            const float zoomFactor = 2.4f;
            int cx = _activeOverlayMousePt.X;
            int cy = _activeOverlayMousePt.Y;

            var destRect = new Rectangle(cx - radius, cy - radius, radius * 2, radius * 2);
            float srcHalfW = (radius / zoomFactor) * (pageImage.Width / (float)host.Width);
            float srcHalfH = (radius / zoomFactor) * (pageImage.Height / (float)host.Height);
            float srcCx = cx * (pageImage.Width / (float)host.Width);
            float srcCy = cy * (pageImage.Height / (float)host.Height);
            var srcRect = new RectangleF(srcCx - srcHalfW, srcCy - srcHalfH, srcHalfW * 2, srcHalfH * 2);

            var state = g.Save();
            using var path = new GraphicsPath();
            path.AddEllipse(destRect);
            g.SetClip(path);
            g.FillRectangle(Brushes.White, destRect);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(pageImage, destRect, srcRect, GraphicsUnit.Pixel);
            g.Restore(state);

            using var borderPen = new Pen(AccentColor, 2.5f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawEllipse(borderPen, destRect);
        }
    }

    // ---------------------------------------------------------------
    // 3. Lưới thu nhỏ toàn trang (Page Grid Overview - Ctrl+Shift+T)
    // ---------------------------------------------------------------
    private void OpenPageGridOverview()
    {
        if (_document == null || _pageCount <= 0) return;

        using var dlg = new Form
        {
            Text = $"Tổng quan các trang — {Path.GetFileName(_filePath ?? "Tài liệu")} ({_pageCount} trang)",
            Width = 1040,
            Height = 720,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = ViewerBgColor,
            ForeColor = TextColor,
        };

        var topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 40,
            BackColor = UiTheme.Surface,
            Padding = new Padding(14, 7, 14, 7),
        };
        var hintLbl = new Label
        {
            Text = "Bấm vào trang bất kỳ để nhảy tới ngay • Trang đang xem có viền nổi bật",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 9f),
        };
        topBar.Controls.Add(hintLbl);

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = ViewerBgColor,
            Padding = new Padding(18),
        };

        var pinnedSet = GetCurrentFileBookmarks().Select(b => b.Page).ToHashSet();
        var createdThumbs = new List<Image>();

        for (int i = 1; i <= _pageCount; i++)
        {
            int pageNum = i;
            var sizePts = _document.PageSizes[i - 1];
            const int tw = 148;
            int th = Math.Clamp((int)Math.Round(tw * (sizePts.Height / Math.Max(1f, sizePts.Width))), 100, 220);

            var card = new Guna2Panel
            {
                Size = new Size(tw + 12, th + 32),
                BorderRadius = 8,
                BorderThickness = pageNum == _selectedPage ? 2 : 1,
                BorderColor = pageNum == _selectedPage ? AccentColor : BorderColor,
                FillColor = UiTheme.Surface,
                Margin = new Padding(8),
                Cursor = Cursors.Hand,
            };

            var img = _document.Render(i - 1, tw, th, BaseDpi, BaseDpi, _rotation, PdfRenderFlags.Annotations);
            createdThumbs.Add(img);
            var pic = new PictureBox
            {
                Image = img,
                Location = new Point(6, 6),
                Size = new Size(tw, th),
                SizeMode = PictureBoxSizeMode.StretchImage,
                Cursor = Cursors.Hand,
            };
            var lbl = new Label
            {
                Text = pinnedSet.Contains(pageNum) ? $"📌 Trang {pageNum}" : $"Trang {pageNum}",
                Location = new Point(6, th + 8),
                Size = new Size(tw, 20),
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = pageNum == _selectedPage ? AccentColor : TextColor,
                Font = new Font("Segoe UI", 8.25f, FontStyle.Bold),
                Cursor = Cursors.Hand,
            };

            void PickPage(object? s, EventArgs e)
            {
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
                NavigateToPage(pageNum, recordHistory: true);
            }
            card.Click += PickPage;
            pic.Click += PickPage;
            lbl.Click += PickPage;

            card.Controls.Add(pic);
            card.Controls.Add(lbl);
            flow.Controls.Add(card);
        }

        dlg.Controls.Add(flow);
        dlg.Controls.Add(topBar);
        dlg.CancelButton = new Button { DialogResult = DialogResult.Cancel };
        dlg.ShowDialog(this);

        foreach (var img in createdThumbs) img.Dispose();
    }
}
