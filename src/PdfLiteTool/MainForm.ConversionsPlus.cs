using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;
using PdfiumViewer;
using PdfSharp.Drawing;
using Tesseract;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SysImageFormat = System.Drawing.Imaging.ImageFormat;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // Helper dùng chung: trích text trang PDF + tự động OCR nếu cần
    // ---------------------------------------------------------------
    private string ExtractPageTextWithOptionalOcr(
        PdfDocument doc,
        int pageIndex,
        PdfRotation rotation,
        bool autoOcr,
        string tessdataPath,
        string langCode,
        ref TesseractEngine? ocrEngine,
        ref string? tempImg,
        out bool usedOcr,
        bool forceOcr = false)
    {
        usedOcr = false;
        string text = forceOcr ? string.Empty : (doc.GetPdfText(pageIndex)?.Trim() ?? string.Empty);
        bool brokenViet = autoOcr && !forceOcr && !string.IsNullOrWhiteSpace(text) && IsBrokenVietnameseText(text);
        if (!string.IsNullOrWhiteSpace(text) && !brokenViet) return text;
        if (!autoOcr && !forceOcr) return text;

        ocrEngine ??= new TesseractEngine(tessdataPath, langCode, EngineMode.Default);
        tempImg ??= Path.Combine(Path.GetTempPath(), $"pdflitetool_conv_{Guid.NewGuid():N}.png");

        var sizePts = doc.PageSizes[pageIndex];
        const float ocrDpi = 300f;
        int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * ocrDpi));
        int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * ocrDpi));
        using var rendered = doc.Render(pageIndex, w, h, ocrDpi, ocrDpi, rotation, PdfRenderFlags.Annotations);
        rendered.Save(tempImg, SysImageFormat.Png);
        PreprocessImageForOcr(tempImg);

        using var pix = Pix.LoadFromFile(tempImg);
        using var ocrPage = ocrEngine.Process(pix);
        text = ocrPage.GetText()?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(text)) usedOcr = true;
        return text;
    }

    // ---------------------------------------------------------------
    // 6.1.2 Giữ bố cục nâng cao: phát hiện & sắp đúng thứ tự đọc cho văn bản 2 cột
    // ---------------------------------------------------------------
    internal readonly struct TextWordBox
    {
        public string Text { get; init; }
        public float Left { get; init; }
        public float Right { get; init; }
        /// <summary>Cạnh trên của từ theo toạ độ PDF gốc (giá trị càng lớn càng gần đỉnh trang).</summary>
        public float Top { get; init; }
        public float Bottom { get; init; }
    }

    /// <summary>
    /// Trích văn bản của 1 trang theo đúng thứ tự đọc nếu phát hiện bố cục 2 cột (báo cáo, tạp chí...).
    /// Nếu không chắc chắn là 2 cột, trả về nguyên văn bản gốc (fallbackText) để không phá vỡ layout 1 cột bình thường.
    /// </summary>
    private static string GetPageTextPreferColumnOrder(PdfDocument doc, int pageIndex, string fallbackText)
    {
        if (string.IsNullOrWhiteSpace(fallbackText)) return fallbackText;
        try
        {
            var sizePts = doc.PageSizes[pageIndex];
            float pageWidth = sizePts.Width;
            if (pageWidth <= 0) return fallbackText;

            var words = new List<TextWordBox>();
            int i = 0;
            int n = fallbackText.Length;
            while (i < n)
            {
                while (i < n && char.IsWhiteSpace(fallbackText[i])) i++;
                int start = i;
                while (i < n && !char.IsWhiteSpace(fallbackText[i])) i++;
                if (i <= start) continue;

                var rects = doc.GetTextBounds(new PdfTextSpan(pageIndex, start, i - start));
                if (rects == null || rects.Count == 0) continue;

                float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                bool any = false;
                foreach (var pr in rects)
                {
                    if (!pr.IsValid || pr.Page != pageIndex) continue;
                    any = true;
                    minX = Math.Min(minX, Math.Min(pr.Bounds.Left, pr.Bounds.Right));
                    maxX = Math.Max(maxX, Math.Max(pr.Bounds.Left, pr.Bounds.Right));
                    minY = Math.Min(minY, Math.Min(pr.Bounds.Top, pr.Bounds.Bottom));
                    maxY = Math.Max(maxY, Math.Max(pr.Bounds.Top, pr.Bounds.Bottom));
                }
                if (any) words.Add(new TextWordBox { Text = fallbackText.Substring(start, i - start), Left = minX, Right = maxX, Top = maxY, Bottom = minY });
            }

            return TryReorderTwoColumnText(words, pageWidth) ?? fallbackText;
        }
        catch
        {
            return fallbackText;
        }
    }

    /// <summary>
    /// Thuật toán thuần (không phụ thuộc PdfiumViewer) để kiểm tra & dựng lại thứ tự đọc 2 cột từ toạ độ từ.
    /// Trả về null nếu không đủ tin cậy để coi là bố cục 2 cột thật sự (an toàn: bên gọi giữ nguyên văn bản gốc).
    /// </summary>
    internal static string? TryReorderTwoColumnText(List<TextWordBox> words, float pageWidth)
    {
        if (words == null || words.Count < 20 || pageWidth <= 0) return null;

        // 1. Nhóm các từ thành từng dòng theo toạ độ Y tâm, dung sai bằng nửa chiều cao chữ trung bình.
        float avgHeight = words.Average(w => Math.Max(1f, Math.Abs(w.Top - w.Bottom)));
        float lineTolerance = Math.Max(2f, avgHeight * 0.55f);

        var sortedByY = words.OrderByDescending(w => (w.Top + w.Bottom) / 2f).ToList();
        var lines = new List<List<TextWordBox>>();
        foreach (var w in sortedByY)
        {
            float wy = (w.Top + w.Bottom) / 2f;
            if (lines.Count > 0)
            {
                var curLine = lines[^1];
                float lineY = (curLine[0].Top + curLine[0].Bottom) / 2f;
                if (Math.Abs(wy - lineY) <= lineTolerance)
                {
                    curLine.Add(w);
                    continue;
                }
            }
            lines.Add(new List<TextWordBox> { w });
        }

        if (lines.Count < 6) return null;

        // 2. Chỉ các dòng "hẹp" (không trải gần hết bề rộng trang) mới có thể là dòng thuộc 1 trong 2 cột.
        const float narrowFrac = 0.62f;
        var narrowLineSpans = lines
            .Select(l => (Line: l, MinX: l.Min(w => Math.Min(w.Left, w.Right)), MaxX: l.Max(w => Math.Max(w.Left, w.Right))))
            .Where(s => (s.MaxX - s.MinX) < pageWidth * narrowFrac)
            .ToList();

        if (narrowLineSpans.Count < lines.Count * 0.5) return null;

        // 3. Quét khe trống dọc (không bị dòng hẹp nào che) trong khoảng 15%-85% bề rộng trang.
        const int bins = 200;
        var covered = new bool[bins];
        foreach (var s in narrowLineSpans)
        {
            int b0 = Math.Clamp((int)(s.MinX / pageWidth * bins), 0, bins - 1);
            int b1 = Math.Clamp((int)(s.MaxX / pageWidth * bins), 0, bins - 1);
            for (int b = b0; b <= b1; b++) covered[b] = true;
        }

        int loBin = (int)(0.15f * bins);
        int hiBin = (int)(0.85f * bins);
        int bestGapStart = -1, bestGapLen = 0, curStart = -1, curLen = 0;
        for (int b = loBin; b <= hiBin; b++)
        {
            if (!covered[b])
            {
                if (curStart < 0) curStart = b;
                curLen++;
            }
            else
            {
                if (curLen > bestGapLen) { bestGapLen = curLen; bestGapStart = curStart; }
                curStart = -1; curLen = 0;
            }
        }
        if (curLen > bestGapLen) { bestGapLen = curLen; bestGapStart = curStart; }

        const float minGapWidthFrac = 0.015f;
        if (bestGapStart < 0 || bestGapLen < bins * minGapWidthFrac) return null;

        float gutterX = (bestGapStart + bestGapLen / 2f) / (float)bins * pageWidth;

        // 4. Xác nhận: không có dòng hẹp nào vắt ngang qua khe cột vừa tìm được, và cả 2 bên đều có đủ dòng.
        bool anyLineCrossesGutter = narrowLineSpans.Any(s => s.MinX < gutterX && s.MaxX > gutterX);
        if (anyLineCrossesGutter) return null;

        int leftCount = narrowLineSpans.Count(s => s.MaxX <= gutterX);
        int rightCount = narrowLineSpans.Count(s => s.MinX >= gutterX);
        if (leftCount < 3 || rightCount < 3) return null;

        // 5. Dựng lại văn bản: dòng rộng (tiêu đề/đầu mục chạy hết trang) giữ nguyên vị trí theo chiều dọc gốc;
        //    các dòng hẹp liên tiếp giữa 2 dòng rộng được gom thành 1 khối, xuất cột trái trước rồi đến cột phải.
        static void AppendLine(StringBuilder sb, List<TextWordBox> line)
        {
            string text = string.Join(" ", line.OrderBy(w => Math.Min(w.Left, w.Right)).Select(w => w.Text));
            sb.Append(text).Append('\n');
        }

        var sb = new StringBuilder();
        var buffer = new List<List<TextWordBox>>();

        void FlushColumnBlock()
        {
            if (buffer.Count == 0) return;
            var left = buffer.Where(l => l.Max(w => Math.Max(w.Left, w.Right)) <= gutterX).ToList();
            var right = buffer.Where(l => l.Min(w => Math.Min(w.Left, w.Right)) >= gutterX).ToList();
            foreach (var l in left) AppendLine(sb, l);
            foreach (var l in right) AppendLine(sb, l);
            buffer.Clear();
        }

        foreach (var line in lines)
        {
            float lineMinX = line.Min(w => Math.Min(w.Left, w.Right));
            float lineMaxX = line.Max(w => Math.Max(w.Left, w.Right));
            bool isNarrow = (lineMaxX - lineMinX) < pageWidth * narrowFrac;
            bool belongsToOneColumn = lineMaxX <= gutterX || lineMinX >= gutterX;

            if (isNarrow && belongsToOneColumn)
            {
                buffer.Add(line);
            }
            else
            {
                FlushColumnBlock();
                AppendLine(sb, line);
            }
        }
        FlushColumnBlock();

        return sb.ToString();
    }

    private static string SanitizeXmlText(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var sb = new StringBuilder(input.Length);
        foreach (char ch in input)
        {
            if (ch == '\t' || ch == '\n' || ch == '\r' || (ch >= 0x20 && ch <= 0xD7FF) || (ch >= 0xE000 && ch <= 0xFFFD))
            {
                sb.Append(ch);
            }
        }
        return SecurityElement.Escape(sb.ToString()) ?? string.Empty;
    }

    private static bool DetectVietnameseOrLegacyFont(PdfDocument doc)
    {
        int samplePages = Math.Min(3, doc.PageCount);
        const string vietChars = "ăâđêôơưĂÂĐÊÔƠƯáàảãạấầẩẫậắằẳẵặéèẻẽẹếềểễệíìỉĩịóòỏõọốồổỗộớờởỡợúùủũụứừửữựýỳỷỹỵÁÀẢÃẠẤẦẨẪẬẮẰẲẴẶÉÈẺẼẸẾỀỂỄỆÍÌỈĨỊÓÒỎÕỌỐỒỔỖỘỚỜỞỠỢÚÙỦŨỤỨỪỬỮỰÝỲỶỸỴ";

        for (int i = 0; i < samplePages; i++)
        {
            string txt = doc.GetPdfText(i) ?? string.Empty;
            foreach (char ch in txt)
            {
                if (vietChars.IndexOf(ch) >= 0) return true;
                // Dấu hiệu ký tự TCVN3 / VNI-Windows (Latin-1 mở rộng)
                if ((ch >= 0x00C0 && ch <= 0x00FF && ch != 0x00D7 && ch != 0x00F7) || ch == 'µ' || ch == '¸' || ch == '¶' || ch == '¹' || ch == '®')
                {
                    return true;
                }
            }
        }
        return false;
    }

    internal static bool IsBrokenVietnameseText(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length < 40) return false;
        const string baseViet = "ăâđêôơưĂÂĐÊÔƠƯ";
        const string tonedViet = "áàảãạấầẩẫậắằẳẵặéèẻẽẹếềểễệíìỉĩịóòỏõọốồổỗộớờởỡợúùủũụứừửữựýỳỷỹỵÁÀẢÃẠẤẦẨẪẬẮẰẲẴẶÉÈẺẼẸẾỀỂỄỆÍÌỈĨỊÓÒỎÕỌỐỒỔỖỘỚỜỞỠỢÚÙỦŨỤỨỪỬỮỰÝỲỶỸỴ";

        int baseCount = 0;
        int tonedCount = 0;
        foreach (char ch in text)
        {
            if (baseViet.IndexOf(ch) >= 0) baseCount++;
            else if (tonedViet.IndexOf(ch) >= 0) tonedCount++;
        }

        // Văn bản tiếng Việt có nhiều chữ ăâđêôơư nhưng hầu như không có dấu thanh (sắc/huyền/hỏi/ngã/nặng)
        return baseCount >= 4 && tonedCount * 10 < baseCount;
    }

    internal static List<string> MergeWrappedPdfLinesToParagraphs(string rawText)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(rawText)) return result;

        var lines = rawText.Replace("\r\n", "\n").Split('\n');
        var cur = new StringBuilder();

        static bool IsNewParagraphStarter(string line)
        {
            if (line.StartsWith("- ") || line.StartsWith("+ ") || line.StartsWith("• ") ||
                line.StartsWith("* ") || line.StartsWith("=> ") || line.StartsWith("-> "))
                return true;
            if (System.Text.RegularExpressions.Regex.IsMatch(line, @"^(?:Câu|Bài|Chương|Điều|Mục|Phần|ĐỀ\s+BÀI)\s+[\dIVXLCDM]+", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return true;
            if (System.Text.RegularExpressions.Regex.IsMatch(line, @"^(?:\d+[\.\)]|[a-zA-Z][\.\)])\s+"))
                return true;
            return false;
        }

        void Flush()
        {
            if (cur.Length > 0)
            {
                result.Add(cur.ToString().Trim());
                cur.Clear();
            }
        }

        string prevRawLine = "";
        foreach (string rLine in lines)
        {
            string line = rLine.Trim();
            if (string.IsNullOrEmpty(line))
            {
                Flush();
                prevRawLine = "";
                continue;
            }

            if (cur.Length == 0)
            {
                cur.Append(line);
                prevRawLine = line;
                continue;
            }

            bool prevEndsSentence = prevRawLine.EndsWith('.') || prevRawLine.EndsWith('?') ||
                                    prevRawLine.EndsWith('!') || prevRawLine.EndsWith(':');
            bool prevShortHeading = prevRawLine.Length < 48 && !prevRawLine.EndsWith(',');
            bool startsNew = IsNewParagraphStarter(line);

            if (startsNew || (prevEndsSentence && (char.IsUpper(line[0]) || prevShortHeading)) || prevShortHeading && prevRawLine == prevRawLine.ToUpperInvariant())
            {
                Flush();
                cur.Append(line);
            }
            else
            {
                cur.Append(' ').Append(line);
            }
            prevRawLine = line;
        }
        Flush();
        return result;
    }

    // ---------------------------------------------------------------
    // Đợt 2.1: PDF → Word (.docx)
    // ---------------------------------------------------------------
    private void ExportPdfToWord()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi chuyển sang Word.", "PDF → Word", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool showForceOcr = DetectVietnameseOrLegacyFont(_document);

        using var dlg = new Form
        {
            Text = "Chuyển PDF sang Word (.docx)",
            Width = 435,
            Height = showForceOcr ? 445 : 415,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380, Margin = new Padding(0, 4, 0, 6) };
        scopeCombo.Items.Add($"Tất cả {_pageCount} trang");
        scopeCombo.Items.Add($"Chỉ trang hiện tại (Trang {_selectedPage})");
        scopeCombo.Items.Add("Tuỳ chọn dải trang (ví dụ: 1-3, 5)");
        scopeCombo.SelectedIndex = 0;

        var rangeBox = new TextBox
        {
            Width = 380,
            PlaceholderText = $"Nhập trang từ 1 đến {_pageCount} (vd: 1-3, 5)",
            Enabled = false,
            Margin = new Padding(0, 0, 0, 10),
        };
        scopeCombo.SelectedIndexChanged += (_, _) => rangeBox.Enabled = scopeCombo.SelectedIndex == 2;

        var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380, Margin = new Padding(0, 4, 0, 10) };
        modeCombo.Items.AddRange(new object[]
        {
            "Trích văn bản để chỉnh sửa (tự động OCR trang scan)",
            "Chèn ảnh từng trang giữ nguyên 100% bố cục & bảng biểu",
        });
        modeCombo.SelectedIndex = 0;

        var ocrCheck = new CheckBox
        {
            Text = "Tự động OCR (Tesseract) khi trang không có lớp chữ",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 0, 0, 6),
        };

        var forceOcrCheck = new CheckBox
        {
            Text = "Ép chạy OCR toàn bộ (dùng khi PDF bị lỗi font TCVN3 / VNI)",
            AutoSize = true,
            Checked = false,
            Visible = showForceOcr,
            Margin = new Padding(18, 0, 0, 6),
        };

        var pageBreakCheck = new CheckBox
        {
            Text = "Giữ ngắt trang cứng sau mỗi trang PDF (dễ tạo trang trống ngắn)",
            AutoSize = true,
            Checked = false,
            Margin = new Padding(0, 0, 0, 6),
        };

        var columnAwareCheck = new CheckBox
        {
            Text = "Tự phát hiện & giữ đúng thứ tự đọc cho văn bản 2 cột (chậm hơn)",
            AutoSize = true,
            Checked = false,
            Margin = new Padding(0, 0, 0, 6),
        };

        var wordFontCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(18, 0, 0, 14) };
        wordFontCombo.Items.AddRange(new object[] { "Times New Roman", "Arial", "Calibri" });
        wordFontCombo.SelectedIndex = 0;

        void SyncOcrEnabled()
        {
            bool textMode = modeCombo.SelectedIndex == 0;
            ocrCheck.Enabled = textMode;
            forceOcrCheck.Enabled = textMode && ocrCheck.Checked;
            pageBreakCheck.Enabled = textMode;
            columnAwareCheck.Enabled = textMode;
            wordFontCombo.Enabled = textMode;
        }
        modeCombo.SelectedIndexChanged += (_, _) => SyncOcrEnabled();
        ocrCheck.CheckedChanged += (_, _) => SyncOcrEnabled();

        layout.Controls.Add(new Label { Text = "Phạm vi trang:", AutoSize = true });
        layout.Controls.Add(scopeCombo);
        layout.Controls.Add(rangeBox);
        layout.Controls.Add(new Label { Text = "Chế độ chuyển đổi:", AutoSize = true });
        layout.Controls.Add(modeCombo);
        layout.Controls.Add(ocrCheck);
        if (showForceOcr) layout.Controls.Add(forceOcrCheck);
        layout.Controls.Add(pageBreakCheck);
        layout.Controls.Add(columnAwareCheck);
        layout.Controls.Add(wordFontCombo);

        var btns = new FlowLayoutPanel { Width = 380, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84 };
        var okBtn = new Button { Text = "Xuất .docx...", DialogResult = DialogResult.OK, Width = 114 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        List<int> pages;
        try
        {
            pages = scopeCombo.SelectedIndex switch
            {
                0 => Enumerable.Range(1, _pageCount).ToList(),
                1 => new List<int> { _selectedPage },
                _ => ParsePageRanges(rangeBox.Text, _pageCount),
            };
        }
        catch (FormatException ex)
        {
            MessageBox.Show(this, ex.Message, "PDF → Word", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (pages.Count == 0)
        {
            MessageBox.Show(this, "Dải trang không hợp lệ.", "PDF → Word", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool imageLayoutMode = modeCombo.SelectedIndex == 1;
        bool autoOcr = !imageLayoutMode && ocrCheck.Checked;
        bool forceOcr = autoOcr && forceOcrCheck.Checked;
        bool preservePageBreaks = imageLayoutMode || pageBreakCheck.Checked;
        bool columnAware = !imageLayoutMode && columnAwareCheck.Checked;
        string wordFont = wordFontCombo.SelectedItem?.ToString() ?? "Times New Roman";
        string tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        string langCode = ResolveOcrLangCode(tessdataPath);

        if (autoOcr && string.IsNullOrEmpty(langCode))
        {
            var ans = MessageBox.Show(
                this,
                "Thiếu dữ liệu OCR (vie.traineddata / eng.traineddata). Tiếp tục xuất chỉ phần chữ có sẵn?",
                "PDF → Word",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (ans != DialogResult.Yes) return;
            autoOcr = false;
        }

        string baseName = Path.GetFileNameWithoutExtension(_filePath);
        using var saveDlg = new SaveFileDialog
        {
            Filter = "Word Document (*.docx)|*.docx",
            Title = "Lưu tệp Word (.docx)",
            FileName = $"{baseName}.docx",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        BeginProgress($"PDF → Word ({pages.Count} trang)...", pages.Count);
        AppLogger.Info("PdfToWord", $"Bắt đầu chuyển {pages.Count} trang từ '{_filePath}' -> '{saveDlg.FileName}' (imageMode={imageLayoutMode}, autoOcr={autoOcr}, forceOcr={forceOcr}, font={wordFont})");
        try
        {
            int ocrPages = WritePdfPagesToDocx(_document, _rotation, pages, imageLayoutMode, autoOcr, tessdataPath, langCode, saveDlg.FileName, forceOcr, wordFont,
                (cur, tot, msg) => ReportProgress(cur, tot, msg), preservePageBreaks, columnAware);
            AppLogger.Info("PdfToWord", $"Hoàn tất: {pages.Count} trang (OCR {ocrPages} trang) -> '{saveDlg.FileName}'");
            string msg = imageLayoutMode
                ? $"Đã xuất {pages.Count} trang (giữ nguyên bố cục) sang:\n{Path.GetFileName(saveDlg.FileName)}"
                : (ocrPages > 0
                    ? $"Đã xuất {pages.Count} trang sang Word (tự động OCR {ocrPages} trang scan):\n{Path.GetFileName(saveDlg.FileName)}"
                    : $"Đã xuất {pages.Count} trang sang Word:\n{Path.GetFileName(saveDlg.FileName)}");
            MessageBox.Show(this, msg, "PDF → Word", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("PdfToWord", "Xuất Word thất bại", ex);
            MessageBox.Show(this, $"Xuất Word thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    private int WritePdfPagesToDocx(
        PdfDocument doc,
        PdfRotation rotation,
        List<int> pages,
        bool imageLayoutMode,
        bool autoOcr,
        string tessdataPath,
        string langCode,
        string outDocxPath,
        bool forceOcr = false,
        string wordFont = "Times New Roman",
        Action<int, int, string>? onProgress = null,
        bool preservePageBreaks = false,
        bool columnAware = false)
    {
        if (File.Exists(outDocxPath)) File.Delete(outDocxPath);

        int ocrCount = 0;
        TesseractEngine? ocrEngine = null;
        string? tempImg = null;

        try
        {
            using var zip = ZipFile.Open(outDocxPath, ZipArchiveMode.Create);

            var contentTypesXml = new StringBuilder();
            contentTypesXml.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            contentTypesXml.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            contentTypesXml.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            contentTypesXml.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            if (imageLayoutMode) contentTypesXml.Append("<Default Extension=\"png\" ContentType=\"image/png\"/>");
            contentTypesXml.Append("<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>");
            contentTypesXml.Append("</Types>");
            WriteZipTextEntry(zip, "[Content_Types].xml", contentTypesXml.ToString());

            const string rootRels = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>"
                + "</Relationships>";
            WriteZipTextEntry(zip, "_rels/.rels", rootRels);

            var docBody = new StringBuilder();
            var wordRels = new StringBuilder();
            wordRels.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            wordRels.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");

            for (int pIdx = 0; pIdx < pages.Count; pIdx++)
            {
                int pageNum = pages[pIdx];
                onProgress?.Invoke(pIdx + 1, pages.Count, $"Đang chuyển Word trang {pageNum}");
                int idx = pageNum - 1;

                if (imageLayoutMode)
                {
                    var sizePts = doc.PageSizes[idx];
                    const float dpi = 150f;
                    int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * dpi));
                    int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * dpi));
                    using var rendered = doc.Render(idx, w, h, dpi, dpi, rotation, PdfRenderFlags.Annotations);
                    using var ms = new MemoryStream();
                    rendered.Save(ms, SysImageFormat.Png);

                    string mediaName = $"media/page_{pageNum:D3}.png";
                    string rId = $"rId{pIdx + 1}";
                    var imgEntry = zip.CreateEntry($"word/{mediaName}", System.IO.Compression.CompressionLevel.Optimal);
                    using (var es = imgEntry.Open())
                    {
                        ms.Position = 0;
                        ms.CopyTo(es);
                    }
                    wordRels.Append($"<Relationship Id=\"{rId}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"{mediaName}\"/>");

                    // Fit width tối đa 6.4 inch (~5852160 EMU) trên trang A4
                    const long maxWidthEmu = 5852160;
                    const long maxHeightEmu = 8600000;
                    double ratio = Math.Min((double)maxWidthEmu / w, (double)maxHeightEmu / h);
                    long cx = Math.Max(914400, (long)Math.Round(w * ratio));
                    long cy = Math.Max(914400, (long)Math.Round(h * ratio));
                    int docPrId = pIdx + 1;

                    docBody.Append("<w:p><w:r><w:drawing>");
                    docBody.Append("<wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\">");
                    docBody.Append($"<wp:extent cx=\"{cx}\" cy=\"{cy}\"/>");
                    docBody.Append($"<wp:docPr id=\"{docPrId}\" name=\"Page {pageNum}\"/>");
                    docBody.Append("<a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">");
                    docBody.Append("<a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">");
                    docBody.Append("<pic:pic xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">");
                    docBody.Append("<pic:nvPicPr><pic:cNvPr id=\"0\" name=\"page.png\"/><pic:cNvPicPr/></pic:nvPicPr>");
                    docBody.Append($"<pic:blipFill><a:blip r:embed=\"{rId}\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>");
                    docBody.Append($"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr>");
                    docBody.Append("</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>");
                }
                else
                {
                    string text = ExtractPageTextWithOptionalOcr(doc, idx, rotation, autoOcr, tessdataPath, langCode, ref ocrEngine, ref tempImg, out bool usedOcr, forceOcr);
                    if (usedOcr) ocrCount++;
                    if (columnAware && !usedOcr)
                    {
                        text = GetPageTextPreferColumnOrder(doc, idx, text);
                    }

                    string safeFont = SanitizeXmlText(wordFont);
                    string rPr = $"<w:rPr><w:rFonts w:ascii=\"{safeFont}\" w:hAnsi=\"{safeFont}\" w:cs=\"{safeFont}\"/><w:sz w:val=\"22\"/></w:rPr>";
                    var paragraphs = MergeWrappedPdfLinesToParagraphs(text);
                    for (int paraIdx = 0; paraIdx < paragraphs.Count; paraIdx++)
                    {
                        string pbTag = (preservePageBreaks && pIdx > 0 && paraIdx == 0) ? "<w:pageBreakBefore/>" : "";
                        string pPr = $"<w:pPr>{pbTag}<w:spacing w:after=\"100\" w:line=\"276\" w:lineRule=\"auto\"/></w:pPr>";
                        docBody.Append("<w:p>");
                        docBody.Append(pPr);
                        docBody.Append("<w:r>");
                        docBody.Append(rPr);
                        docBody.Append("<w:t xml:space=\"preserve\">");
                        docBody.Append(SanitizeXmlText(paragraphs[paraIdx]));
                        docBody.Append("</w:t></w:r></w:p>");
                    }
                }

                if (imageLayoutMode && pIdx < pages.Count - 1)
                {
                    docBody.Append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");
                }
            }

            wordRels.Append("</Relationships>");
            if (imageLayoutMode) WriteZipTextEntry(zip, "word/_rels/document.xml.rels", wordRels.ToString());

            string margin = imageLayoutMode ? "720" : "1440";
            string documentXml =
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                + "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">"
                + "<w:body>"
                + docBody
                + $"<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"{margin}\" w:right=\"{margin}\" w:bottom=\"{margin}\" w:left=\"{margin}\"/></w:sectPr>"
                + "</w:body></w:document>";
            WriteZipTextEntry(zip, "word/document.xml", documentXml);

            return ocrCount;
        }
        finally
        {
            ocrEngine?.Dispose();
            if (tempImg != null && File.Exists(tempImg))
            {
                try { File.Delete(tempImg); } catch { /* ignore */ }
            }
        }
    }

    private static void WriteZipTextEntry(ZipArchive zip, string entryPath, string content)
    {
        var entry = zip.CreateEntry(entryPath, System.IO.Compression.CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    // ---------------------------------------------------------------
    // Office (Word / Excel / PowerPoint) → PDF (ưu tiên Office 2019 COM, lùi về bộ đọc .docx nhẹ)
    // ---------------------------------------------------------------
    private void ConvertOfficeToPdf(string? initialOfficePath = null)
    {
        string officePath;
        if (!string.IsNullOrEmpty(initialOfficePath) && File.Exists(initialOfficePath))
        {
            officePath = initialOfficePath;
        }
        else
        {
            using var ofd = new OpenFileDialog
            {
                Filter = "Tệp Office (Word, Excel, PowerPoint)|*.docx;*.doc;*.rtf;*.xlsx;*.xls;*.pptx;*.ppt|Word (*.docx;*.doc;*.rtf)|*.docx;*.doc;*.rtf|Excel (*.xlsx;*.xls)|*.xlsx;*.xls|PowerPoint (*.pptx;*.ppt)|*.pptx;*.ppt",
                Title = "Chọn tệp Office để chuyển sang PDF",
            };
            if (ofd.ShowDialog(this) != DialogResult.OK) return;
            officePath = ofd.FileName;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF",
            FileName = $"{Path.GetFileNameWithoutExtension(officePath)}.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        string ext = Path.GetExtension(officePath).ToLowerInvariant();
        Cursor = Cursors.WaitCursor;
        BeginProgress($"Office → PDF: {Path.GetFileName(officePath)}...", 100);
        AppLogger.Info("OfficeToPdf", $"Bắt đầu chuyển '{officePath}' -> '{sfd.FileName}'");

        try
        {
            bool usedOfficeCom = TryExportViaOfficeCom(officePath, sfd.FileName, ext, out string? comError);
            if (usedOfficeCom)
            {
                ReportProgress(100, 100, "Hoàn tất xuất PDF từ Office");
                AppLogger.Info("OfficeToPdf", $"Thành công qua Office COM: '{sfd.FileName}'");
                LoadDocument(sfd.FileName);
                MessageBox.Show(this, $"Đã chuyển sang PDF chuẩn Office:\n{Path.GetFileName(sfd.FileName)}", "Office → PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (ext == ".docx")
            {
                AppLogger.Warn("OfficeToPdf", $"Không dùng được Office COM ({comError ?? "không cài Office"}), chuyển sang bộ đọc .docx nhẹ.");
                ConvertDocxFallbackToPdf(officePath, sfd.FileName);
                LoadDocument(sfd.FileName);
                MessageBox.Show(this, $"Đã chuyển sang PDF (chế độ nhẹ không cần Office):\n{Path.GetFileName(sfd.FileName)}", "Word → PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            throw new InvalidOperationException(comError ?? "Máy chưa cài Microsoft Office (Word/Excel/PowerPoint) để chuyển định dạng này.");
        }
        catch (Exception ex)
        {
            AppLogger.Error("OfficeToPdf", $"Chuyển '{officePath}' thất bại", ex);
            MessageBox.Show(this, $"Chuyển Office sang PDF thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    private bool TryExportViaOfficeCom(string inputPath, string outputPath, string ext, out string? error)
    {
        error = null;
        string progId = ext switch
        {
            ".doc" or ".docx" or ".rtf" => "Word.Application",
            ".xls" or ".xlsx" => "Excel.Application",
            ".ppt" or ".pptx" => "PowerPoint.Application",
            _ => string.Empty,
        };
        if (string.IsNullOrEmpty(progId))
        {
            error = $"Định dạng '{ext}' không hỗ trợ qua Office COM.";
            return false;
        }

        Type? appType = Type.GetTypeFromProgID(progId);
        if (appType == null)
        {
            error = $"Không tìm thấy {progId} (Office chưa được cài đặt).";
            return false;
        }

        dynamic? app = null;
        dynamic? docOrWb = null;
        try
        {
            ReportProgress(25, 100, $"Đang gọi {progId.Split('.')[0]}...");
            app = Activator.CreateInstance(appType);
            if (app == null)
            {
                error = $"Không thể khởi chạy {progId}.";
                return false;
            }

            if (progId == "Word.Application")
            {
                app.Visible = false;
                app.DisplayAlerts = 0; // wdAlertsNone
                ReportProgress(55, 100, "Đang xuất PDF từ Word...");
                docOrWb = app.Documents.Open(inputPath, ReadOnly: true, Visible: false);
                docOrWb.ExportAsFixedFormat(outputPath, 17); // 17 = wdExportFormatPDF
                docOrWb.Close(false);
                docOrWb = null;
                app.Quit(false);
            }
            else if (progId == "Excel.Application")
            {
                app.Visible = false;
                app.DisplayAlerts = false;
                ReportProgress(55, 100, "Đang xuất PDF từ Excel...");
                docOrWb = app.Workbooks.Open(inputPath, ReadOnly: true);
                docOrWb.ExportAsFixedFormat(0, outputPath); // 0 = xlTypePDF
                docOrWb.Close(false);
                docOrWb = null;
                app.Quit();
            }
            else
            {
                ReportProgress(55, 100, "Đang xuất PDF từ PowerPoint...");
                // WithWindow = 0 (msoFalse) để chạy ngầm không bật cửa sổ PowerPoint
                docOrWb = app.Presentations.Open(inputPath, ReadOnly: -1, Untitled: 0, WithWindow: 0);
                docOrWb.SaveAs(outputPath, 32); // 32 = ppSaveAsPDF
                docOrWb.Close();
                docOrWb = null;
                app.Quit();
            }

            return File.Exists(outputPath);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            try
            {
                if (docOrWb != null) Marshal.FinalReleaseComObject(docOrWb);
            }
            catch { /* ignore */ }
            try
            {
                if (app != null) Marshal.FinalReleaseComObject(app);
            }
            catch { /* ignore */ }
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private void ConvertDocxFallbackToPdf(string docxPath, string outPdfPath)
    {
        var paragraphs = ExtractDocxParagraphs(docxPath);
        if (paragraphs.Count == 0)
        {
            paragraphs.Add((false, string.Empty));
        }

        using var outDoc = new SharpPdfDocument();
        var regularFont = new XFont("Times New Roman", 12, XFontStyleEx.Regular);
        var boldFont = new XFont("Times New Roman", 12, XFontStyleEx.Bold);
        var footerFont = new XFont("Arial", 9, XFontStyleEx.Regular);
        const double marginX = 52;
        const double marginTop = 52;
        const double marginBottom = 54;
        const double lineHeight = 18;

        var page = outDoc.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        var gfx = XGraphics.FromPdfPage(page);
        double maxWidth = page.Width.Point - marginX * 2;
        double y = marginTop;

        for (int i = 0; i < paragraphs.Count; i++)
        {
            if (i % 10 == 0 || i == paragraphs.Count - 1)
            {
                ReportProgress(i + 1, paragraphs.Count, $"Đang tạo trang PDF ({i + 1}/{paragraphs.Count} đoạn)");
            }

            var (isBold, text) = paragraphs[i];
            var font = isBold ? boldFont : regularFont;
            var wrapped = WrapTextToWidth(gfx, text, font, maxWidth);
            foreach (var line in wrapped)
            {
                if (y + lineHeight > page.Height.Point - marginBottom)
                {
                    gfx.Dispose();
                    page = outDoc.AddPage();
                    page.Size = PdfSharp.PageSize.A4;
                    gfx = XGraphics.FromPdfPage(page);
                    y = marginTop;
                }
                if (!string.IsNullOrEmpty(line))
                {
                    gfx.DrawString(line, font, XBrushes.Black, new XPoint(marginX, y + 12));
                }
                y += lineHeight;
            }
            y += 4;
        }
        gfx.Dispose();

        for (int i = 0; i < outDoc.PageCount; i++)
        {
            using var fg = XGraphics.FromPdfPage(outDoc.Pages[i]);
            fg.DrawString($"{i + 1} / {outDoc.PageCount}", footerFont, XBrushes.Gray,
                new XRect(0, outDoc.Pages[i].Height.Point - 32, outDoc.Pages[i].Width.Point, 20),
                XStringFormats.TopCenter);
        }

        outDoc.Save(outPdfPath);
        AppLogger.Info("OfficeToPdf", $"Hoàn tất qua bộ đọc .docx nhẹ: {outDoc.PageCount} trang -> '{outPdfPath}'");
    }

    private static List<(bool IsBold, string Text)> ExtractDocxParagraphs(string docxPath)
    {
        var result = new List<(bool IsBold, string Text)>();
        using var zip = ZipFile.OpenRead(docxPath);
        var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("Tệp .docx không hợp lệ (thiếu word/document.xml).");
        using var stream = entry.Open();
        var xdoc = XDocument.Load(stream);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body = xdoc.Root?.Element(w + "body");
        if (body == null) return result;

        foreach (var child in body.Elements())
        {
            if (child.Name == w + "p")
            {
                result.Add(ReadWordParagraph(child, w));
            }
            else if (child.Name == w + "tbl")
            {
                foreach (var row in child.Elements(w + "tr"))
                {
                    var cells = new List<string>();
                    foreach (var cell in row.Elements(w + "tc"))
                    {
                        var cellText = string.Join(" ", cell.Elements(w + "p").Select(p => ReadWordParagraph(p, w).Text).Where(s => !string.IsNullOrWhiteSpace(s)));
                        cells.Add(cellText);
                    }
                    result.Add((false, string.Join("  |  ", cells)));
                }
            }
        }
        return result;
    }

    private static (bool IsBold, string Text) ReadWordParagraph(XElement p, XNamespace w)
    {
        var sb = new StringBuilder();
        bool hasBold = false;
        foreach (var run in p.Elements(w + "r"))
        {
            if (run.Element(w + "rPr")?.Element(w + "b") != null) hasBold = true;
            foreach (var node in run.Elements())
            {
                if (node.Name == w + "t") sb.Append(node.Value);
                else if (node.Name == w + "tab") sb.Append("    ");
                else if (node.Name == w + "br") sb.Append(' ');
            }
        }
        return (hasBold, sb.ToString());
    }

    // ---------------------------------------------------------------
    // Đợt 2.2: TXT / Văn bản → PDF
    // ---------------------------------------------------------------
    private void ConvertTextToPdf(string? initialFilePath = null)
    {
        using var dlg = new Form
        {
            Text = "Chuyển văn bản (TXT) thành PDF",
            Width = 620,
            Height = 520,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 42,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(12, 8, 12, 4),
        };

        var loadFileBtn = new Button { Text = "Mở tệp .txt / .md...", Width = 140, Height = 28 };
        var fontCombo = new ComboBox { DropDownStyle = FlowDirection.LeftToRight == 0 ? ComboBoxStyle.DropDownList : ComboBoxStyle.DropDownList, Width = 135, Margin = new Padding(8, 2, 0, 0) };
        fontCombo.Items.AddRange(new object[] { "Arial", "Times New Roman", "Consolas" });
        fontCombo.SelectedIndex = 0;

        var sizeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 78, Margin = new Padding(6, 2, 0, 0) };
        sizeCombo.Items.AddRange(new object[] { "10 pt", "11 pt", "12 pt", "14 pt" });
        sizeCombo.SelectedIndex = 1;

        var pageNumCheck = new CheckBox { Text = "Đánh số trang", Checked = true, AutoSize = true, Margin = new Padding(10, 5, 0, 0) };

        topBar.Controls.Add(loadFileBtn);
        topBar.Controls.Add(fontCombo);
        topBar.Controls.Add(sizeCombo);
        topBar.Controls.Add(pageNumCheck);

        var textBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 10f),
            PlaceholderText = "Dán văn bản tại đây hoặc bấm 'Mở tệp .txt / .md...' ở trên...",
        };

        var bottomBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 46,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 8, 12, 8),
        };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 30 };
        var createBtn = new Button { Text = "Tạo PDF...", DialogResult = DialogResult.OK, Width = 110, Height = 30 };
        bottomBar.Controls.Add(cancelBtn);
        bottomBar.Controls.Add(createBtn);

        string suggestedName = "van_ban.pdf";
        if (!string.IsNullOrEmpty(initialFilePath) && File.Exists(initialFilePath))
        {
            textBox.Text = File.ReadAllText(initialFilePath, Encoding.UTF8);
            suggestedName = $"{Path.GetFileNameWithoutExtension(initialFilePath)}.pdf";
        }
        loadFileBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Filter = "Tệp văn bản (*.txt;*.md;*.log;*.csv)|*.txt;*.md;*.log;*.csv|Tất cả (*.*)|*.*",
                Title = "Chọn tệp văn bản để chuyển thành PDF",
            };
            if (ofd.ShowDialog(dlg) != DialogResult.OK) return;
            textBox.Text = File.ReadAllText(ofd.FileName, Encoding.UTF8);
            suggestedName = $"{Path.GetFileNameWithoutExtension(ofd.FileName)}.pdf";
        };

        dlg.Controls.Add(textBox);
        dlg.Controls.Add(topBar);
        dlg.Controls.Add(bottomBar);
        dlg.AcceptButton = createBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (string.IsNullOrWhiteSpace(textBox.Text))
        {
            MessageBox.Show(this, "Chưa có nội dung văn bản để tạo PDF.", "TXT → PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF",
            FileName = suggestedName,
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        string fontName = fontCombo.SelectedItem?.ToString() ?? "Arial";
        double fontSize = sizeCombo.SelectedIndex switch { 0 => 10, 2 => 12, 3 => 14, _ => 11 };
        bool drawPageNum = pageNumCheck.Checked;

        try
        {
            using var outDoc = new SharpPdfDocument();
            var font = new XFont(fontName, fontSize, XFontStyleEx.Regular);
            var footerFont = new XFont("Arial", 9, XFontStyleEx.Regular);
            const double marginX = 50;
            const double marginTop = 50;
            const double marginBottom = 52;

            var page = outDoc.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            var gfx = XGraphics.FromPdfPage(page);
            double maxWidth = page.Width.Point - marginX * 2;
            double lineHeight = fontSize * 1.45;
            double y = marginTop;

            var paragraphs = textBox.Text.Replace("\r\n", "\n").Split('\n');
            foreach (var para in paragraphs)
            {
                var wrappedLines = WrapTextToWidth(gfx, para, font, maxWidth);
                foreach (var line in wrappedLines)
                {
                    if (y + lineHeight > page.Height.Point - marginBottom)
                    {
                        gfx.Dispose();
                        page = outDoc.AddPage();
                        page.Size = PdfSharp.PageSize.A4;
                        gfx = XGraphics.FromPdfPage(page);
                        y = marginTop;
                    }

                    gfx.DrawString(line, font, XBrushes.Black, new XPoint(marginX, y + fontSize));
                    y += lineHeight;
                }
            }
            gfx.Dispose();

            if (drawPageNum)
            {
                for (int i = 0; i < outDoc.PageCount; i++)
                {
                    using var fg = XGraphics.FromPdfPage(outDoc.Pages[i]);
                    string numText = $"{i + 1} / {outDoc.PageCount}";
                    fg.DrawString(numText, footerFont, XBrushes.Gray,
                        new XRect(0, outDoc.Pages[i].Height.Point - 32, outDoc.Pages[i].Width.Point, 20),
                        XStringFormats.TopCenter);
                }
            }

            outDoc.Save(sfd.FileName);
            AppLogger.Info("TextToPdf", $"Tạo PDF ({outDoc.PageCount} trang, font={fontName}) -> '{sfd.FileName}'");
            LoadDocument(sfd.FileName);
            MessageBox.Show(this, $"Đã tạo PDF ({outDoc.PageCount} trang) từ văn bản.", "TXT → PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("TextToPdf", "Tạo PDF từ văn bản thất bại", ex);
            MessageBox.Show(this, $"Tạo PDF từ văn bản thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static List<string> WrapTextToWidth(XGraphics gfx, string text, XFont font, double maxWidth)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            lines.Add(string.Empty);
            return lines;
        }

        var words = text.Split(' ');
        var current = new StringBuilder();
        foreach (var word in words)
        {
            string candidate = current.Length == 0 ? word : $"{current} {word}";
            if (gfx.MeasureString(candidate, font).Width <= maxWidth)
            {
                current.Clear();
                current.Append(candidate);
            }
            else
            {
                if (current.Length > 0)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                }

                // Nếu 1 từ quá dài, cắt theo ký tự để không tràn lề
                if (gfx.MeasureString(word, font).Width > maxWidth)
                {
                    foreach (char c in word)
                    {
                        if (gfx.MeasureString(current.ToString() + c, font).Width > maxWidth && current.Length > 0)
                        {
                            lines.Add(current.ToString());
                            current.Clear();
                        }
                        current.Append(c);
                    }
                }
                else
                {
                    current.Append(word);
                }
            }
        }
        if (current.Length > 0) lines.Add(current.ToString());
        return lines;
    }

    // ---------------------------------------------------------------
    // Đợt 2.3: PDF → HTML
    // ---------------------------------------------------------------
    private void ExportPdfToHtml()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi xuất ra HTML.", "PDF → HTML", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string baseName = Path.GetFileNameWithoutExtension(_filePath);
        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp web HTML (*.html)|*.html",
            Title = "Xuất PDF ra trang web HTML tự chứa",
            FileName = $"{baseName}.html",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        var modeAns = MessageBox.Show(
            this,
            "Chọn kiểu xuất HTML:\n- Yes: Nhúng ảnh từng trang sắc nét (giữ 100% bố cục)\n- No: Xuất văn bản thuần HTML (nhẹ, copy chữ dễ)",
            "PDF → HTML",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);
        if (modeAns == DialogResult.Cancel) return;

        bool imageMode = modeAns == DialogResult.Yes;
        Cursor = Cursors.WaitCursor;
        BeginProgress($"PDF → HTML ({_pageCount} trang)...", _pageCount);
        AppLogger.Info("PdfToHtml", $"Bắt đầu xuất {_pageCount} trang từ '{_filePath}' -> '{saveDlg.FileName}' (imageMode={imageMode})");
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"vi\"><head><meta charset=\"utf-8\"/>");
            sb.AppendLine($"<title>{WebUtility.HtmlEncode(baseName)}</title>");
            sb.AppendLine("<style>body{font-family:'Segoe UI',Arial,sans-serif;background:#eef1f5;margin:0;padding:24px;color:#1e293b}.page{max-width:860px;margin:0 auto 20px;background:#fff;padding:24px;border-radius:8px;box-shadow:0 2px 10px rgba(0,0,0,.08)}img{width:100%;height:auto;display:block}pre{white-space:pre-wrap;font-family:inherit;line-height:1.6;margin:0}.pg-label{font-size:12px;color:#64748b;margin-bottom:10px}</style>");
            sb.AppendLine("</head><body>");

            for (int i = 0; i < _pageCount; i++)
            {
                ReportProgress(i + 1, _pageCount, $"Đang xuất HTML trang {i + 1}");
                sb.AppendLine("<div class=\"page\">");
                sb.AppendLine($"<div class=\"pg-label\">Trang {i + 1} / {_pageCount}</div>");
                if (imageMode)
                {
                    using var bmp = RenderPageBitmap(i, 150f, false);
                    using var ms = new MemoryStream();
                    bmp.Save(ms, SysImageFormat.Jpeg);
                    string b64 = Convert.ToBase64String(ms.ToArray());
                    sb.AppendLine($"<img src=\"data:image/jpeg;base64,{b64}\" alt=\"Trang {i + 1}\"/>");
                }
                else
                {
                    string txt = _document.GetPdfText(i)?.Trim() ?? string.Empty;
                    sb.AppendLine($"<pre>{WebUtility.HtmlEncode(txt)}</pre>");
                }
                sb.AppendLine("</div>");
            }
            sb.AppendLine("</body></html>");

            File.WriteAllText(saveDlg.FileName, sb.ToString(), Encoding.UTF8);
            AppLogger.Info("PdfToHtml", $"Hoàn tất: '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã xuất {_pageCount} trang ra \"{Path.GetFileName(saveDlg.FileName)}\".", "PDF → HTML", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("PdfToHtml", "Xuất HTML thất bại", ex);
            MessageBox.Show(this, $"Xuất HTML thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    // ---------------------------------------------------------------
    // Đợt 2.4: Làm phẳng PDF (Flatten → PDF ảnh chống sửa & chống lỗi font)
    // ---------------------------------------------------------------
    private void FlattenPdfToImagePdf()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi làm phẳng.", "Làm phẳng PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string baseName = Path.GetFileNameWithoutExtension(_filePath);
        using var saveDlg = new SaveFileDialog
        {
            Filter = "PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã làm phẳng (dạng ảnh)",
            FileName = $"{baseName}_flatten.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        Cursor = Cursors.WaitCursor;
        BeginProgress($"Làm phẳng PDF ({_pageCount} trang)...", _pageCount);
        AppLogger.Info("FlattenPdf", $"Bắt đầu làm phẳng {_pageCount} trang từ '{_filePath}' -> '{saveDlg.FileName}'");
        try
        {
            using var outDoc = new SharpPdfDocument();
            const float dpi = 200f;

            for (int i = 0; i < _pageCount; i++)
            {
                ReportProgress(i + 1, _pageCount, $"Đang làm phẳng trang {i + 1}");
                var sizePts = _document.PageSizes[i];
                using var bmp = RenderPageBitmap(i, dpi, false);
                using var ms = new MemoryStream();
                bmp.Save(ms, SysImageFormat.Jpeg);
                ms.Position = 0;

                var page = outDoc.AddPage();
                page.Width = XUnit.FromPoint(sizePts.Width);
                page.Height = XUnit.FromPoint(sizePts.Height);

                using var xImg = XImage.FromStream(ms);
                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawImage(xImg, 0, 0, page.Width.Point, page.Height.Point);
            }

            outDoc.Save(saveDlg.FileName);
            AppLogger.Info("FlattenPdf", $"Hoàn tất: '{saveDlg.FileName}'");
            LoadDocument(saveDlg.FileName);
            MessageBox.Show(this, $"Đã làm phẳng {_pageCount} trang thành công (chống lỗi font & chỉnh sửa).", "Làm phẳng PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("FlattenPdf", "Làm phẳng PDF thất bại", ex);
            MessageBox.Show(this, $"Làm phẳng PDF thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    // ---------------------------------------------------------------
    // Đợt 2.5: Chuyển đổi hàng loạt nhiều tệp PDF
    // ---------------------------------------------------------------
    private void BatchConvertPdfs()
    {
        using var ofd = new OpenFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Multiselect = true,
            Title = "Chọn nhiều tệp PDF để chuyển đổi hàng loạt",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK || ofd.FileNames.Length == 0) return;

        using var dlg = new Form
        {
            Text = $"Chuyển đổi hàng loạt ({ofd.FileNames.Length} tệp PDF)",
            Width = 390,
            Height = 230,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        var targetCombo = new ComboBox { DropDownStyle = FlowDirection.LeftToRight == 0 ? ComboBoxStyle.DropDownList : ComboBoxStyle.DropDownList, Width = 340, Margin = new Padding(0, 6, 0, 10) };
        targetCombo.Items.AddRange(new object[]
        {
            "Xuất sang Word (.docx) — trích văn bản + OCR",
            "Xuất sang Word (.docx) — giữ bố cục ảnh",
            "Xuất sang Văn bản (.txt) — trích văn bản + OCR",
            "Xuất sang Ảnh (.png) — mỗi PDF 1 thư mục con",
        });
        targetCombo.SelectedIndex = 0;

        var ocrCheck = new CheckBox { Text = "Tự động OCR (Việt + Anh) nếu gặp PDF scan", Checked = true, AutoSize = true, Margin = new Padding(0, 0, 0, 14) };

        layout.Controls.Add(new Label { Text = "Định dạng đích:", AutoSize = true });
        layout.Controls.Add(targetCombo);
        layout.Controls.Add(ocrCheck);

        var btns = new FlowLayoutPanel { Width = 340, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84 };
        var okBtn = new Button { Text = "Chọn thư mục & Chạy", DialogResult = DialogResult.OK, Width = 155 };
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục lưu kết quả chuyển đổi hàng loạt" };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;

        int mode = targetCombo.SelectedIndex;
        string tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        string langCode = ResolveOcrLangCode(tessdataPath);
        bool autoOcr = ocrCheck.Checked && !string.IsNullOrEmpty(langCode);

        Cursor = Cursors.WaitCursor;
        BeginProgress($"Chuyển đổi hàng loạt ({ofd.FileNames.Length} tệp)...", ofd.FileNames.Length);
        AppLogger.Info("BatchConvert", $"Bắt đầu chuyển đổi hàng loạt {ofd.FileNames.Length} tệp (mode={mode}, autoOcr={autoOcr}) -> '{fbd.SelectedPath}'");
        int okCount = 0;
        var errors = new List<string>();
        TesseractEngine? ocrEngine = null;
        string? tempImg = null;

        try
        {
            for (int fIdx = 0; fIdx < ofd.FileNames.Length; fIdx++)
            {
                var pdfPath = ofd.FileNames[fIdx];
                string name = Path.GetFileNameWithoutExtension(pdfPath);
                ReportProgress(fIdx + 1, ofd.FileNames.Length, $"Đang xử lý {name}");
                try
                {
                    using var doc = PdfDocument.Load(pdfPath);
                    var pages = Enumerable.Range(1, doc.PageCount).ToList();

                    if (mode == 0 || mode == 1)
                    {
                        string outDocx = Path.Combine(fbd.SelectedPath, $"{name}.docx");
                        WritePdfPagesToDocx(doc, PdfRotation.Rotate0, pages, mode == 1, autoOcr, tessdataPath, langCode, outDocx);
                    }
                    else if (mode == 2)
                    {
                        var sb = new StringBuilder();
                        for (int i = 0; i < doc.PageCount; i++)
                        {
                            sb.AppendLine($"=== Trang {i + 1} ===");
                            sb.AppendLine(ExtractPageTextWithOptionalOcr(doc, i, PdfRotation.Rotate0, autoOcr, tessdataPath, langCode, ref ocrEngine, ref tempImg, out _));
                            sb.AppendLine();
                        }
                        File.WriteAllText(Path.Combine(fbd.SelectedPath, $"{name}.txt"), sb.ToString(), Encoding.UTF8);
                    }
                    else
                    {
                        string subDir = Path.Combine(fbd.SelectedPath, name);
                        Directory.CreateDirectory(subDir);
                        for (int i = 0; i < doc.PageCount; i++)
                        {
                            var sizePts = doc.PageSizes[i];
                            int w = Math.Max(1, (int)Math.Round(sizePts.Width / 72f * 200f));
                            int h = Math.Max(1, (int)Math.Round(sizePts.Height / 72f * 200f));
                            using var img = doc.Render(i, w, h, 200f, 200f, 0, PdfRenderFlags.Annotations);
                            img.Save(Path.Combine(subDir, $"{name}_trang_{i + 1:D3}.png"), SysImageFormat.Png);
                        }
                    }
                    okCount++;
                    AppLogger.Info("BatchConvert", $"OK: '{pdfPath}'");
                }
                catch (Exception ex)
                {
                    errors.Add($"{Path.GetFileName(pdfPath)}: {ex.Message}");
                    AppLogger.Error("BatchConvert", $"Lỗi tệp '{pdfPath}'", ex);
                }
            }

            string msg = errors.Count == 0
                ? $"Đã chuyển đổi thành công {okCount}/{ofd.FileNames.Length} tệp vào:\n{fbd.SelectedPath}"
                : $"Hoàn tất {okCount}/{ofd.FileNames.Length} tệp. Lỗi:\n" + string.Join("\n", errors.Take(5));
            MessageBox.Show(this, msg, "Chuyển đổi hàng loạt", MessageBoxButtons.OK, errors.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        finally
        {
            ocrEngine?.Dispose();
            EndProgress();
            Cursor = Cursors.Default;
            if (tempImg != null && File.Exists(tempImg))
            {
                try { File.Delete(tempImg); } catch { /* ignore */ }
            }
        }
    }
}
