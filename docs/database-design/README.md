# 2. Database Design

This section describes the PostgreSQL + PostGIS schema of UAV-PMS. It is generated from the live database
metadata by `scripts/db/generate_db_design_doc.py`; the production schema matches the OperationsService EF Core
migrations exactly. Regenerate it after every migration.

## 2.1. Files Description

| No | File / Directory | Description |
| --- | --- | --- |
| 01 | [domains/](domains/) | Per-domain Mermaid ER diagrams (`scripts/db/generate_domain_erd.py`). |
| 02 | [ApplicationDbContext.cs](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Persistence/ApplicationDbContext.cs) | EF Core data context: entity sets, soft delete and audit handling. |
| 03 | [UavPmsConfigurations.cs](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Persistence/Configurations/UavPmsConfigurations.cs) | Table, key, index, relationship and check-constraint mappings. |
| 04 | [Migrations/](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/) | Versioned schema changes; the only way the schema changes. |
| 05 | [Domain/Entities/](../../Services/OperationsService/UavPms.OperationsService.Domain/Entities/) | Entity classes mapped to the tables. |
| 06 | [seed_local_dev.sql](../../scripts/seed_local_dev.sql) | Minimal local seed (region + your admin account). |

## 2.2. Database Table Relationships

The schema contains **43 application tables** and **93 foreign-key relationships**. Framework tables (EF migration history, Hangfire) and tables of other systems sharing the database (Active Learning, session store) are not listed.

