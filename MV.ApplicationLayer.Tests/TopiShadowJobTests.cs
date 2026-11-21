using System.Text.Json;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MV.ApplicationLayer.BackgroundJobs;
using MV.ApplicationLayer.Helpers;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Exceptions;
using MV.DomainLayer.Helpers;
using MV.InfrastructureLayer.DBContext;
using MV.PresentationLayer.Migrations;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>Topi v1 chạy bóng: job, trigger sau khi lưu transcript, và đọc kết quả theo cờ.</summary>
public class TopiShadowJobTests
{
    private const string Tutor = "tutor-1";
    private const string TranscriptKey = "lesson-transcripts/x.json";

    private const string TranscriptJson = """
        {"schemaVersion":2,"grade":8,"lessonDate":"2026-11-09","durationSec":5160,
         "segments":[{"start":12,"speaker":"tutor","text":"Bài 1 nhé"},{"start":30.5,"speaker":"student","text":"trừ a trừ b"}]}
        """;

    private const string OkResponse = """
        {"lesson_id":"00000000-0000-0000-0000-000000000000","version":"topi-v1.0",
         "evidence":{"exercises":[{"id":"X1"}],"pupil_events":[{"type":"error","seg":1,"quote":"trừ a trừ b"}],
                     "tutor_events":[],"homework_set":{"seg":1,"quote":"làm bài 3"},"check":{"kept":2,"dropped":[{"label":"x","reason":"bad_seg"}]}},
         "report":{"quality_line":"86 of 90 min"},
         "skills":{"observations":[{"node":"N7.03","exercise_id":"X1","outcome":"wrong","seg":1,"quote":"trừ a trừ b"}],
                   "proposed_changes":[{"node":"N7.03","from":"improving","to":"to_do","star":false,"rule":"R-down","evidence_segs":[1]},
                                       {"node":"N0.99","from":"to_do","to":"improving","star":true,"rule":"R-improving","evidence_segs":[1]}],
                   "first_seen":[{"node":"N8.01","level":"standard"},{"node":"N7.03","level":"to_do"}]},
         "plan":{"gaps":[],"steps":[]},
         "tips":{"did_well":{"text":"ok","seg":0,"quote":"Bài 1 nhé"}},
         "errors":{}}
        """;

    // ── Job ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Run_StoresRunAndProposedEvents_AndLeavesPupilSkillAlone()
    {
        await using var db = CreateContext();
        var (lesson, student) = Seed(db);
        var pupilSkill = new RecorderPupilSkill
        {
            Studentid = student.Studentid, Nodeid = "N7.03", Firstseenat = new DateOnly(2026, 10, 12),
            Firstlevel = SkillLevel.ToDo, Level = SkillLevel.Improving, Stars = 1, Updatedat = new DateTime(2026, 11, 1),
        };
        db.RecorderPupilSkills.Add(pupilSkill);
        await db.SaveChangesAsync();
        var ai = new FakeTopiClient(Ok());

        var outcome = await Job(db, ai).RunCoreAsync(lesson.Lessonid, default);

        Assert.Equal(TopiShadowOutcome.Stored, outcome);
        var run = Assert.Single(db.RecorderTopiRuns);
        Assert.Equal(TopiRunStatus.Ok, run.Status);
        Assert.Equal("topi-v1.0", run.Version);
        Assert.NotNull(run.Requesthash);
        Assert.Equal("86 of 90 min", JsonDocument.Parse(run.Response!).RootElement
            .GetProperty("report").GetProperty("quality_line").GetString());

        // Request: transcript, trạng thái kỹ năng, đủ bốn đầu ra.
        var req = Assert.Single(ai.Requests);
        Assert.Equal(2, req.Transcript.Segments.Count);
        Assert.Equal(30.5, req.Transcript.Segments[1].Start);
        Assert.Equal(8, req.Grade);
        Assert.Equal("2026-11-09", req.LessonDate);
        Assert.Equal(90, req.BookedMin);
        Assert.Equal("N7.03", Assert.Single(req.SkillStates).Node);
        Assert.Equal(TopiOutput.All, req.Outputs);

        // Đề xuất: N7.03 (đổi mức) + N8.01 (mới thấy). N0.99 không có trong skill_node → bỏ;
        // first_seen N7.03 bỏ vì học sinh đã có kỹ năng này.
        var events = db.RecorderPupilSkillEvents.OrderBy(e => e.Nodeid).ToList();
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal(SkillEventStatus.Proposed, e.Status));
        Assert.Equal(("improving", "to_do", "R-down"), (events[0].Fromlevel, events[0].Tolevel, events[0].Rule));
        Assert.Contains("trừ a trừ b", events[0].Evidence);
        Assert.Equal((null, "standard", TopiOutput.FirstSeenRule, false),
            (events[1].Fromlevel, events[1].Tolevel, events[1].Rule, events[1].Star));

