namespace MV.DomainLayer.Entities;

/// <summary>Cài đặt app ghi âm của gia sư (recorder.tutor_settings). Không có dòng = mặc định.</summary>
public class RecorderTutorSettings
{
    public string Tutorid { get; set; } = null!;

    /// <summary>Nhắc trước giờ học bao nhiêu phút; null = tắt nhắc.</summary>
    public int? Lessonreminderminutes { get; set; } = RecorderTutorSettingsDefaults.LessonReminderMinutes;

    /// <summary>Gửi push khi báo cáo AI xong. false chỉ tắt push, thông báo trong app vẫn có.</summary>
    public bool Reportreadypush { get; set; } = true;

    public DateTime Updatedat { get; set; }
}

public static class RecorderTutorSettingsDefaults
{
    public const int LessonReminderMinutes = 30;
    public const int MinReminderMinutes = 10;
    public const int MaxReminderMinutes = 120;
}
