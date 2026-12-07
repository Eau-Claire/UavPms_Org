# [BE-REQ-203] Agreed Acceptance Test List (Gate 5 — Locked TDD)

> **Gate 5 Rule**: Danh sách test này được chốt trước khi Coding Agent sửa `Services/`. Gate 5 chạy in-process (`WebApplicationFactory` + JWT + PostgreSQL/PostGIS thật cô lập), `$env:CI="true"`.

- **Approved By (QA/PO/Human Owner)**: `Human Owner (Pre-approved V3 Mục 3 / Overnight Run)`
- **Approved Date**: `2026-12-07`

---

## 0. Quy trình Khóa Test (`RED → LOCK → GREEN`)

1. **Pha `RED`**: Viết test thất bại (RED) cho từng `FR-001..FR-008` & `HC-01..HC-05` trong:
   - Unit tests: `Services/AIInspectionService/UavPms.AIInspectionService.Tests/Features/FieldReports/Be203FieldReportUnitTests.cs`
   - Gate 5 Integration tests: `Services/AIInspectionService/UavPms.AIInspectionService.IntegrationTests/Be203FieldReportGate5Tests.cs`
2. **Khóa File Test**: Append 2 đường dẫn trên vào `.claude/locked-tests.txt`.
3. **Pha `CODE`**: Chỉ sửa mã nguồn tới khi GREEN; chỉ được đụng test khóa cũ nếu thuộc diện pre-approved (a) fixture/setup hoặc (b) `FR-012`/`FR-013` supersede kèm ghi 1 dòng lý do vào `.claude/locked-tests.txt`.

---

## 1. Bảng Ánh xạ `FR-xxx` / `HC-xx` ↔ Test Case

| Mã Spec | Kịch bản kiểm thử | Project Đích | Trạng thái |
|---|---|---|---|
| `FR-001` | `GET /api/v1/defect-categories` trả đủ 5 lớp AI (`BIRD_NEST`, `BROKEN_INSULATOR`, `BROKEN_STRAND`, `FLASHOVER`, `FOREIGN_OBJECT`) + `OTHER` (`isManualOnly = true`), đúng `SystemSettings` `0.6`/`1.0` & `7`/`1` ngày | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-002` | Schema DB thật: `DetectedAnomalies.MediaId` nullable, `AnomalyMedia` lưu nhiều ảnh, `InspectionMedia.MissionId` nullable + `Source='FieldReport'`, CHECK XOR chặn `TowerId != null && SpanId != null` và chặn `Confirmed` thiếu tài sản | `Gate5` | `[ ] RED -> GREEN` |
| `FR-003` | `POST /api/v1/field-reports`: `Inspector`/`Technician` đúng vùng tạo thành công (`201`) cho `Tower` hoặc `Span`, nhiều file, không GPS, không gọi FastAPI/gRPC với `OTHER`; `sourceTicketId` kiểm cùng vùng & không sửa phiếu cũ; mô tả `<10` hoặc `>500` trả `400`; khác vùng trả `403`; `Manager`/`Analyst` trả `403` | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-004` | `GET /api/v1/field-reports` trả trang `page`/`pageSize` 1-based, sắp xếp `CreatedAt DESC, Id DESC`, lọc đúng `UserGeographicScopes` trực tiếp (`SystemAdmin` thấy tất cả) | `Gate5` | `[ ] RED -> GREEN` |
| `FR-005` | Tạo field report `Emergency` sinh ngay `Notification` + `NotificationPushEvent` trong `OutboxMessages` cho mọi `Analyst` Active có scope vùng đó, dedupe `Distinct` theo `UserId` (`C-05`) | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-006` | `PUT /api/v1/anomalies/{id}/tower` gán được cả `Tower` lẫn `Span` theo XOR, chặn `400` khi gửi cả 2 hoặc không gửi gì | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-007` | `PUT /api/v1/anomalies/{id}/validate`: `Analyst` đúng vùng (hoặc `SystemAdmin`) duyệt `Confirmed` giữ chuỗi `"Confirmed"`, sinh 1 `MaintenanceTicket` `Open` (`TechnicianId = null`), SLA 1d/7d; Reject thiếu lý do trả `400 REJECT_REASON_REQUIRED`, có lý do không sinh phiếu | `Unit` + `Gate5` | `[ ] RED -> GREEN` |
| `FR-008` | Thiếu JWT trả `401`; sai role/ngoài vùng trả `403`; ID không tồn tại trả `404`; mọi response `ApiResponse` `camelCase` | `Gate5` | `[ ] RED -> GREEN` |

---

## 2. Verification Commands (`$env:CI="true"`)

- Unit: `$env:CI="true"; dotnet test Services/AIInspectionService/UavPms.AIInspectionService.Tests/UavPms.AIInspectionService.Tests.csproj --filter "FullyQualifiedName~Be203"`
- Integration: `$env:CI="true"; dotnet test Services/AIInspectionService/UavPms.AIInspectionService.IntegrationTests/UavPms.AIInspectionService.IntegrationTests.csproj --filter "FullyQualifiedName~Be203"`
- Full Gate: `$env:CI="true"; dotnet build UavPms.sln -c Release --no-restore && dotnet test UavPms.sln -c Release --no-build`
