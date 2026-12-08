using MediatR;
using System;
using System.Threading;
using System.Threading.Tasks;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Regions.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.Regions.Commands.UpdateRegion;

public class UpdateRegionCommandHandler : IRequestHandler<UpdateRegionCommand, RegionDto>
{
    private readonly IRegionRepository _regionRepository;
    private readonly IUnitOfWork _unitOfWork;

    public UpdateRegionCommandHandler(IRegionRepository regionRepository, IUnitOfWork unitOfWork)
    {
        _regionRepository = regionRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<RegionDto> Handle(UpdateRegionCommand request, CancellationToken cancellationToken)
    {
        var region = await _regionRepository.GetByIdAsync(request.Id);
        if (region == null || region.IsDeleted)
        {
            throw new NotFoundException("Region", request.Id);
        }

        var (normalizedType, normalizedParentId) = await RegionFieldRules.ValidateHierarchyAsync(
            _regionRepository,
            request.Type,
            request.ParentId,
            currentRegionId: region.Id,
            cancellationToken);

        var wasLevel1 = RegionTypes.IsLevel1(region.Type);
        var wasLevel2 = RegionTypes.IsLevel2(region.Type);
        var isLevel1 = RegionTypes.IsLevel1(normalizedType);
        var isLevel2 = RegionTypes.IsLevel2(normalizedType);
        var levelChanged = (wasLevel2 && isLevel1) || (wasLevel1 && isLevel2);

        if (levelChanged && await _regionRepository.HasActiveAssetsOrChildrenAsync(region.Id, cancellationToken))
        {
            throw new BusinessRuleException(
                ConflictErrorCodes.RegionHasActiveAssets,
                "Không thể đổi cấp khu vực khi vẫn còn tài sản hoặc khu vực con đang hoạt động.");
        }

        var code = RegionFieldRules.NormalizeCode(request.Code);
        if (await _regionRepository.CodeExistsAsync(code, excludeId: region.Id))
            throw new BusinessRuleException(RegionFieldRules.DuplicateCodeError, $"Mã khu vực '{code}' đã tồn tại.");

        region.Code = code;
        region.Name = request.Name.Trim();
        region.Type = normalizedType;
        region.ParentId = normalizedParentId;
        region.Description = RegionFieldRules.NormalizeDescription(request.Description);
        region.UpdatedAt = DateTime.UtcNow;

        await _regionRepository.UpdateAsync(region);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return RegionDto.From(region);
    }
}
