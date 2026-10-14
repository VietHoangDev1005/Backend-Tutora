using System.Security.Cryptography;
using System.Text;

namespace MV.DomainLayer.Configuration;

/// <summary>
/// Khoá cho agent đọc dữ liệu app ghi âm qua /api/agent/recorder/* và MCP /mcp.
/// Máy-máy, không dùng JWT: gửi qua header X-API-Key.
///
/// Mỗi người một khoá có tên — biến môi trường <c>AgentRead__Keys__khanh=&lt;khoá&gt;</c> — để log ghi
/// được ai đọc gì và thu hồi từng người bằng cách xoá đúng dòng đó. <see cref="ApiKey"/> (khoá đơn
/// đời đầu) vẫn được nhận với tên "default". Không cấu hình khoá nào = mọi request agent bị 401.
/// </summary>
public class AgentReadSettings
{
    public const string SectionName = "AgentRead";
    public const string LegacyKeyName = "default";

    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Tên người dùng → khoá.</summary>
    public Dictionary<string, string> Keys { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tên của khoá khớp với <paramref name="provided"/>, hoặc null nếu không khớp khoá nào.</summary>
    public string? ResolveKeyName(string? provided)
    {
        if (string.IsNullOrEmpty(provided)) return null;
        var providedBytes = Encoding.UTF8.GetBytes(provided);

        string? match = null;
        foreach (var (name, key) in AllKeys())
        {
            // So sánh thời gian hằng và không dừng sớm: không để lộ khoá nào khớp qua thời gian phản hồi.
            if (CryptographicOperations.FixedTimeEquals(providedBytes, Encoding.UTF8.GetBytes(key)))
                match ??= name;
        }
        return match;
    }

    public bool HasAnyKey => AllKeys().Any();

    private IEnumerable<(string Name, string Key)> AllKeys()
    {
        if (!string.IsNullOrEmpty(ApiKey)) yield return (LegacyKeyName, ApiKey);
        foreach (var (name, key) in Keys)
            if (!string.IsNullOrEmpty(key)) yield return (name, key);
    }
}
