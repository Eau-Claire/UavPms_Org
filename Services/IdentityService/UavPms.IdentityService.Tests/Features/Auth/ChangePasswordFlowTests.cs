using System.Security.Claims;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using UavPms.IdentityService.API.Controllers;
using UavPms.IdentityService.Application.Common.Exceptions;
using UavPms.IdentityService.Application.Common.Options;
using UavPms.IdentityService.Application.Common.Services;
using UavPms.IdentityService.Application.Common.Utilities;
using UavPms.IdentityService.Application.Features.Auth.Commands.Login;
using UavPms.IdentityService.Application.Features.Auth.Commands.ResetPassword;
using UavPms.IdentityService.Application.Features.Auth.DTOs;
using UavPms.IdentityService.Domain.Entities;
using UavPms.IdentityService.Domain.Enums;
using UavPms.IdentityService.Domain.Interfaces.Services;
using UavPms.IdentityService.Infrastructure.Persistence;
using UavPms.IdentityService.Infrastructure.Repositories;
using UavPms.IdentityService.Infrastructure.Services;
using Xunit;
using RefreshTokenEntity = UavPms.IdentityService.Domain.Entities.RefreshToken;

namespace UavPms.IdentityService.Tests.Features.Auth;

/// <summary>
/// BR-020 / BR-021: change-password và reset-password chạy với BCrypt, repository EF, LoginCommandHandler và
/// UserTokenService thật; chỉ OTP/Redis được giả lập.
/// </summary>
public class ChangePasswordFlowTests
{
    private const string Email = "change.pwd@uavpms.vn";
    private const string OldPassword = "OldPass@2026";
    private const string NewPassword = "NewPass@2026";
    private const string DeviceToken = "trusted-device-token-before-change";

    private sealed class Harness
    {
        public required ApplicationDbContext Db { get; init; }
        public required Guid UserId { get; init; }
        public required UserController Controller { get; init; }
        public required LoginCommandHandler Login { get; init; }
        public required Mock<IOtpService> Otp { get; init; }
        public required ResetPasswordCommandHandler Reset { get; init; }

        public Task<AuthResultDto> LoginAsync(string password, string? deviceToken = DeviceToken) =>
            Login.Handle(new LoginCommand(Email, password, deviceToken, "xunit"), CancellationToken.None);
    }

    private static async Task<Harness> CreateHarnessAsync()
    {
        var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase($"change-pwd-{Guid.NewGuid():N}").Options,
            Mock.Of<ICurrentUserServices>());

