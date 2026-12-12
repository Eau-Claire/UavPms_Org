# BE-REQ-220 — SystemSettings có hiệu lực trong luồng nghiệp vụ

**Status** FROZEN cho phần MF01 đã xác minh — Human Owner Bu, 12/12/2026 07:15 ICT qua Dot

**Risk Tier** 2

**Nguồn** [BE #200](https://github.com/Eau-Claire/UavPms_Org/issues/200) · [FE #86](https://github.com/Eau-Claire/UavPms_FE/issues/86)

## Yêu cầu

- **FR-001** — Lập danh mục các tham số trong issue theo key, đơn vị, trần, nơi đọc và thời điểm có hiệu lực. Bao phủ gió, pin/RF, GPS, hiệu lực MF01/kiểm định, ước lượng chuyến, hạn xác nhận, SLA, nhắc hạn và ngưỡng AI. Đối chiếu tham số upload với BE-REQ-221.
- **FR-002** — Seeder thêm `Assessment:ValidityHours` (168, giờ nguyên) và `Assessment:ReserveBatteryPercent` (20, phần trăm), chỉ khi thiếu. Giữ giá trị đã chỉnh, bản ghi xóa mềm, hai khóa nhắc hạn hiện có và giá trị mặc định nghiệp vụ.
- **FR-003** — `PUT /system-settings/{key}` kiểm `Assessment:ValidityHours` là số nguyên 1–168 và `Assessment:ReserveBatteryPercent` là số hữu hạn thỏa `0 < giá trị < 100`. Giá trị sai trả 400 và giữ cấu hình đang chạy. FE hiển thị đúng đơn vị và ràng buộc. Đường đọc giữ fallback/trần cho dữ liệu cũ. Không đổi hợp đồng và hành vi PUT trên key ngoài hai khóa đã chốt.
- **FR-004** — Chỉ SystemAdmin sửa; kiểm ghi audit và hiệu lực sau lưu. Consumer đọc trực tiếp thấy giá trị ở lần thực hiện tiếp theo; kiểm cửa sổ cache của consumer có cache. Giữ demo SLA và Nhật ký đã đạt.
- **FR-005** — Khi sửa hai khóa MF01, FE hiển thị đơn vị và biên đã xác minh cạnh ô nhập, hiện lỗi tiếng Việt tại ô ngay khi giá trị sai và chặn PUT. Khi BE từ chối, giữ bản nháp và giá trị đang lưu, hiện lỗi từ BE và không báo thành công. Không âm thầm ép giá trị. Chỉ hiển thị giá trị thực thi riêng nếu có nguồn xác thực từ BE; không tính trần thực thi ở FE.
- **FR-006 (C-07 supersede BE-REQ-005 FR-007 về mặc định)** — Khi không có giá trị `Mission:CheckInGeofenceRadiusMeters` hợp lệ, BE dùng bán kính 100 m (tính cả biên) quanh cột số 1. Khi DB có giá trị hợp lệ, giữ lựa chọn hiện có. Giữ bắt buộc GPS, quyền/luồng trạng thái và lỗi chỉ chứa khoảng cách/giới hạn. Owner duyệt đúng ca khóa đã nêu, không mở khóa test khác. Không ghi đè cấu hình production hoặc mở chỉnh GPS trong UI khi chưa có biên đã xác minh.

## Contract và bất biến

GET/PUT `/system-settings/{key}` và GET `/system-settings` hiện có. Giữ các khóa bí mật, xác thực và thông số hạ tầng ngoài chức năng chỉnh sửa của slice; `Ai:TimeoutSeconds` tiếp tục ẩn khi chưa có consumer nghiệp vụ được chốt.

**HC-01** Giữ C-01..C-07, quyền vùng, envelope và các luồng D-27/D-28. Chỉ thao tác dữ liệu thử trên stack riêng.

## Điểm cần chốt

Owner chốt check-in 100 m và duyệt riêng phạm vi ca khóa `Be005MissionFlowTests.CheckIn_RequiresGps_WithinRadius_AndErrorDoesNotEchoCoordinates`. BE-REQ-005 FR-007 hiện ghi 50 m; phần GPS sẽ có mốc RED và CODE riêng, giữ review/kiểm thử của hai khóa MF01 độc lập. Các khóa gió/tốc độ/tách chuyến/spacing/phút mỗi cột chưa có đủ biên an toàn để mở chỉnh. Nhắc hạn, AI, các nhóm còn lại chỉ audit; giữ bằng chứng SLA và nhật ký đã đạt. Dung lượng upload thuộc BE-REQ-221 đang DRAFT.
