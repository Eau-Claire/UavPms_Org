# [BE-REQ-202] Agreed Acceptance Test List (Gate 5 — Locked TDD)

> **Gate 5 Rule**: Danh sách test này PHẢI được chốt trước khi Coding Agent sửa `Services/`. Gate 5 mặc định chạy in-process (`WebApplicationFactory<Program>` + JWT/PostgreSQL+PostGIS thật cô lập), không phụ thuộc URL server chạy sẵn.

- **Approved By (QA/PO/Human Owner)**: `Human Owner (Q1=A, Q2=A, Q3=A)`
- **Approved Date**: `2026-12-06`

---

## 0. Quy trình Khóa Test Chống Gian Lận (`RED → LOCK → GREEN`)

*Bắt buộc cho toàn bộ lát cắt **Tier 1** (`Schema/Migration + State machine + RBAC` — Tầng Dự án `InspectionProject`, Giữ/Nhả Cột & Snapshot `MissionSpans`):*
1. **Pha `RED`** (`TEST`): Viết test thất bại (RED) cho từng `FR-001..FR-010` & `HC-01..HC-05` trong:
   - Integration tests (ASP.NET Core pipeline + JWT + Ocelot/Controller + EF): `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be202InspectionProjectGate5Tests.cs`
   - Unit tests domain/rules (tiến độ, giữ/nhả cột, khóa phạm vi, snapshot `MissionSpans`, `earlyCloseReason`): `Services/OperationsService/UavPms.OperationsService.Tests/Features/Projects/Be202ProjectRulesUnitTests.cs`
   Chạy xác nhận fail đúng lý do (chưa có endpoint/entity/logic mới, không phải lỗi compile sau khi tạo stub nếu cần).
2. **Khóa File Test**: Ghi đường dẫn tương đối các file test mới vào `.claude/locked-tests.txt`. Theo phê duyệt **`Q2 = A`** của Human Owner (`2026-12-06`), được phép cập nhật tối thiểu fixture/payload MF01 trong `Be101ApiFactory.cs`, `Be101AuditFixTests.cs`, `Be101AuditFixR2Tests.cs` và test MF01 chưa khóa (**chỉ** seed 1 `InspectionProject` `Active` + truyền `projectId`, giữ nguyên 100% assertion cũ) và ghi lý do từng file vào `.claude/locked-tests.txt`.
3. **Pha `CODE`**: Cấm sửa assertion của các file test đã khóa — Coding Agent chỉ sửa `Services/OperationsService/`, `Shared/UavPms.Shared.Contracts/`, và `UavPms.ApiGateway/` cho đến khi GREEN.

---

## 1. Bảng Ánh xạ `FR-xxx` / `HC-xx` ↔ Test Case (Given-When-Then)

