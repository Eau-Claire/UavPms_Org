# [BE-REQ-210] Agreed Acceptance Test List (Gate 5 — Locked TDD)

> **Gate 5 Rule**: Danh sách test này được chốt trước khi sửa code `Services/`. Test Integration chạy in-process (`WebApplicationFactory<Program>` + JWT/PostgreSQL thật cô lập), không phụ thuộc URL server chạy sẵn.

- **Approved By (QA/PO/Human Owner)**: `Human Owner`
- **Approved Date**: `2026-12-07` *(Q1 = Option A)*

---

## 0. Quy trình Khóa Test Chống Gian Lận (`RED → LOCK → GREEN`)

1. **Pha `TEST` (`RED`)**: Viết unit + Gate 5 integration test map 1–1 tới `FR-001..FR-005` / `HC-01..HC-04`, chạy chứng minh FAIL đúng lý do logic/thiếu field (không phải lỗi compile).
2. **Khóa File Test**: Ghi đường dẫn tương đối các file test mới vào `.claude/locked-tests.txt` và commit riêng bước TEST trước khi vào CODE.
3. **Pha `CODE`**: Chỉ sửa `Shared/`, `Services/` để test chuyển GREEN; cấm sửa assertion của file đã khóa.

---

## 1. Bảng Ánh xạ `FR-xxx` / `HC-xx` ↔ Test Case (Given-When-Then)

| Mã Spec | Kịch bản Gherkin (Given / When / Then) | Loại Test & Project Đích | Trạng thái |
|---|---|---|---|
| `FR-001` | **Given** lỗi AI có `IsEmergencyClass=false, SeverityWeight=5.0`, lỗi AI có `IsEmergencyClass=true, SeverityWeight=0.2`, lỗi `OTHER`/thủ công chọn `Severity="Emergency"` (`IsEmergencyClass=false`) và `Severity="Normal"` (`IsEmergencyClass=true`), **When** gọi hàm dùng chung `AnomalySeverityRules.IsEmergency` (và `DetectedAnomaly.IsEmergencySeverity`), **Then** trả `false`, `true`, `true`, `false` đúng thứ tự ưu tiên (`overrideSeverity` → `storedSeverity` → `IsEmergencyClass`), không dùng `SeverityWeight >= 4` | `Unit` (`AIInspectionService.Tests` + `OperationsService.Tests`: `Be210EmergencyByCategoryUnitTests.cs`) | `[ ] RED -> GREEN` |
| `FR-002` | **Given** callback AI nhận danh mục `IsEmergencyClass=false` nhưng gRPC trả `Severity="Critical"` & `RequiresImmediateAlert=true` (và ca ngược lại `IsEmergencyClass=true` + gRPC điểm thấp/`Low`), **When** chạy `ProcessAiAnalysisResultCommandHandler`, **Then** ca 1 cho `AiDetectionCompletedEvent.IsEmergencyClass == false`, `Severity == "Normal"` (nhưng `AnalystNotes` vẫn có ghi chú chấm gRPC); ca 2 cho `IsEmergencyClass == true`, `Severity == "Emergency"` | `Unit` (`AIInspectionService.Tests`: `Be210EmergencyByCategoryUnitTests.cs`) | `[ ] RED -> GREEN` |
| `FR-003` | **Given** duyệt lỗi AI (`ReviewMissionAiDetectionCommandHandler`, `MissionLifecycleService.ReviewDetectionAsync`), tạo lỗi thủ công (`CreateManualAnomalyCommand`), đọc danh sách/chi tiết (`AnomaliesController`, `GetFieldReportsQuery`, `MissionLifecycleService.GetMissionDetectionsAsync`), và `DeadlineReminderJob`, **When** thực thi với tổ hợp `IsEmergencyClass` / `SeverityWeight` / `Severity` `OTHER`, **Then** Priority, SLA (`Maintenance:EmergencySlaDays`/`StandardSlaDays`), `isEmergency`, thông báo/nhắc hạn đều khớp 100% `FR-001`; `BoundingBoxCalculations.IsEmergencyClass` không còn tồn tại | `Unit` & `Integration` (`AIInspectionService.Tests` + `OperationsService.Tests` + `OperationsService.IntegrationTests`) | `[ ] RED -> GREEN` |
| `FR-004` | **Given** dữ liệu thật trên PostgreSQL/PostGIS gồm 3 lỗi mở: (1) AI `IsEmergencyClass=false, SeverityWeight=5.0`, (2) AI `IsEmergencyClass=true, SeverityWeight=0.2`, (3) `OTHER` có `Severity="Emergency"` (`IsEmergencyClass=false`), **When** user hợp lệ gọi `GET /api/v1/gis/infrastructure`, **Then** `GisAnomalyDto` và `GisAlertDto` có additive `isEmergency` (`bool`) lần lượt `false`, `true`, `true`; `alerts[]` chỉ chứa lỗi có `isEmergency=true`; giữ nguyên toàn bộ field cũ (`severity`, `maxSeverity`, `anchorLatitude`, `anchorLongitude`, ...) | `Integration` (`OperationsService.IntegrationTests`: `Be210EmergencyByCategoryGate5Tests.cs`) | `[ ] RED -> GREEN` |
| `FR-005` / `HC-01` | **Given** request không JWT, user sai vùng/role gọi `GET /api/v1/gis/infrastructure?administrativeAreaId=<ngoài vùng>`, hoặc Analyst sai vùng/Inspector gọi endpoint duyệt/báo lỗi, **When** gửi request HTTP, **Then** trả đúng `401 Unauthorized`, `404 Not Found` hoặc `403 Forbidden` chuẩn `ApiResponse` `camelCase`; `SystemAdmin` đọc được đầy đủ không cần scope | `Integration` (`OperationsService.IntegrationTests`: `Be210EmergencyByCategoryGate5Tests.cs`) | `[ ] RED -> GREEN` |

