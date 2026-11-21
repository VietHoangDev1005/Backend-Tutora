using System.Text.Json;
using System.Text.RegularExpressions;
using MV.DomainLayer.Constants;
using MV.DomainLayer.Exceptions;

namespace MV.ApplicationLayer.Helpers;

/// <summary>Nguyên nhân thật của một lần gọi AI thất bại.</summary>
/// <param name="Provider">"gemini", "topi" (tutora-ai → OpenAI)…</param>
/// <param name="Kind">Xem <see cref="AiFailureKind"/>.</param>
/// <param name="Status">Mã HTTP nếu có.</param>
/// <param name="Message">Lời nhắn đã làm sạch (không khoá API, tối đa ~300 ký tự).</param>
public sealed record AiFailure(string Provider, string Kind, int? Status, string Message)
{
    /// <summary>Dạng lưu DB: "gemini 403 billing: Your billing account…" (không có mã HTTP thì bỏ).</summary>
    public string ToStoredText(int maxLength = 400)
    {
        var head = Status is int s ? $"{Provider} {s} {Kind}" : $"{Provider} {Kind}";
        var text = string.IsNullOrEmpty(Message) ? head : $"{head}: {Message}";
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    /// <summary>Loại lỗi cho app gia sư: <see cref="AiFailureKind"/>, hoặc "internal" khi lỗi của chính hệ thống.</summary>
    public string TutorKind => Provider == AiFailureClassifier.InternalProvider ? RecorderAiErrorMessages.InternalKind : Kind;
}

/// <summary>
/// Phân loại lỗi Gemini / OpenAI theo mã HTTP + lời nhắn để biết ngay là hết tiền, hết quota, sai khoá hay
/// chỉ là lỗi tạm thời. Lời nhắn được cắt gọn và xoá mọi thứ trông như khoá API trước khi lưu hay gửi đi.
/// </summary>
public static partial class AiFailureClassifier
{
    public const int MaxMessageLength = 300;
    public const string InternalProvider = "internal";

    /// <summary>
    /// Đọc lại loại lỗi từ chuỗi đã lưu "&lt;provider&gt; [&lt;status&gt;] &lt;kind&gt;: …" (ai_error_detail).
    /// Provider "internal" → "internal". Chuỗi rỗng → null; không đọc được → "other".
    /// </summary>
    public static string? ParseStoredKind(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        var colon = stored.IndexOf(':');
        var head = (colon >= 0 ? stored[..colon] : stored).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (head.Length < 2) return AiFailureKind.Other;
        if (head[0] == InternalProvider) return RecorderAiErrorMessages.InternalKind;
        return head[^1] switch
        {
            AiFailureKind.Billing or AiFailureKind.Quota or AiFailureKind.Auth or AiFailureKind.RateLimit
                or AiFailureKind.Timeout or AiFailureKind.BadResponse or AiFailureKind.Other => head[^1],
            _ => AiFailureKind.Other,
        };
    }

    public static AiFailure Classify(string provider, Exception ex)
    {
        switch (ex)
        {
            case GeminiApiException g:
                return Classify(provider, g.StatusCode, g.ProviderMessage ?? g.Message);
            case OperationCanceledException or TimeoutException: // gồm TaskCanceledException (HttpClient hết giờ)
                return new AiFailure(provider, AiFailureKind.Timeout, null, Sanitize(ex.Message));
            case HttpRequestException h:
                return Classify(provider, h.StatusCode is { } code ? (int)code : null, h.Message);
            case GeminiResponseParseException or JsonException:
                return new AiFailure(provider, AiFailureKind.BadResponse, null, Sanitize(ex.Message));
            case GeminiFileProcessingException:
                var kind = ex.Message.Contains("quá lâu", StringComparison.OrdinalIgnoreCase)
                    ? AiFailureKind.Timeout : AiFailureKind.BadResponse;
                return new AiFailure(provider, kind, null, Sanitize(ex.Message));
            default:
                // Lỗi của chính mình (kho, ffmpeg, DB…) chứ không phải nhà cung cấp → provider "internal".
                var byText = Classify(provider, null, ex.Message);
                return byText.Kind == AiFailureKind.Other
                    ? byText with { Provider = InternalProvider, Message = Sanitize($"{ex.GetType().Name}: {ex.Message}") }
                    : byText;
        }
    }

