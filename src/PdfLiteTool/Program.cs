using System.IO.Pipes;
using PdfSharp.Fonts;

namespace PdfLiteTool;

static class Program
{
    private const string MutexName = @"Local\PdfLiteTool_SingleInstance_Mutex";
    private const string PipeName = "PdfLiteTool_SingleInstance_Pipe";

    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        // PDFsharp 6.2.4 (MIT license, dùng thương mại miễn phí).
        // PDFsharp 6.x (bản lõi, không phụ thuộc GDI+) cần tự cấp font qua IFontResolver.
        GlobalFontSettings.FontResolver = new WindowsFontResolver();

        if (args.Length > 0 && (args[0].StartsWith("--") || args[0] is "-h" or "/?"))
        {
            Environment.ExitCode = CliRunner.Run(args);
            return;
        }

        using var instanceMutex = new Mutex(true, MutexName, out bool createdNew);
        string? startupPath = args.Length > 0 ? args[0] : null;

        if (!createdNew)
        {
            NotifyExistingInstance(startupPath);
            return;
        }

        ApplicationConfiguration.Initialize();
        var mainForm = new MainForm(startupPath);
        using var cts = new CancellationTokenSource();
        StartSingleInstanceListener(mainForm, cts.Token);

        Application.Run(mainForm);
        cts.Cancel();
    }

    private static void NotifyExistingInstance(string? startupPath)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1200);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(string.IsNullOrWhiteSpace(startupPath) ? "__ACTIVATE__" : startupPath);
        }
        catch
        {
            // Nếu instance cũ đang đóng dở, bỏ qua nhẹ nhàng
        }
    }

    private static void StartSingleInstanceListener(MainForm mainForm, CancellationToken token)
    {
        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server);
                    string? payload = await reader.ReadLineAsync(token);
                    if (!mainForm.IsDisposed && mainForm.IsHandleCreated)
                    {
                        mainForm.BeginInvoke(() => mainForm.HandleExternalActivation(payload));
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Bỏ qua lỗi pipe tạm thời
                }
            }
        }, token);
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
