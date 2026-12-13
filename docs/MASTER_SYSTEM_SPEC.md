# UAV-PMS — Tài liệu Đặc tả Hệ thống Tổng thể (Master BA & Architecture Spec v2.2 + Phạm vi V3 đã chốt)

> **Vai trò tài liệu**: Nguồn sự thật duy nhất (*Single Source of Truth*) cho toàn bộ hệ thống **UAV Powerline Monitoring System (UAV-PMS)** bao phủ **Database (PostgreSQL/PostGIS) → Backend (.NET 9 Microservices + Modal GPU) → Hợp đồng OpenAPI / SignalR (thông báo) / MQTT (telemetry) → Frontend (Angular 21 + Local-only GIS)** — sẵn sàng cho bất kỳ AI Agent hoặc kỹ sư mới (Zero-Context) đọc một lần và làm đúng ngay.
> Bản **v2.2** (`2026-12-06`): kế thừa v2.0 (chốt `2026-11-27`) + §4 phân quyền theo [`specs/BE-REQ-005-final-rc`](../specs/BE-REQ-005-final-rc/spec.md) (BD-02/06/07/12, `2026-11-29`) + chốt kỹ thuật **C-04: Telemetry qua MQTT RAM-only, SignalR chỉ `/hubs/notifications`**. Chi tiết từng endpoint: [`docs/contracts/rbac-matrix.md`](contracts/rbac-matrix.md); realtime: [`docs/contracts/realtime-events.md`](contracts/realtime-events.md). Khi có mâu thuẫn với tài liệu cũ (`v1.0`, `v2.0`, doc đã xóa), **tài liệu này có quyền ưu tiên cao nhất** (song hành với `.specify/memory/constitution.md`).
> **Mở rộng V3 (`BE-REQ-201..206`, đã chốt quyết định `2026-12-06` & áp `constitution.md` v3.0):** Các mục đánh dấu **[V3]** bổ sung luồng lưới 110kV (`TransmissionLine → Tower & Span`), tầng Dự án (`InspectionProject`), báo lỗi hiện trường, phiếu bảo trì V3 (`410 Gone` cho `/materials`), Analyst độc lập AI & cắt frame video, và Báo cáo Snapshot bất biến. Phần V3 này **supersede `FR-012`, `FR-013`, `FR-014`, `FR-015`** và **bổ sung `FR-008`** của [`specs/BE-REQ-005-final-rc/spec.md`](../specs/BE-REQ-005-final-rc/spec.md) (không sửa file spec `BE-REQ-005`). Chi tiết đối chiếu xem tại [`docs/v3/V3_CONFLICT_REPORT.md`](v3/V3_CONFLICT_REPORT.md).

---

## 1. Kiến trúc Tổng thể Hệ thống (End-to-End)

```mermaid
flowchart LR
    subgraph Hardware["Hiện trường (Phần cứng thật)"]
        UAV["UAV / Drone"] --> MP["Mission Planner"]
    end

    subgraph FE["Frontend (d:\UavPms_FEE — Angular 21)"]
        UI["Angular 21 SPA (5 Roles + Multi-Role + Silent Refresh)"]
        GIS["Local-only GIS (MapLibre + evnspc-south-z12.pmtiles)"]
    end

    subgraph GW["API Gateway"]
        OCELOT["Ocelot Gateway (JWT Auth + Rate Limit)"]
    end

    subgraph BE["Backend (D:\UavPms_BEE — .NET 9 Microservices)"]
        ID["IdentityService (Auth, Silent Refresh, OTP, Users, Scope)"]
        OPS["OperationsService (Assets, Drone BIST/FC, Pre-Mission, Missions, Check-in GPS, Flight Logs, Maintenance, Reports, Settings)"]
        AI_SVC["AIInspectionService (Upload EXIF/Video, AI Runs, Anomalies, chấm điểm detection nội bộ)"]
        NOTIF["NotificationService (NotificationHub, SMTP Email, Hangfire Cron)"]
        MODAL["Modal GPU (Defect Detection)"]
    end

    subgraph INFRA["Hạ tầng Dữ liệu"]
        PG[("PostgreSQL + PostGIS (37-38 bảng nghiệp vụ + 3 bảng hệ thống)")]
        REDIS[("Redis (OTP & Cache)")]
        RMQ[("RabbitMQ + Outbox (Async Events)")]
        S3[("S3 Storage (Ảnh/Video gốc, Frame cắt & Minh chứng)")]
    end

    UI <-->|"REST (OpenAPI) + SignalR /hubs/notifications"| OCELOT
    GIS --- UI
    EMQX["EMQX Cloud (MQTT broker)"]
    MP -->|"MQTT telemetry thật"| EMQX
    EMQX -->|"MQTT/WSS trực tiếp"| UI
    OCELOT --> ID & OPS & AI_SVC & NOTIF
    AI_SVC -->|"HTTPS"| MODAL
    ID & OPS & AI_SVC & NOTIF --> PG
    ID --> REDIS
    OPS & AI_SVC & NOTIF --> RMQ
    OPS & AI_SVC --> S3
```

---

## 2. Phạm vi Chính thức (In Scope vs. Explicitly Removed)

### ✅ Các phân hệ GIỮ & CHUẨN HÓA (100% chạy thật, Zero Mock/Fake Data)
1. **Auth, Silent Refresh, Multi-Role RBAC, Geographic Scope, OTP Email thật & `SystemSettings`**:
   - FE tự chạy ngầm **Silent Refresh Token** trước khi Access Token hết hạn (không để user đang thao tác bị văng ra ngoài).
   - `SystemAdmin` toàn quyền hệ thống, cấu hình được toàn bộ ngưỡng nghiệp vụ trong `SystemSettings`.
2. **Quản lý Drone (BIST + Sức khỏe + FC) & Pre-Mission Readiness (MF01)**:
   - Kiểm tra BIST, sức khỏe Drone, kết nối đọc thông số FC hoặc nhập thủ công BIST thực hiện tại **Chi tiết Drone** (chỉ `Technician` và `SystemAdmin`).
   - **Pre-Mission (MF01)** chọn Khu vực, Cột điện, các Drone đã đạt chuẩn, Thời tiết và **chỉ chọn SỐ LƯỢNG nhân sự theo từng role** (không kiểm tra kỹ thuật Drone tại Pre-Mission).
3. **Mission Lifecycle (MF02), Xác nhận 3 Role, Check-in GPS mặc định 100m & Telemetry (MF03)**:
   - MF02 chọn đích danh người tham gia cho đủ 3 role (`Inspector`, `Analyst`, `Technician`); **cả 3 role bấm Xác nhận (`Accept`)**; chỉ **`Inspector`** (hoặc `SystemAdmin`) **Check-in GPS trong bán kính mặc định `100m` quanh Cột điện số 1**; phát SignalR realtime ngay khi Check-in.
   - Telemetry MF03 từ phần cứng thật qua **MQTT** (trung chuyển RAM, **delay ≤ 10s**, **không script giả lập**, **không lưu DB**); FE chỉ kết nối ở màn tổng quan khi nhiệm vụ `InProgress`, ngắt & xóa cache khi rời màn hoặc `Completed`. Tự trả Drone khi `Completed`/`Cancelled`.
4. **AI Media Upload (EXIF GPS / Video Live GPS) & Duyệt Khuyết tật**:
   - Cho phép upload ảnh **không cần chọn cột trước** (đọc **EXIF GPS** ảnh, AI xong tự gắn cột gần nhất và cho phép đổi thủ công); video có GPS live, AI phát hiện lỗi tự chụp màn hình (extract frame) gắn cột gần nhất.
   - Mọi thành viên trong Mission đều **xem** được defect của Mission; chỉ `Analyst` được giao trong Mission và có vùng của nhiệm vụ (và `SystemAdmin`) được **duyệt (`Approve`/`Reject`)**.
   - **Sau khi duyệt**: **bỏ toàn bộ chữ `"AI Review"` / `"Chờ AI"`**, hiển thị kết quả chính thức; **xóa sạch các chỗ hiện `N/A`**; đồng nhất UI giữa tất cả các role.
5. **Auto Maintenance Tickets, Notification Matrix, Hangfire Cron, Reports & List Ordering**:
   - `Approve` defect thuộc Mission → tự tạo `MaintenanceTicket` (`Emergency` | `Normal`) ở trạng thái **`Open`, chưa giao Technician**; Manager/SystemAdmin giao phiếu sau.
   - Notification chia đúng role theo từng hành động; **khử trùng lặp Popup/Toast** ở cả BE & FE; toàn bộ danh sách mặc định luôn xếp **mới nhất, gần nhất lên đầu**.

### ❌ Các phân hệ LOẠI BỎ / Tạm hoãn (Dọn sạch khỏi DB, BE và FE)
- **Phân hệ Emergency Alert & Edge Device riêng biệt**: Gỡ hoàn toàn (`/api/v1/alerts*`, Escalate riêng, Vision Edge Webhook). Mức độ khẩn cấp chỉ là thuộc tính (`Emergency` | `Normal`) trên khuyết tật và phiếu bảo trì.
- **Bàn giao / Trả Drone thủ công (`drone-handover`)**: Gỡ hoàn toàn. Mission `Completed`/`Cancelled` = tự giải phóng Drone.
- **Lịch kiểm tra định kỳ (`InspectionSchedules`)**: Gỡ hoàn toàn.
- **Màn hình kiểm tra kỹ thuật Drone bên trong Pre-Mission**: Loại bỏ khỏi Pre-Mission (chuyển hoàn toàn sang màn Chi tiết Drone cho `Technician` & `SystemAdmin`).
- **Lưu lịch sử Telemetry xuống Database (`DroneTelemetry` writes)**: Bỏ hoàn toàn việc ghi telemetry xuống PostgreSQL.
- **Active Learning (sửa khung nhãn train lại AI)**: Tạm ẩn khỏi giao diện vận hành (backlog nghiên cứu sau).

---

## 3. Database & Schema Chuẩn hóa (PostgreSQL + PostGIS)

