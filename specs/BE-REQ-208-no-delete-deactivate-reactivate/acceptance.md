# [BE-REQ-208] Agreed Acceptance Test List (Gate 5 — Locked TDD)

> **Gate 5 Rule**: Danh sách test này được chốt trước khi Coding Agent sửa mã nguồn `Services/`. Gate 5 chạy in-process (`WebApplicationFactory` + JWT + PostgreSQL/PostGIS thật cô lập), `$env:CI="true"`.

- **Status**: `FROZEN`
- **Approved By (QA/PO/Human Owner)**: `Human Owner (DUYỆT BE-REQ-208; Q1=A, Q2=A, Q3, B1–B4)`
- **Approved Date**: `2026-12-07`

---

## 0. Quy trình Khóa Test Chống Gian Lận (`RED → LOCK → GREEN`)

1. **Pha `TEST` (`RED`)**: Viết test thất bại (RED) ánh xạ 1–1 tới `FR-001..FR-006` & `HC-01..HC-05` trong:
   - Gate 5 Integration tests (`OperationsService`): `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be208NoDeleteDeactivateReactivateGate5Tests.cs` (`WebApplicationFactory` + `PostgresFixture` PostGIS thật).
   - Cập nhật hẹp theo **Q3** đã được Human Owner duyệt trên 2 file test khóa: `Be201TowerSpanGate5Tests.cs`, `DeleteInUseGuardTests.cs`.
2. **Xác nhận `RED`**: Chạy `$env:CI="true"; dotnet test ...` thấy FAIL đúng lý do nghiệp vụ/contract (chưa có `PATCH /regions/{id}/status`, chưa lọc `includeInactive`, bật lại cột chưa khôi phục `Span` giữ `Id`, `DELETE` vẫn đặt `IsDeleted=true`…), không phải lỗi compile hay thiếu Docker.
3. **Khóa File Test**: Ghi lý do mở khóa theo Q3 vào `.claude/locked-tests.txt` (`"BE-REQ-208 supersede Q4b theo Human Owner 2026-12-07 (không xóa, kích hoạt lại được)"`) và append `Be208NoDeleteDeactivateReactivateGate5Tests.cs`, rồi commit `test(BE-REQ-208): lock red tests`.
4. **Pha `CODE` & `VERIFY`**: Chỉ sửa mã nguồn tới khi GREEN; không sửa assertion trong các file đã khóa; chạy verify với `$env:CI="true"`; xuất lại `openapi.json`, chạy `node scripts/sync/generate-api-index.mjs`, cập nhật `rbac-matrix.md`, `HANDOFF.md` (`D-21`), và `specs/RTM.md`.

---

## 1. Bảng Ánh xạ `FR-xxx` / `HC-xx` ↔ Test Case (Given-When-Then)

