# Review trước commit — RBAC, Mission, AI và Telemetry

Ngày: 28/11/2026 (UTC+7). Feature: `BE-REQ-005 / feat/rbac-region-scope`.

Trạng thái: **CHANGES_REQUESTED — chờ Human confirm phạm vi và quyết định nghiệp vụ**.

## 1. Phạm vi và kết luận

Đã kiểm tra diff working tree, staged deletion, các điểm quyền liên quan và lịch sử branch từ `fb7c28f` đến `4dd19a2`. Tổng candidate PR so với mốc này: 98 file, +2406/-695 dòng tại thời điểm đọc; đây là mốc local đã biết, chưa xác nhận remote main mới nhất. Có 24 file unstaged và một file test staged deletion. Các thư mục untracked diagrams/database/report5/audit không mặc nhiên thuộc batch.

Đã thực hiện hai review độc lập, chỉ đọc: Operations/RBAC và AI/data isolation. Đây là review trước sửa, không phải chứng nhận nghiệm thu cuối. Một số lỗi có trước thay đổi mới nhất nhưng nằm trong đường nghiệp vụ batch đang sửa; không được mô tả tất cả là regression mới.

**Chưa an toàn để commit/push/PR với trạng thái hiện tại:** test Operations không compile, 4 test AI thất bại, còn đường rò dữ liệu và bypass GPS. Chưa sửa code, chưa thay test bị khóa, chưa commit/push trong lượt review này.

## 2. Lỗi phải xử lý trước merge, theo feature

Đường dẫn dưới đây tính từ gốc repo. Dòng ghi nhận tại thời điểm review; sẽ đổi sau implementation.

