using MediatR;
using System;
using System.Threading;
using System.Threading.Tasks;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Regions.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;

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

        var code = RegionFieldRules.NormalizeCode(request.Code);
        if (await _regionRepository.CodeExistsAsync(code, excludeId: region.Id))
            throw new BusinessRuleException(RegionFieldRules.DuplicateCodeError, $"Mã khu vực '{code}' đã tồn tại.");

        region.Code = code;
        region.Name = request.Name.Trim();
        region.UpdatedAt = DateTime.UtcNow;

        await _regionRepository.UpdateAsync(region);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return RegionDto.From(region);
    }
}
