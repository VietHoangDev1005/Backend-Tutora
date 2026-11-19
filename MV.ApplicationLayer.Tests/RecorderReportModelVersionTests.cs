using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.ResponseModel;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Helpers;
using MV.InfrastructureLayer.DBContext;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>Báo cáo AI lưu kèm model + phiên bản prompt đã viết nó, và agent API trả hai giá trị này.</summary>
public class RecorderReportModelVersionTests
{
    private const string Tutor = "tutor-report-model";

    [Fact]
    public async Task ReportJob_RecordsModelAndPromptVersion_AndAgentDetailReturnsThem()
    {
        await using var db = CreateContext();
        var lesson = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(),
            Tutorid = Tutor,
            Status = SessionRecordingStatus.Processing,
            Aistatus = RecorderAiStatus.None,
            // File Gemini còn hạn → job không phải tải/ghép audio từ kho.
            Geminifileuri = "https://gemini.test/files/abc",
            Geminifileexpiresat = TimeZoneHelper.UtcNow.AddHours(40),
            Createdat = TimeZoneHelper.UtcNow,
            Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderLessons.Add(lesson);
        await db.SaveChangesAsync();

        var settings = new GoogleGeminiSettings { Model = "gemini-test-report-model", GenerateTranscript = false };
        var gemini = Stub<IGeminiVideoAnalysisService>.Create(new TutorReportAiFillResult
        {
            LessonContent = "Con học phân số.",
            Homework = "Không đề cập giao bài tập.",
            TutorNotes = "Không đề cập gì thêm."
        });
        var service = new RecorderAiService(db,
            Stub<IAppRecordingStorage>.Create(),
            gemini,
            Stub<INotificationService>.Create(),
            Options.Create(settings),
            NullLogger<RecorderAiService>.Instance);

        await service.RunLessonReportJobAsync(lesson.Lessonid);

        var saved = await db.RecorderLessons.AsNoTracking().SingleAsync(l => l.Lessonid == lesson.Lessonid);
        Assert.Equal(RecorderAiStatus.Completed, saved.Aistatus);
        Assert.NotNull(saved.Airesult);
        Assert.Equal("gemini-test-report-model", saved.Reportmodel);
        Assert.Equal(GeminiVideoAnalysisService.TutorReportPromptVersion, saved.Reportpromptversion);
        Assert.Equal("session-report-v3", saved.Reportpromptversion);

        var detail = await new AgentReadService(db, Stub<IRecorderTranscriptReader>.Create()).GetLessonAsync(lesson.Lessonid);
        Assert.Equal("gemini-test-report-model", detail.ReportModel);
        Assert.Equal("session-report-v3", detail.ReportPromptVersion);
    }

    [Fact]
    public async Task AgentDetail_OldLessonWithoutRecordedModel_ReturnsNulls()
    {
        await using var db = CreateContext();
        var lesson = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(),
            Tutorid = Tutor,
            Status = SessionRecordingStatus.AwaitingApproval,
            Aistatus = RecorderAiStatus.Completed,
            Airesult = "{}",
            Createdat = TimeZoneHelper.UtcNow,
            Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderLessons.Add(lesson);
        await db.SaveChangesAsync();

        var detail = await new AgentReadService(db, Stub<IRecorderTranscriptReader>.Create()).GetLessonAsync(lesson.Lessonid);

        Assert.Null(detail.ReportModel);
        Assert.Null(detail.ReportPromptVersion);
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

    /// <summary>Stub tối giản cho interface lớn: method trả Task/Task&lt;T&gt; thì trả kết quả đã đặt (nếu
    /// đúng kiểu) hoặc mặc định; các method khác trả default.</summary>
    public class Stub<T> : DispatchProxy where T : class
    {
        private object? _result;

        public static T Create(object? result = null)
        {
            var proxy = DispatchProxy.Create<T, Stub<T>>();
            ((Stub<T>)(object)proxy)._result = result;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var returnType = targetMethod!.ReturnType;
            if (returnType == typeof(Task)) return Task.CompletedTask;
            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = returnType.GetGenericArguments()[0];
                var value = _result != null && inner.IsInstanceOfType(_result)
                    ? _result
                    : inner.IsValueType ? Activator.CreateInstance(inner) : null;
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner)
                    .Invoke(null, [value]);
            }
            return returnType.IsValueType && returnType != typeof(void) ? Activator.CreateInstance(returnType) : null;
        }
    }
}