| No | Child table | Foreign key | Parent table | Delete behavior |
| --- | --- | --- | --- | --- |
| 01 | AIAnalysisRuns | MediaId | InspectionMedia | Restrict |
| 02 | AIAnalysisRuns | RequestedBy | Users | Restrict |
| 03 | AIAnalysisRuns | UavId | UAVs | Set null |
| 04 | AnomalyMedia | AnomalyId | DetectedAnomalies | Cascade |
| 05 | AnomalyMedia | MediaId | InspectionMedia | Cascade |
| 06 | AuditLogs | UserId | Users | Restrict |
| 07 | DetectedAnomalies | AnalysisRunId | AIAnalysisRuns | Restrict |
| 08 | DetectedAnomalies | AnalysisRunId | AIAnalysisRuns | No action |
| 09 | DetectedAnomalies | AnalystId | Users | Restrict |
| 10 | DetectedAnomalies | CategoryId | DefectCategories | Restrict |
| 11 | DetectedAnomalies | MediaId | InspectionMedia | Cascade |
| 12 | DetectedAnomalies | ReportedById | Users | Restrict |
| 13 | DetectedAnomalies | SourceTicketId | MaintenanceTickets | Restrict |
| 14 | DetectedAnomalies | SpanId | Spans | Restrict |
| 15 | DetectedAnomalies | SupersededById | DetectedAnomalies | Set null |
| 16 | DetectedAnomalies | TowerId | Towers | Restrict |
| 17 | DroneFlightControllers | DroneId | UAVs | Cascade |
| 18 | DroneTechnicalInspections | DroneId | UAVs | Cascade |
| 19 | DroneTechnicalInspections | TechnicianId | Users | Restrict |
| 20 | DroneTechnicalMetrics | InspectionId | DroneTechnicalInspections | Cascade |
| 21 | IncidentReports | MissionId | Missions | Restrict |
| 22 | IncidentReports | ReportedBy | Users | Restrict |
| 23 | IncidentReports | TowerId | Towers | Set null |
| 24 | InspectionMedia | MissionId | Missions | Restrict |
| 25 | InspectionMedia | ParentMediaId | InspectionMedia | Restrict |
| 26 | InspectionMedia | ReviewedById | Users | Restrict |
| 27 | InspectionMedia | TowerId | Towers | Set null |
| 28 | InspectionMedia | UploadedBy | Users | Restrict |
| 29 | InspectionProjects | ClosedById | Users | Restrict |
| 30 | InspectionProjects | ManagerId | Users | Restrict |
| 31 | InspectionProjects | RegionId | Regions | Restrict |
| 32 | InspectionProjects | TransmissionLineId | TransmissionLines | Restrict |
| 33 | InspectionProjects | TransmissionLineId | TransmissionLines | Restrict |
| 34 | MaintenanceProofs | TicketId | MaintenanceTickets | Cascade |
| 35 | MaintenanceProofs | UploadedBy | Users | Restrict |
| 36 | MaintenanceTicketReworks | RequestedById | Users | Restrict |
| 37 | MaintenanceTicketReworks | TicketId | MaintenanceTickets | Cascade |
| 38 | MaintenanceTickets | AnomalyId | DetectedAnomalies | Restrict |
| 39 | MaintenanceTickets | ManagerId | Users | Restrict |
| 40 | MaintenanceTickets | MissionId | Missions | Restrict |
| 41 | MaintenanceTickets | ProjectId | InspectionProjects | Restrict |
| 42 | MaintenanceTickets | TechnicianId | Users | Restrict |
| 43 | MissionAssignments | AssignedById | Users | Restrict |
| 44 | MissionAssignments | MissionId | Missions | Cascade |
| 45 | MissionAssignments | UserId | Users | Restrict |
| 46 | MissionCheckIns | MissionId | Missions | Cascade |
| 47 | MissionCheckIns | UserId | Users | Restrict |
| 48 | MissionCommunicationLogs | MissionId | Missions | Cascade |
| 49 | MissionCommunicationLogs | SenderId | Users | Restrict |
| 50 | MissionFlightLogs | MissionId | Missions | Cascade |
| 51 | MissionPriorityDefects | CategoryId | DefectCategories | Cascade |
| 52 | MissionPriorityDefects | MissionId | Missions | Cascade |
| 53 | Missions | ManagerId | Users | Restrict |
| 54 | Missions | PreMissionAssessmentId | PreMissionAssessments | Restrict |
| 55 | Missions | ProjectId | InspectionProjects | Restrict |
| 56 | Missions | RegionId | Regions | Restrict |
| 57 | Missions | UavId | UAVs | Restrict |
| 58 | MissionTargets | MissionId | Missions | Cascade |
| 59 | MissionTargets | TowerId | Towers | Restrict |
| 60 | Notifications | UserId | Users | Cascade |
| 61 | PreMissionAssessmentDrones | AssessmentId | PreMissionAssessments | Cascade |
| 62 | PreMissionAssessmentDrones | DroneId | UAVs | Restrict |
| 63 | PreMissionAssessmentDrones | TechnicalInspectionId | DroneTechnicalInspections | Restrict |
| 64 | PreMissionAssessmentPersonnel | AssessmentId | PreMissionAssessments | Cascade |
| 65 | PreMissionAssessmentPersonnel | UserId | Users | Restrict |
| 66 | PreMissionAssessments | ManagerId | Users | Restrict |
| 67 | PreMissionAssessments | ProjectId | InspectionProjects | Restrict |
| 68 | PreMissionAssessments | RegionId | Regions | Restrict |
| 69 | PreMissionAssessmentTowers | AssessmentId | PreMissionAssessments | Cascade |
| 70 | PreMissionAssessmentTowers | TowerId | Towers | Restrict |
| 71 | RefreshTokens | UserId | Users | Cascade |
| 72 | Regions | ParentId | Regions | Restrict |
| 73 | ReportMissions | MissionId | Missions | Restrict |
| 74 | ReportMissions | ReportId | Reports | Cascade |
| 75 | Reports | ApprovedById | Users | Restrict |
| 76 | Reports | CreatedBy | Users | Restrict |
| 77 | Reports | RegionId | Regions | Set null |
| 78 | ResourceBookings | DroneId | UAVs | Restrict |
| 79 | ResourceBookings | MissionId | Missions | Cascade |
| 80 | ResourceBookings | UserId | Users | Restrict |
| 81 | Spans | FromTowerId | Towers | Restrict |
| 82 | Spans | ToTowerId | Towers | Restrict |
| 83 | Spans | TransmissionLineId | TransmissionLines | Restrict |
| 84 | Towers | RegionId | Regions | Restrict |
| 85 | Towers | TransmissionLineId | TransmissionLines | Restrict |
| 86 | TransmissionLines | RegionId | Regions | Restrict |
| 87 | TrustedDevices | UserId | Users | Cascade |
| 88 | UAVs | AssignedRegionId | Regions | Set null |
| 89 | UAVs | LastTechnicalInspectionId | DroneTechnicalInspections | Set null |
| 90 | UserGeographicScopes | RegionId | Regions | Cascade |
| 91 | UserGeographicScopes | UserId | Users | Cascade |
| 92 | UserRoles | RoleId | Roles | Cascade |
| 93 | UserRoles | UserId | Users | Cascade |

## 2.3. Table Descriptions

