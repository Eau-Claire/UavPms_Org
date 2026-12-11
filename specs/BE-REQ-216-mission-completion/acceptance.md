# BE-REQ-216 — Gate 5

- **Approved By** Human Owner
- **Approved Date** 2026-12-11
- Viết và khóa test RED trước khi sửa code. Dùng Gate 5 in-process với JWT và DB PostgreSQL cô lập cho phần BE.

| Mã | Given / When / Then |
|---|---|
| FR-001 / HC-01 | Với nhiệm vụ `InProgress` và media đạt điều kiện, Inspector được giao đúng vùng và SystemAdmin ngoài vùng đều có thể Complete. Manager cùng vùng, Analyst, Technician và Inspector cùng vùng nhưng không được giao nhận `403`; Inspector đúng phân công ngoài vùng bị từ chối theo guard scope. Manager kiêm Inspector được phép khi đủ điều kiện Inspector. Thiếu JWT → `401`; ID không có → `404`. Start vẫn kiểm trạng thái và check-in theo luật cũ. |
| FR-002 / HC-01 | Mission thiếu media, media từ chuyến khác hoặc chỉ có media chưa đạt điều kiện → `409 MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW`, kể cả với SystemAdmin. Có ảnh/video AI Completed hoặc có media được Analyst thẩm định dù AI Failed → Complete có thể thành công. Trạng thái không cho Complete → `409 INVALID_MISSION_STATE`. |
| FR-003 / HC-02 | Nhiệm vụ có nhiều cột `Pending`, có media hợp lệ và chưa bấm đánh dấu cột. Khi Complete, mọi cột còn hiệu lực đã chọn được ghi nhận, tiến độ dự án được cập nhật, booking nhả và snapshot v1 được tạo. Client gửi `Skipped` tới route cũ → `409`, không đổi cột hoặc gửi thông báo bỏ qua. Payload JSON sai định dạng → `400`. FE không hiện thao tác từng cột; chỉ Inspector hợp lệ/Admin có thao tác Complete. |
| FR-004 / HC-02 | Khi xem cột chưa kiểm tra, cột chưa giao và cột được nhả sau khi hủy vẫn đủ điều kiện. Bản ghi bỏ qua cũ giữ dữ liệu lịch sử và vẫn theo quy tắc bay bù. Mission/snapshot đã phát hành giữ nguyên giá trị cũ. |
| HC-03 | Ghi nhận RED đúng nguyên nhân. Khóa test mới và giữ ca hồi quy cũ còn đúng. Các ca kỳ vọng cũ chỉ đổi trong phạm vi phê duyệt ghi trong `locked-tests.txt`. |

## Test đã khóa cần duyệt thay đổi

Human Owner đã duyệt đúng phạm vi bên dưới ngày 11/12/2026. Ghi lý do thay đổi từng ca vào `.claude/locked-tests.txt` trong bước TEST.

- `TargetInspectionProgressTests.cs`: chỉ các ca từng kỳ vọng hệ thống nhận `Skipped`, yêu cầu lý do hoặc phát audit/thông báo bỏ qua. Giữ các ca `Inspected`, trạng thái và quyền còn hợp lệ.
- `Be202InspectionProjectGate5Tests.cs`: chỉ ca `FR007_Q1A_ProgressAndMakeupTowers_SyncsInspectedOnComplete_ReturnsSkippedWithReason`. Chuyển phần kiểm thử lịch sử sang seed bản ghi cũ, kiểm thử riêng việc Complete tự ghi nhận cột ở chuyến mới. Giữ các ca ngoài FR-007.
- `Be205MissionCompleteAndMediaListGate5Tests.cs`: giữ kỳ vọng điều kiện media hiện hành. Thêm ca RBAC mới riêng cho `BE-REQ-216`.
