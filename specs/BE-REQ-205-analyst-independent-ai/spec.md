# [BE-REQ-205] Analyst độc lập AI, "Xác nhận sạch" & Cắt frame video

- **Req ID**: `BE-REQ-205` *(bất biến, không tái sử dụng)*
- **Status**: `FROZEN` *(Human Owner đã chốt Q1–Q4 & gõ `DUYỆT BE-REQ-205` ngày `2026-12-07`)*
- **Risk Tier**: `Tier 1 (Schema/Migration + RBAC + State machine + Storage/AI Boundary)`
- **Owner (BA/PO)**: `Human Owner`
- **Named Approver (Judge / Human Owner)**: `Independent Judge + Human Owner`
- **Human-Approval-Required Zones Touched**: `Production Migration` *(chỉ trong `OperationsService`, apply qua GitHub Actions theo `C-03`; không chạm `IdentityService` hay `.github/workflows/**`)*
- **FR Extension Notice (`C-07` v3.0)**:
  - **Bổ sung `BE-REQ-005` `FR-008`**: Mở rộng điều kiện `POST /api/v1/missions/{id}/complete` — ngoài `InProgress` và giải phóng UAV/booking, bắt buộc Mission có `>= 1` `InspectionMedia` (`!IsDeleted`) đã hoàn tất AI (`AiProcessingStatus == 'Completed'`) **hoặc** đã được Analyst thẩm định (`ReviewStatus != 'Pending'`, tức `Clean | HasAnomalies`); nếu mission 0 media hoặc mọi media đều `AiProcessingStatus == 'Failed'` và `ReviewStatus == 'Pending'` → chặn `Complete` (`409 MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW`), bắt buộc đi luồng `Cancel` kèm lý do.
  - Không sửa file `specs/BE-REQ-005-final-rc/spec.md`.

---

## 1. Problem & Goal (What & Why)

Đặc tả phần 5 phạm vi V3 theo `docs/v3/V3_CONFLICT_REPORT.md` (§2.5, §3 `BE-REQ-205`, §4 quyết định 2 & 7) và quyết định chốt Q1–Q4 của Human Owner:
- **Service đích**:
  - `Shared/UavPms.Shared.Contracts`: hằng trạng thái `InspectionMediaStates` (`AiProcessingStatus`, `ReviewStatus`), hàm đồng bộ legacy `ValidationStatus` duy nhất (`SyncLegacyValidationStatus`), helper kiểm tra trạng thái Mission / Media cha, và `ConflictErrorCodes`.
  - `Services/OperationsService`: sở hữu EF Core migration `AddAnalystIndependentAiMediaStates` trên `InspectionMedia`, mở rộng `GET /api/v1/inspections/mission/{missionId}` trả đủ mọi media (kể cả 0 lỗi + frame cắt), và bổ sung điều kiện `FR-008` trong `MissionLifecycleService.CompleteAsync`.
  - `Services/AIInspectionService`: cung cấp luồng làm việc độc lập AI cho `Analyst` (`mark-clean`, `captured-frames`, `manual-anomalies`), đồng bộ cập nhật `AiProcessingStatus`/`ReviewStatus`/`ValidationStatus` trong callback AI & timeout job.
  - `UavPms.ApiGateway`: thêm route Ocelot tường minh cho `mark-clean`, `captured-frames`, `manual-anomalies` (không tách method trên `/missions/{id}/media`).
- **Mục tiêu đo được**:
  1. Tách `AiProcessingStatus` (`Queued | Processing | Completed | Failed | Skipped`) và `ReviewStatus` (`Pending | Clean | HasAnomalies`) trên `InspectionMedia`, kèm `ParentMediaId`, `TimestampSeconds`, `ReviewedById`, `ReviewedAt`; giữ cột `ValidationStatus` legacy đồng bộ qua **1 hàm duy nhất**.
  2. Mở rộng `GET /api/v1/inspections/mission/{missionId}` (không tạo `GET /missions/{missionId}/media` để tránh trùng nhóm) trả đủ mọi media của Mission kể cả media 0 lỗi & frame cắt, kèm các trường V3 và `detectedAnomalies[]`.
  3. Analyst thao tác ở trạng thái Mission **`InProgress | Suspended | Completed`**; chặn **`409 MISSION_CANCELLED`** khi `Cancelled` và chặn `409 INVALID_MISSION_STATE` ở các trạng thái trước khi bay (quyết định 7b).
  4. Cắt frame video (`POST .../captured-frames` — bắt buộc media cha là `Video` cùng `missionId`, lỗi trả `400 PARENT_MEDIA_NOT_VIDEO`, không đẩy FastAPI/RabbitMQ), đánh dấu sạch (`POST .../mark-clean` — chặn `409 MEDIA_HAS_UNREJECTED_ANOMALIES` nếu còn anomaly chưa `Rejected`), và tạo lỗi Manual (`POST .../manual-anomalies` — chặn `409 MEDIA_LOCKED_CLEAN` nếu media đã `Clean`, chốt thẳng `"Confirmed"`, sinh 1 `MaintenanceTicket` `Open`).
  5. `POST /api/v1/missions/{id}/complete` thực thi điều kiện bổ sung `FR-008`.

