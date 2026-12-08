# [BE-REQ-209] Phân Cấp Vùng 2 Cấp (Địa Giới 01/7/2025) & Dọn Non-Blocking BE-REQ-208

- **Req ID**: `BE-REQ-209` *(bất biến, không tái sử dụng)*
- **Status**: `FROZEN (Human Owner Approved 2026-12-07)`
- **Risk Tier**: `Tier 1 (RBAC / Geographic Scope + Master Data Contract)`
- **Owner (BA/PO)**: `Human Owner`
- **Named Approver (Judge / Human Owner)**: `Independent Judge + Human Owner`
- **Human-Approval-Required Zones Touched**: `Có` *(1 EF Core migration thuần schema `AddRegionDescription` trong `OperationsService` chỉ thêm cột `Regions.Description` `varchar(500)` nullable, KHÔNG sửa/chuyển dữ liệu cũ, apply DB thật qua GitHub Actions `ef-core-migrations.yml`; không chạm `IdentityService`, không sửa `.github/workflows/**`)*
- **Related Specs**: Kế thừa chính sách không xóa & `Region.IsActive` của `specs/BE-REQ-208-no-delete-deactivate-reactivate/spec.md` (`FROZEN`) và bổ sung ràng buộc phân cấp trên `RegionDto` của `specs/BE-REQ-207-gis-asset-anchor/spec.md`.

---

## 1. Problem & Goal (What & Why)

- **Quyết định Human Owner (2026-12-07)**: Áp dụng mô hình địa giới hành chính **2 cấp** (từ 01/7/2025):
  - **Cấp 1** (`City` | `Province`): chỉ dùng để **gom nhóm** hành chính.
  - **Cấp 2** (`Ward` | `Commune`): **vùng vận hành duy nhất** được gắn tài sản (`TransmissionLine`, `Tower`), dự án (`InspectionProject`), UAV (`Uav.AssignedRegionId`), hồ sơ tiền nhiệm vụ (`MF01` / `PreMissionAssessment`) và phạm vi người dùng (`UserGeographicScopes`).
- **Bổ sung `Region.Description` (≤ 500 ký tự, nullable)**: Hiện `RegionDto.From` đang trả cứng `null` vì bảng `Regions` chưa có cột `Description`. Bổ sung cột `Regions.Description` (`varchar(500)` nullable) và hỗ trợ đọc/ghi trên `GET /regions`, `GET /regions/{id}`, `POST /regions`, `PUT /regions/{id}`.
- **Quy tắc dữ liệu hiện có gắn vùng Cấp 1 (tỉnh/thành, vd. TP. Hồ Chí Minh)**: Nhiều UAV (`Uav.AssignedRegionId`), tuyến, cột, dự án, nhiệm vụ hoặc scope hiện có đang gắn vào cấp tỉnh/thành. **Không** tự chuyển dữ liệu trong migration (dữ liệu thật để Human Owner duyệt script di dời riêng); tách rõ phạm vi **vẫn đọc được** vs **bị chặn `400 REGION_LEVEL_NOT_OPERATIONAL` khi tạo/sửa** ở `FR-003`.
- **Dọn 2 mục non-blocking của JUDGE `BE-REQ-208` + dọn doc/comment từ JUDGE `BE-REQ-204b` trong cùng slice**:
  1. `MissionLifecycleService.AssetsForRegion(Guid regionId)`: lọc thêm `x.IsActive` để luồng MF01/Mission scope không kéo cột đã ngừng hoạt động (+ 1 test).
  2. Đủ `[ProducesResponseType]` cho `DELETE /drones/{id}`, `POST /regions`, `PUT /regions/{id}` → **xuất lại `docs/contracts/openapi.json` từ Gateway** (`./scripts/export-openapi.ps1 -GatewayBaseUrl http://localhost:5194 ...`, **không sửa tay**) → chạy `node scripts/sync/generate-api-index.mjs` → thêm delta `D-22` vào `docs/contracts/HANDOFF.md` và cập nhật `docs/contracts/rbac-matrix.md` §3.
  3. Dọn từ JUDGE `BE-REQ-204b`: thêm chú thích `superseded bởi D-23` ở `docs/contracts/HANDOFF.md` dòng `D-07` và `D-16` (pha `SPEC`); xóa chữ `"and materials"` trong XML comment tại `Services/OperationsService/UavPms.OperationsService.Infrastructure/Services/MaintenanceTicketService.cs:865` (thực hiện khi sang pha `CODE`).
