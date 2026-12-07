# [BE-REQ-203] Báo lỗi hiện trường (`FieldReport`) & Gắn tài sản lỗi (`Tower` XOR `Span`)

- **Req ID**: `BE-REQ-203` *(bất biến, không tái sử dụng)*
- **Status**: `FROZEN` *(Human Owner cấp quyền tự duyệt overnight `2026-12-07` theo quyết định V3 mục 3 & `docs/v3/V3_CONFLICT_REPORT.md` §2.3/§4)*
- **Risk Tier**: `Tier 1 (Schema/Migration + RBAC + State machine + Realtime)`
- **Owner (BA/PO)**: `Human Owner`
- **Named Approver (Judge / Human Owner)**: `Independent Judge + Human Owner`
- **Human-Approval-Required Zones Touched**: `Production Migration` *(chỉ trong `OperationsService`, apply qua GitHub Actions theo `C-03`; không chạm `IdentityService` hay `.github/workflows/**`)*
- **Supersede Notice (`C-07` v3.0)**:
  - Sửa đổi 2026-12-07 (Human Owner): danh mục theo dữ liệu production, bỏ CORROSION/CRACK/HOTSPOT/VEGETATION; migration chỉ thêm OTHER trên DB thật.
  - **Supersede `BE-REQ-005` `FR-012`**: V3 bắt buộc gắn đúng 1 tài sản hợp lệ (`Tower` XOR `Span`) trước khi `Confirmed` lỗi AI và khi lưu lỗi thủ công (thay thế quy tắc cũ cho phép giữ `"Chưa gắn cột"` khi `Confirmed` trên DB hoặc chỉ cho gắn `Tower`).
  - **Supersede `BE-REQ-005` `FR-013`**: Khi `Analyst` (hoặc `SystemAdmin`) duyệt `Confirmed`, hệ thống tự sinh 1 `MaintenanceTicket` ở trạng thái **`Open`** với **`TechnicianId = null`** (không tự gán Technician), kể cả với báo lỗi hiện trường.
  - Không sửa file `specs/BE-REQ-005-final-rc/spec.md`.

---

## 1. Problem & Goal (What & Why)

Đặc tả phần 3 phạm vi V3 theo `docs/v3/V3_CONFLICT_REPORT.md` (§2.3, §3 `BE-REQ-203`, §4):
- **Service đích**:
  - `Services/OperationsService`: chủ sở hữu schema & EF Core migration (`DetectedAnomalies`, `AnomalyMedia`, `InspectionMedia`, seed `DefectCategories` mã `OTHER` và `SystemSettings` `Defect:Other*RiskScore`), đồng bộ `ReviewDetectionAsync`.
  - `Services/AIInspectionService`: chủ sở hữu nhóm route `/anomalies`, `/field-reports`, `/defect-categories` (tránh `W-02`/`W-03`, không dùng `IncidentReports`), upload media hiện trường (`Source = FieldReport`, không GPS, không FastAPI), thông báo khẩn cho `Analyst` qua `/hubs/notifications`, duyệt defect & sinh `MaintenanceTicket` `Open`.
  - `Shared/UavPms.Shared.Contracts` (`SettingKeys`, `UserRoles`, `NotificationTypes`, `ConflictErrorCodes`) & `UavPms.ApiGateway` (`ocelot.json`, `ocelot.Development.json`).
