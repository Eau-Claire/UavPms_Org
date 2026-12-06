# [BE-REQ-202] Tầng Dự án (`InspectionProject`), Giữ/Nhả Cột & Snapshot `MissionSpans`

- **Req ID**: `BE-REQ-202` *(bất biến, không tái sử dụng)*
- **Status**: `FROZEN` *(Human Owner chốt Q1=A, Q2=A, Q3=A & duyệt `FROZEN` ngày 2026-12-06)*
- **Risk Tier**: `Tier 1 (Schema/Migration + State machine + RBAC)`
- **Owner (BA/PO)**: `Human Owner`
- **Named Approver (Judge / Human Owner)**: `Independent Judge + Human Owner`
- **Human-Approval-Required Zones Touched**: `Production Migration` *(chỉ trong `OperationsService`, apply qua GitHub Actions theo `C-03`; không chạm `IdentityService` hay `.github/workflows/**`)*
- **Related Specs**:
  - Kế thừa nền tài sản lưới 110kV `TransmissionLine → Tower & Span` từ [`specs/BE-REQ-201-tower-span/spec.md`](../BE-REQ-201-tower-span/spec.md).
  - Bổ sung thực thi khóa targets sau Dispatch (`PUT /missions/{id}/towers` → `409 MISSION_LOCKED_AFTER_DISPATCH`) khớp [`specs/BE-REQ-005-final-rc/spec.md`](../BE-REQ-005-final-rc/spec.md) (`FR-006`) theo quyết định `Q3 = A` (không sửa file spec `BE-REQ-005`).
  - Human Owner **đã duyệt (`Q2 = A`)** cập nhật tối thiểu fixture/payload MF01 trong các test đã khóa (`Be101ApiFactory.cs`, `Be101AuditFixTests.cs`, `Be101AuditFixR2Tests.cs`) và các test MF01 chưa khóa ở pha `TEST`: **chỉ** seed 1 `InspectionProject` `Active` cùng vùng + truyền `projectId`, giữ nguyên 100% assertion cũ, ghi lý do từng file vào `.claude/locked-tests.txt`.

---

## 1. Problem & Goal (What & Why)

Đặc tả phần 2 phạm vi V3 theo [`docs/MASTER_SYSTEM_SPEC.md`](../../docs/MASTER_SYSTEM_SPEC.md) (Luồng 2 mục 3 & Luồng 3 `[V3]`) và [`docs/v3/V3_CONFLICT_REPORT.md`](../../docs/v3/V3_CONFLICT_REPORT.md) (§2.2, §3 `BE-REQ-202`):
- **Service đích**: `Services/OperationsService` (chủ sở hữu nghiệp vụ, REST API, EF Core Migration) + `Shared/UavPms.Shared.Contracts` (`ConflictErrorCodes`) + `UavPms.ApiGateway` (`ocelot.json`, `ocelot.Development.json` thêm `/projects*`).
- **Mục tiêu đo được**:
  1. Bổ sung thực thể `InspectionProject` (`Draft | Active | Completed | Cancelled`) làm cấp cha của MF01 (`PreMissionAssessment`) → `Mission`. Chỉ `SystemAdmin` và `Manager` trong vùng quản lý trực tiếp được truy cập `/projects*`; 3 role thực thi (`Inspector`, `Analyst`, `Technician`) nhận `403` trên `/projects*` và chỉ nhận `projectId`, `projectCode`, `projectName` read-only trên DTO MF01/Mission.
  2. Quản lý phạm vi Dự án gồm 1 hoặc nhiều tuyến (`TransmissionLine`) / đoạn cột (`Tower`) trong cùng `Region`; `Active` vẫn cho phép thêm cột và chỉ cho phép bỏ cột khi cột đó chưa có kết quả kiểm tra (`IsInspected == false`, chưa có `InspectionMedia`/`DetectedAnomaly` gắn cột trong Dự án) và không nằm trong MF01/Mission đang hiệu lực.
  3. Ràng buộc MF01 (`PreMissionAssessment`) V3 bắt buộc gắn `projectId` của Dự án `Active` (`uuid NULL` trên DB cho dữ liệu legacy); khung ngày MF01 và Mission phải nằm trong khung ngày Dự án (`[StartDate, EndDate]`, cho phép gia hạn `EndDate` Dự án) và toàn bộ cột phải thuộc phạm vi Dự án.
  4. Thực thi quy tắc giữ/nhả cột cấp Dự án và snapshot `MissionSpans`: Mission `Draft` không giữ cột; khi `Dispatch` (`POST /missions/{id}/dispatch` hoặc `create-mission` với `saveAsDraft = false`), kiểm tra cột mục tiêu có đang bị Mission đã điều phối khác trong **cùng Dự án** giữ không (khác Dự án cho phép trùng), lưu snapshot bất biến `MissionSpans` (gồm mọi `Span` active kề các cột mục tiêu), và khóa `PUT /missions/{id}/towers` sau `Dispatch` (`Q3 = A`); `Completed` / `Cancelled` nhả cột; cột `Skipped` quay lại danh sách bay bù của Dự án.
  5. Tính tiến độ Dự án (`inspectedTowerCount / totalScopeTowerCount`), cung cấp danh sách bay bù (`GET /projects/{id}/makeup-towers`), chặn `409 Conflict` khi đóng/hủy Dự án còn Mission đã điều phối chưa kết thúc (**cấm tự động hủy dây chuyền**), và bắt buộc `earlyCloseReason` khi đóng Dự án với tiến độ `< 100%`.

---

## 2. Hard Constraints (`HC-xx` — Bất biến, Vi phạm = Fail)

