# BE-REQ-224 — Tiến độ đợt theo nhiệm vụ

**Status:** FROZEN · **Risk Tier:** 1 · **Baseline:** `e72eee7` · **FE:** FE-REQ-225
**Nguồn:** Human Owner / BA, 12/12/2026, `OWNER-APPROVAL-CAMPAIGN-PROGRESS-1212-1240`. Đã chốt nghiệp vụ và chuyển tiếp. Human Owner duyệt FROZEN và đúng ba ca BE khóa ngày 12/12/2026.

## Bất biến

- **HC-01 (C-02, C-05):** Quyền đọc, quyền vùng và quyền phân công giữ nguyên. Manager đúng vùng và SystemAdmin theo quyền hiện tại được đóng/hủy đợt. Complete Mission giữ quyền D-27, điều kiện tư liệu, transition D-28, thông báo và giải phóng booking.
- **HC-02 (C-03):** Giữ cột, khoảng cột, bằng chứng, defect/phiếu bảo trì, `Inspected`/`Skipped` đã lưu, snapshot/PDF đã phát hành. Cột vẫn là mốc tuyến và check-in. Giữ kiểm giao phạm vi, giữ/nhả cột khi Dispatch và khi kết thúc.
- **HC-03 (C-07):** Cần duyệt đích danh FR bị thay thế và assertion khóa trước RED. Media #197/#89 và DRAFT #198/#201 ngoài phạm vi.

## Yêu cầu

- **FR-001 — Thống kê đợt.** Khi đọc danh sách hoặc chi tiết, BE đếm theo Mission thuộc đợt trên toàn dữ liệu đợt sau kiểm quyền. Tử số là `Completed`. Mẫu số gồm nhiệm vụ đã Dispatch và chưa `Cancelled`. `Draft` không tính. Trả số `Cancelled` riêng. Khi mẫu số 0, trả số đếm 0 và phần trăm nhiệm vụ `null` để FE hiển thị “Chưa có nhiệm vụ”. Tính từ Mission, độc lập với số cột và phân trang.
- **FR-002 — Đóng đợt.** Khi đóng đợt Active, BE chỉ cho thành công nếu mọi nhiệm vụ đã kết thúc, kể cả đã xử lý hết nháp, và có ít nhất một Completed. Nhiệm vụ mở gồm PendingAcceptance, Confirmed, Ready, InProgress, Postponed và Suspended. Manager xử lý nháp bằng Dispatch theo luồng hiện có rồi đưa về trạng thái cuối, hoặc Hủy nháp theo quyền hiện có. Đóng đợt không tự sửa/hủy nhiệm vụ con. Bắt buộc lý do giảm phạm vi nếu có nhiệm vụ hủy từng Dispatch hoặc legacy không rõ đã Dispatch, kể cả 2/2 và 100%. Hủy nháp có bằng chứng chỉ đếm riêng. Không suy đoán nhiệm vụ thay thế. Lưu lý do cùng dấu vết đóng đợt. Nếu không có Completed, dùng Hủy đợt theo điều kiện/quyền hiện hữu. Không đổi luồng Hủy đợt.
- **FR-003 — Complete Mission.** Khi Complete hợp lệ, coi phạm vi cột đã giao của Mission là phạm vi đã thực hiện. Giữ tập cột/khoảng cột và tư liệu gắn với nó. Không ghi trạng thái tiến độ từng cột mới, không ghi bộ đếm tiến độ theo cột, không phát sinh luồng bay thiếu/bù. Snapshot/PDF mới thể hiện tuyến được giao và minh chứng, không suy diễn “0 cột đã kiểm tra”, không tính tỷ lệ bao phủ từ trạng thái cột và không sinh `Inspected` giả. Giữ bảo vệ phạm vi đã thực hiện qua quan hệ Completed ↔ mục tiêu, đồng thời giữ các guard bảo vệ dữ liệu lịch sử.
- **FR-004 — Chuyển tiếp.** Các đợt còn mở tại mốc chuyển đổi tính bằng toàn bộ nhiệm vụ đang liên kết, gồm cả Completed trước mốc. Đợt đã đóng/hủy trước mốc giữ cách đọc và số liệu cũ. Đợt đóng theo luật mới tiếp tục đọc chỉ số nhiệm vụ. Giữ giá trị cũ từ nguồn lịch sử hiện có và giữ PDF/snapshot đã phát hành nguyên vẹn. Đồng bộ BE/FE khi chuyển cơ sở tính.

## Nguồn dữ liệu và giới hạn suy luận

