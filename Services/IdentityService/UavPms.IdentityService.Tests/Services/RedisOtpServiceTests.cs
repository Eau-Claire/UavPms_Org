using FluentAssertions;
using Moq;
using StackExchange.Redis;
using UavPms.IdentityService.Domain.Enums;
using UavPms.IdentityService.Domain.Interfaces.Services;
using UavPms.IdentityService.Infrastructure.Services;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Settings;
using Xunit;

namespace UavPms.IdentityService.Tests.Services;

// Không còn mã OTP bypass cố định: mã cũ "123456" phải bị từ chối như mọi mã sai.
public class RedisOtpServiceTests
{
    private const string FormerBypassCode = "123456";

    private readonly Mock<IDatabase> _redisDb = new();
    private readonly Mock<IEmailService> _email = new();
    private readonly RedisOtpService _service;

    public RedisOtpServiceTests()
    {
        var redis = new Mock<IConnectionMultiplexer>();
        redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(_redisDb.Object);
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(s => s.GetOtpSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new OtpSettingsDto());
        _service = new RedisOtpService(redis.Object, _email.Object, Mock.Of<IEventPublisher>(), settings.Object);
    }

    [Fact]
    public async Task VerifyOtpAsync_ShouldRejectFormerBypassCode_WhenNoOtpWasIssued()
    {
        _redisDb.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisValue.Null);

        var (isValid, _) = await _service.VerifyOtpAsync("user@test.com", FormerBypassCode, OtpPurpose.Login);

        isValid.Should().BeFalse();
    }

    [Fact]
    public async Task GenerateAndSendOtpAsync_ShouldSendRandomSixDigitCode()
    {
        var sentCodes = new List<string>();
        _email.Setup(e => e.SendOtpEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>()))
            .Callback<string, string, DateTime>((_, code, _) => sentCodes.Add(code))
            .Returns(Task.CompletedTask);

        for (var i = 0; i < 5; i++)
        {
            await _service.GenerateAndSendOtpAsync("user@test.com", OtpPurpose.Login);
        }

        sentCodes.Should().HaveCount(5).And.OnlyContain(code => code.Length == 6 && code.All(char.IsDigit));
        // 5 lần sinh liên tiếp không thể cùng ra một mã nếu mã là ngẫu nhiên
        sentCodes.Distinct().Should().HaveCountGreaterThan(1);
    }
}
