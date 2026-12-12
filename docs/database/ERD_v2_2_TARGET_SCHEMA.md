# ERD v2.2 – Target physical schema (code contract)

Source design: `docs/diagrams/ERD_Full_v2.mmd`.
Migration: `Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/*_AlignSchemaWithErdV2_2.cs`.

Every service (Operations, AIInspection, Notification, Identity) maps the **same shared PostgreSQL database**.
Only OperationsService owns migrations. The other services must map tables/columns exactly as below
(they may map a subset of columns, never a column that does not exist).

Physical names are PascalCase (EF default). "Audit" = `CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, DeletedAt`.

## Dropped tables

`AssetComponents` (entity `Asset`), `AssetHealthHistories`, `TowerConditionHistories`, `LineSegments`,
`MissionTargetLines`, `TransmissionLines`, `Substations`, `ManagementUnits`.
`PreMissionAssessmentAssets` is replaced by `PreMissionAssessmentTowers`.
`AIAnalysisRequests` is renamed to `AIAnalysisRuns`.

## Changed tables

| Table | Change |
| :-- | :-- |
| `Users` | unchanged (`PasswordHash` only mapped by IdentityService). Unique `IX_Users_Email (Email)` and `IX_Users_Phone (Phone) WHERE Phone <> ''` (migration `AddUsersEmailPhoneUniqueIndexes`, run `scripts/db/cleanup_duplicate_users.sql` first) |
| `UserGeographicScopes` | Drop `SubstationId`, `TransmissionLineId`, `ManagementUnitId`. `RegionId` is **NOT NULL**, FK → `Regions`. Unique `(UserId, RegionId)` where `NOT IsDeleted` |
| `Regions` | Rename `RegionName` → `Name`. **V3 (`BE-REQ-208`)**: Add `IsActive bool NOT NULL DEFAULT true` (`AddRegionIsActive`). **V3 (`BE-REQ-209`)**: Add `Description varchar(500) NULL` (`AddRegionDescription`) |
| `TransmissionLines` (V3 `BE-REQ-201`) | Khôi phục bảng tuyến 110kV: `Id, RegionId (NOT NULL FK Regions RESTRICT), LineCode varchar(50), Name varchar(150), VoltageKv int DEFAULT 110 (CHECK = 110), Description varchar(500), IsActive bool DEFAULT true` + audit. Partial unique `UX_TransmissionLines_LineCode (LineCode) WHERE NOT IsDeleted`. **V3 (`BE-REQ-226`)**: unique `UX_TransmissionLines_Id_RegionId (Id, RegionId)` làm đích FK tổ hợp từ `InspectionProjects` |
| `Towers` | Drop `LineAssetId`, `LineCode`, `Voltage`, `RiskLevel`, `ActiveDefectsCount`, `LastInspectedAt`. `RegionId` **NOT NULL**. **V3 (`BE-REQ-201`)**: Rename `PoleType` → `TowerType` (`varchar(100) NULL`); thêm `TransmissionLineId uuid NULL` (`Q1=C`, FK `TransmissionLines` RESTRICT), `SequenceOrder int DEFAULT 1`, `IsActive bool DEFAULT true`; thay unique toàn cục `IX_Towers_TowerCode` bằng partial unique `UX_Towers_TransmissionLineId_TowerCode (TransmissionLineId, TowerCode) WHERE TransmissionLineId IS NOT NULL AND NOT IsDeleted` |
| `Spans` (V3 `BE-REQ-201`) | Bảng khoảng cột 110kV: `Id, TransmissionLineId (FK RESTRICT), FromTowerId (FK RESTRICT), ToTowerId (FK RESTRICT), SpanCode varchar(100), SequenceOrder int, Geom geometry(LineString,4326), LengthMeters double precision, IsActive bool DEFAULT true` + audit. Partial unique `UX_Spans_ActivePair (TransmissionLineId, FromTowerId, ToTowerId) WHERE IsActive AND NOT IsDeleted`, GIST `IX_Spans_Geom`, CHECK `FromTowerId <> ToTowerId` & `LengthMeters >= 0` |
| `UAVs` | Rename `Status` → `FlightStatus` (string enum `DroneStatus`). Drop `AssignedRegionName`, `TechnicalHealthUpdatedAt`. FK `AssignedRegionId` → `Regions`, FK `LastTechnicalInspectionId` → `DroneTechnicalInspections` |
| `DroneFlightControllers` | Drop `IsActive` (active = `UnpairedAt IS NULL`) |
| `DroneTechnicalInspections` | Rename `TechnicianUserId` → `TechnicianId` |
| `DroneTechnicalMetrics` | Drop `Critical` (use `Severity = 'Critical'`) |
| `InspectionSchedules` | Drop `CreatedByUserId` (use audit `CreatedBy`). CHECK `CK_InspectionSchedules_RecurrenceRule` (non-blank RRULE) |
| `InspectionProjects` (V3 `BE-REQ-202`) | Tầng Dự án kiểm tra (1 Region): `Id, ProjectCode varchar(50), Name varchar(200), Description text, RegionId (FK Regions RESTRICT), ManagerId (FK Users RESTRICT), Status varchar(30) ('Draft'/'Active'/'Completed'/'Cancelled'), StartDate timestamptz, EndDate timestamptz, EarlyCloseReason varchar(500) NULL, ClosedAt timestamptz NULL, ClosedById (FK Users RESTRICT) NULL, Version uint` + audit. Partial unique `UX_InspectionProjects_ProjectCode (ProjectCode) WHERE NOT IsDeleted`. **V3 (`BE-REQ-226`)**: Add `TransmissionLineId uuid NULL` (FK `TransmissionLines` RESTRICT + FK tổ hợp `FK_InspectionProjects_TransmissionLines_LineRegion (TransmissionLineId, RegionId) → TransmissionLines(Id, RegionId)`); bắt buộc qua API, null chỉ cho dự án cũ nhiều tuyến. Phạm vi dự án = cột đang hoạt động của tuyến (đọc động) |
| `PreMissionAssessments` | Drop `ConsumedByMissionId` (use `Missions.PreMissionAssessmentId`). **V3 (`BE-REQ-202`)**: Add `ProjectId uuid NULL` (`Q2=A`, FK `InspectionProjects` RESTRICT; nullable cho dữ liệu legacy, bắt buộc qua API V3) |
| `PreMissionAssessmentTowers` (new) | `Id, AssessmentId, TowerId, Sequence` + audit. Unique `(AssessmentId, TowerId)` |
| `PreMissionAssessmentPersonnel` / `PreMissionAssessmentDrones` | Drop `IsEligible` |
| `Missions` | Drop `InspectorId`, `ScheduledStartAt`, `EmergencyReason`, `PriorityDefectsJson`, `IsOverdueNotified`. Add `OverdueNotifiedAt timestamptz NULL`. **V3 (`BE-REQ-202`)**: Add `ProjectId uuid NULL` (`Q2=A`, FK `InspectionProjects` RESTRICT, kế thừa từ MF01) |
| `MissionPriorityDefects` (new) | PK `(MissionId, CategoryId)`, no audit columns |
| `MissionTargets` | `AssetId` → `TowerId` (FK `Towers`). Unique `(MissionId, TowerId)`. Chỉ còn `MissionId, TowerId, Sequence` + audit: `InspectionStatus`, `Notes` drop ở `LegacyCleanup` (`BE-REQ-228`, không kiểm tra từng cột) |
| `MissionAssignments` | Rename `AssignedByUserId` → `AssignedById` (FK `Users`) |
| `MissionCommunicationLogs` | Drop `SenderName`, `SenderRole` (derive from `SenderId → Users`; `SenderId IS NULL` = system) |
| `IncidentReports` | Drop `AssetId`, `FileUrl`. Keep `TowerId` (nullable) |
| `InspectionMedia` | Drop `AssetId`, `AiSource`. Keep `TowerId` (nullable). Add `Checksum varchar(64)` (unique when not null), `FileSizeBytes bigint`, `WidthPx int`, `HeightPx int`, `DurationSeconds double`, `Fps double`. **V3 (`BE-REQ-203`)**: `MissionId` nullable (`uuid NULL`); thêm `Source varchar(30)` (`UavFlight`\|`FieldReport`\|`ManualFrame`, CHECK `CK_InspectionMedia_Source`). **V3 (`BE-REQ-205`)**: tách `AiProcessingStatus varchar(20) NOT NULL DEFAULT 'Queued'` (`Queued`\|`Processing`\|`Completed`\|`Failed`\|`Skipped`, CHECK `CK_InspectionMedia_AiProcessingStatus`), `ReviewStatus varchar(20) NOT NULL DEFAULT 'Pending'` (`Pending`\|`Clean`\|`HasAnomalies`, CHECK `CK_InspectionMedia_ReviewStatus`), `ParentMediaId uuid NULL` (self-FK `InspectionMedia` RESTRICT), `TimestampSeconds double precision NULL` (CHECK `>= 0`), `ReviewedById uuid NULL` (FK `Users` RESTRICT), `ReviewedAt timestamptz NULL`; giữ `ValidationStatus` legacy đồng bộ qua 1 hàm |
| `AIAnalysisRuns` (was `AIAnalysisRequests`) | Columns: `Id, MediaId (NOT NULL), ExecutionLocation ('Edge'/'Cloud'), UavId (NULL, FK UAVs), RequestedBy (NULL, FK Users; was UploadedBy), AnalysisType (string), ModelName, ModelVersion, Status (string: Pending/Processing/Completed/Failed), SourceEventId (unique), BatchId, ErrorMessage (was Notes), StartedAt, CompletedAt` + audit. Dropped: `FileUrl, MediaType, MissionId, AssetId, Result` |
| `DetectedAnomalies` | Add `AnalysisRunId uuid NULL` (FK `AIAnalysisRuns`, NULL = manual), `SupersededById uuid NULL` (self FK). `TowerId` becomes **uuid NULL FK `Towers`** (was varchar). Rename `Timestamp` → `FrameTimeSeconds`. `Gps jsonb` → `Location geometry(Point,4326)`. Drop `AssetId`, `AiSource`, `VideoDuration`, `VideoFps`, `VideoWidth`, `VideoHeight`. Unique `(AnalysisRunId, AiDetectionId)`. **V3 (`BE-REQ-203`, supersede `FR-012`)**: `MediaId` nullable (`uuid NULL`), thêm `TargetAssetType varchar(16) NULL` (`Tower`\|`Span`), `SpanId uuid NULL` (FK `Spans`), `SourceTicketId uuid NULL` (FK `MaintenanceTickets`), `ReportedById uuid NULL` (FK `Users`), `Severity varchar(20) NULL` (`Normal`\|`Emergency`), `Description varchar(500) NULL`; CHECK `CK_DetectedAnomalies_AssetXor` (tối đa 1 `TowerId`/`SpanId`), `CK_DetectedAnomalies_TargetAssetType`, `CK_DetectedAnomalies_Severity`, `CK_DetectedAnomalies_ConfirmedRequiresAsset` (`ValidationStatus <> 'Confirmed'` hoặc đủ đúng 1 tài sản `Tower`/`Span` khớp `TargetAssetType`) |
| `AnomalyMedia` (V3 `BE-REQ-203`) | Bảng liên kết nhiều ảnh/video cho báo lỗi hiện trường: `Id, AnomalyId (FK DetectedAnomalies CASCADE), MediaId (FK InspectionMedia CASCADE)` + audit. Partial unique `UX_AnomalyMedia_AnomalyId_MediaId (AnomalyId, MediaId) WHERE NOT IsDeleted` |
| `EmergencyAlerts` | Drop `AssetId`, `TowerId`, `MissionId`, `DeliveryLatencySeconds`. Rename `ReviewedByUserId` → `ReviewedById`. Partial unique `UX_EmergencyAlerts_ActivePerAnomaly (AnomalyId) WHERE Status = 'Active' AND NOT IsDeleted` |
| `AlertEscalations` | CHECK `CK_AlertEscalations_DifferentUsers` (`EscalatedBy <> EscalatedTo`, NOT VALID if legacy rows violate it) |
| `MaintenanceTickets` | Drop `AssetId`, `TowerId` (tower = `Anomaly.TowerId`). `TechnicianId` **NULL** = not assigned yet (migration `MakeMaintenanceTicketTechnicianNullable`). **V3 (`BE-REQ-204`, supersede `FR-014`)**: thêm `MissionId uuid NULL` (FK `Missions` RESTRICT), `ProjectId uuid NULL` (FK `InspectionProjects` RESTRICT), `RootCause text NULL`, `CorrectiveAction text NULL`, `ExecutionMethod varchar(20) NULL` (`PowerCut`\|`Hotline`, CHECK `CK_MaintenanceTickets_ExecutionMethod`), `ActualCompletedAt timestamptz NULL`, `VerificationNotes text NULL`; giữ `StartedAt` (`ActualStartedAt`) chỉ ghi lần đầu; `MaterialLogs`: không còn API từ `BE-REQ-204b`, **drop** ở `LegacyCleanup` (`BE-REQ-228`, prod 0 dòng) |
| `MaintenanceTicketReworks` (V3 `BE-REQ-204`) | Lịch sử trả làm lại phiếu bảo trì: `Id, TicketId (FK MaintenanceTickets CASCADE), ReworkNumber int (CHECK >= 1), Reason text, RequestedById (FK Users RESTRICT), RequestedAt timestamptz, ResubmittedAt timestamptz NULL` + audit. Partial unique `UX_MaintenanceTicketReworks_TicketId_ReworkNumber (TicketId, ReworkNumber) WHERE NOT IsDeleted` |
| `MaintenanceProofs` | Drop `AfterRepairImageUrl` (one row per file, `ProofType` Before/After/Document) |
| `Notifications` | Drop `IsRead`, `IsPushed` (use `ReadAt`, `PushedAt`) |
| `Reports` | Drop `PdfFileUrl`, `PdfFileSize`, `ExcelFileUrl`, `ExcelFileSize`, `DefectCount`, `SubstationId`, `TransmissionLineId`. Add `RegionId uuid NULL` FK `Regions`, `Snapshot jsonb NULL` (frozen metadata + missions + anomalies upon approval) |
| `ReportMissions` | Rename `AssignedAt` → `AddedAt` |
| `OutboxMessages` | Drop audit columns (`CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, DeletedAt`) |

