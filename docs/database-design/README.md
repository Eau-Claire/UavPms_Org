# 2. Database Design

This section describes the PostgreSQL/PostGIS schema represented by the repository. It is based on the OperationsService EF Core model snapshot, supplemented by migrations `20261013170000` and `20261013180000`, which are not fully reflected in that snapshot. It does not assert that these migrations have been applied to a running database.

## 2.1. Files Description

| No | File / Directory | Description |
| --- | --- | --- |
| 01 | [ERD_Physical_Full_v2_2.drawio.svg](../diagrams/ERD_Physical_Full_v2_2.drawio.svg) | Physical ERD (v2.2); per-domain Mermaid views are in [domains/](domains/). |
| 02 | [Services/OperationsService/UavPms.OperationsService.Infrastructure/Persistence/ApplicationDbContext.cs](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Persistence/ApplicationDbContext.cs) | Declares the EF Core data context and implements audit fields, audit logging, and soft-delete query filters. |
| 03 | [Services/OperationsService/UavPms.OperationsService.Infrastructure/Persistence/Configurations/UavPmsConfigurations.cs](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Persistence/Configurations/UavPmsConfigurations.cs) | Defines table mappings, keys, indexes, relationships, conversions, and constraints. |
| 04 | [Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/ApplicationDbContextModelSnapshot.cs](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/ApplicationDbContextModelSnapshot.cs) | Baseline generated schema metadata used for this document; currently lags behind two recent migrations. |
| 05 | [Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/) | Contains versioned schema changes, including flight controller tables, UAV extensions, and booking exclusion constraints. |
| 06 | [Services/OperationsService/UavPms.OperationsService.Domain/Entities/](../../Services/OperationsService/UavPms.OperationsService.Domain/Entities/) | Defines entity classes mapped to database tables. |
| 07 | [scripts/seed_local_dev.sql](../../scripts/seed_local_dev.sql) | Local development seed script; not the authoritative schema specification. |
| 08 | [scripts/production_dump.sql](../../scripts/production_dump.sql) | Existing SQL dump artifact; not used as the current schema authority in this document. |

## 2.2. Database Table Relationships

Open [ERD_Physical_Full_v2_2.drawio.svg](../diagrams/ERD_Physical_Full_v2_2.drawio.svg) for the full physical ERD (image export). Per-domain views are in [domains/](domains/).

Only explicitly mapped foreign keys are shown. Fields such as `CreatedBy`, `ReferenceId`, or `AssignedRegionId` are not automatically treated as foreign keys. In particular, the latest UAV migration adds `AssignedRegionId` without adding a foreign-key constraint.

The schema contains **48 application tables** and **92 foreign-key relationships**. Framework-managed tables (for example EF migration history or Hangfire storage) are outside this application-table inventory.

