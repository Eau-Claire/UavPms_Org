# ERD v3 — Conceptual + Physical (full)

Sinh từ `ApplicationDbContextModelSnapshot.cs` (EF Core 9.0.16, OperationsService) —
tức là **schema đang sống**, không phải bản vẽ tay. Mọi service map cùng một PostgreSQL;
chỉ OperationsService sở hữu migration (`C-03`).

**44 bảng · 621 cột · 93 khoá ngoại.**
6 cột audit (`CreatedAt/CreatedBy/UpdatedAt/UpdatedBy/IsDeleted/DeletedAt`) gộp thành 1 dòng `audit_6cols` cho đỡ rối.

Các bảng **không** có trong sơ đồ vì đã DROP: `DroneHandovers` (`C-03`), `DroneTelemetry` (telemetry chi o RAM, `C-04`),
`InspectionProjectTowers`, `MissionSpans`, `AssetComponents`, `Substations`, `ManagementUnits`, `LineSegments`,
`EmergencyAlerts`, `AlertEscalations`, `InspectionSchedules`, `MaterialLogs`.

Không có bảng tiến độ theo từng cột: tiến độ tính theo nhiệm vụ, và không có nhiệm vụ bay bù.

## 1. Conceptual ERD

Mỗi sơ đồ đã render sẵn SVG trong `docs/diagrams/erd_v3/` để dán vào báo cáo.


Chỉ thực thể + quan hệ, không có cột. Chi tiết cột xem mục 2.

