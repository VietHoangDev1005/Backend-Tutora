using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO;
using MV.DomainLayer.DTO.RequestModel;

namespace MV.PresentationLayer.Controllers;

/// <summary>
/// Học sinh ngoài nền tảng + nhật ký buổi dạy của gia sư (app ghi âm).
/// Dữ liệu nằm riêng trong schema recorder — không tạo tài khoản, booking
/// hay class_session nào.
/// </summary>
[ApiController]
[Route("api/recorder")]
[Authorize(Roles = UserRole.Tutor)]
public class RecorderController(
    IRecorderService service,
    IRecorderParentLinkService parentLink,
    IRecorderParentReportService parentReports,
    IRecorderInsightService insights) : ControllerBase
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    // ── Học sinh ─────────────────────────────────────────────────────────────

    [HttpGet("students")]
    public async Task<IActionResult> ListStudents(CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await service.ListStudentsAsync(UserId, ct), "Lấy danh sách học sinh thành công."));

    [HttpGet("students/{studentId:guid}")]
    public async Task<IActionResult> GetStudent(Guid studentId, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await service.GetStudentAsync(studentId, UserId, ct), "Lấy học sinh thành công."));

    [HttpPost("students")]
    public async Task<IActionResult> CreateStudent([FromBody] RecorderStudentRequest body, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await service.CreateStudentAsync(UserId, body, ct), "Đã thêm học sinh."));

    [HttpPut("students/{studentId:guid}")]
    public async Task<IActionResult> UpdateStudent(Guid studentId, [FromBody] RecorderStudentRequest body, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await service.UpdateStudentAsync(studentId, UserId, body, ct), "Đã cập nhật học sinh."));

    /// <summary>
    /// Xoá vĩnh viễn học sinh và toàn bộ dữ liệu (ghi âm, bản chép lời, báo cáo, đồng ý).
    /// Không khôi phục được. (Tính năng "ẩn học sinh" đã bỏ.)
    /// </summary>
    [HttpDelete("students/{studentId:guid}")]
    public async Task<IActionResult> DeleteStudentPermanently(Guid studentId, CancellationToken ct)
    {
        await service.DeleteStudentPermanentlyAsync(studentId, UserId, ct);
        return Ok(APIResponse<object>.Success(new { }, "Đã xoá học sinh và toàn bộ dữ liệu."));
    }

    // ── Liên kết Zalo phụ huynh ─────────────────────────────────────────────

    /// <summary>Tạo link mời phụ huynh mở trong Zalo Mini App (link cũ bị thu hồi).</summary>
    [HttpPost("students/{studentId:guid}/parent-invite")]
    public async Task<IActionResult> CreateParentInvite(Guid studentId, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await parentLink.CreateInviteAsync(studentId, UserId, ct), "Đã tạo link mời."));

    /// <summary>Gỡ liên kết Zalo của phụ huynh khỏi học sinh.</summary>
    [HttpDelete("students/{studentId:guid}/parent-link")]
    public async Task<IActionResult> UnlinkParent(Guid studentId, CancellationToken ct)
    {
        await parentLink.UnlinkAsync(studentId, UserId, ct);
        return Ok(APIResponse<object>.Success(new { }, "Đã gỡ liên kết phụ huynh."));
    }

    // ── Buổi dạy ─────────────────────────────────────────────────────────────

    /// <summary>GET /api/recorder/lessons?from=&amp;to=&amp;studentId=</summary>
    [HttpGet("lessons")]
    public async Task<IActionResult> ListLessons(
        [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] Guid? studentId, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await service.ListLessonsAsync(UserId, from, to, studentId, ct), "Lấy danh sách buổi thành công."));

    [HttpPost("lessons")]
    public async Task<IActionResult> CreateLesson([FromBody] RecorderLessonCreateRequest body, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await service.CreateLessonAsync(UserId, body, ct), "Đã tạo buổi học."));

    /// <summary>DELETE /api/recorder/lessons/{id}?reason=cancelled|pupil_absent|other — lý do không bắt buộc.</summary>
    [HttpDelete("lessons/{lessonId:guid}")]
    public async Task<IActionResult> DeleteLesson(Guid lessonId, [FromQuery] string? reason, CancellationToken ct)
    {
        await service.DeleteLessonAsync(lessonId, UserId, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), ct);
        return Ok(APIResponse<object>.Success(new { }, "Đã xoá buổi học."));
    }

    /// <summary>Điểm danh buổi đã bắt đầu / đã qua.</summary>
    [HttpPut("lessons/{lessonId:guid}/attendance")]
    public async Task<IActionResult> SetAttendance(Guid lessonId, [FromBody] RecorderAttendanceRequest body, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await service.SetAttendanceAsync(lessonId, UserId, body, ct), "Đã điểm danh."));

    /// <summary>Dời buổi chưa ghi: scope = this | following. Trùng giờ trả 409.</summary>
    [HttpPut("lessons/{lessonId:guid}/schedule")]
    public async Task<IActionResult> MoveLesson(Guid lessonId, [FromBody] RecorderMoveLessonRequest body, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await service.MoveLessonAsync(lessonId, UserId, body, ct), "Đã dời buổi học."));

    /// <summary>GET /api/recorder/weekly-recording?weeks=2 (1..8) — buổi đến hạn / đã ghi / dùng được theo tuần.</summary>
    [HttpGet("weekly-recording")]
    public async Task<IActionResult> WeeklyRecording([FromQuery] int weeks = 2, CancellationToken ct = default) =>
        Ok(APIResponse<object>.Success(await insights.GetWeeklyRecordingAsync(UserId, weeks, ct), "Lấy số liệu ghi âm thành công."));

    /// <summary>GET /api/recorder/students/{id}/journal?month=yyyy-MM — nhật ký học tập theo tháng.</summary>
    [HttpGet("students/{studentId:guid}/journal")]
    public async Task<IActionResult> Journal(Guid studentId, [FromQuery] string? month, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await insights.GetJournalAsync(studentId, UserId, month, ct), "Lấy nhật ký thành công."));

    // ── Cài đặt ──────────────────────────────────────────────────────────────

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await insights.GetSettingsAsync(UserId, ct), "Lấy cài đặt thành công."));

    [HttpPut("settings")]
    public async Task<IActionResult> UpdateSettings([FromBody] RecorderSettingsRequest body, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await insights.UpdateSettingsAsync(UserId, body, ct), "Đã lưu cài đặt."));

    /// <summary>Tạo link Mini App để phụ huynh xem báo cáo của buổi đã duyệt.</summary>
    [HttpPost("lessons/{lessonId:guid}/parent-report-link")]
    public async Task<IActionResult> CreateParentReportLink(Guid lessonId, CancellationToken ct) =>
        Ok(APIResponse<object>.Success(await parentReports.CreateLinkAsync(lessonId, UserId, ct), "Đã tạo link báo cáo."));
}
