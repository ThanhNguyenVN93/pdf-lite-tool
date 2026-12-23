using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;
using PdfiumViewer;
using Tesseract;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 6.4.12 Trích xuất dữ liệu theo mẫu cố định (Template Field Extraction)
    // ---------------------------------------------------------------
    internal sealed class TemplateFieldDef
    {
        public string Name { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
    }

    internal sealed class FieldExtractionTemplate
    {
        public int SamplePageIndex { get; set; }
        public List<TemplateFieldDef> Fields { get; set; } = new();
    }

    /// <summary>
    /// Quy đổi toạ độ tương đối (0..1) của 1 vùng trích xuất sang Rectangle theo pixel thực
    /// của ảnh đã dựng (bmpWidth x bmpHeight), kẹp trong biên ảnh để không ném ngoại lệ.
    /// </summary>
    internal static Rectangle ComputeCropRect(TemplateFieldDef field, int bmpWidth, int bmpHeight)
    {
        int x = Math.Clamp((int)Math.Round(field.X * bmpWidth), 0, Math.Max(0, bmpWidth - 1));
        int y = Math.Clamp((int)Math.Round(field.Y * bmpHeight), 0, Math.Max(0, bmpHeight - 1));
        int w = Math.Clamp((int)Math.Round(field.W * bmpWidth), 1, Math.Max(1, bmpWidth - x));
        int h = Math.Clamp((int)Math.Round(field.H * bmpHeight), 1, Math.Max(1, bmpHeight - y));
        return new Rectangle(x, y, w, h);
    }

    private void OpenTemplateFieldDesignerDialog()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF mẫu trước khi vẽ Template trích xuất.", "Thiết kế Template", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        int sampleDisplayPage = _selectedPage;
        int sampleIdx = Math.Clamp(sampleDisplayPage - 1, 0, _pageCount - 1);

        Bitmap pageBmp;
        try
        {
            var sizePts = _document.PageSizes[sampleIdx];
            const float dpi = 150f;
            int wPx = Math.Max(200, (int)Math.Round(sizePts.Width / 72f * dpi));
            int hPx = Math.Max(200, (int)Math.Round(sizePts.Height / 72f * dpi));
            pageBmp = (Bitmap)_document.Render(sampleIdx, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không dựng được ảnh trang mẫu:\n{ex.Message}", "Thiết kế Template", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using (pageBmp)
        using (var dlg = new Form
        {
            Text = $"Thiết kế Template trích xuất (Trang mẫu {sampleDisplayPage})",
            Width = 960,
            Height = 740,
            MinimumSize = new Size(700, 500),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        })
        {
            int dispW = Math.Min(680, pageBmp.Width);
            double dispScale = dispW / (double)pageBmp.Width;
            int dispH = Math.Max(1, (int)Math.Round(pageBmp.Height * dispScale));
            var dispBmp = new Bitmap(pageBmp, new Size(dispW, dispH));

            var fields = new List<TemplateFieldDef>();

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(12) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var sidePanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            sidePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            sidePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            sidePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            sidePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            sidePanel.Controls.Add(new Label
            {
                Text = "Kéo chuột khoanh từng vùng trên ảnh bên phải, đặt tên cho vùng đó (vd: Số hoá đơn, Ngày, Tổng tiền). Lặp lại cho mọi trường cần trích xuất.",
                AutoSize = true,
                MaximumSize = new Size(210, 0),
                Margin = new Padding(0, 0, 0, 8),
            }, 0, 0);

            var fieldList = new ListBox { Dock = DockStyle.Fill };
            sidePanel.Controls.Add(fieldList, 0, 1);

            var removeBtn = UiTheme.CreateSecondaryButton("Xoá vùng đã chọn", 210, 30);
            removeBtn.Margin = new Padding(0, 8, 0, 6);
            sidePanel.Controls.Add(removeBtn, 0, 2);

            var saveBtn = UiTheme.CreatePrimaryButton("Lưu Template (.json)...", 210, 32);
            sidePanel.Controls.Add(saveBtn, 0, 3);

            var picPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = UiTheme.CanvasBg };
            var picBox = new PictureBox { Image = dispBmp, Size = new Size(dispW, dispH), Location = new Point(0, 0), BorderStyle = BorderStyle.FixedSingle };
            picPanel.Controls.Add(picBox);

            root.Controls.Add(sidePanel, 0, 0);
            root.Controls.Add(picPanel, 1, 0);
            dlg.Controls.Add(root);

            void RefreshFieldList()
            {
                fieldList.Items.Clear();
                foreach (var f in fields) fieldList.Items.Add(f.Name);
            }

            bool dragging = false;
            Point dragStart = Point.Empty;
            Rectangle dragRect = Rectangle.Empty;

            picBox.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                dragging = true;
                dragStart = e.Location;
                dragRect = Rectangle.Empty;
            };
            picBox.MouseMove += (_, e) =>
            {
                if (!dragging) return;
                int x = Math.Min(dragStart.X, e.X), y = Math.Min(dragStart.Y, e.Y);
                int w = Math.Abs(e.X - dragStart.X), h = Math.Abs(e.Y - dragStart.Y);
                dragRect = new Rectangle(x, y, w, h);
                picBox.Invalidate();
            };
            picBox.MouseUp += (_, e) =>
            {
                if (!dragging) return;
                dragging = false;
                var finishedRect = dragRect;
                dragRect = Rectangle.Empty;
                picBox.Invalidate();
                if (finishedRect.Width < 8 || finishedRect.Height < 8) return;

                string? name = PromptInput("Vùng trích xuất", "Đặt tên cho trường dữ liệu (vd: Số hoá đơn):", $"Truong{fields.Count + 1}");
                if (string.IsNullOrWhiteSpace(name)) return;

                fields.Add(new TemplateFieldDef
                {
                    Name = name.Trim(),
                    X = finishedRect.X / (double)dispW,
                    Y = finishedRect.Y / (double)dispH,
                    W = finishedRect.Width / (double)dispW,
                    H = finishedRect.Height / (double)dispH,
                });
                RefreshFieldList();
                picBox.Invalidate();
            };
            picBox.Paint += (_, e) =>
            {
                using var pen = new Pen(AccentColor, 2f);
                foreach (var f in fields)
                {
                    var r = new Rectangle(
                        (int)Math.Round(f.X * dispW), (int)Math.Round(f.Y * dispH),
                        (int)Math.Round(f.W * dispW), (int)Math.Round(f.H * dispH));
                    e.Graphics.DrawRectangle(pen, r);
                }
                if (dragRect.Width > 1 && dragRect.Height > 1)
                {
                    using var dashPen = new Pen(Color.OrangeRed, 2f) { DashStyle = DashStyle.Dash };
                    e.Graphics.DrawRectangle(dashPen, dragRect);
                }
            };

            removeBtn.Click += (_, _) =>
            {
                int idx = fieldList.SelectedIndex;
                if (idx < 0 || idx >= fields.Count) return;
                fields.RemoveAt(idx);
                RefreshFieldList();
                picBox.Invalidate();
            };

            saveBtn.Click += (_, _) =>
            {
                if (fields.Count == 0)
                {
                    MessageBox.Show(dlg, "Chưa khoanh vùng trích xuất nào.", "Lưu Template", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                using var sfd = new SaveFileDialog
                {
                    Filter = "Template trích xuất (*.json)|*.json",
                    Title = "Lưu Template trích xuất",
                    FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_template.json",
                };
                if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
                try
                {
                    var template = new FieldExtractionTemplate { SamplePageIndex = sampleIdx, Fields = fields };
                    string json = JsonSerializer.Serialize(template, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(sfd.FileName, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    AppLogger.Info("TemplateExtract", $"Đã lưu Template trích xuất ({fields.Count} vùng) -> '{sfd.FileName}'");
                    MessageBox.Show(dlg, $"Đã lưu Template tại:\n{Path.GetFileName(sfd.FileName)}", "Lưu Template", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    AppLogger.Error("TemplateExtract", "Lưu Template thất bại", ex);
                    MessageBox.Show(dlg, $"Lưu Template thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };

            UiTheme.StyleDialog(dlg);
            dlg.ShowDialog(this);
            dispBmp.Dispose();
        }
    }

    private void OpenApplyFieldTemplateDialog()
    {
        using var openTemplateDlg = new OpenFileDialog
        {
            Filter = "Template trích xuất (*.json)|*.json",
            Title = "Chọn tệp Template (.json) đã lưu",
        };
        if (openTemplateDlg.ShowDialog(this) != DialogResult.OK) return;

        FieldExtractionTemplate template;
        try
        {
            string json = File.ReadAllText(openTemplateDlg.FileName);
            template = JsonSerializer.Deserialize<FieldExtractionTemplate>(json) ?? new FieldExtractionTemplate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không đọc được tệp Template:\n{ex.Message}", "Áp dụng Template", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (template.Fields.Count == 0)
        {
            MessageBox.Show(this, "Template này không có vùng trích xuất nào.", "Áp dụng Template", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var folderDlg = new FolderBrowserDialog { Description = "Chọn thư mục chứa các tệp PDF cùng mẫu bố cục với Template" };
        if (folderDlg.ShowDialog(this) != DialogResult.OK) return;

        string[] files;
        try
        {
            files = Directory.GetFiles(folderDlg.SelectedPath, "*.pdf", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không đọc được danh sách tệp trong thư mục:\n{ex.Message}", "Áp dụng Template", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (files.Length == 0)
        {
            MessageBox.Show(this, "Thư mục đã chọn không có tệp PDF nào.", "Áp dụng Template", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        var langCode = GetSelectedOcrLangCode(tessdataPath);
        if (string.IsNullOrEmpty(langCode))
        {
            MessageBox.Show(this, "Thiếu dữ liệu ngôn ngữ OCR trong thư mục tessdata.", "Áp dụng Template", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var rows = new List<List<string>>
        {
            new List<string> { "Tệp" }.Concat(template.Fields.Select(f => f.Name)).ToList(),
        };

        BeginProgress("Đang áp dụng Template trích xuất...", files.Length);
        try
        {
            using var engine = new TesseractEngine(tessdataPath, langCode, EngineMode.Default);
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                ReportProgress(i + 1, files.Length, $"Đang trích xuất {Path.GetFileName(file)}");
                rows.Add(ExtractTemplateFieldsFromFile(file, template, engine));
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("TemplateExtract", "Khởi tạo OCR engine thất bại", ex);
            MessageBox.Show(this, $"Không khởi tạo được bộ máy OCR:\n{ex.Message}", "Áp dụng Template", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        finally
        {
            EndProgress();
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp Excel (*.xlsx)|*.xlsx",
            Title = "Lưu kết quả trích xuất",
            FileName = "KetQuaTrichXuatTemplate.xlsx",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            XlsxWriter.Save(saveDlg.FileName, new[] { new XlsxWriter.SheetData("TrichXuat", rows) });
            AppLogger.Info("TemplateExtract", $"Đã trích xuất {files.Length} tệp theo template -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã trích xuất xong {files.Length} tệp và lưu Excel tại:\n{Path.GetFileName(saveDlg.FileName)}", "Áp dụng Template", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("TemplateExtract", "Xuất Excel thất bại", ex);
            MessageBox.Show(this, $"Xuất Excel thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Trích xuất toàn bộ trường của 1 tệp PDF theo Template; mọi lỗi (file hỏng, thiếu trang,
    /// render/OCR lỗi) được bắt gọn thành 1 dòng báo lỗi thay vì làm sập cả hàng loạt.
    /// </summary>
    private static List<string> ExtractTemplateFieldsFromFile(string file, FieldExtractionTemplate template, TesseractEngine engine)
    {
        PdfDocument? doc = null;
        try
        {
            doc = PdfDocument.Load(file);
            int pageIdx = Math.Clamp(template.SamplePageIndex, 0, Math.Max(0, doc.PageCount - 1));
            var sizePts = doc.PageSizes[pageIdx];
            const float dpi = 200f;
            int wPx = Math.Max(100, (int)Math.Round(sizePts.Width / 72f * dpi));
            int hPx = Math.Max(100, (int)Math.Round(sizePts.Height / 72f * dpi));

            using var pageBmp = (Bitmap)doc.Render(pageIdx, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);

            var row = new List<string> { Path.GetFileName(file) };
            foreach (var field in template.Fields)
            {
                row.Add(OcrCroppedRegion(pageBmp, field, engine));
            }
            return row;
        }
        catch (Exception ex)
        {
            var errRow = new List<string> { Path.GetFileName(file), $"[Lỗi: {ex.Message}]" };
            while (errRow.Count < template.Fields.Count + 1) errRow.Add("");
            return errRow;
        }
        finally
        {
            doc?.Dispose();
        }
    }

    private static string OcrCroppedRegion(Bitmap pageBmp, TemplateFieldDef field, TesseractEngine engine)
    {
        var cropRect = ComputeCropRect(field, pageBmp.Width, pageBmp.Height);
        using var cropped = pageBmp.Clone(cropRect, PixelFormat.Format32bppArgb);
        var tempPng = Path.Combine(Path.GetTempPath(), $"pdflitetool_tplfield_{Guid.NewGuid():N}.png");
        try
        {
            cropped.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);
            using var pix = Pix.LoadFromFile(tempPng);
            using var ocrPage = engine.Process(pix);
            return (ocrPage.GetText() ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
        }
        catch (Exception ex)
        {
            return $"[Lỗi OCR: {ex.Message}]";
        }
        finally
        {
            if (File.Exists(tempPng)) { try { File.Delete(tempPng); } catch { } }
        }
    }
}