---

## 2. Hard Constraints (`HC-xx` — Bất biến, Vi phạm = Fail)

- **HC-01 (`C-01` Local-Only GIS & Không GPS giả)**: Không gọi bản đồ ngoài; cắt frame & lỗi thủ công dùng tọa độ sẵn có hoặc `Tower` XOR `Span`, không bịa tọa độ.
- **HC-02 (`C-02` 5 Role & Mission/Region Scope)**: Thao tác `mark-clean`, `captured-frames`, `manual-anomalies` chỉ cho `Analyst` được giao trong vùng của Mission hoặc `SystemAdmin` (`Manager`/`Inspector`/`Technician`/Analyst ngoài vùng → `403`). Xem `GET /inspections/mission/{missionId}` giữ kiểm tra `CurrentUserCanViewAsync` và role `AdminManagerInspectorAnalyst`.
- **HC-03 (`C-03` Migration Ownership, Zero Fake & Media Safety)**: Migration chỉ trong `OperationsService`, giữ cột `ValidationStatus` legacy (không `DROP` cột/dữ liệu), backfill dữ liệu hiện có an toàn; frame `<canvas>` qua kiểm tra chữ ký ảnh (`MediaFileValidator`) & lưu MinIO/Local storage; tuyệt đối không đẩy frame cắt thủ công lên FastAPI/RabbitMQ AI.
- **HC-04 (`C-04` & `C-05` Contract & UTC)**: Envelope `ApiResponse` `camelCase`; danh sách mặc định `CreatedAt DESC, Id DESC`; lưu 100% `UTC`; giữ nguyên chuỗi **`"Confirmed"`**; không `"N/A"`; cấm tạo route trùng nhóm trong `api-index.md`.
- **HC-05 (`C-06` & `C-07` TDD Locked Gate 5)**: Đồng bộ legacy `ValidationStatus` tại **1 hàm duy nhất** (`InspectionMediaStates.SyncLegacyValidationStatus`); chạy đủ `RED → LOCK → GREEN` trên PostgreSQL thật (`$env:CI="true"`).

---

## 3. Functional Requirements (Cú pháp EARS / GEARS)

- **FR-001 [Schema & Single-Source State Sync — `InspectionMedia`]**:
  WHEN hệ thống lưu `InspectionMedia` trên PostgreSQL (`OperationsService` migration + mapping đồng bộ ở `AIInspectionService`), THE hệ thống SHALL bổ sung:
  - `AiProcessingStatus` (`varchar(20)` NOT NULL DEFAULT `'Queued'` — `'Queued' | 'Processing' | 'Completed' | 'Failed' | 'Skipped'`, CHECK `CK_InspectionMedia_AiProcessingStatus`).
  - `ReviewStatus` (`varchar(20)` NOT NULL DEFAULT `'Pending'` — `'Pending' | 'Clean' | 'HasAnomalies'`, CHECK `CK_InspectionMedia_ReviewStatus`).
  - `ParentMediaId` (`uuid NULL`, self FK `InspectionMedia` `Restrict`), `TimestampSeconds` (`double precision NULL`, CHECK `CK_InspectionMedia_TimestampSeconds`: `"TimestampSeconds" IS NULL OR "TimestampSeconds" >= 0`), `ReviewedById` (`uuid NULL`, FK `Users` `Restrict`), `ReviewedAt` (`timestamptz NULL`).
  - Giữ nguyên cột `ValidationStatus` legacy và cập nhật đồng bộ qua **1 hàm duy nhất** `InspectionMediaStates.SyncLegacyValidationStatus(aiProcessingStatus, reviewStatus)`. Backfill dữ liệu legacy: media đã có `AIAnalysisRun` `Completed` → `AiProcessingStatus = 'Completed'`, ngược lại nếu `Source IN ('FieldReport','ManualFrame')` → `'Skipped'`, nếu run `Failed` → `'Failed'`, mặc định `'Queued'`; nếu có anomaly chưa `Rejected` → `ReviewStatus = 'HasAnomalies'`, ngược lại `'Pending'`.

