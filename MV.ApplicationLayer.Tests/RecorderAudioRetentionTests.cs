using MV.ApplicationLayer.BackgroundJobs;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>
/// Audio giữ đủ 90 ngày sau buổi học, kể cả khi báo cáo AI và transcript đã xong
/// (trước 2026-11-26, các buổi đó bị xoá file ngay).
/// </summary>
public class RecorderAudioRetentionTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 12, 0, 0);
    private static readonly DateTime Cutoff = Now.AddDays(-RecorderRetention.AudioDays);
    private static readonly Func<RecorderLesson, bool> Due =
        RecorderAudioRetentionJob.DueForDeletion(Cutoff).Compile();

    private static RecorderLesson Lesson(DateTime? endedAt) => new()
    {
        Lessonid = Guid.NewGuid(),
        Storagekey = "app/tutor-1/lesson-a",
        Endedat = endedAt,
        Aistatus = RecorderAiStatus.Completed,
        Transcriptstatus = RecorderTranscriptStatus.Completed,
        Transcriptkey = "lesson-transcripts/lesson-a.json"
    };

    [Fact]
    public void FinishedLesson_WithReportAndTranscript_KeepsAudio()
        => Assert.False(Due(Lesson(Now.AddHours(-1))));

    [Fact]
    public void LessonEndedJustInside90Days_KeepsAudio()
        => Assert.False(Due(Lesson(Cutoff.AddMinutes(1))));

    [Fact]
    public void LessonEndedMoreThan90DaysAgo_IsDeleted()
        => Assert.True(Due(Lesson(Cutoff.AddMinutes(-1))));

    [Fact]
    public void LessonNotEnded_KeepsAudio()
        => Assert.False(Due(Lesson(null)));

    [Fact]
    public void AudioAlreadyDeleted_IsSkipped()
    {
        var lesson = Lesson(Cutoff.AddDays(-1));
        lesson.Audiodeletedat = Now.AddDays(-5);
        Assert.False(Due(lesson));
    }

    [Fact]
    public void LessonWithoutStorage_IsSkipped()
    {
        var lesson = Lesson(Cutoff.AddDays(-1));
        lesson.Storagekey = null;
        Assert.False(Due(lesson));
    }
}
