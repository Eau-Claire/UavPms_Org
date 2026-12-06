# [BE-REQ-201] Tài sản Lưới 110kV — Tuyến dây, Cột điện & Khoảng cột (TransmissionLine → Tower & Span)

- **Req ID**: `BE-REQ-201` *(bất biến, không tái sử dụng)*
- **Status**: `DRAFT` *(đã chốt Q1–Q6 ngày 2026-12-06; chờ Human Owner tự đổi sang `FROZEN`)*
- **Risk Tier**: `Tier 1 (Schema/Migration + GIS + RBAC)`
- **Owner (BA/PO)**: `Human Owner`
- **Named Approver (Judge / Human Owner)**: `Independent Judge + Human Owner`
- **Human-Approval-Required Zones Touched**: `Production Migration` *(chỉ trong `OperationsService`, apply qua GitHub Actions theo `C-03`; không chạm `IdentityService` hay `.github/workflows/**`)*
- **Related Specs**: Không supersede FR nào của `specs/BE-REQ-005-final-rc/spec.md` (`FROZEN`). Human Owner **đã duyệt (`Q2b`)** cập nhật có kiểm soát 2 file test đang khóa trong `.claude/locked-tests.txt` ở pha `RED` (`TowerImportTests.cs` dòng 62, `DeleteInUseGuardTests.cs` dòng 116): chỉ đổi `PoleType → TowerType` và unique theo `(TransmissionLineId, TowerCode)`; giữ nguyên mọi assertion `409 RESOURCE_IN_ACTIVE_MISSION`; ghi lý do vào `.claude/locked-tests.txt`.

---

## 1. Problem & Goal (What & Why)

Đặc tả phần 1 phạm vi V3 theo `docs/MASTER_SYSTEM_SPEC.md` (Luồng 2 mục 1 `[V3]`) và `docs/v3/V3_CONFLICT_REPORT.md` (§2.1, §3 `BE-REQ-201`):
- **Service đích**: `Services/OperationsService` (chủ sở hữu nghiệp vụ, REST API, EF Core Migration) + đồng bộ mapping đọc `Tower.TowerType` tại `Services/AIInspectionService` (cùng Shared DB PostgreSQL/PostGIS, **không** tạo migration tại `AIInspectionService`) + thêm route Ocelot tại `UavPms.ApiGateway`.
- **Mục tiêu đo được**:
  1. Tái lập phân cấp lưới 110kV tuyến tính `1 → N` (`Region → TransmissionLine → Tower (Point, SRID 4326) & Span (LineString, SRID 4326)`) với ràng buộc unique `(TransmissionLineId, TowerCode)`.
  2. Chuẩn hóa đổi `PoleType → TowerType` (không tạo thực thể `Pole` riêng) trên DB, entity, DTO, import và các chỗ đọc liên quan.
  3. Hỗ trợ import cột theo thứ tự tự sinh `Span`, chỉnh thứ tự cột trên tuyến (`reorder`), chặn `409 Conflict` (`RESOURCE_IN_ACTIVE_MISSION`) khi reorder/deactivate/delete đụng mission chưa kết thúc, bảo toàn `Span` lịch sử (`IsActive = false`, không xóa vật lý), deactivate chỉ tắt `Span` kề (không tự nối hai bên; bật lại cột cũng không tự nối), và đổi tọa độ cột tự cập nhật geometry `Span` active kề.
  4. Mở `GET /lines`, `GET /spans` chỉ đọc theo `UserGeographicScopes` cho cả 5 role; truy vấn lịch sử bỏ lọc `Span.IsActive`; ghi/sửa/xóa/reorder/import chỉ cho `SystemAdmin` và `Manager` trong vùng (`403` cho 3 role thực thi và `Manager` ghi sai vùng; đọc theo ID ngoài vùng trả `404`).

---

## 2. Hard Constraints (`HC-xx` — Bất biến, Vi phạm = Fail)

