using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;

namespace MV.ApplicationLayer.Services;

/// <summary>
/// Dựng <c>skill_states</c> cho request /topi/run. Khi chạy bóng, pupil_skill không bao giờ được ghi,
/// nên ngoài mức đã xác nhận còn có "trạng thái bóng" suy từ các buổi TRƯỚC của học sinh:
/// <list type="number">
/// <item>Nút có dòng pupil_skill: dùng dòng đó (đã xác nhận thì thắng).</item>
/// <item>Nút khác: từ pupil_skill_event chưa bị từ chối, theo ngày buổi học — level = to_level của sự kiện
/// mới nhất; first_seen = ngày buổi đầu thấy nút; standard_since = ngày sự kiện đưa lên standard gần nhất
/// (chỉ khi mức hiện tại là standard/mastered); last_change = ngày sự kiện mới nhất.</item>
/// <item>observations: từ skills.observations của các lần chạy 'ok' ở tối đa 10 buổi trước gần nhất —
/// không bao giờ lấy từ buổi hiện tại.</item>
/// </list>
/// Chỉ đọc, không ghi gì.
/// </summary>
public static class TopiSkillStateBuilder
{
    public const int MaxObservationLessons = 10;

    /// <summary>Một sự kiện kỹ năng của buổi trước, kèm ngày buổi học (giờ VN).</summary>
    public sealed record PriorEvent(string Node, string ToLevel, string Status, DateOnly LessonDate, DateTime CreatedAt);

    /// <summary>Một lần chạy Topi 'ok' của buổi trước, kèm ngày buổi học (giờ VN).</summary>
    public sealed record PriorRun(Guid LessonId, DateOnly LessonDate, string? ResponseJson);

    /// <summary>Đọc lịch sử của học sinh (chỉ các buổi trước <paramref name="lesson"/>) rồi gọi <see cref="Build"/>.</summary>
    public static async Task<List<TopiSkillState>> LoadAsync(
        IAppDbContext db, RecorderLesson lesson, Guid studentId, CancellationToken ct)
    {
        var at = LessonTime(lesson);
        var prior = db.RecorderLessons.AsNoTracking()
            .Where(l => l.Studentid == studentId && l.Lessonid != lesson.Lessonid
                && (l.Scheduledstart ?? l.Startedat ?? l.Createdat) < at)
            .Select(l => new { l.Lessonid, At = l.Scheduledstart ?? l.Startedat ?? l.Createdat });

        var pupilSkills = await db.RecorderPupilSkills.AsNoTracking()
            .Where(p => p.Studentid == studentId)
            .ToListAsync(ct);

        var events = (await (
                from e in db.RecorderPupilSkillEvents.AsNoTracking()
                join l in prior on e.Lessonid equals l.Lessonid
                where e.Studentid == studentId
                select new { e.Nodeid, e.Tolevel, e.Status, l.At, e.Createdat })
            .ToListAsync(ct))
            .Select(e => new PriorEvent(e.Nodeid, e.Tolevel, e.Status, VnDate(e.At), e.Createdat))
            .ToList();

        var runs = (await (
                from r in db.RecorderTopiRuns.AsNoTracking()
                join l in prior on r.Lessonid equals l.Lessonid
                where r.Status == TopiRunStatus.Ok && r.Response != null
                select new { r.Lessonid, l.At, r.Createdat, r.Response })
            .ToListAsync(ct))
            // Một buổi có thể có nhiều phiên bản: lấy lần chạy mới nhất của mỗi buổi.
            .GroupBy(r => r.Lessonid)
            .Select(g => g.OrderByDescending(r => r.Createdat).First())
            .Select(r => new PriorRun(r.Lessonid, VnDate(r.At), r.Response))
            .ToList();

        return Build(pupilSkills, events, runs);
    }

    /// <summary>Phần thuần (không DB) — mọi đầu vào phải là của các buổi TRƯỚC buổi đang chạy.</summary>
    public static List<TopiSkillState> Build(
        IReadOnlyList<RecorderPupilSkill> pupilSkills,
        IReadOnlyList<PriorEvent> priorEvents,
        IReadOnlyList<PriorRun> priorRuns)
    {
        var live = priorEvents
            .Where(e => e.Status != SkillEventStatus.Rejected && SkillLevel.IsValid(e.ToLevel))
            .OrderBy(e => e.LessonDate).ThenBy(e => e.CreatedAt)
            .ToList();
        var byNode = live.GroupBy(e => e.Node).ToDictionary(g => g.Key, g => g.ToList());

        var states = new Dictionary<string, TopiSkillState>();

        foreach (var p in pupilSkills)
        {
            var confirmedStandard = byNode.GetValueOrDefault(p.Nodeid)?
                .LastOrDefault(e => e.Status == SkillEventStatus.Confirmed && e.ToLevel == SkillLevel.Standard);
            states[p.Nodeid] = new TopiSkillState
            {
                Node = p.Nodeid,
                Level = p.Level,
                FirstSeen = Format(p.Firstseenat),
                LastChange = Format(VnDate(p.Updatedat)),
                StandardSince = IsAtLeastStandard(p.Level) && confirmedStandard is not null
                    ? Format(confirmedStandard.LessonDate) : null,
            };
        }

        foreach (var (node, list) in byNode)
        {
            if (states.ContainsKey(node)) continue; // đã xác nhận thì thắng
            var last = list[^1];
            var toStandard = list.LastOrDefault(e => e.ToLevel == SkillLevel.Standard);
            states[node] = new TopiSkillState
            {
                Node = node,
                Level = last.ToLevel,
                FirstSeen = Format(list[0].LessonDate),
                LastChange = Format(last.LessonDate),
                StandardSince = IsAtLeastStandard(last.ToLevel) && toStandard is not null
                    ? Format(toStandard.LessonDate) : null,
            };
        }

        if (states.Count == 0) return [];

        foreach (var run in priorRuns.OrderByDescending(r => r.LessonDate).Take(MaxObservationLessons).OrderBy(r => r.LessonDate))
        {
            foreach (var (node, outcome) in Observations(run.ResponseJson))
            {
                if (states.TryGetValue(node, out var s))
                    s.Observations.Add(new TopiSkillStateObservation { LessonDate = Format(run.LessonDate), Outcome = outcome });
            }
        }

        return states.Values.OrderBy(s => s.Node, StringComparer.Ordinal).ToList();
    }

    private static IEnumerable<(string Node, string Outcome)> Observations(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) yield break;
        List<(string, string)> found = [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("skills", out var skills) && skills.ValueKind == JsonValueKind.Object
                && skills.TryGetProperty("observations", out var obs) && obs.ValueKind == JsonValueKind.Array)
            {
                foreach (var o in obs.EnumerateArray())
                {
                    if (o.ValueKind == JsonValueKind.Object
                        && o.TryGetProperty("node", out var n) && n.ValueKind == JsonValueKind.String
                        && o.TryGetProperty("outcome", out var oc) && oc.ValueKind == JsonValueKind.String)
                        found.Add((n.GetString()!, oc.GetString()!));
                }
            }
        }
        catch (JsonException) { }
        foreach (var f in found) yield return f;
    }

    private static bool IsAtLeastStandard(string level) => level is SkillLevel.Standard or SkillLevel.Mastered;

    /// <summary>Mốc buổi học (UTC): theo lịch, không thì lúc bắt đầu ghi, không thì lúc tạo.</summary>
    public static DateTime LessonTime(RecorderLesson l) => l.Scheduledstart ?? l.Startedat ?? l.Createdat;

    private static DateOnly VnDate(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(7));

    private static string Format(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