- **Hệ quản trị CSDL**: **PostgreSQL + PostGIS** (`Npgsql` EF Core 9 + `NetTopologySuite`), mô hình **Shared Database**.
- **Hiện trạng gốc tại commit `eb1cbd2`**: 42 bảng nghiệp vụ + 3 bảng hệ thống (`__EFMigrationsHistory`, `spatial_ref_sys`, Hangfire) = 45 bảng.
- **Chính sách dọn & điều chỉnh DB bắt buộc (qua EF Core Migration trên GitHub Actions — cấm chạy tay SQL DROP lên DB)**:
  1. **BE-REQ-206:** Dọn `EmergencyAlerts`, `AlertEscalations`, `InspectionSchedules` qua migration đã duyệt; giữ `IncidentReports` vì nghiệp vụ sự cố nhiệm vụ còn dùng.
  2. **Không lưu Telemetry xuống DB**: Bỏ hoàn toàn lệnh `INSERT`/`UPDATE` telemetry khi bay; có thể **DROP luôn bảng `DroneTelemetry`** (còn **37 bảng nghiệp vụ**) hoặc giữ rỗng không ghi.
  3. **Sửa ràng buộc Media**: `InspectionMedia.MissionId` thành **nullable** (phục vụ Standalone Test của `Analyst`/`SystemAdmin`); `TowerId` trên `InspectionMedia` & `DetectedAnomalies` **nullable** (upload ảnh không cần chọn cột trước, gắn qua EXIF GPS sau AI hoặc để trống khi trên tuyến/Standalone).

### Danh mục bảng nghiệp vụ sau chuẩn hóa (37–38 bảng)

| Nhóm phân hệ | Số bảng | Danh sách bảng trong PostgreSQL |
|---|:---:|---|
| **1. Identity, RBAC & Audit** | 7 | `Users`, `Roles`, `UserRoles`, `RefreshTokens`, `TrustedDevices`, `UserGeographicScopes`, `AuditLogs` |
| **2. Assets & Pre-Mission** | 10 *(hoặc 11)* | `Regions`, `Towers`, `UAVs`, `DroneFlightControllers`, `DroneTechnicalInspections`, `DroneTechnicalMetrics`, *(`DroneTelemetry` DROP hoặc không ghi)*, `PreMissionAssessments`, `PreMissionAssessmentTowers`, `PreMissionAssessmentPersonnel` *(lưu số lượng theo role)*, `PreMissionAssessmentDrones` |
| **3. Missions** | 8 | `Missions`, `MissionAssignments` *(3 role: Inspector, Analyst, Technician)*, `MissionTargets` *(chứa `sequence = 1` cho Check-in GPS)*, `MissionPriorityDefects`, `MissionCheckIns`, `MissionFlightLogs`, `MissionCommunicationLogs`, `ResourceBookings` |
| **4. AI Inspection & Review** | 4 | `InspectionMedia` *(`MissionId` & `TowerId` nullable)*, `AIAnalysisRuns`, `DefectCategories`, `DetectedAnomalies` *(`TowerId` nullable, `Emergency` \| `Normal`)* |
| **5. Maintenance, Reports & System** | 7 | `MaintenanceTickets`, `MaintenanceProofs`, `Reports`, `ReportMissions`, `Notifications`, `SystemSettings`, `OutboxMessages` |

---

## 4. Ma trận Phân quyền (5 Roles + Multi-Role + Geographic Scope)

- **5 Role chuẩn**: `SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician` (từ `UserRoles` — cấm tự tạo role mới).
- **`SystemAdmin` quản trị toàn hệ thống, trừ thao tác sửa chữa chỉ dành cho Technician được giao phiếu**:
  - **Không** bị giới hạn bởi `UserGeographicScopes` (xem và thao tác trên toàn bộ các vùng địa lý).
  - Có quyền quản trị toàn hệ thống (BIST/FC Drone, Pre-Mission, Mission Accept/Check-in/Bay, Upload/Duyệt AI `Approve`/`Reject`, **Giao/gia hạn/đóng Bảo trì**, `SystemSettings`, User/Multi-Role/Scope, Audit Logs); **không Start, upload Proof/Materials hoặc gửi nghiệm thu thay Technician được giao**.
- **Multi-Role & Geographic Scope cho 4 role còn lại**:
  - Quyền hiệu lực = hợp (union) của các role user đang giữ.
  - Mọi truy vấn dữ liệu (`Towers`, `UAVs`, `PreMissionAssessments`, `Missions`, `DetectedAnomalies`, `MaintenanceTickets`, `Reports`, Dashboard `monitor/*`) phải lọc theo `UserGeographicScopes` của user (ngoại trừ `SystemAdmin`). **Chỉ tính vùng được gán trực tiếp**: gán vùng cha không kéo theo vùng con (BE-REQ-005 BD-02).
  - **Nhiệm vụ được xem**: `Manager` theo vùng của nhiệm vụ (bất kể ai tạo; người tạo đã mất vùng không còn thấy); `Inspector`/`Analyst`/`Technician` cần **cả** assignment Active có vai trò khớp role tài khoản **và** vùng của nhiệm vụ; nhiệm vụ không có vùng chỉ `SystemAdmin`; nhiệm vụ standalone (`STD-`) chỉ Analyst đã upload. Dữ liệu gắn nhiệm vụ (ảnh, defect, cảnh báo, số liệu dashboard) đi theo luật này.
  - **Danh mục Drone được xem** = Drone thuộc vùng được gán. Thấy Drone trong danh mục **không** cấp quyền xem telemetry.
  - User (kể cả `Manager`) **chưa được gán vùng thì không thấy dữ liệu theo vùng**; `SystemAdmin` phải gán vùng trước. `Manager` chỉ được gán/gỡ vùng nằm trong phạm vi của chính mình.
- **Đồng nhất UI giữa các role**: Tất cả role khi mở cùng một màn hình (ví dụ Chi tiết Nhiệm vụ → Kết quả giám định, Chi tiết Cột điện, Phiếu bảo trì) phải dùng **cùng 1 nguồn dữ liệu chuẩn**, hiển thị thống nhất trạng thái thật, mã cột, tọa độ BBox (`0..100%`) và thông tin kiểm định — **tuyệt đối không để role này thấy "Chờ duyệt + có mã cột" còn role kia thấy "Đang thẩm định + Chưa gắn cột + BBox lệch"**. Chỉ khác nhau ở quyền hiện/ẩn nút thao tác.

| Chức năng | SystemAdmin | Manager | Inspector | Analyst | Technician |
|---|:---:|:---:|:---:|:---:|:---:|
| Quản lý User, Gán Multi-Role, Khóa vùng địa lý, `SystemSettings`, Audit Logs | ✅ (Toàn hệ thống) | ❌ | ❌ | ❌ | ❌ |
| Quản lý Region, Tower, Flight Controller | ✅ (Toàn quyền) | ✅ *(trong vùng)* | Xem *(trong vùng)* | Xem *(trong vùng)* | Xem *(trong vùng)* |
| Quản lý dữ liệu gốc UAV / Drone (tạo, sửa, xóa) | ✅ (Toàn quyền) | ✅ *(trong vùng)* | Xem *(trong vùng)* | Xem *(trong vùng)* | Xem *(trong vùng — BIST/FC ở dòng dưới)* |
| **Kiểm tra BIST, Sức khỏe Drone, đọc FC / nhập thủ công BIST (tại Chi tiết Drone)** | **✅** | Xem kết quả *(không thao tác)* | Xem kết quả | ❌ | **✅ (Duy nhất ngoài Admin)** |
| Pre-Mission Assessment (MF01 — chọn số lượng nhân sự, không BIST): tạo / duyệt | ✅ | ✅ *(trong vùng)* | Chỉ xem *(trong vùng)* | Chỉ xem *(trong vùng)* | Chỉ xem *(trong vùng)* |
| Tạo / Sửa / Hủy / Giao Mission (MF02 — chọn đích danh 3 role) | ✅ | ✅ *(trong vùng)* | Xem *(được giao)* | Xem *(được giao)* | Xem *(được giao)* |
| **Bấm Xác nhận nhận Mission (`Accept`)** | ✅ | ❌ *(người giao)* | **✅ *(được gán)*** | **✅ *(được gán)*** | **✅ *(được gán)*** |
| **Check-in hiện trường (GPS bán kính mặc định 100m tại Cột điện số 1)** — Mission `Ready` khi mọi `Inspector` đã `Accept` đều check-in; `Analyst`, `Technician` chỉ `Accept` | ✅ | ❌ | **✅ (Duy nhất ngoài Admin — Inspector được giao)** | ❌ | ❌ |
| Xem telemetry bay (FE ↔ EMQX; quyền yêu cầu theo broker ACL, chưa xác nhận thực thi) | ✅ | ✅ *(trong vùng)* | ✅ *(được giao + trong vùng)* | ❌ | ❌ |
| Upload Ảnh / Video cho AI (Mission — không bắt buộc chọn cột) | ✅ | ❌ | ✅ *(được giao + trong vùng)* | ✅ *(được giao + trong vùng)* | ❌ |
| Upload Ảnh / Video Standalone Test (`MissionId = NULL`) | ✅ | ❌ | ❌ | ✅ | ❌ |
| **Xem danh sách & chi tiết Defect trong Nhiệm vụ** | **✅** | **✅ *(trong vùng)*** | **✅ *(được giao + trong vùng)*** | **✅ *(được giao + trong vùng)*** | **✅ *(được giao + trong vùng)*** |
| **Duyệt Defect (`Approve` / `Reject`), đổi cột thủ công, chạy lại AI** | **✅** | ❌ | ❌ | **✅ *(Analyst được giao + trong vùng)*** | ❌ |
| Xem Dashboard (`monitor/*`) | ✅ | ✅ *(nhiệm vụ được xem)* | ✅ *(nhiệm vụ được xem)* | ✅ *(nhiệm vụ được xem)* | ✅ *(nhiệm vụ được xem)* |
| Xem và xuất Báo cáo (`/reports*`, PDF) | ✅ | ✅ *(trong vùng gán trực tiếp)* | ❌ | ❌ | ❌ |
| Giao / Đóng Phiếu bảo trì (`MaintenanceTickets`) | ✅ | ✅ *(trong vùng)* | ❌ | ❌ | ❌ |
| Xử lý Phiếu bảo trì, cập nhật vật tư & ảnh minh chứng trước/sau | **❌ *(chỉ quản lý/gia hạn/đóng)*** | Xem / Duyệt đóng | ❌ | ❌ | ✅ *(chỉ Technician được giao phiếu)* |