- **HC-01 (`C-01` Local-Only GIS)**: Toàn bộ tọa độ và hình học `Tower` (`Point`, SRID `4326`) và `Span` (`LineString`, SRID `4326`) dùng hệ quy chiếu WGS84 tương thích Local-only GIS (`MapLibre` + `/maps/evnspc-south-z12.pmtiles` + local schematic fallback). Cấm gọi Google Maps, OSM, Mapbox, Carto, ArcGIS, hay bất kỳ geocoding/routing API ngoài nào từ BE.
- **HC-02 (`C-02` 5 Role & Geographic Scope)**: Đúng 5 role chuẩn (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`); multi-role = hợp quyền; cấm role mới. `SystemAdmin` toàn quyền và bỏ qua `UserGeographicScopes`. 4 role còn lại bị lọc chặt theo `UserGeographicScopes` (**chỉ vùng gán trực tiếp, không kế thừa vùng con** — đẩy lọc xuống SQL `IQueryable`, cấm tải hết lên RAM rồi lọc). Quyền và vùng luôn kiểm từ JWT đã xác thực ở server.
- **HC-03 (`C-03` Migration Ownership, Zero Fake & Bảo mật)**: Chỉ `OperationsService` sở hữu EF Core migration (apply qua GitHub Actions; cấm chạy tay `SQL DROP`). `AIInspectionService` chỉ cập nhật entity/EF configuration khớp bảng `Towers` (không tạo migration). Zero mock/fake data; cấm log JWT/PII/tọa độ thô vào log hoặc artifact; cấm `DroneHandover` mới, `MockAiWorker`, ghi `DroneTelemetry`. Không đụng `IdentityService`.
- **HC-04 (`C-04` & `C-05` Hợp đồng API, Envelope, Pagination, Ordering, UTC & Cấm `"N/A"`)**: 1 JSON envelope `ApiResponse` `camelCase` (`{ success, message, data, errors, errorCode }`); phân trang `page`/`pageSize` 1-based (`page >= 1`, `1 <= pageSize <= 100`, cấm `pageIndex`); danh sách phân trang (`GET /lines`, `GET /towers`, `GET /spans`) mặc định `OrderByDescending(CreatedAt)` kèm tie-breaker `OrderByDescending(Id)`, hỗ trợ tham số tùy chọn `sortBy=sequenceOrder&sortOrder=asc`, riêng mảng `towers[]` và `spans[]` lồng trong `GET /lines/{id}` luôn sắp `SequenceOrder ASC` (`Q6`); DB lưu 100% `UTC` (`Z`); mọi controller action mới/sửa có đủ `[ProducesResponseType]` `200/400/401/403/404` (+`409` khi có xung đột); cấm `"N/A"` trong API response.
- **HC-05 (`C-06` & `C-07` Code tuyến tính & Locked TDD Gate 5)**: Tái sử dụng `UserRoles`, `ConflictErrorCodes` (`Shared/UavPms.Shared.Contracts`), `GeographicAccessFilter`, `RegionScope`, `PaginationRules`, `DbConstraintErrors`; luồng `if/return` tối đa 2 cấp lồng, comment ngắn tiếng Việt giải thích *TẠI SAO*, kết thúc mỗi batch code bằng "Tóm tắt luồng để bảo vệ code". Tier 1 bắt buộc `RED → LOCK (.claude/locked-tests.txt) → GREEN`; cấm sửa `specs/`, `constitution.md`, hay test đã khóa ở pha `CODE`.

---

## 3. Functional Requirements (Cú pháp EARS / GEARS)

> **Quy tắc**: Mọi yêu cầu gắn mã `FR-xxx` theo 4 mẫu EARS chuẩn để ánh xạ 1–1 sang Gate 5 `acceptance.md`.

- **FR-001 [Event — CRUD Tuyến dây 110kV (`TransmissionLine`)]**: WHEN `SystemAdmin` (toàn hệ thống) hoặc `Manager` (có `RegionId` trong `UserGeographicScopes` trực tiếp) gọi `POST /api/v1/lines`, `PUT /api/v1/lines/{id}`, hoặc `DELETE /api/v1/lines/{id}`, THE `OperationsService` SHALL xác thực `Region` tồn tại (`!IsDeleted`), xác thực `LineCode` không trùng (case-insensitive trên bản ghi `!IsDeleted` → trùng trả `409 Conflict` `DUPLICATE_LINE_CODE`), gán/xác thực `VoltageKv` (mặc định `110`, chỉ chấp nhận `110` cho lưới 110kV V3 → sai trả `400 Bad Request` `INVALID_VOLTAGE_LEVEL`), và lưu UTC vào `TransmissionLines`. Khi `PUT` đổi `RegionId`, `Manager` phải có quyền trên **cả vùng cũ lẫn vùng mới** (sai trả `403 FORBIDDEN` với message `REGION_OUTSIDE_MANAGER_SCOPE`), đồng thời cấm đổi `RegionId` nếu tuyến đã có cột (tránh lệch `Tower.RegionId` ↔ `TransmissionLine.RegionId`, trả `409 Conflict` `LINE_HAS_TOWERS`). Khi `DELETE` (soft delete `IsDeleted = true`, `DeletedAt = UTC`) hoặc đổi `isActive: true → false`, bắt buộc kiểm guard mission chưa kết thúc theo `FR-005` (`409 RESOURCE_IN_ACTIVE_MISSION`); riêng `DELETE /api/v1/lines/{id}` nếu tuyến vẫn còn bất kỳ cột `!IsDeleted` nào thì chặn **`409 Conflict` (`LINE_HAS_TOWERS`)** (`Q4a`).
- **FR-002 [Event — Đổi `PoleType → TowerType`, Gắn Tuyến & Unique `(TransmissionLineId, TowerCode)`]**: WHEN `SystemAdmin` hoặc `Manager` (trong vùng) tạo/cập nhật cột qua `POST /api/v1/towers` hoặc `PUT /api/v1/towers/{id}`, THE `OperationsService` SHALL dùng trường `towerType` (cột DB `Towers.TowerType`, đổi từ `PoleType`, không tạo thực thể `Pole` riêng), **bắt buộc** nhận `transmissionLineId` hợp lệ (tồn tại, `!IsDeleted`, cùng vùng với cột — thiếu trả `400 VALIDATION_ERROR`, lệch vùng trả `400 TOWER_LINE_REGION_MISMATCH`), `sequenceOrder` (`int >= 1`, tuyến tính `1 → N` trên tuyến), `isActive` (`bool`, mặc định `true`), và cưỡng chế duy nhất cặp **`(TransmissionLineId, TowerCode)` trên các bản ghi `!IsDeleted` và `TransmissionLineId IS NOT NULL`** (cho phép hai tuyến khác nhau cùng dùng một `TowerCode`, nhưng trùng trong cùng tuyến trả `409 Conflict` `DUPLICATE_TOWER_CODE`). Đối với cột dữ liệu cũ chưa có tuyến (`Towers.TransmissionLineId IS NULL`), DB cho phép nullable tạm ở đợt này (`Q1 = C`) — **KHÔNG** tạo tuyến legacy và **KHÔNG** tự sinh `Span` cho cột cũ. Khi thêm cột `IsActive = true` mới vào tuyến (hoặc chèn vào vị trí `sequenceOrder`), đồng bộ `Span` active kề theo đúng quy tắc topology tuyến tính (chặn `409 RESOURCE_IN_ACTIVE_MISSION` nếu chèn làm ảnh hưởng cặp kề của cột trong mission chưa kết thúc). Toàn bộ DTO liên quan (`TowerDto`, `GisTowerDto`, `AssessmentDtos`, `MaintenanceTicketService`) và entity `AIInspectionService.Domain.Entities.Tower` phải đồng bộ đổi `PoleType → TowerType`.
- **FR-003 [Event — Import danh sách cột theo thứ tự & Tự động sinh `Span`]**: WHEN `SystemAdmin` hoặc `Manager` (trong vùng) tải tệp CSV/Excel hợp lệ lên `POST /api/v1/towers/import` chứa đúng 7 cột chuẩn: `TransmissionLineCode, TowerCode, Latitude, Longitude, TowerType, Address, SequenceOrder` (`Q2a`: `SequenceOrder` tùy chọn — nếu bỏ trống thì tự đánh theo thứ tự dòng trong file nối tiếp sau `Max(SequenceOrder)` hiện tại của tuyến, bắt đầu từ `1` nếu tuyến chưa có cột), THE `OperationsService` SHALL validate tọa độ WGS84 (`-90..90`, `-180..180`), kiểm quyền vùng của `Manager` đối với mọi tuyến/vùng hợp lệ trong tệp (ngoài scope trả `403 FORBIDDEN` `REGION_OUTSIDE_MANAGER_SCOPE`, không ghi DB), bỏ qua dòng lỗi dữ liệu/thiếu `TransmissionLineCode` hợp lệ/trùng `(TransmissionLineId, TowerCode)` và trả `importedCount`/`skippedCount` khớp tổng số dòng dữ liệu (không mở manual transaction do `EnableRetryOnFailure`), đồng thời **tự động sinh các bản ghi `Spans` (`IsActive = true`, `Geom = LineString(FromTower.Geom, ToTower.Geom)` SRID `4326`, `LengthMeters` tính theo khoảng cách trắc địa WGS84, `SpanCode = <LineCode>:<FromTowerCode>-<ToTowerCode>` theo `Q5a`, `SequenceOrder` tăng dần `1..(N-1)`)** nối từng cặp cột `IsActive = true` liền kề theo thứ tự `SequenceOrder` trên từng tuyến (tuyến tính `1 → N`, không tạo nhánh).
- **FR-004 [Event — Chỉnh thứ tự cột trên tuyến (`Reorder`) & Bảo toàn lịch sử `Span`]**: WHEN `SystemAdmin` hoặc `Manager` (trong vùng) gửi `PUT /api/v1/lines/{id}/towers/reorder` với danh sách `orderedTowerIds[]` hợp lệ (khớp 1–1, không trùng lặp với toàn bộ tập cột `IsActive = true && !IsDeleted` của tuyến `id`), THE `OperationsService` SHALL: (1) xác định tập cột bị đổi vị trí hoặc đổi cặp cột kề so với thứ tự hiện tại; (2) kiểm guard mission chưa kết thúc theo `FR-005`; (3) cập nhật `Towers.SequenceOrder` (`1..N`); (4) **giữ nguyên bản ghi `Span` active** cho các cặp `(FromTowerId, ToTowerId)` không bị thay đổi kết nối (chỉ cập nhật `Span.SequenceOrder` nếu dịch chuyển); (5) với mọi `Span` cũ bị ngắt kết nối (không còn liền kề), **luôn chuyển `IsActive = false` và tuyệt đối không xóa vật lý `DELETE`** (`Q5b`); (6) tạo mới `Span` (`IsActive = true`, `Geom = LineString` SRID `4326`, `LengthMeters`, `SpanCode = <LineCode>:<FromTowerCode>-<ToTowerCode>`, `SequenceOrder`) cho các cặp cột liền kề mới phát sinh trong cùng lần lưu.
- **FR-005 [State — Chặn `409 Conflict` khi Reorder / Deactivate / Delete đụng Mission chưa kết thúc]**: WHILE tồn tại bất kỳ `Mission` nào chưa kết thúc (`Status NOT IN ('Completed', 'Cancelled')` và `!IsDeleted`, gồm `Draft`, `PendingAcceptance`, `Postponed`, `Confirmed`, `Ready`, `InProgress`, `Suspended`) có `MissionTargets` (`!IsDeleted`) nhắm tới cột bị ảnh hưởng (kiểm tra trên toàn bộ DB, không lọc theo scope người gọi), WHEN `SystemAdmin` hoặc `Manager` yêu cầu: (a) `PUT /api/v1/lines/{id}/towers/reorder` làm thay đổi vị trí hoặc `Span` kề của ít nhất một cột thuộc mission đó; (b) ngừng hoạt động cột (`PUT /api/v1/towers/{id}` đổi `isActive: true → false`); (c) xóa mềm cột (`DELETE /api/v1/towers/{id}`); hoặc (d) xóa/ngừng hoạt động tuyến (`DELETE /api/v1/lines/{id}`, `PUT /api/v1/lines/{id}` đổi `isActive: true → false`) có cột thuộc mission đó, THEN THE `OperationsService` SHALL từ chối với HTTP **`409 Conflict`**, `errorCode = "RESOURCE_IN_ACTIVE_MISSION"`, và giữ nguyên dữ liệu DB. Nếu cột chỉ thuộc mission đã `Completed` hoặc `Cancelled` (hoặc không có mission), thao tác không bị chặn bởi guard này.
- **FR-006 [Event — Ngừng hoạt động / Bật lại cột (`IsActive`) không tự nối `Span`]**: WHEN `SystemAdmin` hoặc `Manager` (trong vùng) ngừng hoạt động cột (`PUT /api/v1/towers/{id}` đổi `isActive: true → false`) hoặc xóa mềm cột (`DELETE /api/v1/towers/{id}`) và không vi phạm `FR-005`, THE `OperationsService` SHALL đặt `Tower.IsActive = false` (hoặc `IsDeleted = true` khi `DELETE`), chuyển toàn bộ `Spans` đang active liền kề cột đó (`(FromTowerId == tower.Id || ToTowerId == tower.Id) && IsActive`) sang **`IsActive = false`** (không xóa vật lý, theo `Q5b`), và **KHÔNG tự động tạo `Span` mới nối trực tiếp hai cột liền kề hai bên** (`prevTower` ↔ `nextTower`). **Ngược lại (`Q4b`)**, WHEN `SystemAdmin` hoặc `Manager` bật lại cột đã ngừng hoạt động (`PUT /api/v1/towers/{id}` đổi `isActive: false → true`), THE `OperationsService` SHALL chỉ cập nhật `Tower.IsActive = true` và **KHÔNG tự động nối lại `Span`**; việc nối lại vào chuỗi tuyến tính thực hiện tường minh qua `PUT /api/v1/lines/{id}/towers/reorder`.
- **FR-007 [Event — Đổi tọa độ cột tự cập nhật Geometry `Span` active kề]**: WHEN `SystemAdmin` hoặc `Manager` (trong vùng) cập nhật tọa độ (`latitude`, `longitude` hợp lệ WGS84) của một cột qua `PUT /api/v1/towers/{id}`, THE `OperationsService` SHALL cập nhật `Tower.Geom = Point(longitude, latitude)` (SRID `4326`), tự động cập nhật `Span.Geom = LineString(FromTower.Geom, ToTower.Geom)` (SRID `4326`) và tính lại `Span.LengthMeters` cho toàn bộ **`Spans` đang active (`IsActive = true && !IsDeleted`) liền kề cột đó** trong cùng lần lưu, đồng thời **KHÔNG thay đổi** `Geom` hay `LengthMeters` của bất kỳ `Span` lịch sử nào đang có `IsActive = false`.
- **FR-008 [Event — Đọc Tuyến & Khoảng cột chỉ đọc theo vùng cho 5 Role (`GET /lines`, `GET /spans`, mở rộng `GET /towers` & `GET /gis/infrastructure`)]**: WHEN người dùng đã xác thực thuộc bất kỳ role nào trong 5 role chuẩn (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`) gọi `GET /api/v1/lines`, `GET /api/v1/lines/{id}`, `GET /api/v1/spans`, `GET /api/v1/spans/{id}`, `GET /api/v1/towers`, `GET /api/v1/towers/{id}`, hoặc `GET /api/v1/gis/infrastructure`, THE `OperationsService` SHALL lọc ngay trong SQL (`IQueryable`) thông qua `GeographicAccessFilter` theo `UserGeographicScopes` trực tiếp (**không kế thừa vùng con**; ngoại lệ `SystemAdmin` toàn hệ thống; giữ ngoại lệ cột của mission/ticket đang active như hiện hữu). Nếu đọc theo ID ngoài vùng (`GET /lines/{id}`, `GET /spans/{id}`, `GET /towers/{id}`, `GET /towers/{id}/history`), trả **`404 NOT_FOUND`** (`Q3`). User thuộc 4 role ngoài Admin chưa được gán vùng nhận danh sách rỗng (`items: []`, `totalItems: 0`, HTTP `200`), không lỗi `500`. Danh sách `GET /lines`, `GET /spans`, `GET /towers` trả phân trang `page`/`pageSize` 1-based, mặc định `OrderByDescending(CreatedAt)` kèm `OrderByDescending(Id)` và hỗ trợ `sortBy=sequenceOrder&sortOrder=asc`, còn mảng `towers[]`/`spans[]` trong `GET /lines/{id}` luôn sắp `SequenceOrder ASC` (`Q6`).
- **FR-009 [State — Truy vấn lịch sử bỏ lọc `Span.IsActive`]**: WHEN người dùng hợp lệ gọi truy vấn lịch sử — bao gồm `GET /api/v1/spans?includeInactive=true`, `GET /api/v1/spans/{id}` (kể cả khi `Span.IsActive == false`), `GET /api/v1/lines/{id}?includeInactive=true`, hoặc các truy vấn lịch sử cột / nhiệm vụ / báo cáo tham chiếu tới khoảng cột — THE `OperationsService` SHALL **bỏ điều kiện lọc `Span.IsActive == true`** (vẫn giữ lọc `!IsDeleted` và quyền phạm vi vùng) và trả kèm cờ `isActive` thật (`true`/`false`). Ngược lại, truy vấn vẽ bản đồ vận hành mặc định (`GET /api/v1/spans` không truyền `includeInactive=true`, `GET /api/v1/gis/infrastructure`) chỉ trả các `Span` có `IsActive == true`.
- **FR-010 [Error — RBAC ghi/sửa tuyến & cột, Cross-Region, Validation & Mã lỗi chuẩn]**: IF request thiếu/sai JWT, sai role, sai vùng, không tìm thấy hoặc đọc ID ngoài vùng, hoặc sai đầu vào, THEN THE `OperationsService` SHALL từ chối không ghi DB và trả đúng HTTP status + `ApiResponse` chuẩn theo bảng mã lỗi tại §4 (`401 UNAUTHORIZED`; `403 FORBIDDEN` cho 3 role thực thi gọi ghi hoặc `Manager` ghi ngoài vùng `REGION_OUTSIDE_MANAGER_SCOPE`; `404 NOT_FOUND` khi ID không tồn tại hoặc đọc theo ID ngoài `UserGeographicScopes`; `409 RESOURCE_IN_ACTIVE_MISSION` / `DUPLICATE_LINE_CODE` / `DUPLICATE_TOWER_CODE` / `LINE_HAS_TOWERS`; `400 VALIDATION_ERROR` / `TOWER_LINE_REGION_MISMATCH` / `INVALID_TOWER_REORDER_LIST` / `INVALID_VOLTAGE_LEVEL`).

