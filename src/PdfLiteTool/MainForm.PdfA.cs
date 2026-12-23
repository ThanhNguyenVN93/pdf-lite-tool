using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 6.2.3 Chuyển chuẩn lưu trữ PDF/A (PDF/A-1b, PDF/A-2b) — "best effort"
    // ---------------------------------------------------------------
    internal sealed class PdfAReadinessReport
    {
        public bool HasEncryption { get; init; }
        public bool HasJavaScript { get; init; }
        public int TotalFonts { get; init; }
        public int UnembeddedFontCount { get; init; }
        public List<string> UnembeddedFontNames { get; init; } = new();
        public bool HasTransparencyGroups { get; init; }

        public bool IsFullyCompliant => !HasEncryption && !HasJavaScript && UnembeddedFontCount == 0;

        public List<string> BuildIssueMessages()
        {
            var issues = new List<string>();
            if (HasEncryption) issues.Add("Tệp đang được mã hoá / đặt mật khẩu — PDF/A không cho phép mã hoá, cần gỡ mật khẩu trước.");
            if (HasJavaScript) issues.Add("Phát hiện JavaScript / hành động tự động (/OpenAction, /AA) — không hợp lệ với PDF/A.");
            if (UnembeddedFontCount > 0)
            {
                string names = UnembeddedFontNames.Count > 0 ? $" ({string.Join(", ", UnembeddedFontNames.Take(5))}{(UnembeddedFontNames.Count > 5 ? "..." : "")})" : "";
                issues.Add($"{UnembeddedFontCount}/{TotalFonts} font chưa được nhúng đầy đủ{names} — PDF/A yêu cầu nhúng toàn bộ font, kể cả font hệ thống cơ bản.");
            }
            if (HasTransparencyGroups) issues.Add("Phát hiện nhóm trong suốt (Transparency Group) — PDF/A-1b không cho phép; PDF/A-2b trở lên vẫn chấp nhận được.");
            return issues;
        }
    }

    /// <summary>
    /// Quét nhanh một tệp PDF để báo cáo mức độ sẵn sàng chuyển sang chuẩn PDF/A: phát hiện mã hoá,
    /// JavaScript và font chưa nhúng — đây là những lỗi phổ biến nhất khiến PDF/A không hợp lệ.
    /// Đây là bộ kiểm tra tham khảo, không thay thế trình thẩm định PDF/A chính thức (veraPDF...).
    /// </summary>
    internal static PdfAReadinessReport CheckPdfAReadiness(SharpPdfDocument doc)
    {
        bool hasEncryption = doc.SecuritySettings.IsEncrypted;

        var namesDict = doc.Internals.Catalog.Elements.GetDictionary("/Names");
        bool hasJs = doc.Internals.Catalog.Elements.ContainsKey("/OpenAction") ||
                     doc.Internals.Catalog.Elements.ContainsKey("/AA") ||
                     (namesDict?.Elements.ContainsKey("/JavaScript") ?? false);
        if (!hasJs)
        {
            foreach (var page in doc.Pages)
            {
                if (page.Elements.ContainsKey("/AA")) { hasJs = true; break; }
            }
        }

        bool hasTransparency = false;
        int totalFonts = 0;
        int unembeddedCount = 0;
        var unembeddedNames = new List<string>();
        var seenFontRefs = new HashSet<PdfDictionary>();

        foreach (var page in doc.Pages)
        {
            if (page.Elements.GetDictionary("/Group") is PdfDictionary grp &&
                grp.Elements.GetName("/S") == "/Transparency")
            {
                hasTransparency = true;
            }

            var resources = page.Elements.GetDictionary("/Resources");
            var fontDict = resources?.Elements.GetDictionary("/Font");
            if (fontDict == null) continue;

            foreach (var key in fontDict.Elements.Keys)
            {
                var fontRef = fontDict.Elements.GetDictionary(key);
                if (fontRef == null) continue;
                if (!seenFontRefs.Add(fontRef)) continue;

                totalFonts++;
                string baseFont = fontRef.Elements.GetName("/BaseFont");
                var descriptor = fontRef.Elements.GetDictionary("/FontDescriptor");
                if (descriptor == null)
                {
                    var descendant = fontRef.Elements.GetArray("/DescendantFonts");
                    var descFont = descendant?.Elements.Count > 0 ? descendant.Elements.GetDictionary(0) : null;
                    descriptor = descFont?.Elements.GetDictionary("/FontDescriptor");
                }

                bool embedded = descriptor != null &&
                    (descriptor.Elements.ContainsKey("/FontFile") ||
                     descriptor.Elements.ContainsKey("/FontFile2") ||
                     descriptor.Elements.ContainsKey("/FontFile3"));

                if (!embedded)
                {
                    unembeddedCount++;
                    unembeddedNames.Add(string.IsNullOrWhiteSpace(baseFont) ? "(không rõ tên)" : baseFont.TrimStart('/'));
                }
            }
        }

        return new PdfAReadinessReport
        {
            HasEncryption = hasEncryption,
            HasJavaScript = hasJs,
            TotalFonts = totalFonts,
            UnembeddedFontCount = unembeddedCount,
            UnembeddedFontNames = unembeddedNames,
            HasTransparencyGroups = hasTransparency,
        };
    }

    private static readonly string[] CandidateSrgbIccPaths =
    {
        @"C:\Windows\System32\spool\drivers\color\sRGB Color Space Profile.icm",
        @"C:\Windows\System32\spool\drivers\color\sRGB Color Space Profile.icc",
    };

    /// <summary>
    /// Xuất bản PDF/A "best effort": gỡ JavaScript/hành động tự động, nhúng gói metadata XMP đúng
    /// định dạng PDF/A (pdfaid:part/conformance), và đính kèm OutputIntent + ICC profile sRGB nếu máy
    /// có sẵn (profile chuẩn của Windows). KHÔNG tự nhúng lại font còn thiếu của tài liệu gốc — việc đó
    /// cần dựng lại nội dung trang nên nằm ngoài phạm vi; gọi <see cref="CheckPdfAReadiness"/> trước để
    /// báo cho người dùng biết các lỗi còn sót (xem roadmap 06, ghi chú giới hạn kỹ thuật).
    /// </summary>
    internal static PdfAReadinessReport ExportToPdfA(string srcPath, string outPath, string pdfaPart, string conformance)
    {
        using var srcDoc = SharpPdfReader.Open(srcPath, SharpPdfOpenMode.Import);
        var report = CheckPdfAReadiness(srcDoc);

        // Dựng tài liệu đích hoàn toàn mới và chỉ chép lại các trang: đây là cách chắc chắn nhất để
        // loại bỏ mã hoá, JavaScript, hành động tự động (/OpenAction, /AA) ở cấp catalog, vì các đối
        // tượng đó không được chép sang (cùng kỹ thuật đã dùng ở tính năng Gỡ mật khẩu PDF).
        using var doc = new SharpPdfDocument();
        doc.Info.Title = srcDoc.Info.Title;
        doc.Info.Author = srcDoc.Info.Author;
        foreach (var page in srcDoc.Pages) doc.AddPage(page);
        foreach (var page in doc.Pages) page.Elements.Remove("/AA");

        // Nhúng gói metadata XMP tối thiểu theo chuẩn PDF/A.
        string xmp = BuildPdfAXmpPacket(pdfaPart, conformance, doc.Info.Title ?? "", doc.Info.Author ?? "");
        var metaStream = new PdfDictionary(doc);
        doc.Internals.AddObject(metaStream);
        metaStream.Elements["/Type"] = new PdfName("/Metadata");
        metaStream.Elements["/Subtype"] = new PdfName("/XML");
        byte[] xmpBytes = Encoding.UTF8.GetBytes(xmp);
        metaStream.CreateStream(xmpBytes);
        doc.Internals.Catalog.Elements["/Metadata"] = metaStream.Reference!;

        // OutputIntent + ICC profile sRGB (nếu tìm thấy profile chuẩn của Windows).
        string? iccPath = CandidateSrgbIccPaths.FirstOrDefault(File.Exists);
        if (iccPath != null)
        {
            try
            {
                byte[] iccBytes = File.ReadAllBytes(iccPath);
                var iccStream = new PdfDictionary(doc);
                doc.Internals.AddObject(iccStream);
                iccStream.Elements["/N"] = new PdfInteger(3);
                iccStream.CreateStream(iccBytes);

                var outputIntent = new PdfDictionary(doc);
                doc.Internals.AddObject(outputIntent);
                outputIntent.Elements["/Type"] = new PdfName("/OutputIntent");
                outputIntent.Elements["/S"] = new PdfName("/GTS_PDFA1");
                outputIntent.Elements["/OutputConditionIdentifier"] = new PdfString("sRGB IEC61966-2.1");
                outputIntent.Elements["/Info"] = new PdfString("sRGB IEC61966-2.1");
                outputIntent.Elements["/DestOutputProfile"] = iccStream.Reference!;

                var oiArray = new PdfArray(doc);
                oiArray.Elements.Add(outputIntent.Reference!);
                doc.Internals.Catalog.Elements["/OutputIntents"] = oiArray;
            }
            catch
            {
                // Không có ICC profile hợp lệ thì bỏ qua OutputIntent, phần còn lại vẫn xuất bình thường.
            }
        }

        doc.Save(outPath);
        return report;
    }

    private static string BuildPdfAXmpPacket(string pdfaPart, string conformance, string title, string author)
    {
        string safeTitle = System.Security.SecurityElement.Escape(title ?? "");
        string safeAuthor = System.Security.SecurityElement.Escape(author ?? "");
        return $@"<?xpacket begin=""﻿"" id=""W5M0MpCehiHzreSzNTczkc9d""?>
<x:xmpmeta xmlns:x=""adobe:ns:meta/"">
  <rdf:RDF xmlns:rdf=""http://www.w3.org/1999/02/22-rdf-syntax-ns#"">
    <rdf:Description rdf:about=""""
        xmlns:pdfaid=""http://www.aiim.org/pdfa/ns/id/""
        xmlns:dc=""http://purl.org/dc/elements/1.1/""
        xmlns:xmp=""http://ns.adobe.com/xap/1.0/"">
      <pdfaid:part>{pdfaPart}</pdfaid:part>
      <pdfaid:conformance>{conformance}</pdfaid:conformance>
      <dc:format>application/pdf</dc:format>
      <dc:title><rdf:Alt><rdf:li xml:lang=""x-default"">{safeTitle}</rdf:li></rdf:Alt></dc:title>
      <dc:creator><rdf:Seq><rdf:li>{safeAuthor}</rdf:li></rdf:Seq></dc:creator>
      <xmp:CreatorTool>PDF-lite Tool</xmp:CreatorTool>
    </rdf:Description>
  </rdf:RDF>
</x:xmpmeta>
<?xpacket end=""w""?>";
    }

    private void OpenExportPdfADialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chuyển sang chuẩn PDF/A.", "Chuyển PDF/A", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        PdfAReadinessReport report;
        try
        {
            using var checkDoc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            report = CheckPdfAReadiness(checkDoc);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không quét được tệp:\n{ex.Message}", "Chuyển PDF/A", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var dlg = new Form
        {
            Text = "Chuyển chuẩn lưu trữ PDF/A",
            Width = 560,
            Height = 440,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
        };

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };

        layout.Controls.Add(new Label
        {
            Text = $"Kết quả quét sẵn sàng PDF/A: {Path.GetFileName(_filePath)}",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
        });

        var issues = report.BuildIssueMessages();
        var summaryBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Width = 510,
            Height = 160,
            Text = issues.Count == 0
                ? "✓ Không phát hiện lỗi phổ biến nào (mã hoá / JavaScript / font chưa nhúng)."
                : string.Join(Environment.NewLine + Environment.NewLine, issues.Select(i => "⚠ " + i)),
        };
        layout.Controls.Add(summaryBox);

        layout.Controls.Add(new Label { Text = "Mức chuẩn PDF/A:", AutoSize = true, Margin = new Padding(0, 10, 0, 2) });
        var levelCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        levelCombo.Items.AddRange(new object[] { "PDF/A-1b (nghiêm ngặt nhất)", "PDF/A-2b (khuyến nghị, hỗ trợ trong suốt/JPEG2000)" });
        levelCombo.SelectedIndex = 1;
        layout.Controls.Add(levelCombo);

        var noteLabel = new Label
        {
            Text = "Lưu ý: công cụ sẽ gỡ JavaScript & mã hoá, nhúng metadata XMP + OutputIntent ICC (sRGB) chuẩn PDF/A.\nFont chưa nhúng sẵn trong tệp gốc KHÔNG thể tự động nhúng lại (cần dựng lại nội dung trang).",
            AutoSize = true,
            MaximumSize = new Size(510, 0),
            Margin = new Padding(0, 10, 0, 10),
            ForeColor = Color.DimGray,
        };
        layout.Controls.Add(noteLabel);

        var btns = new FlowLayoutPanel { Width = 510, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 32 };
        var exportBtn = new Button { Text = "Xuất PDF/A...", DialogResult = DialogResult.OK, Width = 130, Height = 32 };
        btns.Controls.AddRange(new Control[] { cancelBtn, exportBtn });
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = exportBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        bool isLevel2 = levelCombo.SelectedIndex == 1;
        string part = isLevel2 ? "2" : "1";
        string conformance = "B";

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF/A (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF/A",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_PDFA-{part}{conformance}.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var resultReport = ExportToPdfA(_filePath, sfd.FileName, part, conformance);
            AppLogger.Info("PdfA", $"Đã xuất PDF/A-{part}{conformance} '{_filePath}' -> '{sfd.FileName}' (còn {resultReport.UnembeddedFontCount} font chưa nhúng)");
            AuditTrail.RecordEvent($"Xuất PDF/A-{part}{conformance}", sfd.FileName, $"Nguồn: {_filePath}");

            string msg = $"Đã xuất PDF/A-{part}{conformance} tại:\n{Path.GetFileName(sfd.FileName)}";
            if (!resultReport.IsFullyCompliant)
            {
                msg += "\n\n⚠ Tệp vẫn còn một số điểm chưa đạt chuẩn tuyệt đối (xem lại danh sách lỗi đã quét). Nên dùng công cụ thẩm định PDF/A chuyên dụng (vd. veraPDF) để kiểm tra lại trước khi lưu trữ chính thức lâu dài.";
            }
            MessageBox.Show(this, msg, "Chuyển PDF/A", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(sfd.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("PdfA", "Xuất PDF/A thất bại", ex);
            MessageBox.Show(this, $"Xuất PDF/A thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
