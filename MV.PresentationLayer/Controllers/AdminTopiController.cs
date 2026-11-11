using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Constants;
using MV.DomainLayer.DTO;

namespace MV.PresentationLayer.Controllers;

/// <summary>
/// Xem kết quả Topi v1 chạy bóng (recorder.topi_run) — CHỈ admin, như <see cref="AdminRecorderController"/>.
/// </summary>
[ApiController]
[Route("api/admin/topi")]
[Authorize(Roles = UserRole.Admin)]
public class AdminTopiController(ITopiReadService topi) : ControllerBase
{
    /// <summary>GET /api/admin/topi/runs?date=yyyy-MM-dd — các lần chạy trong ngày (giờ VN; mặc định hôm nay).</summary>
    [HttpGet("runs")]
    public async Task<IActionResult> ListRuns([FromQuery] string? date, CancellationToken ct)
    {
        DateOnly day;
        if (string.IsNullOrWhiteSpace(date))
            day = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        else if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
            return BadRequest(APIResponse<object>.Fail("Ngày phải có dạng yyyy-MM-dd.", 400));

        return Ok(APIResponse<List<TopiRunSummary>>.Success(
            await topi.ListRunsAsync(day, ct), "Lấy danh sách lần chạy Topi thành công."));
    }

    /// <summary>GET /api/admin/topi/runs/{lessonId} — lần chạy mới nhất của buổi, kèm response đầy đủ.</summary>
    [HttpGet("runs/{lessonId:guid}")]
    public async Task<IActionResult> GetRun(Guid lessonId, CancellationToken ct) =>
        Ok(APIResponse<TopiRunDetail>.Success(await topi.GetRunAsync(lessonId, ct), "Lấy lần chạy Topi thành công."));
}
