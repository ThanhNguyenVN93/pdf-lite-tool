using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfLiteTool;

/// <summary>
/// Tạo tệp Excel (.xlsx) chuẩn OpenXML không phụ thuộc thư viện ngoài.
/// Hỗ trợ nhiều worksheet, tiêu đề in đậm, viền ô mỏng và tự căn độ rộng cột.
/// </summary>
internal static class XlsxWriter
{
    public sealed record SheetData(string Name, List<List<string>> Rows, bool FirstRowIsHeader = true);

    public static void Save(string filePath, IReadOnlyList<SheetData> sheets)
    {
        if (sheets.Count == 0)
            throw new ArgumentException("Cần ít nhất một bảng dữ liệu để xuất Excel.", nameof(sheets));

        if (File.Exists(filePath)) File.Delete(filePath);

        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalizedSheets = new List<(string Name, SheetData Data)>(sheets.Count);
        for (int i = 0; i < sheets.Count; i++)
        {
            string safeName = SanitizeSheetName(sheets[i].Name, i + 1, usedNames);
            normalizedSheets.Add((safeName, sheets[i]));
        }

        WriteEntry(zip, "[Content_Types].xml", BuildContentTypes(normalizedSheets.Count));
        WriteEntry(zip, "_rels/.rels", BuildRootRels());
        WriteEntry(zip, "xl/workbook.xml", BuildWorkbook(normalizedSheets));
        WriteEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRels(normalizedSheets.Count));
        WriteEntry(zip, "xl/styles.xml", BuildStyles());