| ID | Mức | Feature / bằng chứng | Tình huống và hướng sửa tối thiểu | Gate nghiệm thu |
|---|---|---|---|---|
| R01 | P1 | AI upload: `Services/AIInspectionService/UavPms.AIInspectionService.Application/Features/AIAnalysis/Commands/UploadStandaloneAnalysis/UploadStandaloneAnalysisCommandHandler.cs:132` | Tìm checksum toàn cục rồi lấy media đầu tiên; người upload vào mission A/STD riêng có thể tái sử dụng media của B và tạo analysis theo media B. Giới hạn dedup trong mission đã được authorize; standalone phải cách ly theo chủ sở hữu và loại dữ liệu. Có trong đường upload hiện hữu. | Cùng bytes ở hai user/missions và standalone/operational không trả URL/run/event của bên kia; cùng mission vẫn dedup đúng. |
| R02 | P1 | AI list: `...AIInspectionService.Infrastructure/Repositories/AnomalyRepository.cs:63`; đổi cột: `...AIInspectionService.Application/Features/Anomalies/AssignAnomalyTowerCommand.cs:56` | List dùng mission region OR tower region, trong khi detail dùng mission region. Đổi tower không kiểm tra target/region có thể làm Manager vùng A thấy media/defect của mission B qua list. Thống nhất quyền theo mission; kiểm tra cột thuộc phạm vi mission theo policy đã chốt. | List/detail không khác phạm vi; gán cột ngoài mission không làm rò dữ liệu; nullable tower vẫn duyệt được. |
| R03 | P1 | Mission GPS: `...OperationsService.Infrastructure/Services/MissionLifecycleService.cs:282–310`; `MissionResourceGuard.cs:25` | Thiếu một/cả tọa độ hoặc thiếu geometry vẫn bỏ qua distance check. Chọn cột không sort sequence; default đang 200 m thay vì 50 m, key cũng cần đồng bộ. Fail closed với GPS finite, cột sequence=1 và geometry hợp lệ, dùng một key/radius chuẩn trước mutation. | Thiếu/partial/NaN/infinity, missing tower/geometry, thứ tự đảo; tại 50 m và ngoài 50 m; radius cấu hình; thất bại không tạo check-in. |
| R04 | P1 | Mission Start: `MissionLifecycleService.cs:415–457` | Start cho phép Confirmed và tự tạo check-in, nên có thể bypass bước GPS ngay cả khi sửa endpoint check-in. Chỉ bắt đầu từ Ready sau check-in đã xác thực; kiểm tra hạn gốc assessment và ngăn start lặp. | Confirmed chưa check-in bị từ chối, Ready hợp lệ thành InProgress, hết hạn/duplicate bị chặn; không auto-check-in. |
| R05 | P1 | SystemAdmin check-in: `MissionLifecycleService.cs:267–273` | Admin vẫn buộc có assignment Inspector. Cho phép quyền Admin theo chuẩn nhưng giữ GPS, trạng thái và các guard nghiệp vụ. | Admin không assignment + GPS hợp lệ được phép; thiếu GPS/ngoài bán kính vẫn bị chặn. |
| R06 | P1 | TelemetryHub: `...OperationsService.API/Hubs/TelemetryHub.cs:54,99`; `DroneScope.cs` | JoinMission dùng quyền xem mission chung nên Technician được giao có thể nhận telemetry; JoinDrone dùng quyền xem inventory theo vùng nên Analyst không được giao/Technician trong vùng có thể subscribe. Cần policy telemetry dùng chung cho REST và hub, không coi đọc inventory là đọc telemetry. | Technician bị chặn; Analyst/Inspector chỉ mission được giao; Manager đúng vùng, Admin hợp lệ; gọi hub trực tiếp không bypass REST. |
| R07 | P1 | TelemetryHub `:66,112`, notifier trong cùng file | Quyền chỉ được kiểm tra lúc join, notifier gửi group trực tiếp. Thu hồi assignment/region trong session đang mở chưa có cơ chế loại khỏi group hoặc revalidate delivery. Giải pháp tối thiểu trong kiến trúc hiện có, không dựng framework mới. | Kết nối thật: join thành công, revoke quyền, phát packet tiếp theo không còn nhận dữ liệu. Kiểm tra account/role bị thu hồi theo policy đã chốt. |
| R08 | P1 | RAM-only: `...OperationsService.Infrastructure/Services/DroneTelemetryService.cs:80–150` | Ingest vẫn query/add DroneTelemetry, cập nhật vị trí/pin UAV và SaveChanges mỗi packet, trái C-04. Chuyển latest state/dedup sang RAM, giữ event online/offline và DTO; không chạy DROP hay migration thủ công. | Packet thật/in-process ingestion cập nhật latest state, không ghi bảng telemetry hoặc lịch sử GPS; packet cũ/trùng không ghi đè mới; offline >30 s. |
| R09 | P1 | Region: `RegionScope.cs:23`; `MissionLifecycleService.cs:2126` | Đọc cho vùng con trực tiếp nhưng quản lý mission chỉ kiểm tra grant đúng region. Dùng một quy tắc vùng đã chốt cho đọc/ghi giữa services. | Parent grant → child list/read/manage; unrelated denied; Manager mất vùng không được creator bypass. |
| R10 | P1 | Maintenance: `...OperationsService.Infrastructure/Services/MaintenanceTicketService.cs:288,319–344` | Manager có quyền xem phiếu rồi được start repair/submit thay Technician vì thiếu action guard. Tách quyền execute và verify, dùng guard hiện có thay vì thêm abstraction thừa. | Manager denied start/submit; assigned Technician/Admin allowed; Technician khác denied. |
| R11 | P1 | Maintenance `:339` | Chỉ cần một proof bất kỳ để submit, chưa buộc cả BeforeRepair và AfterRepair. | Only-before/only-after/deleted/wrong-ticket bị chặn; đủ hai loại hợp lệ được submit. |
| R12 | P1 | Maintenance `:275,298–305` | Rework không có reason trong chữ ký service; PendingVerification → InProgress không ghi lý do bắt buộc. Chốt mở rộng DTO hợp đồng tối thiểu và audit/notification. | Empty reason denied; reason hợp lệ được lưu; chỉ Manager đúng vùng/Admin được trả rework. |
| R13 | P1 | Test Operations: `...OperationsService.Tests/Features/Inspections/InspectionAuthorizationTests.cs:41,62,110,144` | Interface bỏ UserCanAccessAsync nhưng test vẫn gọi method cũ, gây CS1061. Staged deletion của ListMissionsGeographicScopeTests chưa có coverage thay thế tương đương. Không xóa test để tạo xanh; thay bằng kiểm tra boundary hiện hành. | Toàn project compile, có test deny/allow cho list/detail/upload; audit staged deletion và lý do thay thế. |
| R14 | P1 | Test AI: `...AIInspectionService.Tests/Features/Security/MissionAccessPolicyTests.cs` | 4 test còn khẳng định Analyst vùng được view/review/upload/list, trái yêu cầu assigned-only. Test file đang nằm trong locked-tests.txt; không sửa lén. | Human chốt baseline, RED đúng policy mới, khóa test rồi GREEN; HTTP/JWT + SQL authorization bổ sung, không chỉ mocked current-user. |
| R15 | P1 | Docs/SDD: Master §4, RBAC_PERMISSIONS, FE_HANDOFF_RBAC_REGION_SCOPE, RTM | Docs vẫn mở Analyst theo vùng, bàn giao nói đã test xanh trong khi hiện fail; BE-REQ-005 chưa có FROZEN spec/Gate 5. Chốt baseline trước code và cập nhật cùng batch. | Một policy nhất quán, trace yêu cầu→test→result; không đánh dấu pass dựa lời bàn giao. |
| R16 | P2 | GPS error: `MissionLifecycleService.cs:304–305` | Nội suy raw GPS vào lỗi trả ra. Bỏ raw tọa độ, giữ error code, distance và limit để tránh lan vào log/error artifacts. | Response/log không chứa raw GPS, vẫn đủ hướng dẫn check-in. |
| R17 | P1 | Standalone approval: `...AIInspectionService.Application/Features/AIAnalysis/Commands/UploadStandaloneAnalysis/UploadStandaloneAnalysisCommandHandler.cs:293`; `.../ReviewMissionAiDetection/ReviewMissionAiDetectionCommandHandler.cs:111–196` | STD- vẫn là mission InProgress thông thường; Admin được review và handler chưa chặn standalone trước tạo EmergencyAlert/MaintenanceTicket. Cách ly phải áp dụng cả side effect sau review, không chỉ list. Logic approval cũ, nhưng cần sửa trong feature isolation. | Admin approve standalone không sinh ticket, alert hay operational event; dashboard/report không tính dữ liệu này. |
| R18 | P1 | Approval operational: `ReviewMissionAiDetectionCommandHandler.cs:113–116,123–143,188–190` | Còn bắt TowerId trước duyệt, sinh legacy EmergencyAlert và khởi tạo ticket Open chưa gán dù mission có Technician. Trái nullable-tower, loại EmergencyAlert khỏi MVP và auto Assigned. | Approve nullable tower hợp lệ; tối đa một ticket/anomaly, đúng severity, auto assigned Technician hoặc Open fallback; không phát sinh alert legacy. |
| R19 | P1 | Retry: `...AIInspectionService.Application/Features/AIAnalysis/Commands/AnalyzeExistingMedia/AnalyzeExistingMediaCommandHandler.cs:101–113` | Tạo run mới chưa kiểm Failed, run đang xử lý trùng hoặc kết quả review đã finalized. Có thể bấm lặp làm sinh job và tác động record đã chốt. | Chỉ retry trạng thái được baseline cho phép; active duplicate và finalized decisions bị chặn; concurrent request không sinh nhiều active jobs. |