---

## 4. API / DB / SignalR / File Targets Contract

### 4.1. Target Files (cho pha `CODE`)
- `Services/OperationsService/`:
  - Domain: `Entities/TransmissionLine.cs` *(mới)*, `Entities/Span.cs` *(mới)*, `Entities/Tower.cs` *(sửa `PoleType → TowerType`, thêm `TransmissionLineId` nullable, `SequenceOrder`, `IsActive`)*.
  - Application: `Features/TransmissionLines/` *(mới)*, `Features/Spans/` *(mới)*, `Features/Towers/` *(sửa Commands, Queries, DTOs)*, `Features/Gis/Infrastructure/GisInfrastructureQuery.cs` *(sửa `PoleType → TowerType`, thêm `Lines`, `Spans`)*, `Features/Assessments/{AssessmentMappingExtensions.cs,DTOs/AssessmentDtos.cs}` *(đổi `PoleType → TowerType`)*.
  - Infrastructure: `Persistence/ApplicationDbContext.cs`, `Persistence/Configurations/UavPmsConfigurations.cs`, `Persistence/Configurations/ErdColumnLengths.cs`, `Persistence/DbConstraintErrors.cs`, `Authorization/GeographicAccessFilter.cs`, `Repositories/{TowerRepository.cs,GisRepository.cs,MissionRepository.cs,GenericRepository.cs,TransmissionLineRepository.cs,SpanRepository.cs}`, `Services/MaintenanceTicketService.cs` *(đổi `PoleType → TowerType`)*, `Migrations/<timestamp>_AddTransmissionLinesAndSpans.cs` *(chỉ `OperationsService`)*.
  - API: `Controllers/TransmissionLineController.cs` *(mới)*, `Controllers/SpanController.cs` *(mới)*, `Controllers/TowerController.cs` *(mở rộng)*, `Controllers/GisController.cs` *(mở rộng response)*.
