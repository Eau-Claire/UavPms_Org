# [BE-REQ-228] Dọn nghiệp vụ thừa: bỏ tiến độ theo cột, cảnh báo khẩn do AI tự sinh và cột/bảng không dùng

- **Req ID**: `BE-REQ-228`
- **Status**: `FROZEN` (Human Owner duyệt 2026-12-12, chat: "oke giữ cả hai, chốt FROZEN" — approval `OWNER-APPROVAL-228-1212`)
- **Risk Tier**: `Tier 1 (Migration + contract FE)`
- **Owner (BA/PO)**: Human Owner (chat 2026-12-12)
- **Named Approver (Judge / Human Owner)**: Human Owner
- **Human-Approval-Required Zones Touched**: `Production Migration`
- **Baseline**: sau `BE-REQ-226` (cùng đợt phát hành với FE-REQ-227) · FE đối ứng: `FE-REQ-229`

---

## 1. Problem & Goal

Nghiệp vụ thực tế (Human Owner chốt 2026-12-12):

1. **Không có bay bù và không kiểm tra/ghi nhận từng cột.** Một nhiệm vụ phủ một đoạn cột liền nhau trên một tuyến
   (BE-REQ-226); tiến độ dự án tính theo nhiệm vụ (BE-REQ-224, cơ sở `mission`). Code vẫn còn trạng thái kiểm tra
   từng cột, route ghi tiến độ cột, tiến độ cột của dự án và cơ chế cutover cột/nhiệm vụ.
2. **Không còn cảnh báo khẩn do AI (edge/realtime) tự sinh.** Giữ nguyên: mức độ khiếm khuyết
   (`Normal`/`Emergency`, `IsEmergencyClass` của loại lỗi), 4 mức ưu tiên phiếu bảo trì, ưu tiên nhiệm vụ
   (`Normal`/`High`/`Emergency`, `IsImmediate`, lý do, loại lỗi ưu tiên).
3. **Cột/bảng/cấu hình không còn dùng** làm schema và tài liệu sai sự thật.

Mục tiêu: BE chỉ còn đúng nghiệp vụ trên, DB sạch, FE nhận hợp đồng rõ ràng một lần.

---

## 2. Hard Constraints

- **HC-01**: Giữ `C-01..C-07`; `SystemAdmin` bỏ qua lọc vùng; DB lưu UTC, giờ hiển thị cho người dùng là giờ Việt Nam.
- **HC-02**: Không sửa lịch sử đã phát hành: snapshot `Reports` (JSON đã niêm phong) giữ nguyên nội dung; PDF dựng lại
  từ snapshot chỉ được đổi cách trình bày.
- **HC-03**: Migration chỉ trong OperationsService, bỏ bảng/cột qua EF migration (không `DROP` tay), backup trước khi
  áp prod, áp cùng lúc deploy BE + FE.
- **HC-04**: Không đổi luật phân quyền/vùng; route bị gỡ trả `404/405`, route còn lại giữ envelope `ApiResponse`.

---

## 3. Functional Requirements

### Nhóm A — Bỏ tiến độ theo cột (supersede BE-REQ-226 FR-007 và phần tiến độ cột của BE-REQ-224)

- **FR-001 [Event]**: WHEN gọi `PUT /missions/{id}/targets/{towerId}/inspection`, THE OperationsService SHALL trả
  `404/405` (gỡ route cùng `RecordTargetProgressRequest`).
- **FR-002 [Event]**: WHEN Complete Mission, THE `MissionLifecycleService` SHALL không ghi trạng thái từng cột;
  `MissionTargets` chỉ còn `MissionId, TowerId, Sequence` (+ audit) — bỏ cột `InspectionStatus`, `Notes`.
- **FR-003 [Event]**: WHEN GET danh sách/chi tiết dự án hoặc Complete dự án, THE `InspectionProjectService` SHALL chỉ
  trả tiến độ theo nhiệm vụ (`completedMissionCount`, `eligibleMissionCount`, `draftMissionCount`,
  `cancelledMissionCount`, `missionProgressPercent`, `canComplete`, `requiresScopeReductionReason`) và phạm vi tuyến
  (`transmissionLineId/Code/Name`, `towerCount` = số cột hoạt động của tuyến, `towers[]` chỉ gồm thông tin cột);
  bỏ `progressBasis`, `totalScopeTowerCount`, `inspectedTowerCount`, `progressPercent`, `towers[].isInspected`,
  `towers[].lastConfirmedAt`.
- **FR-004 [Event]**: WHEN GET chi tiết nhiệm vụ, THE handler SHALL bỏ `showsTowerProgress` và trạng thái từng target;
  `targets` chỉ còn cột + thứ tự.
