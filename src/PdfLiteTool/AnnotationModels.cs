using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenCvSharp;

namespace PdfLiteTool;

internal enum AnnotationToolMode
{
    None,
    Select,
    Highlight,
    Redact,
    AddText,
    FreehandPen,
    PlaceSignature,
    ShapeRect,
    ShapeEllipse,
    ShapeLine,
    ShapeArrow,
    Underline,
    Strikethrough,
    StickyNote,
    Snapshot,
    PlaceImageStamp,
    CounterStamp,
    MeasureDistance,
    PlaceCheckMark,
    PlaceCrossMark,
    Eraser,
    MeasureArea,
    PlaceCustomStamp,
}

internal enum RedactStyle
{
    BlackBox,
    GaussianBlur,
    Pixelate,
}

internal enum AnnotationKind
{
    Highlight,
    Redact,
    Text,
    Ink,
    Signature,
    Rect,
    Ellipse,
    Line,
    Arrow,
    Underline,
    Strikethrough,
    StickyNote,
    ImageStamp,
    CounterBadge,
    Measure,
    CheckMark,
    CrossMark,
    MeasureArea,
    CustomStamp,
}

internal sealed class PdfAnnotationItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public int PageNumber { get; set; } // 1-based
    public AnnotationKind Kind { get; set; }

    /// <summary>Normalized 0..1 bounds relative to page image size.</summary>
    public RectangleF Bounds { get; set; }

    /// <summary>Normalized 0..1 points (single stroke for Ink/Line/Arrow, or multi-stroke via Strokes for Signature).</summary>
    public List<PointF> Points { get; set; } = new();

    /// <summary>Multiple strokes in normalized 0..1 coordinates relative to Bounds (used for Signature).</summary>
    public List<List<PointF>> Strokes { get; set; } = new();

    public string Text { get; set; } = "";
    public string FontName { get; set; } = "Segoe UI";
    public float FontSize { get; set; } = 13f;
    public bool Bold { get; set; }
    public bool Italic { get; set; }

    public Color StrokeColor { get; set; } = Color.FromArgb(220, 38, 38);
    public Color FillColor { get; set; } = Color.FromArgb(253, 224, 71);
    public int FillOpacity { get; set; } = 0; // 0..255
    public float StrokeWidth { get; set; } = 2.2f;
    public float RotationDeg { get; set; }
    public int ItemOpacity { get; set; } = 255; // 0..255
    public bool IsLocked { get; set; }
    public byte[]? ImageBytes { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.Now;

    public PdfAnnotationItem Clone() => new()
    {
        Id = Id,
        PageNumber = PageNumber,
        Kind = Kind,
        Bounds = Bounds,
        Points = new List<PointF>(Points),
        Strokes = Strokes.Select(s => new List<PointF>(s)).ToList(),
        Text = Text,
        FontName = FontName,
        FontSize = FontSize,
        Bold = Bold,
        Italic = Italic,
        StrokeColor = StrokeColor,
        FillColor = FillColor,
        FillOpacity = FillOpacity,
        StrokeWidth = StrokeWidth,
        RotationDeg = RotationDeg,
        ItemOpacity = ItemOpacity,
        IsLocked = IsLocked,
        ImageBytes = ImageBytes != null ? (byte[])ImageBytes.Clone() : null,
        CreatedAt = CreatedAt,
    };

    public void Offset(float dx, float dy)
    {
        Bounds = new RectangleF(
            Math.Clamp(Bounds.X + dx, 0f, Math.Max(0f, 1f - Bounds.Width)),
            Math.Clamp(Bounds.Y + dy, 0f, Math.Max(0f, 1f - Bounds.Height)),
            Bounds.Width,
            Bounds.Height);

        if (Points.Count > 0)
        {
            for (int i = 0; i < Points.Count; i++)
            {
                Points[i] = new PointF(
                    Math.Clamp(Points[i].X + dx, 0f, 1f),
                    Math.Clamp(Points[i].Y + dy, 0f, 1f));
            }
        }
    }

    public void ScaleToBounds(RectangleF oldBounds, RectangleF newBounds)
    {
        Bounds = newBounds;
        if (Points.Count == 0) return;

        float ow = Math.Max(0.0001f, oldBounds.Width);
        float oh = Math.Max(0.0001f, oldBounds.Height);
        for (int i = 0; i < Points.Count; i++)
        {
            float rx = (Points[i].X - oldBounds.X) / ow;
            float ry = (Points[i].Y - oldBounds.Y) / oh;
            Points[i] = new PointF(
                Math.Clamp(newBounds.X + rx * newBounds.Width, 0f, 1f),
                Math.Clamp(newBounds.Y + ry * newBounds.Height, 0f, 1f));
        }
    }
}

