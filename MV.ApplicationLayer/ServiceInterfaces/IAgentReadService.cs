using MV.DomainLayer.DTO.ResponseModel;

namespace MV.ApplicationLayer.ServiceInterfaces;

/// <summary>
/// Đọc dữ liệu app ghi âm cho agent (MCP local): gia sư, học sinh, buổi học, báo cáo và
/// transcript đã ẩn danh. Chỉ đọc, không bao giờ trả audio hay đường dẫn tới audio.
/// </summary>
public interface IAgentReadService
{
    Task<IReadOnlyList<AgentTutorItem>> ListTutorsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<AgentStudentItem>> ListStudentsAsync(
        string? tutorId, bool includeArchived, CancellationToken ct = default);

    Task<AgentLessonPage> ListLessonsAsync(
        string? tutorId, Guid? studentId, DateTime? from, DateTime? to, string? status, bool onlyWithTranscript,
        int page, int pageSize, CancellationToken ct = default);

    Task<AgentLessonDetail> GetLessonAsync(Guid lessonId, CancellationToken ct = default);

    /// <summary>JSON transcript đã ẩn danh của buổi. Lỗi nếu buổi chưa có / đã hết hạn lưu.</summary>
    Task<string> GetTranscriptAsync(Guid lessonId, CancellationToken ct = default);
}
