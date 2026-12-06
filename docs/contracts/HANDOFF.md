# BE ↔ FE Contract Handoff

> ≤ 50 dòng: chỉ **trạng thái hiện tại + delta còn mở**. Lịch sử bàn giao cũ: `git log -p docs/contracts/HANDOFF.md`.
> REST: `openapi.json` + `api-index.md` · Quyền: `rbac-matrix.md` · Realtime: `realtime-events.md` · Spec: `docs/MASTER_SYSTEM_SPEC.md` v2.2.

## Trạng thái (2026-12-06)

| Mục | Hiện trạng |
|---|---|
| Spec | `MASTER_SYSTEM_SPEC.md` **v2.2** + `constitution.md` v2.2 **đã áp 2026-12-06** (§4 theo BE-REQ-005); C-04: telemetry **MQTT**, SignalR chỉ `/hubs/notifications` |
| Branch BE | `feat/pr1-drone-bist-premission` (BE-REQ-101 judge-approved, BE-REQ-005 in-progress) — chưa merge `main` |
| OpenAPI | `openapi.json` xuất 2026-12-03 (128 path / 162 op). **Lệch code**, xem D-01 |
| Contract index | `api-index.md` sinh bởi `node scripts/sync/generate-api-index.mjs` — 12 cảnh báo route trùng/legacy (W-01..W-12) |
| File đồng bộ sang FE | `.specify/memory/constitution.md`, `docs/MASTER_SYSTEM_SPEC.md`, `docs/contracts/{openapi.json,api-index.md,rbac-matrix.md,realtime-events.md,HANDOFF.md}` |

## Delta còn mở

| ID | Bên | Delta | Việc cần làm |
|---|---|---|---|
| D-01 ⏳ | BE | `openapi.json` thiếu route đã có trong code: `POST /missions/{id}/dispatch`, `GET\|PUT /missions/{id}/draft`, `PUT /maintenance/tickets/{id}/due-date` | Xuất lại `./scripts/export-openapi.ps1` → chạy generator → commit cả 2 file |
| D-02 ⏳ | BE+FE | Telemetry: code còn SignalR `/hubs/telemetry`; C-04 chốt MQTT RAM-only | Chốt kênh MQTT cho FE (WebSocket broker + auth), FE chỉ nối khi mission `InProgress`, ngắt khi rời màn/`Completed`; rồi gỡ `TelemetryHub` + route Ocelot |
| D-03 | BE+FE | `DroneTelemetryDto` `snake_case` (W-11) vi phạm C-05 | Đổi `camelCase` cùng đợt D-02 |
| D-04 | BE | Phân trang `pageIndex` ở `/anomalies`, `/anomalies/pending`, `/maintenance/tickets` (W-12) | Chuẩn `page`/`pageSize` 1-based; giữ alias tới khi FE đổi |
| D-05 ⏳ | BE | 153/162 op thiếu response schema; 162/162 thiếu đủ `[ProducesResponseType]` 400/401/403/404 | Bổ sung dần khi chạm controller (luật `be-api-contract`) |
| D-06 | FE | Route legacy W-01..W-10 (UAV inspection, detections, upload, notifications/history, consume, reassign không `{assignmentId}`, method alias) | FE chỉ gọi route chuẩn trong `api-index.md`; BE gỡ legacy khi FE xác nhận |
| D-07 ⏳ | Human | `SystemAdmin` bị `403` ở proof/materials/start ticket (chỉ Technician được giao) — trái C-02 "Superuser 100%" | Human Owner xác nhận ngoại lệ hoặc mở lại cho Admin |
| D-08 | BE | FR-006 khóa mission sau dispatch; FR-012 AI upload chưa đọc EXIF; HC-04 bằng chứng NFR telemetry ≤10 s / offline >30 s | Theo `specs/RTM.md` |
| D-09 | BE | DB còn `EmergencyAlerts`, `AlertEscalations`, `IncidentReports`, `InspectionSchedules`, `DroneTelemetry` (không ghi) | Migration drop qua GitHub Actions khi được duyệt (`ERD_v2_2_TARGET_SCHEMA.md`) |
| D-10 | BE | Trước deploy: gán vùng cho user chưa có vùng; kiểm `Mission:CheckInGeofenceRadiusMeters` = 50 trên production | Checklist deploy |
| D-11 | BE | `MASTER_SYSTEM_SPEC.md` §4B (dòng ~238) còn mô tả standalone `STD-` như hiện trạng + link `RBAC_PERMISSIONS.md` đã xóa; standalone đã bỏ từ 30/11 | Sửa ở phiên `SDD_PHASE=SPEC` |

⏳ = chờ Human Owner chốt phương án (chưa sửa code/rule liên quan).

## Quy ước ghi delta mới

- 1 dòng / delta: `D-xx | Bên | Hành vi đổi (route, mã lỗi, event) | Việc bên kia làm`. Đóng delta = xóa dòng (git giữ lịch sử).
- Đổi REST → xuất lại `openapi.json` + chạy generator trong cùng PR.
