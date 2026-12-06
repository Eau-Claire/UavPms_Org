---
name: dotnet-microservice-feature
description: Quy trình chuẩn thêm/sửa REST endpoint .NET 9 theo spec FROZEN - Shared.Contracts, CQRS Command/Query + Handler, Controller có ProducesResponseType, Ocelot route, tái sinh openapi.json và api-index.md. Dùng ở SDD_PHASE=CODE.
---

# .NET Microservice Feature (pha `CODE`)

Điều kiện: `spec.md` FROZEN, test RED đã khóa (Tier 1). Mục tiêu: test GREEN, diff nhỏ, dễ bảo vệ.

## Quy trình
1. **Tra contract**: `docs/contracts/api-index.md` (route đã có? thuộc `W-xx`?), `rbac-matrix.md`. Route trùng nhóm → mở rộng route cũ, không tạo mới.
2. **Shared.Contracts** (nếu DTO/Enum/hằng dùng >1 service): `Shared/UavPms.Shared.Contracts/`. Property `camelCase` mặc định, không `[JsonPropertyName("snake_case")]`.
3. **Application (CQRS)**: `Features/<Feature>/Commands|Queries/<Name>/` → `XxxCommand`, `XxxCommandHandler`, validator.
   - Guard clause: validate → kiểm quyền/vùng qua scope/policy có sẵn → xử lý → trả kết quả.
   - Lọc trong `IQueryable`; list `OrderByDescending`; phân trang `page`/`pageSize` 1-based.
   - Lỗi: `ForbiddenException("<MÃ>")`, lỗi nghiệp vụ mã `UPPER_SNAKE` ở `errorCode`.
4. **Controller**: `[Authorize(Roles = UserRoles.X)]`, trả `ApiResponse`, khai báo:
   ```csharp
   [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
   [ProducesResponseType(StatusCodes.Status400BadRequest)]
   [ProducesResponseType(StatusCodes.Status401Unauthorized)]
   [ProducesResponseType(StatusCodes.Status403Forbidden)]
   [ProducesResponseType(StatusCodes.Status404NotFound)]
   ```
5. **Ocelot** (`UavPms.ApiGateway/ocelot*.json`): chỉ khi path mới không khớp route `{everything}` sẵn có; giữ `AuthenticationOptions`.
6. **DB**: cần cột/bảng → dừng, nạp `be-schema-and-async` (chỉ OperationsService migration).
7. **Chạy test** đúng project tới GREEN; không sửa test đã khóa.
8. **Contract sync**: `./scripts/export-openapi.ps1 -GatewayBaseUrl http://localhost:5194 -OutputPath docs/contracts/openapi.json -ReplaceExisting` → `node scripts/sync/generate-api-index.mjs` → 1 dòng delta `docs/contracts/HANDOFF.md` (+ `rbac-matrix.md` nếu đổi role).
9. `dotnet build UavPms.sln -c Release` 1 lần chốt.

## Cấm
- Helper mới khi `Shared/` đã có; nested ternary; lồng `if` > 2 cấp; magic string/number.
- Sửa ngoài phạm vi `FR-xxx`; thêm route vào nhóm `W-xx`.

## Đầu ra
- Danh sách file sửa, kết quả test, diff `api-index.md`, và **Tóm tắt luồng để bảo vệ code** (5–8 dòng).
