# [BE-REQ-208] Không Xóa Dữ Liệu Nghiệp Vụ — Ngừng Hoạt Động & Kích Hoạt Lại Tài Sản

- **Req ID**: `BE-REQ-208` *(bất biến, không tái sử dụng)*
- **Status**: `FROZEN (Approved by Human Owner 2026-12-07 — DUYỆT BE-REQ-208; Q1=A, Q2=A, Q3 có điều kiện, B1–B4)`
- **Risk Tier**: `Tier 1 (Schema/Migration + RBAC + State/Topology)`
- **Owner (BA/PO)**: `Human Owner`
- **Named Approver (Judge / Human Owner)**: `Independent Judge + Human Owner`
- **Human-Approval-Required Zones Touched**: `Production Migration` *(chỉ 1 migration `AddRegionIsActive` trong `OperationsService`, chạy local/Gate 5 khi build test và apply DB thật sau merge qua GitHub Actions `ef-core-migrations.yml` theo `B4`/`C-03`; **KHÔNG** chạy `dotnet ef database update` lên DB dùng chung/production; **KHÔNG** chạm `IdentityService` hay `.github/workflows/**`)*
- **Related / Superseded Specs**: Thay thế có chọn lọc các phần sau của `specs/BE-REQ-201-tower-span/spec.md` (`FROZEN`):
  1. **Supersede `BE-REQ-201 FR-006 (Q4b)`**: Đổi quy tắc kích hoạt lại cột (`PUT /api/v1/towers/{id}`, `isActive: false → true`) từ *"không tự nối lại Span"* sang **tự động khôi phục `Span` với cột LIỀN KỀ theo sequence đang hoạt động** (ưu tiên kích hoạt lại `Span` cũ giữ nguyên `Id`; không nối vượt qua cột đang ngừng).
  2. **Supersede phần `DELETE` trong `BE-REQ-201 FR-001/FR-005/FR-006`**: `DELETE /api/v1/lines/{id}` và `DELETE /api/v1/towers/{id}` không còn đặt `IsDeleted = true` / `DeletedAt` làm ẩn bản ghi khỏi truy vấn chi tiết `GET /{id}`.

---

## 1. Problem & Goal (What & Why)

- **Quyết định Human Owner (2026-12-07)**: Hệ thống UAV-PMS (đồ án capstone) **KHÔNG xóa dữ liệu nghiệp vụ**. Bỏ tài sản = chuyển sang trạng thái **ngừng hoạt động** (`IsActive = false`, hoặc `DroneOperationalStatus.Unavailable` đối với UAV), vẫn xem được trong lịch sử/chi tiết theo ID để truy vết, và **PHẢI kích hoạt lại được** (tương tự cơ chế User `Inactive`).
- **Phạm vi thực hiện**:
  - `Region` (Khu vực)
  - `Tower` (Cột điện)
  - `TransmissionLine` (Tuyến dây 110kV) & `Span` (Khoảng cột theo `LinearSpanTopology`)
  - `Uav` / Drone (`DroneOperationalStatus.Unavailable`)
  - *Giữ nguyên*: `InspectionProject` đã có trạng thái `Cancelled`.
- **Ngoài phạm vi (Out of Scope / Backlog)**:
  - Bản ghi đã có `IsDeleted = true` trước đây: **KHÔNG** tự khôi phục trong REQ này (ghi backlog).
  - Không thêm audit trail mới, không xây thùng rác / khôi phục hàng loạt.
  - Không sửa `DELETE /api/v1/missions/{id}`, `DELETE /api/v1/reports/{id}`, `DELETE /api/v1/users/{id}` (chỉ thống kê hiện trạng & đề xuất tại §5).

---

## 2. Hard Constraints (`HC-xx` — Bất biến, Vi phạm = Fail)

