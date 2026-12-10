using System;
using System.Collections.Generic;

namespace UavPms.AIInspectionService.Domain.Common;

/// <summary>
/// Nhiệm vụ (và defect của nhiệm vụ) mà người gọi được xem, dùng để lọc ngay trong SQL:
/// tất cả (SystemAdmin), hoặc nhiệm vụ mình đang được giao, nhiệm vụ standalone của chính mình,
/// hay nhiệm vụ thuộc vùng gán trực tiếp. Chỉ Manager đọc Draft trong vùng.
/// </summary>
public sealed record MissionVisibility(bool All, Guid UserId, IReadOnlyCollection<Guid> RegionIds)
{
    public IReadOnlyCollection<string> AssignmentRoles { get; init; } = Array.Empty<string>();
    public bool CanViewStandalone { get; init; }
    public bool CanViewDraft { get; init; }
    public bool CanViewAssignedTickets { get; init; }
    public static MissionVisibility Everything { get; } = new(true, Guid.Empty, Array.Empty<Guid>());
}
