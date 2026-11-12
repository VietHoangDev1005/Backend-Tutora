using MV.DomainLayer.Constants;
using MV.DomainLayer.Entities;

namespace MV.ApplicationLayer.Services;

/// <summary>Quy tắc dùng chung cho buổi trong recorder.lessons (điểm danh, có bản ghi hay chưa).</summary>
public static class RecorderLessonRules
{
    /// <summary>
    /// Buổi đã có bản ghi: đã mở ghi (có prefix trên kho) và chưa trả về "scheduled" / chưa huỷ.
    /// Huỷ bản ghi của buổi theo lịch đưa buổi về "scheduled" nên không còn tính là có bản ghi.
    /// </summary>
    public static bool HasRecording(RecorderLesson l) =>
        l.Storagekey != null
        && l.Status != SessionRecordingStatus.Scheduled
        && l.Status != SessionRecordingStatus.Discarded;

    /// <summary>Điểm danh trả về app: buổi có bản ghi luôn "có mặt" (tự động); còn lại theo gia sư.</summary>
    public static (string? Attendance, string? Source, string? AbsenceReason) AttendanceOf(RecorderLesson l)
    {
        if (HasRecording(l))
            return (RecorderAttendance.Present, RecorderAttendanceSource.Recording, null);
        if (l.Attendance == null)
            return (null, null, null);
        return (l.Attendance, RecorderAttendanceSource.Tutor,
            l.Attendance == RecorderAttendance.Absent ? l.Absencereason : null);
    }

    /// <summary>Mốc dùng để xếp buổi theo thời gian.</summary>
    public static DateTime When(RecorderLesson l) => l.Scheduledstart ?? l.Startedat ?? l.Createdat;
}
