using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using MV.DomainLayer.Configuration;

namespace MV.PresentationLayer.Authorization;

/// <summary>
/// Chặn mọi request không mang đúng khoá AgentRead:ApiKey trong header X-API-Key. Khoá chưa
/// cấu hình thì luôn trả 401 — để trống không bao giờ có nghĩa là mở cửa.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireAgentApiKeyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public const string HeaderName = "X-API-Key";

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var services = context.HttpContext.RequestServices;
        var expected = services.GetRequiredService<IOptions<AgentReadSettings>>().Value.ApiKey;

        if (string.IsNullOrEmpty(expected))
        {
            services.GetRequiredService<ILogger<RequireAgentApiKeyAttribute>>()
                .LogWarning("AgentRead:ApiKey chưa cấu hình — từ chối request agent.");
            context.Result = new UnauthorizedResult();
            return Task.CompletedTask;
        }

        if (!context.HttpContext.Request.Headers.TryGetValue(HeaderName, out var provided)
            || !KeysMatch(provided.ToString(), expected))
            context.Result = new UnauthorizedResult();

        return Task.CompletedTask;
    }

    // So sánh thời gian hằng: không để lộ độ dài phần khớp qua thời gian phản hồi.
    internal static bool KeysMatch(string provided, string expected) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected));
}