| Mã Spec | Kịch bản Gherkin (Given / When / Then) | Loại Test & Project Đích | Trạng thái |
|---|---|---|---|
| `FR-001` & `FR-005` | **Given** 1 `Region` đang hoạt động (không còn tài sản/vùng con active và không vướng mission mở) **When** `SystemAdmin` gọi `PATCH /api/v1/regions/{id}/status` `{ isActive: false }` **Then** trả `200` `isActive: false`; `GET /api/v1/regions` mặc định ẩn vùng này, `GET /api/v1/regions?includeInactive=true` hiện lại, `GET /api/v1/regions/{id}` vẫn trả `200`; **When** bật lại `{ isActive: true }` **Then** hiện lại trên `GET /api/v1/regions` mặc định | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-001` (`B1`) & `HC-02` | **Given** request không có JWT hoặc JWT của `Manager` (kể cả được gán vùng đó) / `Inspector` / `Analyst` / `Technician` **When** gọi `PATCH /api/v1/regions/{id}/status` **Then** trả `401 Unauthorized` (không token) và `403 Forbidden` (mọi role ngoài `SystemAdmin`) | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-001` (`B3`) | **Given** vùng vẫn còn tuyến active, cột active, UAV khác `Unavailable`, dự án khác `Completed`/`Cancelled`, hoặc vùng con `IsActive = true` (không vướng mission mở) **When** `SystemAdmin` gọi `PATCH /api/v1/regions/{id}/status` `{ isActive: false }` **Then** trả `409 Conflict` `errorCode = "REGION_HAS_ACTIVE_ASSETS"` | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-002` (`B2`) & `FR-005` | **Given** chuỗi cột `T1–T2–T3–T4` với `Span` `T1-T2`, `T2-T3`, `T3-T4` **When** tắt `T2` rồi tắt tiếp `T3` **Then** `GET /towers` ẩn `T2`/`T3`, `?includeInactive=true` hiện, `GET /towers/{t2}` vẫn `200`, 3 `Span` đều `isActive: false` và không nối vượt; **When** bật lại `T2` **Then** chỉ khôi phục `T1-T2` với **đúng `Id` của `Span` cũ**, không nối `T2-T3` và không nối vượt `T2-T4`; **When** bật lại `T3` **Then** khôi phục `T2-T3` và `T3-T4` với **đúng `Id` cũ**; cột tạo mới với `isActive=false` khi bật lại lần đầu mới sinh `Span` mới | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-002` & `FR-005` | **Given** `TransmissionLine` có `T1(isActive=true)` và `T2(isActive=false)` **When** tắt tuyến (`PUT /lines/{id}` `isActive=false`) **Then** `GET /lines` ẩn, `?includeInactive=true` hiện, `GET /lines/{id}` vẫn `200`; **When** bật lại tuyến (`isActive=true`) **Then** hiện lại và `T1` vẫn `true`, `T2` vẫn `false` | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-004` (`Q2=A`) & `FR-005` | **Given** `Drone` đang `Available` trong vùng **When** ngừng hoạt động qua `PUT /api/v1/drones/{id}` (`Unavailable`) **Then** `GET /drones` (cả thường & `detailed=true`) mặc định ẩn Drone, `?includeInactive=true` hiện, `GET /drones/{id}` vẫn `200`; **When** bật lại (`Available`) **Then** hiện lại trên `GET /drones` mặc định | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-002` & `FR-006` | **Given** `Region`, `Tower`, `TransmissionLine`, `Drone` đang tham gia `Mission` mở (`Status` khác `Completed`/`Cancelled`) **When** ngừng hoạt động qua `PATCH`/`PUT` hoặc `DELETE` **Then** trả `409 Conflict` `errorCode = "RESOURCE_IN_ACTIVE_MISSION"` | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs` + `DeleteInUseGuardTests.cs`) | `[ ] RED -> GREEN` |
| `FR-003` (`Q1=A`) | **Given** `Region` (không còn tài sản active), `Tower`, `TransmissionLine` (trống cột), `Drone` không vướng mission mở **When** gọi `DELETE /regions/{id}`, `DELETE /towers/{id}`, `DELETE /lines/{id}`, `DELETE /drones/{id}` **Then** bản ghi KHÔNG đặt `IsDeleted=true`, vẫn truy vết được qua `GET /{id}` (`200`) và `?includeInactive=true`, kèm cảnh báo `"deprecated"` | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs` + `Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-005` (`GIS`) | **Given** `Tower`, `TransmissionLine`, `Span` đã ngừng hoạt động **When** gọi `GET /api/v1/gis/infrastructure` **Then** không trả tài sản đã ngừng hoạt động | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-006` & `HC-02` | **Given** request không có JWT, hoặc `Inspector`/`Analyst`/`Technician`, hoặc `Manager` ngoài vùng **When** gọi `PUT /towers/{id}`, `PUT /lines/{id}`, `PUT /drones/{id}`, `DELETE /*` **Then** trả `401 Unauthorized` khi thiếu JWT và `403 Forbidden` khi sai role hoặc ngoài `UserGeographicScopes` trực tiếp | `Integration` (`Be208NoDeleteDeactivateReactivateGate5Tests.cs`) | `[ ] RED -> GREEN` |

---

## 2. Security, RBAC, Scope & No-Mock Gates

- [ ] Request không có JWT trả `401 Unauthorized`.
- [ ] `PATCH /regions/{id}/status` và `DELETE /regions/{id}` chỉ `SystemAdmin`; `Manager` nhận `403 Forbidden`.
- [ ] `Inspector`/`Analyst`/`Technician` và `Manager` ngoài `UserGeographicScopes` trực tiếp nhận `403 Forbidden` khi ngừng/kích hoạt lại Tower/Line/Drone.
- [ ] Không sửa `IdentityService`, không dùng dữ liệu giả/mock ngoài PostgreSQL/PostGIS test container thật, không `SQL DROP`, không tự apply migration lên DB production/dùng chung.
- [ ] Các endpoint thêm/sửa khai báo đủ `[ProducesResponseType]` `200/400/401/403/404` (+`409`).

---

## 3. Verification Commands (`$env:CI="true"`)

- Targeted Gate 5 Integration: `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj --filter "FullyQualifiedName~Be208|FullyQualifiedName~Be201"`
- Targeted Operations Unit: `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj --filter "FullyQualifiedName~DeleteInUseGuard|FullyQualifiedName~RbacTightening"`
- Full Gate (1 lần chốt cuối slice): `$env:CI="true"; dotnet build UavPms.sln -c Release --no-restore; dotnet test UavPms.sln -c Release --no-build`
