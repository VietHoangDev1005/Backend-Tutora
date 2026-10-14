namespace MV.ApplicationLayer.ServiceInterfaces;

/// <summary>
/// Quyền đọc DUY NHẤT mà luồng agent có trên kho ghi âm: file transcript JSON đã ẩn danh.
/// Tách khỏi <see cref="IAppRecordingStorage"/> để code phía agent không có cách nào cấp link
/// audio hay đọc đoạn ghi âm — muốn thêm thì phải sửa interface này, lộ rõ khi review.
/// </summary>
public interface IRecorderTranscriptReader
{
    /// <summary>Nội dung JSON của transcript theo transcript_key. Null nếu file không còn.</summary>
    Task<string?> GetTranscriptAsync(string key, CancellationToken ct = default);
}
