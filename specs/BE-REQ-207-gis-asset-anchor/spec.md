# [BE-REQ-207] GIS Neo Lỗi Theo Tài Sản (`Tower` XOR `Span`) trên `GET /api/v1/gis/infrastructure` & Mở rộng `RegionDto`

- **Req ID**: `BE-REQ-207` *(bất biến, không tái sử dụng)*
- **Status**: `FROZEN (Approved by Human Owner 2026-12-07 — DUYỆT BE-REQ-207; Q1=Option B; giữ latitude/longitude = anchor; bổ sung FR-005 RegionDto)`
- **Risk Tier**: `Tier 1 (GIS + RBAC)`
- **Owner (BA/PO)**: `Human Owner`
- **Named Approver (Judge / Human Owner)**: `Independent Judge + Human Owner`
- **Human-Approval-Required Zones Touched**: `None` *(không chạm `IdentityService`, `.github/workflows/**`, hay EF Core migration)*

---

## 1. Problem & Goal (What & Why)

- **Hiện trạng**:
  - `GisAnomalyDto` và `GisAlertDto` (`Services/OperationsService/UavPms.OperationsService.Application/Features/Gis/Infrastructure/GisInfrastructureQuery.cs`) hiện chỉ có `towerId`, `towerCode` và `latitude`/`longitude` lấy từ `Tower.Geom` qua `a.Tower!.TowerCode` (`GisRepository.cs`).
  - `BE-REQ-203` đã phân biệt khuyết tật gắn tài sản `Tower` XOR `Span`, nhưng API bản đồ `GET /api/v1/gis/infrastructure` chưa trả thông tin tài sản `Span`, dẫn tới:
    1. Lỗi gắn `Span` (`TowerId == null`) bị bỏ qua hoặc tiềm ẩn rủi ro null dereference (`a.Tower!.TowerCode`).
    2. FE không thể vẽ lỗi/cảnh báo neo trên khoảng cột (`Span`) và không có số liệu để tô màu khoảng cột theo trạng thái lỗi đang mở.
  - GPS từ UAV dễ lệch nên bản đồ phải hiển thị lỗi neo theo **tài sản đã gán** (`Tower` hoặc điểm giữa `Span`), không trả GPS thô ra bản đồ để tránh FE vẽ lệch.
  - `RegionDto` (`GET /api/v1/regions`, `GET /api/v1/regions/{id}`) chưa trả `parentId` và `type` (`City`/`Province`/`Ward`) dù bảng `Regions` đã có sẵn hai cột này.
- **Mục tiêu đo được (phạm vi capstone)**:
  1. Chỉ **MỞ RỘNG** endpoint hiện hữu `GET /api/v1/gis/infrastructure` và `GET /api/v1/regions*` (`OperationsService`), **không** tạo route mới và **không** xóa/đổi tên bất kỳ field cũ nào.
  2. `GisAnomalyDto` và `GisAlertDto` hỗ trợ đầy đủ lỗi gắn `Tower` và lỗi gắn `Span`, trả thêm `targetAssetType`, `spanId`, `spanCode`, `transmissionLineId`, `anchorLatitude`, `anchorLongitude`; giữ `latitude`/`longitude` là tọa độ neo tài sản (không trả GPS thô); `towerCode = null` khi là `Span` (bỏ `a.Tower!`).
  3. `GisSpanDto` trả thêm `openAnomalyCount` (`int`) và `maxSeverity` (`double?`, thang 0–5 = `max(Category.SeverityWeight * 5)` của lỗi mở, `null` khi `openAnomalyCount == 0`) để FE tô màu khoảng cột.
  4. `RegionDto` (`GET /api/v1/regions` và `GET /api/v1/regions/{id}`) bổ sung additive `parentId` (`Guid?`) và `type` (`string`).
  5. Không snapping theo khoảng cách GPS–tuyến và không dùng thuật toán hình học phức tạp; chỉ neo đúng theo tài sản đã gán.

---

## 2. Hard Constraints (`HC-xx` — Bất biến, Vi phạm = Fail)