| No | Child table | Foreign key | Parent table | Parent per child | Children per parent | Delete behavior |
| --- | --- | --- | --- | --- | --- | --- |
| 01 | AIAnalysisRequests | AssetId | AssetComponents | 0..1 | 0..* | Restrict |
| 02 | AIAnalysisRequests | MediaId | InspectionMedia | 0..1 | 0..* | Restrict |
| 03 | AIAnalysisRequests | MissionId | Missions | 0..1 | 0..* | Restrict |
| 04 | AIAnalysisRequests | UploadedBy | Users | 1 | 0..* | Restrict |
| 05 | AlertEscalations | AlertId | EmergencyAlerts | 1 | 0..* | Cascade |
| 06 | AlertEscalations | EscalatedBy | Users | 1 | 0..* | Restrict |
| 07 | AlertEscalations | EscalatedTo | Users | 1 | 0..* | Restrict |
| 08 | AssetComponents | ManagementUnitId | ManagementUnits | 0..1 | 0..* | Restrict |
| 09 | AssetComponents | PowerLineId | TransmissionLines | 0..1 | 0..* | Restrict |
| 10 | AssetComponents | TowerId | Towers | 1 | 0..* | Restrict |
| 11 | AssetHealthHistories | AssetId | AssetComponents | 1 | 0..* | Cascade |
| 12 | AuditLogs | UserId | Users | 0..1 | 0..* | Restrict |
| 13 | DetectedAnomalies | AnalystId | Users | 0..1 | 0..* | Restrict |
| 14 | DetectedAnomalies | AssetId | AssetComponents | 0..1 | 0..* | Restrict |
| 15 | DetectedAnomalies | CategoryId | DefectCategories | 1 | 0..* | Restrict |
| 16 | DetectedAnomalies | MediaId | InspectionMedia | 1 | 0..* | Cascade |
| 17 | DroneHandovers | DroneId | UAVs | 1 | 0..* | Restrict |
| 18 | DroneHandovers | MissionId | Missions | 1 | 0..* | Cascade |
| 19 | DroneTechnicalInspections | DroneId | UAVs | 1 | 0..* | Cascade |
| 20 | DroneTechnicalInspections | TechnicianUserId | Users | 0..1 | 0..* | Restrict |
| 21 | DroneTechnicalMetrics | InspectionId | DroneTechnicalInspections | 1 | 0..* | Cascade |
| 22 | EmergencyAlerts | AnomalyId | DetectedAnomalies | 1 | 0..* | Cascade |
| 23 | EmergencyAlerts | AssetId | AssetComponents | 0..1 | 0..* | Restrict |
| 24 | EmergencyAlerts | MissionId | Missions | 1 | 0..* | Restrict |
| 25 | EmergencyAlerts | ReviewedByUserId | Users | 0..1 | 0..* | SetNull |
| 26 | IncidentReports | AssetId | AssetComponents | 1 | 0..* | Restrict |
| 27 | IncidentReports | MissionId | Missions | 1 | 0..* | Restrict |
| 28 | IncidentReports | ReportedBy | Users | 1 | 0..* | Restrict |
| 29 | InspectionMedia | AssetId | AssetComponents | 0..1 | 0..* | Restrict |
| 30 | InspectionMedia | MissionId | Missions | 1 | 0..* | Restrict |
| 31 | InspectionMedia | TowerId | Towers | 0..1 | 0..* | Restrict |
| 32 | InspectionMedia | UploadedBy | Users | 0..1 | 0..* | Restrict |
| 33 | InspectionSchedules | RegionId | Regions | 1 | 0..* | Restrict |
| 34 | LineSegments | FromAssetId | AssetComponents | 1 | 0..* | Restrict |
| 35 | LineSegments | PowerLineId | TransmissionLines | 1 | 0..* | Cascade |
| 36 | LineSegments | ToAssetId | AssetComponents | 1 | 0..* | Restrict |
| 37 | MaintenanceProofs | TicketId | MaintenanceTickets | 1 | 0..* | Cascade |
| 38 | MaintenanceProofs | UploadedBy | Users | 1 | 0..* | Restrict |
| 39 | MaintenanceTickets | AnomalyId | DetectedAnomalies | 1 | 0..* | Restrict |
| 40 | MaintenanceTickets | AssetId | AssetComponents | 1 | 0..* | Restrict |
| 41 | MaintenanceTickets | ManagerId | Users | 1 | 0..* | Restrict |
| 42 | MaintenanceTickets | TechnicianId | Users | 1 | 0..* | Restrict |
| 43 | ManagementUnits | ParentId | ManagementUnits | 0..1 | 0..* | Restrict |
| 44 | MaterialLogs | LoggedBy | Users | 1 | 0..* | Restrict |
| 45 | MaterialLogs | TicketId | MaintenanceTickets | 1 | 0..* | Cascade |
| 46 | Missions | InspectorId | Users | 0..1 | 0..* | Restrict |
| 47 | Missions | ManagerId | Users | 1 | 0..* | Restrict |
| 48 | Missions | PreMissionAssessmentId | PreMissionAssessments | 0..1 | 0..* | Restrict |
| 49 | Missions | RegionId | Regions | 0..1 | 0..* | Restrict |
| 50 | Missions | ScheduleId | InspectionSchedules | 0..1 | 0..* | Restrict |
| 51 | Missions | UavId | UAVs | 0..1 | 0..* | Restrict |
| 52 | MissionAssignments | MissionId | Missions | 1 | 0..* | Cascade |
| 53 | MissionAssignments | UserId | Users | 1 | 0..* | Restrict |
| 54 | MissionCheckIns | MissionId | Missions | 1 | 0..* | Cascade |
| 55 | MissionCheckIns | UserId | Users | 1 | 0..* | Restrict |
| 56 | MissionCommunicationLogs | MissionId | Missions | 1 | 0..* | Cascade |
| 57 | MissionCommunicationLogs | SenderId | Users | 0..1 | 0..* | Restrict |
| 58 | MissionFlightLogs | MissionId | Missions | 1 | 0..* | Cascade |
| 59 | MissionTargets | AssetId | AssetComponents | 1 | 0..* | Restrict |
| 60 | MissionTargets | MissionId | Missions | 1 | 0..* | Cascade |
| 61 | MissionTargetLines | LineAssetId | TransmissionLines | 1 | 0..* | Restrict |
| 62 | MissionTargetLines | MissionId | Missions | 1 | 0..* | Cascade |
| 63 | Notifications | UserId | Users | 1 | 0..* | Cascade |
| 64 | PreMissionAssessments | ManagerId | Users | 1 | 0..* | Restrict |
| 65 | PreMissionAssessments | RegionId | Regions | 1 | 0..* | Restrict |
| 66 | PreMissionAssessmentAssets | AssessmentId | PreMissionAssessments | 1 | 0..* | Cascade |
| 67 | PreMissionAssessmentAssets | AssetId | AssetComponents | 1 | 0..* | Restrict |
| 68 | PreMissionAssessmentDrones | AssessmentId | PreMissionAssessments | 1 | 0..* | Cascade |
| 69 | PreMissionAssessmentDrones | DroneId | UAVs | 1 | 0..* | Restrict |
| 70 | PreMissionAssessmentDrones | TechnicalInspectionId | DroneTechnicalInspections | 0..1 | 0..* | Restrict |
| 71 | PreMissionAssessmentPersonnel | AssessmentId | PreMissionAssessments | 1 | 0..* | Cascade |
| 72 | PreMissionAssessmentPersonnel | UserId | Users | 1 | 0..* | Restrict |
| 73 | RefreshTokens | UserId | Users | 1 | 0..* | Cascade |
| 74 | Regions | ParentId | Regions | 0..1 | 0..* | Restrict |
| 75 | Reports | ApprovedById | Users | 0..1 | 0..* | Restrict |
| 76 | Reports | CreatedBy | Users | 0..1 | 0..* | Restrict |
| 77 | Reports | SubstationId | Substations | 0..1 | 0..* | Restrict |
| 78 | Reports | TransmissionLineId | TransmissionLines | 0..1 | 0..* | Restrict |
| 79 | ReportMissions | MissionId | Missions | 1 | 0..* | Restrict |
| 80 | ReportMissions | ReportId | Reports | 1 | 0..* | Cascade |
| 81 | ResourceBookings | DroneId | UAVs | 0..1 | 0..* | Restrict |
| 82 | ResourceBookings | MissionId | Missions | 1 | 0..* | Cascade |
| 83 | ResourceBookings | UserId | Users | 0..1 | 0..* | Restrict |
| 84 | Substations | RegionAssetId | Regions | 1 | 0..* | Restrict |
| 85 | Towers | LineAssetId | TransmissionLines | 1 | 0..* | Restrict |
| 86 | TransmissionLines | ManagementUnitId | ManagementUnits | 0..1 | 0..* | Restrict |
| 87 | TransmissionLines | SubstationAssetId | Substations | 1 | 0..* | Restrict |
| 88 | TrustedDevices | UserId | Users | 1 | 0..* | Cascade |
| 89 | UserGeographicScopes | UserId | Users | 1 | 0..* | Cascade |
| 90 | UserRoles | RoleId | Roles | 1 | 0..* | Cascade |
| 91 | UserRoles | UserId | Users | 1 | 0..* | Cascade |
| 92 | DroneFlightControllers | DroneId | UAVs | 1 | 0..* | Cascade |