internal interface IAnnotationCommand
{
    string Description { get; }
    void Execute(List<PdfAnnotationItem> items);
    void Undo(List<PdfAnnotationItem> items);
}

internal sealed class AddAnnotationCommand : IAnnotationCommand
{
    private readonly PdfAnnotationItem _item;
    public string Description { get; }

    public AddAnnotationCommand(PdfAnnotationItem item, string description)
    {
        _item = item;
        Description = description;
    }

    public void Execute(List<PdfAnnotationItem> items)
    {
        if (!items.Any(x => x.Id == _item.Id))
            items.Add(_item);
    }

    public void Undo(List<PdfAnnotationItem> items)
    {
        items.RemoveAll(x => x.Id == _item.Id);
    }
}

internal sealed class RemoveAnnotationCommand : IAnnotationCommand
{
    private readonly PdfAnnotationItem _item;
    private int _index = -1;
    public string Description { get; }

    public RemoveAnnotationCommand(PdfAnnotationItem item, string description)
    {
        _item = item;
        Description = description;
    }

    public void Execute(List<PdfAnnotationItem> items)
    {
        _index = items.FindIndex(x => x.Id == _item.Id);
        if (_index >= 0) items.RemoveAt(_index);
    }

    public void Undo(List<PdfAnnotationItem> items)
    {
        if (items.Any(x => x.Id == _item.Id)) return;
        if (_index >= 0 && _index <= items.Count)
            items.Insert(_index, _item);
        else
            items.Add(_item);
    }
}

internal sealed class MoveAnnotationCommand : IAnnotationCommand
{
    private readonly Guid _id;
    private readonly RectangleF _oldBounds;
    private readonly RectangleF _newBounds;
    private readonly List<PointF> _oldPoints;
    private readonly List<PointF> _newPoints;
    public string Description => "Di chuyển chú thích";

    public MoveAnnotationCommand(
        Guid id,
        RectangleF oldBounds,
        RectangleF newBounds,
        List<PointF> oldPoints,
        List<PointF> newPoints)
    {
        _id = id;
        _oldBounds = oldBounds;
        _newBounds = newBounds;
        _oldPoints = new List<PointF>(oldPoints);
        _newPoints = new List<PointF>(newPoints);
    }

    public void Execute(List<PdfAnnotationItem> items)
    {
        var item = items.FirstOrDefault(x => x.Id == _id);
        if (item == null) return;
        item.Bounds = _newBounds;
        item.Points = new List<PointF>(_newPoints);
    }

    public void Undo(List<PdfAnnotationItem> items)
    {
        var item = items.FirstOrDefault(x => x.Id == _id);
        if (item == null) return;
        item.Bounds = _oldBounds;
        item.Points = new List<PointF>(_oldPoints);
    }
}

internal sealed class EditAnnotationTextCommand : IAnnotationCommand
{
    private readonly Guid _id;
    private readonly string _oldText;
    private readonly string _newText;
    public string Description => "Sửa nội dung chú thích";

    public EditAnnotationTextCommand(Guid id, string oldText, string newText)
    {
        _id = id;
        _oldText = oldText;
        _newText = newText;
    }

    public void Execute(List<PdfAnnotationItem> items)
    {
        var item = items.FirstOrDefault(x => x.Id == _id);
        if (item != null) item.Text = _newText;
    }

    public void Undo(List<PdfAnnotationItem> items)
    {
        var item = items.FirstOrDefault(x => x.Id == _id);
        if (item != null) item.Text = _oldText;
    }
}

internal sealed class ChangeAnnotationColorCommand : IAnnotationCommand
{
    private readonly Guid _id;
    private readonly Color _oldStroke;
    private readonly Color _newStroke;
    private readonly Color _oldFill;
    private readonly Color _newFill;
    public string Description => "Đổi màu chú thích";

    public ChangeAnnotationColorCommand(Guid id, Color oldStroke, Color newStroke, Color oldFill, Color newFill)
    {
        _id = id;
        _oldStroke = oldStroke;
        _newStroke = newStroke;
        _oldFill = oldFill;
        _newFill = newFill;
    }

