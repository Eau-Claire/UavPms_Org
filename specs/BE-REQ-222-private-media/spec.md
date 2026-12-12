# BE-REQ-222 — Media private và URL có hạn

**Status** FROZEN cho triển khai local/test scope — Human Owner Bu, 12/12/2026 07:15 ICT qua Dot

**Risk Tier** 1

**Nguồn** [BE #197](https://github.com/Eau-Claire/UavPms_Org/issues/197) · [FE #89](https://github.com/Eau-Claire/UavPms_FE/issues/89)

## Yêu cầu

- **FR-001** — Giữ khóa đối tượng ổn định và đọc được bản ghi cũ. Với media do hệ thống quản lý, các response hiện có chỉ phát URL HTTPS có hạn sau khi kiểm role, vùng và assignment theo đối tượng.
- **FR-002** — Trình duyệt tải ảnh, ảnh thu nhỏ, frame, video và minh chứng qua URL được cấp; video giữ HTTP Range. Khi hết hạn, FE đọc lại endpoint đối tượng hiện có theo quyền hiện tại để lấy URL mới và khôi phục vị trí đang xem của video.
- **FR-003** — Tác vụ AI đọc đối tượng bằng SDK hoặc cấp URL mới ngay lúc chạy nếu contract Modal cần. PDF và tác vụ nội bộ dùng quyền dịch vụ theo luồng hiện có. Giữ nội dung lịch sử, không lưu URL ký vào DB, log hay sự kiện.
- **FR-004** — Sau khi consumer đã chạy qua trên stack cô lập, bucket thử từ chối HTTP ẩn danh với URL chưa ký. TTL cấu hình, mặc định 10 phút. Thu hồi quyền ngăn cấp URL mới. URL đã cấp còn có thể sử dụng tới TTL; không tuyên bố thu hồi tức thời. Giữ production nguyên trạng.

## Contract và bất biến

Tái dùng GET chi tiết nhiệm vụ/detections, danh sách review và các GET phụ thuộc người xem như anomaly, field report, ticket, giám sát/lịch sử cột, cùng các response upload/frame hiện có khi trả URL cho FE. Không đổi production bucket hoặc tạo API refresh trùng; không chạy migration nếu không cần.

**HC-01** Giữ C-01..C-07, quyền vùng, envelope và các luồng D-27/D-28. Chỉ thao tác dữ liệu thử trên stack riêng.

## Biên triển khai

Giữ converter EF tạo/lấy khóa ổn định. Chỉ ký ở biên response sau kiểm quyền của đối tượng, cho path thuộc bucket do hệ thống quản lý. Ký trực tiếp bằng host truy cập từ trình duyệt; tránh viết lại host/URI URL đã ký. Khóa nội bộ vẫn dùng cho worker, PDF và sự kiện. Kiểm Range với đường truy cập đã cấu hình và không log chuỗi query đã ký. [AWS S3 presigned URL](https://docs.aws.amazon.com/AmazonS3/latest/userguide/using-presigned-url.html)

Chỉ đổi policy trên bucket test sau khi kiểm đủ consumer. Nếu môi trường cần thay protected config hoặc credential chưa được cấp, ghi blocker và tiếp tục phần local được phép.