`ClientSetNull` is EF client behavior; it does not mean the database has an ON DELETE SET NULL action.

## 2.3. Table Descriptions

| No | Table | Description |
| --- | --- | --- |
| 01 | AIAnalysisRequests | Tracks AI processing requests, status, input references, and results. |
| 02 | AlertEscalations | Records escalation of emergency alerts between users. |
| 03 | AssetComponents | Stores inspectable components associated with towers and power grid assets. |
| 04 | AssetHealthHistories | Records historical health assessments of asset components. |
| 05 | AuditLogs | Records changes to application data and the acting user. |
| 06 | DefectCategories | Defines defect classifications and severity-related configuration. |
| 07 | DetectedAnomalies | Stores detected defects, confidence, locations, and review information. |
| 08 | DroneFlightControllers | Records flight controller identities and pairing history for drones. |
| 09 | DroneHandovers | Records drone handover information for missions. |
| 10 | DroneTechnicalInspections | Records technical inspections used to assess drone readiness. |
| 11 | DroneTechnicalMetrics | Stores individual measurements captured during drone technical inspections. |
| 12 | EmergencyAlerts | Tracks urgent alerts raised from inspection findings and their review and resolution. |
| 13 | IncidentReports | Stores reported incidents associated with missions and assets. |
| 14 | InspectionMedia | Stores metadata and file references for captured inspection media. |
| 15 | InspectionSchedules | Stores inspection scheduling information. |
| 16 | LineSegments | Stores segments belonging to transmission lines. |
| 17 | MaintenanceProofs | Stores evidence submitted for maintenance work. |
| 18 | MaintenanceTickets | Tracks maintenance work, assignments, priorities, and resolution. |
| 19 | ManagementUnits | Stores organizational management units and their hierarchy. |
| 20 | MaterialLogs | Records materials and components used during maintenance. |
| 21 | MissionAssignments | Records personnel assignments and responses to mission invitations. |
| 22 | MissionCheckIns | Records personnel check-ins for missions. |
| 23 | MissionCommunicationLogs | Stores mission-related communications. |
| 24 | MissionFlightLogs | Records flight execution and telemetry summaries for missions. |
| 25 | MissionTargetLines | Associates missions with target transmission lines. |
| 26 | MissionTargets | Associates missions with target asset components and inspection progress. |
| 27 | Missions | Stores inspection missions, responsible personnel, assigned drones, and execution status. |
| 28 | Notifications | Stores notifications delivered to users and their read status. |
| 29 | OutboxMessages | Persists outgoing integration events for subsequent dispatch. |
| 30 | PreMissionAssessmentAssets | Associates target assets with pre-mission assessments. |
| 31 | PreMissionAssessmentDrones | Stores drone candidates, suitability, and estimated mission coverage. |
| 32 | PreMissionAssessmentPersonnel | Stores personnel candidates and their assessment information. |
| 33 | PreMissionAssessments | Stores feasibility and readiness assessments performed before mission creation. |
| 34 | RefreshTokens | Stores refresh tokens and their validity and revocation information. |
| 35 | Regions | Stores geographic regions and their hierarchy. |
| 36 | ReportMissions | Associates reports with the missions they summarize. |
| 37 | Reports | Stores inspection report metadata and approval information. |
| 38 | ResourceBookings | Reserves personnel or drones for mission time windows. |
| 39 | Roles | Defines roles available for authorization. |
| 40 | Substations | Stores substations belonging to regions. |
| 41 | SystemSettings | Stores centrally managed application configuration values. |
| 42 | Towers | Stores towers along transmission lines. |
| 43 | TransmissionLines | Stores power transmission lines and their substation and management-unit associations. |
| 44 | TrustedDevices | Records recognized user devices used by authentication workflows. |
| 45 | UAVs | Stores drone inventory, operating status, technical capabilities, and management information. |
| 46 | UserGeographicScopes | Defines the geographic or organizational scope assigned to each user. |
| 47 | UserRoles | Associates users with roles. |
| 48 | Users | Stores user accounts, profile information, authentication data, and account status. |