| Mã Spec | Kịch bản Gherkin (Given / When / Then) | Loại Test & Project Đích | Trạng thái |
|---|---|---|---|
| `FR-001` | **Given** `SystemAdmin` hoặc `Manager` có vùng A trong `UserGeographicScopes` **When** gọi `POST /api/v1/projects` (`projectCode="PRJ-2026-01"`, `[StartDate, EndDate]`), `GET /api/v1/projects`, `GET /api/v1/projects/{id}`, `PUT /api/v1/projects/{id}` (gia hạn `EndDate` khi `Active`) **Then** tạo/đọc/cập nhật thành công (`201`/`200`), lưu `UTC`, trùng `ProjectCode` trả `409 DUPLICATE_PROJECT_CODE`, `EndDate <= StartDate` trả `400 INVALID_PROJECT_DATES`, thu hẹp ngày đụng MF01/Mission hiệu lực trả `409 PROJECT_DATE_RANGE_CONFLICT`, đổi `RegionId` khi không còn `Draft` trả `409 PROJECT_REGION_LOCKED` | `Integration` (`OperationsService.IntegrationTests/Be202InspectionProjectGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-002` | **Given** Dự án `P` ở trạng thái `Active` đã có cột `T1` (đã có kết quả kiểm tra), `T2` (đang nằm trong MF01/Mission hiệu lực), `T3` (chưa kiểm tra và không nằm trong MF01/Mission hiệu lực) **When** gọi `PUT /api/v1/projects/{id}/towers` thêm tuyến/cột mới `T4` cùng vùng **Then** `200 OK`; **When** thử bỏ `T1` **Then** `409 TOWER_HAS_INSPECTION_RESULT`; **When** thử bỏ `T2` **Then** `409 TOWER_IN_ACTIVE_ASSESSMENT_OR_MISSION`; **When** bỏ `T3` **Then** `200 OK`; cột khác vùng trả `400 PROJECT_TOWER_REGION_MISMATCH`, cột inactive trả `400 PROJECT_TOWER_INACTIVE` | `Integration` + `Unit` (`Be202InspectionProjectGate5Tests` + `Be202ProjectRulesUnitTests`) | `[ ] RED -> GREEN` |
| `FR-003` | **Given** Dự án `Draft` có 0 cột vs `>= 1` cột **When** gọi `POST /api/v1/projects/{id}/activate` **Then** 0 cột trả `400 PROJECT_SCOPE_REQUIRED`; có cột chuyển `Draft → Active` (`200 OK`); gọi lại lần 2 trả `409 INVALID_PROJECT_STATE` | `Integration` (`Be202InspectionProjectGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-004` | **Given** Dự án `Draft` và Dự án `Active` (khung ngày `[D1, D2]`, phạm vi `[T1, T2]`) **When** tạo MF01 (`POST /pre-mission-assessments`) gắn Project `Draft` **Then** `409 PROJECT_NOT_ACTIVE`; **When** `PlannedEnd > D2` **Then** `400 ASSESSMENT_OUTSIDE_PROJECT_DATES`; **When** chứa cột `T_other` ngoài phạm vi Project **Then** `400 TOWER_OUTSIDE_PROJECT_SCOPE`; **When** lệch vùng **Then** `400 ASSESSMENT_PROJECT_REGION_MISMATCH`; **When** hợp lệ và gọi `POST /pre-mission-assessments/{id}/create-mission` **Then** tạo Mission kế thừa `ProjectId` (`200 OK`) | `Integration` (`Be202InspectionProjectGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-005` | **Given** Dự án `P1` có cột `T1` và Dự án `P2` cũng có cột `T1` **When** tạo 2 Mission `Draft` trong `P1` cùng chứa `T1` **Then** cả 2 `Draft` tạo thành công (không giữ cột); **When** dispatch Mission `M1` của `P1` (`POST /missions/{id}/dispatch` hoặc `create-mission` `saveAsDraft=false`) **Then** `M1` chuyển `PendingAcceptance` và giữ `T1`; **When** dispatch Mission `M2` cùng `P1` có chứa `T1` **Then** trả `409 TOWER_LOCKED_IN_PROJECT`; **When** dispatch Mission `M3` thuộc `P2` có chứa `T1` **Then** thành công (`200 OK` — khác Project cho trùng); **When** `M1` chuyển `Completed` hoặc `Cancelled` **Then** `T1` được nhả và `M2` dispatch thành công | `Integration` + `Unit` (`Be202InspectionProjectGate5Tests` + `Be202ProjectRulesUnitTests`) | `[ ] RED -> GREEN` |
| `FR-006` | **Given** cột `T2` nối `S12 (T1-T2)` và `S23 (T2-T3)` đang active, và `S_old` (`IsActive=false`) **When** dispatch Mission `M1` có `MissionTargets = [T2]` **Then** lưu `MissionSpans` chứa snapshot `S12` và `S23` (`SnapshotGeom` SRID `4326`, `SpanCodeSnapshot`, `SequenceOrder`), không chứa `S_old`; **When** sau đó đổi tọa độ `T2` hoặc tắt `S12` (`IsActive=false`) và gọi `GET /api/v1/missions/{M1.Id}` **Then** `spans[]` vẫn trả nguyên vẹn `SnapshotGeom` & `SpanCodeSnapshot` ban đầu | `Integration` (`Be202InspectionProjectGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-007` | **Given** Dự án `Active` có 4 cột (`T1..T4`); `M1` hoàn thành (`Completed`) với `T1 = Inspected`, `T2 = Skipped` (lý do `"Khuất cây"`), `M2` đang `InProgress` giữ `T3`, `T4` chưa bay **When** gọi `GET /api/v1/projects/{id}` và `GET /api/v1/projects/{id}/makeup-towers` **Then** `inspectedTowerCount = 1`, `totalScopeTowerCount = 4`, `progressPercent = 25`; `makeup-towers` trả `[T2, T4]` (loại `T1` đã kiểm tra và `T3` đang bị `M2` giữ), trong đó `T2` có `lastStatus = "Skipped"` và `lastSkippedReason = "Khuất cây"` | `Integration` + `Unit` (`Be202InspectionProjectGate5Tests` + `Be202ProjectRulesUnitTests`) | `[ ] RED -> GREEN` |
| `FR-008` | **Given** Dự án `Active` tiến độ `50%` còn Mission `M_active` (`PendingAcceptance`/`InProgress`) **When** gọi `POST /api/v1/projects/{id}/complete` hoặc `cancel` **Then** trả `409 PROJECT_HAS_ACTIVE_MISSIONS` và `M_active` **KHÔNG** bị hủy dây chuyền; **When** `M_active` kết thúc và gọi `complete` thiếu `earlyCloseReason` (hoặc `< 10` ký tự) **Then** `400 EARLY_CLOSE_REASON_REQUIRED`; **When** truyền `earlyCloseReason` hợp lệ **Then** `200 OK`, `Status = Completed`, lưu `ClosedAt` UTC, `ClosedById`, `EarlyCloseReason`; khi `100%` đóng không cần lý do | `Integration` (`Be202InspectionProjectGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-009` | **Given** tài khoản `Inspector`, `Analyst`, `Technician` được gán vào Mission / có scope vùng **When** gọi `GET /pre-mission-assessments/{id}`, `GET /missions`, `GET /missions/{id}`, `GET /missions/my` **Then** nhận `projectId`, `projectCode`, `projectName` read-only khớp Dự án; **When** 3 role thực thi gọi bất kỳ `GET/POST/PUT /api/v1/projects*` **Then** trả `403 Forbidden` | `Integration` (`Be202InspectionProjectGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-010` | **Given** request không JWT hoặc JWT sai; `Manager` vùng `P` (cha của `C`) thao tác Project ở vùng `C` hoặc `O` **When** gọi `/projects*` **Then** không JWT trả `401 Unauthorized`; `Manager` ghi ngoài vùng trực tiếp trả `403 FORBIDDEN` (`REGION_OUTSIDE_MANAGER_SCOPE`); `Manager` đọc `GET /projects/{id}` hoặc `GET /projects/{id}/makeup-towers` ngoài vùng trả `404 NOT_FOUND` | `Integration` (`Be202InspectionProjectGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `HC-01..HC-05` | **Given** toàn bộ truy vấn, DTO, migration & test lock của `BE-REQ-202` **When** chạy Gate 5 & kiểm tra tĩnh **Then** `MissionSpans.SnapshotGeom` có SRID `4326`; không có external map URL; `SystemAdmin` toàn vùng; `ApiResponse` `camelCase` không `"N/A"`; list mặc định `CreatedAt DESC, Id DESC`; `page`/`pageSize` 1-based; chỉ `OperationsService` có migration mới; không sửa test đã khóa trái phép | `Integration` + `Static` (`Be202InspectionProjectGate5Tests.cs`) | `[ ] RED -> GREEN` |

```gherkin
Feature: Tầng Dự án (InspectionProject), Giữ/Nhả Cột & Snapshot MissionSpans

  Scenario: Same-project dispatch locks towers while Draft and cross-project allow overlap
    Given Dự án P1 (Active) và P2 (Active) cùng có cột T1 trong phạm vi
      And 2 nhiệm vụ nháp M1_Draft và M2_Draft thuộc P1 đều chọn T1
    When dispatch M1_Draft sang PendingAcceptance
    Then M1 chuyển PendingAcceptance, giữ cột T1 và lưu MissionSpans snapshot cho các Span active kề T1
    When dispatch M2_Draft thuộc cùng P1 có chứa T1
    Then trả HTTP 409 Conflict với errorCode = "TOWER_LOCKED_IN_PROJECT"
    When dispatch M3 thuộc P2 có chứa T1
    Then trả HTTP 200 OK (khác Dự án được phép trùng cột)
    When M1 hoàn thành (Completed) hoặc hủy (Cancelled)
    Then T1 được nhả và M2_Draft thuộc P1 có thể dispatch thành công

  Scenario: Cannot complete or cancel project while dispatched missions remain unfinished
    Given Dự án P1 ở trạng thái Active có tiến độ 50% (1/2 cột) và còn Mission M1 ở trạng thái InProgress
    When Manager gọi POST "/api/v1/projects/{id}/complete" hoặc "/cancel"
    Then trả HTTP 409 Conflict với errorCode = "PROJECT_HAS_ACTIVE_MISSIONS"
    And M1 vẫn giữ nguyên trạng thái InProgress (không bị hủy dây chuyền)
    When M1 kết thúc và Manager gọi POST "/api/v1/projects/{id}/complete" với earlyCloseReason = ""
    Then trả HTTP 400 Bad Request với errorCode = "EARLY_CLOSE_REASON_REQUIRED"
    When Manager gọi POST "/api/v1/projects/{id}/complete" với earlyCloseReason dài >= 10 ký tự
    Then trả HTTP 200 OK, P1 chuyển Completed kèm ClosedAt UTC và ClosedById
```

---

## 2. Security, RBAC, Scope & No-Mock Gates

- [ ] Thiếu JWT / JWT sai trả `401 Unauthorized`; 3 role thực thi (`Inspector`, `Analyst`, `Technician`) gọi bất kỳ endpoint `/api/v1/projects*` trả `403 Forbidden`.
- [ ] `Manager` ghi `/projects*` ngoài `UserGeographicScopes` trực tiếp (kể cả vùng con của vùng được gán) bị chặn `403 FORBIDDEN` (`REGION_OUTSIDE_MANAGER_SCOPE`); đọc theo ID ngoài vùng trả `404 NOT_FOUND`.
- [ ] `SystemAdmin` quản lý mọi Dự án ở mọi vùng mà không cần `UserGeographicScopes`.
- [ ] 3 role thực thi vẫn đọc được `projectId`, `projectCode`, `projectName` read-only trên DTO MF01 & Mission mà không cần quyền `/projects*`.
- [ ] Zero Mock/Fake Data (`C-03`); chạy với ASP.NET Core pipeline + JWT thật.

---

## 3. Data Integrity, Ordering & Concurrency Edge Cases

- [ ] `PreMissionAssessments.ProjectId` và `Missions.ProjectId` nullable trên DB cho legacy, bắt buộc/kế thừa trên luồng V3 theo chốt `Q2`.
- [ ] Danh sách `GET /projects` và `GET /projects/{id}/makeup-towers` dùng `page`/`pageSize` 1-based (`1 <= pageSize <= 100`), mặc định `OrderByDescending(CreatedAt), Id DESC`, `ApiResponse` `camelCase`, UTC `Z`, không `"N/A"`.
- [ ] `MissionSpans` snapshot bất biến khi `Span` gốc thay đổi tọa độ hoặc chuyển `IsActive = false`.
- [ ] Kiểm giữ cột tại `Dispatch` và kiểm Mission chưa kết thúc khi đóng/hủy Dự án truy vấn trên toàn DB (không lọc theo scope người gọi).

---

## 4. Verification Command (In-Process CI Safe)

- [ ] Targeted Unit Tests: `dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj --filter "FullyQualifiedName~Be202|FullyQualifiedName~Project"`
- [ ] Targeted Integration Tests: `dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj --filter "FullyQualifiedName~Be202InspectionProjectGate5Tests"`
- [ ] Final Gate (1 lần chốt cuối slice): `dotnet build UavPms.sln -c Release --no-restore && dotnet test UavPms.sln -c Release --no-build`
