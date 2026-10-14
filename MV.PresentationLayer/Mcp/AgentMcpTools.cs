using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Exceptions;
using MV.PresentationLayer.Authorization;

namespace MV.PresentationLayer.Mcp;

/// <summary>
/// Tool MCP (Streamable HTTP, /mcp) cho agent đọc dữ liệu app ghi âm — cùng dữ liệu với
/// /api/agent/recorder/*, qua cùng <see cref="IAgentReadService"/>. Không có tool nào chạm tới audio.
/// Khoá agent được kiểm tra ở middleware trước khi request tới đây (xem Program.cs).
/// </summary>
[McpServerToolType]
public sealed class AgentMcpTools
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        // Giữ nguyên tiếng Việt cho dễ đọc thay vì \uXXXX.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    [McpServerTool(Name = "list_tutors", ReadOnly = true)]
    [Description("Danh sách gia sư dùng app ghi âm, kèm số học sinh và số buổi học.")]
    public static Task<string> ListTutors(IAgentReadService service, CancellationToken ct) =>
        Run(async () => await service.ListTutorsAsync(ct));

    [McpServerTool(Name = "list_students", ReadOnly = true)]
    [Description("Danh sách học sinh: lớp, môn, tên phụ huynh, trạng thái đồng ý ghi âm, ghi chú, "
        + "thời khoá biểu (dayOfWeek 1=Thứ 2…7=CN, giờ VN). Không có số điện thoại.")]
    public static Task<string> ListStudents(
        IAgentReadService service,
        [Description("Lọc theo id gia sư")] string? tutorId = null,
        [Description("Gồm cả học sinh đã lưu trữ")] bool includeArchived = false,
        CancellationToken ct = default) =>
        Run(async () => await service.ListStudentsAsync(tutorId, includeArchived, ct));

    [McpServerTool(Name = "list_lessons", ReadOnly = true)]
    [Description("Danh sách buổi học, mới nhất trước. Mốc thời gian là UTC (giờ VN = UTC+7). status: scheduled, "
        + "recording, uploading, processing, awaiting_approval, sent, failed, discarded.")]
    public static Task<string> ListLessons(
        IAgentReadService service,
        [Description("Lọc theo id gia sư")] string? tutorId = null,
        [Description("UUID học sinh")] Guid? studentId = null,
        [Description("ISO 8601, UTC, so với giờ lên lịch")] DateTime? from = null,
        [Description("ISO 8601, UTC")] DateTime? to = null,
        [Description("Trạng thái buổi")] string? status = null,
        [Description("Chỉ buổi đã có transcript")] bool onlyWithTranscript = false,
        [Description("Trang, từ 1")] int page = 1,
        [Description("Số buổi mỗi trang, tối đa 100")] int pageSize = 20,
        CancellationToken ct = default) =>
        Run(async () => await service.ListLessonsAsync(
            tutorId, studentId, from, to, status, onlyWithTranscript, page, pageSize, ct));

    [McpServerTool(Name = "get_lesson", ReadOnly = true)]
    [Description("Chi tiết một buổi: lịch, trạng thái, bản nháp AI, báo cáo gia sư đã duyệt, tin Zalo, "
        + "trạng thái gửi, góp ý của gia sư về AI.")]
    public static Task<string> GetLesson(
        IAgentReadService service,
        [Description("UUID buổi học")] Guid lessonId,
        CancellationToken ct = default) =>
        Run(async () => await service.GetLessonAsync(lessonId, ct));

    [McpServerTool(Name = "get_transcript", ReadOnly = true)]
    [Description("Transcript đã ẩn danh của một buổi (JSON, có mốc giờ và người nói). Tên học sinh / gia sư / "
        + "phụ huynh đã thay bằng [HỌC SINH], [GIA SƯ], [PHỤ HUYNH].")]
    public static async Task<string> GetTranscript(
        IAgentReadService service,
        IHttpContextAccessor http,
        ILogger<AgentMcpTools> logger,
        [Description("UUID buổi học")] Guid lessonId,
        CancellationToken ct = default)
    {
        // Transcript là dữ liệu buổi học của trẻ vị thành niên: mỗi lượt đọc đều để lại dấu vết.
        logger.LogWarning(
            "[AgentTranscriptAccess] Agent {AgentName} requested transcript of recorder lesson {LessonId} via MCP from {Ip}.",
            AgentIdentity.NameOf(http.HttpContext), lessonId,
            http.HttpContext?.Connection.RemoteIpAddress?.ToString());
        try
        {
            return await service.GetTranscriptAsync(lessonId, ct);
        }
        catch (Exception ex) when (ex is NotFoundException or BadRequestException)
        {
            throw new McpException(ex.Message);
        }
    }

    // Lỗi nghiệp vụ (không có buổi, chưa có transcript…) trả về agent dưới dạng lỗi tool có lời giải thích.
    private static async Task<string> Run<T>(Func<Task<T>> read)
    {
        try
        {
            return JsonSerializer.Serialize(await read(), Json);
        }
        catch (Exception ex) when (ex is NotFoundException or BadRequestException)
        {
            throw new McpException(ex.Message);
        }
    }
}
