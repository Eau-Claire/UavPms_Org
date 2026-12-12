# BE-REQ-218 — Gate 5

**Status** FROZEN  
**Approved by/date** Human Owner Bu, 11/12/2026 23:38 ICT qua Dot; duyệt đúng một kỳ vọng test khóa của ca `Completed`.

| Mã | Ca nghiệm thu |
|---|---|
| FR-001 / HC-01 | Upload gốc vào `Completed` trả `409 MISSION_ORIGINAL_MEDIA_CLOSED` qua tuyến chuẩn và hai tuyến tương thích. Bao gồm SystemAdmin và người được giao đúng vùng. Thiếu JWT trả `401`, sai role/vùng/phân công trả `403`, Mission không tồn tại trả `404`, file/request sai trả `400` theo contract. `InProgress` và `Suspended` giữ hành vi hiện có. |
| FR-002 / HC-02 | Với cùng mission khi upload và Complete diễn ra đồng thời, kiểm cả hai thứ tự ghi nhận. Lần đến sau Complete không tạo `InspectionMedia`, lượt AI, outbox việc mới hoặc object thừa. Media và lượt AI đã nhận trước Complete giữ nguyên. Dùng PostgreSQL cô lập, storage kiểm thử được repo cho phép và JWT thật. |
| FR-003 | Trên Chromium, FE cảnh báo trước Complete, ẩn/khóa upload gốc khi Completed, hiển thị lỗi 409 và tải lại Mission nếu đang mở màn trong lúc trạng thái đổi. Không có toast upload thành công khi request bị từ chối. |
| FR-004 | Các ca thẩm định sau Complete, frame cắt, tác vụ AI từ tư liệu cũ, idempotency sinh phiếu và minh chứng bảo trì giữ kết quả hiện tại. |
| HC-03 | Xác minh RED đúng nghiệp vụ trước CODE, khóa test. Giữ nguyên các assertion khóa còn hiệu lực và ghi lý do supersede đúng kỳ vọng Completed đã được Owner phê duyệt. |
