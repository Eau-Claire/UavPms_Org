using System.Diagnostics.CodeAnalysis;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.Regions;

/// <summary>
/// Quy tắc dùng chung cho phân cấp vùng 2 cấp và điều kiện gắn vùng vận hành (BE-REQ-209).
/// Chỉ vùng Cấp 2 (Ward/Commune) đang hoạt động mới được gắn tài sản, dự án, UAV, MF01 hoặc phạm vi người dùng.
/// </summary>
public static class RegionOperationalRules
{
    public const string TypeInvalidError = "REGION_TYPE_INVALID";
    public const string ParentRequiredError = "REGION_PARENT_REQUIRED";
    public const string ParentInvalidError = "REGION_PARENT_INVALID";
    public const string LevelNotOperationalError = "REGION_LEVEL_NOT_OPERATIONAL";
    public const string RegionInactiveError = "REGION_INACTIVE";

    public static void EnsureOperational([NotNull] Region? region, Guid regionId)
    {
        if (region == null || region.IsDeleted)
            throw new NotFoundException("Region", regionId);

        EnsureOperational(region);
    }

    public static void EnsureOperational(Region region)
    {
        if (!RegionTypes.IsLevel2(region.Type))
        {
            throw new BusinessRuleException(
                LevelNotOperationalError,
                "Chỉ vùng Cấp 2 (Phường/Xã) đang hoạt động mới được phép gắn tài sản, dự án, UAV, hồ sơ tiền nhiệm vụ hoặc phạm vi người dùng.");
        }

        if (!region.IsActive)
        {
            throw new BusinessRuleException(
                RegionInactiveError,
                "Khu vực này đang ngừng hoạt động và không thể gắn mới hoặc cập nhật.");
        }
    }
}
