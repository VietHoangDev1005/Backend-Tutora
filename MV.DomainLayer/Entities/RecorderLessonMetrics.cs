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

    // ── score-b-v1 (null ở dòng v0 chưa tính lại) ──

    /// <summary>Lượt nói của gia sư kết thúc bằng dấu "?".</summary>
    public int? Tutorquestions { get; set; }
    /// <summary>Trung bình giây từ câu hỏi tới lượt nói kế tiếp của học sinh (&lt; 60 s); null khi &lt; 3 mẫu.</summary>
    public decimal? Avgwaitafterquestionsec { get; set; }
    /// <summary>JSON [{"fromMin":0,"toMin":20}] — quãng ≥ 8 phút học sinh không nói, dài nhất trước, tối đa 3.</summary>
    public string? Studentquietstretches { get; set; }
}
