using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MV.ApplicationLayer.BackgroundJobs;
using MV.ApplicationLayer.Services;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO.RequestModel;
using MV.DomainLayer.DTO.ResponseModel;
using MV.DomainLayer.Entities;
using MV.DomainLayer.Exceptions;
using MV.DomainLayer.Helpers;
using MV.InfrastructureLayer.DBContext;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>Phase 1 app ghi âm: điểm danh, dời / huỷ buổi, nhật ký, cài đặt, nhắc giờ, ghi âm theo tuần.</summary>
public class RecorderPhase1ServiceTests
{
    private const string Tutor = "tutor-1";

    // ── Điểm danh ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Attendance_FutureLesson_IsRejected()
    {
        await using var db = CreateContext();
        var s = AddStudent(db, "An");
        var l = AddLesson(db, s, TimeZoneHelper.UtcNow.AddHours(3));
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<RecorderNotReadyException>(() =>
            Service(db).SetAttendanceAsync(l.Lessonid, Tutor, new RecorderAttendanceRequest { Status = "absent", Reason = "pupil_absent" }));
    }

    [Fact]
    public async Task Attendance_PastLesson_AbsentWithReason()
    {
        await using var db = CreateContext();
        var s = AddStudent(db, "An");
        var l = AddLesson(db, s, TimeZoneHelper.UtcNow.AddHours(-3));
        await db.SaveChangesAsync();

        var r = await Service(db).SetAttendanceAsync(l.Lessonid, Tutor,
            new RecorderAttendanceRequest { Status = "absent", Reason = "battery", Note = "  hết pin  " });

        Assert.Equal("absent", r.Attendance);
        Assert.Equal("tutor", r.AttendanceSource);
        Assert.Equal("battery", r.AbsenceReason);
        Assert.Equal("hết pin", (await db.RecorderLessons.SingleAsync()).Attendancenote);
    }

    [Fact]
    public async Task Attendance_LessonWithRecording_IsAlwaysPresent()
    {
        await using var db = CreateContext();
        var s = AddStudent(db, "An");
        var l = AddLesson(db, s, TimeZoneHelper.UtcNow.AddHours(-3));
        l.Status = SessionRecordingStatus.AwaitingApproval;
        l.Storagekey = "app/x/";
        l.Startedat = TimeZoneHelper.UtcNow.AddHours(-3);
        await db.SaveChangesAsync();
        var service = Service(db);

        await Assert.ThrowsAsync<RecorderNotReadyException>(() =>
            service.SetAttendanceAsync(l.Lessonid, Tutor, new RecorderAttendanceRequest { Status = "absent" }));
        var r = await service.SetAttendanceAsync(l.Lessonid, Tutor, new RecorderAttendanceRequest { Status = "present", Reason = "other" });

        Assert.Equal("present", r.Attendance);
        Assert.Equal("recording", r.AttendanceSource);
        Assert.Null(r.AbsenceReason);
    }

    [Fact]
    public async Task Attendance_OtherTutorsLesson_NotFound_AndLongNoteRejected()
    {
        await using var db = CreateContext();
        var s = AddStudent(db, "An");
        var l = AddLesson(db, s, TimeZoneHelper.UtcNow.AddHours(-3));
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<RecorderNotFoundException>(() =>
            Service(db).SetAttendanceAsync(l.Lessonid, "tutor-other", new RecorderAttendanceRequest { Status = "present" }));
        await Assert.ThrowsAsync<RecorderNotReadyException>(() =>
            Service(db).SetAttendanceAsync(l.Lessonid, Tutor, new RecorderAttendanceRequest { Status = "present", Note = new string('a', 301) }));
        await Assert.ThrowsAsync<RecorderNotReadyException>(() =>
            Service(db).SetAttendanceAsync(l.Lessonid, Tutor, new RecorderAttendanceRequest { Status = "late" }));
    }

    // ── Huỷ buổi ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Delete_StoresReason_AndRejectsUnknownReason()
    {
        await using var db = CreateContext();
        var s = AddStudent(db, "An");
        var l = AddLesson(db, s, TimeZoneHelper.UtcNow.AddDays(2));
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<RecorderNotReadyException>(() => Service(db).DeleteLessonAsync(l.Lessonid, Tutor, "moved"));
        await Service(db).DeleteLessonAsync(l.Lessonid, Tutor, "pupil_absent");

        var row = await db.RecorderLessons.SingleAsync();
        Assert.Equal(SessionRecordingStatus.Discarded, row.Status);
        Assert.Equal("pupil_absent", row.Cancelreason);
    }