| No | Table | Description |
| --- | --- | --- |
| 01 | AIAnalysisRuns | AI analysis jobs per media item (queued, processing, completed, failed), model and timing. |
| 02 | AnomalyMedia | Links a defect to the images or captured video frames that show it, with display order. |
| 03 | AuditLogs | Records changes to application data and the acting user. |
| 04 | DefectCategories | Defect classes, severity weight and whether the class is an emergency class. |
| 05 | DetectedAnomalies | Defects found by AI or reported manually: category, confidence, location, tower/span anchor and review status. |
| 06 | DroneFlightControllers | Flight controller identities and pairing history for drones. |
| 07 | DroneTechnicalInspections | Technical inspections (BIST, health) used to decide drone readiness. |
| 08 | DroneTechnicalMetrics | Individual measurements captured during a drone technical inspection. |
| 09 | IncidentReports | Incidents reported during mission execution. |
| 10 | InspectionMedia | Images and videos uploaded for a mission: storage key, capture time, GPS and AI processing status. |
| 11 | InspectionProjects | Inspection projects: one region and one transmission line, period, manager and status. |
| 12 | MaintenanceProofs | After-repair photos submitted by the technician for a maintenance ticket. |
| 13 | MaintenanceTicketReworks | Rework requests on a maintenance ticket, with reason and resubmission time. |
| 14 | MaintenanceTickets | Maintenance work created from confirmed defects: assignment, priority, repair details and verification. |
| 15 | MissionAssignments | Named Inspector / Analyst / Technician assigned to a mission and their responses. |
| 16 | MissionCheckIns | GPS check-ins at the mission site. |
| 17 | MissionCommunicationLogs | Mission-related communication entries. |
| 18 | MissionFlightLogs | Flight summaries submitted for a mission. |
| 19 | MissionPriorityDefects | Defect categories marked as priorities for a mission. |
| 20 | Missions | Inspection missions: project, assessment, region, drone, schedule, priority and status. |
| 21 | MissionTargets | Ordered towers assigned to a mission (a contiguous range on the project line). |
| 22 | Notifications | In-app notifications delivered to users and their read status. |
| 23 | OutboxMessages | Outgoing integration events persisted for reliable dispatch to RabbitMQ. |
| 24 | PreMissionAssessmentDrones | Drone candidates in an MF01 assessment and their eligibility. |
| 25 | PreMissionAssessmentPersonnel | Personnel candidates in an MF01 assessment and their availability. |
| 26 | PreMissionAssessments | MF01 readiness assessments (weather, drones, headcount per role) performed before mission creation. |
| 27 | PreMissionAssessmentTowers | Towers selected in an MF01 assessment. |
| 28 | ProcessedInboxEvents | Consumed integration events, used to process each event only once. |
| 29 | RefreshTokens | Refresh tokens and their validity and revocation information. |
| 30 | Regions | Geographic regions (city and wards) with geometry and hierarchy. |
| 31 | ReportMissions | Associates reports with the missions they cover. |
| 32 | Reports | Issued reports: sealed snapshot, version, approval and source mission or ticket. |
| 33 | ResourceBookings | Time-window reservations of drones and personnel for missions (no overlaps). |
| 34 | Roles | Roles available for authorization. |
| 35 | Spans | Line segments between two consecutive towers of a transmission line. |
| 36 | SystemSettings | Centrally managed configuration values (SystemAdmin only). |
| 37 | Towers | Towers ordered along a transmission line, with location and region. |
| 38 | TransmissionLines | Power transmission lines within a region. |
| 39 | TrustedDevices | Recognized user devices that may skip the OTP step. |
| 40 | UAVs | Drone inventory, operating status, technical health and capabilities. |
| 41 | UserGeographicScopes | Regions each user may access. |
| 42 | UserRoles | Associates users with roles. |
| 43 | Users | User accounts, profile, authentication data and account status. |

## 2.4. Column Dictionary

`NULL` marks an optional column. Composite primary keys are marked on each participating column.

### AIAnalysisRuns

AI analysis jobs per media item (queued, processing, completed, failed), model and timing.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MediaId | uuid | NOT NULL | FK → InspectionMedia |
| ExecutionLocation | character varying(10) | NOT NULL | — |
| UavId | uuid | NULL | FK → UAVs |
| RequestedBy | uuid | NULL | FK → Users |
| AnalysisType | character varying(40) | NOT NULL | — |
| ModelName | character varying(100) | NOT NULL | — |
| ModelVersion | character varying(50) | NULL | — |
| Status | character varying(20) | NOT NULL | — |
| SourceEventId | uuid | NULL | — |
| BatchId | uuid | NULL | — |
| ErrorMessage | text | NULL | — |
| StartedAt | timestamp with time zone | NULL | — |
| CompletedAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### AnomalyMedia

Links a defect to the images or captured video frames that show it, with display order.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AnomalyId | uuid | NOT NULL | FK → DetectedAnomalies |
| MediaId | uuid | NOT NULL | FK → InspectionMedia |
| DisplayOrder | integer | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### AuditLogs

Records changes to application data and the acting user.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| UserId | uuid | NULL | FK → Users |
| TableName | character varying(100) | NOT NULL | — |
| RecordId | uuid | NOT NULL | — |
| ActionType | character varying(100) | NOT NULL | — |
| OldValues | jsonb | NOT NULL | — |
| NewValues | jsonb | NOT NULL | — |
| IpAddress | text | NOT NULL | — |
| UserAgent | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |

