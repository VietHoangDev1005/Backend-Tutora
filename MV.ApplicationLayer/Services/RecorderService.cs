using System.Text.Json;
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

/// <summary>
/// Danh bạ học sinh ngoài nền tảng + nhật ký buổi dạy. Chỉ đọc/ghi schema
/// recorder; không tạo user, booking hay class_session nào.
/// </summary>
public class RecorderService(IAppDbContext db, IAppRecordingStorage storage) : IRecorderService
{
    // ── Học sinh ─────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<RecorderStudentResponse>> ListStudentsAsync(string tutorId, CancellationToken ct = default)
    {
        var rows = await db.RecorderStudents
            .Where(s => s.Tutorid == tutorId && s.Archivedat == null)
            .Select(s => new
            {
                Student = s,
                LessonCount = db.RecorderLessons.Count(l => l.Studentid == s.Studentid
                    && l.Status != SessionRecordingStatus.Discarded),
                LastLessonAt = db.RecorderLessons
                    .Where(l => l.Studentid == s.Studentid && l.Status != SessionRecordingStatus.Discarded)
                    .Max(l => (DateTime?)(l.Startedat ?? l.Scheduledstart)),
                Parent = db.RecorderParents.FirstOrDefault(p => p.Parentid == s.Parentid),
                InviteExpiresAt = db.RecorderParentInvites
                    .Where(i => i.Studentid == s.Studentid && i.Usedat == null && i.Revokedat == null)
                    .Max(i => (DateTime?)i.Expiresat)
            })
            .ToListAsync(ct);

        return rows
            .OrderByDescending(r => r.LastLessonAt ?? r.Student.Createdat)
            .Select(r => ToResponse(r.Student, r.LessonCount, r.LastLessonAt, r.Parent, r.InviteExpiresAt))
            .ToList();
    }

    public async Task<RecorderStudentResponse> GetStudentAsync(Guid studentId, string tutorId, CancellationToken ct = default)
    {
        var s = await LoadStudentAsync(studentId, tutorId, ct);
        var lessons = db.RecorderLessons.Where(l => l.Studentid == studentId && l.Status != SessionRecordingStatus.Discarded);
        var parent = s.Parentid == null ? null
            : await db.RecorderParents.FirstOrDefaultAsync(p => p.Parentid == s.Parentid, ct);
        var inviteExpiresAt = await db.RecorderParentInvites
            .Where(i => i.Studentid == studentId && i.Usedat == null && i.Revokedat == null)
            .MaxAsync(i => (DateTime?)i.Expiresat, ct);
        return ToResponse(s, await lessons.CountAsync(ct),
            await lessons.MaxAsync(l => (DateTime?)(l.Startedat ?? l.Scheduledstart), ct),
            parent, inviteExpiresAt);
    }

    public async Task<RecorderStudentResponse> CreateStudentAsync(string tutorId, RecorderStudentRequest request, CancellationToken ct = default)
    {
        // Google Play + Luật BVDLCN: không thêm học sinh khi chưa có xác nhận phụ huynh đồng ý ghi âm.
        if (!request.ParentConsent)
            throw new RecorderNotReadyException(
                "Cần xác nhận phụ huynh đã đọc và đồng ý nội dung ghi âm trước khi thêm học sinh.");
        // Kiểm tra lịch TRƯỚC khi lưu học sinh — lỗi lịch không được để lại học sinh "nửa vời".
        if (request.Schedule != null)
            await ValidateScheduleAsync(tutorId, null, request.Schedule, request.ScheduleFrom, request.ScheduleUntil, ct);
        var now = TimeZoneHelper.UtcNow;
        var s = new RecorderStudent
        {
            Studentid = Guid.NewGuid(),
            Tutorid = tutorId,
            Consentstatus = RecorderConsentStatus.Unknown,
            Createdat = now,
            Updatedat = now
        };
        var consentChange = Apply(s, request, now);
        db.RecorderStudents.Add(s);
        await db.SaveChangesAsync(ct);
        await LogConsentChangeAsync(s, consentChange, now, ct);
        if (request.Schedule != null)
            await ReplaceScheduleAsync(s, request.Schedule, request.ScheduleFrom, request.ScheduleUntil, ct);
        return ToResponse(s, 0, null);
    }

    public async Task<RecorderStudentResponse> UpdateStudentAsync(Guid studentId, string tutorId, RecorderStudentRequest request, CancellationToken ct = default)
    {
        var s = await LoadStudentAsync(studentId, tutorId, ct);
        if (request.Schedule != null)
            await ValidateScheduleAsync(tutorId, studentId, request.Schedule, request.ScheduleFrom, request.ScheduleUntil, ct);
        var now = TimeZoneHelper.UtcNow;
        var consentChange = Apply(s, request, now);
        await db.SaveChangesAsync(ct);
        await LogConsentChangeAsync(s, consentChange, now, ct);
        if (request.Schedule != null)
            await ReplaceScheduleAsync(s, request.Schedule, request.ScheduleFrom, request.ScheduleUntil, ct);
        return await GetStudentAsync(studentId, tutorId, ct);
    }

