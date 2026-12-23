using System.Text;
using PdfSharp.Drawing;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 6.4.10 Đánh số trang nâng cao theo Section (Sectioned Page Numbering)
    // ---------------------------------------------------------------
    internal sealed class PageNumberSection
    {
        public int FromPage { get; set; }
        public int ToPage { get; set; }
        public string Style { get; set; } = PageNumberStyles[0];
        public int StartAt { get; set; } = 1;
    }

    internal static readonly string[] PageNumberStyles =
    {
        "Số Ả Rập (1, 2, 3)",
        "La Mã thường (i, ii, iii)",
        "La Mã HOA (I, II, III)",
        "Không đánh số",
    };

    /// <summary>Đổi số nguyên dương sang chữ số La Mã; số &lt;= 0 trả về chính nó dạng chuỗi.</summary>
    internal static string ToRomanNumeral(int number)
    {
        if (number <= 0) return number.ToString();
        var map = new (int Value, string Symbol)[]
        {
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"),
            (100, "C"), (90, "XC"), (50, "L"), (40, "XL"),
            (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
        };
        var sb = new StringBuilder();
        int n = number;
        foreach (var (value, symbol) in map)
        {
            while (n >= value)
            {
                sb.Append(symbol);
                n -= value;
            }
        }
        return sb.ToString();
    }

    /// <summary>Định dạng số thứ tự trong 1 dải trang theo kiểu đã chọn; "Không đánh số" trả về chuỗi rỗng.</summary>
    internal static string FormatSectionPageNumber(int number, string style)
    {
        if (number < 1) return "";
        return style switch
        {
            "La Mã thường (i, ii, iii)" => ToRomanNumeral(number).ToLowerInvariant(),
            "La Mã HOA (I, II, III)" => ToRomanNumeral(number),
            "Không đánh số" => "",
            _ => number.ToString(),
        };
    }

    /// <summary>Tìm dải trang đầu tiên (theo thứ tự khai báo) bao phủ trang 1-based pageNum, null nếu không có.</summary>
    internal static PageNumberSection? FindSectionForPage(List<PageNumberSection> sections, int pageNum)
    {
        foreach (var s in sections)
        {
            if (pageNum >= s.FromPage && pageNum <= s.ToPage) return s;
        }
        return null;
    }

    private void OpenSectionedPageNumberingDialog()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi đánh số trang theo Section.", "Đánh số trang theo Section", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Đánh số trang nâng cao theo Section",
            Width = 660,
            Height = 580,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.Sizable,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
        };

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(new Label
        {
            Text = $"Tệp đang mở có {_pageCount} trang. Khai báo các dải trang (vd: 1-4 bìa/mục lục dùng số La Mã, 5-{_pageCount} nội dung dùng số Ả Rập). Trang không nằm trong dải nào sẽ không được đánh số.",
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            Margin = new Padding(0, 0, 0, 8),
        }, 0, 0);

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = UiTheme.Surface,
            BorderStyle = BorderStyle.FixedSingle,
            RowHeadersWidth = 32,
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "from", HeaderText = "Từ trang" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "to", HeaderText = "Đến trang" });
        var styleCol = new DataGridViewComboBoxColumn { Name = "style", HeaderText = "Kiểu số" };
        styleCol.Items.AddRange(PageNumberStyles);
        grid.Columns.Add(styleCol);
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "startAt", HeaderText = "Bắt đầu từ" });

        void AddRow(int from, int to, string style, int startAt)
        {
            int idx = grid.Rows.Add();
            grid.Rows[idx].Cells["from"].Value = from.ToString();
            grid.Rows[idx].Cells["to"].Value = to.ToString();
            grid.Rows[idx].Cells["style"].Value = style;
            grid.Rows[idx].Cells["startAt"].Value = startAt.ToString();
        }
        AddRow(1, _pageCount, PageNumberStyles[0], 1);
        root.Controls.Add(grid, 0, 1);

        var rowBtns = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 8) };
        var addRowBtn = UiTheme.CreateSecondaryButton("+ Thêm dải trang", 150, 30);
        var removeRowBtn = UiTheme.CreateSecondaryButton("Xoá dải đã chọn", 150, 30);
        addRowBtn.Click += (_, _) => AddRow(1, _pageCount, PageNumberStyles[0], 1);
        removeRowBtn.Click += (_, _) =>
        {
            var toRemove = grid.SelectedRows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow).ToList();
            foreach (var r in toRemove) grid.Rows.Remove(r);
        };
        rowBtns.Controls.AddRange(new Control[] { addRowBtn, removeRowBtn });
        root.Controls.Add(rowBtns, 0, 2);

        var optRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
        optRow.Controls.Add(new Label { Text = "Vị trí:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        var posCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
        posCombo.Items.AddRange(new object[] { "Trái", "Giữa", "Phải" });
        posCombo.SelectedIndex = 1;
        optRow.Controls.Add(posCombo);
        optRow.Controls.Add(new Label { Text = "Mẫu chữ (dùng {Trang}):", AutoSize = true, Padding = new Padding(14, 6, 4, 0) });
        var templateBox = new TextBox { Width = 160, Text = "{Trang}" };
        optRow.Controls.Add(templateBox);
        optRow.Controls.Add(new Label { Text = "Cỡ chữ:", AutoSize = true, Padding = new Padding(14, 6, 4, 0) });
        var fontSizeNum = new NumericUpDown { Minimum = 6, Maximum = 24, Value = 10, Width = 56 };
        optRow.Controls.Add(fontSizeNum);
        root.Controls.Add(optRow, 0, 3);

        var btns = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancelBtn = UiTheme.CreateSecondaryButton("Huỷ", 84, 32);
        cancelBtn.DialogResult = DialogResult.Cancel;
        var okBtn = UiTheme.CreatePrimaryButton("Áp dụng & Lưu...", 150, 32);
        okBtn.DialogResult = DialogResult.OK;
        btns.Controls.Add(cancelBtn);
        btns.Controls.Add(okBtn);
        root.Controls.Add(btns, 0, 4);

        dlg.Controls.Add(root);
        dlg.AcceptButton = okBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var sections = new List<PageNumberSection>();
        foreach (DataGridViewRow r in grid.Rows)
        {
            if (r.IsNewRow) continue;
            if (!int.TryParse(Convert.ToString(r.Cells["from"].Value), out int from)) continue;
            if (!int.TryParse(Convert.ToString(r.Cells["to"].Value), out int to)) continue;
            if (from < 1 || to < from) continue;
            string style = Convert.ToString(r.Cells["style"].Value) is string s && PageNumberStyles.Contains(s) ? s : PageNumberStyles[0];
            if (!int.TryParse(Convert.ToString(r.Cells["startAt"].Value), out int startAt) || startAt < 0) startAt = 1;
            sections.Add(new PageNumberSection { FromPage = from, ToPage = to, Style = style, StartAt = startAt });
        }

        if (sections.Count == 0)
        {
            MessageBox.Show(this, "Chưa khai báo dải trang hợp lệ nào (cần Từ trang / Đến trang là số nguyên hợp lệ).", "Đánh số trang theo Section", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var saveDlg = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã đánh số trang theo Section",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_section_pagenum.pdf",
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            int total = doc.PageCount;
            double fontSize = (double)fontSizeNum.Value;
            var font = new XFont("Arial", fontSize, XFontStyleEx.Regular);
            var brush = new XSolidBrush(XColor.FromArgb(80, 80, 80));
            string template = templateBox.Text;
            string pos = (string)posCombo.SelectedItem!;
            const double marginPt = 28;

            for (int i = 0; i < total; i++)
            {
                int pageNum = i + 1;
                var section = FindSectionForPage(sections, pageNum);
                if (section == null) continue;

                int numberInSection = pageNum - section.FromPage + section.StartAt;
                string formatted = FormatSectionPageNumber(numberInSection, section.Style);
                if (string.IsNullOrEmpty(formatted)) continue;
                string text = template.Replace("{Trang}", formatted, StringComparison.OrdinalIgnoreCase);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var page = doc.Pages[i];
                double pw = page.Width.Point;
                double ph = page.Height.Point;
                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                var rect = new XRect(marginPt, ph - marginPt - fontSize - 4, Math.Max(20, pw - marginPt * 2), fontSize + 6);
                var format = pos switch
                {
                    "Trái" => XStringFormats.BottomLeft,
                    "Phải" => XStringFormats.BottomRight,
                    _ => XStringFormats.BottomCenter,
                };
                gfx.DrawString(text, font, brush, rect, format);
            }

            doc.Save(saveDlg.FileName);
            AppLogger.Info("SectionPageNum", $"Đã đánh số trang theo {sections.Count} dải -> '{saveDlg.FileName}'");
            MessageBox.Show(this, $"Đã đánh số trang theo Section và lưu thành \"{Path.GetFileName(saveDlg.FileName)}\".", "Đánh số trang theo Section", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SectionPageNum", "Đánh số trang theo Section thất bại", ex);
            MessageBox.Show(this, $"Đánh số trang theo Section thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
