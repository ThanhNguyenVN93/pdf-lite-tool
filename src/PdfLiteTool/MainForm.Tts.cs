using System.Text.Json;
using Guna.UI2.WinForms;
using PdfiumViewer;

namespace PdfLiteTool;

public partial class MainForm
{
    private sealed class TtsResumeState
    {
        public int Page { get; set; } = 1;
        public int SentenceIndex { get; set; }
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
    }

    private static readonly string TtsStatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "tts_state.json");

    private readonly TtsAudioEngine _ttsEngine = new();
    private readonly TtsOptions _ttsOptions = new();
    private CancellationTokenSource? _ttsCts;
    private bool _ttsIsPlaying;
    private bool _ttsPickStartMode;
    private bool _ttsRegionSelectMode;
    private bool _isDraggingTtsRegion;
    private PictureBox? _ttsRegionPic;
    private Point _ttsRegionStart;
    private Rectangle _ttsRegionRect;
    private bool _ttsStopAfterCurrentPage;

    private int _ttsCurrentPage;
    private int _ttsCurrentSentenceIdx;
    private List<TtsSentence> _ttsPageSentences = new();
    private readonly List<RectangleF> _ttsActivePdfBounds = new();

    private Guna2Panel _ttsPlayerBar = null!;
    private Guna2Button _ttsPlayPauseBtn = null!;
    private Guna2Button _ttsRateBtn = null!;
    private Guna2Button _ttsSleepBtn = null!;
    private Label _ttsStatusLabel = null!;
    private System.Windows.Forms.Timer _ttsSleepTimer = null!;
    private DateTime? _ttsSleepDeadline;

    private Dictionary<string, TtsResumeState> _ttsResumeStates = new(StringComparer.OrdinalIgnoreCase);
    private bool _ttsResumeLoaded;

    private void InitializeTtsControls()
    {
        _ttsPlayerBar = new Guna2Panel
        {
            Size = new Size(492, 42),
            BorderRadius = 11,
            FillColor = Color.FromArgb(236, 24, 29, 40),
            BorderColor = Color.FromArgb(80, 255, 255, 255),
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

        Guna2Button MakeTtsBtn(string text, string tip, int minW = 30)
        {
            var btn = new Guna2Button
            {
                Text = text,
                AutoSize = true,
                MinimumSize = new Size(minW, 30),
                Height = 30,
                BorderRadius = 7,
                FillColor = Color.Transparent,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                HoverState = { FillColor = Color.FromArgb(50, 255, 255, 255) },
                Margin = new Padding(1, 0, 1, 0),
                Cursor = Cursors.Hand,
            };
            _toolTip.SetToolTip(btn, tip);
            return btn;
        }

        var prevBtn = MakeTtsBtn("⏮", "Câu trước (MediaPrevious)");
        prevBtn.Click += (_, _) => StepTtsSentence(-1);

        _ttsPlayPauseBtn = MakeTtsBtn("⏸", "Tạm dừng / Phát tiếp (MediaPlayPause)");
        _ttsPlayPauseBtn.Click += (_, _) => ToggleTtsPauseResume();

        var nextBtn = MakeTtsBtn("⏭", "Câu sau (MediaNext)");
        nextBtn.Click += (_, _) => StepTtsSentence(1);

        var stopBtn = MakeTtsBtn("⏹", "Dừng đọc");
        stopBtn.ForeColor = ColorTranslator.FromHtml("#FCA5A5");
        stopBtn.Click += (_, _) => StopTts();

        _ttsStatusLabel = new Label
        {
            Text = "Sẵn sàng",
            AutoSize = false,
            Size = new Size(146, 30),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = ColorTranslator.FromHtml("#D8DCE8"),
            Font = new Font("Segoe UI", 8.25f, FontStyle.Bold),
            BackColor = Color.Transparent,
            AutoEllipsis = true,
        };

        _ttsRateBtn = MakeTtsBtn("1.0x", "Đổi tốc độ đọc (0.8x – 2.0x)", 44);
        _ttsRateBtn.Click += (_, _) => CycleTtsRate();

        _ttsSleepBtn = MakeTtsBtn("⏱", "Hẹn giờ tắt đọc");
        _ttsSleepBtn.Click += (_, _) => ShowTtsSleepMenu();

        var pinAudioBtn = MakeTtsBtn("📌", "Ghim câu đang nghe (Ctrl+Shift+B)");
        pinAudioBtn.Click += (_, _) => PinCurrentTtsSentence();

        var optBtn = MakeTtsBtn("⚙", "Cài đặt giọng đọc & Từ điển phát âm");
        optBtn.Click += (_, _) => OpenTtsSettingsDialog();

        var exportBtn = MakeTtsBtn("💾", "Xuất Audio (.mp3 / .wav)");
        exportBtn.Click += (_, _) => OpenTtsExportAudioDialog();

        flow.Controls.AddRange(new Control[]
        {
            prevBtn, _ttsPlayPauseBtn, nextBtn, stopBtn,
            _ttsStatusLabel, _ttsRateBtn, _ttsSleepBtn, pinAudioBtn, optBtn, exportBtn
        });
        _ttsPlayerBar.Controls.Add(flow);
        _viewerHost.Controls.Add(_ttsPlayerBar);

        _ttsSleepTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _ttsSleepTimer.Tick += (_, _) =>
        {
            if (!_ttsIsPlaying || !_ttsSleepDeadline.HasValue) return;
            var left = _ttsSleepDeadline.Value - DateTime.Now;
            if (left <= TimeSpan.Zero)
            {
                _ttsSleepDeadline = null;
                _ttsSleepTimer.Stop();
                _ttsSleepBtn.Text = "⏱";
                StopTts();
            }
            else
            {
                _ttsSleepBtn.Text = $"{(int)Math.Ceiling(left.TotalMinutes)}p";
            }
        };
    }

    private void PositionTtsPlayerBar()
    {
        if (_ttsPlayerBar == null) return;
        _ttsPlayerBar.Left = Math.Max(8, (_viewerHost.ClientSize.Width - _ttsPlayerBar.Width) / 2);
        _ttsPlayerBar.Top = Math.Max(8, _viewerHost.ClientSize.Height - _ttsPlayerBar.Height - 16);
        if (_ttsPlayerBar.Visible) _ttsPlayerBar.BringToFront();
    }

    // ---------------------------------------------------------------
    // Bắt đầu / Điều khiển phát TTS
    // ---------------------------------------------------------------
    private void StartTtsFromCurrentPage(int startSentenceIdx = 0)
    {
        if (_document == null || _pageCount <= 0) return;
        int page = Math.Clamp(_selectedPage, 1, _pageCount);
        StartTtsAt(page, startSentenceIdx);
    }

    private void StartTtsFromSavedPosition()
    {
        if (_document == null || _pageCount <= 0) return;
        var saved = GetSavedTtsPosition(_filePath);
        if (saved != null)
        {
            StartTtsAt(Math.Clamp(saved.Page, 1, _pageCount), Math.Max(0, saved.SentenceIndex));
        }
        else
        {
            StartTtsFromCurrentPage(0);
        }
    }

    private void StartTtsAt(int pageNumber, int sentenceIndex)
    {
        if (_document == null || _pageCount <= 0) return;
        StopTts(keepPlayerVisible: true);

        _ttsIsPlaying = true;
        _ttsStopAfterCurrentPage = false;
        _ttsCurrentPage = Math.Clamp(pageNumber, 1, _pageCount);
        _ttsCurrentSentenceIdx = Math.Max(0, sentenceIndex);
        _ttsPlayerBar.Visible = true;
        PositionTtsPlayerBar();
        _ttsPlayPauseBtn.Text = "⏸";

        _ttsCts = new CancellationTokenSource();
        _ = RunTtsLoopAsync(_ttsCts.Token);
    }

    private async Task RunTtsLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _document != null && _ttsCurrentPage <= _pageCount)
            {
                if (_selectedPage != _ttsCurrentPage)
                {
                    SetSelectedPage(_ttsCurrentPage);
                }

                _ttsPageSentences = await LoadPageSentencesAsync(_ttsCurrentPage, ct);
                if (ct.IsCancellationRequested) break;

                if (_ttsPageSentences.Count == 0)
                {
                    if (_ttsStopAfterCurrentPage || _ttsCurrentPage >= _pageCount) break;
                    _ttsCurrentPage++;
                    _ttsCurrentSentenceIdx = 0;
                    continue;
                }

                if (_ttsCurrentSentenceIdx >= _ttsPageSentences.Count)
                {
                    _ttsCurrentSentenceIdx = 0;
                }

                while (!ct.IsCancellationRequested && _ttsCurrentSentenceIdx < _ttsPageSentences.Count)
                {
                    var sentence = _ttsPageSentences[_ttsCurrentSentenceIdx];
                    UpdateTtsUiForSentence(sentence);
                    SaveTtsPosition(_filePath, _ttsCurrentPage, _ttsCurrentSentenceIdx);

                    // Pre-fetch 1-2 câu kế tiếp ở background để chuyển câu mượt 0ms
                    if (_ttsCurrentSentenceIdx + 1 < _ttsPageSentences.Count)
                    {
                        _ = _ttsEngine.PrefetchSentenceAsync(_ttsPageSentences[_ttsCurrentSentenceIdx + 1], _ttsOptions, ct);
                    }
                    if (_ttsCurrentSentenceIdx + 2 < _ttsPageSentences.Count)
                    {
                        _ = _ttsEngine.PrefetchSentenceAsync(_ttsPageSentences[_ttsCurrentSentenceIdx + 2], _ttsOptions, ct);
                    }

                    bool completed = await _ttsEngine.SpeakSentenceAsync(sentence, _ttsOptions, ct);
                    if (ct.IsCancellationRequested || !completed) break;

                    if (_ttsOptions.SentencePauseMs > 0)
                    {
                        await Task.Delay(_ttsOptions.SentencePauseMs, ct);
                    }
                    _ttsCurrentSentenceIdx++;
                }

                if (ct.IsCancellationRequested || _ttsStopAfterCurrentPage || _ttsCurrentPage >= _pageCount)
                {
                    break;
                }

                if (_ttsOptions.PageTurnChime)
                {
                    try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
                }
                _ttsCurrentPage++;
                _ttsCurrentSentenceIdx = 0;
            }
        }
        catch (OperationCanceledException)
        {
            // Normal stop / skip
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                StopTts();
            }
        }
    }

    private async Task<List<TtsSentence>> LoadPageSentencesAsync(int pageNumber, CancellationToken ct)
    {
        if (_document == null || pageNumber < 1 || pageNumber > _pageCount) return new List<TtsSentence>();
        int idx = pageNumber - 1;
        string raw = _document.GetPdfText(idx) ?? "";

        // Fallback OCR nếu trang là PDF scan / rỗng chữ
        if (raw.Trim().Length < 15)
        {
            if (_ocrTextCache.TryGetValue(pageNumber, out var cachedOcr) && !string.IsNullOrWhiteSpace(cachedOcr))
            {
                raw = cachedOcr;
            }
            else
            {
                _ttsStatusLabel.Text = $"OCR Tr.{pageNumber}...";
                string? ocrText = await Task.Run(() => TryQuickOcrForPage(idx), ct);
                if (!string.IsNullOrWhiteSpace(ocrText))
                {
                    _ocrTextCache[pageNumber] = ocrText;
                    raw = ocrText;
                }
            }
        }

        var extracted = TtsTextProcessor.ExtractSentences(raw, pageNumber, _ttsOptions);
        if (extracted.Count == 0) return extracted;

        bool needExclude = _ttsOptions.ExcludeTopPercent > 0 || _ttsOptions.ExcludeBottomPercent > 0;
        bool needHighlightsOnly = _ttsOptions.ReadingFilter == TtsReadingFilter.HighlightsOnly;
        if (!needExclude && !needHighlightsOnly) return extracted;

        List<RectangleF>? pageHighlights = null;
        if (needHighlightsOnly && (!_pendingHighlights.TryGetValue(pageNumber, out pageHighlights) || pageHighlights.Count == 0))
        {
            return new List<TtsSentence>();
        }

        var sizePts = _document.PageSizes[idx];
        var filtered = new List<TtsSentence>();
        int reindex = 0;
        foreach (var s in extracted)
        {
            var normRect = TryGetSentenceNormalizedRect(s, sizePts);
            if (normRect.HasValue)
            {
                var nr = normRect.Value;
                if (_ttsOptions.ExcludeTopPercent > 0 && nr.Top < _ttsOptions.ExcludeTopPercent / 100f) continue;
                if (_ttsOptions.ExcludeBottomPercent > 0 && nr.Bottom > 1f - _ttsOptions.ExcludeBottomPercent / 100f) continue;
                if (needHighlightsOnly && pageHighlights != null && !pageHighlights.Any(h => h.IntersectsWith(nr))) continue;
            }
            else if (needHighlightsOnly)
            {
                continue;
            }

            s.Index = reindex++;
            filtered.Add(s);
        }
        return filtered;
    }

    private RectangleF? TryGetSentenceNormalizedRect(TtsSentence s, SizeF pageSizePts)
    {
        if (_document == null || pageSizePts.Width <= 0 || pageSizePts.Height <= 0) return null;
        try
        {
            string probe = s.RawText.Length > 40 ? s.RawText[..40] : s.RawText;
            var matches = _document.Search(probe, matchCase: false, wholeWord: false, s.PageNumber - 1, s.PageNumber - 1);
            if (matches?.Items == null || matches.Items.Count == 0) return null;
            var rects = _document.GetTextBounds(matches.Items[0].TextSpan);
            if (rects == null) return null;
            foreach (var r in rects)
            {
                if (!r.IsValid || r.Page != s.PageNumber - 1) continue;
                float nx = Math.Clamp(Math.Min(r.Bounds.Left, r.Bounds.Right) / pageSizePts.Width, 0f, 1f);
                float nw = Math.Clamp(Math.Abs(r.Bounds.Width) / pageSizePts.Width, 0.01f, 1f - nx);
                float ny = Math.Clamp((pageSizePts.Height - Math.Max(r.Bounds.Top, r.Bounds.Bottom)) / pageSizePts.Height, 0f, 1f);
                float nh = Math.Clamp(Math.Abs(r.Bounds.Height) / pageSizePts.Height, 0.01f, 1f - ny);
                return new RectangleF(nx, ny, nw, nh);
            }
        }
        catch { }
        return null;
    }

    private string? TryQuickOcrForPage(int pageIndex)
    {
        if (_document == null) return null;
        string tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        if (!Directory.Exists(tessdataPath)) return null;
        string lang = GetSelectedOcrLangCode(tessdataPath);
        try
        {
            var sizePts = _document.PageSizes[pageIndex];
            int w = Math.Max(800, (int)Math.Round(sizePts.Width / 72f * 180f));
            int h = Math.Max(800, (int)Math.Round(sizePts.Height / 72f * 180f));
            using var img = _document.Render(pageIndex, w, h, 180f, 180f, false);
            using var bmp = new Bitmap(img);
            using var ms = new MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            using var pix = Tesseract.Pix.LoadFromMemory(ms.ToArray());
            using var engine = new Tesseract.TesseractEngine(tessdataPath, lang, Tesseract.EngineMode.Default);
            using var page = engine.Process(pix);
            return page.GetText();
        }
        catch
        {
            return null;
        }
    }

    private void UpdateTtsUiForSentence(TtsSentence sentence)
    {
        _ttsStatusLabel.Text = $"Tr.{sentence.PageNumber} • {sentence.Index + 1}/{_ttsPageSentences.Count}";
        _ttsActivePdfBounds.Clear();

        if (_document != null && !string.IsNullOrWhiteSpace(sentence.RawText))
        {
            try
            {
                string probe = sentence.RawText.Length > 48 ? sentence.RawText[..48] : sentence.RawText;
                var matches = _document.Search(probe, matchCase: false, wholeWord: false, sentence.PageNumber - 1, sentence.PageNumber - 1);
                if (matches?.Items != null && matches.Items.Count > 0)
                {
                    var rects = _document.GetTextBounds(matches.Items[0].TextSpan);
                    if (rects != null)
                    {
                        foreach (var r in rects)
                        {
                            if (r.IsValid && r.Page == sentence.PageNumber - 1)
                            {
                                _ttsActivePdfBounds.Add(r.Bounds);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Bỏ qua nếu không tìm được tọa độ highlight
            }
        }

        InvalidateActiveViewer();
    }

    private void DrawTtsHighlightForPage(Graphics g, int pageNumber, Size pixelSize, int offsetX = 0, int offsetY = 0)
    {
        if (!_ttsIsPlaying || pageNumber != _ttsCurrentPage || _ttsActivePdfBounds.Count == 0) return;

        using var fill = new SolidBrush(Color.FromArgb(90, 16, 185, 129));
        using var pen = new Pen(Color.FromArgb(190, 5, 150, 105), 1.5f);
        foreach (var pdfBounds in _ttsActivePdfBounds)
        {
            var r = PdfBoundsToPixelRect(pageNumber, pdfBounds, pixelSize);
            if (r.IsEmpty) continue;
            r.Offset(offsetX, offsetY);
            g.FillRectangle(fill, r);
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
        }
    }

    private void ToggleTtsPauseResume()
    {
        if (!_ttsIsPlaying)
        {
            StartTtsFromCurrentPage(0);
            return;
        }
        if (_ttsEngine.IsPaused)
        {
            _ttsEngine.Resume();
            _ttsPlayPauseBtn.Text = "⏸";
        }
        else
        {
            _ttsEngine.Pause();
            _ttsPlayPauseBtn.Text = "▶";
        }
    }

    private void StepTtsSentence(int delta)
    {
        if (!_ttsIsPlaying || _document == null) return;
        int nextIdx = _ttsCurrentSentenceIdx + delta;
        int nextPage = _ttsCurrentPage;

        if (nextIdx < 0)
        {
            if (nextPage > 1)
            {
                nextPage--;
                nextIdx = 0;
            }
            else
            {
                nextIdx = 0;
            }
        }
        else if (nextIdx >= _ttsPageSentences.Count)
        {
            if (nextPage < _pageCount)
            {
                nextPage++;
                nextIdx = 0;
            }
            else
            {
                return;
            }
        }

        StartTtsAt(nextPage, nextIdx);
    }

    private void StopTts(bool keepPlayerVisible = false)
    {
        _ttsIsPlaying = false;
        _ttsPickStartMode = false;
        _ttsCts?.Cancel();
        _ttsCts?.Dispose();
        _ttsCts = null;
        _ttsEngine.StopCurrentAudio();
        _ttsActivePdfBounds.Clear();

        if (!keepPlayerVisible && _ttsPlayerBar != null)
        {
            _ttsPlayerBar.Visible = false;
            _ttsSleepDeadline = null;
            _ttsSleepTimer?.Stop();
            if (_ttsSleepBtn != null) _ttsSleepBtn.Text = "⏱";
        }
        InvalidateActiveViewer();
    }

    private void CycleTtsRate()
    {
        float[] rates = { 0.8f, 1.0f, 1.25f, 1.5f, 1.75f, 2.0f };
        int idx = Array.FindIndex(rates, r => Math.Abs(r - _ttsOptions.Rate) < 0.05f);
        _ttsOptions.Rate = rates[(idx + 1) % rates.Length];
        _ttsRateBtn.Text = $"{_ttsOptions.Rate:0.##}x";
    }

    // ---------------------------------------------------------------
    // Click-to-Read From Cursor
    // ---------------------------------------------------------------
    private void ToggleTtsPickStartMode()
    {
        if (_document == null) return;
        _ttsPickStartMode = !_ttsPickStartMode;
        if (_ttsPickStartMode)
        {
            MessageBox.Show(this, "Hãy click chuột trái vào câu/đoạn bạn muốn bắt đầu nghe trên trang.", "Đọc từ vị trí trỏ chuột", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private async Task<bool> TryStartTtsAtClickAsync(int pageNumber, Size pixelSize, Point localPt)
    {
        if (!_ttsPickStartMode || _document == null) return false;
        _ttsPickStartMode = false;

        var sentences = await LoadPageSentencesAsync(pageNumber, CancellationToken.None);
        if (sentences.Count == 0) return false;

        int chosenIdx = 0;
        float bestDist = float.MaxValue;

        foreach (var s in sentences)
        {
            try
            {
                string probe = s.RawText.Length > 36 ? s.RawText[..36] : s.RawText;
                var matches = _document.Search(probe, matchCase: false, wholeWord: false, pageNumber - 1, pageNumber - 1);
                if (matches?.Items == null || matches.Items.Count == 0) continue;
                var rects = _document.GetTextBounds(matches.Items[0].TextSpan);
                if (rects == null) continue;
                foreach (var r in rects)
                {
                    if (!r.IsValid || r.Page != pageNumber - 1) continue;
                    var px = PdfBoundsToPixelRect(pageNumber, r.Bounds, pixelSize);
                    float cy = px.Top + px.Height / 2f;
                    float cx = px.Left + px.Width / 2f;
                    float dist = Math.Abs(cy - localPt.Y) * 3f + Math.Abs(cx - localPt.X);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        chosenIdx = s.Index;
                    }
                }
            }
            catch { }
        }

        StartTtsAt(pageNumber, chosenIdx);
        return true;
    }

    // ---------------------------------------------------------------
    // Audio Bookmark (Ghim nhanh câu đang nghe) & Khoanh vùng đọc
    // ---------------------------------------------------------------
    private void PinCurrentTtsSentence()
    {
        if (_document == null || string.IsNullOrEmpty(_filePath)) return;
        int page = _ttsIsPlaying ? _ttsCurrentPage : _selectedPage;
        if (page < 1) return;

        string snippet = _ttsIsPlaying && _ttsCurrentSentenceIdx >= 0 && _ttsCurrentSentenceIdx < _ttsPageSentences.Count
            ? _ttsPageSentences[_ttsCurrentSentenceIdx].RawText
            : $"Trang {page}";
        if (snippet.Length > 48) snippet = snippet[..45] + "...";

        var list = GetCurrentFileBookmarks();
        var existing = list.FirstOrDefault(b => b.Page == page);
        if (existing != null)
        {
            existing.Note = $"🎧 {snippet}";
        }
        else
        {
            list.Add(new CustomBookmarkItem { Page = page, Note = $"🎧 {snippet}", CreatedAt = DateTime.Now });
            list.Sort((a, b) => a.Page.CompareTo(b.Page));
        }

        SaveCustomBookmarks();
        RebuildCustomBookmarkList();
        if (_ttsStatusLabel != null) _ttsStatusLabel.Text = $"Đã ghim Tr.{page}!";
    }

    private void ToggleTtsRegionSelectMode()
    {
        if (_document == null) return;
        _ttsRegionSelectMode = !_ttsRegionSelectMode;
        if (_ttsRegionSelectMode)
        {
            if (_highlightMode) ToggleHighlightMode();
            if (_redactMode) ToggleRedactMode();
            MessageBox.Show(this, "Hãy kéo chuột trái khoanh một vùng chữ trên trang để đọc riêng vùng đó.", "Khoanh vùng đọc TTS", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private bool TryBeginTtsRegionSelect(PictureBox pic, MouseEventArgs e)
    {
        if (!_ttsRegionSelectMode || _document == null || e.Button != MouseButtons.Left) return false;
        _isDraggingTtsRegion = true;
        _ttsRegionPic = pic;
        _ttsRegionStart = e.Location;
        _ttsRegionRect = Rectangle.Empty;
        pic.Capture = true;
        pic.Cursor = Cursors.Cross;
        return true;
    }

    private bool TryMoveTtsRegionSelect(PictureBox pic, MouseEventArgs e)
    {
        if (!_isDraggingTtsRegion || _ttsRegionPic != pic) return false;
        int x = Math.Clamp(Math.Min(_ttsRegionStart.X, e.X), 0, pic.Width);
        int y = Math.Clamp(Math.Min(_ttsRegionStart.Y, e.Y), 0, pic.Height);
        int r = Math.Clamp(Math.Max(_ttsRegionStart.X, e.X), 0, pic.Width);
        int b = Math.Clamp(Math.Max(_ttsRegionStart.Y, e.Y), 0, pic.Height);
        _ttsRegionRect = new Rectangle(x, y, r - x, b - y);
        pic.Invalidate();
        return true;
    }

    private bool TryEndTtsRegionSelect(PictureBox pic, int pageNumber)
    {
        if (!_isDraggingTtsRegion || _ttsRegionPic != pic) return false;
        _isDraggingTtsRegion = false;
        _ttsRegionSelectMode = false;
        _ttsRegionPic = null;
        pic.Capture = false;
        pic.Cursor = Cursors.Default;

        var rect = _ttsRegionRect;
        _ttsRegionRect = Rectangle.Empty;
        pic.Invalidate();

        if (rect.Width >= 16 && rect.Height >= 12 && pic.Width > 0 && pic.Height > 0)
        {
            var normZone = new RectangleF(
                rect.X / (float)pic.Width,
                rect.Y / (float)pic.Height,
                rect.Width / (float)pic.Width,
                rect.Height / (float)pic.Height);
            _ = StartTtsInRegionAsync(pageNumber, normZone);
        }
        return true;
    }

    private void DrawTtsRegionOverlay(Graphics g, PictureBox pic)
    {
        if (!_isDraggingTtsRegion || _ttsRegionPic != pic || _ttsRegionRect.Width < 2 || _ttsRegionRect.Height < 2) return;
        using var fill = new SolidBrush(Color.FromArgb(45, 16, 185, 129));
        using var pen = new Pen(Color.FromArgb(220, 5, 150, 105), 1.8f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
        g.FillRectangle(fill, _ttsRegionRect);
        g.DrawRectangle(pen, _ttsRegionRect.X, _ttsRegionRect.Y, _ttsRegionRect.Width - 1, _ttsRegionRect.Height - 1);
    }

    private async Task StartTtsInRegionAsync(int pageNumber, RectangleF normZone)
    {
        if (_document == null || pageNumber < 1 || pageNumber > _pageCount) return;
        var all = await LoadPageSentencesAsync(pageNumber, CancellationToken.None);
        var sizePts = _document.PageSizes[pageNumber - 1];
        var inRegion = new List<TtsSentence>();
        int idx = 0;
        foreach (var s in all)
        {
            var nr = TryGetSentenceNormalizedRect(s, sizePts);
            if (nr.HasValue && nr.Value.IntersectsWith(normZone))
            {
                s.Index = idx++;
                inRegion.Add(s);
            }
        }
        if (inRegion.Count == 0)
        {
            MessageBox.Show(this, "Không tìm thấy câu nào trong vùng đã khoanh.", "Khoanh vùng đọc", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        StopTts(keepPlayerVisible: true);
        _ttsIsPlaying = true;
        _ttsCurrentPage = pageNumber;
        _ttsPageSentences = inRegion;
        _ttsCurrentSentenceIdx = 0;
        _ttsPlayerBar.Visible = true;
        PositionTtsPlayerBar();
        _ttsPlayPauseBtn.Text = "⏸";

        _ttsCts = new CancellationTokenSource();
        var ct = _ttsCts.Token;
        try
        {
            for (int i = 0; i < _ttsPageSentences.Count && !ct.IsCancellationRequested; i++)
            {
                _ttsCurrentSentenceIdx = i;
                var sent = _ttsPageSentences[i];
                UpdateTtsUiForSentence(sent);
                bool ok = await _ttsEngine.SpeakSentenceAsync(sent, _ttsOptions, ct);
                if (!ok || ct.IsCancellationRequested) break;
                if (_ttsOptions.SentencePauseMs > 0) await Task.Delay(_ttsOptions.SentencePauseMs, ct);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (!ct.IsCancellationRequested) StopTts();
        }
    }

    // ---------------------------------------------------------------
    // Sleep Timer & Resume Position
    // ---------------------------------------------------------------
    private void ShowTtsSleepMenu()
    {
        var menu = new ContextMenuStrip();
        void AddMinutesItem(string label, int mins)
        {
            menu.Items.Add(new ToolStripMenuItem(label, null, (_, _) =>
            {
                _ttsStopAfterCurrentPage = false;
                _ttsSleepDeadline = DateTime.Now.AddMinutes(mins);
                _ttsSleepTimer.Start();
                _ttsSleepBtn.Text = $"{mins}p";
            }));
        }
        AddMinutesItem("Dừng sau 15 phút", 15);
        AddMinutesItem("Dừng sau 30 phút", 30);
        AddMinutesItem("Dừng sau 60 phút", 60);
        menu.Items.Add(new ToolStripMenuItem("Dừng khi hết trang này", null, (_, _) =>
        {
            _ttsStopAfterCurrentPage = true;
            _ttsSleepDeadline = null;
            _ttsSleepTimer.Stop();
            _ttsSleepBtn.Text = "1Tr";
        }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Tắt hẹn giờ", null, (_, _) =>
        {
            _ttsStopAfterCurrentPage = false;
            _ttsSleepDeadline = null;
            _ttsSleepTimer.Stop();
            _ttsSleepBtn.Text = "⏱";
        }));
        ApplyMenuTheme(menu);
        menu.Show(_ttsSleepBtn, new Point(0, -menu.PreferredSize.Height));
    }

    private void EnsureTtsResumeLoaded()
    {
        if (_ttsResumeLoaded) return;
        _ttsResumeLoaded = true;
        try
        {
            if (File.Exists(TtsStatePath))
            {
                var data = JsonSerializer.Deserialize<Dictionary<string, TtsResumeState>>(File.ReadAllText(TtsStatePath));
                if (data != null) _ttsResumeStates = new Dictionary<string, TtsResumeState>(data, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { }
    }

    private TtsResumeState? GetSavedTtsPosition(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        EnsureTtsResumeLoaded();
        _ttsResumeStates.TryGetValue(Path.GetFullPath(filePath), out var st);
        return st;
    }

    private void SaveTtsPosition(string? filePath, int page, int sentenceIdx)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        EnsureTtsResumeLoaded();
        try
        {
            _ttsResumeStates[Path.GetFullPath(filePath)] = new TtsResumeState
            {
                Page = page,
                SentenceIndex = sentenceIdx,
                UpdatedAt = DateTime.Now,
            };
            var dir = Path.GetDirectoryName(TtsStatePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(TtsStatePath, JsonSerializer.Serialize(_ttsResumeStates, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    // ---------------------------------------------------------------
    // Hộp thoại Cài đặt TTS & Từ điển phát âm + Xuất Audio
    // ---------------------------------------------------------------
    private void OpenTtsSettingsDialog()
    {
        using var dlg = new Form
        {
            Text = "Cài đặt Đọc thành tiếng (TTS)",
            ClientSize = new Size(470, 540),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = UiTheme.Surface,
            ForeColor = TextColor,
        };

        var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(165, 16), Width = 285 };
        modeCombo.Items.AddRange(new object[] { "Hybrid (Edge-TTS tự nhiên + Offline fallback)", "Chỉ Offline (Windows SAPI)" });
        modeCombo.SelectedIndex = _ttsOptions.PreferredVoiceMode == "Offline" ? 1 : 0;

        var viVoiceCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(165, 48), Width = 285 };
        viVoiceCombo.Items.AddRange(new object[] { "vi-VN-HoaiMyNeural", "vi-VN-NamMinhNeural" });
        viVoiceCombo.SelectedItem = _ttsOptions.VietnameseVoice;
        if (viVoiceCombo.SelectedIndex < 0) viVoiceCombo.SelectedIndex = 0;

        var filterCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(165, 80), Width = 285 };
        filterCombo.Items.AddRange(new object[] { "Đọc toàn bộ văn bản", "Đọc lướt (chỉ câu đầu mỗi đoạn)", "Chỉ đọc các vùng đã Highlight" });
        filterCombo.SelectedIndex = (int)_ttsOptions.ReadingFilter;

        var pitchNum = new NumericUpDown { Minimum = -15, Maximum = 15, Value = _ttsOptions.PitchPercent, Location = new Point(165, 112), Width = 68 };
        var pauseNum = new NumericUpDown { Minimum = 0, Maximum = 1200, Increment = 50, Value = _ttsOptions.SentencePauseMs, Location = new Point(365, 112), Width = 85 };

        var exclTopNum = new NumericUpDown { Minimum = 0, Maximum = 25, Value = _ttsOptions.ExcludeTopPercent, Location = new Point(165, 144), Width = 68 };
        var exclBotNum = new NumericUpDown { Minimum = 0, Maximum = 25, Value = _ttsOptions.ExcludeBottomPercent, Location = new Point(365, 144), Width = 85 };

        var skipHeaderChk = new CheckBox { Text = "Bỏ qua Header / Footer & Số trang lặp lại", Checked = _ttsOptions.SkipHeaderFooter, Location = new Point(16, 178), AutoSize = true };
        var skipFootnoteChk = new CheckBox { Text = "Bỏ qua ký hiệu chú thích [1], [2]...", Checked = _ttsOptions.SkipFootnotes, Location = new Point(16, 204), AutoSize = true };
        var autoLangChk = new CheckBox { Text = "Tự chuyển giọng Việt / Anh theo từng câu", Checked = _ttsOptions.AutoDetectLanguage, Location = new Point(16, 230), AutoSize = true };
        var normChk = new CheckBox { Text = "Chuẩn hóa URL, ngày tháng, tiền tệ, bảng biểu", Checked = _ttsOptions.NormalizeText, Location = new Point(16, 256), AutoSize = true };
        var multiColChk = new CheckBox { Text = "Đọc theo cột (tách cột trái/phải cho báo, tạp chí)", Checked = _ttsOptions.MultiColumnOrder, Location = new Point(16, 282), AutoSize = true };
        var dialogueChk = new CheckBox { Text = "Đổi giọng nam/nữ cho lời thoại trong ngoặc kép", Checked = _ttsOptions.MultiVoiceDialogue, Location = new Point(16, 308), AutoSize = true };
        var chimeChk = new CheckBox { Text = "Phát âm báo nhẹ khi sang trang mới", Checked = _ttsOptions.PageTurnChime, Location = new Point(16, 334), AutoSize = true };

        var dictLabel = new Label { Text = "Từ điển phát âm (mỗi dòng: Từ gốc = Cách đọc):", Location = new Point(16, 364), AutoSize = true };
        var dictBox = new TextBox
        {
            Location = new Point(16, 386),
            Size = new Size(434, 96),
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 9f),
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = TextColor,
            Text = string.Join(Environment.NewLine, TtsTextProcessor.LoadCustomDictionary().Select(kv => $"{kv.Key}={kv.Value}")),
        };

        var saveBtn = UiTheme.CreatePrimaryButton("Lưu cài đặt", 110, 32);
        saveBtn.Location = new Point(340, 494);
        saveBtn.DialogResult = DialogResult.OK;
        var cancelBtn = UiTheme.CreateSecondaryButton("Hủy", 80, 32);
        cancelBtn.Location = new Point(252, 494);
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            new Label { Text = "Chế độ giọng:", Location = new Point(16, 20), AutoSize = true }, modeCombo,
            new Label { Text = "Giọng tiếng Việt:", Location = new Point(16, 52), AutoSize = true }, viVoiceCombo,
            new Label { Text = "Chế độ lọc nội dung:", Location = new Point(16, 84), AutoSize = true }, filterCombo,
            new Label { Text = "Cao độ (Hz):", Location = new Point(16, 115), AutoSize = true }, pitchNum,
            new Label { Text = "Nghỉ câu (ms):", Location = new Point(255, 115), AutoSize = true }, pauseNum,
            new Label { Text = "Cấm lề trên (%):", Location = new Point(16, 147), AutoSize = true }, exclTopNum,
            new Label { Text = "Cấm lề dưới (%):", Location = new Point(255, 147), AutoSize = true }, exclBotNum,
            skipHeaderChk, skipFootnoteChk, autoLangChk, normChk, multiColChk, dialogueChk, chimeChk, dictLabel, dictBox, cancelBtn, saveBtn
        });
        dlg.AcceptButton = saveBtn;
        dlg.CancelButton = cancelBtn;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _ttsOptions.PreferredVoiceMode = modeCombo.SelectedIndex == 1 ? "Offline" : "Hybrid";
        _ttsOptions.VietnameseVoice = viVoiceCombo.SelectedItem?.ToString() ?? "vi-VN-HoaiMyNeural";
        _ttsOptions.ReadingFilter = (TtsReadingFilter)filterCombo.SelectedIndex;
        _ttsOptions.PitchPercent = (int)pitchNum.Value;
        _ttsOptions.SentencePauseMs = (int)pauseNum.Value;
        _ttsOptions.ExcludeTopPercent = (int)exclTopNum.Value;
        _ttsOptions.ExcludeBottomPercent = (int)exclBotNum.Value;
        _ttsOptions.SkipHeaderFooter = skipHeaderChk.Checked;
        _ttsOptions.SkipFootnotes = skipFootnoteChk.Checked;
        _ttsOptions.AutoDetectLanguage = autoLangChk.Checked;
        _ttsOptions.NormalizeText = normChk.Checked;
        _ttsOptions.MultiColumnOrder = multiColChk.Checked;
        _ttsOptions.MultiVoiceDialogue = dialogueChk.Checked;
        _ttsOptions.PageTurnChime = chimeChk.Checked;
        _ttsEngine.ClearPrefetchCache();

        var newDict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in dictBox.Lines)
        {
            int eq = line.IndexOf('=');
            if (eq > 0)
            {
                string k = line[..eq].Trim();
                string v = line[(eq + 1)..].Trim();
                if (!string.IsNullOrEmpty(k)) newDict[k] = v;
            }
        }
        TtsTextProcessor.SaveCustomDictionary(newDict);
    }

    private async void OpenTtsExportAudioDialog()
    {
        if (_document == null || _pageCount <= 0) return;
        using var dlg = new Form
        {
            Text = "Xuất Audio từ PDF (Sách nói)",
            ClientSize = new Size(360, 224),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = UiTheme.Surface,
            ForeColor = TextColor,
        };

        var fromNum = new NumericUpDown { Minimum = 1, Maximum = _pageCount, Value = _selectedPage, Location = new Point(120, 20), Width = 75 };
        var toNum = new NumericUpDown { Minimum = 1, Maximum = _pageCount, Value = Math.Min(_pageCount, _selectedPage), Location = new Point(245, 20), Width = 75 };
        var fmtCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(120, 56), Width = 200 };
        fmtCombo.Items.AddRange(new object[] { "MP3 (Edge-TTS Online)", "WAV (Windows SAPI Offline)" });
        fmtCombo.SelectedIndex = _ttsOptions.PreferredVoiceMode == "Offline" ? 1 : 0;

        var srtChk = new CheckBox { Text = "Tạo kèm phụ đề .srt đồng bộ từng câu", Checked = true, Location = new Point(18, 94), AutoSize = true };
        bool hasBookmarks = _document.Bookmarks != null && _document.Bookmarks.Count > 0;
        var chapterChk = new CheckBox
        {
            Text = "Chia nhiều file theo Mục lục PDF (Bookmarks)",
            Checked = false,
            Enabled = hasBookmarks,
            Location = new Point(18, 120),
            AutoSize = true,
        };

        var okBtn = UiTheme.CreatePrimaryButton("Xuất file...", 106, 32);
        okBtn.Location = new Point(234, 174);
        okBtn.DialogResult = DialogResult.OK;
        var cancelBtn = UiTheme.CreateSecondaryButton("Hủy", 78, 32);
        cancelBtn.Location = new Point(148, 174);
        cancelBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[]
        {
            new Label { Text = "Từ trang:", Location = new Point(18, 22), AutoSize = true }, fromNum,
            new Label { Text = "đến:", Location = new Point(206, 22), AutoSize = true }, toNum,
            new Label { Text = "Định dạng:", Location = new Point(18, 59), AutoSize = true }, fmtCombo,
            srtChk, chapterChk, cancelBtn, okBtn
        });
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        int p1 = (int)fromNum.Value;
        int p2 = Math.Max(p1, (int)toNum.Value);
        bool isMp3 = fmtCombo.SelectedIndex == 0;
        string ext = isMp3 ? "mp3" : "wav";
        var exportOpts = new TtsOptions
        {
            PreferredVoiceMode = isMp3 ? "Hybrid" : "Offline",
            VietnameseVoice = _ttsOptions.VietnameseVoice,
            VietnameseDialogueVoice = _ttsOptions.VietnameseDialogueVoice,
            EnglishVoice = _ttsOptions.EnglishVoice,
            EnglishDialogueVoice = _ttsOptions.EnglishDialogueVoice,
            Rate = _ttsOptions.Rate,
            MultiVoiceDialogue = _ttsOptions.MultiVoiceDialogue,
            MultiColumnOrder = _ttsOptions.MultiColumnOrder,
            SkipHeaderFooter = _ttsOptions.SkipHeaderFooter,
            SkipFootnotes = _ttsOptions.SkipFootnotes,
            AutoDetectLanguage = _ttsOptions.AutoDetectLanguage,
            NormalizeText = _ttsOptions.NormalizeText,
        };

        if (chapterChk.Checked && hasBookmarks)
        {
            using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục lưu các chương sách nói" };
            if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

            var chapters = new List<(string Title, int StartPage)>();
            foreach (PdfBookmark bm in _document.Bookmarks!)
            {
                int sp = Math.Clamp(bm.PageIndex + 1, 1, _pageCount);
                if (sp >= p1 && sp <= p2)
                {
                    chapters.Add((string.IsNullOrWhiteSpace(bm.Title) ? $"Chuong_{sp}" : bm.Title.Trim(), sp));
                }
            }
            if (chapters.Count == 0) chapters.Add(("NoiDung", p1));
            chapters = chapters.OrderBy(c => c.StartPage).ToList();

            BeginProgress("Đang xuất sách nói theo chương...", chapters.Count);
            try
            {
                for (int c = 0; c < chapters.Count; c++)
                {
                    int startP = chapters[c].StartPage;
                    int endP = c + 1 < chapters.Count ? Math.Max(startP, chapters[c + 1].StartPage - 1) : p2;
                    var chapSentences = new List<TtsSentence>();
                    for (int p = startP; p <= endP; p++)
                    {
                        chapSentences.AddRange(await LoadPageSentencesAsync(p, CancellationToken.None));
                    }
                    if (chapSentences.Count == 0) continue;

                    string safeName = string.Concat(chapters[c].Title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
                    if (safeName.Length > 45) safeName = safeName[..45];
                    string outPath = Path.Combine(folderDlg.SelectedPath, $"{c + 1:00}_{safeName}.{ext}");
                    string? srtPath = srtChk.Checked ? Path.ChangeExtension(outPath, ".srt") : null;
                    await _ttsEngine.ExportSentencesToAudioAsync(chapSentences, exportOpts, outPath, srtPath, null, CancellationToken.None);
                    ReportProgress(c + 1, chapters.Count, $"Đã xong chương {c + 1}/{chapters.Count}");
                }
                MessageBox.Show(this, $"Đã xuất {chapters.Count} chương sách nói vào:\n{folderDlg.SelectedPath}", "Xuất Audio", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Lỗi khi xuất theo chương:\n{ex.Message}", "Xuất Audio", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                EndProgress();
            }
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = isMp3 ? "Audio MP3 (*.mp3)|*.mp3" : "Audio WAV (*.wav)|*.wav",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath ?? "document")}_p{p1}-{p2}.{ext}",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        var allSentences = new List<TtsSentence>();
        for (int p = p1; p <= p2; p++)
        {
            var list = await LoadPageSentencesAsync(p, CancellationToken.None);
            allSentences.AddRange(list);
        }
        if (allSentences.Count == 0)
        {
            MessageBox.Show(this, "Không tìm thấy văn bản để xuất audio trong khoảng trang đã chọn.", "Xuất Audio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        BeginProgress("Đang tổng hợp giọng đọc...", allSentences.Count);
        try
        {
            string? srtPath = srtChk.Checked ? Path.ChangeExtension(saveDlg.FileName, ".srt") : null;
            await _ttsEngine.ExportSentencesToAudioAsync(allSentences, exportOpts, saveDlg.FileName, srtPath,
                (cur, tot) => Invoke(() => ReportProgress(cur, tot, "Đang xuất audio")),
                CancellationToken.None);
            MessageBox.Show(this, $"Đã xuất file audio thành công:\n{saveDlg.FileName}", "Xuất Audio", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Lỗi khi xuất audio:\n{ex.Message}", "Xuất Audio", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
        }
    }
}