    public async Task DeleteStudentPermanentlyAsync(Guid studentId, string tutorId, CancellationToken ct = default)
    {
        var s = await LoadStudentAsync(studentId, tutorId, ct);
        var lessons = await db.RecorderLessons.Where(l => l.Studentid == studentId).ToListAsync(ct);

        // File trước, DB sau: xoá file lỗi thì học sinh vẫn còn để thử lại, không để file mồ côi.
        var hasFiles = lessons.Any(l => !string.IsNullOrWhiteSpace(l.Storagekey)
                                        || !string.IsNullOrWhiteSpace(l.Transcriptkey));
        if (hasFiles && !storage.Enabled)
            throw new RecorderNotReadyException("Chưa xoá được file ghi âm. Vui lòng thử lại sau.");
        foreach (var lesson in lessons)
        {
            if (!string.IsNullOrWhiteSpace(lesson.Storagekey))
                await storage.DeletePrefixAsync(lesson.Storagekey!, ct);
            if (!string.IsNullOrWhiteSpace(lesson.Transcriptkey))
                await storage.DeleteTranscriptAsync(lesson.Transcriptkey!, ct);
        }

        // Buổi, lời mời phụ huynh, nhật ký đồng ý, báo nội dung AI: FK ON DELETE CASCADE ở DB.
        db.RecorderLessons.RemoveRange(lessons);
        db.RecorderStudents.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    // ── Buổi dạy ─────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<RecorderLessonResponse>> ListLessonsAsync(
        string tutorId, DateTime? from, DateTime? to, Guid? studentId, CancellationToken ct = default)
    {
        // Sinh sẵn buổi theo thời khoá biểu tới cuối khoảng đang xem (tối đa ~6 tháng tới).
        var horizon = TimeZoneHelper.UtcNow.AddDays(GenerateAheadDays);
        var until = to is DateTime tt ? ToUtc(tt) : TimeZoneHelper.UtcNow.AddDays(DefaultAheadDays);
        await EnsureGeneratedAsync(tutorId, until < horizon ? until : horizon, ct);

        var q = db.RecorderLessons
            .Where(l => l.Tutorid == tutorId && l.Status != SessionRecordingStatus.Discarded);
        if (studentId is Guid sid) q = q.Where(l => l.Studentid == sid);
        if (from is DateTime f) { var fu = ToUtc(f); q = q.Where(l => (l.Scheduledstart ?? l.Startedat) >= fu); }
        if (to is DateTime t) { var tu = ToUtc(t); q = q.Where(l => (l.Scheduledstart ?? l.Startedat) <= tu); }

        var rows = await q
            .OrderByDescending(l => l.Scheduledstart ?? l.Startedat)
            .Select(l => new
            {
                Lesson = l,
                StudentName = l.Student != null ? l.Student.Fullname
                    : l.ClassSession != null && l.ClassSession.Student != null ? l.ClassSession.Student.Fullname : null,
                Grade = l.Student != null ? l.Student.Grade : null,
                MovedFromStart = l.Movedfromlessonid == null ? null
                    : db.RecorderLessons.Where(o => o.Lessonid == l.Movedfromlessonid)
                        .Select(o => o.Scheduledstart).FirstOrDefault()
            })
            .Take(500)
            .ToListAsync(ct);

        return rows.Select(r => ToResponse(r.Lesson, r.StudentName, r.Grade, r.MovedFromStart)).ToList();
    }

    public async Task<RecorderLessonResponse> CreateLessonAsync(string tutorId, RecorderLessonCreateRequest request, CancellationToken ct = default)
    {
        var s = await LoadStudentAsync(request.StudentId, tutorId, ct);
        if (request.ScheduledStart is DateTime a && request.ScheduledEnd is DateTime b && b <= a)
            throw new RecorderNotReadyException("Giờ kết thúc phải sau giờ bắt đầu.");

        var now = TimeZoneHelper.UtcNow;
        var lesson = new RecorderLesson
        {
            Lessonid = Guid.NewGuid(),
            Tutorid = tutorId,
            Studentid = s.Studentid,
            Scheduledstart = request.ScheduledStart is DateTime st ? ToUtc(st) : null,
            Scheduledend = request.ScheduledEnd is DateTime en ? ToUtc(en) : null,
            Subject = string.IsNullOrWhiteSpace(request.Subject) ? s.Subject : request.Subject.Trim(),
            Status = SessionRecordingStatus.Scheduled,
            Aistatus = RecorderAiStatus.None,
            Createdat = now,
            Updatedat = now
        };
        db.RecorderLessons.Add(lesson);
        await db.SaveChangesAsync(ct);
        return ToResponse(lesson, s.Fullname, s.Grade);
    }

