using MV.ApplicationLayer.Services;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;
using Xunit;
using Seg = MV.ApplicationLayer.Services.RecorderLessonMetricsCalculator.Segment;

namespace MV.ApplicationLayer.Tests;

/// <summary>Score B v1: câu hỏi của gia sư, thời gian chờ sau câu hỏi, quãng học sinh im lặng; và API insights.</summary>
public class RecorderLessonMetricsV1Tests
{
    private static readonly DateTime Now = new(2026, 11, 13, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Version_IsV1()
    {
        var m = RecorderLessonMetricsCalculator.Compute(Guid.NewGuid(), [new(0, "tutor", "a")], Now);
        Assert.Equal("score-b-v1", m.Metricsversion);
    }

    [Fact]
    public void TutorQuestions_CountsTutorSegmentsEndingWithQuestionMark()
    {
        var segs = new List<Seg>
        {
            new(0, "tutor", "Con hiểu không?  "),
            new(5, "student", "Dạ hiểu?"),          // học sinh: không tính
            new(10, "tutor", "Đây là [?]"),          // dấu chưa rõ, không phải câu hỏi
            new(15, "tutor", "Tại sao vậy ?"),
            new(20, "tutor", "Làm tiếp nhé."),
        };
        Assert.Equal(2, RecorderLessonMetricsCalculator.CountTutorQuestions(segs));
    }

    [Fact]
    public void AverageWait_OnlyWhenNextIsStudentAndUnder60s_NeedsThreeSamples()
    {
        var segs = new List<Seg>
        {
            new(0, "tutor", "Câu một?"), new(2, "student", "Dạ"),       // 2
            new(10, "tutor", "Câu hai?"), new(14, "student", "Dạ"),     // 4
            new(20, "tutor", "Câu ba?"), new(20, "tutor", "Nghĩ đi"),   // lượt kế là gia sư: bỏ
            new(30, "tutor", "Câu bốn?"), new(100, "student", "Dạ"),    // ≥ 60 s: bỏ
            new(110, "tutor", "Câu năm?"), new(116, "student", "Dạ"),   // 6
        };
        Assert.Equal(4m, RecorderLessonMetricsCalculator.AverageWaitAfterQuestion(segs));

        var twoSamples = segs.Take(4).ToList();
        Assert.Null(RecorderLessonMetricsCalculator.AverageWaitAfterQuestion(twoSamples));
    }

    [Fact]
    public void QuietStretches_LongestFirst_Max3_AtLeast8Minutes()
    {
        var segs = new List<Seg>
        {
            new(0, "tutor", "Bắt đầu"),
            new(1200, "student", "Dạ"),         // 0–20 phút im
            new(1300, "student", "Dạ"),
            new(1300 + 9 * 60, "student", "Dạ"), // 9 phút
            new(2400, "student", "Dạ"),          // ~9 phút (1840 → 2400 = 560 s)
            new(2400 + 7 * 60, "student", "Dạ"), // 7 phút: không tính
            new(2400 + 7 * 60 + 600, "student", "Dạ"), // 10 phút
            new(4800, "tutor", "Hết"),           // tới cuối: 4800 − 3420 = 23 phút
        };
        var stretches = RecorderLessonMetricsCalculator.StudentQuietStretches(segs);

        Assert.Equal(3, stretches.Count);
        Assert.Equal(new RecorderLessonMetricsCalculator.QuietStretch(57, 80), stretches[0]);
        Assert.Equal(new RecorderLessonMetricsCalculator.QuietStretch(0, 20), stretches[1]);
        Assert.Equal(new RecorderLessonMetricsCalculator.QuietStretch(47, 57), stretches[2]);
    }

    [Fact]
    public void QuietStretches_NoStudent_IsWholeLesson_AndRoundTripsJson()
    {
        var m = RecorderLessonMetricsCalculator.Compute(Guid.NewGuid(),
            [new(0, "tutor", "a?"), new(600, "tutor", "b")], Now);

        var parsed = RecorderLessonMetricsCalculator.ParseQuietStretches(m.Studentquietstretches);
        Assert.Equal([new RecorderLessonMetricsCalculator.QuietStretch(0, 10)], parsed);
        Assert.Contains("\"fromMin\":0", m.Studentquietstretches);
        Assert.Equal(1, m.Tutorquestions);
        Assert.Null(m.Avgwaitafterquestionsec);
    }

    [Fact]
    public void Insights_NotAvailableWithoutMetricsOrTranscript()
    {
        var lesson = new RecorderLesson { Lessonid = Guid.NewGuid(), Transcriptstatus = RecorderTranscriptStatus.Completed };
        var r = RecorderInsightService.BuildInsights(lesson, null);
        Assert.False(r.Available);
        Assert.Null(r.TutorQuestions);

        lesson.Transcriptstatus = RecorderTranscriptStatus.Batching;
        Assert.False(RecorderInsightService.BuildInsights(lesson, new RecorderLessonMetrics()).Available);
    }

    [Fact]
    public void Insights_MapsMetricsAndMinutes()
    {
        var start = new DateTime(2026, 11, 12, 11, 0, 0);
        var lesson = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(),
            Transcriptstatus = RecorderTranscriptStatus.Completed,
            Durationsec = 5160,
            Scheduledstart = start,
            Scheduledend = start.AddMinutes(90)
        };
        var metrics = new RecorderLessonMetrics
        {
            Lessonid = lesson.Lessonid,
            Metricsversion = RecorderLessonMetricsCalculator.Version,
            Bothvoices = true,
            Studenttalkshare = 0.31m,
            Tutorturns = 120,
            Studentturns = 85,
            Tutorquestions = 42,
            Avgwaitafterquestionsec = 3.4m,
            Studentquietstretches = """[{"fromMin":0,"toMin":20}]""",
            Unclearmarks = 3
        };

        var r = RecorderInsightService.BuildInsights(lesson, metrics);

        Assert.True(r.Available);
        Assert.Equal(86, r.MinutesRecorded);
        Assert.Equal(90, r.MinutesPlanned);
        Assert.Equal(42, r.TutorQuestions);
        Assert.Equal(3.4m, r.AvgWaitAfterQuestionSec);
        Assert.Equal(20, Assert.Single(r.StudentQuietStretches!).ToMin);
    }
}