## 3. Quyết định Human cần confirm

1. **Analyst thuần:** mission operational chỉ view/review/upload/retry khi được giao đúng role; cùng vùng không tự cấp quyền. User nhiều role lấy hợp quyền: Manager+Analyst được xem vùng theo Manager nhưng duyệt vẫn cần assignment Analyst.
2. **Assignment và geography:** assignment tự cấp quyền khi user chưa có/mất vùng, hay bắt buộc assignment **và** region? Checklist nói không bypass geography, code/comment hiện cho assignment ngoại lệ. Đề xuất bắt buộc cả hai cho operational; cần confirm để tránh tự đổi nghiệp vụ.
3. **UAV Technician:** giữ chỉ xem + BIST/FC, hay cho CRUD trong vùng? BA cũ chỉ Manager/Admin CRUD, branch hiện mở Technician tạo/sửa/xóa. Đề xuất chỉ xem + kỹ thuật, không xóa asset bằng role Technician.
4. **MF01 read:** BA cũ cho mọi role trong vùng xem; master/bàn giao hiện Manager/Admin. Đề xuất giữ Manager/Admin để không mở quyền ngoài ý định hiện tại; ghi rõ baseline được chọn.
5. **Standalone:** chọn chuẩn MissionId=NULL hay chấp nhận STD- compatibility tạm thời với chứng minh cách ly toàn bộ upload/list/dashboard/report/ticket? Đề xuất NULL là đích chuẩn; nếu cần migration phải tách rehearsal/Actions và approval riêng, không ép vào commit này bằng SQL tay.
6. **Gán lại tower sau review:** khóa sau Approved/Rejected hay cho sửa association nhưng không đổi quyết định? Câu hỏi cũ chưa được trả lời; không tự giải quyết bằng code.
7. **Deadline/demo:** mốc gần nhất, môi trường staging cần dùng để xác minh live, tài khoản role có thể dùng qua secret an toàn. Không gửi password/token vào tài liệu này.