```mermaid
erDiagram
    %% ---- Identity, RBAC & Audit ----
    Users {
    }
    Roles {
    }
    UserRoles {
    }
    RefreshTokens {
    }
    TrustedDevices {
    }
    UserGeographicScopes {
    }
    AuditLogs {
    }
    %% ---- Assets & Grid ----
    Regions {
    }
    TransmissionLines {
    }
    Towers {
    }
    Spans {
    }
    %% ---- UAV Fleet ----
    UAVs {
    }
    DroneFlightControllers {
    }
    DroneTechnicalInspections {
    }
    DroneTechnicalMetrics {
    }
    %% ---- Projects & Pre-Mission ----
    InspectionProjects {
    }
    InspectionProjectLines {
    }
    PreMissionAssessments {
    }
    PreMissionAssessmentTowers {
    }
    PreMissionAssessmentPersonnel {
    }
    PreMissionAssessmentDrones {
    }
    %% ---- Missions ----
    Missions {
    }
    MissionAssignments {
    }
    MissionTargets {
    }
    MissionPriorityDefects {
    }
    MissionCheckIns {
    }
    MissionFlightLogs {
    }
    MissionCommunicationLogs {
    }
    ResourceBookings {
    }
    IncidentReports {
    }
    %% ---- AI Inspection & Review ----
    InspectionMedia {
    }
    AIAnalysisRuns {
    }
    DefectCategories {
    }
    DetectedAnomalies {
    }
    AnomalyMedia {
    }
    %% ---- Maintenance ----
    MaintenanceTickets {
    }
    MaintenanceTicketReworks {
    }
    MaintenanceProofs {
    }
    %% ---- Reports, Notify & System ----
    Reports {
    }
    ReportMissions {
    }
    Notifications {
    }
    SystemSettings {
    }
    OutboxMessages {
    }
    ProcessedInboxEvents {
    }

    InspectionMedia ||--|{ AIAnalysisRuns : "Media"
    Users ||--o{ AIAnalysisRuns : "Requester"
    UAVs ||--o{ AIAnalysisRuns : "Uav"
    DetectedAnomalies ||--|{ AnomalyMedia : "Anomaly"
    InspectionMedia ||--|{ AnomalyMedia : "Media"
    Users ||--o{ AuditLogs : "User"
    AIAnalysisRuns ||--o{ DetectedAnomalies : "AnalysisRun"
    Users ||--o{ DetectedAnomalies : "Analyst"
    DefectCategories ||--|{ DetectedAnomalies : "Category"
    InspectionMedia ||--o{ DetectedAnomalies : "Media"
    Users ||--o{ DetectedAnomalies : "ReportedBy"
    MaintenanceTickets ||--o{ DetectedAnomalies : "SourceTicket"
    Spans ||--o{ DetectedAnomalies : "Span"
    DetectedAnomalies ||--o{ DetectedAnomalies : "SupersededBy"
    Towers ||--o{ DetectedAnomalies : "Tower"
    AIAnalysisRuns ||--o{ DetectedAnomalies : "AnalysisRunId+MediaId"
    UAVs ||--|{ DroneFlightControllers : "Drone"
    UAVs ||--|{ DroneTechnicalInspections : "Drone"
    Users ||--o{ DroneTechnicalInspections : "Technician"
    DroneTechnicalInspections ||--|{ DroneTechnicalMetrics : "Inspection"
    Missions ||--|{ IncidentReports : "Mission"
    Users ||--|{ IncidentReports : "Reporter"
    Towers ||--o{ IncidentReports : "Tower"
    Missions ||--o{ InspectionMedia : "Mission"
    InspectionMedia ||--o{ InspectionMedia : "ParentMedia"
    Users ||--o{ InspectionMedia : "ReviewedBy"
    Towers ||--o{ InspectionMedia : "Tower"
    Users ||--o{ InspectionMedia : "Uploader"
    Users ||--o{ InspectionProjects : "ClosedBy"
    Users ||--|{ InspectionProjects : "Manager"
    Regions ||--|{ InspectionProjects : "Region"
    InspectionProjects ||--|{ InspectionProjectLines : "Project"
    TransmissionLines ||--|{ InspectionProjectLines : "TransmissionLine"
    MaintenanceTickets ||--|{ MaintenanceProofs : "Ticket"
    Users ||--|{ MaintenanceProofs : "Uploader"
    DetectedAnomalies ||--|{ MaintenanceTickets : "Anomaly"
    Users ||--|{ MaintenanceTickets : "Manager"
    Missions ||--o{ MaintenanceTickets : "Mission"
    InspectionProjects ||--o{ MaintenanceTickets : "Project"
    Users ||--o{ MaintenanceTickets : "Technician"
    Users ||--|{ MaintenanceTicketReworks : "RequestedBy"
    MaintenanceTickets ||--|{ MaintenanceTicketReworks : "Ticket"
    Users ||--|{ Missions : "Manager"
    PreMissionAssessments ||--o{ Missions : "PreMissionAssessment"
    InspectionProjects ||--o{ Missions : "Project"
    Regions ||--o{ Missions : "Region"
    UAVs ||--o{ Missions : "Uav"
    Users ||--|{ MissionAssignments : "AssignedBy"
    Missions ||--|{ MissionAssignments : "Mission"
    Users ||--|{ MissionAssignments : "User"
    Missions ||--|{ MissionCheckIns : "Mission"
    Users ||--|{ MissionCheckIns : "User"
    Missions ||--|{ MissionCommunicationLogs : "Mission"
    Users ||--o{ MissionCommunicationLogs : "Sender"
    Missions ||--|{ MissionFlightLogs : "Mission"
    DefectCategories ||--|{ MissionPriorityDefects : "Category"
    Missions ||--|{ MissionPriorityDefects : "Mission"
    Missions ||--|{ MissionTargets : "Mission"
    Towers ||--|{ MissionTargets : "Tower"
    Users ||--|{ Notifications : "User"
    Users ||--|{ PreMissionAssessments : "Manager"
    InspectionProjects ||--o{ PreMissionAssessments : "Project"
    Regions ||--|{ PreMissionAssessments : "Region"
    PreMissionAssessments ||--|{ PreMissionAssessmentDrones : "Assessment"
    UAVs ||--|{ PreMissionAssessmentDrones : "Drone"
    DroneTechnicalInspections ||--o{ PreMissionAssessmentDrones : "TechnicalInspection"
    PreMissionAssessments ||--|{ PreMissionAssessmentPersonnel : "Assessment"
    Users ||--|{ PreMissionAssessmentPersonnel : "User"
    PreMissionAssessments ||--|{ PreMissionAssessmentTowers : "Assessment"
    Towers ||--|{ PreMissionAssessmentTowers : "Tower"
    Users ||--|{ RefreshTokens : "User"
    Regions ||--o{ Regions : "Parent"
    Users ||--o{ Reports : "ApprovedBy"
    Users ||--o{ Reports : "CreatedByUser"
    Regions ||--o{ Reports : "Region"
    Missions ||--|{ ReportMissions : "Mission"
    Reports ||--|{ ReportMissions : "Report"
    UAVs ||--o{ ResourceBookings : "Drone"
    Missions ||--|{ ResourceBookings : "Mission"
    Users ||--o{ ResourceBookings : "User"
    Towers ||--|{ Spans : "FromTower"
    Towers ||--|{ Spans : "ToTower"
    TransmissionLines ||--|{ Spans : "TransmissionLine"
    Regions ||--|{ Towers : "Region"
    TransmissionLines ||--o{ Towers : "TransmissionLine"
    Regions ||--|{ TransmissionLines : "Region"
    Users ||--|{ TrustedDevices : "User"
    Regions ||--o{ UAVs : "AssignedRegion"
    DroneTechnicalInspections ||--o{ UAVs : "LastTechnicalInspection"
    Regions ||--|{ UserGeographicScopes : "Region"
    Users ||--|{ UserGeographicScopes : "User"
    Roles ||--|{ UserRoles : "Role"
    Users ||--|{ UserRoles : "User"
```

*Ảnh: [`docs/diagrams/erd_v3/00_conceptual.svg`](../diagrams/erd_v3/00_conceptual.svg) — nguồn `.mmd` cùng thư mục.*

## 2. Physical ERD theo nhóm

`PK` khoá chính · `FK` khoá ngoại (chú thích `-> Bảng` là bảng đích) · `UK` unique 1 cột · `null` = cho phép rỗng.
Quan hệ liên nhóm bị cắt khỏi sơ đồ nhóm, nên mục 3 liệt kê đầy đủ cả 93 khoá ngoại.

### 2.1 Identity, RBAC & Audit

