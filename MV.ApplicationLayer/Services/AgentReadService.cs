using Microsoft.EntityFrameworkCore;
using MV.ApplicationLayer.Interfaces;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.ResponseModel;
using MV.DomainLayer.Exceptions;

namespace MV.ApplicationLayer.Services;

/// <summary>
/// Xem <see cref="IAgentReadService"/>. Cố ý chỉ phụ thuộc <see cref="IRecorderTranscriptReader"/>
/// chứ không phải <see cref="IAppRecordingStorage"/>: service này không có hàm nào chạm tới audio.
/// </summary>
public class AgentReadService(IAppDbContext db, IRecorderTranscriptReader transcripts) : IAgentReadService
{
    public async Task<IReadOnlyList<AgentTutorItem>> ListTutorsAsync(CancellationToken ct = default)
    {
        var studentCounts = await db.RecorderStudents.AsNoTracking()
            .GroupBy(s => s.Tutorid)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var lessonCounts = await db.RecorderLessons.AsNoTracking()
            .GroupBy(l => l.Tutorid)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        var ids = studentCounts.Keys.Union(lessonCounts.Keys).ToList();
        var names = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Userid))
            .ToDictionaryAsync(u => u.Userid, u => u.Fullname, ct);

        return ids
            .Select(id => new AgentTutorItem
            {
                TutorId = id,
                FullName = names.GetValueOrDefault(id),
                StudentCount = studentCounts.GetValueOrDefault(id),
                LessonCount = lessonCounts.GetValueOrDefault(id)
            })
            .OrderBy(t => t.FullName)
            .ToList();
    }

    public async Task<IReadOnlyList<AgentStudentItem>> ListStudentsAsync(
        string? tutorId, bool includeArchived, CancellationToken ct = default)
    {
        var q = db.RecorderStudents.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(tutorId)) q = q.Where(s => s.Tutorid == tutorId);
        if (!includeArchived) q = q.Where(s => s.Archivedat == null);

        var students = await q.OrderBy(s => s.Fullname).ToListAsync(ct);
        var tutorIds = students.Select(s => s.Tutorid).Distinct().ToList();
        var names = await db.Users.AsNoTracking()
            .Where(u => tutorIds.Contains(u.Userid))
            .ToDictionaryAsync(u => u.Userid, u => u.Fullname, ct);

        return students.Select(s => new AgentStudentItem
        {
            StudentId = s.Studentid,
            TutorId = s.Tutorid,
            TutorName = names.GetValueOrDefault(s.Tutorid),
            FullName = s.Fullname,
            Grade = s.Grade,
            Subject = s.Subject,
            ParentName = s.Parentname,
            ConsentStatus = s.Consentstatus,
            ConsentAt = s.Consentat,
            Note = s.Note,
            Schedule = s.Schedule,
            ScheduleFrom = s.Schedulefrom,
            ScheduleUntil = s.Scheduleuntil,
            ArchivedAt = s.Archivedat,
            CreatedAt = s.Createdat
        }).ToList();
    }

    public async Task<AgentLessonPage> ListLessonsAsync(
        string? tutorId, Guid? studentId, DateTime? from, DateTime? to, string? status, bool onlyWithTranscript,
        int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var q = db.RecorderLessons.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(tutorId)) q = q.Where(l => l.Tutorid == tutorId);
        if (studentId is Guid sid) q = q.Where(l => l.Studentid == sid);
        if (from is DateTime f) q = q.Where(l => (l.Scheduledstart ?? l.Startedat ?? l.Createdat) >= f);
        if (to is DateTime t) q = q.Where(l => (l.Scheduledstart ?? l.Startedat ?? l.Createdat) <= t);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(l => l.Status == status.Trim());
        if (onlyWithTranscript) q = q.Where(l => l.Transcriptkey != null);

        var total = await q.CountAsync(ct);
        var rows = await q
            .OrderByDescending(l => l.Scheduledstart ?? l.Startedat ?? l.Createdat)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(l => new
            {
                Lesson = l,
                StudentName = l.Student != null ? l.Student.Fullname
                    : l.ClassSession != null && l.ClassSession.Student != null ? l.ClassSession.Student.Fullname : null
            })
            .ToListAsync(ct);

        var tutorIds = rows.Select(r => r.Lesson.Tutorid).Distinct().ToList();
        var names = await db.Users.AsNoTracking()
            .Where(u => tutorIds.Contains(u.Userid))
            .ToDictionaryAsync(u => u.Userid, u => u.Fullname, ct);

        return new AgentLessonPage
        {
            Page = page,
            PageSize = pageSize,
            Total = total,
            Items = rows.Select(r => Fill(new AgentLessonItem(), r.Lesson,
                names.GetValueOrDefault(r.Lesson.Tutorid), r.StudentName)).ToList()
        };
    }

    public async Task<AgentLessonDetail> GetLessonAsync(Guid lessonId, CancellationToken ct = default)
    {
        var row = await db.RecorderLessons.AsNoTracking()
            .Where(l => l.Lessonid == lessonId)
            .Select(l => new
            {
                Lesson = l,
                StudentName = l.Student != null ? l.Student.Fullname
                    : l.ClassSession != null && l.ClassSession.Student != null ? l.ClassSession.Student.Fullname : null,
                Grade = l.Student != null ? l.Student.Grade : null
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new RecorderNotFoundException("Không tìm thấy buổi học.");

        var l = row.Lesson;
        var tutorName = await db.Users.AsNoTracking()
            .Where(u => u.Userid == l.Tutorid)
            .Select(u => u.Fullname)
            .FirstOrDefaultAsync(ct);
        var feedback = await db.RecorderAiFeedbacks.AsNoTracking()
            .Where(x => x.Lessonid == lessonId)
            .OrderBy(x => x.Createdat)
            .Select(x => new AgentAiFeedbackItem { Reason = x.Reason, Note = x.Note, CreatedAt = x.Createdat })
            .ToListAsync(ct);

        var detail = Fill(new AgentLessonDetail(), l, tutorName, row.StudentName);
        detail.StudentGrade = row.Grade;
        detail.AiResult = l.Airesult;
        detail.AiError = l.Aierror;
        detail.AiErrorDetail = l.Aierrordetail;
        detail.ReportContent = l.Reportcontent;
        detail.ReportHomework = l.Reporthomework;
        detail.ReportNotes = l.Reportnotes;
        detail.ZaloContent = l.Zalocontent;
        detail.ZaloHomework = l.Zalohomework;
        detail.ZaloNotes = l.Zalonotes;
        detail.ApprovedAt = l.Approvedat;
        detail.DeliveryChannel = l.Deliverychannel;
        detail.DeliveryError = l.Deliveryerror;
        detail.ErrorMessage = l.Errormessage;
        detail.TranscriptModel = l.Transcriptmodel;
        detail.ReportModel = l.Reportmodel;
        detail.ReportPromptVersion = l.Reportpromptversion;
        detail.AiFeedback = feedback;
        detail.CreatedAt = l.Createdat;
        detail.UpdatedAt = l.Updatedat;
        return detail;
    }

    public async Task<string> GetTranscriptAsync(Guid lessonId, CancellationToken ct = default)
    {
        var lesson = await db.RecorderLessons.AsNoTracking()
            .Where(l => l.Lessonid == lessonId)
            .Select(l => new { l.Transcriptkey, l.Transcriptstatus })
            .FirstOrDefaultAsync(ct)
            ?? throw new RecorderNotFoundException("Không tìm thấy buổi học.");

        // Chỉ đọc file JSON đã ẩn danh — KHÔNG BAO GIỜ trả cột transcript (bản chữ có thể chưa ẩn danh).
        if (string.IsNullOrWhiteSpace(lesson.Transcriptkey))
            throw new RecorderNotReadyException(lesson.Transcriptstatus == RecorderTranscriptStatus.Deleted
                ? "Transcript đã bị xoá theo hạn lưu trữ."
                : $"Buổi này chưa có transcript (trạng thái: {lesson.Transcriptstatus}).");

        return await transcripts.GetTranscriptAsync(lesson.Transcriptkey, ct)
            ?? throw new RecorderNotFoundException("File transcript không còn trên kho.");
    }

    private static T Fill<T>(T item, DomainLayer.Entities.RecorderLesson l, string? tutorName, string? studentName)
        where T : AgentLessonItem
    {
        item.LessonId = l.Lessonid;
        item.TutorId = l.Tutorid;
        item.TutorName = tutorName;
        item.StudentId = l.Studentid;
        item.StudentName = studentName;
        item.ClassSessionId = l.Classsessionid;
        item.Subject = l.Subject;
        item.Status = l.Status;
        item.ScheduledStart = l.Scheduledstart;
        item.ScheduledEnd = l.Scheduledend;
        item.StartedAt = l.Startedat;
        item.EndedAt = l.Endedat;
        item.DurationSec = l.Durationsec;
        item.AiStatus = l.Aistatus;
        item.HasReport = l.Reportcontent != null || l.Airesult != null;
        item.DeliveryStatus = l.Deliverystatus;
        item.SentAt = l.Sentat;
        item.TranscriptStatus = l.Transcriptstatus;
        item.HasTranscript = l.Transcriptkey != null;
        return item;
    }
}
