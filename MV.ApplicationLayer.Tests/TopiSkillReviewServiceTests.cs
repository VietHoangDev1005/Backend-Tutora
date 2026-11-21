using Microsoft.EntityFrameworkCore;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Exceptions;
using MV.DomainLayer.Helpers;
using MV.InfrastructureLayer.DBContext;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>Gia sư xem lại thay đổi kỹ năng: Đúng / Không đúng (lý do) / sửa kỹ năng / Đổi lại (2026-11-22).</summary>
public class TopiSkillReviewServiceTests
{
    private const string Tutor = "tutor-1";
    private const string TranscriptKey = "lesson-transcripts/t.json";
    private const string TranscriptJson = """
        {"segments":[
          {"start":10,"speaker":"tutor","text":"Khai triển (x+4)² cho cô."},
          {"start":20,"speaker":"student","text":"Dạ x² cộng 16 ạ."},
          {"start":30,"speaker":"tutor","text":"Còn thiếu gì?"},
          {"start":40,"speaker":"student","text":"Cộng 8x ạ."},
          {"start":50,"speaker":"tutor","text":"Đúng rồi."}]}
        """;

    [Fact]
    public async Task List_GivesExerciseContextAndAudio_HidesTutorFixRows()
    {
        await using var db = CreateContext();
        var (lesson, ev) = Seed(db);
        await db.SaveChangesAsync();

        var items = await Service(db).ListForLessonAsync(lesson.Lessonid, Tutor);

        var item = Assert.Single(items);
        Assert.Equal(ev.Id, item.Id);
        Assert.Equal("Hằng đẳng thức", item.NameVi);
        Assert.Equal("Khai triển (x+4)²", item.Exercise);
        Assert.Equal(20, item.AtSec);
        Assert.True(item.HasAudio);
        Assert.Equal([0, 1, 2], item.Context.Select(c => c.Seg));
        Assert.True(item.Context.Single(c => c.Seg == 1).Evidence);
        Assert.Equal(SkillEventStatus.Proposed, item.Status);
    }

    [Fact]
    public async Task Confirm_ThenUndo()
    {
        await using var db = CreateContext();
        var (lesson, ev) = Seed(db);
        await db.SaveChangesAsync();
        var svc = Service(db);

        var after = await svc.ReviewAsync(ev.Id, Tutor, new TopiSkillReviewRequest { Verdict = "confirmed" });
        Assert.Equal(SkillEventStatus.Confirmed, Assert.Single(after).Status);
        var saved = await db.RecorderPupilSkillEvents.SingleAsync(e => e.Id == ev.Id);
        Assert.Equal(Tutor, saved.Confirmedby);

        after = await svc.ReviewAsync(ev.Id, Tutor, new TopiSkillReviewRequest { Verdict = "proposed" });
        Assert.Equal(SkillEventStatus.Proposed, Assert.Single(after).Status);
        Assert.Null((await db.RecorderPupilSkillEvents.SingleAsync(e => e.Id == ev.Id)).Confirmedby);
    }

    [Fact]
    public async Task RejectWithCorrectedSkill_AddsConfirmedFix_UndoRemovesIt()
    {
        await using var db = CreateContext();
        var (lesson, ev) = Seed(db);
        await db.SaveChangesAsync();
        var svc = Service(db);

        var after = await svc.ReviewAsync(ev.Id, Tutor,
            new TopiSkillReviewRequest { Verdict = "rejected", Reason = "Sai kỹ năng", CorrectedNode = "N8.03" });

        var item = Assert.Single(after);
        Assert.Equal(SkillEventStatus.Rejected, item.Status);
        Assert.Equal("Sai kỹ năng", item.Reason);
        Assert.Equal("N8.03", item.CorrectedNode);
        Assert.Equal("Nhân đa thức", item.CorrectedNameVi);
        var fix = await db.RecorderPupilSkillEvents.SingleAsync(e => e.Rule == TopiSkillReviewService.TutorFixRule);
        Assert.Equal("N8.03", fix.Nodeid);
        Assert.Equal(SkillEventStatus.Confirmed, fix.Status);
        Assert.Equal(ev.Tolevel, fix.Tolevel);

        await svc.ReviewAsync(ev.Id, Tutor, new TopiSkillReviewRequest { Verdict = "proposed" });
        Assert.False(await db.RecorderPupilSkillEvents.AnyAsync(e => e.Rule == TopiSkillReviewService.TutorFixRule));
    }

