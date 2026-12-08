using MediatR;
using UavPms.OperationsService.Application.Features.Regions.DTOs;

namespace UavPms.OperationsService.Application.Features.Regions.Commands.SetRegionStatus;

public record SetRegionStatusCommand(Guid Id, bool IsActive) : IRequest<RegionDto>;