```mermaid
erDiagram
    Users {
        uuid Id PK
        text Email UK
        text FullName
        bool IsEmailVerified
        text Phone UK
        varchar_20 Status
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    Roles {
        int Id PK
        text Description
        varchar_50 RoleName UK
    }
    UserRoles {
        uuid UserId PK "-> Users"
        int RoleId PK "-> Roles"
        timestamptz AssignedAt
    }
    RefreshTokens {
        uuid Id PK
        text DeviceInfo "null"
        timestamptz ExpiresAt
        timestamptz RevokedAt "null"
        varchar_128 TokenHash
        uuid UserId FK "-> Users"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    TrustedDevices {
        uuid Id PK
        varchar_128 DeviceTokenHash
        timestamptz ExpiresAt
        timestamptz LastUsedAt
        text UserAgent "null"
        uuid UserId FK "-> Users"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    UserGeographicScopes {
        uuid Id PK
        uuid RegionId FK "-> Regions"
        uuid UserId FK "-> Users"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    AuditLogs {
        uuid Id PK
        varchar_100 ActionType
        text IpAddress
        jsonb NewValues
        jsonb OldValues
        uuid RecordId
        varchar_100 TableName
        text UserAgent
        uuid UserId FK "null -> Users"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }

    Users ||--o{ AuditLogs : "User"
    Users ||--|{ RefreshTokens : "User"
    Users ||--|{ TrustedDevices : "User"
    Users ||--|{ UserGeographicScopes : "User"
    Roles ||--|{ UserRoles : "Role"
    Users ||--|{ UserRoles : "User"
```

*Ảnh: [`docs/diagrams/erd_v3/01_identity.svg`](../diagrams/erd_v3/01_identity.svg) — nguồn `.mmd` cùng thư mục.*

### 2.2 Assets & Grid

```mermaid
erDiagram
    Regions {
        uuid Id PK
        text Code UK
        varchar_500 Description "null"
        geometry_Geometry_4326 Geom
        bool IsActive
        varchar_150 Name
        uuid ParentId FK "null -> Regions"
        text Type
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    TransmissionLines {
        uuid Id PK
        varchar_500 Description "null"
        bool IsActive
        varchar_50 LineCode UK
        varchar_150 Name
        uuid RegionId FK "-> Regions"
        int VoltageKv
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    Towers {
        uuid Id PK
        varchar_500 Address "null"
        geometry Geom
        bool IsActive
        uuid RegionId FK "-> Regions"
        int SequenceOrder
        text TowerCode
        varchar_100 TowerType "null"
        uuid TransmissionLineId FK "null -> TransmissionLines"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    Spans {
        uuid Id PK
        uuid FromTowerId FK "-> Towers"
        geometry_LineString_4326 Geom
        bool IsActive
        double LengthMeters
        int SequenceOrder
        varchar_100 SpanCode
        uuid ToTowerId FK "-> Towers"
        uuid TransmissionLineId FK "-> TransmissionLines"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }

    Regions ||--o{ Regions : "Parent"
    Towers ||--|{ Spans : "FromTower"
    Towers ||--|{ Spans : "ToTower"
    TransmissionLines ||--|{ Spans : "TransmissionLine"
    Regions ||--|{ Towers : "Region"
    TransmissionLines ||--o{ Towers : "TransmissionLine"
    Regions ||--|{ TransmissionLines : "Region"
```

*Ảnh: [`docs/diagrams/erd_v3/02_assets_grid.svg`](../diagrams/erd_v3/02_assets_grid.svg) — nguồn `.mmd` cùng thư mục.*

### 2.3 UAV Fleet

```mermaid
erDiagram
    UAVs {
        uuid Id PK
        uuid AssignedRegionId FK "null -> Regions"
        double BatteryLevel "null"
        varchar_512 CameraPayloadInfo "null"
        varchar_100 Category
        geometry CurrentLocation
        double FlightEnduranceMinutes
        varchar_20 FlightStatus
        timestamptz LastMaintenanceAt "null"
        uuid LastTechnicalInspectionId FK "null -> DroneTechnicalInspections"
        timestamptz LastTelemetryAt "null"
        varchar_256 Model
        varchar_256 Name
        double OperationalRangeKm
        varchar_20 OperationalStatus
        varchar_256 SerialNumber
        varchar_20 TechnicalHealth
        text UavCode UK
        bigint Version
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    DroneFlightControllers {
        uuid Id PK
        varchar_100 BoardIdentifier "null"
        uuid DroneId FK "-> UAVs"
        varchar_100 FirmwareName "null"
        varchar_100 FirmwareVersion "null"
        varchar_128 FlightControllerUid UK
        timestamptz LastSeenAt "null"
        timestamptz PairedAt
        timestamptz UnpairedAt "null"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    DroneTechnicalInspections {
        uuid Id PK
        timestamptz CompletedAt "null"
        uuid DroneId FK "-> UAVs"
        varchar_20 Health
        text Notes "null"
        varchar_50 PolicyVersion "null"
        jsonb RawSnapshot
        varchar_20 SourceType
        text SourceVersion
        timestamptz StartedAt
        varchar_20 Status
        uuid TechnicianId FK "null -> Users"
        timestamptz ValidUntil "null"
        bigint Version
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    DroneTechnicalMetrics {
        uuid Id PK
        bool BoolValue "null"
        uuid InspectionId FK "-> DroneTechnicalInspections"
        bool IsRequired
        jsonb Metadata "null"
        varchar_100 MetricCode
        numeric NumericValue "null"
        bool Passed
        varchar_20 Severity
        varchar_100 Subsystem
        text Unit "null"
        text ValueText "null"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }

    UAVs ||--|{ DroneFlightControllers : "Drone"
    UAVs ||--|{ DroneTechnicalInspections : "Drone"
    DroneTechnicalInspections ||--|{ DroneTechnicalMetrics : "Inspection"
    DroneTechnicalInspections ||--o{ UAVs : "LastTechnicalInspection"
```