    // ── Dời buổi ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task MoveThis_DiscardsOriginal_CreatesMovedLesson_GeneratorDoesNotRecreateSlot()
    {
        await using var db = CreateContext();
        var service = Service(db);
        var student = await CreateScheduledStudentAsync(service, "An", dayOfWeek: 1, "18:00", "19:30");
        var target = await FutureLessonAsync(db, student, minDaysAhead: 8);
        var originalStart = target.Scheduledstart!.Value;
        var countBefore = await db.RecorderLessons.CountAsync();

        var newStart = originalStart.AddDays(1).AddHours(1);
        var moved = await service.MoveLessonAsync(target.Lessonid, Tutor, new RecorderMoveLessonRequest
        {
            ScheduledStart = DateTime.SpecifyKind(newStart, DateTimeKind.Utc),
            ScheduledEnd = DateTime.SpecifyKind(newStart.AddMinutes(90), DateTimeKind.Utc),
            Scope = "this"
        });

        Assert.Equal(newStart, moved.ScheduledStart);
        Assert.Equal(originalStart, moved.MovedFromStart);
        var original = await db.RecorderLessons.SingleAsync(l => l.Lessonid == target.Lessonid);
        Assert.Equal(SessionRecordingStatus.Discarded, original.Status);
        Assert.Equal(RecorderCancelReason.Moved, original.Cancelreason);

        // Mở tab Lịch: không sinh lại buổi ở khung cũ.
        var listed = await service.ListLessonsAsync(Tutor, null, TimeZoneHelper.UtcNow.AddDays(50), null);
        Assert.DoesNotContain(listed, l => l.ScheduledStart == originalStart);
        Assert.Contains(listed, l => l.LessonId == moved.LessonId && l.MovedFromStart == originalStart);
        Assert.Equal(countBefore + 1, await db.RecorderLessons.CountAsync());
    }

    [Fact]
    public async Task MoveThis_OverlapWithAnotherStudent_Is409()
    {
        await using var db = CreateContext();
        var service = Service(db);
        var a = await CreateScheduledStudentAsync(service, "An", dayOfWeek: 1, "18:00", "19:30");
        var target = await FutureLessonAsync(db, a, minDaysAhead: 8);
        var b = AddStudent(db, "Bảo");
        var clashStart = target.Scheduledstart!.Value.AddDays(1);
        var other = AddLesson(db, b, clashStart);
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<RecorderConflictException>(() => service.MoveLessonAsync(target.Lessonid, Tutor,
            new RecorderMoveLessonRequest
            {
                ScheduledStart = DateTime.SpecifyKind(clashStart.AddMinutes(30), DateTimeKind.Utc),
                ScheduledEnd = DateTime.SpecifyKind(clashStart.AddMinutes(120), DateTimeKind.Utc),
                Scope = "this"
            }));
        Assert.Contains("Bảo", ex.Message);
        Assert.Equal(SessionRecordingStatus.Scheduled, (await db.RecorderLessons.SingleAsync(l => l.Lessonid == target.Lessonid)).Status);
    }

    [Fact]
    public async Task Move_PastOrRecordedLesson_IsRejected()
    {
        await using var db = CreateContext();
        var s = AddStudent(db, "An");
        var past = AddLesson(db, s, TimeZoneHelper.UtcNow.AddHours(-2));
        await db.SaveChangesAsync();
        var future = TimeZoneHelper.UtcNow.AddDays(3);

        await Assert.ThrowsAsync<RecorderNotReadyException>(() => Service(db).MoveLessonAsync(past.Lessonid, Tutor,
            new RecorderMoveLessonRequest { ScheduledStart = future, ScheduledEnd = future.AddHours(1), Scope = "this" }));
    }

