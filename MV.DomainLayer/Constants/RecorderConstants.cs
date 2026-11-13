namespace MV.DomainLayer.Constants;

/// <summary>Trạng thái job AI của một buổi trong recorder.lessons.</summary>
public static class RecorderAiStatus
{
    public const string None = "none";
    public const string Pending = "pending";
    public const string Processing = "processing";
    public const string Completed = "completed";
    public const string Failed = "failed";
}

/// <summary>Phụ huynh (học sinh ngoài nền tảng) đã đồng ý ghi âm + nhận báo cáo chưa.</summary>
public static class RecorderConsentStatus
{
    public const string Unknown = "unknown";
    /// <summary>Gia sư xác nhận đã hỏi và phụ huynh đồng ý.</summary>
    public const string TutorConfirmed = "tutor_confirmed";
    /// <summary>Phụ huynh tự xác nhận qua Zalo Mini App (đã quan tâm OA).</summary>
    public const string ParentConfirmed = "parent_confirmed";
    public const string Declined = "declined";
}

/// <summary>Kênh đưa báo cáo tới phụ huynh.</summary>
public static class RecorderDeliveryChannel
{
    /// <summary>Buổi có booking: đi luồng nộp báo cáo sẵn có của nền tảng.</summary>
    public const string Booking = "booking";
    /// <summary>Học sinh ngoài nền tảng: Tutora gửi ZNS tới SĐT phụ huynh.</summary>
    public const string Zns = "zns";
}

/// <summary>
/// Hạn lưu trữ TỐI ĐA của file âm thanh gốc — buổi đã có báo cáo AI + transcript bị xoá file ngay
/// (RecorderAudioRetentionJob), hạn này chỉ còn áp cho buổi lỗi / bị huỷ: 90 ngày, đủ để chạy lại AI hoặc chép lời
/// (quyết định 2026-10-21: không giữ audio để đối chiếu — khiếu nại dựa trên transcript và báo cáo đã duyệt).
/// Transcript giữ theo GoogleGemini:TranscriptRetentionDays (90).
///
/// Cập nhật 2026-11-09: job xoá audio vẫn chạy như trước (Khanh). Tắt bằng cấu hình
/// <see cref="AudioDeletionEnabledKey"/> = false; mặc định bật.
/// </summary>
public static class RecorderRetention
{
    public const int AudioDays = 90;

    /// <summary>Khoá cấu hình bật job xoá audio. Mặc định true (xoá như trước).</summary>
    public const string AudioDeletionEnabledKey = "Recorder:AudioDeletionEnabled";
}

/// <summary>Lý do gia sư báo nội dung AI sai (recorder.ai_feedback.reason).</summary>
public static class RecorderAiFeedbackReason
{
    /// <summary>Nội dung không đúng với buổi học.</summary>
    public const string WrongContent = "wrong_content";
    /// <summary>Nhầm học sinh / thông tin của người khác.</summary>
    public const string WrongStudent = "wrong_student";
    /// <summary>Lời lẽ không phù hợp, xúc phạm.</summary>
    public const string Inappropriate = "inappropriate";
    public const string Other = "other";

    public static readonly string[] All = [WrongContent, WrongStudent, Inappropriate, Other];
}

public static class RecorderDeliveryStatus
{
    public const string Pending = "pending";
    public const string Sent = "sent";
    public const string Failed = "failed";
}

/// <summary>Hành động ghi vào recorder.consent_events.</summary>
public static class RecorderConsentAction
{
    public const string Linked = "linked";
    public const string Unlinked = "unlinked";
    public const string Declined = "declined";

    /// <summary>Gia sư xác nhận phụ huynh đồng ý nội dung ghi âm (kèm consent_version).</summary>
    public const string Granted = "granted";

    /// <summary>Gia sư bỏ xác nhận đồng ý.</summary>
    public const string Withdrawn = "withdrawn";
}

/// <summary>Nội dung đồng ý ghi âm mà gia sư đưa phụ huynh đọc trong app.</summary>
public static class RecorderConsentText
{
    /// <summary>Phiên bản hiện hành — app gửi kèm khi gia sư tick xác nhận. Chỉ dùng nội bộ, không
    /// hiện trong nội dung app. v2 (2026-09-24): thời hạn xoá bản ghi 180 → 90 ngày; học sinh
    /// xác nhận theo v1 phải được phụ huynh đọc lại.</summary>
    public const string CurrentVersion = "v2";

