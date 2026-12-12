# BE-REQ-226 — Dự án theo 1 tuyến, nhiệm vụ chọn đoạn cột liền nhau, dọn DB

**Status:** FROZEN (Human Owner duyệt trong chat 12/12/2026, OWNER-APPROVAL-226-1212) · **Risk Tier:** 1 (Migration + RBAC scope) · **Baseline:** `d3e1cf3` · **FE:** FE-REQ-227 (cần làm kèm)
**Nguồn:** Human Owner, chat 12/12/2026. Đã chốt: 1 tuyến thuộc 1 vùng; 1 dự án = 1 vùng + 1 tuyến; 1 dự án có nhiều nhiệm vụ; 1 nhiệm vụ chọn 1..n cột **liền nhau** trên tuyến của dự án; nhiệm vụ không còn khoảng cột (span); tiện migration thì dọn bảng không dùng.
**Human-Approval-Required Zones Touched:** `Production Migration` (1 migration OperationsService, apply qua quy trình đã dùng ngày 29/11/2026, hỏi lại Human Owner trước khi apply).

## Mô hình đích

```
Region 1─n TransmissionLine 1─n Tower        (Span giữ làm dữ liệu nền cho bản đồ / báo cáo hiện trường)
InspectionProject ── RegionId + TransmissionLineId (bắt buộc với dự án mới)
  └─ 1─n PreMissionAssessment ── 1..n cột liền nhau của tuyến dự án
  └─ 1─n Mission             ── 1..n cột liền nhau của tuyến dự án (MissionTargets)
```

## Hiện trạng sai (đo trên code `d3e1cf3` và DB staging 12/12/2026)

