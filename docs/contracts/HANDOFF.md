# BE ↔ FE Contract Handoff Log (Codex / Claude ↔ Antigravity)

> **Quy tắc**: Giữ file này ngắn gọn (≤ 50 dòng). Mọi thay đổi phát sinh giữa **Backend (`D:\UavPms_BEE`)** và **Frontend (`d:\UavPms_FEE`)** ngoài `openapi.json` (SignalR events, mã lỗi, RBAC, bug chéo) đều ghi ngắn tại đây.
> **Hợp đồng REST chính**: `docs/contracts/openapi.json` (do Backend xuất sau mỗi đợt đổi REST).

## Trạng thái đồng bộ hiện tại
- **Master Spec**: `docs/MASTER_SYSTEM_SPEC.md` (**v2.2** — §4 theo BE-REQ-005 `2026-11-29`; v2.0 khóa `2026-11-27`).
- **Kế hoạch BA & Prompt Mẫu**: `docs/TEAM_MVP_ACTION_PLAN.md` (**v2.0**) *(chưa có trong repo BE)*.
- **OpenAPI Contract**: `docs/contracts/openapi.json` — xuất lần đầu `2026-11-29` từ Gateway production (`/swagger/v1/swagger.json`, OpenAPI 3.0.1, 140 path), qua đủ kiểm tra của `scripts/export-openapi.ps1`. Phân quyền theo vùng (BE-REQ-005) không đổi schema nên file vẫn đúng sau khi merge; bản chính thức v1.0 vẫn chốt ở PR Lớn 4.
- **Đợt hiện hành**: **PR Lớn 1 (Mainflow-First)**: BE chạy `BE-REQ-101` (Drone Detail BIST/FC + nhập tay cho Technician/SystemAdmin + bỏ BIST khỏi MF01 + MF01 chỉ chọn số lượng nhân sự); FE chạy song song `FE-REQ-004` `PR-1b2` (nốt 2 màn PMTiles Pre-Mission) → nối tiếp `FE-REQ-101`.
- **Harness v2.0**: Đã dựng `.specify/memory/constitution.md`, `CLAUDE.md`, `.claude/hooks/` (`exit 2`), `.codex/config.toml`, EARS `_template/`, và `d:\UavPms_Holdout\`.

## Nhật ký bàn giao (Mới nhất ở trên)

- **[BE 02/12 rà RBAC + GPS ảnh]** *(FE làm theo)*:
  - Vùng: `POST /regions` và `DELETE /regions/{id}` chỉ SystemAdmin; Manager chỉ `PUT /regions/{id}`. Báo cáo (`GET /reports*`) bỏ Technician. `POST /missions/{id}/assignments/accept|postpone` bỏ Manager; `POST /missions/{id}/start|confirm` chỉ SystemAdmin + Inspector (trước đây Manager vào được nhưng service luôn chặn).
  - Upload ảnh: GPS trong EXIF luôn thắng `latitude`/`longitude` FE gửi; FE chỉ gửi tọa độ thật của thiết bị, không gửi giá trị mẫu. Lỗi AI trên ảnh trả `gps` = vị trí chụp của ảnh.
- **[BE 02/12 luật vận hành từ SystemSettings]** *(FE làm theo)*: SystemSettings vẫn chỉ SystemAdmin đọc/sửa; role khác nhận giá trị qua kết quả nghiệp vụ (ước tính GIS trả thông số bay, lỗi upload ghi giới hạn MB).
  - Key mới: `Assessment:AverageSpeedKmh` (36), `Assessment:ReserveBatteryPercent` (20), `Assessment:InspectionMinutesPerTower` (3), `Assessment:MaxSplitFlights` (4), `Assessment:FallbackTowerSpacingKm` (0.35), `Media:MaxUploadSizeMb` (50, không vượt trần máy chủ 50 MB). Ước tính GIS MF01 trả `averageSpeedKmh`/`reserveBatteryPercent`/`inspectionMinutesPerAsset` theo DB.
- **[BE 02/12 video GPS]**: Lỗi trong video tự có `location` + `towerId` (cột mục tiêu gần nhất) khi MP4 có luồng phụ đề GPS của DJI (bật "Video Caption" trên drone); không cần gửi gì thêm. Không có thì `towerId: null` như cũ. Migration `AddInspectionMediaGpsTrack` (cột `InspectionMedia.GpsTrackJson` jsonb null).
- **[BE 02/12 bug FE]**: `GET /missions/{id}`, `GET /missions`, `GET /missions/my` và `PUT /missions/{id}` trả thêm `preMissionAssessmentId` (null khi không có / đã hủy) và `preMissionAssessmentCode` (`PMA-XXXXXXXX`, cùng mã với API hồ sơ đánh giá).
- **[BE 02/12][2026-12-02]** *(FE làm theo)*: `POST /missions/{id}/media` và `POST /inspections/upload` **bỏ trường `towerId`** (BE tự gắn cột; FE gửi thừa thì bị bỏ qua). Có GPS (EXIF hoặc `latitude`/`longitude` thiết bị) → cột mục tiêu gần nhất; không có GPS → `towerId: null`, Analyst gắn qua `PUT /anomalies/{id}/tower` (gợi ý `GET /anomalies/{id}/tower-suggestions`). FE bỏ ô chọn cột ở màn upload. Không OCR tọa độ in trên ảnh; frame video chưa có GPS.
- **[BE 01/12 tối][2026-12-01]**: Bỏ bí danh `POST /missions/{id}/flight-logs` (dùng `POST /flight-log`, `GET /flight-logs` giữ nguyên). Bỏ bản tin hằng ngày `DailySummary`. Phiếu tự sinh: thông báo cho Manager giờ đẩy chuông ngay. Ngưỡng gió MF01 đọc `Assessment:MaxWindMetersPerSecond` (mặc định 12), hạn thiết bị tin cậy theo `Auth:DeviceTrustDays`; key timeout AI đổi thành `Ai:RunTimeoutMinutes`.
- **[BE 01/12][2026-12-01]** *(FE làm theo)*:
  - `POST /towers/import` hết lỗi 500. Dòng lỗi (tọa độ ngoài `[-90,90]`/`[-180,180]`, CSV thiếu cột, mã cột đã có ở vùng khác) được tính vào `skippedCount`.
  - **BRL-09**: phiếu tự sinh khi duyệt defect luôn `Open`, `technicianId: null`. Manager/SystemAdmin giao qua `PUT /maintenance/tickets/{id}/assign`. Bỏ chữ "đã tự giao".
  - **SignalR phiếu bảo trì**: sự kiện `MaintenanceTicketEvent` `{ ticketId, ticketCode, type, status, missionId, managerId, technicianId, timestamp }`, với `type` ∈ `MaintenanceTicketCreated|Assigned|StatusChanged|MaintenanceProofUploaded|MaintenanceTicketClosed`.
    - Gửi tới `user:{manager}`, `user:{technician}`, `mission_{id}`, cùng các nhóm mới `maintenance_{ticketId}` (gọi `JoinMaintenanceGroup`/`LeaveMaintenanceGroup`; chỉ bên liên quan của phiếu hoặc SystemAdmin) và `maintenance` (gọi `JoinMaintenanceListGroup`; chỉ SystemAdmin).
    - Nhận sự kiện thì FE gọi lại `GET /maintenance/tickets/{id}`.
    - Bắt đầu sửa, gửi nghiệm thu, trả làm lại và đóng phiếu giờ đẩy `NotificationReceived` (chuông). Bỏ `MAINTENANCE_TASK_STATUS_CHANGED` của `MissionLifecycleEvent`.
  - **Auth**:
    - JWT `exp` theo `Auth:AccessTokenExpiryMinutes`.
    - `POST /auth/login` (khi `otpRequired`) và `POST /auth/otp/send` trả `otpExpiresInSeconds`, `otpExpiresAt`, `resendCooldownSeconds`. FE đếm ngược theo các trường này.
    - Setting đổi là áp dụng ngay ở Identity/AI (bỏ cache 60s). Ngưỡng `Ai:*` dùng cho chấm điểm.
    - Ẩn khỏi danh sách setting: `Ai:DefaultPreferredModel`, `Ai:TimeoutSeconds`, `Schedule:DefaultPlannedDurationHours`.
  - `POST /missions/{id}/media`: không gửi `towerId`/`capturedAt` thì BE lấy GPS và giờ chụp từ EXIF, gắn cột mục tiêu gần nhất (không còn tự gắn cột 1).
- **[BE-REQ-005 RBAC theo vùng][2026-11-29]** *(branch `feat/rbac-region-scope`, chưa merge)*: Spec §4 lên **v2.2** theo BD-02/06/07/11/12. Không đổi URL/schema. Vùng = chỉ vùng gán trực tiếp; Inspector/Analyst/Technician cần assignment **và** vùng; Technician không CRUD UAV; mọi role đọc MF01 trong vùng; telemetry chỉ Admin/Manager/Inspector được giao; báo cáo theo vùng; standalone `STD-` cách ly. **FE làm theo** (bản mới thay bản 28/11): [`FE_HANDOFF_RBAC_REGION_SCOPE.md`](FE_HANDOFF_RBAC_REGION_SCOPE.md).
- **[BE-REQ-101 Contract Lock][2026-11-28]**: Khóa & **Codex R3 APPROVE** REST PR 1 (`OperationsService`):
  - `POST /api/v1/uavs/{droneId}/inspections` (`SystemAdmin` + `Technician` trong vùng): nhận `sourceType: manual|fc|bist`, `conclusion: Passed|Failed`, `notes`, `metrics[]`, bỏ `preMissionAssessmentId`; trả `readiness: Ready|MaintenanceRequired` (`Healthy`/`Passed` = `Ready`, còn lại = `MaintenanceRequired`). `GET /api/v1/uavs/{droneId}/inspections/latest`, `GET /api/v1/drones/{id}/technical-inspections` (`DESC`, `Analyst` `403`), `GET /api/v1/drones/eligible` (lọc `UserGeographicScopes`, ngoại lệ `SystemAdmin`). `BRL-02`: ghép FC cấm tự gỡ ở Drone khác (`409 FC_ALREADY_PAIRED`), không bịa firmware `"Betaflight"`. `BRL-04`: `basic-technical-check` giữ số đo thật (`connected` boolean, không bịa `0%`), thiếu mục bắt buộc trả `status: Incomplete`, `readiness: MaintenanceRequired`, `missingMetrics[]` để FE báo đỏ & vẫn cho nhập tay bổ sung; chỉ `400 METRICS_REQUIRED` khi rỗng hoàn toàn.
  - `POST /api/v1/pre-mission-assessments` & `/{id}/re-evaluate`: nhận `inspectorCount`, `analystCount`, `technicianCount` (`>=1`, lưu `Findings` jsonb, lỗi `400 INVALID_ROLE_HEADCOUNT`), `droneIds[]` (chỉ Drone `Ready` cùng vùng `BRL-01` cả `SystemAdmin` — `409 DRONE_REGION_MISMATCH`/`DRONE_NOT_READY`), `idempotencyKey` đối chiếu cả `droneIds[]` & 3 headcount (`409 IDEMPOTENCY_KEY_REUSED`); `BRL-03`: `/re-evaluate` không gửi `droneIds[]` tự loại Drone lệch vùng/hỏng rồi tính lại; trần hiệu lực `<= 7 ngày`.
- **[PR1 Kickoff][2026-11-27]**: Khóa Spec & Gate 5 cho `BE-REQ-101` và `FE-REQ-101`; thứ tự mới chốt Mainflow trước (PR 1→4), Auth/Silent Refresh/OTP chốt cuối ở PR Lớn 5.

- **[v2.0 Spec Lock][2026-11-27]**: Đã khóa đặc tả v2.0 cho cả BE & FE:
  1. **`SystemAdmin`** toàn quyền 100% (không giới hạn vùng) & cấu hình `SystemSettings` (Check-in `50m`, ngưỡng Pre-Mission, Hangfire cron, upload `20MB`/`200MB`, token TTL).
  2. **BIST / Sức khỏe Drone / FC** (kể cả nhập tay) chuyển sang **Chi tiết Drone** (`Technician` + `SystemAdmin`), bỏ khỏi Pre-Mission. MF01 chọn số lượng từng role → MF02 chọn đích danh 3 role (`Inspector`, `Analyst`, `Technician`) → cả 3 `Accept` → chỉ `Inspector` (`+ SystemAdmin`) Check-in GPS `≤ 50m` tại Cột 1 + BE phát SignalR realtime.
  3. **Telemetry MF03**: qua SignalR `/hubs/telemetry` (RAM-only, delay `≤ 10s`, không script giả lập, không ghi DB `DroneTelemetry`).
  4. **Upload Ảnh/Video & Review**: Ảnh đọc EXIF GPS / Video chụp frame lỗi GPS live → tự gắn cột gần nhất (không ép chọn cột khi upload, cho đổi tay); mọi thành viên Mission **Xem** defect (`Analyst` Mission / `SystemAdmin` **Duyệt**); bỏ chữ `"AI Review"` sau duyệt, xóa `N/A`, đồng nhất UI, BBox chuẩn `0..100%`.
  5. **Maintenance, Notification & Lists**: `Approve` defect Mission → tự gán `MaintenanceTicket` (`Assigned`) cho `Technician` của Mission; Notification chia đúng role + chống duplicate popup (BE 1 event + `Distinct`, FE dedupe theo ID); mọi List mặc định mới nhất lên đầu; FE thêm Silent Refresh Token.
- **[BE][2026-11-27]**: Đã duyệt `H`, `C1`, `C2a` (+ fix `deploy.yml` báo thiếu `RABBITMQ_USER`/`RABBITMQ_PASSWORD`/`REDIS_PASSWORD` trên VPS `.env`), `C2b`, `C3a`, `G1` (P0-5), `N1` (P0-3). Tiếp tục `P0-4` (`N2+N3`) → `P0-1`, `P0-2`, `CU` (`C3b` hoãn cuối Đợt 1; server `uavpms.ddns.net` giữ ổn định).
- **[FE][2026-11-27]**: Xong `FE-REQ-002` (Lint/Utils), `FE-REQ-003` (gỡ `drone-handover`/`Alerts`/ẩn Active Learning), `FE-REQ-004` (4/6 màn PMTiles). `FE-REQ-005` chờ Judge re-review; sửa 2 lỗi CI PR Vercel (`drone-management.spec.ts:144` & `EmergencyAlertsApi:40`) + sort `/ai-review` mới nhất lên đầu.
