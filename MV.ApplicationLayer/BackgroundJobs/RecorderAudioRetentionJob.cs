using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Helpers;

namespace MV.ApplicationLayer.BackgroundJobs;

/// <summary>
/// Xoá file âm thanh của buổi ghi âm từ app (các đoạn part-*.m4a + merged.m4a). Báo cáo và
/// transcript vẫn giữ. Một buổi chỉ bị xoá file khi đã kết thúc quá
/// <see cref="RecorderRetention.AudioDays"/> ngày — kể cả buổi đã có báo cáo AI và transcript.
/// Giữ audio đủ 90 ngày để đối chiếu chất lượng transcript với audio và chép lời lại khi cần
/// (quyết định 2026-11-23, transcript de-identified and kept; họp 2026-11-26).
///
/// Supabase Storage không có lifecycle rule như S3 nên phải tự dọn. Chạy mỗi giờ,
/// mỗi lượt tối đa 200 buổi để không giữ kết nối DB quá lâu.
/// </summary>
public class RecorderAudioRetentionJob(IServiceProvider sp, ILogger<RecorderAudioRetentionJob> logger)
    : BackgroundService
{
    private readonly TimeSpan _interval = TimeSpan.FromHours(1);
    private const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Đợi app khởi động xong (migration, Hangfire) rồi mới quét.
        try { await Task.Delay(TimeSpan.FromMinutes(1), ct); }
        catch (OperationCanceledException) { return; }

        while (!ct.IsCancellationRequested)
        {
            try { await SweepAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Lỗi khi dọn file ghi âm hết hạn.");
            }

            try { await Task.Delay(_interval, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IAppRecordingStorage>();
        if (!storage.Enabled) return;

        var cutoff = TimeZoneHelper.UtcNow.AddDays(-RecorderRetention.AudioDays);
        var expired = await db.RecorderLessons
            .Where(DueForDeletion(cutoff))
            .OrderBy(l => l.Endedat)
            .Take(BatchSize)
            .ToListAsync(ct);

        foreach (var lesson in expired)
        {
            try
            {
                var n = await storage.DeletePrefixAsync(lesson.Storagekey!, ct);
                lesson.Audiodeletedat = TimeZoneHelper.UtcNow;
                lesson.Audiokey = null;
                // File Gemini cũng hết hạn sau ~48h — xoá tham chiếu cho sạch.
                lesson.Geminifilename = null;
                lesson.Geminifileuri = null;
                lesson.Geminifileexpiresat = null;
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Đã xoá {Count} file âm thanh của buổi {LessonId}.", n, lesson.Lessonid);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Chưa xoá được file âm thanh của buổi {LessonId}, lượt sau thử lại.", lesson.Lessonid);
            }
        }
    }

    /// <summary>Buổi còn file âm thanh và đã kết thúc trước <paramref name="cutoff"/>.
    /// Trạng thái AI / chép lời không ảnh hưởng: audio luôn được giữ đủ hạn.</summary>
    public static Expression<Func<RecorderLesson, bool>> DueForDeletion(DateTime cutoff) =>
        l => l.Audiodeletedat == null
            && l.Storagekey != null
            && l.Endedat != null
            && l.Endedat < cutoff;
}
