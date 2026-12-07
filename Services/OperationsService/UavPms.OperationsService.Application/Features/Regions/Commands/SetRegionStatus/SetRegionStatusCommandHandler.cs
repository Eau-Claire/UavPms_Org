using MediatR;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Regions.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.Regions.Commands.SetRegionStatus;

internal static class RegionStatusRules
{
    public static async Task<RegionDto> SetStatusAsync(
        IRegionRepository regionRepository,
        IMissionRepository missionRepository,
        IUnitOfWork unitOfWork,
        Guid regionId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        var region = await regionRepository.GetByIdAsync(regionId);
        if (region == null || region.IsDeleted)
            throw new NotFoundException("Region", regionId);

        if (region.IsActive && !isActive)
        {
            // Thứ tự chốt theo BE-REQ-208 B3: kiểm tra mission mở trước, sau đó kiểm tra tài sản / vùng con đang hoạt động.
            if (await missionRepository.HasUnfinishedMissionInRegionAsync(region.Id, cancellationToken))
                throw new BusinessRuleException(ConflictErrorCodes.ResourceInActiveMission, "The region still has an unfinished mission.");

            if (await regionRepository.HasActiveAssetsOrChildrenAsync(region.Id, cancellationToken))
                throw new BusinessRuleException(ConflictErrorCodes.RegionHasActiveAssets, "Cannot deactivate region that still has active assets or active child regions.");
        }

        region.IsActive = isActive;
        region.UpdatedAt = DateTime.UtcNow;

        await regionRepository.UpdateAsync(region);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return RegionDto.From(region);
    }
}

public sealed class SetRegionStatusCommandHandler : IRequestHandler<SetRegionStatusCommand, RegionDto>
{
    private readonly IRegionRepository _regionRepository;
    private readonly IMissionRepository _missionRepository;
    private readonly IUnitOfWork _unitOfWork;

    public SetRegionStatusCommandHandler(
        IRegionRepository regionRepository,
        IMissionRepository missionRepository,
        IUnitOfWork unitOfWork)
    {
        _regionRepository = regionRepository;
        _missionRepository = missionRepository;
        _unitOfWork = unitOfWork;
    }

    public Task<RegionDto> Handle(SetRegionStatusCommand request, CancellationToken cancellationToken) =>
        RegionStatusRules.SetStatusAsync(_regionRepository, _missionRepository, _unitOfWork, request.Id, request.IsActive, cancellationToken);
}
