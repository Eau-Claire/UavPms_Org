using System.Globalization;
using Microsoft.Extensions.Configuration;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Infrastructure.Services;

public static class ProjectMissionProgressCutover
{
    internal const string CancelledAudit = "MISSION_CANCELLED";
    internal const string PreviousStatus = "previousStatus";
    internal const string AssignedRouteSection = "Tuyến kiểm tra được giao";

    internal static DateTime? Read(IConfiguration? configuration)
    {
        var setting = configuration?["InspectionProjects:MissionProgressCutoverUtc"];
        return DateTimeOffset.TryParseExact(setting, ["O", "yyyy-MM-dd'T'HH:mm:ssK"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var cutover) && cutover.Offset == TimeSpan.Zero
            ? cutover.UtcDateTime
            : null;
    }

    internal static bool IsActive(DateTime? cutover) => cutover.HasValue && cutover.Value <= DateTime.UtcNow;

    public static bool ShowsTowerProgress(IConfiguration? configuration, string status, DateTime? actualCompleted)
    {
        var cutover = Read(configuration);
        if (!IsActive(cutover))
            return true;
        if (status == nameof(MissionStatus.Completed) && !actualCompleted.HasValue)
            return true;
        return actualCompleted.HasValue && actualCompleted.Value < cutover!.Value;
    }

    internal static bool UsesMissionProgress(DateTime? cutover, InspectionProject project)
    {
        if (!IsActive(cutover))
            return false;
        if (project.Status is InspectionProjectStatus.Completed or InspectionProjectStatus.Cancelled)
            return project.ClosedAt.HasValue && project.ClosedAt.Value >= cutover!.Value;
        return true;
    }
}
