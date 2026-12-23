using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace PdfLiteTool.Tests;

public sealed class PdfSharpFixture
{
    static PdfSharpFixture()
    {
        if (GlobalFontSettings.FontResolver == null)
        {
            GlobalFontSettings.FontResolver = new WindowsFontResolver();
        }
    }

    public static string CreateSamplePdf(string path, string title = "Sample", int pages = 1)
    {
        using var doc = new PdfDocument();
        doc.Info.Title = title;
        doc.Info.Author = "TestAuthor";
        for (int i = 0; i < pages; i++)
        {
            doc.AddPage();
        }
        doc.Save(path);
        return path;
    }
}

public class CoreToolsTests : IClassFixture<PdfSharpFixture>
{
    private static string MakeTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"PdfLiteToolTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void XlsxWriter_And_LoadTabularData_RoundTrip()
    {
        string dir = MakeTempDir();
        try
        {
            string xlsx = Path.Combine(dir, "staff.xlsx");
            var rows = new List<List<string>>
            {
                new() { "MaNV", "HoTen", "PhongBan" },
                new() { "NV01", "Nguyễn Văn A", "Kỹ thuật" },
                new() { "NV02", "Trần Thị B", "Kế toán" }
            };
            XlsxWriter.Save(xlsx, new[] { new XlsxWriter.SheetData("NhanSu", rows) });

            var (headers, loaded) = MainForm.LoadTabularData(xlsx);
            Assert.Equal(new[] { "MaNV", "HoTen", "PhongBan" }, headers);
            Assert.Equal(2, loaded.Count);
            Assert.Equal("Nguyễn Văn A", loaded[0]["HoTen"]);
            Assert.Equal("Kế toán", loaded[1]["PhongBan"]);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void LoadTabularData_Csv_SemicolonAndQuotes()
    {
        string dir = MakeTempDir();
        try
        {
            string csv = Path.Combine(dir, "data.csv");
            File.WriteAllText(csv, "HoTen;GhiChu\n\"Lê Văn C\";\"Hợp đồng; 2026\"\n", Encoding.UTF8);

            var (headers, rows) = MainForm.LoadTabularData(csv);
            Assert.Equal(new[] { "HoTen", "GhiChu" }, headers);
            Assert.Single(rows);
            Assert.Equal("Lê Văn C", rows[0]["HoTen"]);
            Assert.Equal("Hợp đồng; 2026", rows[0]["GhiChu"]);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CliRunner_Merge_Watermark_Sanitize_WorkEndToEnd()
    {
        string dir = MakeTempDir();
        try
        {
            string p1 = PdfSharpFixture.CreateSamplePdf(Path.Combine(dir, "a.pdf"), "DocA", 1);
            string p2 = PdfSharpFixture.CreateSamplePdf(Path.Combine(dir, "b.pdf"), "DocB", 2);
            string merged = Path.Combine(dir, "merged.pdf");
            string watermarked = Path.Combine(dir, "wm.pdf");
            string sanitized = Path.Combine(dir, "clean.pdf");

            Assert.Equal(0, CliRunner.Run(new[] { "--merge", "-o", merged, p1, p2 }));
            using (var mDoc = PdfReader.Open(merged, PdfDocumentOpenMode.Import))
            {
                Assert.Equal(3, mDoc.PageCount);
            }

            Assert.Equal(0, CliRunner.Run(new[] { "--watermark", merged, "-o", watermarked, "--text", "BẢN SAO" }));
            Assert.True(File.Exists(watermarked));

            Assert.Equal(0, CliRunner.Run(new[] { "--sanitize", watermarked, "-o", sanitized }));
            using (var sDoc = PdfReader.Open(sanitized, PdfDocumentOpenMode.Import))
            {
                Assert.True(string.IsNullOrEmpty(sDoc.Info.Author));
                Assert.True(string.IsNullOrEmpty(sDoc.Info.Title));
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DigitalSignature_SignAndVerify_DetectsTampering()
    {
        string dir = MakeTempDir();
        try
        {
            string pfx = Path.Combine(dir, "test.pfx");
            string srcPdf = PdfSharpFixture.CreateSamplePdf(Path.Combine(dir, "doc.pdf"), "Contract", 1);
            string signedPdf = Path.Combine(dir, "signed.pdf");

            MainForm.CreateSelfSignedPfx("Tester", "pass123", pfx);
            using var cert = new X509Certificate2(pfx, "pass123", X509KeyStorageFlags.Exportable);

            MainForm.SignPdfWithCertificate(srcPdf, signedPdf, cert, "Xác nhận", "Hà Nội", 1, 0);

            var sigs = MainForm.InspectPdfDigitalSignatures(signedPdf);
            Assert.Single(sigs);
            Assert.Equal("Tester", sigs[0].SignerName);
            Assert.Contains("hợp lệ", sigs[0].Status);
            Assert.False(string.IsNullOrEmpty(sigs[0].Issuer));

            // Giả lập tệp bị chèn thêm 1 byte ở cuối sau khi ký
            byte[] tamperedBytes = File.ReadAllBytes(signedPdf).Concat(new byte[] { (byte)' ' }).ToArray();
            string tamperedPdf = Path.Combine(dir, "tampered.pdf");
            File.WriteAllBytes(tamperedPdf, tamperedBytes);

            var tamperedSigs = MainForm.InspectPdfDigitalSignatures(tamperedPdf);
            Assert.Single(tamperedSigs);
            Assert.Contains("thay đổi", tamperedSigs[0].Status);

            // Giả lập sửa 1 ký tự trong vùng đã ký mà KHÔNG đổi độ dài tệp (ByteRange vẫn khớp cấu trúc),
            // chỉ có xác thực mật mã thực sự (digest/chữ ký) mới phát hiện được kiểu sửa đổi này.
            byte[] signedBytes = File.ReadAllBytes(signedPdf);
            string asLatin1 = Encoding.Latin1.GetString(signedBytes);
            int mIdx = asLatin1.IndexOf("(D:", StringComparison.Ordinal);
            Assert.True(mIdx >= 0, "Không tìm thấy trường /M trong PDF đã ký để làm test.");
            int digitIdx = mIdx + "(D:".Length;
            byte[] inPlaceTampered = (byte[])signedBytes.Clone();
            char origDigit = (char)inPlaceTampered[digitIdx];
            inPlaceTampered[digitIdx] = (byte)(origDigit == '9' ? '0' : origDigit + 1);
            string inPlacePdf = Path.Combine(dir, "tampered_inplace.pdf");
            File.WriteAllBytes(inPlacePdf, inPlaceTampered);

            var inPlaceSigs = MainForm.InspectPdfDigitalSignatures(inPlacePdf);
            Assert.Single(inPlaceSigs);
            Assert.Contains("không hợp lệ", inPlaceSigs[0].Status);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void EmbeddedAttachments_Embed_Extract_And_Remove()
    {
        string dir = MakeTempDir();
        try
        {
            string pdf = PdfSharpFixture.CreateSamplePdf(Path.Combine(dir, "base.pdf"));
            string attachFile = Path.Combine(dir, "invoice.xml");
            File.WriteAllText(attachFile, "<HDon><SHDon>000123</SHDon></HDon>", Encoding.UTF8);

            string outPdf = Path.Combine(dir, "with_att.pdf");
            using (var doc = PdfReader.Open(pdf, PdfDocumentOpenMode.Modify))
            {
                MainForm.EmbedFileIntoPdf(doc, attachFile, "Hóa đơn gốc");
                doc.Save(outPdf);
            }

            var extracted = new List<MainForm.PdfAttachmentItem>();
            using (var doc = PdfReader.Open(outPdf, PdfDocumentOpenMode.Import))
            {
                MainForm.ExtractEmbeddedFilesFromPdf(doc, extracted);
            }

            Assert.Single(extracted);
            Assert.Equal("invoice.xml", extracted[0].Name);
            Assert.Contains("000123", Encoding.UTF8.GetString(extracted[0].Data));

            string removedPdf = Path.Combine(dir, "removed.pdf");
            using (var doc = PdfReader.Open(outPdf, PdfDocumentOpenMode.Modify))
            {
                MainForm.RemoveEmbeddedFileByName(doc, "invoice.xml");
                doc.Save(removedPdf);
            }

            var afterRemove = new List<MainForm.PdfAttachmentItem>();
            using (var doc = PdfReader.Open(removedPdf, PdfDocumentOpenMode.Import))
            {
                MainForm.ExtractEmbeddedFilesFromPdf(doc, afterRemove);
            }
            Assert.Empty(afterRemove);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ComputeLineDiff_DetectsEqualDeleteAndInsert()
    {
        var oldLines = new List<(int, string)>
        {
            (1, "Điều 1: Phạm vi"),
            (1, "Giá trị: 100 triệu"),
            (1, "Điều 2: Hiệu lực")
        };
        var newLines = new List<(int, string)>
        {
            (1, "Điều 1: Phạm vi"),
            (1, "Giá trị: 150 triệu"),
            (1, "Điều 2: Hiệu lực"),
            (1, "Điều 3: Bảo mật")
        };

        var diff = MainForm.ComputeLineDiff(oldLines, newLines);
        Assert.Contains(diff, d => d.Op == MainForm.DiffOp.Delete && d.Text == "Giá trị: 100 triệu");
        Assert.Contains(diff, d => d.Op == MainForm.DiffOp.Insert && d.Text == "Giá trị: 150 triệu");
        Assert.Contains(diff, d => d.Op == MainForm.DiffOp.Insert && d.Text == "Điều 3: Bảo mật");
        Assert.Equal(2, diff.Count(d => d.Op == MainForm.DiffOp.Equal));
    }

    [Fact]
    public void TryReorderTwoColumnText_TwoColumnLayout_GroupsLeftThenRight()
    {
        const float pageWidth = 600f;
        var words = new List<MainForm.TextWordBox>();

        for (int row = 0; row < 10; row++)
        {
            float leftY = 700f - row * 20f;
            float rightY = 690f - row * 20f;

            words.Add(new MainForm.TextWordBox { Text = $"L{row}a", Left = 50, Right = 90, Top = leftY + 6, Bottom = leftY - 6 });
            words.Add(new MainForm.TextWordBox { Text = $"L{row}b", Left = 110, Right = 150, Top = leftY + 6, Bottom = leftY - 6 });
            words.Add(new MainForm.TextWordBox { Text = $"L{row}c", Left = 170, Right = 210, Top = leftY + 6, Bottom = leftY - 6 });

            words.Add(new MainForm.TextWordBox { Text = $"R{row}a", Left = 350, Right = 390, Top = rightY + 6, Bottom = rightY - 6 });
            words.Add(new MainForm.TextWordBox { Text = $"R{row}b", Left = 410, Right = 450, Top = rightY + 6, Bottom = rightY - 6 });
            words.Add(new MainForm.TextWordBox { Text = $"R{row}c", Left = 470, Right = 510, Top = rightY + 6, Bottom = rightY - 6 });
        }

        string? result = MainForm.TryReorderTwoColumnText(words, pageWidth);

        Assert.NotNull(result);
        int lastLeftIdx = result!.LastIndexOf("L9c", StringComparison.Ordinal);
        int firstRightIdx = result.IndexOf("R0a", StringComparison.Ordinal);
        Assert.True(lastLeftIdx >= 0 && firstRightIdx >= 0 && lastLeftIdx < firstRightIdx,
            $"Mong đợi toàn bộ cột trái đứng trước cột phải. result=\n{result}");
    }

    [Fact]
    public void TryReorderTwoColumnText_SingleColumnWideLines_ReturnsNullFallback()
    {
        const float pageWidth = 600f;
        var words = new List<MainForm.TextWordBox>();

        for (int row = 0; row < 10; row++)
        {
            float y = 700f - row * 20f;
            words.Add(new MainForm.TextWordBox { Text = $"W{row}a", Left = 40, Right = 140, Top = y + 6, Bottom = y - 6 });
            words.Add(new MainForm.TextWordBox { Text = $"W{row}b", Left = 160, Right = 280, Top = y + 6, Bottom = y - 6 });
            words.Add(new MainForm.TextWordBox { Text = $"W{row}c", Left = 300, Right = 440, Top = y + 6, Bottom = y - 6 });
        }

        string? result = MainForm.TryReorderTwoColumnText(words, pageWidth);
        Assert.Null(result);
    }

    [Fact]
    public void AuditTrail_RecordAndQuery_TracksByFileHashNotByPath()
    {
        string dir = MakeTempDir();
        string originalAuditPath = AuditTrail.AuditFilePath;
        try
        {
            AuditTrail.AuditFilePath = Path.Combine(dir, "audit_test.json");

            string pdfA = PdfSharpFixture.CreateSamplePdf(Path.Combine(dir, "a.pdf"), "DocA", 1);
            string pdfB = PdfSharpFixture.CreateSamplePdf(Path.Combine(dir, "b.pdf"), "DocB", 1);

            AuditTrail.RecordEvent("Mở file", pdfA);
            AuditTrail.RecordEvent("Sửa chữ trực tiếp (Edit Text)", pdfA, "1 vùng chữ");
            AuditTrail.RecordEvent("Mở file", pdfB);

            var allEvents = AuditTrail.GetAllEvents();
            Assert.Equal(3, allEvents.Count);

            var aEvents = AuditTrail.GetEventsForFile(pdfA);
            Assert.Equal(2, aEvents.Count);
            Assert.All(aEvents, e => Assert.False(string.IsNullOrEmpty(e.FileHash)));

            // Đổi tên file A (nội dung không đổi) -> vẫn truy ra đúng lịch sử theo hash.
            string renamedPdfA = Path.Combine(dir, "a_renamed.pdf");
            File.Move(pdfA, renamedPdfA);
            var afterRenameEvents = AuditTrail.GetEventsForFile(renamedPdfA);
            Assert.Equal(2, afterRenameEvents.Count);
        }
        finally
        {
            AuditTrail.AuditFilePath = originalAuditPath;
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void LicenseManager_GenerateAndVerify_DetectsTampering()
    {
        string key = LicenseManager.GenerateLicenseKey("Công ty ABC", validDays: 365);
        Assert.StartsWith("PDFLITE-PRO-", key);
        Assert.True(LicenseManager.VerifyKeyString(key, out string customer, out string err));
        Assert.Equal("Công ty ABC", customer);
        Assert.True(string.IsNullOrEmpty(err));

        // Giả mạo 1 ký tự trong key
        char last = key[^1] == 'A' ? 'B' : 'A';
        string tampered = key[..^1] + last;
        Assert.False(LicenseManager.VerifyKeyString(tampered, out _, out _));
    }

    [Fact]
    public void BrokenVietnameseDetection_And_ParagraphMerge_Work()
    {
        string broken = "Ba Nguyên Quynh Lưu, ba Hoa (ơ nươc ngoai), ông Dung (chông ba Lưu), phai xac đinh di san thưa kê cua ngươi chêt đê lai.";
        string valid = "Bà Nguyễn Quỳnh Lưu, bà Hoa (ở nước ngoài), ông Dũng (chồng bà Lưu), phải xác định di sản thừa kế của người chết để lại.";

        Assert.True(MainForm.IsBrokenVietnameseText(broken));
        Assert.False(MainForm.IsBrokenVietnameseText(valid));

        string wrapped = "DÂN SỰ CƠ BẢN\nBa Nguyên Quynh Lưu, ba Hoa (ơ nươc ngoai), ông Dung\nphai xac đinh di san.\nCâu 1. Xác định thẩm quyền:\n- NĐ: bà Nguyễn Thị Hạnh";
        var paras = MainForm.MergeWrappedPdfLinesToParagraphs(wrapped);
        Assert.Equal(4, paras.Count);
        Assert.Contains("ông Dung phai xac đinh di san.", paras[1]);
    }

    [Fact]
    public void ContinuousScroll_Diagnostic()
    {
        Exception? threadEx = null;
        var t = new Thread(() =>
        {
            try
            {
                string dir = MakeTempDir();
                try
                {
                    using var doc = new PdfSharp.Pdf.PdfDocument();
                    var p1 = doc.AddPage();
                    using (var xg = PdfSharp.Drawing.XGraphics.FromPdfPage(p1))
                    {
                        xg.DrawRectangle(PdfSharp.Drawing.XBrushes.Red, 20, 20, 400, 400);
                    }
                    doc.AddPage();
                    doc.AddPage();
                    string pdf = Path.Combine(dir, "diag.pdf");
                    doc.Save(pdf);

                    using var form = new MainForm(pdf);
                    form.Size = new System.Drawing.Size(1200, 800);
                    form.Show();
                    System.Windows.Forms.Application.DoEvents();

                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var enumType = typeof(MainForm).GetNestedType("ReaderViewMode", flags)!;
                    var contVal = Enum.Parse(enumType, "ContinuousScroll");
                    typeof(MainForm).GetMethod("SetViewMode", flags)!.Invoke(form, new[] { contVal });
                    System.Windows.Forms.Application.DoEvents();

                    var cc = (System.Windows.Forms.Control)typeof(MainForm).GetField("_continuousCanvas", flags)!.GetValue(form)!;
                    var vh = (System.Windows.Forms.Panel)typeof(MainForm).GetField("_viewerHost", flags)!.GetValue(form)!;
                    var rects = (System.Collections.IList)cc.GetType().GetField("_pageRects", flags)!.GetValue(cc)!;

                    Assert.True(cc.Visible, "ContinuousCanvas not visible");
                    Assert.True(cc.Width > 100 && cc.Height > 100, $"ContinuousCanvas size invalid: {cc.Size}, ViewerHost={vh.Size}");
                    Assert.Equal(3, rects.Count);

                    using var bmp = new System.Drawing.Bitmap(cc.Width, cc.Height);
                    cc.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, cc.Width, cc.Height));
                    var px = bmp.GetPixel(cc.Width / 2, 120);
                    Assert.True(px.R > 180 && px.G < 80, $"Expected red PDF page pixel, got {px} (cc.Bounds={cc.Bounds}, vh.Controls[0]={vh.Controls[0].GetType().Name})");
                    form.Close();
                }
                finally
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (threadEx != null) throw new Exception("STA failure: " + threadEx.Message, threadEx);
    }

    [Fact]
    public void PdfA_ReadinessAndExport_StripsActionsAndEmbedsMetadata()
    {
        string dir = MakeTempDir();
        try
        {
            string src = Path.Combine(dir, "source.pdf");
            PdfSharpFixture.CreateSamplePdf(src, title: "Báo cáo", pages: 2);

            using (var doc = PdfReader.Open(src, PdfDocumentOpenMode.Modify))
            {
                var openAction = new PdfDictionary(doc);
                openAction.Elements["/S"] = new PdfName("/GoTo");
                doc.Internals.Catalog.Elements["/OpenAction"] = openAction;
                doc.Save(src);
            }

            using (var checkDoc = PdfReader.Open(src, PdfDocumentOpenMode.Import))
            {
                var report = MainForm.CheckPdfAReadiness(checkDoc);
                Assert.True(report.HasJavaScript);
                Assert.False(report.HasEncryption);
            }

            string outPath = Path.Combine(dir, "out_pdfa.pdf");
            var resultReport = MainForm.ExportToPdfA(src, outPath, "2", "B");
            Assert.True(resultReport.HasJavaScript);
            Assert.True(File.Exists(outPath));

            using var outDoc = PdfReader.Open(outPath, PdfDocumentOpenMode.Import);
            Assert.Equal(2, outDoc.PageCount);
            Assert.False(outDoc.Internals.Catalog.Elements.ContainsKey("/OpenAction"));
            Assert.True(outDoc.Internals.Catalog.Elements.ContainsKey("/Metadata"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void FindMatchesInPageText_PlainKeyword_ReturnsSnippetWithContext()
    {
        string text = "Điều khoản thanh toán: Bên B phải thanh toán trong vòng 30 ngày kể từ ngày nhận hoá đơn hợp lệ.";
        var pattern = new Regex(Regex.Escape("thanh toán"), RegexOptions.IgnoreCase);

        var hits = MainForm.FindMatchesInPageText(@"C:\hopdong\HD001.pdf", 3, text, pattern);

        Assert.Equal(2, hits.Count);
        Assert.All(hits, h => Assert.Equal("HD001.pdf", h.FileName));
        Assert.All(hits, h => Assert.Equal(3, h.Page));
        Assert.Contains("thanh toán", hits[0].Snippet, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FindMatchesInPageText_CapsAtFiveHitsPerPage()
    {
        string text = string.Join(" ", Enumerable.Repeat("số", 20));
        var pattern = new Regex("số");

        var hits = MainForm.FindMatchesInPageText("rep.pdf", 1, text, pattern);

        Assert.Equal(5, hits.Count);
    }

    [Fact]
    public void FindMatchesInPageText_EmptyText_ReturnsNoHits()
    {
        var hits = MainForm.FindMatchesInPageText("x.pdf", 1, "", new Regex("abc"));
        Assert.Empty(hits);
    }

    [Theory]
    [InlineData(1, "I")]
    [InlineData(4, "IV")]
    [InlineData(9, "IX")]
    [InlineData(2026, "MMXXVI")]
    [InlineData(0, "0")]
    public void ToRomanNumeral_ConvertsCorrectly(int number, string expected)
    {
        Assert.Equal(expected, MainForm.ToRomanNumeral(number));
    }

    [Theory]
    [InlineData(5, "Số Ả Rập (1, 2, 3)", "5")]
    [InlineData(4, "La Mã thường (i, ii, iii)", "iv")]
    [InlineData(4, "La Mã HOA (I, II, III)", "IV")]
    [InlineData(4, "Không đánh số", "")]
    public void FormatSectionPageNumber_UsesSelectedStyle(int number, string style, string expected)
    {
        Assert.Equal(expected, MainForm.FormatSectionPageNumber(number, style));
    }

    [Fact]
    public void FindSectionForPage_ReturnsFirstMatchingSection()
    {
        var sections = new List<MainForm.PageNumberSection>
        {
            new() { FromPage = 1, ToPage = 4, Style = "La Mã thường (i, ii, iii)", StartAt = 1 },
            new() { FromPage = 5, ToPage = 20, Style = "Số Ả Rập (1, 2, 3)", StartAt = 1 },
        };

        var introSection = MainForm.FindSectionForPage(sections, 3);
        Assert.NotNull(introSection);
        Assert.Equal("La Mã thường (i, ii, iii)", introSection!.Style);

        var bodySection = MainForm.FindSectionForPage(sections, 10);
        Assert.NotNull(bodySection);
        Assert.Equal("Số Ả Rập (1, 2, 3)", bodySection!.Style);

        Assert.Null(MainForm.FindSectionForPage(sections, 99));
    }

    [Fact]
    public void ComputeCropRect_ClampsWithinBitmapBounds()
    {
        var field = new MainForm.TemplateFieldDef { X = 0.9, Y = 0.9, W = 0.5, H = 0.5 };

        var rect = MainForm.ComputeCropRect(field, 1000, 800);

        Assert.True(rect.X >= 0 && rect.X < 1000);
        Assert.True(rect.Y >= 0 && rect.Y < 800);
        Assert.True(rect.X + rect.Width <= 1000);
        Assert.True(rect.Y + rect.Height <= 800);
        Assert.True(rect.Width >= 1 && rect.Height >= 1);
    }

    [Fact]
    public void ComputeCropRect_NormalRegionMapsProportionally()
    {
        var field = new MainForm.TemplateFieldDef { X = 0.1, Y = 0.2, W = 0.3, H = 0.1 };

        var rect = MainForm.ComputeCropRect(field, 1000, 1000);

        Assert.Equal(100, rect.X);
        Assert.Equal(200, rect.Y);
        Assert.Equal(300, rect.Width);
        Assert.Equal(100, rect.Height);
    }
}
