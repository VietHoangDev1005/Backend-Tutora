using Hangfire;

namespace MV.ApplicationLayer.ServiceInterfaces;

/// <summary>
/// Topi v1 chạy bóng: gửi transcript một buổi cho tutora-ai, lưu kết quả vào recorder.topi_run và
/// ghi các đề xuất kỹ năng ở trạng thái 'proposed'. Không ai thấy kết quả trừ admin (và gia sư khi
/// cờ Topi:Flags:* bật). Không bao giờ đổi recorder.pupil_skill.
/// </summary>
public interface ITopiShadowJob
{
    /// <summary>Job Hangfire, queue "recorder" (cùng worker với job báo cáo).</summary>
    [Queue(IRecorderAiService.RecorderQueue)]
    Task RunAsync(Guid lessonId);
}

/// <summary>Gọi khi transcript một buổi vừa được lưu: xếp hàng <see cref="ITopiShadowJob"/> nếu Topi:ShadowEnabled.</summary>
public interface ITopiShadowTrigger
{
    /// <summary>Trả true nếu đã xếp hàng. Không ném lỗi — Topi hỏng không được làm hỏng việc lưu transcript.</summary>
    bool OnTranscriptSaved(Guid lessonId);
}