    [Fact]
    public async Task MoveFollowing_ChangesSlot_FromThisLessonOn_EarlierLessonsUntouched()
    {
        await using var db = CreateContext();
        var service = Service(db);
        var student = await CreateScheduledStudentAsync(service, "An", dayOfWeek: 1, "18:00", "19:30");
        var target = await FutureLessonAsync(db, student, minDaysAhead: 15);
        var originalStart = target.Scheduledstart!.Value;
        var earlier = await db.RecorderLessons
            .Where(l => l.Studentid == student.StudentId && l.Scheduledstart < originalStart)
            .Select(l => new { l.Lessonid, l.Scheduledstart })
            .ToListAsync();
        Assert.NotEmpty(earlier);

        // Thứ Hai 18:00 → thứ Tư 17:00–18:30 cùng tuần.
        var newStart = originalStart.AddDays(2).AddHours(-1);
        var result = await service.MoveLessonAsync(target.Lessonid, Tutor, new RecorderMoveLessonRequest
        {
            ScheduledStart = DateTime.SpecifyKind(newStart, DateTimeKind.Utc),
            ScheduledEnd = DateTime.SpecifyKind(newStart.AddMinutes(90), DateTimeKind.Utc),
            Scope = "following"
        });

        Assert.Equal(newStart, result.ScheduledStart);
        Assert.Null(result.MovedFromStart);

        // Xem lịch xa hơn: generator chạy lại theo lịch mới.
        await service.ListLessonsAsync(Tutor, null, TimeZoneHelper.UtcNow.AddDays(60), null);
        var all = await db.RecorderLessons.Where(l => l.Studentid == student.StudentId).ToListAsync();

        foreach (var e in earlier)
            Assert.Contains(all, l => l.Lessonid == e.Lessonid && l.Scheduledstart == e.Scheduledstart
                && l.Status == SessionRecordingStatus.Scheduled);
        Assert.DoesNotContain(all, l => l.Lessonid == target.Lessonid);

        var cutoff = VnDate(originalStart);
        var before = all.Where(l => VnDate(l.Scheduledstart!.Value) < cutoff).ToList();
        var after = all.Where(l => VnDate(l.Scheduledstart!.Value) >= cutoff).ToList();
        Assert.All(before, l => Assert.Equal(DayOfWeek.Monday, Vn(l.Scheduledstart!.Value).DayOfWeek));
        Assert.True(after.Count >= 3);
        Assert.All(after, l =>
        {
            Assert.Equal(DayOfWeek.Wednesday, Vn(l.Scheduledstart!.Value).DayOfWeek);
            Assert.Equal(new TimeOnly(17, 0), TimeOnly.FromDateTime(Vn(l.Scheduledstart!.Value)));
        });

        var slot = Assert.Single((await service.GetStudentAsync(student.StudentId, Tutor)).Schedule);
        Assert.Equal(3, slot.DayOfWeek);
        Assert.Equal("17:00", slot.Start);
        Assert.Equal(cutoff, slot.From);
    }

    [Fact]
    public async Task MoveFollowing_OverlapWithAnotherLesson_Is409_NothingChanged()
    {
        await using var db = CreateContext();
        var service = Service(db);
        var a = await CreateScheduledStudentAsync(service, "An", dayOfWeek: 1, "18:00", "19:30");
        var target = await FutureLessonAsync(db, a, minDaysAhead: 8);
        var b = AddStudent(db, "Bảo");
        var clashStart = target.Scheduledstart!.Value.AddDays(1);
        AddLesson(db, b, clashStart);
        await db.SaveChangesAsync();
        var countBefore = await db.RecorderLessons.CountAsync();

        await Assert.ThrowsAsync<RecorderConflictException>(() => service.MoveLessonAsync(target.Lessonid, Tutor,
            new RecorderMoveLessonRequest
            {
                ScheduledStart = DateTime.SpecifyKind(clashStart.AddMinutes(30), DateTimeKind.Utc),
                ScheduledEnd = DateTime.SpecifyKind(clashStart.AddMinutes(120), DateTimeKind.Utc),
                Scope = "following"
            }));
        Assert.Equal(countBefore, await db.RecorderLessons.CountAsync());
        Assert.Equal(1, Assert.Single((await service.GetStudentAsync(a.StudentId, Tutor)).Schedule).DayOfWeek);
    }

    [Fact]
    public async Task MoveFollowing_ManualLesson_NotInWeeklySlot_IsRejected()
    {
        await using var db = CreateContext();
        var service = Service(db);
        var student = await CreateScheduledStudentAsync(service, "An", dayOfWeek: 1, "18:00", "19:30");
        var start = await FutureLessonAsync(db, student, minDaysAhead: 8);
        var manual = await service.CreateLessonAsync(Tutor, new RecorderLessonCreateRequest
        {
            StudentId = student.StudentId,
            ScheduledStart = start.Scheduledstart!.Value.AddDays(1),
            ScheduledEnd = start.Scheduledstart!.Value.AddDays(1).AddHours(1)
        });
        var to = start.Scheduledstart!.Value.AddDays(2);

        await Assert.ThrowsAsync<RecorderNotReadyException>(() => service.MoveLessonAsync(manual.LessonId, Tutor,
            new RecorderMoveLessonRequest { ScheduledStart = to, ScheduledEnd = to.AddHours(1), Scope = "following" }));
    }

