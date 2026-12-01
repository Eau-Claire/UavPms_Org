using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.IdentityService.Application.Common.Interfaces;
using UavPms.IdentityService.Application.Common.Utilities;
using UavPms.IdentityService.Application.Features.Auth.Commands.Login;
using UavPms.IdentityService.Application.Features.Auth.DTOs;
using UavPms.IdentityService.Domain.Entities;
using UavPms.IdentityService.Domain.Enums;
using UavPms.IdentityService.Domain.Interfaces.Repositories;
using UavPms.IdentityService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.IdentityService.Tests.Features.Auth;

/// <summary>
/// Đăng nhập bằng thiết bị tin cậy gia hạn thiết bị theo Auth:DeviceTrustDays (System Settings), không cứng 30 ngày.
/// </summary>
public class TrustedDeviceDaysFromSettingsTests
{
    [Fact]
    public async Task TrustedDeviceLogin_ExtendsByConfiguredDays()
    {
        var user = new User
        {
            Id = Guid.NewGuid(), Email = "user@test.com", FullName = "U", PasswordHash = "h", Status = UserStatus.Active, IsEmailVerified = true,
            UserRoles = new List<UserRole> { new() { Role = new Role { Id = 1, RoleName = "Technician" } } }
        };
        const string deviceToken = "device-token";
        var device = new TrustedDevice { UserId = user.Id, DeviceTokenHash = TokenHasher.Hash(deviceToken), ExpiresAt = DateTime.UtcNow.AddDays(1) };
        var users = new Mock<IUserRepository>();
        users.Setup(r => r.GetByEmailWithRolesAsync(user.Email)).ReturnsAsync(user);
        var hasher = new Mock<IPasswordHasher>();
        hasher.Setup(h => h.Verify(It.IsAny<string>(), It.IsAny<string>())).Returns(true);
        var devices = new Mock<IGenericRepository<TrustedDevice>>();
        devices.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<TrustedDevice, bool>>>(), It.IsAny<bool>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<TrustedDevice, bool>> p, bool _) => new[] { device }.Where(p.Compile()).ToList());
        var tokens = new Mock<IUserTokenService>();
        tokens.Setup(t => t.IssueTokensAsync(user, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthResultDto { Success = true });
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(s => s.GetTokenSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new TokenSettingsDto(DeviceTrustDays: 3));

        var handler = new LoginCommandHandler(users.Object, hasher.Object, tokens.Object, Mock.Of<IOtpService>(), devices.Object,
            Mock.Of<ILogger<LoginCommandHandler>>(), settings.Object);
        await handler.Handle(new LoginCommand(user.Email, "pw", deviceToken, "agent"), CancellationToken.None);

        device.ExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddDays(3), TimeSpan.FromMinutes(1));
    }
}
