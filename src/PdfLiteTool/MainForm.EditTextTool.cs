using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Guna.UI2.WinForms;
using PdfiumViewer;
using PdfSharp.Drawing;
using Tesseract;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private sealed class EditTextRegion
    {
        public int PageNumber { get; init; }
        public RectangleF NormalizedBounds { get; init; }
        public string NewText { get; set; } = "";
        public string FontName { get; set; } = "Segoe UI";
        public float FontSizePt { get; set; } = 11f;
        public Color TextColor { get; set; } = Color.Black;
        public bool Bold { get; set; }
    }

    // ---------------------------------------------------------------
    // 6.1.1 Sửa chữ trực tiếp trong PDF (Edit Text — Redact & Overlay)
    // ---------------------------------------------------------------
    private bool _editTextMode;
    private Guna2Button _editTextToolbarBtn = null!;
    private bool _isDraggingEditText;
    private Point _editTextDragStart;
    private Rectangle _editTextDragRect;
    private readonly Dictionary<int, List<EditTextRegion>> _pendingTextEdits = new();

    private void ToggleEditTextMode()
    {
        if (_document == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi sửa chữ trực tiếp.", "Sửa chữ trực tiếp", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_highlightMode) ToggleHighlightMode();
        if (_redactMode) ToggleRedactMode();
        if (_smartSnipMode) ToggleSmartSnipMode();

        _editTextMode = !_editTextMode;
        _isDraggingEditText = false;
        _editTextDragRect = Rectangle.Empty;

        UpdateEditTextButtonVisual();
        _pageImage.Cursor = _editTextMode ? Cursors.Cross : Cursors.Default;
        _pageImage.Invalidate();

        if (!_editTextMode && _pendingTextEdits.Values.Sum(l => l.Count) > 0)
        {
            var res = MessageBox.Show(
                this,
                "Bạn có muốn lưu các chỗ đã sửa chữ vào tệp PDF mới không?",
                "Lưu chữ đã sửa",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (res == DialogResult.Yes)
            {
                SaveEditedTextToPdf();
            }
        }
    }

    private void UpdateEditTextButtonVisual()
    {
        if (_editTextToolbarBtn == null) return;
        _editTextToolbarBtn.FillColor = _editTextMode ? ColorTranslator.FromHtml("#DBEAFE") : RibbonBgColor;
        _editTextToolbarBtn.BorderThickness = _editTextMode ? 1 : 0;
        _editTextToolbarBtn.BorderColor = _editTextMode ? ColorTranslator.FromHtml("#2563EB") : Color.Transparent;
        _editTextToolbarBtn.ForeColor = _editTextMode ? ColorTranslator.FromHtml("#1D4ED8") : RowLabelColor;
        var oldImg = _editTextToolbarBtn.Image;
        _editTextToolbarBtn.Image = UiIcons.Create(
            UiIcons.IconKind.Typewriter,
            _editTextMode ? ColorTranslator.FromHtml("#1D4ED8") : RowLabelColor,
            15);
        oldImg?.Dispose();
    }

    private bool TryBeginEditText(PictureBox pic, MouseEventArgs e)
    {
        if (!_editTextMode || e.Button != MouseButtons.Left) return false;
        _isDraggingEditText = true;
        _editTextDragStart = e.Location;
        _editTextDragRect = Rectangle.Empty;
        return true;
    }

    private bool TryMoveEditText(PictureBox pic, MouseEventArgs e)
    {
        if (!_isDraggingEditText) return false;
        int x = Math.Clamp(Math.Min(_editTextDragStart.X, e.X), 0, pic.Width);
        int y = Math.Clamp(Math.Min(_editTextDragStart.Y, e.Y), 0, pic.Height);
        int r = Math.Clamp(Math.Max(_editTextDragStart.X, e.X), 0, pic.Width);
        int b = Math.Clamp(Math.Max(_editTextDragStart.Y, e.Y), 0, pic.Height);
        _editTextDragRect = new Rectangle(x, y, r - x, b - y);
        pic.Invalidate();
        return true;
    }

    private bool TryEndEditText(PictureBox pic, int oneBasedPage)
    {
        if (!_isDraggingEditText) return false;
        _isDraggingEditText = false;

        var rect = _editTextDragRect;
        _editTextDragRect = Rectangle.Empty;
        pic.Invalidate();

        if (rect.Width < 10 || rect.Height < 8 || pic.Width <= 0 || pic.Height <= 0 || _document == null)
            return true;

        float nx = rect.X / (float)pic.Width;
        float ny = rect.Y / (float)pic.Height;
        float nw = rect.Width / (float)pic.Width;
        float nh = rect.Height / (float)pic.Height;

        int pageIdx = Math.Clamp(oneBasedPage - 1, 0, _pageCount - 1);
        var norm = new RectangleF(nx, ny, nw, nh);
        string guess = TryOcrGuessText(pageIdx, norm);
        OpenEditTextInputDialog(oneBasedPage, norm, guess);
        return true;
    }

    private void DrawEditTextOverlay(Graphics g)
    {
        if (_pendingTextEdits.TryGetValue(_selectedPage, out var list) && _pageImage.Width > 0 && _pageImage.Height > 0)
        {
            using var editPen = new Pen(ColorTranslator.FromHtml("#2563EB"), 1.2f) { DashStyle = DashStyle.Dash };
            foreach (var region in list)
            {
                var r = new RectangleF(
                    region.NormalizedBounds.X * _pageImage.Width,
                    region.NormalizedBounds.Y * _pageImage.Height,
                    region.NormalizedBounds.Width * _pageImage.Width,
                    region.NormalizedBounds.Height * _pageImage.Height);
                g.FillRectangle(Brushes.White, r);
                g.DrawRectangle(editPen, r.X, r.Y, r.Width, r.Height);
                if (!string.IsNullOrEmpty(region.NewText))
                {
                    float fontPx = Math.Max(7f, r.Height * 0.68f);
                    using var font = new Font(region.FontName, fontPx, region.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                    using var brush = new SolidBrush(region.TextColor);
                    using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString(region.NewText, font, brush, r, fmt);
                }
            }
        }

        if (_isDraggingEditText && _editTextDragRect.Width > 0 && _editTextDragRect.Height > 0)
        {
            using var dragPen = new Pen(ColorTranslator.FromHtml("#2563EB"), 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(dragPen, _editTextDragRect);
        }
    }

    private string TryOcrGuessText(int pageIdx, RectangleF norm)
    {
        try
        {
            using var cropped = RenderCroppedRegion(pageIdx, norm.X, norm.Y, norm.Width, norm.Height);
            if (cropped == null) return "";

            var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
            var langCode = GetSelectedOcrLangCode(tessdataPath);
            if (string.IsNullOrEmpty(langCode)) return "";

            var tempPng = Path.Combine(Path.GetTempPath(), $"pdflitetool_edittext_{Guid.NewGuid():N}.png");
            try
            {
                cropped.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);
                using var engine = new TesseractEngine(tessdataPath, langCode, EngineMode.Default);
                using var pix = Pix.LoadFromFile(tempPng);
                using var page = engine.Process(pix);
                return page.GetText()?.Trim() ?? "";
            }
            finally
            {
                if (File.Exists(tempPng)) { try { File.Delete(tempPng); } catch { } }
            }
        }
        catch
        {
            return "";
        }
    }

    private void OpenEditTextInputDialog(int oneBasedPage, RectangleF norm, string ocrGuess)
    {
        using var dlg = new Form
        {
            Text = $"Sửa chữ trực tiếp — Trang {oneBasedPage}",
            Width = 460,
            Height = 420,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Padding = new Padding(16, 14, 16, 0),
        };

        layout.Controls.Add(new Label
        {
            Text = "Văn bản gốc (nhận dạng tự động từ vùng đã chọn — có thể sai):",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 3),
        });
        var ocrBox = new TextBox
        {
            Text = ocrGuess,
            ReadOnly = true,
            Width = 400,
            BackColor = SystemColors.Control,
            Margin = new Padding(0, 0, 0, 10),
        };
        layout.Controls.Add(ocrBox);

        layout.Controls.Add(new Label { Text = "Văn bản mới sẽ hiển thị thay thế:", AutoSize = true, Margin = new Padding(0, 0, 0, 3) });
        var newTextBox = new TextBox
        {
            Text = ocrGuess,
            Width = 400,
            Height = 60,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Margin = new Padding(0, 0, 0, 10),
        };
        layout.Controls.Add(newTextBox);

        layout.Controls.Add(new Label { Text = "Định dạng chữ mới:", AutoSize = true, Margin = new Padding(0, 0, 0, 3) });
        var fontRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 0) };
        var fontCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        fontCombo.Items.AddRange(new object[] { "Segoe UI", "Arial", "Times New Roman", "Calibri" });
        fontCombo.SelectedIndex = 0;
        var sizeUpDown = new NumericUpDown { Minimum = 6, Maximum = 72, Value = 11, Width = 55, Margin = new Padding(8, 3, 0, 0) };
        var boldChk = new CheckBox { Text = "Đậm", AutoSize = true, Margin = new Padding(10, 6, 0, 0) };
        var colorBtn = new Button { Text = "Màu chữ ▾", Width = 85, Margin = new Padding(10, 0, 0, 0) };
        var chosenColor = Color.Black;
        colorBtn.Click += (_, _) =>
        {
            using var cd = new ColorDialog { Color = chosenColor };
            if (cd.ShowDialog(dlg) == DialogResult.OK) chosenColor = cd.Color;
        };
        fontRow.Controls.AddRange(new Control[] { fontCombo, sizeUpDown, boldChk, colorBtn });
        layout.Controls.Add(fontRow);

        layout.Controls.Add(new Label
        {
            Text = "Lưu ý: chỉ sửa đúng trong khung đã chọn, không tự xuống dòng sang đoạn khác.",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 10, 0, 0),
            MaximumSize = new Size(400, 0),
        });

        var btnRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            Height = 50,
            Padding = new Padding(16, 10, 16, 10),
        };
        var okBtn = UiTheme.CreatePrimaryButton("Áp dụng", 100, 32);
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 80, 32);
        btnRow.Controls.Add(okBtn);
        btnRow.Controls.Add(cancelBtn);

        okBtn.Click += (_, _) =>
        {
            var region = new EditTextRegion
            {
                PageNumber = oneBasedPage,
                NormalizedBounds = norm,
                NewText = newTextBox.Text,
                FontName = fontCombo.SelectedItem?.ToString() ?? "Segoe UI",
                FontSizePt = (float)sizeUpDown.Value,
                TextColor = chosenColor,
                Bold = boldChk.Checked,
            };
            if (!_pendingTextEdits.TryGetValue(oneBasedPage, out var list))
            {
                list = new List<EditTextRegion>();
                _pendingTextEdits[oneBasedPage] = list;
            }
            list.Add(region);
            dlg.DialogResult = DialogResult.OK;
        };
        cancelBtn.Click += (_, _) => dlg.DialogResult = DialogResult.Cancel;

        dlg.Controls.Add(layout);
        dlg.Controls.Add(btnRow);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
        _pageImage.Invalidate();
    }

    private void SaveEditedTextToPdf()
    {
        if (_document == null || _filePath == null || _pendingTextEdits.Values.Sum(l => l.Count) == 0) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã sửa chữ",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_da_sua_chu.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var output = new SharpPdfDocument();
            using var srcDoc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);

            int totalRegions = 0;
            for (int i = 0; i < srcDoc.PageCount; i++)
            {
                int pageNum = i + 1;
                if (!_pendingTextEdits.TryGetValue(pageNum, out var edits) || edits.Count == 0)
                {
                    output.AddPage(srcDoc.Pages[i]);
                    continue;
                }

                var sizePts = _document.PageSizes[i];
                const float dpi = 220f;
                int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
                int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));
                using var rendered = _document.Render(i, w, h, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);

                using (var g = Graphics.FromImage(rendered))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                    foreach (var region in edits)
                    {
                        var r = new RectangleF(
                            region.NormalizedBounds.X * w,
                            region.NormalizedBounds.Y * h,
                            region.NormalizedBounds.Width * w,
                            region.NormalizedBounds.Height * h);

                        // Che vùng chữ cũ bằng khối trắng (redact) trước khi vẽ chữ mới đè lên.
                        g.FillRectangle(Brushes.White, r);

                        if (!string.IsNullOrWhiteSpace(region.NewText))
                        {
                            float fontPx = region.FontSizePt * (dpi / 72f);
                            using var font = FitTextFontToBox(g, region.NewText, region.FontName, fontPx, region.Bold, r.Width, r.Height);
                            using var brush = new SolidBrush(region.TextColor);
                            using var fmt = new StringFormat { Trimming = StringTrimming.Word };
                            g.DrawString(region.NewText, font, brush, r, fmt);
                        }
                        totalRegions++;
                    }
                }

                using var ms = new MemoryStream();
                rendered.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                ms.Position = 0;

                var newPage = output.AddPage();
                newPage.Width = XUnit.FromPoint(sizePts.Width);
                newPage.Height = XUnit.FromPoint(sizePts.Height);
                using var xImg = XImage.FromStream(ms);
                using var gfx = XGraphics.FromPdfPage(newPage);
                gfx.DrawImage(xImg, 0, 0, newPage.Width.Point, newPage.Height.Point);
            }

            output.Save(saveDlg.FileName);
            AppLogger.Info("EditText", $"Đã sửa {totalRegions} vùng chữ trên '{_filePath}' -> '{saveDlg.FileName}'");
            AuditTrail.RecordEvent("Sửa chữ trực tiếp (Edit Text)", saveDlg.FileName, $"{totalRegions} vùng chữ, nguồn: {_filePath}");
            MessageBox.Show(
                this,
                $"Đã sửa {totalRegions} vùng chữ và lưu tại:\n{saveDlg.FileName}\n\nLưu ý: các trang có sửa chữ sẽ không còn chữ chọn/copy được (do phải bọc lại bằng ảnh để che chữ cũ triệt để); các trang không sửa vẫn giữ nguyên dạng văn bản gốc.",
                "Sửa chữ trực tiếp",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            _pendingTextEdits.Clear();
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("EditText", "Sửa chữ trực tiếp thất bại", ex);
            MessageBox.Show(this, $"Sửa chữ thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Tự co cỡ chữ nếu văn bản mới dài hơn khung gốc, để không tràn ra ngoài vùng đã che.</summary>
    private static Font FitTextFontToBox(Graphics g, string text, string fontName, float startPx, bool bold, float boxWidth, float boxHeight)
    {
        float size = Math.Max(6f, startPx);
        var style = bold ? FontStyle.Bold : FontStyle.Regular;
        while (size > 6f)
        {
            var font = new Font(fontName, size, style, GraphicsUnit.Pixel);
            var measured = g.MeasureString(text, font, new SizeF(boxWidth, 999f));
            if (measured.Width <= boxWidth && measured.Height <= boxHeight + 2f) return font;
            font.Dispose();
            size -= 0.5f;
        }
        return new Font(fontName, 6f, style, GraphicsUnit.Pixel);
    }
}
