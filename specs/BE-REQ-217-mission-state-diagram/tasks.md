# BE-REQ-217 — Kế hoạch

1. PLAN — Q1–Q2 đã chốt. Duyệt FROZEN, chọn branch/base triển khai và phạm vi ca test khóa bị thay thế.
2. TEST — Chứng minh RED của các đường chuyển cần sửa, đặc biệt việc chặn đổi lịch/đổi người sau `Confirmed`. Khóa test và ghi phạm vi thay thế đã được duyệt.
3. CODE BE — Cập nhật Mission domain, lifecycle, tạo/Dispatch MF01 và đường từ `Postponed` theo quyết định. Giữ các guard cốt lõi của D-27.
4. VERIFY BE — Chạy Gate 5, Release build và bộ test với `CI=true`. Xuất OpenAPI/API index; đồng bộ RBAC, HANDOFF và sơ đồ Master Spec theo hợp đồng được duyệt.
5. JUDGE và FE — Review BE độc lập. Bàn giao SHA contract để FE hiển thị đúng thao tác, rồi chạy UAT vòng đời Mission.
