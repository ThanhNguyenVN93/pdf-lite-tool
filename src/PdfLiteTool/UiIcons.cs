using System.Drawing.Drawing2D;

namespace PdfLiteTool;

/// <summary>
/// Tạo icon vector sắc nét bằng GDI+ (SmoothingMode.AntiAlias) cho thanh công cụ và giao diện.
/// </summary>
internal static class UiIcons
{
    public enum IconKind
    {
        Open,
        Recent,
        Save,
        Print,
        RotateLeft,
        RotateRight,
        ZoomOut,
        ZoomIn,
        FitWidth,
        Ocr,
        SidebarLeft,
        SidebarRight,
        Merge,
        Split,
        Extract,
        Reorder,
        Watermark,
        Compress,
        Lock,
        ImagePdf,
        PdfDoc,
        Sparkles,
        Moon,
        Sun,
        Search,
        Trash,
        PageNumber,
        Signature,
        ExportImage,
        Contrast,
        Highlight,
        SplitCompare,
        Crop,
        Unlock,
        Info,
        CopyText,
        Fullscreen,
        Stamp,
        Redact,
        ExportTxt,
        BlankPage,
        NormalizeA4,
        WindowsShell,
        FitPage,
        ViewSingle,
        ViewTwoPage,
        ViewContinuous,
        NavBack,
        NavForward,
        Pin,
        HandPan,
        AutoScroll,
        SplitView,
        CursorSelect,
        Typewriter,
        Pen,
        Shapes,
        StickyNote,
        Undo,
        Redo,
        FormFill,
        Flatten,
        Snapshot,
        ImageStamp,
        Counter,
        Measure,
        JsonFile,
        CheckMark,
        Eraser,
        Scan,
        CleanScan,
        TableExcel,
        QrCode,
        SmartRename,
        Translate,
        Home,
        ShieldCheck,
        FolderWatch,
        Booklet,
        WorkflowMacro,
        CommandPalette,
    }

    private static Icon? _cachedAppIcon;