### DefectCategories

Defect classes, severity weight and whether the class is an emergency class.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | integer | NOT NULL | PK |
| CategoryCode | text | NOT NULL | — |
| CategoryName | text | NOT NULL | — |
| SeverityWeight | double precision | NOT NULL | — |
| IsEmergencyClass | boolean | NOT NULL | — |
| Description | text | NOT NULL | — |

### DetectedAnomalies

Defects found by AI or reported manually: category, confidence, location, tower/span anchor and review status.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MediaId | uuid | NULL | FK → InspectionMedia |
| CategoryId | integer | NOT NULL | FK → DefectCategories |
| AnalystId | uuid | NULL | FK → Users |
| BoundingBox | jsonb | NOT NULL | — |
| ConfidenceScore | double precision | NOT NULL | — |
| ValidationStatus | character varying(20) | NOT NULL | — |
| AnalystNotes | text | NOT NULL | — |
| ValidatedAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| AiDetectionId | character varying(128) | NULL | — |
| CropUrl | character varying(2048) | NULL | — |
| FrameIndex | integer | NULL | — |
| ImageUrl | character varying(2048) | NULL | — |
| FrameTimeSeconds | double precision | NULL | — |
| AnalystFeedback | jsonb | NULL | — |
| TowerId | uuid | NULL | FK → Towers |
| AnalysisRunId | uuid | NULL | FK → AIAnalysisRuns |
| SupersededById | uuid | NULL | FK → DetectedAnomalies |
| Location | geometry(Point,4326) | NULL | — |
| EmergencyReviewNotifiedAt | timestamp with time zone | NULL | — |
| Description | character varying(500) | NULL | — |
| ReportedById | uuid | NULL | FK → Users |
| Severity | character varying(20) | NULL | — |
| SourceTicketId | uuid | NULL | FK → MaintenanceTickets |
| SpanId | uuid | NULL | FK → Spans |
| TargetAssetType | character varying(16) | NULL | — |

### DroneFlightControllers

Flight controller identities and pairing history for drones.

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
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### DroneTechnicalInspections

Technical inspections (BIST, health) used to decide drone readiness.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| DroneId | uuid | NOT NULL | FK → UAVs |
| Status | character varying(20) | NOT NULL | — |
| Health | character varying(20) | NOT NULL | — |
| SourceType | character varying(20) | NOT NULL | — |
| SourceVersion | text | NOT NULL | — |
| RawSnapshot | jsonb | NOT NULL | — |
| CompletedAt | timestamp with time zone | NULL | — |
| ValidUntil | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Notes | text | NULL | — |
| PolicyVersion | character varying(50) | NULL | — |
| StartedAt | timestamp with time zone | NOT NULL | — |
| TechnicianId | uuid | NULL | FK → Users |
| Version | bigint | NOT NULL | — |

### DroneTechnicalMetrics

Individual measurements captured during a drone technical inspection.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| InspectionId | uuid | NOT NULL | FK → DroneTechnicalInspections |
| MetricCode | character varying(100) | NOT NULL | — |
| NumericValue | numeric | NULL | — |
| Passed | boolean | NOT NULL | — |
| ValueText | text | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| BoolValue | boolean | NULL | — |
| IsRequired | boolean | NOT NULL | — |
| Metadata | jsonb | NULL | — |
| Severity | character varying(20) | NOT NULL | — |
| Subsystem | character varying(100) | NOT NULL | — |
| Unit | text | NULL | — |

### IncidentReports

Incidents reported during mission execution.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MissionId | uuid | NOT NULL | FK → Missions |
| ReportedBy | uuid | NOT NULL | FK → Users |
| IncidentType | text | NOT NULL | — |
| Severity | text | NOT NULL | — |
| Description | text | NOT NULL | — |
| Status | character varying(20) | NOT NULL | — |
| ReportedAt | timestamp with time zone | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| TowerId | uuid | NULL | FK → Towers |

### InspectionMedia

Images and videos uploaded for a mission: storage key, capture time, GPS and AI processing status.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MissionId | uuid | NULL | FK → Missions |
| MediaType | character varying(10) | NOT NULL | — |
| FileUrl | character varying(2048) | NOT NULL | — |
| ValidationStatus | character varying(20) | NOT NULL | — |
| CapturedAt | timestamp with time zone | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| TowerId | uuid | NULL | FK → Towers |
| CaptureLocation | geometry(Point,4326) | NULL | — |
| UploadedBy | uuid | NULL | FK → Users |
| Checksum | character varying(64) | NULL | — |
| FileSizeBytes | bigint | NULL | — |
| WidthPx | integer | NULL | — |
| HeightPx | integer | NULL | — |
| DurationSeconds | double precision | NULL | — |
| Fps | double precision | NULL | — |
| GpsTrackJson | jsonb | NULL | — |
| Source | character varying(20) | NOT NULL | — |
| AiProcessingStatus | character varying(20) | NOT NULL | — |
| ParentMediaId | uuid | NULL | FK → InspectionMedia |
| ReviewStatus | character varying(20) | NOT NULL | — |
| ReviewedAt | timestamp with time zone | NULL | — |
| ReviewedById | uuid | NULL | FK → Users |
| TimestampSeconds | double precision | NULL | — |

