# Tasks — BE-REQ-224 (FROZEN)

1. **PLAN** — Chốt bằng chứng thay thế, legacy và cutover; duyệt rõ phần supersede/test khóa.
2. **TEST** — Sau FROZEN, RED → LOCK cho thống kê, đóng đợt, Complete Mission và bảo toàn lịch sử.
3. **CODE** — Tái sử dụng lifecycle/guard, thêm dữ liệu trong route hiện có, giữ tương thích đến mốc chuyển đổi đã duyệt.
4. **VERIFY** — Gate 5, Release và full CI; hợp đồng Gateway, API index, HANDOFF, RBAC và Master Spec theo diff cuối.
5. **JUDGE / UAT** — Rà độc lập; bàn giao SHA cho FE-REQ-225, chạy UAT chung trước commit local theo từng phạm vi được duyệt.
