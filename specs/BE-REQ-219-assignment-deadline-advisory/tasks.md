# BE-REQ-219 — Các bước

1. PLAN — Chốt advisory và chỉ thay hành vi FE xác nhận; đối chiếu tài liệu dùng từ hạn cứng.
2. TEST — Chứng minh RED tại hai điểm UI đang chặn sau hạn. Bổ sung kiểm chứng hợp đồng BE hiện có nếu cần.
3. CODE — Giữ cảnh báo quá hạn, cho gửi khi các guard khác thỏa; đồng bộ thông báo lỗi và làm mới khi trạng thái cũ. Giữ các test khóa.
4. VERIFY/JUDGE/UAT — Kiểm thử mục tiêu, build, trải nghiệm Playwright tại các mốc giờ, kết quả trước commit local.
