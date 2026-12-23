using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Guna.UI2.WinForms;
using PdfiumViewer;
using Tesseract;
using ZXing;
using ZXing.Common;
using Cv = OpenCvSharp;
using CvMat = OpenCvSharp.Mat;

namespace PdfLiteTool;

public partial class MainForm
{
    private bool _smartSnipMode;
    private bool _isDraggingSmartSnip;
    private Point _smartSnipDragStart;
    private Rectangle _smartSnipDragRect;
    private Guna2Button _smartSnipToolbarBtn = null!;

    private void ToggleSmartSnipMode()
    {
        if (_document == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi khoanh vùng thông minh.", "Khoanh vùng thông minh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_highlightMode) ToggleHighlightMode();
        if (_redactMode) ToggleRedactMode();
        if (_editTextMode) ToggleEditTextMode();

        _smartSnipMode = !_smartSnipMode;
        _isDraggingSmartSnip = false;
        _smartSnipDragRect = Rectangle.Empty;

        UpdateSmartSnipButtonVisual();
        _pageImage.Cursor = _smartSnipMode ? Cursors.Cross : Cursors.Default;
        _pageImage.Invalidate();
    }

    private void UpdateSmartSnipButtonVisual()
    {
        if (_smartSnipToolbarBtn == null) return;
        _smartSnipToolbarBtn.FillColor = _smartSnipMode ? UiTheme.AccentSoft : RibbonBgColor;
        _smartSnipToolbarBtn.BorderThickness = _smartSnipMode ? 1 : 0;
        _smartSnipToolbarBtn.BorderColor = _smartSnipMode ? AccentColor : Color.Transparent;
        _smartSnipToolbarBtn.ForeColor = _smartSnipMode ? AccentColor : RowLabelColor;
    }

    private bool TryBeginSmartSnip(PictureBox pic, MouseEventArgs e)
    {
        if (!_smartSnipMode || e.Button != MouseButtons.Left) return false;
        _isDraggingSmartSnip = true;
        _smartSnipDragStart = e.Location;
        _smartSnipDragRect = Rectangle.Empty;
        return true;
    }

    private bool TryMoveSmartSnip(PictureBox pic, MouseEventArgs e)
    {
        if (!_isDraggingSmartSnip) return false;
        int x = Math.Clamp(Math.Min(_smartSnipDragStart.X, e.X), 0, pic.Width);
        int y = Math.Clamp(Math.Min(_smartSnipDragStart.Y, e.Y), 0, pic.Height);
        int r = Math.Clamp(Math.Max(_smartSnipDragStart.X, e.X), 0, pic.Width);
        int b = Math.Clamp(Math.Max(_smartSnipDragStart.Y, e.Y), 0, pic.Height);
        _smartSnipDragRect = new Rectangle(x, y, r - x, b - y);
        pic.Invalidate();
        return true;
    }

    private bool TryEndSmartSnip(PictureBox pic, int oneBasedPage)
    {
        if (!_isDraggingSmartSnip) return false;
        _isDraggingSmartSnip = false;

        var rect = _smartSnipDragRect;
        _smartSnipDragRect = Rectangle.Empty;
        _smartSnipMode = false;
        UpdateSmartSnipButtonVisual();
        pic.Cursor = Cursors.Default;
        pic.Invalidate();

        if (rect.Width < 12 || rect.Height < 12 || pic.Width <= 0 || pic.Height <= 0 || _document == null)
            return true;

        float nx = rect.X / (float)pic.Width;
        float ny = rect.Y / (float)pic.Height;
        float nw = rect.Width / (float)pic.Width;
        float nh = rect.Height / (float)pic.Height;

        int pageIdx = Math.Clamp(oneBasedPage - 1, 0, _pageCount - 1);
        var cropped = RenderCroppedRegion(pageIdx, nx, ny, nw, nh);
        if (cropped != null)
        {
            ShowSmartSnipActionsDialog(cropped);
        }
        return true;
    }

