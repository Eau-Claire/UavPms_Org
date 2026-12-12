# BE-REQ-217 — Gate 5

**Phê duyệt:** FROZEN — Human Owner duyệt Q1–Q2 ngày 2026-12-11. Dùng Gate 5 in-process và PostgreSQL cô lập. Thêm test mới; phạm vi thay đổi test khóa hiện có sẽ được duyệt theo ca.

| Mã | Ca nghiệm thu |
|---|---|
| FR-001 | Tạo từ MF01 trả `Draft`. Dispatch đủ điều kiện trả `PendingAcceptance`; gọi lặp hoặc thiếu tài nguyên bị từ chối, không cấp booking trùng. |
| FR-002 | Chỉ đủ các xác nhận bắt buộc mới chuyển `Confirmed`; hoãn hợp lệ từ `PendingAcceptance` chuyển `Postponed`. Hoãn từ `Confirmed`/`Ready` trả `409 INVALID_MISSION_STATE`; ca assignment tùy chọn không hoãn cả Mission. |
| FR-003 / HC-02 | Dời lịch từ `Postponed` trong khung MF01 còn hiệu lực giữ ID Mission và ID MF01, cập nhật booking rồi chuyển `PendingAcceptance` để gửi xác nhận lại. Ngoài khung, MF01 hết hạn hoặc xung đột lịch người/UAV bị từ chối, giữ trạng thái và booking cũ. Đổi lịch/đổi người từ `Confirmed` hoặc `Ready` bị từ chối. Hủy giải phóng tài nguyên rồi có thể tạo Mission mới theo MF01 đủ điều kiện. |
| FR-004 | Thiếu check-in hoặc điều kiện sẵn sàng hiện có thì chưa đến `Ready`. Khi các điều kiện hiện có đủ, chuyển `Ready` ngay. Start vẫn kiểm người thực hiện, MF01 còn hiệu lực, tài nguyên và trạng thái; Start lặp bị từ chối. |
| FR-005 | `InProgress → Suspended → InProgress` chỉ áp dụng sau Start và giữ ID cùng thời điểm Start gốc. Tất cả trạng thái trước Start bị từ chối Suspend. Bản ghi cũ `Suspended` chưa từng Start bị từ chối Resume và vẫn có thể Cancel. |
| FR-006 | Hủy theo quyền và luật lý do hiện hành, giải phóng booking và UAV. Complete vẫn giữ quyền và điều kiện tư liệu D-27, cập nhật tiến độ và snapshot. `Completed`/`Cancelled` là trạng thái cuối của Mission. |
| HC-01–03 | Thiếu JWT → `401`; thiếu role/vùng/phân công → `403` theo guard hiện có; Mission không tồn tại → `404`; payload sai → `400`. Test hiện hành về check-in, Start, Complete, audit và snapshot giữ các assertion còn áp dụng. |

## Ma trận bổ sung FR-003 — PUT dời lịch (đã duyệt 2026-12-11)

| Nhóm | Bằng chứng Gate 5 |
|---|---|
| Tương thích | Body sửa thông tin cũ không có khóa lịch: giữ code HTTP, envelope, trạng thái và lịch cũ. |
| Payload | Kiểm hai chiều thiếu đầu, null, thêm trường khác, chuỗi sai, thiếu offset, offset khác 0, thời gian quá khứ và khoảng không tăng; đúng mã 400. |
| Khung và hiệu lực MF01 | Vượt đầu hoặc cuối khung trả 409; biên bằng được phép. Thiếu MF01, thiếu hạn, hết hạn hoặc hạn không vượt start mới trả 409; không cần hiệu lực đến end. |
| Booking | Trùng riêng từng loại (người hoặc UAV) trả 409. Hai khoảng tiếp giáp không trùng. Booking của chính Mission không chặn dời lịch. |
| Trạng thái | Từ chối trạng thái khác Postponed hoặc Postponed đã Start và yêu cầu lặp sau thành công. |
| Quyền | Không JWT 401; sai role/sai vùng 403; không tồn tại 404. |
| Thành công | Manager đúng vùng và SystemAdmin: 200, camelCase, giữ ID, giữ phân công/UAV, lịch UTC mới, booking Active đúng lịch mới, hạn xác nhận theo Dispatch có cap, reset và gửi lại đúng một xác nhận mỗi thành viên. |
| Bảo toàn | Với từng nhánh từ chối trên Mission có thật, đối chiếu trạng thái, lịch, booking, thông tin xác nhận và thông báo/outbox trước và sau. |

Thêm file Gate 5 riêng cho FR-003; giữ nguyên 26 ca đã khóa. Không sửa CODE trong bước TEST.


### C-07 — Existing locked test fixtures (2026-12-11)

Human Owner approved 15 setup-only corrections. Applied 12 without changing existing assertions: reschedule concurrency moves both old UAV bookings outside the target window; the other 11 explicitly Dispatch before checking paths that now require dispatch. Details are in the lock register. RED remains 090fbe2.

Separate Human Owner approval (2026-12-11 21:44 ICT) covers the three remaining locked roster cases only: reject Dispatch with the same codes for missing required roles/inspectors or insufficient UAV count; the sole stored Mission remains the original Draft, with no Active booking and no added notification or outbox message. RED commit 090fbe2 remains unchanged.
