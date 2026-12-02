---
paths:
  - "Services/OperationsService/**"
  - "Services/AIInspectionService/**"
---

# Quy tắc Missions, BIST, EXIF/Video & Maintenance (BE)

1. Toàn bộ API danh sách mặc định `OrderByDescending` mới nhất lên đầu (`CreatedAt`/`UpdatedAt`/`DetectedAt`), dùng 1 `ApiResponse` `camelCase` và UTC `Z`.
2. BIST / Sức khỏe Drone / FC gắn ở Drone Detail (chỉ `Technician` & `SystemAdmin`); Pre-Mission MF01 chỉ lưu số lượng nhân sự (`PreMissionAssessmentPersonnel`), hạn ≤ 7 ngày. Mission MF02 khóa đủ 3 role (`Inspector`, `Analyst`, `Technician`) và bắt buộc cả 3 `Accept` mới sang `Confirmed`.
3. Check-in GPS Haversine tại Cột 1 (`sequence = 1`) so sánh `<= CheckInRadiusMeters` (mặc định `50m`), chỉ cho `Inspector` của Mission (và `SystemAdmin`), phát SignalR ngay khi thành công.
4. `InspectionMedia` hỗ trợ `MissionId` và `TowerId` nullable. Upload không nhận cột từ FE: BE đọc EXIF GPS (hoặc vị trí thiết bị) → gắn cột mục tiêu gần nhất; video đọc luồng phụ đề GPS (DJI tx3g) thành `GpsTrackJson`, AI callback tra theo `FrameTimeSeconds` → cột gần nhất (`IMissionTowerLocator`); không GPS (không dùng OCR) → `TowerId = NULL`, Analyst gắn tay qua `PUT /anomalies/{id}/tower`. `Approve` defect trong Mission tự tạo `MaintenanceTicket` trạng thái `Open`, chưa có Technician; Manager / SystemAdmin giao thủ công (BRL-09, chốt 01/12/2026), Manager nhận thông báo realtime.
