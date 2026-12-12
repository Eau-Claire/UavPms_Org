using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AdoptEnumCheckConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Prod đã có các ràng buộc này (thêm tay, ngoài migration) → bỏ nếu tồn tại rồi tạo lại theo enum.
            migrationBuilder.Sql("""
                ALTER TABLE "Users" DROP CONSTRAINT IF EXISTS "CK_Users_Status";
                ALTER TABLE "UAVs" DROP CONSTRAINT IF EXISTS "CK_UAVs_FlightStatus";
                ALTER TABLE "UAVs" DROP CONSTRAINT IF EXISTS "CK_UAVs_OperationalStatus";
                ALTER TABLE "UAVs" DROP CONSTRAINT IF EXISTS "CK_UAVs_TechnicalHealth";
                ALTER TABLE "SystemSettings" DROP CONSTRAINT IF EXISTS "CK_SystemSettings_DataType";
                ALTER TABLE "Reports" DROP CONSTRAINT IF EXISTS "CK_Reports_Status";
                ALTER TABLE "PreMissionAssessments" DROP CONSTRAINT IF EXISTS "CK_PreMissionAssessments_OverallTechnicalHealth";
                ALTER TABLE "PreMissionAssessments" DROP CONSTRAINT IF EXISTS "CK_PreMissionAssessments_SiteFeasibilityStatus";
                ALTER TABLE "PreMissionAssessmentPersonnel" DROP CONSTRAINT IF EXISTS "CK_PreMissionAssessmentPersonnel_AvailabilityStatus";
                ALTER TABLE "PreMissionAssessmentPersonnel" DROP CONSTRAINT IF EXISTS "CK_PreMissionAssessmentPersonnel_EligibilityStatus";
                ALTER TABLE "PreMissionAssessmentDrones" DROP CONSTRAINT IF EXISTS "CK_PreMissionAssessmentDrones_OperationalAvailabilityStatus";
                ALTER TABLE "PreMissionAssessmentDrones" DROP CONSTRAINT IF EXISTS "CK_PreMissionAssessmentDrones_Suitability";
                ALTER TABLE "PreMissionAssessmentDrones" DROP CONSTRAINT IF EXISTS "CK_PreMissionAssessmentDrones_TechnicalEligibilityStatus";
                ALTER TABLE "PreMissionAssessmentDrones" DROP CONSTRAINT IF EXISTS "CK_PreMissionAssessmentDrones_TechnicalHealth";
                ALTER TABLE "MissionTargets" DROP CONSTRAINT IF EXISTS "CK_MissionTargets_InspectionStatus";
                ALTER TABLE "Missions" DROP CONSTRAINT IF EXISTS "CK_Missions_MissionType";
                ALTER TABLE "Missions" DROP CONSTRAINT IF EXISTS "CK_Missions_Objective";
                ALTER TABLE "MissionCheckIns" DROP CONSTRAINT IF EXISTS "CK_MissionCheckIns_Status";
                ALTER TABLE "MissionAssignments" DROP CONSTRAINT IF EXISTS "CK_MissionAssignments_ResponseStatus";
                ALTER TABLE "MissionAssignments" DROP CONSTRAINT IF EXISTS "CK_MissionAssignments_Status";
                ALTER TABLE "MaintenanceTickets" DROP CONSTRAINT IF EXISTS "CK_MaintenanceTickets_Priority";
                ALTER TABLE "DroneTechnicalInspections" DROP CONSTRAINT IF EXISTS "CK_DroneTechnicalInspections_Health";
                ALTER TABLE "DroneTechnicalInspections" DROP CONSTRAINT IF EXISTS "CK_DroneTechnicalInspections_Status";
                ALTER TABLE "AIAnalysisRuns" DROP CONSTRAINT IF EXISTS "CK_AIAnalysisRuns_AnalysisType";
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Status",
                table: "Users",
                sql: "\"Status\" IN ('Pending', 'Active', 'Inactive', 'Suspended')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_UAVs_FlightStatus",
                table: "UAVs",
                sql: "\"FlightStatus\" IN ('Idle', 'Flying', 'Maintenance', 'Offline', 'Online')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_UAVs_OperationalStatus",
                table: "UAVs",
                sql: "\"OperationalStatus\" IN ('Available', 'Reserved', 'InUse', 'Maintenance', 'Unavailable', 'Lost')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_UAVs_TechnicalHealth",
                table: "UAVs",
                sql: "\"TechnicalHealth\" IN ('Unknown', 'Healthy', 'Warning', 'Critical')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SystemSettings_DataType",
                table: "SystemSettings",
                sql: "\"DataType\" IN ('String', 'Int', 'Double')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reports_Status",
                table: "Reports",
                sql: "\"Status\" IN ('Draft', 'Pending', 'Approved')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PreMissionAssessments_OverallTechnicalHealth",
                table: "PreMissionAssessments",
                sql: "\"OverallTechnicalHealth\" IN ('Unknown', 'Healthy', 'Warning', 'Critical')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PreMissionAssessments_SiteFeasibilityStatus",
                table: "PreMissionAssessments",
                sql: "\"SiteFeasibilityStatus\" IN ('Pending', 'Passed', 'Failed', 'Incomplete', 'Warning')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PreMissionAssessmentPersonnel_AvailabilityStatus",
                table: "PreMissionAssessmentPersonnel",
                sql: "\"AvailabilityStatus\" IN ('Unknown', 'Available', 'Conflict', 'Unavailable')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PreMissionAssessmentPersonnel_EligibilityStatus",
                table: "PreMissionAssessmentPersonnel",
                sql: "\"EligibilityStatus\" IN ('Unknown', 'Eligible', 'Ineligible', 'RequiresInspection')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PreMissionAssessmentDrones_OperationalAvailabilityStatus",
                table: "PreMissionAssessmentDrones",
                sql: "\"OperationalAvailabilityStatus\" IN ('Unknown', 'Available', 'Conflict', 'Unavailable')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PreMissionAssessmentDrones_Suitability",
                table: "PreMissionAssessmentDrones",
                sql: "\"Suitability\" IN ('Suitable', 'SuitableWithSplit', 'Unsuitable')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PreMissionAssessmentDrones_TechnicalEligibilityStatus",
                table: "PreMissionAssessmentDrones",
                sql: "\"TechnicalEligibilityStatus\" IN ('Unknown', 'Eligible', 'Ineligible', 'RequiresInspection')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PreMissionAssessmentDrones_TechnicalHealth",
                table: "PreMissionAssessmentDrones",
                sql: "\"TechnicalHealth\" IN ('Unknown', 'Healthy', 'Warning', 'Critical')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MissionTargets_InspectionStatus",
                table: "MissionTargets",
                sql: "\"InspectionStatus\" IN ('Pending', 'InProgress', 'Inspected', 'Skipped')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Missions_MissionType",
                table: "Missions",
                sql: "\"MissionType\" IN ('Scheduled', 'AdHoc')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Missions_Objective",
                table: "Missions",
                sql: "\"Objective\" IN ('PeriodicInspection', 'TargetedReinspection', 'IncidentFollowUp', 'EmergencyInspection')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MissionCheckIns_Status",
                table: "MissionCheckIns",
                sql: "\"Status\" IN ('CheckedIn', 'Revoked')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MissionAssignments_ResponseStatus",
                table: "MissionAssignments",
                sql: "\"ResponseStatus\" IN ('Pending', 'Accepted', 'Postponed', 'Replaced', 'Cancelled')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MissionAssignments_Status",
                table: "MissionAssignments",
                sql: "\"Status\" IN ('Active', 'Unavailable', 'Revoked')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MaintenanceTickets_Priority",
                table: "MaintenanceTickets",
                sql: "\"Priority\" IN ('Low', 'Medium', 'High', 'Emergency')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DroneTechnicalInspections_Health",
                table: "DroneTechnicalInspections",
                sql: "\"Health\" IN ('Unknown', 'Healthy', 'Warning', 'Critical')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DroneTechnicalInspections_Status",
                table: "DroneTechnicalInspections",
                sql: "\"Status\" IN ('Pending', 'InProgress', 'Passed', 'Failed', 'Incomplete')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AIAnalysisRuns_AnalysisType",
                table: "AIAnalysisRuns",
                sql: "\"AnalysisType\" IN ('DefectDetection', 'HumanMotionDetection', 'ObjectClassification', 'AssetConditionAssessment', 'General')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Status",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_UAVs_FlightStatus",
                table: "UAVs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_UAVs_OperationalStatus",
                table: "UAVs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_UAVs_TechnicalHealth",
                table: "UAVs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SystemSettings_DataType",
                table: "SystemSettings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Reports_Status",
                table: "Reports");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PreMissionAssessments_OverallTechnicalHealth",
                table: "PreMissionAssessments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PreMissionAssessments_SiteFeasibilityStatus",
                table: "PreMissionAssessments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PreMissionAssessmentPersonnel_AvailabilityStatus",
                table: "PreMissionAssessmentPersonnel");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PreMissionAssessmentPersonnel_EligibilityStatus",
                table: "PreMissionAssessmentPersonnel");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PreMissionAssessmentDrones_OperationalAvailabilityStatus",
                table: "PreMissionAssessmentDrones");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PreMissionAssessmentDrones_Suitability",
                table: "PreMissionAssessmentDrones");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PreMissionAssessmentDrones_TechnicalEligibilityStatus",
                table: "PreMissionAssessmentDrones");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PreMissionAssessmentDrones_TechnicalHealth",
                table: "PreMissionAssessmentDrones");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MissionTargets_InspectionStatus",
                table: "MissionTargets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Missions_MissionType",
                table: "Missions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Missions_Objective",
                table: "Missions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MissionCheckIns_Status",
                table: "MissionCheckIns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MissionAssignments_ResponseStatus",
                table: "MissionAssignments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MissionAssignments_Status",
                table: "MissionAssignments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MaintenanceTickets_Priority",
                table: "MaintenanceTickets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DroneTechnicalInspections_Health",
                table: "DroneTechnicalInspections");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DroneTechnicalInspections_Status",
                table: "DroneTechnicalInspections");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AIAnalysisRuns_AnalysisType",
                table: "AIAnalysisRuns");
        }
    }
}
