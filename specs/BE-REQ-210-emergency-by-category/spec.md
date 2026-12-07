# [BE-REQ-210] Xác Định Mức Lỗi Khẩn Cấp Duy Nhất Theo Danh Mục (`DefectCategory.IsEmergencyClass`) & Additive `isEmergency` trên GIS

- **Req ID**: `BE-REQ-210` *(bất biến, không tái sử dụng)*
- **Status**: `FROZEN` *(Human Owner đã duyệt với Q1 = Option A ngày 2026-12-07)*
- **Risk Tier**: `Tier 2 (Business Rules & GIS DTO Additive)`
- **Owner (BA/PO)**: `Human Owner`
- **Named Approver (Judge / Human Owner)**: `Independent Judge + Human Owner`
- **Human-Approval-Required Zones Touched**: `None` *(không chạm `IdentityService`, `.github/workflows/**`, hay EF Core migration)*

---

## 1. Problem & Goal (What & Why)

- **Quyết định Human Owner (2026-12-07)** *(thay phạm vi 210 cũ — phần "GIS biết lỗi đã có phiếu" HOÃN sang backlog)*:
  - Hệ thống chỉ có **2 mức lỗi**: `"Nghiêm trọng"` (`Emergency`) / `"Thông thường"` (`Normal`).
  - Đối với **lỗi AI**, mức khẩn cấp được xác định **DUY NHẤT** bằng cờ `DefectCategory.IsEmergencyClass` — **KHÔNG** theo thang điểm (`Category.SeverityWeight >= 4` / `DetectedAnomaly.EmergencySeverityWeight`) và **KHÔNG** theo kết quả chấm gRPC (`evaluation.RequiresImmediateAlert` / `evaluation.Severity == "Critical"`).
  - Đối với **lỗi `OTHER` / thủ công / hiện trường**, giữ nguyên quy tắc dùng mức do người nhập chọn (`DetectedAnomaly.Severity` từ `BE-REQ-203`).
  - gRPC `InspectionEvaluationService` vẫn chạy để chấm điểm và ghi chú (`AnalystNotes`), chỉ không quyết định mức `Emergency`/`Normal`.
- **Hiện trạng & Mục tiêu đo được**:
  1. Hiện logic suy mức khẩn cấp đang phân tán và trộn nhiều nguồn (`ProcessAiAnalysisResultCommandHandler` dùng `evaluation?.RequiresImmediateAlert || evaluation?.Severity == "Critical"`; `DetectedAnomaly.IsEmergencySeverity` và `DeadlineReminderJob` dùng `Category.SeverityWeight >= 4`; `MissionLifecycleService` kiểm `EmergencyAlerts.Any()`; `GisRepository` kiểm `SeverityWeight >= 4`; tồn tại dead code `BoundingBoxCalculations.IsEmergencyClass`).
  2. Gom toàn bộ suy mức khẩn cấp về **1 hàm domain dùng chung duy nhất** trong `Shared/UavPms.Shared.Contracts` (`AnomalySeverityRules.IsEmergency`).
  3. Bổ sung additive `isEmergency` (`bool`) vào `GisAnomalyDto` và `GisAlertDto` trên `GET /api/v1/gis/infrastructure` theo đúng hàm dùng chung; giữ nguyên toàn bộ field cũ (`severity`, `maxSeverity`, `anchorLatitude`, `anchorLongitude`, ...).
  4. Xóa `BoundingBoxCalculations.IsEmergencyClass`.
  5. Không tạo migration, không tạo route mới, không sửa dữ liệu cũ đã lưu (chỉ áp dụng cho lỗi mới và cho cờ `isEmergency` tính lúc đọc).

---

## 2. Hard Constraints (`HC-xx` — Bất biến, Vi phạm = Fail)

