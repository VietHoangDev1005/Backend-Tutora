using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.RequestModel;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Helpers;

namespace MV.ApplicationLayer.BackgroundJobs;

/// <summary>
/// Nhắc gia sư trước giờ một buổi học ngoài nền tảng (app ghi âm) để nhớ bấm ghi âm. Mỗi 60 giây: buổi
/// 'scheduled', chưa nhắc, bắt đầu trong khoảng nhắc của gia sư (recorder.tutor_settings, mặc định 30 phút,
/// null = tắt) → thông báo RecorderLessonReminder (referenceId = lessonId) và ghi reminded_at.
/// Buổi có booking đã có ClassSessionReminderJob nên không nhắc ở đây.
/// </summary>
public class RecorderLessonReminderJob(IServiceProvider sp, ILogger<RecorderLessonReminderJob> logger)
    : BackgroundService
{
    private readonly TimeSpan _interval = TimeSpan.FromSeconds(60);

    public const string Title = "Sắp đến buổi học";

    public sealed record DueReminder(Guid LessonId, string TutorId, string StudentName, DateTime ScheduledStart);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(45), ct); }
        catch (OperationCanceledException) { return; }

        while (!ct.IsCancellationRequested)
        {
            try { await SweepAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Lỗi khi nhắc giờ buổi học ghi âm.");
            }

            try { await Task.Delay(_interval, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async Task<int> SweepAsync(CancellationToken ct)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var notifications = scope.ServiceProvider.GetRequiredService<INotificationService>();

        var due = await FindDueAsync(db, TimeZoneHelper.UtcNow, ct);
        foreach (var r in due)
        {
            // Ghi reminded_at trước: thà sót một lần nhắc còn hơn nhắc lặp mỗi phút khi gửi lỗi.
            var lesson = await db.RecorderLessons.FirstOrDefaultAsync(l => l.Lessonid == r.LessonId, ct);
            if (lesson == null || lesson.Remindedat != null) continue;
            lesson.Remindedat = TimeZoneHelper.UtcNow;
            await db.SaveChangesAsync(ct);

            try
            {
                await notifications.CreateNotificationAsync(new NotificationRequest
                {
                    Userid = r.TutorId,
                    Title = Title,
                    Message = Body(r.StudentName, r.ScheduledStart),
                    Type = NotificationType.RecorderLessonReminder,
                    Referenceid = r.LessonId.ToString()
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Không gửi được nhắc giờ cho buổi {LessonId}.", r.LessonId);
            }
        }
        return due.Count;
    }

    public static string Body(string studentName, DateTime scheduledStartUtc) =>
        $"{studentName} · {TimeZoneHelper.ToVietnamTime(scheduledStartUtc):HH\\:mm}. Nhớ bấm ghi âm nhé.";

    /// <summary>
    /// Buổi cần nhắc lúc <paramref name="nowUtc"/>: 'scheduled', của học sinh ngoài nền tảng còn trong danh bạ,
    /// chưa nhắc, bắt đầu sau bây giờ và không muộn hơn bây giờ + số phút nhắc của gia sư.
    /// </summary>
    public static async Task<List<DueReminder>> FindDueAsync(IAppDbContext db, DateTime nowUtc, CancellationToken ct)
    {
        var horizon = nowUtc.AddMinutes(RecorderTutorSettingsDefaults.MaxReminderMinutes);
        var candidates = await db.RecorderLessons.AsNoTracking()
            .Where(l => l.Status == SessionRecordingStatus.Scheduled
                && l.Remindedat == null
                && l.Studentid != null
                && l.Student != null && l.Student.Archivedat == null
                && l.Scheduledstart > nowUtc && l.Scheduledstart <= horizon)
            .Select(l => new { l.Lessonid, l.Tutorid, l.Scheduledstart, Name = l.Student!.Fullname })
            .ToListAsync(ct);
        if (candidates.Count == 0) return new();

        var tutorIds = candidates.Select(c => c.Tutorid).Distinct().ToList();
        var settings = await db.RecorderTutorSettings.AsNoTracking()
            .Where(s => tutorIds.Contains(s.Tutorid))
            .ToDictionaryAsync(s => s.Tutorid, ct);

        return candidates
            .Where(c => IsDue(c.Scheduledstart!.Value, nowUtc, ReminderMinutes(settings.GetValueOrDefault(c.Tutorid))))
            .OrderBy(c => c.Scheduledstart)
            .Select(c => new DueReminder(c.Lessonid, c.Tutorid, c.Name, c.Scheduledstart!.Value))
            .ToList();
    }

    /// <summary>Không có dòng cài đặt = mặc định 30 phút; dòng có giá trị null = tắt nhắc.</summary>
    public static int? ReminderMinutes(RecorderTutorSettings? s) =>
        s == null ? RecorderTutorSettingsDefaults.LessonReminderMinutes : s.Lessonreminderminutes;

    public static bool IsDue(DateTime startUtc, DateTime nowUtc, int? reminderMinutes) =>
        reminderMinutes is int m && startUtc > nowUtc && startUtc <= nowUtc.AddMinutes(m);
}