*Ảnh: [`docs/diagrams/erd_v3/03_uav_fleet.svg`](../diagrams/erd_v3/03_uav_fleet.svg) — nguồn `.mmd` cùng thư mục.*

### 2.4 Projects & Pre-Mission

```mermaid
erDiagram
    InspectionProjects {
        uuid Id PK
        timestamptz ClosedAt "null"
        uuid ClosedById FK "null -> Users"
        text Description "null"
        varchar_500 EarlyCloseReason "null"
        timestamptz EndDate
        uuid ManagerId FK "-> Users"
        varchar_200 Name
        varchar_50 ProjectCode UK
        uuid RegionId FK "-> Regions"
        timestamptz StartDate
        varchar_24 Status
        bigint Version
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    InspectionProjectLines {
        uuid ProjectId PK "-> InspectionProjects"
        uuid TransmissionLineId PK "-> TransmissionLines"
    }
    PreMissionAssessments {
        uuid Id PK
        varchar_50 EvaluationPolicyVersion "null"
        jsonb Findings
        text IdempotencyKey UK "null"
        uuid ManagerId FK "-> Users"
        varchar_20 OverallTechnicalHealth
        timestamptz PlannedEnd
        timestamptz PlannedStart
        uuid ProjectId FK "null -> InspectionProjects"
        geometry_Geometry_4326 ProposedBoundary
        uuid RegionId FK "-> Regions"
        varchar_20 SiteFeasibilityStatus
        varchar_20 Status
        timestamptz ValidUntil "null"
        bigint Version
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    PreMissionAssessmentTowers {
        uuid Id PK
        uuid AssessmentId FK "-> PreMissionAssessments"
        int Sequence
        uuid TowerId FK "-> Towers"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    PreMissionAssessmentPersonnel {
        uuid Id PK
        uuid AssessmentId FK "-> PreMissionAssessments"
        varchar_20 AvailabilityStatus
        varchar_20 EligibilityStatus
        jsonb Findings
        varchar_50 ReasonCode "null"
        timestamptz SnapshotAt
        uuid UserId FK "-> Users"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    PreMissionAssessmentDrones {
        uuid Id PK
        uuid AssessmentId FK "-> PreMissionAssessments"
        double CoverageDistanceKm
        uuid DroneId FK "-> UAVs"
        int EstimatedFlightsNeeded
        varchar_20 OperationalAvailabilityStatus
        varchar_50 ReasonCode "null"
        timestamptz SnapshotAt
        varchar_20 Suitability
        text SuitabilityReason "null"
        varchar_20 TechnicalEligibilityStatus
        varchar_20 TechnicalHealth
        uuid TechnicalInspectionId FK "null -> DroneTechnicalInspections"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }

    InspectionProjects ||--|{ InspectionProjectLines : "Project"
    InspectionProjects ||--o{ PreMissionAssessments : "Project"
    PreMissionAssessments ||--|{ PreMissionAssessmentDrones : "Assessment"
    PreMissionAssessments ||--|{ PreMissionAssessmentPersonnel : "Assessment"
    PreMissionAssessments ||--|{ PreMissionAssessmentTowers : "Assessment"
```

*Ảnh: [`docs/diagrams/erd_v3/04_projects_premission.svg`](../diagrams/erd_v3/04_projects_premission.svg) — nguồn `.mmd` cùng thư mục.*

### 2.5 Missions