- **HC-01 (`C-02` 5 Role & Geographic Scope)**: Giữ nguyên phân quyền 5 role (`UserRoles.*`) và phạm vi vùng `UserGeographicScopes` (`GeographicAccessFilter`, `IMissionAccessPolicy`); `SystemAdmin` luôn toàn quyền mọi endpoint và bỏ qua lọc vùng.
- **HC-02 (`C-03` Zero Fake, Bảo mật & Không sửa dữ liệu cũ)**: Zero Mock/Fake Data; không log PII/JWT/OTP/mật khẩu/tọa độ thô; không tạo EF Core migration; không chạy SQL sửa dữ liệu mức lỗi hoặc phiếu bảo trì đã lưu.
- **HC-03 (`C-04` & `C-05` Hợp đồng API, Envelope & Backward Compatibility)**: Không tạo route mới; chỉ mở rộng additive `GET /api/v1/gis/infrastructure` (dòng 72 `docs/contracts/api-index.md`), giữ nguyên mọi field cũ; trả 1 JSON envelope `ApiResponse` `camelCase`; khai báo đủ `[ProducesResponseType]` `200/400/401/403/404`; lưu/trả thời gian `UTC`.
- **HC-04 (`C-06` & `C-07` Code tuyến tính, Shared Helper & Locked TDD)**: Dùng chung 1 hàm domain duy nhất `AnomalySeverityRules.IsEmergency(...)` trong `Shared/UavPms.Shared.Contracts` (cấm nhân bản); `if/return` đi thẳng tối đa 2 cấp; xóa dead code `BoundingBoxCalculations.IsEmergencyClass`; `RED → LOCK → GREEN`; xuất lại `docs/contracts/openapi.json` (format 2-space) → `node scripts/sync/generate-api-index.mjs` → ghi 1 dòng delta vào `docs/contracts/HANDOFF.md` (`D-24`).

---

## 3. Functional Requirements (Cú pháp EARS / GEARS)

- **FR-001 [Config — Hàm domain dùng chung & loại bỏ `SeverityWeight >= 4`]**:
  WHERE hệ thống đánh giá mức khẩn cấp (`Emergency` vs `Normal`) cho một khuyết tật ở bất kỳ service nào (`Shared/UavPms.Shared.Contracts`, `AIInspectionService`, `OperationsService`), WHEN gọi hàm dùng chung `AnomalySeverityRules.IsEmergency(bool? categoryIsEmergencyClass, string? storedSeverity = null, string? overrideSeverity = null)`, THE `AnomalySeverityRules` SHALL xác định theo đúng thứ tự ưu tiên sau:
  1. Nếu `overrideSeverity` có giá trị (từ Analyst override khi duyệt): `"Emergency"` / `"Critical"` / `"Critical Risk"` / `"Urgent"` → `true`; các mức khác (`"Normal"` / `"Low"` / `"Medium"` / `"High"`) → `false`.
  2. Nếu `storedSeverity` (cột `DetectedAnomaly.Severity` từ `BE-REQ-203` cho lỗi `OTHER` / thủ công / hiện trường) có giá trị: `"Emergency"` → `true`; `"Normal"` (hoặc mức khác không phải khẩn) → `false`.
  3. Ngược lại (lỗi AI không có `Severity` riêng): trả `categoryIsEmergencyClass == true`.
  Đồng thời loại bỏ hoàn toàn điều kiện `Category.SeverityWeight >= 4` và xóa hằng `DetectedAnomaly.EmergencySeverityWeight`.

- **FR-002 [Event — AI callback bỏ gRPC `RequiresImmediateAlert`/`Critical`, giữ chấm điểm/ghi chú]**:
  WHEN FastAPI worker trả kết quả phân tích (`ProcessAiAnalysisResultCommandHandler`), THE `AIInspectionService` SHALL vẫn gọi gRPC `InspectionEvaluationService` (ngoại trừ mã `OTHER` theo `FieldReportRules.RequiresGrpcEvaluation`) để chấm điểm và ghi chú vào `AnalystNotes`, nhưng xác định `isEmergency` **duy nhất** bằng `AnomalySeverityRules.IsEmergency(category.IsEmergencyClass, anomaly.Severity)` (bỏ ảnh hưởng của `evaluation?.RequiresImmediateAlert == true` và `evaluation?.Severity == "Critical"`); phát `AiDetectionCompletedEvent` với `IsEmergencyClass = isEmergency` và `Severity = isEmergency ? "Emergency" : "Normal"` để `NotificationService` (`AiResultNotifier`) chỉ bắn thông báo/email khẩn khi `isEmergency == true`.

