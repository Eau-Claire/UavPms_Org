# [BE-REQ-202] Tasks (Vertical Slice — Gate 5)

> Mỗi task map `FR-xxx`/`HC-xx` trong `spec.md` và test trong `acceptance.md`. Chỉ tick khi có bằng chứng chạy thật.

| # | Task | Map | Pha | File đích | Bằng chứng |
|---|---|---|---|---|---|
| T1 | Tra `docs/contracts/api-index.md` + `rbac-matrix.md`; chốt `spec.md`, `acceptance.md`, `tasks.md` kèm câu hỏi mở `Q1–Q3` (`Status: DRAFT`), cập nhật `specs/RTM.md` & `docs/contracts/HANDOFF.md` (`D-14`); chờ Human Owner trả lời & gõ `DUYỆT BE-REQ-202` | `HC-01..05` | `PLAN` | `specs/BE-REQ-202-inspection-project/*`, `specs/RTM.md`, `docs/contracts/HANDOFF.md` | `git status --short` + khối `🟡 CHỜ DUYỆT` |
| T2 | Sau `DUYỆT`: đổi spec `FROZEN` + commit spec; viết test RED (`Be202InspectionProjectGate5Tests.cs` + `Be202ProjectRulesUnitTests.cs`) map 1–1 `FR-001..FR-010` & `HC-01..HC-05` (và cập nhật fixture nếu `Q2=A` được duyệt); xác nhận fail đúng lý do, ghi `.claude/locked-tests.txt`, commit `test(BE-REQ-202): lock red tests` | `FR-001..010`, `HC-01..05` | `TEST` | `Services/OperationsService/...Tests/`, `.claude/locked-tests.txt` | output `dotnet test` RED |
| T3 | Domain + EF Config + Migration duy nhất tại `OperationsService`: `InspectionProjectStatus`, `InspectionProject`, `InspectionProjectTower`, `MissionSpan`, thêm `ProjectId` (nullable) vào `PreMissionAssessment` & `Mission`; `ConflictErrorCodes` trong `Shared.Contracts` | `FR-001..008`, `HC-03` | `CODE` | `Services/OperationsService/Domain/`, `Infrastructure/Persistence/`, `Migrations/`, `Shared/UavPms.Shared.Contracts/` | `dotnet build` xanh |
| T4 | Application CQRS & DTOs: `Features/Projects/` (Create/Update/UpdateTowers/Activate/Complete/Cancel, List/GetById/GetMakeupTowers), mở rộng `AssessmentDtos` & `MissionDto` (`projectId`, `projectCode`, `projectName`, `spans[]`) | `FR-001..010`, `HC-04` | `CODE` | `Services/OperationsService/Application/` | unit tests GREEN |
| T5 | Services & Scope: `GeographicAccessFilter.ApplyToProjects`, ràng buộc MF01/Mission thuộc Project `Active` + khung ngày + phạm vi cột, giữ/nhả cột tại `Dispatch` + snapshot `MissionSpans`, đồng bộ tiến độ & `Skipped` bay bù, khóa `ConfirmAssetsAsync` theo `Q3` | `FR-004..009`, `HC-02` | `CODE` | `Services/OperationsService/Infrastructure/` | Gate 5 test GREEN |
| T6 | Controllers (`InspectionProjectController` `/projects*` với đủ `[ProducesResponseType]`, cập nhật `PreMissionAssessmentV2Controller`, `MissionController`) & route `/projects*` trong Ocelot Gateway (`ocelot.json`, `ocelot.Development.json`) | `FR-001..010`, `HC-04` | `CODE` | `Services/OperationsService/API/Controllers/`, `UavPms.ApiGateway/ocelot*.json` | Gate 5 test GREEN |
| T7 | Chạy `dotnet build UavPms.sln -c Release` + full `dotnet test UavPms.sln -c Release`; xuất lại `openapi.json` → `node scripts/sync/generate-api-index.mjs`; cập nhật `docs/contracts/{rbac-matrix.md,HANDOFF.md}` (`D-14`) & `docs/database/ERD_v2_2_TARGET_SCHEMA.md` | `HC-04`, `HC-05` | `VERIFY` | `docs/contracts/`, `docs/database/`, `specs/RTM.md` | full test GREEN + diff docs |
| T8 | Đóng BUILD bằng `⏸ XONG BUILD — BE-REQ-202` (không commit code) để mở conversation mới cho `pr-review-judge` + `qa-contract-verifier` | `HC-05` | `JUDGE` | — | `PASS` |

## Gate cuối (sau pha `CODE`)
- [ ] `dotnet build UavPms.sln -c Release --no-restore` (1 lần chốt)
- [ ] `dotnet test UavPms.sln -c Release --no-build` — GREEN, không sửa test đã khóa
- [ ] `qa-contract-verifier` `CONTRACT_PASS`
- [ ] `pr-review-judge` `PASS` (phiên sạch)
