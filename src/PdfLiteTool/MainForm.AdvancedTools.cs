using System.Drawing.Imaging;
using Guna.UI2.WinForms;
using PdfiumViewer;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Security;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private bool _invertPdfColors;
    private Guna2Button _invertToolbarBtn = null!;

    private bool _highlightMode;
    private Guna2Button _highlightToolbarBtn = null!;
    private bool _isDraggingHighlight;
    private Point _highlightDragStart;
    private Rectangle _highlightDragRect;
    // Lưu các vùng highlight theo số trang (1-based) dưới dạng toạ độ chuẩn hoá 0..1 của trang.
    private readonly Dictionary<int, List<RectangleF>> _pendingHighlights = new();

    // ---------------------------------------------------------------
    // 1. Đảo màu nội dung PDF khi đọc ban đêm
    // ---------------------------------------------------------------
    private void ToggleInvertPdfColors()
    {
        var next = _pdfColorFilter == PdfColorFilter.InvertNight ? PdfColorFilter.Normal : PdfColorFilter.InvertNight;
        SetPdfColorFilter(next);
        var oldImg = _invertToolbarBtn.Image;
        _invertToolbarBtn.Image = UiIcons.Create(UiIcons.IconKind.Contrast, _pdfColorFilter != PdfColorFilter.Normal ? AccentColor : RowLabelColor, 15);
        oldImg?.Dispose();
    }

    private static Bitmap InvertBitmap(Image src)
    {
        var bmp = new Bitmap(src.Width, src.Height);
        using var g = Graphics.FromImage(bmp);
        using var attrs = new ImageAttributes();
        var matrix = new ColorMatrix(new[]
        {
            new[] { -1f,  0f,  0f, 0f, 0f },
            new[] {  0f, -1f,  0f, 0f, 0f },
            new[] {  0f,  0f, -1f, 0f, 0f },
            new[] {  0f,  0f,  0f, 1f, 0f },
            new[] {  1f,  1f,  1f, 0f, 1f },
        });
        attrs.SetColorMatrix(matrix);
        g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
        return bmp;
    }

    // ---------------------------------------------------------------
    // 2. Highlight trực tiếp trên trang PDF & lưu vào tệp
    // ---------------------------------------------------------------
    private void ToggleHighlightMode()
    {
        if (_redactMode && !_highlightMode) ToggleRedactMode();
        if (_editTextMode && !_highlightMode) ToggleEditTextMode();
        _highlightMode = !_highlightMode;
        _pageImage.Cursor = _highlightMode ? Cursors.Cross : Cursors.Default;
        _highlightToolbarBtn.FillColor = _highlightMode ? ColorTranslator.FromHtml("#FEF3C7") : RibbonBgColor;
        _highlightToolbarBtn.BorderColor = _highlightMode ? ColorTranslator.FromHtml("#F59E0B") : RibbonBgColor;
        _highlightToolbarBtn.ForeColor = _highlightMode ? ColorTranslator.FromHtml("#B45309") : RowLabelColor;
        var oldImg = _highlightToolbarBtn.Image;
        _highlightToolbarBtn.Image = UiIcons.Create(
            UiIcons.IconKind.Highlight,
            _highlightMode ? ColorTranslator.FromHtml("#B45309") : RowLabelColor,
            15);
        oldImg?.Dispose();

        if (!_highlightMode && _pendingHighlights.Values.Sum(l => l.Count) > 0)
        {
            var res = MessageBox.Show(
                this,
                "Bạn có muốn lưu các vùng Highlight vừa vẽ vào tệp PDF mới không?",
                "Lưu Highlight",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (res == DialogResult.Yes)
            {
                SaveHighlightsToPdf();
            }
        }
    }

    private void PageImage_MouseDown(object? sender, MouseEventArgs e)
    {
        if (_document == null) return;
        if (e.Button == MouseButtons.Left && _ttsPickStartMode)
        {
            int lPage = _viewMode == ReaderViewMode.TwoPage ? GetTwoPagePair(_selectedPage).LeftPage : _selectedPage;
            _ = TryStartTtsAtClickAsync(lPage, _pageImage.Size, e.Location);
            return;
        }
        if (TryBeginEditText(_pageImage, e)) return;
        if (TryBeginSmartSnip(_pageImage, e)) return;
        if (TryBeginTtsRegionSelect(_pageImage, e)) return;
        if (TryBeginMarqueeZoom(_pageImage, e)) return;
        if (TryBeginPan(_pageImage, e)) return;
        if (e.Button == MouseButtons.Right && TryAnnotateMouseDown(e)) return;
        if (e.Button != MouseButtons.Left) return;
        if (TryAnnotateMouseDown(e)) return;
        if (_highlightMode)
        {
            _isDraggingHighlight = true;
            _highlightDragStart = e.Location;
            _highlightDragRect = Rectangle.Empty;
        }
        else if (_redactMode)
        {
            _isDraggingRedact = true;
            _redactDragStart = e.Location;
            _redactDragRect = Rectangle.Empty;
        }
        else
        {
            int leftPage = _viewMode == ReaderViewMode.TwoPage ? GetTwoPagePair(_selectedPage).LeftPage : _selectedPage;
            if (TryActivatePdfLink(leftPage, _pageImage.Size, e.Location)) return;
            if (_isFullscreen && _selectedPage < _pageCount) StepPage(1);
        }
    }

    private void PageImage_MouseDoubleClick(object? sender, MouseEventArgs e)
    {
        TryAnnotateMouseDoubleClick(e);
    }

    private void PageImage_MouseMove(object? sender, MouseEventArgs e)
    {
        if (TryMoveEditText(_pageImage, e)) return;
        if (TryMoveSmartSnip(_pageImage, e)) return;
        if (TryMoveTtsRegionSelect(_pageImage, e)) return;
        if (TryMoveMarqueeZoom(_pageImage, e)) return;
        if (TryMovePan(_pageImage, e)) return;
        if (TryAnnotateMouseMove(e)) return;
        if (_isDraggingHighlight)
        {
            int x = Math.Clamp(Math.Min(_highlightDragStart.X, e.X), 0, _pageImage.Width);
            int y = Math.Clamp(Math.Min(_highlightDragStart.Y, e.Y), 0, _pageImage.Height);
            int r = Math.Clamp(Math.Max(_highlightDragStart.X, e.X), 0, _pageImage.Width);
            int b = Math.Clamp(Math.Max(_highlightDragStart.Y, e.Y), 0, _pageImage.Height);
            _highlightDragRect = new Rectangle(x, y, r - x, b - y);
            _pageImage.Invalidate();
        }
        else if (_isDraggingRedact)
        {
            int x = Math.Clamp(Math.Min(_redactDragStart.X, e.X), 0, _pageImage.Width);
            int y = Math.Clamp(Math.Min(_redactDragStart.Y, e.Y), 0, _pageImage.Height);
            int r = Math.Clamp(Math.Max(_redactDragStart.X, e.X), 0, _pageImage.Width);
            int b = Math.Clamp(Math.Max(_redactDragStart.Y, e.Y), 0, _pageImage.Height);
            _redactDragRect = new Rectangle(x, y, r - x, b - y);
            _pageImage.Invalidate();
        }
        else
        {
            int leftPage = _viewMode == ReaderViewMode.TwoPage ? GetTwoPagePair(_selectedPage).LeftPage : _selectedPage;
            var hoverLink = _document != null && !_highlightMode && !_redactMode
                ? FindLinkAtPoint(leftPage, _pageImage.Size, e.Location)
                : null;
            _pageImage.Cursor = hoverLink != null ? Cursors.Hand : (_handPanMode ? Cursors.Hand : Cursors.Default);
            UpdateLinkPeekHover(hoverLink, _pageImage.PointToScreen(e.Location));
            UpdateOverlayMousePosition(_pageImage, e.Location);
            if (_isFullscreen) NotifyPresentationMouseMove(_pageImage.PointToScreen(e.Location));
        }
    }

    private void PageImage_MouseUp(object? sender, MouseEventArgs e)
    {
        int leftPage = _viewMode == ReaderViewMode.TwoPage ? GetTwoPagePair(_selectedPage).LeftPage : _selectedPage;
        if (TryEndEditText(_pageImage, leftPage)) return;
        if (TryEndSmartSnip(_pageImage, leftPage)) return;
        if (TryEndTtsRegionSelect(_pageImage, leftPage)) return;
        if (TryEndMarqueeZoom(_pageImage)) return;
        if (TryEndPan(_pageImage, e, leftPage, _pageImage.Size)) return;
        if (TryAnnotateMouseUp(e)) return;
        if (_isDraggingHighlight)
        {
            _isDraggingHighlight = false;
            if (_highlightDragRect.Width >= 8 && _highlightDragRect.Height >= 6 && _pageImage.Width > 0 && _pageImage.Height > 0)
            {
                var norm = new RectangleF(
                    _highlightDragRect.X / (float)_pageImage.Width,
                    _highlightDragRect.Y / (float)_pageImage.Height,
                    _highlightDragRect.Width / (float)_pageImage.Width,
                    _highlightDragRect.Height / (float)_pageImage.Height);
                if (!_pendingHighlights.TryGetValue(_selectedPage, out var list))
                {
                    list = new List<RectangleF>();
                    _pendingHighlights[_selectedPage] = list;
                }
                list.Add(norm);
            }
            _highlightDragRect = Rectangle.Empty;
            _pageImage.Invalidate();
        }
        else if (_isDraggingRedact)
        {
            _isDraggingRedact = false;
            if (_redactDragRect.Width >= 8 && _redactDragRect.Height >= 6 && _pageImage.Width > 0 && _pageImage.Height > 0)
            {
                var norm = new RectangleF(
                    _redactDragRect.X / (float)_pageImage.Width,
                    _redactDragRect.Y / (float)_pageImage.Height,
                    _redactDragRect.Width / (float)_pageImage.Width,
                    _redactDragRect.Height / (float)_pageImage.Height);
                if (!_pendingRedactions.TryGetValue(_selectedPage, out var list))
                {
                    list = new List<RectangleF>();
                    _pendingRedactions[_selectedPage] = list;
                }
                list.Add(norm);
            }
            _redactDragRect = Rectangle.Empty;
            _pageImage.Invalidate();
        }
    }

    private void PageImage_Paint(object? sender, PaintEventArgs e)
    {
        if (_pageImage.Width <= 0 || _pageImage.Height <= 0) return;
        int leftPage = _viewMode == ReaderViewMode.TwoPage ? GetTwoPagePair(_selectedPage).LeftPage : _selectedPage;
        DrawSearchHighlightsForPage(e.Graphics, leftPage, _pageImage.Size);
        DrawTtsHighlightForPage(e.Graphics, leftPage, _pageImage.Size);

        using var fill = new SolidBrush(Color.FromArgb(95, 253, 224, 71));
        using var border = new Pen(Color.FromArgb(190, 234, 179, 8), 1.5f);

        if (_pendingHighlights.TryGetValue(_selectedPage, out var list))
        {
            foreach (var norm in list)
            {
                var r = new RectangleF(
                    norm.X * _pageImage.Width,
                    norm.Y * _pageImage.Height,
                    norm.Width * _pageImage.Width,
                    norm.Height * _pageImage.Height);
                e.Graphics.FillRectangle(fill, r);
                e.Graphics.DrawRectangle(border, r.X, r.Y, r.Width, r.Height);
            }
        }

        if (_isDraggingHighlight && _highlightDragRect.Width > 0 && _highlightDragRect.Height > 0)
        {
            e.Graphics.FillRectangle(fill, _highlightDragRect);
            e.Graphics.DrawRectangle(border, _highlightDragRect);
        }

        if (_pendingRedactions.TryGetValue(_selectedPage, out var redactList))
        {
            foreach (var norm in redactList)
            {
                var r = new RectangleF(
                    norm.X * _pageImage.Width,
                    norm.Y * _pageImage.Height,
                    norm.Width * _pageImage.Width,
                    norm.Height * _pageImage.Height);
                e.Graphics.FillRectangle(Brushes.Black, r);
            }
        }

        if (_isDraggingRedact && _redactDragRect.Width > 0 && _redactDragRect.Height > 0)
        {
            e.Graphics.FillRectangle(Brushes.Black, _redactDragRect);
        }

        if (_isMarqueeZoom && _marqueeTargetPic == _pageImage && _marqueeRect.Width > 2 && _marqueeRect.Height > 2)
        {
            DrawMarqueeOverlay(e.Graphics, _marqueeRect);
        }
        DrawSmartSnipOverlay(e.Graphics);
        DrawEditTextOverlay(e.Graphics);
        DrawTtsRegionOverlay(e.Graphics, _pageImage);
        DrawReaderSpicesOverlay(e.Graphics, _pageImage, _pageImage.Image);
        DrawAnnotationsOnPageImage(e.Graphics);
    }

    private void SaveHighlightsToPdf()
    {
        if (_document == null || _filePath == null || _pendingHighlights.Count == 0) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF có Highlight",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_highlight.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            var brush = new XSolidBrush(XColor.FromArgb(95, 253, 224, 71));

            foreach (var kv in _pendingHighlights)
            {
                int pageIdx = kv.Key - 1;
                if (pageIdx < 0 || pageIdx >= doc.PageCount) continue;
                var page = doc.Pages[pageIdx];
                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                foreach (var norm in kv.Value)
                {
                    gfx.DrawRectangle(
                        brush,
                        norm.X * page.Width.Point,
                        norm.Y * page.Height.Point,
                        norm.Width * page.Width.Point,
                        norm.Height * page.Height.Point);
                }
            }

            doc.Save(saveDlg.FileName);
            AppLogger.Info("Highlight", $"Đã lưu {_pendingHighlights.Count} vùng highlight vào '{saveDlg.FileName}'");
            _pendingHighlights.Clear();
            MessageBox.Show(this, $"Đã lưu Highlight vào \"{Path.GetFileName(saveDlg.FileName)}\".", "Highlight PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Highlight", "Lưu Highlight thất bại", ex);
            MessageBox.Show(this, $"Lưu Highlight thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 3. So sánh 2 tệp PDF cạnh nhau (Split View)
    // ---------------------------------------------------------------
    private void OpenComparePdfDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở tệp PDF thứ nhất trước khi so sánh.", "So sánh PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var openDlg = new OpenFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Chọn tệp PDF thứ hai để so sánh cạnh nhau",
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK) return;

        var rightDoc = LoadPdfWithPasswordRetry(openDlg.FileName);
        if (rightDoc == null) return;

        using (rightDoc)
        using (var cmpDlg = new Form
        {
            Text = $"So sánh PDF — {Path.GetFileName(_filePath)}  ↔  {Path.GetFileName(openDlg.FileName)}",
            Width = 1200,
            Height = 760,
            StartPosition = FormStartPosition.CenterParent,
        })
        {
            int leftPage = Math.Clamp(_selectedPage, 1, _pageCount);
            int rightOffset = 0;

            var topBar = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = UiTheme.SurfaceAlt, Padding = new Padding(12, 6, 12, 6) };
            var prevBtn = new Button { Text = "◀ Trước", Width = 92, Height = 30, Dock = DockStyle.Left };
            var nextBtn = new Button { Text = "Sau ▶", Width = 92, Height = 30, Dock = DockStyle.Right };
            var rightShiftPanel = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(0, 2, 8, 0) };
            var shiftMinusBtn = new Button { Text = "Phải -1", Width = 64, Height = 26 };
            var shiftPlusBtn = new Button { Text = "Phải +1", Width = 64, Height = 26 };
            var textDiffBtn = new Button { Text = "So sánh chữ (Diff)", Width = 128, Height = 26 };
            var syncChk = new CheckBox { Text = "Đồng bộ cuộn", Checked = true, AutoSize = true, Margin = new Padding(8, 5, 4, 0) };
            textDiffBtn.Click += (_, _) => OpenTextDiffCompareDialog(openDlg.FileName);
            rightShiftPanel.Controls.AddRange(new Control[] { textDiffBtn, syncChk, shiftMinusBtn, shiftPlusBtn });

            var pageLbl = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 9.2f, FontStyle.Bold) };
            topBar.Controls.Add(pageLbl);
            topBar.Controls.Add(rightShiftPanel);
            topBar.Controls.Add(prevBtn);
            topBar.Controls.Add(nextBtn);

            var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = ViewerBgColor };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            var leftPic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = ViewerBgColor, Padding = new Padding(8) };
            var rightPic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = ViewerBgColor, Padding = new Padding(8) };
            split.Controls.Add(leftPic, 0, 0);
            split.Controls.Add(rightPic, 1, 0);

            int rightPage = Math.Clamp(leftPage + rightOffset, 1, rightDoc.PageCount);

            void RenderBoth()
            {
                leftPage = Math.Clamp(leftPage, 1, _pageCount);
                if (syncChk.Checked)
                {
                    rightPage = Math.Clamp(leftPage + rightOffset, 1, rightDoc.PageCount);
                }
                else
                {
                    rightPage = Math.Clamp(rightPage, 1, rightDoc.PageCount);
                }
                pageLbl.Text = $"Trái: {leftPage}/{_pageCount}   ↔   Phải: {rightPage}/{rightDoc.PageCount}   (Lệch: {rightOffset:+#;-#;0})";

                var oldL = leftPic.Image;
                leftPic.Image = _document.Render(leftPage - 1, 700, 950, 110, 110, false);
                oldL?.Dispose();

                var oldR = rightPic.Image;
                rightPic.Image = rightDoc.Render(rightPage - 1, 700, 950, 110, 110, false);
                oldR?.Dispose();
            }

            void StepCompare(int delta)
            {
                leftPage = Math.Clamp(leftPage + delta, 1, _pageCount);
                if (!syncChk.Checked) rightPage = Math.Clamp(rightPage + delta, 1, rightDoc.PageCount);
                RenderBoth();
            }

            prevBtn.Click += (_, _) => StepCompare(-1);
            nextBtn.Click += (_, _) => StepCompare(1);
            shiftMinusBtn.Click += (_, _) => { rightOffset--; rightPage = Math.Clamp(rightPage - 1, 1, rightDoc.PageCount); RenderBoth(); };
            shiftPlusBtn.Click += (_, _) => { rightOffset++; rightPage = Math.Clamp(rightPage + 1, 1, rightDoc.PageCount); RenderBoth(); };
            syncChk.CheckedChanged += (_, _) => { if (syncChk.Checked) rightOffset = rightPage - leftPage; RenderBoth(); };
            cmpDlg.MouseWheel += (_, me) => StepCompare(me.Delta < 0 ? 1 : -1);

            cmpDlg.Controls.Add(split);
            cmpDlg.Controls.Add(topBar);
            UiTheme.StyleDialog(cmpDlg);
            RenderBoth();
            cmpDlg.ShowDialog(this);

            leftPic.Image?.Dispose();
            rightPic.Image?.Dispose();
        }
    }

    // ---------------------------------------------------------------
    // 4. Cắt lề / Crop trang PDF
    // ---------------------------------------------------------------
    private void CropPdfPages()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi cắt lề.", "Cắt lề PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Cắt lề trang PDF (mm)",
            Width = 340,
            Height = 270,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };

        NumericUpDown MakeMmInput() => new() { Minimum = 0, Maximum = 100, Value = 10, Width = 125 };
        var leftNum = MakeMmInput();
        var rightNum = MakeMmInput();
        var topNum = MakeMmInput();
        var bottomNum = MakeMmInput();

        var grid = new TableLayoutPanel { Width = 290, Height = 104, ColumnCount = 2, RowCount = 4 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.Controls.Add(new Label { Text = "Lề trái (mm):", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 0);
        grid.Controls.Add(leftNum, 1, 0);
        grid.Controls.Add(new Label { Text = "Lề phải (mm):", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 1);
        grid.Controls.Add(rightNum, 1, 1);
        grid.Controls.Add(new Label { Text = "Lề trên (mm):", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 2);
        grid.Controls.Add(topNum, 1, 2);
        grid.Controls.Add(new Label { Text = "Lề dưới (mm):", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 3);
        grid.Controls.Add(bottomNum, 1, 3);

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290, Margin = new Padding(0, 6, 0, 12) };
        scopeCombo.Items.Add($"Chỉ trang hiện tại (Trang {_selectedPage})");
        scopeCombo.Items.Add($"Tất cả {_pageCount} trang");
        scopeCombo.SelectedIndex = 1;

        var btns = new FlowLayoutPanel { Width = 290, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80 };
        var okBtn = new Button { Text = "Cắt & Lưu...", DialogResult = DialogResult.OK, Width = 110 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);

        layout.Controls.Add(grid);
        layout.Controls.Add(scopeCombo);
        layout.Controls.Add(btns);
        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã cắt lề",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_cat_le.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            const double mmToPt = 72.0 / 25.4;
            double l = (double)leftNum.Value * mmToPt;
            double r = (double)rightNum.Value * mmToPt;
            double t = (double)topNum.Value * mmToPt;
            double b = (double)bottomNum.Value * mmToPt;
            bool allPages = scopeCombo.SelectedIndex == 1;

            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            int start = allPages ? 0 : _selectedPage - 1;
            int end = allPages ? doc.PageCount - 1 : _selectedPage - 1;

            for (int i = start; i <= end; i++)
            {
                var page = doc.Pages[i];
                var box = page.CropBox.IsZero ? page.MediaBox : page.CropBox;
                double x1 = box.X1 + l;
                double y1 = box.Y1 + b;
                double x2 = Math.Max(x1 + 20, box.X2 - r);
                double y2 = Math.Max(y1 + 20, box.Y2 - t);
                page.CropBox = new PdfSharp.Pdf.PdfRectangle(new XPoint(x1, y1), new XPoint(x2, y2));
            }

            doc.Save(saveDlg.FileName);
            AppLogger.Info("CropPages", $"Đã cắt lề '{_filePath}' -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã cắt lề và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Cắt lề PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("CropPages", "Cắt lề thất bại", ex);
            MessageBox.Show(this, $"Cắt lề thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 5. Gỡ mật khẩu PDF & Chỉnh sửa Metadata
    // ---------------------------------------------------------------
    private void UnlockPdfDocument()
    {
        using var openDlg = new OpenFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Chọn tệp PDF có mật khẩu cần gỡ",
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK) return;

        string? pwd = PromptForOpenPassword(Path.GetFileName(openDlg.FileName), null);
        if (pwd == null) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã gỡ mật khẩu",
            FileName = $"{Path.GetFileNameWithoutExtension(openDlg.FileName)}_unlocked.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var input = SharpPdfReader.Open(openDlg.FileName, pwd, SharpPdfOpenMode.Import);
            using var output = new SharpPdfDocument();
            foreach (var page in input.Pages) output.AddPage(page);
            output.Save(saveDlg.FileName);
            AppLogger.Info("UnlockPdf", $"Đã gỡ mật khẩu '{openDlg.FileName}' -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã gỡ mật khẩu và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Gỡ mật khẩu", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("UnlockPdf", "Gỡ mật khẩu thất bại", ex);
            MessageBox.Show(this, $"Không thể gỡ mật khẩu (sai mật khẩu hoặc không hỗ trợ):\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void EditPdfMetadata()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi sửa Metadata.", "Metadata PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            using var dlg = new Form
            {
                Text = "Thông tin Metadata PDF",
                Width = 400,
                Height = 290,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                FormBorderStyle = FormBorderStyle.FixedDialog,
            };

            var titleBox = new TextBox { Width = 250, Text = doc.Info.Title };
            var authorBox = new TextBox { Width = 250, Text = doc.Info.Author };
            var subjectBox = new TextBox { Width = 250, Text = doc.Info.Subject };
            var keywordsBox = new TextBox { Width = 250, Text = doc.Info.Keywords };

            var grid = new TableLayoutPanel { Dock = DockStyle.Top, Height = 175, ColumnCount = 2, RowCount = 4, Padding = new Padding(14) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.Controls.Add(new Label { Text = "Tiêu đề:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 0);
            grid.Controls.Add(titleBox, 1, 0);
            grid.Controls.Add(new Label { Text = "Tác giả:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 1);
            grid.Controls.Add(authorBox, 1, 1);
            grid.Controls.Add(new Label { Text = "Chủ đề:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 2);
            grid.Controls.Add(subjectBox, 1, 2);
            grid.Controls.Add(new Label { Text = "Từ khoá:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 3);
            grid.Controls.Add(keywordsBox, 1, 3);

            var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(14, 6, 14, 6) };
            var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 80 };
            var okBtn = new Button { Text = "Lưu...", DialogResult = DialogResult.OK, Width = 96 };
            btns.Controls.Add(cancelBtn);
            btns.Controls.Add(okBtn);

            dlg.Controls.Add(grid);
            dlg.Controls.Add(btns);
            dlg.AcceptButton = okBtn;
            dlg.CancelButton = cancelBtn;
            UiTheme.StyleDialog(dlg);

            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            using var saveDlg = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF đã cập nhật Metadata",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_metadata.pdf",
            };
            if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

            doc.Info.Title = titleBox.Text;
            doc.Info.Author = authorBox.Text;
            doc.Info.Subject = subjectBox.Text;
            doc.Info.Keywords = keywordsBox.Text;
            doc.Save(saveDlg.FileName);
            AppLogger.Info("Metadata", $"Đã lưu Metadata cho '{_filePath}' -> '{saveDlg.FileName}'");

            MessageBox.Show(this, $"Đã lưu Metadata vào \"{Path.GetFileName(saveDlg.FileName)}\".", "Metadata PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Metadata", "Sửa Metadata thất bại", ex);
            MessageBox.Show(this, $"Sửa Metadata thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 6. Thao tác nhanh trên Sidebar (menu chuột phải & phím Delete)
    // ---------------------------------------------------------------
    private void AttachThumbnailContextMenu(Guna2Panel thumb, int pageNumber)
    {
        var menu = new ContextMenuStrip();
        var upItem = new ToolStripMenuItem("Chuyển trang lên trước") { Enabled = pageNumber > 1 };
        upItem.Click += (_, _) => QuickMovePageFromSidebar(pageNumber, -1);

        var downItem = new ToolStripMenuItem("Chuyển trang xuống sau") { Enabled = pageNumber < _pageCount };
        downItem.Click += (_, _) => QuickMovePageFromSidebar(pageNumber, 1);

        var insertBeforeItem = new ToolStripMenuItem("Chèn PDF / Ảnh vào TRƯỚC trang này...");
        insertBeforeItem.Click += (_, _) => InsertFromFileAtPage(pageNumber, insertAfter: false);

        var insertAfterItem = new ToolStripMenuItem("Chèn PDF / Ảnh vào SAU trang này...");
        insertAfterItem.Click += (_, _) => InsertFromFileAtPage(pageNumber, insertAfter: true);

        var dupItem = new ToolStripMenuItem("Nhân bản trang này...");
        dupItem.Click += (_, _) => { SetSelectedPage(pageNumber); DuplicateCurrentPage(); };

        var replaceItem = new ToolStripMenuItem("Thay thế trang này bằng PDF khác...");
        replaceItem.Click += (_, _) => ReplacePagesFromPdf(pageNumber);

        var delItem = new ToolStripMenuItem("Xoá trang này (Delete)") { Enabled = _pageCount > 1 };
        delItem.Click += (_, _) => QuickDeleteSinglePage(pageNumber);

        menu.Items.Add(upItem);
        menu.Items.Add(downItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(insertBeforeItem);
        menu.Items.Add(insertAfterItem);
        menu.Items.Add(dupItem);
        menu.Items.Add(replaceItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(delItem);
        thumb.ContextMenuStrip = menu;
        foreach (Control child in thumb.Controls) child.ContextMenuStrip = menu;
    }

    private void QuickMovePageFromSidebar(int pageNumber, int delta)
    {
        if (_document == null || _filePath == null) return;
        int target = pageNumber + delta;
        if (target < 1 || target > _pageCount) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi đổi vị trí trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_sap_xep.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var order = Enumerable.Range(0, _pageCount).ToList();
            int idxA = pageNumber - 1;
            int idxB = target - 1;
            (order[idxA], order[idxB]) = (order[idxB], order[idxA]);

            using var input = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var output = new SharpPdfDocument();
            foreach (var idx in order) output.AddPage(input.Pages[idx]);
            output.Save(saveDlg.FileName);
            LoadDocument(saveDlg.FileName);
            SetSelectedPage(target);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Đổi vị trí trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void QuickDeleteSinglePage(int pageNumber)
    {
        if (_document == null || _filePath == null || _pageCount < 2) return;
        var res = MessageBox.Show(
            this,
            $"Bạn có chắc muốn xoá Trang {pageNumber} và lưu thành tệp mới?",
            "Xoá trang",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (res != DialogResult.Yes) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF sau khi xoá trang",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_da_xoa_t{pageNumber}.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var input = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            using var output = new SharpPdfDocument();
            for (int i = 0; i < input.PageCount; i++)
            {
                if (i + 1 != pageNumber) output.AddPage(input.Pages[i]);
            }
            output.Save(saveDlg.FileName);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Xoá trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------------------------------------------------------------
    // 7. Copy văn bản trang hiện tại, Toàn màn hình (F11), Dán ảnh Ctrl+V
    // ---------------------------------------------------------------
    private bool _isFullscreen;
    private FormWindowState _prevWindowState;
    private FormBorderStyle _prevBorderStyle;
    private bool _prevLeftOpenBeforeFs;
    private bool _prevRightOpenBeforeFs;

    private void CopyCurrentPageText()
    {
        if (_document == null || _selectedPage < 1)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước.", "Copy chữ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var text = _document.GetPdfText(_selectedPage - 1)?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            MessageBox.Show(
                this,
                $"Trang {_selectedPage} không có lớp văn bản (có thể là ảnh scan).\nHãy bật OCR ở panel phải để nhận dạng chữ.",
                "Copy chữ",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        Clipboard.SetText(text);
        AppLogger.Info("CopyText", $"Đã copy {text.Length} ký tự từ trang {_selectedPage} của '{_filePath}'");
        MessageBox.Show(this, $"Đã copy {text.Length} ký tự từ Trang {_selectedPage} vào Clipboard.", "Copy chữ", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _isFullscreen = true;
            _prevWindowState = WindowState;
            _prevBorderStyle = FormBorderStyle;
            _prevLeftOpenBeforeFs = _leftOpen;
            _prevRightOpenBeforeFs = _rightOpen;

            _ribbonBar.Visible = false;
            _tabStripHost.Visible = false;
            _statusBarPanel.Visible = false;
            _leftPanel.Visible = false;
            _leftCollapsedRail.Visible = false;
            _rightPanel.Visible = false;
            _rightCollapsedRail.Visible = false;

            _viewerHost.BackColor = ColorTranslator.FromHtml("#111318");
            _continuousCanvas.BackColor = _viewerHost.BackColor;

            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            if (_document != null) FitToPage();
            PositionPresentationBar();
            UpdatePresentationLabel();
            _presentationBar.Visible = true;
            _presentationHideTimer.Stop();
            _presentationHideTimer.Start();
        }
        else
        {
            _isFullscreen = false;
            _presentationHideTimer.Stop();
            _presentationBar.Visible = false;
            _viewerHost.BackColor = ViewerBgColor;
            _continuousCanvas.BackColor = ViewerBgColor;

            FormBorderStyle = _prevBorderStyle;
            WindowState = _prevWindowState;

            _ribbonBar.Visible = true;
            _tabStripHost.Visible = true;
            _statusBarPanel.Visible = true;
            SetLeftPanelOpen(_prevLeftOpenBeforeFs);
            SetRightPanelOpen(_prevRightOpenBeforeFs);
            if (_document != null) FitToWidth(maxZoom: 1f);
        }
    }

    private void CreatePdfFromClipboardImage()
    {
        if (!Clipboard.ContainsImage())
        {
            MessageBox.Show(this, "Clipboard hiện không có ảnh nào. Hãy chụp màn hình hoặc copy một ảnh trước khi nhấn Ctrl+V.", "Dán ảnh → PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var img = Clipboard.GetImage();
        if (img == null) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu ảnh từ Clipboard thành PDF",
            FileName = $"clipboard_{DateTime.Now:yyyyMMdd_HHmmss}.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var ms = new MemoryStream();
            img.Save(ms, ImageFormat.Png);
            ms.Position = 0;

            using var doc = new SharpPdfDocument();
            var page = doc.AddPage();
            using var xImg = XImage.FromStream(ms);
            page.Width = XUnit.FromPoint(xImg.PointWidth);
            page.Height = XUnit.FromPoint(xImg.PointHeight);
            using var gfx = XGraphics.FromPdfPage(page);
            gfx.DrawImage(xImg, 0, 0, page.Width.Point, page.Height.Point);

            doc.Save(saveDlg.FileName);
            AppLogger.Info("ClipboardToPdf", $"Đã tạo PDF từ Clipboard -> '{saveDlg.FileName}'");
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("ClipboardToPdf", "Tạo PDF từ Clipboard thất bại", ex);
            MessageBox.Show(this, $"Tạo PDF từ Clipboard thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
