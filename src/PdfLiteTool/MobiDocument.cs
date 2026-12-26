using System.Text;
using System.Text.RegularExpressions;

namespace PdfLiteTool;

/// <summary>
/// Đọc container PalmDB/MOBI (định dạng Kindle .mobi/.prc cũ, "BOOKMOBI").
/// Không hỗ trợ KF8 thuần (.azw3 không kèm phần MOBI6 tương thích ngược) hay DRM.
/// </summary>
public sealed class MobiDocument
{
    private readonly string _path;
    private readonly int[] _recordOffsets;
    private readonly long _fileLength;

    public int NumRecords => _recordOffsets.Length;
    public ushort Compression { get; }
    public uint TextLength { get; }
    public ushort TextRecordCount { get; }
    public ushort EncryptionType { get; }
    public uint TextEncoding { get; }
    public long FirstImageIndex { get; }
    public string? Title { get; }

    private const uint NullIndex = 0xFFFFFFFF;

    private MobiDocument(string path, int[] recordOffsets, long fileLength,
        ushort compression, uint textLength, ushort textRecordCount, ushort encryptionType,
        uint textEncoding, long firstImageIndex, string? title)
    {
        _path = path;
        _recordOffsets = recordOffsets;
        _fileLength = fileLength;
        Compression = compression;
        TextLength = textLength;
        TextRecordCount = textRecordCount;
        EncryptionType = encryptionType;
        TextEncoding = textEncoding;
        FirstImageIndex = firstImageIndex;
    }

    public static MobiDocument Open(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long fileLength = fs.Length;

        var header = new byte[78];
        ReadExact(fs, header, 0, 78);
        ushort numRecords = ReadU16(header, 76);
        if (numRecords == 0) throw new InvalidDataException("Tệp MOBI không có record nào.");

        var recTable = new byte[numRecords * 8];
        ReadExact(fs, recTable, 0, recTable.Length);
        var offsets = new int[numRecords];
        for (int i = 0; i < numRecords; i++)
        {
            offsets[i] = (int)ReadU32(recTable, i * 8);
        }

        int record0Len = (int)(((numRecords > 1 ? offsets[1] : fileLength) - offsets[0]));
        if (record0Len <= 16) throw new InvalidDataException("Record 0 của MOBI quá nhỏ, tệp có thể hỏng.");

        // Đọc trọn record0 (không cắt ở 8KB như trước) vì tên sách đầy đủ (full name)
        // thường nằm sau phần EXTH metadata, có thể vượt quá 8KB với sách nhiều metadata.
        var record0 = new byte[record0Len];
        fs.Seek(offsets[0], SeekOrigin.Begin);
        ReadExact(fs, record0, 0, record0.Length);

        ushort compression = ReadU16(record0, 0);
        uint textLength = ReadU32(record0, 4);
        ushort textRecordCount = ReadU16(record0, 8);
        ushort encryptionType = ReadU16(record0, 12);

        uint textEncoding = 1252;
        long firstImageIndex = NullIndex;
        string? title = null;
        if (record0.Length >= 20 && Encoding.ASCII.GetString(record0, 16, 4) == "MOBI")
        {
            if (record0.Length >= 32) textEncoding = ReadU32(record0, 28);
            if (record0.Length >= 112) firstImageIndex = ReadU32(record0, 108);
            if (record0.Length >= 92)
            {
                uint nameOffset = ReadU32(record0, 84);
                uint nameLength = ReadU32(record0, 88);
                if (nameOffset + nameLength <= record0.Length && nameLength > 0 && nameLength < 1024)
                {
                    try
                    {
                        Encoding titleEnc = textEncoding == 65001 ? Encoding.UTF8 : Encoding.GetEncoding((int)textEncoding);
                        title = titleEnc.GetString(record0, (int)nameOffset, (int)nameLength).Trim();
                    }
                    catch { /* bỏ qua, dùng tên tệp làm tiêu đề */ }
                }
            }
        }

        return new MobiDocument(path, offsets, fileLength, compression, textLength, textRecordCount,
            encryptionType, textEncoding, firstImageIndex, title);
    }

    private byte[] ReadRecord(FileStream fs, int index)
    {
        int start = _recordOffsets[index];
        long end = index + 1 < _recordOffsets.Length ? _recordOffsets[index + 1] : _fileLength;
        int len = (int)Math.Max(0, end - start);
        var buf = new byte[len];
        fs.Seek(start, SeekOrigin.Begin);
        ReadExact(fs, buf, 0, len);
        return buf;
    }

    /// <summary>Trích các record ảnh (JPEG/PNG/GIF/BMP) theo đúng thứ tự xuất hiện trong tệp.</summary>
    public List<byte[]> ExtractImagesInOrder(Action<int, int>? progress = null)
    {
        var images = new List<byte[]>();
        if (FirstImageIndex == NullIndex || FirstImageIndex >= NumRecords) return images;

        using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        int start = (int)FirstImageIndex;
        int total = NumRecords - start;
        for (int i = start; i < NumRecords; i++)
        {
            var data = ReadRecord(fs, i);
            if (LooksLikeImage(data)) images.Add(data);
            if (progress != null && ((i - start) % 25 == 0 || i == NumRecords - 1)) progress(i - start + 1, total);
        }
        return images;
    }

    private static bool LooksLikeImage(byte[] data)
    {
        if (data.Length < 8) return false;
        if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return true; // JPEG
        if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return true; // PNG
        if (data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x38) return true; // GIF
        if (data[0] == 0x42 && data[1] == 0x4D) return true; // BMP
        return false;
    }