    public async Task DeleteLessonAsync(Guid lessonId, string tutorId, string? reason = null, CancellationToken ct = default)
    {
        if (reason != null && !RecorderCancelReason.TutorChoices.Contains(reason))
            throw new RecorderNotReadyException("Lý do huỷ không hợp lệ.");
        var lesson = await LoadLessonAsync(lessonId, tutorId, ct);
        if (lesson.Status != SessionRecordingStatus.Scheduled)
            throw new RecorderNotReadyException("Buổi đã có bản ghi, không xoá được. Hãy huỷ bản ghi thay vì xoá buổi.");
        // Đánh dấu huỷ thay vì xoá dòng: nếu xoá, lần sinh lịch sau sẽ tạo lại đúng buổi đó.
        lesson.Status = SessionRecordingStatus.Discarded;
        lesson.Cancelreason = reason;
        lesson.Updatedat = TimeZoneHelper.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    // ── Điểm danh ────────────────────────────────────────────────────────────

    public async Task<RecorderLessonResponse> SetAttendanceAsync(
        Guid lessonId, string tutorId, RecorderAttendanceRequest request, CancellationToken ct = default)
    {
        if (!RecorderAttendance.All.Contains(request.Status))
            throw new RecorderNotReadyException("Trạng thái điểm danh không hợp lệ.");
        if (request.Reason != null && !RecorderAbsenceReason.All.Contains(request.Reason))
            throw new RecorderNotReadyException("Lý do không hợp lệ.");
        var note = Clean(request.Note);
        if (note is { Length: > MaxAttendanceNoteLength })
            throw new RecorderNotReadyException($"Ghi chú tối đa {MaxAttendanceNoteLength} ký tự.");

        var lesson = await LoadLessonAsync(lessonId, tutorId, ct);
        if (lesson.Status == SessionRecordingStatus.Discarded)
            throw new RecorderNotReadyException("Buổi đã huỷ, không điểm danh được.");

        var now = TimeZoneHelper.UtcNow;
        var started = lesson.Startedat != null || (lesson.Scheduledstart is DateTime st && st <= now);
        if (!started)
            throw new RecorderNotReadyException("Buổi chưa diễn ra, chưa điểm danh được.");
        if (RecorderLessonRules.HasRecording(lesson) && request.Status == RecorderAttendance.Absent)
            throw new RecorderNotReadyException("Buổi đã có bản ghi nên luôn tính là có mặt.");

        var absent = request.Status == RecorderAttendance.Absent;
        lesson.Attendance = request.Status;
        lesson.Absencereason = absent ? request.Reason : null;
        lesson.Attendancenote = note;
        lesson.Attendanceat = now;
        lesson.Updatedat = now;
        await db.SaveChangesAsync(ct);
        return await BuildLessonResponseAsync(lesson, ct);
    }

    // ── Dời buổi ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Dời một buổi chưa ghi. "this": buổi gốc chuyển discarded (cancel_reason = moved, giữ dòng để
    /// job sinh lịch không tạo lại) và thêm buổi mới trỏ về buổi gốc. "following": đổi khung giờ hằng
    /// tuần sinh ra buổi này, sinh lại các buổi chưa ghi từ ngày của buổi này trở đi.
    /// </summary>
    public async Task<RecorderLessonResponse> MoveLessonAsync(
        Guid lessonId, string tutorId, RecorderMoveLessonRequest request, CancellationToken ct = default)
    {
        if (request.ScheduledStart is not DateTime rs || request.ScheduledEnd is not DateTime re)
            throw new RecorderNotReadyException("Thiếu giờ bắt đầu hoặc giờ kết thúc.");
        if (request.Scope is not (RecorderMoveScope.This or RecorderMoveScope.Following))
            throw new RecorderNotReadyException("Phạm vi dời không hợp lệ.");
        // Lịch tính theo phút: bỏ giây để khớp với buổi sinh từ thời khoá biểu.
        var newStart = TruncateToMinute(ToUtc(rs));
        var newEnd = TruncateToMinute(ToUtc(re));
        if (newEnd <= newStart)
            throw new RecorderNotReadyException("Giờ kết thúc phải sau giờ bắt đầu.");
        if (newEnd - newStart > MaxLessonLength)
            throw new RecorderNotReadyException("Một buổi học tối đa 12 giờ.");

        var lesson = await LoadLessonAsync(lessonId, tutorId, ct);
        if (lesson.Status != SessionRecordingStatus.Scheduled)
            throw new RecorderNotReadyException("Chỉ dời được buổi chưa ghi âm.");
        var now = TimeZoneHelper.UtcNow;
        if (lesson.Scheduledstart is not DateTime originalStart || originalStart <= now)
            throw new RecorderNotReadyException("Chỉ dời được buổi chưa bắt đầu.");
        if (newStart <= now)
            throw new RecorderNotReadyException("Giờ mới phải sau thời điểm hiện tại.");
        if (lesson.Studentid is not Guid studentId)
            throw new RecorderNotReadyException("Buổi có booking chỉ dời được qua đề xuất đổi lịch.");

        return request.Scope == RecorderMoveScope.This
            ? await MoveThisAsync(lesson, studentId, newStart, newEnd, ct)
            : await MoveFollowingAsync(lesson, studentId, originalStart, newStart, newEnd, ct);
    }

    private async Task<RecorderLessonResponse> MoveThisAsync(
        RecorderLesson lesson, Guid studentId, DateTime newStart, DateTime newEnd, CancellationToken ct)
    {
        await EnsureNoOverlapAsync(lesson.Tutorid, newStart, newEnd, [lesson.Lessonid], ct);

        // Unique index (student_id, scheduled_start) tính cả dòng đã huỷ: dùng lại dòng đó nếu nó chưa từng ghi.
        var sameSlot = await db.RecorderLessons.FirstOrDefaultAsync(
            l => l.Studentid == studentId && l.Scheduledstart == newStart && l.Lessonid != lesson.Lessonid, ct);
        if (sameSlot != null && !IsRevivable(sameSlot))
            throw new RecorderConflictException("Giờ này trùng một buổi khác của học sinh. Chọn giờ khác.");

        var now = TimeZoneHelper.UtcNow;
        lesson.Status = SessionRecordingStatus.Discarded;
        lesson.Cancelreason = RecorderCancelReason.Moved;
        lesson.Updatedat = now;

        RecorderLesson moved;
        if (sameSlot != null)
        {
            moved = sameSlot;
            Revive(moved, newEnd, lesson.Subject, now);
            // Dời về đúng buổi gốc: không còn là buổi "được dời" nữa.
            moved.Movedfromlessonid = lesson.Movedfromlessonid == moved.Lessonid ? null : lesson.Lessonid;
        }
        else
        {
            moved = new RecorderLesson
            {
                Lessonid = Guid.NewGuid(),
                Tutorid = lesson.Tutorid,
                Studentid = studentId,
                Scheduledstart = newStart,
                Scheduledend = newEnd,
                Subject = lesson.Subject,
                Status = SessionRecordingStatus.Scheduled,
                Aistatus = RecorderAiStatus.None,
                Movedfromlessonid = lesson.Lessonid,
                Createdat = now,
                Updatedat = now
            };
            db.RecorderLessons.Add(moved);
        }
        await db.SaveChangesAsync(ct);
        return await BuildLessonResponseAsync(moved, ct);
    }

    private async Task<RecorderLessonResponse> MoveFollowingAsync(
        RecorderLesson lesson, Guid studentId, DateTime originalStart, DateTime newStart, DateTime newEnd,
        CancellationToken ct)
    {
        var student = await LoadStudentAsync(studentId, lesson.Tutorid, ct);
        var slots = ParseSchedule(student.Schedule);

        // Buổi đã dời lẻ trước đó: tìm khung theo giờ của buổi gốc.
        var matchStart = originalStart;
        if (lesson.Movedfromlessonid is Guid sourceId)
        {
            var sourceStart = await db.RecorderLessons.Where(l => l.Lessonid == sourceId)
                .Select(l => l.Scheduledstart).FirstOrDefaultAsync(ct);
            if (sourceStart is DateTime ss) matchStart = ss;
        }
        var matchVn = TimeZoneHelper.ToVietnamTime(matchStart);
        var matchHm = matchVn.ToString("HH:mm");
        var slotIndex = slots.FindIndex(x => x.DayOfWeek == VnDayOfWeek(matchVn) && x.Start == matchHm);
        if (slotIndex < 0)
            throw new RecorderNotReadyException("Buổi này không thuộc lịch hằng tuần. Hãy chọn dời chỉ buổi này.");

        var newStartVn = TimeZoneHelper.ToVietnamTime(newStart);
        var newEndVn = TimeZoneHelper.ToVietnamTime(newEnd);
        if (DateOnly.FromDateTime(newEndVn) != DateOnly.FromDateTime(newStartVn))
            throw new RecorderNotReadyException("Buổi học phải kết thúc trong cùng ngày.");

        // Từ ngày của buổi này (hoặc ngày mới nếu dời lên sớm hơn) trở đi; buổi trước đó giữ nguyên.
        var cutoffDay = DateOnly.FromDateTime(TimeZoneHelper.ToVietnamTime(originalStart));
        var newDay = DateOnly.FromDateTime(newStartVn);
        if (newDay < cutoffDay) cutoffDay = newDay;

        var newSlots = slots.Select((x, i) => i != slotIndex ? x : new RecorderScheduleSlot
        {
            DayOfWeek = VnDayOfWeek(newStartVn),
            Start = newStartVn.ToString("HH:mm"),
            End = newEndVn.ToString("HH:mm"),
            From = cutoffDay
        }).ToList();

        try
        {
            await ValidateScheduleAsync(lesson.Tutorid, studentId, newSlots, cutoffDay, student.Scheduleuntil, ct);
        }
        catch (RecorderNotReadyException ex)
        {
            throw new RecorderConflictException(ex.Message);
        }

        var now = TimeZoneHelper.UtcNow;
        var cutoffUtc = VnToUtc(cutoffDay, TimeOnly.MinValue);
        if (cutoffUtc < now) cutoffUtc = now;
        // Buổi đã dời lẻ (moved_from) sau ngày này là quyết định riêng của gia sư: giữ lại.
        var lessonId = lesson.Lessonid;
        var stale = await db.RecorderLessons
            .Where(l => l.Studentid == studentId
                && l.Status == SessionRecordingStatus.Scheduled
                && ((l.Scheduledstart >= cutoffUtc && l.Movedfromlessonid == null) || l.Lessonid == lessonId))
            .ToListAsync(ct);
        var staleIds = stale.Select(l => l.Lessonid).ToHashSet();
        await EnsureNoOverlapAsync(lesson.Tutorid, newStart, newEnd, staleIds, ct);

        var sameSlot = await db.RecorderLessons.FirstOrDefaultAsync(
            l => l.Studentid == studentId && l.Scheduledstart == newStart && !staleIds.Contains(l.Lessonid), ct);
        if (sameSlot != null && !IsRevivable(sameSlot))
            throw new RecorderConflictException("Giờ này trùng một buổi khác của học sinh. Chọn giờ khác.");

        db.RecorderLessons.RemoveRange(stale);
        student.Schedule = JsonSerializer.Serialize(
            newSlots.OrderBy(x => x.DayOfWeek).ThenBy(x => x.Start).ToList(), ScheduleJson);
        student.Updatedat = now;
        await db.SaveChangesAsync(ct);

        var until = now.AddDays(DefaultAheadDays);
        if (newEnd.AddDays(1) > until) until = newEnd.AddDays(1);
        await GenerateForStudentAsync(student, until, ct);

        var result = await db.RecorderLessons.FirstOrDefaultAsync(
            l => l.Studentid == studentId && l.Scheduledstart == newStart, ct);
        if (result == null)
        {
            // Ngoài khoảng ngày của lịch (vd sau ngày kết thúc): vẫn tạo đúng buổi gia sư vừa chọn.
            result = new RecorderLesson
            {
                Lessonid = Guid.NewGuid(),
                Tutorid = lesson.Tutorid,
                Studentid = studentId,
                Scheduledstart = newStart,
                Scheduledend = newEnd,
                Subject = lesson.Subject,
                Status = SessionRecordingStatus.Scheduled,
                Aistatus = RecorderAiStatus.None,
                Createdat = now,
                Updatedat = now
            };
            db.RecorderLessons.Add(result);
            await db.SaveChangesAsync(ct);
        }
        else if (result.Status == SessionRecordingStatus.Discarded)
        {
            Revive(result, newEnd, lesson.Subject, now);
            await db.SaveChangesAsync(ct);
        }
        return await BuildLessonResponseAsync(result, ct);
    }

    /// <summary>Giờ mới không được chồng lên buổi chưa huỷ nào khác của gia sư (409).</summary>
    private async Task EnsureNoOverlapAsync(
        string tutorId, DateTime start, DateTime end, IReadOnlyCollection<Guid> exclude, CancellationToken ct)
    {
        var clashes = await db.RecorderLessons
            .Where(l => l.Tutorid == tutorId
                && l.Status != SessionRecordingStatus.Discarded
                && l.Scheduledstart != null
                && l.Scheduledstart < end
                && (l.Scheduledend > start || l.Scheduledstart >= start))
            .Select(l => new
            {
                l.Lessonid,
                l.Scheduledstart,
                Name = l.Student != null ? l.Student.Fullname
                    : l.ClassSession != null && l.ClassSession.Student != null ? l.ClassSession.Student.Fullname : null
            })
            .ToListAsync(ct);
        var clash = clashes.Where(c => !exclude.Contains(c.Lessonid)).OrderBy(c => c.Scheduledstart).FirstOrDefault();
        if (clash == null) return;
        var at = TimeZoneHelper.ToVietnamTime(clash.Scheduledstart!.Value);
        throw new RecorderConflictException(
            $"Trùng giờ với buổi của {clash.Name ?? "học sinh khác"} lúc {at:HH\\:mm} ngày {at:dd/MM}.");
    }

    /// <summary>Dòng đã huỷ, chưa từng ghi âm: dùng lại được cho buổi mới cùng giờ.</summary>
    private static bool IsRevivable(RecorderLesson l) =>
        l.Status == SessionRecordingStatus.Discarded && l.Storagekey == null && l.Startedat == null;

    private static void Revive(RecorderLesson l, DateTime end, string? subject, DateTime now)
    {
        l.Status = SessionRecordingStatus.Scheduled;
        l.Scheduledend = end;
        l.Subject = subject ?? l.Subject;
        l.Cancelreason = null;
        l.Attendance = null;
        l.Absencereason = null;
        l.Attendancenote = null;
        l.Attendanceat = null;
        l.Remindedat = null;
        l.Updatedat = now;
    }

    private const int MaxAttendanceNoteLength = 300;
    private static readonly TimeSpan MaxLessonLength = TimeSpan.FromHours(12);

    private static DateTime TruncateToMinute(DateTime d) =>
        new(d.Ticks - d.Ticks % TimeSpan.TicksPerMinute, d.Kind);

    private static int VnDayOfWeek(DateTime vn) => vn.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)vn.DayOfWeek;

