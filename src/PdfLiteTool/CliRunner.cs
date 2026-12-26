using System.Text;
using PdfSharp.Drawing;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

internal static class CliRunner
{
    public static int Run(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0 || args[0] is "--help" or "-h" or "/?")
        {
            PrintUsage();
            return 0;
        }

        string cmd = args[0].ToLowerInvariant();
        try
        {
            switch (cmd)
            {
                case "--merge":
                    return RunMerge(args[1..]);
                case "--compress":
                    return RunCompress(args[1..]);
                case "--watermark":
                    return RunWatermark(args[1..]);
                case "--sanitize":
                    return RunSanitize(args[1..]);
                case "--batch":
                    return RunBatchFolder(args[1..]);
#if !COMMERCIAL
                case "--gen-key":
                    return RunGenKey(args[1..]);
#endif
                default:
                    Console.Error.WriteLine($"Lệnh không hợp lệ: {args[0]}");
                    PrintUsage();
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LỖI] {ex.Message}");
            AppLogger.Error("CLI", $"Lỗi lệnh '{string.Join(' ', args)}'", ex);
            return 1;
        }
    }

    public static string GetUsageText() => string.Join(Environment.NewLine, new[]
    {
        "PDF-lite Tool CLI Automation:",
        "  PdfLiteTool.exe [-page N] <file.pdf>   (mở/kích hoạt cửa sổ hiện có, nhảy tới trang N)",
        "  PdfLiteTool.exe --merge -o <output.pdf> <input1.pdf> <input2.pdf> ...",
        "  PdfLiteTool.exe --compress <input.pdf> -o <output.pdf> [--quality 70]",
        "  PdfLiteTool.exe --watermark <input.pdf> -o <output.pdf> --text \"BẢN SAO\"",
        "  PdfLiteTool.exe --sanitize <input.pdf> -o <output.pdf>",
        "  PdfLiteTool.exe --batch <inputFolder> -o <outputFolder> [--stamp \"BẢN SAO\"] [--pagenum] [--sanitize]",
#if !COMMERCIAL
        "  PdfLiteTool.exe --gen-key \"<TenKhachHang>\" [--days 365]",
#endif
    });

    private static void PrintUsage() => Console.WriteLine(GetUsageText());

    private static string? GetArgValue(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        }
        return null;
    }

    private static int RunMerge(string[] args)
    {
        string outPath = GetArgValue(args, "-o") ?? throw new ArgumentException("Thiếu tham số -o <output.pdf>");
        var inputs = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("-o", StringComparison.OrdinalIgnoreCase)) { i++; continue; }
            if (File.Exists(args[i])) inputs.Add(args[i]);
        }
        if (inputs.Count < 2) throw new ArgumentException("Cần ít nhất 2 tệp PDF đầu vào để gộp.");

        using var output = new SharpPdfDocument();
        foreach (var f in inputs)
        {
            using var src = SharpPdfReader.Open(f, SharpPdfOpenMode.Import);
            foreach (var page in src.Pages) output.AddPage(page);
        }
        output.Save(outPath);
        Console.WriteLine($"OK: Đã gộp {inputs.Count} tệp -> {outPath}");
        return 0;
    }

    private static int RunCompress(string[] args)
    {
        string input = args.FirstOrDefault(a => !a.StartsWith("-") && File.Exists(a)) ?? throw new ArgumentException("Thiếu tệp PDF đầu vào.");
        string outPath = GetArgValue(args, "-o") ?? throw new ArgumentException("Thiếu tham số -o <output.pdf>");
        using var doc = SharpPdfReader.Open(input, SharpPdfOpenMode.Modify);
        doc.Options.CompressContentStreams = true;
        doc.Options.NoCompression = false;
        doc.Save(outPath);
        Console.WriteLine($"OK: Đã nén '{input}' -> '{outPath}'");
        return 0;
    }

    private static int RunWatermark(string[] args)
    {
        string input = args.FirstOrDefault(a => !a.StartsWith("-") && File.Exists(a)) ?? throw new ArgumentException("Thiếu tệp PDF đầu vào.");
        string outPath = GetArgValue(args, "-o") ?? throw new ArgumentException("Thiếu tham số -o <output.pdf>");
        string text = GetArgValue(args, "--text") ?? "CONFIDENTIAL";

        using var doc = SharpPdfReader.Open(input, SharpPdfOpenMode.Modify);
        var font = new XFont("Segoe UI", 48, XFontStyleEx.Bold);
        var brush = new XSolidBrush(XColor.FromArgb(60, 120, 120, 120));
        foreach (var page in doc.Pages)
        {
            using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            gfx.TranslateTransform(page.Width.Point / 2, page.Height.Point / 2);
            gfx.RotateTransform(-45);
            var sz = gfx.MeasureString(text, font);
            gfx.DrawString(text, font, brush, -sz.Width / 2, -sz.Height / 2);
        }
        doc.Save(outPath);
        Console.WriteLine($"OK: Đã chèn watermark '{text}' -> '{outPath}'");
        return 0;
    }

    private static int RunSanitize(string[] args)
    {
        string input = args.FirstOrDefault(a => !a.StartsWith("-") && File.Exists(a)) ?? throw new ArgumentException("Thiếu tệp PDF đầu vào.");
        string outPath = GetArgValue(args, "-o") ?? throw new ArgumentException("Thiếu tham số -o <output.pdf>");

        using var doc = SharpPdfReader.Open(input, SharpPdfOpenMode.Modify);
        doc.Info.Title = string.Empty;
        doc.Info.Author = string.Empty;
        doc.Info.Subject = string.Empty;
        doc.Info.Keywords = string.Empty;
        doc.Info.Creator = string.Empty;
        doc.Info.Elements.Remove("/Producer");
        doc.Internals.Catalog.Elements.Remove("/Metadata");
        doc.Internals.Catalog.Elements.Remove("/OpenAction");
        doc.Internals.Catalog.Elements.Remove("/AA");
        foreach (var page in doc.Pages)
        {
            page.Elements.Remove("/AA");
            page.Elements.Remove("/Annots");
        }
        doc.Save(outPath);
        Console.WriteLine($"OK: Đã làm sạch siêu dữ liệu ẩn -> '{outPath}'");
        return 0;
    }

    private static int RunBatchFolder(string[] args)
    {
        string inDir = args.FirstOrDefault(a => !a.StartsWith("-") && Directory.Exists(a)) ?? throw new ArgumentException("Thiếu thư mục đầu vào.");
        string outDir = GetArgValue(args, "-o") ?? Path.Combine(inDir, "_output");
        Directory.CreateDirectory(outDir);

        string? stamp = GetArgValue(args, "--stamp");
        bool pageNum = args.Any(a => a.Equals("--pagenum", StringComparison.OrdinalIgnoreCase));
        bool sanitize = args.Any(a => a.Equals("--sanitize", StringComparison.OrdinalIgnoreCase));

        int count = 0;
        foreach (string pdf in Directory.EnumerateFiles(inDir, "*.pdf"))
        {
            string outPdf = Path.Combine(outDir, Path.GetFileName(pdf));
            using var doc = SharpPdfReader.Open(pdf, SharpPdfOpenMode.Modify);
            doc.Options.CompressContentStreams = true;
            if (sanitize)
            {
                doc.Info.Title = doc.Info.Author = doc.Info.Subject = doc.Info.Keywords = doc.Info.Creator = string.Empty;
                doc.Internals.Catalog.Elements.Remove("/Metadata");
            }

            int total = doc.PageCount;
            for (int i = 0; i < total; i++)
            {
                var page = doc.Pages[i];
                if (string.IsNullOrEmpty(stamp) && !pageNum) continue;
                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                if (!string.IsNullOrEmpty(stamp))
                {
                    var f = new XFont("Segoe UI", 16, XFontStyleEx.Bold);
                    var sz = gfx.MeasureString(stamp, f);
                    double bw = sz.Width + 20, bh = sz.Height + 10;
                    var st = gfx.Save();
                    gfx.TranslateTransform(page.Width.Point - bw / 2 - 30, 46 + bh / 2);
                    gfx.RotateTransform(-12);
                    gfx.DrawRectangle(new XPen(XColor.FromArgb(195, 220, 38, 38), 2), -bw / 2, -bh / 2, bw, bh);
                    gfx.DrawString(stamp, f, new XSolidBrush(XColor.FromArgb(205, 220, 38, 38)), new XRect(-bw / 2, -bh / 2, bw, bh), XStringFormats.Center);
                    gfx.Restore(st);
                }
                if (pageNum)
                {
                    var nf = new XFont("Segoe UI", 9.5, XFontStyleEx.Regular);
                    string lbl = $"Trang {i + 1} / {total}";
                    var sz = gfx.MeasureString(lbl, nf);
                    gfx.DrawString(lbl, nf, XBrushes.DimGray, new XPoint(page.Width.Point - sz.Width - 28, page.Height.Point - 20));
                }
            }
            doc.Save(outPdf);
            count++;
        }
        Console.WriteLine($"OK: Đã xử lý {count} tệp PDF -> '{outDir}'");
        return 0;
    }

#if !COMMERCIAL
    private static int RunGenKey(string[] args)
    {
        string customer = args.FirstOrDefault(a => !a.StartsWith("-")) ?? throw new ArgumentException("Thiếu tên khách hàng: --gen-key \"Ten Khach\"");
        string? daysStr = GetArgValue(args, "--days");
        int? days = int.TryParse(daysStr, out int d) && d > 0 ? d : null;
        string key = LicenseManager.GenerateLicenseKey(customer, days);
        Console.WriteLine(key);
        return 0;
    }
#endif
}
