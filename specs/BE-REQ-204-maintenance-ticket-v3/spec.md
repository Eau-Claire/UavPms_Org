# [BE-REQ-204] Phiếu bảo trì V3 (Ẩn vật tư, Quy trình nghiệm thu Trước/Sau & Lịch sử Rework)

- **Req ID**: `BE-REQ-204` *(bất biến, không tái sử dụng)*
- **Status**: `FROZEN` *(Human Owner cấp quyền tự duyệt overnight `2026-12-07` theo quyết định V3 mục 4 & `docs/v3/V3_CONFLICT_REPORT.md` §2.4/§4)*
- **Risk Tier**: `Tier 1 (Schema/Migration + RBAC + State machine + Realtime)`
- **Owner (BA/PO)**: `Human Owner`
- **Named Approver (Judge / Human Owner)**: `Independent Judge + Human Owner`
- **Human-Approval-Required Zones Touched**: `Production Migration` *(chỉ trong `OperationsService`, apply qua GitHub Actions theo `C-03`; không xóa bảng `MaterialLogs` hay dữ liệu; không chạm `IdentityService` hay `.github/workflows/**`)*
- **Supersede Notice (`C-07` v3.0)**:
  - **Supersede `BE-REQ-005` `FR-014`**: Bãi bỏ bắt buộc nhập vật tư (`POST /maintenance/tickets/{id}/materials` trả **`410 Gone`**, giữ `MaterialLogs` chỉ đọc trong chi tiết phiếu); thay quy tắc cho phép dùng ảnh defect làm ảnh `Before` bằng bắt buộc **≥ 1 ảnh `Before` VÀ ≥ 1 ảnh `After`** trong `MaintenanceProofs`, kèm `RootCause`, `CorrectiveAction`, `ExecutionMethod`, `ActualCompletedAt` khi gửi nghiệm thu, và `VerificationNotes` khi đóng phiếu.
  - Không sửa file `specs/BE-REQ-005-final-rc/spec.md`.

---

## 1. Problem & Goal (What & Why)

Đặc tả phần 4 phạm vi V3 theo `docs/v3/V3_CONFLICT_REPORT.md` (§2.4, §3 `BE-REQ-204`, §4):
- **Service đích**:
  - `Services/OperationsService`: chủ sở hữu entity, cấu hình EF, migration `AddMaintenanceTicketV3FieldsAndReworks`, `MaintenanceTicketController`, `MaintenanceDtos`, `MaintenanceTicketService`.
  - `Services/AIInspectionService`: đồng bộ mapping nullable `MissionId` / `ProjectId` trên `MaintenanceTicket` & `Mission` khi `ReviewMissionAiDetectionCommandHandler` tự động sinh phiếu `Open`.
  - `Shared/UavPms.Shared.Contracts`: bổ sung mã lỗi conflict / validation nếu cần, tái sử dụng `UserRoles`, `ApiResponse`, `MaintenanceTicketRealtimeEvent`.
- **Mục tiêu đo được**:
  1. `POST /api/v1/maintenance/tickets/{id}/materials` trả **`410 Gone`** (nếu có JWT; thiếu JWT trả `401`); giữ nguyên bảng `MaterialLogs` và trả `materialLogs` chỉ đọc trong `GET /maintenance/tickets/{id}` & danh sách.
  2. `POST /api/v1/maintenance/tickets`: chỉ tạo được khi `DetectedAnomaly` ở trạng thái **`Confirmed`** và chưa có phiếu mở nào khác ngoài `Closed | Cancelled` (`409 TICKET_ALREADY_OPEN`); bổ sung `MissionId` và `ProjectId` nullable, tự điền từ anomaly (nếu anomaly thuộc Mission/Project).
  3. Lưu `ActualStartedAt` (cột DB `StartedAt`) **duy nhất 1 lần** khi lần đầu chuyển `InProgress`, không ghi đè khi bị trả làm lại (`rework`).
  4. Chuyển `InProgress → PendingVerification`: giữ D-07 (`SystemAdmin` & `Manager` → `403 TICKET_WORK_REQUIRES_TECHNICIAN`), bắt buộc ≥ 1 ảnh `Before` + ≥ 1 ảnh `After` trong `MaintenanceProofs`, `RootCause` (`10–2000` ký tự), `CorrectiveAction` (`10–2000` ký tự), `ExecutionMethod` (`PowerCut | Hotline`), `ActualCompletedAt` (`>= StartedAt` và `<= hiện tại`).
  5. `Manager` (trong vùng) / `SystemAdmin` Close (`PendingVerification → Closed`): bắt buộc `VerificationNotes`. Rework (`PendingVerification → InProgress`): bắt buộc `ReworkReason`, lưu bản ghi vào bảng `MaintenanceTicketReworks` cho mỗi lần trả lại. Cancel (`Open | Assigned → Cancelled`): bắt buộc `cancelReason`, **không** sửa hoặc xóa `DetectedAnomaly`.

