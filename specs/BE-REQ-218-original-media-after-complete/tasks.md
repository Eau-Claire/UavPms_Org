# BE-REQ-218 — Các bước

1. PLAN — Chốt spec và phạm vi supersede test Completed. Kiểm các tuyến upload và cơ chế lưu hiện có.
2. TEST — Gate 5 cho trạng thái, quyền và thứ tự ghi; RED rồi khóa test theo repo.
3. CODE BE — Guard ở cả Operations và AIInspection. Giữ tuyến chuẩn, bổ sung contract 409, kiểm không tạo side effect khi từ chối.
4. VERIFY/JUDGE BE — Build, kiểm PostgreSQL và storage test; tái sinh OpenAPI/index và ghi HANDOFF. Sau JUDGE dùng SHA BE cho FE.
5. FE — Đồng bộ cảnh báo, khóa upload và lỗi trạng thái cũ. Kiểm Playwright và UAT với Gateway phù hợp.
