namespace MV.DomainLayer.Constants;

/// <summary>
/// Câu báo lỗi AI cho GIA SƯ (ghi vào recorder.lessons.ai_error — app hiện nguyên văn — và làm nội dung push
/// <see cref="NotificationType.LessonReportAiFailed"/>). Sửa câu chữ ở đây.
/// Nguyên nhân kỹ thuật nằm riêng ở ai_error_detail, chỉ admin xem.
/// </summary>
public static class RecorderAiErrorMessages
{
    public const string FailureTitle = "Chưa tạo được báo cáo";

    /// <summary>billing / quota / auth: lỗi phía TopTutor, ảnh hưởng mọi gia sư — thử lại vô ích.</summary>
    public const string SystemOutage =
        "Hệ thống AI của TopTutor đang tạm gián đoạn. Bản ghi vẫn được giữ: bạn có thể tự viết báo cáo, hoặc chờ TopTutor báo khi AI chạy lại.";

    /// <summary>timeout / rate_limit / other.</summary>
    public const string Overloaded = "AI đang quá tải. Bạn thử lại sau vài phút, hoặc tự viết báo cáo.";

    /// <summary>bad_response: AI trả về nhưng không đọc được bản ghi.</summary>
    public const string Unreadable = "AI chưa đọc được bản ghi này. Bạn thử lại, hoặc tự viết báo cáo.";

    /// <summary>Lỗi của chính hệ thống (kho, ghép audio…) — câu chung như trước.</summary>
    public const string Generic = "Chưa tạo được báo cáo từ bản ghi. Bạn thử lại hoặc tự viết báo cáo.";

    /// <summary>Giá trị aiErrorKind cho lỗi nội bộ (provider "internal" trong ai_error_detail).</summary>
    public const string InternalKind = "internal";

    /// <param name="kind"><see cref="AiFailureKind"/> hoặc <see cref="InternalKind"/>.</param>
    public static string ForKind(string? kind) => kind switch
    {
        AiFailureKind.Billing or AiFailureKind.Quota or AiFailureKind.Auth => SystemOutage,
        AiFailureKind.Timeout or AiFailureKind.RateLimit or AiFailureKind.Other => Overloaded,
        AiFailureKind.BadResponse => Unreadable,
        _ => Generic,
    };

    /// <summary>Gia sư có nên bấm thử lại không: không khi lỗi hệ thống (billing/quota/auth) hoặc không có lỗi.</summary>
    public static bool CanRetry(string? kind) => kind is not null && !AiFailureKind.NeedsHuman(kind);
}