- **HC-01 (`C-01` Local-Only GIS)**: `MissionSpans.SnapshotGeom` lưu geometry PostGIS `LineString` hệ quy chiếu WGS84 (`SRID = 4326`) tương thích Local-only GIS (`MapLibre` + `/maps/evnspc-south-z12.pmtiles` + local schematic fallback). Cấm gọi map/geocoding API ngoài từ BE.
- **HC-02 (`C-02` 5 Role & Geographic Scope)**: Đúng 5 role chuẩn (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`); multi-role = hợp quyền; cấm role mới. `SystemAdmin` toàn quyền và bỏ qua `UserGeographicScopes`. Toàn bộ nhóm `/projects*` chỉ cho `SystemAdmin` và `Manager` trong vùng trực tiếp (**không kế thừa vùng con**, đẩy lọc xuống SQL `IQueryable`); 3 role thực thi nhận `403`. Quyền và vùng luôn kiểm từ JWT đã xác thực tại server.
- **HC-03 (`C-03` Migration Ownership, Zero Fake & Bảo mật)**: Chỉ `OperationsService` sở hữu EF Core migration (apply qua GitHub Actions; cấm chạy tay `SQL DROP`). Zero mock/fake data; cấm log JWT/PII/tọa độ thô vào log hoặc artifact; không đụng `IdentityService`; cấm `DroneHandover` mới, `MockAiWorker`, ghi `DroneTelemetry`.
- **HC-04 (`C-04` & `C-05` Hợp đồng API, Envelope, Pagination, Ordering, UTC & Cấm `"N/A"`)**: 1 JSON envelope `ApiResponse` `camelCase` (`{ success, message, data, errors, errorCode }`); phân trang `page`/`pageSize` 1-based (`page >= 1`, `1 <= pageSize <= 100`, cấm `pageIndex`); danh sách mặc định `OrderByDescending(CreatedAt), Id DESC`; DB lưu 100% `UTC` (`Z`); mọi action controller mới/sửa có đủ `[ProducesResponseType]` `200/400/401/403/404/(409)`; cấm `"N/A"` trong API response.
- **HC-05 (`C-06` & `C-07` Code tuyến tính & Locked TDD Gate 5)**: Tái sử dụng `UserRoles`, `ConflictErrorCodes` (`Shared/UavPms.Shared.Contracts`), `GeographicAccessFilter`, `RegionScope`, `RegionScopeAuthorizer`, `PaginationRules`, `DbConstraintErrors`; luồng `if/return` tối đa 2 cấp lồng, comment ngắn tiếng Việt giải thích *TẠI SAO*, kết thúc batch code bằng "Tóm tắt luồng để bảo vệ code". Tier 1 bắt buộc `RED → LOCK (.claude/locked-tests.txt) → GREEN`; cấm sửa `specs/`, `constitution.md`, hay test đã khóa ở pha `CODE`.

---

## 3. Functional Requirements (Cú pháp EARS / GEARS)

> **Quy tắc**: Mọi yêu cầu gắn mã `FR-xxx` theo 4 mẫu EARS chuẩn để ánh xạ 1–1 sang Gate 5 `acceptance.md`.

- **FR-001 [Event — CRUD & Gia hạn Dự án (`GET|POST|PUT /api/v1/projects*`)]**:
  WHEN `SystemAdmin` hoặc `Manager` (có `RegionId` trong `UserGeographicScopes` trực tiếp) gọi `POST /api/v1/projects`, `PUT /api/v1/projects/{id}`, `GET /api/v1/projects`, hoặc `GET /api/v1/projects/{id}`, THE `OperationsService` SHALL:
  - Tạo mới Dự án ở trạng thái `Draft` với `ProjectCode` duy nhất (case-insensitive trên bản ghi `!IsDeleted` → trùng trả `409 DUPLICATE_PROJECT_CODE`), `RegionId` tồn tại (`!IsDeleted` → không tồn tại trả `404`), `StartDate < EndDate` (UTC → sai trả `400 INVALID_PROJECT_DATES`), và lưu danh sách cột phạm vi ban đầu (nếu truyền `transmissionLineIds` / `towerIds` theo luật `FR-002`).
  - Lọc `GET /projects` theo `UserGeographicScopes` trực tiếp qua `IQueryable` (mặc định `CreatedAt DESC, Id DESC`, hỗ trợ `page`, `pageSize`, `regionId`, `status`, `search`); `GET /projects/{id}` ngoài vùng của `Manager` trả **`404 NOT_FOUND`**, kèm tiến độ (`inspectedTowerCount`, `totalScopeTowerCount`, `progressPercent`) và danh sách cột phạm vi.
  - Khi `PUT /projects/{id}` ở trạng thái `Draft` hoặc `Active`: cho phép cập nhật `name`, `description`, và **gia hạn `EndDate`** (hoặc sửa `StartDate`/`EndDate` miễn `StartDate < EndDate`). Nếu thu hẹp `[StartDate, EndDate]` làm bất kỳ MF01 hiệu lực (`Evaluating | Ready | NotReady`) hoặc Mission chưa kết thúc (`NOT IN (Completed, Cancelled)`) thuộc Dự án bị vượt khung ngày → từ chối **`409 PROJECT_DATE_RANGE_CONFLICT`**. Cấm đổi `RegionId` khi Dự án không còn `Draft` hoặc đã có cột phạm vi / MF01 / Mission (`409 PROJECT_REGION_LOCKED`). Cấm `PUT` khi Dự án đã `Completed` hoặc `Cancelled` (`409 INVALID_PROJECT_STATE`).

- **FR-002 [Event — Quản lý phạm vi cột Dự án (`PUT /api/v1/projects/{id}/towers`)]**:
  WHEN `SystemAdmin` hoặc `Manager` (trong vùng) gọi `PUT /api/v1/projects/{id}/towers` với `transmissionLineIds[]` và/hoặc `towerIds[]`, THE `OperationsService` SHALL:
  - Chuẩn hóa tập cột mục tiêu mới bằng cách hợp toàn bộ cột `!IsDeleted && IsActive` thuộc các `transmissionLineIds[]` với `towerIds[]` (khử trùng lặp; không cho tập rỗng → `400 PROJECT_SCOPE_REQUIRED`).
  - Xác thực mọi cột & tuyến đều tồn tại, `!IsDeleted`, `IsActive == true` (`400 PROJECT_TOWER_INACTIVE`), và có `RegionId == Project.RegionId` (`400 PROJECT_TOWER_REGION_MISMATCH`).
  - Từ chối `409 INVALID_PROJECT_STATE` nếu Dự án đang ở `Completed` hoặc `Cancelled`.
  - Khi Dự án ở `Draft` hoặc `Active`: cho phép thêm các cột hợp lệ mới vào `InspectionProjectTowers`; đối với mỗi cột bị loại bỏ khỏi phạm vi hiện tại, chỉ cho phép bỏ khi (`Q1 = A`):
    1. Cột **chưa có kết quả kiểm tra** trong Dự án: `InspectionProjectTower.IsInspected == false`, không có `MissionTarget` của cột thuộc Mission `Completed` của Dự án có `InspectionStatus == Inspected`, và **không có `InspectionMedia` hoặc `DetectedAnomaly` (`!IsDeleted`) gắn cột đó trong bất kỳ Mission nào của Dự án** (vi phạm trả **`409 TOWER_HAS_INSPECTION_RESULT`**); **VÀ**
    2. Cột **không nằm trong bất kỳ MF01 hiệu lực (`Evaluating | Ready | NotReady`) hay Mission chưa kết thúc (`NOT IN (Completed, Cancelled)`) nào thuộc Dự án** (vi phạm trả **`409 TOWER_IN_ACTIVE_ASSESSMENT_OR_MISSION`**).

- **FR-003 [State — Kích hoạt Dự án (`POST /api/v1/projects/{id}/activate`)]**:
  WHILE `InspectionProject.Status == Draft`, WHEN `SystemAdmin` hoặc `Manager` (trong vùng) gọi `POST /api/v1/projects/{id}/activate`, THE `OperationsService` SHALL xác thực Dự án có ít nhất 1 cột hợp lệ trong `InspectionProjectTowers` (`!IsDeleted`, thiếu trả `400 PROJECT_SCOPE_REQUIRED`) và `StartDate < EndDate`, chuyển `Status = Active`, tăng `Version`, ghi `AuditLogs`, và trả `200 OK` kèm `InspectionProjectDto`. Nếu `Status != Draft`, trả **`409 INVALID_PROJECT_STATE`**.

- **FR-004 [Event — Ràng buộc MF01 & Tạo Mission theo Dự án (`Q2 = A`)]**:
  WHEN `SystemAdmin` hoặc `Manager` (trong vùng) gọi `POST /api/v1/pre-mission-assessments`, `POST /api/v1/pre-mission-assessments/{id}/re-evaluate`, hoặc `POST /api/v1/pre-mission-assessments/{id}/create-mission` *(route chuẩn duy nhất, cấm dùng/mở rộng `W-05` `consume` / `mark-completed`)*, THE `OperationsService` SHALL:
  - Trên `POST /api/v1/pre-mission-assessments` V3, **bắt buộc** truyền `projectId` hợp lệ (thiếu hoặc `Guid.Empty` trả **`400 PROJECT_REQUIRED`**; DB giữ `PreMissionAssessments.ProjectId` và `Missions.ProjectId` `uuid NULL` cho dữ liệu legacy).
  - Xác thực `Project` tồn tại (`!IsDeleted`, không thấy trả `404`), và có **`Project.Status == Active`** (`Draft`/`Completed`/`Cancelled` → trả **`409 PROJECT_NOT_ACTIVE`**).
  - Xác thực `Assessment.RegionId == Project.RegionId` (`400 ASSESSMENT_PROJECT_REGION_MISMATCH`).
  - Xác thực khung ngày `[PlannedStart, PlannedEnd]` nằm gọn trong `[Project.StartDate, Project.EndDate]` (`PlannedStart >= Project.StartDate && PlannedEnd <= Project.EndDate`, vi phạm trả **`400 ASSESSMENT_OUTSIDE_PROJECT_DATES`**).
  - Xác thực toàn bộ `TowerIds` của MF01 nằm trong tập `InspectionProjectTowers` (`!IsDeleted`) hiện tại của Dự án (`400 TOWER_OUTSIDE_PROJECT_SCOPE`).
  - Khi `create-mission`: gán `Mission.ProjectId = assessment.ProjectId` và kiểm lại trạng thái `Project.Status == Active` + khung ngày + phạm vi cột trước khi lưu (nếu `assessment.ProjectId` khác `null`).

- **FR-005 [Event — Giữ & Nhả cột theo Dự án tại `Dispatch` & Khóa Targets (`Q3 = A`)]**:
  WHEN một Mission thuộc Dự án được tạo nháp (`create-mission` với `saveAsDraft = true`), cập nhật cột (`PUT /api/v1/missions/{id}/towers`), hoặc điều phối (`POST /api/v1/missions/{id}/dispatch` hoặc `create-mission` với `saveAsDraft = false`), THE `OperationsService` SHALL:
  - **Mission `Draft` không giữ cột**: nhiều Mission `Draft` trong cùng một Dự án được phép chứa cùng cột trong `MissionTargets`.
  - **Khóa targets sau Dispatch (`Q3 = A` / `BE-REQ-005 FR-006`)**: `PUT /api/v1/missions/{id}/towers` chỉ cho phép khi `Mission.Status == Draft` (sau `RequirePreExecution` cho `InProgress`/`Completed`/`Cancelled`/`StartedAt != null` trả `409 MISSION_IMMUTABLE_AFTER_START`; mọi trạng thái đã điều phối khác `PendingAcceptance | Postponed | Confirmed | Ready | Suspended` trả **`409 MISSION_LOCKED_AFTER_DISPATCH`**).
  - **Giữ cột khi `Dispatch`**: tại thời điểm chuyển từ `Draft` (hoặc tạo thẳng) sang `PendingAcceptance`, kiểm tra trên toàn bộ DB (không lọc theo scope người gọi) các cột mục tiêu của Mission (`MissionTargets`). Nếu tồn tại bất kỳ cột nào đang thuộc `MissionTargets` của một Mission khác **cùng `ProjectId`** (`m.Id != currentMissionId && m.ProjectId == currentProjectId && !m.IsDeleted`) ở trạng thái đã điều phối chưa kết thúc (`m.Status NOT IN (Draft, Completed, Cancelled)`), từ chối với **`409 Conflict` (`errorCode = "TOWER_LOCKED_IN_PROJECT"`)** kèm danh sách mã cột bị giữ.
  - **Khác Dự án cho phép trùng**: hai Mission thuộc 2 `ProjectId` khác nhau không bị chặn khi chứa cùng một cột.
  - **Nhả cột khi kết thúc/hủy**: khi Mission chuyển `Completed` (`POST /missions/{id}/complete`) hoặc `Cancelled` (`POST /missions/{id}/cancel`), các cột trong `MissionTargets` không còn bị Mission đó giữ; Mission khác cùng Dự án có thể dispatch cho cột chưa hoàn tất / `Skipped`.

- **FR-006 [Event — Snapshot `MissionSpans` lúc `Dispatch`]**:
  WHEN một Mission được điều phối (`POST /api/v1/missions/{id}/dispatch` hoặc `POST /api/v1/pre-mission-assessments/{id}/create-mission` với `saveAsDraft = false`), THE `OperationsService` SHALL truy vấn toàn bộ `Spans` đang active (`IsActive == true && !IsDeleted`) liền kề với bất kỳ cột nào trong `MissionTargets` của Mission (`FromTowerId IN targetTowerIds || ToTowerId IN targetTowerIds`) và lưu thành bản ghi bất biến trong `MissionSpans` (`MissionId`, `SpanId`, `SnapshotGeom` copy geometry `LineString` SRID `4326`, `SpanCodeSnapshot`, `SequenceOrder`). `GET /api/v1/missions/{id}` SHALL trả danh sách `spans[]` đọc từ `MissionSpans`, bảo toàn nguyên vẹn ngay cả khi `Span` gốc về sau đổi tọa độ hoặc `IsActive = false`.

- **FR-007 [Event — Tiến độ Dự án & Danh sách Bay bù (`GET /api/v1/projects/{id}/makeup-towers`, `Q1 = A`)]**:
  WHEN `SystemAdmin` hoặc `Manager` (trong vùng) xem chi tiết Dự án (`GET /projects/{id}`) hoặc danh sách bay bù (`GET /projects/{id}/makeup-towers`), hoặc khi `POST /api/v1/missions/{id}/complete` hoàn tất Mission thuộc Dự án, THE `OperationsService` SHALL:
  - Tính cột **"đã xác nhận kiểm tra"** theo `Q1 = A`: cột `T` thuộc Dự án `P` được xác nhận kiểm tra khi tồn tại `MissionTarget` của `T` thuộc `Mission` của `P` có **`Mission.Status == Completed && MissionTarget.InspectionStatus == Inspected`**. Khi `MissionLifecycleService.CompleteAsync` hoàn tất, đồng bộ `InspectionProjectTowers.IsInspected = true` & `LastConfirmedAt = mission.EndedAt ?? DateTime.UtcNow` cho các cột đạt `Inspected` trong Mission đó (không phụ thuộc `BE-REQ-205`).
  - Tính tiến độ Dự án = `inspectedTowerCount / totalScopeTowerCount` (`progressPercent = totalScopeTowerCount == 0 ? 0 : Math.Round(inspectedTowerCount * 100.0 / totalScopeTowerCount, 2)`).
  - `GET /projects/{id}/makeup-towers` (phân trang `page`/`pageSize` 1-based, mặc định `OrderByDescending(CreatedAt), Id DESC`) trả các cột thuộc phạm vi hiện tại của Dự án (`InspectionProjectTowers`) **chưa được xác nhận kiểm tra (`!IsInspected`)** và **không đang bị Mission đã điều phối (`NOT IN (Draft, Completed, Cancelled)`) nào của Dự án giữ**, kèm trạng thái lần gần nhất (`Pending` / `Skipped`), `lastSkippedReason`, `lastSkippedMissionCode`, `lastSkippedAt` nếu cột từng bị đánh dấu `Skipped` trong các Mission đã kết thúc của Dự án.

- **FR-008 [State — Đóng & Hủy Dự án (`POST /api/v1/projects/{id}/complete`, `POST /api/v1/projects/{id}/cancel`)]**:
  WHEN `SystemAdmin` hoặc `Manager` (trong vùng) gọi `POST /api/v1/projects/{id}/complete` hoặc `POST /api/v1/projects/{id}/cancel`, THE `OperationsService` SHALL:
  - `complete`: chỉ cho phép từ `Active` (`409 INVALID_PROJECT_STATE` nếu là `Draft`/`Completed`/`Cancelled`).
  - `cancel`: chỉ cho phép từ `Draft` hoặc `Active` (`409 INVALID_PROJECT_STATE` nếu đã `Completed`/`Cancelled`).
  - Kiểm tra trên toàn bộ DB: nếu còn bất kỳ Mission nào thuộc Dự án (`Mission.ProjectId == id && !IsDeleted`) ở trạng thái đã điều phối chưa kết thúc (`Status NOT IN (Draft, Completed, Cancelled)`), từ chối ngay với **`409 Conflict` (`errorCode = "PROJECT_HAS_ACTIVE_MISSIONS"`)** — **tuyệt đối không tự động hủy dây chuyền các Mission con**.
  - Khi `complete` và `inspectedTowerCount < totalScopeTowerCount` (tiến độ `< 100%`), bắt buộc body chứa `earlyCloseReason` (sau `Trim()` dài `10..500` ký tự; thiếu/không hợp lệ trả **`400 EARLY_CLOSE_REASON_REQUIRED`**). Khi đạt `100%`, `earlyCloseReason` tùy chọn. Lưu `ClosedAt = DateTime.UtcNow`, `ClosedById = currentUserId`, ghi `AuditLogs`.

- **FR-009 [Event — Thông tin Dự án Read-Only trên DTO MF01 & Mission]**:
  WHEN bất kỳ người dùng hợp lệ nào trong 5 role (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`) gọi `GET /api/v1/pre-mission-assessments`, `GET /api/v1/pre-mission-assessments/{id}`, `GET /api/v1/missions`, `GET /api/v1/missions/{id}`, `GET /api/v1/missions/my`, `GET /api/v1/missions/{id}/draft`, hoặc `PUT /api/v1/missions/{id}`, THE `OperationsService` SHALL trả kèm `projectId` (`Guid?`), `projectCode` (`string?`), và `projectName` (`string?`) ở dạng read-only trên DTO (`PreMissionAssessmentDto`, `MissionDto`, `DraftMissionDto`) theo đúng dữ liệu `InspectionProjects` liên kết (null với bản ghi legacy chưa có Project), không cần quyền đọc `/projects*`.