- `Services/AIInspectionService/`:
  - **Chỉ đồng bộ mapping đọc** `Towers` (`Domain/Entities/Tower.cs`, `Infrastructure/Persistence/Configurations/UavPmsConfigurations.cs` đổi `PoleType → TowerType`); **KHÔNG** tạo migration.
- `Shared/UavPms.Shared.Contracts/`:
  - `Constants/ConflictErrorCodes.cs`: bổ sung `DUPLICATE_LINE_CODE`, `DUPLICATE_TOWER_CODE`, `LINE_HAS_TOWERS`.
- `UavPms.ApiGateway/`:
  - `ocelot.json` và `ocelot.Development.json`: bổ sung upstream/downstream route cho `/api/v{version}/lines`, `/api/v{version}/lines/{everything}`, `/api/v{version}/spans`, `/api/v{version}/spans/{everything}` trỏ sang `operationsservice` (`localhost:5102` trong Development).

### 4.2. Contract Check chống dư API (đối chiếu `docs/contracts/api-index.md`)

> Tất cả route mở rộng dưới đây đều là route chuẩn trong `docs/contracts/api-index.md`, **KHÔNG** thuộc cụm cảnh báo `W-01..W-12`. Không tạo route ghi trực tiếp cho `/spans` vì `Span` được sinh và đồng bộ tự động từ tuyến và cột.