- **Mục tiêu đo được**:
  1. Giữ nguyên 5 lớp AI đang seed trong `DefectCategories` (`BIRD_NEST`, `BROKEN_INSULATOR`, `BROKEN_STRAND`, `FLASHOVER`, `FOREIGN_OBJECT`) + bổ sung mã `OTHER` (chỉ dùng thủ công, mô tả `10..500` ký tự, chọn `Tower`/`Span`, Severity `Normal | Emergency`, RiskScore/SLA mặc định từ `SystemSettings`, bỏ qua gRPC).
  2. Mở rộng `DetectedAnomalies` hỗ trợ `TargetAssetType` (`Tower | Span`), `SpanId`, `TowerId` nullable với ràng buộc XOR bắt buộc khi `Confirmed` hoặc lưu thủ công; `SourceTicketId` nullable; `MediaId` nullable + bảng nối `AnomalyMedia` (nhiều ảnh/video); giữ nguyên chuỗi `"Confirmed"`.
  3. Mở rộng `InspectionMedia`: `MissionId` nullable và thêm `Source` (`UavFlight | FieldReport | ManualFrame`).
  4. Mở luồng báo lỗi hiện trường duy nhất `POST /api/v1/field-reports` & `GET /api/v1/field-reports` (`Inspector` + `Technician` + `SystemAdmin`, phạm vi theo `UserGeographicScopes` trực tiếp, không GPS, không đẩy FastAPI); `Emergency` gửi notification ngay cho mọi `Analyst` có scope vùng đó (dedupe `C-05`).
  5. `Analyst` (và `SystemAdmin`) duyệt `Confirmed` → sinh 1 `MaintenanceTicket` `Open` (`TechnicianId = null`); từ chối bắt buộc `rejectReason`, không sinh phiếu.

---

## 2. Hard Constraints (`HC-xx` — Bất biến, Vi phạm = Fail)

