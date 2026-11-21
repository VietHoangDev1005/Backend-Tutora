namespace MV.DomainLayer.Constants;

/// <summary>
/// Loại lỗi khi gọi nhà cung cấp AI (Gemini, OpenAI qua tutora-ai). Ghi vào ai_error_detail /
/// transcript_error / topi_run.error dạng "gemini 403 billing: …" và dùng làm khoá gom cảnh báo.
/// </summary>
public static class AiFailureKind
{
    /// <summary>Tài khoản thanh toán của nhà cung cấp có nợ / chưa bật billing.</summary>
    public const string Billing = "billing";
    /// <summary>Hết hạn mức hoặc hết credit (429 quota, insufficient_quota, credit_balance_exhausted).</summary>
    public const string Quota = "quota";
    /// <summary>Khoá API sai, bị thu hồi, hoặc không có quyền (401/403 không phải billing).</summary>
    public const string Auth = "auth";
    /// <summary>Gọi quá nhanh (429 không nhắc quota).</summary>
    public const string RateLimit = "rate_limit";
    public const string Timeout = "timeout";
    /// <summary>Nhà cung cấp trả về nhưng không đọc được / thiếu dữ liệu.</summary>
    public const string BadResponse = "bad_response";
    public const string Other = "other";

    /// <summary>Lỗi không tự hết: cần người xử lý (nạp tiền, đổi khoá). Cảnh báo ngay lần đầu.</summary>
    public static bool NeedsHuman(string kind) => kind is Billing or Quota or Auth;
}