    public void Execute(List<PdfAnnotationItem> items)
    {
        var item = items.FirstOrDefault(x => x.Id == _id);
        if (item == null) return;
        item.StrokeColor = _newStroke;
        item.FillColor = _newFill;
    }

    public void Undo(List<PdfAnnotationItem> items)
    {
        var item = items.FirstOrDefault(x => x.Id == _id);
        if (item == null) return;
        item.StrokeColor = _oldStroke;
        item.FillColor = _oldFill;
    }
}

internal sealed class RotateAnnotationCommand : IAnnotationCommand
{
    private readonly Guid _id;
    private readonly float _oldDeg;
    private readonly float _newDeg;
    public string Description => "Xoay chú thích";

    public RotateAnnotationCommand(Guid id, float oldDeg, float newDeg)
    {
        _id = id;
        _oldDeg = oldDeg;
        _newDeg = newDeg;
    }

    public void Execute(List<PdfAnnotationItem> items)
    {
        var item = items.FirstOrDefault(x => x.Id == _id);
        if (item != null) item.RotationDeg = _newDeg;
    }

    public void Undo(List<PdfAnnotationItem> items)
    {
        var item = items.FirstOrDefault(x => x.Id == _id);
        if (item != null) item.RotationDeg = _oldDeg;
    }
}

internal sealed class AnnotationCommandManager
{
    private readonly Stack<IAnnotationCommand> _undoStack = new();
    private readonly Stack<IAnnotationCommand> _redoStack = new();

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public string? NextUndoDescription => _undoStack.Count > 0 ? _undoStack.Peek().Description : null;
    public string? NextRedoDescription => _redoStack.Count > 0 ? _redoStack.Peek().Description : null;

    public void Execute(IAnnotationCommand cmd, List<PdfAnnotationItem> items)
    {
        cmd.Execute(items);
        _undoStack.Push(cmd);
        _redoStack.Clear();
    }

    public bool Undo(List<PdfAnnotationItem> items)
    {
        if (_undoStack.Count == 0) return false;
        var cmd = _undoStack.Pop();
        cmd.Undo(items);
        _redoStack.Push(cmd);
        return true;
    }

    public bool Redo(List<PdfAnnotationItem> items)
    {
        if (_redoStack.Count == 0) return false;
        var cmd = _redoStack.Pop();
        cmd.Execute(items);
        _undoStack.Push(cmd);
        return true;
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
    }
}

internal static class StrokeSmoother
{
    /// <summary>
    /// Builds a smooth GraphicsPath from points using Catmull-Rom / cardinal spline interpolation.
    /// </summary>
    public static GraphicsPath BuildSmoothPath(IReadOnlyList<PointF> pts)
    {
        var path = new GraphicsPath();
        if (pts.Count == 0) return path;
        if (pts.Count == 1)
        {
            path.AddEllipse(pts[0].X - 0.5f, pts[0].Y - 0.5f, 1f, 1f);
            return path;
        }
        if (pts.Count == 2)
        {
            path.AddLine(pts[0], pts[1]);
            return path;
        }
        path.AddCurve(pts.ToArray(), 0.45f);
        return path;
    }

    /// <summary>
    /// Samples Catmull-Rom spline into dense polyline points for PDFsharp XGraphics rendering.
    /// </summary>
    public static List<PointF> SampleCatmullRom(IReadOnlyList<PointF> pts, int subdivisionsPerSegment = 6)
    {
        var result = new List<PointF>();
        if (pts.Count < 2)
        {
            result.AddRange(pts);
            return result;
        }
        if (pts.Count == 2)
        {
            result.Add(pts[0]);
            result.Add(pts[1]);
            return result;
        }

        for (int i = 0; i < pts.Count - 1; i++)
        {
            var p0 = pts[Math.Max(0, i - 1)];
            var p1 = pts[i];
            var p2 = pts[i + 1];
            var p3 = pts[Math.Min(pts.Count - 1, i + 2)];

            for (int step = 0; step < subdivisionsPerSegment; step++)
            {
                float t = step / (float)subdivisionsPerSegment;
                float t2 = t * t;
                float t3 = t2 * t;

                float x = 0.5f * ((2f * p1.X) +
                    (-p0.X + p2.X) * t +
                    (2f * p0.X - 5f * p1.X + 4f * p2.X - p3.X) * t2 +
                    (-p0.X + 3f * p1.X - 3f * p2.X + p3.X) * t3);
                float y = 0.5f * ((2f * p1.Y) +
                    (-p0.Y + p2.Y) * t +
                    (2f * p0.Y - 5f * p1.Y + 4f * p2.Y - p3.Y) * t2 +
                    (-p0.Y + 3f * p1.Y - 3f * p2.Y + p3.Y) * t3);
                result.Add(new PointF(x, y));
            }
        }
        result.Add(pts[^1]);
        return result;
    }
}