- **Ngoài phạm vi (Out of Scope / Backlog — Capstone)**:
  - **Dữ liệu cũ**: Không viết migration sửa/chuyển đổi dữ liệu cũ (dữ liệu thật để Human Owner duyệt script riêng); chỉ validate khi tạo/sửa qua API/command. Vùng Cấp 1 đang có `UserGeographicScopes` hoặc tài sản/UAV/dự án/nhiệm vụ cũ: **ghi backlog**, không xóa hay tự di dời.
  - Không đồng bộ danh mục hành chính quốc gia, không import ranh giới polygon.
  - Giữ nguyên chính sách không xóa tài sản của `BE-REQ-208`.
  - Giữ nguyên luật `C-02` / `rbac-matrix.md` R3: `UserGeographicScopes` chỉ gán vùng trực tiếp, **không** kế thừa quyền từ vùng cha sang vùng con.

---

## 2. Hard Constraints (`HC-xx` — Bất biến, Vi phạm = Fail)

- **HC-01 (`C-01` Local-Only GIS)**: Giữ nguyên bản đồ local-only; không import ranh giới polygon hay gọi API địa giới/bản đồ bên ngoài.
- **HC-02 (`C-02` 5 Role & Geographic Scope)**: Đúng 5 role chuẩn (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`).
  - Giữ nguyên RBAC hiện có cho `/regions*`: `POST /api/v1/regions` chỉ `SystemAdmin`; `PUT /api/v1/regions/{id}` chỉ `SystemAdmin` và `Manager`; `GET /api/v1/regions*` cho 5 role đã xác thực.
  - `PUT /api/v1/users/{userId}/geographic-scopes` chỉ nhận các vùng Cấp 2 (`Ward` | `Commune`) đang hoạt động (`IsActive = true`). Vùng gán trực tiếp, **không** lan/kế thừa quyền từ vùng cha sang vùng con.
- **HC-03 (`C-03` Zero Fake, Migration & Bảo mật)**: Chỉ tạo duy nhất 1 EF Core migration thuần schema `AddRegionDescription` trong `OperationsService` (chỉ thêm cột `Regions.Description` `varchar(500)` nullable; apply DB thật qua GitHub Actions, cấm `dotnet ef database update` lên DB dùng chung/production, cấm tự chuyển dữ liệu cũ trong migration); không sửa `IdentityService`; zero mock/fake data; không log PII/JWT/tọa độ thô.
- **HC-04 (`C-04` & `C-05` Hợp đồng API, Envelope & Chống dư API)**: Dùng 1 JSON envelope `ApiResponse` `camelCase`, `UTC`, phân trang `page`/`pageSize` 1-based, danh sách `GET /regions` mặc định `DESC` (`CreatedAt DESC, Id DESC`), cấm `"N/A"`. **Không tạo route mới** (chỉ mở rộng `GET /regions`, `POST /regions`, `PUT /regions/{id}`). Đủ `[ProducesResponseType]` cho `DELETE /drones/{id}`, `POST /regions`, `PUT /regions/{id}`. Xuất lại `docs/contracts/openapi.json` từ Gateway (không sửa tay).
- **HC-05 (`C-06` & `C-07` Code tuyến tính & Locked TDD Gate 5)**: `if/return` đi thẳng tối đa 2 cấp; dùng hằng `RegionTypes` trong `Shared/UavPms.Shared.Contracts` (không magic string); tách helper kiểm vùng Cấp 2 đang hoạt động dùng chung giữa Tower/Line/Project/UAV/MF01/UserGeographicScopes. Tier 1 `RED → LOCK → GREEN`; cập nhật `openapi.json` (xuất từ Gateway), `api-index.md`, `rbac-matrix.md`, `HANDOFF.md` (`D-22`), `specs/RTM.md` trong cùng PR.

---

## 3. Functional Requirements (Cú pháp EARS)

- **FR-001 [Hằng loại vùng `RegionTypes` trong `Shared.Contracts`]**:
  - Thêm `Shared/UavPms.Shared.Contracts/Constants/RegionTypes.cs` định nghĩa 4 giá trị chuẩn (không magic string trong handler/service/test):
    - Cấp 1: `RegionTypes.City = "City"`, `RegionTypes.Province = "Province"`.
    - Cấp 2: `RegionTypes.Ward = "Ward"`, `RegionTypes.Commune = "Commune"`.
  - Cung cấp helper chuẩn hóa/kiểm tra (`TryNormalize`, `IsLevel1`, `IsLevel2`) không phân biệt hoa thường khi đọc input, luôn trả đúng PascalCase chuẩn (`City`, `Province`, `Ward`, `Commune`) để lưu DB và trả DTO.

- **FR-002 [`POST /regions`, `PUT /regions/{id}` & `Region.Description` — Kiểm tra `type` (bắt buộc), `parentId`, `description` (≤500, nullable)]**:
  - WHEN gọi `POST /api/v1/regions` hoặc `PUT /api/v1/regions/{id}`, body nhận thêm `type` (**bắt buộc**), `parentId` (`Guid?`) và `description` (`string?`, tùy chọn).
  - WHEN `type` rỗng hoặc không thuộc `{City, Province, Ward, Commune}`, THE `OperationsService` SHALL trả **`400 Bad Request`** với `errorCode = "REGION_TYPE_INVALID"`.
  - WHEN `type` là Cấp 1 (`City` | `Province`) và `parentId != null` (kể cả `Guid.Empty`), THE `OperationsService` SHALL trả **`400 Bad Request`** với `errorCode = "REGION_PARENT_INVALID"`.
  - WHEN `type` là Cấp 2 (`Ward` | `Commune`):
    - Nếu `parentId == null` hoặc `parentId == Guid.Empty` → trả **`400 Bad Request`** với `errorCode = "REGION_PARENT_REQUIRED"`.
    - Nếu `parentId` trỏ tới chính vùng đang sửa (`PUT`), hoặc không tồn tại, hoặc `IsDeleted`, hoặc `!IsActive`, hoặc `parent.Type` không phải Cấp 1 (`City` | `Province`) → trả **`400 Bad Request`** với `errorCode = "REGION_PARENT_INVALID"`.
  - WHEN `description` được gửi lên:
    - Trim khoảng trắng đầu/cuối; nếu `null` hoặc sau khi trim là chuỗi rỗng thì lưu `null`.
    - Nếu độ dài sau trim > `Region.DescriptionMaxLength` (500 ký tự), THE `OperationsService` SHALL trả **`400 Bad Request`** (lỗi validation).
  - WHEN gọi `PUT /api/v1/regions/{id}` để đổi `type` từ Cấp 2 sang Cấp 1 trong khi vùng đang có tài sản (`TransmissionLines`, `Towers`, `Uavs`, `InspectionProjects` đang hoạt động) hoặc đổi từ Cấp 1 sang Cấp 2 trong khi đang có vùng con hoạt động, THE `OperationsService` SHALL từ chối với **`409 Conflict` (`REGION_HAS_ACTIVE_ASSETS`)** *(chốt Q1, 2026-12-07: tái sử dụng `IRegionRepository.HasActiveAssetsOrChildrenAsync`)*.
  - Sau khi hợp lệ, lưu `Type` đã chuẩn hóa (`City`/`Province`/`Ward`/`Commune`), `ParentId` (`null` cho Cấp 1, `parent.Id` cho Cấp 2) và `Description` (`varchar(500)` nullable), trả `RegionDto` (có `description`) qua `ApiResponse` trên cả `GET /regions`, `GET /regions/{id}`, `POST /regions` và `PUT /regions/{id}`.

- **FR-003 [Chỉ gắn tài sản, dự án, UAV, MF01 và `UserGeographicScopes` vào vùng Cấp 2 đang hoạt động & Quy tắc dữ liệu hiện có]**:
  - Áp dụng khi tạo/sửa tại 6 điểm đầu vào:
    1. `TransmissionLine.RegionId` (`POST /api/v1/lines`, `PUT /api/v1/lines/{id}`)
    2. `Tower.RegionId` (`POST /api/v1/towers`, `PUT /api/v1/towers/{id}`, và `POST /api/v1/towers/import`)
    3. `InspectionProject.RegionId` (`POST /api/v1/projects`, `PUT /api/v1/projects/{id}`)
    4. `Uav.AssignedRegionId` (`POST /api/v1/drones`, `PUT /api/v1/drones/{id}` — khi `AssignedRegionId.HasValue`)
    5. `PreMissionAssessment.RegionId` (`POST /api/v1/pre-mission-assessments` — MF01)
    6. `UserGeographicScopes` (`PUT /api/v1/users/{userId}/geographic-scopes` — giữ nguyên luật chỉ vùng gán trực tiếp, không kế thừa cha → con)
  - WHEN `regionId` trỏ tới vùng tồn tại (`!IsDeleted`) nhưng `Type` **không** thuộc Cấp 2 (`Ward` | `Commune`) — ví dụ vùng Cấp 1 (`City` | `Province`) hoặc giá trị cũ chưa hợp lệ, THE `OperationsService` SHALL trả **`400 Bad Request`** với `errorCode = "REGION_LEVEL_NOT_OPERATIONAL"`.
  - WHEN `regionId` trỏ tới vùng Cấp 2 nhưng `!region.IsActive`, THE `OperationsService` SHALL trả **`400 Bad Request`** với `errorCode = "REGION_INACTIVE"` *(chốt Q2, 2026-12-07: áp dụng thống nhất tại cả 6 điểm đầu vào)*.
  - **Quy tắc cho dữ liệu hiện có đang gắn vào cấp tỉnh/thành (`City` | `Province`, vd. UAV `AssignedRegionId` = TP. Hồ Chí Minh) — KHÔNG tự chuyển dữ liệu trong migration (dữ liệu thật để Human Owner duyệt script riêng)**:
    - **Vẫn ĐỌC được (`GET` & vận hành lịch sử — không báo lỗi)**:
      - UAV (`GET /drones`, `GET /drones/{id}`, `GET /drones/{id}/status`, `GET /uavs/{droneId}/inspections*`) đang có `AssignedRegionId` là Cấp 1 vẫn đọc/hiển thị bình thường theo `DroneScope` / `SystemAdmin`.
      - Tuyến/Cột/Khoảng cột/GIS (`GET /lines*`, `GET /towers*`, `GET /spans*`, `GET /gis/infrastructure`) đang gắn Cấp 1 vẫn đọc được bình thường.
      - Dự án/MF01/Nhiệm vụ/Phiếu bảo trì/Báo cáo (`GET /projects*`, `GET /pre-mission-assessments*`, `GET /missions*`, `GET /maintenance/tickets*`, `GET /reports*`) đang gắn Cấp 1 vẫn đọc và hoàn tất luồng lịch sử (vd. đóng/hủy nhiệm vụ hoặc phiếu bảo trì cũ) bình thường.
      - `GET /users/{userId}/geographic-scopes` vẫn đọc được scope Cấp 1 cũ (và theo `C-02` R3 chỉ áp vùng gán trực tiếp, **không** kế thừa quyền xuống vùng Cấp 2 con).
    - **Bị chặn `400 REGION_LEVEL_NOT_OPERATIONAL` khi TẠO/SỬA**:
      - Tạo mới (`POST /lines`, `POST /towers`, `POST /towers/import`, `POST /projects`, `POST /drones` với `assignedRegionId != null`, `POST /pre-mission-assessments`) truyền vùng Cấp 1 → `400 REGION_LEVEL_NOT_OPERATIONAL`.
      - Cập nhật (`PUT /lines/{id}`, `PUT /towers/{id}`, `PUT /projects/{id}`) truyền `regionId` là vùng Cấp 1 (kể cả giữ nguyên vùng Cấp 1 cũ) → `400 REGION_LEVEL_NOT_OPERATIONAL`.
      - `PUT /drones/{id}`: truyền `assignedRegionId` (khác `null`) trỏ tới vùng Cấp 1 → `400 REGION_LEVEL_NOT_OPERATIONAL`; nếu **không** truyền `assignedRegionId` (`null`, chỉ sửa tên/model/pin/`operationalStatus = Unavailable`…) → **cho phép** cập nhật để không khóa việc ngừng hoạt động/bảo trì UAV cũ trước khi có script di dời vùng.
      - `PUT /users/{userId}/geographic-scopes`: có bất kỳ `regionId` Cấp 1 nào trong danh sách gửi lên → `400 REGION_LEVEL_NOT_OPERATIONAL`.

- **FR-004 [`GET /api/v1/regions` — Lọc `type` & `parentId`, mặc định `DESC`]**:
  - Mở rộng `GET /api/v1/regions` thêm query params tùy chọn `type` (`string?`) và `parentId` (`Guid?`), giữ nguyên `page`, `pageSize` (1-based), `search`, `includeInactive` (`BE-REQ-208`). Không tạo route mới.
  - WHEN truyền `type` hợp lệ (không phân biệt hoa thường), lọc đúng các `Region` có `Type == normalizedType`. WHEN truyền `type` không thuộc `RegionTypes`, trả **`400 Bad Request` (`REGION_TYPE_INVALID`)**.
  - WHEN truyền `parentId`, lọc đúng các `Region` có `ParentId == parentId`.
  - Thứ tự mặc định của `GetRegionsPagedAsync` chuyển sang **`OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)`** theo `C-05`.

- **FR-005 [Dọn non-blocking của JUDGE `BE-REQ-208` & Dọn doc/comment của JUDGE `BE-REQ-204b`]**:
  - **5a (`MissionLifecycleService.AssetsForRegion`)**: Bổ sung điều kiện `x.IsActive` vào `MissionLifecycleService.AssetsForRegion(Guid regionId)` để các luồng chọn/kiểm cột theo vùng (ví dụ `POST /missions/{id}/scope/resolve` và `PUT /missions/{id}/towers`) không kéo cột đã ngừng hoạt động (`IsActive = false`) + tối thiểu 1 test chứng minh.
  - **5b (OpenAPI & Contracts)**: Đảm bảo đủ `[ProducesResponseType]` trên `DELETE /drones/{id}` (`200/400/401/403/404/409`), `POST /regions` (`201/400/401/403/409`), `PUT /regions/{id}` (`200/400/401/403/404/409`); **xuất lại `docs/contracts/openapi.json` từ Gateway** (`./scripts/export-openapi.ps1 -GatewayBaseUrl http://localhost:5194 ...`, **không sửa tay**) → chạy `node scripts/sync/generate-api-index.mjs` → cập nhật `docs/contracts/rbac-matrix.md` §3 (bổ sung `REGION_TYPE_INVALID`, `REGION_PARENT_REQUIRED`, `REGION_PARENT_INVALID`, `REGION_LEVEL_NOT_OPERATIONAL`, `REGION_INACTIVE`) → ghi delta **`D-22`** vào `docs/contracts/HANDOFF.md` (`POST`/`PUT /regions` bắt buộc `type` nên form tạo vùng FE cũ sẽ nhận `400` cho tới `FE-REQ-209` phần B; `geographic-scopes` chỉ nhận Cấp 2, không kế thừa, FE tự bung "chọn cả tỉnh" thành danh sách phường/xã con).
  - **5c (Dọn từ JUDGE `BE-REQ-204b`)**:
    - Thêm chú thích `superseded bởi D-23` ở `docs/contracts/HANDOFF.md` dòng `D-07` và `D-16` (làm ngay trong pha `SPEC`).
    - Xóa chữ `"and materials"` trong XML comment tại `Services/OperationsService/UavPms.OperationsService.Infrastructure/Services/MaintenanceTicketService.cs:865` thành `"Proofs belong to the repair, so they are only accepted while the ticket is open for work."` (thực hiện khi sang pha `CODE`).