    // ── Nhật ký ──────────────────────────────────────────────────────────────

    [Fact]
    public void Journal_ApprovedBeatsAi_PreviousHomeworkSkipsLessonsWithoutReport()
    {
        var studentId = Guid.NewGuid();
        var t0 = new DateTime(2026, 11, 3, 11, 0, 0);
        var before = Lesson(studentId, t0.AddDays(-7), ai: Draft("Ôn tập", "BT tháng trước", "ghi chú"));

        var approvedEdited = Lesson(studentId, t0, ai: Draft("AI nội dung", "AI bài về nhà", "AI nhận xét",
            "Tự làm đúng", "Đúng sau khi được gợi ý", "Làm sai", "Gia sư làm mẫu"));
        approvedEdited.Approvedat = t0.AddHours(3);
        approvedEdited.Status = SessionRecordingStatus.Sent;
        approvedEdited.Reportcontent = "Nội dung đã sửa";
        approvedEdited.Reporthomework = "Bài 1, 2";
        approvedEdited.Reportnotes = "AI nhận xét";

        var absent = Lesson(studentId, t0.AddDays(3));
        absent.Attendance = RecorderAttendance.Absent;
        absent.Absencereason = RecorderAbsenceReason.PupilAbsent;

        var aiOnly = Lesson(studentId, t0.AddDays(7), ai: Draft("AI buổi 3", "AI BT 3", "AI NX 3"));
        aiOnly.Status = SessionRecordingStatus.AwaitingApproval;
        aiOnly.Storagekey = "app/x/";
        aiOnly.Durationsec = 5160;

        var metrics = new Dictionary<Guid, RecorderLessonMetrics>
        {
            [aiOnly.Lessonid] = new() { Lessonid = aiOnly.Lessonid, Studenttalkshare = 0.31m, Studentquietstretches = """[{"fromMin":0,"toMin":20}]""" }
        };

        var j = RecorderInsightService.BuildJournal(studentId, new DateOnly(2026, 11, 1),
            [approvedEdited, absent, aiOnly], metrics, before);

        Assert.Equal("2026-11", j.Month);
        Assert.Equal(3, j.Lessons.Count);

        var a = j.Lessons[0];
        Assert.Equal("Nội dung đã sửa", a.Content);
        Assert.Equal("Bài 1, 2", a.Homework);
        Assert.Equal("AI nhận xét", a.Comment);
        Assert.False(a.AiDrafted);
        Assert.True(a.EditedByTutor);
        Assert.Equal("BT tháng trước", a.PreviousHomework);
        Assert.Equal(2, a.ExercisesCorrect);
        Assert.Equal(3, a.ExercisesTotal);

        var b = j.Lessons[1];
        Assert.Equal("absent", b.Attendance);
        Assert.Equal("pupil_absent", b.AbsenceReason);
        Assert.Null(b.Content);
        Assert.Null(b.ExercisesTotal);
        Assert.Null(b.DurationSec);
        Assert.Equal("Bài 1, 2", b.PreviousHomework);

        var c = j.Lessons[2];
        Assert.Equal("AI buổi 3", c.Content);
        Assert.Equal("AI BT 3", c.Homework);
        Assert.Equal("AI NX 3", c.Comment);
        Assert.True(c.AiDrafted);
        Assert.False(c.EditedByTutor);
        Assert.Equal("Bài 1, 2", c.PreviousHomework);
        Assert.Equal("present", c.Attendance);
        Assert.Equal(5160, c.DurationSec);
        Assert.Equal(0.31m, c.StudentTalkShare);
        Assert.Equal(20, Assert.Single(c.StudentQuietStretches!).ToMin);
    }

