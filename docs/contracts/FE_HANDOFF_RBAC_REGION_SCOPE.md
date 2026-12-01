# FE Handoff — RBAC theo vùng (BE `feat/rbac-region-scope`, BE-REQ-005)

> Dán nguyên file này cho agent FE. Repo FE: `UavPms_FE`. BE đã xong và test xanh; **chưa merge `main`, chưa deploy**.
> Nguồn chuẩn: `docs/MASTER_SYSTEM_SPEC.md` §4 (v2.2), `specs/BE-REQ-005-final-rc/spec.md`, bảng từng endpoint ở `docs/RBAC_PERMISSIONS.md`.
> Không đổi URL, request body hay response schema. Chỉ đổi **ai được gọi** và **dữ liệu nào được trả**.
> Bản này **thay thế** bản 28/11: Technician không còn CRUD UAV, Pre-Mission mở đọc cho mọi role trong vùng, Analyst không còn xem telemetry.

## 1. Luật mới (FE cần hiểu trước khi sửa)

- `SystemAdmin`: mọi thao tác, mọi vùng.
- **Vùng** = chỉ vùng được gán trực tiếp; gán vùng cha **không** thấy vùng con. User chưa có vùng → danh sách rỗng, dashboard = 0 (đúng, không phải lỗi).
- **Nhiệm vụ**: Manager thấy nhiệm vụ trong vùng; Inspector/Analyst/Technician cần **được giao VÀ có vùng của nhiệm vụ**. Thiếu một trong hai → `403`.
- Lỗi quyền: `403` dạng `{ success: false, errorCode: "FORBIDDEN", message: "<MÃ_CỤ_THỂ>" }`. FE đọc mã ở `message` (cơ chế có sẵn trong `src/app/shared/errors/business-error-messages.ts`).

## 2. Việc cần làm theo màn hình

| # | Màn / file | Việc |
|---|---|---|
| 1 | `src/app/core/auth/route-access.ts` → `ROUTE_ROLES.aiAnalysis` | `['Admin', 'Analyst']` (Manager không upload; standalone chỉ Admin, Analyst) |
| 2 | `ROUTE_ROLES.preMission` | Mọi role (`Admin, Manager, Inspector, Analyst, Technician`) được **xem**. Nút Tạo / Đánh giá / Hủy / Tạo nhiệm vụ chỉ hiện cho Admin, Manager (`ROUTE_ROLES.planning` giữ nguyên) |
| 3 | `ROUTE_ROLES.administration` / `/system/audit-logs` | Tách audit logs thành key riêng `['Admin', 'SystemAdmin']`; `/admin/users` giữ Admin + Manager |
| 4 | Sidebar + route `/reports` | Inspector: ẩn "Báo cáo" + guard. Báo cáo chỉ trả theo vùng được gán |
| 5 | Quản lý UAV (`drone-management`) | Nút Thêm / Sửa / Xóa UAV **chỉ** Admin, Manager. Technician **không** còn nút này (vẫn có BIST/FC ở Chi tiết Drone) |
| 6 | Chi tiết phiếu bảo trì (`proof-upload`, vật tư) | Manager: ẩn "Thêm minh chứng", "Thêm vật tư" (chỉ Technician được giao + Admin) |
| 7 | Nhiệm vụ hiện trường (`mission-inspector`, `mission-detail`) | Nút **Check-in** chỉ cho user có assignment `INSPECTOR`; Analyst/Technician chỉ Accept. `Ready` chỉ chờ Inspector check-in |
| 8 | Chi tiết nhiệm vụ → Telemetry / phát lại bay, bản đồ bay realtime | Chỉ Admin, Manager, Inspector. **Analyst và Technician ẩn** (REST và `/hubs/telemetry` đều `403`/`FORBIDDEN`) |
| 9 | Kết quả giám định (defect của nhiệm vụ) | Mọi thành viên được giao (có vùng) xem được, kể cả Technician. Nút Duyệt / Đổi cột / Chạy lại AI chỉ cho SystemAdmin và **Analyst được giao** của nhiệm vụ |
| 10 | Dashboard `monitor/*` | Không đổi API. Empty state khi số liệu = 0 và user chưa có vùng: "Bạn chưa được gán khu vực, liên hệ quản trị viên" |
| 11 | Gán vùng cho user (`user-scope-dialog`) | Manager chỉ chọn được vùng của chính mình (`403 REGION_OUTSIDE_MANAGER_SCOPE`). Gợi ý: gán đúng vùng con nếu người dùng làm ở vùng con |
| 12 | `POST /alerts/trigger` | Đã gỡ (xem mục 3b) |
| 13 | SignalR `/hubs/telemetry` | Kết nối đang mở có thể bị gỡ khỏi group (≤ 30 giây) khi user mất vùng / assignment; FE nên xử lý mất dữ liệu realtime bằng thông báo và gọi lại REST |

