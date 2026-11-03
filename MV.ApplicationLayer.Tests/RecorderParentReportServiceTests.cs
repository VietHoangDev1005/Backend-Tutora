using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.ResponseModel;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Exceptions;
using MV.DomainLayer.Helpers;
using MV.InfrastructureLayer.DBContext;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>Phụ huynh xem báo cáo qua link: ai đọc được gì, và khi nào link thôi hiệu lực.</summary>
public class RecorderParentReportServiceTests
{
    private const string Tutor = "tutor-1";
    private const string Secret = "test-secret";

    [Fact]
    public async Task CreateLink_ThenRead_ReturnsApprovedReport()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        await db.SaveChangesAsync();
        var service = Service(db);

        var link = await service.CreateLinkAsync(lesson.Lessonid, Tutor);
        var token = link.Url.Split("report=")[1];
        var report = await service.GetReportAsync(token);

        Assert.StartsWith("https://zalo.me/s/app-1/", link.Url);
        Assert.Equal("An", report.StudentName);
        Assert.Equal("Con học bất phương trình.", report.LessonContent);
        Assert.Equal(45, report.DurationMinutes);
        Assert.Equal("oa-1", report.OaId);
    }

    [Fact]
    public async Task GetReport_CountsExercises_WithoutTutorDemos()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        lesson.Airesult = Draft("Tự làm đúng", "Tự làm đúng", "Đúng sau khi được gợi ý", "Làm sai", "Gia sư làm mẫu");
        await db.SaveChangesAsync();

        var report = await Service(db).GetReportAsync(TokenFor(lesson));

        Assert.NotNull(report.Exercises);
        Assert.Equal(4, report.Exercises!.Total);
        Assert.Equal(2, report.Exercises.SelfCorrect);
        Assert.Equal(1, report.Exercises.CorrectWithHint);
        Assert.Equal(1, report.Exercises.TutorDemos);
    }

    [Fact]
    public async Task GetReport_OnlyTutorDemos_HasNoExerciseCount()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        lesson.Airesult = Draft("Gia sư làm mẫu");
        await db.SaveChangesAsync();

        Assert.Null((await Service(db).GetReportAsync(TokenFor(lesson))).Exercises);
    }

    [Fact]
    public async Task GetReport_TamperedToken_IsRejected()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        await db.SaveChangesAsync();
        var otherSecret = RecorderParentReportService.CreateToken(lesson.Lessonid, TimeZoneHelper.UtcNow.AddDays(1), "other");

        await Assert.ThrowsAsync<RecorderReportLinkInvalidException>(() => Service(db).GetReportAsync(otherSecret));
        await Assert.ThrowsAsync<RecorderReportLinkInvalidException>(() => Service(db).GetReportAsync("not a token"));
    }

    [Fact]
    public async Task GetReport_ExpiredToken_IsRejected()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        await db.SaveChangesAsync();
        var expired = RecorderParentReportService.CreateToken(lesson.Lessonid, TimeZoneHelper.UtcNow.AddMinutes(-1), Secret);

        var ex = await Assert.ThrowsAsync<RecorderReportLinkInvalidException>(() => Service(db).GetReportAsync(expired));
        Assert.Contains("hết hạn", ex.Message);
    }

    [Fact]
    public async Task GetReport_ConsentWithdrawn_LinkStopsWorking()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        await db.SaveChangesAsync();
        var token = TokenFor(lesson);
        var student = await db.RecorderStudents.SingleAsync();
        student.Consentstatus = RecorderConsentStatus.Unknown;
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<RecorderReportLinkInvalidException>(() => Service(db).GetReportAsync(token));
    }

    [Fact]
    public async Task GetReport_LessonDeleted_LinkStopsWorking()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        await db.SaveChangesAsync();
        var token = TokenFor(lesson);
        db.RecorderLessons.Remove(lesson);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<RecorderReportLinkInvalidException>(() => Service(db).GetReportAsync(token));
    }

    [Fact]
    public async Task CreateLink_NotApprovedYet_IsRejected()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        lesson.Approvedat = null;
        lesson.Status = SessionRecordingStatus.AwaitingApproval;
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<RecorderNotReadyException>(() => Service(db).CreateLinkAsync(lesson.Lessonid, Tutor));
    }

    [Fact]
    public async Task CreateLink_OtherTutorsLesson_IsRejected()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<RecorderNotFoundException>(() => Service(db).CreateLinkAsync(lesson.Lessonid, "tutor-other"));
    }

    [Fact]
    public async Task CreateLink_SecretNotConfigured_IsRejected()
    {
        await using var db = CreateContext();
        var lesson = AddApprovedLesson(db);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<RecorderNotReadyException>(() => Service(db, secret: null).CreateLinkAsync(lesson.Lessonid, Tutor));
    }

    private static string TokenFor(RecorderLesson lesson) =>
        RecorderParentReportService.CreateToken(lesson.Lessonid, TimeZoneHelper.UtcNow.AddDays(1), Secret);

    private static string Draft(params string[] results) => JsonSerializer.Serialize(new TutorReportAiFillResult
    {
        SessionMinutes = new TutorSessionMinutes
        {
            Exercises = results.Select(r => new TutorMinutesExercise { Type = "Bất phương trình", Result = r }).ToList()
        }
    });

    private static RecorderParentReportService Service(AgoraDbContext db, string? secret = Secret) => new(
        db,
        Options.Create(new ZaloMiniAppSettings { MiniAppId = "app-1", ReportLinkSecret = secret }),
        Options.Create(new ZaloOAConfig { OAId = "oa-1" }));

    private static RecorderLesson AddApprovedLesson(AgoraDbContext db)
    {
        var student = new RecorderStudent
        {
            Studentid = Guid.NewGuid(),
            Tutorid = Tutor,
            Fullname = "An",
            Consentstatus = RecorderConsentStatus.TutorConfirmed,
            Createdat = TimeZoneHelper.UtcNow,
            Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderStudents.Add(student);

        var lesson = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(),
            Tutorid = Tutor,
            Studentid = student.Studentid,
            Status = SessionRecordingStatus.Sent,
            Aistatus = RecorderAiStatus.Completed,
            Approvedat = TimeZoneHelper.UtcNow,
            Durationsec = 2700,
            Reportcontent = "Con học **bất phương trình**.",
            Createdat = TimeZoneHelper.UtcNow,
            Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderLessons.Add(lesson);
        return lesson;
    }

    private static AgoraDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AgoraDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new TestDbContext(options);
    }

    private sealed class TestDbContext(DbContextOptions<AgoraDbContext> options) : AgoraDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<QuestionBank>().Ignore(q => q.Embedding);
            modelBuilder.Entity<TutoraKbChunk>().Ignore(c => c.Embedding);
        }
    }
}
