using MediatR;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Drones.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;

namespace UavPms.OperationsService.Application.Features.Drones.Queries.GetDroneStatus;

public class GetDroneStatusQueryHandler(IUavRepository uavRepository)
    : IRequestHandler<GetDroneStatusQuery, DroneDto>
{
    public async Task<DroneDto> Handle(GetDroneStatusQuery request, CancellationToken cancellationToken)
    {
        var uav = await uavRepository.GetByIdAsync(request.Id, false);
        if (uav == null)
            throw new NotFoundException("Drone", request.Id);
        if (!await uavRepository.IsVisibleAsync(uav.Id, cancellationToken))
            throw new ForbiddenException("DRONE_ACCESS_DENIED");

        return DroneDto.FromInventory(uav);
    }
}
