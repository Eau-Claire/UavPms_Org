using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Application.Features.Drones.DTOs;

public sealed record DroneDto(
    Guid Id,
    string DroneCode,
    string Name,
    bool Online,
    double? Battery,
    string OperationalStatus,
    DateTime? LastSeenAt,
    double? Latitude,
    double? Longitude,
    double? Altitude)
{
    internal static DroneDto FromInventory(Uav uav) => new(
        uav.Id, uav.UavCode, uav.Model,
        // False is the legacy value for an inventory response with no live connection information.
        Online: false, Battery: uav.BatteryLevel, OperationalStatus: uav.FlightStatus.ToString(),
        LastSeenAt: null, Latitude: null, Longitude: null, Altitude: null);
}
