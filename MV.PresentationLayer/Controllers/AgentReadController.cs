using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.DTO;
using MV.DomainLayer.DTO.ResponseModel;
using MV.PresentationLayer.Authorization;

namespace MV.PresentationLayer.Controllers;

/// <summary>
/// API chỉ đọc cho agent (MCP server chạy local trong Claude Code): gia sư, học sinh, buổi học,
/// báo cáo và transcript đã ẩn danh của app ghi âm. KHÔNG có route nào trả audio hay link audio.
/// Xác thực máy-máy bằng X-API-Key (AgentRead:ApiKey), không dùng JWT.
/// </summary>
[ApiController]
[Route("api/agent/recorder")]
[AllowAnonymous]
[RequireAgentApiKey]
public class AgentReadController(
    IAgentReadService service,
    ILogger<AgentReadController> logger) : ControllerBase
{
    /// <summary>GET /api/agent/recorder/tutors — gia sư có học sinh hoặc buổi học trong app ghi âm.</summary>
    [HttpGet("tutors")]
    public async Task<IActionResult> ListTutors(CancellationToken ct) =>
        Ok(APIResponse<IReadOnlyList<AgentTutorItem>>.Success(
            await service.ListTutorsAsync(ct), "Lấy danh sách gia sư thành công."));

    /// <summary>GET /api/agent/recorder/students?tutorId=&amp;includeArchived=</summary>
    [HttpGet("students")]
    public async Task<IActionResult> ListStudents(
        [FromQuery] string? tutorId, [FromQuery] bool includeArchived = false, CancellationToken ct = default) =>
        Ok(APIResponse<IReadOnlyList<AgentStudentItem>>.Success(
            await service.ListStudentsAsync(tutorId, includeArchived, ct), "Lấy danh sách học sinh thành công."));

    /// <summary>
    /// GET /api/agent/recorder/lessons?tutorId=&amp;studentId=&amp;from=&amp;to=&amp;status=&amp;onlyWithTranscript=&amp;page=&amp;pageSize=
    /// — from/to so với giờ lên lịch (hoặc giờ bắt đầu ghi), UTC.
    /// </summary>
    [HttpGet("lessons")]
    public async Task<IActionResult> ListLessons(
        [FromQuery] string? tutorId, [FromQuery] Guid? studentId,
        [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? status,
        [FromQuery] bool onlyWithTranscript = false,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(APIResponse<AgentLessonPage>.Success(
            await service.ListLessonsAsync(tutorId, studentId, from, to, status, onlyWithTranscript, page, pageSize, ct),
            "Lấy danh sách buổi học thành công."));

    /// <summary>GET /api/agent/recorder/lessons/{lessonId} — chi tiết buổi kèm báo cáo và góp ý AI.</summary>
    [HttpGet("lessons/{lessonId:guid}")]
    public async Task<IActionResult> GetLesson(Guid lessonId, CancellationToken ct) =>
        Ok(APIResponse<AgentLessonDetail>.Success(
            await service.GetLessonAsync(lessonId, ct), "Lấy chi tiết buổi học thành công."));

    /// <summary>GET /api/agent/recorder/lessons/{lessonId}/transcript — JSON transcript đã ẩn danh.</summary>
    [HttpGet("lessons/{lessonId:guid}/transcript")]
    public async Task<IActionResult> GetTranscript(Guid lessonId, CancellationToken ct)
    {
        // Transcript là dữ liệu buổi học của trẻ vị thành niên: mỗi lượt đọc đều để lại dấu vết.
        logger.LogWarning(
            "[AgentTranscriptAccess] Agent {AgentName} requested transcript of recorder lesson {LessonId} via REST from {Ip}.",
            AgentIdentity.NameOf(HttpContext), lessonId, HttpContext.Connection.RemoteIpAddress?.ToString());

        var json = await service.GetTranscriptAsync(lessonId, ct);
        using var doc = JsonDocument.Parse(json);
        return Ok(APIResponse<JsonElement>.Success(doc.RootElement.Clone(), "Lấy transcript thành công."));
    }
}
