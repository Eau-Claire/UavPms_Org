# [BE-REQ-201] Agreed Acceptance Test List (Gate 5 — Locked TDD)

> **Gate 5 Rule**: Danh sách test này PHẢI được chốt trước khi Coding Agent sửa `Services/`. Gate 5 mặc định chạy in-process (`WebApplicationFactory<Program>` + JWT/PostgreSQL+PostGIS thật cô lập), không phụ thuộc URL server chạy sẵn.

- **Approved By (QA/PO/Human Owner)**: `Human Owner đã chốt Q1–Q6; chờ tự chuyển FROZEN`
- **Approved Date**: `TBD (DRAFT)`

---

## 0. Quy trình Khóa Test Chống Gian Lận (`RED → LOCK → GREEN`)

*Bắt buộc cho toàn bộ lát cắt **Tier 1** (`Schema/Migration + GIS + RBAC` — Tài sản lưới 110kV `TransmissionLine → Tower & Span`):*
1. **Pha `RED`** (`SDD_PHASE=RED`): Viết test thất bại (RED) cho từng `FR-001..FR-010` & `HC-01..HC-05` trong:
   - Integration tests (PostgreSQL + PostGIS + JWT + Ocelot/Controller pipeline): `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`
   - Unit tests logic topology tuyến tính / validator / DTO contract: `Services/OperationsService/UavPms.OperationsService.Tests/Features/Towers/Be201TopologyUnitTests.cs`
   Chạy xác nhận fail đúng lý do (thiếu endpoint/entity/logic mới).
2. **Khóa File Test**: Ghi đường dẫn tương đối các file test mới vào `.claude/locked-tests.txt`. Đồng thời theo phê duyệt **`Q2b`** của Human Owner (`2026-12-06`), trong pha `RED` được phép cập nhật có kiểm soát `TowerImportTests.cs` và `DeleteInUseGuardTests.cs` (**chỉ** đổi `PoleType → TowerType` và unique theo `(TransmissionLineId, TowerCode)`, giữ nguyên toàn bộ assertion `409 RESOURCE_IN_ACTIVE_MISSION`) và ghi rõ lý do vào `.claude/locked-tests.txt`.
3. **Pha `CODE`** (mặc định `SDD_PHASE=CODE`): Cấm sửa assertion của các file test đã khóa — Coding Agent chỉ sửa `Services/OperationsService/`, `Services/AIInspectionService/` (chỉ mapping đọc `Tower.TowerType`), `Shared/UavPms.Shared.Contracts/`, và `UavPms.ApiGateway/` cho đến khi GREEN.

---

## 1. Bảng Ánh xạ `FR-xxx` / `HC-xx` ↔ Test Case (Given-When-Then)