- **FR-010 [Error — RBAC, Cross-Region, Validation & Mã lỗi chuẩn]**:
  IF request thiếu/sai JWT, sai role, sai vùng, đọc ID ngoài vùng, vi phạm trạng thái/ràng buộc giữ cột, hoặc sai đầu vào, THEN THE `OperationsService` SHALL không ghi DB và trả đúng HTTP status + `ApiResponse` chuẩn theo bảng §4.5 (`401 UNAUTHORIZED`; `403 FORBIDDEN` khi 3 role thực thi gọi `/projects*` hoặc `Manager` ghi ngoài vùng `REGION_OUTSIDE_MANAGER_SCOPE`; `404 NOT_FOUND` khi ID không tồn tại hoặc `Manager` đọc `/projects/{id}` ngoài vùng; `409` cho xung đột; `400` cho validation).

---

## 4. API / DB / SignalR / File Targets Contract

### 4.1. Target Files (cho pha `CODE`)
- `Services/OperationsService/UavPms.OperationsService.Domain/`:
  - `Enums/InspectionProjectStatus.cs` *(mới: `Draft`, `Active`, `Completed`, `Cancelled`)*
  - `Entities/InspectionProject.cs` *(mới: `InspectionProject`, `InspectionProjectTower`)*
  - `Entities/MissionSpan.cs` *(mới)*
  - `Entities/PreMissionAssessment.cs` *(thêm `Guid? ProjectId`, `virtual InspectionProject? Project`)*
  - `Entities/Mission.cs` *(thêm `Guid? ProjectId`, `virtual InspectionProject? Project`, `ICollection<MissionSpan> MissionSpans`)*
