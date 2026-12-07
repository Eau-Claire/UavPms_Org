using MediatR;
using System.Threading;
using System.Threading.Tasks;
using UavPms.OperationsService.Application.Features.Regions.Commands.SetRegionStatus;
using UavPms.OperationsService.Domain.Interfaces.Repositories;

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

    public Task Handle(DeleteRegionCommand request, CancellationToken cancellationToken) =>
        // Q1=A: DELETE cũ dùng chung đường xử lý ngừng hoạt động với PATCH /status (không nhân bản guard, không đặt IsDeleted).
        RegionStatusRules.SetStatusAsync(_regionRepository, _missionRepository, _unitOfWork, request.Id, isActive: false, cancellationToken);
}
