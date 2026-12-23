using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PdfLiteTool;

internal enum TtsReadingFilter
{
    FullText,
    SkimFirstSentence,
    HighlightsOnly,
}

internal sealed class TtsSentence
{
    public int Index { get; set; }
    public int PageNumber { get; set; } // 1-based
    public string RawText { get; set; } = "";
    public string SpokenText { get; set; } = "";
    public string LanguageCode { get; set; } = "vi-VN"; // "vi-VN" or "en-US"
    public bool IsDialogue { get; set; }
    public bool IsParagraphStart { get; set; }
}

internal sealed class TtsOptions
{
    public bool SkipHeaderFooter { get; set; } = true;
    public bool SkipFootnotes { get; set; } = true;
    public bool AutoDetectLanguage { get; set; } = true;
    public bool NormalizeText { get; set; } = true;
    public bool MultiColumnOrder { get; set; } = true;
    public bool MultiVoiceDialogue { get; set; } = false;
    public bool PageTurnChime { get; set; } = false;
    public TtsReadingFilter ReadingFilter { get; set; } = TtsReadingFilter.FullText;
    public int ExcludeTopPercent { get; set; } = 0; // 0..25%
    public int ExcludeBottomPercent { get; set; } = 0; // 0..25%
    public int PitchPercent { get; set; } = 0; // -15..+15
    public int SentencePauseMs { get; set; } = 120; // 0..1200ms
    public string PreferredVoiceMode { get; set; } = "Hybrid"; // "Hybrid", "Offline"
    public string VietnameseVoice { get; set; } = "vi-VN-HoaiMyNeural";
    public string VietnameseDialogueVoice { get; set; } = "vi-VN-NamMinhNeural";
    public string EnglishVoice { get; set; } = "en-US-AriaNeural";
    public string EnglishDialogueVoice { get; set; } = "en-US-GuyNeural";
    public float Rate { get; set; } = 1.0f; // 0.8 .. 2.0
}

