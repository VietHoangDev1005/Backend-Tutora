using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Exceptions;
using MV.DomainLayer.Helpers;

namespace MV.ApplicationLayer.Services;

/// <summary>Xem <see cref="ITopiSkillReviewService"/>.</summary>
public class TopiSkillReviewService(IAppDbContext db, IAppRecordingStorage storage) : ITopiSkillReviewService
{
    /// <summary>Thay đổi do gia sư tạo khi sửa kỹ năng Topi gán nhầm.</summary>
    public const string TutorFixRule = "tutor_fix";

    /// <summary>Số đoạn trước / sau đoạn bằng chứng đưa vào hội thoại.</summary>
    private const int Before = 2, After = 1;

    public async Task<List<TopiSkillReviewItem>> ListForLessonAsync(Guid lessonId, string tutorUserId, CancellationToken ct = default)
    {
        var lesson = await LoadOwnedLessonAsync(lessonId, tutorUserId, ct);
        var events = await db.RecorderPupilSkillEvents.AsNoTracking()
            .Where(e => e.Lessonid == lessonId && e.Rule != TutorFixRule)
            .OrderBy(e => e.Createdat).ThenBy(e => e.Nodeid)
            .ToListAsync(ct);
        if (events.Count == 0) return [];

        var nodeIds = events.Select(e => e.Nodeid)
            .Concat(events.Where(e => e.Correctednode != null).Select(e => e.Correctednode!))
            .Distinct().ToList();
        var names = await db.RecorderSkillNodes.AsNoTracking()
            .Where(n => nodeIds.Contains(n.Id))
            .ToDictionaryAsync(n => n.Id, n => n.Namevi, ct);

        var segments = await LoadSegmentsAsync(lesson, ct);
        var exercises = await LoadExercisesAsync(lessonId, ct);
        var hasAudio = !string.IsNullOrEmpty(lesson.Audiokey) && lesson.Audiodeletedat == null;

        return events.Select(e =>
        {
            var (seg, exerciseId) = PickEvidence(e.Evidence);
            var item = new TopiSkillReviewItem
            {
                Id = e.Id,
                Node = e.Nodeid,
                NameVi = names.GetValueOrDefault(e.Nodeid),
                FromLevel = e.Fromlevel,
                ToLevel = e.Tolevel,
                Star = e.Star,
                FirstSeen = e.Rule == TopiOutput.FirstSeenRule,
                Status = e.Status,
                Reason = e.Reviewreason,
                CorrectedNode = e.Correctednode,
                CorrectedNameVi = e.Correctednode is null ? null : names.GetValueOrDefault(e.Correctednode),
                Exercise = exerciseId is null ? null : exercises.GetValueOrDefault(exerciseId),
                HasAudio = hasAudio,
            };
            if (seg is int s && s >= 0 && s < segments.Count)
            {
                item.AtSec = segments[s].Start;
                for (var i = Math.Max(0, s - Before); i <= Math.Min(segments.Count - 1, s + After); i++)
                    item.Context.Add(new TopiSkillReviewLine
                    {
                        Seg = i, Start = segments[i].Start, Speaker = segments[i].Speaker,
                        Text = segments[i].Text, Evidence = i == s,
                    });
            }
            return item;
        }).ToList();
    }

