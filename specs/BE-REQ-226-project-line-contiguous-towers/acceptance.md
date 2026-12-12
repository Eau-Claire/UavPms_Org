# Acceptance — BE-REQ-226

**Status:** FROZEN · **Approved by/date:** Human Owner / 2026-12-12 (OWNER-APPROVAL-226-1212, gồm 7 file test khóa liệt kê dưới) · **Gate:** Tier 1 (migration)

File RED mới: `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be226ProjectLineScopeGate5Tests.cs` (JWT + PostgreSQL thật, in-process) và `Services/OperationsService/UavPms.OperationsService.Tests/Features/Projects/Be226ContiguousTowerRuleUnitTests.cs`.

| Mục | Given / When / Then |
| --- | --- |
| FR-001 | Vùng Ward W có tuyến L (3 cột hoạt động), vùng W2 có tuyến L2. Manager vùng W `POST /projects` với `transmissionLineId=L` → 201/200, chi tiết trả `transmissionLineId/Code/Name`, `totalScopeTowerCount=3`. Với `L2` → `400 PROJECT_LINE_REGION_MISMATCH`; thiếu tuyến → `400 VALIDATION_ERROR`; tuyến không tồn tại → 404; tuyến ngừng hoạt động → 400. Request cũ chỉ có `transmissionLineIds`/`towerIds` → `400 VALIDATION_ERROR`. |
| FR-002 | Dự án Draft chưa MF01 đổi sang tuyến L' cùng vùng → 200. Dự án Active có MF01 đổi tuyến → `409 PROJECT_REGION_LOCKED`, tuyến không đổi. Dự án legacy (tuyến NULL, không MF01 mở) gán tuyến → 200. |
| FR-003 | Dự án có tuyến không còn cột hoạt động → activate `400 PROJECT_SCOPE_REQUIRED`; có cột → 200. |
| FR-004 | Tuyến L cột T1..T5 (SequenceOrder 1..5), T3 hoạt động. MF01 `[T2,T3,T4]` → 200, `towers[].sequence` theo thứ tự tuyến dù client gửi `[T4,T2,T3]`. `[T1,T3]` → `400 TOWERS_NOT_CONTIGUOUS`. T3 ngừng hoạt động: `[T2,T4]` → 200 (bỏ qua cột ngừng hoạt động khi xét liền nhau). Cột của tuyến khác cùng vùng → `400 TOWER_OUTSIDE_PROJECT_LINE`. Cột thuộc vùng con/cha → `400 TOWER_OUTSIDE_PROJECT_LINE` (không còn nhánh vùng con). Cột legacy không tuyến → `400 TOWER_OUTSIDE_PROJECT_LINE`. Dự án legacy tuyến NULL → `409 PROJECT_LINE_REQUIRED`. |
| FR-005 | Nhiệm vụ Draft tạo từ MF01 `[T2,T3,T4]`: `PUT /missions/{id}/towers` `[T2,T3]` → 200; `[T2,T4]` → `400 TOWERS_NOT_CONTIGUOUS`; `[T1,T2]` → `400 SCOPE_REASSESSMENT_REQUIRED` (giữ luật cũ); sau Dispatch → 409 như hiện hành. |
| FR-006 | Dispatch nhiệm vụ trên tuyến có Span: không tạo dòng span nào gắn nhiệm vụ; `GET /missions/{id}` không có trường `spans`. Inspector được giao đọc `GET /spans/{id}` của span T2–T3 (cả hai đầu là mục tiêu) → 200; span T4–T5 ngoài nhiệm vụ, khác vùng gán → 404 theo luật đọc hiện hành. |
| FR-007 | Dự án tuyến L 4 cột; nhiệm vụ Completed phủ T1,T2; nhiệm vụ Cancelled phủ T3. Chi tiết trả `inspectedTowerCount=2`, `progressPercent=50`, `towers[T1].isInspected=true`, `lastConfirmedAt` = `EndedAt`; chỉ số nhiệm vụ BE-REQ-224 không đổi. |
| FR-008 | `PUT /projects/{id}/towers` và `GET /projects/{id}/makeup-towers` qua API trả 404/405 (route không còn); `HC05` route dự án còn lại vẫn có trong Gateway. |
| FR-009 | Schema mới: không còn bảng `InspectionProjectTowers`, `MissionSpans`, `DroneTelemetry`; `InspectionProjects.TransmissionLineId` có FK tổ hợp với `(Id, RegionId)` của tuyến (insert lệch vùng bị DB từ chối). Migration chạy trên bản sao dữ liệu staging: dự án 1 tuyến được backfill, dự án nhiều tuyến để NULL; `MaterialLogs`, `Spans`, `Reports` còn nguyên. `dotnet ef migrations script --idempotent` được review trước khi apply. |
| HC-01 | Mỗi route đổi: 401 thiếu token; Manager khác vùng 403 khi ghi / 404 khi đọc; Inspector/Analyst/Technician 403 khi ghi dự án; SystemAdmin không bị lọc vùng. |
| HC-03 | Envelope camelCase, list DESC, lỗi đúng mã ở trên, không `"N/A"`. |