- **HC-01 (`C-01` Local-Only GIS)**: Tọa độ `Tower` (`Point`, SRID `4326`) và `Span` (`LineString`, SRID `4326`) khi khôi phục/sinh lại hoặc hiển thị phải giữ local-only GIS, không gọi API bản đồ ngoài.
- **HC-02 (`C-02` 5 Role & Geographic Scope)**: Đúng 5 role chuẩn (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`).
  - `PATCH /api/v1/regions/{id}/status` và `DELETE /api/v1/regions/{id}`: **CHỈ `SystemAdmin`** (`B1`, đồng bộ `DELETE /regions` trong `rbac-matrix.md`); `Manager`, `Inspector`, `Analyst`, `Technician` nhận `403`.
  - `PUT /towers/{id}`, `PUT /lines/{id}`, `PUT /drones/{id}` và `DELETE /towers/{id}`, `/lines/{id}`, `/drones/{id}`: chỉ `SystemAdmin` và `Manager` trong `UserGeographicScopes` trực tiếp (không kế thừa vùng con); 3 role thực thi hoặc `Manager` ngoài vùng nhận `403 FORBIDDEN`.
- **HC-03 (`C-03` Migration Ownership, Zero Fake & Bảo mật)**: Chỉ `OperationsService` sở hữu EF Core migration (`AddRegionIsActive`, thêm cột `Regions.IsActive`, không `SQL DROP`, production apply qua GitHub Actions `ef-core-migrations.yml`). Zero mock/fake data; không chạm `IdentityService`; không log PII/JWT/tọa độ thô.
- **HC-04 (`C-04` & `C-05` Hợp đồng API, Envelope & Chống dư API)**: Dùng 1 JSON envelope `ApiResponse` `camelCase`, `UTC`, phân trang `page`/`pageSize` 1-based, danh sách mặc định `DESC`, cấm `"N/A"`. Không tạo route trùng; bổ sung `PATCH /api/v1/regions/{id}/status` là lấp khoảng trống contract mà FE (`regions-api.ts`) đã gọi sẵn. Mọi endpoint thêm/sửa có đủ `[ProducesResponseType]` `200/400/401/403/404` (+`409` khi có xung đột).
- **HC-05 (`C-06` & `C-07` Code tuyến tính & Locked TDD Gate 5)**: `if/return` đi thẳng tối đa 2 cấp, không nhân bản guard giữa `DELETE` và `PUT`/`PATCH`; tái sử dụng `IRegionScopeAuthorizer`, `DroneRegionScope`, `LinearSpanTopology`, `ConflictErrorCodes`. Tier 1 `RED → LOCK → GREEN`; xuất lại `docs/contracts/openapi.json` → chạy `node scripts/sync/generate-api-index.mjs` → cập nhật `docs/contracts/HANDOFF.md` (`D-21`) và `docs/contracts/rbac-matrix.md` trong cùng PR.

---

## 3. Functional Requirements (Cú pháp EARS / GEARS)

- **FR-001 [Region — Thêm `IsActive`, `PATCH /regions/{id}/status`, `GET /regions?includeInactive` & Guard `B1`/`B3`]**:
  - **DB & Entity**: Bảng `Regions` thêm cột `IsActive` (`boolean NOT NULL DEFAULT true`); `RegionDto.IsActive` phản ánh đúng giá trị `region.IsActive`.
  - **RBAC (`B1`)**: `PATCH /api/v1/regions/{id}/status` với body `{ "isActive": bool }` **CHỈ cho phép `SystemAdmin`** (`Manager`, `Inspector`, `Analyst`, `Technician` nhận `403`).
  - **Guard ngừng hoạt động vùng (`B3`)**: WHEN `SystemAdmin` đặt `isActive = false` cho vùng đang `IsActive == true`, THE `OperationsService` SHALL kiểm tra theo thứ tự đã chốt:
    1. Kiểm nhiệm vụ chưa kết thúc trong vùng (`HasUnfinishedMissionInRegionAsync`) → nếu có, trả **`409 Conflict` (`RESOURCE_IN_ACTIVE_MISSION`)**.
    2. Kiểm tài sản / vùng con đang hoạt động thuộc vùng (`HasActiveAssetsOrChildrenAsync`: `TransmissionLines` có `IsActive`, `Towers` có `IsActive`, `Uavs` có `OperationalStatus != Unavailable`, `InspectionProjects` có `Status != Completed && Status != Cancelled`, hoặc `Regions` con có `ParentId == region.Id && IsActive`) → nếu còn bất kỳ tài sản/vùng con đang hoạt động nào, trả **`409 Conflict` (`REGION_HAS_ACTIVE_ASSETS`)**.
    3. Nếu qua cả 2 guard, đặt `Region.IsActive = false`, lưu UTC và trả `200 OK` `ApiResponse` chứa `RegionDto`.
  - **Truy vấn**: WHEN gọi `GET /api/v1/regions` với `includeInactive = false` (mặc định), THE `OperationsService` SHALL chỉ trả các `Region` có `IsActive == true` (và `!IsDeleted`). WHEN `includeInactive = true`, SHALL trả cả vùng `IsActive == false`. WHEN gọi `GET /api/v1/regions/{id}`, SHALL vẫn trả `200 OK` cho vùng `IsActive == false` (không trả `404`).

- **FR-002 [Tower & TransmissionLine — Ngừng / Kích hoạt lại qua `PUT` & Khôi phục `Span` (`B2`)]**:
  - **Ngừng hoạt động (`isActive: true → false`)**: WHEN `SystemAdmin` hoặc `Manager` trong vùng gọi `PUT /api/v1/towers/{id}` hoặc `PUT /api/v1/lines/{id}` với `isActive = false`, THE `OperationsService` SHALL kiểm tra mission chưa kết thúc (`409 RESOURCE_IN_ACTIVE_MISSION`); nếu hợp lệ thì đặt `IsActive = false`. Riêng với `Tower`, chuyển các `Spans` đang active liền kề sang `IsActive = false` (không xóa vật lý và không tự nối hai cột hai bên).
  - **Kích hoạt lại `Tower` (`isActive: false → true`, `B2`)**: WHEN `SystemAdmin` hoặc `Manager` trong vùng gọi `PUT /api/v1/towers/{id}` với `isActive = true` cho cột đang `IsActive == false` (có `TransmissionLineId != null`), THE `OperationsService` SHALL đặt `Tower.IsActive = true` và khôi phục `Span` chỉ với các cột **LIỀN KỀ theo sequence đang hoạt động** của tuyến (xét danh sách đầy đủ cột `!IsDeleted` của tuyến sắp `SequenceOrder ASC, CreatedAt ASC, Id ASC`; chỉ xét cặp `(prev, tower)` khi cột đứng ngay trước `prev` đang `IsActive == true`, và cặp `(tower, next)` khi cột đứng ngay sau `next` đang `IsActive == true` — **không bao giờ nối vượt qua cột đang ngừng**):
    - Ưu tiên tìm `Span` cũ (`!IsDeleted`) cùng `(TransmissionLineId, FromTowerId, ToTowerId)` để **kích hoạt lại (`IsActive = true`) giữ nguyên `Id`** và làm mới geometry/length/code (nhằm bảo toàn truy vết lỗi gắn `spanId`);
    - Chỉ tạo bản ghi `Span` mới khi cặp đó chưa từng có `Span` trước đó;
    - Nếu trước đó từng có `Span` active nối thẳng `(prev, next)`, kiểm guard `409 RESOURCE_IN_ACTIVE_MISSION` trước khi tắt về `IsActive = false`.
  - **Kích hoạt lại `TransmissionLine` (`isActive: false → true`)**: WHEN gọi `PUT /api/v1/lines/{id}` với `isActive = true`, THE `OperationsService` SHALL chỉ đặt `TransmissionLine.IsActive = true`; **các `Tower` thuộc tuyến giữ nguyên trạng thái `IsActive` riêng của từng cột**.

- **FR-003 [Legacy `DELETE` — Gọi chung đường ngừng hoạt động (`Q1 = A`)]**:
  - WHEN người dùng có quyền gọi `DELETE /api/v1/regions/{id}`, `DELETE /api/v1/towers/{id}`, `DELETE /api/v1/lines/{id}`, hoặc `DELETE /api/v1/drones/{id}`, THE `OperationsService` SHALL **KHÔNG** đặt `IsDeleted = true` hay `DeletedAt`.
  - Theo quyết định **`Q1 = A`**: mỗi handler/service của `DELETE` gọi **CHUNG** đường xử lý ngừng hoạt động với `PATCH`/`PUT` (không nhân bản guard `RESOURCE_IN_ACTIVE_MISSION` / `REGION_HAS_ACTIVE_ASSETS`; riêng `DELETE /lines/{id}` giữ thêm guard `409 LINE_HAS_TOWERS` khi còn cột `!IsDeleted` như hiện tại), trả `200 OK` `ApiResponse` kèm thông báo cảnh báo `"deprecated, dùng PUT/PATCH isActive"`.

- **FR-004 [UAV/Drone — Ngừng hoạt động bằng `Unavailable` & Kích hoạt lại (`Q2 = A`)]**:
  - Theo quyết định **`Q2 = A`**: sử dụng trạng thái sẵn có `DroneOperationalStatus.Unavailable` làm trạng thái **ngừng hoạt động** của UAV (không sửa schema bảng `Uavs`).
  - WHEN `SystemAdmin` hoặc `Manager` trong vùng gọi `PUT /api/v1/drones/{id}` đổi `operationalStatus` sang `Unavailable` (hoặc gọi `DELETE /api/v1/drones/{id}`), THE `OperationsService` SHALL dùng chung hàm kiểm tra Drone không nằm trong mission chưa kết thúc (`409 RESOURCE_IN_ACTIVE_MISSION`), rồi đặt `OperationalStatus = DroneOperationalStatus.Unavailable` (riêng `DELETE` tiếp tục ngắt kết nối FC active nếu có).
  - WHEN gọi `PUT /api/v1/drones/{id}` với `operationalStatus = Available` (hoặc `Maintenance`), THE `OperationsService` SHALL kích hoạt lại Drone bình thường.

- **FR-005 [Danh sách mặc định, `includeInactive`, Chi tiết, GIS & MF01]**:
  - **Danh sách mặc định vs `includeInactive`**:
    - `GET /api/v1/regions?includeInactive=false|true`
    - `GET /api/v1/towers?includeInactive=false|true` *(mặc định khi `includeInactive == false` và `isActive == null` → chỉ trả `IsActive == true`)*
    - `GET /api/v1/lines?includeInactive=false|true` *(mặc định khi `includeInactive == false` và `isActive == null` → chỉ trả `IsActive == true`)*
    - `GET /api/v1/drones?includeInactive=false|true` *(áp dụng cho cả nhánh `detailed` và nhánh thường; mặc định khi `!includeInactive` và không truyền `operationalStatus`/`status` thì ẩn Drone `Unavailable`; khi `includeInactive=true` hoặc truyền `operationalStatus=Unavailable` thì trả cả Drone đã ngừng hoạt động)*
  - **Chi tiết theo ID**: `GET /regions/{id}`, `GET /towers/{id}`, `GET /lines/{id}`, `GET /drones/{id}` SHALL **vẫn trả `200 OK`** cho bản ghi đã ngừng hoạt động trong vùng hợp lệ (không trả `404`).
  - **GIS & Mission / MF01**:
    - `GET /api/v1/gis/infrastructure`: mặc định chỉ trả tài sản đang hoạt động (`Tower.IsActive`, `TransmissionLine.IsActive`, `Span.IsActive`).
    - Mission / MF01 (`PreMissionAssessmentService`, `MissionLifecycleService`): giữ luật hiện có chỉ cho chọn vùng/cột/UAV đang hoạt động.

- **FR-006 [RBAC & Mã lỗi chuẩn]**:
  - Thiếu/sai JWT → `401 Unauthorized`.
  - `PATCH /regions/{id}/status` và `DELETE /regions/{id}` ngoài `SystemAdmin` (kể cả `Manager`) → `403 FORBIDDEN`.
  - Role `Inspector`/`Analyst`/`Technician` gọi endpoint ghi/ngừng/kích hoạt lại Tower/Line/Drone, hoặc `Manager` thao tác tài sản ngoài `UserGeographicScopes` trực tiếp → `403 FORBIDDEN`.
  - Đọc chi tiết theo ID (`GET /towers/{id}`, `GET /lines/{id}`) ngoài vùng → `404 NOT_FOUND` (giữ hành vi hiện có; `GET /drones/{id}` ngoài vùng giữ `403 DRONE_ACCESS_DENIED`).
  - Ngừng hoạt động tài sản đang nằm trong mission mở (`Status NOT IN ('Completed', 'Cancelled')`) → `409 Conflict` (`RESOURCE_IN_ACTIVE_MISSION`).
  - Ngừng hoạt động vùng còn tuyến/cột/UAV/dự án/vùng con đang hoạt động → `409 Conflict` (`REGION_HAS_ACTIVE_ASSETS`).

---

## 4. API / DB / File Targets Contract

- **Database / Migration (`OperationsService` ONLY, theo `B4`)**:
  - Tạo 1 EF Core migration `AddRegionIsActive`: thêm cột `IsActive` (`boolean`, `NOT NULL`, `DEFAULT true`) vào bảng `Regions`. Không `DROP` bất kỳ bảng/cột nào. Chỉ chạy trên local/Gate 5 test container; production apply sau merge qua GitHub Actions (`ef-core-migrations.yml`).
- **Route & Ocelot**:
  - Thêm mới 1 action `PATCH /api/v1/regions/{id}/status` (`RegionController.SetStatus`, `[Authorize(Roles = UserRoles.SystemAdmin)]`, body `{ isActive }`). `Ocelot` (`ocelot.json`, `ocelot.Development.json`) đã có route `/api/v{version}/regions/{everything}` hỗ trợ `PATCH` — không cần sửa Ocelot.
  - Mở rộng query param `includeInactive` (`bool = false`) trên `GET /regions`, `GET /towers`, `GET /lines`, `GET /drones`.
  - Cập nhật `DELETE /regions/{id}`, `DELETE /towers/{id}`, `DELETE /lines/{id}`, `DELETE /drones/{id}` theo `Q1 = A`.
- **Target Files (`Services/OperationsService/` & `Shared/`)**:
  - Shared: `Shared/UavPms.Shared.Contracts/Constants/ConflictErrorCodes.cs` (`RegionHasActiveAssets`)
  - Domain: `Entities/Region.cs`, `Interfaces/Repositories/{IRegionRepository.cs, ITowerRepository.cs, ITransmissionLineRepository.cs, ISpanRepository.cs}`
  - Application: `Features/Regions/{DTOs/RegionDto.cs, Queries/GetRegions/*, Commands/SetRegionStatus/*, Commands/DeleteRegion/*}`, `Features/Towers/{Commands/TowerCommands.cs, Queries/TowerQueries.cs}`, `Features/TransmissionLines/{Commands/TransmissionLineCommands.cs, Queries/TransmissionLineQueries.cs}`, `Features/Drones/{IUavManagementService.cs, Queries/GetDrones/*}`
  - Infrastructure: `Persistence/Configurations/UavPmsConfigurations.cs`, `Migrations/<timestamp>_AddRegionIsActive.cs`, `Repositories/{RegionRepository.cs, TowerRepository.cs, TransmissionLineRepository.cs, SpanRepository.cs, GisRepository.cs}`, `Services/{UavManagementService.cs, PreMissionAssessmentService.cs}`
  - API: `Controllers/{RegionController.cs, TowerController.cs, TransmissionLineController.cs, DronesController.cs}`
  - Contracts & Docs: `docs/contracts/{openapi.json, api-index.md, rbac-matrix.md, HANDOFF.md}`, `specs/RTM.md`

---

## 5. Hiện trạng các `DELETE` ngoài phạm vi (KHÔNG sửa trong `BE-REQ-208`)

| Endpoint | Vị trí hiện tại | Hiện trạng | Đề xuất |
|---|---|---|---|
| `DELETE /api/v1/missions/{id}` | `MissionController.cs` L403, `DeleteMissionCommandHandler.cs` | Chỉ cho phép khi `Mission.Status == Draft`; đặt `IsDeleted = true` và hủy booking `Active`. Các trạng thái khác dùng `POST /missions/{id}/cancel`. | Giữ nguyên cho `Draft` trong REQ này; backlog cân nhắc chuyển thành `Cancelled` hoặc chỉ cho hủy thay vì xóa mềm. |
| `DELETE /api/v1/reports/{id}` | `ReportController.cs`, `DeleteReportCommandHandler.cs` | Chỉ cho phép khi `Report.Status == Draft`; đặt `IsDeleted = true`, `DeletedAt = UTC`. | Không sửa trong REQ này; xử lý đồng bộ với `BE-REQ-206` (Report Snapshot bất biến append-only). |
| `DELETE /api/v1/users/{id}` | `IdentityService` `UserController.cs` L210 | **Đã** gọi `SuspendUserCommand(id)` (chuyển User sang trạng thái tạm ngưng/ngừng hoạt động, không xóa dữ liệu). | Không sửa (thuộc `IdentityService` = `Human-Approval-Required`, đã đúng nguyên tắc không xóa). |

---

## 6. Quyết định đã chốt (`Human Owner 2026-12-07 — DUYỆT BE-REQ-208`)

1. **`Q1 = A`**: `DELETE /regions|/towers|/lines|/drones/{id}` gọi chung đường xử lý ngừng hoạt động với `PUT`/`PATCH` (không nhân bản guard), trả `200 OK` kèm cảnh báo `"deprecated, dùng PUT/PATCH isActive"`; giữ `409 LINE_HAS_TOWERS` cho `DELETE /lines/{id}`.
2. **`Q2 = A`**: UAV ngừng hoạt động = `DroneOperationalStatus.Unavailable`, kích hoạt lại qua `PUT /drones/{id}`; không thêm cột bảng `Uavs`.
3. **`Q3` (Cập nhật hẹp test khóa)**: Duyệt cập nhật hẹp `Be201TowerSpanGate5Tests.cs` (`L86` `GET /lines/{id}` sau `DELETE` → `200` `isActive=false`; `FR006_Q4b` giữ assert sau tắt cột `0 active / 2 inactive`, đổi phần bật lại thành `2 active` cùng `Id` với 2 `Span` cũ) và `DeleteInUseGuardTests.cs` (`IsActive=false` / `Unavailable`, giữ 100% assert `409 RESOURCE_IN_ACTIVE_MISSION`), ghi rõ lý do vào `.claude/locked-tests.txt`.
4. **`B1`**: `PATCH /regions/{id}/status` **CHỈ `SystemAdmin`** (`Manager` → `403`); cập nhật `rbac-matrix.md`.
5. **`B2`**: Bật lại cột chỉ khôi phục `Span` với cột liền kề theo sequence đang hoạt động; ưu tiên kích hoạt lại `Span` cũ giữ nguyên `Id`; chỉ tạo `Span` mới khi chưa từng có; không bao giờ nối vượt qua cột đang ngừng.
6. **`B3`**: Ngừng hoạt động vùng kiểm `409 RESOURCE_IN_ACTIVE_MISSION` trước, sau đó kiểm `409 REGION_HAS_ACTIVE_ASSETS` (tuyến/cột/UAV/dự án hoặc vùng con đang hoạt động); thêm mã vào `rbac-matrix.md` §3 + Gate 5.
7. **`B4`**: Migration `AddRegionIsActive` chỉ chạy local/Gate 5; production apply sau qua GitHub Actions (`ef-core-migrations.yml`).
