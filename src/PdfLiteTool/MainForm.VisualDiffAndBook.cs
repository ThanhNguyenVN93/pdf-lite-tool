using System.Drawing.Imaging;
using PdfiumViewer;
using PdfSharp.Drawing;
using Cv = OpenCvSharp;
using CvMat = OpenCvSharp.Mat;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;

namespace PdfLiteTool;

public partial class MainForm
{
    private static CvMat BitmapToCvMat(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return Cv.Cv2.ImDecode(ms.ToArray(), Cv.ImreadModes.Color);
    }

    private static Bitmap CvMatToBitmap(CvMat mat)
    {
        Cv.Cv2.ImEncode(".png", mat, out byte[] bytes);
        using var ms = new MemoryStream(bytes);
        return new Bitmap(ms);
    }

    // ---------------------------------------------------------------
    // 2. So sánh trực quan từng pixel bằng OpenCV (Visual Diff Overlay)
    // ---------------------------------------------------------------
    private void OpenVisualPixelDiffDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở tệp PDF thứ nhất trước khi so sánh trực quan.", "So sánh Pixel (OpenCV)", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var ofd = new OpenFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Chọn tệp PDF thứ hai để so sánh từng điểm ảnh",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        var rightDoc = LoadPdfWithPasswordRetry(ofd.FileName);
        if (rightDoc == null) return;

        using (rightDoc)
        using (var dlg = new Form
        {
            Text = $"So sánh từng Pixel (OpenCV) — {Path.GetFileName(_filePath)}  ↔  {Path.GetFileName(ofd.FileName)}",
            Width = 1100,
            Height = 720,
            MinimumSize = new Size(860, 560),
            StartPosition = FormStartPosition.CenterParent,
        })
        {
            int curPage = Math.Clamp(_selectedPage, 1, Math.Min(_pageCount, rightDoc.PageCount));
            int maxPages = Math.Max(_pageCount, rightDoc.PageCount);

            var topBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 46,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(12, 8, 12, 6),
                BackColor = UiTheme.SurfaceAlt,
            };

            var prevBtn = new Button { Text = "◀ Trước", Width = 80, Height = 30 };
            var nextBtn = new Button { Text = "Sau ▶", Width = 80, Height = 30 };
            var pageLbl = new Label { AutoSize = true, Font = new Font("Segoe UI", 9.2f, FontStyle.Bold), Margin = new Padding(8, 7, 12, 0) };

            var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
            modeCombo.Items.AddRange(new object[]
            {
                "Chồng lớp tô ĐỎ vùng khác biệt",
                "Chỉ hiện điểm khác biệt (nền trắng)",
                "Cộng kênh màu (Cũ=Xanh / Mới=Đỏ)"
            });
            modeCombo.SelectedIndex = 0;

            var threshTrack = new TrackBar { Minimum = 10, Maximum = 100, Value = 30, Width = 110, TickStyle = TickStyle.None };
            var diffPctLbl = new Label { AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = Color.Crimson, Margin = new Padding(10, 7, 0, 0) };

            topBar.Controls.AddRange(new Control[]
            {
                prevBtn, nextBtn, pageLbl, modeCombo,
                new Label { Text = "Ngưỡng:", AutoSize = true, Margin = new Padding(10, 7, 2, 0) },
                threshTrack, diffPctLbl
            });