    private async Task<RecorderLesson> LoadLessonAsync(Guid lessonId, string tutorId, CancellationToken ct) =>
        await db.RecorderLessons.FirstOrDefaultAsync(l => l.Lessonid == lessonId && l.Tutorid == tutorId, ct)
        ?? throw new RecorderNotFoundException("Không tìm thấy buổi học.");

    private async Task<RecorderLessonResponse> BuildLessonResponseAsync(RecorderLesson l, CancellationToken ct)
    {
        string? name = null;
        short? grade = null;
        if (l.Studentid is Guid sid)
        {
            var s = await db.RecorderStudents.Where(x => x.Studentid == sid)
                .Select(x => new { x.Fullname, x.Grade }).FirstOrDefaultAsync(ct);
            name = s?.Fullname;
            grade = s?.Grade;
        }
        else if (l.Classsessionid is int cs)
        {
            name = await db.ClassSessions.Where(x => x.Classsessionid == cs)
                .Select(x => x.Student != null ? x.Student.Fullname : null).FirstOrDefaultAsync(ct);
        }
        DateTime? movedFromStart = null;
        if (l.Movedfromlessonid is Guid mf)
            movedFromStart = await db.RecorderLessons.Where(x => x.Lessonid == mf)
                .Select(x => x.Scheduledstart).FirstOrDefaultAsync(ct);
        return ToResponse(l, name, grade, movedFromStart);
    }