    private void DrawSmartSnipOverlay(Graphics g)
    {
        if (!_smartSnipMode && !_isDraggingSmartSnip) return;
        if (_smartSnipDragRect.Width <= 2 || _smartSnipDragRect.Height <= 2) return;

        using var fill = new SolidBrush(Color.FromArgb(45, 37, 99, 235));
        using var pen = new Pen(AccentColor, 2f) { DashStyle = DashStyle.Dash };
        g.FillRectangle(fill, _smartSnipDragRect);
        g.DrawRectangle(pen, _smartSnipDragRect);
    }

    private Bitmap? RenderCroppedRegion(int pageIdx, float nx, float ny, float nw, float nh)
    {
        if (_document == null) return null;
        var sizePts = _document.PageSizes[pageIdx];
        const float dpi = 260f;
        int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72f * dpi), 300, 3600);
        int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72f * dpi), 300, 4600);

        using var fullBmp = (Bitmap)_document.Render(pageIdx, wPx, hPx, dpi, dpi, _rotation, PdfRenderFlags.Annotations);
        int cx = Math.Clamp((int)Math.Round(nx * fullBmp.Width), 0, fullBmp.Width - 1);
        int cy = Math.Clamp((int)Math.Round(ny * fullBmp.Height), 0, fullBmp.Height - 1);
        int cw = Math.Clamp((int)Math.Round(nw * fullBmp.Width), 8, fullBmp.Width - cx);
        int ch = Math.Clamp((int)Math.Round(nh * fullBmp.Height), 8, fullBmp.Height - cy);

        var cropRect = new Rectangle(cx, cy, cw, ch);
        return fullBmp.Clone(cropRect, PixelFormat.Format32bppArgb);
    }

    private void ShowSmartSnipActionsDialog(Bitmap croppedBmp)
    {
        using (croppedBmp)
        using (var dlg = new Form
        {
            Text = "Khoanh vùng thông minh — OCR / Dịch / Bảng / QR",
            Width = 720,
            Height = 540,
            MinimumSize = new Size(600, 440),
            StartPosition = FormStartPosition.CenterParent,
        })
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(12),
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 145));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var picBox = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = croppedBmp,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = UiTheme.CanvasBg,
            };

            var actionsBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                Padding = new Padding(0, 8, 0, 8),
            };

            var ocrCopyBtn = UiTheme.CreatePrimaryButton("OCR & Copy chữ", 145, 32, UiIcons.IconKind.Ocr);
            var translateBtn = UiTheme.CreatePrimaryButton("Dịch Anh ↔ Việt", 145, 32, UiIcons.IconKind.Translate);
            var tableBtn = UiTheme.CreateSecondaryButton("Tách bảng → Excel", 155, 32, UiIcons.IconKind.TableExcel);
            var qrBtn = UiTheme.CreateSecondaryButton("Giải mã QR / Barcode", 165, 32, UiIcons.IconKind.QrCode);

            actionsBar.Controls.AddRange(new Control[] { ocrCopyBtn, translateBtn, tableBtn, qrBtn });

            var resultBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Segoe UI", 10f),
            };

            var bottomBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(0, 8, 0, 0),
            };
            var closeBtn = UiTheme.CreateSecondaryButton("Đóng", 85, 30);
            var copyResBtn = UiTheme.CreateSecondaryButton("Sao chép kết quả", 140, 30, UiIcons.IconKind.CopyText);
            var openUrlBtn = UiTheme.CreatePrimaryButton("Mở liên kết", 120, 30);
            openUrlBtn.Visible = false;

            var statusLbl = new Label
            {
                Text = "Đang tự động nhận dạng chữ vùng đã khoanh...",
                AutoSize = true,
                Margin = new Padding(0, 7, 14, 0),
                ForeColor = UiTheme.TextMuted,
            };
            bottomBar.Controls.AddRange(new Control[] { closeBtn, copyResBtn, openUrlBtn, statusLbl });

            root.Controls.Add(picBox, 0, 0);
            root.Controls.Add(actionsBar, 0, 1);
            root.Controls.Add(resultBox, 0, 2);
            root.Controls.Add(bottomBar, 0, 3);
            dlg.Controls.Add(root);

            string? RunRegionOcr()
            {
                var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
                var langCode = GetSelectedOcrLangCode(tessdataPath);
                if (string.IsNullOrEmpty(langCode)) return null;

                var tempPng = Path.Combine(Path.GetTempPath(), $"pdflitetool_snip_{Guid.NewGuid():N}.png");
                try
                {
                    croppedBmp.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);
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

            async Task ExecuteOcrAsync(bool copyToClipboard)
            {
                ocrCopyBtn.Enabled = false;
                statusLbl.Text = "Đang OCR vùng chọn...";
                try
                {
                    string? text = await Task.Run(RunRegionOcr);
                    if (text == null)
                    {
                        statusLbl.Text = "Thiếu dữ liệu ngôn ngữ tessdata.";
                        return;
                    }
                    resultBox.Text = text;
                    if (copyToClipboard && !string.IsNullOrWhiteSpace(text))
                    {
                        Clipboard.SetText(text);
                        statusLbl.Text = $"Đã OCR ({text.Length} ký tự) và sao chép vào Clipboard.";
                    }
                    else
                    {
                        statusLbl.Text = string.IsNullOrWhiteSpace(text)
                            ? "Không nhận dạng được chữ trong vùng này."
                            : $"Đã OCR xong ({text.Length} ký tự).";
                    }
                }
                catch (Exception ex)
                {
                    statusLbl.Text = $"Lỗi OCR: {ex.Message}";
                }
                finally
                {
                    ocrCopyBtn.Enabled = true;
                }
            }

            ocrCopyBtn.Click += async (_, _) => await ExecuteOcrAsync(copyToClipboard: true);

            translateBtn.Click += async (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(resultBox.Text))
                    await ExecuteOcrAsync(copyToClipboard: false);

                string txt = resultBox.Text.Trim();
                if (string.IsNullOrEmpty(txt))
                {
                    MessageBox.Show(dlg, "Chưa có văn bản để dịch.", "Dịch nhanh", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                OpenTranslateAndSummaryTool(txt);
            };

            tableBtn.Click += async (_, _) =>
            {
                var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
                var langCode = GetSelectedOcrLangCode(tessdataPath);
                if (string.IsNullOrEmpty(langCode))
                {
                    MessageBox.Show(dlg, "Thiếu dữ liệu ngôn ngữ OCR trong thư mục tessdata.", "Tách bảng", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                tableBtn.Enabled = false;
                statusLbl.Text = "Đang phân tích bảng trong vùng chọn...";
                try
                {
                    var tableRows = await Task.Run(() =>
                    {
                        var tempPng = Path.Combine(Path.GetTempPath(), $"pdflitetool_sniptbl_{Guid.NewGuid():N}.png");
                        try
                        {
                            croppedBmp.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);
                            using var engine = new TesseractEngine(tessdataPath, langCode, EngineMode.Default);
                            var words = ExtractOcrWordBoxes(engine, tempPng);
                            if (words.Count == 0) return new List<List<string>>();

                            using var gray = Cv.Cv2.ImRead(tempPng, Cv.ImreadModes.Grayscale);
                            if (!gray.Empty())
                            {
                                var gridTables = ExtractTablesByGridLines(gray, words);
                                if (gridTables.Count > 0) return gridTables[0];
                            }
                            return ExtractTableByWordColumns(words);
                        }
                        finally
                        {
                            if (File.Exists(tempPng)) { try { File.Delete(tempPng); } catch { } }
                        }
                    });

                    if (tableRows.Count == 0)
                    {
                        statusLbl.Text = "Không nhận diện được cấu trúc bảng rõ ràng trong vùng chọn.";
                        return;
                    }

                    using var sfd = new SaveFileDialog
                    {
                        Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                        FileName = $"Bang_vung_chon_{DateTime.Now:HHmmss}.xlsx",
                    };
                    if (sfd.ShowDialog(dlg) == DialogResult.OK)
                    {
                        XlsxWriter.Save(sfd.FileName, new[] { new XlsxWriter.SheetData("Bang_Vung_Chon", tableRows) });
                        statusLbl.Text = $"Đã xuất bảng ({tableRows.Count} dòng) ra Excel.";
                        if (MessageBox.Show(dlg, "Xuất Excel thành công! Mở tệp ngay?", "Bảng → Excel", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                            Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
                    }
                }
                catch (Exception ex)
                {
                    statusLbl.Text = $"Lỗi tách bảng: {ex.Message}";
                }
                finally
                {
                    tableBtn.Enabled = true;
                }
            };

            qrBtn.Click += (_, _) =>
            {
                var found = DetectBarcodesOnSingleBitmap(croppedBmp);
                if (found.Count == 0)
                {
                    statusLbl.Text = "Không tìm thấy mã QR / Barcode trong vùng chọn.";
                    openUrlBtn.Visible = false;
                    return;
                }

                resultBox.Text = string.Join(Environment.NewLine, found.Select(f => $"[{f.Format}] {f.Content}"));
                string first = found[0].Content;
                Clipboard.SetText(first);
                openUrlBtn.Tag = first;
                openUrlBtn.Visible = Uri.TryCreate(first, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
                statusLbl.Text = $"Đã giải mã {found.Count} mã và copy mã đầu tiên vào Clipboard.";
            };

            openUrlBtn.Click += (_, _) =>
            {
                if (openUrlBtn.Tag is string url && Uri.TryCreate(url, UriKind.Absolute, out var uri))
                    Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            };

            copyResBtn.Click += (_, _) =>
            {
                if (string.IsNullOrEmpty(resultBox.Text)) return;
                Clipboard.SetText(resultBox.Text);
                statusLbl.Text = "Đã sao chép kết quả vào Clipboard.";
            };

            closeBtn.Click += (_, _) => dlg.Close();
            UiTheme.StyleDialog(dlg);
            dlg.Shown += async (_, _) => await ExecuteOcrAsync(copyToClipboard: false);
            dlg.ShowDialog(this);
        }
    }

    private static List<BarcodeHit> DetectBarcodesOnSingleBitmap(Bitmap bmp)
    {
        var results = new List<BarcodeHit>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats = new List<BarcodeFormat>
                {
                    BarcodeFormat.QR_CODE, BarcodeFormat.CODE_128, BarcodeFormat.CODE_39,
                    BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A,
                    BarcodeFormat.ITF, BarcodeFormat.PDF_417, BarcodeFormat.DATA_MATRIX, BarcodeFormat.AZTEC,
                },
            },
        };

        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var bmpData = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int byteCount = Math.Abs(bmpData.Stride) * bmp.Height;
            byte[] pixels = new byte[byteCount];
            Marshal.Copy(bmpData.Scan0, pixels, 0, byteCount);
            var source = new RGBLuminanceSource(pixels, bmp.Width, bmp.Height, RGBLuminanceSource.BitmapFormat.BGRA32);
            var multi = reader.DecodeMultiple(source);
            if (multi != null)
            {
                foreach (var m in multi)
                {
                    if (!string.IsNullOrWhiteSpace(m.Text) && seen.Add(m.Text))
                        results.Add(new BarcodeHit(1, m.BarcodeFormat.ToString(), m.Text));
                }
            }
        }
        finally
        {
            bmp.UnlockBits(bmpData);
        }

        using var cvQr = new Cv.QRCodeDetector();
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        using var gray = Cv.Cv2.ImDecode(ms.ToArray(), Cv.ImreadModes.Grayscale);
        if (!gray.Empty())
        {
            string? qrText = cvQr.DetectAndDecode(gray, out _);
            if (!string.IsNullOrWhiteSpace(qrText) && seen.Add(qrText))
                results.Add(new BarcodeHit(1, "QR_CODE", qrText));
        }

        return results;
    }
}
