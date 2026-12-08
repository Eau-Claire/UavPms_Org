# [BE-REQ-209] Agreed Acceptance Test List (Gate 5 — Locked TDD)

> **Gate 5 Rule**: Danh sách test này được chốt trước khi Coding Agent sửa mã nguồn `Services/`. Gate 5 chạy in-process (`WebApplicationFactory` + JWT + PostgreSQL/PostGIS thật cô lập), `$env:CI="true"`.

- **Status**: `FROZEN`
- **Approved By (QA/PO/Human Owner)**: `Human Owner`
- **Approved Date**: `2026-12-07`

---

## 0. Quy trình Khóa Test Chống Gian Lận (`RED → LOCK → GREEN`)

1. **Pha `TEST` (`RED`)**: Viết test thất bại (RED) ánh xạ 1–1 tới `FR-001..FR-006` & `HC-01..HC-05` trong:
   - Gate 5 Integration tests (`OperationsService`): `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be209TwoLevelRegionGate5Tests.cs` (`WebApplicationFactory` + `PostgresFixture` PostGIS thật).
   - Cập nhật hẹp theo **Q3** (đã được Human Owner duyệt 2026-12-07) phần setup seed `Region` Cấp 2 `Ward` (có parent Cấp 1) trong 7 file test khóa (`Be101ApiFactory.cs`, `Be201TowerSpanGate5Tests.cs`, `Be201ImportScopeRegressionTests.cs`, `Be202InspectionProjectGate5Tests.cs`, `Be208NoDeleteDeactivateReactivateGate5Tests.cs`, `TowerImportTests.cs`, `MissionRosterRolesTests.cs`) giữ nguyên 100% assertion, và các file chưa khóa (`Mf01Seed.cs`, `RegionContractTests.cs`, `RegionCommandHandlerTests.cs`).
2. **Xác nhận `RED`**: Chạy `$env:CI="true"; dotnet test ...` thấy FAIL đúng lý do nghiệp vụ/contract (`POST/PUT /regions` chưa kiểm `type`/`parentId` và chưa lưu/trả `description`, vẫn gắn được tài sản/scope/MF01 vào vùng Cấp 1 `Province`, `GET /regions` chưa lọc `type`/`parentId`, `AssetsForRegion` vẫn kéo cột `IsActive=false`), không phải lỗi compile hay thiếu Docker.
3. **Khóa File Test**: Ghi lý do `"BE-REQ-209 Region 2 cấp — Human Owner duyệt 2026-12-07"` vào `.claude/locked-tests.txt` và append `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be209TwoLevelRegionGate5Tests.cs`, commit `test(BE-REQ-209): lock red tests`.
4. **Pha `CODE` & `VERIFY`**: Chỉ sửa mã nguồn tới khi GREEN (kèm migration thuần schema `AddRegionDescription` và xóa chữ `"and materials"` ở comment `MaintenanceTicketService.cs:865`); không sửa assertion trong các file đã khóa; chạy verify với `$env:CI="true"`; **xuất lại `openapi.json` từ Gateway (không sửa tay)**, chạy `node scripts/sync/generate-api-index.mjs`, cập nhật `rbac-matrix.md`, `HANDOFF.md` (`D-22`), và `specs/RTM.md`.

---

## 1. Bảng Ánh xạ `FR-xxx` / `HC-xx` ↔ Test Case (Given-When-Then)