        // pupil_skill không đổi.
        var after = Assert.Single(db.RecorderPupilSkills.AsNoTracking());
        Assert.Equal((SkillLevel.Improving, (short)1, pupilSkill.Updatedat), (after.Level, after.Stars, after.Updatedat));
    }

    [Fact]
    public async Task Run_NextLessonGetsShadowStateFromEarlierRun_WithoutWritingPupilSkill()
    {
        await using var db = CreateContext();
        var (first, student) = Seed(db);
        await db.SaveChangesAsync();
        await Job(db, new FakeTopiClient(Ok())).RunCoreAsync(first.Lessonid, default);

        var next = AddLesson(db, student.Studentid, first.Scheduledstart!.Value.AddDays(7));
        next.Transcriptkey = TranscriptKey;
        next.Transcriptstatus = RecorderTranscriptStatus.Completed;
        await db.SaveChangesAsync();
        var ai = new FakeTopiClient(TopiRunResult.Fail("stop"));
        await Job(db, ai).RunCoreAsync(next.Lessonid, default);

        var states = Assert.Single(ai.Requests).SkillStates.ToDictionary(s => s.Node);
        Assert.Equal(["N7.03", "N8.01"], states.Keys.Order());
        Assert.Equal((SkillLevel.ToDo, "2026-11-09"), (states["N7.03"].Level, states["N7.03"].FirstSeen));
        Assert.Equal((SkillLevel.Standard, "2026-11-09"), (states["N8.01"].Level, states["N8.01"].StandardSince));
        var obs = Assert.Single(states["N7.03"].Observations);
        Assert.Equal(("2026-11-09", "wrong"), (obs.LessonDate, obs.Outcome));
        Assert.Empty(db.RecorderPupilSkills);
    }

    [Fact]
    public async Task Run_SkipsWhenSuccessfulRunExists()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        db.RecorderTopiRuns.Add(new RecorderTopiRun
        {
            Lessonid = lesson.Lessonid, Version = "topi-v1.0", Status = TopiRunStatus.Ok,
            Response = "{}", Createdat = TimeZoneHelper.UtcNow,
        });
        await db.SaveChangesAsync();
        var ai = new FakeTopiClient(Ok());

        Assert.Equal(TopiShadowOutcome.AlreadyDone, await Job(db, ai).RunCoreAsync(lesson.Lessonid, default));
        Assert.Empty(ai.Requests);
        Assert.Empty(db.RecorderPupilSkillEvents);
    }

    [Fact]
    public async Task Run_DoesNothingWhenShadowDisabled()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        await db.SaveChangesAsync();
        var ai = new FakeTopiClient(Ok());

        var outcome = await Job(db, ai, new TopiSettings { ShadowEnabled = false }).RunCoreAsync(lesson.Lessonid, default);

        Assert.Equal(TopiShadowOutcome.Disabled, outcome);
        Assert.Empty(ai.Requests);
        Assert.Empty(db.RecorderTopiRuns);
    }

    [Fact]
    public async Task Run_FailureIsStored_ThenRetrySucceedsOnSameRow()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        await db.SaveChangesAsync();

        var failing = new FakeTopiClient(TopiRunResult.Fail("HTTP 502: bad gateway"));
        Assert.Equal(TopiShadowOutcome.Failed, await Job(db, failing).RunCoreAsync(lesson.Lessonid, default));
        var run = Assert.Single(db.RecorderTopiRuns);
        Assert.Equal((TopiRunStatus.Failed, "topi 502 other: bad gateway"), (run.Status, run.Error));
        Assert.Empty(db.RecorderPupilSkillEvents);

        Assert.Equal(TopiShadowOutcome.Stored, await Job(db, new FakeTopiClient(Ok())).RunCoreAsync(lesson.Lessonid, default));
        run = Assert.Single(db.RecorderTopiRuns);
        Assert.Equal(TopiRunStatus.Ok, run.Status);
        Assert.Null(run.Error);
    }

    [Fact]
    public async Task Run_OpenAiCreditExhausted_StoresQuotaKindAndAlerts()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        await db.SaveChangesAsync();

        const string body = "{\"detail\":\"OpenAI error: Error code: 429 - {'error': {'message': 'Your credit balance is too low', 'code': 'credit_balance_exhausted'}}\"}";
        var alerter = new RecordingAlerter();
        var failing = new FakeTopiClient(TopiRunResult.Fail($"HTTP 429: {body}"));

        Assert.Equal(TopiShadowOutcome.Failed, await Job(db, failing, alerter: alerter).RunCoreAsync(lesson.Lessonid, default));

        var run = Assert.Single(db.RecorderTopiRuns);
        Assert.StartsWith("topi 429 quota: OpenAI error", run.Error);
        var (source, failure, lessonId) = Assert.Single(alerter.Reports);
        Assert.Equal((AiFailureSource.Topi, AiFailureKind.Quota, 429, lesson.Lessonid),
            (source, failure.Kind, failure.Status, lessonId));
    }

    [Fact]
    public async Task Run_Validation422_DoesNotStoreBodyThatMayEchoTranscript()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        await db.SaveChangesAsync();

        var failing = new FakeTopiClient(TopiRunResult.Fail("HTTP 422: {\"detail\":[{\"input\":\"Con giải phương trình x+2=5\"}]}"));
        await Job(db, failing).RunCoreAsync(lesson.Lessonid, default);

        var run = Assert.Single(db.RecorderTopiRuns);
        Assert.StartsWith("topi 422 other:", run.Error);
        Assert.DoesNotContain("phương trình", run.Error);
    }

    [Fact]
    public async Task Run_SendsLastHomeworkFromPreviousRun()
    {
        await using var db = CreateContext();
        var (lesson, student) = Seed(db);
        var earlier = AddLesson(db, student.Studentid, lesson.Scheduledstart!.Value.AddDays(-3));
        db.RecorderTopiRuns.Add(new RecorderTopiRun
        {
            Lessonid = earlier.Lessonid, Version = "topi-v1.0", Status = TopiRunStatus.Ok,
            Response = OkResponse, Createdat = TimeZoneHelper.UtcNow,
        });
        await db.SaveChangesAsync();
        var ai = new FakeTopiClient(Ok());

        await Job(db, ai).RunCoreAsync(lesson.Lessonid, default);

        Assert.Equal("làm bài 3", Assert.Single(ai.Requests).LastHomework?.Quote);
    }

    [Fact]
    public async Task Run_SendsEveryHomeworkTaskFromPreviousRun()
    {
        await using var db = CreateContext();
        var (lesson, student) = Seed(db);
        var earlier = AddLesson(db, student.Studentid, lesson.Scheduledstart!.Value.AddDays(-3));
        const string response = """
            {"lesson_id":"00000000-0000-0000-0000-000000000000","version":"topi-v1.0",
             "evidence":{"homework_set":{"seg":4,"quote":"làm bài 3"},
                         "homework_tasks":[{"seg":4,"quote":"làm bài 3","task":"bài 3","due":null},
                                           {"seg":6,"quote":"đọc trước bài 4","task":"đọc bài 4","due":"thứ Sáu"}]}}
            """;
        db.RecorderTopiRuns.Add(new RecorderTopiRun
        {
            Lessonid = earlier.Lessonid, Version = "topi-v1.0", Status = TopiRunStatus.Ok,
            Response = response, Createdat = TimeZoneHelper.UtcNow,
        });
        await db.SaveChangesAsync();
        var ai = new FakeTopiClient(Ok());

        await Job(db, ai).RunCoreAsync(lesson.Lessonid, default);

        Assert.Equal("làm bài 3; đọc trước bài 4", Assert.Single(ai.Requests).LastHomework?.Quote);
    }

    [Fact]
    public async Task Run_MissingTranscript_StoresFailedRunWithoutCallingAi()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        await db.SaveChangesAsync();
        var ai = new FakeTopiClient(Ok());

        var outcome = await Job(db, ai, storage: new FakeStorage()).RunCoreAsync(lesson.Lessonid, default);

        Assert.Equal(TopiShadowOutcome.Failed, outcome);
        Assert.Empty(ai.Requests);
        Assert.Equal(TopiRunStatus.Failed, Assert.Single(db.RecorderTopiRuns).Status);
    }

    // ── Trigger ────────────────────────────────────────────────────────────

    [Fact]
    public void Trigger_EnqueuesOnRecorderQueueOnlyWhenShadowEnabled()
    {
        var jobs = new FakeJobClient();
        var lessonId = Guid.NewGuid();

        Assert.False(Trigger(jobs, enabled: false).OnTranscriptSaved(lessonId));
        Assert.Empty(jobs.Created);

        Assert.True(Trigger(jobs, enabled: true).OnTranscriptSaved(lessonId));
        var (job, state) = Assert.Single(jobs.Created);
        Assert.Equal(nameof(ITopiShadowJob.RunAsync), job.Method.Name);
        Assert.Equal(lessonId, job.Args[0]);
        Assert.IsType<EnqueuedState>(state);
        // Queue chọn bằng [Queue] trên interface (bộ lọc Hangfire áp lúc chạy, không thấy ở client giả).
        var queue = (QueueAttribute)Attribute.GetCustomAttribute(job.Method, typeof(QueueAttribute))!;
        Assert.Equal(IRecorderAiService.RecorderQueue, queue.Queue);
    }

    // ── Đọc kết quả ────────────────────────────────────────────────────────

    [Fact]
    public async Task TutorRead_ReturnsOnlyFlaggedOutputs()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        db.RecorderTopiRuns.Add(new RecorderTopiRun
        {
            Lessonid = lesson.Lessonid, Version = "topi-v1.0", Status = TopiRunStatus.Ok,
            Response = OkResponse, Createdat = TimeZoneHelper.UtcNow,
        });
        await db.SaveChangesAsync();

        var none = await Read(db, new TopiFlags()).GetForTutorAsync(lesson.Lessonid, Tutor);
        Assert.Equal(["lesson_id"], none.Keys);

        var some = await Read(db, new TopiFlags { Plan = true, Tips = true }).GetForTutorAsync(lesson.Lessonid, Tutor);
        Assert.True(some.ContainsKey("plan"));
        Assert.True(some.ContainsKey("tips"));
        Assert.False(some.ContainsKey("report"));
        Assert.False(some.ContainsKey("skills"));
        Assert.False(some.ContainsKey("evidence"));
        Assert.Equal("ok", ((JsonElement)some["tips"]!).GetProperty("did_well").GetProperty("text").GetString());
    }

    [Fact]
    public async Task TutorRead_Skills_GetVietnameseNames()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        db.RecorderSkillNodes.Add(new RecorderSkillNode { Id = "N7.09", Grade = 7, Namevi = "Biểu thức đại số, tính giá trị" });
        db.RecorderTopiRuns.Add(new RecorderTopiRun
        {
            Lessonid = lesson.Lessonid, Version = "topi-v1.0", Status = TopiRunStatus.Ok,
            Response = """{"skills":{"first_seen":[{"node":"N7.09","level":"improving"},{"node":"N0.00","level":"to_do"}],"observations":[{"node":"N7.09","outcome":"alone"}],"proposed_changes":[]}}""",
            Createdat = TimeZoneHelper.UtcNow,
        });
        await db.SaveChangesAsync();

        var r = await Read(db, new TopiFlags { Skills = true }).GetForTutorAsync(lesson.Lessonid, Tutor);
        var skills = (System.Text.Json.Nodes.JsonObject)r["skills"]!;
        Assert.Equal("Biểu thức đại số, tính giá trị", (string?)skills["first_seen"]![0]!["name_vi"]);
        Assert.Equal("Biểu thức đại số, tính giá trị", (string?)skills["observations"]![0]!["name_vi"]);
        Assert.Null(skills["first_seen"]![1]!["name_vi"]);
    }

    [Fact]
    public async Task PupilSkills_LevelsNamesAndReviewDate()
    {
        await using var db = CreateContext();
        var (lesson, student) = Seed(db);
        var earlier = AddLesson(db, student.Studentid, new DateTime(2026, 11, 2, 11, 0, 0));
        db.RecorderPupilSkillEvents.AddRange(
            new RecorderPupilSkillEvent { Id = Guid.NewGuid(), Studentid = student.Studentid, Nodeid = "N8.01",
                Lessonid = earlier.Lessonid, Tolevel = SkillLevel.Improving, Status = SkillEventStatus.Confirmed,
                Createdat = TimeZoneHelper.UtcNow },
            new RecorderPupilSkillEvent { Id = Guid.NewGuid(), Studentid = student.Studentid, Nodeid = "N8.01",
                Lessonid = lesson.Lessonid, Fromlevel = SkillLevel.Improving, Tolevel = SkillLevel.Standard,
                Status = SkillEventStatus.Confirmed, Star = true, Createdat = TimeZoneHelper.UtcNow },
            new RecorderPupilSkillEvent { Id = Guid.NewGuid(), Studentid = student.Studentid, Nodeid = "N7.03",
                Lessonid = lesson.Lessonid, Tolevel = SkillLevel.ToDo, Status = SkillEventStatus.Confirmed,
                Createdat = TimeZoneHelper.UtcNow },
            // Chưa xác nhận: không hiện trên hồ sơ.
            new RecorderPupilSkillEvent { Id = Guid.NewGuid(), Studentid = student.Studentid, Nodeid = "N8.02",
                Lessonid = lesson.Lessonid, Tolevel = SkillLevel.Improving, Status = SkillEventStatus.Proposed,
                Createdat = TimeZoneHelper.UtcNow });
        await db.SaveChangesAsync();

        var off = await Read(db, new TopiFlags()).GetPupilSkillsAsync(student.Studentid, Tutor);
        Assert.Empty(off.Skills);

        var r = await Read(db, new TopiFlags { Skills = true }).GetPupilSkillsAsync(student.Studentid, Tutor);
        var std = Assert.Single(r.Skills, s => s.Node == "N8.01");
        Assert.Equal(SkillLevel.Standard, std.Level);
        Assert.Equal("Đơn thức, đa thức nhiều biến, thu gọn", std.NameVi);
        Assert.Equal("2026-11-09", std.StandardSince);
        Assert.Equal("2026-11-30", std.ReviewFrom);
        var todo = Assert.Single(r.Skills, s => s.Node == "N7.03");
        Assert.Equal(SkillLevel.ToDo, todo.Level);
        Assert.Null(todo.ReviewFrom);
        Assert.DoesNotContain(r.Skills, s => s.Node == "N8.02");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Read(db, new TopiFlags { Skills = true }).GetPupilSkillsAsync(student.Studentid, "tutor-other"));
    }

    [Fact]
    public async Task TutorRead_OtherTutorsLesson_IsRejected()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Read(db, new TopiFlags { Report = true }).GetForTutorAsync(lesson.Lessonid, "tutor-other"));
        await Assert.ThrowsAsync<RecorderNotFoundException>(() =>
            Read(db, new TopiFlags { Report = true }).GetForTutorAsync(Guid.NewGuid(), Tutor));
    }

    [Fact]
    public void Flags_DefaultAllFalse_AndFollowConfig()
    {
        using var db = CreateContext();
        Assert.Equal(new TopiFlagsResponse(false, false, false, false), Read(db, new TopiSettings().Flags).GetFlags());
        Assert.Equal(new TopiFlagsResponse(true, false, false, true),
            Read(db, new TopiFlags { Report = true, Skills = true }).GetFlags());
    }

    [Fact]
    public async Task AdminList_FiltersByVietnamDayAndCounts()
    {
        await using var db = CreateContext();
        var (lesson, _) = Seed(db);
        db.RecorderTopiRuns.Add(new RecorderTopiRun
        {
            // 2026-11-10 18:00 UTC = 2026-11-11 01:00 giờ VN.
            Lessonid = lesson.Lessonid, Version = "topi-v1.0", Status = TopiRunStatus.Ok,
            Response = OkResponse, Createdat = new DateTime(2026, 11, 10, 18, 0, 0),
        });
        await db.SaveChangesAsync();
        var read = Read(db, new TopiFlags());

        Assert.Empty(await read.ListRunsAsync(new DateOnly(2026, 11, 10)));
        var row = Assert.Single(await read.ListRunsAsync(new DateOnly(2026, 11, 11)));
        Assert.Equal(new TopiRunCounts(1, 1, 0, 1, 2, 2, 0), row.Counts);

        var detail = await read.GetRunAsync(lesson.Lessonid);
        Assert.Equal("topi-v1.0", detail.Response!.Value.GetProperty("version").GetString());
    }

    [Fact]
    public void Migration_IsEmbeddedForDeploymentRunner()
    {
        var resources = typeof(ManagedMigrationRunner).Assembly.GetManifestResourceNames();
        Assert.Contains(resources, r => r.Contains(".ManagedMigrations.", StringComparison.Ordinal)
            && r.EndsWith("V20261111__recorder_topi.sql", StringComparison.OrdinalIgnoreCase));
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static TopiRunResult Ok() =>
        new(JsonSerializer.Deserialize<TopiRunResponse>(OkResponse), OkResponse, null);

    private static TopiShadowJob Job(
        AgoraDbContext db, ITutorAiClient ai, TopiSettings? settings = null, FakeStorage? storage = null,
        IAiFailureAlerter? alerter = null)
    {
        if (storage is null)
        {
            storage = new FakeStorage();
            storage.Transcripts[TranscriptKey] = TranscriptJson;
        }
        return new TopiShadowJob(db, storage, ai, Options.Create(settings ?? new TopiSettings { ShadowEnabled = true }),
            NullLogger<TopiShadowJob>.Instance, alerter);
    }

    private static TopiShadowTrigger Trigger(IBackgroundJobClient jobs, bool enabled) =>
        new(jobs, Options.Create(new TopiSettings { ShadowEnabled = enabled }), NullLogger<TopiShadowTrigger>.Instance);

    private static TopiReadService Read(AgoraDbContext db, TopiFlags flags) =>
        new(db, Options.Create(new TopiSettings { Flags = flags }));

    private static (RecorderLesson Lesson, RecorderStudent Student) Seed(AgoraDbContext db)
    {
        db.RecorderSkillNodes.AddRange(
            new RecorderSkillNode { Id = "N7.03", Grade = 7, Namevi = "Quy tắc dấu ngoặc và chuyển vế với số hữu tỉ" },
            new RecorderSkillNode { Id = "N8.01", Grade = 8, Namevi = "Đơn thức, đa thức nhiều biến, thu gọn" });
        var student = new RecorderStudent
        {
            Studentid = Guid.NewGuid(), Tutorid = Tutor, Fullname = "An", Grade = 8,
            Consentstatus = RecorderConsentStatus.TutorConfirmed,
            Createdat = TimeZoneHelper.UtcNow, Updatedat = TimeZoneHelper.UtcNow,
        };
        db.RecorderStudents.Add(student);
        var lesson = AddLesson(db, student.Studentid, new DateTime(2026, 11, 9, 11, 0, 0));
        lesson.Scheduledend = lesson.Scheduledstart!.Value.AddMinutes(90);
        lesson.Durationsec = 5160;
        lesson.Transcriptkey = TranscriptKey;
        lesson.Transcriptstatus = RecorderTranscriptStatus.Completed;
        return (lesson, student);
    }

    private static RecorderLesson AddLesson(AgoraDbContext db, Guid studentId, DateTime scheduledStart)
    {
        var l = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(), Tutorid = Tutor, Studentid = studentId, Scheduledstart = scheduledStart,
            Status = SessionRecordingStatus.Sent, Aistatus = RecorderAiStatus.None,
            Createdat = TimeZoneHelper.UtcNow, Updatedat = TimeZoneHelper.UtcNow,
        };
        db.RecorderLessons.Add(l);
        return l;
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

    /// <summary>tutora-ai giả: ghi lại request, trả kết quả dựng sẵn.</summary>
    private sealed class FakeTopiClient(TopiRunResult result) : ITutorAiClient
    {
        public List<TopiRunRequest> Requests { get; } = [];

        public Task<TopiRunResult> RunTopiAsync(TopiRunRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(result);
        }

        public Task<List<AiRankedTutor>?> RankAsync(string? query, IReadOnlyList<string> candidateIds, int topK, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<float[]?> EmbedAsync(string id, string text, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task EmbedTutorAsync(string tutorId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<AiExtractedQuestion>?> ExtractPdfAsync(byte[] pdfBytes, string fileName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<KbUploadResult?> KbUploadAsync(byte[] fileBytes, string fileName, string? uploadedBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int?> KbUpdateContentAsync(string documentId, string content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<AiSimilarQuestion>> FindSimilarQuestionsAsync(string text, string? chapter, string? difficulty, IReadOnlyList<Guid> excludeIds, int topK, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AiMaterialExtraction?> ExtractMaterialAsync(byte[] fileBytes, string fileName, string? subject = null, string? grade = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AiGeneratedPractice?> GeneratePracticeAsync(IReadOnlyList<AiMaterialSource> materials, string prompt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeJobClient : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Created { get; } = [];

        public string Create(Job job, IState state)
        {
            Created.Add((job, state));
            return Created.Count.ToString();
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => true;
    }
}