Column lengths: the 48 server-controlled columns listed in `Persistence/Configurations/ErdColumnLengths.cs` are `varchar(n)` as in the ERD (migration `AddErdV2_2ConstraintsAndColumnLengths`); free-input columns stay `text` until the API validates their length.

## Target table list — 37 business tables, per `docs/MASTER_SYSTEM_SPEC.md` §3

| Group | # | Tables |
| :-- | :-: | :-- |
| Identity, RBAC & Audit | 7 | Users, Roles, UserRoles, RefreshTokens, TrustedDevices, UserGeographicScopes, AuditLogs |
| Assets & Pre-Mission | 10 | Regions, Towers, UAVs, DroneFlightControllers, DroneTechnicalInspections, DroneTechnicalMetrics, PreMissionAssessments, PreMissionAssessmentTowers, PreMissionAssessmentPersonnel, PreMissionAssessmentDrones |
| Missions | 8 | Missions, MissionAssignments, MissionTargets, MissionPriorityDefects, MissionCheckIns, MissionFlightLogs, MissionCommunicationLogs, ResourceBookings |
| AI Inspection & Review | 5 | InspectionMedia, AIAnalysisRuns, DefectCategories, DetectedAnomalies, AnomalyMedia |
| Maintenance, Reports & System | 8 | MaintenanceTickets, MaintenanceTicketReworks, MaintenanceProofs, Reports, ReportMissions, Notifications, SystemSettings, OutboxMessages |

