# [BE-REQ-210] Tasks (Vertical Slice — Gate 5)

> Mỗi task map `FR-xxx`/`HC-xx` trong `spec.md` và test trong `acceptance.md`. Chỉ tick khi có bằng chứng chạy thật.

| # | Task | Map | Pha | File đích | Bằng chứng |
|---|---|---|---|---|---|
| T1 | Tra `docs/contracts/api-index.md`, `rbac-matrix.md`, `HANDOFF.md`; xác nhận mở rộng additive `GET /api/v1/gis/infrastructure` (dòng 72), không trùng route / không thuộc `W-xx` | `HC-01`, `HC-03` | `PLAN` | `specs/BE-REQ-210-emergency-by-category/*`, `specs/RTM.md` | Spec `DRAFT` + dòng `api-index.md` L72 |
| T2 | Viết test RED map 1–1 FR-001..005 (ca `IsEmergencyClass=false` + gRPC `Critical` → `Normal`; `IsEmergencyClass=true` + điểm thấp → `Emergency`; `OTHER` chọn `Emergency` → `Emergency`; GIS `isEmergency` + `401/403/404`), chạy xác nhận fail đúng lý do rồi append `.claude/locked-tests.txt` & commit riêng | `FR-001..005`, `HC-04` | `TEST` | `Be210EmergencyByCategoryUnitTests.cs`, `Be210EmergencyByCategoryGate5Tests.cs`, `.claude/locked-tests.txt` | Output RED fail đúng lý do |
| T3 | Tạo hàm domain dùng chung `AnomalySeverityRules.IsEmergency(...)` trong `Shared/UavPms.Shared.Contracts` | `FR-001`, `HC-04` | `CODE` | `Shared/UavPms.Shared.Contracts/Constants/AnomalySeverityRules.cs` | Build `Shared.Contracts` xanh |
| T4 | Cập nhật `AIInspectionService` (Domain `DetectedAnomaly`, xóa `BoundingBoxCalculations.IsEmergencyClass`, `ProcessAiAnalysisResultCommandHandler`, `ReviewMissionAiDetectionCommandHandler`, `MissionAiDetectionMapper`, `CreateManualAnomalyCommand`, `CreateFieldReportCommand`, `GetFieldReportsQuery`, `AnomaliesController`) dùng chung `FR-001` | `FR-001..003`, `HC-04` | `CODE` | `Services/AIInspectionService/...` | Unit/Integration `AIInspectionService` GREEN |
| T5 | Cập nhật `OperationsService` (Domain `DetectedAnomaly`, `GisInfrastructureQuery` + `GisRepository` thêm additive `isEmergency`, `DeadlineReminderJob`, `MissionLifecycleService`) dùng chung `FR-001` | `FR-001`, `FR-003..005` | `CODE` | `Services/OperationsService/...` | Unit/Gate 5 `OperationsService` GREEN |
| T6 | Xuất lại `docs/contracts/openapi.json` qua Gateway (format 2-space) → chạy `node scripts/sync/generate-api-index.mjs` → ghi 1 dòng `D-24` vào `docs/contracts/HANDOFF.md` | `HC-03`, `HC-04` | `VERIFY` | `docs/contracts/{openapi.json,api-index.md,HANDOFF.md}` | `git diff docs/contracts/` |
| T7 | Build Release + chạy full gate `CI=true dotnet test UavPms.sln -c Release --no-build`, cập nhật `specs/RTM.md` (`code-verified`), commit local (không push) & viết Tóm tắt luồng | `HC-04` | `VERIFY` | `specs/RTM.md`, git local commit | Full test GREEN (`CI=true`) |

## Gate cuối
- [ ] `dotnet build UavPms.sln -c Release --no-restore` (1 lần chốt)
- [ ] `$env:CI="true"; dotnet test UavPms.sln -c Release --no-build` — toàn bộ xanh (PostgreSQL thật chạy qua Docker/Testcontainers), không sửa assertion test đã khóa
- [ ] Xuất lại `docs/contracts/openapi.json` (format 2-space) + `node scripts/sync/generate-api-index.mjs` + 1 dòng `HANDOFF.md`
- [ ] Commit local (không push) và bàn giao cho phiên `JUDGE`
