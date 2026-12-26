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
        var (startupPath, startupPage) = ParseOpenArgs(args);

        if (!createdNew)
        {
            NotifyExistingInstance(startupPath, startupPage);
            return;
        }

        // Lưới an toàn cuối cùng: một lỗi không lường trước ở đâu đó (plugin, control bên thứ ba,
        // thao tác hiếm) không được phép làm mất trắng các tab đang mở của người dùng — ghi log
        // và báo cho người dùng biết thay vì để .NET hiện dialog "đã ngừng hoạt động" và thoát thẳng.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            AppLogger.Error("UnhandledUi", "Lỗi không bắt được trên luồng giao diện", e.Exception);
            try
            {
                MessageBox.Show(
                    $"Đã xảy ra lỗi không mong muốn, nhưng ứng dụng sẽ tiếp tục chạy:\n{e.Exception.Message}\n\nChi tiết đã được ghi vào log.",
                    "Lỗi",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch { /* không để hiện dialog lỗi cũng làm sập app */ }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            AppLogger.Error("UnhandledNonUi", "Lỗi không bắt được ngoài luồng giao diện", e.ExceptionObject as Exception);
        };

        ApplicationConfiguration.Initialize();
        var mainForm = new MainForm(startupPath, startupPage);
        using var cts = new CancellationTokenSource();
        StartSingleInstanceListener(mainForm, cts.Token);

        Application.Run(mainForm);
        cts.Cancel();
    }

    /// <summary>
    ///  Phân tích tham số kiểu SumatraPDF: PdfLiteTool.exe [-page N] &lt;đường dẫn tệp&gt;
    ///  (-page có thể đứng trước hoặc sau đường dẫn, dùng cho các trình soạn thảo/launcher
    ///  bên ngoài muốn mở thẳng tới một trang cụ thể, ví dụ trình soạn LaTeX).
    /// </summary>
    private static (string? path, int? page) ParseOpenArgs(string[] args)
    {
        string? path = null;
        int? page = null;
        for (int i = 0; i < args.Length; i++)
        {
            bool isPageFlag = args[i].Equals("-page", StringComparison.OrdinalIgnoreCase)
                || args[i].Equals("/page", StringComparison.OrdinalIgnoreCase);
            if (isPageFlag && i + 1 < args.Length && int.TryParse(args[i + 1], out int p))
            {
                page = p;
                i++;
            }
            else if (path == null)
            {
                path = args[i];
            }
        }
        return (path, page);
    }

    private static void NotifyExistingInstance(string? startupPath, int? startupPage)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1200);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(string.IsNullOrWhiteSpace(startupPath) ? "__ACTIVATE__" : startupPath);
            writer.WriteLine(startupPage?.ToString() ?? "");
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
                    string? pageLine = await reader.ReadLineAsync(token);
                    int? page = int.TryParse(pageLine, out int p) ? p : null;
                    if (!mainForm.IsDisposed && mainForm.IsHandleCreated)
                    {
                        mainForm.BeginInvoke(() => mainForm.HandleExternalActivation(payload, page));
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