System tables (not counted): `__EFMigrationsHistory`, `spatial_ref_sys`, Hangfire schema.

### Physical vs target (EF snapshot, 2026-12-05: 42 tables)

| Table | State | Rule |
| :-- | :-- | :-- |
| `DroneHandovers` | **Dropped** (`20261123051921_DropDroneHandoversAndNormalizeAssignmentRoles`) | Never re-add (`C-03`) |
| `DroneTelemetry` | **Dropped** (`20261212091302_ProjectLineScopeAndCleanup`, BE-REQ-226) | Telemetry is MQTT RAM-only (`C-04`); never re-add |
| `InspectionProjectTowers`, `MissionSpans` | **Dropped** (`20261212091302_ProjectLineScopeAndCleanup`, BE-REQ-226; backfill tuyến dự án trước khi drop) | Phạm vi dự án đọc từ tuyến; span của nhiệm vụ = span có 2 đầu là cột mục tiêu |
| `EmergencyAlerts`, `AlertEscalations`, `InspectionSchedules` | Removed from the model by BE-REQ-206; physical removal only after its migration runs | Archive/backup before deployment; DB rollout not implied |
| `IncidentReports` | Retained by BE-REQ-206 | GET/POST mission incidents still use it. |

Drops happen **only** via an OperationsService EF Core migration applied by GitHub Actions — never manual `SQL DROP` (`C-03`).

