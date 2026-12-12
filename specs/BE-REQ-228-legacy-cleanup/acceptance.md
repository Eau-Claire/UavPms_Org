# Acceptance — BE-REQ-228 (FROZEN · OWNER-APPROVAL-228-1212)

| ID | Kịch bản Gate 5 | Kỳ vọng |
|---|---|---|
| FR-001 | Manager gọi `PUT /missions/{id}/targets/{towerId}/inspection` | `404` hoặc `405` |
| FR-002 | Complete Mission có 3 target | `200`; `MissionTarget` không còn thuộc tính trạng thái (kiểm bằng reflection), Complete không đổi target |
| FR-003 | GET danh sách + chi tiết dự án có 2 nhiệm vụ Completed / 4 eligible | `missionProgressPercent = 50`; JSON không có `progressBasis`, `inspectedTowerCount`, `progressPercent`, `towers[].isInspected`; có `towerCount` = số cột hoạt động của tuyến |
| FR-004 | GET chi tiết nhiệm vụ | không có `showsTowerProgress`, `targets[].inspectionStatus`, `routeData`, `scheduleId` |
| FR-005 | Đặt `InspectionProjects:MissionProgressCutoverUtc` trong config, dự án tạo trước mốc | vẫn trả tiến độ theo nhiệm vụ; không còn type `ProjectMissionProgressCutover` |
| FR-006 | Snapshot mới + PDF; snapshot cũ có cột "Kết quả" | PDF mới không có chữ "Đã kiểm tra"/"Kết quả"; PDF snapshot cũ mở được, không lỗi |
| FR-007 | Callback AI với lỗi loại khẩn, độ tin cậy cao | `Severity = Emergency` như cũ; không phát notification cảnh báo khẩn tức thì; `EvaluationResult` không còn `RequiresImmediateAlert` |
| FR-008 | Reflection trên assembly AI/Shared/Notification | không còn type `EmergencyAlert*`, `NotificationType.EmergencyAlert`; DTO không có `emergencyAlertId` |
| FR-009 | Sau migration | khoá chỉ dùng cho cảnh báo tức thì bị xoá; khoá tính `Severity`/SLA còn nguyên |
| FR-010 | Postgres sau `LegacyCleanup` | không còn `Missions.ScheduleId`, `MaterialLogs`, `MissionTargets.InspectionStatus/Notes` |
| FR-011 | Grep repo | không còn `MockAI__Enabled`, doc không mô tả Mock AI |
| FR-012 | POST/PUT gửi kèm `inspectionStatus`, `routeData` thừa | không `500` (bỏ qua trường thừa) |
| HC-01 | Route còn lại: thiếu token / sai role / sai vùng | `401` / `403` / `404` như trước |

## Test khóa (RED)

- Mới: `Be228LegacyCleanupGate5Tests` (InMemory), `Be228LegacyCleanupPostgresTests` (schema), `Be228ReportPdfTests` (unit).
- Sửa hẹp (cần Human Owner duyệt, ghi lý do vào `locked-tests.txt`): test BE-REQ-224 / BE-REQ-226 FR-007 về tiến độ cột,
  test BE-REQ-210 / BE-REQ-211 kiểm `RequiresImmediateAlert` hoặc `EmergencyAlert`.
