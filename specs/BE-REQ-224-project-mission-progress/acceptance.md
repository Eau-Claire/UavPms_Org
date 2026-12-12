# Acceptance — BE-REQ-224

**Status:** FROZEN · **Approved by/date:** Human Owner Bu / 2026-12-12 · **Gate:** Tier 1

| Mục | Given / When / Then |
| --- | --- |
| FR-001, HC-01 | Đợt có 2 Completed, 2 nhiệm vụ mở sau Dispatch, 1 Draft và 1 Cancelled. GET danh sách/chi tiết trả đúng 2/4, 50%, Draft 1, Cancelled 1; không phụ thuộc số cột, phân trang hay vùng gán của từng người trong roster. Thử đủ trạng thái sau Dispatch. |
| FR-001 | Chỉ Draft, chỉ Cancelled và đợt rỗng đều trả mẫu số 0, phần trăm null; chỉ đợt có Cancelled mới có bộ đếm hủy. |
| FR-002 | Lần lượt seed từng trạng thái mở, Draft và đợt không có Completed. Complete đợt trả 409, không đổi trạng thái/booking/audit đóng; nhánh không có Completed vẫn dùng Hủy theo luật cũ nếu đủ điều kiện. |
| FR-002 | Hai Completed và đã xử lý mọi Mission. Chạy riêng ca có hủy từng Dispatch và hủy legacy không rõ nguồn: cả hai đều 2/2, thiếu/sai lý do trả `400 EARLY_CLOSE_REASON_REQUIRED` theo hợp đồng hiện hành; lý do hợp lệ trả 200, ghi đúng người/thời điểm/lý do. Ca chỉ hủy từ Draft có bằng chứng không bắt buộc lý do. Nhiệm vụ trùng MF01/cột hoặc xuất hiện sau hủy không miễn yêu cầu. |
| FR-003, HC-01/02 | Inspector đúng quyền Complete với tư liệu đủ. Trạng thái thành Completed, tiến độ đợt tăng, booking giải phóng, snapshot thể hiện phạm vi, không ghi trạng thái cột mới. Inspected/Skipped và lý do cũ, ảnh, span, defect và phiếu giữ nguyên. Media thiếu vẫn 409; Manager đơn role vẫn 403. |
| FR-003/004 | Qua Gateway xuất PDF mới cho Mission có cột được giao, chưa có trạng thái Inspected và có minh chứng; PDF nêu tuyến/minh chứng, không có số cột đã kiểm tra hoặc tỷ lệ bao phủ theo cột. Kiểm payload và kết xuất PDF/snapshot lịch sử sau đổi code; giữ số liệu/định dạng cũ. Đợt đang mở có Completed trước cutover phải được tính, đợt đã đóng trước mốc vẫn giữ cơ sở cũ, đợt đóng sau mốc vẫn đọc cơ sở nhiệm vụ. Thử PUT legacy sau cutover, xác nhận lỗi không đổi cột, audit hoặc lịch sử. |
| HC-01 | Gate 5 JWT/PostgreSQL thật cho GET/Complete/Cancel liên quan: 401 thiếu phiên, 403 sai quyền/vùng, 404 ID không tồn tại theo thứ tự kiểm hiện hành, 400 JSON hoặc lý do sai, 409 sai trạng thái. |

### Phạm vi xử lý test khóa

- `Be202InspectionProjectGate5Tests.cs`, FR007 (`FR007_Q1A_CompleteRecordsPendingTowerAndPreservesLegacySkippedForMakeup`): thay kỳ vọng chỉ số 1/4 cột = 25% bằng 1/2 nhiệm vụ = 50%; chuyển assertion danh sách bay bù của case này sang kiểm trực tiếp `Skipped` và đúng lý do lịch sử trong DB, giữ kiểm cột đang giữ. FR008 (`FR008_CompleteAndCancel_BlockWhenDispatchedMissionsOpen_And_RequireEarlyCloseReasonBelow100Percent`): thêm fixture một Completed cho nhánh đóng thành công sau khi hủy nhiệm vụ đã Dispatch, giữ 400 `EARLY_CLOSE_REASON_REQUIRED` và toàn bộ assertion chặn, quyền và trường trả về. Ca không có Completed được test riêng.
- Giữ nguyên `Be202ProjectRulesUnitTests.cs` để kiểm chế độ lịch sử và biên độ dài.
- `Be216MissionCompletionGate5Tests.cs`, `FR003_CompleteRecordsAllSelectedTowersBeforeSnapshotAndRetiresSkipWrite`: đổi đúng assertion cả hai target thành Inspected và hậu tố “Đã kiểm tra” sang giữ nguyên target và có hai dòng tuyến trong snapshot mới; giữ các assertion 400/409, 200, số dòng và không phát thông báo Skipped.
- `TargetInspectionProgressTests.cs`, `AssignedInspector_MarksTargetInspected_AndGetsProgressCounts`: nếu đưa ca này sang chế độ mới, đổi kỳ vọng thành 409 và target/audit không đổi. Có thể giữ ca cũ cho chế độ tương thích rồi thêm RED riêng chế độ mới. `OnlyInspectedOrSkipped_IsAccepted` đang kiểm hai input `Pending` và `Done`; giữ nguyên. `Be206ReportsV3Gate5Tests.cs` tiếp tục kiểm tính bất biến PDF và nội dung cột/tuyến; thêm ca PDF mới trong file RED riêng.

### Gate sau duyệt

RED → LOCK trên Gate 5, test mục tiêu, Release build và solution `CI=true`. Xuất OpenAPI từ Gateway, tái sinh index, JUDGE độc lập. Kiểm hồi quy entry point bị đổi trên stack cô lập khớp SHA. Owner sẽ kiểm nghiệp vụ thủ công theo checklist; hoãn quét Playwright diện rộng. Ghi rõ ca chưa chạy. Chưa chạy ở PLAN.