---

## 5. Đặc tả Chi tiết 5 Luồng Nghiệp vụ Đầu–Cuối (DB → BE → FE)

### Luồng 1 — Auth, Silent Refresh Token, OTP Email thật & `SystemSettings`
1. **Tạo tài khoản (`SystemAdmin`)**:
   - **FE**: Form tạo user chọn 1 hoặc nhiều role + (tùy chọn) `geographicScopeIds`.
   - **BE (`IdentityService`)**: Validate danh sách role hợp lệ (**tuyệt đối không tự gán `SystemAdmin` nếu rỗng/sai** — trả `400`). Lưu `Users`, `UserRoles`, `UserGeographicScopes` cùng transaction; tạo OTP lưu **Redis** và gửi **OTP thật qua SMTP Email (MailKit + TLS)** (`IsEmailVerified = false`). Nếu gửi OTP lỗi sau commit → trả `503 OTP_DELIVERY_FAILED`.
2. **Đăng nhập & Xác thực thiết bị mới**:
   - **FE**: Gửi `POST /api/v1/auth/login` kèm `email`, `password` và `DeviceTrustToken` (nếu có).
   - **BE**: Kiểm tra mật khẩu + `IsEmailVerified`. Nếu thiết bị mới hoặc `DeviceTrustToken` không hợp lệ → sinh OTP lưu **Redis**, gửi **OTP thật qua SMTP** (cấm bypass `"123456"` ở mọi môi trường) và trả `data.otpRequired = true`.
   - **FE → BE**: User nhập OTP gửi `POST /api/v1/auth/otp/verify` → cấp `AccessToken` (JWT chứa đủ mảng `roles`), `RefreshToken` và `DeviceTrustToken` (nếu chọn tin cậy).
3. **Silent Refresh Token (Chống văng đăng xuất khi đang thao tác)**:
   - **FE (`core/auth/`)**:
     - Chủ động theo dõi thời điểm hết hạn (`exp`) của `AccessToken` và tự chạy ngầm `POST /api/v1/auth/refresh-token` **trước khi token hết hạn** (ví dụ trước 60 giây) trong khi người dùng đang thao tác.
     - Trong HTTP Interceptor: khi gặp `401` do `AccessToken` vừa hết hạn, **khóa một luồng refresh duy nhất (`isRefreshing`)**, xếp hàng các request song song chờ token mới rồi **tự động retry lại request ban đầu** (không văng ra ngoài).
     - Chỉ thu hồi phiên và chuyển về Login khi `RefreshToken` thực sự hết hạn, không hợp lệ hoặc bị thu hồi.
4. **Đổi mật khẩu / Reset / Khóa tài khoản**:
   - `POST /api/v1/users/change-password` bắt buộc có `oldPassword` hợp lệ hoặc `X-StepUp-Token` hợp lệ (`400`/`401`). Đổi mật khẩu, reset mật khẩu hoặc khóa tài khoản → **thu hồi ngay toàn bộ `RefreshTokens` và `TrustedDevices`** đang sống của user đó trong cùng transaction.
5. **`SystemSettings` (Cấu hình động bởi `SystemAdmin` tại `/api/v1/system-settings`)**:
   - Chỉ `SystemAdmin` được chỉnh sửa và lưu (đồng bộ cache Redis/RabbitMQ, che kín secret nội bộ không cho FE đọc):
     - `Mission:CheckInGeofenceRadiusMeters`: Bán kính GPS Check-in tại cột số 1 (mặc định **`100`** mét).
     - Ngưỡng an toàn Pre-Mission (tốc độ gió tối đa, pin tối thiểu, hiệu lực Pre-Mission ≤ `7` ngày).
     - Thời gian sống phiên / Access Token / Refresh Token (theo chính sách bảo mật).
     - Các mốc thời gian nhắc hạn tự động của Hangfire (trước giờ bay, quá hạn check-in, nhắc duyệt AI khẩn, nhắc hạn bảo trì).
     - Giới hạn upload (`MaxImageSizeMb = 20`, `MaxVideoSizeMb = 200`) và thời gian tự dọn file test Standalone S3.

---

### Luồng 2 — Chi tiết Drone (BIST/Health/FC), Lưới 110kV, Dự án & Pre-Mission Readiness (MF01)
1. **Quản lý Tài sản (`Regions`, `TransmissionLines`, `Towers`, `Spans`, `UAVs`, `DroneFlightControllers`)**:
   - CRUD khu vực (PostGIS polygon), cột điện (PostGIS point + `sequence`), UAV và liên kết UID Flight Controller.
   - **[V3 — Tài sản lưới 110kV]** Phân cấp `Region → TransmissionLine → Tower (Point, unique TowerCode theo từng tuyến) & Span (LineString nối 2 cột liên tiếp)`, chỉ hỗ trợ tuyến tính `1 → N` trên mỗi tuyến 110kV (WGS84), đổi `PoleType → TowerType` (không tạo thực thể `Pole` riêng).
   - **[V3 — Topology & Bản đồ]** Nhập/import danh sách cột theo thứ tự tự sinh `Span`; cho phép chỉnh thứ tự cột khi cần. Chặn (`409 Conflict`) nếu đổi thứ tự hoặc ngừng hoạt động (`IsActive = false`) cột làm ảnh hưởng đến mission chưa kết thúc; đổi thứ tự chỉ cập nhật Span bị ảnh hưởng (Span cũ đã có lịch sử chuyển `IsActive = false`, không xóa); tắt cột chỉ tắt Span kề (không tự nối hai cột hai bên); cập nhật tọa độ cột tự cập nhật geometry Span đang active liền kề. `GET /lines`, `GET /spans` mở chỉ đọc theo vùng cho cả 5 role; lịch sử mission/báo cáo bỏ lọc `Span.IsActive`.
2. **Kiểm tra BIST, Sức khỏe Drone & Thông số FC (Tại màn Chi tiết Drone)**:
   - **Vị trí UI**: Nằm trực tiếp trong màn hình **Chi tiết Drone (`Drone Detail`)** — **chỉ `Technician` và `SystemAdmin` được quyền thao tác**.
   - **Thao tác hỗ trợ**:
     - Kết nối trực tiếp qua cổng Serial/FC lấy thông số Flight Controller (Firmware, Sensor, Pin, GPS lock, Motor/ESC) và chạy BIST tự động. **`[BRL-02 — Khóa FC & Không bịa Firmware]`**: *Cấm tự động gỡ FC đang gắn trên Drone khác (kể cả cùng vùng, kể cả `SystemAdmin`) — trả `409 FC_ALREADY_PAIRED`, bắt buộc ngắt kết nối (`DELETE`) ở Drone cũ trước; không tự điền `"Betaflight"` nếu thiếu firmware.*
     - **Cho phép `Technician` và `SystemAdmin` nhập thủ công thông số BIST / kiểm tra sức khỏe Drone** kèm ghi chú kiểm định và lưu vào `DroneTechnicalInspections` / `DroneTechnicalMetrics`. **`[BRL-04 — Báo đỏ thiếu thông số & Bổ sung thủ công]`**: *Khi đọc FC hoặc kiểm tra chỉ gửi một phần số đo hoặc báo mất kết nối (`connected: boolean`), lưu đúng số đo thực tế đã gửi và tuyệt đối không bịa `0%`; nếu thiếu thông số bắt buộc thì báo đỏ chỉ mục còn thiếu (`MaintenanceRequired`) và vẫn mở biểu mẫu cho phép `Technician`/`SystemAdmin` nhập thêm thủ công bổ sung.*
   - **Kết quả**: Cập nhật trạng thái kỹ thuật của Drone sang **`Đạt chuẩn / Sẵn sàng`** hoặc **`Không đạt / Cần bảo trì`**.
3. **Tầng Dự án (`InspectionProject` — [V3])** *(cấp cha của MF01 → Mission)*:
   - Chỉ `SystemAdmin` và `Manager` (trong vùng) quản lý Dự án (`Draft | Active | Completed | Cancelled`); 3 role thực thi chỉ nhận `projectCode`/`projectName` chỉ đọc trên DTO MF01/Mission.
   - `Draft`: `Manager` lưu dở, chỉnh phạm vi (1 hoặc nhiều tuyến / đoạn cột trong cùng `Region`) và khung ngày, xác minh xong mới chuyển `Active`.
   - **[BE-REQ-230]** Dự án = 1 `Region` + 1..n tuyến của vùng đó (`InspectionProjectLines`). `Draft` đổi tự do tập tuyến; `Active` chỉ được thêm tuyến (`409 PROJECT_LINE_LOCKED` khi bỏ). Mỗi MF01/nhiệm vụ nằm trên đúng 1 tuyến của dự án (suy từ cột) và chọn 1..n cột liền nhau; span không gắn nhiệm vụ, lỗi trên span suy từ 2 cột đầu mút.
   - Chỉ Dự án `Active` mới tạo được MF01; khung ngày MF01/Mission phải nằm trong khung ngày Dự án (cho phép gia hạn `EndDate`). Dự án `Active` vẫn thêm cột được; chỉ bỏ được cột chưa có kết quả kiểm tra và không nằm trong MF01/Mission đang hiệu lực.
   - Tiến độ = `(Số cột đã xác nhận kiểm tra trong Dự án) / (Tổng số cột thuộc phạm vi hiện tại của Dự án)`. Chặn đóng/hủy Dự án (`409 Conflict`) nếu còn nhiệm vụ đã điều phối chưa kết thúc (cấm tự động hủy dây chuyền). Đóng khi `< 100%` bắt buộc nhập lý do đóng sớm.
   - **[D-32 — Sau mốc chuyển BE/FE]** Đợt đang mở dùng `Completed / đã Dispatch chưa Cancelled`. Đếm hủy riêng, nháp không tính, mẫu số 0 hiện “Chưa có nhiệm vụ”. Chỉ đóng đợt Active khi đã xử lý hết nháp, hết nhiệm vụ đang mở và có Completed. Hủy đã Dispatch hoặc legacy không rõ lần Dispatch bắt buộc lý do giảm phạm vi kể cả khi tiến độ 100%. Đợt đã đóng trước mốc giữ số liệu và cơ sở lịch sử.
