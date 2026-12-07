using FluentValidation;
using System.Linq.Expressions;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.Regions.Commands;

/// <summary>Luật chung cho mã, tên, mô tả và phân cấp vùng 2 cấp khi tạo và khi sửa.</summary>
public static class RegionFieldRules
{
    /// <summary>Mã trùng (kể cả khu vực đã xóa mềm, vì index unique trên DB tính cả chúng) trả 409.</summary>
    public const string DuplicateCodeError = "DUPLICATE_RESOURCE";

    public static void Apply<T>(
        AbstractValidator<T> validator,
        Expression<Func<T, string>> code,
        Expression<Func<T, string>> name,
        Expression<Func<T, string?>> description)
    {
        validator.RuleFor(code).NotEmpty().WithMessage("Mã khu vực là bắt buộc.")
            .Must(value => value.Trim().Length <= Region.CodeMaxLength)
            .WithMessage($"Mã khu vực tối đa {Region.CodeMaxLength} ký tự.");
        validator.RuleFor(name).NotEmpty().WithMessage("Tên khu vực là bắt buộc.")
            .Must(value => value.Trim().Length <= Region.NameMaxLength)
            .WithMessage($"Tên khu vực tối đa {Region.NameMaxLength} ký tự.");
        validator.RuleFor(description)
            .Must(value => value == null || value.Trim().Length <= Region.DescriptionMaxLength)
            .WithMessage($"Mô tả khu vực tối đa {Region.DescriptionMaxLength} ký tự.");
    }

    // Mã lưu dạng in hoa, bỏ khoảng trắng hai đầu để "hcm-q1-bn " và "HCM-Q1-BN" là một.
    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    public static string? NormalizeDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    public static async Task<(string NormalizedType, Guid? ParentId)> ValidateHierarchyAsync(
        IRegionRepository regionRepository,
        string? rawType,
        Guid? parentId,
        Guid? currentRegionId = null,
        CancellationToken cancellationToken = default)
    {
        if (!RegionTypes.TryNormalize(rawType, out var normalizedType))
        {
            throw new BusinessRuleException(
                RegionOperationalRules.TypeInvalidError,
                "Loại khu vực không hợp lệ. Chỉ chấp nhận City, Province (Cấp 1) hoặc Ward, Commune (Cấp 2).");
        }

        if (RegionTypes.IsLevel1(normalizedType))
        {
            if (parentId.HasValue)
            {
                throw new BusinessRuleException(
                    RegionOperationalRules.ParentInvalidError,
                    "Khu vực Cấp 1 (Tỉnh/Thành phố) không được có khu vực cha.");
            }

            return (normalizedType, null);
        }

        if (!parentId.HasValue || parentId.Value == Guid.Empty)
        {
            throw new BusinessRuleException(
                RegionOperationalRules.ParentRequiredError,
                "Khu vực Cấp 2 (Phường/Xã) bắt buộc phải chọn khu vực cha Cấp 1.");
        }

        if (currentRegionId.HasValue && parentId.Value == currentRegionId.Value)
        {
            throw new BusinessRuleException(
                RegionOperationalRules.ParentInvalidError,
                "Khu vực không thể chọn chính mình làm khu vực cha.");
        }

        var parent = await regionRepository.GetByIdUnscopedAsync(parentId.Value, cancellationToken);
        if (parent == null || parent.IsDeleted || !parent.IsActive || !RegionTypes.IsLevel1(parent.Type))
        {
            throw new BusinessRuleException(
                RegionOperationalRules.ParentInvalidError,
                "Khu vực cha phải là khu vực Cấp 1 (Tỉnh/Thành phố) đang hoạt động.");
        }

        return (normalizedType, parent.Id);
    }
}
