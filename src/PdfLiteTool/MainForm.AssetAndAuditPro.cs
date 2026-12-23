using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net.Http;
using System.Runtime.InteropServices;
using PdfSharp.Pdf;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private sealed class ExtractedPdfImageItem
    {
        public int PageNumber { get; init; }
        public string ObjectKey { get; init; } = "";
        public int Width { get; init; }
        public int Height { get; init; }
        public string Extension { get; init; } = "jpg";
        public byte[] FileBytes { get; init; } = Array.Empty<byte>();
    }

    // ---------------------------------------------------------------
    // 1. Trích xuất toàn bộ Ảnh gốc bên trong PDF (Extract Raw Images)
    // ---------------------------------------------------------------
    private void OpenExtractRawImagesDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi trích xuất ảnh gốc.", "Trích xuất ảnh gốc", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var images = new List<ExtractedPdfImageItem>();
        Cursor = Cursors.WaitCursor;
        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            var visited = new HashSet<string>();

            for (int p = 0; p < doc.PageCount; p++)
            {
                var res = doc.Pages[p].Elements.GetDictionary("/Resources");
                var xObjs = res?.Elements.GetDictionary("/XObject");
                if (xObjs == null) continue;

                foreach (string key in xObjs.Elements.Keys)
                {
                    var xo = xObjs.Elements.GetDictionary(key);
                    if (xo?.Stream?.Value == null) continue;
                    if (xo.Elements.GetName("/Subtype") != "/Image") continue;

                    string objId = xo.Reference?.ObjectID.ToString() ?? $"{p}_{key}";
                    if (!visited.Add(objId)) continue;

                    int w = xo.Elements.GetInteger("/Width");
                    int h = xo.Elements.GetInteger("/Height");
                    if (w <= 0 || h <= 0) continue;

                    if (IsJpegImage(xo))
                    {
                        images.Add(new ExtractedPdfImageItem
                        {
                            PageNumber = p + 1,
                            ObjectKey = key.TrimStart('/'),
                            Width = w,
                            Height = h,
                            Extension = "jpg",
                            FileBytes = xo.Stream.Value,
                        });
                    }
                    else
                    {
                        byte[]? pngBytes = TryDecodeRawPdfImageToPng(xo, w, h);
                        if (pngBytes != null)
                        {
                            images.Add(new ExtractedPdfImageItem
                            {
                                PageNumber = p + 1,
                                ObjectKey = key.TrimStart('/'),
                                Width = w,
                                Height = h,
                                Extension = "png",
                                FileBytes = pngBytes,
                            });
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Lỗi quét ảnh trong PDF:\n{ex.Message}", "Trích xuất ảnh gốc", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        if (images.Count == 0)
        {
            MessageBox.Show(this, "Không tìm thấy ảnh gốc nào (hoặc ảnh dùng chuẩn nén đặc biệt) trong tệp PDF này.", "Trích xuất ảnh gốc", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Trích xuất ảnh gốc trong PDF ({images.Count} ảnh) — {Path.GetFileName(_filePath)}",
            Width = 780,
            Height = 520,
            MinimumSize = new Size(660, 420),
            StartPosition = FormStartPosition.CenterParent,
        };

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(10, 8, 10, 6),
            BackColor = UiTheme.SurfaceAlt,
        };
        var selAllBtn = new Button { Text = "Chọn tất cả", Width = 95, Height = 28 };
        var unselAllBtn = new Button { Text = "Bỏ chọn", Width = 80, Height = 28 };
        var exportBtn = new Button { Text = "⬇ Trích xuất ảnh đã chọn...", Width = 185, Height = 28 };
        topBar.Controls.AddRange(new Control[] { selAllBtn, unselAllBtn, exportBtn });

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterDistance = 440 };
        var listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            GridLines = true,
        };
        listView.Columns.Add("Trang", 60);
        listView.Columns.Add("Tên / ID", 95);
        listView.Columns.Add("Kích thước", 110);
        listView.Columns.Add("Định dạng", 75);
        listView.Columns.Add("Dung lượng", 85);

        foreach (var img in images)
        {
            var lv = new ListViewItem($"Tr.{img.PageNumber}") { Checked = true, Tag = img };
            lv.SubItems.Add(img.ObjectKey);
            lv.SubItems.Add($"{img.Width} × {img.Height}");
            lv.SubItems.Add(img.Extension.ToUpperInvariant());
            lv.SubItems.Add(FormatFileSize(img.FileBytes.Length));
            listView.Items.Add(lv);
        }

        var previewBox = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = UiTheme.CanvasBg, Padding = new Padding(10) };

        listView.SelectedIndexChanged += (_, _) =>
        {
            if (listView.SelectedItems.Count == 0) return;
            var item = (ExtractedPdfImageItem)listView.SelectedItems[0].Tag!;
            try
            {
                using var ms = new MemoryStream(item.FileBytes);
                var old = previewBox.Image;
                previewBox.Image = Image.FromStream(ms);
                old?.Dispose();
            }
            catch { }
        };

        selAllBtn.Click += (_, _) => { foreach (ListViewItem it in listView.Items) it.Checked = true; };
        unselAllBtn.Click += (_, _) => { foreach (ListViewItem it in listView.Items) it.Checked = false; };

        exportBtn.Click += (_, _) =>
        {
            var selected = listView.CheckedItems.Cast<ListViewItem>().Select(i => (ExtractedPdfImageItem)i.Tag!).ToList();
            if (selected.Count == 0) return;

            using var fbd = new FolderBrowserDialog { Description = "Chọn thư mục lưu các ảnh gốc" };
            if (fbd.ShowDialog(dlg) != DialogResult.OK) return;

            int idx = 1;
            string prefix = Path.GetFileNameWithoutExtension(_filePath);
            foreach (var img in selected)
            {
                string outFile = Path.Combine(fbd.SelectedPath, $"{prefix}_p{img.PageNumber:000}_{idx:000}.{img.Extension}");
                File.WriteAllBytes(outFile, img.FileBytes);
                idx++;
            }

            AppLogger.Info("ExtractRawImages", $"Đã trích xuất {selected.Count} ảnh gốc -> '{fbd.SelectedPath}'");
            MessageBox.Show(dlg, $"Đã trích xuất {selected.Count} ảnh gốc vào:\n{fbd.SelectedPath}", "Trích xuất ảnh gốc", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{fbd.SelectedPath}\"") { UseShellExecute = true });
        };

        split.Panel1.Controls.Add(listView);
        split.Panel2.Controls.Add(previewBox);
        dlg.Controls.Add(split);
        dlg.Controls.Add(topBar);
        UiTheme.StyleDialog(dlg);
        if (listView.Items.Count > 0) listView.Items[0].Selected = true;
        dlg.ShowDialog(this);
    }

    private static byte[]? TryDecodeRawPdfImageToPng(PdfDictionary xo, int width, int height)
    {
        try
        {
            int bpc = xo.Elements.GetInteger("/BitsPerComponent");
            if (bpc != 0 && bpc != 8) return null;

            string cs = xo.Elements.GetName("/ColorSpace");
            int channels = cs == "/DeviceGray" ? 1 : (cs == "/DeviceRGB" || string.IsNullOrEmpty(cs) ? 3 : 0);
            if (channels == 0) return null;

            byte[] raw = xo.Stream.UnfilteredValue;
            if (raw == null || raw.Length < width * height * channels) return null;

            PixelFormat fmt = channels == 1 ? PixelFormat.Format8bppIndexed : PixelFormat.Format24bppRgb;
            using var bmp = new Bitmap(width, height, fmt);
            if (channels == 1)
            {
                var pal = bmp.Palette;
                for (int i = 0; i < 256; i++) pal.Entries[i] = Color.FromArgb(i, i, i);
                bmp.Palette = pal;
            }

            var bd = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, fmt);
            try
            {
                int rowBytes = width * channels;
                for (int y = 0; y < height; y++)
                {
                    IntPtr dst = IntPtr.Add(bd.Scan0, y * bd.Stride);
                    if (channels == 1)
                    {
                        Marshal.Copy(raw, y * rowBytes, dst, rowBytes);
                    }
                    else
                    {
                        // PDF RGB -> GDI+ BGR
                        byte[] line = new byte[rowBytes];
                        int srcOff = y * rowBytes;
                        for (int x = 0; x < width; x++)
                        {
                            line[x * 3 + 0] = raw[srcOff + x * 3 + 2];
                            line[x * 3 + 1] = raw[srcOff + x * 3 + 1];
                            line[x * 3 + 2] = raw[srcOff + x * 3 + 0];
                        }
                        Marshal.Copy(line, 0, dst, rowBytes);
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }

            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    // ---------------------------------------------------------------
    // 2. Kiểm tra Font nhúng & Liên kết hỏng (Print & Link Auditor)
    // ---------------------------------------------------------------
    private void OpenPrintAndLinkAuditorDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi kiểm tra Font & Liên kết.", "Kiểm tra Font & Link", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var fontRows = new List<(string Name, string Type, bool Embedded, string Pages)>();
        var linkRows = new List<(int Page, string Kind, string Target, string Status)>();

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            var fontMap = new Dictionary<string, (string Type, bool Embedded, HashSet<int> Pages)>(StringComparer.OrdinalIgnoreCase);

            for (int p = 0; p < doc.PageCount; p++)
            {
                var res = doc.Pages[p].Elements.GetDictionary("/Resources");
                var fonts = res?.Elements.GetDictionary("/Font");
                if (fonts != null)
                {
                    foreach (var k in fonts.Elements.Keys)
                    {
                        var f = fonts.Elements.GetDictionary(k);
                        if (f == null) continue;
                        string baseFont = f.Elements.GetName("/BaseFont").TrimStart('/');
                        if (string.IsNullOrEmpty(baseFont)) baseFont = k.TrimStart('/');
                        string subType = f.Elements.GetName("/Subtype").TrimStart('/');

                        bool isEmbedded = false;
                        var fd = f.Elements.GetDictionary("/FontDescriptor");
                        if (fd != null)
                        {
                            isEmbedded = fd.Elements.ContainsKey("/FontFile") ||
                                         fd.Elements.ContainsKey("/FontFile2") ||
                                         fd.Elements.ContainsKey("/FontFile3");
                        }
                        else if (subType == "Type0")
                        {
                            var descArr = f.Elements.GetArray("/DescendantFonts");
                            var cid = descArr?.Elements.GetDictionary(0);
                            var cidFd = cid?.Elements.GetDictionary("/FontDescriptor");
                            if (cidFd != null)
                            {
                                isEmbedded = cidFd.Elements.ContainsKey("/FontFile") ||
                                             cidFd.Elements.ContainsKey("/FontFile2") ||
                                             cidFd.Elements.ContainsKey("/FontFile3");
                            }
                        }

                        if (!fontMap.TryGetValue(baseFont, out var entry))
                        {
                            entry = (subType, isEmbedded, new HashSet<int>());
                            fontMap[baseFont] = entry;
                        }
                        entry.Pages.Add(p + 1);
                    }
                }

                // Kiểm tra Annotations /Link
                var annots = doc.Pages[p].Elements.GetArray("/Annots");
                if (annots != null)
                {
                    for (int a = 0; a < annots.Elements.Count; a++)
                    {
                        var an = annots.Elements.GetDictionary(a);
                        if (an == null || an.Elements.GetName("/Subtype") != "/Link") continue;
                        var action = an.Elements.GetDictionary("/A");
                        string uri = action?.Elements.GetString("/URI") ?? "";
                        if (!string.IsNullOrEmpty(uri))
                        {
                            bool validSyntax = Uri.TryCreate(uri, UriKind.Absolute, out _);
                            linkRows.Add((p + 1, "Web URI", uri, validSyntax ? "Chưa kiểm tra HTTP" : "⚠ URL sai cú pháp"));
                        }
                        else if (action != null || an.Elements.ContainsKey("/Dest"))
                        {
                            linkRows.Add((p + 1, "Nội bộ", "(Nhảy trang / GoTo)", "✓ Hợp lệ"));
                        }
                        else
                        {
                            linkRows.Add((p + 1, "Liên kết rỗng", "(Không có đích)", "⚠ Thiếu đích đến"));
                        }
                    }
                }
            }

            foreach (var kv in fontMap.OrderBy(x => x.Value.Embedded).ThenBy(x => x.Key))
            {
                var pList = kv.Value.Pages.OrderBy(x => x).Take(8).Select(x => x.ToString());
                string pStr = string.Join(", ", pList) + (kv.Value.Pages.Count > 8 ? "..." : "");
                fontRows.Add((kv.Key, kv.Value.Type, kv.Value.Embedded, pStr));
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Kiểm tra thất bại:\n{ex.Message}", "Kiểm tra Font & Link", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Kiểm tra Font nhúng & Liên kết — {Path.GetFileName(_filePath)}",
            Width = 820,
            Height = 540,
            MinimumSize = new Size(700, 440),
            StartPosition = FormStartPosition.CenterParent,
        };

        var tabs = new TabControl { Dock = DockStyle.Fill };

        // Tab 1: Fonts
        var fontTab = new TabPage($"Font chữ ({fontRows.Count})");
        var fontList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true };
        fontList.Columns.Add("Tên Font", 240);
        fontList.Columns.Add("Loại", 95);
        fontList.Columns.Add("Trạng thái nhúng", 190);
        fontList.Columns.Add("Xuất hiện ở trang", 220);

        int missingFonts = 0;
        foreach (var f in fontRows)
        {
            if (!f.Embedded) missingFonts++;
            var lv = new ListViewItem(f.Name);
            lv.SubItems.Add(f.Type);
            lv.SubItems.Add(f.Embedded ? "✓ Đã nhúng (An toàn in)" : "⚠ Chưa nhúng (Dễ lỗi font)");
            lv.SubItems.Add(f.Pages);
            if (!f.Embedded) lv.ForeColor = Color.DarkRed;
            fontList.Items.Add(lv);
        }

        var fontSummary = new Label
        {
            Dock = DockStyle.Top,
            Height = 32,
            Padding = new Padding(10, 6, 10, 4),
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            Text = missingFonts == 0
                ? $"✓ Tuyệt vời: Toàn bộ {fontRows.Count} font đều đã được nhúng vào PDF."
                : $"⚠ Cảnh báo: Có {missingFonts}/{fontRows.Count} font chưa nhúng (nên dùng 'Làm phẳng PDF' trước khi gửi nhà in).",
        };
        fontTab.Controls.Add(fontList);
        fontTab.Controls.Add(fontSummary);

        // Tab 2: Links
        var linkTab = new TabPage($"Liên kết ({linkRows.Count})");
        var linkTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(8, 6, 8, 4) };
        var checkHttpBtn = new Button { Text = "🌐 Kiểm tra URL sống/chết", Width = 185, Height = 28 };
        linkTop.Controls.Add(checkHttpBtn);

        var linkList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true };
        linkList.Columns.Add("Trang", 60);
        linkList.Columns.Add("Loại", 95);
        linkList.Columns.Add("Đích đến / URL", 380);
        linkList.Columns.Add("Trạng thái", 200);
        foreach (var l in linkRows)
        {
            var lv = new ListViewItem($"Tr.{l.Page}");
            lv.SubItems.Add(l.Kind);
            lv.SubItems.Add(l.Target);
            lv.SubItems.Add(l.Status);
            linkList.Items.Add(lv);
        }

        checkHttpBtn.Click += async (_, _) =>
        {
            checkHttpBtn.Enabled = false;
            checkHttpBtn.Text = "Đang kiểm tra...";
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            for (int i = 0; i < linkList.Items.Count; i++)
            {
                var lv = linkList.Items[i];
                if (lv.SubItems[1].Text != "Web URI") continue;
                string url = lv.SubItems[2].Text;
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Head, url);
                    using var resp = await http.SendAsync(req);
                    lv.SubItems[3].Text = resp.IsSuccessStatusCode ? $"✓ OK ({(int)resp.StatusCode})" : $"⚠ HTTP {(int)resp.StatusCode}";
                }
                catch
                {
                    lv.SubItems[3].Text = "✗ Không truy cập được";
                }
            }
            checkHttpBtn.Text = "🌐 Kiểm tra URL sống/chết";
            checkHttpBtn.Enabled = true;
        };

        linkTab.Controls.Add(linkList);
        linkTab.Controls.Add(linkTop);

        tabs.TabPages.Add(fontTab);
        tabs.TabPages.Add(linkTab);
        dlg.Controls.Add(tabs);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }
}
