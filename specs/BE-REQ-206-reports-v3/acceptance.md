# [BE-REQ-206] Gate 5 — Reports V3

- **Status**: `FROZEN`
- **Approved By / Date**: Human Owner (Bu), 2026-12-09; duyệt cả Q1–Q3
- **Risk Tier**: 1. Sau duyệt, RED đúng hành vi → LOCK riêng → GREEN; không viết test hoặc triển khai trong PLAN.

| Mã | Given / When / Then | Kiểm chứng |
|---|---|---|
| FR-001 / HC-01 | JWT thật: anonymous 401; mỗi role Inspector/Analyst/Technician 403 cho tất cả report actions, kể cả generate/download/statistics; Manager đúng vùng 200, khác vùng/cha-only/no scope không thấy trong list/statistics, ID ngoài phạm vi 404, tạo nguồn ngoài scope 403; Admin không scope và multi-role Manager+Analyst truy cập đúng quyền; thu hồi scope chặn tải lại | Ops Integration Gate 5, HTTP |
| FR-002 | Mission hợp lệ hoàn tất → v1 có đúng 1 nguồn, vùng và dữ liệu/audit tại mốc; chưa hoàn tất, cancelled, standalone không có bản; thao tác tạo phiên bản mới qua POST rõ ràng sinh ID/v2, không ảnh hưởng v1 | Ops Integration + PDF stability kiểm cùng FR-004 |
| FR-003 | Close phiếu có proof/note → đúng một v1 cả khi không có mission/project (Tower hoặc Span); Assigned/submitted/rework/Cancelled không sinh; lưu đúng dữ liệu nghiệm thu | Ops Integration |
| FR-004 | Xuất PDF v1, chỉnh tên/tình trạng dữ liệu nguồn, tải lại sau restart/đổi thời điểm → SHA-256 PDF và JSON v1 giống cũ; render lỗi không ghi PDF hỏng và không rollback lifecycle, chạy lại dùng đúng JSON; GET chưa phát hành 409, ID không có 404, format/body sai 400, sửa/xóa bản V3 409; không đọc live khi snapshot thiếu/hỏng | HTTP + PostgreSQL thật + file SHA |
| FR-005 / HC-02 | Xuất PDF cả hai loại trên image Linux; A4, đúng font nhúng, dấu tiếng Việt đọc được (trích chữ và kiểm trực quan), quốc hiệu/tiêu ngữ và ngày UTC+7 ở biên ngày, trang dài không cắt dòng, không “N/A”/URL bí mật/chữ ký giả; nội dung hai loại khác nhau đúng mẫu duyệt | Unit render + smoke PDF từ image |
| FR-006 | Fresh + upgrade DB từ migration ngay trước với dữ liệu đại diện: đúng bảng được duyệt biến mất; Report cũ/JSONB, incident chưa retire và dữ liệu khác giữ nguyên; reject defect và GIS priority vẫn chạy; không còn code/runtime cần bảng đã drop | PostgreSQL Testcontainers `CI=true`, test migrate thật thay vì EnsureCreated |
| FR-007 / HC-03 | Gateway contract: dùng đúng route hiện có, kiểm 200/201 application/pdf hoặc envelope đúng tùy route, 400/401/403/404/409, mã lỗi được docs hóa và không có route trùng; FE biết khi nào Generate/Download | Gateway smoke + diff OpenAPI/index/RBAC/HANDOFF |

- Hợp đồng: `./scripts/export-openapi.ps1 -GatewayBaseUrl http://localhost:5194` với stack local đúng branch; xuất file theo cờ repo rồi chạy `node scripts/sync/generate-api-index.mjs`. Không dùng server ngoài không được duyệt.
- Gate cuối: `dotnet build UavPms.sln -c Release --no-restore`; PowerShell `$env:CI='true'; dotnet test UavPms.sln -c Release --no-build`. Thiếu Docker/fixture thì ghi chưa verify, không PASS giả.
- File lock cũ giữ nguyên cho đến khi Human Owner duyệt đích danh phạm vi §5 spec. Không migrate shared/prod, không sửa CI, không stage UserSecretsId.