| Loại | Method | Path (`/api/v1/...`) | Tham chiếu `api-index.md` | Mục đích & Tham số chính |
|---|---|---|---|---|
| Mới | `GET` | `/lines` | *chưa có* | Danh sách tuyến 110kV theo vùng (`page`, `pageSize`, `regionId`, `isActive`, `search`, `sortBy`, `sortOrder`; mặc định `CreatedAt DESC, Id DESC`) |
| Mới | `GET` | `/lines/{id}` | *chưa có* | Chi tiết tuyến + `towers[]` & `spans[]` luôn sắp `SequenceOrder ASC` (`includeInactive=false` mặc định; ngoài vùng trả `404 NOT_FOUND`) |
| Mới | `POST` | `/lines` | *chưa có* | Tạo tuyến 110kV mới (`SystemAdmin`, `Manager` trong vùng) |
| Mới | `PUT` | `/lines/{id}` | *chưa có* | Cập nhật tuyến (`name`, `lineCode`, `voltageKv`, `description`, `isActive`, `regionId`) |
| Mới | `DELETE` | `/lines/{id}` | *chưa có* | Xóa mềm tuyến (chặn `409 RESOURCE_IN_ACTIVE_MISSION`; còn cột `!IsDeleted` trả `409 LINE_HAS_TOWERS`) |
| Mới | `PUT` | `/lines/{id}/towers/reorder` | *chưa có* | Chỉnh thứ tự cột trên tuyến (`orderedTowerIds[]`), cập nhật/tắt (`IsActive=false`) `Spans` bị ảnh hưởng, chặn `409` nếu đụng mission mở |
| Mới | `GET` | `/spans` | *chưa có* | Danh sách khoảng cột theo vùng vẽ bản đồ (`page`, `pageSize`, `regionId`, `transmissionLineId`, `includeInactive=false`, `search`, `sortBy`, `sortOrder`; mặc định `CreatedAt DESC, Id DESC`) |
| Mới | `GET` | `/spans/{id}` | *chưa có* | Chi tiết 1 khoảng cột (bỏ lọc `Span.IsActive` để xem được cả lịch sử `isActive = false`; ngoài vùng trả `404 NOT_FOUND`) |
| Mở rộng | `GET` | `/towers` | Dòng 172 | Thêm `transmissionLineId`, `isActive`, `sortBy`, `sortOrder` (mặc định `CreatedAt DESC, Id DESC`); trả `towerType`, `transmissionLineId`, `sequenceOrder`, `isActive` |
| Mở rộng | `GET` | `/towers/{id}` | Dòng 175 | Trả `towerType`, `transmissionLineId`, `transmissionLineCode`, `sequenceOrder`, `isActive` (ngoài vùng trả `404 NOT_FOUND`) |
| Mở rộng | `GET` | `/towers/{id}/history` | Dòng 177 | Cập nhật `TowerDto` dùng `towerType` |
| Mở rộng | `POST` | `/towers` | Dòng 173 | Đổi `poleType → towerType`; bắt buộc `transmissionLineId`, `sequenceOrder`, `isActive`; sinh/cập nhật `Span` kề |
| Mở rộng | `PUT` | `/towers/{id}` | Dòng 176 | Đổi `poleType → towerType`; bắt buộc `transmissionLineId`; deactivate tắt `Span` kề (`IsActive=false`, không tự nối); bật lại cột (`false→true`) không tự nối; đổi tọa độ cập nhật `Geom` `Span` active kề |
| Mở rộng | `DELETE` | `/towers/{id}` | Dòng 174 | Giữ guard `409 RESOURCE_IN_ACTIVE_MISSION`; tắt `Span` kề (`IsActive = false`), không tự nối |
| Mở rộng | `POST` | `/towers/import` | Dòng 178 | CSV/Excel 7 cột (`TransmissionLineCode, TowerCode, Latitude, Longitude, TowerType, Address, SequenceOrder`), tự sinh `Spans` (`SpanCode = <LineCode>:<From>-<To>`, `LineString` SRID 4326) |
| Mở rộng | `POST` | `/towers/spatial-query` | Dòng 179 | Giữ spatial query; bổ sung lọc `TransmissionLineId` tùy chọn và trả thêm thông tin tuyến |
| Mở rộng | `GET` | `/gis/infrastructure` | Dòng 69 | Đổi `GisTowerDto.poleType → towerType` (+ `transmissionLineId`, `sequenceOrder`, `isActive`); bổ sung `lines[]` và `spans[]` (`IsActive == true`) |