- `POST /projects` nhận `transmissionLineIds[]` + `towerIds[]`: 1 dự án gom cột nhiều tuyến (dự án Active `DKT-20261208-N32S` đang có 14 cột trên 3 tuyến).
- MF01/nhiệm vụ chỉ kiểm "cột thuộc phạm vi dự án", không kiểm cùng tuyến, không kiểm liền nhau (DB có 7 nhiệm vụ cũ trải nhiều tuyến).
- Tạo MF01 chấp nhận cột thuộc vùng con (`Region.ParentId == regionId`), trái C-02 "không kế thừa vùng con".
- Lúc Dispatch tự chụp `MissionSpans` (khoảng cột kề) — Human Owner bỏ.
- Bảng chết: `DroneTelemetry` (0 dòng, không code dùng, #195).

## Bất biến

- **HC-01 (C-02):** Giữ RBAC hiện hành (BE-REQ-214 Read-by-Region / Write-by-Assignment, SystemAdmin superuser). Vùng = vùng gán trực tiếp; bỏ nhánh chấp nhận vùng con khi chọn cột.
- **HC-02 (C-03):** Không bịa dữ liệu: không tạo dự án "legacy" để lấp nhiệm vụ/MF01 cũ thiếu dự án; không đổi trạng thái dự án/nhiệm vụ cũ trong migration. Snapshot/PDF đã phát hành giữ nguyên (đã là JSON trong `Reports`). Migration chỉ qua EF trong OperationsService; không chạy `DROP` tay.
- **HC-03 (C-05):** Envelope `ApiResponse` camelCase, lỗi 400/401/403/404/409 theo hợp đồng hiện hành. Không thêm route mới.
- **HC-04 (C-06/C-07):** Một helper dùng chung kiểm "cột thuộc tuyến + liền nhau" cho mọi đường ghi cột; Tier 1 RED → LOCK → GREEN; FR bị thay thế liệt kê ở cuối, cần Human Owner duyệt.

## Yêu cầu

- **FR-001 — Dự án gắn 1 tuyến.** `POST /projects` bắt buộc `transmissionLineId`; tuyến phải tồn tại, đang hoạt động và có `RegionId` bằng `regionId` của dự án, sai trả `400 PROJECT_LINE_REGION_MISMATCH`, thiếu trả `400 VALIDATION_ERROR`, không tồn tại trả `404`. Bỏ `transmissionLineIds`/`towerIds` khỏi request. Phạm vi dự án = toàn bộ cột chưa xóa, đang hoạt động của tuyến (đọc động, không lưu bảng phạm vi).
- **FR-002 — Đổi tuyến/vùng.** `PUT /projects/{id}` nhận `transmissionLineId`; chỉ được đổi tuyến/vùng khi dự án `Draft` và chưa có MF01/nhiệm vụ, ngược lại `409 PROJECT_REGION_LOCKED` (mã hiện có). Dự án cũ chưa có tuyến (legacy) được gán tuyến qua route này nếu chưa có MF01/nhiệm vụ đang mở.
- **FR-003 — Kích hoạt.** `POST /projects/{id}/activate` yêu cầu dự án có tuyến và tuyến có ≥ 1 cột hoạt động, ngược lại `400 PROJECT_SCOPE_REQUIRED` (mã hiện có).
- **FR-004 — Chọn cột cho MF01.** `POST /pre-mission-assessments` (và re-evaluate nếu đổi cột): mọi `towerIds` phải thuộc tuyến của dự án, `RegionId` cột = vùng dự án, cột chưa xóa và đang hoạt động; sai trả `400 TOWER_OUTSIDE_PROJECT_LINE`. Tập cột sắp theo `SequenceOrder` phải liền nhau (không thiếu cột hoạt động nào ở giữa trên tuyến), sai trả `400 TOWERS_NOT_CONTIGUOUS`. BE lưu `Sequence` theo `SequenceOrder` tuyến, không theo thứ tự client gửi. Dự án chưa có tuyến trả `409 PROJECT_LINE_REQUIRED`.
- **FR-005 — Cột của nhiệm vụ.** `create-mission` sao chép cột từ MF01 (đã hợp lệ theo FR-004). `PUT /missions/{id}/towers` và `PUT /missions/{id}/draft` (khi có đổi cột) áp cùng luật FR-004 và giữ luật hiện có: chỉ Draft, tập con của MF01 (`SCOPE_REASSESSMENT_REQUIRED`). Khóa cột giữa các nhiệm vụ đang mở cùng dự án giữ nguyên.
- **FR-006 — Bỏ span khỏi nhiệm vụ.** Dispatch không còn chụp `MissionSpans`; `GET /missions/{id}` bỏ mảng `spans` (FE-REQ-227 bỏ đọc). Quyền đọc span theo nhiệm vụ trong `GeographicAccessFilter` đổi sang: span có cả hai đầu cột là cột mục tiêu của nhiệm vụ được giao. Danh mục `GET /spans*` và báo cáo hiện trường theo span giữ nguyên.
- **FR-007 — Tiến độ cột của dự án.** Các trường tower trong `GET /projects`, `GET /projects/{id}` (`totalScopeTowerCount`, `inspectedTowerCount`, `progressPercent`, `towers[]`) tính từ cột hoạt động của tuyến; một cột là "đã kiểm" khi là mục tiêu của ≥ 1 nhiệm vụ `Completed` thuộc dự án (khớp BE-REQ-224 FR-003). `towers[].lastConfirmedAt` = `EndedAt` mới nhất của nhiệm vụ đó. Chỉ số theo nhiệm vụ của BE-REQ-224 giữ nguyên. Thêm `transmissionLineId`, `transmissionLineCode`, `transmissionLineName` vào DTO dự án.
- **FR-008 — Gỡ route phạm vi cột cũ.** Gỡ `PUT /projects/{id}/towers` và `GET /projects/{id}/makeup-towers` (BE-REQ-224 đã cho FE bỏ gọi). Gateway trả 404 như route không tồn tại.
- **FR-009 — Ràng buộc dữ liệu (migration `ProjectLineScopeAndCleanup`).**
  1. `InspectionProjects.TransmissionLineId uuid NULL` + FK → `TransmissionLines`. Backfill: dự án mà toàn bộ cột phạm vi cũ nằm trên đúng 1 tuyến → gán tuyến đó; dự án nhiều tuyến/không cột → để NULL (legacy, FR-002/FR-004). DB giữ nullable vì dự án cũ; API bắt buộc với dự án mới.
  2. `TransmissionLines` thêm unique `(Id, RegionId)`; FK tổ hợp `InspectionProjects(TransmissionLineId, RegionId)` → `TransmissionLines(Id, RegionId)` để DB bảo đảm dự án cùng vùng với tuyến.
  3. `Towers` giữ schema: API tạo/sửa cột đã bắt buộc `transmissionLineId` và kiểm vùng cột = vùng tuyến (BE-REQ-201 FR-002); cột legacy không tuyến (BE-REQ-201 Q1=C, staging chỉ còn 6 cột đã xóa mềm) được giữ để đọc nhưng không chọn được vào MF01/nhiệm vụ (FR-004).
  4. `Missions.ProjectId`, `PreMissionAssessments.ProjectId`: giữ nullable cho 67 nhiệm vụ / 97 MF01 cũ; API bắt buộc như hiện hành.
  5. Drop bảng `InspectionProjectTowers` (sau backfill), `MissionSpans`, `DroneTelemetry` cùng entity/DbSet/cấu hình.
  6. Không đụng: `MaterialLogs` (C-02 giữ lịch sử), `MissionPriorityDefects` (còn code ghi), `DroneTechnicalMetrics`, `RefreshTokens`, `TrustedDevices`, `ProcessedInboxEvents` (service khác dùng), bảng Hangfire/AL.

## Contract

- Đổi request `CreateInspectionProjectRequest` (+`transmissionLineId`, −`transmissionLineIds`, −`towerIds`), `UpdateInspectionProjectRequest` (+`transmissionLineId`), DTO dự án (+3 trường tuyến), `MissionDto` (−`spans`). Gỡ 2 route (FR-008). Mã lỗi mới: `PROJECT_LINE_REGION_MISMATCH`, `TOWER_OUTSIDE_PROJECT_LINE`, `TOWERS_NOT_CONTIGUOUS`, `PROJECT_LINE_REQUIRED`.
- VERIFY: xuất `openapi.json` từ Gateway → `generate-api-index.mjs` → delta `HANDOFF.md` (D-33); cập nhật `rbac-matrix.md` (span theo nhiệm vụ), `docs/database/ERD_v2_2_TARGET_SCHEMA.md`, `MASTER_SYSTEM_SPEC.md` (mô hình dự án).
- FE-REQ-227: form dự án chọn 1 tuyến; MF01/nhiệm vụ chọn đoạn cột liền nhau (từ cột A đến cột B); bỏ màn makeup-towers và sửa phạm vi cột; bỏ hiển thị span trong chi tiết nhiệm vụ.

## Ngoài phạm vi

- Tuyến đi qua nhiều vùng (Human Owner chọn 1 tuyến = 1 vùng).
- Dọn cột thừa của `Missions` (`DroneCode`, `RouteData`, `Boundary`, `ScheduleId`, `TriggerReason`…), dọn emergency trong code, #199 hạn xác nhận: slice sau.
- Không di dời/sửa dữ liệu nhiệm vụ, MF01 cũ; không bỏ bảng `Spans`.

## FR bị thay thế (C-07, cần Human Owner duyệt)

- BE-REQ-202: phần phạm vi dự án theo danh sách tuyến/cột (`transmissionLineIds`, `towerIds`, `PUT /projects/{id}/towers`, makeup-towers), điều kiện kích hoạt theo bảng phạm vi.
- BE-REQ-224: HC-02 phần "giữ khoảng cột" và giữ route makeup-towers tạm thời.
- BE-REQ-201/203: phần span gắn nhiệm vụ qua `MissionSpans` (danh mục span và báo cáo hiện trường span giữ nguyên).
- Test khóa bị ảnh hưởng (chi tiết trong acceptance §Test khóa): `Be101ApiFactory.cs` (fixture), `Be202InspectionProjectGate5Tests.cs`, `Be202ProjectRulesUnitTests.cs`, `Be205CancelInProgressRegressionTests.cs`, `Be206ReportsV3Gate5Tests.cs`, `Be209TwoLevelRegionGate5Tests.cs`, `BottomUpModularIntegrationTests.cs` (Ops).
