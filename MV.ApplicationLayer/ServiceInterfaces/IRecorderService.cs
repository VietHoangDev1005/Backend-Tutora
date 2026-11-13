using MV.DomainLayer.DTO.RequestModel;
using MV.DomainLayer.DTO.ResponseModel;

namespace MV.ApplicationLayer.ServiceInterfaces;

/// <summary>Danh bạ học sinh ngoài nền tảng + nhật ký buổi dạy của gia sư.</summary>
public interface IRecorderService
{
    Task<IReadOnlyList<RecorderStudentResponse>> ListStudentsAsync(string tutorId, CancellationToken ct = default);
    Task<RecorderStudentResponse> GetStudentAsync(Guid studentId, string tutorId, CancellationToken ct = default);
    Task<RecorderStudentResponse> CreateStudentAsync(string tutorId, RecorderStudentRequest request, CancellationToken ct = default);
    Task<RecorderStudentResponse> UpdateStudentAsync(Guid studentId, string tutorId, RecorderStudentRequest request, CancellationToken ct = default);
    /// <summary>
    /// Xoá VĨNH VIỄN học sinh: file ghi âm + bản chép lời trên kho, mọi buổi, báo cáo, lời mời và
    /// nhật ký đồng ý (xoá theo FK cascade). Dùng cho yêu cầu xoá dữ liệu của phụ huynh / gia sư.
    /// </summary>
    Task DeleteStudentPermanentlyAsync(Guid studentId, string tutorId, CancellationToken ct = default);

    /// <summary>Buổi dạy của gia sư (cả ngoài nền tảng lẫn có booking đã ghi âm), lọc theo khoảng thời gian / học sinh.</summary>
    Task<IReadOnlyList<RecorderLessonResponse>> ListLessonsAsync(
        string tutorId, DateTime? from, DateTime? to, Guid? studentId, CancellationToken ct = default);
    Task<RecorderLessonResponse> CreateLessonAsync(string tutorId, RecorderLessonCreateRequest request, CancellationToken ct = default);
    /// <summary>Chỉ xoá được buổi chưa ghi âm (status scheduled). reason: cancelled | pupil_absent | other | null.</summary>
    Task DeleteLessonAsync(Guid lessonId, string tutorId, string? reason = null, CancellationToken ct = default);

    /// <summary>Gia sư điểm danh buổi đã bắt đầu / đã qua. Buổi có bản ghi luôn có mặt.</summary>
    Task<RecorderLessonResponse> SetAttendanceAsync(Guid lessonId, string tutorId, RecorderAttendanceRequest request, CancellationToken ct = default);

    /// <summary>Dời buổi chưa ghi: chỉ buổi này hoặc buổi này và các buổi sau.</summary>
    Task<RecorderLessonResponse> MoveLessonAsync(Guid lessonId, string tutorId, RecorderMoveLessonRequest request, CancellationToken ct = default);
}
