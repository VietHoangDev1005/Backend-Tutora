using System.Text.Json;
using System.Text.Json.Serialization;

namespace MV.ApplicationLayer.ServiceInterfaces;

/// <summary>Đọc kết quả Topi: admin xem mọi lần chạy; gia sư chỉ thấy đầu ra có cờ bật, của buổi mình dạy.</summary>
public interface ITopiReadService
{
    /// <summary>Topi:Flags:* — app gia sư đọc lúc khởi động.</summary>
    TopiFlagsResponse GetFlags();

    /// <summary>Các lần chạy tạo trong ngày <paramref name="date"/> (giờ Việt Nam), mới nhất trước.</summary>
    Task<List<TopiRunSummary>> ListRunsAsync(DateOnly date, CancellationToken ct = default);

    /// <summary>Lần chạy mới nhất của buổi, kèm response đầy đủ. Ném RecorderNotFoundException nếu chưa có.</summary>
    Task<TopiRunDetail> GetRunAsync(Guid lessonId, CancellationToken ct = default);

    /// <summary>
    /// Đầu ra Topi của một buổi cho gia sư dạy buổi đó — chỉ các khoá có cờ bật (report, plan, tips, skills).
    /// Ném UnauthorizedAccessException nếu không phải buổi của gia sư.
    /// </summary>
    Task<Dictionary<string, object?>> GetForTutorAsync(Guid lessonId, string tutorUserId, CancellationToken ct = default);

    /// <summary>
    /// Mọi kỹ năng toán Topi đã thấy của một học sinh (của gia sư gọi), mức hiện tại và ngày ôn lại
    /// để lên mastered. Rỗng khi cờ Topi:Flags:Skills tắt.
    /// </summary>
    Task<TopiPupilSkillsResponse> GetPupilSkillsAsync(Guid studentId, string tutorUserId, CancellationToken ct = default);
}

public sealed record TopiFlagsResponse(
    [property: JsonPropertyName("report")] bool Report,
    [property: JsonPropertyName("plan")] bool Plan,
    [property: JsonPropertyName("tips")] bool Tips,
    [property: JsonPropertyName("skills")] bool Skills);

public sealed record TopiRunCounts(
    [property: JsonPropertyName("exercises")] int Exercises,
    [property: JsonPropertyName("pupil_events")] int PupilEvents,
    [property: JsonPropertyName("tutor_events")] int TutorEvents,
    [property: JsonPropertyName("dropped")] int Dropped,
    [property: JsonPropertyName("proposed_changes")] int ProposedChanges,
    [property: JsonPropertyName("first_seen")] int FirstSeen,
    [property: JsonPropertyName("errors")] int Errors);

public sealed record TopiRunSummary(
    [property: JsonPropertyName("lesson_id")] Guid LessonId,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("created_at")] DateTime CreatedAt,
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("counts")] TopiRunCounts? Counts);

public sealed record TopiRunDetail(
    [property: JsonPropertyName("lesson_id")] Guid LessonId,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("created_at")] DateTime CreatedAt,
    [property: JsonPropertyName("request_hash")] string? RequestHash,
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("response")] JsonElement? Response);
