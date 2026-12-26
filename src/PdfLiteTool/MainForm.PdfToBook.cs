using System.IO.Compression;
using System.Text;
using SysImageFormat = System.Drawing.Imaging.ImageFormat;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // PDF → CBZ / EPUB: chiều ngược lại của MOBI/CBZ/CBR/EPUB → PDF.
    // Mỗi trang PDF được render thành ảnh (tái dùng RenderPageBitmap),
    // rồi đóng gói thành CBZ (zip ảnh) hoặc EPUB "fixed-layout" (mỗi
    // trang là 1 ảnh full-bleed trong 1 file XHTML).
    // ---------------------------------------------------------------

    private void ExportPdfToCbz()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi xuất ra CBZ.", "PDF → CBZ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!PromptPageRangeAndDpi("PDF → CBZ", out var pages, out float dpi)) return;

        string baseName = Path.GetFileNameWithoutExtension(_filePath);
        using var saveDlg = new SaveFileDialog
        {
            Filter = "Truyện tranh CBZ (*.cbz)|*.cbz",
            FileName = $"{baseName}.cbz",
            Title = "Lưu tệp CBZ",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        BeginProgress($"PDF → CBZ ({pages.Count} trang)...", pages.Count);
        AppLogger.Info("PdfToCbz", $"Bắt đầu xuất {pages.Count} trang từ '{_filePath}' -> '{saveDlg.FileName}' (dpi={dpi})");
        try
        {
            if (File.Exists(saveDlg.FileName)) File.Delete(saveDlg.FileName);
            int digits = Math.Max(3, pages.Count.ToString().Length);
            using (var zip = ZipFile.Open(saveDlg.FileName, ZipArchiveMode.Create))
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    int pageNum = pages[idx];
                    ReportProgress(idx + 1, pages.Count, $"Đang nén trang {pageNum}");
                    using var bmp = RenderPageBitmap(pageNum - 1, dpi, grayscale: false);
                    using var ms = new MemoryStream();
                    bmp.Save(ms, SysImageFormat.Jpeg);
                    var entry = zip.CreateEntry($"{(idx + 1).ToString().PadLeft(digits, '0')}.jpg", CompressionLevel.Optimal);
                    using var entryStream = entry.Open();
                    ms.Position = 0;
                    ms.CopyTo(entryStream);
                }
            }

            AppLogger.Info("PdfToCbz", $"Đã tạo CBZ: '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã xuất {pages.Count} trang vào \"{Path.GetFileName(saveDlg.FileName)}\".", "PDF → CBZ", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("PdfToCbz", "Xuất CBZ thất bại", ex);
            MessageBox.Show(this, $"Xuất CBZ thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    private void ExportPdfToEpub()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi xuất ra EPUB.", "PDF → EPUB", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!PromptPageRangeAndDpi("PDF → EPUB", out var pages, out float dpi)) return;

        string baseName = Path.GetFileNameWithoutExtension(_filePath);
        using var saveDlg = new SaveFileDialog
        {
            Filter = "Sách EPUB (*.epub)|*.epub",
            FileName = $"{baseName}.epub",
            Title = "Lưu tệp EPUB",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        BeginProgress($"PDF → EPUB ({pages.Count} trang)...", pages.Count);
        AppLogger.Info("PdfToEpub", $"Bắt đầu xuất {pages.Count} trang từ '{_filePath}' -> '{saveDlg.FileName}' (dpi={dpi})");
        try
        {
            if (File.Exists(saveDlg.FileName)) File.Delete(saveDlg.FileName);
            int digits = Math.Max(3, pages.Count.ToString().Length);
            string title = baseName;

            using var zip = ZipFile.Open(saveDlg.FileName, ZipArchiveMode.Create);

            // mimetype phải là entry đầu tiên và KHÔNG nén, theo đúng chuẩn EPUB OCF.
            var mimeEntry = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
            using (var w = new StreamWriter(mimeEntry.Open(), new UTF8Encoding(false))) w.Write("application/epub+zip");

            WriteEpubZipTextEntry(zip, "META-INF/container.xml", $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
                  <rootfiles>
                    <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/>
                  </rootfiles>
                </container>
                """);

            var manifestItems = new StringBuilder();
            var spineItems = new StringBuilder();
            for (int idx = 0; idx < pages.Count; idx++)
            {
                int pageNum = pages[idx];
                ReportProgress(idx + 1, pages.Count, $"Đang dựng trang {pageNum}");
                string num = (idx + 1).ToString().PadLeft(digits, '0');

                using var bmp = RenderPageBitmap(pageNum - 1, dpi, grayscale: false);
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, SysImageFormat.Jpeg);
                    var imgEntry = zip.CreateEntry($"OEBPS/images/p{num}.jpg", CompressionLevel.Optimal);
                    using var entryStream = imgEntry.Open();
                    ms.Position = 0;
                    ms.CopyTo(entryStream);
                }

                WriteEpubZipTextEntry(zip, $"OEBPS/p{num}.xhtml", $"""
                    <?xml version="1.0" encoding="UTF-8"?>
                    <html xmlns="http://www.w3.org/1999/xhtml">
                    <head><title>Trang {pageNum}</title></head>
                    <body style="margin:0;padding:0;"><img src="images/p{num}.jpg" alt="Trang {pageNum}" style="width:100%;height:auto;display:block;"/></body>
                    </html>
                    """);

                manifestItems.Append($"""<item id="page{num}" href="p{num}.xhtml" media-type="application/xhtml+xml"/>{Environment.NewLine}""");
                manifestItems.Append($"""    <item id="img{num}" href="images/p{num}.jpg" media-type="image/jpeg"/>{Environment.NewLine}    """);
                spineItems.Append($"""<itemref idref="page{num}"/>{Environment.NewLine}    """);
            }

            WriteEpubZipTextEntry(zip, "OEBPS/content.opf", $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <package xmlns="http://www.idpf.org/2007/opf" version="2.0" unique-identifier="BookId">
                  <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                    <dc:title>{System.Security.SecurityElement.Escape(title)}</dc:title>
                    <dc:language>vi</dc:language>
                    <dc:identifier id="BookId">urn:uuid:{Guid.NewGuid()}</dc:identifier>
                  </metadata>
                  <manifest>
                    {manifestItems}
                  </manifest>
                  <spine>
                    {spineItems}
                  </spine>
                </package>
                """);

            AppLogger.Info("PdfToEpub", $"Đã tạo EPUB: '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã xuất {pages.Count} trang vào \"{Path.GetFileName(saveDlg.FileName)}\".", "PDF → EPUB", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("PdfToEpub", "Xuất EPUB thất bại", ex);
            MessageBox.Show(this, $"Xuất EPUB thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    private static void WriteEpubZipTextEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(content);
    }

    /// <summary>
    /// Hộp thoại nhỏ gọn chọn phạm vi trang + DPI, dùng chung cho PDF → CBZ / EPUB
    /// (không cần dialog đầy đủ như PDF → Ảnh vì CBZ/EPUB luôn là ảnh JPEG, không
    /// có tuỳ chọn thang xám hay ghép ảnh dài).
    /// </summary>
    private bool PromptPageRangeAndDpi(string title, out List<int> pages, out float dpi)
    {
        pages = new List<int>();
        dpi = 200f;

        using var dlg = new Form
        {
            Text = title,
            Width = 410,
            Height = 240,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, Margin = new Padding(0, 4, 0, 6) };
        scopeCombo.Items.Add($"Tất cả {_pageCount} trang");
        scopeCombo.Items.Add("Tuỳ chọn dải trang (ví dụ: 1-3, 5)");
        scopeCombo.SelectedIndex = 0;

        var rangeBox = new TextBox
        {
            Width = 360,
            PlaceholderText = $"Nhập trang từ 1 đến {_pageCount} (vd: 1-3, 5)",
            Enabled = false,
            Margin = new Padding(0, 0, 0, 10),
        };
        scopeCombo.SelectedIndexChanged += (_, _) => rangeBox.Enabled = scopeCombo.SelectedIndex == 1;

        var dpiCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(0, 4, 0, 10) };
        dpiCombo.Items.AddRange(new object[] { "150 DPI (nhẹ)", "200 DPI (khuyên dùng)", "300 DPI (nét)" });
        dpiCombo.SelectedIndex = 1;

        layout.Controls.Add(new Label { Text = "Phạm vi trang:", AutoSize = true });
        layout.Controls.Add(scopeCombo);
        layout.Controls.Add(rangeBox);
        layout.Controls.Add(new Label { Text = "Độ phân giải ảnh:", AutoSize = true });
        layout.Controls.Add(dpiCombo);

        var btns = new FlowLayoutPanel { Width = 360, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84 };
        var okBtn = new Button { Text = "Tiếp tục...", DialogResult = DialogResult.OK, Width = 110 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return false;

        if (scopeCombo.SelectedIndex == 0)
        {
            pages = Enumerable.Range(1, _pageCount).ToList();
        }
        else
        {
            try
            {
                pages = ParsePageRanges(rangeBox.Text, _pageCount);
            }
            catch (FormatException ex)
            {
                MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (pages.Count == 0)
            {
                MessageBox.Show(this, "Dải trang không hợp lệ.", title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        dpi = dpiCombo.SelectedIndex switch { 0 => 150f, 2 => 300f, _ => 200f };
        return true;
    }
}
