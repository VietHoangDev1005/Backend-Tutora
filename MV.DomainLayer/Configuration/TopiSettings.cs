namespace MV.DomainLayer.Configuration;

/// <summary>
/// Topi v1 (topi-api-contract.md). Mọi thứ TẮT mặc định: <see cref="ShadowEnabled"/> bật job chạy bóng
/// sau khi lưu transcript; <see cref="Flags"/> quyết định app gia sư thấy đầu ra nào.
/// </summary>
public class TopiSettings
{
    public const string SectionName = "Topi";

    /// <summary>Topi:ShadowEnabled — xếp hàng TopiShadowJob mỗi khi transcript một buổi được lưu.</summary>
    public bool ShadowEnabled { get; set; }

    /// <summary>Phiên bản Topi mong đợi; job bỏ qua buổi đã có lần chạy 'ok' cùng phiên bản.</summary>
    public string Version { get; set; } = "topi-v1.0";

    /// <summary>Trần thời gian một lời gọi /api/v1/topi/run (nhiều lượt gọi model).</summary>
    public int TimeoutSeconds { get; set; } = 180;

    public TopiFlags Flags { get; set; } = new();
}

/// <summary>Topi:Flags:* — đầu ra nào gia sư thấy trong app. Tất cả false mặc định.</summary>
public class TopiFlags
{
    public bool Report { get; set; }
    public bool Plan { get; set; }
    public bool Tips { get; set; }
    public bool Skills { get; set; }
}
