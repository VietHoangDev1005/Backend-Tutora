namespace MV.DomainLayer.Entities;

/// <summary>
/// Một lần chạy Topi (tutora-ai POST /api/v1/topi/run) cho một buổi học, theo phiên bản.
/// <see cref="Response"/> là JSON tutora-ai trả về, giữ nguyên văn (jsonb). Khoá: buổi + phiên bản;
/// chạy lại sau lỗi thì ghi đè dòng 'failed'.
/// </summary>
public class RecorderTopiRun
{
    public Guid Lessonid { get; set; }
    public string Version { get; set; } = null!;

    /// <summary>Xem <see cref="Constants.TopiRunStatus"/>.</summary>
    public string Status { get; set; } = null!;
    public string? Requesthash { get; set; }
    public string? Response { get; set; }
    public string? Error { get; set; }
    public DateTime Createdat { get; set; }
}
