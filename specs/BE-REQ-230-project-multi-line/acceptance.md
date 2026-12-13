# Acceptance — BE-REQ-230

**Status:** FROZEN · **Approved by/date:** Human Owner / 2026-12-13 (OWNER-APPROVAL-230-1213, gồm các file test khóa liệt kê dưới) · **Gate:** Tier 1 (migration)

File RED mới: `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be230ProjectMultiLineGate5Tests.cs` (JWT + PostgreSQL thật, in-process).

| Mục | Given / When / Then |
| --- | --- |
| FR-001 | Vùng W có tuyến A (2 cột), B (1 cột), tuyến C ngừng hoạt động; vùng W2 có tuyến X. Manager W `POST /projects` `transmissionLineIds=[A,B]` → 201, `transmissionLines` = A, B (theo `lineCode`), `towerCount=3`. `[A,X]` → `400 PROJECT_LINE_REGION_MISMATCH`; `[]` hoặc thiếu → `400 VALIDATION_ERROR`; id lạ → 404; `[C]` → `400 PROJECT_LINE_INACTIVE`. Response không còn `transmissionLineId`. |
| FR-002 | Draft `[A,B]` → sửa `[B]` → 200, còn B. Kích hoạt; Active sửa `[A,B]` (thêm A) → 200; Active sửa `[A]` (bỏ B) → `409 PROJECT_LINE_LOCKED`, tập tuyến không đổi. `transmissionLineIds` null → giữ nguyên. Dự án Active 0 tuyến (seed cũ) thêm `[A]` → 200. |
| FR-003 | Dự án Draft chỉ có tuyến không còn cột hoạt động → activate `400 PROJECT_SCOPE_REQUIRED`; thêm tuyến có cột → 200. |
| FR-004 | Dự án `[A,B]`, A có A1..A3. MF01 `[A3,A1,A2]` → 200, `sequence` theo A1,A2,A3. `[A1,B1]` → `400 TOWERS_NOT_CONTIGUOUS`. `[A1,A3]` → `400 TOWERS_NOT_CONTIGUOUS`. Cột tuyến D cùng vùng không thuộc dự án → `400 TOWER_OUTSIDE_PROJECT_LINE`. Dự án Active 0 tuyến → `409 PROJECT_LINE_REQUIRED`. |
| FR-005 | Nhiệm vụ Draft từ MF01 `[A1,A2,A3]`: `PUT /missions/{id}/towers` `[A1,A2]` → 200; `[A1,A3]` → `400 TOWERS_NOT_CONTIGUOUS` (cùng helper với MF01). Luật cũ (tập con MF01, khóa sau Dispatch) do test BE-REQ-226 giữ. |
| FR-006 | Chi tiết dự án `[A,B]`: `towers[]` gồm A1..A3 rồi B1; `towerCount=4` khi thêm cột; danh sách `GET /projects` trả `transmissionLines`. |
| FR-007 | Không đổi; `Be226ProjectLineScopeGate5Tests.FR006_*` tiếp tục PASS. |
| FR-008 | PostgreSQL đủ migration: bảng `InspectionProjectLines` tồn tại, `InspectionProjects` không còn cột `TransmissionLineId`; thêm trùng (dự án, tuyến) bị DB từ chối; xóa dự án xóa dòng nối; xóa tuyến đang gắn dự án bị DB từ chối. |
| HC-01 | `POST/PUT /projects`: 401 thiếu token; Inspector 403; Manager khác vùng 403/404 như hiện hành. |

## Test khóa (C-07, Human Owner duyệt 2026-12-13)

- `Be226ProjectLineScopeGate5Tests.cs` — gỡ FR001 và FR002 (1 tuyến/dự án), các ca tương ứng (404/400/lệch vùng/ngừng hoạt động/dự án cũ) chuyển sang `Be230` FR-001/FR-002; helper `CreateProjectAsync` gửi `transmissionLineIds`, bỏ `UpdateProjectAsync` không còn dùng; FR003–FR008, HC01 giữ nguyên assertion.
- `Be202ProjectRulesUnitTests.cs` — `HC03_DomainEntities_*`: đổi đúng 1 assertion "`InspectionProject` có `TransmissionLineId`" thành "`InspectionProject` có `Lines` và tồn tại entity `InspectionProjectLine`"; các assertion khác giữ.
- `Be226ProjectLineSchemaPostgresTests.cs` — FR009 thay bằng kiểm bảng nối (FR-008 ở trên).
- `Be101ApiFactory.cs` — seed dự án gắn tuyến qua `Lines` thay `TransmissionLineId`. Không đổi assertion.
- `Be205CancelInProgressRegressionTests.cs` — seed dự án như trên. Không đổi assertion.
- `Be202InspectionProjectGate5Tests.cs` — helper tạo dự án gửi `transmissionLineIds`. Không đổi assertion.
- `Be209TwoLevelRegionGate5Tests.cs` — 2 payload `POST /projects` gửi `transmissionLineIds`; giữ kỳ vọng `REGION_LEVEL_NOT_OPERATIONAL`/`REGION_INACTIVE`.

## Gate

RED → LOCK → GREEN. Test mục tiêu → `dotnet build UavPms.sln -c Release` → `dotnet test UavPms.sln` 1 lần (CI). `openapi.json` + api-index + HANDOFF D-40. Migration production: hỏi Human Owner trước khi apply.