    /// <summary>Giải nén text PalmDOC (chỉ hỗ trợ compression 1=none, 2=PalmDOC LZ77) và bỏ thẻ HTML.</summary>
    public string? ExtractPlainText()
    {
        if (Compression != 1 && Compression != 2) return null; // HUFF/CDIC (17480) chưa hỗ trợ
        if (EncryptionType != 0) return null;
        if (TextRecordCount == 0) return null;

        using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var raw = new List<byte>((int)Math.Min(TextLength + 4096, int.MaxValue / 2));
        for (int i = 1; i <= TextRecordCount && i < NumRecords; i++)
        {
            var rec = ReadRecord(fs, i);
            raw.AddRange(Compression == 2 ? DecompressPalmDoc(rec) : rec);
        }

        int take = (int)Math.Min(TextLength, raw.Count);
        var bytes = raw.GetRange(0, take).ToArray();

        Encoding enc;
        try { enc = TextEncoding == 65001 ? Encoding.UTF8 : Encoding.GetEncoding((int)TextEncoding); }
        catch { enc = Encoding.UTF8; }
        string html = enc.GetString(bytes);

        string text = Regex.Replace(html, "<\\s*(br|p|/p|div|/div)[^>]*>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]+>", string.Empty);
        text = System.Net.WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, "[ \\t]+", " ");
        text = Regex.Replace(text, "\\n{3,}", "\n\n");
        return text.Trim();
    }

    /// <summary>
    /// Trích HTML gốc (giữ định dạng/thẻ) để render native trong WebView2, khác với
    /// <see cref="ExtractPlainText"/> vốn bỏ hết thẻ để dàn vào PDF. Ảnh được nhúng thẳng
    /// vào thẻ &lt;img&gt; dạng data URI (thay cho thuộc tính recindex riêng của Mobipocket)
    /// để trang tự chứa, không cần phục vụ ảnh rời qua virtual host.
    /// </summary>
    public string? ExtractHtmlWithImages()
    {
        if (Compression != 1 && Compression != 2) return null; // HUFF/CDIC chưa hỗ trợ
        if (EncryptionType != 0) return null;
        if (TextRecordCount == 0) return null;

        using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var raw = new List<byte>((int)Math.Min(TextLength + 4096, int.MaxValue / 2));
        for (int i = 1; i <= TextRecordCount && i < NumRecords; i++)
        {
            var rec = ReadRecord(fs, i);
            raw.AddRange(Compression == 2 ? DecompressPalmDoc(rec) : rec);
        }

        int take = (int)Math.Min(TextLength, raw.Count);
        var bytes = raw.GetRange(0, take).ToArray();

        Encoding enc;
        try { enc = TextEncoding == 65001 ? Encoding.UTF8 : Encoding.GetEncoding((int)TextEncoding); }
        catch { enc = Encoding.UTF8; }
        string html = enc.GetString(bytes);

        html = Regex.Replace(html, "<img([^>]*?)recindex\\s*=\\s*\"(\\d+)\"([^>]*)>", m =>
        {
            if (!int.TryParse(m.Groups[2].Value, out int recIdx)) return m.Value;
            if (FirstImageIndex == NullIndex) return m.Value;
            long imgRecordIndex = FirstImageIndex + (recIdx - 1);
            if (imgRecordIndex < 0 || imgRecordIndex >= NumRecords) return m.Value;
            byte[] data;
            try { data = ReadRecord(fs, (int)imgRecordIndex); } catch { return m.Value; }
            if (!LooksLikeImage(data)) return m.Value;
            string mime = GuessImageMime(data);
            string b64 = Convert.ToBase64String(data);
            return $"<img{m.Groups[1].Value}src=\"data:{mime};base64,{b64}\"{m.Groups[3].Value}>";
        }, RegexOptions.IgnoreCase);

        return html;
    }

    private static string GuessImageMime(byte[] data)
    {
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return "image/jpeg";
        if (data.Length >= 4 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return "image/png";
        if (data.Length >= 4 && data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x38) return "image/gif";
        if (data.Length >= 2 && data[0] == 0x42 && data[1] == 0x4D) return "image/bmp";
        return "application/octet-stream";
    }

    private static byte[] DecompressPalmDoc(byte[] input)
    {
        var output = new List<byte>(input.Length * 3);
        int i = 0;
        while (i < input.Length)
        {
            byte c = input[i++];
            if (c == 0x00)
            {
                output.Add(c);
            }
            else if (c <= 0x08)
            {
                int n = c;
                for (int j = 0; j < n && i < input.Length; j++) output.Add(input[i++]);
            }
            else if (c <= 0x7F)
            {
                output.Add(c);
            }
            else if (c <= 0xBF)
            {
                if (i >= input.Length) break;
                int c2 = input[i++];
                int packed = ((c & 0x3F) << 8) | c2;
                int distance = packed >> 3;
                int length = (packed & 0x07) + 3;
                int startPos = output.Count - distance;
                if (startPos < 0) break;
                for (int j = 0; j < length; j++) output.Add(output[startPos + j]);
            }
            else
            {
                output.Add((byte)' ');
                output.Add((byte)(c ^ 0x80));
            }
        }
        return output.ToArray();
    }

    private static void ReadExact(FileStream fs, byte[] buf, int offset, int count)
    {
        int read = 0;
        while (read < count)
        {
            int n = fs.Read(buf, offset + read, count - read);
            if (n <= 0) throw new EndOfStreamException("Tệp MOBI kết thúc sớm hơn dự kiến (có thể đã hỏng).");
            read += n;
        }
    }

    private static ushort ReadU16(byte[] b, int off) => (ushort)((b[off] << 8) | b[off + 1]);
    private static uint ReadU32(byte[] b, int off) =>
        ((uint)b[off] << 24) | ((uint)b[off + 1] << 16) | ((uint)b[off + 2] << 8) | b[off + 3];
}
