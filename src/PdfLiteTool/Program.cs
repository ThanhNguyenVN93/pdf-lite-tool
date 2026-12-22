using PdfSharp.Fonts;

namespace PdfLiteTool;

static class Program
{
    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        // PDFsharp 6.x yêu cầu khai báo license khi chạy; dùng giấy phép AGPL (miễn phí, mã nguồn mở).
        PdfSharp.PdfSharpLicense.SetAgplLicense();

        // PDFsharp 6.x (bản lõi, không phụ thuộc GDI+) cần tự cấp font qua IFontResolver.
        GlobalFontSettings.FontResolver = new WindowsFontResolver();

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args.Length > 0 ? args[0] : null));
    }
}

/// <summary>Lấy font trực tiếp từ thư mục Fonts của Windows (dùng cho watermark, v.v.).</summary>
internal sealed class WindowsFontResolver : IFontResolver
{
    private static readonly string FontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

    public byte[] GetFont(string faceName) => File.ReadAllBytes(Path.Combine(FontsDir, faceName));

    public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic)
    {
        var file = isBold ? "segoeuib.ttf" : "segoeui.ttf";
        return new FontResolverInfo(file);
    }
}
