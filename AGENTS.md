# UAV-PMS Backend — Agent Guide (Claude Code · Codex · Antigravity)

Repo BE `D:/UavPms_BEE`, .NET 9 microservices + Ocelot Gateway. FE ở `D:/UavPms_FEE`. Chạy mọi lệnh từ gốc repo.
Bất biến `C-01..C-07`: `.specify/memory/constitution.md` (đọc trước mọi việc). Mâu thuẫn → constitution > spec > contracts > code.

**Antigravity / agent không có hook:** BẮT BUỘC theo `.agent/rules/10-phase-gate.md` — Fast Lane: 1 REQ = 1 phiên BUILD (PLAN → dừng duyệt → TEST khóa → CODE → VERIFY) + 1 phiên JUDGE độc lập; in STATUS mỗi bước.

**Phạm vi dự án (Human Owner, 2026-12-07):** Đây là **đồ án capstone**, không phải hệ thống production/enterprise. Ưu tiên số 1: **luồng chính chạy đúng và FE dùng mượt**. Giữ các bất biến cốt lõi (C-01..C-07: phân quyền 5 role theo vùng, migration qua Actions, không dữ liệu giả, contract/envelope). **Không** tự mở rộng sang edge case sâu (race condition hiếm, kịch bản tấn công giả định, chuỗi lỗi lồng nhiều tầng, hardening bảo mật ngoài spec): ghi vào "Quyết định tạm"/backlog, không chặn slice, không tự thêm FR. JUDGE chỉ Blocking khi sai spec FROZEN, vỡ luồng chính/FE, hoặc vi phạm C-xx rõ ràng.

## 1. Fast Verification Commands

```powershell
dotnet build UavPms.sln -c Release --no-restore                                   # chốt 1 lần cuối slice
dotnet test <Project>.csproj --filter "FullyQualifiedName~<TênLớp>"                # lặp nhanh, đúng project
dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj
cd tests/playwright-api; npx playwright test specs/08-missions.spec.js             # contract qua Gateway (cần stack chạy)
node scripts/sync/generate-api-index.mjs                                           # tái sinh docs/contracts/api-index.md
./scripts/export-openapi.ps1 -GatewayBaseUrl http://localhost:5194                 # kiểm openapi; thêm -OutputPath/-ReplaceExisting khi được phép ghi
```

- Lặp: chỉ test đúng project. Gate cuối: `dotnet test UavPms.sln -c Release --no-build` 1 lần.
- Thiếu hạ tầng → báo "chưa chạy" kèm lý do, không đánh dấu Pass. Bảng đầy đủ: `tests/TEST_CATALOG.md`.

## 2. Repository Map & Routing Table

| Cần gì | Mở file |
|---|---|
| 7 bất biến (hook khóa) | `.specify/memory/constitution.md` |
| Nghiệp vụ, 5 luồng, enum, SystemSettings, §3 schema | `docs/MASTER_SYSTEM_SPEC.md` (v2.2) |
| Endpoint đã có / route trùng / legacy | `docs/contracts/api-index.md` (sinh từ `openapi.json`) |
| Schema request/response chi tiết | `docs/contracts/openapi.json` (đọc theo đoạn, grep tên schema) |
| Role × endpoint, luật vùng, mã lỗi 403 | `docs/contracts/rbac-matrix.md` |
| SignalR `/hubs/notifications`, MQTT telemetry | `docs/contracts/realtime-events.md` |
| Delta BE↔FE còn mở | `docs/contracts/HANDOFF.md` |
| Schema DB, bảng đã/chờ DROP | `docs/database/ERD_v2_2_TARGET_SCHEMA.md` |
| CQRS, đặt tên, `ApiResponse`, phân trang | `docs/conventions.md`, `docs/service-architecture.md` |
| Tầng test & lệnh chạy | `tests/TEST_CATALOG.md` |
| Yêu cầu từng batch + Gate 5 | `specs/<REQ-ID>/{spec,acceptance,tasks}.md`, `specs/RTM.md`, mẫu `specs/_template/` |
| Bản đồ tài liệu | `docs/README.md` |

| Service | Đường dẫn | Trách nhiệm |
|---|---|---|
| IdentityService | `Services/IdentityService/` | JWT, OTP, user/role, phiên, thu hồi token |
| OperationsService | `Services/OperationsService/` | Tài sản, UAV, MF01–MF03, check-in, MQTT telemetry RAM, bảo trì, báo cáo, settings; **sở hữu EF migration** |
| AIInspectionService | `Services/AIInspectionService/` | Media, AI run (RabbitMQ ↔ FastAPI worker), review defect |
| NotificationService | `Services/NotificationService/` | `Notifications`, SignalR `/hubs/notifications`, email Brevo, Hangfire |
| Detection evaluation | `Services/AIInspectionService/` | Chấm detection nội bộ bằng `IInspectionEvaluationClient` |
| Gateway | `UavPms.ApiGateway/` | Ocelot routing, auth, Swagger gộp |
| Shared | `Shared/UavPms.Shared.Contracts/` | DTO/Enum/hằng dùng chung (`UserRoles`, events, `ApiResponse`) |

Không đọc: `docs/reports/**` (báo cáo đồ án, bị chặn), `../UavPms_Holdout/**`, `.env*`, `secrets/**`.

