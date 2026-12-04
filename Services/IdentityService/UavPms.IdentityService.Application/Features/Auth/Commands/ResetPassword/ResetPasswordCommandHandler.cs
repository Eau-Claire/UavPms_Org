using System.Security.Cryptography;
using System.Text;
using MediatR;
using UavPms.IdentityService.Application.Common.Exceptions;
using UavPms.IdentityService.Application.Common.Interfaces;
using UavPms.IdentityService.Application.Common.Utilities;
using UavPms.IdentityService.Domain.Interfaces.Repositories;
using UavPms.IdentityService.Domain.Interfaces.Services;

namespace UavPms.IdentityService.Application.Features.Auth.Commands.ResetPassword;

public class ResetPasswordCommandHandler : IRequestHandler<ResetPasswordCommand>
{
    private readonly IOtpService _otpService;
    private readonly IUserRepository _userRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserSessionRevoker _sessionRevoker;
    public ResetPasswordCommandHandler(
        IOtpService otpService,
        IUserRepository userRepository,
        IPasswordHasher passwordHasher,
        IUnitOfWork unitOfWork,
        IUserSessionRevoker sessionRevoker)
    {
        _otpService = otpService;
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
        _unitOfWork = unitOfWork;
        _sessionRevoker = sessionRevoker;
    }

    public async Task Handle(ResetPasswordCommand request, CancellationToken cancellationToken)
    {
        // Kiểm tra trước khi đụng token, để mật khẩu yếu không làm mất phiên đặt lại mật khẩu.
        if (!PasswordPolicy.IsStrong(request.NewPassword))
        {
            throw new BusinessRuleException(PasswordPolicy.WeakPasswordCode, PasswordPolicy.WeakPasswordMessage);
        }

        var hash = HashToken(request.VerificationToken);
        var email = await _otpService.GetVerificationTokenEmailAsync(hash);
        if (string.IsNullOrEmpty(email))
        {
            throw new BusinessRuleException("Invalid token");
        }
        var user = await _userRepository.GetByEmailWithRolesAsync(email);
        if (user == null)
        {
            throw new NotFoundException("User", email);
        }
        // BR-021: đặt lại mật khẩu thu hồi mọi phiên và thiết bị tin cậy trong cùng một lần lưu.
        user.PasswordHash = _passwordHasher.Hash(request.NewPassword);
        await _userRepository.UpdateAsync(user);
        await _sessionRevoker.RevokeAllAsync(user.Id);
        await _unitOfWork.SaveChangesAsync();
        await _otpService.DeleteVerificationTokenAsync(hash);
    }
    
    private static string HashToken(string token)
    {
        var bytes = Encoding.UTF8.GetBytes(token);
        var hashBytes = SHA256.HashData(bytes);
        return Convert.ToBase64String(hashBytes);
    }
}