using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.ResponseModel;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Exceptions;
using MV.DomainLayer.Helpers;
using MV.InfrastructureLayer.DBContext;
using MV.PresentationLayer.Authorization;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>
/// API đọc cho agent (MCP local): đọc được mọi thứ của buổi học TRỪ audio, và transcript chỉ
/// đến từ file JSON đã ẩn danh — không bao giờ từ cột transcript thô.
/// </summary>
public class AgentReadServiceTests
{
    private const string Tutor = "tutor-1";

    [Fact]
    public async Task Transcript_ComesFromAnonymisedFile_NotTheRawColumn()
    {
        await using var db = CreateContext();
        var lesson = AddLesson(db, Tutor, null, SessionRecordingStatus.AwaitingApproval);
        lesson.Transcript = "[00:01] Gia sư: Chào Minh";
        lesson.Transcriptkey = "lesson-transcripts/x.json";
        lesson.Transcriptstatus = RecorderTranscriptStatus.Completed;
        await db.SaveChangesAsync();

        var reader = new FakeTranscriptReader { Json = "{\"segments\":[{\"text\":\"Chào [HỌC SINH]\"}]}" };
        var json = await new AgentReadService(db, reader).GetTranscriptAsync(lesson.Lessonid);

        Assert.Equal(reader.Json, json);
        Assert.Equal(["lesson-transcripts/x.json"], reader.ReadKeys);
    }

    [Fact]
    public async Task Transcript_WithoutFile_IsNotReady_EvenIfRawColumnHasText()
    {
        await using var db = CreateContext();
        var lesson = AddLesson(db, Tutor, null, SessionRecordingStatus.AwaitingApproval);
        lesson.Transcript = "[00:01] Gia sư: Chào Minh, số mẹ con 0901234567";
        lesson.Transcriptstatus = RecorderTranscriptStatus.Queued;
        await db.SaveChangesAsync();

        var reader = new FakeTranscriptReader();
        await Assert.ThrowsAsync<RecorderNotReadyException>(
            () => new AgentReadService(db, reader).GetTranscriptAsync(lesson.Lessonid));
        Assert.Empty(reader.ReadKeys);
    }

    [Fact]
    public async Task LessonDetail_HasReportAndSchedule_ButNoAudioFields()
    {
        await using var db = CreateContext();
        db.Users.Add(new User { Userid = Tutor, Username = Tutor, Password = "x", Email = "t@test.local",
            Fullname = "Cô Lan", Status = 1, Createdat = TimeZoneHelper.UtcNow });
        var student = AddStudent(db, Tutor, "Minh");
        var lesson = AddLesson(db, Tutor, student.Studentid, SessionRecordingStatus.AwaitingApproval);
        lesson.Subject = "Toán";
        lesson.Scheduledstart = new DateTime(2026, 10, 5, 12, 0, 0);
        lesson.Storagekey = "app-recordings/tutor-1/abc/";
        lesson.Audiokey = "app-recordings/tutor-1/abc/merged.m4a";
        lesson.Reportcontent = "Con làm tốt phân số.";
        await db.SaveChangesAsync();

        var detail = await new AgentReadService(db, new FakeTranscriptReader()).GetLessonAsync(lesson.Lessonid);

        Assert.Equal("Cô Lan", detail.TutorName);
        Assert.Equal("Minh", detail.StudentName);
        Assert.Equal("Toán", detail.Subject);
        Assert.Equal("Con làm tốt phân số.", detail.ReportContent);
        Assert.True(detail.HasReport);
        Assert.False(detail.HasTranscript);
    }

