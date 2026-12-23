using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PdfLiteTool;

public partial class MainForm
{
    private const string RepoBaseUrl = "https://github.com/ThanhNguyenVN93/pdf-lite-tool";
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/ThanhNguyenVN93/pdf-lite-tool/releases/latest";
    private const string BugReportUrl = "https://github.com/ThanhNguyenVN93/pdf-lite-tool/issues/new";
    private const string DonateUrl = "https://nguyenthanhdev.com/donate";
    private const string AuthorSiteUrl = "https://nguyenthanhdev.com";

    private static readonly string UpdateCheckStatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "update_check.json");

    private sealed class ReleaseCheckResult
    {
        public bool Success;
        public bool IsNewer;
        public string Tag = "";
        public string HtmlUrl = RepoBaseUrl;
        public string Body = "";
        public string Error = "";
    }

    private sealed class UpdateCheckState
    {
        public string LastCheckedUtc { get; set; } = "";
        public string LastNotifiedTag { get; set; } = "";
    }

    private static async Task<ReleaseCheckResult> FetchLatestReleaseAsync(Version appVer)
    {
        var result = new ReleaseCheckResult();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PdfLiteTool/1.0");
            using var resp = await http.GetAsync(LatestReleaseApiUrl);
            if (!resp.IsSuccessStatusCode)
            {
                result.Error = $"HTTP {(int)resp.StatusCode}";
                return result;
            }

            string json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            string tag = doc.RootElement.TryGetProperty("tag_name", out var tEl) ? (tEl.GetString() ?? "") : "";
            string htmlUrl = doc.RootElement.TryGetProperty("html_url", out var uEl) ? (uEl.GetString() ?? RepoBaseUrl) : RepoBaseUrl;
            string body = doc.RootElement.TryGetProperty("body", out var bEl) ? (bEl.GetString() ?? "") : "";

            result.Success = true;
            result.Tag = tag;
            result.HtmlUrl = htmlUrl;
            result.Body = body;

            string cleanTag = tag.TrimStart('v', 'V');
            if (Version.TryParse(cleanTag, out var latestVer) && latestVer > appVer)
            {
                result.IsNewer = true;
            }
        }
        catch (Exception ex)
        {
            result.Error = ex.Message;
        }
        return result;
    }

    private static UpdateCheckState LoadUpdateCheckState()
    {
        try
        {
            if (File.Exists(UpdateCheckStatePath))
            {
                var json = File.ReadAllText(UpdateCheckStatePath);
                var state = JsonSerializer.Deserialize<UpdateCheckState>(json);
                if (state != null) return state;
            }
        }
        catch
        {
            // Bỏ qua nếu file trạng thái bị hỏng.
        }
        return new UpdateCheckState();
    }

    private static void SaveUpdateCheckState(UpdateCheckState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UpdateCheckStatePath)!);
            File.WriteAllText(UpdateCheckStatePath, JsonSerializer.Serialize(state));
        }
        catch
        {
            // Best effort.
        }
    }

    /// <summary>Tự động kiểm tra bản mới khi mở app (nền, không chặn UI, tối đa 1 lần/24h, chỉ báo 1 lần cho mỗi bản mới).</summary>
    private async void CheckForUpdatesOnStartupAsync()
    {
        try
        {
            var state = LoadUpdateCheckState();
            if (DateTime.TryParse(state.LastCheckedUtc, out var lastChecked) &&
                DateTime.UtcNow - lastChecked < TimeSpan.FromHours(24))
            {
                return;
            }

            Version appVer = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            var result = await FetchLatestReleaseAsync(appVer);

            state.LastCheckedUtc = DateTime.UtcNow.ToString("o");
            if (!result.Success)
            {
                SaveUpdateCheckState(state);
                return;
            }

            if (result.IsNewer && !string.Equals(state.LastNotifiedTag, result.Tag, StringComparison.OrdinalIgnoreCase))
            {
                state.LastNotifiedTag = result.Tag;
                SaveUpdateCheckState(state);
                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke(() => ShowWhatsNewDialog(result.Tag, result.HtmlUrl, result.Body));
                }
            }
            else
            {
                SaveUpdateCheckState(state);
            }
        }
        catch
        {
            // Không để lỗi mạng/parse làm gián đoạn khởi động app.
        }
    }

    private void ShowWhatsNewDialog(string tag, string htmlUrl, string body)
    {
        using var dlg = new Form
        {
            Text = $"Có bản cập nhật mới: {tag}",
            Width = 560,
            Height = 480,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(16) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var titleLbl = new Label
        {
            Text = $"🎉 PDF-lite Tool {tag} đã có mặt!",
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10),
        };
        root.Controls.Add(titleLbl, 0, 0);

        var notesBox = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            Text = string.IsNullOrWhiteSpace(body) ? "(Không có ghi chú phát hành chi tiết.)" : body,
            Font = new Font("Segoe UI", 9.5f),
        };
        root.Controls.Add(notesBox, 0, 1);

        var btnRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0, 10, 0, 0),
            Height = 40,
        };
        var laterBtn = new Button { Text = "Để sau", Width = 100, Height = 32, DialogResult = DialogResult.Cancel };
        var downloadBtn = new Button { Text = "⬇ Tải bản mới", Width = 140, Height = 32 };
        btnRow.Controls.Add(laterBtn);
        btnRow.Controls.Add(downloadBtn);
        root.Controls.Add(btnRow, 0, 2);

        downloadBtn.Click += (_, _) =>
        {
            OpenExternalUrl(htmlUrl);
            dlg.DialogResult = DialogResult.OK;
        };

        dlg.Controls.Add(root);
        dlg.CancelButton = laterBtn;
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    // ---------------------------------------------------------------
    // Thông tin ứng dụng, Kiểm tra cập nhật, Báo lỗi & Donate
    // ---------------------------------------------------------------
    private void OpenAboutAndSupportDialog()
    {
        Version appVer = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
        string verStr = $"{appVer.Major}.{appVer.Minor}.{appVer.Build}";
        string editionStr = LicenseManager.IsCommercialBuild
            ? (LicenseManager.IsProUnlocked ? "Commercial (PRO Đã kích hoạt)" : "Commercial (Free)")
            : "Personal Full Edition";

        using var dlg = new Form
        {
            Text = "Thông tin PDF-lite Tool — Cập nhật & Hỗ trợ",
            Width = 560,
            Height = 470,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var root = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(18),
        };

        // Header: App Icon + Title + Version
        var headerPanel = new Panel { Width = 505, Height = 76, Margin = new Padding(0, 0, 0, 10) };
        var iconPic = new PictureBox
        {
            Size = new Size(56, 56),
            Location = new Point(0, 8),
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = UiIcons.GetAppIcon()?.ToBitmap(),
        };
        var titleLbl = new Label
        {
            Text = "PDF-lite Tool",
            Font = new Font("Segoe UI", 15f, FontStyle.Bold),
            Location = new Point(70, 6),
            AutoSize = true,
        };
        var verLbl = new Label
        {
            Text = $"Phiên bản v{verStr}  •  {editionStr}",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = UiTheme.Accent,
            Location = new Point(72, 34),
            AutoSize = true,
        };
        var authorLbl = new Label
        {
            Text = "Tác giả: Thanh Nguyen (nguyenthanhdev.com)",
            Font = new Font("Segoe UI", 9f),
            Location = new Point(72, 54),
            AutoSize = true,
        };
        headerPanel.Controls.AddRange(new Control[] { iconPic, titleLbl, verLbl, authorLbl });
        root.Controls.Add(headerPanel);

        // Mô tả ngắn
        root.Controls.Add(new Label
        {
            Text = "Bộ công cụ đọc, biên tập, ký số, OCR, xử lý hàng loạt và tự động hóa tài liệu PDF gọn nhẹ trên Windows.",
            Width = 505,
            Height = 36,
            Margin = new Padding(0, 0, 0, 10),
        });

        // Trạng thái cập nhật
        var updateStatusLbl = new Label
        {
            Text = "Nhấn 'Kiểm tra cập nhật' để kiểm tra bản phát hành mới từ GitHub.",
            Width = 505,
            Height = 24,
            Margin = new Padding(0, 0, 0, 6),
        };
        root.Controls.Add(updateStatusLbl);

        // Hàng nút chính: Update / Báo lỗi / Đóng góp / Donate
        var actionGrid = new FlowLayoutPanel
        {
            Width = 510,
            Height = 86,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 2, 0, 10),
        };

        var checkUpdateBtn = new Button { Text = "🔄 Kiểm tra cập nhật", Width = 160, Height = 34, Margin = new Padding(0, 0, 8, 8) };
        var bugBtn = new Button { Text = "🐞 Báo lỗi (GitHub)", Width = 160, Height = 34, Margin = new Padding(0, 0, 8, 8) };
        var contribBtn = new Button { Text = "💡 Đóng góp / Mã nguồn", Width = 165, Height = 34, Margin = new Padding(0, 0, 0, 8) };
        var donateBtn = new Button { Text = "☕ Ủng hộ tác giả (Donate)", Width = 200, Height = 34, Margin = new Padding(0, 0, 8, 0) };
        var siteBtn = new Button { Text = "🌐 nguyenthanhdev.com", Width = 165, Height = 34, Margin = new Padding(0, 0, 8, 0) };
        actionGrid.Controls.AddRange(new Control[] { checkUpdateBtn, bugBtn, contribBtn, donateBtn, siteBtn });
        root.Controls.Add(actionGrid);

        // Hàng hỗ trợ chẩn đoán lỗi
        var diagRow = new FlowLayoutPanel { Width = 510, Height = 38, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 6, 0, 8) };
        var copySysBtn = new Button { Text = "📋 Copy thông tin máy (gửi kèm báo lỗi)", Width = 250, Height = 30 };
        var openLogBtn = new Button { Text = "📁 Mở thư mục Log", Width = 145, Height = 30 };
        var closeBtn = new Button { Text = "Đóng", DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
        diagRow.Controls.AddRange(new Control[] { copySysBtn, openLogBtn, closeBtn });
        root.Controls.Add(diagRow);

        checkUpdateBtn.Click += async (_, _) =>
        {
            checkUpdateBtn.Enabled = false;
            updateStatusLbl.Text = "Đang kiểm tra bản mới trên GitHub...";
            try
            {
                var result = await FetchLatestReleaseAsync(appVer);
                if (!result.Success)
                {
                    updateStatusLbl.Text = $"Chưa có bản Release công khai trên GitHub ({result.Error}).";
                    return;
                }

                if (result.IsNewer)
                {
                    updateStatusLbl.Text = $"Có bản mới {result.Tag}!";
                    var state = LoadUpdateCheckState();
                    state.LastNotifiedTag = result.Tag;
                    state.LastCheckedUtc = DateTime.UtcNow.ToString("o");
                    SaveUpdateCheckState(state);
                    ShowWhatsNewDialog(result.Tag, result.HtmlUrl, result.Body);
                }
                else
                {
                    updateStatusLbl.Text = $"✓ Bạn đang dùng phiên bản mới nhất ({verStr}).";
                }
            }
            catch (Exception ex)
            {
                updateStatusLbl.Text = $"Không kiểm tra được cập nhật: {ex.Message}";
            }
            finally
            {
                checkUpdateBtn.Enabled = true;
            }
        };

        bugBtn.Click += (_, _) => OpenExternalUrl(BugReportUrl);
        contribBtn.Click += (_, _) => OpenExternalUrl(RepoBaseUrl);
        donateBtn.Click += (_, _) => OpenExternalUrl(DonateUrl);
        siteBtn.Click += (_, _) => OpenExternalUrl(AuthorSiteUrl);
        openLogBtn.Click += (_, _) => AppLogger.OpenLogsFolder();

        copySysBtn.Click += (_, _) =>
        {
            string info = string.Join(Environment.NewLine, new[]
            {
                $"App: PDF-lite Tool v{verStr} ({editionStr})",
                $"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})",
                $"Runtime: {RuntimeInformation.FrameworkDescription}",
                $"Logs: {AppLogger.RootLogDirectory}",
            });
            Clipboard.SetText(info);
            MessageBox.Show(dlg, "Đã copy thông tin hệ thống vào Clipboard. Bạn có thể dán trực tiếp vào GitHub Issue!", "Thông tin hệ thống", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        dlg.Controls.Add(root);
        dlg.CancelButton = closeBtn;
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(this);
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }
}
