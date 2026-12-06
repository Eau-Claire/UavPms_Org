# [BE-REQ-XXX] Tasks (Vertical Slice — Gate 5)

> Mỗi task map `FR-xxx`/`HC-xx` trong `spec.md` và test trong `acceptance.md`. Chỉ tick khi có bằng chứng chạy thật.

| # | Task | Map | Pha | File đích | Bằng chứng |
|---|---|---|---|---|---|
| T1 | Tra `docs/contracts/api-index.md` + `rbac-matrix.md`; xác nhận không trùng route / không thuộc `W-xx` | `HC-xx` | `SPEC` | — | dòng index được dùng |
| T2 | Viết test RED (happy + `400/401/403/404`), append `.claude/locked-tests.txt` | `FR-001` | `RED` | `Services/.../*Tests.cs` | output fail đúng lý do |
| T3 | DTO/Enum dùng chung (nếu cần) | `FR-001` | `CODE` | `Shared/UavPms.Shared.Contracts/...` | build xanh |
| T4 | Command/Query + Handler (CQRS) | `FR-001` | `CODE` | `Services/<Svc>/...Application/...` | test GREEN |
| T5 | Controller + `[ProducesResponseType]` 200/400/401/403/404; Ocelot route nếu cần | `FR-001` | `CODE` | `...API/Controllers/...`, `UavPms.ApiGateway/ocelot*.json` | test GREEN |
| T6 | Xuất `openapi.json` → `node scripts/sync/generate-api-index.mjs` → delta `HANDOFF.md` | — | `CODE` | `docs/contracts/` | `git diff docs/contracts/` |
| T7 | Cập nhật `specs/RTM.md` + "Tóm tắt luồng để bảo vệ code" | — | `SPEC` | `specs/RTM.md` | — |

## Gate cuối
- [ ] `dotnet build UavPms.sln -c Release` (1 lần chốt)
- [ ] `dotnet test` đúng project của slice — GREEN, không sửa test đã khóa
- [ ] `qa-contract-verifier` CONTRACT_PASS
- [ ] `pr-review-judge` PASS (phiên sạch)