## Behaviour rules

- Edge AI result (`VisionEdge`, not wired in code yet — see `docs/vision-edge-integration.md`): create one `AIAnalysisRuns` row with `ExecutionLocation = 'Edge'`,
  `UavId` = mission UAV, `Status = Completed`, then anomalies with `AnalysisRunId` = that run and
  `AiDetectionId` = edge TrackId.
- Cloud AI: create run `Pending` (`ExecutionLocation = 'Cloud'`, `RequestedBy` = user or NULL), set
  `StartedAt` when processing, `CompletedAt` + `Status` on callback, anomalies get `AnalysisRunId`.
- "AI source" shown in APIs is derived: `run.ExecutionLocation`/`run.ModelName`, or `"Manual"` when `AnalysisRunId IS NULL`.
- Anomaly must have `TowerId` or `SpanId` (XOR) matching `TargetAssetType` before it can be `Confirmed`.
- Maintenance ticket asset = `ticket.Anomaly.TowerId` or `ticket.Anomaly.SpanId`.
- Tickets auto-created on anomaly approval are always `Open` with `TechnicianId = NULL`, `AssignedAt = NULL`;
  Manager/SystemAdmin assign an Active Technician of the ticket region (BRL-09, 2026-12-01). An unassigned ticket cannot move to `InProgress`.
- Reports V3 freezes the source data in the existing `Reports.Snapshot` JSONB on mission completion or ticket closure. It retains the first generated PDF in `Reports.PdfBytes` (bytea). `SourceId` and `Version` identify a source revision; `(Type, SourceId, Version)` is unique. Historical report rows are retained; no backfill or Excel export. `Missions.ScheduleId` was dropped by `LegacyCleanup` (`BE-REQ-228`; 100% null on prod).
- Incident reports have no file attachment.
- `InspectionMedia.FileUrl`, `MaintenanceProofs.FileUrl`, `DetectedAnomalies.ImageUrl/CropUrl` store a storage key (`bucket/object`) for files in MinIO; services rebuild the path-style public URL `{Minio:PublicBaseUrl}/{bucket}/{object}` on read (`UavPms.Shared.Contracts.Settings.StorageKeys` + EF value converter). Local paths (`/images/...`) and URLs of other hosts are stored as-is. Any service mapping these columns must apply the same converter.

### BE-REQ-213 messaging persistence

The Operations-owned additive migration adds nullable UTC NextAttemptAt and DeadLetteredAt to OutboxMessages and a ProcessedInboxEvents table keyed by (EventId, ConsumerName) with UTC ProcessedAt.