### InspectionProjects

Inspection projects: one region and one transmission line, period, manager and status.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| ProjectCode | character varying(50) | NOT NULL | — |
| Name | character varying(200) | NOT NULL | — |
| Description | text | NULL | — |
| RegionId | uuid | NOT NULL | FK → Regions |
| ManagerId | uuid | NOT NULL | FK → Users |
| Status | character varying(24) | NOT NULL | — |
| StartDate | timestamp with time zone | NOT NULL | — |
| EndDate | timestamp with time zone | NOT NULL | — |
| EarlyCloseReason | character varying(500) | NULL | — |
| ClosedAt | timestamp with time zone | NULL | — |
| ClosedById | uuid | NULL | FK → Users |
| Version | bigint | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| TransmissionLineId | uuid | NULL | FK → TransmissionLines |

### MaintenanceProofs

After-repair photos submitted by the technician for a maintenance ticket.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| TicketId | uuid | NOT NULL | FK → MaintenanceTickets |
| UploadedBy | uuid | NOT NULL | FK → Users |
| FileUrl | character varying(2048) | NOT NULL | — |
| TechnicianNotes | text | NOT NULL | — |
| UploadedAt | timestamp with time zone | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| ProofType | character varying(30) | NOT NULL | — |

### MaintenanceTicketReworks

Rework requests on a maintenance ticket, with reason and resubmission time.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| TicketId | uuid | NOT NULL | FK → MaintenanceTickets |
| ReworkNumber | integer | NOT NULL | — |
| Reason | text | NOT NULL | — |
| RequestedById | uuid | NOT NULL | FK → Users |
| RequestedAt | timestamp with time zone | NOT NULL | — |
| ResubmittedAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### MaintenanceTickets

Maintenance work created from confirmed defects: assignment, priority, repair details and verification.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| TicketCode | character varying(50) | NOT NULL | — |
| AnomalyId | uuid | NOT NULL | FK → DetectedAnomalies |
| ManagerId | uuid | NOT NULL | FK → Users |
| TechnicianId | uuid | NULL | FK → Users |
| Status | character varying(30) | NOT NULL | — |
| Priority | character varying(20) | NOT NULL | — |
| Description | text | NOT NULL | — |
| DueDate | timestamp with time zone | NULL | — |
| AssignedAt | timestamp with time zone | NULL | — |
| StartedAt | timestamp with time zone | NULL | — |
| ResolvedAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| DueReminderNotifiedAt | timestamp with time zone | NULL | — |
| OverdueNotifiedAt | timestamp with time zone | NULL | — |
| ActualCompletedAt | timestamp with time zone | NULL | — |
| CorrectiveAction | text | NULL | — |
| ExecutionMethod | character varying(20) | NULL | — |
| MissionId | uuid | NULL | FK → Missions |
| ProjectId | uuid | NULL | FK → InspectionProjects |
| RootCause | text | NULL | — |
| VerificationNotes | text | NULL | — |

### MissionAssignments

Named Inspector / Analyst / Technician assigned to a mission and their responses.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MissionId | uuid | NOT NULL | FK → Missions |
| UserId | uuid | NOT NULL | FK → Users |
| AssignmentRole | character varying(100) | NOT NULL | — |
| Status | character varying(20) | NOT NULL | — |
| AssignedById | uuid | NOT NULL | FK → Users |
| EndedAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| AssignedAt | timestamp with time zone | NOT NULL | — |
| IsRequired | boolean | NOT NULL | — |
| RespondedAt | timestamp with time zone | NULL | — |
| ResponseReason | text | NULL | — |
| ResponseStatus | character varying(20) | NOT NULL | — |
| Version | bigint | NOT NULL | — |

### MissionCheckIns

GPS check-ins at the mission site.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MissionId | uuid | NOT NULL | FK → Missions |
| UserId | uuid | NOT NULL | FK → Users |
| CheckedInAt | timestamp with time zone | NOT NULL | — |
| Status | character varying(20) | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| CheckInLocation | geometry | NULL | — |

### MissionCommunicationLogs

Mission-related communication entries.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MissionId | uuid | NOT NULL | FK → Missions |
| SenderId | uuid | NULL | FK → Users |
| Type | character varying(50) | NOT NULL | — |
| Content | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### MissionFlightLogs