## 2.4. Column Dictionary

Column names and PostgreSQL types are preserved from schema metadata. `NULL` indicates an optional column. Composite primary keys are marked on each participating column.

### AIAnalysisRequests

Tracks AI processing requests, status, input references, and results.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AnalysisType | integer | NOT NULL | — |
| AssetId | uuid | NULL | FK → AssetComponents |
| BatchId | uuid | NULL | — |
| CompletedAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| FileUrl | text | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MediaId | uuid | NULL | FK → InspectionMedia |
| MediaType | text | NOT NULL | — |
| MissionId | uuid | NULL | FK → Missions |
| ModelName | character varying(100) | NOT NULL | — |
| Notes | text | NULL | — |
| Result | text | NULL | — |
| SourceEventId | uuid | NULL | — |
| Status | integer | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UploadedBy | uuid | NOT NULL | FK → Users |

### AlertEscalations

Records escalation of emergency alerts between users.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AlertId | uuid | NOT NULL | FK → EmergencyAlerts |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| EscalatedAt | timestamp with time zone | NOT NULL | — |
| EscalatedBy | uuid | NOT NULL | FK → Users |
| EscalatedTo | uuid | NOT NULL | FK → Users |
| IsDeleted | boolean | NOT NULL | — |
| Reason | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### AssetComponents

Stores inspectable components associated with towers and power grid assets.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| ComponentCode | text | NOT NULL | — |
| ComponentType | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| CurrentHealthScore | double precision | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| LastInspectedAt | timestamp with time zone | NULL | — |
| Location | geometry(Point,4326) | NULL | — |
| ManagementUnitId | uuid | NULL | FK → ManagementUnits |
| PowerLineId | uuid | NULL | FK → TransmissionLines |
| RiskLevel | text | NOT NULL | — |
| Status | text | NOT NULL | — |
| TowerId | uuid | NOT NULL | FK → Towers |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### AssetHealthHistories

Records historical health assessments of asset components.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| ActiveDefectsCount | integer | NOT NULL | — |
| AssetId | uuid | NOT NULL | FK → AssetComponents |
| CalculatedAt | timestamp with time zone | NOT NULL | — |
| CalculationLog | jsonb | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| HealthScore | double precision | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| RiskLevel | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### AuditLogs

Records changes to application data and the acting user.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| ActionType | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| IpAddress | text | NOT NULL | — |
| NewValues | jsonb | NOT NULL | — |
| OldValues | jsonb | NOT NULL | — |
| RecordId | uuid | NOT NULL | — |
| TableName | text | NOT NULL | — |
| UserAgent | text | NOT NULL | — |
| UserId | uuid | NULL | FK → Users |

### DefectCategories

Defines defect classifications and severity-related configuration.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | int | NOT NULL | PK |
| CategoryCode | text | NOT NULL | — |
| CategoryName | text | NOT NULL | — |
| Description | text | NOT NULL | — |
| IsEmergencyClass | boolean | NOT NULL | — |
| SeverityWeight | double precision | NOT NULL | — |

### DetectedAnomalies

Stores detected defects, confidence, locations, and review information.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AiDetectionId | character varying(128) | NULL | — |
| AiSource | text | NOT NULL | — |
| AnalystId | uuid | NULL | FK → Users |
| AnalystNotes | text | NOT NULL | — |
| AssetId | uuid | NULL | FK → AssetComponents |
| BoundingBox | jsonb | NOT NULL | — |
| CategoryId | integer | NOT NULL | FK → DefectCategories |
| ConfidenceScore | double precision | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| CropUrl | character varying(2048) | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| FrameIndex | integer | NULL | — |
| Gps | jsonb | NULL | — |
| ImageUrl | character varying(2048) | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MediaId | uuid | NOT NULL | FK → InspectionMedia |
| Timestamp | double precision | NULL | — |
| TowerId | character varying(128) | NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| ValidatedAt | timestamp with time zone | NULL | — |
| ValidationStatus | text | NOT NULL | — |
| VideoDuration | double precision | NULL | — |
| VideoFps | double precision | NULL | — |
| VideoHeight | integer | NULL | — |
| VideoWidth | integer | NULL | — |

