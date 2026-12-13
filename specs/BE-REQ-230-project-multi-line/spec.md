# BE-REQ-230 — Dự án gồm 1..n tuyến của 1 vùng; nhiệm vụ nằm trên 1 tuyến

**Status:** FROZEN (Human Owner duyệt trong chat 13/12/2026: "làm đi ní cái này tụi mình sai rồi nè", chốt mô hình + 2 lựa chọn thiết kế, OWNER-APPROVAL-230-1213) · **Risk Tier:** 1 (Migration + scope) · **Baseline:** `aea611e8` · **FE:** FE-REQ-231 (sửa nhỏ)
**Nguồn:** Human Owner, chat 13/12/2026: "1 project 1/n transmission line 1 region, mission thuộc 1 project, 1 tuyến và 1/n cột trong tuyến đó; span chỉ dùng để suy ra khi có defect trên đó, suy từ cột". Lựa chọn đã chốt: tuyến của nhiệm vụ **suy ra từ cột** (không thêm cột DB); DTO dự án trả **mảng `transmissionLines[]`**.
**Human-Approval-Required Zones Touched:** `Production Migration` (1 migration OperationsService, hỏi lại Human Owner trước khi apply).

## Mô hình đích

```
Region 1─n TransmissionLine 1─n Tower
InspectionProject ── 1 Region, 1..n TransmissionLine (cùng vùng)        bảng nối InspectionProjectLines
  └─ PreMissionAssessment / Mission ── 1..n cột liền nhau trên 1 tuyến của dự án   (tuyến suy từ cột)
Span: không gắn nhiệm vụ; lỗi trên span suy từ 2 cột đầu mút (giữ nguyên BE-REQ-226 FR-006)
```

## Vì sao đổi (đo trên `aea611e8`)

- BE-REQ-226 ép 1 dự án = 1 tuyến, nhưng một đợt kiểm tra của một vùng thực tế trải nhiều tuyến. Tính liền kề chỉ cần ở tầng nhiệm vụ, nên nhiều tuyến không làm mất luật liền nhau.
- FE vẫn gửi `transmissionLineIds[]` khi tạo dự án (FE-REQ-227 chưa làm) → `POST /projects` trên prod đang trả `400 VALIDATION_ERROR`.
- Luật "cột thuộc tuyến + liền nhau" đang viết 2 lần (`PreMissionAssessmentService.OrderTowersOnProjectLineAsync`, `MissionLifecycleService.OrderTargetsOnLineAsync`), trái HC-04 của BE-REQ-226.

## Bất biến

- **HC-01 (C-02):** RBAC giữ nguyên (BE-REQ-214). Vùng = vùng gán trực tiếp, không kế thừa vùng con.
- **HC-02 (C-03):** Không bịa dữ liệu. Backfill chỉ chép tuyến đang có của dự án; dự án chưa có tuyến giữ 0 tuyến. Không đổi trạng thái dự án/nhiệm vụ cũ. Migration chỉ qua EF trong OperationsService.
- **HC-03 (C-05):** Envelope `ApiResponse` camelCase. Không thêm route.
- **HC-04 (C-06/C-07):** Một helper dùng chung cho luật cột của MF01 và nhiệm vụ; không để lại code chết của mô hình 1 tuyến. Tier 1 RED → LOCK → GREEN.

## Yêu cầu

- **FR-001 — Tạo dự án với 1..n tuyến.** `POST /projects` nhận `transmissionLineIds` (bắt buộc, ≥ 1, bỏ trùng). Mỗi tuyến phải tồn tại (`404`), thuộc đúng vùng dự án (`400 PROJECT_LINE_REGION_MISMATCH`), đang hoạt động (`400 PROJECT_LINE_INACTIVE`). Thiếu/rỗng → `400 VALIDATION_ERROR`. Bỏ trường `transmissionLineId` đơn.
- **FR-002 — Sửa tuyến.** `PUT /projects/{id}` nhận `transmissionLineIds` (null = giữ nguyên).
  - Dự án `Draft`: thay toàn bộ tập tuyến (≥ 1), kiểm như FR-001.
  - Dự án `Active`: tập mới phải chứa mọi tuyến hiện có (chỉ được thêm), thiếu → `409 PROJECT_LINE_LOCKED`; tuyến thêm kiểm như FR-001. Dự án cũ 0 tuyến được thêm tuyến theo luật này.
  - Đổi vùng giữ luật cũ (chỉ Draft, chưa MF01/nhiệm vụ, ngược lại `409 PROJECT_REGION_LOCKED`); mọi tuyến phải thuộc vùng mới.
  - Dự án `Completed`/`Cancelled`: `409 INVALID_PROJECT_STATE` như hiện hành.