4. **Đánh giá Tiền nhiệm vụ (Pre-Mission Assessment — MF01)**:
   - **Loại bỏ hoàn toàn màn hình & bước kiểm tra kỹ thuật Drone khỏi Pre-Mission** (không bắt `Manager` kiểm tra BIST/FC trong MF01).
   - **Các bước của `Manager` (hoặc `SystemAdmin`) trong MF01**:
     1. Chọn Dự án `Active` ([V3]), Khu vực (`Region`) và Danh sách Cột điện cần bay (`PreMissionAssessmentTowers`).
     2. **Nhập `maxDronesLimit >= 1` là số UAV yêu cầu.** MF01 đánh giá toàn bộ UAV thuộc `RegionId`, đạt khi **số UAV đủ điều kiện ≥ `maxDronesLimit`**; không chọn `droneIds[]` đích danh ở MF01 (gửi trường cũ trả `400 MF01_DRONE_IDS_NOT_ALLOWED`). **MF02 chọn đúng số UAV đã yêu cầu**, thiếu/thừa trả `DRONE_COUNT_MISMATCH`. UAV khác vùng không vào danh sách ứng viên; số đo pin chưa có được lưu `null`.
     3. Kiểm tra điều kiện Thời tiết / Không vực an toàn.
     4. **Chỉ chọn SỐ LƯỢNG nhân sự cần thiết theo từng role** (`inspectorCount`, `analystCount`, `technicianCount` lưu tại `PreMissionAssessments.Findings` `jsonb` — không tạo migration thừa) — **chưa chọn đích danh tên người** ở MF01.
   - **Ràng buộc cứng**: Phải có bản `PreMissionAssessment` đạt chuẩn và còn hiệu lực (tối đa **≤ 7 ngày**) thì mới được tạo và bắt đầu Mission.

---

### Luồng 3 — Tạo/Giao Mission (MF02), Xác nhận 3 Role, Check-in GPS mặc định 100m & Telemetry (MF03)
1. **Tạo & Giao Mission (MF02 — `Manager` / `SystemAdmin`)**:
   - Chọn bản `PreMissionAssessment` đạt chuẩn, vẽ/xem cột và tuyến bay trên bản đồ **Local-only GIS** (`MapLibre` + `public/maps/evnspc-south-z12.pmtiles` + schematic local fallback — **0 request ra Google/OSM/ArcGIS/CDN**).
   - **Chọn đích danh người tham gia** cho đủ **3 role của nhiệm vụ**: **`Inspector`**, **`Analyst`**, **`Technician`** (lưu `MissionAssignments` + `ResourceBookings` khóa Drone & nhân sự chống trùng lịch `409 Conflict`).
   - Tạo từ MF01 luôn lưu `Draft`; chỉ `Dispatch` mới khóa booking và chuyển `PendingAcceptance`. `PUT /api/v1/missions/{id}` giữ cách sửa thông tin cũ; dời lịch gửi riêng cặp `plannedStart` / `plannedEnd` UTC. Chỉ dời `Postponed` chưa Start, trong khung MF01 và còn hạn tại thời điểm bắt đầu mới. Giữ hai ID, cập nhật booking, yêu cầu xác nhận lại và check-in GPS lại theo lịch mới. Từ `Confirmed` hoặc `Ready`, muốn đổi người/lịch thì hủy và tạo Mission mới.
   - **[V3 — Giữ/nhả cột & Snapshot Span]** Mission `Draft` không giữ cột. Tại thời điểm `Dispatch`, kiểm tra xem cột mục tiêu có đang bị mission đã điều phối khác trong **cùng Dự án** giữ không (giữa 2 Dự án khác nhau cho phép trùng cột) và lưu snapshot danh sách Span liên quan của Mission (gồm các Span kề mọi cột mục tiêu để hỗ trợ bay bù cột lẻ). Khi mission `Completed` hoặc `Cancelled` thì nhả cột; cột chưa kiểm tra (chưa giao, được nhả sau khi hủy hoặc `Skipped` lịch sử) đủ điều kiện bay bù theo luật Dự án.
2. **Xác nhận nhiệm vụ (`Accept`) — Đủ 3 Role**:
   - Sau khi giao nhiệm vụ (`PendingAcceptance`), **cả 3 role được gán (`Inspector`, `Analyst`, `Technician`) đều phải bấm Xác nhận (`Accept`)**.
   - Khi tất cả phân công bắt buộc đã `Accept`, Mission chuyển `Confirmed`. `ConfirmationDeadline` chỉ là mốc nhắc; quá hạn vẫn được xác nhận (`Accept`) nếu đúng quyền, phân công và trạng thái hợp lệ (`BE-REQ-219`). Chỉ khi đang `PendingAcceptance`, yêu cầu hoãn của Quản lý hoặc thành viên bắt buộc mới chuyển `Postponed`; thành viên tùy chọn chỉ hoãn phân công của mình.
3. **Check-in hiện trường GPS mặc định 100m tại Cột điện số 1 (Realtime)**:
   - **Ai được Check-in**: **Chỉ `Inspector` được phân công trong nhiệm vụ (và `SystemAdmin`)** mới thực hiện Check-in *(lưu ý: `Inspector` là người bay hiện trường tại cột số 1; `Analyst` và `Technician` chỉ bấm Xác nhận nhiệm vụ, không bấm Check-in)*.
   - **Kiểm tra khoảng cách GPS bắt buộc**:
     - Lấy tọa độ GPS hiện tại từ thiết bị của người Check-in và tọa độ GPS của **Cột điện đầu tiên trong nhiệm vụ (`sequence = 1` ở `MissionTargets`)**.
     - Tính khoảng cách Haversine giữa 2 tọa độ: bắt buộc **`distanceMeters <= Mission:CheckInGeofenceRadiusMeters`** theo bán kính hiệu lực (mặc định **100 m**). Vượt bán kính hoặc thiếu GPS thì từ chối Check-in. Lỗi ngoài bán kính nêu khoảng cách và giới hạn hiệu lực, không trả tọa độ. Cấu hình đã lưu hợp lệ vẫn có hiệu lực.
   - **Cập nhật Realtime (Không cần F5)**:
     - Ngay khi Check-in thành công (`MissionCheckIns` + checklist → `Ready`), BE phát **1 sự kiện SignalR** lên `/hubs/notifications` cho nhóm `mission_{id}` (và `Manager` tạo nhiệm vụ); FE tự cập nhật ngay giao diện (kèm polling dự phòng nhẹ khi ở trạng thái `Confirmed`/`Preparing`).
4. **Bay thực tế & Telemetry Realtime (MF03)**:
   - **Luồng dữ liệu**: UAV / Mission Planner → EMQX Cloud → FE qua MQTT/WSS (RAM-only). OperationsService không nhận gói live. Xem yêu cầu ACL/token ngắn hạn và phần kiểm chứng còn lại ở HANDOFF D-02/D-26.
   - **Quy tắc cứng MF03**:
     - Độ trễ (**delay**) đầu–cuối cho phép **≤ `10 giây`**.
     - **KHÔNG dùng script giả lập**.
     - **KHÔNG lưu lịch sử hay ghi xuống Database PostgreSQL ở BE** (chỉ trung chuyển trên RAM; cấm ghi bảng `DroneTelemetry`).
     - **Vòng đời kết nối**: FE chỉ kết nối khi ở màn tổng quan và nhiệm vụ có trạng thái thật `InProgress`; ngắt kết nối và xóa dữ liệu bộ nhớ khi rời màn hoặc nhiệm vụ `Completed`.
     - **SignalR chỉ dùng cho thông báo.** Flight log chỉ lưu khi FE gửi qua API flight-log; hoàn thành nhiệm vụ không tổng hợp từ telemetry.
5. **Kết thúc / Hủy Mission**: `POST /missions/{id}/complete` chỉ dành cho `SystemAdmin` hoặc `Inspector` được phân công Active và có vùng trực tiếp của nhiệm vụ. `Manager` chỉ có vai trò quản lý không được Complete; quyền hủy của `Manager`/`SystemAdmin` và luật Start giữ nguyên.
   - Mission phải `InProgress` và có ít nhất một tư liệu còn hiệu lực của chính chuyến đã xong AI (`Completed`) hoặc được thẩm định (`Clean`, `HasAnomalies`), kể cả khi AI thất bại. Nếu thiếu, Complete trả `409 MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW`.
   - Complete tạo snapshot biên bản v1 trong cùng lần lưu và giải phóng booking. UAV về `FlightStatus = Idle` nếu không còn chuyến khác đang bay; không đổi `OperationalStatus`.
   - **[BE-REQ-228 — Không bay bù, không kiểm tra từng cột]** Nhiệm vụ phủ dải cột liền nhau được giao; tiến độ dự án chỉ tính theo nhiệm vụ. `MissionTargets` chỉ lưu cột + thứ tự (không trạng thái/ghi chú từng cột); route ghi tiến độ cột đã gỡ (404/405). Snapshot/PDF mới liệt kê tuyến/cột được giao và minh chứng, không có "Kết quả" từng cột; snapshot cũ vẫn mở được. Cột/khoảng cột vẫn dùng cho tuyến, check-in, khiếm khuyết và phiếu bảo trì.

