using UavPms.OperationsService.Application.Features.Spans.DTOs;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Application.Features.Missions.DTOs;

public class MissionDto
{
    public Guid Id { get; set; }
    public string MissionCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string RouteData { get; set; } = string.Empty;
    public Guid AssignedToUserId { get; set; }
    public string AssignedToEmail { get; set; } = string.Empty;
    public string DroneCode { get; set; } = string.Empty;
    public Guid? InspectorId { get; set; }
    public string InspectorEmail { get; set; } = string.Empty;
    public Guid? UavId { get; set; }
    public DateTime? ScheduledStartAt { get; set; }
    public Guid? ProjectId { get; set; }
    public string? ProjectCode { get; set; }
    public string? ProjectName { get; set; }
    public Guid? RegionId { get; set; }
    public string? RegionName { get; set; }
    public Guid? ScheduleId { get; set; }
    /// <summary>Hồ sơ tiền nhiệm vụ (MF01) sinh ra nhiệm vụ; null khi tạo tay hoặc đã gỡ lúc hủy nhiệm vụ.</summary>
    public Guid? PreMissionAssessmentId { get; set; }
    public string? PreMissionAssessmentCode { get; set; }
    public string? ScheduleName { get; set; }
    public string MissionType { get; set; } = string.Empty;
    public string Priority { get; set; } = "Normal";
    public string Objective { get; set; } = "PeriodicInspection";
    public List<string> PriorityDefects { get; set; } = new();
    public string? EmergencyReason { get; set; }
    public bool IsImmediate { get; set; } = false;
    public string? TriggerReason { get; set; }
    public DateTime? PlannedStart { get; set; }
    public DateTime? PlannedEnd { get; set; }
    public DateTime? ActualStart { get; set; }
    public DateTime? ActualCompleted { get; set; }
    public string? BoundaryWkt { get; set; }
    public List<MissionAssignmentDto> Team { get; set; } = new();
    public string Status { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid? ManagerId { get; set; }
    public string ManagerEmail { get; set; } = string.Empty;
    public List<MissionTargetDto> Targets { get; set; } = new();
    public bool ShowsTowerProgress { get; set; } = true;
    public List<MissionSpanDto> Spans { get; set; } = new();
    public string? AssignedToUsername { get; set; }
    public Guid? DroneId { get; set; }
    public DateTime? ConfirmationDeadline { get; set; }
    public string? ManagerInstructions { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public record MissionAssignmentDto(Guid Id, Guid UserId, string UserName, string AssignmentRole, string Status, string ResponseStatus, DateTime? CheckedInAt);

public class MissionTargetDto
{
    public Guid TowerId { get; set; }
    public string TowerCode { get; set; } = string.Empty;
    public int Sequence { get; set; }
    public string InspectionStatus { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public Guid? RegionId { get; set; }
}

public record MissionSpanDto(
    Guid Id,
    Guid SpanId,
    string SpanCode,
    int SequenceOrder,
    SpanGeometryDto Geometry)
{
    public static MissionSpanDto From(MissionSpan span)
    {
        var coords = span.SnapshotGeom?.Coordinates
            .Select(c => new[] { c.X, c.Y })
            .ToArray() ?? [];

        return new MissionSpanDto(
            span.Id,
            span.SpanId,
            span.SpanCodeSnapshot,
            span.SequenceOrder,
            new SpanGeometryDto("LineString", coords));
    }
}