## 3. API đổi hành vi (không đổi schema)

| API | Thay đổi |
|---|---|
| `GET /monitor/*`, `GET /alerts*` | Chỉ nhiệm vụ người gọi được xem; không gồm nhiệm vụ standalone |
| `GET /missions`, `/missions/{id}`, `/missions/my` | Theo luật nhiệm vụ ở mục 1; người tạo mất vùng không còn thấy |
| `GET /drones`, `/drones/available`, `/drones/{id}`, `/drones/{id}/status` | Drone thuộc vùng được gán (không còn mở rộng theo nhiệm vụ được giao) |
| `POST/PUT/DELETE /drones` | Chỉ SystemAdmin, Manager trong vùng; Technician → `403` |
| `GET /drones/{code}/telemetry/latest`, `GET /missions/{id}/telemetry`, hub `JoinMission`/`JoinDrone` | Admin; Manager trong vùng; Inspector được giao + vùng. Analyst/Technician → `403` |
| `GET /pre-mission-assessments*` (đọc) | Mọi role có vùng của hồ sơ; ghi chỉ Admin/Manager |
| `GET /anomalies*`, `GET /missions/{id}/detections`, `GET /ai-analysis/{id}` | Lọc theo luật nhiệm vụ; `GET /ai-analysis/{id}` giữ role cũ (không gồm Technician) |
| `PUT /anomalies/{id}/validate`, `/tower`, review detection, `POST .../ai-analysis/from-media/{mediaId}` | Admin hoặc Analyst được giao + có vùng; Manager không chạy lại AI |
| `POST /ai-analysis/upload`, `/inspections/upload`, `/missions/{id}/media` | Inspector/Analyst được giao + có vùng; không `missionId` → nhiệm vụ `STD-...` riêng của người upload |
| `GET /reports*` | Chỉ báo cáo thuộc vùng được gán; báo cáo không vùng chỉ Admin |
| Duyệt defect của nhiệm vụ `STD-` | Không sinh phiếu bảo trì / cảnh báo |
| `GET /maintenance/tickets*` | Bỏ Inspector, Analyst; Manager theo vùng (kể cả phiếu mình phụ trách), Technician phiếu được giao |
| `GET /audit-logs`, `/system-settings*` | Chỉ SystemAdmin |

## 3b. Hợp đồng đổi trong đợt 2 (29/11)

| API | Thay đổi | FE cần làm |
|---|---|---|
| `POST /missions/{id}/check-in` | `latitude`, `longitude` **bắt buộc**; trong bán kính (mặc định 50 m) quanh cột mục tiêu đầu tiên | Luôn lấy GPS thiết bị; hiện lỗi khoảng cách. Không còn check-in không GPS |
| `POST /missions/{id}/start` | Chỉ từ `Ready`; người bấm là Inspector được giao **đã check-in** hoặc SystemAdmin (Manager → 403). Không tự tạo check-in | Ẩn nút Bay với Manager; chỉ bật khi nhiệm vụ `Ready` |
| Duyệt defect (`/anomalies/{id}/validate`, review detection) | Từ chối bắt buộc `analystNotes` / `reviewNotes` | Bắt nhập lý do khi bấm Từ chối |
| `PUT /anomalies/{id}/tower` | Chỉ khi defect còn chờ duyệt | Ẩn nút đổi cột sau khi đã duyệt |
| `POST /missions/{id}/ai-analysis/from-media/{mediaId}` | Chỉ chạy lại khi lượt gần nhất `Failed`, không chạy chồng | Chỉ hiện "Chạy lại AI" cho lượt Failed |
| Duyệt defect → phiếu bảo trì | Phiếu tự giao cho Technician đầu tiên của nhiệm vụ (`Assigned`); không có Technician thì `Open`. `emergencyAlertId` luôn `null` | Không hiển thị cảnh báo khẩn mới; mức khẩn đọc từ defect / phiếu |
| `POST /maintenance/tickets/{id}/proof` | Thêm form field `proofType` = `Before` \| `After` (không gửi = `After`) | Cho chọn ảnh trước / sau |
| `PUT /maintenance/tickets/{id}/status` → `PendingVerification` | Cần đủ ảnh `Before` và `After` | Báo thiếu ảnh |
| `PUT /maintenance/tickets/{id}/status` → `InProgress` (trả làm lại) | Body thêm `reason` bắt buộc | Bắt nhập lý do khi trả làm lại |
| `POST /alerts/trigger`, `POST /alerts/{id}/escalate`, `GET /missions/{id}/telemetry` | **Đã gỡ** | Bỏ mọi chỗ gọi; bỏ tab phát lại đường bay (tóm tắt chuyến bay xem ở flight log) |
| `GET /drones/{code}/telemetry/latest` | Lấy từ RAM; `404` khi chưa nhận gói nào kể từ lúc service khởi động | Xử lý 404 là "chưa có tín hiệu" |
| Upload ảnh không chọn cột | Có GPS (EXIF hoặc gửi kèm) → tự gắn cột mục tiêu gần nhất | Không bắt chọn cột |
| `GET /ai-analysis/{id}` | Mở cho Technician (vẫn theo vùng + assignment) | Hiện chi tiết cho Technician |

