namespace MV.DomainLayer.Entities;

/// <summary>Một nút kỹ năng của bản đồ kỹ năng toán lớp 6–9 (vd. N8.05). Seed từ migration V20261111.</summary>
public class RecorderSkillNode
{
    public string Id { get; set; } = null!;
    public short Grade { get; set; }
    public string Namevi { get; set; } = null!;
    public string? Nameen { get; set; }
}