### 4.3. DTO Changes Summary (`camelCase`)

- **`TransmissionLineDto`**: `id`, `regionId`, `regionName`, `lineCode`, `name`, `voltageKv`, `description`, `isActive`, `towerCount`, `activeSpanCount`, `createdAt`, `updatedAt`.
- **`TransmissionLineDetailDto`**: kế thừa các trường trên + `towers[]` (`TowerDto`, luôn sắp `SequenceOrder ASC`) + `spans[]` (`SpanDto`, luôn sắp `SequenceOrder ASC`, mặc định chỉ `isActive == true`, bỏ lọc khi `includeInactive=true`).
- **`CreateTransmissionLineRequest`**: `regionId` (Guid), `lineCode` (string), `name` (string), `voltageKv` (int = `110`), `description?` (string).
- **`UpdateTransmissionLineRequest`**: `regionId` (Guid), `lineCode` (string), `name` (string), `voltageKv` (int = `110`), `description?` (string), `isActive` (bool = `true`).
- **`ReorderLineTowersRequest`**: `orderedTowerIds` (`Guid[]`).
- **`ReorderLineTowersResponse`**: `lineId`, `updatedTowerCount`, `deactivatedSpanCount`, `createdSpanCount`, `unchangedSpanCount`, `towers[]`, `spans[]`.
- **`SpanDto`**: `id`, `transmissionLineId`, `transmissionLineCode`, `regionId`, `fromTowerId`, `fromTowerCode`, `toTowerId`, `toTowerCode`, `spanCode` (`<LineCode>:<FromTowerCode>-<ToTowerCode>`), `sequenceOrder`, `fromLatitude`, `fromLongitude`, `toLatitude`, `toLongitude`, `geometry` (GeoJSON `{ type: "LineString", coordinates: [[lng1, lat1], [lng2, lat2]] }`), `lengthMeters` (double), `isActive` (bool), `createdAt`, `updatedAt`.
- **`TowerDto` / `CreateTowerRequest` / `UpdateTowerRequest`**: đổi **`poleType` → `towerType`** (breaking contract `HANDOFF.md` `D-13`); DTO trả về có `transmissionLineId` (`Guid?` cho cột cũ chưa backfill, bắt buộc `Guid` trong `CreateTowerRequest`/`UpdateTowerRequest` V3), `transmissionLineCode`, `sequenceOrder`, `isActive`. Đồng bộ đổi `poleType → towerType` trên `GisTowerDto`, `AssessmentTowerDto` (`AssessmentDtos.cs`), và nested `Tower` DTO trong `MaintenanceTicketService.cs`.
- **`GisInfrastructureResponse`**: giữ `towers[]`, `anomalies[]`, `alerts[]`; bổ sung `lines[]` (`GisLineDto`: `id`, `regionId`, `lineCode`, `name`, `voltageKv`, `isActive`) và `spans[]` (`GisSpanDto`: `id`, `transmissionLineId`, `fromTowerId`, `toTowerId`, `spanCode`, `sequenceOrder`, `coordinates` `[[lng1,lat1],[lng2,lat2]]`, `lengthMeters`).

### 4.4. Database / Migration Impact (`OperationsService` Migration via GitHub Actions)

1. **Bảng mới `TransmissionLines`**:
   - `Id` (`uuid PK`), `RegionId` (`uuid NOT NULL FK → Regions`, `ON DELETE RESTRICT`), `LineCode` (`varchar(50) NOT NULL`), `Name` (`varchar(150) NOT NULL`), `VoltageKv` (`integer NOT NULL DEFAULT 110`), `Description` (`varchar(500) NULL`), `IsActive` (`boolean NOT NULL DEFAULT true`) + Audit columns (`BaseEntity`).
   - Indexes/Constraints: Partial unique `UX_TransmissionLines_LineCode (LineCode) WHERE NOT "IsDeleted"`; index `IX_TransmissionLines_RegionId`; CHECK `CK_TransmissionLines_VoltageKv ("VoltageKv" = 110)`.
2. **Sửa bảng `Towers`** *(theo `Q1 = C`: Expand & Contract)*:
   - Đổi tên cột **`PoleType` → `TowerType`** (`varchar(100) NULL`, giữ nguyên dữ liệu cũ qua `RenameColumn`).
   - Thêm `TransmissionLineId` (`uuid NULL FK → TransmissionLines`, `ON DELETE RESTRICT` — nullable ở đợt này để tương thích dữ liệu cũ; **KHÔNG** tạo tuyến legacy và **KHÔNG** tự sinh `Span` cho cột cũ), `SequenceOrder` (`integer NOT NULL DEFAULT 1`), `IsActive` (`boolean NOT NULL DEFAULT true`).
   - Gỡ unique index toàn cục cũ `IX_Towers_TowerCode`; thay bằng partial unique index **`UX_Towers_TransmissionLineId_TowerCode (TransmissionLineId, TowerCode) WHERE "TransmissionLineId" IS NOT NULL AND NOT "IsDeleted"`**.
   - Index hỗ trợ sắp xếp/truy vấn tuyến: `IX_Towers_TransmissionLineId_SequenceOrder (TransmissionLineId, SequenceOrder)`.
