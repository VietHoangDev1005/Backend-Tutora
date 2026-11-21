namespace MV.DomainLayer.DTO.ResponseModel;

// Dữ liệu app ghi âm cho agent đọc (MCP local). Mọi mốc thời gian là UTC.
// CỐ Ý KHÔNG có: storage_key, audio_key, số byte / số đoạn, file Gemini (đường tới audio);
// cột transcript thô (có thể chưa ẩn danh); SĐT phụ huynh và các id liên kết tài khoản.
// AgentReadContractTests chặn việc thêm nhầm các trường này.

public class AgentTutorItem
{
    public string TutorId { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public int StudentCount { get; set; }
    public int LessonCount { get; set; }
}

public class AgentStudentItem
{
    public Guid StudentId { get; set; }
    public string TutorId { get; set; } = string.Empty;
    public string? TutorName { get; set; }
    public string FullName { get; set; } = string.Empty;
    public short? Grade { get; set; }
    public string? Subject { get; set; }
    public string? ParentName { get; set; }
    public string ConsentStatus { get; set; } = string.Empty;
    public DateTime? ConsentAt { get; set; }
    public string? Note { get; set; }
    /// <summary>Thời khoá biểu hằng tuần (JSON: dayOfWeek 1=Thứ 2…7=CN, start/end giờ VN).</summary>
    public string? Schedule { get; set; }
    public DateOnly? ScheduleFrom { get; set; }
    public DateOnly? ScheduleUntil { get; set; }
    public DateTime? ArchivedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AgentLessonItem
{
    public Guid LessonId { get; set; }
    public string TutorId { get; set; } = string.Empty;
    public string? TutorName { get; set; }
    public Guid? StudentId { get; set; }
    public string? StudentName { get; set; }
    public int? ClassSessionId { get; set; }
    public string? Subject { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime? ScheduledStart { get; set; }
    public DateTime? ScheduledEnd { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public int DurationSec { get; set; }
    public string AiStatus { get; set; } = string.Empty;
    public bool HasReport { get; set; }
    public string? DeliveryStatus { get; set; }
    public DateTime? SentAt { get; set; }
    public string TranscriptStatus { get; set; } = string.Empty;
    public bool HasTranscript { get; set; }
}

public class AgentLessonPage
{
    public IReadOnlyList<AgentLessonItem> Items { get; set; } = [];
    public int Total { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class AgentLessonDetail : AgentLessonItem
{
    public short? StudentGrade { get; set; }
    /// <summary>Bản nháp AI (JSON) trước khi gia sư sửa.</summary>
    public string? AiResult { get; set; }
    public string? AiError { get; set; }
    /// <summary>Nguyên nhân thật khi AI lỗi: "gemini 403 billing: …" (ai_error_detail).</summary>
    public string? AiErrorDetail { get; set; }
    public string? ReportContent { get; set; }
    public string? ReportHomework { get; set; }
    public string? ReportNotes { get; set; }
    public string? ZaloContent { get; set; }
    public string? ZaloHomework { get; set; }
    public string? ZaloNotes { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? DeliveryChannel { get; set; }
    public string? DeliveryError { get; set; }
    public string? ErrorMessage { get; set; }
    public string? TranscriptModel { get; set; }
    /// <summary>Model đã viết AiResult (null với buổi cũ trước khi có cột này).</summary>
    public string? ReportModel { get; set; }
    /// <summary>Phiên bản prompt báo cáo đã viết AiResult (null với buổi cũ).</summary>
    public string? ReportPromptVersion { get; set; }
    public IReadOnlyList<AgentAiFeedbackItem> AiFeedback { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class AgentAiFeedbackItem
{
    public string Reason { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}