    public async Task<List<TopiSkillReviewItem>> ReviewAsync(
        Guid eventId, string tutorUserId, TopiSkillReviewRequest request, CancellationToken ct = default)
    {
        var ev = await db.RecorderPupilSkillEvents.FirstOrDefaultAsync(e => e.Id == eventId && e.Rule != TutorFixRule, ct)
            ?? throw new RecorderNotFoundException("Không tìm thấy kỹ năng này.");
        await LoadOwnedLessonAsync(ev.Lessonid, tutorUserId, ct);

        var verdict = request.Verdict?.Trim().ToLowerInvariant();
        if (verdict is not (SkillEventStatus.Confirmed or SkillEventStatus.Rejected or SkillEventStatus.Proposed))
            throw new TopiSkillReviewInvalidException("Quyết định không hợp lệ.");

        string? corrected = null;
        if (verdict == SkillEventStatus.Rejected && !string.IsNullOrWhiteSpace(request.CorrectedNode))
        {
            corrected = request.CorrectedNode.Trim();
            if (corrected == ev.Nodeid)
                throw new TopiSkillReviewInvalidException("Kỹ năng sửa trùng với kỹ năng Topi đã chọn.");
            if (!await db.RecorderSkillNodes.AnyAsync(n => n.Id == corrected, ct))
                throw new TopiSkillReviewInvalidException("Không có kỹ năng này trong bản đồ.");
        }

        // Bỏ bản sửa cũ (nếu có) trước khi ghi quyết định mới.
        if (ev.Correctednode is not null)
        {
            var oldFix = await db.RecorderPupilSkillEvents
                .Where(e => e.Lessonid == ev.Lessonid && e.Studentid == ev.Studentid
                            && e.Nodeid == ev.Correctednode && e.Rule == TutorFixRule)
                .ToListAsync(ct);
            db.RecorderPupilSkillEvents.RemoveRange(oldFix);
        }

        var now = TimeZoneHelper.UtcNow;
        ev.Status = verdict;
        ev.Confirmedby = verdict == SkillEventStatus.Proposed ? null : tutorUserId;
        ev.Confirmedat = verdict == SkillEventStatus.Proposed ? null : now;
        ev.Reviewreason = verdict == SkillEventStatus.Rejected ? Truncate(request.Reason?.Trim(), 60) : null;
        ev.Correctednode = corrected;

        if (corrected is not null)
        {
            var current = await db.RecorderPupilSkills.AsNoTracking()
                .Where(p => p.Studentid == ev.Studentid && p.Nodeid == corrected)
                .Select(p => p.Level)
                .FirstOrDefaultAsync(ct);
            db.RecorderPupilSkillEvents.Add(new RecorderPupilSkillEvent
            {
                Id = Guid.NewGuid(),
                Studentid = ev.Studentid,
                Lessonid = ev.Lessonid,
                Nodeid = corrected,
                Fromlevel = current,
                Tolevel = ev.Tolevel,
                Star = ev.Star && current is not null,
                Rule = TutorFixRule,
                Evidence = ev.Evidence,
                Status = SkillEventStatus.Confirmed,
                Confirmedby = tutorUserId,
                Confirmedat = now,
                Createdat = now,
            });
        }

        await db.SaveChangesAsync(ct);
        return await ListForLessonAsync(ev.Lessonid, tutorUserId, ct);
    }

    public async Task<List<TopiSkillNodeItem>> ListNodesAsync(int grade, CancellationToken ct = default)
    {
        var low = (short)Math.Max(1, grade - 2);
        var high = (short)Math.Clamp(grade, 1, 12);
        return await db.RecorderSkillNodes.AsNoTracking()
            .Where(n => n.Grade >= low && n.Grade <= high)
            .OrderByDescending(n => n.Grade).ThenBy(n => n.Id)
            .Select(n => new TopiSkillNodeItem { Id = n.Id, Grade = n.Grade, NameVi = n.Namevi })
            .ToListAsync(ct);
    }

    private async Task<RecorderLesson> LoadOwnedLessonAsync(Guid lessonId, string tutorUserId, CancellationToken ct)
    {
        var lesson = await db.RecorderLessons.AsNoTracking().FirstOrDefaultAsync(l => l.Lessonid == lessonId, ct)
            ?? throw new RecorderNotFoundException("Không tìm thấy bản ghi.");
        if (lesson.Tutorid != tutorUserId)
            throw new UnauthorizedAccessException("Bản ghi này không phải của bạn.");
        return lesson;
    }

