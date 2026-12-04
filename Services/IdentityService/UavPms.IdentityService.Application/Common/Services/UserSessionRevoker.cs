using UavPms.IdentityService.Application.Common.Interfaces;
using UavPms.IdentityService.Domain.Entities;
using UavPms.IdentityService.Domain.Interfaces.Repositories;
using RefreshTokenEntity = UavPms.IdentityService.Domain.Entities.RefreshToken;

namespace UavPms.IdentityService.Application.Common.Services;

/// <summary>Dùng khi đổi hoặc đặt lại mật khẩu: phiên cũ và thiết bị tin cậy cũ không được dùng tiếp.</summary>
public class UserSessionRevoker : IUserSessionRevoker
{
    private readonly IGenericRepository<RefreshTokenEntity> _refreshTokenRepository;
    private readonly IGenericRepository<TrustedDevice> _trustedDeviceRepository;

    public UserSessionRevoker(
        IGenericRepository<RefreshTokenEntity> refreshTokenRepository,
        IGenericRepository<TrustedDevice> trustedDeviceRepository)
    {
        _refreshTokenRepository = refreshTokenRepository;
        _trustedDeviceRepository = trustedDeviceRepository;
    }

    public async Task RevokeAllAsync(Guid userId)
    {
        var revokedAt = DateTime.UtcNow;
        var activeTokens = await _refreshTokenRepository.FindAsync(
            x => x.UserId == userId && x.RevokedAt == null, track: true);
        foreach (var token in activeTokens)
        {
            token.RevokedAt = revokedAt;
            await _refreshTokenRepository.UpdateAsync(token);
        }

        // TrustedDevice không có cột thu hồi nên xóa mềm (query filter IsDeleted ẩn nó khỏi login); lần sau phải qua OTP lại.
        var trustedDevices = await _trustedDeviceRepository.FindAsync(x => x.UserId == userId, track: true);
        foreach (var device in trustedDevices)
        {
            await _trustedDeviceRepository.DeleteAsync(device);
        }
    }
}
