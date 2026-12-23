using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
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
    private sealed record WordBox(string Text, int X1, int Y1, int X2, int Y2)
    {
        public int CenterX => (X1 + X2) / 2;
        public int CenterY => (Y1 + Y2) / 2;
    }

    private sealed record BarcodeHit(int PageNumber, string Format, string Content);

    // ---------------------------------------------------------------
    // Nhóm 4.4: Trích xuất bảng biểu PDF sang Excel (.xlsx)
    // ---------------------------------------------------------------
    private void ExportPdfTablesToExcel()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi trích xuất bảng biểu sang Excel.", "Trích xuất bảng → Excel", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        var langCode = GetSelectedOcrLangCode(tessdataPath);
        if (string.IsNullOrEmpty(langCode))
        {
            MessageBox.Show(this, "Thiếu dữ liệu ngôn ngữ OCR (vie.traineddata / eng.traineddata) trong thư mục \"tessdata\".", "Trích xuất bảng → Excel", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var extractedSheets = new List<XlsxWriter.SheetData>();

        using var dlg = new Form
        {
            Text = "Trích xuất bảng biểu PDF sang Excel (.xlsx)",
            Width = 960,
            Height = 640,
            MinimumSize = new Size(780, 520),
            StartPosition = FormStartPosition.CenterParent,
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12),
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Thanh tùy chọn trên cùng
        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8),
        };

        var rangeLabel = new Label { Text = "Trang cần tách:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) };
        var rangeBox = new TextBox { Text = $"{_selectedPage + 1}", Width = 90, Margin = new Padding(0, 3, 12, 0) };
        _toolTip.SetToolTip(rangeBox, $"Nhập trang hoặc khoảng trang (vd: 1, 2-5, hoặc 1-{_pageCount})");

        var modeLabel = new Label { Text = "Chế độ nhận diện:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) };
        var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Margin = new Padding(0, 3, 12, 0) };
        modeCombo.Items.AddRange(new object[]
        {
            "Tự động (Đường kẻ + Tọa độ)",
            "Theo đường kẻ ô bảng (OpenCV)",
            "Theo cột chữ (Bảng không viền)",
        });
        modeCombo.SelectedIndex = 0;

        var extractBtn = UiTheme.CreatePrimaryButton("Quét & Xem trước bảng", 170, 30, UiIcons.IconKind.TableExcel);
        extractBtn.Margin = new Padding(0, 0, 8, 0);

        var sheetCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, Margin = new Padding(0, 3, 0, 0), Visible = false };

        topBar.Controls.AddRange(new Control[] { rangeLabel, rangeBox, modeLabel, modeCombo, extractBtn, sheetCombo });

        // Bảng xem trước DataGridView
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
            BackgroundColor = UiTheme.Surface,
            BorderStyle = BorderStyle.FixedSingle,
            RowHeadersWidth = 44,
        };

        // Thanh trạng thái & nút xuất
        var bottomBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 8, 0, 0),
        };
        var closeBtn = UiTheme.CreateSecondaryButton("Đóng", 90, 32);
        var exportBtn = UiTheme.CreatePrimaryButton("Xuất ra Excel (.xlsx)...", 180, 32, UiIcons.IconKind.Save);
        exportBtn.Enabled = false;
        var infoLabel = new Label
        {
            Text = "Chọn trang có bảng biểu rồi bấm 'Quét & Xem trước bảng'.",
            AutoSize = true,
            Margin = new Padding(0, 8, 16, 0),
            ForeColor = UiTheme.TextMuted,
        };
        bottomBar.Controls.Add(closeBtn);
        bottomBar.Controls.Add(exportBtn);
        bottomBar.Controls.Add(infoLabel);

        root.Controls.Add(topBar, 0, 0);
        root.Controls.Add(grid, 0, 1);
        root.Controls.Add(bottomBar, 0, 2);
        dlg.Controls.Add(root);

        void DisplaySheetInGrid(int index)
        {
            grid.Columns.Clear();
            grid.Rows.Clear();
            if (index < 0 || index >= extractedSheets.Count) return;

            var sheet = extractedSheets[index];
            int maxCols = sheet.Rows.Count == 0 ? 0 : sheet.Rows.Max(r => r.Count);
            if (maxCols == 0) return;

            for (int c = 0; c < maxCols; c++)
            {
                string header = (sheet.Rows.Count > 0 && c < sheet.Rows[0].Count && !string.IsNullOrWhiteSpace(sheet.Rows[0][c]))
                    ? sheet.Rows[0][c]
                    : $"Cột {c + 1}";
                grid.Columns.Add($"col_{c}", header);
            }

            int startRow = sheet.Rows.Count > 1 ? 1 : 0;
            for (int r = startRow; r < sheet.Rows.Count; r++)
            {
                var rowVals = new object[maxCols];
                for (int c = 0; c < maxCols; c++)
                {
                    rowVals[c] = c < sheet.Rows[r].Count ? sheet.Rows[r][c] : "";
                }
                grid.Rows.Add(rowVals);
            }
        }

        sheetCombo.SelectedIndexChanged += (_, _) => DisplaySheetInGrid(sheetCombo.SelectedIndex);
        closeBtn.Click += (_, _) => dlg.Close();

        extractBtn.Click += async (_, _) =>
        {
            var pages = ParsePageRangeInput(rangeBox.Text, _pageCount);
            if (pages.Count == 0)
            {
                MessageBox.Show(dlg, $"Khoảng trang không hợp lệ. Hãy nhập từ 1 đến {_pageCount}.", "Trích xuất bảng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int mode = modeCombo.SelectedIndex;
            extractBtn.Enabled = false;
            exportBtn.Enabled = false;
            infoLabel.Text = $"Đang phân tích bảng trên {pages.Count} trang...";
            dlg.Cursor = Cursors.WaitCursor;

            try
            {
                var pdfDoc = _document;
                var results = await Task.Run(() => ExtractTablesFromPages(pdfDoc, pages, mode, tessdataPath, langCode));

                extractedSheets.Clear();
                extractedSheets.AddRange(results);
                sheetCombo.Items.Clear();

                if (extractedSheets.Count == 0)
                {
                    grid.Columns.Clear();
                    grid.Rows.Clear();
                    sheetCombo.Visible = false;
                    infoLabel.Text = "Không tìm thấy bảng dữ liệu rõ ràng trên các trang đã chọn.";
                }
                else
                {
                    foreach (var s in extractedSheets)
                        sheetCombo.Items.Add($"{s.Name} ({s.Rows.Count} dòng)");
                    sheetCombo.Visible = extractedSheets.Count > 1;
                    sheetCombo.SelectedIndex = 0;
                    DisplaySheetInGrid(0);
                    exportBtn.Enabled = true;
                    infoLabel.Text = $"Đã trích xuất {extractedSheets.Count} bảng. Bạn có thể chỉnh sửa trực tiếp trên lưới trước khi xuất.";
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("TableToExcel", "Trích xuất bảng thất bại", ex);
                infoLabel.Text = "Lỗi trích xuất bảng.";
                MessageBox.Show(dlg, $"Trích xuất bảng thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                extractBtn.Enabled = true;
                dlg.Cursor = Cursors.Default;
            }
        };

        exportBtn.Click += (_, _) =>
        {
            if (extractedSheets.Count == 0) return;
            // Đồng bộ lại các chỉnh sửa người dùng vừa sửa trong DataGridView (nếu có)
            int activeIdx = sheetCombo.Visible ? sheetCombo.SelectedIndex : 0;
            if (activeIdx >= 0 && activeIdx < extractedSheets.Count && grid.Columns.Count > 0)
            {
                var editedRows = new List<List<string>>();
                var headerRow = new List<string>();
                for (int c = 0; c < grid.Columns.Count; c++) headerRow.Add(grid.Columns[c].HeaderText);
                editedRows.Add(headerRow);
                foreach (DataGridViewRow r in grid.Rows)
                {
                    var rowList = new List<string>();
                    for (int c = 0; c < grid.Columns.Count; c++)
                        rowList.Add(r.Cells[c].Value?.ToString() ?? "");
                    editedRows.Add(rowList);
                }
                extractedSheets[activeIdx] = extractedSheets[activeIdx] with { Rows = editedRows };
            }

            using var saveDlg = new SaveFileDialog
            {
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                Title = "Lưu bảng biểu sang Excel",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_bang.xlsx",
            };
            if (saveDlg.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                XlsxWriter.Save(saveDlg.FileName, extractedSheets);
                AppLogger.Info("TableToExcel", $"Đã xuất {extractedSheets.Count} bảng -> '{saveDlg.FileName}'");
                var openNow = MessageBox.Show(dlg, $"Đã xuất Excel thành công:\n{saveDlg.FileName}\n\nMở tệp Excel ngay?", "Hoàn tất", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (openNow == DialogResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(saveDlg.FileName) { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(dlg, $"Lưu tệp Excel thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    private static List<XlsxWriter.SheetData> ExtractTablesFromPages(
        PdfDocument pdfDoc,
        List<int> oneBasedPages,
        int mode,
        string tessdataPath,
        string langCode)
    {
        var sheets = new List<XlsxWriter.SheetData>();
        using var engine = new TesseractEngine(tessdataPath, langCode, EngineMode.Default);

        foreach (int pageNo in oneBasedPages)
        {
            int idx = pageNo - 1;
            var sizePts = pdfDoc.PageSizes[idx];
            const float dpi = 220f;
            int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72f * dpi), 300, 3200);
            int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72f * dpi), 300, 4200);

            using var bmp = (Bitmap)pdfDoc.Render(idx, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
            var tempPng = Path.Combine(Path.GetTempPath(), $"pdflitetool_tbl_{Guid.NewGuid():N}.png");
            try
            {
                bmp.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);
                var words = ExtractOcrWordBoxes(engine, tempPng);
                if (words.Count == 0) continue;

                List<List<List<string>>> pageTables = new();
                if (mode == 0 || mode == 1)
                {
                    using var gray = Cv.Cv2.ImRead(tempPng, Cv.ImreadModes.Grayscale);
                    if (!gray.Empty())
                    {
                        pageTables = ExtractTablesByGridLines(gray, words);
                    }
                }

                if (pageTables.Count == 0 && (mode == 0 || mode == 2))
                {
                    var borderless = ExtractTableByWordColumns(words);
                    if (borderless.Count >= 2) pageTables.Add(borderless);
                }

                for (int t = 0; t < pageTables.Count; t++)
                {
                    string sheetName = pageTables.Count == 1 ? $"Trang_{pageNo}" : $"Trang_{pageNo}_Bang{t + 1}";
                    sheets.Add(new XlsxWriter.SheetData(sheetName, pageTables[t], FirstRowIsHeader: true));
                }
            }
            finally
            {
                if (File.Exists(tempPng)) { try { File.Delete(tempPng); } catch { } }
            }
        }

        return sheets;
    }

    private static List<WordBox> ExtractOcrWordBoxes(TesseractEngine engine, string imagePath)
    {
        var words = new List<WordBox>();
        using var pix = Pix.LoadFromFile(imagePath);
        using var page = engine.Process(pix);
        using var iter = page.GetIterator();
        iter.Begin();
        do
        {
            if (iter.TryGetBoundingBox(PageIteratorLevel.Word, out var rect))
            {
                var text = iter.GetText(PageIteratorLevel.Word)?.Trim();
                if (!string.IsNullOrEmpty(text))
                    words.Add(new WordBox(text, rect.X1, rect.Y1, rect.X2, rect.Y2));
            }
        } while (iter.Next(PageIteratorLevel.Word));
        return words;
    }

    private static List<List<List<string>>> ExtractTablesByGridLines(CvMat gray, List<WordBox> words)
    {
        var tables = new List<List<List<string>>>();

        using var bin = new CvMat();
        Cv.Cv2.AdaptiveThreshold(gray, bin, 255, Cv.AdaptiveThresholdTypes.MeanC, Cv.ThresholdTypes.BinaryInv, 15, 8);

        int hKernelLen = Math.Max(20, gray.Width / 28);
        int vKernelLen = Math.Max(20, gray.Height / 32);

        using var hKernel = Cv.Cv2.GetStructuringElement(Cv.MorphShapes.Rect, new Cv.Size(hKernelLen, 1));
        using var vKernel = Cv.Cv2.GetStructuringElement(Cv.MorphShapes.Rect, new Cv.Size(1, vKernelLen));

        using var horiz = new CvMat();
        using var vert = new CvMat();
        Cv.Cv2.MorphologyEx(bin, horiz, Cv.MorphTypes.Open, hKernel);
        Cv.Cv2.MorphologyEx(bin, vert, Cv.MorphTypes.Open, vKernel);

        using var grid = new CvMat();
        Cv.Cv2.BitwiseOr(horiz, vert, grid);
        using var dilateK = Cv.Cv2.GetStructuringElement(Cv.MorphShapes.Rect, new Cv.Size(3, 3));
        Cv.Cv2.Dilate(grid, grid, dilateK);

        Cv.Cv2.FindContours(grid, out var contours, out _, Cv.RetrievalModes.External, Cv.ContourApproximationModes.ApproxSimple);
        double minArea = gray.Width * gray.Height * 0.015;

        var tableRects = contours
            .Select(Cv.Cv2.BoundingRect)
            .Where(r => r.Width * r.Height >= minArea && r.Width > 80 && r.Height > 50)
            .OrderBy(r => r.Y)
            .ThenBy(r => r.X)
            .ToList();

        foreach (var rect in tableRects)
        {
            using var roiH = new CvMat(horiz, rect);
            using var roiV = new CvMat(vert, rect);

            var rowBounds = DetectLinePositions(roiH, isHorizontal: true, rect.Y, rect.Height);
            var colBounds = DetectLinePositions(roiV, isHorizontal: false, rect.X, rect.Width);

            if (rowBounds.Count < 2 || colBounds.Count < 2) continue;

            var tableWords = words.Where(w =>
                w.CenterX >= rect.X && w.CenterX <= rect.Right &&
                w.CenterY >= rect.Y && w.CenterY <= rect.Bottom).ToList();

            var rows = new List<List<string>>();
            for (int r = 0; r < rowBounds.Count - 1; r++)
            {
                int y1 = rowBounds[r];
                int y2 = rowBounds[r + 1];
                if (y2 - y1 < 8) continue;

                var rowCells = new List<string>();
                for (int c = 0; c < colBounds.Count - 1; c++)
                {
                    int x1 = colBounds[c];
                    int x2 = colBounds[c + 1];
                    if (x2 - x1 < 8) continue;

                    var cellWords = tableWords
                        .Where(w => w.CenterX >= x1 && w.CenterX < x2 && w.CenterY >= y1 && w.CenterY < y2)
                        .OrderBy(w => w.Y1 / 12)
                        .ThenBy(w => w.X1)
                        .Select(w => w.Text);

                    rowCells.Add(string.Join(" ", cellWords).Trim());
                }

                if (rowCells.Any(s => !string.IsNullOrEmpty(s)))
                    rows.Add(rowCells);
            }

            if (rows.Count >= 2 && rows.Max(r => r.Count) >= 2)
                tables.Add(rows);
        }

        return tables;
    }

    private static List<int> DetectLinePositions(CvMat mask, bool isHorizontal, int offset, int totalSpan)
    {
        var positions = new List<int>();
        int length = isHorizontal ? mask.Rows : mask.Cols;
        int crossLen = isHorizontal ? mask.Cols : mask.Rows;
        int minPixels = Math.Max(12, (int)(crossLen * 0.25));

        using var reduced = new CvMat();
        var dim = isHorizontal ? Cv.ReduceDimension.Column : Cv.ReduceDimension.Row;
        Cv.Cv2.Reduce(mask, reduced, dim, Cv.ReduceTypes.Sum, (int)Cv.MatType.CV_32SC1);

        var active = new bool[length];
        for (int i = 0; i < length; i++)
        {
            int sum = isHorizontal ? reduced.At<int>(i, 0) : reduced.At<int>(0, i);
            if (sum / 255 >= minPixels) active[i] = true;
        }

        int idx = 0;
        while (idx < length)
        {
            if (!active[idx]) { idx++; continue; }
            int start = idx;
            while (idx < length && active[idx]) idx++;
            int mid = (start + idx - 1) / 2;
            positions.Add(offset + mid);
        }

        if (positions.Count == 0 || positions[0] - offset > 12)
            positions.Insert(0, offset);
        if (offset + totalSpan - positions[^1] > 12)
            positions.Add(offset + totalSpan);

        return positions;
    }

    private static List<List<string>> ExtractTableByWordColumns(List<WordBox> words)
    {
        if (words.Count == 0) return new();

        int avgHeight = Math.Max(10, (int)words.Average(w => w.Y2 - w.Y1));
        int yTol = Math.Max(6, (int)(avgHeight * 0.65));

        // Gom chữ thành từng dòng theo tọa độ Y
        var sortedByY = words.OrderBy(w => w.CenterY).ToList();
        var lineGroups = new List<List<WordBox>>();
        foreach (var w in sortedByY)
        {
            var last = lineGroups.LastOrDefault();
            if (last != null && Math.Abs(w.CenterY - last.Average(x => x.CenterY)) <= yTol)
                last.Add(w);
            else
                lineGroups.Add(new List<WordBox> { w });
        }

        // Chỉ giữ các dòng có cấu trúc giống bảng (từ 2 cụm chữ trở lên)
        if (lineGroups.Count < 2) return new();

        int maxX = words.Max(w => w.X2) + 10;
        var xCoverage = new int[maxX + 1];
        foreach (var w in words)
        {
            int x1 = Math.Clamp(w.X1, 0, maxX);
            int x2 = Math.Clamp(w.X2, 0, maxX);
            for (int x = x1; x <= x2; x++) xCoverage[x]++;
        }

        // Tìm các khe trống dọc (vertical gutters) để chia cột
        int minGutterWidth = Math.Max(10, avgHeight);
        var colBounds = new List<(int Start, int End)>();
        int xCursor = 0;
        while (xCursor <= maxX)
        {
            while (xCursor <= maxX && xCoverage[xCursor] == 0) xCursor++;
            if (xCursor > maxX) break;

            int colStart = xCursor;
            int gap = 0;
            int colEnd = xCursor;
            while (xCursor <= maxX)
            {
                if (xCoverage[xCursor] > 0)
                {
                    colEnd = xCursor;
                    gap = 0;
                }
                else
                {
                    gap++;
                    if (gap >= minGutterWidth) break;
                }
                xCursor++;
            }
            colBounds.Add((colStart - 4, colEnd + 4));
        }

        if (colBounds.Count < 2) return new();

        var rows = new List<List<string>>();
        foreach (var line in lineGroups)
        {
            var row = new List<string>(new string[colBounds.Count]);
            for (int c = 0; c < colBounds.Count; c++) row[c] = "";

            foreach (var w in line.OrderBy(x => x.X1))
            {
                int bestCol = 0;
                int bestDist = int.MaxValue;
                for (int c = 0; c < colBounds.Count; c++)
                {
                    if (w.CenterX >= colBounds[c].Start && w.CenterX <= colBounds[c].End)
                    {
                        bestCol = c;
                        bestDist = 0;
                        break;
                    }
                    int dist = Math.Min(Math.Abs(w.CenterX - colBounds[c].Start), Math.Abs(w.CenterX - colBounds[c].End));
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestCol = c;
                    }
                }
                row[bestCol] = string.IsNullOrEmpty(row[bestCol]) ? w.Text : $"{row[bestCol]} {w.Text}";
            }

            if (row.Any(s => !string.IsNullOrWhiteSpace(s)))
                rows.Add(row);
        }

        return rows;
    }

    private static List<int> ParsePageRangeInput(string input, int maxPage)
    {
        var result = new SortedSet<int>();
        if (string.IsNullOrWhiteSpace(input)) return new List<int>();

        foreach (var part in input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dash = part.Split('-', StringSplitOptions.TrimEntries);
            if (dash.Length == 1 && int.TryParse(dash[0], out int single))
            {
                if (single >= 1 && single <= maxPage) result.Add(single);
            }
            else if (dash.Length == 2 && int.TryParse(dash[0], out int a) && int.TryParse(dash[1], out int b))
            {
                int lo = Math.Clamp(Math.Min(a, b), 1, maxPage);
                int hi = Math.Clamp(Math.Max(a, b), 1, maxPage);
                for (int p = lo; p <= hi; p++) result.Add(p);
            }
        }
        return result.ToList();
    }

    // ---------------------------------------------------------------
    // Nhóm 4.5: Tách mã QR / Mã vạch trên trang PDF (QR & Barcode Reader)
    // ---------------------------------------------------------------
    private void ScanQrAndBarcodesInPdf()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi quét mã QR / Mã vạch.", "Quét QR & Mã vạch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var hits = new List<BarcodeHit>();

        using var dlg = new Form
        {
            Text = "Quét mã QR & Mã vạch trên PDF",
            Width = 820,
            Height = 520,
            MinimumSize = new Size(680, 420),
            StartPosition = FormStartPosition.CenterParent,
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12),
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var topBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, Margin = new Padding(0, 3, 10, 0) };
        scopeCombo.Items.AddRange(new object[]
        {
            $"Chỉ trang hiện tại (Trang {_selectedPage + 1})",
            $"Tất cả {_pageCount} trang",
        });
        scopeCombo.SelectedIndex = 0;

        var scanBtn = UiTheme.CreatePrimaryButton("Quét mã QR / Barcode", 175, 30, UiIcons.IconKind.QrCode);
        var statusLbl = new Label { Text = "Hỗ trợ QR, Code128, EAN-13, PDF417, DataMatrix...", AutoSize = true, Margin = new Padding(12, 8, 0, 0), ForeColor = UiTheme.TextMuted };
        topBar.Controls.AddRange(new Control[] { scopeCombo, scanBtn, statusLbl });

        var listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
        };
        listView.Columns.Add("Trang", 65);
        listView.Columns.Add("Loại mã", 130);
        listView.Columns.Add("Nội dung giải mã", 570);

        var bottomBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 8, 0, 0),
        };
        var closeBtn = UiTheme.CreateSecondaryButton("Đóng", 85, 30);
        var exportCsvBtn = UiTheme.CreateSecondaryButton("Xuất CSV...", 110, 30);
        var copyBtn = UiTheme.CreateSecondaryButton("Sao chép nội dung", 145, 30, UiIcons.IconKind.CopyText);
        var openUrlBtn = UiTheme.CreatePrimaryButton("Mở liên kết", 125, 30);
        exportCsvBtn.Enabled = false;
        copyBtn.Enabled = false;
        openUrlBtn.Enabled = false;

        bottomBar.Controls.AddRange(new Control[] { closeBtn, exportCsvBtn, copyBtn, openUrlBtn });

        root.Controls.Add(topBar, 0, 0);
        root.Controls.Add(listView, 0, 1);
        root.Controls.Add(bottomBar, 0, 2);
        dlg.Controls.Add(root);

        void UpdateSelectionButtons()
        {
            bool hasSel = listView.SelectedItems.Count > 0;
            copyBtn.Enabled = hasSel;
            if (hasSel)
            {
                string content = listView.SelectedItems[0].SubItems[2].Text;
                openUrlBtn.Enabled = Uri.TryCreate(content, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
            }
            else
            {
                openUrlBtn.Enabled = false;
            }
        }

        listView.SelectedIndexChanged += (_, _) => UpdateSelectionButtons();
        closeBtn.Click += (_, _) => dlg.Close();

        copyBtn.Click += (_, _) =>
        {
            if (listView.SelectedItems.Count == 0) return;
            Clipboard.SetText(listView.SelectedItems[0].SubItems[2].Text);
            statusLbl.Text = "Đã sao chép nội dung mã vào Clipboard.";
        };

        openUrlBtn.Click += (_, _) =>
        {
            if (listView.SelectedItems.Count == 0) return;
            string url = listView.SelectedItems[0].SubItems[2].Text;
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
        };

        listView.DoubleClick += (_, _) =>
        {
            if (openUrlBtn.Enabled) openUrlBtn.PerformClick();
            else if (copyBtn.Enabled) copyBtn.PerformClick();
        };

        exportCsvBtn.Click += (_, _) =>
        {
            if (hits.Count == 0) return;
            using var saveDlg = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_qr_barcode.csv",
            };
            if (saveDlg.ShowDialog(dlg) != DialogResult.OK) return;

            var sb = new StringBuilder();
            sb.AppendLine("Trang,LoaiMa,NoiDung");
            foreach (var h in hits)
            {
                string esc = "\"" + h.Content.Replace("\"", "\"\"") + "\"";
                sb.AppendLine($"{h.PageNumber},{h.Format},{esc}");
            }
            File.WriteAllText(saveDlg.FileName, sb.ToString(), new UTF8Encoding(true));
            statusLbl.Text = $"Đã xuất {hits.Count} mã ra CSV.";
        };

        async Task RunScanAsync()
        {
            bool allPages = scopeCombo.SelectedIndex == 1;
            var pages = allPages
                ? Enumerable.Range(1, _pageCount).ToList()
                : new List<int> { _selectedPage + 1 };

            scanBtn.Enabled = false;
            exportCsvBtn.Enabled = false;
            dlg.Cursor = Cursors.WaitCursor;
            statusLbl.Text = $"Đang quét {pages.Count} trang...";

            try
            {
                var pdfDoc = _document;
                var found = await Task.Run(() => DetectBarcodesOnPages(pdfDoc, pages));
                hits.Clear();
                hits.AddRange(found);
                listView.Items.Clear();

                foreach (var h in hits)
                {
                    var item = new ListViewItem(h.PageNumber.ToString());
                    item.SubItems.Add(h.Format);
                    item.SubItems.Add(h.Content);
                    listView.Items.Add(item);
                }

                exportCsvBtn.Enabled = hits.Count > 0;
                statusLbl.Text = hits.Count > 0
                    ? $"Tìm thấy {hits.Count} mã QR / Mã vạch."
                    : "Không tìm thấy mã QR hay mã vạch nào trên trang đã chọn.";
                UpdateSelectionButtons();
            }
            catch (Exception ex)
            {
                AppLogger.Error("QrBarcode", "Quét mã QR/Barcode thất bại", ex);
                statusLbl.Text = $"Lỗi: {ex.Message}";
            }
            finally
            {
                scanBtn.Enabled = true;
                dlg.Cursor = Cursors.Default;
            }
        }

        scanBtn.Click += async (_, _) => await RunScanAsync();

        UiTheme.StyleDialog(dlg);
        dlg.Shown += async (_, _) => await RunScanAsync();
        dlg.ShowDialog(this);
    }

    private static List<BarcodeHit> DetectBarcodesOnPages(PdfDocument pdfDoc, List<int> oneBasedPages)
    {
        var results = new List<BarcodeHit>();
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats = new List<BarcodeFormat>
                {
                    BarcodeFormat.QR_CODE,
                    BarcodeFormat.CODE_128,
                    BarcodeFormat.CODE_39,
                    BarcodeFormat.EAN_13,
                    BarcodeFormat.EAN_8,
                    BarcodeFormat.UPC_A,
                    BarcodeFormat.ITF,
                    BarcodeFormat.PDF_417,
                    BarcodeFormat.DATA_MATRIX,
                    BarcodeFormat.AZTEC,
                },
            },
        };

        using var cvQr = new Cv.QRCodeDetector();

        foreach (int pageNo in oneBasedPages)
        {
            int idx = pageNo - 1;
            var sizePts = pdfDoc.PageSizes[idx];
            const float dpi = 240f;
            int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72f * dpi), 300, 3400);
            int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72f * dpi), 300, 4400);

            var pageSeen = new HashSet<string>(StringComparer.Ordinal);
            using var bmp = (Bitmap)pdfDoc.Render(idx, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);

            // 1. ZXing đa định dạng (QR + 1D/2D barcodes)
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
                        if (!string.IsNullOrWhiteSpace(m.Text) && pageSeen.Add(m.Text))
                            results.Add(new BarcodeHit(pageNo, m.BarcodeFormat.ToString(), m.Text));
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(bmpData);
            }

            // 2. OpenCV QRCodeDetector (bổ sung cho QR nhỏ hoặc hơi nghiêng)
            using var ms = new MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            using var gray = Cv.Cv2.ImDecode(ms.ToArray(), Cv.ImreadModes.Grayscale);
            if (!gray.Empty())
            {
                string? qrText = cvQr.DetectAndDecode(gray, out _);
                if (!string.IsNullOrWhiteSpace(qrText) && pageSeen.Add(qrText))
                    results.Add(new BarcodeHit(pageNo, "QR_CODE", qrText));
            }
        }

        return results;
    }
}