        for (int i = 0; i < normalizedSheets.Count; i++)
        {
            WriteEntry(zip, $"xl/worksheets/sheet{i + 1}.xml", BuildWorksheet(normalizedSheets[i].Data));
        }
    }

    private static string SanitizeSheetName(string rawName, int index, HashSet<string> used)
    {
        string cleaned = Regex.Replace(rawName ?? $"Bang_{index}", @"[:\\/?*\[\]]", "_").Trim();
        if (string.IsNullOrEmpty(cleaned)) cleaned = $"Bang_{index}";
        if (cleaned.Length > 31) cleaned = cleaned[..31];

        string candidate = cleaned;
        int suffix = 2;
        while (!used.Add(candidate))
        {
            string tag = $"_{suffix++}";
            int maxBase = Math.Max(1, 31 - tag.Length);
            candidate = (cleaned.Length > maxBase ? cleaned[..maxBase] : cleaned) + tag;
        }
        return candidate;
    }

    private static void WriteEntry(ZipArchive zip, string path, string xml)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(xml);
    }

    private static string BuildContentTypes(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
        sb.AppendLine(@"<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">");
        sb.AppendLine(@"  <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>");
        sb.AppendLine(@"  <Default Extension=""xml"" ContentType=""application/xml""/>");
        sb.AppendLine(@"  <Override PartName=""/xl/workbook.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml""/>");
        sb.AppendLine(@"  <Override PartName=""/xl/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml""/>");
        for (int i = 1; i <= sheetCount; i++)
        {
            sb.AppendLine($@"  <Override PartName=""/xl/worksheets/sheet{i}.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml""/>");
        }
        sb.AppendLine(@"</Types>");
        return sb.ToString();
    }

    private static string BuildRootRels() =>
        @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""xl/workbook.xml""/>
</Relationships>";

    private static string BuildWorkbook(List<(string Name, SheetData Data)> sheets)
    {
        var sb = new StringBuilder();
        sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
        sb.AppendLine(@"<workbook xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"">");
        sb.AppendLine(@"  <sheets>");
        for (int i = 0; i < sheets.Count; i++)
        {
            string escaped = SecurityElement.Escape(sheets[i].Name) ?? $"Bang_{i + 1}";
            sb.AppendLine($@"    <sheet name=""{escaped}"" sheetId=""{i + 1}"" r:id=""rId{i + 1}""/>");
        }
        sb.AppendLine(@"  </sheets>");
        sb.AppendLine(@"</workbook>");
        return sb.ToString();
    }

    private static string BuildWorkbookRels(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
        sb.AppendLine(@"<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">");
        for (int i = 1; i <= sheetCount; i++)
        {
            sb.AppendLine($@"  <Relationship Id=""rId{i}"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"" Target=""worksheets/sheet{i}.xml""/>");
        }
        sb.AppendLine($@"  <Relationship Id=""rId{sheetCount + 1}"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"" Target=""styles.xml""/>");
        sb.AppendLine(@"</Relationships>");
        return sb.ToString();
    }

    private static string BuildStyles() =>
        @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<styleSheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">
  <fonts count=""2"">
    <font><sz val=""11""/><name val=""Calibri""/></font>
    <font><b/><sz val=""11""/><color rgb=""FF1E293B""/><name val=""Calibri""/></font>
  </fonts>
  <fills count=""3"">
    <fill><patternFill patternType=""none""/></fill>
    <fill><patternFill patternType=""gray125""/></fill>
    <fill><patternFill patternType=""solid""><fgColor rgb=""FFE2E8F0""/></patternFill></fill>
  </fills>
  <borders count=""2"">
    <border><left/><right/><top/><bottom/><diagonal/></border>
    <border>
      <left style=""thin""><color rgb=""FFCBD5E1""/></left>
      <right style=""thin""><color rgb=""FFCBD5E1""/></right>
      <top style=""thin""><color rgb=""FFCBD5E1""/></top>
      <bottom style=""thin""><color rgb=""FFCBD5E1""/></bottom>
      <diagonal/>
    </border>
  </borders>
  <cellStyleXfs count=""1""><xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0""/></cellStyleXfs>
  <cellXfs count=""3"">
    <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0"" xfId=""0""/>
    <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""1"" xfId=""0"" applyBorder=""1"" applyAlignment=""1""><alignment vertical=""center"" wrapText=""1""/></xf>
    <xf numFmtId=""0"" fontId=""1"" fillId=""2"" borderId=""1"" xfId=""0"" applyFont=""1"" applyFill=""1"" applyBorder=""1"" applyAlignment=""1""><alignment vertical=""center"" wrapText=""1""/></xf>
  </cellXfs>
</styleSheet>";

    private static string BuildWorksheet(SheetData sheet)
    {
        int maxCols = 1;
        foreach (var row in sheet.Rows)
        {
            if (row.Count > maxCols) maxCols = row.Count;
        }

        var colWidths = new double[maxCols];
        for (int c = 0; c < maxCols; c++) colWidths[c] = 12;

        foreach (var row in sheet.Rows)
        {
            for (int c = 0; c < row.Count; c++)
            {
                int len = (row[c] ?? "").Split('\n').Max(l => l.Length);
                colWidths[c] = Math.Clamp(Math.Max(colWidths[c], len + 4), 10, 48);
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
        sb.AppendLine(@"<worksheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">");
        sb.AppendLine(@"  <cols>");
        for (int c = 0; c < maxCols; c++)
        {
            sb.AppendLine($@"    <col min=""{c + 1}"" max=""{c + 1}"" width=""{colWidths[c].ToString("0.0", CultureInfo.InvariantCulture)}"" customWidth=""1""/>");
        }
        sb.AppendLine(@"  </cols>");
        sb.AppendLine(@"  <sheetData>");

        for (int r = 0; r < sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r];
            int rowNum = r + 1;
            int styleIdx = (r == 0 && sheet.FirstRowIsHeader) ? 2 : 1;
            sb.AppendLine($@"    <row r=""{rowNum}"">");
            for (int c = 0; c < row.Count; c++)
            {
                string cellRef = ColumnName(c) + rowNum;
                string val = SanitizeXmlText(row[c] ?? "");
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double numVal)
                    && !val.StartsWith("0", StringComparison.Ordinal) || val == "0")
                {
                    if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out numVal) && double.IsFinite(numVal))
                    {
                        sb.AppendLine($@"      <c r=""{cellRef}"" s=""{styleIdx}""><v>{numVal.ToString(CultureInfo.InvariantCulture)}</v></c>");
                        continue;
                    }
                }
                string escaped = SecurityElement.Escape(val) ?? "";
                sb.AppendLine($@"      <c r=""{cellRef}"" t=""inlineStr"" s=""{styleIdx}""><is><t xml:space=""preserve"">{escaped}</t></is></c>");
            }
            sb.AppendLine(@"    </row>");
        }

        sb.AppendLine(@"  </sheetData>");
        sb.AppendLine(@"</worksheet>");
        return sb.ToString();
    }

    private static string ColumnName(int zeroBasedIndex)
    {
        int dividend = zeroBasedIndex + 1;
        var sb = new StringBuilder();
        while (dividend > 0)
        {
            int modulo = (dividend - 1) % 26;
            sb.Insert(0, (char)('A' + modulo));
            dividend = (dividend - modulo) / 26;
        }
        return sb.ToString();
    }

    private static string SanitizeXmlText(string input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        var sb = new StringBuilder(input.Length);
        foreach (char ch in input)
        {
            if (ch == '\t' || ch == '\n' || ch == '\r' || (ch >= 0x20 && ch <= 0xD7FF) || (ch >= 0xE000 && ch <= 0xFFFD))
                sb.Append(ch);
        }
        return sb.ToString();
    }
}
