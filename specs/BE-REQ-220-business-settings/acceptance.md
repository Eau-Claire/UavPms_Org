# BE-REQ-220 — Nghiệm thu

**Status** FROZEN cho hai khóa MF01 có biên đã xác minh

**Approved by/date** Human Owner Bu, 12/12/2026 07:15 ICT qua Dot.

1. Đổi `Assessment:ValidityHours` hoặc `Assessment:ReserveBatteryPercent`, chạy consumer MF01, đổi lại bằng giá trị trước khi thử và xác nhận audit.
2. Thử PUT sai kiểu/biên, 401/403 và GET key không tồn tại; giá trị/audit thành công trước đó giữ nguyên. Kiểm chính xác biên 1/168 giờ và pin dự phòng >0/<100, gồm giá trị không hữu hạn.
3. Chạy kiểm seeder thiếu dòng, dòng đã chỉnh, dòng đã xóa mềm và cache theo consumer.
4. FR-005 kiểm biên trong ô nhập (hiệu lực 0/1/168/169 giờ; pin 0/100 không nhận, có giá trị phân số hợp lệ sát hai biên), vị trí đơn vị/biên và lỗi tiếng Việt tại ô. Giá trị sai không phát PUT. PUT bị BE từ chối giữ bản nháp và giá trị đang lưu, có lỗi BE, không toast thành công hay sửa giá trị đã lưu.

Kiểm hồi quy luồng hiện có và ghi rõ bằng chứng test tự động, JUDGE độc lập và UAT theo SHA. Ca thiếu hạ tầng ghi chưa chạy.

Check-in 100 m và thay đúng ca khóa cũ đã được Owner duyệt. Rule GPS cùng RED/VERIFY/UAT sẽ được bàn giao riêng sau MF01.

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
