using System.ComponentModel.DataAnnotations;

namespace MV.DomainLayer.DTO.RequestModel
{
    /// <summary>Yêu cầu khôi phục mật khẩu — gửi OTP tới số điện thoại.</summary>
    public class ForgotPasswordRequest
    {
        [Required(ErrorMessage = "Số điện thoại là bắt buộc.")]
        public string Phone { get; set; } = string.Empty;
    }
}