            var picBox = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = UiTheme.CanvasBg,
            };

            void RenderDiff()
            {
                pageLbl.Text = $"Trang {curPage}/{maxPages}";
                if (curPage > _pageCount || curPage > rightDoc.PageCount)
                {
                    picBox.Image?.Dispose();
                    picBox.Image = null;
                    diffPctLbl.Text = "Trang không tồn tại ở cả 2 tệp";
                    return;
                }

                const float dpi = 140f;
                var szL = _document.PageSizes[curPage - 1];
                int w = Math.Max(100, (int)Math.Round(szL.Width / 72f * dpi));
                int h = Math.Max(100, (int)Math.Round(szL.Height / 72f * dpi));

                using var bmpL = (Bitmap)_document.Render(curPage - 1, w, h, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                using var bmpR = (Bitmap)rightDoc.Render(curPage - 1, w, h, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);

                using var matL = BitmapToCvMat(bmpL);
                using var matR = BitmapToCvMat(bmpR);
                if (matR.Size() != matL.Size())
                {
                    Cv.Cv2.Resize(matR, matR, matL.Size());
                }

                using var grayL = new CvMat();
                using var grayR = new CvMat();
                Cv.Cv2.CvtColor(matL, grayL, Cv.ColorConversionCodes.BGR2GRAY);
                Cv.Cv2.CvtColor(matR, grayR, Cv.ColorConversionCodes.BGR2GRAY);

                using var diff = new CvMat();
                Cv.Cv2.Absdiff(grayL, grayR, diff);

                using var mask = new CvMat();
                Cv.Cv2.Threshold(diff, mask, threshTrack.Value, 255, Cv.ThresholdTypes.Binary);

                // Làm giãn nhẹ để dễ nhìn các nét mảnh bị sửa
                using var kernel = Cv.Cv2.GetStructuringElement(Cv.MorphShapes.Rect, new Cv.Size(3, 3));
                using var dilateMask = new CvMat();
                Cv.Cv2.Dilate(mask, dilateMask, kernel);

                int changedPixels = Cv.Cv2.CountNonZero(mask);
                double pct = (changedPixels * 100.0) / Math.Max(1, mask.Rows * mask.Cols);
                diffPctLbl.Text = $"Khác biệt: {pct:F2}%";

                using var output = new CvMat();
                if (modeCombo.SelectedIndex == 0)
                {
                    Cv.Cv2.AddWeighted(matL, 0.5, matR, 0.5, 0, output);
                    output.SetTo(new Cv.Scalar(38, 38, 220), dilateMask);
                }
                else if (modeCombo.SelectedIndex == 1)
                {
                    output.Create(matL.Size(), Cv.MatType.CV_8UC3);
                    output.SetTo(new Cv.Scalar(255, 255, 255));
                    output.SetTo(new Cv.Scalar(38, 38, 220), dilateMask);
                }
                else
                {
                    // Kênh cũ = Xanh dương, Kênh mới = Đỏ
                    Cv.Cv2.AddWeighted(matL, 0.5, matR, 0.5, 0, output);
                    using var onlyL = new CvMat();
                    using var onlyR = new CvMat();
                    Cv.Cv2.Subtract(grayR, grayL, onlyL);
                    Cv.Cv2.Subtract(grayL, grayR, onlyR);
                    using var mL = new CvMat();
                    using var mR = new CvMat();
                    Cv.Cv2.Threshold(onlyL, mL, threshTrack.Value, 255, Cv.ThresholdTypes.Binary);
                    Cv.Cv2.Threshold(onlyR, mR, threshTrack.Value, 255, Cv.ThresholdTypes.Binary);
                    output.SetTo(new Cv.Scalar(220, 80, 30), mL); // Xoá (Blue)
                    output.SetTo(new Cv.Scalar(38, 38, 220), mR); // Thêm (Red)
                }

                var old = picBox.Image;
                picBox.Image = CvMatToBitmap(output);
                old?.Dispose();
            }

            prevBtn.Click += (_, _) => { if (curPage > 1) { curPage--; RenderDiff(); } };
            nextBtn.Click += (_, _) => { if (curPage < maxPages) { curPage++; RenderDiff(); } };
            modeCombo.SelectedIndexChanged += (_, _) => RenderDiff();
            threshTrack.Scroll += (_, _) => RenderDiff();

            dlg.Controls.Add(picBox);
            dlg.Controls.Add(topBar);
            UiTheme.StyleDialog(dlg);
            RenderDiff();
            dlg.ShowDialog(this);
        }
    }

    // ---------------------------------------------------------------
    // 3. Tách trang sách scan 2 mặt & Cắt viền thừa tự động (OpenCV)
    // ---------------------------------------------------------------
    private void OpenBookSplitAndCropDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở tệp PDF scan trước khi tách trang đôi / cắt viền.", "Tách trang sách & Cắt viền", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Tách trang sách đôi & Cắt viền tự động (OpenCV)",
            Width = 460,
            Height = 270,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        var splitBookChk = new CheckBox
        {
            Text = "Tách đôi trang sách (1 tờ ngang A3/A4 → 2 trang đơn Trái / Phải)",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
        };
        var smartSpineChk = new CheckBox
        {
            Text = "Tự tìm khe gáy sách ở giữa (45%–55%) thay vì cắt cứng 50%",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(18, 0, 0, 8),
        };
        var autoCropChk = new CheckBox
        {
            Text = "Tự động cắt bỏ viền đen / xám / lề trắng thừa xung quanh",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10),
        };
        splitBookChk.CheckedChanged += (_, _) => smartSpineChk.Enabled = splitBookChk.Checked;

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 410, Margin = new Padding(0, 0, 0, 14) };
        scopeCombo.Items.AddRange(new object[] { "Áp dụng cho toàn bộ các trang", $"Chỉ trang hiện tại (Trang {_selectedPage})" });
        scopeCombo.SelectedIndex = 0;

        var btns = new FlowLayoutPanel { Width = 410, Height = 40, FlowDirection = FlowDirection.RightToLeft };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 30 };
        var runBtn = new Button { Text = "Thực hiện & Lưu...", DialogResult = DialogResult.OK, Width = 145, Height = 30 };
        btns.Controls.AddRange(new Control[] { cancelBtn, runBtn });

        layout.Controls.AddRange(new Control[] { splitBookChk, smartSpineChk, autoCropChk, scopeCombo, btns });
        dlg.Controls.Add(layout);
        dlg.AcceptButton = runBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (!splitBookChk.Checked && !autoCropChk.Checked) return;

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã tách trang / cắt viền",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_catle.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        bool doSplit = splitBookChk.Checked;
        bool smartSpine = smartSpineChk.Checked;
        bool doCrop = autoCropChk.Checked;
        bool onlyCurrent = scopeCombo.SelectedIndex == 1;

        Cursor = Cursors.WaitCursor;
        BeginProgress("Đang xử lý trang sách & cắt viền...", _pageCount);
        try
        {
            using var output = new SharpPdfDocument();
            const float dpi = 200f;

            for (int i = 0; i < _pageCount; i++)
            {
                if (onlyCurrent && i + 1 != _selectedPage) continue;
                ReportProgress(i + 1, _pageCount, $"Đang xử lý trang {i + 1}/{_pageCount}");

                var sz = _document.PageSizes[i];
                int wPx = Math.Max(8, (int)Math.Round(sz.Width / 72f * dpi));
                int hPx = Math.Max(8, (int)Math.Round(sz.Height / 72f * dpi));
                using var rendered = (Bitmap)_document.Render(i, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                using var mat = BitmapToCvMat(rendered);

                var parts = new List<CvMat>();
                if (doSplit)
                {
                    int splitX = smartSpine ? FindOptimalBookSpineX(mat) : mat.Width / 2;
                    splitX = Math.Clamp(splitX, mat.Width / 4, mat.Width * 3 / 4);
                    parts.Add(new CvMat(mat, new Cv.Rect(0, 0, splitX, mat.Height)).Clone());
                    parts.Add(new CvMat(mat, new Cv.Rect(splitX, 0, mat.Width - splitX, mat.Height)).Clone());
                }
                else
                {
                    parts.Add(mat.Clone());
                }

                foreach (var pMat in parts)
                {
                    using (pMat)
                    {
                        using var finalMat = doCrop ? AutoCropMargins(pMat) : pMat.Clone();
                        Cv.Cv2.ImEncode(".png", finalMat, out byte[] pngBytes);
                        using var ms = new MemoryStream(pngBytes);
                        var page = output.AddPage();
                        page.Width = XUnit.FromPoint(finalMat.Width * 72.0 / dpi);
                        page.Height = XUnit.FromPoint(finalMat.Height * 72.0 / dpi);
                        using var xImg = XImage.FromStream(ms);
                        using var gfx = XGraphics.FromPdfPage(page);
                        gfx.DrawImage(xImg, 0, 0, page.Width.Point, page.Height.Point);
                    }
                }
            }

            output.Save(sfd.FileName);
            AppLogger.Info("BookSplitCrop", $"Đã xuất {output.PageCount} trang -> '{sfd.FileName}'");
            MessageBox.Show(this, $"Đã xử lý và lưu {output.PageCount} trang:\n{Path.GetFileName(sfd.FileName)}", "Tách trang sách & Cắt viền", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(sfd.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("BookSplitCrop", "Xử lý thất bại", ex);
            MessageBox.Show(this, $"Xử lý thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    private static int FindOptimalBookSpineX(CvMat bgrMat)
    {
        using var gray = new CvMat();
        Cv.Cv2.CvtColor(bgrMat, gray, Cv.ColorConversionCodes.BGR2GRAY);
        int startX = (int)(gray.Width * 0.44);
        int endX = (int)(gray.Width * 0.56);
        int bestX = gray.Width / 2;
        double bestScore = double.MinValue;

        using var colMeans = new CvMat();
        Cv.Cv2.Reduce(gray, colMeans, Cv.ReduceDimension.Row, Cv.ReduceTypes.Avg, Cv.MatType.CV_64F);
        for (int x = startX; x <= endX; x++)
        {
            double mean = colMeans.At<double>(0, x);
            if (mean > bestScore)
            {
                bestScore = mean;
                bestX = x;
            }
        }
        return bestX;
    }

    private static CvMat AutoCropMargins(CvMat bgrMat)
    {
        using var gray = new CvMat();
        Cv.Cv2.CvtColor(bgrMat, gray, Cv.ColorConversionCodes.BGR2GRAY);

        // Bỏ viền đen sát mép (<= 45) và nền trắng (>= 242) để tìm vùng nội dung thực
        using var mask = new CvMat();
        Cv.Cv2.InRange(gray, new Cv.Scalar(45), new Cv.Scalar(235), mask);

        // Loại bỏ nhiễu nhỏ
        using var kernel = Cv.Cv2.GetStructuringElement(Cv.MorphShapes.Rect, new Cv.Size(5, 5));
        Cv.Cv2.MorphologyEx(mask, mask, Cv.MorphTypes.Open, kernel);

        using var nonZero = new CvMat();
        Cv.Cv2.FindNonZero(mask, nonZero);
        if (nonZero.Empty() || nonZero.Rows < 20)
        {
            return bgrMat.Clone();
        }

        Cv.Rect box = Cv.Cv2.BoundingRect(nonZero);

        int pad = 24;
        int x = Math.Max(0, box.X - pad);
        int y = Math.Max(0, box.Y - pad);
        int r = Math.Min(bgrMat.Width, box.Right + pad);
        int b = Math.Min(bgrMat.Height, box.Bottom + pad);
        int w = Math.Max(32, r - x);
        int h = Math.Max(32, b - y);

        return new CvMat(bgrMat, new Cv.Rect(x, y, w, h)).Clone();
    }
}