    [Fact]
    public void Journal_ApprovedUnchanged_IsNotEditedByTutor()
    {
        var studentId = Guid.NewGuid();
        var l = Lesson(studentId, new DateTime(2026, 11, 3, 11, 0, 0), ai: Draft("Nội dung", "BT", "NX"));
        l.Approvedat = l.Scheduledstart;
        l.Reportcontent = "Nội dung";
        l.Reporthomework = "BT";
        l.Reportnotes = "NX ";

        var row = Assert.Single(RecorderInsightService.BuildJournal(studentId, new DateOnly(2026, 11, 1), [l],
            new Dictionary<Guid, RecorderLessonMetrics>(), null).Lessons);
        Assert.False(row.AiDrafted);
        Assert.False(row.EditedByTutor);
        Assert.Null(row.PreviousHomework);
    }

    [Fact]
    public async Task Journal_FiltersMonthInVietnamTime_ExcludesDiscarded_ChecksOwnerAndFormat()
    {
        await using var db = CreateContext();
        var s = AddStudent(db, "An");
        // 2026-10-31 18:00 UTC = 2026-11-01 01:00 giờ VN → thuộc tháng 11.
        var inNov = AddLesson(db, s, new DateTime(2026, 10, 31, 18, 0, 0));
        AddLesson(db, s, new DateTime(2026, 10, 31, 16, 0, 0)); // 23:00 ngày 31/10 VN
        var discarded = AddLesson(db, s, new DateTime(2026, 11, 5, 11, 0, 0));
        discarded.Status = SessionRecordingStatus.Discarded;
        await db.SaveChangesAsync();
        var svc = new RecorderInsightService(db);

        var j = await svc.GetJournalAsync(s.Studentid, Tutor, "2026-11");
        Assert.Equal(inNov.Lessonid, Assert.Single(j.Lessons).LessonId);

        await Assert.ThrowsAsync<RecorderNotFoundException>(() => svc.GetJournalAsync(s.Studentid, "tutor-other", "2026-11"));
        await Assert.ThrowsAsync<RecorderNotReadyException>(() => svc.GetJournalAsync(s.Studentid, Tutor, "11/2026"));
    }

    // ── Cài đặt ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Settings_DefaultsWhenNoRow_ThenUpdate()
    {
        await using var db = CreateContext();
        var svc = new RecorderInsightService(db);

        var d = await svc.GetSettingsAsync(Tutor);
        Assert.Equal(30, d.LessonReminderMinutes);
        Assert.True(d.ReportReadyPush);

        var off = await svc.UpdateSettingsAsync(Tutor, new RecorderSettingsRequest { LessonReminderMinutes = null, ReportReadyPush = false });
        Assert.Null(off.LessonReminderMinutes);
        Assert.False(off.ReportReadyPush);

        var on = await svc.UpdateSettingsAsync(Tutor, new RecorderSettingsRequest { LessonReminderMinutes = 60 });
        Assert.Equal(60, on.LessonReminderMinutes);
        Assert.False(on.ReportReadyPush); // không gửi = giữ nguyên

        await Assert.ThrowsAsync<RecorderNotReadyException>(() =>
            svc.UpdateSettingsAsync(Tutor, new RecorderSettingsRequest { LessonReminderMinutes = 5 }));
        await Assert.ThrowsAsync<RecorderNotReadyException>(() =>
            svc.UpdateSettingsAsync(Tutor, new RecorderSettingsRequest { LessonReminderMinutes = 121 }));
        Assert.Equal(60, (await svc.GetSettingsAsync(Tutor)).LessonReminderMinutes);
    }

    [Fact]
    public async Task ReportReadyPush_Off_MutesOnlyAiFillReadyPush()
    {
        await using var db = CreateContext();
        db.RecorderTutorSettings.Add(new RecorderTutorSettings { Tutorid = "tutor-mute", Reportreadypush = false });
        await db.SaveChangesAsync();

        Assert.True(await NotificationService.IsPushMutedByTutorSettingAsync(
            db, "tutor-mute", NotificationType.LessonReportAiFillReady));
        Assert.False(await NotificationService.IsPushMutedByTutorSettingAsync(
            db, "tutor-mute", NotificationType.RecorderLessonReminder));
        // Không có dòng cài đặt = mặc định bật push.
        Assert.False(await NotificationService.IsPushMutedByTutorSettingAsync(
            db, Tutor, NotificationType.LessonReportAiFillReady));
    }

