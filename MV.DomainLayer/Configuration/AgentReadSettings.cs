namespace MV.DomainLayer.Configuration;

/// <summary>
/// Khoá cho agent (MCP server chạy local trong Claude Code) đọc dữ liệu app ghi âm qua
/// /api/agent/recorder/*. Máy-máy, không dùng JWT: gửi qua header X-API-Key.
/// Để trống = tắt hẳn các endpoint agent (trả 401), không bao giờ mở cửa.
/// </summary>
public class AgentReadSettings
{
    public const string SectionName = "AgentRead";

    public string ApiKey { get; set; } = string.Empty;
}
