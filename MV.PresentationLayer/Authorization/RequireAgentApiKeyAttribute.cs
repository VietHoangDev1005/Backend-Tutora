using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using MV.DomainLayer.Configuration;

namespace MV.PresentationLayer.Authorization;

/// <summary>
/// Chặn mọi request không mang một khoá agent hợp lệ (AgentRead) trong header X-API-Key. Khoá khớp
/// thì tên người dùng của khoá được gắn vào request (<see cref="AgentIdentity"/>) để ghi log.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireAgentApiKeyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public const string HeaderName = "X-API-Key";

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (!AgentIdentity.TryAuthenticate(context.HttpContext))
            context.Result = new UnauthorizedResult();
        return Task.CompletedTask;
    }
}

/// <summary>Xác thực khoá agent dùng chung cho API REST và endpoint MCP.</summary>
public static class AgentIdentity
{
    private const string ItemKey = "AgentRead.Name";

    /// <summary>Tên người dùng của khoá agent đã xác thực trong request này (null nếu chưa).</summary>
    public static string? NameOf(HttpContext? http) => http?.Items[ItemKey] as string;

    public static bool TryAuthenticate(HttpContext http)
    {
        var services = http.RequestServices;
        var settings = services.GetRequiredService<IOptions<AgentReadSettings>>().Value;

        if (!settings.HasAnyKey)
        {
            services.GetRequiredService<ILogger<RequireAgentApiKeyAttribute>>()
                .LogWarning("AgentRead chưa cấu hình khoá nào — từ chối request agent.");
            return false;
        }

        http.Request.Headers.TryGetValue(RequireAgentApiKeyAttribute.HeaderName, out var provided);
        var name = settings.ResolveKeyName(provided.ToString());
        if (name == null) return false;

        http.Items[ItemKey] = name;
        return true;
    }
}