```gherkin
Feature: Xác định mức lỗi Emergency/Normal duy nhất theo DefectCategory.IsEmergencyClass (BE-REQ-210)

  Scenario: Danh mục IsEmergencyClass=false nhưng gRPC trả Critical phải là Normal
    Given danh mục AI có IsEmergencyClass = false và gRPC trả Severity = "Critical", RequiresImmediateAlert = true
    When ProcessAiAnalysisResultCommandHandler xử lý callback
    Then AiDetectionCompletedEvent.IsEmergencyClass là false và Severity là "Normal"
    And AnalystNotes vẫn lưu thông tin đánh giá từ gRPC

  Scenario: Danh mục IsEmergencyClass=true và điểm thấp vẫn phải là Emergency
    Given danh mục AI có IsEmergencyClass = true, SeverityWeight = 0.2 và gRPC trả Severity = "Low"
    When gọi GET /api/v1/gis/infrastructure hoặc duyệt sinh phiếu bảo trì
    Then isEmergency là true, Priority là Emergency và SLA dùng Maintenance:EmergencySlaDays

  Scenario: Lỗi OTHER chọn Emergency thì là Emergency và GIS trả isEmergency = true
    Given báo lỗi hiện trường / thủ công mã OTHER (IsEmergencyClass = false) với Severity = "Emergency"
    When gọi GET /api/v1/gis/infrastructure và GET /api/v1/field-reports
    Then isEmergency trên GisAnomalyDto/GisAlertDto là true và Severity là "Emergency"
```

---

## 2. Security, RBAC, Scope & No-Mock Gates

- [ ] Request thiếu JWT nhận `401`; sai role hoặc ngoài vùng nhận `403`/`404` đúng theo `docs/contracts/rbac-matrix.md`.
- [ ] `SystemAdmin` bỏ qua lọc `UserGeographicScopes`.
- [ ] Zero Mock/Fake Data; không log JWT/PII/tọa độ thô; không tạo migration; không sửa dữ liệu cũ.

---

## 3. Data Integrity & Backward Compatibility

- [ ] `GisAnomalyDto` và `GisAlertDto` giữ nguyên 100% field cũ (`severity`, `maxSeverity`, `targetAssetType`, `spanId`, `anchorLatitude`, `anchorLongitude`, ...).
- [ ] Không nhân bản hàm suy mức khẩn cấp ngoài `AnomalySeverityRules.IsEmergency` ở `Shared/UavPms.Shared.Contracts`.
- [ ] Xóa hẳn dead code `BoundingBoxCalculations.IsEmergencyClass`.

---

## 4. Verification Command (In-Process CI Safe)

- [ ] Targeted Unit + Gate 5:
  - `dotnet test Services/AIInspectionService/UavPms.AIInspectionService.Tests/UavPms.AIInspectionService.Tests.csproj --filter "FullyQualifiedName~Be210"`
  - `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj --filter "FullyQualifiedName~Be210"`
- [ ] Final Gate (1 lần chốt):
  - `dotnet build UavPms.sln -c Release --no-restore`
  - `$env:CI="true"; dotnet test UavPms.sln -c Release --no-build`
- [ ] Contract Sync:
  - Xuất lại `docs/contracts/openapi.json` qua Gateway (format 2-space)
  - `node scripts/sync/generate-api-index.mjs`
  - Cập nhật 1 dòng `D-24` vào `docs/contracts/HANDOFF.md`
