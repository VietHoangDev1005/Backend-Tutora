using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Exceptions;

namespace MV.ApplicationLayer.Services;

public class TopiReadService(IAppDbContext db, IOptions<TopiSettings> options) : ITopiReadService
{
    public TopiFlagsResponse GetFlags()
    {
        var f = options.Value.Flags ?? new TopiFlags();
        return new TopiFlagsResponse(f.Report, f.Plan, f.Tips, f.Skills);
    }

    public async Task<List<TopiRunSummary>> ListRunsAsync(DateOnly date, CancellationToken ct = default)
    {
        // created_at lưu UTC; ngày lọc theo giờ Việt Nam (UTC+7).
        var from = date.ToDateTime(TimeOnly.MinValue).AddHours(-7);
        var to = from.AddDays(1);
        var runs = await db.RecorderTopiRuns.AsNoTracking()
            .Where(r => r.Createdat >= from && r.Createdat < to)
            .OrderByDescending(r => r.Createdat)
            .ToListAsync(ct);

        return runs.Select(r => new TopiRunSummary(
            r.Lessonid, r.Version, r.Status, r.Createdat, r.Error, Count(r.Response))).ToList();
    }

    public async Task<TopiRunDetail> GetRunAsync(Guid lessonId, CancellationToken ct = default)
    {
        var run = await db.RecorderTopiRuns.AsNoTracking()
            .Where(r => r.Lessonid == lessonId)
            .OrderByDescending(r => r.Createdat)
            .FirstOrDefaultAsync(ct)
            ?? throw new RecorderNotFoundException("Buổi này chưa có lần chạy Topi.");

        return new TopiRunDetail(
            run.Lessonid, run.Version, run.Status, run.Createdat, run.Requesthash, run.Error, Parse(run.Response));
    }

    public async Task<Dictionary<string, object?>> GetForTutorAsync(
        Guid lessonId, string tutorUserId, CancellationToken ct = default)
    {
        // Cùng kiểm tra quyền sở hữu như AppRecordingService.LoadOwnedAsync.
        var lesson = await db.RecorderLessons.AsNoTracking()
            .Where(l => l.Lessonid == lessonId)
            .Select(l => new { l.Tutorid })
            .FirstOrDefaultAsync(ct)
            ?? throw new RecorderNotFoundException("Không tìm thấy bản ghi.");
        if (lesson.Tutorid != tutorUserId)
            throw new UnauthorizedAccessException("Bản ghi này không phải của bạn.");

        var result = new Dictionary<string, object?> { ["lesson_id"] = lessonId };
        var on = EnabledOutputs();
        if (on.Count == 0) return result;

        var run = await db.RecorderTopiRuns.AsNoTracking()
            .Where(r => r.Lessonid == lessonId && r.Status == TopiRunStatus.Ok && r.Response != null)
            .OrderByDescending(r => r.Createdat)
            .FirstOrDefaultAsync(ct)
            ?? throw new RecorderNotFoundException("Buổi này chưa có kết quả Topi.");

        result["version"] = run.Version;
        result["created_at"] = run.Createdat;
        var response = Parse(run.Response);
        foreach (var key in on)
        {
            result[key] = response is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null
                ? value
                : null;
        }
        return result;
    }

    private List<string> EnabledOutputs()
    {
        var f = options.Value.Flags ?? new TopiFlags();
        var on = new List<string>();
        if (f.Report) on.Add(TopiOutput.Report);
        if (f.Plan) on.Add(TopiOutput.Plan);
        if (f.Tips) on.Add(TopiOutput.Tips);
        if (f.Skills) on.Add(TopiOutput.Skills);
        return on;
    }

    private static JsonElement? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }

    internal static TopiRunCounts? Count(string? json)
    {
        if (Parse(json) is not { ValueKind: JsonValueKind.Object } root) return null;

        static int Len(JsonElement parent, params string[] path)
        {
            var cur = parent;
            foreach (var p in path)
            {
                if (cur.ValueKind != JsonValueKind.Object || !cur.TryGetProperty(p, out cur)) return 0;
            }
            return cur.ValueKind switch
            {
                JsonValueKind.Array => cur.GetArrayLength(),
                JsonValueKind.Object => cur.EnumerateObject().Count(),
                _ => 0,
            };
        }

        return new TopiRunCounts(
            Len(root, "evidence", "exercises"),
            Len(root, "evidence", "pupil_events"),
            Len(root, "evidence", "tutor_events"),
            Len(root, "evidence", "check", "dropped"),
            Len(root, "skills", "proposed_changes"),
            Len(root, "skills", "first_seen"),
            Len(root, "errors"));
    }
}
