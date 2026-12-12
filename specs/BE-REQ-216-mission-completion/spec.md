# BE-REQ-216 — Đơn giản hóa hoàn thành nhiệm vụ bay

- **Status** `FROZEN` — Human Owner duyệt ngày 11/12/2026
- **Risk Tier** `Tier 1` (RBAC, chuyển trạng thái)
- **Owner / Approver** Human Owner
- **Phạm vi** OperationsService và màn nhiệm vụ FE, luồng MF02–MF03.

## Yêu cầu

- **FR-001** Khi gọi `POST /missions/{id}/complete`, OperationsService chỉ cho `SystemAdmin` hoặc `Inspector` được phân công Active đúng vai trò và thuộc vùng trực tiếp của nhiệm vụ hoàn thành. Tài khoản chỉ có role `Manager` nhận `403` kể cả cùng vùng. Tài khoản đa role được thực hiện theo nhánh `Inspector` nếu đủ điều kiện. `POST /missions/{id}/start` giữ luật hiện hành và các điều kiện bắt đầu đang áp dụng.
- **FR-002** Khi hoàn thành nhiệm vụ `InProgress`, BE yêu cầu ít nhất một `InspectionMedia` còn hiệu lực của chính nhiệm vụ đã hoàn tất AI hoặc đã được Analyst thẩm định (`Clean` hoặc `HasAnomalies`). Thiếu tư liệu đạt điều kiện trả `409 MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW`. Giữ luồng thẩm định tay khi AI thất bại.
- **FR-003** Khi Complete thành công, BE ghi nhận toàn bộ cột đã chọn của chuyến bay mới là `Inspected`, đồng bộ tiến độ các cột thuộc dự án và chụp bản v1 trong cùng lần ghi trạng thái. FE hiển thị luồng chọn cột → bắt đầu → gửi ảnh/video → hoàn thành, bỏ nút đánh dấu từng cột và nút bỏ qua. Dự thảo giữ route cập nhật từng cột cho client cũ gửi `Inspected` và trả `409 INVALID_TARGET_STATUS` nếu gửi `Skipped`; đồng bộ FE bỏ gọi route này trong luồng bay.
- **FR-004** Cột chưa được kiểm tra vì chưa được giao hoặc nhiệm vụ bị hủy vẫn được xét qua danh sách cột chưa kiểm tra của dự án. Giữ trạng thái và lý do `Skipped` đã lưu trước khi áp dụng thay đổi, kể cả trên chuyến đang bay; các cột này tiếp tục đủ điều kiện bay bù theo luật dự án khi được nhả khóa. Không ghi lại chuyến đã hoàn thành hoặc snapshot đã phát hành.

## Bất biến

- **HC-01 (C-02)** Quyền lấy từ JWT đã xác thực. `SystemAdmin` có quyền bắt đầu/hoàn thành qua mọi vùng, vẫn áp dụng trạng thái và điều kiện tư liệu. Sử dụng lại kiểm tra vùng và phân công của OperationsService.
- **HC-02 (C-03, C-05)** Giữ snapshot bất biến và `ApiResponse` camelCase. Giữ các hiệu ứng Complete hiện hành gồm giải phóng UAV, booking, audit và thông báo vòng đời.
- **HC-03 (C-07)** Chạy RED → LOCK → GREEN. Chỉ cập nhật ca kiểm thử cũ có kỳ vọng bị thay thế sau khi Human Owner duyệt phạm vi cụ thể.

Human Owner đã duyệt phạm vi sửa test khóa liệt kê tại [Gate 5](acceptance.md#test-đã-khóa-cần-duyệt-thay-đổi) ngày 11/12/2026.

## Hợp đồng hiện có

- `POST /missions/{id}/complete` và `POST /missions/{id}/start` tại dòng 110 và 130 của `docs/contracts/api-index.md`. Cập nhật quyền Complete tại `rbac-matrix.md` và FE.
- `PUT /missions/{id}/targets/{towerId}/inspection` tại dòng 132. Cập nhật đầu vào `status` và phản hồi lỗi cho hành vi bỏ qua cột.
- `GET /projects/{id}/makeup-towers` tại dòng 81. Giữ dữ liệu lịch sử và hợp đồng đọc. `PUT /missions/{id}/towers` tại dòng 133 giữ là bước chọn cột trước Dispatch.
- Dùng schema hiện hành. Sau VERIFY, xuất OpenAPI, tái sinh API index và cập nhật HANDOFF. Rà tài liệu sự kiện trước khi ngừng phát thông báo bỏ qua cột từ luồng này.

## Phạm vi thay thế nội dung FROZEN

- **BE-REQ-202 FR-005, FR-007 (Q1)** thay cách ghi nhận cột ở chuyến hoàn thành mới. Giữ luật giữ/nhả cột, công thức tiến độ, lịch sử bỏ qua và điều kiện đóng dự án FR-008.
- **BE-REQ-205 FR-006** bỏ quyền Complete theo nhánh `Manager`, giữ điều kiện tư liệu. **BE-REQ-214 FR-003** cập nhật riêng quyền ghi của Complete và bỏ thao tác `Skipped`; giữ quyền đọc và các hành động quản lý khác.
- **BE-REQ-005 FR-008** vẫn áp dụng điều kiện Start, giải phóng tài nguyên và tính bất biến sau Complete. **BE-REQ-206 FR-002** vẫn chụp snapshot khi Complete.

## Ngoài phạm vi

- Chặn upload media gốc sau Complete thuộc [BE #196](https://github.com/Eau-Claire/UavPms_Org/issues/196) và [FE #84](https://github.com/Eau-Claire/UavPms_FE/issues/84). Luật deadline phân công, thay đổi SystemSettings, MQTT, MinIO và xử lý yêu cầu duyệt defect đồng thời là các việc riêng.
