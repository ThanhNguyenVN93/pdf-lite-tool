using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using PdfSharp.Pdf;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 1. Xuất / Nhập dữ liệu Form hàng loạt (AcroForm ↔ Excel / JSON)
    // ---------------------------------------------------------------
    private void OpenAcroFormBatchDataDialog()
    {
        using var dlg = new Form
        {
            Text = "Xuất / Nhập dữ liệu Biểu mẫu PDF (AcroForm ↔ Excel / JSON)",
            Width = 860,
            Height = 560,
            MinimumSize = new Size(740, 480),
            StartPosition = FormStartPosition.CenterParent,
        };

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(12, 8, 12, 6),
            BackColor = UiTheme.SurfaceAlt,
        };

        var pickPdfsBtn = new Button { Text = "+ Chọn các PDF biểu mẫu...", Width = 175, Height = 30 };
        var exportXlsxBtn = new Button { Text = "📊 Xuất ra Excel (.xlsx)...", Width = 165, Height = 30, Enabled = false };
        var exportJsonBtn = new Button { Text = "Xuất JSON...", Width = 105, Height = 30, Enabled = false };
        var fillFromJsonBtn = new Button { Text = "📥 Điền JSON vào PDF đang mở...", Width = 215, Height = 30 };
        topBar.Controls.AddRange(new Control[] { pickPdfsBtn, exportXlsxBtn, exportJsonBtn, fillFromJsonBtn });

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
            BackgroundColor = UiTheme.Surface,
        };

        var extractedHeaders = new List<string>();
        var extractedRows = new List<Dictionary<string, string>>();

        void LoadFormPdfs(string[] paths)
        {
            extractedHeaders.Clear();
            extractedRows.Clear();
            var allKeys = new LinkedHashSet<string>();
            allKeys.Add("TenFile");

            foreach (string path in paths)
            {
                try
                {
                    using var doc = SharpPdfReader.Open(path, SharpPdfOpenMode.Import);
                    var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["TenFile"] = Path.GetFileName(path)
                    };
                    ExtractAcroFormValues(doc, dict);
                    foreach (var k in dict.Keys) allKeys.Add(k);
                    extractedRows.Add(dict);
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("AcroFormData", $"Lỗi đọc '{path}': {ex.Message}");
                }
            }

            extractedHeaders.AddRange(allKeys);
            grid.Columns.Clear();
            grid.Rows.Clear();
            foreach (var h in extractedHeaders)
            {
                grid.Columns.Add(h, h);
            }
            foreach (var r in extractedRows)
            {
                var rowVals = extractedHeaders.Select(h => r.TryGetValue(h, out var v) ? v : "").ToArray();
                grid.Rows.Add(rowVals);
            }

            bool hasData = extractedRows.Count > 0;
            exportXlsxBtn.Enabled = hasData;
            exportJsonBtn.Enabled = hasData;
        }

        pickPdfsBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Multiselect = true,
                Title = "Chọn nhiều PDF biểu mẫu đã điền để trích xuất dữ liệu",
            };
            if (ofd.ShowDialog(dlg) == DialogResult.OK && ofd.FileNames.Length > 0)
            {
                LoadFormPdfs(ofd.FileNames);
            }
        };

        exportXlsxBtn.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "Excel (*.xlsx)|*.xlsx",
                Title = "Xuất dữ liệu biểu mẫu ra Excel",
                FileName = "DuLieuBieuMau.xlsx",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            var sheetRows = new List<List<string>> { extractedHeaders.ToList() };
            foreach (var r in extractedRows)
            {
                sheetRows.Add(extractedHeaders.Select(h => r.TryGetValue(h, out var v) ? v : "").ToList());
            }
            XlsxWriter.Save(sfd.FileName, new[] { new XlsxWriter.SheetData("BieuMau", sheetRows) });
            AppLogger.Info("AcroFormData", $"Đã xuất {extractedRows.Count} dòng -> '{sfd.FileName}'");
            MessageBox.Show(dlg, $"Đã xuất {extractedRows.Count} biểu mẫu ra Excel:\n{sfd.FileName}", "Xuất Excel", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        exportJsonBtn.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "JSON (*.json)|*.json",
                Title = "Xuất dữ liệu biểu mẫu ra JSON",
                FileName = "DuLieuBieuMau.json",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
            File.WriteAllText(sfd.FileName, JsonSerializer.Serialize(extractedRows, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
            MessageBox.Show(dlg, $"Đã xuất JSON:\n{sfd.FileName}", "Xuất JSON", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        fillFromJsonBtn.Click += (_, _) =>
        {
            if (_document == null || _filePath == null)
            {
                MessageBox.Show(dlg, "Hãy mở tệp PDF biểu mẫu trước khi điền dữ liệu JSON.", "Điền biểu mẫu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using var ofd = new OpenFileDialog
            {
                Filter = "JSON (*.json)|*.json",
                Title = "Chọn tệp JSON chứa cặp {tên_trường: giá_trị}",
            };
            if (ofd.ShowDialog(dlg) != DialogResult.OK) return;

            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF đã điền dữ liệu",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_filled.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                var values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ofd.FileName, Encoding.UTF8))
                    ?? new Dictionary<string, string>();
                using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
                int filled = FillAcroFormValues(doc, values);
                doc.Save(sfd.FileName);
                MessageBox.Show(dlg, $"Đã điền {filled} trường dữ liệu và lưu:\n{Path.GetFileName(sfd.FileName)}", "Điền biểu mẫu", MessageBoxButtons.OK, MessageBoxIcon.Information);
                LoadDocument(sfd.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(dlg, $"Điền biểu mẫu thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        dlg.Controls.Add(grid);
        dlg.Controls.Add(topBar);
        UiTheme.StyleDialog(dlg);

        if (!string.IsNullOrEmpty(_filePath) && File.Exists(_filePath))
        {
            LoadFormPdfs(new[] { _filePath });
        }
        dlg.ShowDialog(this);
    }

    private sealed class LinkedHashSet<T> : IEnumerable<T> where T : notnull
    {
        private readonly HashSet<T> _set = new();
        private readonly List<T> _list = new();
        public void Add(T item) { if (_set.Add(item)) _list.Add(item); }
        public IEnumerator<T> GetEnumerator() => _list.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static void ExtractAcroFormValues(PdfSharp.Pdf.PdfDocument doc, Dictionary<string, string> output)
    {
        var acro = doc.Internals.Catalog.Elements.GetDictionary("/AcroForm");
        var fields = acro?.Elements.GetArray("/Fields");
        if (fields == null) return;
        TraverseAcroFields(fields, "", output);
    }

    private static void TraverseAcroFields(PdfArray fields, string prefix, Dictionary<string, string> output)
    {
        for (int i = 0; i < fields.Elements.Count; i++)
        {
            var f = fields.Elements.GetDictionary(i);
            if (f == null) continue;
            string name = f.Elements.GetString("/T");
            string fullName = string.IsNullOrEmpty(prefix) ? name : (string.IsNullOrEmpty(name) ? prefix : $"{prefix}.{name}");

            var kids = f.Elements.GetArray("/Kids");
            if (kids != null && kids.Elements.Count > 0)
            {
                TraverseAcroFields(kids, fullName, output);
            }

            if (!string.IsNullOrEmpty(fullName) && f.Elements.ContainsKey("/V"))
            {
                var vEl = f.Elements["/V"];
                string val = vEl is PdfName pn ? pn.Value.TrimStart('/') : (f.Elements.GetString("/V") ?? vEl?.ToString() ?? "");
                output[fullName] = val;
            }
        }
    }

    private static int FillAcroFormValues(PdfSharp.Pdf.PdfDocument doc, Dictionary<string, string> values)
    {
        var acro = doc.Internals.Catalog.Elements.GetDictionary("/AcroForm");
        var fields = acro?.Elements.GetArray("/Fields");
        if (acro == null || fields == null) return 0;
        acro.Elements["/NeedAppearances"] = new PdfBoolean(true);

        var lookup = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        int count = 0;
        for (int i = 0; i < fields.Elements.Count; i++)
        {
            var f = fields.Elements.GetDictionary(i);
            if (f == null) continue;
            string name = f.Elements.GetString("/T");
            if (!string.IsNullOrEmpty(name) && lookup.TryGetValue(name, out string? val))
            {
                string ft = f.Elements.GetName("/FT");
                if (ft == "/Btn")
                {
                    bool checkedVal = val.Equals("true", StringComparison.OrdinalIgnoreCase) || val == "1" || val.Equals("Yes", StringComparison.OrdinalIgnoreCase);
                    f.Elements["/V"] = new PdfName(checkedVal ? "/Yes" : "/Off");
                }
                else
                {
                    f.Elements["/V"] = new PdfString(val, PdfStringEncoding.Unicode);
                }
                count++;
            }
        }
        return count;
    }

    // ---------------------------------------------------------------
    // 2. Đọc & Hiển thị Hóa đơn điện tử Việt Nam (.xml + .pdf)
    // ---------------------------------------------------------------
    private void OpenVietnamEInvoiceViewerDialog()
    {
        XDocument? xDoc = null;
        string sourceLabel = "";

        // Thử tìm tệp .xml đính kèm ngay trong PDF đang mở
        if (!string.IsNullOrEmpty(_filePath) && File.Exists(_filePath))
        {
            try
            {
                using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
                var atts = new List<PdfAttachmentItem>();
                ExtractEmbeddedFilesFromPdf(doc, atts);
                var xmlAtt = atts.FirstOrDefault(a => a.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
                if (xmlAtt != null)
                {
                    using var ms = new MemoryStream(xmlAtt.Data);
                    xDoc = XDocument.Load(ms);
                    sourceLabel = $"XML nhúng trong PDF: {xmlAtt.Name}";
                }
            }
            catch { }
        }

        if (xDoc == null)
        {
            using var ofd = new OpenFileDialog
            {
                Filter = "Hóa đơn điện tử XML (*.xml)|*.xml",
                Title = "Chọn tệp XML hóa đơn điện tử (TT78/2021)",
            };
            if (ofd.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                xDoc = XDocument.Load(ofd.FileName);
                sourceLabel = Path.GetFileName(ofd.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Không đọc được tệp XML:\n{ex.Message}", "Hóa đơn điện tử", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }

        string FindVal(params string[] localNames)
        {
            foreach (string ln in localNames)
            {
                var el = xDoc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals(ln, StringComparison.OrdinalIgnoreCase) && !e.HasElements);
                if (el != null && !string.IsNullOrWhiteSpace(el.Value)) return el.Value.Trim();
            }
            return "";
        }

        string FindInSection(string sectionLocalName, params string[] fieldLocalNames)
        {
            var sec = xDoc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals(sectionLocalName, StringComparison.OrdinalIgnoreCase));
            if (sec == null) return "";
            foreach (string ln in fieldLocalNames)
            {
                var el = sec.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals(ln, StringComparison.OrdinalIgnoreCase) && !e.HasElements);
                if (el != null && !string.IsNullOrWhiteSpace(el.Value)) return el.Value.Trim();
            }
            return "";
        }

        string kyHieu = FindVal("KHHDon", "Serial");
        string soHd = FindVal("SHDon", "InvoiceNo");
        string ngayLap = FindVal("NLap", "ArisingDate");
        string tenBan = FindInSection("NBan", "Ten", "ComName");
        string mstBan = FindInSection("NBan", "MST", "ComTaxCode");
        string tenMua = FindInSection("NMua", "Ten", "HVTNMHang", "CusName");
        string mstMua = FindInSection("NMua", "MST", "CusTaxCode");
        string tongTruocThue = FindVal("TgTCThue", "Total");
        string tienThue = FindVal("TgTThue", "VATAmount");
        string tongThanhToan = FindVal("TgTTTBSo", "Amount");
        string bangChu = FindVal("TgTTTBChu", "AmountInWords");
        bool hasXmlSig = xDoc.Descendants().Any(e => e.Name.LocalName.Equals("Signature", StringComparison.OrdinalIgnoreCase));

        using var dlg = new Form
        {
            Text = $"Hóa đơn điện tử VN — {sourceLabel}",
            Width = 880,
            Height = 600,
            MinimumSize = new Size(740, 480),
            StartPosition = FormStartPosition.CenterParent,
        };

        var infoBox = new TextBox
        {
            Dock = DockStyle.Top,
            Multiline = true,
            ReadOnly = true,
            Height = 135,
            Font = new Font("Segoe UI", 9.5f),
            BackColor = UiTheme.SurfaceAlt,
            Text = string.Join(Environment.NewLine, new[]
            {
                $"Ký hiệu / Số HĐ: {kyHieu}  —  Số: {soHd}   |   Ngày lập: {ngayLap}   |   Chữ ký số XML: {(hasXmlSig ? "✓ Có chữ ký số (<Signature>)" : "Không phát hiện")}",
                $"Đơn vị bán: {tenBan}  (MST: {mstBan})",
                $"Người mua:  {tenMua}  (MST: {mstMua})",
                $"Tiền hàng: {tongTruocThue}   |   Thuế GTGT: {tienThue}   |   Tổng thanh toán: {tongThanhToan}",
                $"Bằng chữ: {bangChu}"
            }),
        };

        var itemsView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
        };
        itemsView.Columns.Add("STT", 50);
        itemsView.Columns.Add("Tên hàng hóa / dịch vụ", 330);
        itemsView.Columns.Add("ĐVT", 75);
        itemsView.Columns.Add("Số lượng", 85);
        itemsView.Columns.Add("Đơn giá", 120);
        itemsView.Columns.Add("Thành tiền", 130);

        var itemNodes = xDoc.Descendants().Where(e =>
            e.Name.LocalName.Equals("HHDVu", StringComparison.OrdinalIgnoreCase) ||
            e.Name.LocalName.Equals("Product", StringComparison.OrdinalIgnoreCase)).ToList();

        var exportRows = new List<List<string>> { new() { "STT", "TenHangHoa", "DVT", "SoLuong", "DonGia", "ThanhTien" } };

        int idx = 1;
        foreach (var node in itemNodes)
        {
            string GetChild(params string[] names)
            {
                foreach (var n in names)
                {
                    var c = node.Elements().FirstOrDefault(x => x.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase));
                    if (c != null) return c.Value.Trim();
                }
                return "";
            }

            string stt = GetChild("STT"); if (string.IsNullOrEmpty(stt)) stt = idx.ToString();
            string name = GetChild("THHDVu", "ProdName");
            string unit = GetChild("DVTinh", "ProdUnit");
            string qty = GetChild("SLuong", "ProdQuantity");
            string price = GetChild("DGia", "ProdPrice");
            string amt = GetChild("ThTien", "Total", "Amount");

            var lv = new ListViewItem(stt);
            lv.SubItems.Add(name);
            lv.SubItems.Add(unit);
            lv.SubItems.Add(qty);
            lv.SubItems.Add(price);
            lv.SubItems.Add(amt);
            itemsView.Items.Add(lv);
            exportRows.Add(new List<string> { stt, name, unit, qty, price, amt });
            idx++;
        }

        var bottomBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 6, 10, 6) };
        var closeBtn = new Button { Text = "Đóng", DialogResult = DialogResult.Cancel, Width = 84, Height = 30 };
        var excelBtn = new Button { Text = "📊 Xuất bảng kê Excel (.xlsx)...", Width = 205, Height = 30 };
        bottomBar.Controls.AddRange(new Control[] { closeBtn, excelBtn });

        excelBtn.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "Excel (*.xlsx)|*.xlsx",
                Title = "Xuất bảng kê hóa đơn điện tử",
                FileName = $"HoaDon_{soHd}.xlsx",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;
            XlsxWriter.Save(sfd.FileName, new[] { new XlsxWriter.SheetData("HoaDon", exportRows) });
            MessageBox.Show(dlg, $"Đã xuất Excel:\n{sfd.FileName}", "Hóa đơn điện tử", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        dlg.Controls.Add(itemsView);
        dlg.Controls.Add(infoBox);
        dlg.Controls.Add(bottomBar);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }
}
