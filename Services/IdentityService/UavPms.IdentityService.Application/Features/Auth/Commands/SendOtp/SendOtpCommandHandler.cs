using MediatR;
using Microsoft.AspNetCore.Http;
using UavPms.IdentityService.Application.Common.Exceptions;
using UavPms.IdentityService.Application.Features.Auth.DTOs;
using UavPms.IdentityService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.IdentityService.Application.Features.Auth.Commands.SendOtp;

public class SendOtpCommandHandler : IRequestHandler<SendOtpCommand, OtpTimingDto>
{
    private readonly IOtpService _otpService;
    private readonly IEnumerable<IOtpPurposeHandler> _otpHandlers;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ISystemSettingService _systemSettingService;

    public SendOtpCommandHandler(
        IOtpService otpService,
        IEnumerable<IOtpPurposeHandler> otpHandlers,
        IHttpContextAccessor httpContextAccessor,
        ISystemSettingService systemSettingService)
    {
        _otpService = otpService;
        _otpHandlers = otpHandlers;
        _httpContextAccessor = httpContextAccessor;
        _systemSettingService = systemSettingService;
    }
    
    public async Task<OtpTimingDto> Handle(SendOtpCommand request, CancellationToken cancellationToken)
    {
        var handler = _otpHandlers.FirstOrDefault(h => h.Purpose == request.OtpPurpose);
        if (handler == null)
        {
            throw new BusinessRuleException($"Unsupported OTP purpose: {request.OtpPurpose}");
        }
        
        var currentUser = _httpContextAccessor.HttpContext?.User;
        var precondition = await handler.ValidatePreconditionAsync(request.Email, currentUser);

        if (!precondition.IsValid)
        {
            throw new BusinessRuleException(precondition.Message);
        }
        
        var targetEmail = precondition.ResolvedEmail ?? request.Email;
        var result = await _otpService.GenerateAndSendOtpAsync(targetEmail, request.OtpPurpose, request.IsResend);
        if (!result.Success)
        {
            throw new BusinessRuleException(result.Message);
        }

        return OtpTimingDto.From(await _systemSettingService.GetOtpSettingsAsync(cancellationToken));
    }
}