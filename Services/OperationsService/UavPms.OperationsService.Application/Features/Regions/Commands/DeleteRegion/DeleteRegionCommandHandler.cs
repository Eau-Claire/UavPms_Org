using MediatR;
using System.Threading;
using System.Threading.Tasks;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;
using UavPms.OperationsService.Application.Common.Exceptions;

namespace UavPms.OperationsService.Application.Features.Regions.Commands.DeleteRegion;

public class DeleteRegionCommandHandler : IRequestHandler<DeleteRegionCommand>
{
    private readonly IRegionRepository _regionRepository;
    private readonly IMissionRepository _missionRepository;
    private readonly IUnitOfWork _unitOfWork;

    public DeleteRegionCommandHandler(IRegionRepository regionRepository, IMissionRepository missionRepository, IUnitOfWork unitOfWork)
    {
        _regionRepository = regionRepository;
        _missionRepository = missionRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task Handle(DeleteRegionCommand request, CancellationToken cancellationToken)
    {
        var region = await _regionRepository.GetByIdAsync(request.Id);
        if (region == null || region.IsDeleted)
        {
            throw new NotFoundException("Region", request.Id);
        }

        // Vùng còn nhiệm vụ chưa kết thúc thì không xóa, tránh nhiệm vụ đang chạy mất phạm vi.
        if (await _missionRepository.HasUnfinishedMissionInRegionAsync(region.Id, cancellationToken))
            throw new BusinessRuleException(ConflictErrorCodes.ResourceInActiveMission, "The region still has an unfinished mission.");

        await _regionRepository.DeleteAsync(region);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