    // ── Thời khoá biểu ───────────────────────────────────────────────────────

    /// <summary>Đổi lịch ngay → sinh sẵn 8 tuần; tab Lịch xem xa hơn thì sinh thêm tới đó.</summary>
    private const int DefaultAheadDays = 56;
    private const int GenerateAheadDays = 190;

    private static readonly JsonSerializerOptions ScheduleJson = new(JsonSerializerDefaults.Web);

    internal static List<RecorderScheduleSlot> ParseSchedule(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            return JsonSerializer.Deserialize<List<RecorderScheduleSlot>>(json, ScheduleJson) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    /// <summary>Lịch lặp tối đa bao nhiêu tháng (app cũng giới hạn như vậy).</summary>
    private const int MaxScheduleMonths = 6;

    private static readonly string[] DayNames = ["Thứ 2", "Thứ 3", "Thứ 4", "Thứ 5", "Thứ 6", "Thứ 7", "Chủ nhật"];

    /// <summary>Khoảng ngày của lịch: kết thúc không trước ngày bắt đầu, tối đa [MaxScheduleMonths] tháng.</summary>
    private static void ValidateScheduleRange(DateOnly? from, DateOnly? until)
    {
        if (until is not DateOnly u) return;
        var startDay = from ?? DateOnly.FromDateTime(TimeZoneHelper.ToVietnamTime(TimeZoneHelper.UtcNow));
        if (u < startDay)
            throw new RecorderNotReadyException("Ngày kết thúc phải sau ngày bắt đầu.");
        if (u > startDay.AddMonths(MaxScheduleMonths))
            throw new RecorderNotReadyException($"Lịch học tối đa {MaxScheduleMonths} tháng — gia hạn sau bằng cách sửa ngày.");
    }

    /// <summary>
    /// Kiểm tra lịch hằng tuần: giờ hợp lệ, không trùng giờ trong chính lịch này, và không trùng
    /// giờ với lịch của học sinh khác (còn hoạt động) của cùng gia sư trong khoảng ngày giao nhau.
    /// </summary>
    private async Task ValidateScheduleAsync(
        string tutorId, Guid? studentId, List<RecorderScheduleSlot> slots, DateOnly? from, DateOnly? until,
        CancellationToken ct)
    {
        ValidateScheduleRange(from, until);
        if (slots.Count == 0) return;

        var parsed = new List<(int Day, TimeOnly Start, TimeOnly End)>();
        foreach (var slot in slots)
        {
            if (!TryParseTime(slot.Start, out var a) || !TryParseTime(slot.End, out var b) || b <= a)
                throw new RecorderNotReadyException("Giờ kết thúc phải sau giờ bắt đầu.");
            parsed.Add((slot.DayOfWeek, a, b));
        }

        for (var i = 0; i < parsed.Count; i++)
            for (var j = i + 1; j < parsed.Count; j++)
                if (parsed[i].Day == parsed[j].Day
                    && parsed[i].Start < parsed[j].End && parsed[j].Start < parsed[i].End)
                    throw new RecorderNotReadyException(
                        $"Lịch bị trùng giờ: {DayNames[parsed[i].Day - 1]} {parsed[i].Start:HH\\:mm}–{parsed[i].End:HH\\:mm} và {parsed[j].Start:HH\\:mm}–{parsed[j].End:HH\\:mm}.");

        var todayVn = DateOnly.FromDateTime(TimeZoneHelper.ToVietnamTime(TimeZoneHelper.UtcNow));
        var myFrom = from ?? todayVn;
        var myUntil = until ?? DateOnly.MaxValue;

        var others = await db.RecorderStudents
            .Where(o => o.Tutorid == tutorId && o.Archivedat == null && o.Schedule != null
                && (studentId == null || o.Studentid != studentId))
            .Select(o => new { o.Fullname, o.Schedule, o.Schedulefrom, o.Scheduleuntil })
            .ToListAsync(ct);

        foreach (var o in others)
        {
            var oFrom = o.Schedulefrom ?? DateOnly.MinValue;
            var oUntil = o.Scheduleuntil ?? DateOnly.MaxValue;
            // Lịch của học sinh kia đã kết thúc hoặc không giao khoảng ngày → không trùng.
            if (oUntil < todayVn || oUntil < myFrom || myUntil < oFrom) continue;

            foreach (var os in ParseSchedule(o.Schedule))
            {
                if (!TryParseTime(os.Start, out var oa) || !TryParseTime(os.End, out var ob)) continue;
                foreach (var (day, a, b) in parsed)
                {
                    if (day == os.DayOfWeek && a < ob && oa < b)
                        throw new RecorderNotReadyException(
                            $"Trùng lịch với học sinh {o.Fullname}: {DayNames[day - 1]} {oa:HH\\:mm}–{ob:HH\\:mm}. Đổi giờ hoặc ngày học.");
                }
            }
        }
    }

    /// <summary>
    /// Lưu lịch mới, bỏ các buổi CHƯA ghi từ hôm nay trở đi của lịch cũ rồi sinh lại.
    /// Buổi đã ghi / đã gửi báo cáo không bao giờ bị đụng.
    /// </summary>
    private async Task ReplaceScheduleAsync(
        RecorderStudent s, List<RecorderScheduleSlot> slots, DateOnly? from, DateOnly? until, CancellationToken ct)
    {
        foreach (var slot in slots)
        {
            if (!TryParseTime(slot.Start, out var a) || !TryParseTime(slot.End, out var b) || b <= a)
                throw new RecorderNotReadyException("Giờ kết thúc phải sau giờ bắt đầu.");
        }

        var todayVn = DateOnly.FromDateTime(TimeZoneHelper.ToVietnamTime(TimeZoneHelper.UtcNow));
        var startDay = from ?? todayVn;
        var fromUtc = VnToUtc(todayVn, TimeOnly.MinValue);

        var stale = await db.RecorderLessons
            .Where(l => l.Studentid == s.Studentid
                && l.Status == SessionRecordingStatus.Scheduled
                && l.Scheduledstart >= fromUtc)
            .ToListAsync(ct);
        db.RecorderLessons.RemoveRange(stale);

        s.Schedule = slots.Count == 0 ? null : JsonSerializer.Serialize(
            slots.OrderBy(x => x.DayOfWeek).ThenBy(x => x.Start).ToList(), ScheduleJson);
        s.Schedulefrom = slots.Count == 0 ? null : startDay;
        s.Scheduleuntil = slots.Count == 0 ? null : until;
        s.Updatedat = TimeZoneHelper.UtcNow;
        await db.SaveChangesAsync(ct);

        if (slots.Count > 0)
            await GenerateForStudentAsync(s, TimeZoneHelper.UtcNow.AddDays(DefaultAheadDays), ct);
    }

    private async Task EnsureGeneratedAsync(string tutorId, DateTime untilUtc, CancellationToken ct)
    {
        var students = await db.RecorderStudents
            .Where(s => s.Tutorid == tutorId && s.Archivedat == null && s.Schedule != null)
            .ToListAsync(ct);
        foreach (var s in students)
            await GenerateForStudentAsync(s, untilUtc, ct);
    }

    /// <summary>Tạo các buổi 'scheduled' còn thiếu từ ngày áp dụng lịch tới <paramref name="untilUtc"/>.</summary>
    private async Task GenerateForStudentAsync(RecorderStudent s, DateTime untilUtc, CancellationToken ct)
    {
        var slots = ParseSchedule(s.Schedule);
        if (slots.Count == 0 || s.Schedulefrom is not DateOnly scheduleFrom) return;

        // Không sinh buổi trong quá khứ: lịch đặt hôm nay thì bắt đầu từ hôm nay.
        var todayVn = DateOnly.FromDateTime(TimeZoneHelper.ToVietnamTime(TimeZoneHelper.UtcNow));
        var fromDay = scheduleFrom > todayVn ? scheduleFrom : todayVn;

        var untilDay = DateOnly.FromDateTime(TimeZoneHelper.ToVietnamTime(untilUtc));
        if (s.Scheduleuntil is DateOnly end && end < untilDay) untilDay = end;
        if (untilDay < fromDay) return;

        var fromUtc = VnToUtc(fromDay, TimeOnly.MinValue);
        var existing = (await db.RecorderLessons
                .Where(l => l.Studentid == s.Studentid && l.Scheduledstart >= fromUtc)
                .Select(l => l.Scheduledstart)
                .ToListAsync(ct))
            .Where(d => d.HasValue).Select(d => d!.Value).ToHashSet();

        var now = TimeZoneHelper.UtcNow;
        var added = 0;
        for (var day = fromDay; day <= untilDay; day = day.AddDays(1))
        {
            var dow = day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
            foreach (var slot in slots.Where(x => x.DayOfWeek == dow && (x.From == null || x.From <= day)))
            {
                if (!TryParseTime(slot.Start, out var st) || !TryParseTime(slot.End, out var en)) continue;
                var startUtc = VnToUtc(day, st);
                if (existing.Contains(startUtc)) continue;
                db.RecorderLessons.Add(new RecorderLesson
                {
                    Lessonid = Guid.NewGuid(),
                    Tutorid = s.Tutorid,
                    Studentid = s.Studentid,
                    Scheduledstart = startUtc,
                    Scheduledend = VnToUtc(day, en),
                    Subject = s.Subject,
                    Status = SessionRecordingStatus.Scheduled,
                    Aistatus = RecorderAiStatus.None,
                    Createdat = now,
                    Updatedat = now
                });
                existing.Add(startUtc);
                added++;
            }
        }

        if (added == 0) return;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Hai request cùng sinh lịch một lúc: unique index chặn bản trùng. Bỏ phần
            // chưa lưu của lượt này — lượt kia đã sinh đủ.
            foreach (var e in db.RecorderLessons.Local.Where(l => l.Studentid == s.Studentid).ToList())
            {
                var entry = db.RecorderLessons.Entry(e);
                if (entry.State == EntityState.Added) entry.State = EntityState.Detached;
            }
        }
    }