### DroneFlightControllers

Records flight controller identities and pairing history for drones.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| DroneId | uuid | NOT NULL | FK → UAVs |
| FlightControllerUid | character varying(128) | NOT NULL | — |
| BoardIdentifier | character varying(100) | NULL | — |
| FirmwareName | character varying(100) | NULL | — |
| FirmwareVersion | character varying(100) | NULL | — |
| PairedAt | timestamp with time zone | NOT NULL | — |
| UnpairedAt | timestamp with time zone | NULL | — |
| LastSeenAt | timestamp with time zone | NULL | — |
| IsActive | boolean | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### DroneHandovers

Records drone handover information for missions.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Condition | character varying(500) | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| DroneId | uuid | NOT NULL | FK → UAVs |
| HandedOverBy | uuid | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| ReceivedAt | timestamp with time zone | NOT NULL | — |
| ReceivedBy | uuid | NOT NULL | — |
| ReturnedAt | timestamp with time zone | NULL | — |
| Status | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### DroneTechnicalInspections

Records technical inspections used to assess drone readiness.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CompletedAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| DroneId | uuid | NOT NULL | FK → UAVs |
| Health | text | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| Notes | text | NULL | — |
| PolicyVersion | text | NULL | — |
| RawSnapshot | jsonb | NOT NULL | — |
| SourceType | text | NOT NULL | — |
| SourceVersion | text | NOT NULL | — |
| StartedAt | timestamp with time zone | NOT NULL | — |
| Status | text | NOT NULL | — |
| TechnicianUserId | uuid | NULL | FK → Users |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| ValidUntil | timestamp with time zone | NULL | — |
| Version | bigint | NOT NULL | — |

### DroneTechnicalMetrics

Stores individual measurements captured during drone technical inspections.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| BoolValue | boolean | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| Critical | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| InspectionId | uuid | NOT NULL | FK → DroneTechnicalInspections |
| IsDeleted | boolean | NOT NULL | — |
| IsRequired | boolean | NOT NULL | — |
| Metadata | jsonb | NULL | — |
| MetricCode | character varying(100) | NOT NULL | — |
| NumericValue | numeric | NULL | — |
| Passed | boolean | NOT NULL | — |
| Severity | text | NOT NULL | — |
| Subsystem | character varying(100) | NOT NULL | — |
| Unit | text | NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| ValueText | text | NULL | — |

### EmergencyAlerts

Tracks urgent alerts raised from inspection findings and their review and resolution.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AnomalyId | uuid | NOT NULL | FK → DetectedAnomalies |
| AssetId | uuid | NULL | FK → AssetComponents |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| DeliveryLatencySeconds | integer | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| Notes | text | NULL | — |
| Priority | text | NOT NULL | — |
| ReceivedAt | timestamp with time zone | NULL | — |
| ResolvedAt | timestamp with time zone | NULL | — |
| ReviewedByUserId | uuid | NULL | FK → Users |
| Status | text | NOT NULL | — |
| TriggeredAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### IncidentReports

Stores reported incidents associated with missions and assets.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AssetId | uuid | NOT NULL | FK → AssetComponents |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Description | text | NOT NULL | — |
| FileUrl | text | NOT NULL | — |
| IncidentType | text | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| ReportedAt | timestamp with time zone | NOT NULL | — |
| ReportedBy | uuid | NOT NULL | FK → Users |
| Severity | text | NOT NULL | — |
| Status | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### InspectionMedia

Stores metadata and file references for captured inspection media.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AiSource | text | NOT NULL | — |
| AssetId | uuid | NULL | FK → AssetComponents |
| CaptureLocation | geometry | NULL | — |
| CapturedAt | timestamp with time zone | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| FileUrl | text | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MediaType | text | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| TowerId | uuid | NULL | FK → Towers |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UploadedBy | uuid | NULL | FK → Users |
| ValidationStatus | text | NOT NULL | — |

### InspectionSchedules

Stores inspection scheduling information.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| CreatedByUserId | uuid | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsActive | boolean | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| Name | character varying(256) | NOT NULL | — |
| PlannedTime | time without time zone | NOT NULL | — |
| RecurrenceRule | character varying(512) | NOT NULL | — |
| RegionId | uuid | NOT NULL | FK → Regions |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### LineSegments

Stores segments belonging to transmission lines.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| FromAssetId | uuid | NOT NULL | FK → AssetComponents |
| Geometry | geometry(Geometry,4326) | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| PowerLineId | uuid | NOT NULL | FK → TransmissionLines |
| Sequence | integer | NOT NULL | — |
| Status | text | NOT NULL | — |
| ToAssetId | uuid | NOT NULL | FK → AssetComponents |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### MaintenanceProofs

