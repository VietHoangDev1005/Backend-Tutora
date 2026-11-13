namespace MV.DomainLayer.DTO.ResponseModel;

public class RecorderStudentResponse
{
    public Guid StudentId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public short? Grade { get; set; }
    public string? Subject { get; set; }
    public string? ParentName { get; set; }
    public string? ParentPhone { get; set; }
    public string ConsentStatus { get; set; } = string.Empty;
    public string? ConsentVersion { get; set; }
    public DateTime? ConsentAt { get; set; }
    public string? Note { get; set; }
    public List<MV.DomainLayer.DTO.RequestModel.RecorderScheduleSlot> Schedule { get; set; } = new();
    public DateOnly? ScheduleFrom { get; set; }
    public DateOnly? ScheduleUntil { get; set; }
    public int LessonCount { get; set; }
    public DateTime? LastLessonAt { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>none | invited | linked | unfollowed — xem RecorderParentLinkStatus.</summary>
    public string ParentLinkStatus { get; set; } = "none";
    public DateTime? ParentLinkedAt { get; set; }
    /// <summary>Tên Zalo của phụ huynh đã liên kết (nếu có).</summary>
    public string? ParentZaloName { get; set; }
    /// <summary>Hạn của link mời đang chờ (khi ParentLinkStatus = invited).</summary>
    public DateTime? InviteExpiresAt { get; set; }
}

/// <summary>Một buổi trong nhật ký — dùng cho danh sách và chi tiết.</summary>
public class RecorderLessonResponse
{
    public Guid LessonId { get; set; }
    public Guid? StudentId { get; set; }
    public int? ClassSessionId { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public short? Grade { get; set; }
    public string? Subject { get; set; }
    public DateTime? ScheduledStart { get; set; }
    public DateTime? ScheduledEnd { get; set; }
    public string Status { get; set; } = string.Empty;
    public string AiStatus { get; set; } = string.Empty;
    public int DurationSec { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? DeliveryChannel { get; set; }
    public string? DeliveryStatus { get; set; }

    /// <summary>present | absent | null. Buổi có bản ghi luôn là present.</summary>
    public string? Attendance { get; set; }
    /// <summary>recording (tự động, có bản ghi) | tutor | null.</summary>
    public string? AttendanceSource { get; set; }
    /// <summary>Xem RecorderAbsenceReason; chỉ có khi Attendance = absent.</summary>
    public string? AbsenceReason { get; set; }
    /// <summary>Giờ bắt đầu của buổi gốc khi buổi này được tạo do dời buổi.</summary>
    public DateTime? MovedFromStart { get; set; }
    public string? CancelReason { get; set; }
}

/// <summary>Chỉ số buổi học từ transcript (GET /api/recording/app/{lessonId}/insights).</summary>
public class RecorderLessonInsightsResponse
{
    public Guid LessonId { get; set; }
    /// <summary>false khi chưa có transcript + chỉ số; các field khác null.</summary>
    public bool Available { get; set; }
    public string? MetricsVersion { get; set; }
    public int? MinutesRecorded { get; set; }
    public int? MinutesPlanned { get; set; }
    public bool? BothVoices { get; set; }
    public decimal? StudentTalkShare { get; set; }
    public int? TutorTurns { get; set; }
    public int? StudentTurns { get; set; }
    public int? TutorQuestions { get; set; }
    public decimal? AvgWaitAfterQuestionSec { get; set; }
    public List<RecorderQuietStretchResponse>? StudentQuietStretches { get; set; }
    public int? UnclearMarks { get; set; }
}

public class RecorderQuietStretchResponse
{
    public int FromMin { get; set; }
    public int ToMin { get; set; }
}

/// <summary>Chất lượng ghi âm theo tuần (GET /api/recorder/weekly-recording).</summary>
public class RecorderWeeklyRecordingResponse
{
    public List<RecorderWeeklyRecordingWeek> Weeks { get; set; } = new();
    public List<RecorderMissingRecording> Missing { get; set; } = new();
}

public class RecorderWeeklyRecordingWeek
{
    /// <summary>Thứ Hai đầu tuần, giờ VN (yyyy-MM-dd).</summary>
    public string WeekStart { get; set; } = string.Empty;
    public int LessonsDue { get; set; }
    public int Recorded { get; set; }
    public int Usable { get; set; }
    public decimal? AvgStudentTalkShare { get; set; }
}

public class RecorderMissingRecording
{
    public Guid LessonId { get; set; }
    public Guid? StudentId { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public DateTime? ScheduledStart { get; set; }
    public string? Attendance { get; set; }
    public string? AbsenceReason { get; set; }
}

/// <summary>Cài đặt app ghi âm của gia sư.</summary>
public class RecorderSettingsResponse
{
    /// <summary>null = tắt nhắc; ngược lại 10..120.</summary>
    public int? LessonReminderMinutes { get; set; }
    public bool ReportReadyPush { get; set; }
}

/// <summary>Nhật ký học tập một tháng của học sinh (GET /api/recorder/students/{id}/journal).</summary>
public class RecorderJournalResponse
{
    public Guid StudentId { get; set; }
    public string Month { get; set; } = string.Empty;
    public List<RecorderJournalLesson> Lessons { get; set; } = new();
}

public class RecorderJournalLesson
{
    public Guid LessonId { get; set; }
    public DateTime? ScheduledStart { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Attendance { get; set; }
    public string? AbsenceReason { get; set; }
    public int? DurationSec { get; set; }
    public string? Content { get; set; }
    public string? Homework { get; set; }
    public string? PreviousHomework { get; set; }
    public int? ExercisesCorrect { get; set; }
    public int? ExercisesTotal { get; set; }
    public List<string> Strengths { get; set; } = new();
    public List<string> Difficulties { get; set; } = new();
    public decimal? StudentTalkShare { get; set; }
    public List<RecorderQuietStretchResponse>? StudentQuietStretches { get; set; }
    public string? Comment { get; set; }
    public bool AiDrafted { get; set; }
    public bool EditedByTutor { get; set; }
}

/// <summary>Link mời phụ huynh vừa tạo — app gia sư mở menu chia sẻ với ShareText.</summary>
public class RecorderParentInviteResponse
{
    public string InviteUrl { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public string ShareText { get; set; } = string.Empty;
}

/// <summary>Thông tin Mini App hiển thị khi phụ huynh mở link mời (chưa đăng nhập).</summary>
public class RecorderParentInvitePreviewResponse
{
    /// <summary>valid | expired | used | revoked</summary>
    public string Status { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
    public string TutorName { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public short? Grade { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string ConsentVersion { get; set; } = string.Empty;
    public string OaId { get; set; } = string.Empty;
}

public class RecorderParentLinkResultResponse
{
    public string StudentName { get; set; } = string.Empty;
    public string TutorName { get; set; } = string.Empty;
    public DateTime LinkedAt { get; set; }
}

/// <summary>Link Mini App để phụ huynh xem báo cáo một buổi học.</summary>
public class RecorderParentReportLinkResponse
{
    public string Url { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

/// <summary>
/// Báo cáo một buổi học cho phụ huynh, mở trong Mini App. Chỉ gồm phần gia sư đã duyệt và số bài
/// thống kê từ biên bản; không có lời thoại, nhận xét cách dạy hay số điện thoại.
/// </summary>
public class RecorderParentReportResponse
{
    public string StudentName { get; set; } = string.Empty;
    public string TutorName { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public short? Grade { get; set; }
    public DateTime LessonDate { get; set; }
    public int DurationMinutes { get; set; }
    public string LessonContent { get; set; } = string.Empty;
    public string? TutorNotes { get; set; }
    public string? Homework { get; set; }

    /// <summary>null khi biên bản không ghi bài nào học sinh tự làm.</summary>
    public RecorderParentReportExercises? Exercises { get; set; }

    /// <summary>OA để nút "Nhắn TopTutor" mở cuộc trò chuyện.</summary>
    public string OaId { get; set; } = string.Empty;
}

public class RecorderParentReportExercises
{
    /// <summary>Số bài học sinh làm, không tính bài gia sư làm mẫu.</summary>
    public int Total { get; set; }
    public int SelfCorrect { get; set; }
    public int CorrectWithHint { get; set; }

    /// <summary>Số bài gia sư làm mẫu, để Mini App giải thích vì sao Total ít hơn số bài trong nội dung.</summary>
    public int TutorDemos { get; set; }
}
