using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MV.ApplicationLayer.Helpers;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Helpers;

namespace MV.ApplicationLayer.BackgroundJobs;

/// <summary>Kết quả một lượt <see cref="TopiShadowJob"/> (để log và test).</summary>
public enum TopiShadowOutcome
{
    Disabled,
    LessonNotReady,
    NoStudent,
    AlreadyDone,
    Failed,
    Stored,
}

/// <summary>
/// Topi v1 chạy bóng (topi-api-contract.md, "Shadow job"): transcript JSON trên kho + mức kỹ năng hiện tại
/// của học sinh → tutora-ai /api/v1/topi/run → recorder.topi_run, và một dòng pupil_skill_event 'proposed'
/// cho mỗi proposed_changes / first_seen. Chạy lại an toàn: bỏ qua nếu buổi đã có lần chạy 'ok' cùng
/// phiên bản (Topi:Version). Lỗi được ghi vào topi_run (status 'failed'), không ném ra — Hangfire không
/// tự thử lại một lời gọi tốn tiền.
/// </summary>
public class TopiShadowJob(
    IAppDbContext db,
    IAppRecordingStorage storage,
    ITutorAiClient ai,
    IOptions<TopiSettings> options,
    ILogger<TopiShadowJob> logger,
    IAiFailureAlerter? alerter = null) : ITopiShadowJob
{
    private static readonly JsonSerializerOptions EvidenceJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public async Task RunAsync(Guid lessonId)
    {
        var outcome = await RunCoreAsync(lessonId, CancellationToken.None);
        logger.LogInformation("Topi chạy bóng buổi {LessonId}: {Outcome}.", lessonId, outcome);
    }

    public async Task<TopiShadowOutcome> RunCoreAsync(Guid lessonId, CancellationToken ct)
    {
        var settings = options.Value;
        if (!settings.ShadowEnabled) return TopiShadowOutcome.Disabled;

        var lesson = await db.RecorderLessons.AsNoTracking().FirstOrDefaultAsync(l => l.Lessonid == lessonId, ct);
        if (lesson is null || lesson.Transcriptstatus != RecorderTranscriptStatus.Completed
            || string.IsNullOrWhiteSpace(lesson.Transcriptkey))
            return TopiShadowOutcome.LessonNotReady;

        // pupil_skill gắn với học sinh ngoài nền tảng (recorder.students). Buổi có booking chưa có chỗ lưu kỹ năng.
        if (lesson.Studentid is not Guid studentId) return TopiShadowOutcome.NoStudent;

        var version = settings.Version;
        if (await db.RecorderTopiRuns.AnyAsync(
                r => r.Lessonid == lessonId && r.Version == version && r.Status == TopiRunStatus.Ok, ct))
            return TopiShadowOutcome.AlreadyDone;

        var json = storage.Enabled ? await storage.GetTranscriptAsync(lesson.Transcriptkey!, ct) : null;
        if (string.IsNullOrWhiteSpace(json))
        {
            await SaveRunAsync(lessonId, version, TopiRunStatus.Failed, null, null, "Không đọc được transcript trên kho.", ct);
            return TopiShadowOutcome.Failed;
        }

        var student = await db.RecorderStudents.AsNoTracking().FirstOrDefaultAsync(s => s.Studentid == studentId, ct);
        // Mức đã xác nhận (pupil_skill) + trạng thái bóng từ các buổi trước. Chỉ đọc.
        var skillStates = await TopiSkillStateBuilder.LoadAsync(db, lesson, studentId, ct);

        TopiRunRequest request;
        try
        {
            request = BuildRequest(lesson, student, studentId, json, skillStates);
        }
        catch (JsonException ex)
        {
            await SaveRunAsync(lessonId, version, TopiRunStatus.Failed, null, null, $"Transcript JSON hỏng: {ex.Message}", ct);
            return TopiShadowOutcome.Failed;
        }
        request.LastHomework = await LastHomeworkAsync(lesson, studentId, ct);

        var requestJson = JsonSerializer.Serialize(request);
        var requestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(requestJson))).ToLowerInvariant();

        var result = await ai.RunTopiAsync(request, ct);
        if (!result.Ok)
        {
            // topi_run.error lưu nguyên nhân đã phân loại ("topi 429 quota: …"), không lưu body thô
            // (body 422 của FastAPI lặp lại input — có thể chứa lời transcript).
            var failure = AiFailureClassifier.ClassifyTopiError(result.Error);
            logger.LogWarning("Topi buổi {LessonId} lỗi: {Failure}.", lessonId, failure.ToStoredText());
            await SaveRunAsync(lessonId, version, TopiRunStatus.Failed, requestHash, result.RawJson, failure.ToStoredText(), ct);
            if (alerter is not null)
                await alerter.ReportAsync(AiFailureSource.Topi, failure, lessonId, ct);
            return TopiShadowOutcome.Failed;
        }

        var response = result.Response!;
        if (!string.IsNullOrWhiteSpace(response.Version) && response.Version != version)
        {
            logger.LogWarning("Topi trả phiên bản {Got}, cấu hình chờ {Expected} — lưu theo phiên bản trả về.",
                response.Version, version);
            version = response.Version!;
        }

        var errors = response.Errors is { Count: > 0 }
            ? JsonSerializer.Serialize(response.Errors, EvidenceJson)
            : null;
        await AddProposedEventsAsync(lesson, studentId, response, skillStates, ct);
        await SaveRunAsync(lessonId, version, TopiRunStatus.Ok, requestHash, result.RawJson, errors, ct);
        return TopiShadowOutcome.Stored;
    }

    // ── Request ──────────────────────────────────────────────────────────────

    internal static TopiRunRequest BuildRequest(
        RecorderLesson lesson, RecorderStudent? student, Guid studentId, string transcriptJson,
        List<TopiSkillState> skillStates)
    {
        using var doc = JsonDocument.Parse(transcriptJson);
        var root = doc.RootElement;

        var segments = new List<TopiSegment>();
        if (root.TryGetProperty("segments", out var segs) && segs.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in segs.EnumerateArray())
            {
                segments.Add(new TopiSegment
                {
                    Start = s.TryGetProperty("start", out var st) && st.ValueKind == JsonValueKind.Number ? st.GetDouble() : 0,
                    Speaker = s.TryGetProperty("speaker", out var sp) && sp.ValueKind == JsonValueKind.String
                        ? sp.GetString() ?? "unknown" : "unknown",
                    Text = s.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String ? tx.GetString() ?? "" : "",
                });
            }
        }

        int? grade = root.TryGetProperty("grade", out var g) && g.ValueKind == JsonValueKind.Number ? g.GetInt32() : student?.Grade;
        var lessonDate = root.TryGetProperty("lessonDate", out var d) && d.ValueKind == JsonValueKind.String
            ? d.GetString()
            : RecorderTranscriptFormatter.LessonDateVn(lesson);
        int? duration = lesson.Durationsec > 0
            ? lesson.Durationsec
            : root.TryGetProperty("durationSec", out var du) && du.ValueKind == JsonValueKind.Number ? du.GetInt32() : null;
        int? bookedMin = lesson.Scheduledstart is { } from && lesson.Scheduledend is { } to && to > from
            ? (int)Math.Round((to - from).TotalMinutes)
            : null;

        return new TopiRunRequest
        {
            LessonId = lesson.Lessonid,
            StudentId = studentId,
            LessonDate = lessonDate,
            Grade = grade,
            Subject = "math",
            DurationSec = duration,
            BookedMin = bookedMin,
            Transcript = new TopiTranscript { Segments = segments },
            SkillStates = skillStates,
            Outputs = [.. TopiOutput.All],
        };
    }

    /// <summary>Bài về nhà của buổi trước: mọi câu giao bài trong evidence.homework_tasks của lần chạy Topi trước,
    /// nối bằng "; " (HW-ONE); kết quả cũ chỉ có evidence.homework_set.quote.</summary>
    private async Task<TopiQuote?> LastHomeworkAsync(RecorderLesson lesson, Guid studentId, CancellationToken ct)
    {
        var at = lesson.Scheduledstart ?? lesson.Startedat ?? lesson.Createdat;
        var previous = await (
                from r in db.RecorderTopiRuns.AsNoTracking()
                join l in db.RecorderLessons.AsNoTracking() on r.Lessonid equals l.Lessonid
                where l.Studentid == studentId && l.Lessonid != lesson.Lessonid
                    && r.Status == TopiRunStatus.Ok && r.Response != null
                    && (l.Scheduledstart ?? l.Startedat ?? l.Createdat) < at
                orderby (l.Scheduledstart ?? l.Startedat ?? l.Createdat) descending
                select r.Response)
            .FirstOrDefaultAsync(ct);
        if (previous is null) return null;

        try
        {
            using var doc = JsonDocument.Parse(previous);
            if (doc.RootElement.TryGetProperty("evidence", out var evTasks) && evTasks.ValueKind == JsonValueKind.Object
                && evTasks.TryGetProperty("homework_tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array)
            {
                var quotes = tasks.EnumerateArray()
                    .Where(t => t.ValueKind == JsonValueKind.Object && t.TryGetProperty("quote", out var tq)
                        && tq.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(tq.GetString()))
                    .Select(t => t.GetProperty("quote").GetString()!.Trim())
                    .Distinct()
                    .ToList();
                if (quotes.Count > 0) return new TopiQuote { Quote = string.Join("; ", quotes) };
            }
            if (doc.RootElement.TryGetProperty("evidence", out var ev) && ev.ValueKind == JsonValueKind.Object
                && ev.TryGetProperty("homework_set", out var hw) && hw.ValueKind == JsonValueKind.Object
                && hw.TryGetProperty("quote", out var q) && q.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(q.GetString()))
                return new TopiQuote { Quote = q.GetString() };
        }
        catch (JsonException) { }
        return null;
    }

    // ── Kết quả ──────────────────────────────────────────────────────────────

    /// <summary>
    /// proposed_changes và first_seen → pupil_skill_event 'proposed'. Nút không có trong skill_node hoặc
    /// mức lạ bị bỏ (log). Không đụng pupil_skill: chỉ gia sư xác nhận mới đổi mức.
    /// </summary>
    private async Task AddProposedEventsAsync(
        RecorderLesson lesson, Guid studentId, TopiRunResponse response,
        IReadOnlyList<TopiSkillState> skillStates, CancellationToken ct)
    {
        var skills = response.Skills;
        if (skills is null) return;

        var knownNodes = (await db.RecorderSkillNodes.AsNoTracking().Select(n => n.Id).ToListAsync(ct)).ToHashSet();
        var alreadySeen = skillStates.Select(s => s.Node).ToHashSet();
        var observations = skills.Observations ?? [];
        var now = TimeZoneHelper.UtcNow;
        var dropped = 0;

        string EvidenceFor(string node, IEnumerable<int>? segs) => JsonSerializer.Serialize(new
        {
            version = response.Version,
            evidence_segs = segs?.ToList() ?? [],
            observations = observations.Where(o => o.Node == node)
                .Select(o => new { o.ExerciseId, o.Outcome, o.Seg, o.Quote })
                .Select(o => new { exercise_id = o.ExerciseId, outcome = o.Outcome, seg = o.Seg, quote = o.Quote }),
        }, EvidenceJson);

        foreach (var c in skills.ProposedChanges ?? [])
        {
            if (c.Node is null || !knownNodes.Contains(c.Node) || !SkillLevel.IsValid(c.To)
                || (c.From is not null && !SkillLevel.IsValid(c.From)))
            {
                dropped++;
                continue;
            }
            db.RecorderPupilSkillEvents.Add(new RecorderPupilSkillEvent
            {
                Id = Guid.NewGuid(),
                Studentid = studentId,
                Nodeid = c.Node,
                Lessonid = lesson.Lessonid,
                Fromlevel = c.From,
                Tolevel = c.To!,
                Star = c.Star,
                Rule = Truncate(c.Rule, 40),
                Evidence = EvidenceFor(c.Node, c.EvidenceSegs),
                Status = SkillEventStatus.Proposed,
                Createdat = now,
            });
        }

        foreach (var f in skills.FirstSeen ?? [])
        {
            if (f.Node is null || !knownNodes.Contains(f.Node) || !SkillLevel.IsValid(f.Level))
            {
                dropped++;
                continue;
            }
            if (alreadySeen.Contains(f.Node)) continue;
            db.RecorderPupilSkillEvents.Add(new RecorderPupilSkillEvent
            {
                Id = Guid.NewGuid(),
                Studentid = studentId,
                Nodeid = f.Node,
                Lessonid = lesson.Lessonid,
                Fromlevel = null,
                Tolevel = f.Level!,
                Star = false, // mức lúc mới thấy không được sao
                Rule = TopiOutput.FirstSeenRule,
                Evidence = EvidenceFor(f.Node, null),
                Status = SkillEventStatus.Proposed,
                Createdat = now,
            });
        }

        if (dropped > 0)
            logger.LogWarning("Topi buổi {LessonId}: bỏ {Count} đề xuất kỹ năng (nút hoặc mức không hợp lệ).",
                lesson.Lessonid, dropped);
    }

    private async Task SaveRunAsync(
        Guid lessonId, string version, string status, string? requestHash, string? response, string? error,
        CancellationToken ct)
    {
        var run = await db.RecorderTopiRuns.FirstOrDefaultAsync(r => r.Lessonid == lessonId && r.Version == version, ct);
        if (run is null)
        {
            run = new RecorderTopiRun { Lessonid = lessonId, Version = version };
            db.RecorderTopiRuns.Add(run);
        }
        run.Status = status;
        run.Requesthash = requestHash;
        run.Response = IsJson(response) ? response : null;
        run.Error = error is null ? null : Truncate(error, 4000);
        run.Createdat = TimeZoneHelper.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private static bool IsJson(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        try { using var _ = JsonDocument.Parse(s); return true; }
        catch (JsonException) { return false; }
    }

    private static string? Truncate(string? v, int max) => v is null || v.Length <= max ? v : v[..max];
}

/// <summary>Xếp hàng <see cref="ITopiShadowJob"/> sau khi lưu transcript — chỉ khi Topi:ShadowEnabled.</summary>
public class TopiShadowTrigger(
    IBackgroundJobClient jobs, IOptions<TopiSettings> options, ILogger<TopiShadowTrigger> logger) : ITopiShadowTrigger
{
    public bool OnTranscriptSaved(Guid lessonId)
    {
        if (!options.Value.ShadowEnabled) return false;
        try
        {
            jobs.Enqueue<ITopiShadowJob>(j => j.RunAsync(lessonId));
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không xếp hàng được Topi cho buổi {LessonId}.", lessonId);
            return false;
        }
    }
}