    private static bool TryParseTime(string? hhmm, out TimeOnly t) =>
        TimeOnly.TryParseExact(hhmm, "HH:mm", out t);

    private static DateTime VnToUtc(DateOnly day, TimeOnly time) =>
        TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(day.ToDateTime(time), DateTimeKind.Unspecified),
            TimeZoneHelper.VietnamTimeZone);

    // ── nội bộ ────────────────────────────────────────────────────────────────

    private async Task<RecorderStudent> LoadStudentAsync(Guid studentId, string tutorId, CancellationToken ct) =>
        await db.RecorderStudents.FirstOrDefaultAsync(
            s => s.Studentid == studentId && s.Tutorid == tutorId && s.Archivedat == null, ct)
        ?? throw new RecorderNotFoundException("Không tìm thấy học sinh.");

    /// <summary>
    /// Ghi nhật ký đồng ý (recorder.consent_events) — bằng chứng gia sư xác nhận phụ huynh
    /// đã đồng ý nội dung ghi âm phiên bản nào, lúc nào. Lưu sau khi học sinh đã có trong DB (FK).
    /// </summary>
    private async Task LogConsentChangeAsync(RecorderStudent s, string? action, DateTime now, CancellationToken ct)
    {
        if (action == null) return;
        db.RecorderConsentEvents.Add(new RecorderConsentEvent
        {
            Eventid = Guid.NewGuid(),
            Studentid = s.Studentid,
            Action = action,
            Method = RecorderConsentMethod.Tutor,
            Consentversion = s.Consentversion,
            Createdat = now
        });
        await db.SaveChangesAsync(ct);
    }

    /// <returns>Hành động đồng ý cần ghi nhật ký (granted/withdrawn) hoặc null nếu không đổi.</returns>
    private static string? Apply(RecorderStudent s, RecorderStudentRequest r, DateTime now)
    {
        s.Fullname = r.FullName.Trim();
        s.Grade = r.Grade;
        s.Subject = Clean(r.Subject);
        s.Parentname = Clean(r.ParentName);
        s.Parentphone = NormalizePhone(r.ParentPhone);
        s.Note = Clean(r.Note);
        s.Updatedat = now;

        // Gia sư chỉ nâng được lên tutor_confirmed; không hạ parent_confirmed/declined
        // (hai trạng thái đó do phụ huynh tự quyết qua ZNS).
        var version = string.IsNullOrWhiteSpace(r.ConsentVersion) ? RecorderConsentText.LegacyVersion : r.ConsentVersion.Trim();
        if (r.ParentConsent && s.Consentstatus == RecorderConsentStatus.Unknown)
        {
            s.Consentstatus = RecorderConsentStatus.TutorConfirmed;
            s.Consentat = now;
            s.Consentversion = version;
            return RecorderConsentAction.Granted;
        }
        if (r.ParentConsent && s.Consentstatus == RecorderConsentStatus.TutorConfirmed
            && !string.Equals(s.Consentversion, version, StringComparison.Ordinal))
        {
            // Phụ huynh đồng ý lại theo nội dung phiên bản mới.
            s.Consentat = now;
            s.Consentversion = version;
            return RecorderConsentAction.Granted;
        }
        if (!r.ParentConsent && s.Consentstatus == RecorderConsentStatus.TutorConfirmed)
        {
            s.Consentstatus = RecorderConsentStatus.Unknown;
            s.Consentat = null;
            return RecorderConsentAction.Withdrawn;
        }
        return null;
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>0… / 84… → +84… để một số điện thoại chỉ có một cách viết (cùng dạng với users.phone).</summary>
    private static string? NormalizePhone(string? phone) => PhoneNumberHelper.ToE164(phone);

    private static DateTime ToUtc(DateTime d) => d.Kind switch
    {
        DateTimeKind.Utc => d,
        DateTimeKind.Local => d.ToUniversalTime(),
        _ => DateTime.SpecifyKind(d, DateTimeKind.Utc)
    };

    private static RecorderStudentResponse ToResponse(
        RecorderStudent s, int lessonCount, DateTime? lastLessonAt,
        RecorderParent? parent = null, DateTime? inviteExpiresAt = null)
    {
        var r = ToBaseResponse(s, lessonCount, lastLessonAt);
        if (s.Parentid != null && parent != null)
        {
            r.ParentLinkStatus = parent.Isfollower ? RecorderParentLinkStatus.Linked : RecorderParentLinkStatus.Unfollowed;
            r.ParentLinkedAt = s.Parentlinkedat;
            r.ParentZaloName = parent.Displayname;
        }
        else if (inviteExpiresAt != null && inviteExpiresAt > TimeZoneHelper.UtcNow)
        {
            r.ParentLinkStatus = RecorderParentLinkStatus.Invited;
            r.InviteExpiresAt = inviteExpiresAt;
        }
        return r;
    }

    private static RecorderStudentResponse ToBaseResponse(RecorderStudent s, int lessonCount, DateTime? lastLessonAt) => new()
    {
        StudentId = s.Studentid,
        FullName = s.Fullname,
        Grade = s.Grade,
        Subject = s.Subject,
        ParentName = s.Parentname,
        ParentPhone = s.Parentphone,
        ConsentStatus = s.Consentstatus,
        ConsentVersion = s.Consentversion,
        ConsentAt = s.Consentat,
        Note = s.Note,
        Schedule = ParseSchedule(s.Schedule),
        ScheduleFrom = s.Schedulefrom,
        ScheduleUntil = s.Scheduleuntil,
        LessonCount = lessonCount,
        LastLessonAt = lastLessonAt,
        CreatedAt = s.Createdat
    };

    internal static RecorderLessonResponse ToResponse(
        RecorderLesson l, string? studentName, short? grade, DateTime? movedFromStart = null)
    {
        var (attendance, source, absenceReason) = RecorderLessonRules.AttendanceOf(l);
        return new RecorderLessonResponse
        {
        LessonId = l.Lessonid,
        StudentId = l.Studentid,
        ClassSessionId = l.Classsessionid,
        StudentName = studentName ?? "Học sinh",
        Grade = grade,
        Subject = l.Subject,
        ScheduledStart = l.Scheduledstart,
        ScheduledEnd = l.Scheduledend,
        Status = l.Status,
        AiStatus = l.Aistatus,
        DurationSec = l.Durationsec,
        StartedAt = l.Startedat,
        ApprovedAt = l.Approvedat,
        DeliveryChannel = l.Deliverychannel,
        DeliveryStatus = l.Deliverystatus,
        Attendance = attendance,
        AttendanceSource = source,
        AbsenceReason = absenceReason,
        MovedFromStart = movedFromStart,
        CancelReason = l.Cancelreason
        };
    }
}