internal sealed class SignatureTemplate
{
    public string Name { get; set; } = "Chữ ký";
    public int ColorArgb { get; set; } = Color.FromArgb(29, 78, 216).ToArgb();
    public float StrokeWidth { get; set; } = 2.6f;
    public List<List<float[]>> Strokes { get; set; } = new(); // normalized 0..1 within signature pad

    public List<List<PointF>> ToPointStrokes() =>
        Strokes.Select(s => s.Select(p => new PointF(p[0], p[1])).ToList()).ToList();

    public static SignatureTemplate FromPointStrokes(string name, Color color, float strokeWidth, IEnumerable<List<PointF>> strokes) => new()
    {
        Name = name,
        ColorArgb = color.ToArgb(),
        StrokeWidth = strokeWidth,
        Strokes = strokes.Where(s => s.Count > 0)
            .Select(s => s.Select(p => new[] { p.X, p.Y }).ToList())
            .ToList(),
    };
}

internal static class SignatureTemplateStore
{
    private static readonly string FolderPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PdfLiteTool",
        "signatures");

    public static List<(string FilePath, SignatureTemplate Template)> LoadAll()
    {
        var list = new List<(string, SignatureTemplate)>();
        try
        {
            if (!Directory.Exists(FolderPath)) return list;
            foreach (var file in Directory.GetFiles(FolderPath, "*.json").OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var tpl = JsonSerializer.Deserialize<SignatureTemplate>(json);
                    if (tpl != null && tpl.Strokes.Count > 0)
                        list.Add((file, tpl));
                }
                catch { }
            }
        }
        catch { }
        return list;
    }

    public static string Save(SignatureTemplate template)
    {
        Directory.CreateDirectory(FolderPath);
        string safeName = string.Join("_", template.Name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "signature";
        string path = Path.Combine(FolderPath, $"{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(template, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    public static void Delete(string filePath)
    {
        try { if (File.Exists(filePath)) File.Delete(filePath); } catch { }
    }
}

internal static class AnnotationImageHelper
{
    public static byte[] LoadStampAsPng(string filePath, bool removeWhiteBg, int whiteThreshold = 212)
    {
        using var src = Cv2.ImRead(filePath, ImreadModes.Unchanged);
        if (src.Empty()) throw new InvalidOperationException("Không đọc được tệp ảnh.");

        using var bgra = new Mat();
        if (src.Channels() == 4)
            src.CopyTo(bgra);
        else if (src.Channels() == 3)
            Cv2.CvtColor(src, bgra, ColorConversionCodes.BGR2BGRA);
        else
            Cv2.CvtColor(src, bgra, ColorConversionCodes.GRAY2BGRA);

        if (removeWhiteBg)
        {
            int rows = bgra.Rows;
            int cols = bgra.Cols;
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < cols; x++)
                {
                    var px = bgra.At<Vec4b>(y, x);
                    int minC = Math.Min(px.Item0, Math.Min(px.Item1, px.Item2));
                    int maxC = Math.Max(px.Item0, Math.Max(px.Item1, px.Item2));
                    if (minC >= whiteThreshold && (maxC - minC) <= 35)
                    {
                        bgra.Set(y, x, new Vec4b(px.Item0, px.Item1, px.Item2, 0));
                    }
                    else if (minC >= whiteThreshold - 22 && (maxC - minC) <= 40)
                    {
                        byte alpha = (byte)Math.Clamp((whiteThreshold - minC) * 11, 0, 255);
                        bgra.Set(y, x, new Vec4b(px.Item0, px.Item1, px.Item2, Math.Min(px.Item3, alpha)));
                    }
                }
            }
        }

        Cv2.ImEncode(".png", bgra, out var bytes);
        return bytes;
    }

    public static void ApplyRedactEffect(Image targetBitmap, RectangleF normRect, RedactStyle style)
    {
        int x = Math.Clamp((int)Math.Round(normRect.X * targetBitmap.Width), 0, targetBitmap.Width - 1);
        int y = Math.Clamp((int)Math.Round(normRect.Y * targetBitmap.Height), 0, targetBitmap.Height - 1);
        int w = Math.Clamp((int)Math.Round(normRect.Width * targetBitmap.Width), 1, targetBitmap.Width - x);
        int h = Math.Clamp((int)Math.Round(normRect.Height * targetBitmap.Height), 1, targetBitmap.Height - y);

        if (style == RedactStyle.BlackBox)
        {
            using var g = Graphics.FromImage(targetBitmap);
            g.FillRectangle(Brushes.Black, x, y, w, h);
            return;
        }

        using var crop = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var cg = Graphics.FromImage(crop))
        {
            cg.DrawImage(targetBitmap, new Rectangle(0, 0, w, h), new Rectangle(x, y, w, h), GraphicsUnit.Pixel);
        }

        using var msIn = new MemoryStream();
        crop.Save(msIn, ImageFormat.Png);
        using var mat = Cv2.ImDecode(msIn.ToArray(), ImreadModes.Color);
        if (mat.Empty()) return;

        using var processed = new Mat();
        if (style == RedactStyle.GaussianBlur)
        {
            int k = Math.Max(15, ((Math.Min(w, h) / 4) | 1));
            Cv2.GaussianBlur(mat, processed, new OpenCvSharp.Size(k, k), 0);
        }
        else // Pixelate
        {
            int block = Math.Max(6, Math.Min(w, h) / 10);
            int smallW = Math.Max(2, w / block);
            int smallH = Math.Max(2, h / block);
            using var small = new Mat();
            Cv2.Resize(mat, small, new OpenCvSharp.Size(smallW, smallH), 0, 0, InterpolationFlags.Area);
            Cv2.Resize(small, processed, new OpenCvSharp.Size(w, h), 0, 0, InterpolationFlags.Nearest);
        }

        Cv2.ImEncode(".png", processed, out var outBytes);
        using var msOut = new MemoryStream(outBytes);
        using var outBmp = new Bitmap(msOut);
        using var gOut = Graphics.FromImage(targetBitmap);
        gOut.DrawImage(outBmp, x, y, w, h);
    }
}