3. **Bảng mới `Spans`**:
   - `Id` (`uuid PK`), `TransmissionLineId` (`uuid NOT NULL FK → TransmissionLines`, `ON DELETE RESTRICT`), `FromTowerId` (`uuid NOT NULL FK → Towers`, `ON DELETE RESTRICT`), `ToTowerId` (`uuid NOT NULL FK → Towers`, `ON DELETE RESTRICT`), `SpanCode` (`varchar(100) NOT NULL`, format `<LineCode>:<FromTowerCode>-<ToTowerCode>`), `SequenceOrder` (`integer NOT NULL`), `Geom` (`geometry(LineString, 4326) NOT NULL`), `LengthMeters` (`double precision NOT NULL`), `IsActive` (`boolean NOT NULL DEFAULT true`) + Audit columns (`BaseEntity`).
   - Indexes/Constraints: GIST index `IX_Spans_Geom`; index `IX_Spans_TransmissionLineId_SequenceOrder`; index `IX_Spans_FromTowerId`, `IX_Spans_ToTowerId`; partial unique `UX_Spans_ActivePair (TransmissionLineId, FromTowerId, ToTowerId) WHERE "IsActive" = true AND NOT "IsDeleted"`; CHECK `CK_Spans_DistinctTowers ("FromTowerId" <> "ToTowerId")` và `CK_Spans_LengthMeters ("LengthMeters" >= 0)`.

### 4.5. RBAC Matrix & Mã lỗi chuẩn

| Endpoint (`/api/v1/...`) | `SystemAdmin` | `Manager` | `Inspector` | `Analyst` | `Technician` | Luật phạm vi vùng |
|---|:-:|:-:|:-:|:-:|:-:|:-:|
| `GET /lines`, `GET /lines/{id}` | ✓ *(toàn hệ thống)* | ✓ *(vùng trực tiếp)* | ✓ *(vùng trực tiếp)* | ✓ *(vùng trực tiếp)* | ✓ *(vùng trực tiếp)* | `GeographicAccessFilter.ApplyToTransmissionLines` (ngoài vùng khi GET `{id}` → `404`) |
| `POST /lines`, `PUT /lines/{id}`, `DELETE /lines/{id}`, `PUT /lines/{id}/towers/reorder` | ✓ *(toàn hệ thống)* | ✓ *(vùng trực tiếp)* | `403` | `403` | `403` | `RegionScope.IsGrantedAsync` (sai vùng → `403 REGION_OUTSIDE_MANAGER_SCOPE`) |
| `GET /spans`, `GET /spans/{id}` | ✓ *(toàn hệ thống)* | ✓ *(vùng trực tiếp)* | ✓ *(vùng trực tiếp)* | ✓ *(vùng trực tiếp)* | ✓ *(vùng trực tiếp)* | `GeographicAccessFilter.ApplyToSpans` (ngoài vùng khi GET `{id}` → `404`) |
| `GET /towers`, `GET /towers/{id}`, `GET /towers/{id}/history`, `POST /towers/spatial-query`, `GET /gis/infrastructure` | ✓ *(toàn hệ thống)* | ✓ *(vùng trực tiếp)* | ✓ *(vùng/mission/ticket)* | ✓ *(vùng/mission)* | ✓ *(vùng/mission/ticket)* | `GeographicAccessFilter.ApplyToTowers` (ngoài vùng khi GET `{id}` → `404`) |
| `POST /towers`, `PUT /towers/{id}`, `DELETE /towers/{id}`, `POST /towers/import` | ✓ *(toàn hệ thống)* | ✓ *(vùng trực tiếp)* | `403` | `403` | `403` | `RegionScope.IsGrantedAsync` (sai vùng → `403 REGION_OUTSIDE_MANAGER_SCOPE`) |

> **Bảng mã lỗi theo từng trường hợp** *(theo `docs/contracts/rbac-matrix.md` §1 R7 & `GlobalExceptionHandler.cs`: với `403`, JSON trả `errorCode = "FORBIDDEN"` và `message = "<MÃ_CỤ_THỂ>"`; với `400`/`409`, mã cụ thể nằm ở `errorCode`)*:

| HTTP Status | `errorCode` | `message` / Mã chi tiết | Điều kiện kích hoạt |
|---|---|---|---|
| `401` | `UNAUTHORIZED` | `UNAUTHORIZED` | Thiếu JWT, JWT hết hạn, hoặc chữ ký không hợp lệ |
| `403` | `FORBIDDEN` | *(ASP.NET `[Authorize]` default)* | `Inspector` / `Analyst` / `Technician` gọi endpoint ghi (`/lines` POST/PUT/DELETE, `/lines/{id}/towers/reorder`, `/towers` POST/PUT/DELETE, `/towers/import`) |
| `403` | `FORBIDDEN` | `REGION_OUTSIDE_MANAGER_SCOPE` | `Manager` tạo/sửa/xóa/reorder/import tuyến hoặc cột thuộc `RegionId` (kể cả vùng con của vùng được gán) không nằm trong `UserGeographicScopes` trực tiếp của mình |
| `404` | `NOT_FOUND` | `TransmissionLine` / `Span` / `Tower` / `Region` not found | ID không tồn tại, bản ghi đã `IsDeleted = true`, hoặc 4 role ngoài Admin đọc chi tiết theo ID (`GET /lines/{id}`, `GET /spans/{id}`, `GET /towers/{id}`, `GET /towers/{id}/history`) ngoài `UserGeographicScopes` (`Q3`) |
| `409` | `RESOURCE_IN_ACTIVE_MISSION` | `The tower/line is targeted by an unfinished mission.` | Reorder làm đổi vị trí/Span kề của cột, deactivate cột (`isActive = false`), xóa cột, hoặc tắt/xóa tuyến có cột nằm trong mission `Status NOT IN ('Completed', 'Cancelled')` |
| `409` | `DUPLICATE_LINE_CODE` | `LineCode '<code>' already exists.` | Tạo/cập nhật tuyến trùng `LineCode` (case-insensitive, `!IsDeleted`) |
| `409` | `DUPLICATE_TOWER_CODE` | `TowerCode '<code>' already exists in this transmission line.` | Tạo/cập nhật cột trùng `(TransmissionLineId, TowerCode)` trên cùng tuyến (`!IsDeleted`) |
| `409` | `LINE_HAS_TOWERS` | `Cannot change region or delete transmission line that still has towers.` | Đổi `RegionId` tuyến hoặc `DELETE /api/v1/lines/{id}` khi tuyến vẫn còn cột `!IsDeleted` (`Q4a`) |
| `400` | `VALIDATION_ERROR` | Chi tiết field lỗi | Thiếu `transmissionLineId` trên `POST`/`PUT /towers` V3, tọa độ ngoài WGS84 (`lat` ngoài `[-90,90]`, `lng` ngoài `[-180,180]`), `page < 1`, `pageSize` ngoài `1..100`, thiếu `lineCode`/`name`/`towerCode`, `sequenceOrder < 1` |
| `400` | `INVALID_VOLTAGE_LEVEL` | `Only 110kV transmission lines are supported.` | `VoltageKv != 110` |
| `400` | `TOWER_LINE_REGION_MISMATCH` | `Tower region must match transmission line region.` | `Tower.RegionId != TransmissionLine.RegionId` |
| `400` | `INVALID_TOWER_REORDER_LIST` | `orderedTowerIds must match all active towers of the line without duplicates.` | Danh sách `orderedTowerIds` rỗng, trùng ID, thiếu cột active của tuyến, hoặc chứa cột không thuộc tuyến / đã inactive |