Flight summaries submitted for a mission.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MissionId | uuid | NOT NULL | FK → Missions |
| GpsTrack | jsonb | NOT NULL | — |
| MinBatteryRecorded | double precision | NOT NULL | — |
| MaxAltitudeM | double precision | NOT NULL | — |
| FlightDurationSeconds | integer | NOT NULL | — |
| ConnectionStatus | character varying(20) | NOT NULL | — |
| RecordedAt | timestamp with time zone | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### MissionPriorityDefects

Defect categories marked as priorities for a mission.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| MissionId | uuid | NOT NULL | PK, FK → Missions |
| CategoryId | integer | NOT NULL | PK, FK → DefectCategories |

### Missions

Inspection missions: project, assessment, region, drone, schedule, priority and status.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MissionCode | character varying(50) | NOT NULL | — |
| ManagerId | uuid | NOT NULL | FK → Users |
| UavId | uuid | NULL | FK → UAVs |
| Status | character varying(30) | NOT NULL | — |
| StartedAt | timestamp with time zone | NULL | — |
| EndedAt | timestamp with time zone | NULL | — |
| Description | text | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Title | character varying(256) | NOT NULL | — |
| RegionId | uuid | NULL | FK → Regions |
| MissionType | character varying(20) | NOT NULL | — |
| TriggerReason | text | NULL | — |
| PlannedStart | timestamp with time zone | NULL | — |
| PlannedEnd | timestamp with time zone | NULL | — |
| Boundary | geometry(Geometry,4326) | NULL | — |
| Version | bigint | NOT NULL | — |
| PreMissionAssessmentId | uuid | NULL | FK → PreMissionAssessments |
| AcceptedAt | timestamp with time zone | NULL | — |
| IdempotencyKey | text | NULL | — |
| PostponeReason | text | NULL | — |
| PostponedAt | timestamp with time zone | NULL | — |
| ConfirmationDeadline | timestamp with time zone | NULL | — |
| ManagerInstructions | text | NULL | — |
| Priority | integer | NOT NULL | — |
| Objective | character varying(30) | NOT NULL | — |
| IsImmediate | boolean | NOT NULL | — |
| OverdueNotifiedAt | timestamp with time zone | NULL | — |
| CheckInOverdueNotifiedAt | timestamp with time zone | NULL | — |
| ProjectId | uuid | NULL | FK → InspectionProjects |

### MissionTargets

Ordered towers assigned to a mission (a contiguous range on the project line).

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MissionId | uuid | NOT NULL | FK → Missions |
| Sequence | integer | NOT NULL | — |
| TowerId | uuid | NOT NULL | FK → Towers |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### Notifications

In-app notifications delivered to users and their read status.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| UserId | uuid | NOT NULL | FK → Users |
| Type | character varying(50) | NOT NULL | — |
| ReferenceType | character varying(50) | NOT NULL | — |
| ReferenceId | uuid | NULL | — |
| Title | text | NOT NULL | — |
| Body | text | NOT NULL | — |
| SentAt | timestamp with time zone | NOT NULL | — |
| ReadAt | timestamp with time zone | NULL | — |
| PushedAt | timestamp with time zone | NULL | — |

### OutboxMessages

Outgoing integration events persisted for reliable dispatch to RabbitMQ.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MessageType | character varying(256) | NOT NULL | — |
| Payload | jsonb | NOT NULL | — |
| OccurredAt | timestamp with time zone | NOT NULL | — |
| PublishedAt | timestamp with time zone | NULL | — |
| Attempts | integer | NOT NULL | — |
| LastError | text | NULL | — |
| DeadLetteredAt | timestamp with time zone | NULL | — |
| NextAttemptAt | timestamp with time zone | NULL | — |

### PreMissionAssessmentDrones

Drone candidates in an MF01 assessment and their eligibility.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AssessmentId | uuid | NOT NULL | FK → PreMissionAssessments |
| DroneId | uuid | NOT NULL | FK → UAVs |
| TechnicalHealth | character varying(20) | NOT NULL | — |
| TechnicalInspectionId | uuid | NULL | FK → DroneTechnicalInspections |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| OperationalAvailabilityStatus | character varying(20) | NOT NULL | — |
| ReasonCode | character varying(50) | NULL | — |
| SnapshotAt | timestamp with time zone | NOT NULL | — |
| TechnicalEligibilityStatus | character varying(20) | NOT NULL | — |
| Suitability | character varying(20) | NOT NULL | — |
| EstimatedFlightsNeeded | integer | NOT NULL | — |
| CoverageDistanceKm | double precision | NOT NULL | — |
| SuitabilityReason | text | NULL | — |

