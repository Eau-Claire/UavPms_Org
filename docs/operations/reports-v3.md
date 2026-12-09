# BE-REQ-206: chuẩn bị xuất PDF và nâng schema

## Font và đơn vị
- Windows tự lấy Times New Roman nếu đủ bốn biến thể. Trên Linux/CI/Docker không có font đó thì dùng Liberation Serif (hỗ trợ tiếng Việt), nhúng sẵn ở assembly. Không cần apt hoặc mount font để chạy mặc định. Bốn tệp không sửa lấy từ Debian fonts-liberation2 2.1.5-1, giấy phép SIL OFL 1.1 đính kèm.
- Nếu cần dùng đúng Times New Roman trên Linux, mount thư mục chỉ đọc có bộ font được cấp phép (`times.ttf`, `timesbd.ttf`, `timesi.ttf`, `timesbi.ttf`) và đặt `Reports__FontDirectory` thành đường dẫn trong container (ví dụ `/run/report-fonts`). Không đưa font thương mại vào git/image.
- Chỉ đặt `Reports__IssuerName` nếu tên đơn vị được phép dùng; mặc định UAV-PMS, không giả chữ ký/con dấu. Đây là mẫu đồ án tham chiếu Phụ lục I Nghị định 30/2020/NĐ-CP; bản dùng Liberation Serif không được mô tả là đúng yêu cầu font Times New Roman nguyên văn.
- Font chỉ được chọn ở lần Xuất đầu tiên; lần tải sau trả đúng PDF đã lưu.

## Migration: biệt lập, backup và rollout
- Migration duy nhất nằm trong OperationsService. Đây là thay đổi schema bất tương thích với BE cũ còn ghi bảng cảnh báo và đọc lịch cũ, không dùng rolling deploy xen phiên bản.
- Trước khi deploy, chỉ khi Human Owner duyệt: dừng writer cũ, lưu backup PostgreSQL đã kiểm chứng có thể phục hồi (bao gồm `AlertEscalations`, `EmergencyAlerts`, `InspectionSchedules`), áp đúng migration qua GitHub Actions rồi chạy stack mới. Không áp tay. `IncidentReports`, lịch sử Reports/MaterialLogs và scalar `Missions.ScheduleId` được giữ.
- Nếu phải rollback, không chạy Down để giả khôi phục dữ liệu. Dừng writer, lập phương án phục hồi sao lưu và đối soát dữ liệu phát sinh sau thời điểm chụp trước khi quay lại bản app cũ.
- Smoke: hoàn tất một mission, đóng một phiếu ngoài mission, dùng Manager đúng vùng xuất/tải PDF hai lần, kiểm hash; Manager ngoài vùng không tải được, Analyst nhận 403; kiểm tra GET/POST incidents vẫn chạy.
