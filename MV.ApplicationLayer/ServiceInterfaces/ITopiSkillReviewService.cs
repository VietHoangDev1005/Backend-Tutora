using System.Text.Json.Serialization;

namespace MV.ApplicationLayer.ServiceInterfaces;

/// <summary>
/// Gia sư xem lại từng thay đổi kỹ năng Topi đề xuất cho một buổi: Đúng, Không đúng (kèm lý do),
/// hoặc sửa sang kỹ năng đúng. Chỉ dòng đã xác nhận mới tính là mức của học sinh.
/// </summary>
public interface ITopiSkillReviewService
{
    /// <summary>Các thay đổi kỹ năng của buổi, kèm bài, đoạn hội thoại quanh bằng chứng và mốc nghe lại.</summary>
    Task<List<TopiSkillReviewItem>> ListForLessonAsync(Guid lessonId, string tutorUserId, CancellationToken ct = default);

    /// <summary>Ghi quyết định của gia sư; trả lại danh sách của buổi sau khi ghi.</summary>
    Task<List<TopiSkillReviewItem>> ReviewAsync(Guid eventId, string tutorUserId, TopiSkillReviewRequest request, CancellationToken ct = default);

    /// <summary>Kỹ năng trong bản đồ cho lớp này và hai lớp dưới, để gia sư chọn khi Topi gán nhầm.</summary>
    Task<List<TopiSkillNodeItem>> ListNodesAsync(int grade, CancellationToken ct = default);
}

public sealed class TopiSkillReviewRequest
{
    /// <summary>"confirmed" (Đúng) · "rejected" (Không đúng) · "proposed" (Đổi lại).</summary>
    [JsonPropertyName("verdict")] public string Verdict { get; set; } = "";

    /// <summary>Lý do khi bác, không bắt buộc (tối đa 60 ký tự).</summary>
    [JsonPropertyName("reason")] public string? Reason { get; set; }

    /// <summary>Nút đúng khi Topi gán nhầm kỹ năng (chỉ khi bác).</summary>
    [JsonPropertyName("correctedNode")] public string? CorrectedNode { get; set; }
}

public sealed class TopiSkillReviewItem
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("node")] public string Node { get; set; } = "";
    [JsonPropertyName("nameVi")] public string? NameVi { get; set; }
    [JsonPropertyName("fromLevel")] public string? FromLevel { get; set; }
    [JsonPropertyName("toLevel")] public string ToLevel { get; set; } = "";
    [JsonPropertyName("star")] public bool Star { get; set; }
    [JsonPropertyName("firstSeen")] public bool FirstSeen { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    [JsonPropertyName("correctedNode")] public string? CorrectedNode { get; set; }
    [JsonPropertyName("correctedNameVi")] public string? CorrectedNameVi { get; set; }

    /// <summary>Đề bài của bài tập chứa bằng chứng (trích từ lời nói), nếu Topi ghi được.</summary>
    [JsonPropertyName("exercise")] public string? Exercise { get; set; }

    /// <summary>Giây bắt đầu của đoạn bằng chứng; app phát lại audio từ đây.</summary>
    [JsonPropertyName("atSec")] public double? AtSec { get; set; }
    [JsonPropertyName("hasAudio")] public bool HasAudio { get; set; }
    [JsonPropertyName("context")] public List<TopiSkillReviewLine> Context { get; set; } = [];
}

public sealed class TopiSkillReviewLine
{
    [JsonPropertyName("seg")] public int Seg { get; set; }
    [JsonPropertyName("start")] public double Start { get; set; }
    [JsonPropertyName("speaker")] public string Speaker { get; set; } = "unknown";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("evidence")] public bool Evidence { get; set; }
}

public sealed class TopiSkillNodeItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("grade")] public int Grade { get; set; }
    [JsonPropertyName("nameVi")] public string NameVi { get; set; } = "";
}
