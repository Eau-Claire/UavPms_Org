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
| 12 | Nếu còn gọi `POST /alerts/trigger` | Bắt buộc `missionId` hoặc `anomalyId` (không gửi → `400 MISSION_REQUIRED`) |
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