---

## 2. Hard Constraints (`HC-xx` — Bất biến, Vi phạm = Fail)

- **HC-01 (`C-02` & `D-07`)**: `SystemAdmin` toàn vùng đối với thao tác quản lý (`Create`, `Assign`, `DueDate`, `Rework`, `Close`, `Cancel`), `Manager` chỉ thao tác phiếu trong `UserGeographicScopes` trực tiếp (Tower/Span/Mission). `Start`, `UploadProof`, `PendingVerification` **chỉ Technician được giao** (`SystemAdmin`/`Manager` nhận `403 TICKET_WORK_REQUIRES_TECHNICIAN`).
- **HC-02 (`C-03` v3.0 Safe Schema & Migration)**: Không `DROP TABLE MaterialLogs`, không xóa dữ liệu `MaterialLogs` hay `DetectedAnomaly` khi hủy phiếu. Migration chỉ nằm trong `OperationsService`.
- **HC-03 (`C-04` & `C-05` Contract & UTC)**: JSON `ApiResponse` `camelCase`; danh sách mặc định `CreatedAt DESC, Id DESC`; hỗ trợ `page`/`pageSize` 1-based (`1 <= pageSize <= 100`) và alias tương thích `pageIndex`; mọi timestamp lưu & so sánh theo `UTC`; không `"N/A"`.
- **HC-04 (`C-06` & `C-07`)**: Logic trạng thái đặt rõ ràng trên Domain/Service với guard clause sớm; Tier 1 `RED → LOCK → GREEN`; sửa test khóa cũ tối đa trong phạm vi pre-approved (a) fixture/setup và (b) `FR-014` supersede kèm ghi lý do `"superseded by BE-REQ-204 FR-014"` vào `.claude/locked-tests.txt`.

---

## 3. Functional Requirements (Cú pháp EARS / GEARS)

- **FR-001 [Deprecated Endpoint — `POST /api/v1/maintenance/tickets/{id}/materials` → `410 Gone`]**:
  WHEN caller có JWT hợp lệ gọi `POST /api/v1/maintenance/tickets/{id}/materials` (và khi gọi trực tiếp `LogMaterialAsync`), THE `OperationsService` SHALL không ghi bản ghi `MaterialLogs` mới và trả **`410 Gone`** (`ErrorCode = "ENDPOINT_GONE"`), đồng thời giữ nguyên dữ liệu bảng `MaterialLogs` và tiếp tục trả `materialLogs` chỉ đọc trong `GET /maintenance/tickets` và `GET /maintenance/tickets/{id}`. *(Supersede `BE-REQ-005 FR-014` phần vật tư)*.

