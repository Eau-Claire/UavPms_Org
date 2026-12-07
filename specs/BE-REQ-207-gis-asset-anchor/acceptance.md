# [BE-REQ-207] Agreed Acceptance Test List (Gate 5 — Locked TDD)

> **Gate 5 Rule**: Danh sách test này được chốt trước khi Coding Agent sửa mã nguồn `Services/`. Gate 5 chạy in-process (`WebApplicationFactory` + JWT + PostgreSQL/PostGIS thật cô lập), `$env:CI="true"`.

- **Status**: `FROZEN`
- **Approved By (QA/PO/Human Owner)**: `Human Owner (DUYỆT BE-REQ-207)`
- **Approved Date**: `2026-12-07`

---

## 0. Quy trình Khóa Test Chống Gian Lận (`RED → LOCK → GREEN`)

1. **Pha `RED`**: Viết test thất bại (RED) ánh xạ 1–1 tới `FR-001..FR-004` & `HC-01..HC-05` trong:
   - Gate 5 Integration tests (`OperationsService`): `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be207GisAssetAnchorGate5Tests.cs` (`WebApplicationFactory` + `PostgresFixture` PostGIS thật).
2. **Xác nhận RED**: Chạy `dotnet test` thấy FAIL đúng lý do (thiếu field `targetAssetType`/`spanId`/`anchorLatitude`/`openAnomalyCount` hoặc thiếu dữ liệu Span), không phải lỗi hạ tầng.
3. **Khóa File Test**: Append `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be207GisAssetAnchorGate5Tests.cs` vào `.claude/locked-tests.txt` và commit `test(BE-REQ-207): lock red tests`.
4. **Pha `CODE`**: Chỉ sửa mã nguồn tới khi GREEN; cấm sửa test đã khóa ở bước TEST.

---

## 1. Bảng Ánh xạ `FR-xxx` / `HC-xx` ↔ Test Case (Given-When-Then)

| Mã Spec | Kịch bản Gherkin (Given / When / Then) | Loại Test & Project Đích | Trạng thái |
|---|---|---|---|
| `FR-001` | **Given** 1 lỗi gắn `Tower` (có `Location` GPS lệch xa cột) và 1 lỗi gắn `Span` (thuộc cùng vùng của user, có cả case khẩn cấp) **When** gọi `GET /api/v1/gis/infrastructure` **Then** `anomalies[]` trả đủ cả 2 lỗi với `targetAssetType` (`"Tower"` / `"Span"`), `towerCode` (`null` với Span), `spanId`/`spanCode`/`transmissionLineId` đúng, `anchorLatitude`/`anchorLongitude` và `latitude`/`longitude` đều neo đúng tọa độ cột và điểm giữa `ST_LineInterpolatePoint(Geom, 0.5)` của khoảng cột (không trả GPS thô), và `alerts[]` trả đủ cảnh báo mở cho cả `Tower` lẫn `Span` | `Integration` (`OperationsService.IntegrationTests/Be207GisAssetAnchorGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-002` | **Given** một `Span` trong vùng có lỗi `InReview`/`Confirmed` và các lỗi đã `Rejected`/`Resolved` (hoặc superseded) **When** gọi `GET /api/v1/gis/infrastructure` **Then** `spans[]` trả `openAnomalyCount` chỉ đếm lỗi mở (bỏ qua `Rejected`/`Resolved`/superseded) và `maxSeverity` (`double?` = `max(Category.SeverityWeight * 5)`, `null` khi `openAnomalyCount == 0`) | `Integration` (`OperationsService.IntegrationTests/Be207GisAssetAnchorGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-003` & `HC-02` | **Given** lỗi gắn `Tower` và lỗi gắn `Span` nằm ở vùng khác ngoài `UserGeographicScopes` của user (Manager/Inspector/Analyst/Technician) **When** gọi `GET /api/v1/gis/infrastructure` **Then** lỗi, cảnh báo và span ngoài vùng không xuất hiện trong `anomalies[]`, `alerts[]`, `spans[]` | `Integration` (`OperationsService.IntegrationTests/Be207GisAssetAnchorGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-004` & `HC-04` | **Given** request không có JWT hoặc `administrativeAreaId` ngoài vùng/không tồn tại **When** gọi `GET /api/v1/gis/infrastructure` **Then** trả `401 Unauthorized` (khi không token) hoặc `404 Not Found` chuẩn `ApiResponse` `camelCase`; `GisController.Infrastructure` và `RegionController.{GetPaged,GetById}` khai báo đủ `[ProducesResponseType]` `200/400/401/403/404` | `Integration` (`OperationsService.IntegrationTests/Be207GisAssetAnchorGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-005` | **Given** vùng cha (`Province`, `ParentId = null`) và vùng con (`Ward`, `ParentId = parent.Id`) **When** gọi `GET /api/v1/regions` và `GET /api/v1/regions/{id}` **Then** `RegionDto` trả additive `parentId` và `type` đúng bên cạnh các field cũ | `Integration` (`OperationsService.IntegrationTests/Be207GisAssetAnchorGate5Tests.cs`) | `[ ] RED -> GREEN` |

```gherkin
Feature: GIS Asset Anchor & Region Hierarchy (BE-REQ-207)

  Scenario: Tower and Span anomalies anchored to assigned assets in user scope
    Given an authenticated user scoped to Region A containing Tower T1 and Span S1
    And an active anomaly attached to T1 with raw GPS coordinates stored in Location
    And an active emergency anomaly attached to S1
    When the user requests GET /api/v1/gis/infrastructure
    Then the response status is 200 OK with camelCase ApiResponse envelope
    And anomalies includes T1 with targetAssetType "Tower" and both anchor and latitude/longitude equal to T1 geometry
    And anomalies includes S1 with targetAssetType "Span", towerCode null, and both anchor and latitude/longitude equal to ST_LineInterpolatePoint(S1.Geom, 0.5)
    And alerts includes the open emergency anomaly on S1
    And spans reports openAnomalyCount and maxSeverity (max SeverityWeight * 5, null when 0) excluding Rejected and Resolved anomalies
```

---

## 2. Security, RBAC, Scope & No-Mock Gates

- [ ] Request không có JWT trả `401 Unauthorized`.
- [ ] Lỗi `Tower` và `Span` ngoài `UserGeographicScopes` không lộ qua `anomalies[]`, `alerts[]`, hay `spans[]`.
- [ ] Không tạo route mới, không dùng dữ liệu giả/mock ngoài PostGIS test container thật, không rò secret/tọa độ thô vào log.

---

## 3. Verification Commands (`$env:CI="true"`)

- Targeted GIS Tests: `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj --filter "FullyQualifiedName~Gis"`
- Targeted Gate 5 Integration: `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj --filter "FullyQualifiedName~Be207"`
- Full Gate (1 lần chốt cuối slice): `$env:CI="true"; dotnet build UavPms.sln -c Release --no-restore; dotnet test UavPms.sln -c Release --no-build`