## 4. Kết quả kiểm tra đã chạy

- .NET SDK: 9.0.123. `git diff --check`: exit 0.
- Operations focused test command: `dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj --no-restore --filter 'FullyQualifiedName~Features.Security|FullyQualifiedName~RegionVisibilityTests|FullyQualifiedName~MaintenanceTicketRegionScopeTests' --verbosity quiet`.
- Kết quả Operations: **BUILD FAILED**, 4 CS1061 nêu R13; chưa có kết quả test, không tính Pass/Fail test cases.
- AI focused command: `dotnet test Services/AIInspectionService/UavPms.AIInspectionService.Tests/UavPms.AIInspectionService.Tests.csproj --no-restore --filter 'FullyQualifiedName~MissionAccessPolicyTests|FullyQualifiedName~StandaloneMissionResolutionTests|FullyQualifiedName~AnalyzeExistingMediaCommandHandlerTests' --verbosity quiet`.
- AI: **14 total / 10 pass / 4 fail / 0 skip**. Fail: AnomalyList_IsFilteredInSqlByVisibility; Upload_AssignedInspector_RegionAnalyst_AndStandaloneOnlyForAnalyst; RegionAnalyst_CanViewAndReview_IncludingChildRegion_ButNotOtherRegions; Visibility_RegionsOnlyForManagerAndAnalyst.
- Lần đầu test bị sandbox chặn MSBuild named pipe; đã chạy lại ngoài sandbox có approval và lấy kết quả thật ở trên. Chưa chạy build Release chốt, full regression, live multi-service hay E2E. Chưa có chứng cứ test đầy đủ.

## 5. Kế hoạch thực hiện sau confirm

1. Chốt các quyết định mục 3 và phạm vi spec/Gate 5. Chủ baseline phê duyệt việc thay test đang khóa theo C-07; coding agent không tự unlock/sửa spec frozen.
2. Batch A: mission/AI authorization + SQL/list-detail parity + upload/dedup isolation + telemetry authorization/revocation. Batch B: GPS/start lifecycle + maintenance guards/proofs/rework + RAM-only telemetry. Mỗi feature có test âm/dương/biên, không tạo helper/framework mới khi helper hiện có đủ dùng.
3. Thực hiện RED → khóa test → GREEN, kiểm tra PostgreSQL query translation và HTTP/JWT thật theo Gate 5. Ghi rõ test nào chưa chạy vì thiếu hạ tầng; không mock để tuyên bố pass integration.
4. Review độc lập theo feature, tối đa một vòng sửa cho finding cụ thể; không mở rộng sang refactor tổng thể hay SRE không cần thiết. Test project liên quan khi lặp; một lần `dotnet build UavPms.sln -c Release` chốt cuối và full test Release phù hợp, cộng live smoke riêng nếu có môi trường.
5. Đồng bộ docs và FE handoff. Chốt file scope bằng danh sách explicit; không `git add .`, không kéo diagrams/report5/untracked ngoài batch vào commit. Không amend/rewrite commit đã push của Claude khi chưa được yêu cầu.
6. Nhắm 1–2 commit tổng hợp dễ review cho phần sửa mới, một PR về main; không commit vụn theo từng file. Refresh remote/main và kiểm tra xung đột khi chuẩn bị PR. Push branch rồi mở PR, ghi evidence và limitation thật; không tự merge/deploy. Production migration cần approval riêng.

## 6. Tóm tắt luồng để bảo vệ code

- Hiện mới review: chưa có code do lượt audit này sinh ra.
- Request phải qua role, scope, assignment và trạng thái theo đúng hành động.
- List và detail dùng cùng nguồn quyền; đổi cột không được đổi phạm vi dữ liệu nhìn thấy.
- Upload chỉ dedup trong phạm vi được phép, standalone không lẫn operational.
- Check-in xác thực GPS trước khi Ready; Start không tự tạo check-in để vượt guard.
- Technician sửa chữa, Manager nghiệm thu; minh chứng phải đủ trước và sau.
- Telemetry giữ RAM và kiểm tra quyền cả khi kết nối đang hoạt động.
- Chỉ commit sau test và review; tài liệu nghiệm thu ghi kết quả thực tế.