## 3c. Thông báo (29/11)

Không đổi API hay tên sự kiện SignalR. Thêm loại thông báo (`type`) mới, `referenceType` giữ như cũ (`MISSION` / `MaintenanceTicket`) nên điều hướng hiện tại vẫn đúng:

| `type` | Người nhận | Khi nào |
|---|---|---|
| `ASSIGNMENT_ACCEPTED` | Manager | Một thành viên nhận nhiệm vụ (người cuối cùng thì vẫn là `MISSION_CONFIRMED` như cũ) |
| `MISSION_CHECKED_IN` / `MISSION_READY` | Manager | Inspector check-in; `MISSION_READY` khi Inspector cuối cùng check-in |
| `MAINTENANCE_ASSIGNED` / `MAINTENANCE_ASSIGNED_EMERGENCY` | Technician | Được giao phiếu (tạo tay, giao lại, hoặc tự sinh khi duyệt defect) |
| `MAINTENANCE_TICKET_CREATED` / `..._EMERGENCY` | Manager của nhiệm vụ | Phiếu tự sinh khi duyệt defect |
| `MAINTENANCE_STARTED`, `MAINTENANCE_PENDING_VERIFICATION` | Manager | Technician bắt đầu / gửi nghiệm thu |
| `MAINTENANCE_CLOSED` | Technician | Phiếu được đóng |
| `MISSION_CHECKIN_OVERDUE` | Inspector chưa check-in + Manager | Quá giờ bắt đầu 15 phút mà chưa check-in (`referenceType` `Mission`) |
| `EMERGENCY_DEFECT_REVIEW_OVERDUE` | Analyst được giao | Defect khẩn chờ duyệt quá 30 phút (`referenceType` `DetectedAnomaly`) |
| `MAINTENANCE_DUE_SOON` / `MAINTENANCE_DUE_SOON_EMERGENCY` | Technician + Manager | Trước hạn phiếu 24 giờ (thường) / 2 giờ (Emergency) |
| `MAINTENANCE_OVERDUE` | Technician + Manager | Phiếu quá hạn |
| `MISSION_CONFIRMATION_OVERDUE` (đã có) | Manager **+ thành viên chưa nhận** (mới) | Quá hạn xác nhận nhiệm vụ |
| `CriticalAlert` (đã có, **đổi người nhận**) | Analyst được giao + có vùng của nhiệm vụ (trước: mọi Admin + Manager) | AI phát hiện defect **khẩn**; một lần mỗi defect (`referenceType` `DetectedAnomaly`) |
| `AI_RESULT_READY` | Analyst được giao + có vùng của nhiệm vụ | Lượt AI xong có khuyết tật; giữ tối đa 1 thông báo chưa đọc mỗi nhiệm vụ (`referenceType` `Mission`) |