- `Services/OperationsService/UavPms.OperationsService.Application/`:
  - `Features/Projects/` *(mới: `ProjectRules.cs`, DTOs, Commands `Create/Update/UpdateTowers/Activate/Complete/Cancel`, Queries `List/GetById/GetMakeupTowers`)*
  - `Features/Assessments/{DTOs/AssessmentDtos.cs, AssessmentMappingExtensions.cs}` *(thêm `ProjectId`, `ProjectCode`, `ProjectName`)*
  - `Features/Missions/{DTOs/MissionDto.cs, Queries/GetMissionDetails/, Queries/ListMissions/, Queries/GetMyMissions/, Commands/UpdateMission/}` *(thêm `ProjectId`, `ProjectCode`, `ProjectName`, `MissionSpanDto[] Spans`)*
- `Services/OperationsService/UavPms.OperationsService.Infrastructure/`:
  - `Persistence/ApplicationDbContext.cs`, `Persistence/Configurations/UavPmsConfigurations.cs`, `Persistence/Configurations/ErdColumnLengths.cs`, `Persistence/DbConstraintErrors.cs`
  - `Authorization/GeographicAccessFilter.cs` *(thêm `ApplyToProjects`)*
  - `Services/PreMissionAssessmentService.cs` *(ràng buộc Project `Active`/ngày/cột; giữ cột & snapshot `MissionSpans` tại `create-mission` + `DispatchDraftMissionAsync`)*
  - `Services/MissionLifecycleService.cs` *(nhả cột / đồng bộ `IsInspected` lúc `CompleteAsync`; khóa `ConfirmAssetsAsync` sau `Draft` theo `Q3=A`)*
  - `Repositories/MissionRepository.cs` *(include `Project`, `MissionSpans.Span`)*
  - `Migrations/<timestamp>_AddInspectionProjectsAndMissionSpans.cs` *(chỉ `OperationsService`)*