    public static AiFailure Classify(string provider, int? status, string? message)
    {
        var clean = Sanitize(message);
        var m = clean.ToLowerInvariant();

        string kind;
        var quotaWords = m.Contains("quota") || m.Contains("credit_balance") || m.Contains("credit balance")
                         || m.Contains("resource_exhausted") || m.Contains("resource has been exhausted");
        // Câu quota của OpenAI có nhắc "billing details" → chỉ coi là billing khi rõ ràng là nợ/tài khoản
        // thanh toán, hoặc nhắc billing mà không nhắc quota.
        if (m.Contains("outstanding balance") || m.Contains("billing account") || m.Contains("prepayment")
            || (m.Contains("billing") && !quotaWords))
            kind = AiFailureKind.Billing;
        else if (quotaWords)
            kind = AiFailureKind.Quota;
        else if (status == 429)
            kind = m.Contains("rate limit") || m.Contains("rate_limit") || m.Contains("too many")
                ? AiFailureKind.RateLimit : AiFailureKind.Quota;
        else if (status is 401 or 403 || m.Contains("api key not valid") || m.Contains("invalid_api_key")
                 || m.Contains("invalid api key") || m.Contains("permission_denied") || m.Contains("unauthenticated"))
            kind = AiFailureKind.Auth;
        else if (status is 408 or 504 || m.Contains("deadline") || m.Contains("timed out") || m.Contains("timeout"))
            kind = AiFailureKind.Timeout;
        else if (m.Contains("rate limit") || m.Contains("rate_limit") || m.Contains("too many requests"))
            kind = AiFailureKind.RateLimit;
        else
            kind = AiFailureKind.Other;

        return new AiFailure(provider, kind, status, clean);
    }

    /// <summary>
    /// Lỗi Topi do TutorAiClient trả về: "HTTP 429: {body}", "Timeout sau 180s.", "JSON không hợp lệ: …",
    /// "Body rỗng.", hoặc "TênException: …".
    /// </summary>
    public static AiFailure ClassifyTopiError(string? error)
    {
        const string provider = "topi";
        if (string.IsNullOrWhiteSpace(error))
            return new AiFailure(provider, AiFailureKind.Other, null, "");

        var http = TopiHttpRegex().Match(error);
        if (http.Success)
        {
            var status = int.Parse(http.Groups[1].Value);
            // FastAPI 422 lặp lại input trong body (có thể là lời transcript) → không giữ body.
            if (status == 422)
                return new AiFailure(provider, AiFailureKind.Other, status, "request validation failed (body omitted)");
            return Classify(provider, status, ExtractProviderMessage(http.Groups[2].Value));
        }
        if (error.StartsWith("Timeout", StringComparison.OrdinalIgnoreCase))
            return new AiFailure(provider, AiFailureKind.Timeout, null, Sanitize(error));
        if (error.StartsWith("JSON", StringComparison.OrdinalIgnoreCase) || error.StartsWith("Body rỗng", StringComparison.Ordinal))
            return new AiFailure(provider, AiFailureKind.BadResponse, null, Sanitize(error));
        return Classify(provider, null, error);
    }

    /// <summary>
    /// Lấy lời nhắn lỗi từ body: Google {"error":{"message","status"}}, OpenAI {"error":{"message","code"}},
    /// FastAPI {"detail": "…"}. Không phải JSON thì trả body (đã làm sạch).
    /// </summary>
    public static string? ExtractProviderMessage(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var err))
                {
                    if (err.ValueKind == JsonValueKind.String) return Sanitize(err.GetString());
                    if (err.ValueKind == JsonValueKind.Object)
                    {
                        var msg = err.TryGetProperty("message", out var mm) && mm.ValueKind == JsonValueKind.String ? mm.GetString() : null;
                        var code = err.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString()
                            : err.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                        var joined = string.IsNullOrEmpty(code) ? msg : $"{code}: {msg}";
                        if (!string.IsNullOrWhiteSpace(joined)) return Sanitize(joined);
                    }
                }
                if (root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
                    return Sanitize(detail.GetString());
            }
        }
        catch (JsonException) { }
        return Sanitize(body);
    }

    /// <summary>Xoá khoá API / token, gộp khoảng trắng, cắt còn <see cref="MaxMessageLength"/> ký tự.</summary>
    public static string Sanitize(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "";
        var s = GoogleKeyRegex().Replace(message, "[redacted]");
        s = OpenAiKeyRegex().Replace(s, "[redacted]");
        s = BearerRegex().Replace(s, "Bearer [redacted]");
        s = KeyParamRegex().Replace(s, "$1=[redacted]");
        s = WhitespaceRegex().Replace(s, " ").Trim();
        return s.Length <= MaxMessageLength ? s : s[..(MaxMessageLength - 1)] + "…";
    }

    [GeneratedRegex(@"^HTTP (\d{3}):\s*(.*)$", RegexOptions.Singleline)]
    private static partial Regex TopiHttpRegex();

    [GeneratedRegex(@"AIza[0-9A-Za-z_\-]{20,}")]
    private static partial Regex GoogleKeyRegex();

    [GeneratedRegex(@"sk-[A-Za-z0-9_\-]{12,}")]
    private static partial Regex OpenAiKeyRegex();

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._\-]+", RegexOptions.IgnoreCase)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"\b(key|api_key|apikey|token|access_token)=[^&\s""']+", RegexOptions.IgnoreCase)]
    private static partial Regex KeyParamRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