- **FR-002 [Create — `POST /api/v1/maintenance/tickets` & Auto-fill `MissionId`/`ProjectId`]**:
  WHEN `Manager` (trong vùng của anomaly) hoặc `SystemAdmin` gọi `POST /api/v1/maintenance/tickets`, THE `OperationsService` SHALL:
  - Xác thực `anomaly` tồn tại (`404` nếu không thấy) và có `ValidationStatus == "Confirmed"` (`400 ANOMALY_NOT_CONFIRMED` nếu đang `Pending`/`InReview`/`Rejected`/`Resolved`).
  - Xác thực `anomaly` chưa có phiếu nào khác ngoài `Closed`/`Cancelled` (`409 TICKET_ALREADY_OPEN` nếu đang có `Open`/`Assigned`/`InProgress`/`PendingVerification`).
  - Tự động điền `MissionId` (nullable) từ `anomaly.Media?.MissionId` và `ProjectId` (nullable) từ `anomaly.Media?.Mission?.ProjectId` (đồng bộ cả khi `AIInspectionService` tự sinh phiếu lúc duyệt `Confirmed`).
  - Cho phép `TechnicianId` nullable: nếu truyền `TechnicianId` hợp lệ cùng vùng và Active → tạo phiếu `Assigned`; nếu null/`Guid.Empty` → tạo phiếu `Open` (`TechnicianId = null`, `AssignedAt = null`).

- **FR-003 [State — Bất biến `ActualStartedAt` (`StartedAt`) & Schema V3]**:
  WHEN phiếu chuyển sang `InProgress` từ `Open`/`Assigned`, THE `OperationsService` SHALL chỉ gán `StartedAt = DateTime.UtcNow` khi `StartedAt == null`, và **không** ghi đè `StartedAt` khi phiếu quay lại `InProgress` qua rework hay bất kỳ lần chuyển trạng thái sau đó. Đồng thời expose `actualStartedAt` (giá trị `StartedAt`) trên `MaintenanceTicketDto`.

- **FR-004 [Submit — `InProgress → PendingVerification` & UploadProof `ProofType`]**:
  WHEN **chính Technician được giao** (`D-07`: `SystemAdmin`/`Manager`/người khác → `403 TICKET_WORK_REQUIRES_TECHNICIAN`) chuyển phiếu từ `InProgress` sang `PendingVerification` qua `PUT /api/v1/maintenance/tickets/{id}/status`, THE `OperationsService` SHALL kiểm tra đủ toàn bộ điều kiện trước khi lưu:
  - Có ít nhất 1 `MaintenanceProof` chưa xóa với `ProofType = "Before"` **VÀ** ít nhất 1 `MaintenanceProof` chưa xóa với `ProofType = "After"` *(loại bỏ fallback `hasDefectImage`, supersede `FR-014`)*. Thiếu trả `400 REPAIR_PROOF_BEFORE_AFTER_REQUIRED`. *(Đồng thời sửa `UploadProofAsync` để trả đúng `ProofType` trên `MaintenanceProofDto`)*.
  - `RootCause` sau `Trim()` dài `10..2000` ký tự (`400 ROOT_CAUSE_REQUIRED` / `INVALID_ROOT_CAUSE_LENGTH`).
  - `CorrectiveAction` sau `Trim()` dài `10..2000` ký tự (`400 CORRECTIVE_ACTION_REQUIRED` / `INVALID_CORRECTIVE_ACTION_LENGTH`).
  - `ExecutionMethod` là `"PowerCut"` hoặc `"Hotline"` (`400 INVALID_EXECUTION_METHOD`, lưu dạng chuẩn `"PowerCut"` | `"Hotline"`).
  - `ActualCompletedAt` bắt buộc có giá trị UTC hợp lệ thỏa `ActualCompletedAt >= StartedAt` (nếu `StartedAt != null`) và `ActualCompletedAt <= DateTime.UtcNow` (`400 ACTUAL_COMPLETED_AT_REQUIRED` / `INVALID_ACTUAL_COMPLETED_AT`).
  - Nếu có bản ghi rework gần nhất đang chờ (`ResubmittedAt == null`), cập nhật `ResubmittedAt = DateTime.UtcNow`.

