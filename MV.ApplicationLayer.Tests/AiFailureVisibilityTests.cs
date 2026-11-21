using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MV.ApplicationLayer.Helpers;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.RequestModel;
using MV.DomainLayer.DTO.ResponseModel;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Exceptions;
using MV.DomainLayer.Helpers;
using MV.InfrastructureLayer.DBContext;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>
/// Lỗi AI phải nhìn thấy được: phân loại đúng (billing/quota/auth/timeout), job lưu nguyên nhân thật,
/// và cảnh báo được gom (một cảnh báo cho nhiều lỗi lặp lại).
/// </summary>
public class AiFailureVisibilityTests
{
    private const string GeminiBillingBody = """
        {"error":{"code":403,"message":"Your billing account has an outstanding balance. Please pay it to continue using the API.","status":"PERMISSION_DENIED"}}
        """;

    // ── Phân loại ──────────────────────────────────────────────────────────────

    [Fact]
    public void Classify_Gemini403OutstandingBalance_IsBilling()
    {
        var ex = new GeminiApiException(403, "Gemini không thể xử lý yêu cầu này.",
            AiFailureClassifier.ExtractProviderMessage(GeminiBillingBody));

        var f = AiFailureClassifier.Classify("gemini", ex);

        Assert.Equal((AiFailureKind.Billing, 403), (f.Kind, f.Status));
        Assert.StartsWith("gemini 403 billing: PERMISSION_DENIED: Your billing account has an outstanding balance", f.ToStoredText());
    }

    [Theory]
    [InlineData(429, "Resource has been exhausted (e.g. check quota).")]
    [InlineData(429, "You exceeded your current quota, please check your plan and billing details.")]
    [InlineData(400, "insufficient_quota")]
    [InlineData(null, "credit_balance_exhausted: Your credit balance is too low")]
    [InlineData(429, "")]
    public void Classify_QuotaAndCredit_IsQuota(int? status, string message)
    {
        // Câu quota của OpenAI nhắc "billing details" nhưng vẫn là quota.
        Assert.Equal(AiFailureKind.Quota, AiFailureClassifier.Classify("gemini", status, message).Kind);
    }

    [Fact]
    public void Classify_429TooManyRequests_IsRateLimit()
    {
        Assert.Equal(AiFailureKind.RateLimit, AiFailureClassifier.Classify("gemini", 429, "Too many requests, slow down").Kind);
    }

    [Theory]
    [InlineData(401, "Request had invalid authentication credentials.")]
    [InlineData(403, "Method doesn't allow unregistered callers.")]
    [InlineData(400, "API key not valid. Please pass a valid API key.")]
    public void Classify_BadKeyOrPermission_IsAuth(int status, string message)
    {
        Assert.Equal(AiFailureKind.Auth, AiFailureClassifier.Classify("gemini", status, message).Kind);
    }