- `Mission.ProjectId` xác định đợt. D-28 tạo Draft, Dispatch thành PendingAcceptance và cập nhật booking. Dùng danh sách trạng thái sau Dispatch gồm PendingAcceptance, Confirmed, Ready, InProgress, Postponed, Suspended và Completed làm tiêu chí mẫu số; xác minh ca legacy trên dữ liệu kiểm thử. Schema `Mission` không có `DispatchedAt`. `StartedAt` không bao phủ nhiệm vụ chỉ mới gửi xác nhận và `ConfirmationDeadline` có thể null; sự hiện diện của assignment cũng không chứng minh đã Dispatch. Thống kê đếm riêng toàn bộ Cancelled thuộc đợt, kể cả nháp đã hủy.
- `CancelMissionAsync` biết `wasDraft` khi xử lý, giải phóng booking và gỡ `PreMissionAssessmentId`. Audit `MISSION_CANCELLED` hiện ghi payload rỗng. Đề xuất ghi trạng thái ngay trước hủy vào payload audit của ca hủy mới, cùng lần lưu và không thêm bảng/cột. Với ca legacy chỉ bỏ điều kiện lý do khi có bằng chứng dương tính hủy từ Draft; thiếu bằng chứng lấy nhánh legacy của FR-002. Không suy luận từ vắng sự kiện Dispatch. Cùng MF01, cột, UAV, tiêu đề, lịch hoặc số lượng không đủ chứng minh hai nhiệm vụ thay thế nhau.

## Contract và thứ tự phát hành (đề xuất)

- Mở rộng đúng `GET /projects`, `GET /projects/{id}` và response của `POST /projects/{id}/complete` (API index dòng 74, 76, 80). Dữ liệu bổ sung dự kiến gồm `progressBasis`, `completedMissionCount`, `eligibleMissionCount`, `cancelledMissionCount`, `draftMissionCount`, `missionProgressPercent` và điều kiện đóng/lý do do BE tính. Giữ ngữ nghĩa các trường tower cũ, không đổi ngầm `progressPercent`. Giữ request `earlyCloseReason` và kiểm độ dài hiện hữu 10–500 ký tự; chốt mã lỗi nghiệp vụ trong contract FROZEN. Giữ envelope và trạng thái lỗi HTTP hiện hành.
- Đề xuất một mốc UTC cố định được cấu hình đồng nhất khi phát hành; BE dùng `ClosedAt` để phân biệt đợt đã đóng trước mốc và đợt đóng theo luật mới. Đợt cuối legacy thiếu `ClosedAt` giữ cơ sở lịch sử. Không dùng thời điểm restart làm mốc. Snapshot mới mang dấu hiệu payload tuyến được giao riêng để trình PDF phân biệt với payload kết quả cột cũ, không sửa snapshot cũ.
- Giữ cấu trúc route. `POST /missions/{id}/complete` (dòng 110) bỏ ghi tiến độ cột tại mốc chuyển đổi. Với `PUT /missions/{id}/targets/{towerId}/inspection` (dòng 132), sau mốc trả 409 cho yêu cầu ghi hợp lệ theo hình dạng cũ và giữ kiểm tra 400 với body sai. Giữ `GET /projects/{id}/makeup-towers` (dòng 81) tạm để tương thích đọc lịch sử, FE mới bỏ gọi. Không cho kết quả đọc legacy điều khiển bay bù ở FE mới.
- BE bổ sung hợp đồng trước, vẫn giữ hành vi cũ trong giai đoạn tương thích. FE tích hợp theo SHA BE và xác minh contract. Chuyển luật Complete/đóng đợt, chỉ số mới và ngừng ghi qua route legacy cùng một mốc đã đồng bộ. Nếu không có cách giữ hai chế độ từ cơ chế phát hành hiện hữu, phát hành phối hợp BE/FE, không đổi hành vi khi FE cũ còn phụ thuộc. Xuất Gateway OpenAPI/API index và thêm delta HANDOFF ở VERIFY. Không thêm route hoặc migration trong đề xuất này.

## Phạm vi thay thế được duyệt theo C-07

Thay phần bay bù của BE-REQ-202 FR-005/FR-007, điều kiện đóng theo tỷ lệ cột của FR-008, ghi mới tiến độ từng cột và danh sách bay bù của BE-REQ-216 FR-003/FR-004. Với BE-REQ-206 FR-002, chỉ đổi nội dung phần tuyến trong snapshot mới, giữ thời điểm tạo snapshot và định dạng lịch sử. Xem test khóa cụ thể trong acceptance.