```mermaid
erDiagram
    Missions {
        uuid Id PK
        timestamptz AcceptedAt "null"
        geometry_Geometry_4326 Boundary
        timestamptz CheckInOverdueNotifiedAt "null"
        timestamptz ConfirmationDeadline "null"
        text Description
        timestamptz EndedAt "null"
        text IdempotencyKey UK "null"
        bool IsImmediate
        uuid ManagerId FK "-> Users"
        text ManagerInstructions "null"
        varchar_50 MissionCode UK
        varchar_20 MissionType
        varchar_30 Objective
        timestamptz OverdueNotifiedAt "null"
        timestamptz PlannedEnd "null"
        timestamptz PlannedStart "null"
        text PostponeReason "null"
        timestamptz PostponedAt "null"
        uuid PreMissionAssessmentId FK "null -> PreMissionAssessments"
        int Priority
        uuid ProjectId FK "null -> InspectionProjects"
        uuid RegionId FK "null -> Regions"
        timestamptz StartedAt "null"
        varchar_30 Status
        varchar_256 Title
        text TriggerReason "null"
        uuid UavId FK "null -> UAVs"
        bigint Version
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    MissionAssignments {
        uuid Id PK
        timestamptz AssignedAt
        uuid AssignedById FK "-> Users"
        varchar_100 AssignmentRole
        timestamptz EndedAt "null"
        bool IsRequired
        uuid MissionId FK "-> Missions"
        timestamptz RespondedAt "null"
        text ResponseReason "null"
        varchar_20 ResponseStatus
        varchar_20 Status
        uuid UserId FK "-> Users"
        bigint Version
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    MissionTargets {
        uuid Id PK
        uuid MissionId FK "-> Missions"
        int Sequence
        uuid TowerId FK "-> Towers"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    MissionPriorityDefects {
        uuid MissionId PK "-> Missions"
        int CategoryId PK "-> DefectCategories"
    }
    MissionCheckIns {
        uuid Id PK
        geometry CheckInLocation
        timestamptz CheckedInAt
        uuid MissionId FK "-> Missions"
        varchar_20 Status
        uuid UserId FK "-> Users"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    MissionFlightLogs {
        uuid Id PK
        varchar_20 ConnectionStatus
        int FlightDurationSeconds
        jsonb GpsTrack
        double MaxAltitudeM
        double MinBatteryRecorded
        uuid MissionId FK "-> Missions"
        timestamptz RecordedAt
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    MissionCommunicationLogs {
        uuid Id PK
        text Content
        uuid MissionId FK "-> Missions"
        uuid SenderId FK "null -> Users"
        varchar_50 Type
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    ResourceBookings {
        uuid Id PK
        uuid DroneId FK "null -> UAVs"
        timestamptz EndAt
        uuid MissionId FK "-> Missions"
        timestamptz StartAt
        varchar_20 Status
        uuid UserId FK "null -> Users"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    IncidentReports {
        uuid Id PK
        text Description
        text IncidentType
        uuid MissionId FK "-> Missions"
        timestamptz ReportedAt
        uuid ReportedBy FK "-> Users"
        text Severity
        varchar_20 Status
        uuid TowerId FK "null -> Towers"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }

    Missions ||--|{ IncidentReports : "Mission"
    Missions ||--|{ MissionAssignments : "Mission"
    Missions ||--|{ MissionCheckIns : "Mission"
    Missions ||--|{ MissionCommunicationLogs : "Mission"
    Missions ||--|{ MissionFlightLogs : "Mission"
    Missions ||--|{ MissionPriorityDefects : "Mission"
    Missions ||--|{ MissionTargets : "Mission"
    Missions ||--|{ ResourceBookings : "Mission"
```

*Ảnh: [`docs/diagrams/erd_v3/05_missions.svg`](../diagrams/erd_v3/05_missions.svg) — nguồn `.mmd` cùng thư mục.*

### 2.6 AI Inspection & Review

```mermaid
erDiagram
    InspectionMedia {
        uuid Id PK
        varchar_20 AiProcessingStatus
        geometry CaptureLocation
        timestamptz CapturedAt
        varchar_64 Checksum "null"
        double DurationSeconds "null"
        bigint FileSizeBytes "null"
        varchar_2048 FileUrl
        double Fps "null"
        jsonb GpsTrackJson "null"
        int HeightPx "null"
        varchar_10 MediaType
        uuid MissionId FK "null -> Missions"
        uuid ParentMediaId FK "null -> InspectionMedia"
        varchar_20 ReviewStatus
        timestamptz ReviewedAt "null"
        uuid ReviewedById FK "null -> Users"
        varchar_20 Source
        double TimestampSeconds "null"
        uuid TowerId FK "null -> Towers"
        uuid UploadedBy FK "null -> Users"
        varchar_20 ValidationStatus
        int WidthPx "null"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    AIAnalysisRuns {
        uuid Id PK
        varchar_40 AnalysisType
        uuid BatchId "null"
        timestamptz CompletedAt "null"
        text ErrorMessage "null"
        varchar_10 ExecutionLocation
        uuid MediaId FK "-> InspectionMedia"
        varchar_100 ModelName
        varchar_50 ModelVersion "null"
        uuid RequestedBy FK "null -> Users"
        uuid SourceEventId UK "null"
        timestamptz StartedAt "null"
        varchar_20 Status
        uuid UavId FK "null -> UAVs"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    DefectCategories {
        int Id PK
        text CategoryCode UK
        text CategoryName
        text Description
        bool IsEmergencyClass
        double SeverityWeight
    }
    DetectedAnomalies {
        uuid Id PK
        varchar_128 AiDetectionId "null"
        uuid AnalysisRunId FK "null -> AIAnalysisRuns"
        jsonb AnalystFeedback "null"
        uuid AnalystId FK "null -> Users"
        text AnalystNotes
        jsonb BoundingBox
        int CategoryId FK "-> DefectCategories"
        double ConfidenceScore
        varchar_2048 CropUrl "null"
        varchar_500 Description "null"
        timestamptz EmergencyReviewNotifiedAt "null"
        int FrameIndex "null"
        double FrameTimeSeconds "null"
        varchar_2048 ImageUrl "null"
        geometry_Point_4326 Location
        uuid MediaId FK "null -> AIAnalysisRuns/InspectionMedia"
        uuid ReportedById FK "null -> Users"
        varchar_20 Severity "null"
        uuid SourceTicketId FK "null -> MaintenanceTickets"
        uuid SpanId FK "null -> Spans"
        uuid SupersededById FK "null -> DetectedAnomalies"
        varchar_16 TargetAssetType "null"
        uuid TowerId FK "null -> Towers"
        timestamptz ValidatedAt "null"
        varchar_20 ValidationStatus
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    AnomalyMedia {
        uuid Id PK
        uuid AnomalyId FK "-> DetectedAnomalies"
        int DisplayOrder
        uuid MediaId FK "-> InspectionMedia"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }

    InspectionMedia ||--|{ AIAnalysisRuns : "Media"
    DetectedAnomalies ||--|{ AnomalyMedia : "Anomaly"
    InspectionMedia ||--|{ AnomalyMedia : "Media"
    AIAnalysisRuns ||--o{ DetectedAnomalies : "AnalysisRun"
    DefectCategories ||--|{ DetectedAnomalies : "Category"
    InspectionMedia ||--o{ DetectedAnomalies : "Media"
    DetectedAnomalies ||--o{ DetectedAnomalies : "SupersededBy"
    AIAnalysisRuns ||--o{ DetectedAnomalies : "AnalysisRunId+MediaId"
    InspectionMedia ||--o{ InspectionMedia : "ParentMedia"
```