### 4.6. OpenAPI / Handoff Sync
- **Pha `SPEC`**: KHÔNG sửa `docs/contracts/openapi.json` hay `docs/contracts/api-index.md`; chỉ cập nhật mô tả chi tiết dòng `D-13` trong `docs/contracts/HANDOFF.md`.
- **Pha `CODE`**: Chạy `./scripts/export-openapi.ps1 -GatewayBaseUrl http://localhost:5194` (khi có stack) → `node scripts/sync/generate-api-index.mjs` → cập nhật `docs/contracts/rbac-matrix.md` + `docs/contracts/HANDOFF.md` (`D-13`) + `docs/database/ERD_v2_2_TARGET_SCHEMA.md` trong cùng PR.

---

## 5. Out of Scope (Cấm AI tự ý thêm)

- **Siết `Towers.TransmissionLineId NOT NULL` ở đợt migration sau (`Q1 = C` Contract phase)**; không tạo tuyến legacy và không tự sinh `Span` cho dữ liệu cột cũ trong đợt này.
- Tầng Dự án (`InspectionProject`), chọn phạm vi Dự án và quy tắc giữ/nhả cột tại `Dispatch`, bảng snapshot `MissionSpans` → thuộc **`BE-REQ-202`**.
- Báo lỗi hiện trường, gắn `DetectedAnomalies` vào `Span` (`TargetAssetType`, `SpanId`, `AnomalyMedia`, mã `OTHER`) → thuộc **`BE-REQ-203`**.
- Phiếu bảo trì V3 (`BE-REQ-204`), Analyst độc lập AI & cắt frame video (`BE-REQ-205`), Báo cáo Snapshot bất biến (`BE-REQ-206`).
- Frontend `D:\UavPms_FEE` (cập nhật model Angular & bản đồ MapLibre chỉ làm sau khi BE xong pha `CODE` và xuất lại `openapi.json`).
- Lưới đa cấp điện áp ngoài 110kV, topology phân nhánh/mạch kép/trạm biến áp (`Substations`), sửa `IdentityService`, sửa `.github/workflows/**`, thêm `DroneHandover`/`MockAiWorker`/telemetry ghi DB.

---

## 6. Quyết định đã chốt (Human Owner — Q1–Q6, 2026-12-06)

| Mã | Nội dung đã chốt |
|---|---|
| `Q1 = C` | `Towers.TransmissionLineId` để `uuid NULL` ở DB đợt này; mọi `POST`/`PUT`/`import` V3 bắt buộc `transmissionLineId`; **KHÔNG** tạo tuyến legacy và **KHÔNG** tự sinh `Span` cho cột cũ; siết `NOT NULL` ở đợt migration sau (Out of Scope). |
| `Q2a` | Header CSV/Excel import: `TransmissionLineCode, TowerCode, Latitude, Longitude, TowerType, Address, SequenceOrder` (`SequenceOrder` tùy chọn; trống → đánh theo thứ tự dòng nối tiếp sau `Max(SequenceOrder)` hiện tại). |
| `Q2b` | **Đã duyệt** cập nhật có kiểm soát `TowerImportTests.cs` và `DeleteInUseGuardTests.cs` ở pha `RED`: chỉ đổi `PoleType → TowerType` và unique `(TransmissionLineId, TowerCode)`; giữ nguyên mọi assertion `409 RESOURCE_IN_ACTIVE_MISSION`; ghi lý do vào `.claude/locked-tests.txt`. |
| `Q3` | Đọc theo ID ngoài `UserGeographicScopes` (`GET /lines/{id}`, `GET /spans/{id}`, `GET /towers/{id}`) trả **`404 NOT_FOUND`** (giống `GetAccessibleByIdAsync`); `Manager` ghi sai vùng vẫn trả **`403 REGION_OUTSIDE_MANAGER_SCOPE`**. |
| `Q4a` | `DELETE /api/v1/lines/{id}` khi còn bất kỳ cột `!IsDeleted` nào → trả **`409 LINE_HAS_TOWERS`**. |
| `Q4b` | Bật lại cột (`isActive: false → true`) **KHÔNG** tự nối `Span`; dùng `PUT /api/v1/lines/{id}/towers/reorder` để nối lại. |
| `Q5a` | Quy ước `SpanCode = <LineCode>:<FromTowerCode>-<ToTowerCode>`. |
| `Q5b` | Mọi `Span` bị ngắt kết nối luôn chuyển `IsActive = false`, không xóa vật lý. |
| `Q6` | Danh sách phân trang mặc định `CreatedAt DESC, Id DESC`, thêm tham số tùy chọn `sortBy=sequenceOrder&sortOrder=asc`; mảng `towers[]`/`spans[]` trong `GET /lines/{id}` luôn `SequenceOrder ASC`. |

> Không còn câu hỏi mở nào; chờ Human Owner tự đổi `Status` sang `FROZEN` trước khi mở pha `RED`.