    [Fact]
    public async Task Review_RejectsBadInputAndOtherTutors()
    {
        await using var db = CreateContext();
        var (_, ev) = Seed(db);
        await db.SaveChangesAsync();
        var svc = Service(db);

        await Assert.ThrowsAsync<TopiSkillReviewInvalidException>(() =>
            svc.ReviewAsync(ev.Id, Tutor, new TopiSkillReviewRequest { Verdict = "maybe" }));
        await Assert.ThrowsAsync<TopiSkillReviewInvalidException>(() =>
            svc.ReviewAsync(ev.Id, Tutor, new TopiSkillReviewRequest { Verdict = "rejected", CorrectedNode = "N9.99" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            svc.ReviewAsync(ev.Id, "tutor-other", new TopiSkillReviewRequest { Verdict = "confirmed" }));
    }

    [Fact]
    public async Task Nodes_GradeAndTwoBelow()
    {
        await using var db = CreateContext();
        Seed(db);
        db.RecorderSkillNodes.Add(new RecorderSkillNode { Id = "N5.01", Grade = 5, Namevi = "Phân số" });
        await db.SaveChangesAsync();

        var nodes = await Service(db).ListNodesAsync(8);
        Assert.Equal(["N8.01", "N8.03", "N7.03"], nodes.Select(n => n.Id));
    }

    private static TopiSkillReviewService Service(AgoraDbContext db)
    {
        var storage = new FakeStorage();
        storage.Transcripts[TranscriptKey] = TranscriptJson;
        return new TopiSkillReviewService(db, storage);
    }

    private static (RecorderLesson Lesson, RecorderPupilSkillEvent Event) Seed(AgoraDbContext db)
    {
        db.RecorderSkillNodes.AddRange(
            new RecorderSkillNode { Id = "N8.01", Grade = 8, Namevi = "Hằng đẳng thức" },
            new RecorderSkillNode { Id = "N8.03", Grade = 8, Namevi = "Nhân đa thức" },
            new RecorderSkillNode { Id = "N7.03", Grade = 7, Namevi = "Quy tắc dấu" });
        var studentId = Guid.NewGuid();
        var lesson = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(), Tutorid = Tutor, Studentid = studentId,
            Status = SessionRecordingStatus.Sent, Aistatus = RecorderAiStatus.Completed,
            Transcriptkey = TranscriptKey, Audiokey = "app/x/merged.m4a",
            Createdat = TimeZoneHelper.UtcNow, Updatedat = TimeZoneHelper.UtcNow,
        };
        db.RecorderLessons.Add(lesson);
        db.RecorderTopiRuns.Add(new RecorderTopiRun
        {
            Lessonid = lesson.Lessonid, Version = "topi-v1.0", Status = TopiRunStatus.Ok, Createdat = TimeZoneHelper.UtcNow,
            Response = """{"evidence":{"exercises":[{"id":"X1","quote":"Khai triển (x+4)²"}]}}""",
        });
        var ev = new RecorderPupilSkillEvent
        {
            Id = Guid.NewGuid(), Studentid = studentId, Lessonid = lesson.Lessonid, Nodeid = "N8.01",
            Fromlevel = SkillLevel.ToDo, Tolevel = SkillLevel.Improving, Rule = "improving",
            Evidence = """{"observations":[{"exercise_id":"X1","outcome":"hint","seg":1,"quote":"Dạ x² cộng 16 ạ."}]}""",
            Status = SkillEventStatus.Proposed, Createdat = TimeZoneHelper.UtcNow,
        };
        db.RecorderPupilSkillEvents.Add(ev);
        return (lesson, ev);
    }

    private static AgoraDbContext CreateContext() => new TestDbContext(
        new DbContextOptionsBuilder<AgoraDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class TestDbContext(DbContextOptions<AgoraDbContext> options) : AgoraDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<QuestionBank>().Ignore(q => q.Embedding);
            modelBuilder.Entity<TutoraKbChunk>().Ignore(c => c.Embedding);
        }
    }
}
