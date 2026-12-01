using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using UavPms.IdentityService.Application.Common.Interfaces;
using UavPms.IdentityService.Application.Common.Options;
using UavPms.IdentityService.Application.Common.Utilities;
using UavPms.IdentityService.Application.Features.Auth.DTOs;
using UavPms.IdentityService.Domain.Entities;
using UavPms.IdentityService.Domain.Interfaces.Repositories;
using UavPms.IdentityService.Domain.Interfaces.Services;
using RefreshTokenEntity = UavPms.IdentityService.Domain.Entities.RefreshToken;

using Microsoft.Extensions.Options;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.IdentityService.Application.Common.Services;

public class UserTokenService : IUserTokenService
{
    private readonly IJwtProvider _jwtProvider;
    private readonly IGenericRepository<RefreshTokenEntity> _refreshTokenRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly JwtOptions _jwtOptions;
    private readonly ISystemSettingService _systemSettingService;

    public UserTokenService(
        IJwtProvider jwtProvider,
        IGenericRepository<RefreshTokenEntity> refreshTokenRepository,
        IUnitOfWork unitOfWork,
        IOptions<JwtOptions> jwtOptions,
        ISystemSettingService systemSettingService)
    {
        _jwtProvider = jwtProvider;
        _refreshTokenRepository = refreshTokenRepository;
        _unitOfWork = unitOfWork;
        _jwtOptions = jwtOptions.Value;
        _systemSettingService = systemSettingService;
    }

    public async Task<AuthResultDto> IssueTokensAsync(
        User user, 
        string? userAgent, 
        string? deviceTrustToken = null, 
        CancellationToken cancellationToken = default)
    {
        var tokenSettings = await _systemSettingService.GetTokenSettingsAsync(cancellationToken);

        // 1. Trích xuất danh sách Roles của user
        var roles = user.UserRoles?.Select(r => r.Role!.RoleName).ToList() ?? new();

        // 2. Thời hạn AccessToken lấy từ System Settings (hoặc JwtOptions mặc định); cùng giá trị cho JWT và expiresIn
        // để FE làm mới token đúng lúc token thật hết hạn.
        var expiryMinutes = tokenSettings.AccessTokenExpiryMinutes > 0
            ? tokenSettings.AccessTokenExpiryMinutes
            : _jwtOptions.ExpiryMinutes;

        // 3. Sinh Access Token và Refresh Token
        var accessToken = _jwtProvider.GenerateAccessToken(user, roles, expiryMinutes);
        var refreshToken = _jwtProvider.GenerateRefreshToken();

        // 4. Chính sách đăng nhập đơn thiết bị (Single Active Session):
        // Thu hồi toàn bộ Refresh Token đang hoạt động trước đó của người dùng
        var activeTokens = await _refreshTokenRepository.FindAsync(
            x => x.UserId == user.Id && x.RevokedAt == null,
            track: true);
        foreach (var oldToken in activeTokens)
        {
            oldToken.RevokedAt = DateTime.UtcNow;
            await _refreshTokenRepository.UpdateAsync(oldToken);
        }

        // 5. Tạo entity RefreshToken & Băm RefreshToken với hạn cấu hình động từ database
        var refreshTokenEntity = new RefreshTokenEntity
        {
            UserId = user.Id,
            TokenHash = TokenHasher.Hash(refreshToken),
            ExpiresAt = DateTime.UtcNow.AddDays(tokenSettings.RefreshTokenExpiryDays),
            DeviceInfo = userAgent ?? string.Empty,
            CreatedAt = DateTime.UtcNow,
        };

        await _refreshTokenRepository.AddAsync(refreshTokenEntity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        // 5. Đóng gói DTO kết quả
        var userDto = new AuthUserDto
        {
            Id = user.Id,
            Email = user.Email,
            FullName = user.FullName,
            Roles = roles,
        };

        return AuthResultDto.SuccessResult(accessToken, refreshToken, expiryMinutes * 60, userDto, deviceTrustToken);
    }
}