        var hasher = new BCryptPasswordHasher();
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = Email,
            FullName = "Change Password User",
            PasswordHash = hasher.Hash(OldPassword),
            Status = UserStatus.Active,
            IsEmailVerified = true
        };
        db.Users.Add(user);
        db.TrustedDevices.Add(new TrustedDevice
        {
            UserId = user.Id,
            DeviceTokenHash = TokenHasher.Hash(DeviceToken),
            ExpiresAt = DateTime.UtcNow.AddDays(30),
            LastUsedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var userRepo = new UserRepository(db);
        var refreshTokenRepo = new GenericRepository<RefreshTokenEntity>(db);
        var trustedDeviceRepo = new GenericRepository<TrustedDevice>(db);
        var uow = new UnitOfWork(db);
        var settings = new SystemSettingService(db, NullLogger<SystemSettingService>.Instance);
        settings.InvalidateCache();
        var jwtOptions = Options.Create(new JwtOptions
        {
            SecretKey = "uavpms_change_password_flow_test_secret_key_2026!",
            Issuer = "UavPms.IdentityService",
            Audience = "UavPms.Client",
            ExpiryMinutes = 30
        });
        var tokens = new UserTokenService(new JwtProvider(jwtOptions), refreshTokenRepo, uow, jwtOptions, settings);

        var otp = new Mock<IOtpService>();
        otp.Setup(o => o.GenerateAndSendOtpAsync(It.IsAny<string>(), OtpPurpose.Login, It.IsAny<bool>()))
            .ReturnsAsync((true, "OTP sent"));

        var revoker = new UserSessionRevoker(refreshTokenRepo, trustedDeviceRepo);
        var controller = new UserController(
            userRepo, new GenericRepository<Role>(db), hasher, uow, otp.Object, Mock.Of<ISender>(), revoker)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }, "test"))
                }
            }
        };

        return new Harness
        {
            Db = db,
            UserId = user.Id,
            Controller = controller,
            Login = new LoginCommandHandler(userRepo, hasher, tokens, otp.Object, trustedDeviceRepo,
                NullLogger<LoginCommandHandler>.Instance),
            Otp = otp,
            Reset = new ResetPasswordCommandHandler(otp.Object, userRepo, hasher, uow, revoker)
        };
    }

    private static string? ErrorCodeOf(IActionResult result) =>
        ((result as ObjectResult)?.Value as ApiResponse)?.ErrorCode;

    private async Task<string> StoredHashAsync(Harness h)
    {
        h.Db.ChangeTracker.Clear();
        return (await h.Db.Users.SingleAsync(u => u.Id == h.UserId)).PasswordHash;
    }

    // Test 1: đúng mật khẩu cũ -> 200; mật khẩu mới đăng nhập được, mật khẩu cũ bị từ chối.
    [Fact]
    public async Task ChangePassword_WithCorrectOldPassword_ChangesPassword()
    {
        var h = await CreateHarnessAsync();
        (await h.LoginAsync(OldPassword)).AccessToken.Should().NotBeNullOrEmpty();

        var result = await h.Controller.ChangePassword(new ChangePasswordRequest(OldPassword, NewPassword));

        result.Should().BeOfType<OkObjectResult>();
        var withNew = await h.LoginAsync(NewPassword, deviceToken: null);
        withNew.OtpRequired.Should().BeTrue("mật khẩu mới đúng, chỉ còn bước OTP vì thiết bị cũ đã bị thu hồi");
        var withOld = () => h.LoginAsync(OldPassword, deviceToken: null);
        await withOld.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    // Test 2: sai mật khẩu cũ -> 400 INVALID_OLD_PASSWORD, hash không đổi.
    [Fact]
    public async Task ChangePassword_WithWrongOldPassword_IsRejectedAndPasswordUnchanged()
    {
        var h = await CreateHarnessAsync();
        var before = await StoredHashAsync(h);

        var result = await h.Controller.ChangePassword(new ChangePasswordRequest("Wrong@2026x", NewPassword));

        result.Should().BeOfType<BadRequestObjectResult>();
        ErrorCodeOf(result).Should().Be("INVALID_OLD_PASSWORD");
        (await StoredHashAsync(h)).Should().Be(before);
    }

    // Test 3: thiếu cả oldPassword lẫn X-StepUp-Token -> 400, hash không đổi (BR-020).
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task ChangePassword_WithoutOldPasswordOrStepUpToken_Returns400(string? oldPassword)
    {
        var h = await CreateHarnessAsync();
        var before = await StoredHashAsync(h);

        var result = await h.Controller.ChangePassword(new ChangePasswordRequest(oldPassword, NewPassword));

        result.Should().BeOfType<BadRequestObjectResult>();
        ErrorCodeOf(result).Should().Be("CURRENT_CREDENTIAL_REQUIRED");
        (await StoredHashAsync(h)).Should().Be(before);
    }

    // Test 4: đổi thành công thu hồi mọi RefreshToken và TrustedDevice của user (BR-021).
    [Fact]
    public async Task ChangePassword_RevokesRefreshTokensAndTrustedDevices()
    {
        var h = await CreateHarnessAsync();
        (await h.LoginAsync(OldPassword)).RefreshToken.Should().NotBeNullOrEmpty();

        var result = await h.Controller.ChangePassword(new ChangePasswordRequest(OldPassword, NewPassword));

        result.Should().BeOfType<OkObjectResult>();
        h.Db.ChangeTracker.Clear();
        (await h.Db.RefreshTokens.Where(t => t.UserId == h.UserId).ToListAsync())
            .Should().NotBeEmpty().And.OnlyContain(t => t.RevokedAt != null);
        (await h.Db.TrustedDevices.Where(d => d.UserId == h.UserId).ToListAsync()).Should().BeEmpty();

        // Thiết bị tin cậy cũ không còn bỏ qua OTP được nữa.
        (await h.LoginAsync(NewPassword)).OtpRequired.Should().BeTrue();
    }

    // Đúng 8 ký tự, đủ hoa/thường/số/đặc biệt: mốc nhỏ nhất được chấp nhận.
    [Fact]
    public void PasswordPolicy_AcceptsMinimalStrongPassword() =>
        PasswordPolicy.IsStrong("Abcde1!x").Should().BeTrue();

    [Theory]
    [InlineData("Ab1!xyz")]       // < 8 ký tự
    [InlineData("alllower1!")]    // thiếu chữ hoa
    [InlineData("ALLUPPER1!")]    // thiếu chữ thường
    [InlineData("NoDigits!!")]    // thiếu chữ số
    [InlineData("NoSpecial12")]   // thiếu ký tự đặc biệt
    public async Task ChangePassword_WithWeakNewPassword_Returns400(string weak)
    {
        var h = await CreateHarnessAsync();
        var before = await StoredHashAsync(h);

        var result = await h.Controller.ChangePassword(new ChangePasswordRequest(OldPassword, weak));

        ErrorCodeOf(result).Should().Be(PasswordPolicy.WeakPasswordCode);
        (await StoredHashAsync(h)).Should().Be(before);
    }

    [Fact]
    public async Task ChangePassword_WithSameAsCurrentPassword_Returns400()
    {
        var h = await CreateHarnessAsync();

        var result = await h.Controller.ChangePassword(new ChangePasswordRequest(OldPassword, OldPassword));

        ErrorCodeOf(result).Should().Be("PASSWORD_REUSED");
        (await h.Db.TrustedDevices.CountAsync(d => d.UserId == h.UserId)).Should().Be(1, "từ chối thì không thu hồi phiên");
    }

    // Step-Up token hợp lệ thay cho mật khẩu cũ; token chỉ bị tiêu khi đổi thành công.
    [Fact]
    public async Task ChangePassword_WithValidStepUpToken_ChangesPasswordAndConsumesToken()
    {
        var h = await CreateHarnessAsync();
        h.Otp.Setup(o => o.GetStepUpTokenAsync(h.UserId.ToString(), "ChangePassword")).ReturnsAsync("step-up-123");
        h.Controller.HttpContext.Request.Headers["X-StepUp-Token"] = "step-up-123";

        var weak = await h.Controller.ChangePassword(new ChangePasswordRequest(null, "weak"));
        ErrorCodeOf(weak).Should().Be(PasswordPolicy.WeakPasswordCode);
        h.Otp.Verify(o => o.DeleteStepUpTokenAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);

        var result = await h.Controller.ChangePassword(new ChangePasswordRequest(null, NewPassword));

        result.Should().BeOfType<OkObjectResult>();
        h.Otp.Verify(o => o.DeleteStepUpTokenAsync(h.UserId.ToString(), "ChangePassword"), Times.Once);
        (await h.LoginAsync(NewPassword, deviceToken: null)).OtpRequired.Should().BeTrue();
    }

    [Fact]
    public async Task ChangePassword_WithInvalidStepUpToken_Returns403()
    {
        var h = await CreateHarnessAsync();
        h.Otp.Setup(o => o.GetStepUpTokenAsync(h.UserId.ToString(), "ChangePassword")).ReturnsAsync("real-token");
        h.Controller.HttpContext.Request.Headers["X-StepUp-Token"] = "forged-token";

        var result = await h.Controller.ChangePassword(new ChangePasswordRequest(null, NewPassword));

        (result as ObjectResult)!.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    // reset-password: cùng chính sách độ mạnh và cùng thu hồi phiên.
    [Fact]
    public async Task ResetPassword_RevokesSessions_AndRejectsWeakPassword()
    {
        var h = await CreateHarnessAsync();
        (await h.LoginAsync(OldPassword)).RefreshToken.Should().NotBeNullOrEmpty();
        h.Otp.Setup(o => o.GetVerificationTokenEmailAsync(It.IsAny<string>())).ReturnsAsync(Email);

        var weak = () => h.Reset.Handle(new ResetPasswordCommand("verify-token", "weakpass"), CancellationToken.None);
        (await weak.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be(PasswordPolicy.WeakPasswordCode);
        h.Otp.Verify(o => o.GetVerificationTokenEmailAsync(It.IsAny<string>()), Times.Never);

        await h.Reset.Handle(new ResetPasswordCommand("verify-token", NewPassword), CancellationToken.None);

        h.Db.ChangeTracker.Clear();
        (await h.Db.RefreshTokens.Where(t => t.UserId == h.UserId).ToListAsync())
            .Should().OnlyContain(t => t.RevokedAt != null);
        (await h.Db.TrustedDevices.Where(d => d.UserId == h.UserId).ToListAsync()).Should().BeEmpty();
        (await h.LoginAsync(NewPassword, deviceToken: null)).OtpRequired.Should().BeTrue();
    }
}
