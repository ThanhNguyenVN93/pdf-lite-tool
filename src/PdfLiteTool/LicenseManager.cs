using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PdfLiteTool;

internal static class LicenseManager
{
    private const string PublicKeyXml =
        "<RSAKeyValue><Modulus>ypNimuLLpY+YbNYKtYd0SKVQ5V9Vvq/IyGE1ickHCT4uPSG4vjjIvRElzJnC+kBJMbhlo6udFF89VoFFaYglBjp4j93IcXI22qs4UoAPVgEUOjAYr2vpa4Ur0skRCx25IX0pb5AsHCTRsFfqK/H6WCgiOCsPr/FsufVEkzw65kh2rvpE7Re4pheA9RbL+SQc65Q+eboYyd9KftpLp2AeKKt8Iq3TjKEZohh0cTzaLGjsLY7wps6ahFnzDkGT74//yRgrWn1dotQNWjCSwKbM/Jp+1eCdxjXOwM7852I6d/qhZIPBqxq0yrGl6/dUf9ZIQXtUYZDIR6UpcxIRjqRgqQ==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

#if !COMMERCIAL
    private static readonly string LocalPrivateKeyPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "private_license_key.xml");
#endif

    private static readonly string LicenseFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfLiteTool", "license.key");

    private sealed class LicensePayload
    {
        public string Customer { get; set; } = "";
        public string IssuedAt { get; set; } = "";
        public string ExpiresAt { get; set; } = ""; // "LIFETIME" hoặc yyyy-MM-dd
    }

    public static bool IsCommercialBuild
    {
        get
        {
#if COMMERCIAL
            return true;
#else
            return false;
#endif
        }
    }

    public static bool IsProUnlocked
    {
        get
        {
#if !COMMERCIAL
            return true;
#else
            return TryValidateSavedLicense(out _);
#endif
        }
    }

    public static bool EnsureProAccess(Form owner, string featureName)
    {
        if (IsProUnlocked) return true;
        return ShowUpgradeDialog(owner, featureName);
    }

    public static bool TryValidateSavedLicense(out string customerName)
    {
        customerName = "";
        try
        {
            if (!File.Exists(LicenseFilePath)) return false;
            string raw = File.ReadAllText(LicenseFilePath, Encoding.UTF8).Trim();
            return VerifyKeyString(raw, out customerName, out _);
        }
        catch
        {
            return false;
        }
    }

    public static bool VerifyKeyString(string keyString, out string customerName, out string error)
    {
        customerName = "";
        error = "";
        try
        {
            string cleaned = keyString.Trim();
            if (cleaned.StartsWith("PDFLITE-PRO-", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned["PDFLITE-PRO-".Length..];
            }

            string[] parts = cleaned.Split('.');
            if (parts.Length != 2)
            {
                error = "Định dạng License Key không hợp lệ.";
                return false;
            }

            byte[] payloadBytes = Convert.FromBase64String(parts[0]);
            byte[] sigBytes = Convert.FromBase64String(parts[1]);

            using var rsa = RSA.Create();
            rsa.FromXmlString(PublicKeyXml);
            if (!rsa.VerifyData(payloadBytes, sigBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            {
                error = "Chữ ký License Key không hợp lệ.";
                return false;
            }

            var payload = JsonSerializer.Deserialize<LicensePayload>(Encoding.UTF8.GetString(payloadBytes));
            if (payload == null || string.IsNullOrWhiteSpace(payload.Customer))
            {
                error = "Dữ liệu License Key bị hỏng.";
                return false;
            }

            if (!string.Equals(payload.ExpiresAt, "LIFETIME", StringComparison.OrdinalIgnoreCase))
            {
                if (!DateTime.TryParse(payload.ExpiresAt, out var exp) || exp.Date < DateTime.UtcNow.Date)
                {
                    error = $"License Key đã hết hạn ({payload.ExpiresAt}).";
                    return false;
                }
            }

            customerName = payload.Customer;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Không thể kiểm tra Key: {ex.Message}";
            return false;
        }
    }

    public static bool ActivateLicense(string keyString, out string message)
    {
        if (!VerifyKeyString(keyString, out string customer, out string err))
        {
            message = err;
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(LicenseFilePath)!);
        File.WriteAllText(LicenseFilePath, keyString.Trim(), Encoding.UTF8);
        message = $"Kích hoạt thành công bản PRO cho: {customer}";
        return true;
    }

#if !COMMERCIAL
    public static string GenerateLicenseKey(string customerName, int? validDays = null)
    {
        string? privXml = Environment.GetEnvironmentVariable("PDFLITE_PRIVATE_KEY");
        if (string.IsNullOrWhiteSpace(privXml) && File.Exists(LocalPrivateKeyPath))
        {
            privXml = File.ReadAllText(LocalPrivateKeyPath, Encoding.UTF8).Trim();
        }
        if (string.IsNullOrWhiteSpace(privXml))
        {
            throw new InvalidOperationException($"Không tìm thấy Private Key tại '{LocalPrivateKeyPath}' hoặc biến môi trường PDFLITE_PRIVATE_KEY.");
        }

        var payload = new LicensePayload
        {
            Customer = customerName.Trim(),
            IssuedAt = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ExpiresAt = validDays.HasValue ? DateTime.UtcNow.AddDays(validDays.Value).ToString("yyyy-MM-dd") : "LIFETIME",
        };
        byte[] payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        using var rsa = RSA.Create();
        rsa.FromXmlString(privXml);
        byte[] sig = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"PDFLITE-PRO-{Convert.ToBase64String(payloadBytes)}.{Convert.ToBase64String(sig)}";
    }
#endif

    public static bool ShowUpgradeDialog(Form owner, string featureName)
    {
        using var dlg = new Form
        {
            Text = "Nâng cấp PDF-lite Tool PRO",
            Width = 540,
            Height = 380,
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
            Padding = new Padding(18),
        };

        layout.Controls.Add(new Label
        {
            Text = $"Tính năng \"{featureName}\" thuộc phiên bản PRO",
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            ForeColor = UiTheme.Accent,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
        });

        layout.Controls.Add(new Label
        {
            Text = "Phiên bản PRO mở khóa toàn bộ công cụ nâng cao:\n" +
                   "• Xử lý hàng loạt (Batch), Watch Folder, Macro 1-Bấm\n" +
                   "• Ký số điện tử (.pfx), Che mờ tự động CCCD/SĐT, Phân quyền PDF\n" +
                   "• Trộn thư Excel, Thẻ kèm ảnh, Đọc Hóa đơn điện tử XML\n" +
                   "• So sánh Pixel OpenCV, Tách sách Scan, Hạ DPI sâu, Hỏi đáp AI",
            Width = 485,
            Height = 115,
        });

        layout.Controls.Add(new Label
        {
            Text = "Nhập License Key để kích hoạt ngay:",
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 6, 0, 4),
        });

        var keyBox = new TextBox
        {
            Width = 485,
            Height = 56,
            Multiline = true,
            PlaceholderText = "Dán chuỗi PDFLITE-PRO-... vào đây",
            Margin = new Padding(0, 0, 0, 12),
        };

        var btns = new FlowLayoutPanel { Width = 485, Height = 40, FlowDirection = FlowDirection.RightToLeft };
        var cancelBtn = new Button { Text = "Để sau", DialogResult = DialogResult.Cancel, Width = 90, Height = 32 };
        var activateBtn = new Button { Text = "Kích hoạt PRO", Width = 135, Height = 32 };

        bool activated = false;
        activateBtn.Click += (_, _) =>
        {
            if (ActivateLicense(keyBox.Text, out string msg))
            {
                activated = true;
                MessageBox.Show(dlg, msg, "Kích hoạt PRO", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
            }
            else
            {
                MessageBox.Show(dlg, msg, "Kích hoạt thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        btns.Controls.AddRange(new Control[] { cancelBtn, activateBtn });
        layout.Controls.AddRange(new Control[] { keyBox, btns });
        dlg.Controls.Add(layout);
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);
        dlg.ShowDialog(owner);
        return activated;
    }
}