| Mã Spec | Kịch bản Gherkin (Given / When / Then) | Loại Test & Project Đích | Trạng thái |
|---|---|---|---|
| `FR-001` & `FR-002` | **Given** JWT `SystemAdmin` **When** gọi `POST /api/v1/regions` tạo vùng Cấp 1 (`type = "City"`/`"Province"`, `parentId = null`, `description` ≤ 500 ký tự có khoảng trắng hai đầu) rồi tạo vùng Cấp 2 (`type = "Ward"`/`"Commune"`, `parentId = idCấp1`, `description = "   "`) **Then** trả `201 Created`, `RegionDto.Type` chuẩn PascalCase, `ParentId` đúng, `Description` đã trim (hoặc `null` nếu trắng/không truyền) và trả nhất quán trên `GET /regions` + `GET /regions/{id}`; **When** sửa vùng via `PUT /api/v1/regions/{id}` (kèm `description` mới hoặc xóa về `null`) giữ đúng luật phân cấp **Then** trả `200 OK` | `Integration` (`Be209TwoLevelRegionGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-002` | **Given** payload tạo/sửa vùng sai quy tắc phân cấp hoặc `description` > 500 ký tự **When**: (a) thiếu hoặc sai `type` (`"District"`) → `400 REGION_TYPE_INVALID`; (b) Cấp 1 truyền `parentId` khác `null` → `400 REGION_PARENT_INVALID`; (c) Cấp 2 thiếu `parentId` → `400 REGION_PARENT_REQUIRED`; (d) Cấp 2 truyền `parentId` trỏ tới vùng Cấp 2, vùng không tồn tại, vùng `IsActive = false`, hoặc tự trỏ chính mình → `400 REGION_PARENT_INVALID`; (e) `description` > 500 ký tự (sau trim) → `400 Bad Request`; (f) `PUT` đổi Cấp 2 → Cấp 1 khi đang có tài sản active (hoặc Cấp 1 → Cấp 2 khi còn vùng con active) → `409 REGION_HAS_ACTIVE_ASSETS` | `Integration` (`Be209TwoLevelRegionGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-003` & `HC-02` | **Given** 1 vùng Cấp 1 (`Province`) và 1 vùng Cấp 2 (`Ward`) đang `IsActive = false` (và 1 vùng Cấp 2 `IsActive = true`), cùng dữ liệu hiện có (UAV/Tuyến/Cột/Dự án/Nhiệm vụ/Scope) đang gắn vào vùng Cấp 1 **When** gọi `GET` các danh sách/chi tiết dữ liệu cũ gắn Cấp 1 **Then** vẫn trả `200 OK`; **When** `PUT /drones/{id}` của UAV gắn Cấp 1 không gửi `assignedRegionId` (`null`, vd. đổi `operationalStatus = Unavailable` hoặc tên) **Then** vẫn trả `200 OK`; **When** gắn/tạo/sửa (`POST`/`PUT`) trỏ vào vùng Cấp 1 (`regionId` / `assignedRegionId` khác `null` / `UserGeographicScopes`): (1) `TransmissionLine`, (2) `Tower` & `POST /towers/import`, (3) `InspectionProject`, (4) `Uav`, (5) `MF01`, (6) `UserGeographicScopes` **Then** đều trả **`400 REGION_LEVEL_NOT_OPERATIONAL`**; **When** gắn vào vùng Cấp 2 `IsActive = false` **Then** trả **`400 REGION_INACTIVE`**; **When** `Manager` chỉ được gán vùng Cấp 1 cũ (backlog) hoặc không được gán vùng Cấp 2 đích **Then** kiểm quyền vùng trực tiếp vẫn không kế thừa cha → con (`403`) | `Integration` (`Be209TwoLevelRegionGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-004` & `HC-04` | **Given** nhiều vùng Cấp 1 (`Province`, `City`) và Cấp 2 (`Ward`, `Commune`) có cả bản ghi `IsActive = false` **When** gọi `GET /api/v1/regions?type=Ward&parentId={p1Id}` (và kết hợp `includeInactive=true`) **Then** chỉ trả đúng các vùng `Ward` thuộc `p1Id`, thứ tự `CreatedAt DESC, Id DESC`; gọi với `type` không hợp lệ trả `400 REGION_TYPE_INVALID` | `Integration` (`Be209TwoLevelRegionGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-005` (a) | **Given** 1 vùng Cấp 2 có 1 cột `IsActive = true` và 1 cột `IsActive = false` **When** gọi `POST /api/v1/missions/{id}/scope/resolve` (hoặc `PUT /api/v1/missions/{id}/towers` trỏ cột `IsActive = false`) **Then** `AssetsForRegion` chỉ trả cột `IsActive = true` (không kéo cột đã ngừng hoạt động) | `Integration` (`Be209TwoLevelRegionGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-005` (b) & `HC-04` | **Given** `DronesController.DeleteDrone` và `RegionController.{Create,Update}` **Then** có đủ `[ProducesResponseType]` (`200/201`, `400`, `401`, `403`, `404`, `409`), đồng bộ `openapi.json` (xuất từ Gateway) & `api-index.md` | `Integration` (`Be209TwoLevelRegionGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-006` & `HC-02` | **Given** request không JWT hoặc JWT sai role theo `rbac-matrix.md` (`Manager`/`Inspector`/`Analyst`/`Technician` gọi `POST /regions`; `Inspector`/`Analyst`/`Technician` gọi `PUT /regions/{id}`) **Then** trả `401 Unauthorized` (không token) và `403 Forbidden` (sai role) | `Integration` (`Be209TwoLevelRegionGate5Tests.cs`) | `[ ] RED -> GREEN` |

---

## 2. Security, RBAC, Scope & No-Mock Gates

- [ ] Request không có JWT trả `401 Unauthorized`.
- [ ] `POST /regions` chỉ `SystemAdmin`; `PUT /regions/{id}` chỉ `SystemAdmin` và `Manager`; các role khác nhận `403 Forbidden`.
- [ ] `UserGeographicScopes` chỉ nhận vùng Cấp 2 (`Ward` | `Commune`); giữ nguyên luật không kế thừa quyền cha → con (`C-02`).
- [ ] Migration `AddRegionDescription` chỉ thêm cột `Regions.Description` (`varchar(500)` nullable), **không** tự chuyển dữ liệu cũ; không sửa `IdentityService`; không dùng dữ liệu giả/mock ngoài PostgreSQL/PostGIS test container thật.
- [ ] Dọn từ JUDGE `BE-REQ-204b`: đã thêm `superseded bởi D-23` ở `HANDOFF.md` (`D-07`, `D-16`); xóa chữ `"and materials"` ở comment `MaintenanceTicketService.cs:865` ở pha `CODE`.
- [ ] Xuất lại `docs/contracts/openapi.json` từ Gateway (không sửa tay), chạy `node scripts/sync/generate-api-index.mjs`, cập nhật `rbac-matrix.md` & `HANDOFF.md` (`D-22`).

---

## 3. Verification Commands (`$env:CI="true"`)

- Targeted Gate 5 Integration: `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj --filter "FullyQualifiedName~Be209|FullyQualifiedName~RegionContract|FullyQualifiedName~Be208"`
- Targeted Operations Unit: `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj --filter "FullyQualifiedName~Region|FullyQualifiedName~UserGeographicScope"`
- Full Gate (1 lần chốt cuối slice): `$env:CI="true"; dotnet build UavPms.sln -c Release --no-restore; dotnet test UavPms.sln -c Release --no-build`