- **FR-006 [RBAC & Mã lỗi chuẩn]**:
  - Thiếu/sai JWT → `401 Unauthorized`.
  - Role ngoài `SystemAdmin` gọi `POST /api/v1/regions` → `403 Forbidden`.
  - Role ngoài `SystemAdmin`/`Manager` gọi `PUT /api/v1/regions/{id}` → `403 Forbidden`.
  - `Manager` ngoài `UserGeographicScopes` gọi tạo/sửa `Line`/`Tower`/`Project`/`Drone`/`MF01`/`UserGeographicScopes` → giữ nguyên `403 Forbidden` như `rbac-matrix.md`.

---

## 4. API / File Targets Contract

- **Database / Migration**: 1 EF Core migration thuần schema `AddRegionDescription` trong `OperationsService` (chỉ thêm cột `Regions.Description` `varchar(500)` nullable; **KHÔNG** tự chuyển dữ liệu cũ trong migration — dữ liệu thật để Human Owner duyệt script riêng; apply DB thật qua GitHub Actions `ef-core-migrations.yml`).
- **Route**: Giữ nguyên bộ route `/api/v1/regions` và `/api/v1/regions/{id}`; chỉ mở rộng DTO/query/body và **xuất lại `docs/contracts/openapi.json` từ Gateway (không sửa tay)**.
- **Target Files**:
  - Shared: `Shared/UavPms.Shared.Contracts/Constants/RegionTypes.cs`
  - Operations Domain: `UavPms.OperationsService.Domain/Entities/Region.cs` (`DescriptionMaxLength = 500`, `Description`)
  - Operations Application:
    - `Features/Regions/DTOs/RegionDto.cs`
    - `Features/Regions/Commands/{RegionFieldRules.cs, CreateRegion/*, UpdateRegion/*}`
    - `Features/Regions/Queries/GetRegions/{GetRegionsQuery.cs, GetRegionsQueryHandler.cs, GetRegionsQueryValidator.cs}`
    - `Features/Towers/Commands/TowerCommands.cs`
    - `Features/TransmissionLines/Commands/TransmissionLineCommands.cs`
    - `Features/GeographicScopes/Commands/SetUserGeographicScopes/SetUserGeographicScopesCommandHandler.cs`
  - Operations Infrastructure:
    - `Persistence/Configurations/UavPmsConfigurations.cs` (`RegionConfiguration`)
    - `Migrations/*_AddRegionDescription.cs`
    - `Domain/Interfaces/Repositories/IRegionRepository.cs` & `Infrastructure/Repositories/RegionRepository.cs`
    - `Infrastructure/Services/{RegionOperationalValidator.cs (hoặc helper dùng chung), InspectionProjectService.cs, UavManagementService.cs, PreMissionAssessmentService.cs, MissionLifecycleService.cs, MaintenanceTicketService.cs (chỉ sửa comment dòng 865)}`
  - Operations API:
    - `API/Controllers/{RegionController.cs, DronesController.cs}`
  - Contracts & Docs:
    - `docs/contracts/{openapi.json, api-index.md, rbac-matrix.md, HANDOFF.md}`, `specs/RTM.md`

