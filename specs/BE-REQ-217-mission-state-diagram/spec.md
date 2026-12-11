# BE-REQ-217 — Đồng bộ vòng đời Mission theo sơ đồ đã chọn

- **Status** `FROZEN` (Human Owner duyệt 2026-12-11)
- **Risk Tier** `Tier 1` (state machine, RBAC và booking)
- **Nguồn yêu cầu** Sơ đồ Mission State Machine và sáu câu trả lời của Human Owner. Khi có khác biệt, dùng các quyết định ghi dưới đây, đặc biệt với `Confirmed`.
- **Đích** Chín trạng thái hiện có. OperationsService thực thi chuyển trạng thái; FE đồng bộ sau khi có hợp đồng BE.

## Chuyển trạng thái đích

| FR | Chuyển trạng thái và điều kiện |
|---|---|
| FR-001 | Tạo từ MF01 → `Draft`. Dispatch là bước riêng chuyển `Draft → PendingAcceptance`. FE có thể giữ một thao tác tạo và gửi bằng hai API; khi Dispatch lỗi, mở lại Draft đã tạo để thử gửi lại. |
| FR-002 | Tại `PendingAcceptance`, đủ xác nhận của các thành viên bắt buộc → `Confirmed`. Yêu cầu tạm hoãn hợp lệ tại `PendingAcceptance` → `Postponed`. Thành viên tùy chọn hoãn riêng vẫn giữ quy tắc hiện hành về assignment. `Confirmed` và `Ready` không chuyển sang `Postponed`. |
| FR-003 | Từ `Postponed`, Manager đúng vùng hoặc SystemAdmin có thể dời lịch trong khung giờ đã được MF01 đang gắn đánh giá, với điều kiện MF01 còn hiệu lực. Giữ Mission ID và MF01 hiện tại, kiểm tra lại xung đột lịch nhân sự/UAV, cập nhật booking, chuyển `PendingAcceptance` và gửi xác nhận lại. Sau khi đội đã xác nhận đủ và Mission vào `Confirmed`, muốn đổi lịch hoặc đổi người thì hủy theo quy trình hiện hành và tạo Mission mới từ MF01 phù hợp. `Confirmed` và `Ready` không lùi về `PendingAcceptance` do hai thao tác này. |
| FR-004 | `Confirmed → Ready` khi thỏa check-in GPS và các điều kiện UAV/cột/nhân sự hiện có. Không thêm checklist hoặc bước duyệt riêng để vào `Ready`. `Ready → InProgress` giữ điều kiện Start, Inspector đã check-in hoặc SystemAdmin, MF01 và tài nguyên hiện có. |
| FR-005 | Chỉ Mission có `StartedAt` và đang `InProgress` mới được Suspend. Resume chỉ chuyển `Suspended → InProgress` trên cùng Mission đã Start, giữ thời điểm Start gốc. Bản ghi `Suspended` cũ chưa từng Start chỉ được Cancel. |
| FR-006 | `InProgress → Completed` giữ điều kiện role, tư liệu, tiến độ và snapshot của D-27. Các trạng thái đang mở trong hình có thể → `Cancelled` theo API Cancel, luật lý do và giải phóng tài nguyên hiện hành. |

## Bất biến và tham chiếu yêu cầu FROZEN

- **HC-01 (C-02)** Dùng role và vùng từ quyền phía BE, giữ kiểm tra Inspector Active được phân công và quyền nhánh SystemAdmin hiện hành. Tái sử dụng guard vùng và booking.
- **HC-02 (C-03/C-05)** Giữ snapshot bất biến, audit và `ApiResponse` camelCase. Check-in cần GPS thật. Khi đổi lịch, nếu kiểm tra lịch/tài nguyên thất bại thì Mission, booking và xác nhận cũ giữ nguyên.
- **HC-03 (C-07)** Chạy RED → LOCK → GREEN. Liệt kê chính xác ca test khóa cần thay thế và xin duyệt riêng nếu ngoài phạm vi phê duyệt đã ghi. Không mở khóa theo cả file.
- Giữ **BE-REQ-005 FR-006** về hủy và lập nhiệm vụ thay thế khi đã xác nhận đủ mà cần đổi lịch/đổi người. Bản nháp thay thế có giới hạn điều cấm `Postponed → PendingAcceptance` cho việc dời lịch trong khung MF01 hiện tại. Giữ readiness **FR-007**, Start **FR-008**, quyền vùng **BE-REQ-214** và Complete **BE-REQ-216 / D-27**.

## Hợp đồng hiện có

