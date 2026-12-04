namespace UavPms.IdentityService.Application.Common.Interfaces;

public interface IUserSessionRevoker
{
    /// <summary>
    /// Đánh dấu thu hồi mọi RefreshToken còn hiệu lực và xóa mọi TrustedDevice của user.
    /// Không tự lưu: caller gọi SaveChangesAsync một lần để đổi mật khẩu và thu hồi phiên nằm chung một transaction.
    /// </summary>
    Task RevokeAllAsync(Guid userId);
}
