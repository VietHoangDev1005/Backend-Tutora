using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MV.ApplicationLayer.Helpers;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.RequestModel;
using MV.DomainLayer.Helpers;

namespace MV.ApplicationLayer.Services;

/// <summary>
/// Cảnh báo lỗi AI (singleton, trạng thái gom trong bộ nhớ). Kênh: log Critical (EventId 9100, luôn có),
/// thông báo CMS cho mọi Admin, và email Resend tới AiFailureAlerts:EmailRecipients nếu có đặt.
///
/// Gom: mỗi khoá (nguồn, nhà cung cấp, loại lỗi) tối đa một cảnh báo mỗi ThrottleMinutes; lỗi xảy ra
/// trong lúc chờ được đếm và nằm trong cảnh báo kế tiếp ("N buổi từ HH:mm"). Lỗi cần người xử lý
/// (billing/quota/auth) cảnh báo ngay lần đầu; lỗi tạm thời phải lặp lại MinTransientFailures lần.
/// </summary>
public class AiFailureAlerter(
    IServiceScopeFactory scopeFactory,
    IOptions<AiFailureAlertSettings> options,
    ILogger<AiFailureAlerter> logger,
    TimeProvider time) : IAiFailureAlerter
{
    public static readonly EventId AlertEventId = new(9100, "AiProviderFailureAlert");

    private sealed class Bucket
    {
        public int Count;
        public DateTime? FirstAt;
        public DateTime? LastAlertAt;
    }

    private readonly Dictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public async Task ReportAsync(string source, AiFailure failure, Guid? lessonId = null, CancellationToken ct = default)
    {
        try
        {
            var settings = options.Value;
            if (!settings.Enabled) return;

            var now = time.GetUtcNow().UtcDateTime;
            var throttle = TimeSpan.FromMinutes(Math.Max(1, settings.ThrottleMinutes));
            var needsHuman = AiFailureKind.NeedsHuman(failure.Kind);
            var key = $"{source}|{failure.Provider}|{failure.Kind}";

            int count;
            DateTime since;
            lock (_gate)
            {
                if (!_buckets.TryGetValue(key, out var b)) _buckets[key] = b = new Bucket();

                // Lỗi tạm thời lẻ tẻ cách xa nhau không cộng dồn thành cảnh báo.
                if (!needsHuman && b.FirstAt is { } first && now - first > throttle && b.Count < settings.MinTransientFailures)
                {
                    b.Count = 0;
                    b.FirstAt = null;
                }

                b.Count++;
                b.FirstAt ??= now;

                var throttled = b.LastAlertAt is { } last && now - last < throttle;
                var enough = needsHuman || b.Count >= Math.Max(1, settings.MinTransientFailures);
                if (throttled || !enough) return;

                count = b.Count;
                since = b.FirstAt.Value;
                b.Count = 0;
                b.FirstAt = null;
                b.LastAlertAt = now;
            }

            await SendAsync(settings, source, failure, count, since, lessonId, ct);
        }
        catch (Exception ex)
        {
            // Cảnh báo hỏng không được làm hỏng job.
            logger.LogError(ex, "Không gửi được cảnh báo lỗi AI ({Source}).", source);
        }
    }

    private async Task SendAsync(
        AiFailureAlertSettings settings, string source, AiFailure failure, int count, DateTime sinceUtc,
        Guid? lessonId, CancellationToken ct)
    {
        var sinceVn = TimeZoneHelper.ToVietnamTime(sinceUtc);
        var providerName = failure.Provider switch
        {
            "gemini" => "Gemini",
            "topi" => "Topi (OpenAI)",
            _ => failure.Provider,
        };
        var title = $"AI lỗi: {providerName} {failure.Kind} ({AiFailureSource.Label(source)})";
        var statusText = failure.Status is int s ? $"HTTP {s}" : "không có mã HTTP";
        var body = $"{providerName} {failure.Kind} lỗi trên {count} buổi ({AiFailureSource.Label(source)}) từ {sinceVn:HH:mm dd/MM} (giờ VN). "
                   + $"Lần gần nhất: {statusText} — {failure.Message}";

        logger.LogCritical(AlertEventId,
            "AI provider failure: {Provider} {Kind} on {Count} lesson(s) for {Source} since {SinceUtc:o}. Status {Status}. Last lesson {LessonId}. {Message}",
            failure.Provider, failure.Kind, count, source, sinceUtc, failure.Status, lessonId, failure.Message);

        using var scope = scopeFactory.CreateScope();
        var sp = scope.ServiceProvider;

        if (settings.NotifyAdminsInApp)
        {
            try
            {
                var db = sp.GetRequiredService<IAppDbContext>();
                var adminIds = await db.Users.AsNoTracking()
                    .Where(u => u.Primaryrole == UserRole.Admin)
                    .Select(u => u.Userid)
                    .ToListAsync(ct);
                if (adminIds.Count > 0)
                {
                    await sp.GetRequiredService<INotificationService>().CreateNotificationsAsync(
                        adminIds.Select(id => new NotificationRequest
                        {
                            Userid = id,
                            Title = title,
                            Message = body,
                            Type = NotificationType.AiProviderFailure,
                        }));
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Không gửi được thông báo CMS cho cảnh báo lỗi AI.");
            }
        }

        var recipients = (settings.EmailRecipients ?? "")
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (recipients.Count == 0) return;

        var email = sp.GetRequiredService<IEmailService>();
        var html = $"<p>{WebUtility.HtmlEncode(body)}</p>"
                   + (lessonId is Guid id2 ? $"<p>Buổi gần nhất: {id2}</p>" : "")
                   + "<p>Chi tiết từng buổi: cột recorder.lessons.ai_error_detail / transcript_error, recorder.topi_run.error.</p>";
        foreach (var to in recipients)
        {
            try { await email.SendEmailAsync(to, $"[Tutora] {title}", html, ct); }
            catch (Exception ex) { logger.LogError(ex, "Không gửi được email cảnh báo lỗi AI."); }
        }
    }
}