    /// <summary>Xác nhận từ bản app cũ (chưa hiện nội dung đồng ý) — không có phiên bản.</summary>
    public const string LegacyVersion = "v0";
}

/// <summary>Cách phụ huynh xác nhận.</summary>
public static class RecorderConsentMethod
{
    /// <summary>Mở link mời trong Mini App, quan tâm OA và bấm đồng ý.</summary>
    public const string MiniAppFollow = "miniapp_follow";
    public const string Tutor = "tutor";
}

/// <summary>Link mời phụ huynh.</summary>
public static class RecorderParentInviteRules
{
    public const int ValidDays = 14;
    /// <summary>Phiên bản nội dung đồng ý hiện trên Mini App — đổi khi sửa nội dung.</summary>
    public const string ConsentVersion = "2026-09-v1";
}

/// <summary>Link xem báo cáo buổi học trong Mini App.</summary>
public static class RecorderParentReportRules
{
    /// <summary>Phụ huynh có thể mở lại tin Zalo cũ, nên hạn dài hơn link mời.</summary>
    public const int LinkValidDays = 90;
}

/// <summary>Trạng thái liên kết Zalo của phụ huynh, hiển thị trên app gia sư.</summary>
public static class RecorderParentLinkStatus
{
    public const string None = "none";
    public const string Invited = "invited";
    public const string Linked = "linked";
    /// <summary>Đã liên kết nhưng phụ huynh bỏ quan tâm OA.</summary>
    public const string Unfollowed = "unfollowed";
}

/// <summary>
/// Trạng thái transcript thô (recorder.lessons.transcript_status). Transcript không hiển thị cho
/// gia sư — được chép lời nền qua Gemini Batch API rồi lưu JSON ẩn danh trên kho.
/// </summary>
public static class RecorderTranscriptStatus
{
    public const string None = "none";
    /// <summary>Đã xếp hàng, chờ job gom vào batch.</summary>
    public const string Queued = "queued";
    /// <summary>Đang nằm trong một batch Gemini (xem transcript_batch).</summary>
    public const string Batching = "batching";
    public const string Completed = "completed";
    public const string Failed = "failed";
    /// <summary>File đã xoá theo hạn lưu trữ transcript.</summary>
    public const string Deleted = "deleted";
}

/// <summary>Điểm danh buổi học (recorder.lessons.attendance).</summary>
public static class RecorderAttendance
{
    public const string Present = "present";
    public const string Absent = "absent";

    public static readonly string[] All = [Present, Absent];
}

/// <summary>Nguồn của điểm danh trả về app.</summary>
public static class RecorderAttendanceSource
{
    /// <summary>Tự động: buổi có bản ghi.</summary>
    public const string Recording = "recording";
    /// <summary>Gia sư tự đánh dấu.</summary>
    public const string Tutor = "tutor";
}

/// <summary>Lý do vắng / không ghi âm (recorder.lessons.absence_reason).</summary>
public static class RecorderAbsenceReason
{
    public const string Cancelled = "cancelled";
    public const string PupilAbsent = "pupil_absent";
    public const string Forgot = "forgot";
    public const string Battery = "battery";
    public const string AppProblem = "app_problem";
    public const string Other = "other";

    public static readonly string[] All = [Cancelled, PupilAbsent, Forgot, Battery, AppProblem, Other];
}

/// <summary>Lý do huỷ buổi (recorder.lessons.cancel_reason).</summary>
public static class RecorderCancelReason
{
    /// <summary>Buổi gốc đã được dời sang giờ khác (đặt bởi backend).</summary>
    public const string Moved = "moved";
    public const string Cancelled = "cancelled";
    public const string PupilAbsent = "pupil_absent";
    public const string Other = "other";

    /// <summary>Giá trị gia sư được gửi khi huỷ buổi.</summary>
    public static readonly string[] TutorChoices = [Cancelled, PupilAbsent, Other];
}

/// <summary>Phạm vi dời buổi.</summary>
public static class RecorderMoveScope
{
    public const string This = "this";
    public const string Following = "following";
}
