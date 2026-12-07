# BE ↔ FE Contract Handoff

> ≤ 50 dòng: chỉ **trạng thái hiện tại + delta còn mở**. Lịch sử bàn giao cũ: `git log -p docs/contracts/HANDOFF.md`.
> REST: `openapi.json` + `api-index.md` · Quyền: `rbac-matrix.md` · Realtime: `realtime-events.md` · Spec: `docs/MASTER_SYSTEM_SPEC.md` v2.2.

## Trạng thái (2026-12-06)

| Mục | Hiện trạng |
|---|---|
| Spec | `MASTER_SYSTEM_SPEC.md` (v2.2 + **V3 đã chốt `2026-12-06`** — supersede `FR-012..015`, bổ sung `FR-008` của `BE-REQ-005`) + `constitution.md` **v3.0 đã áp** |
| Branch BE | `spec/v3-scope` (BE-REQ-201..204 đã JUDGE; **BE-REQ-205 xong pha CODE/VERIFY** chờ JUDGE; migrations `AddTransmissionLinesAndSpans`, `AddInspectionProjectsAndMissionSpans`, `AddFieldReportsAndAnomalyMedia`, `AddMaintenanceTicketV3FieldsAndReworks`, `AddAnalystIndependentAiMediaStates` chờ apply qua GitHub Actions); code nền tại `feat/pr1-drone-bist-premission` |
| OpenAPI | `openapi.json` cập nhật **2026-12-07** (`BE-REQ-203` field reports; `BE-REQ-204` `/materials` `410 Gone`; `BE-REQ-205` mở rộng `GET /inspections/mission/{missionId}` & 3 route Analyst `/mark-clean`, `/captured-frames`, `/manual-anomalies`, `/complete` `409`) |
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
| D-07 | BE | `SystemAdmin` nhận `403 TICKET_WORK_REQUIRES_TECHNICIAN` ở start, gửi nghiệm thu, proof, materials | **Đã chốt:** giữ 403 (ngoại lệ C-02, `rbac-matrix.md` R2) — constitution/spec đã áp 2026-12-06. |
| D-08 | BE | FR-006 khóa mission sau dispatch; FR-012 AI upload chưa đọc EXIF; HC-04 bằng chứng NFR telemetry ≤10 s / offline >30 s | Theo `specs/RTM.md` |
| D-09 | BE | DB còn `EmergencyAlerts`, `AlertEscalations`, `IncidentReports`, `InspectionSchedules`, `DroneTelemetry` (không ghi) | Migration drop qua GitHub Actions khi được duyệt (`ERD_v2_2_TARGET_SCHEMA.md`) |
| D-10 | BE | Trước deploy: gán vùng cho user chưa có vùng; kiểm `Mission:CheckInGeofenceRadiusMeters` = 50 trên production | Checklist deploy |
| D-13 | FE | V3 (`BE-REQ-201` đã xong pha `CODE`): Thêm `/lines*`, `/lines/{id}/towers/reorder`, `/spans[/{id}]` (`includeInactive`), mở rộng `/towers*` & `/gis/infrastructure` (`poleType→towerType`, `transmissionLineId` nullable DB/bắt buộc API V3, CSV 7 cột, `SpanCode` `<LineCode>:<From>-<To>`, bật lại không tự nối, sort `CreatedAt DESC,Id DESC` + `sortBy=sequenceOrder`); đọc ID ngoài vùng `404`, ghi sai vùng `403`, `409 RESOURCE_IN_ACTIVE_MISSION`/`LINE_HAS_TOWERS` | FE cập nhật model Angular & bản đồ MapLibre theo `openapi.json` + `api-index.md` sau khi BE merge |
| D-14 | FE | V3 (`BE-REQ-202` đã xong pha `CODE`/`VERIFY`): Thêm `/projects*` (chỉ Admin/Manager; 3 role thực thi `403`), `/projects/{id}/towers`, `activate`/`complete`/`cancel`, `makeup-towers`; bắt buộc `projectId` trên `POST /pre-mission-assessments` (`400 PROJECT_REQUIRED`), nhúng `projectId`/`projectCode`/`projectName` read-only vào MF01 & Mission DTO; giữ/nhả cột theo Project tại `Dispatch`/`create-mission` (`409 TOWER_LOCKED_IN_PROJECT`), snapshot `MissionSpans` (`GET /missions/{id}` trả `spans[]`), khóa `PUT /missions/{id}/towers` sau `Dispatch` (`409 MISSION_LOCKED_AFTER_DISPATCH`), chặn đóng/hủy dự án còn mission mở (`409 PROJECT_HAS_ACTIVE_MISSIONS`) & đóng non-100% bắt buộc `earlyCloseReason` | FE đồng bộ model Dự án, filter MF01/Mission và UI bay bù theo `openapi.json` + `api-index.md` sau khi BE merge |
| D-15 | FE | V3 (`BE-REQ-203` đã xong pha `CODE`/`VERIFY`): `DetectedAnomaly` thêm `targetAssetType` (`Tower\|Span`), `spanId`, `sourceTicketId`, `reportedById`, `severity`, `description`, `MediaId` nullable + bảng `AnomalyMedia`, `InspectionMedia.Source` (`UavFlight\|FieldReport\|ManualFrame`), mã `OTHER` (`SystemSettings` 0.6/1.0 & 7d/1d, bỏ qua gRPC), giữ `"Confirmed"`; thêm `GET /defect-categories`, `GET/POST /field-reports` theo `UserGeographicScopes` trực tiếp (không GPS/FastAPI), Emergency notify Analyst | FE đồng bộ màn hình danh sách/tạo báo lỗi hiện trường & chọn Tower/Span khi duyệt anomaly theo `openapi.json` + `api-index.md` sau khi BE merge |
| D-16 | FE | V3 (`BE-REQ-204` đã xong pha `CODE`/`VERIFY`): `POST /maintenance/tickets/{id}/materials` → **`410 Gone`** (giữ đọc `MaterialLogs` trong `GET`); `POST /maintenance/tickets` bắt buộc `Confirmed` + chưa có phiếu mở (tự điền `missionId`/`projectId`, `technicianId` optional); giữ `StartedAt`/`actualStartedAt` lần đầu; `PendingVerification` bắt buộc ảnh `Before`+`After` + `rootCause`/`correctiveAction`/`executionMethod` (`PowerCut\|Hotline`)/`actualCompletedAt`; `close` bắt buộc `verificationNotes`; rework ghi `MaintenanceTicketReworks`; hỗ trợ `page` 1-based | FE gỡ tab nhập vật tư, giữ bảng `materialLogs` read-only, cập nhật form nghiệm thu/đóng/rework theo `openapi.json` + `api-index.md` sau khi BE merge |
| D-17 | FE | V3 (`BE-REQ-205` đã xong pha `CODE`/`VERIFY`): Mở rộng `GET /inspections/mission/{missionId}` trả đủ mọi media (kể cả 0 lỗi & frame cắt) + `source`, `aiProcessingStatus`, `reviewStatus`, `parentMediaId`, `timestampSeconds`, `reviewedById`, `reviewedAt`, `detectedAnomalies[]` (`targetAssetType`, `spanId`); thêm `POST /missions/{missionId}/media/{mediaId}/{mark-clean,captured-frames,manual-anomalies}` cho `Analyst` tại `InProgress\|Suspended\|Completed` (`409 MISSION_CANCELLED`, `MEDIA_HAS_UNREJECTED_ANOMALIES`, `MEDIA_LOCKED_CLEAN`, `400 PARENT_MEDIA_NOT_VIDEO`); `POST /missions/{id}/complete` bổ sung `FR-008` (`409 MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW` nếu 0 media xong AI/thẩm định → `Cancel` trực tiếp từ `InProgress`) | FE cập nhật UI Analyst độc lập AI, công cụ cắt frame `<canvas>` và luồng hủy khi không có media hợp lệ theo `openapi.json` + `api-index.md` sau khi BE merge |
| D-18 | BE+FE | V3 (`BE-REQ-206`): `/reports*` V3 chỉ `Manager` (trong vùng) + `SystemAdmin` (`Inspector`/`Analyst`/`Technician` → `403`); 2 PDF bất biến (Mission Audit Snapshot có version & Biên bản Nghiệm thu Ticket `Closed`); hoãn Excel/Tổng hợp | **Đã chốt (supersede `FR-015`):** chờ lập spec `BE-REQ-206`; BE triển khai snapshot, FE giới hạn menu & bỏ nút Excel |

D-01 đóng 2026-12-06 (export lại). Quyết định Human Owner 2026-12-06: D-02, D-05, D-07, SEC-01. Đồng bộ FE: branch riêng, đúng pha SDD, trộn có chọn lọc (không ghi đè cả bộ).

## Quy ước ghi delta mới

- 1 dòng / delta: `D-xx | Bên | Hành vi đổi (route, mã lỗi, event) | Việc bên kia làm`. Đóng delta = xóa dòng (git giữ lịch sử).
- Đổi REST → xuất lại `openapi.json` + chạy generator trong cùng PR.