- **FR-003 [Event — Thống nhất toàn bộ điểm suy mức khẩn cấp & xóa dead code]**:
  WHEN hệ thống đọc chi tiết/danh sách lỗi, tạo lỗi thủ công, tạo/đọc báo lỗi hiện trường, duyệt lỗi AI, sinh phiếu bảo trì tự động (`Priority` + SLA `Maintenance:EmergencySlaDays` / `Maintenance:StandardSlaDays`), lọc/đọc detections theo nhiệm vụ, hoặc quét nhắc hạn tự động (`DeadlineReminderJob`), THE `AIInspectionService` và `OperationsService` (`AIInspectionService.Domain.DetectedAnomaly.IsEmergencySeverity`, `OperationsService.Domain.DetectedAnomaly.IsEmergencySeverity`, `AnomaliesController`, `ReviewMissionAiDetectionCommandHandler`, `CreateManualAnomalyCommand`, `CreateFieldReportCommand`, `GetFieldReportsQuery`, `MissionAiDetectionMapper`, `MissionLifecycleService` ở cả `GetMissionDetectionsAsync` lẫn `ReviewDetectionAsync` — bỏ `EmergencyAlerts.Any()` legacy, và `DeadlineReminderJob` — bỏ `SeverityWeight >= EmergencySeverityWeight` và áp đúng luật `Severity`/IsEmergencyClass trong SQL) SHALL dùng chung quy tắc duy nhất ở `FR-001`; đồng thời xóa hẳn hàm dead code `BoundingBoxCalculations.IsEmergencyClass`.

- **FR-004 [Event — Bổ sung additive `isEmergency` vào `GisAnomalyDto` và `GisAlertDto` trên `GET /api/v1/gis/infrastructure`]**:
  WHEN người dùng hợp lệ gọi `GET /api/v1/gis/infrastructure`, THE `OperationsService` (`GisInfrastructureQuery.cs`, `GisRepository.cs`) SHALL bổ sung additive field `isEmergency` (`bool`) vào cả `GisAnomalyDto` và `GisAlertDto` tính theo đúng `AnomalySeverityRules.IsEmergency(anomaly.IsEmergencyClass, anomaly.Severity)`; giữ nguyên toàn bộ field cũ (`severity`, `maxSeverity`, `targetAssetType`, `spanId`, `anchorLatitude`, `anchorLongitude`, ...).
  *(Ghi chú supersede: `FR-004` thay thế điều kiện `Category.SeverityWeight >= DetectedAnomaly.EmergencySeverityWeight` và `HasEmergencyTicket` — đã chốt `Q1 = Option A` ngày `2026-12-07` — trong `BE-REQ-207 FR-001` cho `alerts[]`.)*

- **FR-005 [Error — Xác thực, RBAC `401/403/404` & bảo toàn dữ liệu cũ]**:
  IF request không có JWT hợp lệ, thiếu quyền/vùng, hoặc `administrativeAreaId` không tồn tại / ngoài vùng được xem, THEN THE `OperationsService` và `AIInspectionService` SHALL trả đúng `401 Unauthorized`, `403 Forbidden`, hoặc `404 Not Found` chuẩn `ApiResponse` `camelCase` (`C-02`, `C-05`); không tạo EF migration và không thay đổi dữ liệu mức lỗi/phiếu bảo trì cũ đã lưu.

---

## 4. API / DB / SignalR / File Targets Contract

