using MediatR;
using UavPms.OperationsService.Application.Features.Drones.DTOs;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;

namespace UavPms.OperationsService.Application.Features.Drones.Queries.GetDrones;

public class GetDronesQueryHandler(IUavRepository uavRepository)
    : IRequestHandler<GetDronesQuery, IReadOnlyList<DroneDto>>
{
    public async Task<IReadOnlyList<DroneDto>> Handle(GetDronesQuery request, CancellationToken cancellationToken)
    {
        var visible = await uavRepository.GetVisibleAsync(cancellationToken);
        IEnumerable<Domain.Entities.Uav> drones = visible;
        if (request.AvailableOnly)
        {
            drones = drones.Where(uav => uav.OperationalStatus == DroneOperationalStatus.Available
                && uav.FlightStatus == DroneStatus.Idle);
        }
        else if (!request.IncludeInactive)
        {
            drones = drones.Where(uav => uav.OperationalStatus != DroneOperationalStatus.Unavailable);
        }

        return drones.Select(DroneDto.FromInventory).ToArray();
    }
}
