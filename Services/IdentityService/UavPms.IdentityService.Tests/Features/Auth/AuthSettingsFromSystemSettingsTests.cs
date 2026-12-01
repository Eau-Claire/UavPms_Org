using System.IdentityModel.Tokens.Jwt;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using UavPms.IdentityService.Application.Common.Interfaces;
using UavPms.IdentityService.Application.Common.Options;
using UavPms.IdentityService.Application.Common.Services;
using UavPms.IdentityService.Application.Features.Auth.Commands.Login;
using UavPms.IdentityService.Application.Features.Auth.Commands.SendOtp;
using UavPms.IdentityService.Domain.Entities;
using UavPms.IdentityService.Domain.Enums;
using UavPms.IdentityService.Domain.Interfaces.Repositories;
using UavPms.IdentityService.Domain.Interfaces.Services;
using UavPms.IdentityService.Infrastructure.Persistence;
using UavPms.IdentityService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Settings;
using RefreshTokenEntity = UavPms.IdentityService.Domain.Entities.RefreshToken;

namespace UavPms.IdentityService.Tests.Features.Auth;

/// <summary>
/// P1-4: Admin chỉnh Auth:AccessTokenExpiryMinutes / Otp:* trên màn System Settings (OperationsService ghi DB) thì
/// IdentityService áp ngay lần đăng nhập kế tiếp: JWT ký đúng hạn mới, response OTP trả thời hạn + cooldown thật để FE đếm
/// ngược, và không còn cache RAM 60 giây giữ giá trị cũ.
/// </summary>
public class AuthSettingsFromSystemSettingsTests
{
    private static readonly JwtOptions Jwt = new()
    {
        SecretKey = "super_secret_key_123_456_789_0123_345", Issuer = "UavPms", Audience = "UavPms", ExpiryMinutes = 60
    };

    [Fact]
    public async Task IssuedAccessToken_ExpiresAfterConfiguredMinutes_NotJwtOptionsDefault()
    {
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(s => s.GetTokenSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new TokenSettingsDto(AccessTokenExpiryMinutes: 5));
        var refreshTokens = new Mock<IGenericRepository<RefreshTokenEntity>>();
        refreshTokens.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<RefreshTokenEntity, bool>>>(), It.IsAny<bool>()))
            .ReturnsAsync(new List<RefreshTokenEntity>());
        var service = new UserTokenService(new JwtProvider(Options.Create(Jwt)), refreshTokens.Object, Mock.Of<IUnitOfWork>(), Options.Create(Jwt), settings.Object);

        var result = await service.IssueTokensAsync(ActiveUser(), "agent");

        var token = new JwtSecurityTokenHandler().ReadJwtToken(result.AccessToken);
        token.ValidTo.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(5), TimeSpan.FromSeconds(30));
        result.ExpiresIn.Should().Be(300);
    }

    [Fact]
    public async Task LoginNeedingOtp_ReturnsOtpExpiryAndCooldownFromSettings()
    {
        var user = ActiveUser();
        var users = new Mock<IUserRepository>();
        users.Setup(r => r.GetByEmailWithRolesAsync(user.Email)).ReturnsAsync(user);
        var hasher = new Mock<IPasswordHasher>();
        hasher.Setup(h => h.Verify(It.IsAny<string>(), It.IsAny<string>())).Returns(true);
        var handler = new LoginCommandHandler(users.Object, hasher.Object, Mock.Of<IUserTokenService>(), SentOtp(),
            Mock.Of<IGenericRepository<TrustedDevice>>(), Mock.Of<ILogger<LoginCommandHandler>>(), OtpSettings(5, 45));

        var result = await handler.Handle(new LoginCommand(user.Email, "pw", null, "agent"), CancellationToken.None);

        result.OtpRequired.Should().BeTrue();
        result.OtpExpiresInSeconds.Should().Be(300);
        result.ResendCooldownSeconds.Should().Be(45);
        result.OtpExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(5), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task SendOtp_ReturnsOtpExpiryAndCooldownFromSettings()
    {
        var purposeHandler = new Mock<IOtpPurposeHandler>();
        purposeHandler.SetupGet(h => h.Purpose).Returns(OtpPurpose.Login);
        purposeHandler.Setup(h => h.ValidatePreconditionAsync(It.IsAny<string>(), It.IsAny<System.Security.Claims.ClaimsPrincipal?>()))
            .ReturnsAsync(PreconditionResult.Success());
        var handler = new SendOtpCommandHandler(SentOtp(), new[] { purposeHandler.Object }, Mock.Of<IHttpContextAccessor>(), OtpSettings(5, 45));

        var timing = await handler.Handle(new SendOtpCommand("user@test.com", OtpPurpose.Login, true), CancellationToken.None);

        timing.OtpExpiresInSeconds.Should().Be(300);
        timing.ResendCooldownSeconds.Should().Be(45);
        timing.OtpExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(5), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task SettingChangedByOperationsService_IsReadImmediately()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new ApplicationDbContext(options, null);
        var setting = new SystemSetting { Key = SettingKeys.AuthAccessTokenExpiryMinutes, Value = "60" };
        db.SystemSettings.Add(setting);
        await db.SaveChangesAsync();
        var service = new SystemSettingService(db, Mock.Of<ILogger<SystemSettingService>>());
        (await service.GetTokenSettingsAsync()).AccessTokenExpiryMinutes.Should().Be(60);

        // OperationsService ghi DB chung (PUT /system-settings/{key}); IdentityService không nhận được lệnh xóa cache của Ops.
        await using (var other = new ApplicationDbContext(options, null))
        {
            (await other.SystemSettings.SingleAsync(s => s.Key == SettingKeys.AuthAccessTokenExpiryMinutes)).Value = "5";
            await other.SaveChangesAsync();
        }

        (await service.GetTokenSettingsAsync()).AccessTokenExpiryMinutes.Should().Be(5);
    }

    private static IOtpService SentOtp()
    {
        var otp = new Mock<IOtpService>();
        otp.Setup(o => o.GenerateAndSendOtpAsync(It.IsAny<string>(), It.IsAny<OtpPurpose>(), It.IsAny<bool>())).ReturnsAsync((true, "sent"));
        return otp.Object;
    }

    private static ISystemSettingService OtpSettings(int expiryMinutes, int cooldownSeconds)
    {
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(s => s.GetOtpSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new OtpSettingsDto(expiryMinutes, cooldownSeconds));
        return settings.Object;
    }

    private static User ActiveUser() => new()
    {
        Id = Guid.NewGuid(), Email = "user@test.com", FullName = "Test User", PasswordHash = "hash",
        Status = UserStatus.Active, IsEmailVerified = true,
        UserRoles = new List<UserRole> { new() { Role = new Role { Id = 1, RoleName = "Technician" } } }
    };
}
