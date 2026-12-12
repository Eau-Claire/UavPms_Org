# BE-REQ-222 — Nghiệm thu

**Status** FROZEN trên stack cô lập

**Approved by/date** Human Owner Bu, 12/12/2026 07:15 ICT qua Dot.

1. Kiểm 401/403/404 khi lấy metadata/URL; đúng role/vùng/assignment nhận URL xem ảnh và tua video HTTP 206.
2. URL chưa ký không đọc được; URL hết hạn không tải được; tải lại trong phiên còn quyền cấp URL mới, phiên bị thu hồi không cấp.
3. Chạy xem ảnh/video/frame/minh chứng, PDF và tác vụ Modal thật trước khi đổi policy trên bucket test.

Kiểm hồi quy luồng hiện có và ghi rõ bằng chứng test tự động, JUDGE độc lập và UAT theo SHA. Ca thiếu hạ tầng ghi chưa chạy.

Xác minh cấu hình mặc định 600 giây và override TTL trên bucket riêng. Thu hồi quyền rồi dùng lại API cũ phải bị từ chối cấp link mới; link đã cấp có thể còn hiệu lực tới TTL, đo hết hạn với TTL test ngắn. Khi video lấy URL mới, xác minh trình phát khôi phục vị trí trước đó và Range tiếp tục trả 206. Không đổi policy trên production.
