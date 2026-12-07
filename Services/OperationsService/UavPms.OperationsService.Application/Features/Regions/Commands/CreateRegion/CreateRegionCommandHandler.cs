using MediatR;
using System;
using System.Threading;
using System.Threading.Tasks;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Regions.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;

namespace UavPms.OperationsService.Application.Features.Regions.Commands.CreateRegion;

public class CreateRegionCommandHandler : IRequestHandler<CreateRegionCommand, RegionDto>
{
    private readonly IRegionRepository _regionRepository;
    private readonly IUnitOfWork _unitOfWork;

    public CreateRegionCommandHandler(IRegionRepository regionRepository, IUnitOfWork unitOfWork)
    {
        _regionRepository = regionRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<RegionDto> Handle(CreateRegionCommand request, CancellationToken cancellationToken)
    {
        var (normalizedType, normalizedParentId) = await RegionFieldRules.ValidateHierarchyAsync(
            _regionRepository,
            request.Type,
            request.ParentId,
            currentRegionId: null,
            cancellationToken);

        var code = RegionFieldRules.NormalizeCode(request.Code);
        if (await _regionRepository.CodeExistsAsync(code, excludeId: null))
            throw new BusinessRuleException(RegionFieldRules.DuplicateCodeError, $"Mã khu vực '{code}' đã tồn tại.");

        var region = new Region
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = request.Name.Trim(),
            Type = normalizedType,
            ParentId = normalizedParentId,
            Description = RegionFieldRules.NormalizeDescription(request.Description),
            CreatedAt = DateTime.UtcNow
        };

        await _regionRepository.AddAsync(region);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return RegionDto.From(region);
    }
}
