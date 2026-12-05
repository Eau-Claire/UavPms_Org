using FluentValidation;
using System.Linq.Expressions;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Application.Features.Regions.Commands;

/// <summary>Luật chung cho mã và tên khu vực khi tạo và khi sửa.</summary>
public static class RegionFieldRules
{
    /// <summary>Mã trùng (kể cả khu vực đã xóa mềm, vì index unique trên DB tính cả chúng) trả 409.</summary>
    public const string DuplicateCodeError = "DUPLICATE_RESOURCE";

    public static void Apply<T>(
        AbstractValidator<T> validator,
        Expression<Func<T, string>> code,
        Expression<Func<T, string>> name)
    {
        validator.RuleFor(code).NotEmpty().WithMessage("Mã khu vực là bắt buộc.")
            .Must(value => value.Trim().Length <= Region.CodeMaxLength)
            .WithMessage($"Mã khu vực tối đa {Region.CodeMaxLength} ký tự.");
        validator.RuleFor(name).NotEmpty().WithMessage("Tên khu vực là bắt buộc.")
            .Must(value => value.Trim().Length <= Region.NameMaxLength)
            .WithMessage($"Tên khu vực tối đa {Region.NameMaxLength} ký tự.");
    }

    // Mã lưu dạng in hoa, bỏ khoảng trắng hai đầu để "hcm-q1-bn " và "HCM-Q1-BN" là một.
    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();
}
