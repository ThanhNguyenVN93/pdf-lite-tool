using System.Drawing.Imaging;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PdfiumViewer;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private static readonly HttpClient SharedAiHttpClient = new() { Timeout = TimeSpan.FromSeconds(90) };
    private static readonly string AiSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "ai_settings.json");

    // ---------------------------------------------------------------
    // D. Phân tích dung lượng PDF & Tối ưu hoá sâu (Size Inspector)
    // ---------------------------------------------------------------
    private void OpenPdfSizeInspectorDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi phân tích dung lượng.", "Phân tích dung lượng PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        long totalFileBytes = new FileInfo(_filePath).Length;
        long imageBytes = 0;
        int jpegCount = 0;
        int otherImgCount = 0;
        long contentBytes = 0;
        long fontBytes = 0;
        long attachBytes = 0;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Import);
            var visitedIds = new HashSet<string>();

            foreach (var page in doc.Pages)
            {
                if (page.Contents?.Elements != null)
                {
                    for (int c = 0; c < page.Contents.Elements.Count; c++)
                    {
                        var st = page.Contents.Elements.GetDictionary(c);
                        if (st?.Stream?.Value != null) contentBytes += st.Stream.Value.Length;
                    }
                }

                var res = page.Elements.GetDictionary("/Resources");
                var xObjs = res?.Elements.GetDictionary("/XObject");
                if (xObjs != null)
                {
                    foreach (var k in xObjs.Elements.Keys)
                    {
                        var xo = xObjs.Elements.GetDictionary(k);
                        if (xo?.Stream?.Value == null) continue;
                        string keyId = xo.Reference?.ObjectID.ToString() ?? Guid.NewGuid().ToString();
                        if (!visitedIds.Add(keyId)) continue;
                        if (xo.Elements.GetName("/Subtype") == "/Image")
                        {
                            imageBytes += xo.Stream.Value.Length;
                            if (IsJpegImage(xo)) jpegCount++; else otherImgCount++;
                        }
                    }
                }

                var fonts = res?.Elements.GetDictionary("/Font");
                if (fonts != null)
                {
                    foreach (var k in fonts.Elements.Keys)
                    {
                        var f = fonts.Elements.GetDictionary(k);
                        var fd = f?.Elements.GetDictionary("/FontDescriptor");
                        if (fd == null) continue;
                        foreach (string ffKey in new[] { "/FontFile", "/FontFile2", "/FontFile3" })
                        {
                            var ff = fd.Elements.GetDictionary(ffKey);
                            if (ff?.Stream?.Value == null) continue;
                            string keyId = ff.Reference?.ObjectID.ToString() ?? Guid.NewGuid().ToString();
                            if (visitedIds.Add(keyId)) fontBytes += ff.Stream.Value.Length;
                        }
                    }
                }
            }

            var attList = new List<PdfAttachmentItem>();
            ExtractEmbeddedFilesFromPdf(doc, attList);
            attachBytes = attList.Sum(a => (long)a.Data.Length);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể phân tích cấu trúc PDF:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        long accounted = imageBytes + contentBytes + fontBytes + attachBytes;
        long otherBytes = Math.Max(0, totalFileBytes - accounted);

        using var dlg = new Form
        {
            Text = $"Phân tích dung lượng & Tối ưu sâu — {Path.GetFileName(_filePath)}",
            Width = 560,
            Height = 470,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        layout.Controls.Add(new Label
        {
            Text = $"Tổng dung lượng tệp: {FormatFileSize(totalFileBytes)} ({_pageCount} trang)",
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10),
        });

        void AddStatRow(string label, long bytes)
        {
            double pct = totalFileBytes > 0 ? (bytes * 100.0 / totalFileBytes) : 0;
            var row = new Panel { Width = 510, Height = 32, Margin = new Padding(0, 0, 0, 4) };
            var lbl = new Label { Text = $"{label}: {FormatFileSize(bytes)} ({pct:F1}%)", Dock = DockStyle.Top, Height = 18 };
            var bar = new ProgressBar { Dock = DockStyle.Bottom, Height = 8, Maximum = 100, Value = Math.Clamp((int)Math.Round(pct), 0, 100) };
            row.Controls.Add(lbl);
            row.Controls.Add(bar);
            layout.Controls.Add(row);
        }

        AddStatRow($"Hình ảnh nhúng ({jpegCount} JPEG, {otherImgCount} ảnh khác)", imageBytes);
        AddStatRow("Luồng nội dung trang (Văn bản & Vector)", contentBytes);
        AddStatRow("Font chữ nhúng", fontBytes);
        AddStatRow("Tệp đính kèm nhúng bên trong", attachBytes);
        AddStatRow("Cấu trúc PDF, Metadata & Khác", otherBytes);

        layout.Controls.Add(new Label { Text = "TUỲ CHỌN NÉN & HẠ DPI SÂU:", Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 12, 0, 6) });

        var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 510, Margin = new Padding(0, 0, 0, 8) };
        modeCombo.Items.AddRange(new object[]
        {
            "Nén giữ nguyên chữ vector (nén luồng + nén lại ảnh JPEG 70%)",
            "Hạ DPI toàn trang xuống 150 DPI + JPEG 75% (Cân bằng đọc rõ)",
            "Hạ DPI toàn trang xuống 110 DPI + JPEG 65% (Tối ưu gửi Email)",
            "Hạ DPI toàn trang xuống 85 DPI + JPEG 55% (Siêu nhẹ)"
        });
        modeCombo.SelectedIndex = 2;
        layout.Controls.Add(modeCombo);

        var btns = new FlowLayoutPanel { Width = 510, Height = 42, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0, 8, 0, 0) };
        var cancelBtn = new Button { Text = "Đóng", DialogResult = DialogResult.Cancel, Width = 84, Height = 32 };
        var optimizeBtn = new Button { Text = "Tối ưu & Lưu PDF...", DialogResult = DialogResult.OK, Width = 155, Height = 32 };
        btns.Controls.AddRange(new Control[] { cancelBtn, optimizeBtn });
        layout.Controls.Add(btns);

        dlg.Controls.Add(layout);
        dlg.AcceptButton = optimizeBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã tối ưu dung lượng",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_toiuu.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        int mode = modeCombo.SelectedIndex;
        Cursor = Cursors.WaitCursor;
        BeginProgress("Đang tối ưu dung lượng PDF...", _pageCount);
        try
        {
            if (mode == 0)
            {
                ApplyBatchPipelineToPdf(_filePath, sfd.FileName, new BatchPipelineOptions { Compress = true, JpegQuality = 70 });
            }
            else
            {
                float dpi = mode switch { 1 => 150f, 3 => 85f, _ => 110f };
                int quality = mode switch { 1 => 75, 3 => 55, _ => 65 };
                var jpegEncoder = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
                using var encParams = new EncoderParameters(1);
                encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);

                using var output = new SharpPdfDocument();
                output.Options.CompressContentStreams = true;
                for (int i = 0; i < _pageCount; i++)
                {
                    ReportProgress(i + 1, _pageCount, $"Hạ DPI trang {i + 1}/{_pageCount}");
                    var sz = _document.PageSizes[i];
                    int wPx = Math.Max(4, (int)Math.Round(sz.Width / 72f * dpi));
                    int hPx = Math.Max(4, (int)Math.Round(sz.Height / 72f * dpi));
                    using var bmp = _document.Render(i, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                    using var ms = new MemoryStream();
                    bmp.Save(ms, jpegEncoder, encParams);
                    ms.Position = 0;

                    var page = output.AddPage();
                    page.Width = XUnit.FromPoint(sz.Width);
                    page.Height = XUnit.FromPoint(sz.Height);
                    using var xImg = XImage.FromStream(ms);
                    using var gfx = XGraphics.FromPdfPage(page);
                    gfx.DrawImage(xImg, 0, 0, page.Width.Point, page.Height.Point);
                }
                output.Save(sfd.FileName);
            }

            long afterBytes = new FileInfo(sfd.FileName).Length;
            AppLogger.Info("SizeInspector", $"Tối ưu '{_filePath}': {FormatFileSize(totalFileBytes)} -> {FormatFileSize(afterBytes)} (mode={mode})");
            MessageBox.Show(this, $"Đã tối ưu: {FormatFileSize(totalFileBytes)} → {FormatFileSize(afterBytes)}", "Phân tích & Tối ưu PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(sfd.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SizeInspector", "Tối ưu PDF thất bại", ex);
            MessageBox.Show(this, $"Tối ưu thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    // ---------------------------------------------------------------
    // E. Hỏi đáp & Rà soát tài liệu với AI (Chat with PDF)
    // ---------------------------------------------------------------
    private sealed class AiChatConfig
    {
        public int ProviderIndex { get; set; } // 0=Ollama Local, 1=Gemini API, 2=OpenAI Compatible
        public string Endpoint { get; set; } = "http://localhost:11434/api/chat";
        public string Model { get; set; } = "qwen2.5:7b";
        public string ApiKey { get; set; } = "";
    }

    private void OpenAiChatPdfDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi hỏi đáp với AI.", "Hỏi đáp PDF cùng AI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var cfg = LoadAiConfig();

        using var dlg = new Form
        {
            Text = $"Hỏi đáp & Rà soát tài liệu với AI — {Path.GetFileName(_filePath)}",
            Width = 880,
            Height = 640,
            MinimumSize = new Size(740, 520),
            StartPosition = FormStartPosition.CenterParent,
        };

        var settingsBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(10, 8, 10, 6),
            BackColor = UiTheme.SurfaceAlt,
        };

        var providerCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
        providerCombo.Items.AddRange(new object[] { "Ollama (Local)", "Gemini API", "OpenAI / Tương thích" });
        providerCombo.SelectedIndex = Math.Clamp(cfg.ProviderIndex, 0, 2);

        var modelBox = new TextBox { Text = cfg.Model, Width = 145, PlaceholderText = "Tên model..." };
        var keyBox = new TextBox { Text = cfg.ApiKey, Width = 190, UseSystemPasswordChar = true, PlaceholderText = "API Key (bỏ trống nếu Ollama)" };
        var endpointBox = new TextBox { Text = cfg.Endpoint, Width = 220, PlaceholderText = "Endpoint URL" };

        providerCombo.SelectedIndexChanged += (_, _) =>
        {
            if (providerCombo.SelectedIndex == 0)
            {
                endpointBox.Text = "http://localhost:11434/api/chat";
                if (modelBox.Text.StartsWith("gemini", StringComparison.OrdinalIgnoreCase) || modelBox.Text.StartsWith("gpt", StringComparison.OrdinalIgnoreCase))
                    modelBox.Text = "qwen2.5:7b";
            }
            else if (providerCombo.SelectedIndex == 1)
            {
                endpointBox.Text = "https://generativelanguage.googleapis.com/v1beta/models";
                if (!modelBox.Text.StartsWith("gemini", StringComparison.OrdinalIgnoreCase))
                    modelBox.Text = "gemini-2.5-flash";
            }
            else
            {
                endpointBox.Text = "https://api.openai.com/v1/chat/completions";
                if (!modelBox.Text.StartsWith("gpt", StringComparison.OrdinalIgnoreCase))
                    modelBox.Text = "gpt-4o-mini";
            }
        };

        settingsBar.Controls.AddRange(new Control[]
        {
            providerCombo,
            new Label { Text = "Model:", AutoSize = true, Margin = new Padding(6, 6, 2, 0) },
            modelBox,
            new Label { Text = "Key:", AutoSize = true, Margin = new Padding(6, 6, 2, 0) },
            keyBox,
            endpointBox
        });

        var quickBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 38,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(10, 4, 10, 4),
        };
        var sumChip = new Button { Text = "📝 Tóm tắt toàn bộ", Width = 135, Height = 28 };
        var riskChip = new Button { Text = "⚖️ Rà soát rủi ro hợp đồng", Width = 175, Height = 28 };
        var dataChip = new Button { Text = "📌 Trích xuất số liệu & ngày", Width = 180, Height = 28 };
        var pageScopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
        pageScopeCombo.Items.AddRange(new object[] { "Toàn bộ tài liệu (tối đa 12 trang)", $"Chỉ trang hiện tại (Tr.{_selectedPage})" });
        pageScopeCombo.SelectedIndex = 0;
        quickBar.Controls.AddRange(new Control[] { pageScopeCombo, sumChip, riskChip, dataChip });

        var chatBox = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            Font = new Font("Segoe UI", 10f),
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.None,
            Padding = new Padding(10),
        };

        var inputPanel = new Panel { Dock = DockStyle.Bottom, Height = 56, Padding = new Padding(10, 8, 10, 10), BackColor = UiTheme.SurfaceAlt };
        var promptBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10f),
            PlaceholderText = "Nhập câu hỏi về tài liệu PDF này (ví dụ: Hợp đồng này có điều khoản phạt nào không?)...",
        };
        var sendBtn = new Button { Text = "Gửi câu hỏi ▶", Width = 125, Dock = DockStyle.Right };
        inputPanel.Controls.Add(promptBox);
        inputPanel.Controls.Add(sendBtn);

        void AppendChat(string sender, string text, Color color)
        {
            chatBox.SelectionStart = chatBox.TextLength;
            chatBox.SelectionColor = color;
            chatBox.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Bold);
            chatBox.AppendText($"{sender}:{Environment.NewLine}");

            chatBox.SelectionStart = chatBox.TextLength;
            chatBox.SelectionColor = UiTheme.TextPrimary;
            chatBox.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Regular);
            chatBox.AppendText($"{text}{Environment.NewLine}{Environment.NewLine}");
            chatBox.ScrollToCaret();
        }

        async Task SendPromptAsync(string userQuestion)
        {
            if (string.IsNullOrWhiteSpace(userQuestion)) return;
            cfg.ProviderIndex = providerCombo.SelectedIndex;
            cfg.Model = modelBox.Text.Trim();
            cfg.ApiKey = keyBox.Text.Trim();
            cfg.Endpoint = endpointBox.Text.Trim();
            SaveAiConfig(cfg);

            AppendChat("Bạn", userQuestion, UiTheme.Accent);
            promptBox.Clear();
            sendBtn.Enabled = false;
            sendBtn.Text = "Đang trả lời...";

            try
            {
                var sb = new StringBuilder();
                int startP = pageScopeCombo.SelectedIndex == 1 ? _selectedPage - 1 : 0;
                int endP = pageScopeCombo.SelectedIndex == 1 ? _selectedPage - 1 : Math.Min(_pageCount - 1, 11);
                for (int p = startP; p <= endP; p++)
                {
                    string t = _document.GetPdfText(p)?.Trim() ?? "";
                    if (!string.IsNullOrEmpty(t))
                    {
                        sb.AppendLine($"--- Trang {p + 1} ---");
                        sb.AppendLine(t);
                    }
                }
                string docContext = sb.ToString();
                if (docContext.Length > 28000) docContext = docContext[..28000];
                if (string.IsNullOrWhiteSpace(docContext))
                {
                    AppendChat("Hệ thống", "Tài liệu không có lớp văn bản (có thể là PDF scan). Hãy chạy 'PDF tìm kiếm (OCR)' trước rồi hỏi lại.", Color.DarkOrange);
                    return;
                }

                string fullPrompt = $"Dưới đây là nội dung trích từ tài liệu PDF '{Path.GetFileName(_filePath)}':\n\n{docContext}\n\nYêu cầu của người dùng (trả lời bằng tiếng Việt rõ ràng, chính xác theo tài liệu): {userQuestion}";
                string reply = await CallAiProviderAsync(cfg, fullPrompt);
                AppendChat("AI Trợ lý", reply, Color.FromArgb(22, 163, 74));
            }
            catch (Exception ex)
            {
                AppendChat("Lỗi kết nối AI", ex.Message, Color.Crimson);
            }
            finally
            {
                sendBtn.Enabled = true;
                sendBtn.Text = "Gửi câu hỏi ▶";
            }
        }

        sendBtn.Click += async (_, _) => await SendPromptAsync(promptBox.Text.Trim());
        promptBox.KeyDown += async (_, ke) =>
        {
            if (ke.KeyCode == Keys.Enter && !ke.Shift)
            {
                ke.SuppressKeyPress = true;
                await SendPromptAsync(promptBox.Text.Trim());
            }
        };
        sumChip.Click += async (_, _) => await SendPromptAsync("Hãy tóm tắt ngắn gọn các ý chính của tài liệu này theo từng gạch đầu dòng.");
        riskChip.Click += async (_, _) => await SendPromptAsync("Hãy rà soát và liệt kê các điều khoản quan trọng, nghĩa vụ, thời hạn, mức phạt hoặc điểm có rủi ro cần lưu ý.");
        dataChip.Click += async (_, _) => await SendPromptAsync("Hãy trích xuất các con số, số tiền, ngày tháng, tên đơn vị/cá nhân quan trọng trong tài liệu.");

        dlg.Controls.Add(chatBox);
        dlg.Controls.Add(quickBar);
        dlg.Controls.Add(settingsBar);
        dlg.Controls.Add(inputPanel);
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    private static async Task<string> CallAiProviderAsync(AiChatConfig cfg, string prompt)
    {
        if (cfg.ProviderIndex == 0)
        {
            var payload = new
            {
                model = string.IsNullOrWhiteSpace(cfg.Model) ? "qwen2.5:7b" : cfg.Model,
                stream = false,
                messages = new[] { new { role = "user", content = prompt } }
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, cfg.Endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            using var resp = await SharedAiHttpClient.SendAsync(req);
            string json = await resp.Content.ReadAsStringAsync();
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
        }

        if (cfg.ProviderIndex == 1)
        {
            if (string.IsNullOrWhiteSpace(cfg.ApiKey)) throw new InvalidOperationException("Vui lòng nhập Gemini API Key.");
            string model = string.IsNullOrWhiteSpace(cfg.Model) ? "gemini-2.5-flash" : cfg.Model;
            string url = $"{cfg.Endpoint.TrimEnd('/')}/{model}:generateContent?key={Uri.EscapeDataString(cfg.ApiKey)}";
            var payload = new
            {
                contents = new[] { new { parts = new[] { new { text = prompt } } } }
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            using var resp = await SharedAiHttpClient.SendAsync(req);
            string json = await resp.Content.ReadAsStringAsync();
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString() ?? "";
        }

        if (string.IsNullOrWhiteSpace(cfg.ApiKey)) throw new InvalidOperationException("Vui lòng nhập API Key.");
        var oaiPayload = new
        {
            model = string.IsNullOrWhiteSpace(cfg.Model) ? "gpt-4o-mini" : cfg.Model,
            messages = new[] { new { role = "user", content = prompt } }
        };
        using var oaiReq = new HttpRequestMessage(HttpMethod.Post, cfg.Endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(oaiPayload), Encoding.UTF8, "application/json")
        };
        oaiReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
        using var oaiResp = await SharedAiHttpClient.SendAsync(oaiReq);
        string oaiJson = await oaiResp.Content.ReadAsStringAsync();
        oaiResp.EnsureSuccessStatusCode();
        using var oaiDoc = JsonDocument.Parse(oaiJson);
        return oaiDoc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    private static AiChatConfig LoadAiConfig()
    {
        try
        {
            if (File.Exists(AiSettingsPath))
            {
                var cfg = JsonSerializer.Deserialize<AiChatConfig>(File.ReadAllText(AiSettingsPath));
                if (cfg != null) return cfg;
            }
        }
        catch { }
        return new AiChatConfig();
    }

    private static void SaveAiConfig(AiChatConfig cfg)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AiSettingsPath)!);
            File.WriteAllText(AiSettingsPath, JsonSerializer.Serialize(cfg));
        }
        catch { }
    }
}