- **HC-01 (`C-01` Local-Only GIS)**: Không gọi dịch vụ bản đồ/geocoding ngoài; báo lỗi hiện trường **không bắt GPS**.
- **HC-02 (`C-02` 5 Role & Geographic Scope)**: Đúng 5 role chuẩn (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`). `SystemAdmin` toàn quyền, bỏ qua `UserGeographicScopes`. `Inspector`/`Technician` gửi báo lỗi hiện trường kiểm tra theo `UserGeographicScopes` trực tiếp (không kế thừa vùng con, không giới hạn theo assignment). `Analyst` duyệt báo lỗi hiện trường theo `UserGeographicScopes` trực tiếp (với defect AI thuộc Mission vẫn theo `IMissionAccessPolicy.CanReviewAsync`).
- **HC-03 (`C-03` Migration Ownership, Zero Fake & Bảo mật)**: Chỉ `OperationsService` sở hữu EF Core migration (apply qua GitHub Actions; cấm `SQL DROP`). Không dùng `IncidentReports`; không đẩy ảnh/video hiện trường lên FastAPI/RabbitMQ AI; file upload qua kiểm tra chữ ký file + sanitize tên file + MinIO/Local storage; không log PII/JWT/tọa độ thô; không sửa `IdentityService`.
- **HC-04 (`C-04` & `C-05` Hợp đồng API, Envelope, Pagination, Ordering, Dedupe & UTC)**: 1 JSON envelope `ApiResponse` `camelCase`; phân trang `page`/`pageSize` 1-based (`1 <= pageSize <= 100`, cấm `pageIndex` trên route mới); mặc định `OrderByDescending(CreatedAt), Id DESC`; lưu 100% `UTC`; giữ nguyên chuỗi `"Confirmed"`; thông báo khẩn dedupe theo `UserId` (`Distinct`) qua `Notifications` + `NotificationPushEvent` (`/hubs/notifications`); không `"N/A"`.
- **HC-05 (`C-06` & `C-07` Code tuyến tính & Locked TDD Gate 5)**: Tái sử dụng `Shared/UavPms.Shared.Contracts`; `if/return` tối đa 2 cấp; Tier 1 `RED → LOCK → GREEN`; cấm sửa test khóa ngoài phạm vi (a) fixture/setup và (b) `FR-012`/`FR-013` đã ghi lý do vào `.claude/locked-tests.txt`.

---

## 3. Functional Requirements (Cú pháp EARS / GEARS)

- **FR-001 [Config & Reference — Danh mục khuyết tật (`GET /api/v1/defect-categories`)]**:
  WHERE hệ thống lưu `DefectCategories` gồm 5 lớp AI (`BIRD_NEST`, `BROKEN_INSULATOR`, `BROKEN_STRAND`, `FLASHOVER`, `FOREIGN_OBJECT`) và mã `OTHER` (`IsEmergencyClass = false`, `SeverityWeight = 0.6`), WHEN bất kỳ role hợp lệ nào trong 5 role gọi `GET /api/v1/defect-categories`, THE `AIInspectionService` SHALL trả toàn bộ danh sách danh mục chuẩn `ApiResponse` `camelCase` kèm trường `isManualOnly` (`true` với `OTHER`, `false` với 5 lớp AI) và đọc các ngưỡng mặc định từ `SystemSettings` (`Defect:OtherNormalRiskScore` = `0.6`, `Defect:OtherEmergencyRiskScore` = `1.0`, `Maintenance:StandardSlaDays` = `7`, `Maintenance:EmergencySlaDays` = `1`).

- **FR-002 [Data Integrity — Schema `DetectedAnomalies`, `AnomalyMedia`, `InspectionMedia`]**:
  WHEN lưu trữ khuyết tật hoặc media kiểm tra trên PostgreSQL (`OperationsService` migration + mapping đồng bộ ở `AIInspectionService`), THE hệ thống SHALL:
  - `DetectedAnomalies`: `MediaId` là `uuid NULL`; bổ sung `TargetAssetType` (`varchar(16)` — `'Tower' | 'Span'`), `SpanId` (`uuid NULL` FK `Spans`), `SourceTicketId` (`uuid NULL` FK `MaintenanceTickets`), `ReportedById` (`uuid NULL` FK `Users`), `Severity` (`varchar(20)` — `'Normal' | 'Emergency'`), `Description` (`varchar(500) NULL`).
  - CHECK constraint `CK_DetectedAnomalies_AssetXor`: `NOT ("TowerId" IS NOT NULL AND "SpanId" IS NOT NULL)`.
  - CHECK constraint `CK_DetectedAnomalies_ConfirmedRequiresAsset`: khi `ValidationStatus = 'Confirmed'` bắt buộc `(TargetAssetType = 'Tower' AND TowerId IS NOT NULL AND SpanId IS NULL) OR (TargetAssetType = 'Span' AND SpanId IS NOT NULL AND TowerId IS NULL)`. *(Supersede `BE-REQ-005 FR-012`)*.
  - Bảng nối `AnomalyMedia`: `Id`, `AnomalyId` (FK `DetectedAnomalies` CASCADE), `MediaId` (FK `InspectionMedia` CASCADE), `DisplayOrder` (`int`), partial unique `(AnomalyId, MediaId) WHERE NOT "IsDeleted"`.
  - `InspectionMedia`: `MissionId` là `uuid NULL`; bổ sung `Source` (`varchar(20) NOT NULL DEFAULT 'UavFlight'`, CHECK `'UavFlight' | 'FieldReport' | 'ManualFrame'`).

- **FR-003 [Event — Tạo báo lỗi hiện trường (`POST /api/v1/field-reports`)]**:
  WHEN `Inspector`, `Technician`, hoặc `SystemAdmin` gửi `multipart/form-data` tới `POST /api/v1/field-reports` (1 route duy nhất, tránh `W-02`/`W-03`, không dùng `IncidentReports`), THE `AIInspectionService` SHALL:
  - Từ chối `403 FORBIDDEN` với `Manager` / `Analyst` và từ chối `403 FORBIDDEN` (`REGION_OUTSIDE_SCOPE`) khi `Inspector` / `Technician` gửi báo lỗi cho tài sản có `RegionId` nằm ngoài `UserGeographicScopes` trực tiếp của mình (`SystemAdmin` bỏ qua lọc vùng).
  - Xác thực tài sản lỗi đúng 1 đối tượng (XOR): `targetAssetType` = `"Tower"` với `towerId != null && spanId == null` (Tower tồn tại, `!IsDeleted`, `IsActive`), HOẶC `"Span"` với `spanId != null && towerId == null` (Span tồn tại, `!IsDeleted`, `IsActive`). Vi phạm trả `400 ASSET_XOR_REQUIRED` / `400 ASSET_INACTIVE` / `404 NOT_FOUND`.
  - Xác thực `categoryCode`: tồn tại trong `DefectCategories` (`400 INVALID_CATEGORY` nếu sai). Nếu `OTHER` (và áp dụng chung cho báo lỗi hiện trường), mô tả sau `Trim()` bắt buộc dài `10..500` ký tự (`400 INVALID_DESCRIPTION_LENGTH`), `severity` bắt buộc là `Normal | Emergency` (`400 INVALID_SEVERITY`). Với `OTHER`, lấy `ConfidenceScore` từ `SystemSettings` (`0.6` cho `Normal`, `1.0` cho `Emergency`) và bỏ qua gRPC `InspectionEvaluationService`.
  - Xác thực đính kèm `>= 1` file ảnh/video (`400 FILES_REQUIRED`, tối đa 10 file, kiểm tra chữ ký file/extension/dung lượng theo `Media:MaxUploadSizeMb`), lưu qua `IFileStorageService`, tạo `InspectionMedia` với `MissionId = null`, `Source = "FieldReport"`, `CaptureLocation = null` (không GPS), và tạo bản ghi `AnomalyMedia` cho từng file; **tuyệt đối không** tạo `AIAnalysisRun` hay gửi message tới FastAPI/RabbitMQ AI.
  - Nếu có `sourceTicketId`: xác thực phiếu tồn tại (`!IsDeleted`, không thấy trả `404`), thuộc cùng `RegionId` với tài sản báo lỗi (`400 SOURCE_TICKET_REGION_MISMATCH`), và **không** chỉnh sửa hay ghi đè dữ liệu vào phiếu cũ đó.
  - Tạo `DetectedAnomaly` ở trạng thái `InReview`, `MediaId = null`, `AnalysisRunId = null`, trả `201 Created` (`ApiResponse` `camelCase`).

- **FR-004 [Event — Danh sách báo lỗi hiện trường (`GET /api/v1/field-reports`)]**:
  WHEN một tài khoản thuộc 5 role hợp lệ gọi `GET /api/v1/field-reports` (`page`, `pageSize`, `status`, `severity`, `targetAssetType`, `regionId`, `search`), THE `AIInspectionService` SHALL lọc các báo lỗi hiện trường (`ReportedById != null`) theo `UserGeographicScopes` trực tiếp qua SQL (`IQueryable`; `SystemAdmin` xem tất cả), phân trang `page`/`pageSize` 1-based (`1 <= pageSize <= 100`), sắp xếp `CreatedAt DESC, Id DESC`, và trả `200 OK` chuẩn `ApiResponse` `camelCase`. Đồng thời cập nhật `AnomalyRepository` và `GET /api/v1/anomalies*` để hiển thị và phân quyền đúng cho cả báo lỗi hiện trường có `MediaId == null`.

- **FR-005 [Event — Thông báo khẩn cấp cho `Analyst` qua `/hubs/notifications`]**:
  WHEN một báo lỗi hiện trường được tạo với `Severity == "Emergency"`, THE `AIInspectionService` SHALL truy vấn toàn bộ `Analyst` đang `Active` (`!IsDeleted`) có `UserGeographicScope` trực tiếp ứng với `RegionId` của tài sản bị lỗi, khử trùng lặp `UserId` (`Distinct` — `C-05`), và lưu ngay `Notification` (`Type = NotificationTypes.FieldReportEmergency`, `ReferenceType = "DetectedAnomaly"`, `ReferenceId = anomaly.Id`) kèm `NotificationPushEvent` vào `OutboxMessages` để phát qua SignalR `/hubs/notifications`.

- **FR-006 [Event — Gắn tài sản `Tower` XOR `Span` cho anomaly (`PUT /api/v1/anomalies/{id}/tower`)]**:
  WHEN `Analyst` (được giao + vùng với defect Mission, hoặc có `UserGeographicScope` trực tiếp với báo lỗi hiện trường) hoặc `SystemAdmin` gọi `PUT /api/v1/anomalies/{id}/tower` với `{ targetAssetType, towerId, spanId }` (tương thích ngược nếu chỉ truyền `towerId`), THE `AIInspectionService` SHALL kiểm tra anomaly còn chờ duyệt và chưa bị supersede, xác thực đúng 1 tài sản `Tower` XOR `Span` đang `IsActive`, cập nhật `TargetAssetType`, `TowerId`, `SpanId`, và trả `200 OK`.

- **FR-007 [Event — Duyệt `Confirmed` / Từ chối `Rejected` (`PUT /api/v1/anomalies/{id}/validate` & review detection)]**:
  WHEN `Analyst` (đúng quyền vùng/assignment) hoặc `SystemAdmin` gửi quyết định duyệt tới `PUT /api/v1/anomalies/{id}/validate` (hoặc `/missions/{missionId}/ai-analysis/detections/{detectionId}/review`, hoặc `Ops` `/missions/{missionId}/detections/{detectionId}/review`), THE hệ thống SHALL:
  - Khi duyệt (`Confirmed`): bắt buộc có đúng 1 tài sản `Tower` XOR `Span` (thiếu trả `400 TOWER_REQUIRED` / `400 ASSET_XOR_REQUIRED`); giữ nguyên giá trị DB/API **`"Confirmed"`**; không gọi gRPC nếu `CategoryCode == "OTHER"`; với defect vận hành (Mission không phải `STD-` hoặc báo lỗi hiện trường), tự động sinh đúng **1 `MaintenanceTicket`** ở trạng thái **`Open`** với **`TechnicianId = null`** *(supersede `BE-REQ-005 FR-013`)*, SLA lấy từ `SystemSettings` (`Maintenance:EmergencySlaDays = 1` nếu khẩn, `Maintenance:StandardSlaDays = 7` nếu thường), và gửi `Notification` + `NotificationPushEvent` cho `Manager` phụ trách.
  - Khi từ chối (`Rejected`): bắt buộc có `notes`/`rejectReason` (`400 REJECT_REASON_REQUIRED`), không sinh `MaintenanceTicket`.

- **FR-008 [Error — RBAC, Validation & `[ProducesResponseType]`]**:
  IF request thiếu JWT, sai role, ngoài `UserGeographicScopes` trực tiếp, không tìm thấy ID, hoặc sai dữ liệu đầu vào, THEN THE `AIInspectionService` SHALL không ghi DB và trả đúng HTTP status (`401`, `403`, `404`, `400`, `409`) chuẩn `ApiResponse` `camelCase`; tất cả action mới/sửa đều khai báo đủ `[ProducesResponseType]`.

---

## 4. API / DB / SignalR / File Targets Contract

- **Target Files**:
  - `Shared/UavPms.Shared.Contracts/Constants/{SettingKeys.cs, UserRoles.cs, NotificationTypes.cs, ConflictErrorCodes.cs}`
  - `Services/OperationsService/UavPms.OperationsService.Domain/Entities/{DetectedAnomaly.cs, InspectionMedia.cs, AnomalyMedia.cs}`
  - `Services/OperationsService/UavPms.OperationsService.Infrastructure/Persistence/{ApplicationDbContext.cs, Configurations/UavPmsConfigurations.cs, Configurations/ErdColumnLengths.cs, Migrations/*_AddFieldReportsAndAnomalyMedia.cs}`
  - `Services/OperationsService/UavPms.OperationsService.Infrastructure/Services/MissionLifecycleService.cs`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Domain/Entities/{DetectedAnomaly.cs, InspectionMedia.cs, AnomalyMedia.cs, Span.cs, TransmissionLine.cs, MaintenanceTicket.cs}`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Infrastructure/Persistence/{ApplicationDbContext.cs, Configurations/UavPmsConfigurations.cs, Repositories/AnomalyRepository.cs}`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Application/Features/{FieldReports/*, DefectCategories/*, Anomalies/*, AIAnalysis/*}`
  - `Services/AIInspectionService/UavPms.AIInspectionService.API/Controllers/{FieldReportsController.cs, DefectCategoriesController.cs, AnomaliesController.cs}`
  - `UavPms.ApiGateway/{ocelot.json, ocelot.Development.json}`
  - `scripts/seed_local_dev.sql`
- **Database / Migration Impact**: `OperationsService` Migration `AddFieldReportsAndAnomalyMedia` (apply qua GitHub Actions theo `C-03`), seed `DefectCategories` (`OTHER`) & `SystemSettings` (`Defect:OtherNormalRiskScore = 0.6`, `Defect:OtherEmergencyRiskScore = 1.0`).
- **Contract check**:
  - Mới: `POST /api/v1/field-reports`, `GET /api/v1/field-reports`, `GET /api/v1/defect-categories`.
  - Mở rộng: `PUT /api/v1/anomalies/{id}/tower`, `PUT /api/v1/anomalies/{id}/validate`, `GET /api/v1/anomalies`, `GET /api/v1/anomalies/{id}`, `GET /api/v1/anomalies/pending`.
  - Tránh hoàn toàn `W-02`, `W-03`, `IncidentReports`; dùng `page`/`pageSize` 1-based, `DESC`.
- **OpenAPI / Handoff Sync**: xuất lại `openapi.json` → `node scripts/sync/generate-api-index.mjs` → cập nhật `rbac-matrix.md`, `HANDOFF.md` (`D-15`), `ERD_v2_2_TARGET_SCHEMA.md`, `specs/RTM.md`.

---

## 5. Quyết định tạm — chờ Human Owner xác nhận

1. **Đính kèm file ở `POST /api/v1/field-reports`**: Tạm yêu cầu tối thiểu `1` file (tối đa `10` file ảnh/video), toàn bộ lưu vào `InspectionMedia` (`Source = FieldReport`, `MissionId = null`) và bảng nối `AnomalyMedia`, giữ `DetectedAnomalies.MediaId = null`. *(Nếu muốn cho phép báo lỗi không kèm ảnh, chỉ cần bỏ guard `files.Count == 0`)*.
2. **Đường dẫn gắn tài sản `Span`**: Mở rộng `PUT /api/v1/anomalies/{id}/tower` nhận thêm `targetAssetType` & `spanId` (tương thích ngược khi chỉ truyền `towerId`) để không đẻ route mới trong cụm `W-02`.
3. **Độ ưu tiên `MaintenanceTicket` khi duyệt Field Report `Normal`**: Sinh phiếu `Open` với `PriorityMedium` (hoặc theo `OverrideSeverity`), SLA `Maintenance:StandardSlaDays = 7` ngày; `Emergency` sinh `PriorityEmergency`, SLA `1` ngày.
4. **Notification khẩn**: Dùng `NotificationTypes.FieldReportEmergency` (`"FIELD_REPORT_EMERGENCY"`, có hậu tố `_EMERGENCY`), gửi 1 thông báo/người (dedupe `UserId`) cho mọi `Analyst` đang `Active` có `UserGeographicScope` trực tiếp của vùng tài sản.

---

## 6. Out of Scope (Cấm AI tự ý thêm)

- Phiếu bảo trì V3 (`410 Gone` `/materials`, `RootCause`/`CorrectiveAction`/`ExecutionMethod`/rework) thuộc `BE-REQ-204`.
- `AiProcessingStatus` / `ReviewStatus` / `Mark Clean` / cắt frame `<canvas>` / điều kiện media khi đóng Mission thuộc `BE-REQ-205`.
- Báo cáo Snapshot bất biến & thu hẹp RBAC `/reports*` thuộc `BE-REQ-206`.