---

### Luồng 4 — Upload Ảnh (EXIF GPS) / Video Live GPS, AI Phân tích & Duyệt Khuyết tật
#### 4A. Luồng Vận hành Chính thức (`MissionId != NULL`)
1. **Upload Ảnh / Video (`Inspector`, `Analyst` được gán, hoặc `SystemAdmin`)**:
   - **Upload Ảnh** (≤ 20 MB; `image/jpeg`, `image/png`, `image/webp`):
     - **Không bắt buộc chọn cột điện lúc upload** (`TowerId` có thể để trống).
     - Backend / AI Worker đọc **metadata EXIF GPS** (`GPSLatitude`, `GPSLongitude`) của file ảnh gốc trước khi xử lý.
   - **Upload Video** (≤ 200 MB; `video/mp4`):
     - Video quay từ Drone mang thông số GPS live trên luồng/hình. Khi AIInspectionService nhận được kết quả phát hiện lỗi trên video sẽ **tự động chụp màn hình (trích xuất frame chứa lỗi)** lưu ảnh frame + timestamp/giây + tọa độ GPS tại thời điểm lỗi.
   - FE chỉ upload file, **không có UI chọn mô hình AI (`preferredModel`)**; `Inspector` sau khi nộp nhận thông báo kết quả nộp/phân tích (Thành công / Thất bại).
2. **Tự động gắn Cột điện gần nhất & Chỉnh sửa thủ công**:
   - Sau khi AI xử lý xong: nếu ảnh hoặc frame video có tọa độ GPS (từ EXIF hoặc GPS live), hệ thống tự tính khoảng cách tới danh sách cột trong `MissionTargets` và **tự động gắn `TowerId` với cột điện gần nhất**.
   - Nếu ảnh/video mất GPS hoặc gắn nhầm cột trên thực địa, `Analyst` của nhiệm vụ (hoặc `SystemAdmin`) được phép **chọn/đổi cột điện thủ công** trực tiếp trên thẻ/chi tiết khuyết tật (hoặc giữ nguyên trạng thái `"Chưa gắn cột"` nếu lỗi nằm trên dây giữa hai cột mà vẫn duyệt được bình thường).
3. **Xem Kết quả thống nhất vs. Duyệt (`Approve` / `Reject`)**:
   - **1 nguồn dữ liệu đồng nhất**: Tất cả thành viên có mặt trong nhiệm vụ (`Manager` vùng, `Inspector`, `Analyst`, `Technician` được gán) và `SystemAdmin` đều **xem được đầy đủ danh sách & chi tiết defect trong tab "Kết quả giám định"** của Mission (không trả `403`, dùng chung chuẩn trạng thái, mã cột `towerCode` và tọa độ BBox **`0..100%`**).
   - **Quyền duyệt**: Chỉ **`Analyst` được phân công trong chính nhiệm vụ đó và có vùng của nhiệm vụ** (và **`SystemAdmin`**) có quyền bấm **`Approve`** hoặc **`Reject`** kèm lý do (`PUT /api/v1/anomalies/{id}/validate`). Sau khi duyệt là **khóa cứng (immutable)**.
   - **Xóa nhãn `"AI Review"` sau khi duyệt & Diệt triệt để `"N/A"`**:
     - Chưa duyệt: hiển thị trạng thái **`Chờ duyệt`**.
     - Sau khi `Analyst`/`SystemAdmin` đã duyệt: **bỏ toàn bộ chữ `"AI Review"` / `"Chờ AI"` / `"Đang thẩm định AI"`** trên badge, tiêu đề, cột trạng thái; thay bằng kết quả giám định chính thức (**`Đã xác nhận`** / **`Đã loại bỏ`** / **`Đã khắc phục`**).
     - Không hiển thị chữ **`N/A`** vô nghĩa ở thẻ khuyết tật/nhiệm vụ: hiển thị ngày phát hiện (`dd/MM/yyyy HH:mm` `UTC+7`), mã cột (hoặc `"Chưa gắn cột"`), độ tin cậy `%`, mức độ `Khẩn cấp`/`Bình thường`; ẩn hoàn toàn dòng nào không áp dụng.

#### 4B. Luồng Standalone Test Độc lập (`MissionId = NULL`, `TowerId = NULL`)
- Chỉ dành cho **`Analyst`** và **`SystemAdmin`** để tải ảnh/video test độc lập.
- **Hiện trạng (từ 30/11)**: đã loại khỏi giao diện vận hành; URL cũ `/ai-analysis`, `/ai-analysis/upload` chuyển về `/missions`. Chỉ kiểm tra và thẩm định ảnh trong Nhiệm vụ. Nhiệm vụ `STD-` cũ (nếu còn) chỉ người upload xem, không vào dashboard/báo cáo, không sinh phiếu bảo trì. Các quy tắc dưới đây giữ làm tham chiếu nếu mở lại.
- Tách biệt 100% khỏi danh sách vận hành (`WHERE MissionId IS NOT NULL`), không sinh `MaintenanceTicket`, không tính vào Dashboard/Reports, không dùng lại checksum chéo với ảnh Mission thật, có Hangfire dọn file S3 quá hạn theo `SystemSettings`.

#### 4C. Báo lỗi hiện trường & Gắn tài sản lỗi ([V3] — supersede `BE-REQ-005` FR-012)
- **Gắn tài sản lỗi bắt buộc:** `DetectedAnomalies` bổ sung `TargetAssetType` (`Tower | Span`) + `SpanId` (nullable) song song `TowerId` (nullable); bắt buộc gắn đúng `Tower` hoặc `Span` trước khi duyệt (`Confirmed`) lỗi AI hoặc lưu lỗi thủ công *(thay thế quy tắc cho phép giữ `"Chưa gắn cột"` ở mục 4A và `BE-REQ-005` FR-012)*.
- **Chuẩn chuỗi trạng thái DB/API:** Giữ nguyên chuỗi **`"Confirmed"`** trong DB và API (`UI: "Đã xác nhận"`); thuật ngữ `"Approved"` trong mô tả V3 đồng nghĩa với `Confirmed`.
- **Danh mục lỗi:** 5 class AI chuẩn + mã cố định **`OTHER`** (chỉ dùng thủ công, bắt buộc mô tả `10–500` ký tự, tự chọn `Tower`/`Span` và `Severity` `Normal | Emergency`, bỏ qua bước chấm điểm detection nội bộ). Giá trị `RiskScore`/SLA mặc định của `OTHER` cấu hình trong `SystemSettings`: `Normal` lấy mức thấp nhất của 5 class AI (`SeverityWeight = 0.6`, `IsEmergencyClass = false`, SLA `Maintenance:StandardSlaDays = 7` ngày); `Emergency` lấy mức cao nhất (`SeverityWeight = 1.0`, `IsEmergencyClass = true`, SLA `Maintenance:EmergencySlaDays = 1` ngày).
- **Luồng báo lỗi hiện trường:**
  - `Technician` và `Inspector` báo lỗi trong phạm vi **`UserGeographicScopes`** (vùng gán trực tiếp, không kế thừa vùng con; không giới hạn theo assignment): chọn `Tower`/`Span` + mô tả + nhiều ảnh/video (bảng nối `AnomalyMedia`, `DetectedAnomalies.MediaId` nullable).
  - Không bắt GPS cho báo lỗi hiện trường (bỏ nhập GPS tay, bỏ chép tọa độ cột) và **không đẩy ảnh hiện trường qua AI dự đoán** (`AiProcessingStatus = Skipped`; ảnh/video chuyến bay UAV vẫn xử lý GPS và AI như hiện tại).
  - Nếu chọn mức `Emergency`, bắn thông báo ngay cho `Analyst` (không chờ AI).
  - `Analyst` xác nhận (`Confirmed` / Approve) → hệ thống sinh 1 `MaintenanceTicket` trạng thái `Open` để `Manager` phân công; từ chối (`Rejected`) → không sinh phiếu.
  - Nếu phát hiện lỗi mới trong lúc xử lý phiếu bảo trì khác, được tham chiếu `SourceTicketId` của phiếu gốc nhưng không ghi nhận việc sửa lỗi mới bên trong phiếu cũ.

#### 4D. Analyst độc lập AI, "Xác nhận sạch" & Cắt frame video ([V3])
- **Mở toàn bộ media của Mission:** `Analyst` xem và thao tác được toàn bộ ảnh/video của Mission (kể cả media AI báo 0 lỗi) ở cả `Mission == InProgress`, `Suspended`, và `Completed` (chỉ chặn khi `Cancelled`).
- **Tách 2 trạng thái media:** `AiProcessingStatus` (`Queued | Processing | Completed | Failed | Skipped`) độc lập hoàn toàn với `ReviewStatus` (`Pending | Clean | HasAnomalies`).
- **"Xác nhận sạch" (`Mark as Clean`):**
  - Không tự động suy từ AI báo 0 lỗi — `Analyst` phải tự xem và xác nhận (xác nhận xong khóa cứng).
  - Chặn khi AI đang chạy (`Queued`/`Processing`) hoặc ảnh còn lỗi ở trạng thái `Pending`/`Confirmed`.
  - Nếu AI `Failed` hoặc là frame cắt tay bỏ qua AI (`Skipped`), vẫn cho phép `Analyst` kiểm tra thủ công và xác nhận sạch / tạo lỗi mà không bắt chạy lại AI.
- **Cắt frame video & Tạo lỗi thủ công (`Manual`):**
  - `Analyst` tua video trên trình duyệt (`<canvas>`, không dùng FFmpeg), chụp frame, lưu kèm `parentMediaId` + `timestampSeconds`, chọn tay `Tower`/`Span` để ghi lỗi; không chạy lại AI trên frame vừa cắt (`AiProcessingStatus = Skipped`).
  - Lỗi `Manual` lưu xong chốt thẳng `Confirmed` (`UI: "Đã xác nhận"`) và sinh `MaintenanceTicket` (`Open`), cho phép tồn tại song song lỗi AI trên cùng 1 ảnh.

