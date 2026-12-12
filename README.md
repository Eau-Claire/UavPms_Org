# UAV-PMS — Hệ thống quản lý kiểm tra lưới điện bằng UAV (Backend)

Đồ án tốt nghiệp (SEP490). Hệ thống quản lý toàn bộ vòng đời kiểm tra đường dây truyền tải điện bằng drone:
lập dự án và đánh giá sẵn sàng, giao nhiệm vụ bay, check-in hiện trường, tải ảnh/video, AI phát hiện khiếm khuyết,
duyệt kết quả, lập phiếu bảo trì và xuất biên bản PDF.

Repo này là **Backend** (.NET 9 microservices + Ocelot API Gateway). Các repo đi kèm:

| Thành phần | Repo | Vai trò |
|---|---|---|
| Backend (repo này) | `Eau-Claire/UavPms_Org` | REST API, nghiệp vụ, DB, realtime, gọi AI |
| Frontend | [`Eau-Claire/UavPms_FE`](https://github.com/Eau-Claire/UavPms_FE) | Angular web app cho 5 vai trò |
| Mô hình AI | [`Eau-Claire/Uav-Powerline-Defect-Detection`](https://github.com/Eau-Claire/Uav-Powerline-Defect-Detection) | Huấn luyện YOLO phát hiện khiếm khuyết, deploy trên Modal GPU |
| Telemetry | [`Eau-Claire/uavpms-telemetry-streaming`](https://github.com/Eau-Claire/uavpms-telemetry-streaming) | Phát vị trí drone thời gian thực qua MQTT (EMQX) cho FE |

Bản chạy thật: <https://uavpms.ddns.net> (Swagger: <https://uavpms.ddns.net/swagger/index.html>).

---

## 1. Nghiệp vụ chính

**Mô hình lưới điện:** Vùng (Thành phố → Phường) → Tuyến đường dây → Cột điện (có thứ tự) → Khoảng cột.
Một **dự án** gắn với **1 vùng và 1 tuyến**. Một **nhiệm vụ** bay một đoạn **cột liền nhau** trên tuyến đó.
Tiến độ dự án tính theo số nhiệm vụ hoàn thành (không kiểm tra từng cột, không có bay bù).

| Luồng | Nội dung | Vai trò chính |
|---|---|---|
| Đăng nhập | Mật khẩu + OTP qua email, thiết bị tin cậy, làm mới token ngầm | Mọi vai trò |
| Dự án | Tạo dự án theo 1 tuyến, kích hoạt, đóng | SystemAdmin, Manager |
| **MF01** — Đánh giá sẵn sàng | Chọn đoạn cột liền nhau, drone đạt chuẩn, thời tiết, số lượng nhân sự theo vai trò | Manager |
| **MF02** — Lập & giao nhiệm vụ | Tạo nhiệm vụ từ MF01, chọn đích danh Inspector / Analyst / Technician, 3 bên xác nhận | Manager |
| **MF03** — Thực hiện bay | Check-in GPS trong bán kính quanh cột đầu, nhật ký bay, sự cố, telemetry realtime | Inspector |
| **MF04** — Phân tích AI | Tải ảnh (GPS từ EXIF) / video, AI phát hiện khiếm khuyết trên Modal GPU, Analyst duyệt | Inspector, Analyst |
| Bảo trì | Phiếu bảo trì từ khiếm khuyết đã duyệt, Technician sửa và tải ảnh sau sửa chữa, Manager nghiệm thu | Manager, Technician |
| Báo cáo | Biên bản nhiệm vụ / dự án dạng PDF (giờ Việt Nam UTC+7), thống kê | Manager, SystemAdmin |
| Thông báo | Chuông in-app realtime (SignalR), email, nhắc hạn tự động (Hangfire) | Mọi vai trò |

**5 vai trò:** `SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`. Một người có thể có nhiều vai trò.
Trừ SystemAdmin, mọi vai trò chỉ thấy dữ liệu **trong vùng được gán** (`UserGeographicScopes`); vai trò thực thi chỉ thấy
nhiệm vụ mình được giao. Chi tiết: [`docs/contracts/rbac-matrix.md`](docs/contracts/rbac-matrix.md).

---

## 2. Kiến trúc

```text
Trình duyệt (Angular FE)
   │  HTTPS / WebSocket
   ▼
UavPms.ApiGateway (Ocelot) ── JWT, CORS, gộp Swagger
   ├── IdentityService ........ đăng nhập, OTP, JWT/refresh token, user, role, thiết bị tin cậy
   ├── OperationsService ...... lưới điện, drone, dự án, MF01–MF03, bảo trì, báo cáo PDF, settings
   │                            (sở hữu EF Core migration)
   ├── AIInspectionService .... media (MinIO), hàng đợi phân tích AI, gọi Modal GPU qua HTTPS, duyệt khiếm khuyết
   └── NotificationService .... thông báo, SignalR /hubs/notifications, email Brevo, Hangfire jobs

Hạ tầng: PostgreSQL + PostGIS · RabbitMQ (sự kiện giữa service) · Redis · MinIO (S3) · Modal (GPU YOLO)
Telemetry drone: UAV → MQTT (EMQX) → FE nhận trực tiếp qua WSS, không qua Backend, không lưu DB.
```

| Service | Thư mục | Ghi chú |
|---|---|---|
| API Gateway | `UavPms.ApiGateway` | Cổng duy nhất ra ngoài, mặc định `http://localhost:5194` |
| IdentityService | `Services/IdentityService` | |
| OperationsService | `Services/OperationsService` | Chạy migration DB khi `RUN_MIGRATIONS=true` |
| AIInspectionService | `Services/AIInspectionService` | Ảnh/video xử lý nền; video dùng ffmpeg trong image |
| NotificationService | `Services/NotificationService` | Dashboard Hangfire `/hangfire` |
| Shared | `Shared/UavPms.Shared.Contracts` | DTO, enum, hằng số, sự kiện dùng chung |

Mỗi service theo Clean Architecture: `API` → `Application` (CQRS/MediatR) → `Domain` → `Infrastructure` (EF Core).
Mọi response bọc trong `ApiResponse` (`camelCase`), danh sách phân trang `page`/`pageSize`.

**Công nghệ:** .NET 9, ASP.NET Core, Ocelot, MediatR, FluentValidation, EF Core + Npgsql/NetTopologySuite,
PostgreSQL 17 + PostGIS, RabbitMQ, Redis, MinIO, Hangfire, SignalR, QuestPDF, Serilog, xUnit + Testcontainers,
Docker Compose, GitHub Actions.

---

## 3. Chạy trên máy local

### 3.1. Cần cài

- Docker Desktop (hoặc Docker Engine + Compose v2)
- .NET SDK 9 (chỉ cần nếu muốn build/chạy test ngoài Docker)
- `psql` (PostgreSQL client) để chạy script seed
- Node.js 20+ nếu chạy Frontend
- Tài khoản [Brevo](https://www.brevo.com) miễn phí để gửi email OTP (đăng nhập bắt buộc OTP, không có cách bỏ qua)

### 3.2. Tạo mạng Docker và database PostGIS

Compose của Backend không tự chạy Postgres (trên server Postgres chạy riêng), nên ở local tạo 1 container PostGIS
trên mạng `uavpms-infra`:

```bash
docker network create uavpms-infra
docker run -d --name uavpms-db --network uavpms-infra \
  -e POSTGRES_USER=uavpms -e POSTGRES_PASSWORD=uavpms_local -e POSTGRES_DB=uavpms \
  -p 127.0.0.1:5432:5432 postgis/postgis:17-3.5
```

### 3.3. Tạo file `.env` ở gốc repo

File này không được commit. Mẫu cho local (đổi các giá trị bí mật):

```env
ASPNETCORE_ENVIRONMENT=Development
RUN_MIGRATIONS=true

DB_CONNECTION=Host=uavpms-db;Port=5432;Database=uavpms;Username=uavpms;Password=uavpms_local
HANGFIRE_DB_CONNECTION=Host=uavpms-db;Port=5432;Database=uavpms;Username=uavpms;Password=uavpms_local

JWT_SECRET=<chuỗi ngẫu nhiên >= 32 ký tự>
JWT_ISSUER=UavPms
JWT_AUDIENCE=UavPmsClient
JWT_EXPIRY_MINUTES=60

REDIS_PASSWORD=<mật khẩu redis>
INTERNAL_SERVICES_SHARED_KEY=<chuỗi ngẫu nhiên>
AIService_ServiceKey=<chuỗi ngẫu nhiên>

# Email OTP (Brevo): API key + email người gửi đã xác minh trong Brevo
BREVO_API_KEY=<api key>
BREVO_FROM_EMAIL=<email người gửi>
BREVO_FROM_NAME=UavPms System

# Tùy chọn — lưu media trên MinIO; để trống thì lưu đĩa trong container
MINIO_ENDPOINT=
MINIO_ACCESS_KEY=
MINIO_SECRET_KEY=
MINIO_BUCKET=uav-media
MINIO_USE_SSL=false
MINIO_PUBLIC_BASE_URL=

# Tùy chọn — AI trên Modal GPU; để trống thì lượt phân tích AI sẽ báo lỗi, các luồng khác vẫn chạy
Modal__Url=
Modal__Key=
Modal__Secret=
```

Giá trị `.env` có ký tự đặc biệt thì đặt trong nháy đơn (`'...'`).

### 3.4. Build và chạy Backend

```bash
docker compose up -d --build
docker compose logs -f operationsservice   # đợi dòng apply migration xong
```

Lần đầu OperationsService tự tạo toàn bộ schema (migration) và seed sẵn role, loại khiếm khuyết, `SystemSettings`
mặc định. Sau khi DB đã có schema có thể đặt lại `RUN_MIGRATIONS=false`.

Kiểm tra: <http://localhost:5194/health> trả `200`. Swagger từng service bật khi `ASPNETCORE_ENVIRONMENT=Development`.

### 3.5. Seed vùng mẫu và tài khoản admin của bạn

```bash
psql "postgresql://uavpms:uavpms_local@localhost:5432/uavpms" \
  -v admin_email=ban@gmail.com -v admin_password='MatKhau@123' \
  -f scripts/seed_local_dev.sql
```

Script tạo vùng TP. Hồ Chí Minh + 2 phường, 1 tài khoản `SystemAdmin` bằng email của bạn (để nhận OTP) và gán phạm vi
vùng HCM cho mọi user đang hoạt động. Chạy lại nhiều lần không lỗi. Mật khẩu cần ≥ 8 ký tự, có chữ hoa, thường, số và ký tự đặc biệt.

Sau đó đăng nhập bằng email đó, nhập OTP trong email, rồi tạo dữ liệu theo đúng luồng trên giao diện:
tuyến điện → cột → drone → user các vai trò (gán vùng) → dự án → MF01 → MF02 → ...

### 3.6. Chạy Frontend

```bash
git clone https://github.com/Eau-Claire/UavPms_FE.git
cd UavPms_FE
npm ci
npm start        # http://localhost:5173
```

Mặc định bản dev của FE gọi API production. Muốn trỏ về Backend local, sửa `apiBaseUrl` trong
`src/environments/environment.development.ts` thành `http://localhost:5194/api/v1`. Gateway đã cho phép CORS từ
`http://localhost:5173`.

---

## 4. Kiểm thử

```bash
dotnet restore UavPms.sln
dotnet build UavPms.sln -c Release --no-restore
dotnet test UavPms.sln -c Release --no-build          # toàn bộ (integration cần Docker cho Testcontainers)
```

Chạy riêng một project / một lớp khi đang sửa:

```bash
dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj
dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj \
  --filter "FullyQualifiedName~Be204MaintenanceV3Gate5Tests"
```

- Unit test: xUnit + EF InMemory, mỗi service một project `*.Tests`.
- Gate 5 / integration: `WebApplicationFactory<Program>` chạy in-process với PostgreSQL + PostGIS thật qua Testcontainers
  và JWT thật; không cần server chạy sẵn.
- API qua Gateway (cần stack đang chạy): `tests/playwright-api`, `api-test`.

Danh mục đầy đủ: [`tests/TEST_CATALOG.md`](tests/TEST_CATALOG.md).

---

## 5. Triển khai (CI/CD)

| Workflow | Khi nào | Việc làm |
|---|---|---|
| `ci.yml` (Backend CI) | Push / PR | Restore, build Release, chạy test với Postgres/Redis/RabbitMQ trong CI, kiểm Docker build |
| `deploy.yml` | Sau CI xanh trên `main` (duyệt environment `production`) | SSH lên VPS, kiểm migration đã apply, `docker compose up`, health check |
| `ef-core-migrations.yml` | Chạy tay | Diễn tập migration trên bản sao DB, sinh script có checksum |
| `ef-core-migrations-apply.yml` | Chạy tay sau diễn tập | Backup DB production, apply migration, xác minh |

Migration chỉ nằm trong OperationsService và chỉ apply lên production qua 2 workflow trên (không chạy SQL tay).

---

## 6. Tài liệu

| Cần gì | File |
|---|---|
| Đặc tả nghiệp vụ tổng thể | [`docs/MASTER_SYSTEM_SPEC.md`](docs/MASTER_SYSTEM_SPEC.md) |
| Danh sách endpoint | [`docs/contracts/api-index.md`](docs/contracts/api-index.md), [`docs/contracts/openapi.json`](docs/contracts/openapi.json) |
| Phân quyền theo vai trò / vùng | [`docs/contracts/rbac-matrix.md`](docs/contracts/rbac-matrix.md) |
| SignalR & MQTT | [`docs/contracts/realtime-events.md`](docs/contracts/realtime-events.md) |
| Thay đổi BE ↔ FE | [`docs/contracts/HANDOFF.md`](docs/contracts/HANDOFF.md) |
| Thiết kế CSDL | [`docs/database-design/README.md`](docs/database-design/README.md) |
| Quy ước code, kiến trúc service | [`docs/conventions.md`](docs/conventions.md), [`docs/service-architecture.md`](docs/service-architecture.md) |
| Yêu cầu từng đợt (spec, acceptance) | [`specs/`](specs/), truy vết [`specs/RTM.md`](specs/RTM.md) |
| Sơ đồ (use case, sequence, class, activity) | [`docs/diagrams/`](docs/diagrams/) |

---

## 7. Xử lý sự cố

- **`docker compose up` báo thiếu biến:** kiểm tra `.env` đủ các biến ở mục 3.3, nhất là `REDIS_PASSWORD`, `JWT_SECRET`, `DB_CONNECTION`.
- **Service không kết nối được DB:** container `uavpms-db` phải nằm trong mạng `uavpms-infra` và `DB_CONNECTION` dùng `Host=uavpms-db`.
- **Không nhận được OTP:** kiểm tra `BREVO_API_KEY`, email người gửi đã xác minh trong Brevo, xem log `identityservice`.
- **Đăng nhập được nhưng không thấy dữ liệu:** user chưa được gán vùng; SystemAdmin gán vùng trong màn quản lý user.
- **Lỗi CORS trên trình duyệt:** thêm origin của FE vào `Cors:AllowedOrigins` trong `UavPms.ApiGateway/appsettings.json`.
- **Phân tích AI thất bại:** chưa cấu hình `Modal__Url`, `Modal__Key`, `Modal__Secret`.
- **Ảnh lớn bị từ chối:** giới hạn tải lên tối đa 50 MB (`Media:MaxUploadSizeMb`, chỉnh trong cài đặt hệ thống, trần 50 theo Gateway).
