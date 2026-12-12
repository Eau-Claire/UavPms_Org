# Domain ERDs (generated)

Generated from `Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/ApplicationDbContextModelSnapshot.cs` by `scripts/db/generate_domain_erd.py`. Do not edit by hand.

Links to shared tables (Users, Regions) are written as `-> Users` in the column note instead of drawn.
Neighbour tables from other domains show only their key.

| Diagram | Tables |
|---|---|
| [Mission planning (MF01 assessment -> mission)](01_mission_planning.mmd) | PreMissionAssessments, PreMissionAssessmentTowers, PreMissionAssessmentDrones, PreMissionAssessmentPersonnel, Missions, MissionTargets, MissionAssignments, MissionPriorityDefects, InspectionProjects, ResourceBookings |
| [Mission execution](02_mission_execution.mmd) | MissionCheckIns, MissionFlightLogs, MissionCommunicationLogs, IncidentReports |
| [AI inspection and defects](03_ai_inspection.mmd) | InspectionMedia, AIAnalysisRuns, DetectedAnomalies, DefectCategories, AnomalyMedia |
| [Maintenance](04_maintenance.mmd) | MaintenanceTickets, MaintenanceProofs, MaintenanceTicketReworks |
| [Drone fleet and technical readiness](05_drone_fleet.mmd) | UAVs, DroneTechnicalInspections, DroneTechnicalMetrics, DroneFlightControllers |
| [Identity, access and geography](06_identity_geography.mmd) | Users, Roles, UserRoles, RefreshTokens, TrustedDevices, UserGeographicScopes, Regions, TransmissionLines, Towers, Spans |
| [Reporting, notifications and system](07_reporting_system.mmd) | Reports, ReportMissions, Notifications, AuditLogs, SystemSettings, OutboxMessages, ProcessedInboxEvents |