---

### Luồng 5 — Tự động tạo Phiếu Bảo trì, Notification Matrix, SignalR, Hangfire & List Ordering
1. **Tự động tạo Phiếu Bảo trì (`MaintenanceTickets`)** *([V3] supersede `BE-REQ-005` FR-013)*:
   - Ngay khi `Analyst` (hoặc `SystemAdmin`) duyệt (`Confirmed`) một khuyết tật thuộc Mission (hoặc từ báo lỗi hiện trường / lỗi Manual [V3]):
     - BE tự tạo 1 `MaintenanceTicket` riêng (quan hệ 1–1 tại thời điểm phát sinh, kế thừa mức **`Emergency` | `Normal`**).
     - **Phiếu tự sinh luôn `Open`, `TechnicianId = null`** (supersede quy tắc tự gán ở `BE-REQ-005` FR-013); Technician Active của nhiệm vụ được xem phiếu chưa giao. Manager/SystemAdmin giao thủ công qua `PUT /maintenance/tickets/{id}/assign`.
   - **[V3 — Ràng buộc liên kết & Tạo lại phiếu]:** `MaintenanceTicket` bắt buộc gắn với `DetectedAnomaly` (và tài sản thông qua khuyết tật); `MissionId` và `ProjectId` cho phép nullable. Giữ `POST /maintenance/tickets`: bắt buộc `anomalyId` đã `Confirmed` và khuyết tật đó chưa có phiếu nào ngoài `Closed`/`Cancelled` (dùng để tạo lại phiếu sau khi phiếu trước bị hủy).
2. **Xử lý Bảo trì hai chiều (`Technician` ↔ `Manager`)** *([V3] supersede `BE-REQ-005` FR-014)*:
   - **Chỉ Technician được giao phiếu** bấm bắt đầu (`InProgress`), tải ảnh minh chứng trước/sau lên S3 (`MaintenanceProofs`), gửi nghiệm thu (`PendingVerification`).
   - **[V3 — Bỏ vật tư]:** Không còn API vật tư (`/maintenance/tickets/{id}/materials` trả 404); bảng `MaterialLogs` (0 dòng) đã drop ở `BE-REQ-228`; bỏ kiểm tra vật tư khi gửi nghiệm thu (đã áp `constitution.md` v3.0 `C-02` D-07).
   - **[V3 — Thông tin kỹ thuật, Nghiệm thu & Rework]:**
     - `ActualStartedAt` ghi nhận ở lần bắt đầu (`InProgress`) đầu tiên, không ghi đè khi bị trả làm lại.
     - Gửi nghiệm thu (`InProgress → PendingVerification`) bắt buộc ảnh Trước–Sau + `RootCause`, `CorrectiveAction`, `ExecutionMethod` (`PowerCut | Hotline`), `ActualCompletedAt`.
     - `Manager` (hoặc `SystemAdmin`) duyệt đóng (`Closed` + `VerificationNotes`) hoặc trả làm lại (`PendingVerification → InProgress` + `ReworkReason`, lưu lịch sử đầy đủ từng lần trả).
     - Hủy phiếu (`Cancelled`) **không xóa và không sửa** khuyết tật đã được duyệt (`C-03` v3.0).
3. **Ma trận Notification chia đúng Role (SignalR + DB + Email)**:

| Sự kiện nghiệp vụ | Đối tượng nhận chính thức | Kênh gửi |
|---|---|---|
| **Tạo / Giao nhiệm vụ (`dispatch` / `reassign`)** | `Inspector`, `Analyst`, `Technician` được phân công *(+ `SystemAdmin` xem toàn hệ thống)* | SignalR + DB |
| **Phản hồi nhận / từ chối nhiệm vụ (`Accept` / `Reject`)** | `Manager` tạo nhiệm vụ | SignalR + DB |
| **Check-in hiện trường thành công** | `Manager` tạo nhiệm vụ *(+ thành viên đang mở màn Mission nhận reload)* | SignalR + DB |
| **Hoàn tất upload / Có kết quả AI** | `Analyst` được gán vào nhiệm vụ *(+ TB Thành công/Thất bại cho `Inspector` nộp)* | SignalR + DB |
| **Báo lỗi hiện trường mức `Emergency` ([V3])** | `Analyst` phụ trách *(không chờ AI)* | SignalR + DB *(+ Email nếu cấu hình khẩn)* |
| **Duyệt khuyết tật & Tự sinh/gán Phiếu Bảo trì** | `Technician` được gán phiếu + `Manager` của nhiệm vụ | SignalR + DB *(+ Email nếu `Emergency`)* |
| **Cập nhật tiến độ / Gửi minh chứng / Đóng hoặc Trả lại Phiếu Bảo trì** | Giao tiếp 2 chiều giữa `Technician` xử lý phiếu ↔ `Manager` phụ trách | SignalR + DB |
| **Các mốc nhắc hạn & quá hạn tự động (Hangfire)** | Đúng role chịu trách nhiệm của mốc đó (xem Bảng 5.6) | SignalR + DB + Email *(nếu Emergency/Quá hạn)* |

4. **Quy tắc Chống Trùng Lặp Popup Notification (Zero Duplicate Popup)**:
   - **Backend (`NotificationService`)**:
     - Mỗi sự kiện nghiệp vụ chỉ phát **1 sự kiện SignalR duy nhất** (không phát lặp 2–3 tên event cho cùng 1 hành động).
     - `NotificationConnectionRegistry` hợp nhất `connectionId` bằng `Distinct` và dọn sạch tất cả dynamic groups trong `OnDisconnectedAsync` (người dùng thuộc nhiều group hay có nhiều role chỉ nhận tối đa 1 payload cho 1 thông báo).
   - **Frontend (`notifications-realtime.ts` & `notifications-store.ts`)**:
     - Dùng cơ chế **deduplicate (khử trùng lặp)** theo `notificationId` / `eventId` (hoặc khóa dự phòng `type + referenceId + actorId` trong cửa sổ vài giây) trước khi đẩy vào hàng đợi Toast/Popup — tuyệt đối không bật 2 popup giống hệt nhau trên màn hình.
5. **Quy tắc Sắp xếp Danh sách Toàn Hệ thống (Default List Ordering)**:
   - **Mọi danh sách** (Missions, Pre-Mission Assessments, Drones, Towers, Defect/Detection Results, Maintenance Tickets, Notifications, Reports, Audit Logs) trên cả Backend (API mặc định khi không truyền `sort`) lẫn Frontend **luôn mặc định sắp xếp item MỚI NHẤT, GẦN NHẤT lên đầu (`CreatedAt` / `UpdatedAt` / `DetectedAt` DESC)**.
6. **Báo cáo Snapshot bất biến ([V3] — supersede `BE-REQ-005` FR-015) & Audit Logs**:
   - **[V3 — RBAC & Giới hạn phạm vi]:** Nhóm `/reports*` V3 **chỉ `Manager` (trong vùng) và `SystemAdmin` truy cập**; `Inspector`, `Analyst`, `Technician` nhận **`403`**. V3 chỉ triển khai 2 loại PDF:
     1. **Báo cáo Audit Toàn trình theo Nhiệm vụ (PDF Snapshot):** trước khi Mission `Completed` chỉ cho xem trước; khi `Completed` đóng băng dữ liệu theo trục thời gian thành bản snapshot bất biến (tải lại trả nội dung không đổi; chỉ sinh phiên bản mới khi người dùng bấm Tạo bản mới, không ghi đè bản cũ).
     2. **Biên bản Nghiệm thu Phiếu Bảo trì (PDF):** xuất cho từng phiếu đã `Closed`.
   - Khi hoàn thành nhiệm vụ hoặc đóng phiếu, hệ thống khóa dữ liệu bản v1; PDF được render và lưu một lần khi bấm Xuất, sau đó tải lại tệp đã lưu. Không thay thế PDF đã phát hành.
   - **Ngoài phạm vi V3:** Không triển khai xuất Excel và Báo cáo Tổng hợp Bảo trì ở đợt này.
   - Audit Logs xem toàn hệ thống bởi `SystemAdmin`.

### 5.6. Quy tắc Trigger Nhắc hạn & Quá hạn Tự động (Hangfire Jobs)

Toàn bộ trigger chạy định kỳ bằng **Hangfire (PostgreSQL)**, ngưỡng đọc từ **`SystemSettings`** (do `SystemAdmin` cấu hình, không hardcode), có cờ `*NotifiedAt` chống gửi trùng mỗi phút:

| Sự kiện / Mốc thời gian | Ngưỡng mặc định (`SystemSettings`) | Đối tượng nhận | Kênh gửi |
|---|---|---|---|
| **Quá hạn xác nhận Mission** | Quá `ConfirmationDeadline` (`PendingAcceptance`) | Thành viên chưa `Accept` (`Inspector`/`Analyst`/`Technician`) + `Manager` | SignalR + DB |
| **Hết hạn Pre-Mission** | Quá hạn hiệu lực (trần ≤ 7 ngày) | `Manager`, `Inspector` | SignalR + DB |
| **Nhắc trước giờ bay** | Trước `ScheduledStart` **`30 phút`** | `Inspector` (được giao), `Manager` | SignalR + DB |
| **Quá hạn Check-in hiện trường** | Sau `ScheduledStart` **`15 phút`** chưa check-in | `Inspector`, `Manager` | SignalR + Email |
| **Nhắc duyệt AI Khẩn cấp** | Khuyết tật `Emergency` chờ duyệt quá **`30 phút`** | `Analyst` của Mission / đúng vùng | SignalR + Email |
| **Nhắc hạn Phiếu Bảo trì** | Trước `DueDate` **`24 giờ`** (`Normal`) / **`2 giờ`** (`Emergency`) và khi **quá hạn** | `Technician` được gán + `Manager` | SignalR + Email *(nếu Emergency/Quá hạn)* |

### 5.7. Vòng đời Trạng thái Chính thức (State Machines) & Quy tắc Biên

