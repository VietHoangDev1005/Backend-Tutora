using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.RequestModel;
using MV.DomainLayer.DTO.ResponseModel;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Exceptions;
using MV.DomainLayer.Helpers;

namespace MV.ApplicationLayer.Services;

/// <summary>Xem <see cref="IRecorderInsightService"/>. Chỉ đọc schema recorder (trừ bảng cài đặt).</summary>
public class RecorderInsightService(IAppDbContext db) : IRecorderInsightService
{
    public const int MaxWeeks = 8;

    /// <summary>Đồng hồ, test thay được.</summary>
    public Func<DateTime> Clock { get; init; } = () => TimeZoneHelper.UtcNow;

    // ── A. Chỉ số một buổi ───────────────────────────────────────────────────

    public async Task<RecorderLessonInsightsResponse> GetLessonInsightsAsync(
        Guid lessonId, string tutorId, CancellationToken ct = default)
    {
        var lesson = await db.RecorderLessons.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Lessonid == lessonId && l.Tutorid == tutorId, ct)
            ?? throw new RecorderNotFoundException("Không tìm thấy buổi học.");
        var m = await db.RecorderLessonMetrics.AsNoTracking().FirstOrDefaultAsync(x => x.Lessonid == lessonId, ct);
        return BuildInsights(lesson, m);
    }

    public static RecorderLessonInsightsResponse BuildInsights(RecorderLesson lesson, RecorderLessonMetrics? m)
    {
        var result = new RecorderLessonInsightsResponse { LessonId = lesson.Lessonid };
        if (m == null || lesson.Transcriptstatus != RecorderTranscriptStatus.Completed)
            return result;

        result.Available = true;
        result.MetricsVersion = m.Metricsversion;
        result.MinutesRecorded = (int)Math.Round(lesson.Durationsec / 60d, MidpointRounding.AwayFromZero);
        result.MinutesPlanned = lesson.Scheduledstart is DateTime s && lesson.Scheduledend is DateTime e && e > s
            ? (int)Math.Round((e - s).TotalMinutes, MidpointRounding.AwayFromZero)
            : null;
        result.BothVoices = m.Bothvoices;
        result.StudentTalkShare = m.Studenttalkshare;
        result.TutorTurns = m.Tutorturns;
        result.StudentTurns = m.Studentturns;
        // Dòng score-b-v0 chưa tính lại: các chỉ số v1 để null.
        result.TutorQuestions = m.Tutorquestions;
        result.AvgWaitAfterQuestionSec = m.Avgwaitafterquestionsec;
        result.StudentQuietStretches = ToStretches(m.Studentquietstretches);
        result.UnclearMarks = m.Unclearmarks;
        return result;
    }

    private static List<RecorderQuietStretchResponse>? ToStretches(string? json) =>
        RecorderLessonMetricsCalculator.ParseQuietStretches(json)?
            .Select(x => new RecorderQuietStretchResponse { FromMin = x.FromMin, ToMin = x.ToMin })
            .ToList();

    // ── B. Ghi âm theo tuần ──────────────────────────────────────────────────

    /// <summary>
    /// Cùng quy tắc với view recorder.v_weekly_recording (V20261109): buổi "đến hạn" = đã qua giờ kết thúc
    /// theo lịch, không bị huỷ; recorded = có file và thời lượng &gt; 0; usable = transcript hoàn tất, thời lượng
    /// &gt; 0 và có cả hai giọng (khi đã tính chỉ số). Tuần theo giờ VN, bắt đầu thứ Hai.
    /// </summary>
    public async Task<RecorderWeeklyRecordingResponse> GetWeeklyRecordingAsync(
        string tutorId, int weeks, CancellationToken ct = default)
    {
        if (weeks < 1 || weeks > MaxWeeks)
            throw new RecorderNotReadyException($"Số tuần phải từ 1 đến {MaxWeeks}.");

        var now = Clock();
        var currentWeek = WeekStartVn(DateOnly.FromDateTime(TimeZoneHelper.ToVietnamTime(now)));
        // "Thiếu bản ghi" luôn xét tuần này + tuần trước, kể cả khi chỉ xem 1 tuần.
        var firstWeek = currentWeek.AddDays(-7 * Math.Max(weeks - 1, 1));
        var fromUtc = VnToUtc(firstWeek);
        var toUtc = VnToUtc(currentWeek.AddDays(7));

        var rows = await db.RecorderLessons.AsNoTracking()
            .Where(l => l.Tutorid == tutorId
                && l.Status != SessionRecordingStatus.Discarded
                && l.Scheduledstart != null
                && l.Scheduledstart >= fromUtc && l.Scheduledstart < toUtc)
            .Select(l => new
            {
                Lesson = l,
                Metrics = db.RecorderLessonMetrics.FirstOrDefault(m => m.Lessonid == l.Lessonid),
                StudentName = l.Student != null ? l.Student.Fullname
                    : l.ClassSession != null && l.ClassSession.Student != null ? l.ClassSession.Student.Fullname : null
            })
            .ToListAsync(ct);

        var due = rows
            .Where(r => (r.Lesson.Scheduledend ?? r.Lesson.Scheduledstart) < now)
            .Select(r => new
            {
                r.Lesson,
                r.Metrics,
                r.StudentName,
                Week = WeekStartVn(DateOnly.FromDateTime(TimeZoneHelper.ToVietnamTime(r.Lesson.Scheduledstart!.Value)))
            })
            .ToList();

        var response = new RecorderWeeklyRecordingResponse();
        for (var i = 0; i < weeks; i++)
        {
            var week = currentWeek.AddDays(-7 * i);
            var inWeek = due.Where(d => d.Week == week).ToList();
            var shares = inWeek.Where(d => d.Metrics?.Studenttalkshare != null)
                .Select(d => d.Metrics!.Studenttalkshare!.Value).ToList();
            response.Weeks.Add(new RecorderWeeklyRecordingWeek
            {
                WeekStart = week.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                LessonsDue = inWeek.Count,
                Recorded = inWeek.Count(d => d.Lesson.Storagekey != null && d.Lesson.Durationsec > 0),
                Usable = inWeek.Count(d => d.Lesson.Transcriptstatus == RecorderTranscriptStatus.Completed
                    && d.Lesson.Durationsec > 0
                    && (d.Metrics?.Bothvoices ?? true)),
                AvgStudentTalkShare = shares.Count == 0 ? null : Math.Round(shares.Average(), 4)
            });
        }

        var previousWeek = currentWeek.AddDays(-7);
        response.Missing = due
            .Where(d => d.Week >= previousWeek && !RecorderLessonRules.HasRecording(d.Lesson))
            .OrderByDescending(d => d.Lesson.Scheduledstart)
            .Select(d =>
            {
                var (attendance, _, reason) = RecorderLessonRules.AttendanceOf(d.Lesson);
                return new RecorderMissingRecording
                {
                    LessonId = d.Lesson.Lessonid,
                    StudentId = d.Lesson.Studentid,
                    StudentName = d.StudentName ?? "Học sinh",
                    ScheduledStart = d.Lesson.Scheduledstart,
                    Attendance = attendance,
                    AbsenceReason = reason
                };
            })
            .ToList();
        return response;
    }

    public static DateOnly WeekStartVn(DateOnly dayVn)
    {
        var offset = ((int)dayVn.DayOfWeek + 6) % 7; // thứ Hai = 0
        return dayVn.AddDays(-offset);
    }

    // ── F. Nhật ký học tập ───────────────────────────────────────────────────

    public async Task<RecorderJournalResponse> GetJournalAsync(
        Guid studentId, string tutorId, string? month, CancellationToken ct = default)
    {
        DateOnly first;
        if (string.IsNullOrWhiteSpace(month))
        {
            var today = DateOnly.FromDateTime(TimeZoneHelper.ToVietnamTime(Clock()));
            first = new DateOnly(today.Year, today.Month, 1);
        }
        else if (!DateOnly.TryParseExact(month.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                     DateTimeStyles.None, out first))
        {
            throw new RecorderNotReadyException("Tháng phải có dạng yyyy-MM.");
        }

        var studentExists = await db.RecorderStudents.AnyAsync(
            s => s.Studentid == studentId && s.Tutorid == tutorId && s.Archivedat == null, ct);
        if (!studentExists)
            throw new RecorderNotFoundException("Không tìm thấy học sinh.");

        var fromUtc = VnToUtc(first);
        var toUtc = VnToUtc(first.AddMonths(1));

        var lessons = await db.RecorderLessons.AsNoTracking()
            .Where(l => l.Studentid == studentId && l.Tutorid == tutorId
                && l.Status != SessionRecordingStatus.Discarded
                && (l.Scheduledstart ?? l.Startedat) >= fromUtc
                && (l.Scheduledstart ?? l.Startedat) < toUtc)
            .ToListAsync(ct);
        lessons = lessons.OrderBy(RecorderLessonRules.When).ToList();

        var ids = lessons.Select(l => l.Lessonid).ToList();
        var metrics = await db.RecorderLessonMetrics.AsNoTracking()
            .Where(m => ids.Contains(m.Lessonid))
            .ToDictionaryAsync(m => m.Lessonid, ct);

        // Bài về nhà của buổi có báo cáo gần nhất trước tháng này (cho buổi đầu tháng).
        var before = await db.RecorderLessons.AsNoTracking()
            .Where(l => l.Studentid == studentId && l.Tutorid == tutorId
                && l.Status != SessionRecordingStatus.Discarded
                && (l.Scheduledstart ?? l.Startedat) < fromUtc
                && (l.Approvedat != null || l.Reportcontent != null || l.Airesult != null))
            .OrderByDescending(l => l.Scheduledstart ?? l.Startedat)
            .FirstOrDefaultAsync(ct);

        return BuildJournal(studentId, first, lessons, metrics, before);
    }

    /// <summary>Ghép nhật ký từ các buổi trong tháng (đã xếp cũ → mới). Tách riêng để test.</summary>
    public static RecorderJournalResponse BuildJournal(
        Guid studentId, DateOnly month, IReadOnlyList<RecorderLesson> lessons,
        IReadOnlyDictionary<Guid, RecorderLessonMetrics> metrics, RecorderLesson? lastReportBefore)
    {
        var response = new RecorderJournalResponse
        {
            StudentId = studentId,
            Month = month.ToString("yyyy-MM", CultureInfo.InvariantCulture)
        };

        // "Bài về nhà buổi trước" = bài về nhà của buổi có báo cáo (đã duyệt hoặc nháp AI) gần nhất trước đó;
        // buổi vắng / chưa ghi không có báo cáo nên bị bỏ qua.
        string? previousHomework = lastReportBefore == null ? null : ReportOf(lastReportBefore).Homework;

        foreach (var l in lessons)
        {
            var report = ReportOf(l);
            var (attendance, _, absenceReason) = RecorderLessonRules.AttendanceOf(l);
            metrics.TryGetValue(l.Lessonid, out var m);
            var minutes = report.Draft?.SessionMinutes;
            var (correct, total) = CountExercises(minutes?.Exercises);

            response.Lessons.Add(new RecorderJournalLesson
            {
                LessonId = l.Lessonid,
                ScheduledStart = l.Scheduledstart ?? l.Startedat,
                Status = l.Status,
                Attendance = attendance,
                AbsenceReason = absenceReason,
                DurationSec = l.Durationsec > 0 ? l.Durationsec : null,
                Content = report.Content,
                Homework = report.Homework,
                PreviousHomework = previousHomework,
                ExercisesCorrect = correct,
                ExercisesTotal = total,
                Strengths = minutes?.Strengths ?? new List<string>(),
                Difficulties = minutes?.Difficulties ?? new List<string>(),
                StudentTalkShare = m?.Studenttalkshare,
                StudentQuietStretches = ToStretches(m?.Studentquietstretches),
                Comment = report.Comment,
                AiDrafted = report.AiDrafted,
                EditedByTutor = report.EditedByTutor
            });

            if (report.HasReport) previousHomework = report.Homework;
        }
        return response;
    }

    private sealed record LessonReport(
        bool HasReport, string? Content, string? Homework, string? Comment, bool AiDrafted, bool EditedByTutor,
        TutorReportAiFillResult? Draft);

    /// <summary>Báo cáo đã duyệt thắng bản nháp AI (ai_result: LessonContent, Homework, TutorNotes).</summary>
    private static LessonReport ReportOf(RecorderLesson l)
    {
        var draft = AppRecordingService.ParseDraft(l.Airesult);
        var approved = l.Approvedat != null || l.Reportcontent != null;
        if (approved)
        {
            var edited = draft == null
                || Norm(l.Reportcontent) != Norm(draft.LessonContent)
                || Norm(l.Reporthomework) != Norm(draft.Homework)
                || Norm(l.Reportnotes) != Norm(draft.TutorNotes);
            return new LessonReport(true, Norm(l.Reportcontent), Norm(l.Reporthomework), Norm(l.Reportnotes),
                AiDrafted: false, EditedByTutor: edited, draft);
        }
        if (draft != null)
            return new LessonReport(true, Norm(draft.LessonContent), Norm(draft.Homework), Norm(draft.TutorNotes),
                AiDrafted: true, EditedByTutor: false, draft);
        return new LessonReport(false, null, null, null, false, false, null);
    }

    /// <summary>
    /// Bài học sinh làm đúng / tổng số bài (không tính bài gia sư làm mẫu, như báo cáo cho phụ huynh).
    /// "Đúng" = kết quả chứa "đúng" hoặc "correct". Null khi không có bài nào.
    /// </summary>
    public static (int? Correct, int? Total) CountExercises(IReadOnlyList<TutorMinutesExercise>? exercises)
    {
        var attempted = exercises?.Where(e => e.Result != "Gia sư làm mẫu").ToList();
        if (attempted == null || attempted.Count == 0) return (null, null);
        var correct = attempted.Count(e => e.Result != null
            && (e.Result.Contains("đúng", StringComparison.OrdinalIgnoreCase)
                || e.Result.Contains("correct", StringComparison.OrdinalIgnoreCase)));
        return (correct, attempted.Count);
    }

    private static string? Norm(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    // ── E. Cài đặt ───────────────────────────────────────────────────────────

    public async Task<RecorderSettingsResponse> GetSettingsAsync(string tutorId, CancellationToken ct = default)
    {
        var row = await db.RecorderTutorSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Tutorid == tutorId, ct);
        return ToResponse(row);
    }

    public async Task<RecorderSettingsResponse> UpdateSettingsAsync(
        string tutorId, RecorderSettingsRequest request, CancellationToken ct = default)
    {
        if (request.LessonReminderMinutes is int minutes
            && (minutes < RecorderTutorSettingsDefaults.MinReminderMinutes || minutes > RecorderTutorSettingsDefaults.MaxReminderMinutes))
            throw new RecorderNotReadyException(
                $"Nhắc trước {RecorderTutorSettingsDefaults.MinReminderMinutes}–{RecorderTutorSettingsDefaults.MaxReminderMinutes} phút.");

        var row = await db.RecorderTutorSettings.FirstOrDefaultAsync(s => s.Tutorid == tutorId, ct);
        if (row == null)
        {
            row = new RecorderTutorSettings { Tutorid = tutorId };
            db.RecorderTutorSettings.Add(row);
        }
        row.Lessonreminderminutes = request.LessonReminderMinutes;
        if (request.ReportReadyPush is bool push) row.Reportreadypush = push;
        row.Updatedat = Clock();
        await db.SaveChangesAsync(ct);
        return ToResponse(row);
    }

    public static RecorderSettingsResponse ToResponse(RecorderTutorSettings? row) => row == null
        ? new RecorderSettingsResponse
        {
            LessonReminderMinutes = RecorderTutorSettingsDefaults.LessonReminderMinutes,
            ReportReadyPush = true
        }
        : new RecorderSettingsResponse
        {
            LessonReminderMinutes = row.Lessonreminderminutes,
            ReportReadyPush = row.Reportreadypush
        };

    private static DateTime VnToUtc(DateOnly day) =>
        TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified),
            TimeZoneHelper.VietnamTimeZone);
}
