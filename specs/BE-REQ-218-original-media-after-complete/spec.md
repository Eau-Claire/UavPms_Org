# BE-REQ-218 — Khóa upload tư liệu gốc sau Complete

- **Status** `FROZEN` — Human Owner Bu, 11/12/2026 23:38 ICT (qua Dot)
- **Risk Tier** Tier 1, upload media và chuyển trạng thái
- **Nguồn** [BE #196](https://github.com/Eau-Claire/UavPms_Org/issues/196), [FE #84](https://github.com/Eau-Claire/UavPms_FE/issues/84)

## Hành vi

- **FR-001** Khi người dùng có quyền upload tư liệu gốc gửi ảnh/video cho nhiệm vụ `Completed`, BE trả `409 MISSION_ORIGINAL_MEDIA_CLOSED`. Áp dụng cho SystemAdmin và Inspector/Analyst Active đúng phân công/vùng. Giữ mã lỗi xác thực, quyền và trạng thái ngoài `Completed`. Kiểm quyền trước khi trả trạng thái mới. Chặn trước lưu file, tạo media, tạo lượt AI hoặc báo thành công.
- **FR-002** Khi có upload đồng thời với Complete, quyết định theo trạng thái tại lần ghi nhận media. Media đã được chấp nhận trước Complete và công việc AI tương ứng vẫn hợp lệ. Nếu Complete đã thắng, lần upload bị từ chối và không để lại media, lượt AI hoặc object thừa. Tái sử dụng cơ chế giao dịch và kiểm đồng thời hiện có; tách rõ bằng chứng cho hai tuyến đang nhận upload.
- **FR-003** Khi mission `Completed`, FE ẩn hoặc khóa upload gốc và cảnh báo trước khi xác nhận Complete. Nếu BE trả `409 MISSION_ORIGINAL_MEDIA_CLOSED` do trạng thái đã đổi, FE giải thích, tải lại Mission và không báo upload thành công. Giữ điều kiện Complete và quyền hiện tại.
- **FR-004** Sau Complete, người có quyền vẫn đọc media, xem trạng thái AI, cắt frame, tạo lỗi từ tư liệu đã có, gắn hoặc sửa liên kết Tower/Span trước khi chốt lỗi, và Mark Clean/Confirm/Reject. Giữ idempotency phiếu bảo trì và upload minh chứng sửa chữa.

## Hợp đồng và bất biến

- **HC-01 (C-02/C-03)** Dùng quyền hiện có và kiểm ở BE. Không thay role, vùng, phân công, giới hạn file hoặc cách xử lý EXIF. Không log ảnh, file URL, thông tin đăng nhập hoặc tọa độ.
- **HC-02 (C-03/C-05)** Giữ envelope hiện hành và snapshot đã phát hành. Không migration. Kiểm luồng lưu MinIO/DB/AI khi từ chối; chỉ dọn object được tạo bởi chính lần ghi thất bại.
- **HC-03 (C-07)** Human Owner đã duyệt thay đúng kỳ vọng upload **gốc** của ca `Completed` trong `UploadMissionStateTests.cs`. Giữ các ca `InProgress`, `Suspended`, trạng thái trước bay và `Cancelled`. `UploadRequiresMissionTests.cs` và các test thẩm định D-17 giữ nguyên.

## Đường dẫn và phạm vi API

- W-03 giữ `POST /missions/{id}/media` làm tuyến chuẩn. Tuyến tương thích `POST /inspections/upload` dùng chung handler Operations. Tuyến tương thích `POST /ai-analysis/upload` có handler riêng trong AIInspection và vẫn nhận file gốc có `missionId`; phải áp cùng guard dù FE không dùng. Không thêm hoặc mở rộng route legacy.
- `POST /missions/{missionId}/media/{mediaId}/captured-frames`, `/mark-clean`, `/manual-anomalies` và API review hiện hành dùng tư liệu đã có, nằm ngoài guard upload gốc. `from-media` tiếp tục dùng media hiện hữu theo quyền và quy tắc hiện hành.
- Giữ D-27/D-28 và BE-REQ-205 FR-006 về điều kiện tư liệu trước Complete. #201 (kích thước file) và #197 (chính sách URL) là slice riêng.

## Duyệt cho TEST

Human Owner gửi `DUYỆT BE-REQ-218` qua Dot và cho phép thay đúng kỳ vọng của ca `Completed` theo HC-03.
