# [BE-REQ-205] Agreed Acceptance Test List (Gate 5 — Locked TDD)

> **Gate 5 Rule**: Danh sách test này được chốt trước khi Coding Agent sửa mã nguồn `Services/`. Gate 5 chạy in-process (`WebApplicationFactory` + JWT + PostgreSQL/PostGIS thật cô lập), `$env:CI="true"`.

- **Status**: `FROZEN`
- **Approved By (QA/PO/Human Owner)**: `Human Owner (DUYỆT BE-REQ-205 + chốt Q1–Q4 & FR-008)`
- **Approved Date**: `2026-12-07`

---

## 0. Quy trình Khóa Test (`RED → LOCK → GREEN`)

1. **Pha `RED`**: Viết test thất bại (RED) cho từng `FR-001..FR-007` & `HC-01..HC-05` trong:
   - Unit tests: `Services/AIInspectionService/UavPms.AIInspectionService.Tests/Features/MediaReview/Be205AnalystMediaRulesUnitTests.cs`
   - Gate 5 Integration tests (`AIInspectionService`): `Services/AIInspectionService/UavPms.AIInspectionService.IntegrationTests/Be205AnalystIndependentAiGate5Tests.cs`
   - Gate 5 Integration tests (`OperationsService`): `Services/OperationsService/UavPms.OperationsService.IntegrationTests/Be205MissionCompleteAndMediaListGate5Tests.cs`
2. **Khóa File Test**: Append 3 đường dẫn trên vào `.claude/locked-tests.txt` và commit `test(BE-REQ-205): lock red tests`.
3. **Pha `CODE`**: Chỉ sửa mã nguồn tới khi GREEN; cấm sửa test đã khóa ở bước TEST.

---

## 1. Bảng Ánh xạ `FR-xxx` / `HC-xx` ↔ Test Case

| Mã Spec | Kịch bản kiểm thử | Project Đích | Trạng thái |
|---|---|---|---|
| `FR-001` | Schema Postgres: `InspectionMedia` có `AiProcessingStatus`, `ReviewStatus`, `ParentMediaId`, `TimestampSeconds`, `ReviewedById`, `ReviewedAt` + CHECK constraints & giữ cột `ValidationStatus` legacy đồng bộ từ 1 hàm duy nhất | `Unit` + `AI Gate5` | `[ ] RED -> GREEN` |
| `FR-002` | `GET /api/v1/inspections/mission/{missionId}` trả đủ mọi media (kể cả media 0 lỗi & `ManualFrame` con), `source`, `aiProcessingStatus`, `reviewStatus`, `parentMediaId`, `timestampSeconds`, `reviewedById`, `reviewedAt`, `detectedAnomalies[]`, sắp xếp `CreatedAt DESC, Id DESC`; kiểm `401`/`403` | `Ops Gate5` | `[ ] RED -> GREEN` |
| `FR-003` | `POST /api/v1/missions/{missionId}/media/{mediaId}/mark-clean`: `Analyst` đúng vùng/gán việc (hoặc `SystemAdmin`) đánh dấu `Clean` khi Mission `InProgress`/`Suspended`/`Completed`; chặn `409 MEDIA_HAS_UNREJECTED_ANOMALIES` khi còn anomaly `InReview`/`Confirmed`; cho phép khi mọi anomaly đã `Rejected`; chặn `409 MISSION_CANCELLED` khi `Cancelled`; role khác/ngoài vùng → `403` | `Unit` + `AI Gate5` | `[ ] RED -> GREEN` |
| `FR-004` | `POST /api/v1/missions/{missionId}/media/{mediaId}/captured-frames`: nhận ảnh `<canvas>` từ media cha là `Video` cùng `missionId`, tạo `InspectionMedia` `Source=ManualFrame`, `ParentMediaId`, `TimestampSeconds`, `AiProcessingStatus=Skipped`, `ReviewStatus=Pending`, không đẩy FastAPI (`0` `AIAnalysisRuns`); từ ảnh tĩnh/khác mission → `400 PARENT_MEDIA_NOT_VIDEO` / `404`; Mission `Cancelled` → `409` | `Unit` + `AI Gate5` | `[ ] RED -> GREEN` |
| `FR-005` | `POST /api/v1/missions/{missionId}/media/{mediaId}/manual-anomalies`: `Analyst` tạo lỗi trên ảnh hoặc frame cắt (`Tower` XOR `Span`, `OTHER`/AI class), chốt thẳng `ValidationStatus="Confirmed"`, cập nhật `ReviewStatus="HasAnomalies"`, sinh 1 `MaintenanceTicket` `Open` (`TechnicianId=null`); media đang `Clean` → **`409 MEDIA_LOCKED_CLEAN`**; Mission `Cancelled` → `409` | `AI Gate5` | `[ ] RED -> GREEN` |
| `FR-006` | `POST /api/v1/missions/{id}/complete` (`FR-008` extension): Mission **0 media** → chặn `409 MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW` (Cancel vẫn hợp lệ); mọi media đều `AiProcessingStatus=Failed` và `ReviewStatus=Pending` → chặn `409`; có **1 media `Clean`** (kể cả `AiProcessingStatus=Failed`/`Skipped`) → `200 OK` hoàn tất Mission; có **1 media `AiProcessingStatus=Completed`** (`ReviewStatus=Pending`) → `200 OK` | `Ops Gate5` | `[ ] RED -> GREEN` |
| `FR-007` | Kiểm `401`/`403`/`404`/`409`/`400`, envelope `ApiResponse` `camelCase`, `[ProducesResponseType]`, không tạo route trùng `W-02`/`W-03` | `AI Gate5` + `Ops Gate5` | `[ ] RED -> GREEN` |

---

## 2. Verification Commands (`$env:CI="true"`)

- Unit: `$env:CI="true"; dotnet test Services/AIInspectionService/UavPms.AIInspectionService.Tests/UavPms.AIInspectionService.Tests.csproj --filter "FullyQualifiedName~Be205"`
- AI Integration: `$env:CI="true"; dotnet test Services/AIInspectionService/UavPms.AIInspectionService.IntegrationTests/UavPms.AIInspectionService.IntegrationTests.csproj --filter "FullyQualifiedName~Be205"`
- Ops Integration: `$env:CI="true"; dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj --filter "FullyQualifiedName~Be205"`
- Full Gate: `$env:CI="true"; dotnet build UavPms.sln -c Release --no-restore; dotnet test UavPms.sln -c Release --no-build`
