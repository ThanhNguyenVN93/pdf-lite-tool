using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace PdfLiteTool;

internal static class DeviceId
{
    // Danh tính máy ổn định (sống sót qua cài lại app, đổi tên máy), lấy từ MachineGuid
    // của Windows rồi băm SHA-256 để không gửi giá trị thô lên server.
    public static string Get()
    {
        string raw;
        try
        {
            raw = Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography",
                "MachineGuid",
                null) as string ?? Environment.MachineName;
        }
        catch
        {
            raw = Environment.MachineName;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }
}
