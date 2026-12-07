# [BE-REQ-204] Agreed Acceptance Test List (Gate 5 — Locked TDD)

> **Gate 5 Rule**: Danh sách test này được chốt trước khi Coding Agent sửa `Services/`. Gate 5 chạy in-process (`WebApplicationFactory` + JWT + PostgreSQL/PostGIS thật cô lập), `$env:CI="true"`.

- **Approved By (QA/PO/Human Owner)**: `Human Owner (Pre-approved V3 Mục 4 / Overnight Run)`
- **Approved Date**: `2026-12-07`

---

## 0. Quy trình Khóa Test (`RED → LOCK → GREEN`)

1. **Pha `RED`**: Viết test thất bại (RED) cho từng `FR-001..FR-007` & `HC-01..HC-04` trong:
   - Unit tests: `Services/OperationsService/UavPms.OperationsService.Tests/Features/Maintenance/Be204MaintenanceV3UnitTests.cs`
   - Gate 5 Integration tests: `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be204MaintenanceV3Gate5Tests.cs`
2. **Khóa File Test**: Append 2 đường dẫn trên vào `.claude/locked-tests.txt`.
3. **Pha `CODE`**: Chỉ sửa mã nguồn tới khi GREEN; chỉ được đụng test khóa cũ thuộc diện pre-approved (a) fixture/setup hoặc (b) `FR-014` supersede kèm ghi 1 dòng lý do `"superseded by BE-REQ-204 FR-014"` vào `.claude/locked-tests.txt`.

---

## 1. Bảng Ánh xạ `FR-xxx` / `HC-xx` ↔ Test Case

| Mã Spec | Kịch bản kiểm thử | Project Đích | Trạng thái |
|---|---|---|---|
| `FR-001` | `POST /api/v1/maintenance/tickets/{id}/materials` trả `410 Gone` (`401` khi thiếu JWT); dữ liệu `MaterialLogs` có sẵn vẫn nguyên vẹn và được trả read-only trong `GET /maintenance/tickets/{id}` | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-002` | `POST /api/v1/maintenance/tickets`: từ chối `400 ANOMALY_NOT_CONFIRMED` nếu anomaly chưa `Confirmed` hoặc đã `Resolved`; từ chối `409 TICKET_ALREADY_OPEN` nếu có phiếu mở; cho phép tạo mới sau `Cancelled`/`Closed`; tự điền `MissionId`/`ProjectId` từ anomaly và hỗ trợ `TechnicianId` nullable (`Open`) | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-003` | `ActualStartedAt` (`StartedAt`) chỉ ghi lần `InProgress` đầu tiên, giữ nguyên bất biến sau rework và lần submit kế tiếp | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-004` | Submit `InProgress -> PendingVerification`: chỉ Technician được giao (`SystemAdmin`/`Manager` nhận `403 TICKET_WORK_REQUIRES_TECHNICIAN`); bắt buộc >= 1 `Before` + >= 1 `After` proof (không dùng ảnh defect); validate `RootCause`/`CorrectiveAction` `10..2000`, `ExecutionMethod` `PowerCut|Hotline`, `ActualCompletedAt` (`>= StartedAt` & `<= UtcNow`); `UploadProof` trả đúng `proofType` | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-005` | Close (`PUT /close` và `/status` `Closed`): chỉ `Manager` trong vùng / `SystemAdmin`; bắt buộc `verificationNotes` (`400 VERIFICATION_NOTES_REQUIRED`); lưu `VerificationNotes` và chuyển anomaly sang `Resolved` | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-006` | Rework (`PendingVerification -> InProgress`): chỉ `Manager` trong vùng / `SystemAdmin`; bắt buộc `reworkReason` (`400 REWORK_REASON_REQUIRED`); tạo mỗi lần 1 dòng trong `MaintenanceTicketReworks` (`ReworkNumber = 1, 2...`), cập nhật `ResubmittedAt` khi gửi lại, trả đủ `reworks[]` trong `GET /tickets/{id}` | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-007` | Cancel: bắt buộc `cancelReason`, giữ nguyên `DetectedAnomaly` (`ValidationStatus = Confirmed`, không xóa), cho phép tạo lại phiếu qua `POST /tickets`; kiểm `401/403/404/400/409/410` và phân trang `page`/`pageSize` 1-based DESC | `Gate5` | `[ ] RED -> GREEN` |

---

## 2. Verification Commands (`$env:CI="true"`)

- Unit: `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj --filter "FullyQualifiedName~Be204"`
- Integration: `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj --filter "FullyQualifiedName~Be204"`
- Full Gate: `$env:CI="true"; dotnet build UavPms.sln -c Release --no-restore; dotnet test UavPms.sln -c Release --no-build`
