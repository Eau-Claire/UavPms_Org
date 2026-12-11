# BE-REQ-219 — Hạn nhắc xác nhận phân công

- **Status** `FROZEN` — Human Owner, 11/12/2026 (`DUYỆT BE-REQ-219 — BE #199 / FE #85`)
- **Risk Tier** Tier 2, luồng và cảnh báo FE; giữ nguyên guard BE
- **Nguồn** [BE #199](https://github.com/Eau-Claire/UavPms_Org/issues/199), [FE #85](https://github.com/Eau-Claire/UavPms_FE/issues/85)

## Quyết định và hành vi

- **FR-001** `ConfirmationDeadline` là mốc nhắc. Khi có hạn và giờ hiện tại bằng hoặc sau hạn, FE hiển thị quá hạn theo UTC+7 nhưng vẫn cho caller đúng phân công, role/vùng và trạng thái nhấn xác nhận. Khi chưa đến hạn hoặc thiếu timestamp hợp lệ, tránh hiển thị quá hạn sai. Giữ luật D-28 cho các trạng thái và luồng postpone.
- **FR-002** `POST /missions/{id}/assignments/accept` và alias nghiệp vụ `POST /missions/{id}/confirm` giữ guard hiện có. Mốc nhắc không sinh từ chối mới và không tự đổi trạng thái. Giữ tính idempotent của lần xác nhận lặp theo hành vi hiện có; không đổi cấu hình, nhắc hạn hoặc deadline mới khi dời lịch/Dispatch.
- **FR-003** Khi API từ chối vì trạng thái/phân công đã đổi, FE hiển thị lỗi và tải lại thông tin nhiệm vụ phù hợp. Chỉ báo xác nhận thành công sau phản hồi thành công.
- **HC-01** Thẩm quyền vẫn quyết định ở BE. FE dùng timestamp BE và helper thời gian hiện có. Giữ payload/OpenAPI/RBAC hiện tại. Dùng test mới và giữ nguyên test khóa D-27/D-28.

## Đối chiếu và phạm vi

- BE hiện trả `ConfirmationDeadline`; `AcceptCurrentUser` dùng `RequireOwnAssignment` và `RequireRespondableState` thay vì kiểm giờ. FE lại early-return ở `MissionDetail.acceptMemberAssignment` và `MissionInspector.confirmMission`; template Inspector bỏ nút Accept khi quá hạn.
- Dùng các route hiện có trong API index. Không cần mã `deadline expired`, endpoint hay trạng thái mới. Nhánh chọn hạn khi tạo/Dispatch và job nhắc giữ nguyên.
- Cập nhật câu chữ có thể hiểu “hạn cứng” của xác nhận. BE-REQ-005 FR-006 nhắc đến hạn riêng ở **Postpone**, không dùng dòng đó để áp deadline cho Accept. Việc đổi luật thời điểm Postpone là scope khác.

## Mốc duyệt

Ủy quyền Dot chọn advisory đã ghi nhận. Chờ duyệt đích danh `DUYỆT BE-REQ-219` theo phase gate trước khi đổi spec FROZEN và bắt đầu TEST/CODE. FE có thể giữ contract tại `1f0be1b` nếu kiểm tra không thấy thay đổi payload.