### PreMissionAssessmentPersonnel

Personnel candidates in an MF01 assessment and their availability.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AssessmentId | uuid | NOT NULL | FK → PreMissionAssessments |
| UserId | uuid | NOT NULL | FK → Users |
| Findings | jsonb | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| AvailabilityStatus | character varying(20) | NOT NULL | — |
| EligibilityStatus | character varying(20) | NOT NULL | — |
| ReasonCode | character varying(50) | NULL | — |
| SnapshotAt | timestamp with time zone | NOT NULL | — |

### PreMissionAssessments

MF01 readiness assessments (weather, drones, headcount per role) performed before mission creation.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| ManagerId | uuid | NOT NULL | FK → Users |
| RegionId | uuid | NOT NULL | FK → Regions |
| PlannedStart | timestamp with time zone | NOT NULL | — |
| PlannedEnd | timestamp with time zone | NOT NULL | — |
| ProposedBoundary | geometry(Geometry,4326) | NULL | — |
| Status | character varying(20) | NOT NULL | — |
| OverallTechnicalHealth | character varying(20) | NOT NULL | — |
| ValidUntil | timestamp with time zone | NULL | — |
| Version | bigint | NOT NULL | — |
| Findings | jsonb | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| EvaluationPolicyVersion | character varying(50) | NULL | — |
| SiteFeasibilityStatus | character varying(20) | NOT NULL | — |
| IdempotencyKey | text | NULL | — |
| ProjectId | uuid | NULL | FK → InspectionProjects |

### PreMissionAssessmentTowers

Towers selected in an MF01 assessment.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| AssessmentId | uuid | NOT NULL | FK → PreMissionAssessments |
| TowerId | uuid | NOT NULL | FK → Towers |
| Sequence | integer | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### ProcessedInboxEvents

Consumed integration events, used to process each event only once.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| EventId | uuid | NOT NULL | PK |
| ConsumerName | character varying(120) | NOT NULL | PK |
| ProcessedAt | timestamp with time zone | NOT NULL | — |

### RefreshTokens

Refresh tokens and their validity and revocation information.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| UserId | uuid | NOT NULL | FK → Users |
| TokenHash | character varying(128) | NOT NULL | — |
| ExpiresAt | timestamp with time zone | NOT NULL | — |
| RevokedAt | timestamp with time zone | NULL | — |
| DeviceInfo | text | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### Regions

Geographic regions (city and wards) with geometry and hierarchy.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Name | character varying(150) | NOT NULL | — |
| Geom | geometry(Geometry,4326) | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Code | text | NOT NULL | — |
| Type | text | NOT NULL | — |
| ParentId | uuid | NULL | FK → Regions |
| IsActive | boolean | NOT NULL | — |
| Description | character varying(500) | NULL | — |

### ReportMissions

Associates reports with the missions they cover.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| ReportId | uuid | NOT NULL | PK, FK → Reports |
| MissionId | uuid | NOT NULL | PK, FK → Missions |
| AddedAt | timestamp with time zone | NOT NULL | — |

### Reports

Issued reports: sealed snapshot, version, approval and source mission or ticket.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Code | character varying(50) | NOT NULL | — |
| Title | character varying(255) | NOT NULL | — |
| Type | character varying(50) | NOT NULL | — |
| Status | character varying(50) | NOT NULL | — |
| Description | text | NULL | — |
| DateFrom | timestamp with time zone | NULL | — |
| DateTo | timestamp with time zone | NULL | — |
| RejectionReason | text | NULL | — |
| ApprovedById | uuid | NULL | FK → Users |
| ApprovedAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | FK → Users |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| RegionId | uuid | NULL | FK → Regions |
| Snapshot | jsonb | NULL | — |
| PdfBytes | bytea | NULL | — |
| SourceId | uuid | NULL | — |
| Version | integer | NULL | — |

### ResourceBookings

Time-window reservations of drones and personnel for missions (no overlaps).

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| MissionId | uuid | NOT NULL | FK → Missions |
| UserId | uuid | NULL | FK → Users |
| DroneId | uuid | NULL | FK → UAVs |
| StartAt | timestamp with time zone | NOT NULL | — |
| EndAt | timestamp with time zone | NOT NULL | — |
| Status | character varying(20) | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### Roles

Roles available for authorization.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | integer | NOT NULL | PK |
| RoleName | character varying(50) | NOT NULL | — |
| Description | text | NOT NULL | — |

### Spans

Line segments between two consecutive towers of a transmission line.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| TransmissionLineId | uuid | NOT NULL | FK → TransmissionLines |
| FromTowerId | uuid | NOT NULL | FK → Towers |
| ToTowerId | uuid | NOT NULL | FK → Towers |
| SpanCode | character varying(100) | NOT NULL | — |
| SequenceOrder | integer | NOT NULL | — |
| Geom | geometry(LineString,4326) | NOT NULL | — |
| LengthMeters | double precision | NOT NULL | — |
| IsActive | boolean | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### SystemSettings

