# Ma trận phân quyền BE (RBAC + phạm vi vùng)

Cập nhật 29/11/2026, branch `feat/rbac-region-scope`, theo [`specs/BE-REQ-005-final-rc`](../specs/BE-REQ-005-final-rc/spec.md) (BD-02/06/07/11/12). Bảng endpoint sinh tự động từ `[Authorize(Roles = …)]` trong code (trước = `main` `fb7c28f`, sau = branch này). Nguồn yêu cầu: `docs/MASTER_SYSTEM_SPEC.md` §4 (v2.1). Bàn giao FE: [`contracts/FE_HANDOFF_RBAC_REGION_SCOPE.md`](contracts/FE_HANDOFF_RBAC_REGION_SCOPE.md). Truy vết: `specs/RTM.md` dòng `BE-REQ-005`.

## 1. Nguyên tắc

- **SystemAdmin**: toàn quyền, mọi vùng.
- **Vùng**: chỉ vùng được gán trực tiếp trong `UserGeographicScopes`; gán vùng cha **không** kéo theo vùng con. User chưa có vùng không thấy dữ liệu theo vùng.
- **Nhiệm vụ** (`MissionScope` bên Operations = `MissionAccessPolicy` bên AI):
  - Manager: nhiệm vụ thuộc vùng, bất kể ai tạo; người tạo / phụ trách không được ngoại lệ.
  - Inspector, Analyst, Technician: cần **cả** assignment Active có vai trò khớp role tài khoản **và** vùng của nhiệm vụ.
  - Nhiệm vụ không có vùng: chỉ SystemAdmin. Nhiệm vụ standalone `STD-` cũ (dữ liệu trước 30/11): chỉ người đã upload xem.
- **Thao tác**: duyệt / đổi cột / chạy lại AI = Analyst được giao + vùng; upload = Inspector/Analyst được giao + vùng.
- **Telemetry** (`TelemetryScope`): Manager theo vùng, Inspector được giao + vùng; Analyst/Technician một mình không xem. Thấy Drone trong danh mục không cấp quyền telemetry.
- Quyền gồm 2 lớp: role ở attribute `[Authorize]` (mục 4) và kiểm tra vùng / phân công trong service (mục 3).

## 2. Thay đổi so với `main`

Sinh từ `[Authorize(Roles = …)]` trong code (trước = `origin/main`, sau = working tree). Các dòng *(không đổi role)* là luật lọc mới trong service.