1. **`InspectionProject` State Machine ([V3])** *(4 trạng thái: `Draft`, `Active`, `Completed`, `Cancelled`)*:
```mermaid
stateDiagram-v2
    [*] --> Draft
    Draft --> Active: "activate (xác minh phạm vi & khung ngày)"
    Draft --> Cancelled: "cancelProject"
    Active --> Completed: "completeProject [không còn mission điều phối mở; <100% cần lý do]"
    Active --> Cancelled: "cancelProject [không còn mission điều phối mở]"
    Completed --> [*]
    Cancelled --> [*]
```

2. **`Mission` State Machine** *(9 trạng thái: `Draft`, `PendingAcceptance`, `Postponed`, `Confirmed`, `Ready`, `InProgress`, `Suspended`, `Completed`, `Cancelled`)*:
```mermaid
stateDiagram-v2
    [*] --> Draft
    Draft --> PendingAcceptance: "dispatch (gán đủ 3 role, giữ cột trong Dự án)"
    Draft --> Cancelled: "cancelMission"
    PendingAcceptance --> Postponed: "requestPostpone"
    Postponed --> PendingAcceptance: "reschedule"
    Postponed --> Cancelled: "cancelMission"
    PendingAcceptance --> Confirmed: "allAccept (cả 3 role Accept)"
    PendingAcceptance --> Cancelled: "cancelMission"
    Confirmed --> PendingAcceptance: "reschedule / reassign"
    Confirmed --> Ready: "checkIn (Inspector tại Cột 1 <= bán kính hiệu lực (mặc định 100m))"
    Confirmed --> Cancelled: "cancelMission"
    Ready --> InProgress: "startMission (Pre-Mission còn hạn)"
    Ready --> Cancelled: "emergencyCancel"
    InProgress --> Suspended: "pauseExecution (StartedAt)"
    Suspended --> InProgress: "resumeExecution (StartedAt)"
    Suspended --> Cancelled: "abortMission"
    InProgress --> Cancelled: "criticalAbort [hoặc không có media hợp lệ để Complete]"
    InProgress --> Completed: "finishInspection [FR-008 + >=1 media AI Completed hoặc Analyst đã thẩm định]"
    Completed --> [*]
    Cancelled --> [*]
```
*(Khi chuyển sang `Completed` hoặc `Cancelled`, hệ thống giải phóng tài nguyên, trả UAV về `FlightStatus = Idle` nếu không còn chuyến đang bay, và nhả cột đang giữ. Cột `Skipped` lịch sử vẫn có thể bay bù theo luật dự án.)*

3. **`InspectionMedia` State Machine ([V3 — 2 trục độc lập])**:
   - **Trục xử lý AI (`AiProcessingStatus`)**: `Queued` → `Processing` → `Completed | Failed` *(riêng frame cắt tay hoặc ảnh báo lỗi hiện trường khởi tạo trực tiếp là `Skipped`)*.
   - **Trục thẩm định (`ReviewStatus`)**: độc lập với trục AI, chuyển đổi qua thao tác của `Analyst` (khi Mission `InProgress`, `Suspended`, hoặc `Completed`; chặn `Cancelled`):
```mermaid
stateDiagram-v2
    [*] --> Pending
    Pending --> Clean: "markAsClean [AI != Queued/Processing, không còn lỗi Pending/Confirmed]"
    Pending --> HasAnomalies: "aiDetected / createManualAnomaly"
    HasAnomalies --> HasAnomalies: "confirmOrRejectAnomaly / addManualAnomaly"
    HasAnomalies --> Clean: "markAsClean [mọi lỗi đều Rejected & AI != Queued/Processing]"
    Clean --> [*]
```

4. **`MaintenanceTicket` State Machine (V3)** *(6 trạng thái: `Open`, `Assigned`, `InProgress`, `PendingVerification`, `Closed`, `Cancelled`)*:
```mermaid
stateDiagram-v2
    [*] --> Open: "Confirmed khuyết tật (chưa giao Technician)"
    Open --> Assigned: "assignTechnician (Manager/Admin gán)"
    Open --> Cancelled: "cancelTicket [giữ nguyên khuyết tật đã duyệt]"
    Assigned --> InProgress: "startMaintenance [ghi ActualStartedAt lần đầu]"
    Assigned --> Cancelled: "cancelTicket [giữ nguyên khuyết tật đã duyệt]"
    InProgress --> PendingVerification: "submitVerification [Ảnh Trước-Sau + RootCause + CorrectiveAction + ExecutionMethod + ActualCompletedAt]"
    PendingVerification --> InProgress: "rejectRework [ReworkReason -> lưu lịch sử rework, giữ nguyên ActualStartedAt]"
    PendingVerification --> Closed: "approveClosure [Manager/Admin + VerificationNotes]"
    Closed --> [*]
    Cancelled --> [*]
```

3. **Các quy tắc biên bắt buộc khác**:
   - **Múi giờ & Ngôn ngữ**: BE/PostgreSQL lưu **100% `UTC`** (`Z`); FE hiển thị **100% tiếng Việt theo `UTC+7` (`dd/MM/yyyy HH:mm`)** qua `src/app/shared/utils/`.
   - **Media Upload**: Ảnh ≤ `20 MB` (`image/jpeg`, `image/png`, `image/webp`); Video ≤ `200 MB` (`video/mp4`). Lưu ảnh/video/frame gốc lên S3; tọa độ BBox lưu JSON chuẩn `0..100%` để FE render overlay.
   - **Ảnh 0 lỗi & AI lỗi/timeout**: Ảnh 0 lỗi vẫn đẩy hàng đợi cho `Analyst` xác nhận sạch (không sinh phiếu bảo trì); AI lỗi/timeout chuyển `Failed` + cho phép bấm `Retry`.
   - **Soft Delete & Resource Lock**: Dùng `IsDeleted = true`; chặn xóa/khóa `UAV`, `Tower`, `User` đang gắn Mission chưa kết thúc.
   - **Chặn trùng lịch (`ResourceBookings`)**: Chặn cứng **`409 Conflict`** nếu trùng giờ sử dụng cùng 1 `UAV` hoặc cùng 1 nhân sự (`Inspector`/`Analyst`/`Technician`) với Mission khác chưa kết thúc.
   - **Hiệu lực `PreMissionAssessment`**: Trần hiệu lực **≤ 7 ngày**, kiểm tra hiệu lực ở cả thời điểm tạo Mission lẫn thời điểm bấm `startMission`.

---

## 6. Chuẩn Hợp đồng API (OpenAPI), SignalR & Quy tắc Code Sạch cho Dev Review

1. **1 JSON Envelope `camelCase` duy nhất** trên toàn BE:
   - Đơn lẻ: `{ "success": true, "data": { ... }, "error": null }`
   - Phân trang (1-based, đẩy `Where/OrderByDescending/Skip/Take` xuống EF Core `IQueryable`, mặc định sắp xếp **mới nhất lên đầu**, `pageSize <= 100`):
     `{ "success": true, "data": { "items": [...], "pagination": { "page": 1, "pageSize": 20, "totalItems": 120, "totalPages": 6 } }, "error": null }`
   - Lỗi: `{ "success": false, "data": null, "error": { "code": "...", "message": "..." } }`
