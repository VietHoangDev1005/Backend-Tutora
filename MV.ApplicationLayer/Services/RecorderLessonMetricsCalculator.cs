using System.Text.Json;
using System.Text.RegularExpressions;
using MV.DomainLayer.Entities;

namespace MV.ApplicationLayer.Services;

/// <summary>
/// Score B (v1 từ 2026-11-13: thêm số câu hỏi của gia sư, thời gian chờ sau câu hỏi, quãng học sinh im lặng):
/// các chỉ số đếm được từ transcript đã ẩn danh, tính bằng code, không dùng model
/// (kế hoạch chất lượng buổi học, toptutor-main 60-output/specs/lesson-quality-plan.md, "script before model").
///
/// Giới hạn v0:
///   * Talk share tính trên CẢ buổi, chưa tách thời gian học thực (productive time) — cần nhãn đoạn từ model.
///   * Ngưỡng nghi "không chép nguyên văn" là đề xuất, chưa kiểm định trên golden set.
/// </summary>
public static partial class RecorderLessonMetricsCalculator
{
    public const string Version = "score-b-v1";

    /// <summary>Chỉ tính thời gian chờ khi học sinh trả lời trong khoảng này (giây).</summary>
    public const int MaxWaitSec = 60;

    /// <summary>Cần ít nhất ngần này mẫu mới trả về thời gian chờ trung bình.</summary>
    public const int MinWaitSamples = 3;

    /// <summary>Quãng không có lượt nói của học sinh dài từ ngần này (giây) trở lên thì báo.</summary>
    public const int QuietStretchSec = 8 * 60;

    public const int MaxQuietStretches = 3;

    public sealed record QuietStretch(int FromMin, int ToMin);

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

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
            Suspectnonverbatim = suspect,
            Tutorquestions = CountTutorQuestions(segments),
            Avgwaitafterquestionsec = AverageWaitAfterQuestion(segments),
            Studentquietstretches = SerializeQuietStretches(StudentQuietStretches(segments))
        };
    }

    public static bool IsQuestion(Segment s) =>
        s.Speaker == "tutor" && s.Text.Trim().EndsWith('?') && !s.Text.Trim().EndsWith("[?]", StringComparison.Ordinal);

    /// <summary>Lượt nói của gia sư kết thúc bằng "?" (sau khi bỏ khoảng trắng; dấu chưa rõ "[?]" không tính).</summary>
    public static int CountTutorQuestions(IReadOnlyList<Segment> segments) => segments.Count(IsQuestion);

    /// <summary>
    /// Trung bình (mốc bắt đầu lượt kế tiếp của học sinh − mốc bắt đầu câu hỏi), chỉ khi lượt kế tiếp là của
    /// học sinh và cách dưới <see cref="MaxWaitSec"/> giây. Null khi ít hơn <see cref="MinWaitSamples"/> mẫu.
    /// </summary>
    public static decimal? AverageWaitAfterQuestion(IReadOnlyList<Segment> segments)
    {
        var samples = new List<int>();
        for (var i = 0; i + 1 < segments.Count; i++)
        {
            if (!IsQuestion(segments[i])) continue;
            var next = segments[i + 1];
            if (next.Speaker != "student") continue;
            var wait = next.Start - segments[i].Start;
            if (wait >= 0 && wait < MaxWaitSec) samples.Add(wait);
        }
        if (samples.Count < MinWaitSamples) return null;
        return Math.Round((decimal)samples.Average(), 2);
    }

    /// <summary>
    /// Quãng ≥ <see cref="QuietStretchSec"/> giây không có lượt nói nào của học sinh, tính trên trục từ 0 tới mốc
    /// bắt đầu lượt nói cuối cùng. Dài nhất trước, tối đa <see cref="MaxQuietStretches"/>.
    /// </summary>
    public static List<QuietStretch> StudentQuietStretches(IReadOnlyList<Segment> segments)
    {
        if (segments.Count == 0) return new();
        var end = segments.Max(s => s.Start);
        var marks = new List<int> { 0 };
        marks.AddRange(segments.Where(s => s.Speaker == "student").Select(s => s.Start).OrderBy(x => x));
        marks.Add(end);

        var gaps = new List<(int From, int To)>();
        for (var i = 1; i < marks.Count; i++)
        {
            var from = marks[i - 1];
            var to = marks[i];
            if (to - from >= QuietStretchSec) gaps.Add((from, to));
        }

        return gaps
            .OrderByDescending(g => g.To - g.From)
            .ThenBy(g => g.From)
            .Take(MaxQuietStretches)
            .Select(g => new QuietStretch(
                (int)Math.Round(g.From / 60d, MidpointRounding.AwayFromZero),
                (int)Math.Round(g.To / 60d, MidpointRounding.AwayFromZero)))
            .ToList();
    }

    public static string SerializeQuietStretches(List<QuietStretch> stretches) =>
        JsonSerializer.Serialize(stretches, WebJson);

    /// <summary>Đọc lại cột student_quiet_stretches; null khi chưa tính (dòng v0) hoặc JSON hỏng.</summary>
    public static List<QuietStretch>? ParseQuietStretches(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<List<QuietStretch>>(json, WebJson);
        }
        catch (JsonException)
        {
            return null;
        }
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