| Endpoint | Trước | Sau | Ghi chú |
|---|---|---|---|
| `POST /ai-analysis/upload` | SystemAdmin, Manager, Inspector, Analyst | SystemAdmin, Inspector, Analyst | Bỏ Manager; vào nhiệm vụ: Inspector/Analyst được giao + có vùng; standalone: SystemAdmin, Analyst, vào nhiệm vụ STD- riêng |
| `GET /ai-analysis/{id:guid}` | SystemAdmin, Manager, Inspector, Analyst | SystemAdmin, Manager, Inspector, Analyst, Technician |  |
| `GET /anomalies/pending` | Analyst | SystemAdmin, Analyst | Thêm SystemAdmin; lọc SQL theo luật xem nhiệm vụ |
| `PUT /anomalies/{id:guid}/tower` | Analyst | SystemAdmin, Analyst | Thêm SystemAdmin; Analyst được giao + có vùng |
| `PUT /anomalies/{id:guid}/validate` | Analyst | SystemAdmin, Analyst | Thêm SystemAdmin; Analyst được giao + có vùng |
| `GET /audit-logs` | SystemAdmin, Manager | SystemAdmin | Bỏ Manager |
| `POST /drones` | SystemAdmin, Manager, Technician | SystemAdmin, Manager | BD-06: bỏ Technician; Manager chỉ trong vùng |
| `PUT /drones/{id:guid}` | SystemAdmin, Manager, Technician | SystemAdmin, Manager | BD-06: bỏ Technician; Manager chỉ trong vùng, chuyển vùng thì vùng mới cũng phải thuộc phạm vi |
| `DELETE /drones/{id:guid}` | Manager, SystemAdmin | SystemAdmin, Manager | BD-06: chỉ SystemAdmin, Manager của vùng |
| `POST /inspections/upload` | SystemAdmin, Manager, Inspector | SystemAdmin, Inspector, Analyst | Thêm Analyst, bỏ Manager; Inspector/Analyst được giao + có vùng |
| `GET /maintenance/tickets` | SystemAdmin, Manager, Inspector, Analyst, Technician | SystemAdmin, Manager, Technician | Bỏ Inspector, Analyst; lọc: Manager theo vùng / phiếu phụ trách, Technician phiếu được giao |
| `GET /maintenance/tickets/{id:guid}` | SystemAdmin, Manager, Inspector, Analyst, Technician | SystemAdmin, Manager, Technician | Bỏ Inspector, Analyst; cùng luật lọc như danh sách |
| `POST /maintenance/tickets/{id:guid}/materials` | SystemAdmin, Manager, Technician | SystemAdmin, Technician | Bỏ Manager (chỉ Technician được giao + Admin) |
| `POST /maintenance/tickets/{id:guid}/proof` | SystemAdmin, Manager, Technician | SystemAdmin, Technician | Bỏ Manager (chỉ Technician được giao + Admin) |
| `POST /missions/{id:guid}/check-in` | SystemAdmin, Manager, Inspector, Analyst, Technician | SystemAdmin, Inspector | Chỉ Inspector được giao (và SystemAdmin khi được giao làm Inspector); mission Ready khi Inspector đã check-in |
| `GET /missions/{id:guid}/detections` | Analyst | SystemAdmin, Manager, Inspector, Analyst, Technician | Mọi role; theo luật xem nhiệm vụ (Manager vùng; role khác được giao + vùng) |
| `POST /missions/{id:guid}/media` | SystemAdmin, Manager, Inspector | SystemAdmin, Inspector, Analyst | Thêm Analyst, bỏ Manager; Inspector/Analyst được giao + có vùng |
| `GET /missions/{missionId:guid}/ai-analysis/detections` | SystemAdmin, Manager, Inspector, Analyst | SystemAdmin, Manager, Inspector, Analyst, Technician | Mọi role; theo luật xem nhiệm vụ (Manager vùng; role khác được giao + vùng) |
| `PUT /missions/{missionId:guid}/ai-analysis/detections/{detectionId:guid}/review` | Analyst | SystemAdmin, Analyst | Thêm SystemAdmin; Analyst được giao + có vùng |
| `POST /missions/{missionId:guid}/ai-analysis/from-media/{mediaId:guid}` | SystemAdmin, Manager, Analyst | SystemAdmin, Analyst | BD-11: bỏ Manager; Analyst phải được giao + có vùng |
| `POST /missions/{missionId:guid}/detections/{detectionId:guid}/review` | Analyst | SystemAdmin, Analyst | Thêm SystemAdmin; Analyst được giao + có vùng |
| `GET /pre-mission-assessments` | SystemAdmin, Manager, Inspector, Technician | SystemAdmin, Manager, Inspector, Analyst, Technician | BD-07: mọi role đọc hồ sơ thuộc vùng được gán; ghi chỉ Admin/Manager |
| `GET /pre-mission-assessments/{id:guid}` | SystemAdmin, Manager, Inspector, Technician | SystemAdmin, Manager, Inspector, Analyst, Technician | BD-07: SystemAdmin hoặc người có vùng của hồ sơ (người tạo mất vùng thì không) |
| `GET /pre-mission-assessments/{id:guid}/resource-readiness` | SystemAdmin, Manager, Inspector | SystemAdmin, Manager, Inspector, Analyst, Technician | BD-07: như đọc chi tiết |
| `GET /reports` | SystemAdmin, Manager, Inspector, Analyst, Technician | SystemAdmin, Manager, Analyst, Technician | Bỏ Inspector |
| `POST /reports` | SystemAdmin, Manager, Inspector, Analyst | SystemAdmin, Manager, Analyst | Bỏ Inspector |
| `GET /reports/statistics` | SystemAdmin, Manager, Inspector, Analyst, Technician | SystemAdmin, Manager, Analyst, Technician | Bỏ Inspector |
| `GET /reports/{id:guid}` | SystemAdmin, Manager, Inspector, Analyst, Technician | SystemAdmin, Manager, Analyst, Technician | Bỏ Inspector |
| `PUT /reports/{id:guid}` | SystemAdmin, Manager, Inspector, Analyst | SystemAdmin, Manager, Analyst | Bỏ Inspector |
| `DELETE /reports/{id:guid}` | SystemAdmin, Manager, Inspector, Analyst | SystemAdmin, Manager, Analyst | Bỏ Inspector |
| `GET /reports/{id:guid}/download` | SystemAdmin, Manager, Inspector, Analyst | SystemAdmin, Manager, Analyst | Bỏ Inspector |
| `POST /reports/{id:guid}/generate` | SystemAdmin, Manager, Inspector, Analyst | SystemAdmin, Manager, Analyst | Bỏ Inspector |
| `PUT /reports/{id:guid}/submit` | SystemAdmin, Manager, Inspector, Analyst | SystemAdmin, Manager, Analyst | Bỏ Inspector |
| `GET /system-settings` | SystemAdmin, Manager | SystemAdmin | Bỏ Manager |
| `POST /system-settings/reload` | SystemAdmin, Manager | SystemAdmin | Bỏ Manager |
| `GET /system-settings/{key}` | SystemAdmin, Manager | SystemAdmin | Bỏ Manager |
| `GET /monitor/*` | (không đổi role) | (không đổi role) | Mới: chỉ đếm nhiệm vụ / ảnh / defect / cảnh báo của nhiệm vụ được xem |
| `GET /drones/available`, `GET /drones/{id:guid}/status` | (không đổi role) | (không đổi role) | Mới: Drone trong vùng hoặc của nhiệm vụ được giao (`403 DRONE_ACCESS_DENIED`) |
| `GET /drones/{droneCode}/telemetry/latest` | (không đổi role) | (không đổi role) | Mới: cùng luật Drone; Manager không còn xem mọi vùng (`403 DRONE_TELEMETRY_ACCESS_DENIED`) |