2. **Đồng bộ OpenAPI**: Sau mỗi batch BE đổi REST, chạy `./scripts/export-openapi.ps1` → `node scripts/sync/generate-api-index.mjs` (sinh `docs/contracts/api-index.md`, tra trước khi thêm route) → ghi delta vào `docs/contracts/HANDOFF.md`; đồng bộ sang `d:\UavPms_FEE\docs\contracts\`.
3. **SignalR sạch (chỉ `/hubs/notifications`)**:
   - Tách route Ocelot `/hubs/*/negotiate` dùng `http`, WebSocket dùng `ws`.
   - Gỡ toàn bộ Hub method cho client `Broadcast*` trên `NotificationHub`; mỗi sự kiện nghiệp vụ phát **1 event duy nhất**, `Distinct` connection ID; FE khử trùng lặp trước khi hiện Toast/Popup và tự rejoin đầy đủ group sau `onreconnected`.
4. **Chuẩn Code sạch để Dev vào Review được (constitution `C-06`, judge `.agents/skills/pr-review-judge/SKILL.md`)**:
   - **Không viết code 1 dòng (one-liner) hay ternary lồng nhau**: Viết luồng `if / return` (guard clause) thẳng từ trên xuống, tối đa 2 cấp `if`, dễ trace từng dòng.
   - **Gom helper/utils dùng chung — KHÔNG duplicate, KHÔNG tạo nhiều class dư thừa**: Tái sử dụng `src/app/shared/utils/` (FE) và `Shared` utilities (BE); tuyệt đối không copy-paste hàm parse/date/mapper mới nếu đã có sẵn.
   - **Không comment tràn lan**: Chỉ viết comment ngắn tiếng Việt ở đúng chỗ quy tắc nghiệp vụ hoặc edge case quan trọng để giải thích *TẠI SAO*. Kết thúc mỗi batch bằng **"Tóm tắt luồng để bảo vệ code"** (5–8 dòng).

---

## 7. Quy trình & Lộ trình Thực thi AI-Native v2.0 (Mainflow-First — Chống Lan Man)

1. **Nguyên tắc làm việc (Zero-Context Onboarding & Anti-Banking Ceiling)**:
   - Bắt đầu mọi phiên làm việc từ **lỗi thực tế / Mainflow** trước khi làm CI/YAML hay refactor phụ.
   - Áp dụng **Vertical Slice**: 1 tính năng / 1 lỗi P0 = 1 lát gọn (~250–450 dòng) + 1 lượt **Independent Judge** theo 3 tầng rủi ro (Tier 1 Bảo mật thật / Tier 2 UI & Nghiệp vụ / Tier 3 CI tĩnh — **cấm over-engineering SRE mức ngân hàng**).
   - Luôn giữ working tree sạch WIP (cất WIP sang nhánh `wip/*`), chạy test nhắm mục tiêu khi lặp → 1 lần full gate cuối (`npm run verify:all` / `dotnet test UavPms.sln`), reset chat khi chuyển domain.
2. **Lộ trình 5 Đợt đồng bộ v2.0**:

| Đợt | Trọng tâm | Backend (`D:\UavPms_BEE`) | Frontend (`d:\UavPms_FEE`) |
|---|---|---|---|
| **Đợt 0** *(Đang chốt)* | **Nền tảng, Bảo mật P0 & Chạy thông Luồng chính** | Đã xong `H`, `C1`, `C2a`, `C2b`, `C3a`, `G1` (P0-5), `N1` (P0-3). Làm nốt: **`P0-4` (`N2+N3`)** + **`P0-1`** + **`P0-2`** (MailKit SMTP) + **`CU`** (`CreateUser`). | Đã xong `FE-REQ-002` (Lint/Utils), `FE-REQ-003` (gỡ phân hệ thừa), `FE-REQ-004` 4/6 màn GIS. Chốt **`FE-REQ-005`** (Check-in realtime + Kết quả giám định đồng nhất) + sửa 2 lỗi CI PR + sort `/ai-review` mới nhất lên đầu. |
| **Đợt 1** | **Dọn DB, Silent Refresh, List Ordering & OpenAPI v1.0** | Migration **DROP 4 bảng** (+ xử lý `DroneTelemetry`), `InspectionMedia.MissionId` & `TowerId` nullable. Chuẩn hóa 1 `ApiResponse` + `camelCase` + mặc định **OrderByDescending mới nhất** toàn bộ API. **Xuất `openapi.json` v1.0**. | **Silent Refresh Token** (không bị văng khi đang dùng). Sync `docs/contracts/openapi.json` v1.0. Chuyển nốt 2 màn Pre-Mission sang **Local-only GIS** (`FE-REQ-004` PR-1b2). |
| **Đợt 2** | **Drone BIST/FC, Pre-Mission 3 Role, Check-in GPS mặc định 100m & Telemetry MF03** | Chuyển BIST/FC sang Drone Detail (`Technician`/`Admin`), bỏ BIST khỏi Pre-Mission, MF01 chọn số lượng → MF02 chọn đích danh 3 role → cả 3 `Accept` → `Inspector` Check-in GPS trong bán kính hiệu lực (mặc định 100m) tại Cột 1 + bắn SignalR `/hubs/notifications`. Telemetry **MQTT** RAM-only (delay `≤ 10s`, không lưu DB). `SystemAdmin` full quyền + `SystemSettings`. | Nối UI Chi tiết Drone (BIST/FC/nhập tay cho `Technician`/`Admin`), bỏ kiểm tra Drone ở Pre-Mission, MF02 chọn 3 role + 3 nút `Accept`, Check-in GPS mặc định `100m` tại Cột 1, nối telemetry **MQTT** (chỉ khi `InProgress`) trên Local GIS, UI `SystemSettings` cho `SystemAdmin`. |
| **Đợt 3** | **EXIF GPS/Video Frame, Xóa "AI Review" & `N/A`, Auto Maintenance, Notification Matrix** | Trích EXIF GPS ảnh & frame lỗi video gắn cột gần nhất (`TowerId` nullable), cho phép đổi cột. Mở quyền **Xem** defect cho mọi thành viên Mission (chỉ `Analyst` Mission / `SystemAdmin` **Duyệt**). **Tạo `MaintenanceTicket` Open, Manager/SystemAdmin giao Technician sau.** Chia đúng Notification Matrix + Hangfire cron + chống duplicate SignalR. | Upload ảnh không cần chọn cột + đổi cột thủ công, **bỏ chữ `"AI Review"` sau duyệt**, **xóa sạch `N/A`**, đồng nhất UI các role, bỏ `preferredModel` & khóa `20MB`/`200MB`, khử duplicate popup Notification, mặc định mọi list mới nhất lên đầu. |
| **Đợt 4** | **Kiểm thử tích hợp thật Zero Mock & Bảo vệ đồ án** | Test tích hợp thật (SMTP OTP, RabbitMQ AI + EXIF/Video, GPS 100m Check-in, Telemetry ≤ 10s RAM-only, Hangfire cron, Notification Matrix). | Playwright E2E đủ 5 luồng + Multi-role + Silent Refresh + Test rút mạng bản đồ PMTiles + dọn code theo `C-06`. |

---

## 8. Phụ lục Chuẩn hóa (Canonical Enums, `SystemSettings` Keys & SignalR Events)

### 8.1. Canonical Enums & Nhãn hiển thị UI bắt buộc
- **`Role`** (5 giá trị cố định): `SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`.
- **`MissionStatus`** (9 trạng thái): `Draft`, `PendingAcceptance`, `Postponed`, `Confirmed`, `Ready`, `InProgress`, `Suspended`, `Completed`, `Cancelled`.
- **`MaintenanceTicketStatus`** (6 trạng thái): `Open`, `Assigned`, `InProgress`, `PendingVerification`, `Closed`, `Cancelled`.
- **`AnomalyValidationStatus`** *(cấm tuyệt đối chữ `"AI Review"` / `"Chờ AI"` sau khi đã duyệt; cấm `"N/A"`; chuỗi DB/API dùng **`Confirmed`**, thuật ngữ `"Approved"` trong tài liệu V3 = `Confirmed`)*:
  - `Pending` → UI: **`Chờ duyệt`**
  - `Confirmed` *(DB/API chuẩn; `"Approved"` trong V3)* → UI: **`Đã xác nhận`**
  - `Rejected` → UI: **`Đã loại bỏ`**
  - `Resolved` → UI: **`Đã khắc phục`**
- **`SeverityLevel`**: `Emergency` *(UI: `Khẩn cấp`)* | `Normal` *(UI: `Bình thường`)*.
- **`DroneTechnicalStatus`**: `Ready` *(UI: `Đạt chuẩn / Sẵn sàng`)* | `MaintenanceRequired` *(UI: `Không đạt / Cần bảo trì`)*.
- **`MediaType`**: `Image` (`image/jpeg`, `image/png`, `image/webp` ≤ 20 MB) | `Video` (`video/mp4` ≤ 200 MB).
- **`InspectionProjectStatus` ([V3])**: `Draft` | `Active` | `Completed` | `Cancelled`.
- **`TargetAssetType` ([V3])**: `Tower` | `Span`.
- **`AiProcessingStatus` ([V3])**: `Queued` | `Processing` | `Completed` | `Failed` | `Skipped`.
- **`MediaReviewStatus` ([V3])**: `Pending` | `Clean` | `HasAnomalies`.
- **`ExecutionMethod` ([V3])**: `PowerCut` | `Hotline`.

### 8.2. Canonical `SystemSettings` Keys (Quản trị bởi `SystemAdmin` tại `/api/v1/system-settings`)

| Key chuẩn (`SystemSettings`) | Mặc định | Đơn vị / Biên | Service tiêu thụ |
|---|---:|---|---|
| `Mission:CheckInGeofenceRadiusMeters` | `100` | mét (`> 0`) | `OperationsService` |
| `PreMissionMaxValidityDays` | `7` | ngày (`1..7`) | `OperationsService` |
| `PreMissionMaxWindSpeedMs` | `12` | m/s | `OperationsService` |
| `PreMissionMinBatteryPct` | `30` | % (`20..100`) | `OperationsService` |
| `MaxImageSizeMb` | `20` | MB (`<= 20`) | `AIInspectionService` |
| `MaxVideoSizeMb` | `200` | MB (`<= 200`) | `AIInspectionService` |
| `AccessTokenExpiryMinutes` | `15` | phút | `IdentityService` |
| `RefreshTokenExpiryDays` | `7` | ngày | `IdentityService` |
| `RemindBeforeFlightMinutes` | `30` | phút | `NotificationService` (Hangfire) |
| `CheckInOverdueMinutes` | `15` | phút | `NotificationService` (Hangfire) |
| `EmergencyAiReviewOverdueMinutes` | `30` | phút | `NotificationService` (Hangfire) |
| `MaintenanceRemindNormalHours` | `24` | giờ | `NotificationService` (Hangfire) |
| `MaintenanceRemindEmergencyHours` | `2` | giờ | `NotificationService` (Hangfire) |
| `Maintenance:StandardSlaDays` *(SLA mặc định `OTHER` `Normal` [V3])* | `7` | ngày (`> 0`) | `OperationsService` / `AIInspectionService` |
| `Maintenance:EmergencySlaDays` *(SLA mặc định `OTHER` `Emergency` [V3])* | `1` | ngày (`> 0`) | `OperationsService` / `AIInspectionService` |
| `OtherCategoryDefaultNormalSeverityWeight` *([V3] mức thấp nhất 5 class AI)* | `0.6` | hệ số (`0..1`) | `AIInspectionService` / `OperationsService` |
| `OtherCategoryDefaultEmergencySeverityWeight` *([V3] mức cao nhất 5 class AI)* | `1.0` | hệ số (`0..1`) | `AIInspectionService` / `OperationsService` |
| `StandaloneMediaRetentionDays` | `7` | ngày | `AIInspectionService` / Hangfire |

### 8.3. Realtime Contract — SignalR (thông báo) & MQTT (telemetry) (`camelCase`, có xác thực)
- **`/hubs/notifications`** (`NotificationService` — Ocelot tách HTTP `/negotiate` + WS): mỗi sự kiện nghiệp vụ phát **1 event duy nhất**, `NotificationConnectionRegistry` lọc `Distinct` `connectionId` và dọn group ở `OnDisconnectedAsync`; FE deduplicate theo `notificationId` / `eventId` (dự phòng `type + referenceId + actorId`) trước khi hiện Popup/Toast.
- **MQTT telemetry**: EMQX Cloud → Angular trực tiếp bằng WSS, RAM-only trong FE, chỉ khi InProgress. Không ghi bảng DroneTelemetry; backend không có hub/REST telemetry. Xem realtime-events.md §2.
