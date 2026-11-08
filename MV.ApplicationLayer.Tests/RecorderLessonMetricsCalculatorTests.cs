using MV.ApplicationLayer.Services;
using MV.DomainLayer.Entities;
using Xunit;
using Seg = MV.ApplicationLayer.Services.RecorderLessonMetricsCalculator.Segment;

namespace MV.ApplicationLayer.Tests;

public class RecorderLessonMetricsCalculatorTests
{
    private static readonly DateTime Now = new(2026, 11, 6, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CountWords_IgnoresAnonymisationTagsAndUnclearMarks()
    {
        Assert.Equal(3, RecorderLessonMetricsCalculator.CountWords("Chào [HỌC SINH], mệnh [?] đề."));
        Assert.Equal(0, RecorderLessonMetricsCalculator.CountWords("[GIA SƯ] [SĐT] [pause]"));
    }

    [Fact]
    public void Compute_TalkShareBothVoicesAndUnclear()
    {
        var segs = new List<Seg>
        {
            new(0, "tutor", "một hai ba bốn năm sáu"),
            new(30, "student", "bảy tám [?]"),
            new(45, "tutor", "chín mười"),
        };
        var m = RecorderLessonMetricsCalculator.Compute(Guid.NewGuid(), segs, Now);

        Assert.Equal(8, m.Tutorwords);
        Assert.Equal(2, m.Studentwords);
        Assert.Equal(0.2m, m.Studenttalkshare);
        Assert.True(m.Bothvoices);
        Assert.Equal(1, m.Unclearmarks);
        Assert.Equal(0.75m, m.Transcriptminutes);
        Assert.Equal(RecorderLessonMetricsCalculator.Version, m.Metricsversion);
    }

    [Fact]
    public void Compute_OnlyTutor_NotBothVoices()
    {
        var m = RecorderLessonMetricsCalculator.Compute(Guid.NewGuid(), [new(0, "tutor", "a b"), new(10, "tutor", "c")], Now);
        Assert.False(m.Bothvoices);
        Assert.Equal(0m, m.Studenttalkshare);
    }

    [Fact]
    public void Compute_Empty_HasNullShare()
    {
        var m = RecorderLessonMetricsCalculator.Compute(Guid.NewGuid(), [], Now);
        Assert.Null(m.Studenttalkshare);
        Assert.False(m.Bothvoices);
        Assert.False(m.Suspectnonverbatim);
    }

    [Fact]
    public void Compute_FixedSpacing_IsSuspectNonVerbatim()
    {
        // Mẫu thấy trên transcript 2026-11-05: lượt nói cách nhau đúng 90 giây, luân phiên 1–1.
        var segs = Enumerable.Range(0, 60)
            .Select(i => new Seg(5 + i * 90, i % 2 == 0 ? "tutor" : "student", "câu nói mẫu"))
            .ToList();
        var m = RecorderLessonMetricsCalculator.Compute(Guid.NewGuid(), segs, Now);

        Assert.Equal(0m, m.Gapcv);
        Assert.True(m.Suspectnonverbatim);
    }

    [Fact]
    public void Compute_IrregularSpacing_IsNotSuspect()
    {
        var starts = new[] { 4, 29, 44, 89, 115, 128, 156, 191, 205, 239, 258, 284, 318, 324, 359, 375, 383, 403, 440, 460, 506, 528 };
        var segs = starts.Select((s, i) => new Seg(s, i % 3 == 0 ? "student" : "tutor", "lời")).ToList();
        var m = RecorderLessonMetricsCalculator.Compute(Guid.NewGuid(), segs, Now);

        Assert.True(m.Gapcv > (decimal)RecorderLessonMetricsCalculator.SuspectGapCv);
        Assert.False(m.Suspectnonverbatim);
    }

    [Fact]
    public void ParseTranscriptJson_ReadsSegments()
    {
        const string json = """{"schemaVersion":2,"segments":[{"start":5,"speaker":"tutor","text":"Chào con"},{"start":20,"speaker":"student","text":"Dạ"}]}""";
        var segs = RecorderLessonMetricsCalculator.ParseTranscriptJson(json);

        Assert.Equal(2, segs.Count);
        Assert.Equal(new Seg(20, "student", "Dạ"), segs[1]);
    }

    [Fact]
    public void LessonDateVn_UsesScheduleInVietnamTime()
    {
        var lesson = new RecorderLesson { Scheduledstart = new DateTime(2026, 11, 5, 18, 0, 0) };
        Assert.Equal("2026-11-06", RecorderTranscriptFormatter.LessonDateVn(lesson));
    }
}
