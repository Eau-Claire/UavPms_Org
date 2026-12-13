# Tasks — BE-REQ-230

1. SPEC: spec/acceptance FROZEN, RTM.
2. RED: `Be230ProjectMultiLineGate5Tests.cs` + sửa 6 file test khóa theo acceptance; ghi `locked-tests.txt`.
3. CODE:
   - Domain: `InspectionProjectLine`, `InspectionProject.Lines`; bỏ `TransmissionLineId`/`TransmissionLine`.
   - Persistence: cấu hình bảng nối; migration `ProjectMultipleLines` (backfill, bỏ FK tổ hợp + cột).
   - `ProjectLineTowerRules` (helper dùng chung) thay `OrderTowersOnProjectLineAsync` và `OrderTargetsOnLineAsync`.
   - `InspectionProjectService`: tạo/sửa/kích hoạt/DTO theo tập tuyến; `TransmissionLineRepository.HasProjectsAsync` đọc bảng nối.
   - Request/command/validator/DTO: `transmissionLineIds`, `transmissionLines[]`; `ConflictErrorCodes.ProjectLineLocked`.
4. VERIFY: build Release, test Ops unit + integration (CI), openapi/api-index/HANDOFF D-40, MASTER_SYSTEM_SPEC.
