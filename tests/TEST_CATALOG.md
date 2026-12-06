# Test Catalog — UAV-PMS Backend

> Gộp 14 `tests/**/README.md` (đã xóa). Chạy từ gốc repo. Số TC/kết quả PASS **không** ghi tĩnh ở đây — kết quả thật lấy từ lần chạy (`dotnet test`, TRX, JUnit, dashboard `api-test`).
> Chọn tầng test: **Gate 5 / Tier 1 → tầng 1–2 (in-process, tự chạy trong `dotnet test`)**. Tầng 3–5 cần Gateway đang chạy (`http://127.0.0.1:5194`), chỉ dùng làm probe/regression, không thay Gate 5.

## 1. Unit + in-process (.NET xUnit) — mặc định cho mọi slice

| Service / Tầng | Đường dẫn | Phạm vi | Lệnh chạy |
|---|---|---|---|
| Identity — unit/API | `Services/IdentityService/UavPms.IdentityService.Tests/` | Auth, OTP, JWT, user/role, settings | `dotnet test Services/IdentityService/UavPms.IdentityService.Tests/UavPms.IdentityService.Tests.csproj` |
| Operations — unit | `Services/OperationsService/UavPms.OperationsService.Tests/` | Mission, MF01, maintenance, master data, settings, outbox | `dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj` |
| AIInspection — unit | `Services/AIInspectionService/UavPms.AIInspectionService.Tests/` | Policy truy cập, AI run, review, GPS→cột | `dotnet test Services/AIInspectionService/UavPms.AIInspectionService.Tests/UavPms.AIInspectionService.Tests.csproj` |
| Notification — unit | `Services/NotificationService/UavPms.NotificationService.Tests/` | Notifier, hub scope, email (Brevo), realtime | `dotnet test Services/NotificationService/UavPms.NotificationService.Tests/UavPms.NotificationService.Tests.csproj` |
| InspectionEvaluation — unit | `Services/InspectionEvaluationService/UavPms.InspectionEvaluationService.Tests/` | Engine chấm điểm, ngưỡng động | `dotnet test Services/InspectionEvaluationService/UavPms.InspectionEvaluationService.Tests/UavPms.InspectionEvaluationService.Tests.csproj` |
| Gateway — route security | `UavPms.ApiGateway.Tests/` | Ocelot route, `[Authorize]`, không lộ `/hangfire`, `/ai-service` | `dotnet test UavPms.ApiGateway.Tests/UavPms.ApiGateway.Tests.csproj` |

Lọc 1 lớp/ca: `dotnet test <csproj> --filter "FullyQualifiedName~<TênLớp>"`.

## 2. Integration (.NET, PostgreSQL thật + JWT thật, `WebApplicationFactory`)

| Service / Tầng | Đường dẫn | Phạm vi | Lệnh chạy |
|---|---|---|---|
| Operations — integration | `Services/OperationsService/UavPms.OperationsService.IntegrationTests/` | `Be101*`, `Be005*`, mission flow, import cột, bottom-up modular | `dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj` |
| AIInspection — integration | `Services/AIInspectionService/UavPms.AIInspectionService.IntegrationTests/` | `AiAccessAcceptanceTests` (AC-AI01..10) | `dotnet test Services/AIInspectionService/UavPms.AIInspectionService.IntegrationTests/UavPms.AIInspectionService.IntegrationTests.csproj` |

Chốt cuối 1 lần: `dotnet build UavPms.sln -c Release --no-restore && dotnet test UavPms.sln -c Release --no-build`.
File đã khóa (không sửa ở pha `CODE`): `.claude/locked-tests.txt`.

## 3. Playwright API (Node) — contract & status code qua Gateway

| Service / Tầng | Đường dẫn | Phạm vi | Lệnh chạy |
|---|---|---|---|
| Toàn hệ thống | `tests/playwright-api/specs/01..14-*.spec.js` | auth, users, regions, towers, missions, drones, inspections, monitor/audit, AI, notifications, health/swagger | `cd tests/playwright-api && npm ci && npx playwright test` |
| 1 nhóm | như trên | ví dụ missions | `npm run test:missions` (xem `package.json` cho `test:auth`, `test:ai`, …) |

Dùng cho `qa-contract-verifier`: kiểm envelope `ApiResponse` `camelCase`, `401/403/404`.

## 4. Python suites (requests/gRPC) — regression theo service, cần Gateway chạy

| Service / Tầng | Đường dẫn | Phạm vi | Lệnh chạy |
|---|---|---|---|
| Identity — auth | `tests/IdentityService/auth-suites/` | login 2 bước, refresh token, OTP send/verify, reset password, `/users/me` | `python3 tests/IdentityService/auth-suites/run_all_suites.py` |
| Identity — users | `tests/IdentityService/user-suites/` | tạo/list/update user, `/users/assignable`, RBAC | `python3 tests/IdentityService/user-suites/run_all_suites.py` |
| Operations | `tests/OperationsService/{region,tower,mission,maintenance,monitor,media,flightlog}-suites/` | CRUD + luồng nghiệp vụ theo nhóm | `python3 tests/OperationsService/run_all_operations_suites.py` |
| Notification | `tests/NotificationService/notification-suites/` | tạo, history, read, delete, hub, consumer, email, jobs | `python3 tests/NotificationService/run_all_notification_suites.py` |
| InspectionEvaluation | `tests/InspectionEvaluationService/evaluation-suites/` (+ `engine-runner/`) | gRPC `EvaluateDetection`, math engine, config options, HTTP health | `python3 tests/InspectionEvaluationService/run_all_evaluation_suites.py` |

- Cài: `pip install -r tests/<Service>/requirements.txt` (Identity: trong từng `*-suites/`; Notification: chỉ cần `requests`).
- 1 suite: `python3 tests/<Service>/<nhóm>-suites/test_<tên>_suite.py`.
- Biến: `GATEWAY_URL` (mặc định `http://127.0.0.1:5194`). Tài khoản test lấy từ biến môi trường, không commit mật khẩu.

## 5. `api-test/` — regression runner độc lập (FastAPI + pytest, Docker)

| Service / Tầng | Đường dẫn | Phạm vi | Lệnh chạy |
|---|---|---|---|
| E2E qua Ocelot | `api-test/tests/test_*.py` | auth, health, mission, pre-mission, drone inspection, inspection, telemetry, MF03/MF04 lifecycle | `docker compose -f docker-compose.yml -f docker-compose.test.yml up -d --build` → `POST http://localhost:8081/api/run` |

Credential theo role: `api-test/data/roles.json` (gitignored, copy từ `roles.example.json`). Chi tiết: `api-test/README.md`.

## 6. Luật chọn & viết test (tóm tắt — chi tiết ở `.claude/rules/be-testing.md`)

- Mỗi `FR-xxx`/`HC-xx` ≥ 1 test; luôn có nhánh `401`, `403` (sai role **và** sai vùng/ownership), `404`, `400` biên dữ liệu.
- Dữ liệu synthetic scrubbed (email `@example.test`, tọa độ giả lập trong fixture) — không dùng dữ liệu production/PII.
- Không test hay fixture cho `DroneHandover`, `MockAiWorker`, ghi `DroneTelemetry`, `EmergencyAlerts` mới.
- Smoke fixture ảnh: `tests/smoke/fixtures/`. Ops smoke AI: `scripts/ops/smoke_ai_flow.sh`.