    // ── Nhắc giờ học ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Reminder_SelectsByTutorWindow_SkipsRemindedOffAndNonScheduled()
    {
        await using var db = CreateContext();
        var now = new DateTime(2026, 11, 13, 10, 0, 0);
        var a = AddStudent(db, "An");                        // tutor-1: mặc định 30 phút
        var b = AddStudent(db, "Bảo", tutor: "tutor-60");    // 60 phút
        var c = AddStudent(db, "Chi", tutor: "tutor-off");   // tắt
        db.RecorderTutorSettings.Add(new RecorderTutorSettings { Tutorid = "tutor-60", Lessonreminderminutes = 60 });
        db.RecorderTutorSettings.Add(new RecorderTutorSettings { Tutorid = "tutor-off", Lessonreminderminutes = null });

        var dueDefault = AddLesson(db, a, now.AddMinutes(20));
        AddLesson(db, a, now.AddMinutes(40));                          // ngoài 30 phút
        AddLesson(db, a, now.AddMinutes(-5));                          // đã bắt đầu
        var reminded = AddLesson(db, a, now.AddMinutes(10));
        reminded.Remindedat = now.AddMinutes(-20);
        var recording = AddLesson(db, a, now.AddMinutes(15));
        recording.Status = SessionRecordingStatus.Recording;
        var due60 = AddLesson(db, b, now.AddMinutes(45));
        AddLesson(db, c, now.AddMinutes(5));
        await db.SaveChangesAsync();

        var due = await RecorderLessonReminderJob.FindDueAsync(db, now, CancellationToken.None);

        Assert.Equal([dueDefault.Lessonid, due60.Lessonid], due.Select(d => d.LessonId).ToArray());
        Assert.Equal("An", due[0].StudentName);
    }

    [Fact]
    public void Reminder_IsDue_And_Body()
    {
        var now = new DateTime(2026, 11, 13, 10, 0, 0);
        Assert.True(RecorderLessonReminderJob.IsDue(now.AddMinutes(30), now, 30));
        Assert.False(RecorderLessonReminderJob.IsDue(now.AddMinutes(31), now, 30));
        Assert.False(RecorderLessonReminderJob.IsDue(now, now, 30));
        Assert.False(RecorderLessonReminderJob.IsDue(now.AddMinutes(5), now, null));
        Assert.Equal(30, RecorderLessonReminderJob.ReminderMinutes(null));

        // 11:30 UTC = 18:30 giờ VN.
        Assert.Equal("Bảo · 18:30. Nhớ bấm ghi âm nhé.",
            RecorderLessonReminderJob.Body("Bảo", new DateTime(2026, 11, 13, 11, 30, 0)));
    }

    // ── Ghi âm theo tuần ─────────────────────────────────────────────────────

