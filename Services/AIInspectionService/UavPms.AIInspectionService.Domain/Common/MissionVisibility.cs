using System;
using System.Collections.Generic;

namespace UavPms.AIInspectionService.Domain.Common;

/// <summary>
/// Nhiệm vụ (và defect của nhiệm vụ) mà người gọi được xem, dùng để lọc ngay trong SQL:
/// tất cả (SystemAdmin), hoặc nhiệm vụ mình đang được giao, nhiệm vụ standalone của chính mình,
/// hay nhiệm vụ thuộc các vùng <see cref="RegionIds"/>. <see cref="RegionIds"/> chỉ có giá trị khi người gọi là Manager.
/// </summary>
public sealed record MissionVisibility(bool All, Guid UserId, IReadOnlyCollection<Guid> RegionIds)
{
    public IReadOnlyCollection<Guid> AssignedRegionIds { get; init; } = Array.Empty<Guid>();
    public IReadOnlyCollection<string> AssignmentRoles { get; init; } = Array.Empty<string>();
    public bool CanViewStandalone { get; init; }
    public static MissionVisibility Everything { get; } = new(true, Guid.Empty, Array.Empty<Guid>());
}