## Test khóa (C-07, cần Human Owner duyệt trước RED)

- `Be101ApiFactory.cs` — `SeedRegionAsync`: tạo 1 `TransmissionLine` ở vùng Ward, 2 cột seed có `TransmissionLineId` và `SequenceOrder` 1, 2; dự án Active có `TransmissionLineId` thay cho việc thêm `InspectionProjectTower`. Không đổi assertion nào.
- `Be202InspectionProjectGate5Tests.cs` — gỡ FR002 (`UpdateProjectTowers_*`) và FR006 (`DispatchSnapshotsAdjacentActiveSpans_*`), chuyển sang Be226; FR001/FR003/FR004/FR005/FR007/FR008: helper `CreateProjectAsync` gửi `transmissionLineId` thay `transmissionLineIds/towerIds`; FR003 bỏ bước `PUT .../towers` (dự án có tuyến rỗng → 400, có cột → 200); FR004 đổi `TOWER_OUTSIDE_PROJECT_SCOPE` → `TOWER_OUTSIDE_PROJECT_LINE`; FR009/FR010 bỏ dòng gọi `makeup-towers`. Giữ toàn bộ assertion quyền, trạng thái, tiến độ.
- `Be202ProjectRulesUnitTests.cs` — gỡ `FR006_SelectAdjacentActiveSpans_*`; `FR006_FR009_Dtos_*` bỏ kỳ vọng `MissionDto.Spans`; `HC03_DomainEntities_*` đảo kỳ vọng: không còn `InspectionProjectTower`, `MissionSpan`.
- `Be205CancelInProgressRegressionTests.cs` — seed dự án có tuyến thay `InspectionProjectTowers`; bước kiểm nhả cột dùng Dispatch M2 thành công thay vì đọc `makeup-towers`. Giữ assertion lý do/RBAC/booking.
- `Be206ReportsV3Gate5Tests.cs` — `FreshSchemaDropsOnlyRetiredTablesAndKeepsReportAndIncidentSchema`: chuyển `DroneTelemetry` từ danh sách "phải còn" sang "đã bỏ"; thêm `InspectionProjectTowers`, `MissionSpans` vào "đã bỏ".
- `Be209TwoLevelRegionGate5Tests.cs` — 2 payload `POST /projects` đổi `transmissionLineIds` → `transmissionLineId`; giữ kỳ vọng `400 REGION_LEVEL_NOT_OPERATIONAL` (kiểm cấp vùng chạy trước kiểm tuyến).
- `BottomUpModularIntegrationTests.cs` (Ops) — 2 seed `Towers = new List<InspectionProjectTower>` đổi sang gán `TransmissionLineId`; giữ assertion.

## Gate

RED → LOCK → GREEN. Test mục tiêu → `dotnet build UavPms.sln -c Release` → `dotnet test UavPms.sln` 1 lần. Xuất OpenAPI từ Gateway, tái sinh api-index, delta HANDOFF D-33. JUDGE độc lập. Migration production: script idempotent + backup + hỏi Human Owner trước khi apply.