- Tạo từ MF01 và Dispatch ở [API index](../../docs/contracts/api-index.md:113). Dùng các route Mission hiện có cho accept/postpone, check-in, start, complete, suspend, resume và cancel.
- Reassign ở trạng thái còn được phép dùng route có `assignmentId` theo W-06. Dời lịch từ `Postponed` dùng `PUT /missions/{id}` hiện có theo hợp đồng FR-003 bên dưới. Phân biệt postpone cấp Mission và postpone assignment theo actor để không tạo route trùng W-10.
- BE chốt hợp đồng, xuất lại OpenAPI và API index, cập nhật RBAC matrix và HANDOFF trước khi FE triển khai. Luật hạn xác nhận của #199 và khóa upload của #196 vẫn là việc riêng.

## Quyết định đã duyệt

- **Q1 — MF01 khi dời lịch từ `Postponed`:** dùng nguyên MF01 hiện tại trong khung đã được đánh giá khi hồ sơ vẫn còn hiệu lực. Giữ ID Mission và mở lại bước xác nhận. Việc dời lịch không tạo hoặc đánh giá lại MF01.
- **Q2 — `Suspended` lịch sử:** với bản ghi chưa từng Start, thao tác được phép là Cancel. BE không tạo trạng thái `Suspended` trước Start và không dùng Resume để tính lại readiness.

### FR-003 — Hợp đồng dời lịch (Human Owner duyệt 2026-12-11)

- Giữ `PUT /api/v1/missions/{id}`. Nếu JSON không xuất hiện khóa lịch nào thì giữ nguyên DTO, validation, xử lý và response cũ. Nếu có ít nhất một khóa (`plannedStart` hoặc `plannedEnd`), kể cả `null`, dùng nhánh dời lịch; chỉ nhận đúng hai khóa này, không trộn trường sửa thông tin.
- Ví dụ: `{"plannedStart":"2026-12-12T01:00:00Z","plannedEnd":"2026-12-12T03:00:00Z"}`. Cả hai là ISO 8601 có hậu tố UTC rõ ràng (`Z` hoặc `+00:00`), với `now < plannedStart < plannedEnd`. Biên khung MF01 được tính bao gồm hai đầu. Không tạo hoặc đánh giá lại MF01; hồ sơ đang gắn phải tồn tại và có `ValidUntil > plannedStart` mới, không bắt buộc còn hiệu lực đến `plannedEnd`.
- Chỉ Manager có vùng trực tiếp hoặc SystemAdmin được dời Mission `Postponed` chưa từng Start. Giữ Mission ID, MF01 ID, nhân sự đang phân công, UAV, vùng, dự án và cột. Kiểm booking người/UAV trên khoảng nửa mở, không tính booking của chính Mission.
- Cập nhật lịch và booking, đặt lại đáp ứng của các phân công Active thành `Pending`, chuyển `PendingAcceptance` và lưu đúng một yêu cầu xác nhận mới mỗi thành viên. Hạn xác nhận tính theo luật Dispatch, không vượt quá `plannedStart` mới. Thay đổi trạng thái, booking, xác nhận và thông báo/outbox phải cùng thành công hoặc không thay đổi gì.
- Thành công: `200` với `ApiResponse` camelCase; `data` có `id`, `preMissionAssessmentId`, `status: "PendingAcceptance"`, `plannedStart`, `plannedEnd` và `confirmationDeadline` theo UTC.

| HTTP | Mã lỗi | Điều kiện |
|---|---|---|
| 400 | `PLANNED_WINDOW_REQUIRED` | Thiếu hoặc null một trong hai đầu thời gian. |
| 400 | `MIXED_MISSION_UPDATE` | Body dời lịch có thêm trường khác. |
| 400 | `INVALID_PLANNED_TIME` | Định dạng/múi giờ không hợp lệ, giờ bắt đầu không ở tương lai hoặc kết thúc không sau bắt đầu. |
| 409 | `MISSION_WINDOW_OUTSIDE_ASSESSMENT` | Một đầu lịch vượt khung MF01. |
| 409 | `ASSESSMENT_EXPIRED_OR_NOT_READY` | Không có MF01 đang gắn, không xác minh được hiệu lực hoặc `ValidUntil <= plannedStart` mới. |
| 409 | `RESOURCE_BOOKING_CONFLICT` | Xung đột lịch người/UAV, kể cả do ràng buộc DB phát hiện. |
| 409 | `INVALID_MISSION_STATE` | Không phải `Postponed` chưa Start; gồm gửi lại sau thành công. |
| 401/403/404 | Theo hợp đồng quyền hiện có | Chưa đăng nhập / sai role hoặc ngoài vùng / không có Mission. |
