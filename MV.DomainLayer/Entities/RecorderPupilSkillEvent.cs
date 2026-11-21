namespace MV.DomainLayer.Entities;

/// <summary>
/// Một đề xuất đổi mức kỹ năng (hoặc kỹ năng mới thấy lần đầu: <see cref="Fromlevel"/> = null),
/// kèm bằng chứng từ transcript. Trạng thái: proposed → confirmed | rejected (gia sư quyết).
/// </summary>
public class RecorderPupilSkillEvent
{
    public Guid Id { get; set; }
    public Guid Studentid { get; set; }
    public string Nodeid { get; set; } = null!;
    public Guid Lessonid { get; set; }
    public string? Fromlevel { get; set; }
    public string Tolevel { get; set; } = null!;
    public bool Star { get; set; }
    public string? Rule { get; set; }

    /// <summary>JSON: số đoạn transcript và các quan sát (node, outcome, seg, quote) làm căn cứ.</summary>
    public string? Evidence { get; set; }

    /// <summary>Xem <see cref="Constants.SkillEventStatus"/>.</summary>
    public string Status { get; set; } = null!;
    public string? Confirmedby { get; set; }
    public DateTime? Confirmedat { get; set; }

    /// <summary>Lý do gia sư bác đề xuất (review_reason), vd. "Sai kỹ năng".</summary>
    public string? Reviewreason { get; set; }

    /// <summary>Nút gia sư chọn thay khi Topi gán nhầm kỹ năng (corrected_node).</summary>
    public string? Correctednode { get; set; }
    public DateTime Createdat { get; set; }
}