- `Services/OperationsService/UavPms.OperationsService.API/Controllers/`:
  - `InspectionProjectController.cs` *(mới: `/api/v{version:apiVersion}/projects`)*
  - `PreMissionAssessmentV2Controller.cs` *(truyền `request.ProjectId` vào `CreateAsync`)*
  - `MissionController.cs` *(mở rộng `DispatchDraft` khi cần)*
- `Shared/UavPms.Shared.Contracts/Constants/ConflictErrorCodes.cs`:
  - Bổ sung `DuplicateProjectCode`, `ProjectNotActive`, `ProjectHasActiveMissions`, `ProjectDateRangeConflict`, `ProjectRegionLocked`, `InvalidProjectState`, `TowerLockedInProject`, `TowerHasInspectionResult`, `TowerInActiveAssessmentOrMission`, `MissionLockedAfterDispatch`.
- `UavPms.ApiGateway/`:
  - `ocelot.json` và `ocelot.Development.json`: thêm route `/api/v{version}/projects` và `/api/v{version}/projects/{everything}` → `operationsservice` (`localhost:5102` trong dev).

### 4.2. Contract Check chống dư API (đối chiếu `docs/contracts/api-index.md`)

> Tất cả route mở rộng đều bám route chuẩn trong `docs/contracts/api-index.md`, **tuyệt đối không** dùng hoặc mở rộng nhóm cảnh báo `W-05` (`consume` / `mark-completed`).

