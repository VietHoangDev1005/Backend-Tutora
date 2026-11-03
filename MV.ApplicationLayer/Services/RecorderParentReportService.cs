using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MV.ApplicationLayer.BackgroundJobs;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.ResponseModel;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Exceptions;
using MV.DomainLayer.Helpers;

namespace MV.ApplicationLayer.Services;

/// <summary>
/// Xem <see cref="IRecorderParentReportService"/>.
///
/// Token ký bằng HMAC, không lưu DB: base64url(lessonId + hạn dùng + chữ ký). Không thu hồi được từng
/// link, nên mỗi lần đọc đều kiểm tra lại buổi và đồng ý của phụ huynh: xoá buổi, xoá học sinh hoặc rút
/// đồng ý thì link cũ thôi hiệu lực ngay.
/// </summary>
public class RecorderParentReportService(
    IAppDbContext db,
    IOptions<ZaloMiniAppSettings> miniAppOptions,
    IOptions<ZaloOAConfig> oaOptions) : IRecorderParentReportService
{
    private const int LessonIdBytes = 16;
    private const int ExpiryBytes = sizeof(long);
    private const int SignatureBytes = 32;
    private const string InvalidLinkMessage = "Link báo cáo không đúng.";

    private readonly ZaloMiniAppSettings _miniApp = miniAppOptions.Value;
    private readonly ZaloOAConfig _oa = oaOptions.Value;

    public async Task<RecorderParentReportLinkResponse> CreateLinkAsync(
        Guid lessonId, string tutorId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_miniApp.MiniAppId) || string.IsNullOrWhiteSpace(_miniApp.ReportLinkSecret))
            throw new RecorderNotReadyException("Chưa cấu hình link báo cáo trên Zalo Mini App.");

        var lesson = await db.RecorderLessons.FirstOrDefaultAsync(l => l.Lessonid == lessonId && l.Tutorid == tutorId, ct)
            ?? throw new RecorderNotFoundException("Không tìm thấy buổi học.");
        if (!IsApprovedOffPlatform(lesson))
            throw new RecorderNotReadyException("Buổi này chưa có báo cáo đã duyệt để gửi phụ huynh.");

        var expiresAt = TimeZoneHelper.UtcNow.AddDays(RecorderParentReportRules.LinkValidDays);
        var token = CreateToken(lessonId, expiresAt, _miniApp.ReportLinkSecret!);
        return new RecorderParentReportLinkResponse
        {
            Url = _miniApp.BuildUrl("", $"report={token}"),
            ExpiresAt = expiresAt
        };
    }

    public async Task<RecorderParentReportResponse> GetReportAsync(string token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_miniApp.ReportLinkSecret))
            throw new RecorderNotReadyException("Chưa cấu hình link báo cáo trên Zalo Mini App.");

        var (lessonId, expiresAt) = ReadToken(token, _miniApp.ReportLinkSecret!)
            ?? throw new RecorderReportLinkInvalidException(InvalidLinkMessage);
        if (expiresAt <= TimeZoneHelper.UtcNow)
            throw new RecorderReportLinkInvalidException("Link báo cáo đã hết hạn.");

        var lesson = await db.RecorderLessons
            .AsNoTracking()
            .Include(l => l.Student)
            .FirstOrDefaultAsync(l => l.Lessonid == lessonId, ct);
        if (lesson?.Student == null || !IsApprovedOffPlatform(lesson))
            throw new RecorderReportLinkInvalidException("Báo cáo này không còn.");
        if (lesson.Student.Consentstatus != RecorderConsentStatus.TutorConfirmed
            && lesson.Student.Consentstatus != RecorderConsentStatus.ParentConfirmed)
            throw new RecorderReportLinkInvalidException("Báo cáo này không còn được chia sẻ.");

        var tutorName = await db.Users
            .Where(u => u.Userid == lesson.Tutorid)
            .Select(u => u.Fullname)
            .FirstOrDefaultAsync(ct);

        return new RecorderParentReportResponse
        {
            StudentName = lesson.Student.Fullname,
            TutorName = tutorName ?? string.Empty,
            Subject = lesson.Subject ?? lesson.Student.Subject,
            Grade = lesson.Student.Grade,
            // Lưu theo UTC; ghi rõ để JSON có hậu tố Z, Mini App đổi đúng sang giờ Việt Nam.
            LessonDate = DateTime.SpecifyKind(
                lesson.Scheduledstart ?? lesson.Startedat ?? lesson.Approvedat ?? lesson.Createdat, DateTimeKind.Utc),
            DurationMinutes = (int)Math.Round(lesson.Durationsec / 60d),
            LessonContent = RecorderReportDeliveryJob.StripMarkdown(lesson.Reportcontent) ?? string.Empty,
            TutorNotes = RecorderReportDeliveryJob.StripMarkdown(lesson.Reportnotes),
            Homework = RecorderReportDeliveryJob.StripMarkdown(lesson.Reporthomework),
            Exercises = CountExercises(lesson.Airesult),
            OaId = _oa.OAId ?? string.Empty
        };
    }

    /// <summary>Buổi có booking đi theo luồng báo cáo của nền tảng, không qua link này.</summary>
    private static bool IsApprovedOffPlatform(RecorderLesson lesson) =>
        lesson.Studentid != null && lesson.Approvedat != null && lesson.Status == SessionRecordingStatus.Sent;

    private static RecorderParentReportExercises? CountExercises(string? aiResult)
    {
        var exercises = AppRecordingService.ParseDraft(aiResult)?.SessionMinutes?.Exercises;
        if (exercises == null) return null;

        // Bài gia sư làm mẫu không phải kết quả của học sinh.
        var attempted = exercises.Where(e => e.Result != "Gia sư làm mẫu").ToList();
        if (attempted.Count == 0) return null;

        return new RecorderParentReportExercises
        {
            Total = attempted.Count,
            SelfCorrect = attempted.Count(e => e.Result == "Tự làm đúng"),
            CorrectWithHint = attempted.Count(e => e.Result == "Đúng sau khi được gợi ý"),
            TutorDemos = exercises.Count - attempted.Count
        };
    }

    public static string CreateToken(Guid lessonId, DateTime expiresAtUtc, string secret)
    {
        var payload = new byte[LessonIdBytes + ExpiryBytes];
        lessonId.TryWriteBytes(payload);
        BitConverter.TryWriteBytes(payload.AsSpan(LessonIdBytes), new DateTimeOffset(expiresAtUtc, TimeSpan.Zero).ToUnixTimeSeconds());
        return Base64UrlEncode([.. payload, .. Sign(payload, secret)]);
    }

    public static (Guid LessonId, DateTime ExpiresAtUtc)? ReadToken(string token, string secret)
    {
        var bytes = Base64UrlDecode(token);
        if (bytes == null || bytes.Length != LessonIdBytes + ExpiryBytes + SignatureBytes) return null;

        var payload = bytes[..(LessonIdBytes + ExpiryBytes)];
        if (!CryptographicOperations.FixedTimeEquals(Sign(payload, secret), bytes[(LessonIdBytes + ExpiryBytes)..]))
            return null;

        var seconds = BitConverter.ToInt64(payload, LessonIdBytes);
        return (new Guid(payload.AsSpan(0, LessonIdBytes)), DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime);
    }

    private static byte[] Sign(byte[] payload, string secret) =>
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[]? Base64UrlDecode(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
