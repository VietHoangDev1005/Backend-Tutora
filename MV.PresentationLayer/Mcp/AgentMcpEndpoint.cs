using MV.PresentationLayer.Authorization;

namespace MV.PresentationLayer.Mcp;

/// <summary>
/// Endpoint MCP (Streamable HTTP, stateless) cho agent ở máy khác: cùng dữ liệu với
/// /api/agent/recorder/*, chỉ đọc, không audio. Mọi request tới /mcp phải mang khoá AgentRead hợp lệ.
/// </summary>
public static class AgentMcpEndpoint
{
    public const string Path = "/mcp";

    public static IServiceCollection AddAgentMcp(this IServiceCollection services)
    {
        services.AddMcpServer().WithHttpTransport(o => o.Stateless = true).WithTools<AgentMcpTools>();
        return services;
    }

    /// <summary>Chặn request tới /mcp không có khoá agent hợp lệ — đặt trước khi endpoint chạy.</summary>
    public static IApplicationBuilder UseAgentMcpKeyCheck(this IApplicationBuilder app) =>
        app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments(Path), mcp => mcp.Use(async (ctx, next) =>
        {
            if (!AgentIdentity.TryAuthenticate(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            await next();
        }));

    public static IEndpointConventionBuilder MapAgentMcp(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapMcp(Path);
}