    private sealed record Segment(double Start, string Speaker, string Text);

    private async Task<List<Segment>> LoadSegmentsAsync(RecorderLesson lesson, CancellationToken ct)
    {
        if (!storage.Enabled || string.IsNullOrWhiteSpace(lesson.Transcriptkey)) return [];
        var json = await storage.GetTranscriptAsync(lesson.Transcriptkey, ct);
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("segments", out var segs) || segs.ValueKind != JsonValueKind.Array) return [];
            return segs.EnumerateArray().Select(s => new Segment(
                s.TryGetProperty("start", out var st) && st.ValueKind == JsonValueKind.Number ? st.GetDouble() : 0,
                s.TryGetProperty("speaker", out var sp) && sp.ValueKind == JsonValueKind.String ? sp.GetString() ?? "unknown" : "unknown",
                s.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String ? tx.GetString() ?? "" : "")).ToList();
        }
        catch (JsonException) { return []; }
    }

    /// <summary>Mã bài → đề bài, từ lần chạy Topi mới nhất của buổi (evidence.exercises).</summary>
    private async Task<Dictionary<string, string>> LoadExercisesAsync(Guid lessonId, CancellationToken ct)
    {
        var response = await db.RecorderTopiRuns.AsNoTracking()
            .Where(r => r.Lessonid == lessonId && r.Status == TopiRunStatus.Ok && r.Response != null)
            .OrderByDescending(r => r.Createdat)
            .Select(r => r.Response)
            .FirstOrDefaultAsync(ct);
        var result = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(response)) return result;
        try
        {
            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("evidence", out var ev) && ev.ValueKind == JsonValueKind.Object
                && ev.TryGetProperty("exercises", out var xs) && xs.ValueKind == JsonValueKind.Array)
            {
                foreach (var x in xs.EnumerateArray())
                {
                    if (x.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                        && x.TryGetProperty("quote", out var q) && q.ValueKind == JsonValueKind.String)
                        result[id.GetString()!] = Truncate(q.GetString(), 120)!;
                }
            }
        }
        catch (JsonException) { }
        return result;
    }

    /// <summary>Đoạn bằng chứng: quan sát sai/được gợi ý trước, rồi quan sát đầu tiên, rồi evidence_segs.</summary>
    private static (int? Seg, string? ExerciseId) PickEvidence(string? evidence)
    {
        if (string.IsNullOrWhiteSpace(evidence)) return (null, null);
        try
        {
            using var doc = JsonDocument.Parse(evidence);
            var root = doc.RootElement;
            if (root.TryGetProperty("observations", out var obs) && obs.ValueKind == JsonValueKind.Array)
            {
                var list = obs.EnumerateArray().Where(o => o.ValueKind == JsonValueKind.Object).ToList();
                var pick = list.FirstOrDefault(o => o.TryGetProperty("outcome", out var oc)
                        && oc.ValueKind == JsonValueKind.String && oc.GetString() is "wrong" or "hint" or "unfinished");
                if (pick.ValueKind != JsonValueKind.Object && list.Count > 0) pick = list[0];
                if (pick.ValueKind == JsonValueKind.Object)
                {
                    int? seg = pick.TryGetProperty("seg", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : null;
                    var ex = pick.TryGetProperty("exercise_id", out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() : null;
                    if (seg is not null) return (seg, ex);
                }
            }
            if (root.TryGetProperty("evidence_segs", out var segs) && segs.ValueKind == JsonValueKind.Array)
            {
                var first = segs.EnumerateArray().FirstOrDefault(v => v.ValueKind == JsonValueKind.Number);
                if (first.ValueKind == JsonValueKind.Number) return (first.GetInt32(), null);
            }
        }
        catch (JsonException) { }
        return (null, null);
    }

    private static string? Truncate(string? s, int max) =>
        string.IsNullOrEmpty(s) ? null : s.Length <= max ? s : s[..max];
}
