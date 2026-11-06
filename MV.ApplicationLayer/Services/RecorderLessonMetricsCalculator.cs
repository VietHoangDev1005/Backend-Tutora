using System.Text.Json;
using System.Text.RegularExpressions;
using MV.DomainLayer.Entities;

namespace MV.ApplicationLayer.Services;

/// <summary>
/// Score B v0: các chỉ số đếm được từ transcript đã ẩn danh, tính bằng code, không dùng model
/// (kế hoạch chất lượng buổi học, toptutor-main 60-output/specs/lesson-quality-plan.md, "script before model").
///
/// Giới hạn v0:
///   * Talk share tính trên CẢ buổi, chưa tách thời gian học thực (productive time) — cần nhãn đoạn từ model.
///   * Ngưỡng nghi "không chép nguyên văn" là đề xuất, chưa kiểm định trên golden set.
/// </summary>
public static partial class RecorderLessonMetricsCalculator
{
    public const string Version = "score-b-v0";

    /// <summary>Số lượt tối thiểu để xét độ đều của khoảng cách.</summary>
    public const int MinSegmentsForGapCheck = 20;

    /// <summary>
    /// Hệ số biến thiên khoảng cách lượt nói dưới ngưỡng này = đều bất thường. Hội thoại thật có CV cỡ 0,4–1;
    /// transcript do model dựng lại có khoảng cách cố định (CV ≈ 0). [đề xuất, chưa kiểm định]
    /// </summary>
    public const double SuspectGapCv = 0.15;

    public sealed record Segment(int Start, string Speaker, string Text);

    // Thẻ ẩn danh / ghi chú trong ngoặc vuông: [HỌC SINH], [GIA SƯ], [SĐT], [pause], [?] — không tính là từ.
    [GeneratedRegex(@"\[[^\]]{0,20}\]")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordRegex();

    public static List<Segment> ParseTranscriptJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new List<Segment>();
        if (!doc.RootElement.TryGetProperty("segments", out var segs) || segs.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var s in segs.EnumerateArray())
        {
            var start = s.TryGetProperty("start", out var st) && st.TryGetInt32(out var v) ? v : 0;
            var speaker = s.TryGetProperty("speaker", out var sp) ? sp.GetString() ?? "unknown" : "unknown";
            var text = s.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "";
            result.Add(new Segment(start, speaker, text));
        }
        return result;
    }

    public static int CountWords(string text) => WordRegex().Matches(TagRegex().Replace(text, " ")).Count;

    public static int CountUnclear(string text)
    {
        var n = 0;
        var i = 0;
        while ((i = text.IndexOf("[?]", i, StringComparison.Ordinal)) >= 0) { n++; i += 3; }
        return n;
    }

    public static RecorderLessonMetrics Compute(Guid lessonId, IReadOnlyList<Segment> segments, DateTime nowUtc)
    {
        int tutorTurns = 0, studentTurns = 0, tutorWords = 0, studentWords = 0, unknownWords = 0, unclear = 0;
        foreach (var s in segments)
        {
            var words = CountWords(s.Text);
            unclear += CountUnclear(s.Text);
            switch (s.Speaker)
            {
                case "tutor": tutorTurns++; tutorWords += words; break;
                case "student": studentTurns++; studentWords += words; break;
                default: unknownWords += words; break;
            }
        }

        var spoken = tutorWords + studentWords;
        decimal? share = spoken > 0 ? Math.Round((decimal)studentWords / spoken, 4) : null;

        decimal? minutes = null, wpm = null;
        if (segments.Count >= 2)
        {
            var span = segments[^1].Start - segments[0].Start;
            if (span > 0)
            {
                minutes = Math.Round(span / 60m, 2);
                wpm = Math.Round((tutorWords + studentWords + unknownWords) / (span / 60m), 2);
            }
        }

        var cv = GapCoefficientOfVariation(segments);
        var suspect = segments.Count >= MinSegmentsForGapCheck && cv is { } c && c < SuspectGapCv;

        return new RecorderLessonMetrics
        {
            Lessonid = lessonId,
            Metricsversion = Version,
            Computedat = nowUtc,
            Segmentcount = segments.Count,
            Tutorturns = tutorTurns,
            Studentturns = studentTurns,
            Tutorwords = tutorWords,
            Studentwords = studentWords,
            Unknownwords = unknownWords,
            Studenttalkshare = share,
            Bothvoices = tutorTurns > 0 && studentTurns > 0,
            Unclearmarks = unclear,
            Transcriptminutes = minutes,
            Wordsperminute = wpm,
            Gapcv = cv is { } g ? Math.Round((decimal)g, 4) : null,
            Suspectnonverbatim = suspect
        };
    }

    /// <summary>Độ lệch chuẩn / trung bình của khoảng cách giữa các mốc bắt đầu lượt nói liên tiếp.</summary>
    public static double? GapCoefficientOfVariation(IReadOnlyList<Segment> segments)
    {
        if (segments.Count < 3) return null;
        var gaps = new List<double>(segments.Count - 1);
        for (var i = 1; i < segments.Count; i++)
            gaps.Add(segments[i].Start - segments[i - 1].Start);

        var mean = gaps.Average();
        if (mean <= 0) return null;
        var variance = gaps.Sum(g => (g - mean) * (g - mean)) / gaps.Count;
        return Math.Sqrt(variance) / mean;
    }
}