    [Fact]
    public void Classify_HttpClientTimeout_IsTimeout()
    {
        var f = AiFailureClassifier.Classify("gemini", new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing."));
        Assert.Equal(AiFailureKind.Timeout, f.Kind);
        Assert.Null(f.Status);
        Assert.Equal(AiFailureKind.Timeout, AiFailureClassifier.Classify("gemini", 504, "Deadline exceeded").Kind);
    }

    [Fact]
    public void Classify_ParseError_IsBadResponse_AndInternalErrorIsNotBlamedOnProvider()
    {
        Assert.Equal(AiFailureKind.BadResponse,
            AiFailureClassifier.Classify("gemini", new GeminiResponseParseException("Gemini trả về rỗng.")).Kind);

        var internalFailure = AiFailureClassifier.Classify("gemini", new InvalidOperationException("Không tìm thấy đoạn ghi âm nào trên kho."));
        Assert.Equal(("internal", AiFailureKind.Other), (internalFailure.Provider, internalFailure.Kind));
    }

    [Fact]
    public void Sanitize_RemovesKeys_AndTrims()
    {
        var msg = "bad key AIzaSyA1234567890abcdefghijklmnopqrstu at https://x.test/v1?key=SECRET123 Bearer abc.def sk-proj-abcdefghijklmnop "
                  + new string('x', 600);

        var clean = AiFailureClassifier.Sanitize(msg);

        Assert.DoesNotContain("AIzaSy", clean);
        Assert.DoesNotContain("SECRET123", clean);
        Assert.DoesNotContain("abc.def", clean);
        Assert.DoesNotContain("sk-proj", clean);
        Assert.True(clean.Length <= AiFailureClassifier.MaxMessageLength);
    }

    [Fact]
    public void ClassifyTopiError_ParsesHttpStatusAndTimeout()
    {
        var quota = AiFailureClassifier.ClassifyTopiError(
            "HTTP 502: {\"detail\":\"OpenAI: {'error': {'code': 'insufficient_quota'}}\"}");
        Assert.Equal(("topi", AiFailureKind.Quota, 502), (quota.Provider, quota.Kind, quota.Status));

        var timeout = AiFailureClassifier.ClassifyTopiError("Timeout sau 180s.");
        Assert.Equal(AiFailureKind.Timeout, timeout.Kind);

        Assert.Equal(AiFailureKind.BadResponse, AiFailureClassifier.ClassifyTopiError("JSON không hợp lệ: x").Kind);
    }

    // ── Job báo cáo lưu lỗi đã phân loại ────────────────────────────────────────

    [Fact]
    public async Task ReportJob_GeminiBilling_StoresDetailForAdmin_KeepsFriendlyMessageForTutor_AndAlerts()
    {
        await using var db = CreateContext();
        var lesson = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(),
            Tutorid = "tutor-ai-billing",
            Status = SessionRecordingStatus.Processing,
            Aistatus = RecorderAiStatus.Pending,
            Geminifileuri = "https://gemini.test/files/abc",
            Geminifileexpiresat = TimeZoneHelper.UtcNow.AddHours(40),
            Createdat = TimeZoneHelper.UtcNow,
            Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderLessons.Add(lesson);
        await db.SaveChangesAsync();

        var gemini = ThrowingStub<IGeminiVideoAnalysisService>.Create(new GeminiApiException(
            403, "Gemini không thể xử lý yêu cầu này.", AiFailureClassifier.ExtractProviderMessage(GeminiBillingBody)));
        var alerter = new RecordingAlerter();
        var pushed = new List<NotificationRequest>();
        var service = new RecorderAiService(db,
            RecorderReportModelVersionTests.Stub<IAppRecordingStorage>.Create(),
            gemini,
            RecordingNotifications.Create(pushed),
            Options.Create(new GoogleGeminiSettings { Model = "m", GenerateTranscript = false }),
            NullLogger<RecorderAiService>.Instance,
            alerter);

        await service.RunLessonReportJobAsync(lesson.Lessonid);

        var saved = await db.RecorderLessons.AsNoTracking().SingleAsync(l => l.Lessonid == lesson.Lessonid);
        Assert.Equal(RecorderAiStatus.Failed, saved.Aistatus);
        Assert.Equal(RecorderAiErrorMessages.SystemOutage, saved.Aierror);
        Assert.StartsWith("gemini 403 billing: ", saved.Aierrordetail);

        var push = Assert.Single(pushed);
        Assert.Equal((NotificationType.LessonReportAiFailed, "Chưa tạo được báo cáo", RecorderAiErrorMessages.SystemOutage, "tutor-ai-billing"),
            (push.Type, push.Title, push.Message, push.Userid));
        Assert.Contains("outstanding balance", saved.Aierrordetail);

        var (source, failure, lessonId) = Assert.Single(alerter.Reports);
        Assert.Equal((AiFailureSource.LessonReport, AiFailureKind.Billing, lesson.Lessonid), (source, failure.Kind, lessonId));
    }

    [Fact]
    public async Task ReportJob_InternalError_KeepsGenericTutorMessage()
    {
        await using var db = CreateContext();
        // Không có file Gemini lẫn bản ghi trên kho → lỗi nội bộ "Buổi học chưa có bản ghi".
        var lesson = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(), Tutorid = "tutor-ai-internal",
            Status = SessionRecordingStatus.Processing, Aistatus = RecorderAiStatus.Pending,
            Createdat = TimeZoneHelper.UtcNow, Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderLessons.Add(lesson);
        await db.SaveChangesAsync();
        var pushed = new List<NotificationRequest>();

        await new RecorderAiService(db,
            RecorderReportModelVersionTests.Stub<IAppRecordingStorage>.Create(),
            RecorderReportModelVersionTests.Stub<IGeminiVideoAnalysisService>.Create(),
            RecordingNotifications.Create(pushed),
            Options.Create(new GoogleGeminiSettings { Model = "m", GenerateTranscript = false }),
            NullLogger<RecorderAiService>.Instance).RunLessonReportJobAsync(lesson.Lessonid);

        var saved = await db.RecorderLessons.AsNoTracking().SingleAsync(l => l.Lessonid == lesson.Lessonid);
        Assert.Equal(RecorderAiErrorMessages.Generic, saved.Aierror);
        Assert.StartsWith("internal other: ", saved.Aierrordetail);
        Assert.Equal(NotificationType.LessonReportAiFailed, Assert.Single(pushed).Type);
    }

    // ── Câu báo gia sư + DTO app ────────────────────────────────────────────────

    [Theory]
    [InlineData(AiFailureKind.Billing, RecorderAiErrorMessages.SystemOutage, false)]
    [InlineData(AiFailureKind.Quota, RecorderAiErrorMessages.SystemOutage, false)]
    [InlineData(AiFailureKind.Auth, RecorderAiErrorMessages.SystemOutage, false)]
    [InlineData(AiFailureKind.Timeout, RecorderAiErrorMessages.Overloaded, true)]
    [InlineData(AiFailureKind.RateLimit, RecorderAiErrorMessages.Overloaded, true)]
    [InlineData(AiFailureKind.Other, RecorderAiErrorMessages.Overloaded, true)]
    [InlineData(AiFailureKind.BadResponse, RecorderAiErrorMessages.Unreadable, true)]
    [InlineData(RecorderAiErrorMessages.InternalKind, RecorderAiErrorMessages.Generic, true)]
    public void TutorMessage_ByKind(string kind, string expected, bool canRetry)
    {
        Assert.Equal(expected, RecorderAiErrorMessages.ForKind(kind));
        Assert.Equal(canRetry, RecorderAiErrorMessages.CanRetry(kind));
    }

    [Fact]
    public void CanRetry_FalseWhenNoError() => Assert.False(RecorderAiErrorMessages.CanRetry(null));

    [Theory]
    [InlineData("gemini 403 billing: Your billing account has an outstanding balance", AiFailureKind.Billing)]
    [InlineData("gemini timeout: The request was canceled", AiFailureKind.Timeout)]
    [InlineData("gemini 502 other: bad gateway", AiFailureKind.Other)]
    [InlineData("internal other: InvalidOperationException: x", RecorderAiErrorMessages.InternalKind)]
    [InlineData("gemini 400 weird: x", AiFailureKind.Other)]
    [InlineData("garbage", AiFailureKind.Other)]
    [InlineData(null, null)]
    public void ParseStoredKind_ReadsPrefix(string? stored, string? expected)
    {
        Assert.Equal(expected, AiFailureClassifier.ParseStoredKind(stored));
    }

    [Theory]
    [InlineData(RecorderAiStatus.Failed, "gemini 403 billing: outstanding balance", AiFailureKind.Billing, false)]
    [InlineData(RecorderAiStatus.Failed, "gemini 429 quota: exhausted", AiFailureKind.Quota, false)]
    [InlineData(RecorderAiStatus.Failed, "gemini timeout: canceled", AiFailureKind.Timeout, true)]
    [InlineData(RecorderAiStatus.Failed, "internal other: IOException: disk", RecorderAiErrorMessages.InternalKind, true)]
    [InlineData(RecorderAiStatus.Failed, null, AiFailureKind.Other, true)]
    [InlineData(RecorderAiStatus.Completed, null, null, false)]
    public async Task AppStatus_ExposesAiErrorKindAndCanRetry(string aiStatus, string? detail, string? kind, bool canRetry)
    {
        await using var db = CreateContext();
        var lesson = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(), Tutorid = "tutor-app-status",
            Status = aiStatus == RecorderAiStatus.Failed ? SessionRecordingStatus.Failed : SessionRecordingStatus.AwaitingApproval,
            Aistatus = aiStatus,
            Aierror = aiStatus == RecorderAiStatus.Failed ? RecorderAiErrorMessages.ForKind(kind) : null,
            Aierrordetail = detail,
            Createdat = TimeZoneHelper.UtcNow, Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderLessons.Add(lesson);
        await db.SaveChangesAsync();

        var svc = new AppRecordingService(db, new FakeStorage(), null!, null!,
            Options.Create(new AppReviewSettings()), NullLogger<AppRecordingService>.Instance);
        var status = await svc.GetAsync(lesson.Lessonid, "tutor-app-status");

        Assert.Equal((kind, canRetry), (status.AiErrorKind, status.CanRetry));
        Assert.Equal(lesson.Aierror, status.ErrorMessage);
    }

    [Fact]
    public async Task FailurePush_NotMutedByReportReadyPushSetting()
    {
        await using var db = CreateContext();
        db.RecorderTutorSettings.Add(new RecorderTutorSettings { Tutorid = "tutor-mute", Reportreadypush = false });
        await db.SaveChangesAsync();

        Assert.True(await NotificationService.IsPushMutedByTutorSettingAsync(
            db, "tutor-mute", NotificationType.LessonReportAiFillReady));
        Assert.False(await NotificationService.IsPushMutedByTutorSettingAsync(
            db, "tutor-mute", NotificationType.LessonReportAiFailed));
    }

    // ── Gom cảnh báo ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Alerter_RepeatedBillingFailures_SendOneAlertPerHour_WithCount()
    {
        var (alerter, notifications, emails, clock) = CreateAlerter();
        var billing = new AiFailure("gemini", AiFailureKind.Billing, 403, "outstanding balance");

        for (var i = 0; i < 5; i++)
        {
            await alerter.ReportAsync(AiFailureSource.LessonReport, billing, Guid.NewGuid());
            clock.Advance(TimeSpan.FromMinutes(5));
        }

        var first = Assert.Single(notifications);
        Assert.Equal(("admin-1", NotificationType.AiProviderFailure), (first.Userid, first.Type));
        Assert.Contains("1 buổi", first.Message);
        Assert.Single(emails);
        Assert.Equal("ops@test.local", emails[0].To);

        // Sau một giờ: một cảnh báo nữa, gộp 4 lỗi đã bị chặn trong giờ trước + lỗi mới.
        clock.Advance(TimeSpan.FromMinutes(40));
        await alerter.ReportAsync(AiFailureSource.LessonReport, billing, Guid.NewGuid());

        Assert.Equal(2, notifications.Count);
        Assert.Contains("5 buổi", notifications[1].Message);
        Assert.Equal(2, emails.Count);
    }

    [Fact]
    public async Task Alerter_TransientFailures_AlertOnlyAfterThreshold_AndKindsAreSeparate()
    {
        var (alerter, notifications, _, clock) = CreateAlerter();
        var timeout = new AiFailure("gemini", AiFailureKind.Timeout, null, "HttpClient.Timeout");

        await alerter.ReportAsync(AiFailureSource.Transcript, timeout);
        await alerter.ReportAsync(AiFailureSource.Transcript, timeout);
        Assert.Empty(notifications);

        await alerter.ReportAsync(AiFailureSource.Transcript, timeout);
        Assert.Single(notifications);

        // Loại lỗi khác không bị chặn bởi cảnh báo timeout.
        await alerter.ReportAsync(AiFailureSource.Transcript, new AiFailure("gemini", AiFailureKind.Quota, 429, "quota"));
        Assert.Equal(2, notifications.Count);

        // Trong giờ chặn: lỗi timeout tiếp theo không cảnh báo thêm.
        clock.Advance(TimeSpan.FromMinutes(10));
        for (var i = 0; i < 3; i++) await alerter.ReportAsync(AiFailureSource.Transcript, timeout);
        Assert.Equal(2, notifications.Count);
    }

    [Fact]
    public async Task Alerter_MessageHasNoStudentData_OnlyProviderText()
    {
        var (alerter, notifications, emails, _) = CreateAlerter();
        var lessonId = Guid.NewGuid();

        await alerter.ReportAsync(AiFailureSource.LessonReport,
            new AiFailure("gemini", AiFailureKind.Auth, 401, "API key not valid"), lessonId);

        var n = Assert.Single(notifications);
        Assert.Contains("Gemini auth", n.Title);
        Assert.Contains("HTTP 401", n.Message);
        Assert.Contains(lessonId.ToString(), emails.Single().Body);
    }

    // ── helpers ────────────────────────────────────────────────────────────────

    private static (AiFailureAlerter Alerter, List<NotificationRequest> Notifications, List<(string To, string Body)> Emails, FakeClock Clock)
        CreateAlerter()
    {
        var dbName = Guid.NewGuid().ToString();
        var notifications = new List<NotificationRequest>();
        var emails = new List<(string To, string Body)>();

        var services = new ServiceCollection();
        services.AddScoped<IAppDbContext>(_ => new TestDbContext(
            new DbContextOptionsBuilder<AgoraDbContext>().UseInMemoryDatabase(dbName).Options));
        services.AddScoped<INotificationService>(_ => RecordingNotifications.Create(notifications));
        services.AddScoped<IEmailService>(_ => new RecordingEmail(emails));
        var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            var db = (AgoraDbContext)scope.ServiceProvider.GetRequiredService<IAppDbContext>();
            db.Users.AddRange(NewUser("admin-1", UserRole.Admin), NewUser("tutor-1", UserRole.Tutor));
            db.SaveChanges();
        }

        var clock = new FakeClock(new DateTimeOffset(2026, 11, 22, 3, 0, 0, TimeSpan.Zero));
        var alerter = new AiFailureAlerter(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new AiFailureAlertSettings { EmailRecipients = "ops@test.local", ThrottleMinutes = 60, MinTransientFailures = 3 }),
            NullLogger<AiFailureAlerter>.Instance,
            clock);
        return (alerter, notifications, emails, clock);
    }

    private static User NewUser(string id, string role) => new()
    {
        Userid = id,
        Username = id,
        Password = "test-hash",
        Email = $"{id}@test.local",
        Fullname = id,
        Primaryrole = role,
        Status = 1,
        Createdat = DateTime.UtcNow
    };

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

    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class RecordingEmail(List<(string To, string Body)> sent) : IEmailService
    {
        public Task SendEmailAsync(string to, string subject, string body, CancellationToken cancellationToken = default)
        {
            sent.Add((to, body));
            return Task.CompletedTask;
        }
    }

    /// <summary>Ghi lại CreateNotificationsAsync; các method khác trả mặc định.</summary>
    public class RecordingNotifications : DispatchProxy
    {
        private List<NotificationRequest> _sink = null!;

        public static INotificationService Create(List<NotificationRequest> sink)
        {
            var proxy = DispatchProxy.Create<INotificationService, RecordingNotifications>();
            ((RecordingNotifications)(object)proxy)._sink = sink;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(INotificationService.CreateNotificationsAsync))
                _sink.AddRange((IEnumerable<NotificationRequest>)args![0]!);
            else if (targetMethod.Name == nameof(INotificationService.CreateNotificationAsync))
                _sink.Add((NotificationRequest)args![0]!);

            var rt = targetMethod.ReturnType;
            if (rt == typeof(Task)) return Task.CompletedTask;
            if (rt.IsGenericType && rt.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = rt.GetGenericArguments()[0];
                var value = inner.IsValueType ? Activator.CreateInstance(inner) : null;
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, [value]);
            }
            return rt.IsValueType && rt != typeof(void) ? Activator.CreateInstance(rt) : null;
        }
    }

    /// <summary>Mọi method trả Task đều ném lỗi đã đặt (giả lập Gemini lỗi).</summary>
    public class ThrowingStub<T> : DispatchProxy where T : class
    {
        private Exception _ex = null!;

        public static T Create(Exception ex)
        {
            var proxy = DispatchProxy.Create<T, ThrowingStub<T>>();
            ((ThrowingStub<T>)(object)proxy)._ex = ex;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var rt = targetMethod!.ReturnType;
            if (rt == typeof(Task)) return Task.FromException(_ex);
            if (rt.IsGenericType && rt.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = rt.GetGenericArguments()[0];
                return typeof(Task).GetMethod(nameof(Task.FromException), 1, [typeof(Exception)])!
                    .MakeGenericMethod(inner).Invoke(null, [_ex]);
            }
            throw _ex;
        }
    }
}

/// <summary>Alerter giả: chỉ ghi lại các lần báo.</summary>
public sealed class RecordingAlerter : IAiFailureAlerter
{
    public List<(string Source, AiFailure Failure, Guid? LessonId)> Reports { get; } = [];

    public Task ReportAsync(string source, AiFailure failure, Guid? lessonId = null, CancellationToken ct = default)
    {
        Reports.Add((source, failure, lessonId));
        return Task.CompletedTask;
    }
}