**Endpoint đã gỡ (29/11, Human Owner duyệt):**

| Endpoint | Lý do |
|---|---|
| `POST /alerts/trigger` | Spec §2 / FR-013: cảnh báo khẩn legacy không còn được tạo mới (bước 1 của gỡ 2 bước) |
| `POST /alerts/{id}/escalate` | Như trên; lịch sử leo thang cũ còn trong DB, API đọc đã gỡ ngày 30/11 |
| `GET /missions/{id}/telemetry` | Spec §2 / BR-054: telemetry chỉ giữ trên RAM, không còn lịch sử để phát lại; tóm tắt chuyến bay nằm ở flight log |
| `GET /alerts`, `/alerts/active`, `/alerts/{id}`, `PUT /alerts/{id}/review` (30/11) | Bước 2 gỡ cảnh báo khẩn legacy: FE đã bỏ màn hình; bảng `EmergencyAlerts` giữ nguyên (không DROP) |
| `/inspection-schedules` (CRUD, activate, deactivate, toggle, trigger) và job chạy lịch (30/11) | SRS §1: lịch kiểm tra định kỳ nằm ngoài phạm vi; FE không dùng; bảng `InspectionSchedules` giữ nguyên |

## 3. Luật trong service (không thấy ở attribute)

| Chức năng | Luật | Nơi kiểm tra |
|---|---|---|
| Xem nhiệm vụ, defect, ảnh, dashboard `monitor/*` | Luật nhiệm vụ ở mục 1; lọc trong SQL | `MissionScope` (Operations), `MissionAccessPolicy` + `AnomalyRepository` (AI) |
| Duyệt defect, đổi cột, chạy lại AI | SystemAdmin; Analyst được giao vai trò ANALYST + có vùng nhiệm vụ | `MissionLifecycleService.RequireReviewMissionDefects`, `MissionAccessPolicy.CanReviewAsync` |
| Upload ảnh/video | SystemAdmin; Inspector/Analyst được giao (role khớp) + có vùng. Bắt buộc có `missionId` (`MISSION_REQUIRED`); standalone đã bỏ từ 30/11 | `UploadInspectionImageCommandHandler`, `UploadStandaloneAnalysisCommandHandler`, `MissionAccessPolicy.CanUploadAsync` |
| Nhiệm vụ `STD-` cũ | Không tạo mới nữa. Dữ liệu cũ vẫn cách ly: chỉ người upload xem; không vào dashboard / báo cáo; duyệt không sinh cảnh báo hay phiếu bảo trì | `MissionCodes.IsStandalone` dùng ở MissionScope, ReportRepository, 2 handler duyệt |
| Danh mục Drone (`/drones`, `available`, `status`) | Drone thuộc vùng được gán | `DroneScope` |
| Dữ liệu gốc UAV (tạo / sửa / xóa) | SystemAdmin; Manager trong vùng. Technician chỉ BIST/FC | `UavManagementService.EnsureDroneManagementRole` + `DroneRegionScope` |
| Telemetry REST, `JoinMission`, `JoinDrone` | `TelemetryScope`; kết nối đang mở bị gỡ khỏi group trong ≤ 30 giây khi mất vùng / assignment / tài khoản không Active | `DroneTelemetryService`, `TelemetryHub`, `TelemetryAccessRevalidator` |
| Pre-Mission | Đọc: mọi role có vùng của hồ sơ (người tạo mất vùng thì không). Ghi: SystemAdmin, Manager của vùng | `PreMissionAssessmentService` |
| Check-in hiện trường | Chỉ Inspector được giao; mission Ready khi mọi Inspector đã Accept đều check-in | `MissionLifecycleService.CheckInAsync`, `Mission.RecalculateReadiness` |
| Tiến độ từng cột (SRS UC-MF03-04, BR-048) | SystemAdmin; Inspector được giao đã Accept; chỉ khi mission InProgress. Skipped cần lý do 5–500 ký tự, ghi audit, báo Manager | `MissionLifecycleService.RecordTargetProgressAsync` |
| Ảnh AI không phát hiện lỗi | Human Owner chốt 30/11 (thay SRS BR-066 cũ): không cần thẩm định. Không có trong `GET /missions/{id}/detections`; gọi review với id media trả `MEDIA_REVIEW_NOT_REQUIRED`. Chỉ khuyết tật mới thẩm định | `MissionLifecycleService.ReviewDetectionAsync`, `GetMissionDetectionsAsync` |
| Tạo nhiệm vụ / gỡ người (SRS BR-039) | Phải có người bắt buộc cho đủ Inspector, Analyst, Technician (`MISSING_REQUIRED_ROLE`); vai trò khác 3 vai trò này bị từ chối (`INVALID_ASSIGNMENT_ROLE`); không gỡ được người bắt buộc cuối cùng của một vai trò | `PreMissionAssessmentService.CreateMissionFromAssessmentAsync`, `MissionLifecycleService.RemoveAssignmentAsync` |
| Phiếu bảo trì | Admin tất cả; Manager phiếu trong vùng (phụ trách không được ngoại lệ); Technician phiếu được giao; minh chứng / vật tư, bắt đầu sửa (→ InProgress) và gửi nghiệm thu (→ PendingVerification) chỉ Technician được giao hoặc Admin; Manager vùng không làm thay (`TICKET_WORK_REQUIRES_TECHNICIAN`, 30/11), vẫn trả làm lại / đóng / hủy. Phiếu tự sinh khi duyệt defect luôn `Open`, chỉ Manager / Admin giao (BRL-09, 01/12). Người được giao phải là Technician còn hoạt động và có vùng của phiếu (03/12). SignalR: nhóm `maintenance_{id}` chỉ Manager phụ trách / Technician được giao / Admin, nhóm `maintenance` chỉ Admin | `MaintenanceTicketService`, `NotificationHub` |
| SignalR nhiệm vụ / hồ sơ (02/12) | `mission_{id}`: Admin, Manager phụ trách, mọi thành viên được giao còn Active (Inspector / Analyst / Technician). `assessment_{id}`: Admin, hoặc Manager / Inspector có vùng của hồ sơ. Danh sách hồ sơ: Admin vào `assessments` (mọi vùng), Manager / Inspector vào `assessments_region_{regionId}` của vùng được gán; sự kiện hồ sơ không còn phát cho cả `role:Manager` | `NotificationHub`, `RealtimeNotificationService.SendAssessmentEventAsync` |
| Báo cáo | Danh sách / chi tiết / thống kê: báo cáo thuộc vùng được gán (báo cáo không vùng chỉ Admin). Quản lý: có vùng của báo cáo. Nội dung không tính defect standalone, không kéo vùng con | `ReportRepository` |
| Gán vùng cho người dùng | SystemAdmin tùy ý; Manager chỉ vùng của chính mình | `SetUserGeographicScopesCommandHandler` |
| Cột điện, khu vực (bản đồ) | Vùng được gán, hoặc cột của nhiệm vụ / phiếu đang được giao | `GeographicAccessFilter` |

