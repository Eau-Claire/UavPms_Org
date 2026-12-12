# Tasks — BE-REQ-228

1. SPEC: chốt Q1/Q2 → FROZEN (Human Owner).
2. RED: viết 3 file test mới + sửa hẹp test khóa liên quan (có duyệt) → xác nhận fail đúng lý do → khóa.
3. CODE theo nhóm, mỗi nhóm 1 commit:
   - A: gỡ route tiến độ cột, `InspectionStatus/Notes`, cutover, DTO dự án/nhiệm vụ, snapshot/PDF.
   - B: gỡ `RequiresImmediateAlert`, EmergencyAlert cũ, `NotificationType.EmergencyAlert`, lớp GIS khẩn.
   - C: migration `LegacyCleanup` + xoá khoá settings; dọn compose/doc Mock AI.
4. VERIFY: test từng lớp (server), openapi/api-index/HANDOFF D-34, realtime-events, rbac-matrix, ERD.
5. Phát hành: backup prod → áp migration cùng deploy BE-REQ-226 + 228 và FE-REQ-227/229.
