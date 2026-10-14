using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MV.ApplicationLayer.ServiceInterfaces;
using MV.DomainLayer.Configuration;
using MV.DomainLayer.DTO.ResponseModel;
using MV.DomainLayer.Exceptions;
using MV.PresentationLayer.Mcp;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>
/// /mcp chạy thật trên Kestrel (cổng ngẫu nhiên) với đúng phần đăng ký Program.cs dùng:
/// không có khoá thì 401, có khoá thì gọi được 5 tool chỉ đọc.
/// </summary>
public class AgentMcpEndpointTests : IAsyncLifetime
{
    private const string Key = "test-key-khanh";
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpContextAccessor();
        builder.Services.Configure<AgentReadSettings>(o => o.Keys["khanh"] = Key);
        builder.Services.AddScoped<IAgentReadService, FakeAgentReadService>();
        builder.Services.AddAgentMcp();

        _app = builder.Build();
        _app.UseRouting();
        _app.UseAgentMcpKeyCheck();
        _app.MapAgentMcp();
        await _app.StartAsync();

        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-key")]
    public async Task WithoutValidKey_Returns401(string? key)
    {
        var res = await PostAsync(Request(1, "tools/list"), key);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task ListsFiveReadOnlyTools()
    {
        var result = await CallAsync(Request(1, "tools/list"));

        var tools = result["tools"]!.AsArray();
        Assert.Equal(
            ["get_lesson", "get_transcript", "list_lessons", "list_students", "list_tutors"],
            tools.Select(t => (string)t!["name"]!).Order().ToArray());
        Assert.All(tools, t => Assert.True((bool?)t!["annotations"]?["readOnlyHint"]));
    }

    [Fact]
    public async Task ListTutors_ReturnsServiceData()
    {
        var result = await CallAsync(Request(2, "tools/call", new { name = "list_tutors", arguments = new { } }));

        Assert.NotEqual(true, (bool?)result["isError"]);
        Assert.Contains("Cô Lan", (string)result["content"]![0]!["text"]!);
    }

    [Fact]
    public async Task TranscriptNotReady_IsToolErrorWithReason()
    {
        var result = await CallAsync(Request(3, "tools/call",
            new { name = "get_transcript", arguments = new { lessonId = Guid.NewGuid() } }));

        Assert.True((bool?)result["isError"]);
        Assert.Contains("chưa có transcript", (string)result["content"]![0]!["text"]!);
    }

    private static object Request(int id, string method, object? @params = null) =>
        new { jsonrpc = "2.0", id, method, @params = @params ?? new { } };

    private async Task<HttpResponseMessage> PostAsync(object body, string? key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, AgentMcpEndpoint.Path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (key != null) req.Headers.Add("X-API-Key", key);
        return await _http.SendAsync(req);
    }

    private async Task<JsonNode> CallAsync(object body)
    {
        var res = await PostAsync(body, Key);
        var text = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {text}");

        // Streamable HTTP có thể trả JSON thẳng hoặc SSE ("data: {...}").
        var json = text.TrimStart().StartsWith('{')
            ? text
            : text.Split('\n').Last(l => l.StartsWith("data:"))["data:".Length..];
        var node = JsonNode.Parse(json)!;
        Assert.Null(node["error"]);
        return node["result"]!;
    }

    private sealed class FakeAgentReadService : IAgentReadService
    {
        public Task<IReadOnlyList<AgentTutorItem>> ListTutorsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AgentTutorItem>>(
                [new AgentTutorItem { TutorId = "t1", FullName = "Cô Lan", StudentCount = 1, LessonCount = 4 }]);

        public Task<IReadOnlyList<AgentStudentItem>> ListStudentsAsync(
            string? tutorId, bool includeArchived, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AgentStudentItem>>([]);

        public Task<AgentLessonPage> ListLessonsAsync(
            string? tutorId, Guid? studentId, DateTime? from, DateTime? to, string? status, bool onlyWithTranscript,
            int page, int pageSize, CancellationToken ct = default) =>
            Task.FromResult(new AgentLessonPage());

        public Task<AgentLessonDetail> GetLessonAsync(Guid lessonId, CancellationToken ct = default) =>
            throw new RecorderNotFoundException("Không tìm thấy buổi học.");

        public Task<string> GetTranscriptAsync(Guid lessonId, CancellationToken ct = default) =>
            throw new RecorderNotReadyException("Buổi này chưa có transcript (trạng thái: none).");
    }
}
