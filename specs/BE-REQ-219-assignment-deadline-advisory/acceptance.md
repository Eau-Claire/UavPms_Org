# BE-REQ-219 — Acceptance

**Status** `FROZEN` — Human Owner, 11/12/2026 (`DUYỆT BE-REQ-219 — BE #199 / FE #85`). Chạy Browser UAT trên Gateway local đúng D-28, tài khoản và nhiệm vụ UAT được phép.

| ID | Nghiệm thu |
|---|---|
| FR-001 | Trước hạn không có cảnh báo. Đúng hạn và sau hạn có cảnh báo UTC+7 và vẫn có thể xác nhận từ cả màn Inspector lẫn Mission Detail khi đủ quyền. Timestamp thiếu hoặc lỗi không khóa thao tác. |
| FR-002 / HC-01 | Với JWT thật và phân công đúng, request BE trước/đúng/sau hạn giữ cùng hành vi. Sai role/phân công/vùng hoặc sai trạng thái giữ lỗi hiện hành. Gửi lặp không nhân trạng thái/thông báo. |
| FR-003 | FE ở trạng thái cũ nhận lỗi từ BE: thông báo đúng và tải lại dữ liệu, không báo thành công. D-28 vẫn chặn postpone ngoài trạng thái cho phép. |
