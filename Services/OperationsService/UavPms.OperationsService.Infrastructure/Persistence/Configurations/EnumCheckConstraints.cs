using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Infrastructure.Persistence.Configurations;

/// <summary>
/// Ràng buộc CHECK cho các cột enum lưu dạng chuỗi. Trước đây nhóm này được thêm tay trên prod nên lệch code
/// (CK_Reports_Type thiếu MissionAudit → Complete Mission 500). Giờ sinh từ enum để đổi enum là migration tự theo.
/// </summary>
internal static class EnumCheckConstraints
{
    // Users.Status do IdentityService ghi (enum UserStatus bên Identity); Ops không tham chiếu được nên giữ danh sách.
    private static readonly string[] UserStatuses = ["Pending", "Active", "Inactive", "Suspended"];
    private static readonly string[] SettingDataTypes = ["String", "Int", "Double"];

    public static void Apply(ModelBuilder modelBuilder)
    {
        Check<AIAnalysisRun>(modelBuilder, "CK_AIAnalysisRuns_AnalysisType", In<AnalysisType>("AnalysisType"));
        Check<DroneTechnicalInspection>(modelBuilder, "CK_DroneTechnicalInspections_Health", In<TechnicalHealth>("Health"));
        Check<DroneTechnicalInspection>(modelBuilder, "CK_DroneTechnicalInspections_Status", In<DroneTechnicalInspectionStatus>("Status"));
        Check<MaintenanceTicket>(modelBuilder, "CK_MaintenanceTickets_Priority", In<TicketPriority>("Priority"));
        Check<MissionAssignment>(modelBuilder, "CK_MissionAssignments_ResponseStatus", In<MissionAssignmentResponse>("ResponseStatus"));
        Check<MissionAssignment>(modelBuilder, "CK_MissionAssignments_Status", In<MissionAssignmentStatus>("Status"));
        Check<MissionCheckIn>(modelBuilder, "CK_MissionCheckIns_Status", In<MissionCheckInStatus>("Status"));
        Check<MissionTarget>(modelBuilder, "CK_MissionTargets_InspectionStatus", In<MissionTargetInspectionStatus>("InspectionStatus"));
        Check<Mission>(modelBuilder, "CK_Missions_MissionType", In<MissionType>("MissionType"));
        Check<Mission>(modelBuilder, "CK_Missions_Objective", In<InspectionObjective>("Objective"));
        Check<PreMissionAssessmentDrone>(modelBuilder, "CK_PreMissionAssessmentDrones_OperationalAvailabilityStatus", In<ResourceAvailabilityStatus>("OperationalAvailabilityStatus"));
        Check<PreMissionAssessmentDrone>(modelBuilder, "CK_PreMissionAssessmentDrones_Suitability", In<UavScopeSuitability>("Suitability"));
        Check<PreMissionAssessmentDrone>(modelBuilder, "CK_PreMissionAssessmentDrones_TechnicalEligibilityStatus", In<ResourceEligibilityStatus>("TechnicalEligibilityStatus"));
        Check<PreMissionAssessmentDrone>(modelBuilder, "CK_PreMissionAssessmentDrones_TechnicalHealth", In<TechnicalHealth>("TechnicalHealth"));
        Check<PreMissionAssessmentPersonnel>(modelBuilder, "CK_PreMissionAssessmentPersonnel_AvailabilityStatus", In<ResourceAvailabilityStatus>("AvailabilityStatus"));
        Check<PreMissionAssessmentPersonnel>(modelBuilder, "CK_PreMissionAssessmentPersonnel_EligibilityStatus", In<ResourceEligibilityStatus>("EligibilityStatus"));
        Check<PreMissionAssessment>(modelBuilder, "CK_PreMissionAssessments_OverallTechnicalHealth", In<TechnicalHealth>("OverallTechnicalHealth"));
        Check<PreMissionAssessment>(modelBuilder, "CK_PreMissionAssessments_SiteFeasibilityStatus", In<ReadinessCheckStatus>("SiteFeasibilityStatus"));
        Check<Report>(modelBuilder, "CK_Reports_Status", In<ReportStatus>("Status"));
        Check<Report>(modelBuilder, "CK_Reports_Type", In<ReportType>("Type"));
        Check<SystemSetting>(modelBuilder, "CK_SystemSettings_DataType", In("DataType", SettingDataTypes));
        Check<Uav>(modelBuilder, "CK_UAVs_FlightStatus", In<DroneStatus>("FlightStatus"));
        Check<Uav>(modelBuilder, "CK_UAVs_OperationalStatus", In<DroneOperationalStatus>("OperationalStatus"));
        Check<Uav>(modelBuilder, "CK_UAVs_TechnicalHealth", In<TechnicalHealth>("TechnicalHealth"));
        Check<User>(modelBuilder, "CK_Users_Status", In("Status", UserStatuses));
    }

    private static void Check<TEntity>(ModelBuilder modelBuilder, string name, string sql) where TEntity : class =>
        modelBuilder.Entity<TEntity>().ToTable(t => t.HasCheckConstraint(name, sql));

    private static string In<TEnum>(string column) where TEnum : struct, Enum => In(column, Enum.GetNames<TEnum>());

    private static string In(string column, IEnumerable<string> values) =>
        $"\"{column}\" IN ({string.Join(", ", values.Select(v => $"'{v}'"))})";
}
