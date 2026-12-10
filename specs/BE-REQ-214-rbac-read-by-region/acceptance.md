# BE-REQ-214 — Acceptance và Gate 5

- **Status** FROZEN · Tier 1 · 2026-12-10
- **Approved by / Date** Human Owner · 2026-12-10. Duyệt Q1–Q3 và đúng bảy file test khóa đã nêu. Giữ BE-REQ-209 FR-003 và Be209TwoLevelRegionGate5Tests.cs.
- **Trạng thái xác minh** Khảo sát tĩnh trên `b4c7ed9`. Chưa chạy test ở PLAN.

## Bảng Given / When / Then

Dùng JWT ký trong fixture hiện có và hai vùng Ward/Commune khác nhau dưới một vùng cha, cộng một scope legacy cấp 1 cho Q1. Phủ từng role thực thi bằng tham số hóa. Tạo riêng caller đúng vùng thiếu assignment, caller đúng assignment thiếu vùng, caller sai role assignment, caller bị thu hồi quyền, Manager không scope và caller đa vai trò. Chụp dữ liệu trước/sau ở các ca từ chối ghi.

| Mã | Given / When / Then | Gate 5 dự kiến |
|---|---|---|
| FR-001 | **Given** caller được giao cột/span ở B và một lỗi/phiếu khác cũng neo tại đó. **When** đọc tài sản, spatial query, GIS và lịch sử. **Then** chỉ có đúng neo và bản ghi con được phép, kể cả thống kê; Manager chỉ có scope A không nhận bản ghi B. Kiểm GET 404 ngoài quyền, parent không kéo child và bộ lọc vùng không mở rộng kết quả. | Ops HTTP + PostgreSQL/PostGIS. |
| FR-002 | **Given** cùng vùng nhưng chưa phân công, đúng phân công ngoài vùng, sai role và ngoài cả hai. **When** GET mission list/detail, media list/detail, roster và monitor. **Then** hai nhánh hợp lệ theo Q2 trả dữ liệu đồng nhất, Draft và project DTO theo quyết định, trường V3 và media không lỗi được giữ đầy đủ. `/my` không chứa toàn bộ mission cùng vùng. Thêm check MF01 list/detail đúng phạm vi. | Ops HTTP + PostgreSQL. |
| FR-003 | **Given** đúng vùng thiếu phân công, mất vùng nhưng còn phân công, role JWT lệch assignment, Manager+role thực thi và caller đúng cả hai. **When** accept/postpone/confirm/check-in, start, tiến độ cột và các action dùng chung guard. **Then** nhánh không đủ quyền trả 403/404, không đổi roster, trạng thái, log nghiệp vụ hay notification. Nhánh đủ quyền vẫn đi luồng hiện hành. GPS/payload sai trả 400 khi đã qua guard. | Ops HTTP + PostgreSQL, kiểm hoạt động của các caller dùng chung guard. |
| FR-004 | **Given** lỗi/media thuộc mission B nhưng neo tài sản A, một báo độc lập và một STD-. **When** đọc anomaly list/pending/detail, AI run và detections theo mission. **Then** scope theo mission hoặc nguồn field report hợp lệ, count khớp items và chi tiết, không suy quyền từ neo tài sản hoặc chủ mission. Kiểm thêm nhánh thu hồi từng căn cứ và cả hai căn cứ. | AI HTTP + PostgreSQL. |
| FR-005 | **Given** user xem được mission nhưng thiếu assignment hoặc vùng cần cho ghi. **When** upload qua route chuẩn/alias công bố, from-media, review, mark-clean, captured-frames và manual-anomalies. **Then** 403/404, không ghi DB/object/event. Với Analyst đủ quyền, media/detection thuộc mission khác và ID không có cùng 404. Happy path matched Analyst/Inspector, media hợp lệ, và state/validation 400/409 tiếp tục hoạt động. | Ops + AI HTTP, PostgreSQL và fixture storage cô lập hiện có. |
| FR-006 | **Given** phiếu theo Tower, Span và fallback Mission, Technician đúng phiếu, Technician mất vùng, user chỉ cùng vùng, Manager ngoài vùng, Admin. **When** list/detail/my rồi start/proof/submit. **Then** quyền list/detail theo ma trận, `/my` giữ hàng đợi cá nhân, Technician chỉ ghi khi đủ scope và assignment, Admin/Manager đơn role bị D-07 chặn. Xác minh Manager trong vùng vẫn giao/trả làm lại/đóng/hủy và guard Before/After vẫn chạy. | Ops HTTP + PostgreSQL. |
| FR-007 | **Given** báo độc lập và ticket nguồn cùng vùng được giao cho mình, cùng vùng của người khác, khác vùng hoặc thiếu. **When** tạo báo theo Q3 rồi GET list/detail. **Then** 201 đúng role/vùng/assignment, 404 với phiếu nguồn ngoài quyền hoặc không tồn tại, 403 khi thiếu quyền ghi trên vùng tài sản, 400 cho payload sai sau khi qua guard. Phiếu nguồn giữ nguyên. Analyst vùng vẫn duyệt được báo độc lập theo Q3, không sinh run AI từ POST. | AI HTTP + PostgreSQL và fixture storage cô lập hiện có. |
| FR-008 | **Given** JWT thiếu/sai, role sai và ID hợp lệ ngoài scope so với ID không tồn tại. **When** gọi nhóm route thay đổi, kiểm `/reports*` list/stats/detail/generate/download và thao tác ghi. **Then** status/JSON theo FR-008, 401 không JWT, 403 quyền ghi/sai role, 404 khi che ID; report PDF và snapshot giữ nguyên. | Ops + AI HTTP. Kiểm lại contract từ Gateway ở VERIFY khi xuất OpenAPI. |
| HC-01 | Một JWT Manager+Inspector/Analyst dùng hợp quyền từng nhánh, không mượn scope đọc/assignment để qua guard ghi. Admin giữ D-07. Lặp với no-scope và parent-only ở hai service. | Ca tham số cùng FR-001/003/004/006. |
| HC-02 | Inventory/GIS mở đọc theo region nhưng quyền telemetry/nhóm realtime không đổi. Chạy ca hồi quy upload validation, đóng/hủy phiếu và report snapshot. Kiểm diff migration/workflow/Identity và không có secret/PII trong lỗi kiểm quyền mới. | Hồi quy theo project và kiểm diff. |
| HC-03 | Tổng và item được lọc cùng scope trước phân trang; DTO và params cũ đọc được. JSON lỗi phản hồi theo `ApiResponse`; không thêm route. Đối chiếu ma trận quyền, một dòng HANDOFF và OpenAPI/index khi BUILD thay đổi contract. | Kiểm HTTP, truy vấn PostgreSQL và diff contract. |