| Loại | Method | Path (`/api/v1/...`) | Tham chiếu `api-index.md` | Mục đích & Tham số chính |
|---|---|---|---|---|
| Mới | `GET` | `/projects` | *chưa có* | Danh sách Dự án theo vùng (`page`, `pageSize`, `regionId`, `status`, `search`; mặc định `CreatedAt DESC, Id DESC`) |
| Mới | `GET` | `/projects/{id}` | *chưa có* | Chi tiết Dự án + tiến độ + danh sách cột phạm vi |
| Mới | `POST` | `/projects` | *chưa có* | Tạo Dự án mới (`Draft`) |
| Mới | `PUT` | `/projects/{id}` | *chưa có* | Cập nhật Dự án / gia hạn `EndDate` |
| Mới | `PUT` | `/projects/{id}/towers` | *chưa có* | Cập nhật phạm vi cột Dự án (`transmissionLineIds[]`, `towerIds[]`) |
| Mới | `POST` | `/projects/{id}/activate` | *chưa có* | Kích hoạt Dự án (`Draft → Active`) |
| Mới | `POST` | `/projects/{id}/complete` | *chưa có* | Đóng Dự án (`Active → Completed`, yêu cầu `earlyCloseReason` nếu `< 100%`) |
| Mới | `POST` | `/projects/{id}/cancel` | *chưa có* | Hủy Dự án (`Draft|Active → Cancelled`, chặn `409` nếu còn mission đã điều phối chưa kết thúc) |
| Mới | `GET` | `/projects/{id}/makeup-towers` | *chưa có* | Danh sách cột chờ bay bù của Dự án (`page`, `pageSize`) |
| Mở rộng | `GET` | `/pre-mission-assessments` | Dòng 141 | Trả kèm `projectId`, `projectCode`, `projectName` read-only |
| Mở rộng | `POST` | `/pre-mission-assessments` | Dòng 142 | Bắt buộc `projectId`, kiểm `Active`, cùng vùng, khung ngày, phạm vi cột |
| Mở rộng | `GET` | `/pre-mission-assessments/{id}` | Dòng 143 | Trả kèm `projectId`, `projectCode`, `projectName` read-only |
| Mở rộng | `POST` | `/pre-mission-assessments/{id}/re-evaluate` | Dòng 150 | Kiểm lại khung ngày & phạm vi cột theo Project |
| Mở rộng | `POST` | `/pre-mission-assessments/{id}/create-mission` | Dòng 147 | Chuẩn duy nhất (thay `W-05`); kế thừa `ProjectId`; khi `saveAsDraft=false` giữ cột + snapshot `MissionSpans` |
| Mở rộng | `GET` | `/missions`, `/missions/{id}`, `/missions/my` | Dòng 84, 86, 128 | Trả `projectId`, `projectCode`, `projectName` read-only; `GET /missions/{id}` trả thêm `spans[]` từ `MissionSpans` |
| Mở rộng | `GET` | `/missions/{id}/draft` | Dòng 105 | Trả `projectId`, `projectCode`, `projectName` read-only |
| Mở rộng | `POST` | `/missions/{id}/dispatch` | Dòng 104 | Kiểm giữ cột trong cùng Project (`409 TOWER_LOCKED_IN_PROJECT`) + lưu snapshot `MissionSpans` |
| Mở rộng | `POST` | `/missions/{id}/complete`, `/missions/{id}/cancel` | Dòng 101, 97 | Giải phóng cột giữ; đồng bộ cột `Inspected` vào `InspectionProjectTowers` (`Q1 = A`) |
| Mở rộng | `PUT` | `/missions/{id}/towers` | Dòng 124 | Khóa targets sau Dispatch (`409 MISSION_LOCKED_AFTER_DISPATCH` khi `Status != Draft`, `Q3 = A`) |

### 4.3. DTO Changes Summary (`camelCase`)
- **`InspectionProjectDto` / `InspectionProjectDetailDto`**: `id`, `projectCode`, `name`, `description`, `regionId`, `regionName`, `managerId`, `managerName`, `status`, `startDate`, `endDate`, `earlyCloseReason`, `closedAt`, `closedById`, `totalScopeTowerCount`, `inspectedTowerCount`, `progressPercent`, `activeMissionCount`, `createdAt`, `updatedAt`, (+ `towers[]`, `missions[]` trên Detail).
- **`CreateInspectionProjectRequest` / `UpdateInspectionProjectRequest`**: `projectCode`, `name`, `description?`, `regionId`, `startDate`, `endDate`, (`transmissionLineIds?`, `towerIds?` ở Create).
- **`UpdateProjectTowersRequest`**: `transmissionLineIds?` (`Guid[]`), `towerIds?` (`Guid[]`).
- **`CompleteInspectionProjectRequest` / `CancelInspectionProjectRequest`**: `earlyCloseReason?` (bắt buộc `10..500` ký tự khi `< 100%`) / `reason?`.
- **`ProjectMakeupTowerDto`**: `towerId`, `towerCode`, `transmissionLineId`, `transmissionLineCode`, `sequenceOrder`, `towerType`, `lastStatus` (`Pending | Skipped`), `lastSkippedReason`, `lastSkippedMissionCode`, `lastSkippedAt`, `createdAt`.
- **`MissionSpanDto`**: `id`, `spanId`, `spanCode`, `sequenceOrder`, `geometry` (`{ type: "LineString", coordinates: [[lng1, lat1], [lng2, lat2]] }`).
- **`PreMissionAssessmentDto` / `MissionDto` / `DraftMissionDto`**: bổ sung `projectId` (`Guid?`), `projectCode` (`string?`), `projectName` (`string?`); `MissionDto` (Detail) bổ sung `spans` (`List<MissionSpanDto>`).
- **`CreateAssessmentRequest`**: bổ sung `Guid? ProjectId = null` (API V3 bắt buộc non-empty, thiếu trả `400 PROJECT_REQUIRED`, `Q2 = A`).