*Ảnh: [`docs/diagrams/erd_v3/06_ai_inspection.svg`](../diagrams/erd_v3/06_ai_inspection.svg) — nguồn `.mmd` cùng thư mục.*

### 2.7 Maintenance

```mermaid
erDiagram
    MaintenanceTickets {
        uuid Id PK
        timestamptz ActualCompletedAt "null"
        uuid AnomalyId FK "-> DetectedAnomalies"
        timestamptz AssignedAt "null"
        text CorrectiveAction "null"
        text Description
        timestamptz DueDate "null"
        timestamptz DueReminderNotifiedAt "null"
        varchar_20 ExecutionMethod "null"
        uuid ManagerId FK "-> Users"
        uuid MissionId FK "null -> Missions"
        timestamptz OverdueNotifiedAt "null"
        varchar_20 Priority
        uuid ProjectId FK "null -> InspectionProjects"
        timestamptz ResolvedAt "null"
        text RootCause "null"
        timestamptz StartedAt "null"
        varchar_30 Status
        uuid TechnicianId FK "null -> Users"
        varchar_50 TicketCode UK
        text VerificationNotes "null"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    MaintenanceTicketReworks {
        uuid Id PK
        text Reason
        timestamptz RequestedAt
        uuid RequestedById FK "-> Users"
        timestamptz ResubmittedAt "null"
        int ReworkNumber
        uuid TicketId FK "-> MaintenanceTickets"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    MaintenanceProofs {
        uuid Id PK
        varchar_2048 FileUrl
        varchar_30 ProofType
        text TechnicianNotes
        uuid TicketId FK "-> MaintenanceTickets"
        timestamptz UploadedAt
        uuid UploadedBy FK "-> Users"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }

    MaintenanceTickets ||--|{ MaintenanceProofs : "Ticket"
    MaintenanceTickets ||--|{ MaintenanceTicketReworks : "Ticket"
```

*Ảnh: [`docs/diagrams/erd_v3/07_maintenance.svg`](../diagrams/erd_v3/07_maintenance.svg) — nguồn `.mmd` cùng thư mục.*

### 2.8 Reports, Notify & System

```mermaid
erDiagram
    Reports {
        uuid Id PK
        timestamptz ApprovedAt "null"
        uuid ApprovedById FK "null -> Users"
        varchar_50 Code UK
        timestamptz DateFrom "null"
        timestamptz DateTo "null"
        text Description "null"
        bytea PdfBytes
        uuid RegionId FK "null -> Regions"
        text RejectionReason "null"
        jsonb Snapshot "null"
        uuid SourceId "null"
        varchar_50 Status
        varchar_255 Title
        varchar_50 Type
        int Version "null"
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    ReportMissions {
        uuid ReportId PK "-> Reports"
        uuid MissionId PK "-> Missions"
        timestamptz AddedAt
    }
    Notifications {
        uuid Id PK
        text Body
        timestamptz PushedAt "null"
        timestamptz ReadAt "null"
        uuid ReferenceId "null"
        varchar_50 ReferenceType
        timestamptz SentAt
        text Title
        varchar_50 Type
        uuid UserId FK "-> Users"
    }
    SystemSettings {
        uuid Id PK
        varchar_50 Category "null"
        varchar_20 DataType "null"
        varchar_500 Description "null"
        varchar_100 Key UK
        varchar_2000 Value
        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"
    }
    OutboxMessages {
        uuid Id PK
        int Attempts
        timestamptz DeadLetteredAt "null"
        text LastError "null"
        varchar_256 MessageType
        timestamptz NextAttemptAt "null"
        timestamptz OccurredAt
        jsonb Payload
        timestamptz PublishedAt "null"
    }
    ProcessedInboxEvents {
        uuid EventId PK
        varchar_120 ConsumerName PK "null"
        timestamptz ProcessedAt
    }

    Reports ||--|{ ReportMissions : "Report"
```

*Ảnh: [`docs/diagrams/erd_v3/08_reports_system.svg`](../diagrams/erd_v3/08_reports_system.svg) — nguồn `.mmd` cùng thư mục.*

## 3. Toàn bộ khoá ngoại

