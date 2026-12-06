# BE ↔ FE Contract Handoff

> ≤ 50 dòng: chỉ **trạng thái hiện tại + delta còn mở**. Lịch sử bàn giao cũ: `git log -p docs/contracts/HANDOFF.md`.
> REST: `openapi.json` + `api-index.md` · Quyền: `rbac-matrix.md` · Realtime: `realtime-events.md` · Spec: `docs/MASTER_SYSTEM_SPEC.md` v2.2.

## Trạng thái (2026-12-06)

| Mục | Hiện trạng |
|---|---|
| Spec | `MASTER_SYSTEM_SPEC.md` **v2.2** + `constitution.md` v2.2 **đã áp 2026-12-06** (§4 theo BE-REQ-005); C-04: telemetry **MQTT**, SignalR chỉ `/hubs/notifications` |
| Branch BE | `feat/pr1-drone-bist-premission` (BE-REQ-101 judge-approved, BE-REQ-005 in-progress) — chưa merge `main` |
| OpenAPI | `openapi.json` xuất lại **2026-12-06** từ code `1dfd0e3` qua Gateway (131 path / 166 op) — khớp code |
| Contract index | `api-index.md` sinh bởi `node scripts/sync/generate-api-index.mjs` — 12 cảnh báo route trùng/legacy (W-01..W-12) |
| File đồng bộ sang FE | `.specify/memory/constitution.md`, `docs/MASTER_SYSTEM_SPEC.md`, `docs/contracts/{openapi.json,api-index.md,rbac-matrix.md,realtime-events.md,HANDOFF.md}` |

## Delta còn mở

| ID | Bên | Delta | Việc cần làm |
|---|---|---|---|
| D-12 | FE | Export 2026-12-06 lộ lệch schema: `CreateAssessmentRequest`/`ReEvaluateAssessmentRequest` bỏ `droneIds` (ReEvaluate thêm `maxDronesLimit, plannedStart, plannedEnd`); `CreateMissionFromAssessmentRequest` thêm `saveAsDraft`; `Create/UpdateRegionRequest` thêm `code, name, resolvedName`; `GET /maintenance/tickets` thêm `search`; mới: `PUT /maintenance/tickets/{id}/due-date`, `GET|PUT /missions/{id}/draft`, `POST /missions/{id}/dispatch` | FE đối chiếu model/service với `openapi.json` |
| D-02 | BE+FE | Telemetry: FE nối **thẳng** MQTT broker qua WSS (không qua BE/SignalR); BE còn `/hubs/telemetry` | **Đã chốt (demo):** giữ luồng WSS **nếu** broker ACL chỉ cho đọc topic `drone/{droneCode}/telemetry` của mission user được xem; nếu broker không giới hạn được → chuyển qua BE bridge. **Chưa gỡ** `TelemetryHub` + route Ocelot tới khi kiểm thử xong |
| SEC-01 | FE+Ops | Credential broker đang commit trong FE `src/environments/environment.ts` | Xoay credential cũ; dùng token ngắn hạn cấp theo user/mission. Biến build FE **không** giấu được secret |
| D-03 | BE+FE | `DroneTelemetryDto` `snake_case` (W-11) vi phạm C-05 | Đổi `camelCase` cùng đợt D-02 |
| D-04 | BE | Phân trang `pageIndex` ở `/anomalies`, `/anomalies/pending`, `/maintenance/tickets` (W-12) | Chuẩn `page`/`pageSize` 1-based; giữ alias tới khi FE đổi |
| D-05 | BE | 153/162 op thiếu response schema; 162/162 thiếu đủ `[ProducesResponseType]` 400/401/403/404 | **Đã chốt:** bổ sung dần khi sửa endpoint (luật `be-api-contract`) |
| D-06 | FE | Route legacy W-01..W-10 (UAV inspection, detections, upload, notifications/history, consume, reassign không `{assignmentId}`, method alias) | FE chỉ gọi route chuẩn trong `api-index.md`; BE gỡ legacy khi FE xác nhận |
| D-07 | BE | `SystemAdmin` nhận `403 TICKET_WORK_REQUIRES_TECHNICIAN` ở start, gửi nghiệm thu, proof, materials | **Đã chốt:** giữ 403 (ngoại lệ C-02, `rbac-matrix.md` R2). Còn chờ sửa câu chữ C-02 ở pha `SPEC` |
| D-08 | BE | FR-006 khóa mission sau dispatch; FR-012 AI upload chưa đọc EXIF; HC-04 bằng chứng NFR telemetry ≤10 s / offline >30 s | Theo `specs/RTM.md` |
| D-09 | BE | DB còn `EmergencyAlerts`, `AlertEscalations`, `IncidentReports`, `InspectionSchedules`, `DroneTelemetry` (không ghi) | Migration drop qua GitHub Actions khi được duyệt (`ERD_v2_2_TARGET_SCHEMA.md`) |
| D-10 | BE | Trước deploy: gán vùng cho user chưa có vùng; kiểm `Mission:CheckInGeofenceRadiusMeters` = 50 trên production | Checklist deploy |
| D-11 | BE | `MASTER_SYSTEM_SPEC.md` §4B (dòng ~238) còn mô tả standalone `STD-` như hiện trạng + link `RBAC_PERMISSIONS.md` đã xóa; standalone đã bỏ từ 30/11 | Sửa ở phiên `SDD_PHASE=SPEC` |

D-01 đóng 2026-12-06 (export lại). Quyết định Human Owner 2026-12-06: D-02, D-05, D-07, SEC-01. Đồng bộ FE: branch riêng, đúng pha SDD, trộn có chọn lọc (không ghi đè cả bộ).

## Quy ước ghi delta mới

- 1 dòng / delta: `D-xx | Bên | Hành vi đổi (route, mã lỗi, event) | Việc bên kia làm`. Đóng delta = xóa dòng (git giữ lịch sử).
- Đổi REST → xuất lại `openapi.json` + chạy generator trong cùng PR.