    public static Icon? GetAppIcon()
    {
        if (_cachedAppIcon != null) return _cachedAppIcon;
        try
        {
            var asm = typeof(UiIcons).Assembly;
            string? resName = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase));
            if (resName != null)
            {
                using var s = asm.GetManifestResourceStream(resName);
                if (s != null)
                {
                    _cachedAppIcon = new Icon(s);
                    return _cachedAppIcon;
                }
            }
            string diskPath = Path.Combine(AppContext.BaseDirectory, "app.ico");
            if (File.Exists(diskPath))
            {
                _cachedAppIcon = new Icon(diskPath);
                return _cachedAppIcon;
            }
            _cachedAppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch { }
        return _cachedAppIcon;
    }

    public static Bitmap Create(IconKind kind, Color color, int size = 16)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float s = size / 16f;
        using var pen = new Pen(color, Math.Max(1.3f, 1.45f * s))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        using var brush = new SolidBrush(color);

        switch (kind)
        {
            case IconKind.Open:
                // Folder outline
                g.DrawPath(pen, RoundedRect(1.5f * s, 4f * s, 13f * s, 9.5f * s, 1.8f * s));
                g.DrawLines(pen, new[]
                {
                    new PointF(1.5f * s, 6f * s),
                    new PointF(1.5f * s, 3f * s),
                    new PointF(6f * s, 3f * s),
                    new PointF(7.5f * s, 4.5f * s),
                });
                break;

            case IconKind.Recent:
                g.DrawEllipse(pen, 2f * s, 2f * s, 12f * s, 12f * s);
                g.DrawLines(pen, new[]
                {
                    new PointF(8f * s, 4.5f * s),
                    new PointF(8f * s, 8.2f * s),
                    new PointF(10.8f * s, 9.8f * s),
                });
                break;

            case IconKind.Save:
                g.DrawPath(pen, RoundedRect(2f * s, 2f * s, 12f * s, 12f * s, 1.5f * s));
                g.DrawRectangle(pen, 5f * s, 2f * s, 6f * s, 4f * s);
                g.DrawRectangle(pen, 4.5f * s, 9f * s, 7f * s, 5f * s);
                break;

            case IconKind.Print:
                g.DrawRectangle(pen, 4f * s, 2f * s, 8f * s, 3.5f * s);
                g.DrawPath(pen, RoundedRect(2f * s, 5.5f * s, 12f * s, 6f * s, 1.2f * s));
                g.FillRectangle(brush, 4.2f * s, 9.5f * s, 7.6f * s, 4.5f * s);
                break;

            case IconKind.RotateLeft:
                g.DrawArc(pen, 3f * s, 3f * s, 10f * s, 10f * s, 210, 270);
                g.DrawLines(pen, new[]
                {
                    new PointF(2.5f * s, 3.5f * s),
                    new PointF(2.5f * s, 6.8f * s),
                    new PointF(5.8f * s, 6.8f * s),
                });
                break;

            case IconKind.RotateRight:
                g.DrawArc(pen, 3f * s, 3f * s, 10f * s, 10f * s, -60, 270);
                g.DrawLines(pen, new[]
                {
                    new PointF(13.5f * s, 3.5f * s),
                    new PointF(13.5f * s, 6.8f * s),
                    new PointF(10.2f * s, 6.8f * s),
                });
                break;

            case IconKind.ZoomOut:
                g.DrawEllipse(pen, 2.2f * s, 2.2f * s, 9.2f * s, 9.2f * s);
                g.DrawLine(pen, 10.2f * s, 10.2f * s, 13.8f * s, 13.8f * s);
                g.DrawLine(pen, 4.8f * s, 6.8f * s, 8.8f * s, 6.8f * s);
                break;

            case IconKind.ZoomIn:
                g.DrawEllipse(pen, 2.2f * s, 2.2f * s, 9.2f * s, 9.2f * s);
                g.DrawLine(pen, 10.2f * s, 10.2f * s, 13.8f * s, 13.8f * s);
                g.DrawLine(pen, 4.8f * s, 6.8f * s, 8.8f * s, 6.8f * s);
                g.DrawLine(pen, 6.8f * s, 4.8f * s, 6.8f * s, 8.8f * s);
                break;

            case IconKind.FitWidth:
                g.DrawPath(pen, RoundedRect(1.8f * s, 3f * s, 12.4f * s, 10f * s, 1.5f * s));
                g.DrawLine(pen, 4.5f * s, 8f * s, 11.5f * s, 8f * s);
                g.DrawLines(pen, new[] { new PointF(6f * s, 6.2f * s), new PointF(4.2f * s, 8f * s), new PointF(6f * s, 9.8f * s) });
                g.DrawLines(pen, new[] { new PointF(10f * s, 6.2f * s), new PointF(11.8f * s, 8f * s), new PointF(10f * s, 9.8f * s) });
                break;

            case IconKind.Ocr:
                // Scan corners + text lines
                g.DrawLines(pen, new[] { new PointF(2f * s, 5f * s), new PointF(2f * s, 2f * s), new PointF(5f * s, 2f * s) });
                g.DrawLines(pen, new[] { new PointF(11f * s, 2f * s), new PointF(14f * s, 2f * s), new PointF(14f * s, 5f * s) });
                g.DrawLines(pen, new[] { new PointF(2f * s, 11f * s), new PointF(2f * s, 14f * s), new PointF(5f * s, 14f * s) });
                g.DrawLines(pen, new[] { new PointF(11f * s, 14f * s), new PointF(14f * s, 14f * s), new PointF(14f * s, 11f * s) });
                g.DrawLine(pen, 4.5f * s, 6f * s, 11.5f * s, 6f * s);
                g.DrawLine(pen, 4.5f * s, 8.5f * s, 11.5f * s, 8.5f * s);
                g.DrawLine(pen, 4.5f * s, 11f * s, 9f * s, 11f * s);
                break;

            case IconKind.SidebarLeft:
                g.DrawPath(pen, RoundedRect(2f * s, 2.5f * s, 12f * s, 11f * s, 1.5f * s));
                g.DrawLine(pen, 6f * s, 2.5f * s, 6f * s, 13.5f * s);
                break;

            case IconKind.SidebarRight:
                g.DrawPath(pen, RoundedRect(2f * s, 2.5f * s, 12f * s, 11f * s, 1.5f * s));
                g.DrawLine(pen, 10f * s, 2.5f * s, 10f * s, 13.5f * s);
                break;

            case IconKind.Merge:
                g.DrawPath(pen, RoundedRect(2f * s, 2f * s, 6f * s, 8f * s, 1.2f * s));
                g.DrawPath(pen, RoundedRect(8f * s, 6f * s, 6f * s, 8f * s, 1.2f * s));
                break;

            case IconKind.Split:
                g.DrawPath(pen, RoundedRect(2f * s, 2.5f * s, 4.8f * s, 11f * s, 1f * s));
                g.DrawPath(pen, RoundedRect(9.2f * s, 2.5f * s, 4.8f * s, 11f * s, 1f * s));
                g.DrawLine(pen, 8f * s, 1.5f * s, 8f * s, 14.5f * s);
                break;

            case IconKind.Extract:
                g.DrawPath(pen, RoundedRect(3f * s, 3f * s, 8.5f * s, 10.5f * s, 1.2f * s));
                g.DrawLine(pen, 8f * s, 8f * s, 13.8f * s, 2.2f * s);
                g.DrawLines(pen, new[] { new PointF(10.5f * s, 2.2f * s), new PointF(13.8f * s, 2.2f * s), new PointF(13.8f * s, 5.5f * s) });
                break;

            case IconKind.Reorder:
                g.DrawLine(pen, 5f * s, 3f * s, 5f * s, 13f * s);
                g.DrawLines(pen, new[] { new PointF(2.8f * s, 5.2f * s), new PointF(5f * s, 3f * s), new PointF(7.2f * s, 5.2f * s) });
                g.DrawLine(pen, 11f * s, 3f * s, 11f * s, 13f * s);
                g.DrawLines(pen, new[] { new PointF(8.8f * s, 10.8f * s), new PointF(11f * s, 13f * s), new PointF(13.2f * s, 10.8f * s) });
                break;

            case IconKind.Watermark:
                g.DrawPath(pen, RoundedRect(2.5f * s, 2f * s, 11f * s, 12f * s, 1.5f * s));
                g.DrawLine(pen, 4.8f * s, 10.5f * s, 11.2f * s, 5.5f * s);
                break;

            case IconKind.Compress:
                g.DrawPath(pen, RoundedRect(2.5f * s, 2.5f * s, 11f * s, 11f * s, 1.5f * s));
                g.DrawLines(pen, new[] { new PointF(5.5f * s, 4.5f * s), new PointF(8f * s, 7f * s), new PointF(10.5f * s, 4.5f * s) });
                g.DrawLines(pen, new[] { new PointF(5.5f * s, 11.5f * s), new PointF(8f * s, 9f * s), new PointF(10.5f * s, 11.5f * s) });
                break;

            case IconKind.Lock:
                g.DrawPath(pen, RoundedRect(3f * s, 7f * s, 10f * s, 7f * s, 1.5f * s));
                g.DrawArc(pen, 5f * s, 2.2f * s, 6f * s, 8f * s, 180, 180);
                break;

            case IconKind.ImagePdf:
                g.DrawPath(pen, RoundedRect(2f * s, 2.5f * s, 12f * s, 11f * s, 1.5f * s));
                g.DrawLines(pen, new[]
                {
                    new PointF(3f * s, 11.5f * s),
                    new PointF(6.5f * s, 7.8f * s),
                    new PointF(9.5f * s, 10.5f * s),
                    new PointF(11.5f * s, 8.8f * s),
                    new PointF(13.2f * s, 11.5f * s),
                });
                g.FillEllipse(brush, 9.5f * s, 4.5f * s, 2f * s, 2f * s);
                break;

            case IconKind.PdfDoc:
                g.DrawLines(pen, new[]
                {
                    new PointF(3f * s, 2f * s),
                    new PointF(9.5f * s, 2f * s),
                    new PointF(13f * s, 5.5f * s),
                    new PointF(13f * s, 14f * s),
                    new PointF(3f * s, 14f * s),
                    new PointF(3f * s, 2f * s),
                });
                g.DrawLines(pen, new[]
                {
                    new PointF(9.5f * s, 2f * s),
                    new PointF(9.5f * s, 5.5f * s),
                    new PointF(13f * s, 5.5f * s),
                });
                g.DrawLine(pen, 5.2f * s, 8.5f * s, 10.8f * s, 8.5f * s);
                g.DrawLine(pen, 5.2f * s, 11f * s, 9.2f * s, 11f * s);
                break;

            case IconKind.Sparkles:
                g.DrawLine(pen, 8f * s, 2f * s, 8f * s, 14f * s);
                g.DrawLine(pen, 2f * s, 8f * s, 14f * s, 8f * s);
                g.DrawLine(pen, 4.5f * s, 4.5f * s, 11.5f * s, 11.5f * s);
                g.DrawLine(pen, 11.5f * s, 4.5f * s, 4.5f * s, 11.5f * s);
                break;

            case IconKind.Moon:
                // Crescent moon
                using (var path = new GraphicsPath())
                {
                    path.AddArc(2.5f * s, 2.2f * s, 11.2f * s, 11.2f * s, 45, 250);
                    path.AddArc(6.2f * s, 1.5f * s, 8.2f * s, 8.2f * s, 240, -180);
                    path.CloseFigure();
                    g.DrawPath(pen, path);
                }
                break;

            case IconKind.Sun:
                g.DrawEllipse(pen, 5f * s, 5f * s, 6f * s, 6f * s);
                g.DrawLine(pen, 8f * s, 1.8f * s, 8f * s, 3.2f * s);
                g.DrawLine(pen, 8f * s, 12.8f * s, 8f * s, 14.2f * s);
                g.DrawLine(pen, 1.8f * s, 8f * s, 3.2f * s, 8f * s);
                g.DrawLine(pen, 12.8f * s, 8f * s, 14.2f * s, 8f * s);
                g.DrawLine(pen, 3.6f * s, 3.6f * s, 4.6f * s, 4.6f * s);
                g.DrawLine(pen, 11.4f * s, 11.4f * s, 12.4f * s, 12.4f * s);
                g.DrawLine(pen, 12.4f * s, 3.6f * s, 11.4f * s, 4.6f * s);
                g.DrawLine(pen, 4.6f * s, 11.4f * s, 3.6f * s, 12.4f * s);
                break;

            case IconKind.Search:
                g.DrawEllipse(pen, 2.2f * s, 2.2f * s, 8.8f * s, 8.8f * s);
                g.DrawLine(pen, 9.8f * s, 9.8f * s, 13.8f * s, 13.8f * s);
                break;

            case IconKind.Trash:
                g.DrawLine(pen, 2.5f * s, 4.2f * s, 13.5f * s, 4.2f * s);
                g.DrawLine(pen, 6f * s, 2.2f * s, 10f * s, 2.2f * s);
                g.DrawPath(pen, RoundedRect(3.8f * s, 4.2f * s, 8.4f * s, 9.5f * s, 1.2f * s));
                g.DrawLine(pen, 6.5f * s, 6.8f * s, 6.5f * s, 11.2f * s);
                g.DrawLine(pen, 9.5f * s, 6.8f * s, 9.5f * s, 11.2f * s);
                break;

            case IconKind.PageNumber:
                g.DrawLine(pen, 3f * s, 5.5f * s, 13f * s, 5.5f * s);
                g.DrawLine(pen, 3f * s, 10.5f * s, 13f * s, 10.5f * s);
                g.DrawLine(pen, 6f * s, 2.5f * s, 5f * s, 13.5f * s);
                g.DrawLine(pen, 11f * s, 2.5f * s, 10f * s, 13.5f * s);
                break;

            case IconKind.Signature:
                g.DrawLine(pen, 2.5f * s, 13.5f * s, 13.5f * s, 13.5f * s);
                g.DrawLines(pen, new[]
                {
                    new PointF(3f * s, 10.8f * s),
                    new PointF(10.8f * s, 2.8f * s),
                    new PointF(13.2f * s, 5.2f * s),
                    new PointF(5.4f * s, 13.2f * s),
                    new PointF(3f * s, 13.2f * s),
                    new PointF(3f * s, 10.8f * s),
                });
                break;

            case IconKind.ExportImage:
                g.DrawPath(pen, RoundedRect(2f * s, 2.5f * s, 10.5f * s, 10.5f * s, 1.5f * s));
                g.DrawLine(pen, 8.5f * s, 7.5f * s, 14f * s, 2f * s);
                g.DrawLines(pen, new[] { new PointF(11f * s, 2f * s), new PointF(14f * s, 2f * s), new PointF(14f * s, 5f * s) });
                g.DrawLines(pen, new[] { new PointF(3.2f * s, 10.8f * s), new PointF(6f * s, 8f * s), new PointF(9.5f * s, 11f * s) });
                break;

            case IconKind.Contrast:
                g.DrawEllipse(pen, 2f * s, 2f * s, 12f * s, 12f * s);
                g.FillPie(brush, 2f * s, 2f * s, 12f * s, 12f * s, 90, 180);
                break;

            case IconKind.Highlight:
                g.DrawLine(pen, 2.5f * s, 13.5f * s, 13.5f * s, 13.5f * s);
                g.DrawPath(pen, RoundedRect(4f * s, 3f * s, 8f * s, 4.5f * s, 1f * s));
                g.DrawLine(pen, 6f * s, 10.5f * s, 10f * s, 10.5f * s);
                break;

            case IconKind.SplitCompare:
                g.DrawPath(pen, RoundedRect(1.8f * s, 2.5f * s, 5.2f * s, 11f * s, 1f * s));
                g.DrawPath(pen, RoundedRect(9f * s, 2.5f * s, 5.2f * s, 11f * s, 1f * s));
                break;

            case IconKind.Crop:
                g.DrawLines(pen, new[] { new PointF(4.5f * s, 2f * s), new PointF(4.5f * s, 11.5f * s), new PointF(14f * s, 11.5f * s) });
                g.DrawLines(pen, new[] { new PointF(2f * s, 4.5f * s), new PointF(11.5f * s, 4.5f * s), new PointF(11.5f * s, 14f * s) });
                break;

            case IconKind.Unlock:
                g.DrawPath(pen, RoundedRect(3f * s, 7f * s, 10f * s, 7f * s, 1.5f * s));
                g.DrawArc(pen, 5f * s, 2f * s, 6f * s, 7f * s, 180, 140);
                break;

            case IconKind.Info:
                g.DrawEllipse(pen, 2f * s, 2f * s, 12f * s, 12f * s);
                g.FillEllipse(brush, 7.2f * s, 4.4f * s, 1.6f * s, 1.6f * s);
                g.DrawLine(pen, 8f * s, 7.4f * s, 8f * s, 11.5f * s);
                break;

            case IconKind.CopyText:
                g.DrawPath(pen, RoundedRect(5f * s, 4.5f * s, 8.5f * s, 9.5f * s, 1.2f * s));
                g.DrawLines(pen, new[]
                {
                    new PointF(3f * s, 11f * s),
                    new PointF(2.5f * s, 2.5f * s),
                    new PointF(10.5f * s, 2.5f * s),
                });
                break;

            case IconKind.Fullscreen:
                g.DrawLines(pen, new[] { new PointF(2f * s, 5.5f * s), new PointF(2f * s, 2f * s), new PointF(5.5f * s, 2f * s) });
                g.DrawLines(pen, new[] { new PointF(10.5f * s, 2f * s), new PointF(14f * s, 2f * s), new PointF(14f * s, 5.5f * s) });
                g.DrawLines(pen, new[] { new PointF(2f * s, 10.5f * s), new PointF(2f * s, 14f * s), new PointF(5.5f * s, 14f * s) });
                g.DrawLines(pen, new[] { new PointF(10.5f * s, 14f * s), new PointF(14f * s, 14f * s), new PointF(14f * s, 10.5f * s) });
                break;

            case IconKind.Stamp:
                g.DrawPath(pen, RoundedRect(2f * s, 4f * s, 12f * s, 8f * s, 1.5f * s));
                g.DrawLine(pen, 4.5f * s, 8f * s, 11.5f * s, 8f * s);
                break;

            case IconKind.Redact:
                g.FillRectangle(brush, 2.2f * s, 4.5f * s, 11.6f * s, 3f * s);
                g.FillRectangle(brush, 2.2f * s, 9f * s, 8.2f * s, 3f * s);
                break;

            case IconKind.ExportTxt:
                g.DrawPath(pen, RoundedRect(2.5f * s, 2f * s, 11f * s, 12f * s, 1.5f * s));
                g.DrawLine(pen, 5f * s, 5.5f * s, 11f * s, 5.5f * s);
                g.DrawLine(pen, 5f * s, 8.2f * s, 11f * s, 8.2f * s);
                g.DrawLine(pen, 5f * s, 10.9f * s, 9f * s, 10.9f * s);
                break;

            case IconKind.BlankPage:
                g.DrawPath(pen, RoundedRect(3f * s, 2f * s, 10f * s, 12f * s, 1.4f * s));
                g.DrawLine(pen, 8f * s, 5.5f * s, 8f * s, 10.5f * s);
                g.DrawLine(pen, 5.5f * s, 8f * s, 10.5f * s, 8f * s);
                break;

            case IconKind.NormalizeA4:
                g.DrawPath(pen, RoundedRect(2.5f * s, 2f * s, 11f * s, 12f * s, 1.2f * s));
                g.DrawLine(pen, 5.5f * s, 10.5f * s, 8f * s, 5f * s);
                g.DrawLine(pen, 8f * s, 5f * s, 10.5f * s, 10.5f * s);
                g.DrawLine(pen, 6.4f * s, 8.8f * s, 9.6f * s, 8.8f * s);
                break;

            case IconKind.WindowsShell:
                g.DrawRectangle(pen, 2.5f * s, 2.5f * s, 4.5f * s, 4.5f * s);
                g.DrawRectangle(pen, 9f * s, 2.5f * s, 4.5f * s, 4.5f * s);
                g.DrawRectangle(pen, 2.5f * s, 9f * s, 4.5f * s, 4.5f * s);
                g.DrawRectangle(pen, 9f * s, 9f * s, 4.5f * s, 4.5f * s);
                break;

            case IconKind.FitPage:
                g.DrawPath(pen, RoundedRect(2.5f * s, 2f * s, 11f * s, 12f * s, 1.4f * s));
                g.DrawLine(pen, 5f * s, 5f * s, 11f * s, 11f * s);
                g.DrawLine(pen, 5f * s, 5f * s, 7.5f * s, 5f * s);
                g.DrawLine(pen, 5f * s, 5f * s, 5f * s, 7.5f * s);
                g.DrawLine(pen, 11f * s, 11f * s, 8.5f * s, 11f * s);
                g.DrawLine(pen, 11f * s, 11f * s, 11f * s, 8.5f * s);
                break;

            case IconKind.ViewSingle:
                g.DrawPath(pen, RoundedRect(3.5f * s, 2f * s, 9f * s, 12f * s, 1.4f * s));
                break;

            case IconKind.ViewTwoPage:
                g.DrawPath(pen, RoundedRect(1.5f * s, 2.5f * s, 5.8f * s, 11f * s, 1.1f * s));
                g.DrawPath(pen, RoundedRect(8.7f * s, 2.5f * s, 5.8f * s, 11f * s, 1.1f * s));
                break;

            case IconKind.ViewContinuous:
                g.DrawPath(pen, RoundedRect(3.5f * s, 1.5f * s, 9f * s, 5.5f * s, 1.1f * s));
                g.DrawPath(pen, RoundedRect(3.5f * s, 9f * s, 9f * s, 5.5f * s, 1.1f * s));
                break;

            case IconKind.NavBack:
                g.DrawLine(pen, 12.5f * s, 8f * s, 3.5f * s, 8f * s);
                g.DrawLines(pen, new[] { new PointF(7.5f * s, 4f * s), new PointF(3.5f * s, 8f * s), new PointF(7.5f * s, 12f * s) });
                break;

            case IconKind.NavForward:
                g.DrawLine(pen, 3.5f * s, 8f * s, 12.5f * s, 8f * s);
                g.DrawLines(pen, new[] { new PointF(8.5f * s, 4f * s), new PointF(12.5f * s, 8f * s), new PointF(8.5f * s, 12f * s) });
                break;

            case IconKind.Pin:
                g.DrawEllipse(pen, 4.5f * s, 2f * s, 7f * s, 6f * s);
                g.DrawLine(pen, 8f * s, 8f * s, 8f * s, 14f * s);
                break;

            case IconKind.HandPan:
                g.DrawPath(pen, RoundedRect(4f * s, 6f * s, 8f * s, 7.5f * s, 2.2f * s));
                g.DrawLine(pen, 5.5f * s, 6f * s, 5.5f * s, 3.2f * s);
                g.DrawLine(pen, 8f * s, 6f * s, 8f * s, 2.2f * s);
                g.DrawLine(pen, 10.5f * s, 6f * s, 10.5f * s, 3.2f * s);
                break;

            case IconKind.AutoScroll:
                g.DrawLine(pen, 8f * s, 2.5f * s, 8f * s, 13.5f * s);
                g.DrawLines(pen, new[] { new PointF(4.5f * s, 9.5f * s), new PointF(8f * s, 13.5f * s), new PointF(11.5f * s, 9.5f * s) });
                g.DrawLine(pen, 4f * s, 2.5f * s, 12f * s, 2.5f * s);
                break;

            case IconKind.SplitView:
                g.DrawPath(pen, RoundedRect(2f * s, 2.5f * s, 12f * s, 11f * s, 1.4f * s));
                g.DrawLine(pen, 2f * s, 8f * s, 14f * s, 8f * s);
                break;

            case IconKind.CursorSelect:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(3.5f * s, 2f * s),
                    new PointF(3.5f * s, 12.5f * s),
                    new PointF(6.5f * s, 9.8f * s),
                    new PointF(9f * s, 14f * s),
                    new PointF(10.8f * s, 13f * s),
                    new PointF(8.3f * s, 8.8f * s),
                    new PointF(12f * s, 8.8f * s),
                });
                break;

            case IconKind.Typewriter:
                g.DrawLine(pen, 3f * s, 3.5f * s, 13f * s, 3.5f * s);
                g.DrawLine(pen, 8f * s, 3.5f * s, 8f * s, 13f * s);
                g.DrawLine(pen, 5.5f * s, 13f * s, 10.5f * s, 13f * s);
                break;

            case IconKind.Pen:
                g.DrawLines(pen, new[]
                {
                    new PointF(2.5f * s, 13.5f * s),
                    new PointF(5.5f * s, 12.5f * s),
                    new PointF(13f * s, 5f * s),
                    new PointF(11f * s, 3f * s),
                    new PointF(3.5f * s, 10.5f * s),
                    new PointF(2.5f * s, 13.5f * s),
                });
                break;

            case IconKind.Shapes:
                g.DrawRectangle(pen, 2f * s, 2.5f * s, 7f * s, 7f * s);
                g.DrawEllipse(pen, 6.5f * s, 6.5f * s, 7.5f * s, 7.5f * s);
                break;

            case IconKind.StickyNote:
                g.DrawPath(pen, RoundedRect(2.5f * s, 2.5f * s, 11f * s, 11f * s, 1.5f * s));
                g.DrawLine(pen, 5f * s, 6f * s, 11f * s, 6f * s);
                g.DrawLine(pen, 5f * s, 9f * s, 9.5f * s, 9f * s);
                break;

            case IconKind.Undo:
                g.DrawLines(pen, new[] { new PointF(6f * s, 4f * s), new PointF(2.5f * s, 7f * s), new PointF(6f * s, 10f * s) });
                g.DrawArc(pen, 3f * s, 7f * s, 10f * s, 6.5f * s, 210, 160);
                break;

            case IconKind.Redo:
                g.DrawLines(pen, new[] { new PointF(10f * s, 4f * s), new PointF(13.5f * s, 7f * s), new PointF(10f * s, 10f * s) });
                g.DrawArc(pen, 3f * s, 7f * s, 10f * s, 6.5f * s, 170, -160);
                break;

            case IconKind.FormFill:
                g.DrawPath(pen, RoundedRect(2f * s, 3f * s, 12f * s, 10f * s, 1.5f * s));
                g.DrawLine(pen, 4.5f * s, 6.5f * s, 11.5f * s, 6.5f * s);
                g.DrawRectangle(pen, 4.5f * s, 9f * s, 2.5f * s, 2.5f * s);
                g.DrawLine(pen, 8.5f * s, 10.2f * s, 11.5f * s, 10.2f * s);
                break;

            case IconKind.Flatten:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(8f * s, 2.5f * s),
                    new PointF(14f * s, 5.5f * s),
                    new PointF(8f * s, 8.5f * s),
                    new PointF(2f * s, 5.5f * s),
                });
                g.DrawLines(pen, new[]
                {
                    new PointF(2f * s, 8.5f * s),
                    new PointF(8f * s, 11.5f * s),
                    new PointF(14f * s, 8.5f * s),
                });
                g.DrawLines(pen, new[]
                {
                    new PointF(2f * s, 11f * s),
                    new PointF(8f * s, 14f * s),
                    new PointF(14f * s, 11f * s),
                });
                break;

            case IconKind.Snapshot:
                g.DrawPath(pen, RoundedRect(2f * s, 3.5f * s, 12f * s, 9.5f * s, 1.5f * s));
                g.DrawEllipse(pen, 5.5f * s, 5.8f * s, 5f * s, 5f * s);
                g.DrawLine(pen, 5.5f * s, 3.5f * s, 6.5f * s, 2f * s);
                g.DrawLine(pen, 9.5f * s, 2f * s, 10.5f * s, 3.5f * s);
                break;

            case IconKind.ImageStamp:
                g.DrawEllipse(pen, 3f * s, 2f * s, 10f * s, 8.5f * s);
                g.DrawLine(pen, 2f * s, 13f * s, 14f * s, 13f * s);
                g.DrawLine(pen, 5f * s, 10.5f * s, 5f * s, 13f * s);
                g.DrawLine(pen, 11f * s, 10.5f * s, 11f * s, 13f * s);
                break;

            case IconKind.Counter:
                g.DrawEllipse(pen, 2f * s, 2f * s, 12f * s, 12f * s);
                g.DrawLine(pen, 8f * s, 4.8f * s, 8f * s, 11.2f * s);
                g.DrawLine(pen, 6.5f * s, 6.2f * s, 8f * s, 4.8f * s);
                g.DrawLine(pen, 6.2f * s, 11.2f * s, 9.8f * s, 11.2f * s);
                break;

            case IconKind.Measure:
                g.DrawPath(pen, RoundedRect(1.5f * s, 5f * s, 13f * s, 6f * s, 1.2f * s));
                g.DrawLine(pen, 4.5f * s, 5f * s, 4.5f * s, 8f * s);
                g.DrawLine(pen, 8f * s, 5f * s, 8f * s, 9f * s);
                g.DrawLine(pen, 11.5f * s, 5f * s, 11.5f * s, 8f * s);
                break;

            case IconKind.JsonFile:
                g.DrawPath(pen, RoundedRect(3f * s, 1.5f * s, 10f * s, 13f * s, 1.5f * s));
                g.DrawLine(pen, 5.5f * s, 6f * s, 10.5f * s, 6f * s);
                g.DrawLine(pen, 5.5f * s, 9f * s, 10.5f * s, 9f * s);
                g.DrawLine(pen, 5.5f * s, 11.8f * s, 8.5f * s, 11.8f * s);
                break;

            case IconKind.CheckMark:
                g.DrawLines(pen, new[]
                {
                    new PointF(2.5f * s, 8.5f * s),
                    new PointF(6.5f * s, 12.5f * s),
                    new PointF(13.5f * s, 4f * s),
                });
                break;

            case IconKind.Eraser:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(7f * s, 2.5f * s),
                    new PointF(13.5f * s, 8.5f * s),
                    new PointF(8f * s, 13.5f * s),
                    new PointF(2.5f * s, 8f * s),
                });
                g.DrawLine(pen, 5f * s, 13.5f * s, 13.5f * s, 13.5f * s);
                break;

            case IconKind.Scan:
                g.DrawPath(pen, RoundedRect(2f * s, 3.5f * s, 12f * s, 9f * s, 1.5f * s));
                g.DrawLine(pen, 2f * s, 8f * s, 14f * s, 8f * s);
                g.DrawLine(pen, 4.5f * s, 5.5f * s, 11.5f * s, 5.5f * s);
                g.DrawLine(pen, 4.5f * s, 10.5f * s, 11.5f * s, 10.5f * s);
                break;

            case IconKind.CleanScan:
                g.DrawPath(pen, RoundedRect(2.5f * s, 2f * s, 9.5f * s, 12f * s, 1.4f * s));
                g.DrawLine(pen, 4.5f * s, 5.5f * s, 9.5f * s, 5.5f * s);
                g.DrawLine(pen, 4.5f * s, 8.5f * s, 8.5f * s, 8.5f * s);
                g.DrawLine(pen, 12.5f * s, 2.5f * s, 12.5f * s, 6.5f * s);
                g.DrawLine(pen, 10.5f * s, 4.5f * s, 14.5f * s, 4.5f * s);
                break;

            case IconKind.TableExcel:
                g.DrawPath(pen, RoundedRect(2f * s, 2.5f * s, 12f * s, 11f * s, 1.4f * s));
                g.DrawLine(pen, 2f * s, 6f * s, 14f * s, 6f * s);
                g.DrawLine(pen, 2f * s, 9.8f * s, 14f * s, 9.8f * s);
                g.DrawLine(pen, 6f * s, 2.5f * s, 6f * s, 13.5f * s);
                g.DrawLine(pen, 10f * s, 2.5f * s, 10f * s, 13.5f * s);
                break;

            case IconKind.QrCode:
                g.DrawRectangle(pen, 2.2f * s, 2.2f * s, 4.5f * s, 4.5f * s);
                g.DrawRectangle(pen, 9.3f * s, 2.2f * s, 4.5f * s, 4.5f * s);
                g.DrawRectangle(pen, 2.2f * s, 9.3f * s, 4.5f * s, 4.5f * s);
                g.FillRectangle(brush, 3.7f * s, 3.7f * s, 1.6f * s, 1.6f * s);
                g.FillRectangle(brush, 10.8f * s, 3.7f * s, 1.6f * s, 1.6f * s);
                g.FillRectangle(brush, 3.7f * s, 10.8f * s, 1.6f * s, 1.6f * s);
                g.DrawLine(pen, 9.5f * s, 9.5f * s, 11.5f * s, 9.5f * s);
                g.DrawLine(pen, 11.5f * s, 9.5f * s, 11.5f * s, 13.5f * s);
                g.DrawLine(pen, 9.5f * s, 13.5f * s, 13.8f * s, 13.5f * s);
                break;

            case IconKind.SmartRename:
                g.DrawPath(pen, RoundedRect(2f * s, 3.5f * s, 12f * s, 9f * s, 1.5f * s));
                g.DrawLine(pen, 4.5f * s, 8f * s, 9.5f * s, 8f * s);
                g.DrawLine(pen, 11.5f * s, 5.2f * s, 11.5f * s, 10.8f * s);
                break;

            case IconKind.Translate:
                g.DrawPath(pen, RoundedRect(1.8f * s, 2.2f * s, 7.5f * s, 6.5f * s, 1.2f * s));
                g.DrawPath(pen, RoundedRect(6.7f * s, 7.3f * s, 7.5f * s, 6.5f * s, 1.2f * s));
                g.DrawLine(pen, 3.5f * s, 5.4f * s, 7.5f * s, 5.4f * s);
                g.DrawLine(pen, 8.5f * s, 10.5f * s, 12.5f * s, 10.5f * s);
                break;

            case IconKind.Home:
                g.DrawLines(pen, new[]
                {
                    new PointF(2f * s, 7.8f * s),
                    new PointF(8f * s, 2.2f * s),
                    new PointF(14f * s, 7.8f * s),
                });
                g.DrawLines(pen, new[]
                {
                    new PointF(3.6f * s, 6.8f * s),
                    new PointF(3.6f * s, 13.6f * s),
                    new PointF(12.4f * s, 13.6f * s),
                    new PointF(12.4f * s, 6.8f * s),
                });
                break;

            case IconKind.ShieldCheck:
                g.DrawPolygon(pen, new[]
                {
                    new PointF(8f * s, 1.8f * s),
                    new PointF(13.2f * s, 3.8f * s),
                    new PointF(12.6f * s, 9.2f * s),
                    new PointF(8f * s, 13.8f * s),
                    new PointF(3.4f * s, 9.2f * s),
                    new PointF(2.8f * s, 3.8f * s),
                });
                g.DrawLines(pen, new[]
                {
                    new PointF(5.5f * s, 7.8f * s),
                    new PointF(7.3f * s, 9.7f * s),
                    new PointF(10.8f * s, 5.8f * s),
                });
                break;

            case IconKind.FolderWatch:
                g.DrawPath(pen, RoundedRect(1.8f * s, 3.5f * s, 12.4f * s, 9.5f * s, 1.3f * s));
                g.DrawEllipse(pen, 5.4f * s, 6.2f * s, 5.2f * s, 4.2f * s);
                g.FillEllipse(brush, 7.3f * s, 7.6f * s, 1.5f * s, 1.5f * s);
                break;

            case IconKind.Booklet:
                g.DrawPath(pen, RoundedRect(2f * s, 2.5f * s, 12f * s, 11f * s, 1.2f * s));
                g.DrawLine(pen, 8f * s, 2.5f * s, 8f * s, 13.5f * s);
                g.DrawLine(pen, 3.8f * s, 5.5f * s, 6.4f * s, 5.5f * s);
                g.DrawLine(pen, 9.6f * s, 5.5f * s, 12.2f * s, 5.5f * s);
                g.DrawLine(pen, 3.8f * s, 8.5f * s, 6.4f * s, 8.5f * s);
                g.DrawLine(pen, 9.6f * s, 8.5f * s, 12.2f * s, 8.5f * s);
                break;

            case IconKind.WorkflowMacro:
                g.DrawEllipse(pen, 2.4f * s, 2.4f * s, 4.4f * s, 4.4f * s);
                g.DrawEllipse(pen, 9.2f * s, 9.2f * s, 4.4f * s, 4.4f * s);
                g.DrawLine(pen, 6.8f * s, 4.6f * s, 11.4f * s, 4.6f * s);
                g.DrawLine(pen, 11.4f * s, 4.6f * s, 11.4f * s, 9.2f * s);
                break;

            case IconKind.CommandPalette:
                g.DrawPath(pen, RoundedRect(1.8f * s, 2.6f * s, 12.4f * s, 10.8f * s, 1.5f * s));
                g.DrawLines(pen, new[]
                {
                    new PointF(4.4f * s, 5.8f * s),
                    new PointF(6.8f * s, 8f * s),
                    new PointF(4.4f * s, 10.2f * s),
                });
                g.DrawLine(pen, 8.2f * s, 10.2f * s, 11.6f * s, 10.2f * s);
                break;
        }

        return bmp;
    }

    private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var d = r * 2;
        var path = new GraphicsPath();
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