- Hậu tố `_EMERGENCY` = việc khẩn (có thêm email); ba loại quá hạn ở trên cũng gửi email. FE nên so `type` theo tiền tố khi gán icon / lọc.
- Quá hạn xác nhận giờ chỉ phát `MissionLifecycleEvent` (`type = "OVERDUE"`); BE thôi phát `MissionConfirmationOverdue` (trước đây FE nhận trùng vì nghe cả hai). Listener `MissionConfirmationOverdue` có thể giữ hoặc gỡ, không ảnh hưởng.
- Thông báo nhắc hạn đến realtime qua sự kiện `NotificationReceived` như thông báo thường (một sự kiện cho mỗi người nhận). Ngưỡng do SystemAdmin chỉnh trong Cài đặt hệ thống, nhóm `Reminder`.
- Sự kiện `MissionLifecycleEvent` có thêm `type = "CHECKED_IN"`: màn nhiệm vụ tải lại trạng thái, không cần bật toast riêng (thông báo của Manager đã có ở danh sách).

## 3d. Cài đặt hệ thống (29/11)

- FE đang gọi `/api/v1/system/settings`, trong khi API chuẩn (có trong `openapi.json`) là `/api/v1/system-settings`; trước đây trang Cài đặt hệ thống bị 404.
- Gateway đã thêm bí danh `/api/v1/system/settings` → `/api/v1/system-settings` (GET danh sách, GET/PUT theo `key`, POST `reload`). Quyền giữ nguyên: chỉ SystemAdmin (401 khi thiếu token, 403 với role khác).
- FE không cần sửa để trang chạy. Khi tiện, nên đổi sang đường chuẩn `/system-settings`.
- Có thêm nhóm `Reminder` (ngưỡng nhắc hạn §5.6). Type `SystemSettingCategory` của FE chỉ liệt kê 5 nhóm, nên các setting này chỉ hiện ở tab "Tất cả" cho tới khi FE thêm nhóm.

## 3e. Xác nhận ảnh không lỗi và tiến độ từng cột (30/11)

**Ảnh AI không phát hiện lỗi: không cần thẩm định** (Human Owner chốt 30/11, thay SRS BR-066 cũ):
- `GET /missions/{id}/detections` chỉ còn trả khuyết tật; các dòng "Bình thường - Không phát hiện khuyết tật" đã bỏ.
- Gọi `POST /missions/{id}/detections/{mediaId}/review` với id của ảnh không có lỗi thì trả `400 MEDIA_REVIEW_NOT_REQUIRED`.
- Chỉ khuyết tật mới cần Analyst duyệt hoặc từ chối (từ chối phải có lý do).

**Tiến độ từng cột (SRS UC-MF03-04)**, endpoint mới:
- `PUT /missions/{id}/targets/{towerId}/inspection`, body `{ "status": "Inspected" | "Skipped", "skipReason": "..." }`.
- Ai được gọi: Inspector được giao đã Accept, và SystemAdmin. Chỉ gọi được khi nhiệm vụ `InProgress`.
- Bỏ qua cột cần `skipReason` 5–500 ký tự. Lý do được trả lại ở chi tiết cột, và Manager nhận thông báo `MISSION_TARGET_SKIPPED`.
- Response `data`: `{ missionId, towerId, sequence, status, skipReason, inspectedCount, skippedCount, totalTargets }`.
- Có phát sự kiện SignalR `TARGET_PROGRESS` để màn nhiệm vụ cập nhật.
- Hoàn thành nhiệm vụ **chưa** bị chặn khi còn cột `Pending` (`TARGETS_INCOMPLETE` chưa bật), để không phá luồng hiện tại khi FE chưa có nút.
- Gợi ý UI cho SCR-16 cột 3: hai nút "Đánh dấu đã kiểm tra" / "Bỏ qua cột", và hộp nhập lý do khi bỏ qua.

## 3f. Tạo nhiệm vụ đủ 3 vai trò; gỡ API cũ (30/11)

- **Tạo nhiệm vụ** (`POST /pre-mission-assessments/{id}/create-mission`, SRS BR-039): `personnel` phải có ít nhất một người `isRequired: true` cho mỗi vai trò `INSPECTOR`, `ANALYST`, `TECHNICIAN`.
  - Thiếu vai trò: `MISSING_REQUIRED_ROLE`. Vai trò khác 3 vai trò này: `INVALID_ASSIGNMENT_ROLE`.
  - Form `/missions/new` của FE đã bắt mỗi vai trò ≥ 1 người, nên không phải sửa.