| Mã Spec | Kịch bản Gherkin (Given / When / Then) | Loại Test & Project Đích | Trạng thái |
|---|---|---|---|
| `FR-001` | **Given** `SystemAdmin` hoặc `Manager` có vùng A trong `UserGeographicScopes` **When** gọi `POST /api/v1/lines` (`lineCode="LN-110-01"`, `voltageKv=110`), `PUT /api/v1/lines/{id}`, `DELETE /api/v1/lines/{id}` (tuyến không có cột/mission mở) **Then** tạo/cập nhật/soft-delete thành công (`201`/`200`), lưu `UTC`, trùng `LineCode` trả `409 DUPLICATE_LINE_CODE`, `voltageKv != 110` trả `400 INVALID_VOLTAGE_LEVEL`, đổi vùng khi còn cột trả `409 LINE_HAS_TOWERS` | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-001 (Q4a)` | **Given** tuyến `LineA` không dính mission chưa kết thúc nhưng vẫn còn ít nhất 1 cột `!IsDeleted` **When** `SystemAdmin` hoặc `Manager` gọi `DELETE /api/v1/lines/{id}` **Then** trả **`409 Conflict`** với `errorCode="LINE_HAS_TOWERS"` và tuyến không bị soft-delete | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-002` | **Given** 2 tuyến `LineA` và `LineB` tồn tại **When** tạo cột `T-01` (`towerType="Suspension"`, `sequenceOrder=1`) trên `LineA` và tạo tiếp cột cùng `towerCode="T-01"` trên `LineB` **Then** cả 2 thành công (`201`), trong khi tạo trùng `T-01` lần 2 trên `LineA` trả `409 DUPLICATE_TOWER_CODE`; `TowerDto`, `GisTowerDto`, `AssessmentTowerDto`, và `AIInspectionService` dùng `towerType` (không còn `poleType`); lệch vùng tuyến-cột trả `400 TOWER_LINE_REGION_MISMATCH` | `Integration` + `Unit` (`OperationsService.IntegrationTests` + `OperationsService.Tests`) | `[ ] RED -> GREEN` |
| `FR-002 (Q1=C)` | **Given** cột dữ liệu cũ trong DB có `TransmissionLineId = NULL` **When** chạy migration và gọi `POST /api/v1/towers` hoặc `PUT /api/v1/towers/{id}` thiếu `transmissionLineId` **Then** cột cũ vẫn giữ `TransmissionLineId = NULL` (không tự tạo tuyến legacy, không tự sinh `Span`), còn request V3 thiếu `transmissionLineId` trả **`400 VALIDATION_ERROR`** | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-003 (Q2a/Q5a)` | **Given** tuyến `LineA` (`LineCode="LN-110-01"`, đã có cột `sequenceOrder=1`) và tệp CSV/Excel header `TransmissionLineCode, TowerCode, Latitude, Longitude, TowerType, Address, SequenceOrder` gồm 3 cột hợp lệ bỏ trống `SequenceOrder` + 2 dòng lỗi (`lat=95`, thiếu tuyến) **When** `Manager` vùng A gọi `POST /api/v1/towers/import` (với `EnableRetryOnFailure`) **Then** trả `200` (`importedCount=3, skippedCount=2`), tự gán `SequenceOrder` `2, 3, 4` theo thứ tự dòng, lưu `TowerType`, và tự động sinh `Spans` active `LineString` SRID `4326`, `LengthMeters > 0`, `SpanCode` đúng format `<LineCode>:<FromTowerCode>-<ToTowerCode>` | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-004 (Q5a/Q5b)` | **Given** tuyến `LineA` có 4 cột active `T1 → T2 → T3 → T4` và 3 `Spans` (`S12`, `S23`, `S34`), không có mission chưa kết thúc **When** gọi `PUT /api/v1/lines/{id}/towers/reorder` với `[T1, T2, T4, T3]` **Then** `200 OK`, `Towers.SequenceOrder` cập nhật `1..4`, `S12` (cặp không đổi) giữ nguyên `Id` và `IsActive=true`, `S23` & `S34` chuyển `IsActive=false` (vẫn còn row trong bảng `Spans`, không bị `DELETE`), và sinh 2 `Span` active mới (`LN-110-01:T2-T4`, `LN-110-01:T4-T3`) | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-005` | **Given** cột `T2` thuộc tuyến `LineA` đang nằm trong `MissionTargets` của 1 mission có trạng thái `Draft` / `Confirmed` / `InProgress` / `Suspended` **When** gọi (a) `PUT /api/v1/lines/{id}/towers/reorder` làm đổi vị trí/`Span` kề của `T2`, (b) `PUT /api/v1/towers/{T2}` với `isActive=false`, (c) `DELETE /api/v1/towers/{T2}`, hoặc (d) `DELETE /api/v1/lines/{id}` **Then** tất cả trả **`409 Conflict`** với `errorCode="RESOURCE_IN_ACTIVE_MISSION"` và DB giữ nguyên; **When** mission chỉ ở trạng thái `Completed` hoặc `Cancelled` **Then** thao tác không bị chặn | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-006 (Q4b)` | **Given** tuyến `LineA` có chuỗi `T1 → T2 → T3` (active `S12`, `S23`) và không có mission chưa kết thúc **When** gọi `PUT /api/v1/towers/{T2}` đổi `isActive=false` (hoặc `DELETE /api/v1/towers/{T2}`) **Then** `T2.IsActive=false`, `S12` và `S23` chuyển `IsActive=false` (không xóa vật lý), và **KHÔNG** tạo `Span` mới nối trực tiếp `T1 → T3`; **When** bật lại cột `T2` (`isActive=true`) **Then** `T2.IsActive=true` nhưng vẫn **KHÔNG** tự nối `Span` cho tới khi gọi `PUT /api/v1/lines/{id}/towers/reorder` | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-007` | **Given** cột `T2` nối với `T1` (`S12` active), `T3` (`S23` active) và từng gắn 1 `Span` lịch sử `S_old` (`IsActive=false`) **When** gọi `PUT /api/v1/towers/{T2}` đổi tọa độ sang `(lat2', lng2')` **Then** `T2.Geom` cập nhật `Point(lng2', lat2')` SRID `4326`, `S12.Geom`/`LengthMeters` và `S23.Geom`/`LengthMeters` cập nhật theo tọa độ mới trong cùng giao dịch, còn `S_old` (`IsActive=false`) giữ nguyên `Geom` và `LengthMeters` cũ | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-008 (Q6)` | **Given** 5 tài khoản thuộc 5 role (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`) với vùng cha `P`, vùng con `C`, vùng khác `O`, và user chưa có vùng **When** gọi `GET /api/v1/lines`, `GET /api/v1/spans`, `GET /api/v1/towers`, `GET /api/v1/gis/infrastructure` **Then** `SystemAdmin` thấy toàn hệ thống; 4 role có vùng `P` chỉ thấy tài sản gắn trực tiếp vùng `P` (không thấy vùng con `C` hay vùng `O`); user chưa gán vùng nhận `200` danh sách rỗng `items=[]`; list mặc định sắp `CreatedAt DESC, Id DESC`, hỗ trợ `sortBy=sequenceOrder&sortOrder=asc`, còn `GET /lines/{id}` luôn trả `towers[]`/`spans[]` theo `SequenceOrder ASC`; SQL chứa lọc `UserGeographicScopes` | `Integration` + `Unit` (`OperationsService.IntegrationTests` + `GeographicAccessTests`) | `[ ] RED -> GREEN` |
| `FR-009` | **Given** tuyến `LineA` có 1 `Span` active (`S_act`) và 1 `Span` lịch sử đã tắt (`S_hist`, `IsActive=false`) **When** gọi `GET /api/v1/spans` (mặc định) **Then** chỉ trả `S_act`; **When** gọi `GET /api/v1/spans?includeInactive=true`, `GET /api/v1/spans/{S_hist.Id}`, hoặc `GET /api/v1/lines/{LineA.Id}?includeInactive=true` **Then** trả cả `S_act` và `S_hist` với `isActive=false` | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-010 (AuthN/RBAC)` | **Given** request không JWT hoặc JWT sai chữ ký; hoặc user có role `Inspector`, `Analyst`, `Technician` **When** gọi `GET /lines` (không JWT) hoặc gọi `POST/PUT/DELETE /lines`, `PUT /lines/{id}/towers/reorder`, `POST/PUT/DELETE /towers`, `POST /towers/import` (với 3 role thực thi) **Then** thiếu/sai JWT trả **`401 Unauthorized`**; 3 role thực thi trả **`403 Forbidden`** (`errorCode="FORBIDDEN"`) và không ghi DB | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-010 (Cross-Region Q3 & 400/404)` | **Given** `Manager` hoặc role thực thi chỉ được gán vùng `A` (kể cả khi `A` là vùng cha của `A1`) **When** `Manager` ghi/sửa/xóa/reorder/import tuyến hoặc cột thuộc vùng `B` hoặc vùng con `A1` **Then** trả **`403 Forbidden`** (`errorCode="FORBIDDEN"`, `message="REGION_OUTSIDE_MANAGER_SCOPE"`); **When** 4 role ngoài Admin gọi `GET /lines/{id}`, `GET /spans/{id}`, `GET /towers/{id}` ngoài vùng trực tiếp (vùng `B` hoặc vùng con `A1`) hoặc ID không tồn tại **Then** trả **`404 NOT_FOUND`** (`Q3`); `orderedTowerIds` thiếu/trùng/sai tuyến trả **`400 INVALID_TOWER_REORDER_LIST`**; `page=0` hoặc `pageSize=101` trả **`400 VALIDATION_ERROR`** | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `HC-01` | **Given** toàn bộ truy vấn và tạo mới `Tower`/`Span` **When** chạy Gate 5 **Then** mọi geometry lưu PostGIS `SRID = 4326` (`Point`/`LineString`) và BE không phát sinh outbound HTTP request ra map/geocoding ngoài | `Integration` + Static check | `[ ] RED -> GREEN` |
| `HC-02` | **Given** tài khoản multi-role `Inspector + Manager` có vùng `A` **When** đọc và ghi tuyến/cột trong vùng `A` vs vùng `B` **Then** hợp quyền cho phép ghi ở vùng `A`, chặn `403 REGION_OUTSIDE_MANAGER_SCOPE` ở vùng `B`; `SystemAdmin` thao tác mọi vùng không cần `UserGeographicScopes` | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `HC-03` | **Given** thay đổi schema V3 **When** kiểm tra toàn solution **Then** chỉ `OperationsService` có file migration mới; không có SQL `DROP` tay; log không chứa JWT/email thật/tọa độ thô ở mức info/error template không kiểm soát | `Integration` + Repo check | `[ ] RED -> GREEN` |
| `HC-04` | **Given** mọi endpoint của `BE-REQ-201` (`GET /lines`, `GET /spans`, `GET /towers`, `GET /gis/infrastructure`) **When** trả JSON response **Then** dùng 1 envelope `ApiResponse` `camelCase`, không chứa `"N/A"`, phân trang `page`/`pageSize` 1-based, mặc định `OrderByDescending(CreatedAt), Id DESC`, thời gian `UTC Z`, và mọi action controller có đủ `[ProducesResponseType]` `200/400/401/403/404/(409)` | `Integration` (`OperationsService.IntegrationTests/Be201TowerSpanGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `HC-05` | **Given** pha `CODE` **When** kiểm tra `git diff` **Then** không file nào trong `.claude/locked-tests.txt` bị sửa trái phép (trừ cập nhật đã chốt `Q2b` ở pha `RED`), không sửa `specs/` hay `.specify/memory/constitution.md` | Process / Judge check | `[ ] RED -> GREEN` |

```gherkin
Feature: Quản lý Tài sản Lưới 110kV (TransmissionLine -> Tower & Span)

  Scenario: Import towers in sequence automatically generates WGS84 LineString Spans
    Given tài khoản role "Manager" có quyền trực tiếp tại Region "R-HCM" và tuyến "LN-110-01"
    When gọi POST "/api/v1/towers/import" với CSV header "TransmissionLineCode,TowerCode,Latitude,Longitude,TowerType,Address,SequenceOrder" gồm 4 cột tuần tự (T1..T4, SequenceOrder trống)
    Then trả HTTP 200 cùng ApiResponse camelCase với importedCount = 4 và skippedCount = 0
    And bảng "Towers" lưu 4 cột với TowerType và SequenceOrder 1..4
    And bảng "Spans" tự động tạo 3 khoảng cột active (LN-110-01:T1-T2, LN-110-01:T2-T3, LN-110-01:T3-T4) với Geom SRID 4326 và LengthMeters > 0

  Scenario: Reorder or deactivate tower in an unfinished mission returns 409 Conflict
    Given tuyến "LN-110-01" có 3 cột T1, T2, T3 và cột T2 đang nằm trong MissionTargets của mission trạng thái "InProgress"
    When "Manager" vùng "R-HCM" gọi PUT "/api/v1/lines/{lineId}/towers/reorder" đổi thứ tự sang [T1, T3, T2]
      Or gọi PUT "/api/v1/towers/{T2}" với isActive = false
    Then trả HTTP 409 Conflict với errorCode = "RESOURCE_IN_ACTIVE_MISSION"
    And dữ liệu Towers và Spans trong PostgreSQL giữ nguyên không thay đổi

  Scenario: Deleting a transmission line that still has active or non-deleted towers returns 409 LINE_HAS_TOWERS
    Given tuyến "LN-110-01" không có mission mở nhưng vẫn còn ít nhất 1 cột chưa xóa (!IsDeleted)
    When "Manager" vùng "R-HCM" hoặc "SystemAdmin" gọi DELETE "/api/v1/lines/{lineId}"
    Then trả HTTP 409 Conflict với errorCode = "LINE_HAS_TOWERS"
    And tuyến "LN-110-01" vẫn giữ nguyên IsDeleted = false

  Scenario: Deactivating and reactivating a middle tower never auto-bridges Spans until explicit reorder
    Given tuyến "LN-110-01" có chuỗi T1 -> T2 -> T3 và các Span active S12, S23 (không có mission mở)
    When "Manager" vùng "R-HCM" gọi PUT "/api/v1/towers/{T2}" với isActive = false
    Then trả HTTP 200 OK và T2.IsActive = false
    And S12.IsActive = false và S23.IsActive = false vẫn được giữ nguyên trong DB
    And KHÔNG có Span mới nào nối trực tiếp T1 -> T3
    And GET "/api/v1/spans?includeInactive=true" vẫn trả về S12 và S23 với isActive = false
    When "Manager" gọi PUT "/api/v1/towers/{T2}" với isActive = true
    Then T2.IsActive = true nhưng vẫn KHÔNG có Span nào tự động nối lại cho đến khi gọi PUT "/api/v1/lines/{lineId}/towers/reorder"

  Scenario: Updating tower coordinates cascades geometry updates only to active adjacent Spans
    Given cột T2 nối với T1 (Span active S12), T3 (Span active S23), và có 1 Span lịch sử cũ S_old (IsActive = false)
    When "Manager" vùng "R-HCM" gọi PUT "/api/v1/towers/{T2}" cập nhật latitude và longitude mới
    Then trả HTTP 200 OK và T2.Geom cập nhật tọa độ mới
    And S12.Geom và S23.Geom cùng LengthMeters được tính lại theo tọa độ mới
    And S_old (IsActive = false) giữ nguyên Geom và LengthMeters lịch sử ban đầu

  Scenario: Reading line, span, or tower by ID outside UserGeographicScopes returns 404 Not Found
    Given tài khoản role "Manager" hoặc "Inspector" chỉ có scope vùng cha "P" (không có vùng con "C" hay vùng "O")
    When gọi GET "/api/v1/lines/{lineId}", GET "/api/v1/spans/{spanId}", hoặc GET "/api/v1/towers/{towerId}" thuộc vùng "C" hoặc vùng "O"
    Then trả HTTP 404 Not Found với errorCode = "NOT_FOUND"

  Scenario: Cross-region write by Manager and write attempts by field roles return 403 Forbidden
    Given tài khoản "Manager" chỉ có scope vùng cha "P" (không có vùng con "C" hay vùng "O")
      And tài khoản "Inspector", "Analyst", "Technician" có scope vùng "P"
    When "Manager" gọi POST "/api/v1/lines" hoặc PUT "/api/v1/towers/{id}" thuộc vùng "C" hoặc vùng "O"
      Or "Inspector" / "Analyst" / "Technician" gọi POST "/api/v1/lines" thuộc vùng "P"
    Then tất cả đều bị từ chối với HTTP 403 Forbidden (errorCode = "FORBIDDEN") và không thay đổi DB
```

---

## 2. Security, RBAC, Scope & No-Mock Gates

- [ ] Request thiếu JWT hoặc JWT không hợp lệ trả `401 Unauthorized`; role `Inspector`/`Analyst`/`Technician` gọi mọi endpoint ghi (`/lines` POST/PUT/DELETE, `/lines/{id}/towers/reorder`, `/towers` POST/PUT/DELETE, `/towers/import`) trả `403 Forbidden`.
- [ ] `Manager` thao tác ghi ngoài `UserGeographicScopes` trực tiếp (bao gồm vùng con của vùng cha được gán) bị chặn `403 FORBIDDEN` (`REGION_OUTSIDE_MANAGER_SCOPE`).
- [ ] 4 role ngoài Admin đọc theo ID (`GET /lines/{id}`, `GET /spans/{id}`, `GET /towers/{id}`) ngoài `UserGeographicScopes` trực tiếp bị từ chối `404 NOT_FOUND` (`Q3`).
- [ ] `SystemAdmin` thao tác được mọi vùng trên `/lines*`, `/spans*`, `/towers*`, `/gis/infrastructure` mà không cần bản ghi `UserGeographicScopes`.
- [ ] 5 role đọc `GET /lines`, `GET /spans`, `GET /towers`, `GET /gis/infrastructure` lọc bằng SQL (`IQueryable`) qua `GeographicAccessFilter`, không tải toàn bộ về RAM rồi lọc; user chưa gán vùng nhận danh sách rỗng `200`.
- [ ] Zero Mock/Fake Data (`C-03`); kiểm thử chạy với PostgreSQL + PostGIS thật và JWT pipeline thật trong `WebApplicationFactory<Program>`.

---

## 3. Data Integrity, Ordering & Concurrency Edge Cases

- [ ] `Towers.TransmissionLineId` nullable ở DB cho dữ liệu cũ (không tạo tuyến legacy, không tự sinh `Span` cho cột cũ — `Q1 = C`); mọi API tạo/sửa/import cột V3 bắt buộc `transmissionLineId`.
- [ ] Unique `(TransmissionLineId, TowerCode)` (`WHERE TransmissionLineId IS NOT NULL AND NOT IsDeleted`) cho phép 2 tuyến khác nhau có cùng mã cột (ví dụ `T-01`), nhưng chặn `409 DUPLICATE_TOWER_CODE` nếu trùng trong cùng tuyến.
- [ ] `DELETE /lines/{id}` còn cột `!IsDeleted` trả `409 LINE_HAS_TOWERS` (`Q4a`); bật lại cột (`isActive: false → true`) không tự nối `Span` (`Q4b`); `SpanCode` theo định dạng `<LineCode>:<FromTowerCode>-<ToTowerCode>` (`Q5a`); mọi `Span` bị ngắt kết nối luôn chuyển `IsActive = false`, không xóa vật lý (`Q5b`).
- [ ] Mọi danh sách phân trang (`GET /lines`, `GET /spans`, `GET /towers`) dùng `page`/`pageSize` 1-based (`1 <= pageSize <= 100`), mặc định `OrderByDescending(CreatedAt)` + `Id DESC`, hỗ trợ `sortBy=sequenceOrder&sortOrder=asc`, mảng `towers[]`/`spans[]` trong `GET /lines/{id}` luôn `SequenceOrder ASC` (`Q6`), timestamp `UTC Z`, `ApiResponse` `camelCase`, không chứa `"N/A"`.
- [ ] `POST /towers/import` (CSV 7 cột theo `Q2a`) chạy đúng với `EnableRetryOnFailure` (không mở manual transaction gây lỗi 500) và `importedCount + skippedCount == tổng dòng dữ liệu`.
- [ ] Truy vấn lịch sử (`GET /spans?includeInactive=true`, `GET /spans/{id}`, `GET /lines/{id}?includeInactive=true`) trả đầy đủ `Span` có `IsActive = false`, trong khi API bản đồ mặc định (`GET /spans`, `GET /gis/infrastructure`) chỉ trả `Span` active.

---

## 4. Verification Command (In-Process CI Safe)

- [ ] Targeted Unit Tests: `dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj --filter "FullyQualifiedName~Be201|FullyQualifiedName~Tower|FullyQualifiedName~GeographicAccess"`
- [ ] Targeted Integration Tests: `dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj --filter "FullyQualifiedName~Be201TowerSpanGate5Tests"`
- [ ] Final Gate (1 lần chốt cuối slice): `dotnet build UavPms.sln -c Release --no-restore && dotnet test UavPms.sln -c Release --no-build`