- **FR-005 [State]**: THE OperationsService SHALL bỏ cơ chế cutover `InspectionProjects:MissionProgressCutoverUtc`
  (`ProjectMissionProgressCutover`): mọi dự án, kể cả dự án cũ, tính theo nhiệm vụ.
- **FR-006 [Event]**: WHEN tạo snapshot/PDF biên bản nhiệm vụ mới, THE `ReportSnapshotCapture`/`ReportV3Pdf` SHALL liệt
  kê tuyến/cột của nhiệm vụ không kèm "Kết quả" từng cột; tóm tắt bỏ ô "Đã kiểm tra". Snapshot cũ có "Kết quả" vẫn
  mở được (PDF không hiển thị cột đó).

### Nhóm B — Bỏ cảnh báo khẩn do AI tự sinh

- **FR-007 [Event]**: WHEN AI trả kết quả detection, THE `ProcessAiAnalysisResultCommandHandler` /
  `DetectionEvaluationEngine` SHALL vẫn tính `Severity` như hiện tại nhưng không còn quyết định
  `RequiresImmediateAlert` và không phát thông báo "cảnh báo khẩn" tức thì; thông báo kết quả AI thường giữ nguyên.
- **FR-008 [Event]**: THE hệ thống SHALL gỡ phần còn sót của EmergencyAlert cũ: entity/enum `EmergencyAlert*`
  (AIInspectionService, Shared), repository tiêm tùy chọn, trường `emergencyAlertId` trong DTO detection/mission,
  `NotificationType.EmergencyAlert`, lớp "cảnh báo khẩn" trong GIS/monitor.
- **FR-009 [Config]**: WHERE khoá SystemSettings chỉ phục vụ cảnh báo khẩn tức thì, THE migration dữ liệu SHALL xoá
  khoá đó; khoá dùng để tính `Severity`/`riskScore`/SLA phiếu/nhắc thẩm định giữ nguyên.

### Nhóm C — Cột/bảng/cấu hình không dùng

- **FR-010 [Event]**: THE migration `LegacyCleanup` SHALL bỏ `Missions.ScheduleId` (bảng lịch đã bỏ ở BE-REQ-206,
  prod 100% null), bảng `MaterialLogs` (không còn API từ BE-REQ-204b, prod 0 dòng), cột `MissionTargets.InspectionStatus`,
  `MissionTargets.Notes`; DTO nhiệm vụ bỏ `routeData`, `scheduleId`, `scheduleName`.
- **FR-011 [Event]**: THE repo SHALL bỏ cấu hình `MockAI__Enabled` trong `docker-compose*.yml` và mô tả Mock AI trong
  `docs/service-architecture.md` (code Mock AI đã gỡ; `C-03` cấm mock).
- **FR-012 [Error]**: IF FE còn gửi trường đã bỏ, THEN THE API SHALL bỏ qua trường thừa (không 500); route đã gỡ trả
  `404/405`.

---

## 4. Contract Targets

- **Route gỡ**: `PUT /missions/{id}/targets/{towerId}/inspection`.
- **DTO đổi**: `InspectionProjectDto`, `InspectionProjectDetailDto`, `ProjectTowerDto`, `MissionDto`
  (`showsTowerProgress`, `targets[].inspectionStatus/notes`, `routeData`, `scheduleId`, `scheduleName`,
  `emergencyAlertId`), DTO detection AI (`emergencyAlertId`, cờ cảnh báo tức thì).
- **DB**: migration `LegacyCleanup` (FR-002, FR-010) + xoá khoá SystemSettings theo FR-009; check
  `CK_MissionTargets_InspectionStatus` bỏ theo cột.
- **Realtime**: bỏ loại thông báo `EmergencyAlert` trong `realtime-events.md`.
- **Đồng bộ**: openapi → api-index → HANDOFF `D-34`; rbac-matrix (gỡ route), ERD, MASTER_SYSTEM_SPEC.

## 5. Out of Scope

- Mức độ khiếm khuyết, `IsEmergencyClass`, ưu tiên phiếu bảo trì (4 mức), ưu tiên/`IsImmediate`/lý do/loại lỗi ưu tiên
  của nhiệm vụ: **giữ nguyên** theo Human Owner.
- `Missions.Boundary`, `Missions.TriggerReason`, `MissionPriorityDefects`: giữ.
- Sửa nội dung snapshot báo cáo đã phát hành (vd. span dư trong `BC-E7D0EEA5C0CB`): không sửa (HC-02).

## 6. Quyết định đã chốt

- **Q1 = Giữ**: job nhắc thẩm định lỗi khẩn quá hạn (`EmergencyDefectReviewOverdue`, `Reminder:EmergencyReviewMinutes`)
  dựa trên `Severity = Emergency`, không phải cảnh báo tức thì.
- **Q2 = Giữ**: kết quả edge được bản cloud thay thế (`SupersededById`).