- **Gỡ người** (`DELETE /missions/{id}/assignments/{assignmentId}`): không gỡ được người bắt buộc cuối cùng của một vai trò (`MISSING_REQUIRED_ROLE`). Muốn đổi người thì dùng thay người (reassign).
- **Đã gỡ khỏi API và Gateway:** `/alerts*` (cảnh báo khẩn legacy) và `/inspection-schedules*` (lịch kiểm tra định kỳ). FE hiện không gọi các API này.
  - `GET /monitor/alerts` (thông báo của chính người dùng) **giữ nguyên**.
- **Bỏ standalone:** `POST /ai-analysis/upload` bắt buộc có `missionId`; thiếu thì trả `400 MISSION_REQUIRED`, BE không còn tự tạo nhiệm vụ `STD-`. Trang `standalone-upload` của FE đã không còn route, có thể xóa file khi tiện.

## 3g. Cảnh báo nhiệm vụ quá giờ kết thúc (30/11)

- Nhiệm vụ còn mở (PendingAcceptance, Confirmed, Ready, InProgress, Suspended) đã quá giờ kết thúc dự kiến 30 phút: Manager tạo nhiệm vụ nhận **một** thông báo `MISSION_OVERDUE` (SignalR + DB + email).
- Hệ thống **không tự đóng** nhiệm vụ. Manager tự hoàn thành, tạm dừng, hủy hoặc dời lịch.
- Ngưỡng là setting `Reminder:MissionOverdueMinutes` (mặc định 30, chưa seed vào DB nên trang Cài đặt chưa hiện).
- Phiếu bảo trì đã có nhắc hạn và quá hạn từ trước (mục 3c), không đổi.
- FE: thêm nhãn cho loại `MISSION_OVERDUE` (tham chiếu `Mission`) nếu Trung tâm thông báo hiển thị nhãn theo loại.

## 3h. Minh chứng phiếu bảo trì (30/11)

- FE chỉ có mục "Tải ảnh minh chứng sau sửa chữa" và không gửi `proofType`, nên BE ghi các ảnh này là `After`.
- Với phiếu sinh từ khuyết tật, **ảnh UAV chụp khuyết tật được tính là ảnh trước sửa chữa**, nên Technician chỉ cần tải ảnh sau là gửi nghiệm thu được.
- Phiếu không có ảnh khuyết tật gốc vẫn cần ảnh `Before` (gửi `proofType=Before`), nếu thiếu thì trả `REPAIR_PROOF_BEFORE_AFTER_REQUIRED`.

## 3i. Phiếu bảo trì, AI timeout, chọn Technician (30/11)

- **Bắt đầu sửa và gửi nghiệm thu** (`PUT /maintenance/tickets/{id}/status` với `InProgress` từ Assigned/Open, hoặc `PendingVerification`): chỉ Technician được giao hoặc SystemAdmin.
  - Manager vùng gọi thì trả `403 TICKET_WORK_REQUIRES_TECHNICIAN`.
  - Manager vẫn trả làm lại (PendingVerification → InProgress, có lý do), đóng và hủy phiếu.
  - FE nên ẩn hai nút này với Manager.
- **AI timeout:** lượt phân tích ở `Queued`/`Processing` quá 30 phút (setting `Ai:RunTimeoutMinutes`) chuyển sang `Failed`, `errorCode = AI_TIMEOUT`.
  - Người upload nhận sự kiện `AIAnalysisStatusChanged` như khi lỗi thường.
  - Analyst chạy lại được bằng `POST /missions/{id}/ai-analysis/from-media/{mediaId}`.
- **Phiếu tự sinh** (cả luồng duyệt qua AIInspectionService) bỏ qua Technician có tài khoản không Active. Không còn ai thì phiếu để Open.

## 4. Mã lỗi cần thêm vào `business-error-messages.ts`