- **FR-002 [Query — Danh sách Media theo Mission (`GET /api/v1/inspections/mission/{missionId}`)]**:
  WHEN người dùng thuộc nhóm `SystemAdmin`, `Manager`, `Inspector`, `Analyst` có quyền xem Mission (`CurrentUserCanViewAsync`) gọi `GET /api/v1/inspections/mission/{missionId}` (không tạo `GET /missions/{missionId}/media`), THE `OperationsService` SHALL trả toàn bộ `InspectionMedia` (`!IsDeleted`) của Mission (kể cả media 0 khuyết tật và các frame cắt con), sắp xếp `CreatedAt DESC, Id DESC`, kèm đầy đủ trường: `source`, `aiProcessingStatus`, `reviewStatus`, `parentMediaId`, `timestampSeconds`, `reviewedById`, `reviewedAt`, `validationStatus`, và `detectedAnomalies[]` (bao gồm `targetAssetType`, `spanId`).

- **FR-003 [Event — Xác nhận sạch (`POST /api/v1/missions/{missionId}/media/{mediaId}/mark-clean`)]**:
  WHEN `Analyst` được giao + vùng của Mission (`CanReviewAsync`) hoặc `SystemAdmin` gọi `POST /api/v1/missions/{missionId}/media/{mediaId}/mark-clean`, THE `AIInspectionService` SHALL:
  - Kiểm tra Mission tồn tại và ở trạng thái **`InProgress | Suspended | Completed`** (`409 MISSION_CANCELLED` nếu `Cancelled`; `409 INVALID_MISSION_STATE` nếu chưa bắt đầu bay).
  - Kiểm tra media thuộc đúng `missionId` (`404` nếu không tồn tại hoặc khác mission).
  - Kiểm tra media không có bất kỳ anomaly (`!IsDeleted`) nào có `ValidationStatus != 'Rejected'` (nếu còn `Pending`/`InReview`/`Confirmed`/`Resolved` → **`409 MEDIA_HAS_UNREJECTED_ANOMALIES`**).
  - Cập nhật `ReviewStatus = 'Clean'`, `ReviewedById = _currentUser.UserId`, `ReviewedAt = DateTime.UtcNow`, đồng bộ legacy `ValidationStatus` qua `SyncLegacyValidationStatus`, ghi `AuditLogs`, và trả `200 OK` (`ApiResponse` `camelCase`).

- **FR-004 [Event — Lưu Frame cắt Video (`POST /api/v1/missions/{missionId}/media/{mediaId}/captured-frames`)]**:
  WHEN `Analyst` (`CanReviewAsync`) hoặc `SystemAdmin` gửi `multipart/form-data` chứa file ảnh cắt từ `<canvas>` (`file`) và `timestampSeconds` tới `POST /api/v1/missions/{missionId}/media/{mediaId}/captured-frames`, THE `AIInspectionService` SHALL:
  - Kiểm tra Mission ở **`InProgress | Suspended | Completed`** (chặn `Cancelled` `409 MISSION_CANCELLED`), media cha tồn tại thuộc đúng `missionId` (`404` nếu không thấy) và là **`Video`** (nếu không phải `Video` hoặc là frame con → **`400 PARENT_MEDIA_NOT_VIDEO`**).
  - Xác thực `timestampSeconds` hợp lệ (`>= 0`, và `<= DurationSeconds` nếu có; sai trả `400 INVALID_TIMESTAMP`).
  - Xác thực ảnh qua `MediaFileValidator` (đuôi & magic bytes ảnh), lưu MinIO/Storage, tạo `InspectionMedia` mới với `MissionId = missionId`, `Source = 'ManualFrame'`, `MediaType = 'Image'`, `ParentMediaId = mediaId`, `TimestampSeconds`, `AiProcessingStatus = 'Skipped'`, `ReviewStatus = 'Pending'`, đồng bộ legacy `ValidationStatus`, **không** tạo `AIAnalysisRun` và **không** đẩy FastAPI/RabbitMQ, và trả `201 Created`.

