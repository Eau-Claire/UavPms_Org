# BE-REQ-216 — Kế hoạch thực hiện

| Bước | Việc | Yêu cầu |
|---|---|---|
| PLAN | Duyệt quyền Complete, xử lý cột đã chọn, tương thích lịch sử và phạm vi test cũ được thay thế. | FR-001–004, HC-03 |
| TEST | Viết Gate 5 cho quyền Complete, tư liệu, ghi nhận toàn bộ cột và dữ liệu lịch sử. Xác nhận RED và khóa test. | FR-001–004, HC-03 |
| CODE BE | Cập nhật `MissionController` và `MissionLifecycleService`. Ghi nhận cột trước khi chụp snapshot và lưu. Từ chối ghi `Skipped` mới. | FR-001–004, HC-01–02 |
| CODE FE | Đồng bộ quyền Start/Complete theo contract, bỏ thao tác kiểm tra từng cột, giữ hướng dẫn gửi ảnh/video. | FR-001–003 |
| VERIFY | Chạy test mục tiêu, Release build và bộ test BE với `CI=true`. Xác minh luồng FE, xuất OpenAPI và API index, cập nhật RBAC matrix, HANDOFF và Master Spec liên quan. | FR-001–004, HC-01–03 |
| JUDGE | Bàn giao diff, bằng chứng RED/GREEN, contract và các ca locked đã được phê duyệt cho lượt review độc lập. | HC-03 |