- **Target Files**:
  - `Shared/UavPms.Shared.Contracts/Constants/AnomalySeverityRules.cs` *(mới — 1 hàm domain dùng chung)*
  - `Services/AIInspectionService/UavPms.AIInspectionService.Domain/Entities/DetectedAnomaly.cs`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Application/Common/Utilities/BoundingBoxCalculations.cs`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Application/Features/AIAnalysis/Commands/ProcessCallbackResults/ProcessAiAnalysisResultCommandHandler.cs`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Application/Features/AIAnalysis/Commands/ReviewMissionAiDetection/ReviewMissionAiDetectionCommandHandler.cs`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Application/Features/AIAnalysis/Queries/GetMissionAiDetections/MissionAiDetectionMapper.cs`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Application/Features/MediaReview/CreateManualAnomalyCommand.cs`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Application/Features/FieldReports/CreateFieldReportCommand.cs`
  - `Services/AIInspectionService/UavPms.AIInspectionService.Application/Features/FieldReports/GetFieldReportsQuery.cs`
  - `Services/AIInspectionService/UavPms.AIInspectionService.API/Controllers/AnomaliesController.cs`
  - `Services/OperationsService/UavPms.OperationsService.Domain/Entities/DetectedAnomaly.cs`
  - `Services/OperationsService/UavPms.OperationsService.Application/Features/Gis/Infrastructure/GisInfrastructureQuery.cs`
  - `Services/OperationsService/UavPms.OperationsService.Infrastructure/Repositories/GisRepository.cs`
  - `Services/OperationsService/UavPms.OperationsService.Infrastructure/Services/DeadlineReminderJob.cs`
  - `Services/OperationsService/UavPms.OperationsService.Infrastructure/Services/MissionLifecycleService.cs`
  - Tests RED mới (`Be210EmergencyByCategoryUnitTests.cs`, `Be210EmergencyByCategoryGate5Tests.cs`)
  - `docs/contracts/openapi.json`, `docs/contracts/api-index.md`, `docs/contracts/HANDOFF.md` (`D-24`), `specs/RTM.md`
- **Database / Migration Impact**: `None` *(không thêm/sửa bảng hay cột, không sửa dữ liệu cũ)*.
- **Contract & RBAC check**:
  - Mở rộng additive route hiện hữu `GET /api/v1/gis/infrastructure` (dòng 72 `docs/contracts/api-index.md`). Không tạo route mới, không chạm `W-xx`.
  - Allowed roles: giữ nguyên `UserRoles.AllAuthenticatedRoles` (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`) theo `docs/contracts/rbac-matrix.md`.
- **OpenAPI / Handoff Sync**:
  - Xuất `docs/contracts/openapi.json` qua Gateway (format 2-space) → chạy `node scripts/sync/generate-api-index.mjs` → ghi 1 dòng delta (`D-24`) vào `docs/contracts/HANDOFF.md`.

---

## 5. Câu hỏi mở (Đã chốt)

- **Q1 (`GisRepository.IsOpenEmergencyAlert` cho `alerts[]` trên `GET /api/v1/gis/infrastructure`) — ĐÃ CHỐT: Option A (Human Owner, 2026-12-07)**:
  - `alerts[]` chỉ gồm lỗi đang mở có `isEmergency == true` theo `AnomalySeverityRules.IsEmergency`.
  - Bỏ cả `SeverityWeight >= 4` lẫn `HasEmergencyTicket` (phần "lỗi đã có phiếu" đã hoãn).
  - Được phép cập nhật unit test không khóa `GisEmergencyAlertTests.cs` cho khớp quyết định này và ghi rõ lý do.

---

## 6. Out of Scope (Cấm AI tự ý thêm)

- Hiển thị trạng thái phiếu bảo trì trên bản đồ GIS *(đã hoãn sang backlog theo quyết định Human Owner 2026-12-07)*.
- Báo cáo `BE-REQ-206`.
- Đổi nhãn hiển thị tiếng Việt (`"Nghiêm trọng"` / `"Thông thường"` — do FE làm).
- Sửa cờ `DefectCategories.IsEmergencyClass` trên DB thật *(script dữ liệu riêng)*.
- Tạo route mới, tạo EF Core migration mới, hoặc sửa dữ liệu lỗi/phiếu cũ trong DB.