Stores evidence submitted for maintenance work.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AfterRepairImageUrl | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| FileUrl | text | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| TechnicianNotes | text | NOT NULL | — |
| TicketId | uuid | NOT NULL | FK → MaintenanceTickets |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UploadedAt | timestamp with time zone | NOT NULL | — |
| UploadedBy | uuid | NOT NULL | FK → Users |

### MaintenanceTickets

Tracks maintenance work, assignments, priorities, and resolution.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AnomalyId | uuid | NOT NULL | FK → DetectedAnomalies |
| AssetId | uuid | NOT NULL | FK → AssetComponents |
| AssignedAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Description | text | NOT NULL | — |
| DueDate | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| ManagerId | uuid | NOT NULL | FK → Users |
| Priority | text | NOT NULL | — |
| ResolvedAt | timestamp with time zone | NULL | — |
| StartedAt | timestamp with time zone | NULL | — |
| Status | text | NOT NULL | — |
| TechnicianId | uuid | NOT NULL | FK → Users |
| TicketCode | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### ManagementUnits

Stores organizational management units and their hierarchy.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Code | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| Name | text | NOT NULL | — |
| ParentId | uuid | NULL | FK → ManagementUnits |
| Status | text | NOT NULL | — |
| Type | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### MaterialLogs

Records materials and components used during maintenance.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| ComponentCode | text | NOT NULL | — |
| ComponentName | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| FieldObservations | text | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| LoggedAt | timestamp with time zone | NOT NULL | — |
| LoggedBy | uuid | NOT NULL | FK → Users |
| QuantityUsed | integer | NOT NULL | — |
| TicketId | uuid | NOT NULL | FK → MaintenanceTickets |
| Unit | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### MissionAssignments

Records personnel assignments and responses to mission invitations.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AssignedAt | timestamp with time zone | NOT NULL | — |
| AssignedByUserId | uuid | NOT NULL | — |
| AssignmentRole | character varying(100) | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| EndedAt | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| IsRequired | boolean | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| RespondedAt | timestamp with time zone | NULL | — |
| ResponseReason | text | NULL | — |
| ResponseStatus | text | NOT NULL | — |
| Status | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UserId | uuid | NOT NULL | FK → Users |
| Version | bigint | NOT NULL | — |

### MissionCheckIns

Records personnel check-ins for missions.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CheckedInAt | timestamp with time zone | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| Status | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UserId | uuid | NOT NULL | FK → Users |

### MissionCommunicationLogs

Stores mission-related communications.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Content | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| SenderId | uuid | NULL | FK → Users |
| SenderName | character varying(255) | NOT NULL | — |
| SenderRole | character varying(50) | NOT NULL | — |
| Type | character varying(50) | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### MissionFlightLogs

Records flight execution and telemetry summaries for missions.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| ConnectionStatus | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| FlightDurationSeconds | integer | NOT NULL | — |
| GpsTrack | jsonb | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MaxAltitudeM | double precision | NOT NULL | — |
| MinBatteryRecorded | double precision | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| RecordedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### MissionTargetLines

Associates missions with target transmission lines.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| MissionId | uuid | NOT NULL | PK; FK → Missions |
| LineAssetId | uuid | NOT NULL | PK; FK → TransmissionLines |
| Status | text | NOT NULL | — |

### MissionTargets

Associates missions with target asset components and inspection progress.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AssetId | uuid | NOT NULL | FK → AssetComponents |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| InspectionStatus | text | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| Notes | text | NULL | — |
| Sequence | integer | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### Missions

Stores inspection missions, responsible personnel, assigned drones, and execution status.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AcceptedAt | timestamp with time zone | NULL | — |
| Boundary | geometry(Geometry,4326) | NULL | — |
| ConfirmationDeadline | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Description | text | NOT NULL | — |
| EmergencyReason | text | NULL | — |
| EndedAt | timestamp with time zone | NULL | — |
| IdempotencyKey | text | NULL | — |
| InspectorId | uuid | NULL | FK → Users |
| IsDeleted | boolean | NOT NULL | — |
| IsImmediate | boolean | NOT NULL | — |
| IsOverdueNotified | boolean | NOT NULL | — |
| ManagerId | uuid | NOT NULL | FK → Users |
| ManagerInstructions | text | NULL | — |
| MissionCode | text | NOT NULL | — |
| MissionType | text | NOT NULL | — |
| Objective | text | NOT NULL | — |
| PlannedEnd | timestamp with time zone | NULL | — |
| PlannedStart | timestamp with time zone | NULL | — |
| PostponeReason | text | NULL | — |
| PostponedAt | timestamp with time zone | NULL | — |
| PreMissionAssessmentId | uuid | NULL | FK → PreMissionAssessments |
| Priority | integer | NOT NULL | — |
| PriorityDefectsJson | text | NOT NULL | — |
| RegionId | uuid | NULL | FK → Regions |
| ScheduleId | uuid | NULL | FK → InspectionSchedules |
| ScheduledStartAt | timestamp with time zone | NULL | — |
| StartedAt | timestamp with time zone | NULL | — |
| Status | text | NOT NULL | — |
| Title | character varying(256) | NOT NULL | — |
| TriggerReason | text | NULL | — |
| UavId | uuid | NULL | FK → UAVs |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| Version | bigint | NOT NULL | — |