## 3. Contract-First & Chống dư API (BẮT BUỘC)

1. **Trước khi thêm/sửa endpoint**: tra `docs/contracts/api-index.md`. Nhóm chức năng đã có route → dùng/mở rộng route đó. **Cấm tạo route trùng nhóm** hoặc gọi/nhân bản route trong mục Cảnh báo (W-xx).
2. Quyền: đối chiếu `rbac-matrix.md`; role dùng hằng `UserRoles.*`, kiểm vùng/ownership trong service.
3. Controller action mới/sửa: **đủ `[ProducesResponseType]` `200/400/401/403/404`** (+`409` nếu có xung đột), trả `ApiResponse` `camelCase`, list mặc định `DESC`, phân trang `page`/`pageSize` 1-based.
4. Đổi REST → xuất lại `openapi.json` → `node scripts/sync/generate-api-index.mjs` → ghi 1 dòng delta `HANDOFF.md`, **cùng PR**.
5. Đổi SignalR/MQTT → cập nhật `realtime-events.md`. Đổi role/luật vùng → `rbac-matrix.md`.

## 4. SDD & Test tối thiểu (C-07)

| Pha (`SDD_PHASE` trong `.claude/settings.local.json`) | Được sửa | Bị hook chặn (`exit 2`) |
|---|---|---|
| `SPEC` | `specs/**`, constitution, `MASTER_SYSTEM_SPEC.md` | test đã khóa |
| `RED` | test mới + file trong `.claude/locked-tests.txt` | `specs/**`, constitution |
| `CODE` (mặc định) | `Services/`, `Shared/`, Gateway, docs khác | `specs/**`, constitution, test đã khóa |

- Chỉ code đúng `FR-xxx`/`HC-xx` của `spec.md` FROZEN. Tier 1 (Auth/RBAC/Ocelot/SignalR/MQTT/Migration): **RED → LOCK → GREEN**.
- Mỗi FR ≥ 1 test + nhánh `401/403/404/400`. Cấm sửa assertion để che bug; đổi assertion đã khóa cần Human Owner duyệt và ghi lý do vào `locked-tests.txt`.
- Gate 5 chạy in-process (`WebApplicationFactory<Program>`, JWT/DB thật cô lập), không phụ thuộc server ngoài.

## 5. Kỷ luật Code (C-06) & Bảo mật (C-02, C-03)

- `if/return` đi thẳng, guard clause sớm, lồng tối đa 2 cấp; cấm nested ternary, chuỗi LINQ > 3 toán tử khó đọc, magic string/number (dùng enum/hằng).
- Tái sử dụng `Shared/UavPms.Shared.Contracts`, `ApiResponse`, helper phân trang, `GeographicAccessFilter`, `MissionScope`/`IMissionAccessPolicy`; cấm nhân bản helper. Hàm ~15–40 dòng.
- Comment ngắn tiếng Việt giải thích *TẠI SAO*. Cuối slice: **"Tóm tắt luồng để bảo vệ code"** 5–8 dòng (file sửa, luồng dữ liệu, edge case nằm ở hàm nào).
- **Human-Approval-Required**: `IdentityService` (user/role, OTP, JWT, password, session), `.github/workflows/**`, production migration.
- Migration EF chỉ trong OperationsService, apply qua GitHub Actions; cấm `SQL DROP` tay. Cấm `DroneHandover` mới, `MockAiWorker`, dữ liệu giả, OTP bypass, ghi `DroneTelemetry`.
- Log theo mã lỗi + correlation ID; không log JWT/OTP/password/email thật/tọa độ thô.

## 6. Small Batches

1. Mainflow/demo trước: xác nhận phạm vi, Gate 5, working tree sạch WIP ngoài slice.
2. 1 slice = 1 lỗi P0 hoặc 1 tính năng trọn (~250–450 dòng diff) + 1 lượt Judge độc lập. Tối đa 1 vòng sửa.
3. Đổi domain (Workflow → Notification → Auth) → reset phiên để giữ context sạch. Dừng sau mỗi slice chờ review.

## 7. On-Demand Skills (`.agents/skills/<tên>/SKILL.md`)

| Skill | Nạp khi |
|---|---|
| `spec-contract-architect` | Chốt yêu cầu mới thành `specs/<REQ-ID>/` (pha `SPEC`, không sửa code) |
| `tdd-red-author` | Viết test RED cho FR/HC rồi khóa (pha `RED`) |
| `dotnet-microservice-feature` | Thêm/sửa REST endpoint theo spec (pha `CODE`) |
| `be-schema-and-async` | Chạm EF migration, PostGIS, RabbitMQ, Hangfire, MQTT telemetry, SignalR |
| `cross-stack-bugfix` | Bug tích hợp BE–FE (`403`, thiếu field, lệch status/realtime) |
| `uav-security-gate` | Sửa/review Identity, scope/IDOR, upload/EXIF/MinIO, tọa độ, logging, AuditLogs |
| `qa-contract-verifier` | Phiên sạch sau code: kiểm route trùng, envelope, `401/403/404` |
| `pr-review-judge` | Phiên sạch: chấm diff theo constitution + spec, PASS/FAIL |