Centrally managed configuration values (SystemAdmin only).

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| Key | character varying(100) | NOT NULL | — |
| Value | character varying(2000) | NOT NULL | — |
| Description | character varying(500) | NULL | — |
| Category | character varying(50) | NULL | — |
| DataType | character varying(20) | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### Towers

Towers ordered along a transmission line, with location and region.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| TowerCode | text | NOT NULL | — |
| Geom | geometry | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| Address | character varying(500) | NULL | — |
| TowerType | character varying(100) | NULL | — |
| RegionId | uuid | NOT NULL | FK → Regions |
| IsActive | boolean | NOT NULL | — |
| SequenceOrder | integer | NOT NULL | — |
| TransmissionLineId | uuid | NULL | FK → TransmissionLines |

### TransmissionLines

Power transmission lines within a region.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| RegionId | uuid | NOT NULL | FK → Regions |
| LineCode | character varying(50) | NOT NULL | — |
| Name | character varying(150) | NOT NULL | — |
| VoltageKv | integer | NOT NULL | — |
| Description | character varying(500) | NULL | — |
| IsActive | boolean | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### TrustedDevices

Recognized user devices that may skip the OTP step.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| UserId | uuid | NOT NULL | FK → Users |
| DeviceTokenHash | character varying(128) | NOT NULL | — |
| ExpiresAt | timestamp with time zone | NOT NULL | — |
| LastUsedAt | timestamp with time zone | NOT NULL | — |
| UserAgent | text | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### UAVs

Drone inventory, operating status, technical health and capabilities.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| UavCode | text | NOT NULL | — |
| Model | character varying(256) | NOT NULL | — |
| FlightStatus | character varying(20) | NOT NULL | — |
| BatteryLevel | double precision | NULL | — |
| CurrentLocation | geometry | NULL | — |
| LastMaintenanceAt | timestamp with time zone | NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| OperationalStatus | character varying(20) | NOT NULL | — |
| TechnicalHealth | character varying(20) | NOT NULL | — |
| LastTechnicalInspectionId | uuid | NULL | FK → DroneTechnicalInspections |
| Version | bigint | NOT NULL | — |
| Name | character varying(256) | NOT NULL | — |
| Category | character varying(100) | NOT NULL | — |
| SerialNumber | character varying(256) | NOT NULL | — |
| AssignedRegionId | uuid | NULL | FK → Regions |
| FlightEnduranceMinutes | double precision | NOT NULL | — |
| OperationalRangeKm | double precision | NOT NULL | — |
| CameraPayloadInfo | character varying(512) | NULL | — |
| LastTelemetryAt | timestamp with time zone | NULL | — |

### UserGeographicScopes

Regions each user may access.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| UserId | uuid | NOT NULL | FK → Users |
| RegionId | uuid | NOT NULL | FK → Regions |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |

### UserRoles

Associates users with roles.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| UserId | uuid | NOT NULL | PK, FK → Users |
| RoleId | integer | NOT NULL | PK, FK → Roles |
| AssignedAt | timestamp with time zone | NOT NULL | — |

### Users

User accounts, profile, authentication data and account status.

| Column | PostgreSQL type | Nullable | Key / Reference |
| --- | --- | --- | --- |
| Id | uuid | NOT NULL | PK |
| PasswordHash | text | NOT NULL | — |
| FullName | text | NOT NULL | — |
| Email | text | NOT NULL | — |
| Phone | text | NOT NULL | — |
| Status | character varying(20) | NOT NULL | — |
| CreatedAt | timestamp with time zone | NOT NULL | — |
| UpdatedAt | timestamp with time zone | NULL | — |
| CreatedBy | uuid | NULL | — |
| UpdatedBy | uuid | NULL | — |
| IsDeleted | boolean | NOT NULL | — |
| DeletedAt | timestamp with time zone | NULL | — |
| IsEmailVerified | boolean | NOT NULL | — |

## 2.5. Additional Constraints and Scope

- PostGIS stores tower points, span lines and region polygons in SRID 4326.
- 55 check constraints restrict enum-like text columns to their allowed values.
- Exclusion constraints (`ResourceBookings.no_overlapping_drone_bookings`, `ResourceBookings.no_overlapping_user_bookings`) prevent overlapping bookings of the same drone or user.
- Soft delete (`IsDeleted`, `DeletedAt`) and audit columns are handled by `ApplicationDbContext`.
- Live drone telemetry is not stored: it goes from the UAV over MQTT to the frontend.
- All services share one PostgreSQL database; only OperationsService owns migrations.
