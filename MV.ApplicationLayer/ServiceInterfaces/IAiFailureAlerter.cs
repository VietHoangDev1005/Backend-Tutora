using MV.ApplicationLayer.Helpers;

namespace MV.ApplicationLayer.ServiceInterfaces;

/// <summary>
/// Báo cho đội vận hành khi job AI lỗi do nhà cung cấp (hết tiền, hết quota, sai khoá…). Gom theo
/// (nguồn, nhà cung cấp, loại lỗi) và giới hạn tối đa một cảnh báo mỗi AiFailureAlerts:ThrottleMinutes.
/// Không bao giờ ném lỗi ra job gọi nó.
/// </summary>
public interface IAiFailureAlerter
{
    /// <param name="source">Job: <see cref="AiFailureSource"/>.</param>
    /// <param name="failure">Lỗi đã phân loại.</param>
    /// <param name="lessonId">Buổi bị ảnh hưởng (chỉ id — không tên học sinh).</param>
    Task ReportAsync(string source, AiFailure failure, Guid? lessonId = null, CancellationToken ct = default);
}

public static class AiFailureSource
{
    public const string LessonReport = "lesson_report";
    public const string Transcript = "transcript";
    public const string Topi = "topi";

    public static string Label(string source) => source switch
    {
        LessonReport => "báo cáo buổi học",
        Transcript => "chép lời",
        Topi => "Topi",
        _ => source,
    };
}