### Notifications

Stores notifications delivered to users and their read status.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Body | text | NOT NULL | — |
| IsPushed | boolean | NOT NULL | — |
| IsRead | boolean | NOT NULL | — |
| PushedAt | timestamp with time zone | NULL | — |
| ReadAt | timestamp with time zone | NULL | — |
| ReferenceId | uuid | NULL | — |
| ReferenceType | text | NOT NULL | — |
| SentAt | timestamp with time zone | NOT NULL | — |
| Title | text | NOT NULL | — |
| Type | text | NOT NULL | — |
| UserId | uuid | NOT NULL | FK → Users |

### OutboxMessages

Persists outgoing integration events for subsequent dispatch.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Attempts | integer | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| LastError | text | NULL | — |
| MessageType | character varying(256) | NOT NULL | — |
| OccurredAt | timestamp with time zone | NOT NULL | — |
| Payload | jsonb | NOT NULL | — |
| PublishedAt | timestamp with time zone | NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### PreMissionAssessmentAssets

Associates target assets with pre-mission assessments.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AssessmentId | uuid | NOT NULL | FK → PreMissionAssessments |
| AssetId | uuid | NOT NULL | FK → AssetComponents |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| Sequence | integer | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### PreMissionAssessmentDrones

Stores drone candidates, suitability, and estimated mission coverage.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AssessmentId | uuid | NOT NULL | FK → PreMissionAssessments |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| DroneId | uuid | NOT NULL | FK → UAVs |
| IsDeleted | boolean | NOT NULL | — |
| IsEligible | boolean | NOT NULL | — |
| OperationalAvailabilityStatus | text | NOT NULL | — |
| ReasonCode | text | NULL | — |
| SnapshotAt | timestamp with time zone | NOT NULL | — |
| TechnicalEligibilityStatus | text | NOT NULL | — |
| TechnicalHealth | text | NOT NULL | — |
| TechnicalInspectionId | uuid | NULL | FK → DroneTechnicalInspections |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| Suitability | text | NOT NULL | — |
| EstimatedFlightsNeeded | integer | NOT NULL | — |
| CoverageDistanceKm | double precision | NOT NULL | — |
| SuitabilityReason | text | NULL | — |

### PreMissionAssessmentPersonnel

Stores personnel candidates and their assessment information.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AssessmentId | uuid | NOT NULL | FK → PreMissionAssessments |
| AvailabilityStatus | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| EligibilityStatus | text | NOT NULL | — |
| Findings | jsonb | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| IsEligible | boolean | NOT NULL | — |
| ReasonCode | text | NULL | — |
| SnapshotAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UserId | uuid | NOT NULL | FK → Users |

### PreMissionAssessments

Stores feasibility and readiness assessments performed before mission creation.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| ConsumedByMissionId | uuid | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| EvaluationPolicyVersion | text | NULL | — |
| Findings | jsonb | NOT NULL | — |
| IdempotencyKey | text | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| ManagerId | uuid | NOT NULL | FK → Users |
| OverallTechnicalHealth | text | NOT NULL | — |
| PlannedEnd | timestamp with time zone | NOT NULL | — |
| PlannedStart | timestamp with time zone | NOT NULL | — |
| ProposedBoundary | geometry(Geometry,4326) | NULL | — |
| RegionId | uuid | NOT NULL | FK → Regions |
| SiteFeasibilityStatus | text | NOT NULL | — |
| Status | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| ValidUntil | timestamp with time zone | NULL | — |
| Version | bigint | NOT NULL | — |

### RefreshTokens

Stores refresh tokens and their validity and revocation information.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| DeviceInfo | text | NULL | — |
| ExpiresAt | timestamp with time zone | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| RevokedAt | timestamp with time zone | NULL | — |
| TokenHash | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UserId | uuid | NOT NULL | FK → Users |

### Regions

Stores geographic regions and their hierarchy.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Code | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Geom | geometry(Geometry,4326) | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| ParentId | uuid | NULL | FK → Regions |
| RegionName | text | NOT NULL | — |
| Type | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### ReportMissions

Associates reports with the missions they summarize.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| ReportId | uuid | NOT NULL | PK; FK → Reports |
| MissionId | uuid | NOT NULL | PK; FK → Missions |
| AssignedAt | timestamp with time zone | NOT NULL | — |

### Reports

Stores inspection report metadata and approval information.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| ApprovedAt | timestamp with time zone | NULL | — |
| ApprovedById | uuid | NULL | FK → Users |
| Code | character varying(50) | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | FK → Users |
| DateFrom | timestamp with time zone | NULL | — |
| DateTo | timestamp with time zone | NULL | — |
| DefectCount | integer | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Description | text | NULL | — |
| ExcelFileSize | bigint | NULL | — |
| ExcelFileUrl | text | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| PdfFileSize | bigint | NULL | — |
| PdfFileUrl | text | NULL | — |
| RejectionReason | text | NULL | — |
| Status | character varying(50) | NOT NULL | — |
| SubstationId | uuid | NULL | FK → Substations |
| Title | character varying(255) | NOT NULL | — |
| TransmissionLineId | uuid | NULL | FK → TransmissionLines |
| Type | character varying(50) | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### ResourceBookings

