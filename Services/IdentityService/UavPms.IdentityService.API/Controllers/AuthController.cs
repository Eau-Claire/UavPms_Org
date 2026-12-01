using Microsoft.AspNetCore.Mvc;
using UavPms.IdentityService.Domain.Enums;
using Asp.Versioning;
using MediatR;
using UavPms.IdentityService.Application.Features.Auth.Commands.Login;
using UavPms.IdentityService.Application.Features.Auth.Commands.RefreshToken;
using UavPms.IdentityService.Application.Features.Auth.Commands.ResetPassword;
using UavPms.IdentityService.Application.Features.Auth.Commands.SendOtp;
using UavPms.IdentityService.Application.Features.Auth.Commands.VerifyOtp;

namespace UavPms.IdentityService.API.Controllers;

[ApiController]
[Route("api/v{version:apiVersion}/auth")]
[ApiVersion("1.0")]
public class AuthController : ControllerBase
{
    private readonly ISender _mediator;
    private readonly UavPms.Shared.Contracts.Interfaces.ISystemSettingService _systemSettingService;

    public AuthController(ISender mediator, UavPms.Shared.Contracts.Interfaces.ISystemSettingService systemSettingService)
    {
        _mediator = mediator;
        _systemSettingService = systemSettingService;
    }
    
    private async Task AppendDeviceTrustCookieAsync(string? deviceTrustToken)
    {
        if (string.IsNullOrEmpty(deviceTrustToken)) return;

        var tokenSettings = await _systemSettingService.GetTokenSettingsAsync();
        var env = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        var isDev = string.IsNullOrEmpty(env) || env.Equals("Development", StringComparison.OrdinalIgnoreCase);

        var cookieOptions = new CookieOptions
        {
            HttpOnly = true,
            Secure = !isDev,
            SameSite = isDev ? SameSiteMode.Lax : SameSiteMode.None,
            Expires = DateTime.UtcNow.AddDays(tokenSettings.DeviceTrustDays)
        };
        Response.Cookies.Append("device_trust_token", deviceTrustToken, cookieOptions);
    }
    
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var deviceTrustToken = request.DeviceTrustToken;
        if (string.IsNullOrWhiteSpace(deviceTrustToken))
        {
            deviceTrustToken = Request.Cookies["device_trust_token"];
        }
        if (string.IsNullOrWhiteSpace(deviceTrustToken))
        {
            deviceTrustToken = Request.Headers["X-Device-Trust-Token"].ToString();
        }
        if (string.IsNullOrWhiteSpace(deviceTrustToken))
        {
            deviceTrustToken = null;
        }

        var userAgent = Request.Headers["User-Agent"].ToString();
        var command = new LoginCommand(request.Email, request.Password, deviceTrustToken, userAgent);
        var result  = await _mediator.Send(command);

        if (result.OtpRequired)
        {
            return Ok(new ApiResponse(true, "OTP required", new
            {
                result.Email,
                result.OtpExpiresInSeconds,
                result.OtpExpiresAt,
                result.ResendCooldownSeconds
            }));
        }

        await AppendDeviceTrustCookieAsync(result.DeviceTrustToken);

        return Ok(new ApiResponse(true, "Success", new
        {
            result.AccessToken,
            result.TokenType,
            result.RefreshToken,
            result.ExpiresIn,
            result.DeviceTrustToken,
            result.User
        }));
    }

    [HttpPost("otp/send")]
    public async Task<IActionResult> SendOtp([FromBody] SendOtpRequest request)
    {
        var command = new SendOtpCommand(request.Email, request.Purpose, true);
        var timing = await _mediator.Send(command);
        return Ok(new ApiResponse(true, "OTP sent successfully.", timing));
    }

    [HttpPost("otp/verify")]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequest request)
    {
        var userAgent = Request.Headers["User-Agent"].ToString();
        var command = new VerifyOtpCommand(request.Email, request.Otp, request.Purpose, userAgent);
        var result  = await _mediator.Send(command);
        
        if (result.Success && result.AuthResult != null)
        {
            await AppendDeviceTrustCookieAsync(result.AuthResult.DeviceTrustToken);
        }
        
        return Ok(new ApiResponse(true, "Verification success.", result));
    }

    [HttpPost("refresh-token")]
    public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request)
    {
        var userAgent = Request.Headers["User-Agent"].ToString();
        var command = new RefreshTokenCommand(request.RefreshToken, userAgent);
        var result = await _mediator.Send(command);

        return Ok(new ApiResponse(true, "Token refreshed successfully.", new
        {
            result.AccessToken,
            result.TokenType,
            result.RefreshToken,
            result.ExpiresIn,
            result.User
        }));
    }

    [HttpPost("validate-session")]
    public async Task<IActionResult> ValidateSession(
        [FromBody] RefreshTokenRequest request,
        [FromServices] UavPms.IdentityService.Domain.Interfaces.Repositories.IGenericRepository<UavPms.IdentityService.Domain.Entities.RefreshToken> refreshTokenRepository)
    {
        if (string.IsNullOrWhiteSpace(request?.RefreshToken))
            return Unauthorized(new ApiResponse(false, "RefreshToken is required."));

        var hash = UavPms.IdentityService.Application.Common.Utilities.TokenHasher.Hash(request.RefreshToken);
        var tokens = await refreshTokenRepository.FindAsync(
            x => x.TokenHash == hash && x.RevokedAt == null && x.ExpiresAt > DateTime.UtcNow,
            track: false);

        if (!tokens.Any())
            return Unauthorized(new ApiResponse(false, "SESSION_TERMINATED", null, null, "SESSION_TERMINATED"));

        return Ok(new ApiResponse(true, "Session active."));
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        var command = new ResetPasswordCommand(request.VerificationToken, request.NewPassword);
        await _mediator.Send(command);
        return Ok(new ApiResponse(true, "Password reset successfully."));
    }
}


public class LoginRequest
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string? DeviceTrustToken { get; set; }
}

public record RefreshTokenRequest(string RefreshToken);
public record SendOtpRequest(string Email, OtpPurpose Purpose);
public record VerifyOtpRequest(string Email, string Otp, OtpPurpose Purpose);
public record ResetPasswordRequest(string VerificationToken, string NewPassword);
