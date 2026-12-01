using UavPms.IdentityService.Domain.Entities;

namespace UavPms.IdentityService.Domain.Interfaces.Services;

public interface IJwtProvider
{
    /// <summary>Access token hết hạn sau <paramref name="expiryMinutes"/> phút (Auth:AccessTokenExpiryMinutes); null thì dùng JwtOptions.</summary>
    string GenerateAccessToken(User user, IList<string> roles, int? expiryMinutes = null);
    string GenerateRefreshToken();
    string GenerateStepUpToken(User user, string purpose);
    string GenerateStepUpToken(User user, string purpose, int expiryMinutes);
}