- **HC-01 (`C-01` Local-Only GIS)**: Không gọi dịch vụ bản đồ hoặc geocoding ngoài; neo tọa độ hiển thị hoàn toàn theo tài sản đã gán (`Tower.Geom` hoặc điểm giữa `Span.Geom` nội bộ trong PostGIS/NTS), không snapping GPS–tuyến.
- **HC-02 (`C-02` 5 Role & Geographic Scope)**: Giữ nguyên phân quyền 5 role (`UserRoles.AllAuthenticatedRoles`) và tái sử dụng nguyên trạng `GeographicAccessFilter` (`ApplyToTowers`, `ApplyToTransmissionLines`, `ApplyToSpans`, `ApplyToRegions`); `SystemAdmin` bỏ qua lọc vùng, 4 role còn lại chỉ thấy tài sản/lỗi/cảnh báo trong vùng/nhiệm vụ hợp lệ của mình.
- **HC-03 (`C-03` Zero Fake & Bảo mật)**: Zero Mock/Fake Data; không log tọa độ thô/JWT/PII; không sửa DB schema hay tạo EF migration.
- **HC-04 (`C-04` & `C-05` Hợp đồng API, Envelope & Backward Compatibility)**: Chỉ mở rộng `GET /api/v1/gis/infrastructure` và `RegionDto` (`GET /api/v1/regions*`); giữ nguyên toàn bộ field cũ; dùng 1 JSON envelope `ApiResponse` `camelCase`; khai báo đủ `[ProducesResponseType]` `200/400/401/403/404`; thời gian `UTC`; không trả `"N/A"`.
- **HC-05 (`C-06` & `C-07` Code tuyến tính & Locked TDD Gate 5)**: `if/return` đi thẳng tối đa 2 cấp; Tier 1 `RED → LOCK → GREEN`; xuất lại `docs/contracts/openapi.json`, chạy `node scripts/sync/generate-api-index.mjs`, và ghi `D-19` & `D-20` vào `docs/contracts/HANDOFF.md`.

---

## 3. Functional Requirements (Cú pháp EARS / GEARS)

- **FR-001 [Event — Mở rộng `GisAnomalyDto` & `GisAlertDto` neo theo `Tower` XOR `Span`]**:
  WHEN người dùng hợp lệ gọi `GET /api/v1/gis/infrastructure`, THE `OperationsService` (`GisRepository`) SHALL truy vấn cả bất thường gắn `Tower` (`TowerId != null`) và bất thường gắn `Span` (`SpanId != null`, với `SupersededById == null`) trong phạm vi được phép xem để trả về `anomalies[]` và `alerts[]` với các bổ sung sau (giữ nguyên toàn bộ field cũ):
  - Bổ sung vào cả `GisAnomalyDto` và `GisAlertDto`:
    - `targetAssetType`: `"Tower"` hoặc `"Span"`.
    - `spanId`: `Guid?` (`null` khi `Tower`).
    - `spanCode`: `string?` (`null` khi `Tower`).
    - `transmissionLineId`: `Guid?` (`Tower.TransmissionLineId` khi `Tower`, `Span.TransmissionLineId` khi `Span`).
    - `anchorLatitude`: `double` — nếu `Tower` thì lấy tọa độ cột (`Tower.Geom.Y`); nếu `Span` thì lấy điểm giữa khoảng cột (`ST_LineInterpolatePoint(Geom, 0.5)` trên PostgreSQL/PostGIS; tương đương toán học `LengthIndexedLine.ExtractPoint(Length * 0.5)` khi chạy InMemory unit test).
    - `anchorLongitude`: `double` — nếu `Tower` thì lấy tọa độ cột (`Tower.Geom.X`); nếu `Span` thì lấy kinh độ điểm giữa khoảng cột (`ST_LineInterpolatePoint(Geom, 0.5)`).
  - Bỏ truy cập cưỡng bức `a.Tower!`: `towerCode` chuyển sang `string?`, trả `null` khi lỗi gắn `Span`.
  - **Giữ nguyên nghĩa cũ của `latitude` và `longitude`** *(quyết định Human Owner)*: trả tọa độ neo của tài sản (`Tower.Geom` khi `Tower`; điểm giữa `Span` khi `Span`), **không** trả GPS thô (`DetectedAnomaly.Location`) ra bản đồ để tránh FE hiện tại vẽ lệch.
  - `alerts[]`: tiếp tục chỉ gồm các lỗi khẩn còn mở (`ValidationStatus` khác `Rejected` và khác `Resolved`, và thỏa `Category.IsEmergencyClass || Category.SeverityWeight >= DetectedAnomaly.EmergencySeverityWeight || Severity == "Emergency" || MaintenanceTickets.Any(Priority == Emergency)`) cho cả `Tower` lẫn `Span`.

- **FR-002 [Event — Thống kê lỗi mở trên `GisSpanDto`]**:
  WHEN người dùng hợp lệ gọi `GET /api/v1/gis/infrastructure`, THE `OperationsService` (`GisRepository`) SHALL bổ sung vào từng phần tử `GisSpanDto` thuộc `spans[]`:
  - `openAnomalyCount` (`int`): số lượng `DetectedAnomaly` gắn trực tiếp vào `Span` đó (`SpanId == span.Id`, `SupersededById == null`) có `ValidationStatus` khác `Rejected` và khác `Resolved`.
  - `maxSeverity` (`double?`, thang `0–5` — đã chốt `Q1 = Option B`): bằng `max(Category.SeverityWeight * 5)` trong các lỗi đang mở trên `Span` đó; trả `null` khi `openAnomalyCount == 0`.

