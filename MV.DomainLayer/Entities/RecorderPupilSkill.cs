namespace MV.DomainLayer.Entities;

/// <summary>
/// Mức hiện tại của một học sinh trên một nút kỹ năng. Chỉ đổi khi gia sư xác nhận một
/// <see cref="RecorderPupilSkillEvent"/> — job Topi chạy bóng không bao giờ ghi bảng này.
/// </summary>
public class RecorderPupilSkill
{
    public Guid Studentid { get; set; }
    public string Nodeid { get; set; } = null!;
    public Guid? Firstseenlesson { get; set; }

    /// <summary>Ngày buổi học đầu tiên thấy kỹ năng (giờ Việt Nam).</summary>
    public DateOnly Firstseenat { get; set; }

    /// <summary>Mức lúc mới thấy — không được sao. Xem <see cref="Constants.SkillLevel"/>.</summary>
    public string Firstlevel { get; set; } = null!;
    public string Level { get; set; } = null!;
    public short Stars { get; set; }
    public DateTime Updatedat { get; set; }
}
