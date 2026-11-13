using Microsoft.EntityFrameworkCore;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Helpers;
using MV.InfrastructureLayer.DBContext;
using Xunit;
using static MV.ApplicationLayer.Services.TopiSkillStateBuilder;

namespace MV.ApplicationLayer.Tests;

/// <summary>skill_states cho Topi chạy bóng: mức đã xác nhận + trạng thái bóng từ các buổi trước.</summary>
public class TopiSkillStateBuilderTests
{
    private static readonly DateOnly D1 = new(2026, 10, 12);
    private static readonly DateOnly D2 = new(2026, 10, 19);
    private static readonly DateOnly D3 = new(2026, 11, 9);

    // ── Phần thuần ─────────────────────────────────────────────────────────

    [Fact]
    public void NoHistory_IsEmpty()
    {
        Assert.Empty(Build([], [], []));
    }

    [Fact]
    public void FirstSeenThenImproving_GivesImprovingWithDates()
    {
        var state = Assert.Single(Build([],
        [
            Ev("N7.03", SkillLevel.ToDo, SkillEventStatus.Proposed, D1),
            Ev("N7.03", SkillLevel.Improving, SkillEventStatus.Proposed, D2),
        ], []));

        Assert.Equal(("N7.03", SkillLevel.Improving, "2026-10-12", "2026-10-19", (string?)null),
            (state.Node, state.Level, state.FirstSeen, state.LastChange, state.StandardSince));
    }

    [Fact]
    public void RejectedEvent_IsIgnored()
    {
        var states = Build([],
        [
            Ev("N7.03", SkillLevel.Improving, SkillEventStatus.Proposed, D1),
            Ev("N7.03", SkillLevel.Standard, SkillEventStatus.Rejected, D2),
            Ev("N8.01", SkillLevel.ToDo, SkillEventStatus.Rejected, D2),
        ], []);

        var state = Assert.Single(states);
        Assert.Equal((SkillLevel.Improving, "2026-10-12"), (state.Level, state.LastChange));
    }

    [Fact]
    public void StandardSince_IsDateOfMoveToStandard()
    {
        var state = Assert.Single(Build([],
        [
            Ev("N8.05", SkillLevel.Improving, SkillEventStatus.Proposed, D1),
            Ev("N8.05", SkillLevel.Standard, SkillEventStatus.Proposed, D2),
        ], []));

        Assert.Equal((SkillLevel.Standard, "2026-10-19"), (state.Level, state.StandardSince));
    }

    [Fact]
    public void ConfirmedPupilSkill_OverridesShadowState()
    {
        var confirmed = new RecorderPupilSkill
        {
            Studentid = Guid.NewGuid(), Nodeid = "N7.03", Firstseenat = new DateOnly(2026, 9, 30),
            Firstlevel = SkillLevel.ToDo, Level = SkillLevel.Standard, Stars = 2,
            Updatedat = new DateTime(2026, 10, 5, 3, 0, 0),
        };

        var state = Assert.Single(Build([confirmed],
        [
            Ev("N7.03", SkillLevel.ToDo, SkillEventStatus.Proposed, D1),
            Ev("N7.03", SkillLevel.Improving, SkillEventStatus.Proposed, D2),
        ], []));

        Assert.Equal((SkillLevel.Standard, "2026-09-30", "2026-10-05"), (state.Level, state.FirstSeen, state.LastChange));
    }

    [Fact]
    public void Observations_OnlyForStateNodes_CappedAtTenLessons()
    {
        var runs = Enumerable.Range(0, 12)
            .Select(i => new PriorRun(Guid.NewGuid(), D1.AddDays(i), Obs(("N7.03", "wrong"), ("N9.99", "alone"))))
            .ToList();

        var state = Assert.Single(Build([], [Ev("N7.03", SkillLevel.ToDo, SkillEventStatus.Proposed, D1)], runs));

        Assert.Equal(MaxObservationLessons, state.Observations.Count);
        Assert.Equal("2026-10-14", state.Observations[0].LessonDate); // hai buổi cũ nhất bị bỏ
        Assert.All(state.Observations, o => Assert.Equal("wrong", o.Outcome));
    }