### 4.4. Database / Migration Impact (`OperationsService` Migration via GitHub Actions)
1. **Bảng mới `InspectionProjects`**:
   - `Id` (`uuid PK`), `ProjectCode` (`varchar(50) NOT NULL`), `Name` (`varchar(200) NOT NULL`), `Description` (`text NULL`), `RegionId` (`uuid NOT NULL FK Regions RESTRICT`), `ManagerId` (`uuid NOT NULL FK Users RESTRICT`), `Status` (`varchar(24) NOT NULL DEFAULT 'Draft'`), `StartDate` (`timestamptz NOT NULL`), `EndDate` (`timestamptz NOT NULL`), `EarlyCloseReason` (`varchar(500) NULL`), `ClosedAt` (`timestamptz NULL`), `ClosedById` (`uuid NULL FK Users RESTRICT`) + Audit columns (`BaseEntity`).
   - Indexes/Constraints: Partial unique `UX_InspectionProjects_ProjectCode (ProjectCode) WHERE NOT "IsDeleted"`; index `IX_InspectionProjects_RegionId_Status`; CHECK `CK_InspectionProjects_Status ("Status" IN ('Draft','Active','Completed','Cancelled'))`; CHECK `CK_InspectionProjects_DateRange ("EndDate" > "StartDate")`.
2. **Bảng mới `InspectionProjectTowers`**:
   - `Id` (`uuid PK`), `ProjectId` (`uuid NOT NULL FK InspectionProjects CASCADE`), `TowerId` (`uuid NOT NULL FK Towers RESTRICT`), `IsInspected` (`boolean NOT NULL DEFAULT false`), `LastConfirmedAt` (`timestamptz NULL`) + Audit columns (`BaseEntity`).
   - Indexes/Constraints: Partial unique `UX_InspectionProjectTowers_ProjectId_TowerId (ProjectId, TowerId) WHERE NOT "IsDeleted"`; index `IX_InspectionProjectTowers_TowerId`.
3. **Sửa bảng `PreMissionAssessments`**:
   - Thêm `ProjectId` (`uuid NULL FK InspectionProjects RESTRICT`), index `IX_PreMissionAssessments_ProjectId`.
4. **Sửa bảng `Missions`**:
   - Thêm `ProjectId` (`uuid NULL FK InspectionProjects RESTRICT`), index `IX_Missions_ProjectId_Status`.
5. **Bảng mới `MissionSpans`**:
   - `Id` (`uuid PK`), `MissionId` (`uuid NOT NULL FK Missions CASCADE`), `SpanId` (`uuid NOT NULL FK Spans RESTRICT`), `SnapshotGeom` (`geometry(LineString, 4326) NOT NULL`), `SpanCodeSnapshot` (`varchar(100) NOT NULL`), `SequenceOrder` (`integer NOT NULL`) + Audit columns (`BaseEntity`).
   - Indexes/Constraints: Partial unique `UX_MissionSpans_MissionId_SpanId (MissionId, SpanId) WHERE NOT "IsDeleted"`; GiST index `IX_MissionSpans_SnapshotGeom`.

### 4.5. RBAC Matrix & Mã lỗi chuẩn

| Endpoint (`/api/v1/...`) | `SystemAdmin` | `Manager` | `Inspector` | `Analyst` | `Technician` | Luật phạm vi vùng |
|---|:-:|:-:|:-:|:-:|:-:|:-:|
| `GET /projects`, `GET /projects/{id}`, `GET /projects/{id}/makeup-towers` | ✓ *(toàn hệ thống)* | ✓ *(vùng trực tiếp)* | `403` | `403` | `403` | `GeographicAccessFilter.ApplyToProjects` (ngoài vùng khi GET `{id}` → `404`) |
| `POST /projects`, `PUT /projects/{id}`, `PUT /projects/{id}/towers`, `POST /projects/{id}/activate`, `POST /projects/{id}/complete`, `POST /projects/{id}/cancel` | ✓ *(toàn hệ thống)* | ✓ *(vùng trực tiếp)* | `403` | `403` | `403` | `RegionScope.IsGrantedAsync` (sai vùng → `403 REGION_OUTSIDE_MANAGER_SCOPE`) |
| `GET /pre-mission-assessments`, `GET /pre-mission-assessments/{id}` | ✓ | ✓ *(vùng)* | ✓ *(vùng)* | ✓ *(vùng)* | ✓ *(vùng)* | Chỉ đọc `projectCode`/`projectName` trên DTO |
| `GET /missions`, `GET /missions/{id}`, `GET /missions/my` | ✓ | ✓ *(vùng)* | ✓ *(được giao + vùng)* | ✓ *(được giao + vùng)* | ✓ *(được giao + vùng)* | Chỉ đọc `projectCode`/`projectName` + `spans[]` trên DTO |