## 4. Bảng đầy đủ sau thay đổi

✓ = được gọi. "—" = endpoint không dùng JWT. Cột **Đổi** đánh dấu role khác `main`. Phạm vi vùng / assignment xem mục 3.

### AIInspection

| Method | Endpoint | Admin | Manager | Inspector | Analyst | Technician | Đổi |
|---|---|:-:|:-:|:-:|:-:|:-:|:-:|
| POST | `/ai-analysis/upload` | ✓ |  | ✓ | ✓ |  | ● |
| GET | `/ai-analysis/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ | ● |
| GET | `/anomalies` | ✓ | ✓ |  | ✓ |  |  |
| GET | `/anomalies/pending` | ✓ |  |  | ✓ |  | ● |
| GET | `/anomalies/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| PUT | `/anomalies/{id:guid}/tower` | ✓ |  |  | ✓ |  | ● |
| GET | `/anomalies/{id:guid}/tower-suggestions` | ✓ | ✓ |  | ✓ |  |  |
| PUT | `/anomalies/{id:guid}/validate` | ✓ |  |  | ✓ |  | ● |
| GET | `/missions/{missionId:guid}/ai-analysis/detections` | ✓ | ✓ | ✓ | ✓ | ✓ | ● |
| PUT | `/missions/{missionId:guid}/ai-analysis/detections/{detectionId:guid}/review` | ✓ |  |  | ✓ |  | ● |
| POST | `/missions/{missionId:guid}/ai-analysis/from-media/{mediaId:guid}` | ✓ |  |  | ✓ |  | ● |

### Identity