---

## 5. Quyết định đã chốt (Human Owner duyệt 2026-12-07)

1. **Q1 — Đã chốt (`409 REGION_HAS_ACTIVE_ASSETS`)**: Đổi `type` trên `PUT /regions/{id}` từ Cấp 2 → Cấp 1 khi còn tài sản active hoặc từ Cấp 1 → Cấp 2 khi còn vùng con active → trả **`409 Conflict` (`REGION_HAS_ACTIVE_ASSETS`)**, tái sử dụng `IRegionRepository.HasActiveAssetsOrChildrenAsync`.
2. **Q2 — Đã chốt (`400 REGION_INACTIVE`)**: Áp dụng thống nhất **`400 Bad Request` (`REGION_INACTIVE`)** ở cả 6 điểm (`Line`, `Tower`, `Project`, `Uav`, `MF01`, `UserGeographicScopes`) và ghi vào `docs/contracts/rbac-matrix.md` §3.
3. **Q3 — Đã chốt (`C-07` cập nhật hẹp 7 file test khóa)**: 7 file test khóa (`Be101ApiFactory.cs`, `Be201TowerSpanGate5Tests.cs`, `Be201ImportScopeRegressionTests.cs`, `Be202InspectionProjectGate5Tests.cs`, `Be208NoDeleteDeactivateReactivateGate5Tests.cs`, `TowerImportTests.cs`, `MissionRosterRolesTests.cs`) chỉ đổi phần seed `Region` sang Cấp 2 `Ward` (có parent Cấp 1), giữ nguyên 100% assertion gốc và ghi đúng lý do `"BE-REQ-209 Region 2 cấp — Human Owner duyệt 2026-12-07"` vào `.claude/locked-tests.txt`.