## Test khóa cần Human Owner duyệt trước TEST

File:dòng theo `.claude/locked-tests.txt` tại baseline. Các mục dưới là kết quả đọc mã, cần xác nhận RED sau duyệt. Ca từ chối ghi, telemetry, D-07, dự án và báo cáo tiếp tục được giữ.

| Test khóa | Điểm xung đột và phạm vi duyệt |
|---|---|
| `Be005OpsAccessTests.cs:123,124,125,132` (lock dòng 28) | Đang đòi từ chối đọc khi assignment đúng mà thiếu vùng, hoặc cùng vùng mà thiếu assignment. Case sai role assignment ở 125 thực tế cũng có scope vùng, nên cần tách thành ca đọc theo vùng và ca assignment sai role **không có vùng**. |
| `MissionAccessPolicyTests.cs:71,84,139,140,179` (lock dòng 18) | Đang đòi từ chối đọc cùng vùng, không đưa scope vùng của Analyst/Technician vào list, và từ chối assignment đúng nhưng không scope. Giữ các assertion `CanReviewAsync` và `CanUploadAsync`. |
| `AnomalyVisibilityParityTests.cs:18,19` (lock dòng 20) | Hai hàng dữ liệu ép cả vùng lẫn assignment. Chuyển kỳ vọng đọc theo Q2 và bổ sung hàng cả hai đều thiếu. |
| `AiAccessAcceptanceTests.cs:158–159,189–190,197,200,249,259,262` (lock dòng 26) | Helper và ca ngoài vùng đang đòi 403 ở GET ID. Các dòng 189–190, 200, 249, 259, 262 còn xung đột vì vẫn có một căn cứ đọc theo Q2. Giữ ca không đủ **cả hai** căn cứ đọc, kiểm 404 theo FR-008; tách mất quyền ghi ngay khi thu hồi bất kỳ điều kiện ghi nào. |
| `TicketWorkByTechnicianTests.cs:53–61,87,142–146` (lock dòng 55) | Fixture chỉ có grant cho Manager. Duyệt thêm grant đúng vùng cho Technician trong ca sửa hợp lệ, giữ assertion chuyển trạng thái. Dòng 87 phải phản ánh 404 đọc ID ngoài quyền. Ca Open thuộc mission và D-07 vẫn giữ. |
| `DefectImageAsBeforeProofTests.cs:41,52,63,81–92` (lock dòng 57) | Fixture chưa dựng neo vùng thật cho phiếu và grant Technician. Duyệt sửa setup để test tiếp tục kiểm quy tắc minh chứng sau khi qua guard vùng, giữ cả ba assertion nghiệp vụ. |
| `Be203FieldReportGate5Tests.cs:193–197,315,325–326,337` (lock dòng 138) | Nguồn khác vùng đang đòi 400. Ca nguồn cùng vùng đang 201 khi fixture phiếu Closed chưa có TechnicianId. Duyệt 404 và fixture gán đúng Technician cho ca 201 theo Q3, giữ kiểm nguồn Closed bất biến. |
| `Be209TwoLevelRegionGate5Tests.cs:511–515` (lock dòng 169) | Chỉ xung đột nếu chọn Manager Ward/Commune tuyệt đối tại Q1. Năm GET đang yêu cầu 200 từ Manager gán trực tiếp scope Province cũ. Duyệt thay BE-REQ-209 FR-003 và từng kỳ vọng trước khi mở khóa. Các fixture dùng vùng cũ ở `AiAccessAcceptanceTests.cs:46`, `Be203SpanTicketScopeRegressionTests.cs:43–44`, `Be204MaintenanceV3Gate5Tests.cs:104–105`, `Be205CancelInProgressRegressionTests.cs:89–90`, `Be205MissionCompleteAndMediaListGate5Tests.cs:98–99` và `Be207GisAssetAnchorGate5Tests.cs:111–112` cần rà setup đúng yêu cầu khi chọn nhánh này. |

