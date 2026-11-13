using MV.DomainLayer.DTO.RequestModel;
using MV.DomainLayer.DTO.ResponseModel;

namespace MV.ApplicationLayer.ServiceInterfaces;

/// <summary>
/// Số liệu đọc từ nhật ký buổi dạy của gia sư: chỉ số transcript một buổi, chất lượng ghi âm theo tuần,
/// nhật ký học tập theo tháng của học sinh, và cài đặt app ghi âm. Mọi hàm kiểm tra buổi / học sinh thuộc gia sư.
/// </summary>
public interface IRecorderInsightService
{
    Task<RecorderLessonInsightsResponse> GetLessonInsightsAsync(Guid lessonId, string tutorId, CancellationToken ct = default);

    /// <summary><paramref name="weeks"/> 1..8, tuần mới nhất trước.</summary>
    Task<RecorderWeeklyRecordingResponse> GetWeeklyRecordingAsync(string tutorId, int weeks, CancellationToken ct = default);

    /// <summary><paramref name="month"/> "yyyy-MM" theo giờ VN; null = tháng hiện tại.</summary>
    Task<RecorderJournalResponse> GetJournalAsync(Guid studentId, string tutorId, string? month, CancellationToken ct = default);

    Task<RecorderSettingsResponse> GetSettingsAsync(string tutorId, CancellationToken ct = default);
    Task<RecorderSettingsResponse> UpdateSettingsAsync(string tutorId, RecorderSettingsRequest request, CancellationToken ct = default);
}