internal sealed class AnnotationDto
{
    public int PageNumber { get; set; }
    public AnnotationKind Kind { get; set; }
    public float[] Bounds { get; set; } = new float[4];
    public List<float[]> Points { get; set; } = new();
    public List<List<float[]>> Strokes { get; set; } = new();
    public string Text { get; set; } = "";
    public string FontName { get; set; } = "Segoe UI";
    public float FontSize { get; set; } = 13f;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public int StrokeArgb { get; set; }
    public int FillArgb { get; set; }
    public int FillOpacity { get; set; }
    public float StrokeWidth { get; set; }
    public float RotationDeg { get; set; }
    public int ItemOpacity { get; set; } = 255;
    public bool IsLocked { get; set; }
    public string? ImageBase64 { get; set; }
}

internal static class AnnotationSerializer
{
    public static void SaveToFile(string path, IEnumerable<PdfAnnotationItem> items)
    {
        var dtos = items.Select(a => new AnnotationDto
        {
            PageNumber = a.PageNumber,
            Kind = a.Kind,
            Bounds = new[] { a.Bounds.X, a.Bounds.Y, a.Bounds.Width, a.Bounds.Height },
            Points = a.Points.Select(p => new[] { p.X, p.Y }).ToList(),
            Strokes = a.Strokes.Select(s => s.Select(p => new[] { p.X, p.Y }).ToList()).ToList(),
            Text = a.Text,
            FontName = a.FontName,
            FontSize = a.FontSize,
            Bold = a.Bold,
            Italic = a.Italic,
            StrokeArgb = a.StrokeColor.ToArgb(),
            FillArgb = a.FillColor.ToArgb(),
            FillOpacity = a.FillOpacity,
            StrokeWidth = a.StrokeWidth,
            RotationDeg = a.RotationDeg,
            ItemOpacity = a.ItemOpacity,
            IsLocked = a.IsLocked,
            ImageBase64 = a.ImageBytes != null ? Convert.ToBase64String(a.ImageBytes) : null,
        }).ToList();

        File.WriteAllText(path, JsonSerializer.Serialize(dtos, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static List<PdfAnnotationItem> LoadFromFile(string path)
    {
        var json = File.ReadAllText(path);
        var dtos = JsonSerializer.Deserialize<List<AnnotationDto>>(json) ?? new();
        return dtos.Select(d => new PdfAnnotationItem
        {
            PageNumber = d.PageNumber,
            Kind = d.Kind,
            Bounds = d.Bounds.Length == 4 ? new RectangleF(d.Bounds[0], d.Bounds[1], d.Bounds[2], d.Bounds[3]) : RectangleF.Empty,
            Points = d.Points.Select(p => new PointF(p[0], p[1])).ToList(),
            Strokes = d.Strokes.Select(s => s.Select(p => new PointF(p[0], p[1])).ToList()).ToList(),
            Text = d.Text,
            FontName = d.FontName,
            FontSize = d.FontSize,
            Bold = d.Bold,
            Italic = d.Italic,
            StrokeColor = Color.FromArgb(d.StrokeArgb),
            FillColor = Color.FromArgb(d.FillArgb),
            FillOpacity = d.FillOpacity,
            StrokeWidth = d.StrokeWidth,
            RotationDeg = d.RotationDeg,
            ItemOpacity = d.ItemOpacity <= 0 ? 255 : d.ItemOpacity,
            IsLocked = d.IsLocked,
            ImageBytes = !string.IsNullOrEmpty(d.ImageBase64) ? Convert.FromBase64String(d.ImageBase64) : null,
        }).ToList();
    }
}

internal sealed class CustomStampPreset
{
    public string Text { get; set; } = "ĐÃ KIỂM TRA";
    public int ColorArgb { get; set; } = Color.FromArgb(220, 38, 38).ToArgb();
    public bool IncludeDate { get; set; } = true;
}

internal static class CustomStampStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PdfLiteTool",
        "custom_stamps.json");

    public static List<CustomStampPreset> LoadAll()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var list = JsonSerializer.Deserialize<List<CustomStampPreset>>(File.ReadAllText(FilePath));
                if (list != null && list.Count > 0) return list;
            }
        }
        catch { }

        return new List<CustomStampPreset>
        {
            new() { Text = "ĐÃ KIỂM TRA", ColorArgb = Color.FromArgb(220, 38, 38).ToArgb(), IncludeDate = true },
            new() { Text = "ĐÃ DUYỆT CHI", ColorArgb = Color.FromArgb(22, 163, 74).ToArgb(), IncludeDate = true },
            new() { Text = "SAO Y BẢN CHÍNH", ColorArgb = Color.FromArgb(37, 99, 235).ToArgb(), IncludeDate = false },
        };
    }

    public static void SaveAll(List<CustomStampPreset> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

internal static class AnnotationDraftStore
{
    private static readonly string DraftFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PdfLiteTool",
        "drafts");

    private static string GetDraftPath(string pdfPath)
    {
        var norm = Path.GetFullPath(pdfPath).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(norm)))[..16];
        return Path.Combine(DraftFolder, $"{hash}.pdfann.json");
    }

    public static void SaveDraft(string? pdfPath, IReadOnlyList<PdfAnnotationItem> items)
    {
        if (string.IsNullOrWhiteSpace(pdfPath)) return;
        try
        {
            string draftPath = GetDraftPath(pdfPath);
            if (items.Count == 0)
            {
                if (File.Exists(draftPath)) File.Delete(draftPath);
                return;
            }
            Directory.CreateDirectory(DraftFolder);
            AnnotationSerializer.SaveToFile(draftPath, items);
        }
        catch { }
    }

    public static List<PdfAnnotationItem> LoadDraft(string? pdfPath)
    {
        if (string.IsNullOrWhiteSpace(pdfPath)) return new();
        try
        {
            string draftPath = GetDraftPath(pdfPath);
            if (!File.Exists(draftPath)) return new();
            return AnnotationSerializer.LoadFromFile(draftPath);
        }
        catch
        {
            return new();
        }
    }

    public static void DeleteDraft(string? pdfPath)
    {
        if (string.IsNullOrWhiteSpace(pdfPath)) return;
        try
        {
            string draftPath = GetDraftPath(pdfPath);
            if (File.Exists(draftPath)) File.Delete(draftPath);
        }
        catch { }
    }
}

internal static class TextSnippetStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PdfLiteTool",
        "text_snippets.json");

    public static List<string> LoadAll()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath));
                if (list != null && list.Count > 0) return list;
            }
        }
        catch { }

        return new List<string>
        {
            "Nguyễn Văn A",
            "MST: 0123456789",
            "Giám đốc",
            "Đã đối chiếu bản gốc",
        };
    }

    public static void SaveAll(List<string> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