```ts
CHECK_IN_INSPECTOR_ONLY: 'Chỉ Inspector được giao trong nhiệm vụ mới được check-in.',
MISSION_DEFECT_ACCESS_DENIED: 'Bạn không có quyền xem kết quả giám định của nhiệm vụ này.',
DEFECT_REVIEW_DENIED: 'Chỉ Analyst được giao trong nhiệm vụ mới được duyệt khuyết tật này.',
UPLOAD_NOT_ALLOWED: 'Bạn không có quyền tải ảnh/video cho nhiệm vụ này.',
REGION_OUTSIDE_MANAGER_SCOPE: 'Khu vực này nằm ngoài phạm vi bạn quản lý.',
TICKET_REGION_SCOPE_REQUIRED: 'Phiếu bảo trì nằm ngoài khu vực bạn quản lý.',
DRONE_TELEMETRY_ACCESS_DENIED: 'Bạn không có quyền xem telemetry của UAV này.',
MISSION_TELEMETRY_ACCESS_DENIED: 'Bạn không có quyền xem telemetry của nhiệm vụ này.',
INSUFFICIENT_PERMISSIONS: 'Vai trò của bạn không được phép thực hiện thao tác này.',
CHECK_IN_GPS_REQUIRED: 'Cần bật định vị GPS để check-in.',
CHECK_IN_TARGET_REQUIRED: 'Nhiệm vụ chưa có cột mục tiêu để check-in.',
CHECK_IN_TARGET_GEOMETRY_REQUIRED: 'Cột mục tiêu đầu tiên chưa có tọa độ.',
CHECKIN_OUTSIDE_GEOFENCE: 'Bạn đang ở ngoài bán kính check-in của cột đầu tiên.',
START_REQUIRES_CHECKED_IN_INSPECTOR: 'Chỉ Inspector đã check-in mới được bắt đầu bay.',
ASSESSMENT_EXPIRED: 'Hồ sơ đánh giá tiền bay đã hết hiệu lực.',
REJECT_REASON_REQUIRED: 'Vui lòng nhập lý do từ chối.',
ANOMALY_REVIEW_FINALIZED: 'Khuyết tật đã duyệt, không thể đổi cột.',
AI_RUN_ACTIVE: 'AI đang phân tích ảnh này, vui lòng chờ.',
AI_RETRY_ONLY_FAILED: 'Chỉ chạy lại được lượt phân tích bị lỗi.',
REPAIR_PROOF_BEFORE_AFTER_REQUIRED: 'Cần đủ ảnh trước và sau khi sửa để gửi nghiệm thu.',
INVALID_PROOF_TYPE: 'Loại ảnh minh chứng phải là Trước hoặc Sau.',
REWORK_REASON_REQUIRED: 'Vui lòng nhập lý do yêu cầu làm lại.',
MEDIA_REVIEW_NOT_REQUIRED: 'Ảnh không có khuyết tật nên không cần thẩm định.',
SKIP_REASON_REQUIRED: 'Bỏ qua cột cần lý do từ 5 đến 500 ký tự.',
INVALID_TARGET_STATUS: 'Trạng thái cột không hợp lệ.',
TARGET_PROGRESS_INSPECTOR_ONLY: 'Chỉ Inspector được giao mới ghi tiến độ cột.',
MISSING_REQUIRED_ROLE: 'Nhiệm vụ cần đủ Inspector, Analyst và Technician bắt buộc.',
INVALID_ASSIGNMENT_ROLE: 'Vai trò phân công không hợp lệ.',
TICKET_WORK_REQUIRES_TECHNICIAN: 'Chỉ kỹ thuật viên được giao mới bắt đầu sửa hoặc gửi nghiệm thu.',
```

Đã có sẵn, giữ nguyên: `MISSION_ACCESS_DENIED`, `DRONE_ACCESS_DENIED`, `MISSION_REQUIRED`, `ASSESSMENT_ACCESS_DENIED`.

## 5. Test FE phải sửa theo

- `sidebar.spec.ts`: menu theo role mới (mục 1–4, 8).
- `drone-management.spec.ts`: Technician **không** thấy nút Thêm/Sửa/Xóa.
- Trên `main` FE có sẵn 10 test fail không liên quan (facility-store, active-learning). Không tính vào batch này.

## 6. Checklist nghiệm thu FE

- [ ] Manager không thấy menu Upload AI, Nhật ký hệ thống, Cài đặt hệ thống
- [ ] Inspector/Analyst/Technician mở được Đánh giá tiền bay ở chế độ chỉ xem (không có nút tạo/đánh giá)
- [ ] Inspector không thấy Báo cáo; Analyst/Technician không thấy telemetry
- [ ] Technician không có nút Thêm/Sửa/Xóa UAV
- [ ] Chỉ Inspector được giao có nút Check-in; chỉ Analyst được giao có nút Duyệt
- [ ] Mọi `403` hiện câu tiếng Việt ở mục 4, không hiện "FORBIDDEN"
- [ ] User chưa có vùng thấy empty state, không vỡ trang
- [ ] `npm run lint` + test pass (trừ 10 test fail sẵn trên `main`)
