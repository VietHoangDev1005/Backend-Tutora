using MV.DomainLayer.DTO.ResponseModel;

namespace MV.ApplicationLayer.ServiceInterfaces;

/// <summary>
/// Phụ huynh xem báo cáo buổi học trong Zalo Mini App bằng link riêng của từng buổi. Không cần đăng
/// nhập vì nhiều phụ huynh nhận tin qua số điện thoại và chưa liên kết Mini App.
/// </summary>
public interface IRecorderParentReportService
{
    /// <summary>Gia sư lấy link của một buổi đã duyệt.</summary>
    Task<RecorderParentReportLinkResponse> CreateLinkAsync(Guid lessonId, string tutorId, CancellationToken ct = default);

    /// <summary>Mini App đọc báo cáo theo token trong link.</summary>
    Task<RecorderParentReportResponse> GetReportAsync(string token, CancellationToken ct = default);
}