    [Fact]
    public async Task Lessons_FilterByTutorAndTranscript()
    {
        await using var db = CreateContext();
        var withTranscript = AddLesson(db, Tutor, null, SessionRecordingStatus.Sent);
        withTranscript.Transcriptkey = "lesson-transcripts/a.json";
        AddLesson(db, Tutor, null, SessionRecordingStatus.Scheduled);
        AddLesson(db, "tutor-other", null, SessionRecordingStatus.Sent).Transcriptkey = "lesson-transcripts/b.json";
        await db.SaveChangesAsync();

        var page = await new AgentReadService(db, new FakeTranscriptReader()).ListLessonsAsync(
            Tutor, null, null, null, null, onlyWithTranscript: true, page: 1, pageSize: 20);

        var item = Assert.Single(page.Items);
        Assert.Equal(withTranscript.Lessonid, item.LessonId);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public void Contract_ResponsesExposeNoAudioRawTranscriptOrContactFields()
    {
        string[] forbidden = ["Audio", "Storage", "Gemini", "Bytes", "Part", "Phone", "Zalouid", "ConsentSnapshot"];
        var types = new[] { typeof(AgentTutorItem), typeof(AgentStudentItem), typeof(AgentLessonItem),
            typeof(AgentLessonDetail), typeof(AgentAiFeedbackItem), typeof(AgentLessonPage) };

        foreach (var p in types.SelectMany(t => t.GetProperties()))
        {
            Assert.DoesNotContain(forbidden, f => p.Name.Contains(f, StringComparison.OrdinalIgnoreCase));
            // Chỉ được có trạng thái / cờ / model của transcript, không có nội dung thô hay key.
            if (p.Name.Contains("Transcript", StringComparison.OrdinalIgnoreCase))
                Assert.Contains(p.Name, new[] { "TranscriptStatus", "HasTranscript", "TranscriptModel" });
        }
    }

    [Fact]
    public void Contract_ServiceCannotReachAudioStorage()
    {
        var deps = typeof(AgentReadService).GetConstructors().Single().GetParameters().Select(p => p.ParameterType);
        Assert.DoesNotContain(typeof(IAppRecordingStorage), deps);
        Assert.Single(typeof(IRecorderTranscriptReader).GetMethods());
    }

    [Theory]
    [InlineData("", "anything", false)]   // chưa cấu hình khoá → luôn chặn
    [InlineData("secret-key", null, false)]
    [InlineData("secret-key", "wrong", false)]
    [InlineData("secret-key", "secret-key", true)]
    public async Task ApiKeyFilter_OnlyLetsTheConfiguredKeyThrough(string configured, string? sent, bool allowed)
    {
        var services = new ServiceCollection()
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .Configure<AgentReadSettings>(o => o.ApiKey = configured)
            .BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        if (sent != null) http.Request.Headers[RequireAgentApiKeyAttribute.HeaderName] = sent;
        var context = new AuthorizationFilterContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()), []);

        await new RequireAgentApiKeyAttribute().OnAuthorizationAsync(context);

        if (allowed) Assert.Null(context.Result);
        else Assert.IsType<UnauthorizedResult>(context.Result);
    }

    [Theory]
    [InlineData("key-khanh", "khanh")]
    [InlineData("key-michael", "michael")]
    [InlineData("legacy-key", AgentReadSettings.LegacyKeyName)]
    [InlineData("key-revoked", null)]   // dòng khoá đã bị xoá giá trị = thu hồi
    [InlineData("key-khanh ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NamedKeys_ResolveToTheirOwner(string? provided, string? expectedName)
    {
        var settings = new AgentReadSettings { ApiKey = "legacy-key" };
        settings.Keys["khanh"] = "key-khanh";
        settings.Keys["michael"] = "key-michael";
        settings.Keys["revoked"] = "";

        Assert.Equal(expectedName, settings.ResolveKeyName(provided));
    }

    [Fact]
    public void NoKeysConfigured_NothingResolves()
    {
        var settings = new AgentReadSettings();
        Assert.False(settings.HasAnyKey);
        Assert.Null(settings.ResolveKeyName("anything"));
    }

    private sealed class FakeTranscriptReader : IRecorderTranscriptReader
    {
        public string? Json { get; init; }
        public List<string> ReadKeys { get; } = [];

        public Task<string?> GetTranscriptAsync(string key, CancellationToken ct = default)
        {
            ReadKeys.Add(key);
            return Task.FromResult(Json);
        }
    }

    private static RecorderStudent AddStudent(AgoraDbContext db, string tutorId, string name)
    {
        var s = new RecorderStudent
        {
            Studentid = Guid.NewGuid(),
            Tutorid = tutorId,
            Fullname = name,
            Parentphone = "+84901234567",
            Consentstatus = RecorderConsentStatus.TutorConfirmed,
            Createdat = TimeZoneHelper.UtcNow,
            Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderStudents.Add(s);
        return s;
    }

    private static RecorderLesson AddLesson(AgoraDbContext db, string tutorId, Guid? studentId, string status)
    {
        var l = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(),
            Tutorid = tutorId,
            Studentid = studentId,
            Status = status,
            Aistatus = RecorderAiStatus.None,
            Createdat = TimeZoneHelper.UtcNow,
            Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderLessons.Add(l);
        return l;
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
