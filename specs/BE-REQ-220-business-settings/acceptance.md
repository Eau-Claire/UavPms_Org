# BE-REQ-220 — Nghiệm thu

**Status** FROZEN cho hai khóa MF01 có biên đã xác minh

**Approved by/date** Human Owner Bu, 12/12/2026 07:15 ICT qua Dot.

1. Đổi `Assessment:ValidityHours` hoặc `Assessment:ReserveBatteryPercent`, chạy consumer MF01, đổi lại bằng giá trị trước khi thử và xác nhận audit.
2. Thử PUT sai kiểu/biên, 401/403 và GET key không tồn tại; giá trị/audit thành công trước đó giữ nguyên. Kiểm chính xác biên 1/168 giờ và pin dự phòng >0/<100, gồm giá trị không hữu hạn.
3. Chạy kiểm seeder thiếu dòng, dòng đã chỉnh, dòng đã xóa mềm và cache theo consumer.
4. FR-005 kiểm biên trong ô nhập (hiệu lực 0/1/168/169 giờ; pin 0/100 không nhận, có giá trị phân số hợp lệ sát hai biên), vị trí đơn vị/biên và lỗi tiếng Việt tại ô. Giá trị sai không phát PUT. PUT bị BE từ chối giữ bản nháp và giá trị đang lưu, có lỗi BE, không toast thành công hay sửa giá trị đã lưu.

Kiểm hồi quy luồng hiện có và ghi rõ bằng chứng test tự động, JUDGE độc lập và UAT theo SHA. Ca thiếu hạ tầng ghi chưa chạy.

FR-006 (đã duyệt riêng): test khóa `CheckIn_RequiresGps_WithinRadius_AndErrorDoesNotEchoCoordinates` tại fallback kiểm 99 m được chấp nhận, 101 m bị từ chối và thông báo `100m`. Giữ trước/sau phần không GPS, không hữu hạn, tên mã lỗi và không lộ tọa độ. Smoke cấu hình hiện có vẫn dùng override hợp lệ, giữ trạng thái D-28. Rule GPS cùng RED/VERIFY/UAT bàn giao riêng sau MF01.

## Bằng chứng vòng JUDGE và UAT MF01

- BE 33/33 test mục tiêu và hồi quy. FE 18/18 sau một vòng sửa JUDGE, gồm PUT lỗi đến sau khi chuyển sang ô khác. Giữ các test khóa và REST/RBAC hiện hữu.
- BE Release build PASS và full `CI=true` **1.390/1.390 PASS**, 0 skip, khi chạy riêng sau khi dừng stack UAT để tránh thiếu bộ nhớ.
- Trên DB clone `uavpms_uat_0715`, seed hiệu lực 168 giờ và pin dự phòng 20%. BE từ chối `169` giờ với 400 và giữ `168`. Browser hiện biên tại ô, `100%` không phát PUT, lưu `25%` trả 200 và ước tính GIS tiếp theo dùng `25%`. Khôi phục `20%`; API và consumer dùng lại `20%`. Audit có đúng một dòng cho `20→25` và một dòng cho `25→20`.

## Tóm tắt luồng để bảo vệ code

1. Seeder thêm hai key MF01 còn thiếu cùng kiểu dữ liệu, bỏ qua dòng đã cấu hình và dòng xóa mềm.
2. API System Settings hiện có giữ quyền SystemAdmin; validator kiểm đúng hai key trước khi ghi DB.
3. Dữ liệu legacy giữ fallback hoặc trần đã có ở consumer, không âm thầm sửa giá trị đang lưu.
4. FE nhóm hai key vào Pre-Mission, hiện biên cạnh input và chặn PUT sai ngay tại ô.
5. Khi BE từ chối, FE giữ bản nháp và giá trị đã lưu. Lỗi về chậm không gắn sang dòng khác.
6. Consumer MF01 đọc lại cấu hình hợp lệ; UAT xác minh ước tính và audit trên DB clone đã khôi phục.

## UAT GPS 100 m · FR-006

- RED `d572fe9`: đúng một ca khóa đổi từ 49/51/50 m sang 99/101/100 m theo duyệt Owner. `CI=true` xác minh 1 RED báo giới hạn cũ 50 m và 1 PASS ca Start. Sau CODE, 28/28 test BE-REQ-005/BE-REQ-217 PASS; JUDGE độc lập PASS sau khi loại cấu hình không hữu hạn tại check-in.
- UAT Gateway loopback `:15394`, DB clone `uavpms_uat_gps`: chưa cấu hình thì 101 m bị từ chối 400 với giới hạn 100 m. Override 75 m vẫn từ chối 99 m đúng giới hạn 75 m. Giá trị không hữu hạn dùng fallback, 101 m bị từ chối và 99 m được nhận `200`, nhiệm vụ `Ready`. Lỗi chỉ trả khoảng cách/giới hạn. DB UAT gốc và production giữ nguyên.

### Tóm tắt luồng GPS để bảo vệ code

1. Inspector đã xác nhận gọi route check-in hiện hữu với GPS hợp lệ.
2. BE giữ xác thực, phân công và trạng thái Confirmed.
3. Backend lấy tọa độ cột thứ nhất theo thứ tự nhiệm vụ.
4. Đọc bán kính từ SystemSettings; thiếu hoặc không hữu hạn dùng mặc định 100 m.
5. Haversine so với bán kính hiệu lực; ngoài biên trả mã cũ và giới hạn, không trả tọa độ.
6. Check-in đúng biên giữ luồng Ready; FE dùng BE làm nguồn quyết định.
