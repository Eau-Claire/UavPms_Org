using System;
using System.Threading;
using System.Threading.Tasks;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Media;

namespace UavPms.AIInspectionService.Application.Features.MediaReview;

/// <summary>
/// Guard dùng chung cho mọi thao tác Analyst trên media của Mission:
/// kiểm tra Mission tồn tại, quyền CanReviewAsync, trạng thái 7b, và media thuộc đúng Mission.
/// </summary>
internal static class AnalystMediaAccessGuard
{
    public static async Task<(Mission Mission, InspectionMedia Media)> LoadAndAuthorizeAsync(
        Guid missionId,
        Guid mediaId,
        IGenericRepository<Mission> missionRepo,
        IGenericRepository<InspectionMedia> mediaRepo,
        IMissionAccessPolicy accessPolicy,
        CancellationToken ct)
    {
        var mission = await missionRepo.GetByIdAsync(missionId, false, ct);
        if (mission == null || mission.IsDeleted)
            throw new NotFoundException(nameof(Mission), missionId);

        if (!await accessPolicy.CanReviewAsync(mission))
            throw new ForbiddenException("DEFECT_REVIEW_DENIED");

        var stateErr = InspectionMediaStates.ValidateMissionStatusForAnalyst(mission.Status);
        if (stateErr.HasValue)
            throw new BusinessRuleException(stateErr.Value.ErrorCode, stateErr.Value.Message);

        var media = await mediaRepo.GetByIdAsync(mediaId, true, ct);
        if (media == null || media.IsDeleted || media.MissionId != missionId)
            throw new NotFoundException(nameof(InspectionMedia), mediaId);

        return (mission, media);
    }
}