    // ── Đọc từ DB: chỉ các buổi trước ─────────────────────────────────────

    [Fact]
    public async Task Load_UsesEarlierLessonsOnly_NeverCurrentOrLater()
    {
        await using var db = CreateContext();
        var studentId = Guid.NewGuid();
        var earlier = AddLesson(db, studentId, At(D1));
        var current = AddLesson(db, studentId, At(D2));
        var later = AddLesson(db, studentId, At(D3));
        foreach (var l in new[] { earlier, current, later })
        {
            AddRun(db, l, Obs(("N7.03", l == earlier ? "hint" : "alone")));
            AddEvent(db, studentId, l, "N7.03", l == earlier ? SkillLevel.ToDo : SkillLevel.Mastered);
        }
        await db.SaveChangesAsync();

        var state = Assert.Single(await LoadAsync(db, current, studentId, default));

        Assert.Equal((SkillLevel.ToDo, "2026-10-12"), (state.Level, state.FirstSeen));
        var obs = Assert.Single(state.Observations);
        Assert.Equal(("2026-10-12", "hint"), (obs.LessonDate, obs.Outcome));
    }

    [Fact]
    public async Task Load_IgnoresOtherStudentsAndFailedRuns()
    {
        await using var db = CreateContext();
        var studentId = Guid.NewGuid();
        var mine = AddLesson(db, studentId, At(D1));
        var theirs = AddLesson(db, Guid.NewGuid(), At(D1));
        var current = AddLesson(db, studentId, At(D2));
        AddEvent(db, studentId, mine, "N7.03", SkillLevel.Improving);
        AddEvent(db, theirs.Studentid!.Value, theirs, "N8.01", SkillLevel.Standard);
        db.RecorderTopiRuns.Add(new RecorderTopiRun
        {
            Lessonid = mine.Lessonid, Version = "topi-v1.0", Status = TopiRunStatus.Failed,
            Response = Obs(("N7.03", "wrong")), Createdat = TimeZoneHelper.UtcNow,
        });
        await db.SaveChangesAsync();

        var state = Assert.Single(await LoadAsync(db, current, studentId, default));

        Assert.Equal(("N7.03", SkillLevel.Improving), (state.Node, state.Level));
        Assert.Empty(state.Observations);
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static PriorEvent Ev(string node, string to, string status, DateOnly date) =>
        new(node, to, status, date, date.ToDateTime(TimeOnly.MinValue));

    private static string Obs(params (string Node, string Outcome)[] items) =>
        "{\"skills\":{\"observations\":["
        + string.Join(",", items.Select(i => $"{{\"node\":\"{i.Node}\",\"outcome\":\"{i.Outcome}\",\"seg\":1}}"))
        + "]}}";

    /// <summary>10:00 giờ VN của ngày đó, tính bằng UTC.</summary>
    private static DateTime At(DateOnly d) => d.ToDateTime(new TimeOnly(3, 0));

    private static RecorderLesson AddLesson(AgoraDbContext db, Guid studentId, DateTime start)
    {
        var l = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(), Tutorid = "tutor-1", Studentid = studentId, Scheduledstart = start,
            Status = SessionRecordingStatus.Sent, Aistatus = RecorderAiStatus.None,
            Createdat = start, Updatedat = start,
        };
        db.RecorderLessons.Add(l);
        return l;
    }

    private static void AddRun(AgoraDbContext db, RecorderLesson l, string response) =>
        db.RecorderTopiRuns.Add(new RecorderTopiRun
        {
            Lessonid = l.Lessonid, Version = "topi-v1.0", Status = TopiRunStatus.Ok,
            Response = response, Createdat = l.Createdat,
        });

    private static void AddEvent(AgoraDbContext db, Guid studentId, RecorderLesson l, string node, string to) =>
        db.RecorderPupilSkillEvents.Add(new RecorderPupilSkillEvent
        {
            Id = Guid.NewGuid(), Studentid = studentId, Nodeid = node, Lessonid = l.Lessonid,
            Tolevel = to, Status = SkillEventStatus.Proposed, Createdat = l.Createdat,
        });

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