| HTTP Status | `errorCode` | Điều kiện kích hoạt |
|---|---|---|
| `401` | `UNAUTHORIZED` | Thiếu JWT, JWT hết hạn, hoặc chữ ký không hợp lệ |
| `403` | `FORBIDDEN` | 3 role thực thi gọi `/projects*`; hoặc `Manager` ghi `/projects*` ngoài vùng (`message = "REGION_OUTSIDE_MANAGER_SCOPE"`) |
| `404` | `NOT_FOUND` | Không tìm thấy Project / Region / Tower / Line / Mission, hoặc `Manager` đọc `/projects/{id}` ngoài vùng trực tiếp |
| `409` | `DUPLICATE_PROJECT_CODE` | Trùng `ProjectCode` (case-insensitive, `!IsDeleted`) |
| `409` | `PROJECT_NOT_ACTIVE` | Tạo MF01 / Mission / Re-evaluate khi Project không ở `Active` |
| `409` | `PROJECT_HAS_ACTIVE_MISSIONS` | Đóng/hủy Project khi còn ít nhất 1 Mission đã điều phối chưa kết thúc (`NOT IN (Draft, Completed, Cancelled)`) |
| `409` | `PROJECT_DATE_RANGE_CONFLICT` | Thu hẹp khung ngày Project làm MF01/Mission hiệu lực vượt khung |
| `409` | `PROJECT_REGION_LOCKED` | Đổi `RegionId` Project khi không còn `Draft` hoặc đã có cột/MF01/Mission |
| `409` | `INVALID_PROJECT_STATE` | Thao tác chuyển trạng thái hoặc sửa phạm vi sai vòng đời Project |
| `409` | `TOWER_LOCKED_IN_PROJECT` | Dispatch Mission có cột đang bị Mission đã điều phối khác **cùng Project** giữ |
| `409` | `TOWER_HAS_INSPECTION_RESULT` | Bỏ cột khỏi Project khi cột đã có kết quả kiểm tra (`IsInspected` / có media / anomaly thuộc Dự án) |
| `409` | `TOWER_IN_ACTIVE_ASSESSMENT_OR_MISSION` | Bỏ cột khỏi Project khi cột đang nằm trong MF01 hoặc Mission chưa kết thúc của Project |
| `409` | `MISSION_LOCKED_AFTER_DISPATCH` | Gọi `PUT /missions/{id}/towers` khi Mission đã rời `Draft` (`Q3 = A`) |
| `400` | `VALIDATION_ERROR` / mã chi tiết | `INVALID_PROJECT_DATES`, `PROJECT_SCOPE_REQUIRED`, `PROJECT_TOWER_REGION_MISMATCH`, `PROJECT_TOWER_INACTIVE`, `ASSESSMENT_PROJECT_REGION_MISMATCH`, `ASSESSMENT_OUTSIDE_PROJECT_DATES`, `TOWER_OUTSIDE_PROJECT_SCOPE`, `EARLY_CLOSE_REASON_REQUIRED`, `PROJECT_REQUIRED` |

### 4.6. OpenAPI / Handoff Sync
- **Pha `SPEC`**: Không sửa `openapi.json`, `api-index.md`, `rbac-matrix.md`; cập nhật `docs/contracts/HANDOFF.md` (`D-14`) và `specs/RTM.md`.
- **Pha `CODE` / `VERIFY`**: Xuất lại `openapi.json` → `node scripts/sync/generate-api-index.mjs` → cập nhật `docs/contracts/rbac-matrix.md` + `docs/contracts/HANDOFF.md` (`D-14`) + `docs/database/ERD_v2_2_TARGET_SCHEMA.md`.

---

## 5. Out of Scope (Cấm AI tự ý thêm)

- Báo lỗi hiện trường, `DetectedAnomalies.TargetAssetType`/`SpanId`, bảng `AnomalyMedia`, mã `OTHER` (`BE-REQ-203`).
- Phiếu bảo trì V3, `410 Gone` cho `/materials`, bảng rework (`BE-REQ-204`).
- Analyst độc lập AI (`AiProcessingStatus` / `ReviewStatus`, `Mark Clean`, cắt frame `<canvas>`, bổ sung điều kiện media cho `POST /missions/{id}/complete`) (`BE-REQ-205`).
- Báo cáo Snapshot bất biến & thu hẹp RBAC `/reports*` (`BE-REQ-206`).
- Frontend `D:\UavPms_FEE`, `IdentityService`, `.github/workflows/**`, `DroneHandover`, `MockAiWorker`, telemetry ghi DB.

---

## 6. Quyết định đã chốt (Human Owner — Q1–Q3, 2026-12-06)

| Mã | Nội dung đã chốt |
|---|---|
| `Q1 = A` | Cột **"đã xác nhận kiểm tra"** khi có `MissionTarget` thuộc Mission của Dự án với `Mission.Status == Completed && InspectionStatus == Inspected` (đồng bộ `InspectionProjectTowers.IsInspected` & `LastConfirmedAt` khi `CompleteAsync`); chặn bỏ cột khi `IsInspected`, hoặc đã có `InspectionMedia`/`DetectedAnomaly` gắn cột trong Dự án, hoặc đang nằm trong MF01/Mission hiệu lực. Không phụ thuộc `BE-REQ-205`. |
| `Q2 = A` | DB giữ `ProjectId uuid NULL` cho dữ liệu legacy; `POST /pre-mission-assessments` V3 bắt buộc `projectId` (`400 PROJECT_REQUIRED`); `create-mission` kế thừa `Mission.ProjectId`. **Đã duyệt** sửa tối thiểu fixture trong `Be101ApiFactory.cs`, `Be101AuditFixTests.cs`, `Be101AuditFixR2Tests.cs` (đang khóa) và test MF01 chưa khóa: **chỉ** seed 1 `InspectionProject` `Active` + truyền `projectId`, giữ nguyên 100% assertion, ghi lý do từng file vào `.claude/locked-tests.txt`. |
| `Q3 = A` | Kiểm giữ cột + snapshot `MissionSpans` ở cả `POST /missions/{id}/dispatch` và `create-mission` (`saveAsDraft = false`); `PUT /missions/{id}/towers` chặn khi `Status != Draft` (`409 MISSION_LOCKED_AFTER_DISPATCH`) theo `BE-REQ-005` `FR-006`; `create-mission` là route chuẩn duy nhất, cấm `W-05`. |