Reserves personnel or drones for mission time windows.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| DroneId | uuid | NULL | FK → UAVs |
| EndAt | timestamp with time zone | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| MissionId | uuid | NOT NULL | FK → Missions |
| StartAt | timestamp with time zone | NOT NULL | — |
| Status | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UserId | uuid | NULL | FK → Users |

### Roles

Defines roles available for authorization.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | int | NOT NULL | PK |
| Description | text | NOT NULL | — |
| RoleName | text | NOT NULL | — |

### Substations

Stores substations belonging to regions.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Geom | geometry | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| RegionAssetId | uuid | NOT NULL | FK → Regions |
| SubstationName | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| VoltageLevel | text | NOT NULL | — |

### SystemSettings

Stores centrally managed application configuration values.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Category | character varying(50) | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DataType | character varying(20) | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Description | character varying(500) | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| Key | character varying(100) | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| Value | character varying(2000) | NOT NULL | — |

### Towers

Stores towers along transmission lines.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Geom | geometry | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| LineAssetId | uuid | NOT NULL | FK → TransmissionLines |
| TowerCode | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

### TransmissionLines

Stores power transmission lines and their substation and management-unit associations.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Code | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Geom | geometry(Geometry,4326) | NULL | — |
| IsCriticalEdge | boolean | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| LineName | text | NOT NULL | — |
| ManagementUnitId | uuid | NULL | FK → ManagementUnits |
| Status | text | NOT NULL | — |
| SubstationAssetId | uuid | NOT NULL | FK → Substations |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| VoltageLevel | text | NOT NULL | — |

### TrustedDevices

Records recognized user devices used by authentication workflows.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| DeviceTokenHash | text | NOT NULL | — |
| ExpiresAt | timestamp with time zone | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| LastUsedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UserAgent | text | NULL | — |
| UserId | uuid | NOT NULL | FK → Users |

### UAVs

Stores drone inventory, operating status, technical capabilities, and management information.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| BatteryLevel | double precision | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| CurrentLocation | geometry | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| LastMaintenanceAt | timestamp with time zone | NULL | — |
| LastTechnicalInspectionId | uuid | NULL | — |
| Model | text | NOT NULL | — |
| OperationalStatus | text | NOT NULL | — |
| Status | text | NOT NULL | — |
| TechnicalHealth | text | NOT NULL | — |
| TechnicalHealthUpdatedAt | timestamp with time zone | NULL | — |
| UavCode | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| Version | bigint | NOT NULL | — |
| Name | character varying(256) | NOT NULL | — |
| Category | character varying(100) | NOT NULL | — |
| SerialNumber | character varying(256) | NOT NULL | — |
| AssignedRegionId | uuid | NULL | — |
| AssignedRegionName | character varying(256) | NULL | — |
| FlightEnduranceMinutes | double precision | NOT NULL | — |
| OperationalRangeKm | double precision | NOT NULL | — |
| CameraPayloadInfo | character varying(512) | NULL | — |

### UserGeographicScopes

Defines the geographic or organizational scope assigned to each user.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| ManagementUnitId | uuid | NULL | — |
| RegionId | uuid | NULL | — |
| SubstationId | uuid | NULL | — |
| TransmissionLineId | uuid | NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |
| UserId | uuid | NOT NULL | FK → Users |

### UserRoles

Associates users with roles.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| UserId | uuid | NOT NULL | PK; FK → Users |
| RoleId | integer | NOT NULL | PK; FK → Roles |
| AssignedAt | timestamp with time zone | NOT NULL | — |

### Users

Stores user accounts, profile information, authentication data, and account status.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| CreatedBy | uuid | NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Email | text | NOT NULL | — |
| FullName | text | NOT NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| IsEmailVerified | boolean | NOT NULL | — |
| Phone | text | NOT NULL | — |
| Status | text | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| UpdatedBy | uuid | NULL | — |

## 2.5. Additional Constraints and Scope

- PostgreSQL/PostGIS provides spatial storage. Column types above preserve the geometry declarations from EF metadata.
- Migration `20261001090000_AddResourceBookingExclusionConstraints` uses `btree_gist` and exclusion constraints to prevent overlapping active bookings for the same drone or user.
- Mapping configuration also defines check constraints for scope selection, assignment responses, assessment data, resource booking data, and technical metric values. Refer to the configuration and migrations for their exact expressions.
- Entity soft deletion and audit handling are implemented in ApplicationDbContext; they are application behavior rather than foreign-key relationships.
- Shared table names in multiple service contexts do not imply a separate physical database per service. Deployment topology must be confirmed from the deployed configuration.
- This document does not change database schema, run migrations, or read production records.
