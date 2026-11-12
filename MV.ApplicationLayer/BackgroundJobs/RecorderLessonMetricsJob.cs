using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Helpers;

namespace MV.ApplicationLayer.BackgroundJobs;

/// <summary>
/// Tính chỉ số score B (<see cref="RecorderLessonMetricsCalculator"/>) cho mọi buổi đã có transcript
/// mà chưa có chỉ số, hoặc chỉ số thuộc phiên bản cũ. Chạy mỗi 30 phút; lượt đầu cũng tính bù
/// các transcript cũ. Mỗi lượt tối đa 100 buổi.
/// </summary>
public class RecorderLessonMetricsJob(IServiceProvider sp, ILogger<RecorderLessonMetricsJob> logger)
    : BackgroundService
{
    private readonly TimeSpan _interval = TimeSpan.FromMinutes(30);
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(2), ct); }
        catch (OperationCanceledException) { return; }

        while (!ct.IsCancellationRequested)
        {
            try { await SweepAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Lỗi khi tính chỉ số buổi học từ transcript.");
            }

            try { await Task.Delay(_interval, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async Task<int> SweepAsync(CancellationToken ct)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IAppRecordingStorage>();
        if (!storage.Enabled) return 0;

        var version = RecorderLessonMetricsCalculator.Version;
        var pending = await db.RecorderLessons
            .Where(l => l.Transcriptstatus == RecorderTranscriptStatus.Completed
                && l.Transcriptkey != null
                && !db.RecorderLessonMetrics.Any(m => m.Lessonid == l.Lessonid && m.Metricsversion == version))
            .OrderBy(l => l.Endedat)
            .Select(l => new { l.Lessonid, l.Transcriptkey })
            .Take(BatchSize)
            .ToListAsync(ct);

        var done = 0;
        foreach (var lesson in pending)
        {
            try
            {
                var json = await storage.GetTranscriptAsync(lesson.Transcriptkey!, ct);
                if (string.IsNullOrWhiteSpace(json)) continue;

                var segments = RecorderLessonMetricsCalculator.ParseTranscriptJson(json);
                var metrics = RecorderLessonMetricsCalculator.Compute(lesson.Lessonid, segments, TimeZoneHelper.UtcNow);

                // Phiên bản cũ: xoá rồi thêm lại (bảng chỉ có cột chỉ số, không có dữ liệu khác cần giữ).
                var existing = await db.RecorderLessonMetrics.FindAsync([lesson.Lessonid], ct);
                if (existing is not null)
                {
                    db.RecorderLessonMetrics.Remove(existing);
                    await db.SaveChangesAsync(ct);
                }
                db.RecorderLessonMetrics.Add(metrics);

                await db.SaveChangesAsync(ct);
                done++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Không tính được chỉ số cho buổi {LessonId}.", lesson.Lessonid);
            }
        }

        if (done > 0) logger.LogInformation("Đã tính chỉ số {Version} cho {Count} buổi.", version, done);
        return done;
    }
}