- **FR-003 [State — Lọc vùng theo `GeographicAccessFilter`]**:
  WHILE người dùng có hoặc không có `UserGeographicScopes` (trừ `SystemAdmin`), WHEN gọi `GET /api/v1/gis/infrastructure` (có hoặc không truyền `administrativeAreaId`), THE `OperationsService` SHALL tiếp tục dùng nguyên trạng `GeographicAccessFilter.ApplyToTowers`, `ApplyToTransmissionLines`, `ApplyToSpans`, `ApplyToRegions` để lọc `towers[]`, `lines[]`, `spans[]`, `anomalies[]`, `alerts[]` ngay trong SQL (`IQueryable`), không viết lại luật scope; lỗi/cảnh báo/span ngoài vùng tuyệt đối không xuất hiện trong `anomalies[]`, `alerts[]`, hay `spans[].openAnomalyCount`.

- **FR-004 [Error — Xác thực, `404` & `[ProducesResponseType]`]**:
  IF request không có JWT hợp lệ hoặc `administrativeAreaId` không tồn tại / ngoài vùng được xem, THEN THE `OperationsService` (`GisController`) SHALL trả đúng `401 Unauthorized` hoặc `404 Not Found` chuẩn `ApiResponse` `camelCase`; action `GisController.Infrastructure` và `RegionController.{GetPaged,GetById}` khai báo đủ `[ProducesResponseType]` `200`, `400`, `401`, `403`, `404`.

- **FR-005 [Event — Mở rộng `RegionDto` trả `parentId` và `type` (`GET /api/v1/regions*`)]**:
  WHEN người dùng đã xác thực gọi `GET /api/v1/regions` hoặc `GET /api/v1/regions/{id}`, THE `OperationsService` SHALL bổ sung additive vào `RegionDto` hai field `parentId` (`Guid?`) và `type` (`string`, vd. `City` / `Province` / `Ward`) lấy từ thực thể `Region` (giữ nguyên toàn bộ các field cũ `id`, `code`, `name`, `regionName`, `description`, `isActive`, `createdAt`, `updatedAt`, `geomWkt`).

---

## 4. API / DB / SignalR / File Targets Contract

- **Target Files**:
  - `Services/OperationsService/UavPms.OperationsService.Application/Features/Gis/Infrastructure/GisInfrastructureQuery.cs`
  - `Services/OperationsService/UavPms.OperationsService.Infrastructure/Repositories/GisRepository.cs`
  - `Services/OperationsService/UavPms.OperationsService.API/Controllers/GisController.cs`
  - `Services/OperationsService/UavPms.OperationsService.Application/Features/Regions/DTOs/RegionDto.cs`
  - `Services/OperationsService/UavPms.OperationsService.API/Controllers/RegionController.cs`
  - `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be207GisAssetAnchorGate5Tests.cs`
  - `docs/contracts/openapi.json`, `docs/contracts/api-index.md`, `docs/contracts/HANDOFF.md` (`D-19`, `D-20`), `specs/RTM.md`
- **Database / Migration Impact**: `None` *(cột `TargetAssetType`, `SpanId`, `Severity`, `Spans.Geom`, `Regions.ParentId`, `Regions.Type` đã có sẵn)*.
- **RBAC Matrix & Contract check**:
  - Mở rộng route hiện hữu `GET /api/v1/gis/infrastructure` (dòng 72) và `GET /api/v1/regions` / `GET /api/v1/regions/{id}` (dòng 167/170 `docs/contracts/api-index.md`). Không tạo route mới, không chạm `W-xx`.
  - Allowed roles: `UserRoles.AllAuthenticatedRoles` (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`) theo `docs/contracts/rbac-matrix.md`.
- **OpenAPI / Handoff Sync**:
  - Xuất `docs/contracts/openapi.json` → chạy `node scripts/sync/generate-api-index.mjs` → ghi `D-19` và `D-20` vào `docs/contracts/HANDOFF.md`.

---

## 5. Quyết định đã chốt (`Human Owner 2026-12-07`)

1. **`Q1 = Option B`**: `GisSpanDto.maxSeverity` có kiểu `double?` = `max(Category.SeverityWeight * 5)` của lỗi mở, `null` khi `openAnomalyCount == 0` (khớp thang `0–5` của `GisAnomalyDto.severity` mà FE-REQ-206 đang dùng).
2. **`latitude` / `longitude` trên `GisAnomalyDto` & `GisAlertDto`**: Giữ nguyên nghĩa neo theo tài sản (`Tower.Geom` cho `Tower`; điểm giữa `Span` cho `Span`), **không** trả GPS thô.
3. **Bổ sung `FR-005`**: `RegionDto` (`GET /regions`, `GET /regions/{id}`) thêm additive `parentId` và `type`.

---

## 6. Out of Scope (Cấm AI tự ý thêm)

- Không snapping tọa độ GPS thô theo khoảng cách lên tuyến dây, không bổ sung thuật toán hình học phức tạp.
- Không thêm route GIS/Region mới, không xóa/đổi tên field cũ.
- Không sửa schema DB, không tạo EF migration mới, không sửa luật scope trong `GeographicAccessFilter`.
