using System.Drawing.Imaging;
using Guna.UI2.WinForms;
using PdfiumViewer;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 1. Xem trước trang đích khi rê chuột lên Link (Link / Footnote Peek)
    // ---------------------------------------------------------------
    private Guna2Panel _linkPeekPopup = null!;
    private PictureBox _linkPeekPic = null!;
    private Label _linkPeekTitle = null!;
    private System.Windows.Forms.Timer _linkPeekTimer = null!;
    private int _pendingPeekPage;
    private Point _pendingPeekScreenPt;
    private int _shownPeekPage;

    private void InitializeLinkPeekControls()
    {
        _linkPeekPopup = new Guna2Panel
        {
            Size = new Size(220, 270),
            BorderRadius = 10,
            BorderThickness = 1,
            BorderColor = UiTheme.BorderStrong,
            FillColor = UiTheme.Surface,
            Padding = new Padding(8, 6, 8, 8),
            Visible = false,
            ShadowDecoration = { Enabled = true, Color = Color.Black, Depth = 12 },
        };

        _linkPeekTitle = new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = AccentColor,
            Font = new Font("Segoe UI", 8.25f, FontStyle.Bold),
            BackColor = Color.Transparent,
        };
        _linkPeekPic = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.White,
        };
        _linkPeekPopup.Controls.Add(_linkPeekPic);
        _linkPeekPopup.Controls.Add(_linkPeekTitle);
        _viewerHost.Controls.Add(_linkPeekPopup);

        _linkPeekTimer = new System.Windows.Forms.Timer { Interval = 260 };
        _linkPeekTimer.Tick += (_, _) =>
        {
            _linkPeekTimer.Stop();
            ShowLinkPeekNow(_pendingPeekPage, _pendingPeekScreenPt);
        };
    }

    private void UpdateLinkPeekHover(PdfPageLink? link, Point screenPt)
    {
        if (_document == null || link == null || !link.TargetPage.HasValue)
        {
            HideLinkPeek();
            return;
        }

        int targetPage = link.TargetPage.Value + 1;
        if (targetPage < 1 || targetPage > _pageCount)
        {
            HideLinkPeek();
            return;
        }

        if (_linkPeekPopup.Visible && _shownPeekPage == targetPage) return;

        _pendingPeekPage = targetPage;
        _pendingPeekScreenPt = screenPt;
        _linkPeekTimer.Stop();
        _linkPeekTimer.Start();
    }

    private void HideLinkPeek()
    {
        _linkPeekTimer?.Stop();
        _pendingPeekPage = 0;
        _shownPeekPage = 0;
        if (_linkPeekPopup != null && _linkPeekPopup.Visible)
        {
            _linkPeekPopup.Visible = false;
        }
    }

    private void ShowLinkPeekNow(int pageNumber, Point screenPt)
    {
        if (_document == null || pageNumber < 1 || pageNumber > _pageCount) return;

        var idx = pageNumber - 1;
        var sizePts = _document.PageSizes[idx];
        const int w = 204;
        int h = Math.Clamp((int)Math.Round(w * (sizePts.Height / Math.Max(1f, sizePts.Width))), 120, 290);

        var oldImg = _linkPeekPic.Image;
        _linkPeekPic.Image = _document.Render(idx, w, h, BaseDpi, BaseDpi, _rotation, PdfRenderFlags.Annotations);
        oldImg?.Dispose();

        _linkPeekTitle.Text = $"Xem trước • Trang {pageNumber}";
        _linkPeekPopup.Size = new Size(w + 16, h + 36);

        var clientPt = _viewerHost.PointToClient(screenPt);
        int left = Math.Clamp(clientPt.X + 16, 8, Math.Max(8, _viewerHost.ClientSize.Width - _linkPeekPopup.Width - 12));
        int top = clientPt.Y + 18;
        if (top + _linkPeekPopup.Height > _viewerHost.ClientSize.Height - 10)
        {
            top = Math.Max(8, clientPt.Y - _linkPeekPopup.Height - 12);
        }

        _linkPeekPopup.Location = new Point(left, top);
        _shownPeekPage = pageNumber;
        _linkPeekPopup.Visible = true;
        _linkPeekPopup.BringToFront();
    }

    // ---------------------------------------------------------------
    // 2. Tự cắt lề trắng khi đọc (Auto Trim Margins)
    // ---------------------------------------------------------------
    private bool _trimMarginsMode;
    private readonly Dictionary<(int PageIndex, PdfRotation Rotation), RectangleF> _contentBoundsCache = new();

    private void ToggleTrimMarginsMode()
    {
        _trimMarginsMode = !_trimMarginsMode;
        _continuousCanvas?.ClearCache();
        RenderCurrentPage();
        UpdateViewModeButtons();
    }

    private void ClearContentBoundsCache() => _contentBoundsCache.Clear();

    private RectangleF GetNormalizedContentBounds(int pageIndex)
    {
        var key = (pageIndex, _rotation);
        if (_contentBoundsCache.TryGetValue(key, out var cached)) return cached;

        RectangleF result = new(0f, 0f, 1f, 1f);
        if (_document == null) return result;

        try
        {
            var sizePts = _document.PageSizes[pageIndex];
            bool swapped = _rotation == PdfRotation.Rotate90 || _rotation == PdfRotation.Rotate270;
            float wPts = swapped ? sizePts.Height : sizePts.Width;
            float hPts = swapped ? sizePts.Width : sizePts.Height;

            const int probeW = 160;
            int probeH = Math.Max(40, (int)Math.Round(probeW * (hPts / Math.Max(1f, wPts))));

            using var img = _document.Render(pageIndex, probeW, probeH, 72f, 72f, _rotation, PdfRenderFlags.Annotations);
            using var bmp = new Bitmap(img);

            int minX = probeW, minY = probeH, maxX = -1, maxY = -1;
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                byte[] buf = new byte[stride * bmp.Height];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);
                for (int y = 2; y < bmp.Height - 2; y++)
                {
                    int rowOffset = y * stride;
                    for (int x = 2; x < bmp.Width - 2; x++)
                    {
                        byte b = buf[rowOffset + x * 4];
                        byte g = buf[rowOffset + x * 4 + 1];
                        byte r = buf[rowOffset + x * 4 + 2];
                        if (r < 244 || g < 244 || b < 244)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }

            if (maxX > minX + 8 && maxY > minY + 8)
            {
                float pad = 0.02f;
                float nx1 = Math.Max(0f, minX / (float)bmp.Width - pad);
                float ny1 = Math.Max(0f, minY / (float)bmp.Height - pad);
                float nx2 = Math.Min(1f, (maxX + 1) / (float)bmp.Width + pad);
                float ny2 = Math.Min(1f, (maxY + 1) / (float)bmp.Height + pad);
                if (nx2 - nx1 >= 0.25f && ny2 - ny1 >= 0.25f)
                {
                    result = new RectangleF(nx1, ny1, nx2 - nx1, ny2 - ny1);
                }
            }
        }
        catch
        {
            result = new RectangleF(0f, 0f, 1f, 1f);
        }

        _contentBoundsCache[key] = result;
        return result;
    }

    private Image RenderPageWithOptionalTrim(int pageIndex, int targetWidth, int targetHeight, float dpi)
    {
        if (_document == null) return new Bitmap(1, 1);

        try
        {
            if (!_trimMarginsMode)
            {
                return _document.Render(pageIndex, targetWidth, targetHeight, dpi, dpi, _rotation, PdfRenderFlags.Annotations);
            }

            var norm = GetNormalizedContentBounds(pageIndex);
            if (norm.Width >= 0.96f && norm.Height >= 0.96f)
            {
                return _document.Render(pageIndex, targetWidth, targetHeight, dpi, dpi, _rotation, PdfRenderFlags.Annotations);
            }

            int fullW = Math.Max(targetWidth, (int)Math.Round(targetWidth / norm.Width));
            int fullH = Math.Max(targetHeight, (int)Math.Round(targetHeight / norm.Height));
            float fullDpi = dpi / norm.Width;

            using var fullImg = _document.Render(pageIndex, fullW, fullH, fullDpi, fullDpi, _rotation, PdfRenderFlags.Annotations);
            int cropX = Math.Clamp((int)Math.Round(norm.X * fullImg.Width), 0, Math.Max(0, fullImg.Width - 2));
            int cropY = Math.Clamp((int)Math.Round(norm.Y * fullImg.Height), 0, Math.Max(0, fullImg.Height - 2));
            int cropW = Math.Clamp((int)Math.Round(norm.Width * fullImg.Width), 1, fullImg.Width - cropX);
            int cropH = Math.Clamp((int)Math.Round(norm.Height * fullImg.Height), 1, fullImg.Height - cropY);

            var cropped = new Bitmap(cropW, cropH);
            using (var g = Graphics.FromImage(cropped))
            {
                g.DrawImage(fullImg, new Rectangle(0, 0, cropW, cropH), new Rectangle(cropX, cropY, cropW, cropH), GraphicsUnit.Pixel);
            }
            return cropped;
        }
        catch (Exception ex)
        {
            // Trang PDF méo/hỏng không được phép làm sập cả app (giống cách MuPDF/Sumatra
            // "nuốt" lỗi từng trang) — trả về ảnh báo lỗi thay vì ném exception lên UI thread.
            AppLogger.Error("PdfRender", $"Lỗi render trang {pageIndex + 1}", ex);
            return CreatePageErrorPlaceholder(targetWidth, targetHeight);
        }
    }

    private static Bitmap CreatePageErrorPlaceholder(int width, int height)
    {
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(245, 245, 245));
        using var pen = new Pen(Color.FromArgb(200, 180, 180, 180), 1.5f);
        g.DrawRectangle(pen, 0, 0, w - 1, h - 1);
        const string msg = "Không thể hiển thị trang này";
        using var font = new Font("Segoe UI", 10f, FontStyle.Regular);
        var size = g.MeasureString(msg, font, Math.Max(40, w - 20));
        var rect = new RectangleF((w - size.Width) / 2f, (h - size.Height) / 2f, size.Width, size.Height);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(msg, font, Brushes.Gray, new RectangleF(0, rect.Y, w, size.Height), fmt);
        return bmp;
    }

    // ---------------------------------------------------------------
    // 3. Lọc nhanh Mục lục & Hộp thoại Quick Jump (Ctrl + K)
    // ---------------------------------------------------------------
    private TextBox _outlineFilterBox = null!;

    private void FilterOutlineTree(string query)
    {
        if (_document == null) return;
        string q = query.Trim();
        _outlineTree.BeginUpdate();
        _outlineTree.Nodes.Clear();

        if (_document.Bookmarks == null || _document.Bookmarks.Count == 0)
        {
            _outlineTree.EndUpdate();
            return;
        }

        TreeNode? BuildFiltered(PdfBookmark bm)
        {
            string title = string.IsNullOrWhiteSpace(bm.Title) ? $"Trang {bm.PageIndex + 1}" : bm.Title.Trim();
            bool selfMatch = string.IsNullOrEmpty(q) || title.Contains(q, StringComparison.OrdinalIgnoreCase);

            var matchedChildren = new List<TreeNode>();
            if (bm.Children != null)
            {
                foreach (PdfBookmark child in bm.Children)
                {
                    var childNode = BuildFiltered(child);
                    if (childNode != null) matchedChildren.Add(childNode);
                }
            }

            if (!selfMatch && matchedChildren.Count == 0) return null;

            var node = new TreeNode(title) { Tag = bm.PageIndex + 1 };
            foreach (var c in matchedChildren) node.Nodes.Add(c);
            return node;
        }

        foreach (PdfBookmark rootBm in _document.Bookmarks)
        {
            var n = BuildFiltered(rootBm);
            if (n != null) _outlineTree.Nodes.Add(n);
        }

        if (!string.IsNullOrEmpty(q)) _outlineTree.ExpandAll();
        _outlineTree.EndUpdate();
    }

    private sealed class QuickJumpEntry
    {
        public string Kind = "";
        public string Title = "";
        public string Subtitle = "";
        public Action Execute = () => { };
        public override string ToString() => $"{Kind}  {Title}  ({Subtitle})";
    }

    private void OpenQuickJumpPalette()
    {
        var entries = new List<QuickJumpEntry>();

        // 1. Tabs đang mở
        for (int i = 0; i < _tabs.Count; i++)
        {
            int idx = i;
            var t = _tabs[i];
            entries.Add(new QuickJumpEntry
            {
                Kind = "[Tab]",
                Title = t.DisplayName,
                Subtitle = $"Trang {t.SelectedPage}/{t.PageCount}",
                Execute = () => ActivateTab(idx),
            });
        }

        // 2. Trang đã ghim
        if (_document != null)
        {
            foreach (var bm in GetCurrentFileBookmarks())
            {
                int page = bm.Page;
                entries.Add(new QuickJumpEntry
                {
                    Kind = "[Ghim]",
                    Title = bm.Note,
                    Subtitle = $"Trang {page}",
                    Execute = () => NavigateToPage(page, recordHistory: true),
                });
            }

            // 3. Mục lục PDF
            void CollectOutline(PdfBookmarkCollection? col)
            {
                if (col == null) return;
                foreach (PdfBookmark b in col)
                {
                    int target = b.PageIndex + 1;
                    string title = string.IsNullOrWhiteSpace(b.Title) ? $"Trang {target}" : b.Title.Trim();
                    entries.Add(new QuickJumpEntry
                    {
                        Kind = "[Mục lục]",
                        Title = title,
                        Subtitle = $"Trang {target}",
                        Execute = () => NavigateToPage(target, recordHistory: true),
                    });
                    CollectOutline(b.Children);
                }
            }
            CollectOutline(_document.Bookmarks);
        }

        using var dlg = new Form
        {
            Text = "Đi tới nhanh (Ctrl+K)",
            ClientSize = new Size(480, 340),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = UiTheme.Surface,
            ForeColor = TextColor,
        };

        var searchTxt = new TextBox
        {
            Dock = DockStyle.Top,
            Font = new Font("Segoe UI", 10.5f),
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = TextColor,
            PlaceholderText = "Gõ tên chương, trang đã ghim, tên tab hoặc số trang...",
        };
        var list = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.5f),
            BackColor = UiTheme.Surface,
            ForeColor = TextColor,
            BorderStyle = BorderStyle.None,
            IntegralHeight = false,
            ItemHeight = 24,
        };

        void RefreshList()
        {
            string q = searchTxt.Text.Trim();
            list.BeginUpdate();
            list.Items.Clear();

            if (_document != null && int.TryParse(q, out int pageNum) && pageNum >= 1 && pageNum <= _pageCount)
            {
                list.Items.Add(new QuickJumpEntry
                {
                    Kind = "[Nhảy]",
                    Title = $"Đi tới Trang {pageNum}",
                    Subtitle = $"/{_pageCount}",
                    Execute = () => NavigateToPage(pageNum, recordHistory: true),
                });
            }

            foreach (var e in entries)
            {
                if (string.IsNullOrEmpty(q)
                    || e.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || e.Kind.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    list.Items.Add(e);
                }
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            list.EndUpdate();
        }

        void ExecuteSelected()
        {
            if (list.SelectedItem is QuickJumpEntry item)
            {
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
                item.Execute();
            }
        }

        searchTxt.TextChanged += (_, _) => RefreshList();
        searchTxt.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Down && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                ExecuteSelected();
            }
        };
        list.DoubleClick += (_, _) => ExecuteSelected();
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) ExecuteSelected();
        };

        var padPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        padPanel.Controls.Add(list);
        padPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        padPanel.Controls.Add(searchTxt);
        dlg.Controls.Add(padPanel);
        dlg.CancelButton = new Button { DialogResult = DialogResult.Cancel };

        RefreshList();
        dlg.ShowDialog(this);
    }

    // ---------------------------------------------------------------
    // 4. Thanh tiến độ đọc & Ước lượng thời gian (Reading Progress)
    // ---------------------------------------------------------------
    private Panel _readingProgressTrack = null!;
    private Panel _readingProgressFill = null!;
    private Label _statusReadProgressLabel = null!;
    private int _estimatedTotalWords;
    private string? _estimatedWordsFile;

    private void InitializeReadingProgressControls()
    {
        _readingProgressTrack = new Panel
        {
            Dock = DockStyle.Top,
            Height = 3,
            BackColor = Color.FromArgb(38, 44, 58),
            Visible = false,
        };
        _readingProgressFill = new Panel
        {
            Dock = DockStyle.Left,
            Width = 0,
            BackColor = AccentColor,
        };
        _readingProgressTrack.Controls.Add(_readingProgressFill);
        _statusBarPanel.Controls.Add(_readingProgressTrack);
        _readingProgressTrack.BringToFront();

        _readingProgressTrack.Resize += (_, _) => UpdateReadingProgress();
    }

    private void UpdateEstimatedWordCountIfNeeded()
    {
        if (_document == null || string.IsNullOrEmpty(_filePath))
        {
            _estimatedTotalWords = 0;
            _estimatedWordsFile = null;
            return;
        }
        if (string.Equals(_estimatedWordsFile, _filePath, StringComparison.OrdinalIgnoreCase)) return;

        _estimatedWordsFile = _filePath;
        int samplePages = Math.Min(_pageCount, 8);
        int words = 0;
        try
        {
            for (int i = 0; i < samplePages; i++)
            {
                var txt = _document.GetPdfText(i);
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    words += txt.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
                }
            }
            _estimatedTotalWords = samplePages > 0 ? (int)Math.Round(words / (double)samplePages * _pageCount) : 0;
        }
        catch
        {
            _estimatedTotalWords = 0;
        }
    }

    private void UpdateReadingProgress()
    {
        if (_readingProgressTrack == null || _readingProgressFill == null) return;
        bool hasDoc = _document != null && _pageCount > 0;
        _readingProgressTrack.Visible = hasDoc;
        if (!hasDoc)
        {
            if (_statusReadProgressLabel != null) _statusReadProgressLabel.Text = "";
            return;
        }

        double ratio = Math.Clamp(_selectedPage / (double)_pageCount, 0.0, 1.0);
        int pct = (int)Math.Round(ratio * 100);
        _readingProgressFill.Width = Math.Max(2, (int)Math.Round(_readingProgressTrack.ClientSize.Width * ratio));

        UpdateEstimatedWordCountIfNeeded();
        int remainingWords = (int)Math.Round(_estimatedTotalWords * (1.0 - ratio));
        int minsLeft = remainingWords > 0 ? Math.Max(1, (int)Math.Ceiling(remainingWords / 220.0)) : 0;

        if (_statusReadProgressLabel != null)
        {
            _statusReadProgressLabel.Text = minsLeft > 0 ? $"{pct}% (~{minsLeft}p)" : $"{pct}%";
            _toolTip.SetToolTip(_statusReadProgressLabel, minsLeft > 0
                ? $"Tiến độ đọc: {pct}% (Trang {_selectedPage}/{_pageCount}) • Ước lượng còn ~{minsLeft} phút"
                : $"Tiến độ đọc: {pct}% (Trang {_selectedPage}/{_pageCount})");
        }
    }

    // ---------------------------------------------------------------
    // 5. Đồng bộ cuộn khi đối chiếu (Sync Scroll cho Split View)
    // ---------------------------------------------------------------
    private bool _splitSyncScroll;
    private int _splitSyncOffset;
    private Guna2Button _splitSyncBtn = null!;

    private void ToggleSplitSyncScroll()
    {
        _splitSyncScroll = !_splitSyncScroll;
        if (_splitSyncScroll)
        {
            _splitSyncOffset = _splitPage - _selectedPage;
        }
        if (_splitSyncBtn != null)
        {
            _splitSyncBtn.FillColor = _splitSyncScroll ? UiTheme.AccentSoft : UiTheme.SurfaceAlt;
            _splitSyncBtn.ForeColor = _splitSyncScroll ? AccentColor : TextColor;
        }
    }

    private void SyncSplitViewFromMainPage()
    {
        if (!_splitViewActive || !_splitSyncScroll || _document == null) return;
        int target = Math.Clamp(_selectedPage + _splitSyncOffset, 1, _pageCount);
        if (target != _splitPage)
        {
            SetSplitViewPage(target);
        }
    }
}