internal static class TtsTextProcessor
{
    private static readonly string DictionaryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "tts_dict.json");

    private static Dictionary<string, string>? _customDict;

    private static readonly Dictionary<string, string> DefaultAbbreviations = new(StringComparer.Ordinal)
    {
        ["TP.HCM"] = "Thành phố Hồ Chí Minh",
        ["TPHCM"] = "Thành phố Hồ Chí Minh",
        ["TP."] = "Thành phố ",
        ["UBND"] = "Ủy ban nhân dân",
        ["HĐND"] = "Hội đồng nhân dân",
        ["PGS.TS"] = "Phó giáo sư tiến sĩ",
        ["GS.TS"] = "Giáo sư tiến sĩ",
        ["TS."] = "Tiến sĩ ",
        ["ThS."] = "Thạc sĩ ",
        ["VNĐ"] = "việt nam đồng",
        ["USD"] = "đô la Mỹ",
        ["vd:"] = "ví dụ:",
        ["VD:"] = "Ví dụ:",
    };

    public static Dictionary<string, string> LoadCustomDictionary()
    {
        if (_customDict != null) return _customDict;
        try
        {
            if (File.Exists(DictionaryPath))
            {
                var json = File.ReadAllText(DictionaryPath);
                var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (data != null)
                {
                    _customDict = new Dictionary<string, string>(data, StringComparer.Ordinal);
                    return _customDict;
                }
            }
        }
        catch
        {
            // Ignore corrupted dictionary
        }
        _customDict = new Dictionary<string, string>(StringComparer.Ordinal);
        return _customDict;
    }

    public static void SaveCustomDictionary(Dictionary<string, string> dict)
    {
        _customDict = new Dictionary<string, string>(dict, StringComparer.Ordinal);
        try
        {
            var dir = Path.GetDirectoryName(DictionaryPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(DictionaryPath, JsonSerializer.Serialize(_customDict, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Best effort
        }
    }

    public static List<TtsSentence> ExtractSentences(string rawPageText, int pageNumber, TtsOptions options)
    {
        var result = new List<TtsSentence>();
        if (string.IsNullOrWhiteSpace(rawPageText)) return result;

        var lines = rawPageText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select(l => l.Trim())
            .ToList();

        // 1. Lọc bỏ Header / Footer / Số trang ở đầu và cuối trang
        if (options.SkipHeaderFooter && lines.Count > 3)
        {
            if (IsPageNumberOrShortHeader(lines[0])) lines.RemoveAt(0);
            if (lines.Count > 2 && IsPageNumberOrShortHeader(lines[^1])) lines.RemoveAt(lines.Count - 1);
        }

        // 1b. Sắp xếp lại thứ tự 2 cột nếu phát hiện nhiều dòng có khoảng trống cột lớn
        if (options.MultiColumnOrder)
        {
            lines = ReorderTwoColumnLines(lines);
        }

        // 2. Nối các dòng bị ngắt cứng giữa câu
        var merged = new StringBuilder();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                if (merged.Length > 0 && merged[^1] != '\n') merged.Append('\n');
                continue;
            }
            if (options.SkipHeaderFooter && IsStandalonePageNumber(line)) continue;

            if (merged.Length == 0 || merged[^1] == '\n')
            {
                merged.Append(line);
            }
            else
            {
                char prev = merged[^1];
                if (prev == '-')
                {
                    merged.Length -= 1;
                    merged.Append(line);
                }
                else if (prev == '.' || prev == '!' || prev == '?' || prev == ':' || prev == ';')
                {
                    merged.Append(' ').Append(line);
                }
                else
                {
                    merged.Append(' ').Append(line);
                }
            }
        }

        // 3. Tách câu giữ nguyên RawText để Karaoke Search khớp với PDF
        var blocks = merged.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        int idx = 0;
        foreach (var block in blocks)
        {
            var rawSentences = Regex.Split(block.Trim(), @"(?<=[\.\!\?\;\…])\s+");
            bool firstInBlock = true;
            foreach (var raw in rawSentences)
            {
                var trimmed = raw.Trim();
                if (trimmed.Length < 2) continue;

                if (options.ReadingFilter == TtsReadingFilter.SkimFirstSentence && !firstInBlock)
                {
                    continue;
                }

                string spoken = CleanForSpeech(trimmed, options);
                if (string.IsNullOrWhiteSpace(spoken)) continue;

                string lang = options.AutoDetectLanguage ? DetectLanguage(spoken) : "vi-VN";
                bool isDialogue = options.MultiVoiceDialogue && IsDialogueSentence(trimmed);
                result.Add(new TtsSentence
                {
                    Index = idx++,
                    PageNumber = pageNumber,
                    RawText = trimmed,
                    SpokenText = spoken,
                    LanguageCode = lang,
                    IsDialogue = isDialogue,
                    IsParagraphStart = firstInBlock,
                });
                firstInBlock = false;
            }
        }

        return result;
    }

    private static bool IsStandalonePageNumber(string line)
        => Regex.IsMatch(line, @"^(Trang\s*)?\d{1,4}(\s*/\s*\d{1,4})?$", RegexOptions.IgnoreCase);

    private static bool IsPageNumberOrShortHeader(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return true;
        if (IsStandalonePageNumber(line)) return true;
        if (line.Length <= 45 && !line.EndsWith('.') && Regex.IsMatch(line, @"^\d+\s*\||\|\s*\d+$")) return true;
        return false;
    }

    private static string CleanForSpeech(string text, TtsOptions options)
    {
        string s = text;

        if (options.SkipFootnotes)
        {
            s = Regex.Replace(s, @"\[\d{1,3}\]", "");
        }

        if (options.NormalizeText)
        {
            // Bảng số liệu nhiều cột (tab hoặc 3+ khoảng trắng liên tiếp) -> ngăn cách bằng dấu phẩy để đọc rõ ràng
            if (Regex.IsMatch(s, @"(\t|\s{3,})"))
            {
                s = Regex.Replace(s, @"(\t|\s{3,})+", ", ");
            }
            // Rút gọn URL
            s = Regex.Replace(s, @"https?://[^\s\)\]]+", " liên kết web ");
            // Ngày tháng dd/MM/yyyy -> ngày dd tháng MM năm yyyy
            s = Regex.Replace(s, @"\b(\d{1,2})/(\d{1,2})/(\d{4})\b", "ngày $1 tháng $2 năm $3");
            // Tiền tệ 150.000đ -> 150000 đồng
            s = Regex.Replace(s, @"(\d[\d\.]*)\s*(đ|VNĐ)\b", m =>
            {
                var num = m.Groups[1].Value.Replace(".", "");
                return $"{num} đồng";
            });

            foreach (var kv in DefaultAbbreviations)
            {
                s = s.Replace(kv.Key, kv.Value);
            }

            var custom = LoadCustomDictionary();
            foreach (var kv in custom)
            {
                if (!string.IsNullOrEmpty(kv.Key))
                {
                    s = s.Replace(kv.Key, kv.Value);
                }
            }
        }

        s = Regex.Replace(s, @"\s{2,}", " ").Trim();
        return s;
    }

    public static string DetectLanguage(string text)
    {
        const string viChars = "àáảãạăằắẳẵặâầấẩẫậèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵđ" +
                               "ÀÁẢÃẠĂẰẮẲẴẶÂẦẤẨẪẬÈÉẺẼẸÊỀẾỂỄỆÌÍỈĨỊÒÓỎÕỌÔỒỐỔỖỘƠỜỚỞỠỢÙÚỦŨỤƯỪỨỬỮỰỲÝỶỸỴĐ";
        int letters = 0;
        int viCount = 0;
        foreach (char c in text)
        {
            if (char.IsLetter(c))
            {
                letters++;
                if (viChars.IndexOf(c) >= 0) viCount++;
            }
        }
        if (letters == 0) return "vi-VN";
        return viCount >= 1 ? "vi-VN" : "en-US";
    }

    private static bool IsDialogueSentence(string raw)
    {
        if (raw.StartsWith('"') || raw.StartsWith('“') || raw.StartsWith('«')) return true;
        if (raw.StartsWith("- ") || raw.StartsWith("– ") || raw.StartsWith("— ")) return true;
        return false;
    }

    private static List<string> ReorderTwoColumnLines(List<string> lines)
    {
        var splitPairs = new List<(int LineIdx, string Left, string Right)>();
        for (int i = 0; i < lines.Count; i++)
        {
            var m = Regex.Match(lines[i], @"^(.{12,}?)\s{5,}(.{10,})$");
            if (m.Success)
            {
                splitPairs.Add((i, m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim()));
            }
        }
        if (splitPairs.Count < 4) return lines;

        var leftCol = new List<string>();
        var rightCol = new List<string>();
        var pairMap = splitPairs.ToDictionary(p => p.LineIdx, p => (p.Left, p.Right));
        for (int i = 0; i < lines.Count; i++)
        {
            if (pairMap.TryGetValue(i, out var p))
            {
                leftCol.Add(p.Left);
                rightCol.Add(p.Right);
            }
            else
            {
                leftCol.Add(lines[i]);
            }
        }
        leftCol.AddRange(rightCol);
        return leftCol;
    }
}
