namespace MV.DomainLayer.Entities;

/// <summary>
/// Chỉ số một buổi học tính bằng code từ transcript đã ẩn danh (score B v0). Không dùng model.
/// Tính lại khi <see cref="Metricsversion"/> khác phiên bản hiện tại.
/// </summary>
public class RecorderLessonMetrics
{
    public Guid Lessonid { get; set; }
    public string Metricsversion { get; set; } = null!;
    public DateTime Computedat { get; set; }

    public int Segmentcount { get; set; }
    public int Tutorturns { get; set; }
    public int Studentturns { get; set; }
    public int Tutorwords { get; set; }
    public int Studentwords { get; set; }
    public int Unknownwords { get; set; }

    /// <summary>Từ của học sinh / (từ gia sư + từ học sinh). Null khi không có từ nào.</summary>
    public decimal? Studenttalkshare { get; set; }
    public bool Bothvoices { get; set; }
    public int Unclearmarks { get; set; }
    public decimal? Transcriptminutes { get; set; }
    public decimal? Wordsperminute { get; set; }

    /// <summary>Hệ số biến thiên khoảng cách giữa các lượt nói.</summary>
    public decimal? Gapcv { get; set; }
    public bool Suspectnonverbatim { get; set; }
}