| Bảng con | Cột FK | Bảng cha | Null | OnDelete | Phạm vi |
| :-- | :-- | :-- | :-- | :-- | :-- |
| `AIAnalysisRuns` | `MediaId` | `InspectionMedia` | NOT NULL | Restrict | trong nhóm |
| `AIAnalysisRuns` | `RequestedBy` | `Users` | NULL | Restrict | liên nhóm |
| `AIAnalysisRuns` | `UavId` | `UAVs` | NULL | SetNull | liên nhóm |
| `AnomalyMedia` | `AnomalyId` | `DetectedAnomalies` | NOT NULL | Cascade | trong nhóm |
| `AnomalyMedia` | `MediaId` | `InspectionMedia` | NOT NULL | Cascade | trong nhóm |
| `AuditLogs` | `UserId` | `Users` | NULL | Restrict | trong nhóm |
| `DetectedAnomalies` | `AnalysisRunId` | `AIAnalysisRuns` | NULL | Restrict | trong nhóm |
| `DetectedAnomalies` | `AnalysisRunId+MediaId` | `AIAnalysisRuns` | NULL | NoAction | trong nhóm |
| `DetectedAnomalies` | `AnalystId` | `Users` | NULL | Restrict | liên nhóm |
| `DetectedAnomalies` | `CategoryId` | `DefectCategories` | NOT NULL | Restrict | trong nhóm |
| `DetectedAnomalies` | `MediaId` | `InspectionMedia` | NULL | Cascade | trong nhóm |
| `DetectedAnomalies` | `ReportedById` | `Users` | NULL | Restrict | liên nhóm |
| `DetectedAnomalies` | `SourceTicketId` | `MaintenanceTickets` | NULL | Restrict | liên nhóm |
| `DetectedAnomalies` | `SpanId` | `Spans` | NULL | Restrict | liên nhóm |
| `DetectedAnomalies` | `SupersededById` | `DetectedAnomalies` | NULL | SetNull | trong nhóm |
| `DetectedAnomalies` | `TowerId` | `Towers` | NULL | Restrict | liên nhóm |
| `DroneFlightControllers` | `DroneId` | `UAVs` | NOT NULL | Cascade | trong nhóm |
| `DroneTechnicalInspections` | `DroneId` | `UAVs` | NOT NULL | Cascade | trong nhóm |
| `DroneTechnicalInspections` | `TechnicianId` | `Users` | NULL | Restrict | liên nhóm |
| `DroneTechnicalMetrics` | `InspectionId` | `DroneTechnicalInspections` | NOT NULL | Cascade | trong nhóm |
| `IncidentReports` | `MissionId` | `Missions` | NOT NULL | Restrict | trong nhóm |
| `IncidentReports` | `ReportedBy` | `Users` | NOT NULL | Restrict | liên nhóm |
| `IncidentReports` | `TowerId` | `Towers` | NULL | SetNull | liên nhóm |
| `InspectionMedia` | `MissionId` | `Missions` | NULL | Restrict | liên nhóm |
| `InspectionMedia` | `ParentMediaId` | `InspectionMedia` | NULL | Restrict | trong nhóm |
| `InspectionMedia` | `ReviewedById` | `Users` | NULL | Restrict | liên nhóm |
| `InspectionMedia` | `TowerId` | `Towers` | NULL | SetNull | liên nhóm |
| `InspectionMedia` | `UploadedBy` | `Users` | NULL | Restrict | liên nhóm |
| `InspectionProjectLines` | `ProjectId` | `InspectionProjects` | NOT NULL | Cascade | trong nhóm |
| `InspectionProjectLines` | `TransmissionLineId` | `TransmissionLines` | NOT NULL | Restrict | liên nhóm |
| `InspectionProjects` | `ClosedById` | `Users` | NULL | Restrict | liên nhóm |
| `InspectionProjects` | `ManagerId` | `Users` | NOT NULL | Restrict | liên nhóm |
| `InspectionProjects` | `RegionId` | `Regions` | NOT NULL | Restrict | liên nhóm |
| `MaintenanceProofs` | `TicketId` | `MaintenanceTickets` | NOT NULL | Cascade | trong nhóm |
| `MaintenanceProofs` | `UploadedBy` | `Users` | NOT NULL | Restrict | liên nhóm |
| `MaintenanceTicketReworks` | `RequestedById` | `Users` | NOT NULL | Restrict | liên nhóm |
| `MaintenanceTicketReworks` | `TicketId` | `MaintenanceTickets` | NOT NULL | Cascade | trong nhóm |
| `MaintenanceTickets` | `AnomalyId` | `DetectedAnomalies` | NOT NULL | Restrict | liên nhóm |
| `MaintenanceTickets` | `ManagerId` | `Users` | NOT NULL | Restrict | liên nhóm |
| `MaintenanceTickets` | `MissionId` | `Missions` | NULL | Restrict | liên nhóm |
| `MaintenanceTickets` | `ProjectId` | `InspectionProjects` | NULL | Restrict | liên nhóm |
| `MaintenanceTickets` | `TechnicianId` | `Users` | NULL | Restrict | liên nhóm |
| `MissionAssignments` | `AssignedById` | `Users` | NOT NULL | Restrict | liên nhóm |
| `MissionAssignments` | `MissionId` | `Missions` | NOT NULL | Cascade | trong nhóm |
| `MissionAssignments` | `UserId` | `Users` | NOT NULL | Restrict | liên nhóm |
| `MissionCheckIns` | `MissionId` | `Missions` | NOT NULL | Cascade | trong nhóm |
| `MissionCheckIns` | `UserId` | `Users` | NOT NULL | Restrict | liên nhóm |
| `MissionCommunicationLogs` | `MissionId` | `Missions` | NOT NULL | Cascade | trong nhóm |
| `MissionCommunicationLogs` | `SenderId` | `Users` | NULL | Restrict | liên nhóm |
| `MissionFlightLogs` | `MissionId` | `Missions` | NOT NULL | Cascade | trong nhóm |
| `MissionPriorityDefects` | `CategoryId` | `DefectCategories` | NOT NULL | Cascade | liên nhóm |
| `MissionPriorityDefects` | `MissionId` | `Missions` | NOT NULL | Cascade | trong nhóm |
| `MissionTargets` | `MissionId` | `Missions` | NOT NULL | Cascade | trong nhóm |
| `MissionTargets` | `TowerId` | `Towers` | NOT NULL | Restrict | liên nhóm |
| `Missions` | `ManagerId` | `Users` | NOT NULL | Restrict | liên nhóm |
| `Missions` | `ProjectId` | `InspectionProjects` | NULL | Restrict | liên nhóm |
| `Missions` | `RegionId` | `Regions` | NULL | Restrict | liên nhóm |
| `Missions` | `UavId` | `UAVs` | NULL | Restrict | liên nhóm |
| `Missions` | `UavPms.OperationsService.Domain.Entities.Mission+PreMissionAssessmentId` | `PreMissionAssessments` | NULL | Restrict | liên nhóm |
| `Notifications` | `UserId` | `Users` | NOT NULL | Cascade | liên nhóm |
| `PreMissionAssessmentDrones` | `AssessmentId` | `PreMissionAssessments` | NOT NULL | Cascade | trong nhóm |
| `PreMissionAssessmentDrones` | `DroneId` | `UAVs` | NOT NULL | Restrict | liên nhóm |
| `PreMissionAssessmentDrones` | `TechnicalInspectionId` | `DroneTechnicalInspections` | NULL | Restrict | liên nhóm |
| `PreMissionAssessmentPersonnel` | `AssessmentId` | `PreMissionAssessments` | NOT NULL | Cascade | trong nhóm |
| `PreMissionAssessmentPersonnel` | `UserId` | `Users` | NOT NULL | Restrict | liên nhóm |
| `PreMissionAssessmentTowers` | `AssessmentId` | `PreMissionAssessments` | NOT NULL | Cascade | trong nhóm |
| `PreMissionAssessmentTowers` | `TowerId` | `Towers` | NOT NULL | Restrict | liên nhóm |
| `PreMissionAssessments` | `ManagerId` | `Users` | NOT NULL | Restrict | liên nhóm |
| `PreMissionAssessments` | `ProjectId` | `InspectionProjects` | NULL | Restrict | trong nhóm |
| `PreMissionAssessments` | `RegionId` | `Regions` | NOT NULL | Restrict | liên nhóm |
| `RefreshTokens` | `UserId` | `Users` | NOT NULL | Cascade | trong nhóm |
| `Regions` | `ParentId` | `Regions` | NULL | Restrict | trong nhóm |
| `ReportMissions` | `MissionId` | `Missions` | NOT NULL | Restrict | liên nhóm |
| `ReportMissions` | `ReportId` | `Reports` | NOT NULL | Cascade | trong nhóm |
| `Reports` | `ApprovedById` | `Users` | NULL | Restrict | liên nhóm |
| `Reports` | `CreatedBy` | `Users` | NULL | Restrict | liên nhóm |
| `Reports` | `RegionId` | `Regions` | NULL | SetNull | liên nhóm |
| `ResourceBookings` | `DroneId` | `UAVs` | NULL | Restrict | liên nhóm |
| `ResourceBookings` | `MissionId` | `Missions` | NOT NULL | Cascade | trong nhóm |
| `ResourceBookings` | `UserId` | `Users` | NULL | Restrict | liên nhóm |
| `Spans` | `FromTowerId` | `Towers` | NOT NULL | Restrict | trong nhóm |
| `Spans` | `ToTowerId` | `Towers` | NOT NULL | Restrict | trong nhóm |
| `Spans` | `TransmissionLineId` | `TransmissionLines` | NOT NULL | Restrict | trong nhóm |
| `Towers` | `RegionId` | `Regions` | NOT NULL | Restrict | trong nhóm |
| `Towers` | `TransmissionLineId` | `TransmissionLines` | NULL | Restrict | trong nhóm |
| `TransmissionLines` | `RegionId` | `Regions` | NOT NULL | Restrict | trong nhóm |
| `TrustedDevices` | `UserId` | `Users` | NOT NULL | Cascade | trong nhóm |
| `UAVs` | `AssignedRegionId` | `Regions` | NULL | SetNull | liên nhóm |
| `UAVs` | `LastTechnicalInspectionId` | `DroneTechnicalInspections` | NULL | SetNull | trong nhóm |
| `UserGeographicScopes` | `RegionId` | `Regions` | NOT NULL | Cascade | liên nhóm |
| `UserGeographicScopes` | `UserId` | `Users` | NOT NULL | Cascade | trong nhóm |
| `UserRoles` | `RoleId` | `Roles` | NOT NULL | Cascade | trong nhóm |
| `UserRoles` | `UserId` | `Users` | NOT NULL | Cascade | trong nhóm |