### Phê duyệt bổ sung C-07 sau JUDGE (Human Owner, 2026-12-10)

| Test khóa | Phạm vi bổ sung được duyệt |
|---|---|
| `MissionLinearWorkflowTests.GetMissionMaintenanceTasksAsync` | Chỉ sửa setup: đồng bộ vùng nhiệm vụ và cột hoặc tạo neo vùng hợp lệ, cấp scope đúng cho Technician. Giữ mọi assertion nghiệp vụ và thông báo. |
| `Be005WorkflowRulesTests.Verification_NeedsBeforeAndAfterPhotos_AndReworkNeedsReason` | Chỉ sửa setup: đồng bộ vùng nhiệm vụ và cột hoặc tạo neo vùng hợp lệ, cấp scope đúng cho Technician. Giữ mọi assertion nghiệp vụ và thông báo. |
| `MaintenanceNotificationRecipientsTests.TicketProgress_NotifiesTheOtherParty_NeverTheActor` | Chỉ sửa setup: đồng bộ vùng nhiệm vụ và cột hoặc tạo neo vùng hợp lệ, cấp scope đúng cho Technician. Giữ mọi assertion nghiệp vụ và thông báo. |
| `AiRbacAuthorizationAuditTests.cs` (FR-004) | Chỉ đổi assertion role của `GetPendingAnomalies` sang đủ 5 role. Giữ nguyên assertion của `ValidateAnomaly`, `AssignTower` và các thao tác ghi khác. |

Cả bốn file tiếp tục khóa theo `.claude/locked-tests.txt`.

## Kết quả UAV Security Gate ở PLAN

| Mục | Trạng thái | Bằng chứng |
|---|---|---|
| A · Identity/JWT | N/A | Kế thừa JWT/role hiện có. IdentityService ngoài phạm vi. |
| B · Scope và ownership | FAIL tại baseline | `GeographicAccessFilter.cs:41–66`, `MissionLifecycleService.cs:2253–2259,2398–2408`, `MaintenanceTicketService.cs:877–902`, `CreateFieldReportCommand.cs:249–267`. FR-001 đến FR-008 và Gate 5 xử lý các điểm trên. |
| C · Upload | Chờ xác minh Gate 5 | `UploadInspectionImageCommandHandler.cs:77–111` đã có guard role/assignment/vùng. `AnalystMediaAccessGuard.cs:24–36` kiểm mission, quyền review và media cha. `CreateFieldReportCommand.cs:103–104` cần kiểm quyền nguồn trước upload. Giữ validation tệp, hạn kích thước, EXIF và object key hiện hành. |
| D/E · Tọa độ, log và audit | Chờ xác minh Gate 5 | HC-02, FR-003/005/006/007 yêu cầu các ca từ chối quyền không ghi thay đổi nghiệp vụ và luồng thành công giữ audit hiện có. Không khảo sát mở rộng các pipeline log. |
| F · Gateway và secret | N/A phần route mới | Giữ route công bố. FR-008 và HC-03 xác minh auth/envelope qua contract ở BUILD/VERIFY. |

## Thứ tự chạy sau duyệt

1. Chốt Q1–Q3, ghi rõ FR bị thay và từng thay đổi test cũ được duyệt trước khi chuyển `FROZEN`. Mở khóa có ghi lý do theo C-07.
2. Viết ca RED theo bảng, chạy targeted trên hai project Gate 5 in-process với JWT và PostgreSQL/PostGIS cô lập, `CI=true`. Xác nhận thất bại đúng hành vi, khóa test rồi mới CODE. Nếu fixture thiếu hạ tầng, ghi rõ ca chưa chạy.
3. VERIFY chạy targeted, build Release và gate cuối `CI=true` cho solution. Cập nhật contract theo spec rồi chuyển JUDGE độc lập.