- **FR-003 — Kích hoạt.** `POST /projects/{id}/activate` cần ≥ 1 cột đang hoạt động trên các tuyến của dự án, ngược lại `400 PROJECT_SCOPE_REQUIRED`.
- **FR-004 — Cột của MF01.** `POST /pre-mission-assessments`: mọi cột phải đang hoạt động, cùng vùng dự án, nằm trên một tuyến thuộc dự án, sai → `400 TOWER_OUTSIDE_PROJECT_LINE`. Cột trải hơn 1 tuyến hoặc không liền nhau theo `SequenceOrder` (cột ngừng hoạt động không làm đứt đoạn) → `400 TOWERS_NOT_CONTIGUOUS`. Dự án 0 tuyến → `409 PROJECT_LINE_REQUIRED`. Lưu `Sequence` theo thứ tự tuyến.
- **FR-005 — Cột của nhiệm vụ.** `PUT /missions/{id}/towers` và `PUT /missions/{id}/draft` (khi đổi cột) áp đúng luật FR-004 qua cùng helper; giữ luật tập con MF01 (`SCOPE_REASSESSMENT_REQUIRED`) và khóa cột giữa nhiệm vụ đang mở. Nhiệm vụ cũ không thuộc dự án: cột phải cùng 1 tuyến, cùng vùng nhiệm vụ, liền nhau.
- **FR-006 — DTO dự án.** `GET /projects`, `GET /projects/{id}`, response tạo/sửa/kích hoạt: thêm `transmissionLines: [{ id, lineCode, name }]` (sắp theo `lineCode`), bỏ `transmissionLineId`/`transmissionLineCode`/`transmissionLineName`. `towerCount` và `towers[]` tính trên cột đang hoạt động của mọi tuyến dự án, `towers[]` sắp theo mã tuyến rồi `SequenceOrder`. Chỉ số theo nhiệm vụ (BE-REQ-224/228) giữ nguyên.
- **FR-007 — Span.** Không đổi: nhiệm vụ không lưu span; quyền đọc span theo nhiệm vụ suy từ 2 cột đầu mút là mục tiêu (BE-REQ-226 FR-006); báo cáo lỗi trên span giữ luồng hiện hành.
- **FR-008 — Migration `ProjectMultipleLines`.**
  1. Tạo `InspectionProjectLines(ProjectId, TransmissionLineId)`, PK tổ hợp; FK `ProjectId` → `InspectionProjects` (cascade), FK `TransmissionLineId` → `TransmissionLines` (restrict); index `TransmissionLineId`.
  2. Backfill: mỗi dự án có `TransmissionLineId` khác NULL → 1 dòng.
  3. Bỏ `FK_InspectionProjects_TransmissionLines_LineRegion`, `UX_TransmissionLines_Id_RegionId`, FK/index/cột `InspectionProjects.TransmissionLineId`. Luật cùng vùng do service kiểm (FR-001/FR-002) và đổi vùng của tuyến đã gắn dự án vẫn bị chặn (`TransmissionLineCommands`, `HasProjectsAsync` đọc bảng nối).
  4. `Down`: thêm lại cột, chép tuyến nhỏ nhất theo `Id` của mỗi dự án, xóa bảng nối.

## Contract

- `CreateInspectionProjectRequest`, `UpdateInspectionProjectRequest`: `transmissionLineId` → `transmissionLineIds`. `InspectionProjectDto`, `InspectionProjectDetailDto`: 3 trường tuyến đơn → `transmissionLines[]`. Mã lỗi mới: `PROJECT_LINE_LOCKED`.
- VERIFY: cập nhật `openapi.json` → `generate-api-index.mjs` → `HANDOFF.md` D-40; cập nhật `MASTER_SYSTEM_SPEC.md` (mô hình dự án) và ERD.
- FE-REQ-231: sửa dự án gửi `transmissionLineIds` trong `PUT /projects/{id}` (thay `PUT /projects/{id}/towers` đã gỡ ở BE-REQ-226); đọc `transmissionLines[]`; MF01 chọn đoạn cột liền nhau trên 1 tuyến.

## Ngoài phạm vi

- Tuyến đi qua nhiều vùng; dự án nhiều vùng.
- Thêm `Missions.TransmissionLineId` (đã chọn suy từ cột).
- Tách nhỏ `MissionLifecycleService`/`PreMissionAssessmentService`, dọn emergency: sau bảo vệ.

## FR bị thay thế (C-07, Human Owner duyệt 13/12/2026)

- BE-REQ-226 FR-001, FR-002 (1 tuyến/dự án, đổi tuyến chỉ khi Draft, dự án legacy NULL), FR-003 (tuyến đơn), FR-007 (3 trường tuyến đơn), FR-009.1–2 (cột `TransmissionLineId` + FK tổ hợp vùng).
- Test khóa bị ảnh hưởng: xem `acceptance.md` §Test khóa.