| Method | Endpoint | Admin | Manager | Inspector | Analyst | Technician | Đổi |
|---|---|:-:|:-:|:-:|:-:|:-:|:-:|
| POST | `/auth/login` | — | — | — | — | — |  |
| POST | `/auth/otp/send` | — | — | — | — | — |  |
| POST | `/auth/otp/verify` | — | — | — | — | — |  |
| POST | `/auth/refresh-token` | — | — | — | — | — |  |
| POST | `/auth/reset-password` | — | — | — | — | — |  |
| POST | `/auth/validate-session` | — | — | — | — | — |  |
| GET | `/users` | ✓ |  |  |  |  |  |
| POST | `/users` | ✓ |  |  |  |  |  |
| GET | `/users/assignable` | ✓ | ✓ |  |  |  |  |
| POST | `/users/change-password` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/users/me` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| DELETE | `/users/{id:guid}` | ✓ |  |  |  |  |  |
| GET | `/users/{id:guid}` | ✓ |  |  |  |  |  |
| PATCH | `/users/{id:guid}` | ✓ |  |  |  |  |  |
| PUT | `/users/{id:guid}` | ✓ |  |  |  |  |  |
| POST | `/users/{id:guid}/reset-password` | ✓ |  |  |  |  |  |
| POST | `/users/{id:guid}/suspend` | ✓ |  |  |  |  |  |

### Notification

| Method | Endpoint | Admin | Manager | Inspector | Analyst | Technician | Đổi |
|---|---|:-:|:-:|:-:|:-:|:-:|:-:|
| GET | `/notifications` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/notifications/realtime/assessment-event` | — | — | — | — | — |  |
| POST | `/notifications/realtime/mission-event` | — | — | — | — | — |  |
| GET | `/notifications/unread-count` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| DELETE | `/notifications/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/notifications/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| PUT | `/notifications/{id:guid}/read` | ✓ | ✓ | ✓ | ✓ | ✓ |  |

### Operations

| Method | Endpoint | Admin | Manager | Inspector | Analyst | Technician | Đổi |
|---|---|:-:|:-:|:-:|:-:|:-:|:-:|
| GET | `/audit-logs` | ✓ |  |  |  |  | ● |
| POST | `/drone-technical-inspections` | ✓ |  |  |  | ✓ |  |
| GET | `/drone-technical-inspections/drone/{droneId:guid}/latest` | ✓ | ✓ | ✓ |  | ✓ |  |
| GET | `/drones` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/drones` | ✓ | ✓ |  |  |  | ● |
| GET | `/drones/available` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/drones/eligible` | ✓ | ✓ | ✓ |  | ✓ |  |
| GET | `/drones/estimate-gis-scope` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/drones/estimate-gis-scope` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/drones/{droneCode}/telemetry/latest` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| DELETE | `/drones/{droneId:guid}/flight-controller` | ✓ |  |  |  | ✓ |  |
| GET | `/drones/{droneId:guid}/flight-controller` | ✓ | ✓ | ✓ |  | ✓ |  |
| POST | `/drones/{droneId:guid}/flight-controller` | ✓ |  |  |  | ✓ |  |
| GET | `/drones/{droneId:guid}/flight-controller/history` | ✓ | ✓ | ✓ |  | ✓ |  |
| DELETE | `/drones/{id:guid}` | ✓ | ✓ |  |  |  | ● |
| GET | `/drones/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| PUT | `/drones/{id:guid}` | ✓ | ✓ |  |  |  | ● |
| POST | `/drones/{id:guid}/basic-technical-check` | ✓ |  |  |  | ✓ |  |
| GET | `/drones/{id:guid}/status` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/drones/{id:guid}/technical-inspections` | ✓ | ✓ | ✓ |  | ✓ |  |
| GET | `/flight-controllers/{uid}/drone` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/infrastructure` | — | — | — | — | — |  |
| GET | `/inspections/mission/{missionId:guid}` | ✓ | ✓ | ✓ | ✓ |  |  |
| GET | `/inspections/report/{id:guid}` | ✓ | ✓ | ✓ | ✓ |  |  |
| POST | `/inspections/upload` | ✓ |  | ✓ | ✓ |  | ● |
| GET | `/maintenance/tickets` | ✓ | ✓ |  |  | ✓ | ● |
| POST | `/maintenance/tickets` | ✓ | ✓ |  |  |  |  |
| GET | `/maintenance/tickets/my` |  |  |  |  | ✓ |  |
| GET | `/maintenance/tickets/technicians` | ✓ | ✓ |  |  |  |  |
| GET | `/maintenance/tickets/{id:guid}` | ✓ | ✓ |  |  | ✓ | ● |
| PUT | `/maintenance/tickets/{id:guid}/assign` | ✓ | ✓ |  |  |  |  |
| PUT | `/maintenance/tickets/{id:guid}/close` | ✓ | ✓ |  |  |  |  |
| POST | `/maintenance/tickets/{id:guid}/materials` | ✓ |  |  |  | ✓ | ● |
| POST | `/maintenance/tickets/{id:guid}/proof` | ✓ |  |  |  | ✓ | ● |
| PUT | `/maintenance/tickets/{id:guid}/status` | ✓ | ✓ |  |  | ✓ |  |
| GET | `/missions` | ✓ | ✓ |  | ✓ |  |  |
| POST | `/missions/check-resource-conflicts` | ✓ | ✓ |  |  |  |  |
| GET | `/missions/my` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| DELETE | `/missions/{id:guid}` | ✓ | ✓ |  |  |  |  |
| GET | `/missions/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| PUT | `/missions/{id:guid}` | ✓ | ✓ |  |  |  |  |
| GET | `/missions/{id:guid}/activities` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/missions/{id:guid}/activities` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/missions/{id:guid}/assignments` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/missions/{id:guid}/assignments` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{id:guid}/assignments/accept` | ✓ |  | ✓ | ✓ | ✓ | ● |
| POST | `/missions/{id:guid}/assignments/postpone` | ✓ |  | ✓ | ✓ | ✓ | ● |
| DELETE | `/missions/{id:guid}/assignments/{assignmentId:guid}` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{id:guid}/assignments/{assignmentId:guid}/reassign` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{id:guid}/cancel` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{id:guid}/check-in` | ✓ |  | ✓ |  |  | ● |
| PUT | `/missions/{id:guid}/targets/{towerId:guid}/inspection` | ✓ |  | ✓ |  |  | ● |
| GET | `/missions/{id:guid}/communications` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/missions/{id:guid}/communications` | ✓ | ✓ | ✓ |  |  |  |
| POST | `/missions/{id:guid}/complete` | ✓ | ✓ | ✓ |  |  |  |
| POST | `/missions/{id:guid}/confirm` | ✓ |  | ✓ |  |  | ● |
| GET | `/missions/{id:guid}/detections` | ✓ | ✓ | ✓ | ✓ | ✓ | ● |
| PUT | `/missions/{id:guid}/drone` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{id:guid}/flight-log` | ✓ | ✓ | ✓ |  |  |  |
| GET | `/missions/{id:guid}/flight-logs` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/missions/{id:guid}/incidents` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/missions/{id:guid}/incidents` | ✓ | ✓ | ✓ |  |  |  |
| GET | `/missions/{id:guid}/maintenance-tasks` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/missions/{id:guid}/media` | ✓ |  | ✓ | ✓ |  | ● |
| POST | `/missions/{id:guid}/postpone` | ✓ | ✓ |  |  |  |  |
| PATCH | `/missions/{id:guid}/priority` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{id:guid}/remind` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{id:guid}/resume` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{id:guid}/scope/resolve` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{id:guid}/start` | ✓ |  | ✓ |  |  | ● |
| POST | `/missions/{id:guid}/suspend` | ✓ | ✓ |  |  |  |  |
| PUT | `/missions/{id:guid}/towers` | ✓ | ✓ |  |  |  |  |
| POST | `/missions/{missionId:guid}/detections/{detectionId:guid}/review` | ✓ |  |  | ✓ |  | ● |
| GET | `/monitor/alerts` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/monitor/defects-statistics` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/monitor/inspections` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/monitor/mission-status` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/monitor/recent-defects` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/monitor/summary` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| GET | `/pre-mission-assessments` | ✓ | ✓ | ✓ | ✓ | ✓ | ● |
| POST | `/pre-mission-assessments` | ✓ | ✓ |  |  |  |  |
| GET | `/pre-mission-assessments/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ | ● |
| POST | `/pre-mission-assessments/{id:guid}/cancel` | ✓ | ✓ |  |  |  |  |
| POST | `/pre-mission-assessments/{id:guid}/confirm` | ✓ | ✓ |  |  |  |  |
| POST | `/pre-mission-assessments/{id:guid}/consume` | ✓ | ✓ |  |  |  |  |
| POST | `/pre-mission-assessments/{id:guid}/create-mission` | ✓ | ✓ |  |  |  |  |
| POST | `/pre-mission-assessments/{id:guid}/evaluate` | ✓ | ✓ |  |  |  |  |
| POST | `/pre-mission-assessments/{id:guid}/mark-completed` | ✓ | ✓ |  |  |  |  |
| POST | `/pre-mission-assessments/{id:guid}/re-evaluate` | ✓ | ✓ |  |  |  |  |
| GET | `/pre-mission-assessments/{id:guid}/resource-readiness` | ✓ | ✓ | ✓ | ✓ | ✓ | ● |
| GET | `/regions` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/regions` | ✓ |  |  |  |  | ● |
| DELETE | `/regions/{id:guid}` | ✓ |  |  |  |  | ● |
| GET | `/regions/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| PUT | `/regions/{id:guid}` | ✓ | ✓ |  |  |  |  |
| GET | `/reports` | ✓ | ✓ |  | ✓ |  | ● |
| POST | `/reports` | ✓ | ✓ |  | ✓ |  | ● |
| GET | `/reports/statistics` | ✓ | ✓ |  | ✓ |  | ● |
| DELETE | `/reports/{id:guid}` | ✓ | ✓ |  | ✓ |  | ● |
| GET | `/reports/{id:guid}` | ✓ | ✓ |  | ✓ |  | ● |
| PUT | `/reports/{id:guid}` | ✓ | ✓ |  | ✓ |  | ● |
| PUT | `/reports/{id:guid}/approve` | ✓ | ✓ |  |  |  |  |
| GET | `/reports/{id:guid}/download` | ✓ | ✓ |  | ✓ |  | ● |
| POST | `/reports/{id:guid}/generate` | ✓ | ✓ |  | ✓ |  | ● |
| PUT | `/reports/{id:guid}/reject` | ✓ | ✓ |  |  |  |  |
| PUT | `/reports/{id:guid}/submit` | ✓ | ✓ |  | ✓ |  | ● |
| GET | `/system-settings` | ✓ |  |  |  |  | ● |
| POST | `/system-settings/reload` | ✓ |  |  |  |  | ● |
| GET | `/system-settings/{key}` | ✓ |  |  |  |  | ● |
| PUT | `/system-settings/{key}` | ✓ |  |  |  |  |  |
| GET | `/towers` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/towers` | ✓ | ✓ |  |  |  |  |
| POST | `/towers/import` | ✓ | ✓ |  |  |  |  |
| POST | `/towers/spatial-query` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| DELETE | `/towers/{id:guid}` | ✓ | ✓ |  |  |  |  |
| GET | `/towers/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| PUT | `/towers/{id:guid}` | ✓ | ✓ |  |  |  |  |
| GET | `/towers/{id:guid}/history` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| POST | `/uavs/{droneId:guid}/inspections` | ✓ |  |  |  | ✓ |  |
| GET | `/users/{userId:guid}/geographic-scopes` | ✓ | ✓ | ✓ | ✓ | ✓ |  |
| PUT | `/users/{userId:guid}/geographic-scopes` | ✓ | ✓ |  |  |  |  |

## 5. Spec

Đã áp dụng vào `docs/MASTER_SYSTEM_SPEC.md` (v2.1, 28/11/2026): §4 thêm định nghĩa "nhiệm vụ được xem" / "Drone được xem", tách dòng Quản lý UAV (Technician CRUD trong vùng), Pre-Mission chỉ Admin + Manager vùng, check-in chỉ Inspector, Analyst của vùng được upload / xem / duyệt, tách dòng Dashboard; §2 và §4A.3 sửa câu quyền duyệt cho khớp; §4B ghi hiện trạng standalone `STD-`.

## 6. Còn lại (checklist)

**Đã xong trong BE-REQ-005** (theo thứ tự làm): luật nhiệm vụ / vùng thống nhất Operations + AI (FR-001..004); telemetry REST + SignalR + thu hồi kết nối (FR-009); Technician không CRUD UAV, MF01 đọc theo vùng (FR-010); báo cáo theo vùng; cách ly standalone `STD-` (FR-005 phần cách ly); telemetry RAM-only + flight log tóm tắt; gỡ cảnh báo legacy bước 1; Technician xem chi tiết AI; check-in GPS bắt buộc, bán kính mặc định 50 m tính cả biên (FR-007); bay chỉ từ Ready bởi Inspector đã check-in / Admin, không tự tạo check-in, kiểm hạn Pre-Mission (FR-008); từ chối cần lý do, khóa cột sau duyệt, chạy lại AI chỉ sau Failed (FR-011); upload tự gắn cột mục tiêu gần nhất theo GPS (FR-012, luồng Operations); phiếu tự giao cho Technician đầu tiên theo thứ tự phân công (FR-013); nghiệm thu cần ảnh trước + sau, trả làm lại cần lý do (FR-014). Notification theo ma trận spec Luồng 5 (FR-015 phần thông báo): nhận nhiệm vụ / check-in báo Manager một lần; phiếu tự sinh khi duyệt defect báo Technician được gán (DB + SignalR) và Manager; tiến độ phiếu báo hai chiều, không báo người thao tác; đường HTTP dự phòng phát đúng 1 sự kiện như RabbitMQ; email chỉ cho loại khẩn (`*_EMERGENCY`), log không còn ghi email người nhận. Job nhắc hạn §5.6 (`DeadlineReminderJob`, OperationsService, mỗi phút): quá hạn check-in, nhắc duyệt defect khẩn, nhắc hạn / quá hạn phiếu, cảnh báo Manager khi nhiệm vụ còn mở quá giờ kết thúc 30 phút (`MISSION_OVERDUE`, chỉ cảnh báo, không tự đóng, 30/11); ngưỡng ở SystemSettings `Reminder:*`, chống trùng bằng cờ `*NotifiedAt` (migration `AddDeadlineReminderFlags`). Kết quả AI (`CriticalAlert` cho defect khẩn, `AI_RESULT_READY` theo lượt) chỉ báo Analyst được giao có vùng của nhiệm vụ, không còn gửi mọi Admin/Manager; `PushNotificationsJob` giới hạn 200 bản mỗi lượt và bỏ email lỗi sau 24 giờ để Hangfire (1 worker) không bị nghẽn. Bridge AI (VPS) đã nhận yêu cầu không có `MissionId` (commit `0c9c1ba`, tương thích ngược). `docs/contracts/openapi.json` xuất lại từ code nhánh `defense-1.1` (Gateway + 4 service chạy local, script `export-openapi.ps1`): 137 path, bỏ 3 endpoint đã gỡ, thêm `proofType`.

**Còn lại**

- [ ] **FR-006 khóa nhiệm vụ sau dispatch**: hiện vẫn cho sửa tài sản / nhân sự / UAV / thay người đến trước khi bay. Làm theo FR-006 sẽ bỏ thao tác thay người sau dispatch (phải hủy và tạo nhiệm vụ mới) — đổi luồng FE đang dùng, cần Human Owner xác nhận thời điểm làm.
- [x] **FR-005 standalone**: không làm `MissionId = NULL`. Human Owner chốt bỏ hẳn standalone (FE đã gỡ màn hình); từ 30/11 upload AI bắt buộc `missionId`.
- [ ] **FR-012 luồng AI upload** (`POST /ai-analysis/upload`): AIInspectionService chưa đọc EXIF nên chưa tự gắn cột; luồng Operations đã có.
- [ ] HC-04: bằng chứng staging, phần cứng, NFR (≤ 10 s telemetry, > 30 s offline). Chưa thể tuyên bố production-ready.
- [ ] Migration `AddDeadlineReminderFlags` (4 cột nullable + 4 SystemSettings, đánh dấu sẵn mốc đã qua để không gửi hàng loạt): apply qua GitHub Actions, production cần duyệt riêng.
- [ ] Trước deploy: gán vùng cho 1 Inspector, 1 Manager, 2 UAV chưa có vùng; kiểm giá trị `Mission:CheckInGeofenceRadiusMeters` trong SystemSettings production (nếu đang 200 thì đổi về 50).

## 7. FE cần làm theo

Chuyển sang [`contracts/FE_HANDOFF_RBAC_REGION_SCOPE.md`](contracts/FE_HANDOFF_RBAC_REGION_SCOPE.md) (dán thẳng cho agent FE).

## 8. Ảnh hưởng khi deploy

- **User chưa có vùng mất quyền theo vùng**, kể cả Inspector/Analyst/Technician đang được giao nhiệm vụ (BD-02 cần cả assignment lẫn vùng). Production trước đây có 1 Manager và 4/7 Inspector chưa có vùng: phải gán vùng trước khi deploy.
- **Vùng cha không còn kéo theo vùng con**: ai làm ở vùng con phải được gán đúng vùng con.
- Người tạo nhiệm vụ / phụ trách phiếu không còn thấy dữ liệu khi đã mất vùng.
- Technician mất nút / API tạo, sửa, xóa UAV; Analyst, Technician mất telemetry.
- Check-in cũ của Analyst/Technician không còn được tính (`403 CHECK_IN_INSPECTOR_ONLY`); Manager không upload, không chạy lại AI.
- Báo cáo chỉ hiện theo vùng; báo cáo không gắn vùng chỉ Admin thấy.
- `POST /alerts/trigger`, `POST /alerts/{id}/escalate`, `GET /missions/{id}/telemetry` không còn; telemetry chỉ trên RAM (khởi động lại service thì mất gói mới nhất đến khi Drone gửi gói kế tiếp).
- Check-in bắt buộc GPS trong 50 m quanh cột đầu tiên; bay chỉ từ Ready.
- Upload AI bắt buộc có nhiệm vụ (`MISSION_REQUIRED`); nhiệm vụ `STD-` cũ giữ nguyên và vẫn cách ly.

## 9. Kiểm chứng (29/11/2026)

- `dotnet build UavPms.sln -c Release`: thành công. `dotnet test UavPms.sln -c Release`: mọi project xanh.
- OperationsService: unit 439/439; integration 149/149 (PostgreSQL thật, gồm `Be005OpsAccessTests`, `Be005ReportScopeTests` và các test khóa BE-REQ-101).
- AIInspectionService: unit 93/93; integration 5/5 (`AiAccessAcceptanceTests`: PostgreSQL thật + JWT thật).
- RED: Slice A thay code về HEAD → 4/5 fail; batch Operations mutation (vùng con + Analyst telemetry) → 2/5 fail; test standalone bắt lỗi NRE thật trước khi sửa. Các file test mới đã khóa trong `.claude/locked-tests.txt`.