- **FR-005 [Event — Tạo lỗi Manual (`POST /api/v1/missions/{missionId}/media/{mediaId}/manual-anomalies`)]**:
  WHEN `Analyst` (`CanReviewAsync`) hoặc `SystemAdmin` gửi yêu cầu tạo lỗi thủ công tới `POST /api/v1/missions/{missionId}/media/{mediaId}/manual-anomalies` (`targetAssetType`, `towerId`, `spanId`, `categoryCode`, `severity`, `description`, tùy chọn `boundingBox`), THE `AIInspectionService` SHALL:
  - Kiểm tra Mission ở **`InProgress | Suspended | Completed`** (`409 MISSION_CANCELLED` nếu `Cancelled`), media thuộc đúng `missionId`.
  - Nếu `media.ReviewStatus == 'Clean'` → chặn **`409 MEDIA_LOCKED_CLEAN`** (media đã xác nhận sạch thì khóa cứng không cho tạo lỗi mới).
  - Xác thực tài sản `Tower` XOR `Span` đang `IsActive` trong vùng của Mission, `categoryCode` (5 lớp AI hoặc `OTHER` (sửa chữ 2026-12-07 theo BE-REQ-203), bỏ qua gRPC với `OTHER`), `severity` (`Normal | Emergency`), `description` (`10..500` ký tự), tạo `DetectedAnomaly` chốt thẳng **`ValidationStatus = 'Confirmed'`** (`AnalysisRunId = null`, `FrameTimeSeconds = media.TimestampSeconds`), cập nhật `media.ReviewStatus = 'HasAnomalies'`, `ReviewedById`, `ReviewedAt`, đồng bộ legacy `ValidationStatus`, tự sinh **1 `MaintenanceTicket` `Open`** (`TechnicianId = null`, `MissionId`, `ProjectId`, notify `Manager`), và trả `201 Created`.

- **FR-006 [Lifecycle Extension — Điều kiện `POST /api/v1/missions/{id}/complete` (Bổ sung `FR-008`)]**:
  WHEN `Inspector` được giao hoặc `Manager`/`SystemAdmin` gọi `POST /api/v1/missions/{id}/complete`, THE `OperationsService` (`MissionLifecycleService.CompleteAsync`) SHALL giữ nguyên kiểm tra `InProgress`, giải phóng UAV/booking và cập nhật `InspectionProjectTowers`, đồng thời kiểm tra trong DB: Mission phải có ít nhất **1 `InspectionMedia` (`!IsDeleted`)** thỏa `AiProcessingStatus == 'Completed'` **hoặc** `ReviewStatus != 'Pending'` (`Clean` hoặc `HasAnomalies`). Trường hợp Mission có `0` media hoặc mọi media đều `AiProcessingStatus == 'Failed'` (hoặc `Queued`/`Processing`/`Skipped`) và `ReviewStatus == 'Pending'` → chặn `Complete` (`409 MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW`), bắt buộc đi luồng `Cancel` kèm lý do.

- **FR-007 [RBAC, Error Codes & OpenAPI]**:
  IF request thiếu JWT, sai role, ngoài phạm vi vùng/assignment, sai trạng thái Mission, hoặc vi phạm khóa `Clean` / `PARENT_MEDIA_NOT_VIDEO` / `FR-008`, THEN THE hệ thống SHALL không ghi DB và trả đúng HTTP status `400/401/403/404/409` chuẩn `ApiResponse` `camelCase`, khai báo đủ `[ProducesResponseType]`, không tạo route trùng cụm `W-02`/`W-03`.

---

## 4. Quyết định đã chốt (Human Owner `2026-12-07`)

1. **Q1**: Không tạo `GET /missions/{missionId}/media`; mở rộng `GET /api/v1/inspections/mission/{missionId}` trả đủ media (kể cả 0 lỗi) + trường V3; giữ 3 route `mark-clean`, `captured-frames`, `manual-anomalies`; không tách method Ocelot.
2. **Q2**: Giữ cột `ValidationStatus` legacy và đồng bộ tại 1 hàm duy nhất (`InspectionMediaStates.SyncLegacyValidationStatus`).
3. **Q3**: `mark-clean` chặn `409 MEDIA_HAS_UNREJECTED_ANOMALIES` khi còn anomaly chưa `Rejected`; media `Clean` thì `manual-anomalies` trả `409 MEDIA_LOCKED_CLEAN`.
4. **Q4**: `captured-frames` bắt buộc media cha là `Video` cùng `missionId` (`400 PARENT_MEDIA_NOT_VIDEO`), không đẩy FastAPI.
5. **FR-008**: `"đã thẩm định"` = `ReviewStatus != 'Pending'`.