- **FR-005 [Close — `PendingVerification → Closed` & `VerificationNotes`]**:
  WHEN `Manager` (trong vùng) hoặc `SystemAdmin` nghiệm thu đóng phiếu qua `PUT /api/v1/maintenance/tickets/{id}/close` hoặc `PUT /api/v1/maintenance/tickets/{id}/status` (`Closed`), THE `OperationsService` SHALL bắt buộc `VerificationNotes` khác rỗng (`1..2000` ký tự sau `Trim()`, thiếu trả `400 VERIFICATION_NOTES_REQUIRED`), lưu `VerificationNotes`, đặt `Status = Closed`, `ResolvedAt = DateTime.UtcNow`, và cập nhật `DetectedAnomaly.ValidationStatus = "Resolved"`.

- **FR-006 [Rework — `PendingVerification → InProgress` & Bảng `MaintenanceTicketReworks`]**:
  WHEN `Manager` (trong vùng) hoặc `SystemAdmin` trả phiếu từ `PendingVerification` về `InProgress` qua `PUT /api/v1/maintenance/tickets/{id}/status`, THE `OperationsService` SHALL bắt buộc `reworkReason` (nhận `ReworkReason` hoặc fallback `Reason`, `1..2000` ký tự sau `Trim()`, thiếu trả `400 REWORK_REASON_REQUIRED`), giữ nguyên `StartedAt`, thêm 1 dòng vào bảng `MaintenanceTicketReworks` (`TicketId`, `ReworkNumber` tăng dần theo phiếu bắt đầu từ `1`, `Reason`, `RequestedById`, `RequestedAt`, `ResubmittedAt = null`), gửi thông báo cho Technician và trả `reworks[]` trong `MaintenanceTicketDto`.

- **FR-007 [Cancel & Error Handling — Bảo toàn `DetectedAnomaly`, RBAC & Pagination]**:
  WHEN `Manager` (trong vùng) hoặc `SystemAdmin` hủy phiếu (`Open | Assigned → Cancelled`) qua `PUT /api/v1/maintenance/tickets/{id}/status`, THE `OperationsService` SHALL bắt buộc `cancelReason` (nhận `CancelReason` hoặc `Reason`, `1..500` ký tự, thiếu trả `400 CANCEL_REASON_REQUIRED`), chuyển phiếu sang `Cancelled`, và **tuyệt đối không** sửa hay xóa `DetectedAnomaly` (vẫn giữ `ValidationStatus = "Confirmed"` để tạo phiếu mới qua `POST /maintenance/tickets`). Mọi request lỗi trả đúng HTTP status `400/401/403/404/409/410` theo chuẩn `ApiResponse` `camelCase`, các action `MaintenanceTicketController` khai báo đủ `[ProducesResponseType]`. `GET /maintenance/tickets` hỗ trợ `page`/`pageSize` 1-based (giữ alias `pageIndex`), mặc định `CreatedAt DESC, Id DESC`.

---

## 4. Quyết định tạm — chờ Human Owner xác nhận

1. **Giữ tương thích ngược `pageIndex` trên `GET /maintenance/tickets`**: Thêm tham số query optional `page` (1-based) ưu tiên hơn `pageIndex` (0-based, mặc định khi không gửi `page`) và trả cả `page` + `pageIndex` trong `PagedTicketsDto` để không gãy client/test cũ trong lúc FE chuyển sang `page` (`HANDOFF.md` `D-04`).
2. **Độ dài `VerificationNotes` & `ReworkReason`**: Áp giới hạn `1..2000` ký tự sau `Trim()` (chống spam/null và cho phép lý do ngắn gọn thực tế như `"Ảnh sau sửa bị mờ"`).
3. **`TechnicianId` optional khi tạo phiếu (`POST /maintenance/tickets`)**: Cho phép `TechnicianId = null` (tạo phiếu `Open`) hoặc truyền `TechnicianId` hợp lệ trong vùng (tạo phiếu `Assigned`), thuận tiện cho cả luồng tạo lại phiếu sau hủy lẫn tạo + giao ngay.
4. **Cột vật lý `StartedAt` làm `ActualStartedAt`**: Giữ tên cột DB `StartedAt` như `V3_CONFLICT_REPORT.md` §3 và trả cả `startedAt` + `actualStartedAt` trên `MaintenanceTicketDto` để tránh breaking migration/query.