    [Fact]
    public async Task WeeklyRecording_CountsDueRecordedUsable_AndListsMissing()
    {
        await using var db = CreateContext();
        // Thứ Sáu 13/11/2026 17:00 VN → tuần này bắt đầu thứ Hai 09/11.
        var now = new DateTime(2026, 11, 13, 10, 0, 0);
        var s = AddStudent(db, "Bảo");

        var usable = AddLesson(db, s, new DateTime(2026, 11, 10, 11, 0, 0)); // thứ Ba tuần này
        usable.Status = SessionRecordingStatus.Sent;
        usable.Storagekey = "app/1/";
        usable.Durationsec = 3600;
        usable.Transcriptstatus = RecorderTranscriptStatus.Completed;
        db.RecorderLessonMetrics.Add(new RecorderLessonMetrics { Lessonid = usable.Lessonid, Metricsversion = "score-b-v1", Bothvoices = true, Studenttalkshare = 0.3m });

        var missing = AddLesson(db, s, new DateTime(2026, 11, 11, 11, 0, 0)); // thứ Tư, không ghi
        missing.Attendance = RecorderAttendance.Absent;
        missing.Absencereason = RecorderAbsenceReason.Forgot;

        AddLesson(db, s, new DateTime(2026, 11, 14, 11, 0, 0));                // chưa tới giờ
        var cancelled = AddLesson(db, s, new DateTime(2026, 11, 12, 11, 0, 0));
        cancelled.Status = SessionRecordingStatus.Discarded;
        var lastWeek = AddLesson(db, s, new DateTime(2026, 11, 3, 11, 0, 0));  // tuần trước, không ghi
        await db.SaveChangesAsync();

        var svc = new RecorderInsightService(db) { Clock = () => now };
        var r = await svc.GetWeeklyRecordingAsync(Tutor, 2);

        Assert.Equal(2, r.Weeks.Count);
        Assert.Equal("2026-11-09", r.Weeks[0].WeekStart);
        Assert.Equal(2, r.Weeks[0].LessonsDue);
        Assert.Equal(1, r.Weeks[0].Recorded);
        Assert.Equal(1, r.Weeks[0].Usable);
        Assert.Equal(0.3m, r.Weeks[0].AvgStudentTalkShare);
        Assert.Equal("2026-11-02", r.Weeks[1].WeekStart);
        Assert.Equal(1, r.Weeks[1].LessonsDue);
        Assert.Null(r.Weeks[1].AvgStudentTalkShare);

        Assert.Equal([missing.Lessonid, lastWeek.Lessonid], r.Missing.Select(m => m.LessonId).ToArray());
        Assert.Equal("absent", r.Missing[0].Attendance);
        Assert.Equal("forgot", r.Missing[0].AbsenceReason);
        Assert.Equal("Bảo", r.Missing[0].StudentName);

        await Assert.ThrowsAsync<RecorderNotReadyException>(() => svc.GetWeeklyRecordingAsync(Tutor, 9));
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static RecorderService Service(AgoraDbContext db) => new(db, new FakeStorage());

    private static async Task<RecorderStudentResponse> CreateScheduledStudentAsync(
        RecorderService service, string name, int dayOfWeek, string start, string end) =>
        await service.CreateStudentAsync(Tutor, new RecorderStudentRequest
        {
            FullName = name,
            ParentConsent = true,
            ConsentVersion = RecorderConsentText.CurrentVersion,
            Schedule = [new RecorderScheduleSlot { DayOfWeek = dayOfWeek, Start = start, End = end }]
        });

    /// <summary>Buổi đã sinh đầu tiên cách hôm nay ít nhất <paramref name="minDaysAhead"/> ngày.</summary>
    private static async Task<RecorderLesson> FutureLessonAsync(AgoraDbContext db, RecorderStudentResponse s, int minDaysAhead)
    {
        var after = TimeZoneHelper.UtcNow.AddDays(minDaysAhead);
        return await db.RecorderLessons
            .Where(l => l.Studentid == s.StudentId && l.Scheduledstart >= after)
            .OrderBy(l => l.Scheduledstart)
            .FirstAsync();
    }

    private static DateTime Vn(DateTime utc) => TimeZoneHelper.ToVietnamTime(utc);
    private static DateOnly VnDate(DateTime utc) => DateOnly.FromDateTime(Vn(utc));

    private static RecorderStudent AddStudent(AgoraDbContext db, string name, string tutor = Tutor)
    {
        var s = new RecorderStudent
        {
            Studentid = Guid.NewGuid(),
            Tutorid = tutor,
            Fullname = name,
            Consentstatus = RecorderConsentStatus.TutorConfirmed,
            Createdat = TimeZoneHelper.UtcNow,
            Updatedat = TimeZoneHelper.UtcNow
        };
        db.RecorderStudents.Add(s);
        return s;
    }

    private static RecorderLesson AddLesson(AgoraDbContext db, RecorderStudent s, DateTime start)
    {
        var l = Lesson(s.Studentid, start);
        l.Tutorid = s.Tutorid;
        db.RecorderLessons.Add(l);
        return l;
    }

    private static RecorderLesson Lesson(Guid studentId, DateTime start, string? ai = null) => new()
    {
        Lessonid = Guid.NewGuid(),
        Tutorid = Tutor,
        Studentid = studentId,
        Scheduledstart = start,
        Scheduledend = start.AddMinutes(90),
        Status = SessionRecordingStatus.Scheduled,
        Aistatus = ai == null ? RecorderAiStatus.None : RecorderAiStatus.Completed,
        Airesult = ai,
        Createdat = TimeZoneHelper.UtcNow,
        Updatedat = TimeZoneHelper.UtcNow
    };

    private static string Draft(string content, string homework, string notes, params string[] exerciseResults) =>
        JsonSerializer.Serialize(new TutorReportAiFillResult
        {
            LessonContent = content,
            Homework = homework,
            TutorNotes = notes,
            SessionMinutes = new TutorSessionMinutes
            {
                Exercises = exerciseResults.Select(r => new TutorMinutesExercise { Type = "Dạng bài", Result = r }).ToList(),
                Strengths = ["Nắm công thức"],
                Difficulties = ["Sai dấu"]
            }
        });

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
