# Tasks — BE-REQ-226

1. **SPEC** — spec/acceptance DRAFT → Human Owner duyệt FR, danh sách FR bị thay thế và test khóa → FROZEN.
2. **RED** — viết `Be226ProjectLineScopeGate5Tests.cs`, `Be226ContiguousTowerRuleUnitTests.cs`; sửa hẹp 7 file khóa theo acceptance; chạy xác nhận fail đúng lý do; thêm vào `.claude/locked-tests.txt` kèm ghi chú duyệt.
3. **CODE**
   - Domain: `InspectionProject.TransmissionLineId` + navigation; xóa `InspectionProjectTower`, `MissionSpan`, `DroneTelemetry` cùng navigation trong `Mission`, `Uav`, `Tower`, `InspectionProject`.
   - Application: `ProjectRules` thêm kiểm "cùng tuyến + liền nhau" dùng chung MF01/nhiệm vụ, bỏ `SelectAdjacentActiveSpans`; DTO dự án/nhiệm vụ theo contract; mã lỗi vào hằng dùng chung.
   - Infrastructure: `InspectionProjectService` (create/update/activate/progress, bỏ UpdateTowers/makeup), `PreMissionAssessmentService` (ràng buộc dự án theo tuyến, bỏ nhánh vùng con, bỏ snapshot span), `MissionLifecycleService.UpdateTargets`, `GeographicAccessFilter` (span theo mục tiêu), cấu hình EF, migration `ProjectLineScopeAndCleanup` (backfill trước khi drop).
   - API: `InspectionProjectController` gỡ 2 action; Ocelot gỡ route nếu khai báo riêng.
4. **VERIFY** — test mục tiêu, Release build, full test 1 lần; export OpenAPI + api-index + HANDOFF D-33; rbac-matrix, ERD, MASTER_SYSTEM_SPEC; tóm tắt luồng; JUDGE độc lập.
5. **Migration production** — script idempotent, backup, hỏi Human Owner, apply, rerun deploy.
