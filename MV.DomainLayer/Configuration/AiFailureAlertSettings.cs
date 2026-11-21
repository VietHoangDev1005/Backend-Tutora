namespace MV.DomainLayer.Configuration;

/// <summary>
/// AiFailureAlerts:* — cảnh báo khi job AI (báo cáo buổi học, chép lời, Topi) lỗi do nhà cung cấp.
/// Mặc định bật: Admin nhận thông báo trong CMS; email chỉ gửi khi đặt <see cref="EmailRecipients"/>.
/// </summary>
public class AiFailureAlertSettings
{
    public const string SectionName = "AiFailureAlerts";

    public bool Enabled { get; set; } = true;

    /// <summary>AiFailureAlerts:EmailRecipients — danh sách email cách nhau bằng dấu phẩy (gửi qua Resend).
    /// Để trống thì không gửi email.</summary>
    public string? EmailRecipients { get; set; }

    /// <summary>Gửi thông báo trong CMS cho mọi Admin.</summary>
    public bool NotifyAdminsInApp { get; set; } = true;

    /// <summary>Tối đa một cảnh báo mỗi (nguồn, nhà cung cấp, loại lỗi) trong khoảng này.</summary>
    public int ThrottleMinutes { get; set; } = 60;

    /// <summary>Lỗi tạm thời (timeout, rate_limit, other…) chỉ cảnh báo khi lặp lại ít nhất chừng này lần
    /// trong một khoảng ThrottleMinutes. Lỗi billing/quota/auth cảnh báo ngay lần đầu.</summary>
    public int MinTransientFailures { get; set; } = 3;
}
