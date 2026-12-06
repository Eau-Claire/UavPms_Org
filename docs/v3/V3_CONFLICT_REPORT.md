# Báo cáo Rà soát & Xung đột Phạm vi V3 (`BE-REQ-201..206`)

> **Trạng thái:** `DRAFT — Rà soát pha SPEC` (ngày `2026-12-06`, nhánh `spec/v3-scope`).
> **Mục đích:** Đối chiếu **6 phần thay đổi của V3** với `.specify/memory/constitution.md` (v2.2), `docs/contracts/api-index.md`, `docs/contracts/rbac-matrix.md`, `docs/contracts/realtime-events.md`, `docs/database/ERD_v2_2_TARGET_SCHEMA.md`, các entity hiện tại trong `Services/`, và `specs/BE-REQ-005-final-rc/spec.md` (`FROZEN`).
> **Nguyên tắc:** Không tự chọn khi có mâu thuẫn với constitution hoặc spec `FROZEN` — mọi điểm mâu thuẫn được ghi rõ tại §2 và chuyển sang §4 (**Câu hỏi cho Human Owner**).

---

## 1. Phạm vi rà soát & 5 Rào chắn kiến trúc V3

Mọi đề xuất thiết kế và spec chi tiết `BE-REQ-201..206` về sau phải giữ nguyên 5 rào chắn bất biến:

1. **Kiến trúc dịch vụ:** Giữ nguyên 4 REST microservices .NET 9 (`IdentityService`, `OperationsService`, `AIInspectionService`, `NotificationService`) + 1 gRPC (`InspectionEvaluationService`) + `FastAPI AI Worker` + PostgreSQL/PostGIS (`Shared Database`) + Ocelot Gateway.
2. **Telemetry & Realtime (`C-04` / `HANDOFF.md` D-02):** Telemetry qua **MQTT (WSS)**, RAM-only, không ghi bảng `DroneTelemetry`. SignalR **CHỈ** dùng cho `/hubs/notifications`. `/hubs/telemetry` (`TelemetryHub`) là legacy, không thêm tính năng.
3. **Bản đồ (`C-01`):** `MapLibre` + local PMTiles (`/maps/evnspc-south-z12.pmtiles`) + local schematic fallback; cấm mọi tile/bản đồ online; không cam kết offline toàn bộ.
4. **Phân hệ giữ nguyên không đụng:** Không sửa `IdentityService`, giữ đúng 5 role chuẩn (`SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`), giữ `UserGeographicScopes` (chỉ vùng trực tiếp, không kế thừa vùng con), giữ BIST/FC tại Chi tiết Drone (`BE-REQ-101`), giữ check-in GPS `<= 50m` quanh cột `sequence = 1`.
5. **Quyền sở hữu DB Migration (`C-03`):** Chỉ `OperationsService` sở hữu EF Core migration (apply qua GitHub Actions); cấm chạy tay `SQL DROP`.

---

## 2. Bảng xung đột giữa 6 phần V3 và hiện trạng

### 2.1. `BE-REQ-201` — Tài sản lưới 110kV (`TransmissionLine → Tower & Span`)

| Điểm V3 | Đang có | Xung đột | Đề xuất |
|---|---|---|---|
| Đổi `PoleType → TowerType`, không tạo thực thể `Pole` riêng | `Tower.cs` (`OperationsService`) dùng thuộc tính `PoleType`; `CreateTowerRequest`/`UpdateTowerRequest` dùng field `poleType` | Breaking contract REST (`openapi.json`) và schema EF giữa BE ↔ FE; `api-index.md` ghi nhận `/towers` CRUD hiện tại | Đổi sang `TowerType` ở DB/entity/DTO; ghi delta `D-13` vào `HANDOFF.md` để FE cập nhật đồng bộ khi xuất lại `openapi.json` |
| Phân cấp `Region → TransmissionLine → Tower & Span` (tuyến tính `1 → N`, WGS84; unique `TowerCode` theo từng tuyến) | `ERD_v2_2_TARGET_SCHEMA.md` đã liệt kê `TransmissionLines`, `LineSegments`, `MissionTargetLines` ở mục **Dropped tables** và bỏ `LineAssetId`, `LineCode` trên `Towers` | Mâu thuẫn trực tiếp với thiết kế đơn giản hóa schema v2.2 (hiện `Towers` chỉ gắn `RegionId`). Không vi phạm `C-03` nếu migration nằm trong `OperationsService` | Tái lập bảng `TransmissionLines` và thêm bảng `Spans` (`LineString`, SRID 4326) trong `OperationsService`; bổ sung `TransmissionLineId`, `SequenceOrder`, `IsActive` và ràng buộc unique `(TransmissionLineId, TowerCode)` trên `Towers` |
| Chặn `409 Conflict` khi đổi thứ tự hoặc ngừng hoạt động (`IsActive = false`) cột ảnh hưởng mission chưa kết thúc; đổi thứ tự chỉ cập nhật Span bị ảnh hưởng, giữ lịch sử Span cũ (`IsActive = false`); tắt cột chỉ tắt Span kề; đổi tọa độ tự cập nhật geometry Span kề | `Tower` chưa có `IsActive` (chỉ kế thừa `IsDeleted` từ `BaseEntity`); mới có rule chặn xóa cột gắn mission chưa kết thúc (`RESOURCE_IN_ACTIVE_MISSION`); chưa có logic sinh/cập nhật/tắt Span | Thiếu cơ chế quản lý vòng đời `Span` và kiểm tra tác động `MissionTargets` khi reorder/deactivate cột | Thêm service kiểm tra `MissionTargets` thuộc mission khác `Completed`/`Cancelled` → trả `409 RESOURCE_IN_ACTIVE_MISSION`; khi reorder/tắt cột chỉ tắt `Spans` có lịch sử (`IsActive = false`, không xóa vật lý) và cập nhật geometry các `Spans` đang active liền kề |
| `GET /lines`, `GET /spans` mở chỉ đọc theo vùng cho cả 5 role vẽ bản đồ; xem lịch sử nhiệm vụ/báo cáo bỏ lọc `Span.IsActive` | `api-index.md` chưa có `/lines` và `/spans`; bản đồ hiện dùng `GET /gis/infrastructure` và `GET /towers` (`rbac-matrix.md` §4 mở 5 role đọc) | Nếu mở thêm route cần kiểm tra trùng lặp với `/gis/infrastructure` | Thêm `GET /lines` (+ chi tiết/cột theo tuyến) và `GET /spans` chỉ đọc theo `UserGeographicScopes` cho cả 5 role; endpoint lịch sử/báo cáo bỏ điều kiện `Span.IsActive == true` |

### 2.2. `BE-REQ-202` — Tầng Dự án (`InspectionProject`) & Quy tắc giữ/nhả cột

| Điểm V3 | Đang có | Xung đột | Đề xuất |
|---|---|---|---|
| Thêm `InspectionProject` (cha của MF01 → Mission) với 4 trạng thái `Draft \| Active \| Completed \| Cancelled` | Chưa có thực thể/bảng `InspectionProjects`; `PreMissionAssessment` gắn trực tiếp `RegionId`; `Mission` gắn `PreMissionAssessmentId` và `RegionId` | Thay đổi cấu trúc phân cấp đầu luồng MF01–MF02 và ràng buộc `ProjectId` trên MF01/Mission (cần xử lý tương thích dữ liệu cũ chưa có Project) | Thêm `InspectionProjects` và `InspectionProjectTowers` trong `OperationsService`; thêm `ProjectId` (nullable trên DB cho dữ liệu legacy, bắt buộc khi tạo MF01/Mission V3 mới) vào `PreMissionAssessments` & `Missions` |
| RBAC: Chỉ `SystemAdmin` và `Manager` (trong vùng) quản lý Dự án; 3 role thực thi chỉ nhận `projectCode`/`projectName` read-only trên DTO MF01/Mission | `rbac-matrix.md` §4 chưa có nhóm `/projects`; hiện tại `Inspector`/`Analyst`/`Technician` có quyền đọc danh sách MF01 (`GET /pre-mission-assessments`) và chi tiết Mission | Cần chặn `403` tuyệt đối các role thực thi trên mọi endpoint `/projects*` và lọc dữ liệu theo `UserGeographicScopes` (ngoại trừ `SystemAdmin` theo `C-02`) | Mở nhóm `/projects*` chỉ cho `SystemAdmin` và `Manager` (trong vùng); nhúng `projectId`/`projectCode`/`projectName` read-only vào DTO `PreMissionAssessment` và `Mission` |
| Chỉ Dự án `Active` mới tạo được MF01; khung ngày MF01/Mission nằm trong khung ngày Dự án; cho phép gia hạn `EndDate` và thêm/bỏ cột hợp lệ | `PreMissionAssessment` hiện chỉ kiểm `ValidUntil <= 7 ngày` (`PreMissionMaxValidityDays`); tạo Mission chuẩn qua `POST /pre-mission-assessments/{id}/create-mission` (`W-05` cấm gọi `consume`/`mark-completed`) | Chưa có ràng buộc khung ngày với Project cha và kiểm tra cột bỏ khỏi Project có dính kết quả kiểm tra hoặc MF01/Mission đang hiệu lực không | Kiểm tra `Project.Status == Active` và `PlannedStart/PlannedEnd` nằm trong `[Project.StartDate, Project.EndDate]` tại `POST /pre-mission-assessments` và `create-mission`; cấm bỏ cột khỏi Project nếu đã có kết quả kiểm tra hoặc đang nằm trong MF01/Mission chưa kết thúc |
| Giữ và nhả cột tại `Dispatch`: `Draft` không giữ cột; khi `Dispatch` kiểm cột mục tiêu có đang bị mission đã điều phối khác trong **cùng Dự án** giữ không (khác Dự án cho phép trùng); `Completed`/`Cancelled` nhả cột; cột `Skipped` quay lại danh sách bay bù; lưu snapshot Span liên quan của Mission | `POST /missions/{id}/dispatch` hiện chỉ khóa UAV & nhân sự qua `ResourceBookings` (`409` khi trùng giờ); chưa khóa cột ở cấp Dự án; `BE-REQ-005` FR-006 khóa cứng roster/UAV/targets sau `Dispatch` | Bổ sung quy tắc khóa/nhả cột cấp Dự án và lưu snapshot Span (`MissionSpans`) khi `Dispatch` để không phá dữ liệu lịch sử nếu topology thay đổi sau đó | Tạo cột/trạng thái giữ cột hoặc truy vấn `MissionTargets` của các mission đã điều phối (`!= Draft/Completed/Cancelled`) trong cùng `ProjectId` tại `Dispatch`; lưu bảng snapshot `MissionSpans` (gồm các Span kề mọi cột mục tiêu của Mission) |
| Chặn `409 Conflict` đóng/hủy Dự án nếu còn mission đã điều phối chưa kết thúc; đóng khi tiến độ `< 100%` bắt buộc nhập lý do đóng sớm | Chưa có logic tính tiến độ Dự án và đóng/hủy Dự án | Không xung đột constitution; cần xác định rõ điều kiện tính "cột đã xác nhận kiểm tra" (đối chiếu `MissionTargets.InspectionStatus` hay kết quả duyệt Media/Anomaly) | Khi đóng/hủy Dự án kiểm tra mission thuộc Dự án ở trạng thái khác `Draft/Completed/Cancelled` → `409`; yêu cầu `earlyCloseReason` nếu số cột đã xác nhận kiểm tra `<` tổng cột phạm vi hiện tại |

### 2.3. `BE-REQ-203` — Báo lỗi hiện trường & Gắn tài sản lỗi

| Điểm V3 | Đang có | Xung đột | Đề xuất |
|---|---|---|---|
| `DetectedAnomalies` bổ sung `TargetAssetType` (`Tower \| Span`) + `SpanId` (nullable) song song `TowerId` (nullable); **bắt buộc** gắn đúng `Tower` hoặc `Span` trước khi `Approve` lỗi AI hoặc lưu lỗi thủ công | `DetectedAnomaly.cs` (`OperationsService` dòng 62-63) ép `!TowerId.HasValue` ném lỗi khi `Confirm()`; `ERD_v2_2_TARGET_SCHEMA.md` dòng 43 đặt `CHECK ValidationStatus <> 'Confirmed' OR TowerId IS NOT NULL`. Ngược lại, `MASTER_SYSTEM_SPEC.md` §4A và `BE-REQ-005` **FR-012** cho phép giữ `"Chưa gắn cột"` (`TowerId IS NULL`) khi lỗi nằm giữa hai cột và vẫn duyệt bình thường | Xung đột trực tiếp với **FR-012 (FROZEN)** và CHECK DB hiện tại (nhiều lỗi giữa 2 cột nay phải map vào `SpanId` với `TargetAssetType = Span`) | Thêm `TargetAssetType` (`Tower \| Span`) và `SpanId` (nullable FK `Spans`); cập nhật CHECK DB và `Confirm()` bắt buộc có đúng 1 tài sản hợp lệ (`(TargetAssetType = 'Tower' AND TowerId IS NOT NULL AND SpanId IS NULL) OR (TargetAssetType = 'Span' AND SpanId IS NOT NULL AND TowerId IS NULL)`); **xin Human Owner chốt supersede FR-012** |
| Danh mục lỗi: 5 class AI chuẩn + mã cố định `OTHER` (chỉ dùng thủ công, mô tả 10–500 ký tự, tự chọn Tower/Span và Severity `Normal`/`Emergency`, gán RiskScore/SLA mặc định, bỏ qua gRPC) | `DefectCategories` hiện chỉ seed 5 class AI; luồng chấm điểm lỗi chạy qua `InspectionEvaluationService` (gRPC); chưa có mã `OTHER` | Chưa xác định giá trị số `RiskScore` và `SLA` mặc định của mã `OTHER` (cũng như phân biệt `Normal` vs `Emergency`) | Seed `OTHER` trong `DefectCategories`; khi `CategoryCode == "OTHER"` bỏ qua gọi gRPC `InspectionEvaluationService` và gán RiskScore/SLA mặc định theo cấu hình; **hỏi Human Owner giá trị RiskScore/SLA mặc định** |
| `Technician` và `Inspector` báo lỗi hiện trường trong phạm vi được giao (chọn Tower/Span + mô tả + ảnh/video); **không bắt GPS**, không đẩy FastAPI AI; `Emergency` bắn thông báo ngay cho `Analyst`; `Approve` sinh `MaintenanceTicket` `Open`; tham chiếu `SourceTicketId` | `rbac-matrix.md` §4 chỉ cho `Inspector` upload ảnh theo `MissionId` (`POST /missions/{id}/media`), không cho `Technician` upload ảnh/tạo anomaly; `IncidentReports` & `/missions/{id}/incidents` nằm trong danh sách pending drop ở v2.2; `DetectedAnomalies.MediaId` đang `NOT NULL`; `BE-REQ-005` **FR-013** quy định tự gán Technician đầu tiên khi Approve (trái với BRL-09 & V3 yêu cầu `Open`) | 1. Xung đột `rbac-matrix.md` §4 về quyền của `Inspector`/`Technician`.<br>2. Chưa rõ "phạm vi được giao" của báo lỗi hiện trường là theo `UserGeographicScopes` hay theo `Mission`/`MaintenanceTicket` đang được giao.<br>3. `DetectedAnomalies.MediaId` là 1-1/N-1 với `InspectionMedia`, nếu 1 báo lỗi hiện trường đính kèm nhiều ảnh/video cần chuẩn hóa liên kết.<br>4. Xung đột **FR-013 (FROZEN)** về trạng thái/assignee của ticket tự sinh | Tạo nhóm endpoint báo lỗi hiện trường mới (tránh trùng `W-02`/`W-03` và cấm dùng lại `IncidentReports`); giữ `MediaId` hoặc cho phép bảng nối / media gắn trực tiếp không qua FastAPI (`AiProcessingStatus = Skipped`); thêm `SourceTicketId` (nullable FK `MaintenanceTickets`) trên `DetectedAnomalies`; ticket tự sinh giữ `Open` (`TechnicianId = null` theo BRL-09); **đưa 2 câu hỏi về phạm vi & FR-013 lên Human Owner** |
| Phân trang danh sách lỗi | `GET /anomalies` và `GET /anomalies/pending` đang bị đánh dấu `W-12` trong `api-index.md` (dùng `pageIndex` thay vì `page`) | Vi phạm `C-05` (`page`/`pageSize` 1-based) | Mọi route mới / mở rộng cho báo lỗi hiện trường bắt buộc dùng `page`/`pageSize` 1-based và sắp xếp `DESC` |

### 2.4. `BE-REQ-204` — Phiếu bảo trì V3 (Ẩn vật tư, giữ lịch sử cũ)

| Điểm V3 | Đang có | Xung đột | Đề xuất |
|---|---|---|---|
| Không xóa bảng/dữ liệu lịch sử `MaterialLogs`; gỡ bỏ màn hình và luồng nhập vật tư mới trên phiếu bảo trì | `POST /maintenance/tickets/{id}/materials` vẫn mở cho `Technician` (`rbac-matrix.md` §4 dòng 144). **Constitution `C-02` (D-07)** viết rõ *"start/proof/**materials**/gửi nghiệm thu phiếu bảo trì chỉ Technician được giao"*. `BE-REQ-005` **FR-014** yêu cầu *"require positive materials"* khi gửi nghiệm thu | **Xung đột trực tiếp Constitution `C-02` (D-07)**, `rbac-matrix.md` R2, và **FR-014 (FROZEN)** | Giữ bảng `MaterialLogs` read-only (vẫn trả lịch sử cũ khi đọc chi tiết phiếu/audit); khóa ghi/deprecate `POST /maintenance/tickets/{id}/materials`; bỏ kiểm tra vật tư khi gửi nghiệm thu; **đề xuất sửa `C-02` trong `CONSTITUTION_V3_PROPOSAL.md` và hỏi Human Owner cách xử lý endpoint cũ (trả `410 Gone` / gỡ route)** |
| `MaintenanceTicket` bắt buộc gắn với `DetectedAnomaly` (và tài sản qua khuyết tật); `MissionId` và `ProjectId` cho phép nullable | `MaintenanceTicket.cs` đã có `Guid AnomalyId` (non-null), chưa có `MissionId` và `ProjectId`; `api-index.md` vẫn có `POST /maintenance/tickets` (`Manager`/`SystemAdmin`) | Cần xác định rõ `POST /maintenance/tickets` (tạo tay không qua luồng Approve) có giữ lại với yêu cầu bắt buộc `anomalyId` hay ngừng dùng | Thêm `MissionId` (`uuid NULL`) và `ProjectId` (`uuid NULL`) vào `MaintenanceTickets` (để hỗ trợ báo lỗi hiện trường không gắn Mission/Project); **hỏi Human Owner về `POST /maintenance/tickets`** |
| `ActualStartedAt` ghi nhận ở lần bắt đầu (`InProgress`) đầu tiên, không ghi đè khi bị trả làm lại | `MaintenanceTicket.StartProgress()` (`MaintenanceTicket.cs` dòng 56) luôn gán `StartedAt = DateTime.UtcNow;` mỗi lần chuyển sang `InProgress` | Làm mất mốc thời gian bắt đầu thực tế ban đầu khi phiếu bị trả làm lại (`PendingVerification → InProgress`) | Đổi logic thành `StartedAt ??= DateTime.UtcNow;` (hoặc thêm cột `ActualStartedAt` ghi 1 lần duy nhất nếu `null`) |
| Gửi nghiệm thu (`InProgress → PendingVerification`) bắt buộc ảnh Trước–Sau + `RootCause`, `CorrectiveAction`, `ExecutionMethod` (`PowerCut \| Hotline`), `ActualCompletedAt`; Manager duyệt đóng (`Closed` + `VerificationNotes`) hoặc trả làm lại (`PendingVerification → InProgress` + `ReworkReason`, lưu lịch sử đầy đủ từng lần trả) | `MaintenanceTicket` chưa có các trường `RootCause`, `CorrectiveAction`, `ExecutionMethod`, `ActualCompletedAt`, `VerificationNotes`; chưa có bảng lưu lịch sử các lần trả làm lại (`Rework`) | Thiếu cột trên `MaintenanceTickets`, thiếu bảng lịch sử rework, và payload `PUT /maintenance/tickets/{id}/status` & `/close` chưa hỗ trợ đủ field | Thêm các cột kỹ thuật vào `MaintenanceTickets` và tạo bảng `MaintenanceTicketReworks` (lưu `ReworkNumber`, `Reason`, `RequestedById`, `RequestedAt`, `ResubmittedAt`) qua `OperationsService` migration; đồng bộ `HANDOFF.md` (`D-16`) |
| Hủy phiếu (`Cancelled`) không xóa và không sửa khuyết tật đã duyệt | `MaintenanceTicketService` cần giữ nguyên `DetectedAnomaly.ValidationStatus = Confirmed/Approved` khi ticket bị hủy (`Cancelled`) | Hiện `api-index.md` `GET /maintenance/tickets` cũng dính `W-12` (`pageIndex`) | Đảm bảo cancel ticket chỉ đổi trạng thái ticket (không động `DetectedAnomaly`); route mới/cập nhật tuân thủ `C-05` `page`/`pageSize` |

### 2.5. `BE-REQ-205` — Analyst độc lập AI, "Xác nhận sạch" & Cắt frame video

| Điểm V3 | Đang có | Xung đột | Đề xuất |
|---|---|---|---|
| Tách 2 trạng thái media: `AiProcessingStatus` (`Queued \| Processing \| Completed \| Failed \| Skipped`) độc lập với `ReviewStatus` (`Pending \| Clean \| HasAnomalies`) | `InspectionMedia.cs` (cả `OperationsService` và `AIInspectionService`) hiện chỉ có 1 cột `ValidationStatus`; `MissionId` trong C# entity vẫn đang là `Guid` (non-nullable) dù `MASTER_SYSTEM_SPEC.md` §3 yêu cầu nullable | Không tách biệt được tiến trình chạy AI với kết quả thẩm định của Analyst; không biểu diễn được ảnh cắt frame (`Skipped`) và ảnh `Failed` vẫn cho Analyst xác nhận sạch | Bổ sung `AiProcessingStatus`, `ReviewStatus`, `ReviewedBy`, `ReviewedAt` trên `InspectionMedia` (đồng bộ `OperationsService` migration + mapping `AIInspectionService`); đồng bộ `MissionId` thành `Guid?` |
| Mở toàn bộ ảnh/video của Mission (kể cả media AI báo 0 lỗi) cho Analyst thao tác ở cả `Mission == InProgress` và `Completed` (chỉ chặn khi `Cancelled`) | `api-index.md` hiện chỉ có `GET /missions/{missionId}/ai-analysis/detections` (trả detections, không có endpoint liệt kê đầy đủ toàn bộ `InspectionMedia` kèm 2 trạng thái & số lỗi); `rbac-matrix.md` §2 cho upload khi `InProgress`/`Suspended`/`Completed` | Thiếu API đọc danh sách media cấp Mission cho Analyst; cần làm rõ trạng thái `Suspended` có được thao tác thẩm định hay chỉ `InProgress` và `Completed` | Bổ sung endpoint đọc/xác nhận sạch theo `InspectionMedia` (tránh trùng `W-02`/`W-03`); **hỏi Human Owner về trạng thái `Suspended`** |
| "Xác nhận sạch" (`Mark as Clean`): không tự suy từ AI báo 0 lỗi; khóa cứng sau xác nhận; chặn khi `Queued`/`Processing` hoặc còn lỗi `Pending`/`Approved`; cho phép khi `Failed` hoặc `Skipped` | Hiện chưa có thao tác khóa cứng `Mark as Clean` cho từng `InspectionMedia`; `BE-REQ-005` **FR-011** chỉ cho Retry từ `Failed` và khóa `Confirmed`/`Rejected` trên từng anomaly | Cần cập nhật quy tắc `BE-REQ-005` FR-011 / `InspectionMedia` để hỗ trợ trạng thái `Clean` khóa cứng độc lập với Retry AI (đã `Clean` hoặc có lỗi Manual cũng cần guard không bị AI callback ghi đè) | Thêm rule guard: chặn `Clean` nếu `AiProcessingStatus` thuộc `{Queued, Processing}` hoặc tồn tại anomaly khác `Rejected`; sau `Clean` khóa chỉnh sửa/chạy lại AI |
| Cắt frame video `<canvas>` trên trình duyệt, lưu kèm `parentMediaId` + `timestampSeconds`, chọn tay Tower/Span để ghi lỗi (`AiProcessingStatus = Skipped`); lỗi Manual chốt thẳng `Approved` sinh ticket `Open`, tồn tại song song lỗi AI trên cùng ảnh | `InspectionMedia` chưa có `ParentMediaId`, `TimestampSeconds`; `DetectedAnomaly` chưa phân biệt rõ luồng tạo tay chốt thẳng `Approved` từ frame cắt tay kèm chọn `Tower`/`Span`; chú ý thuật ngữ code đang dùng `Confirmed` (`StatusConfirmed`) vs V3 dùng `Approved` | 1. Thiếu cột `ParentMediaId`, `TimestampSeconds` trên `InspectionMedia`.<br>2. Lệch tên enum giữa code (`Confirmed`) và V3 (`Approved`) cần map thống nhất (`C-05`).<br>3. Cấm dùng FFmpeg server-side — FE cắt `<canvas>` và upload frame ảnh lên BE | Thêm `ParentMediaId` (self FK nullable) & `TimestampSeconds` (`double?`) vào `InspectionMedia`; thêm endpoint lưu frame (`AiProcessingStatus = Skipped`) và tạo lỗi Manual (`ValidationStatus = Confirmed/Approved`, `AnalysisRunId = NULL`, sinh 1 ticket `Open`) |
| Đóng Mission (`POST /missions/{id}/complete`): cho phép đóng khi có **ít nhất 1 media đã xong AI hoặc đã có thao tác thẩm định thủ công từ Analyst** | `MissionLifecycleService.CompleteAsync` (`L660-699`) chỉ kiểm `Status == InProgress` và quyền `Inspector` được giao/`Manager`; `BE-REQ-005` **FR-008** chỉ yêu cầu `InProgress` + giải phóng booking | **Xung đột với luồng đóng Mission hiện tại & FR-008**: hiện Inspector bay xong là bấm `Complete`, nếu chưa upload media hoặc AI chưa xong / Analyst chưa chạm thì `POST /missions/{id}/complete` theo V3 sẽ bị chặn | Kiểm tra lại với Human Owner xem điều kiện mới này thay thế hay bổ sung FR hiện tại, và phương án khi chuyến bay không có media |

### 2.6. `BE-REQ-206` — Báo cáo Snapshot bất biến (Giới hạn phạm vi V3)

| Điểm V3 | Đang có | Xung đột | Đề xuất |
|---|---|---|---|
| Chỉ `Manager` (trong vùng) và `SystemAdmin` truy cập Báo cáo | `rbac-matrix.md` §4 (dòng 216–226) mở cho `Analyst` gọi `GET/POST/PUT/DELETE/submit/generate/download` `/reports` và `/reports/statistics`; `MASTER_SYSTEM_SPEC.md` §4 (dòng 136) cho `Analyst` xem/tạo và `Technician` xem danh sách | **Xung đột RBAC trực tiếp** với `rbac-matrix.md` và `MASTER_SYSTEM_SPEC.md` v2.2 | Thu hẹp quyền toàn bộ nhóm `/reports*` V3 chỉ còn `SystemAdmin` và `Manager` (trong vùng); `Inspector`/`Analyst`/`Technician` nhận `403` (`C-02`/`C-05`); **xin Human Owner xác nhận** |
| Chỉ triển khai 2 loại PDF (Mission Audit Snapshot bất biến & Biên bản Nghiệm thu Ticket `Closed`); bỏ Excel & Báo cáo Tổng hợp đợt này | `Reports` (`ReportType`) và `api-index.md` (`?format=`, `/reports/statistics`) cùng `BE-REQ-005` **FR-015** đang bao gồm cả Excel & báo cáo tổng hợp khoảng ngày (`DateFrom/DateTo`, `ReportMissions`) | Thu hẹp phạm vi so với `FR-015` (giảm scope — không làm phá kiến trúc nhưng cần khóa rõ Out of Scope ở V3) | Giữ phạm vi V3 chỉ xuất 2 PDF nêu trên; trả `400`/`501` hoặc ẩn lựa chọn Excel/Tổng hợp và ghi rõ vào `HANDOFF.md` (`D-18`) |
| Báo cáo Audit Toàn trình theo Nhiệm vụ (PDF Snapshot): đóng băng theo trục thời gian khi Mission `Completed` (trước đó chỉ xem trước); tải lại trả nội dung bất biến; chỉ sinh phiên bản mới khi bấm Tạo bản mới (không ghi đè bản cũ) | `Reports` hiện chỉ có 1 cột `Snapshot jsonb NULL` (1 bản ghi cho 1 Report, đóng băng khi `Approved`); `ReportSnapshot.cs` (dòng 54–56, 63) đang dùng fallback `"N/A"` | 1. 1 cột `Snapshot` trên `Reports` không hỗ trợ lưu nhiều phiên bản bất biến (`v1, v2...`) cho cùng 1 Mission mà không ghi đè bản cũ.<br>2. Fallback `"N/A"` trong `ReportSnapshot.cs` đang vi phạm **`C-05`** (*cấm `"N/A"`*) | Thêm bảng `ReportSnapshots` (append-only, `MissionId`, `VersionNumber`, `PayloadJson jsonb`, `CreatedById`, `CreatedAt`) và bảng/endpoint Biên bản Nghiệm thu Ticket `Closed`; xóa triệt để `"N/A"` khỏi `ReportSnapshot` (`C-05`) |

---

## 3. Danh sách Route và Bảng/Cột dự kiến theo từng `BE-REQ-201..206`

> Toàn bộ migration DB chỉ nằm trong `Services/OperationsService/`. Toàn bộ route mới phải tránh cụm cảnh báo `W-01..W-12` trong `docs/contracts/api-index.md`, dùng `ApiResponse` `camelCase`, `page`/`pageSize` 1-based, sắp xếp mặc định `DESC`, đủ `[ProducesResponseType]` `200/400/401/403/404/(409)`.

### `BE-REQ-201` — Tài sản lưới 110kV (`TransmissionLine → Tower & Span`)
- **Route dự kiến thêm / mở rộng (OperationsService):**
  - `GET /lines`, `GET /lines/{id}`, `POST /lines`, `PUT /lines/{id}`, `DELETE /lines/{id}` (CRUD cho `SystemAdmin`/`Manager` trong vùng; `GET` chỉ đọc theo vùng cho 5 role)
  - `PUT /lines/{id}/towers/reorder` (chỉnh thứ tự cột trên tuyến, tự cập nhật `Spans` bị ảnh hưởng, chặn `409` nếu đụng mission chưa kết thúc)
  - `GET /spans`, `GET /spans/{id}` (chỉ đọc theo vùng cho 5 role vẽ bản đồ; hỗ trợ tham số lịch sử/báo cáo bỏ lọc `Span.IsActive`)
  - Mở rộng `GET|POST|PUT /towers`, `POST /towers/import` (đổi `poleType → towerType`, hỗ trợ `transmissionLineId`, `sequenceOrder`, `isActive`, import danh sách theo thứ tự tự sinh `Spans`)
- **Bảng / Cột dự kiến (OperationsService Migration):**
  - Bảng mới `TransmissionLines`: `Id`, `RegionId` (FK `Regions`, NOT NULL), `LineCode` (unique), `Name`, `VoltageKv` (`110`), `IsActive`, + audit columns.
  - Sửa bảng `Towers`: đổi cột `PoleType → TowerType`; thêm `TransmissionLineId` (FK `TransmissionLines`), `SequenceOrder` (`int`), `IsActive` (`bool`, default `true`); unique `(TransmissionLineId, TowerCode) WHERE NOT IsDeleted`.
  - Bảng mới `Spans`: `Id`, `TransmissionLineId` (FK), `FromTowerId` (FK `Towers`), `ToTowerId` (FK `Towers`), `SpanCode`, `SequenceOrder` (`int`), `Geom` (`geometry(LineString, 4326)`), `LengthMeters` (`double`), `IsActive` (`bool`), + audit columns.

### `BE-REQ-202` — Tầng Dự án (`InspectionProject`) & Giữ/nhả cột
- **Route dự kiến thêm / mở rộng (OperationsService):**
  - `GET /projects`, `GET /projects/{id}`, `POST /projects`, `PUT /projects/{id}` (`SystemAdmin` & `Manager` trong vùng; role thực thi → `403`)
  - `POST /projects/{id}/activate`, `POST /projects/{id}/complete` (yêu cầu `earlyCloseReason` nếu `< 100%`, chặn `409` nếu còn mission đã điều phối chưa kết thúc), `POST /projects/{id}/cancel` (`409` tương tự)
  - `PUT /projects/{id}/towers` (thêm/bỏ cột phạm vi khi `Draft`/`Active`, chặn bỏ cột có kết quả kiểm tra hoặc nằm trong MF01/Mission hiệu lực)
  - `GET /projects/{id}/makeup-towers` (danh sách cột chưa kiểm tra / `Skipped` chờ bay bù)
  - Mở rộng `GET|POST /pre-mission-assessments`, `POST /pre-mission-assessments/{id}/create-mission` (không dùng route legacy `W-05`), `GET /missions`, `GET /missions/{id}`, `POST /missions/{id}/dispatch` (kiểm giữ/nhả cột trong cùng Dự án, lưu snapshot Span, trả `projectCode`/`projectName` read-only).
- **Bảng / Cột dự kiến (OperationsService Migration):**
  - Bảng mới `InspectionProjects`: `Id`, `ProjectCode` (unique), `Name`, `RegionId` (FK `Regions`), `ManagerId` (FK `Users`), `Status` (`Draft | Active | Completed | Cancelled`), `StartDate`, `EndDate`, `EarlyCloseReason`, `ClosedAt`, `ClosedById`, + audit columns.
  - Bảng mới `InspectionProjectTowers`: `Id`, `ProjectId` (FK), `TowerId` (FK `Towers`), `IsInspected` (`bool`), `LastConfirmedAt`, + audit columns; unique `(ProjectId, TowerId)`.
  - Sửa `PreMissionAssessments`: thêm `ProjectId` (`uuid NULL`, FK `InspectionProjects`).
  - Sửa `Missions`: thêm `ProjectId` (`uuid NULL`, FK `InspectionProjects`).
  - Bảng mới `MissionSpans`: `Id`, `MissionId` (FK), `SpanId` (FK `Spans`), `SnapshotGeom` (`geometry(LineString, 4326)`), `SpanCodeSnapshot`, `SequenceOrder` (snapshot tại thời điểm `Dispatch`).

### `BE-REQ-203` — Báo lỗi hiện trường & Gắn tài sản lỗi
- **Route dự kiến thêm / mở rộng (AIInspectionService & OperationsService):**
  - Mở rộng `PUT /anomalies/{id}/tower` (hoặc mở rộng thành chọn tài sản `TargetAssetType: Tower | Span` + `TowerId`/`SpanId` — giữ path chuẩn `W-02` hoặc đổi có ghi delta `HANDOFF.md`), `PUT /anomalies/{id}/validate` (bắt buộc có `TowerId` hoặc `SpanId` trước khi Approve; bỏ qua gRPC nếu mã `OTHER`)
  - `POST /field-reports` (hoặc `POST /anomalies/field-report` — chọn 1 route duy nhất tránh trùng `W-02`/`W-03`): `Inspector` / `Technician` gửi báo lỗi hiện trường (Tower/Span, mô tả, Severity, ảnh/video không GPS, không qua FastAPI, tùy chọn `sourceTicketId`); `Emergency` bắn Notification ngay cho `Analyst`
  - `GET /defect-categories` (trả 5 class AI + `OTHER`)
- **Bảng / Cột dự kiến (OperationsService Migration):**
  - Sửa `DetectedAnomalies`: thêm `TargetAssetType` (`varchar(16)` — `Tower | Span`), `SpanId` (`uuid NULL`, FK `Spans`), `SourceTicketId` (`uuid NULL`, FK `MaintenanceTickets`), `ReportedById` (`uuid NULL`, FK `Users`), `Severity` (`Normal | Emergency`), `Description` (`varchar(500) NULL`); cập nhật CHECK constraint cho `TowerId`/`SpanId` khi `Confirmed`/`Approved`.
  - Dữ liệu seed `DefectCategories`: thêm bản ghi cố định `CategoryCode = 'OTHER'` (chỉ dùng thủ công, RiskScore/SLA mặc định chờ Human Owner chốt).
  - *(Tùy câu trả lời về đính kèm nhiều file)*: nếu báo lỗi hiện trường hỗ trợ > 1 ảnh/video trên 1 khuyết tật, cân nhắc `DetectedAnomalies.MediaId` nullable + bảng `AnomalyMedia`, hoặc 1 `InspectionMedia` nhóm.

### `BE-REQ-204` — Phiếu bảo trì V3 (Ẩn vật tư, giữ lịch sử cũ)
- **Route dự kiến thêm / mở rộng / deprecate (OperationsService):**
  - Deprecate / khóa ghi `POST /maintenance/tickets/{id}/materials` (giữ `MaterialLogs` read-only trong `GET /maintenance/tickets/{id}`).
  - Mở rộng `PUT /maintenance/tickets/{id}/status` (khi `InProgress` giữ `ActualStartedAt` lần đầu; khi `PendingVerification` bắt buộc ảnh Trước–Sau + `rootCause`, `correctiveAction`, `executionMethod`, `actualCompletedAt`; khi trả làm lại bắt buộc `reworkReason`).
  - Mở rộng `PUT /maintenance/tickets/{id}/close` (thêm `verificationNotes`).
  - Xem xét lại `POST /maintenance/tickets` (có giữ tạo tay hay bắt buộc `anomalyId`).
- **Bảng / Cột dự kiến (OperationsService Migration):**
  - Sửa `MaintenanceTickets`: thêm `MissionId` (`uuid NULL`, FK `Missions`), `ProjectId` (`uuid NULL`, FK `InspectionProjects`), `RootCause` (`text NULL`), `CorrectiveAction` (`text NULL`), `ExecutionMethod` (`varchar(20) NULL` — `PowerCut | Hotline`), `ActualCompletedAt` (`timestamptz NULL`), `VerificationNotes` (`text NULL`). (Giữ `StartedAt` làm `ActualStartedAt`, sửa code không ghi đè khi rework).
  - Bảng mới `MaintenanceTicketReworks`: `Id`, `TicketId` (FK `MaintenanceTickets`), `ReworkNumber` (`int`), `Reason` (`text`), `RequestedById` (FK `Users`), `RequestedAt` (`timestamptz`), `ResubmittedAt` (`timestamptz NULL`).

### `BE-REQ-205` — Analyst độc lập AI, "Xác nhận sạch" & Cắt frame video
- **Route dự kiến thêm / mở rộng (AIInspectionService & OperationsService):**
  - `GET /missions/{missionId}/media` (trả toàn bộ ảnh/video của Mission, kể cả media 0 lỗi, kèm `aiProcessingStatus`, `reviewStatus`, danh sách anomalies)
  - `POST /missions/{missionId}/media/{mediaId}/mark-clean` (Analyst xác nhận sạch thủ công, khóa cứng)
  - `POST /missions/{missionId}/media/{mediaId}/captured-frames` (lưu ảnh frame cắt từ `<canvas>` kèm `timestampSeconds`, `AiProcessingStatus = Skipped`)
  - `POST /missions/{missionId}/media/{mediaId}/manual-anomalies` (tạo lỗi Manual gắn `Tower`/`Span`, chốt thẳng `Approved`, tự sinh `MaintenanceTicket` `Open`)
  - Mở rộng `POST /missions/{id}/complete` (kiểm tra điều kiện đóng Mission mới theo quyết định Human Owner).
- **Bảng / Cột dự kiến (OperationsService Migration):**
  - Sửa `InspectionMedia` (và đồng bộ mapping `AIInspectionService`): tách `ValidationStatus` thành `AiProcessingStatus` (`Queued | Processing | Completed | Failed | Skipped`) và `ReviewStatus` (`Pending | Clean | HasAnomalies`); thêm `ParentMediaId` (`uuid NULL`, self FK `InspectionMedia`), `TimestampSeconds` (`double NULL`), `ReviewedById` (`uuid NULL`, FK `Users`), `ReviewedAt` (`timestamptz NULL`); đồng bộ `MissionId` nullable ở C# entity.

### `BE-REQ-206` — Báo cáo Snapshot bất biến (Giới hạn phạm vi V3)
- **Route dự kiến thêm / mở rộng (OperationsService):**
  - `GET /missions/{missionId}/audit-report/preview` (xem trước khi chưa `Completed`)
  - `GET /missions/{missionId}/audit-report/snapshots` (danh sách các phiên bản snapshot của Mission)
  - `POST /missions/{missionId}/audit-report/snapshots` (tạo snapshot mới bất biến khi Mission `Completed`, không ghi đè bản cũ)
  - `GET /missions/{missionId}/audit-report/snapshots/{snapshotId}/download` (tải PDF từ snapshot bất biến)
  - `GET /maintenance/tickets/{id}/acceptance-report/download` (xuất PDF Biên bản Nghiệm thu cho phiếu `Closed`)
  - Thu hẹp RBAC `/reports*` chỉ còn `Manager` (trong vùng) & `SystemAdmin`; tạm ẩn/không triển khai Excel và Báo cáo Tổng hợp.
- **Bảng / Cột dự kiến (OperationsService Migration):**
  - Bảng mới `ReportSnapshots`: `Id`, `MissionId` (FK `Missions`), `VersionNumber` (`int`), `SnapshotJson` (`jsonb`), `ContentHash` (`varchar(64)`), `CreatedById` (FK `Users`), `CreatedAt` (`timestamptz`), unique `(MissionId, VersionNumber)`.
  - Sửa logic `ReportSnapshot.cs`: loại bỏ hoàn toàn `"N/A"` (`C-05`).

---

## 4. Câu hỏi cho Human Owner

1. **Phạm vi báo lỗi hiện trường của `Inspector` / `Technician` (`BE-REQ-203`):**
   Cụm từ *"trong phạm vi được giao"* được kiểm tra theo **vùng địa lý gán cho user (`UserGeographicScopes`)** (cho phép báo mọi cột/khoảng cột trong vùng) hay **chỉ các cột/khoảng cột thuộc `MissionAssignments` / `MaintenanceTickets` đang được phân công**?
2. **Điều kiện đóng Mission mới (`POST /missions/{id}/complete` — `BE-REQ-205`):**
   Điều kiện *"chỉ cho phép đóng khi có ít nhất 1 media đã xong AI hoặc đã có thao tác thẩm định thủ công từ Analyst"* có **thay thế/bổ sung** `FR-008` (`BE-REQ-005`) hiện tại không? Trường hợp chuyến bay gặp sự cố/thời tiết buộc dừng giữa chừng khi chưa có media nào thì có cho đóng (`Completed`) không hay bắt buộc `Suspend`/`Cancel`?
3. **Giá trị `RiskScore` và `SLA` mặc định của mã lỗi `OTHER` (`BE-REQ-203`):**
   Giá trị `RiskScore` và hạn `SLA` (giờ/ngày để tính `DueDate` cho `MaintenanceTicket`) cho mã `OTHER` ở 2 mức `Normal` và `Emergency` là bao nhiêu (có cần đưa vào `SystemSettings` không)?
4. **Duyệt sửa Constitution `C-02` (D-07) & Supersede các FR `FROZEN` của `BE-REQ-005`:**
   Xác nhận cho phép cập nhật `.specify/memory/constitution.md` theo `docs/v3/CONSTITUTION_V3_PROPOSAL.md` (bỏ `materials` khỏi D-07 ở `C-02`) và cho phép `BE-REQ-201..206` thay thế (supersede) các điều khoản xung đột trong `BE-REQ-005` (`FR-012` bỏ cho phép `TowerId IS NULL` khi duyệt, `FR-013` ticket luôn `Open` thay vì tự gán Technician, `FR-014` bỏ bắt buộc vật tư, `FR-015` giới hạn báo cáo V3)?
5. **Xử lý endpoint cũ của Phiếu bảo trì (`BE-REQ-204`):**
   - Với `POST /maintenance/tickets/{id}/materials`: xóa hẳn route, trả `410 Gone`, hay chặn `403/400` ở code để giữ tương thích test cũ tới khi bỏ?
   - Với `POST /maintenance/tickets` (tạo tay bởi `Manager`/`Admin`): V3 có còn cho phép tạo tay (với điều kiện bắt buộc `anomalyId`) hay bỏ hẳn tạo tay vì phiếu chỉ sinh từ `Approve` khuyết tật?
6. **Quyền xem Báo cáo của `Analyst` & `Technician` (`BE-REQ-206`):**
   Xác nhận thu hẹp quyền `/reports*` chỉ còn `Manager` (trong vùng) + `SystemAdmin`, đồng nghĩa `Analyst` và `Technician` sẽ nhận `403` (trái với `rbac-matrix.md` §4 và `MASTER_SYSTEM_SPEC.md` §4 v2.2 hiện tại)?
7. **Chi tiết biên về Media & Trạng thái Mission (`BE-REQ-203`, `BE-REQ-205`):**
   - Một báo lỗi hiện trường có cho đính kèm nhiều ảnh/video cùng lúc không (nếu có, `DetectedAnomalies.MediaId` cần chuyển nullable và thêm bảng nối)?
   - Khi `Mission.Status == Suspended`, `Analyst` có được phép thẩm định media / "Xác nhận sạch" / cắt frame không (V3 chỉ nêu mở ở `InProgress` & `Completed` và chỉ chặn `Cancelled`)?
   - Tên trạng thái duyệt khuyết tật thống nhất giữ chuỗi DB `Confirmed` (`StatusConfirmed`) kèm map UI `"Đã xác nhận"`/`Approved` hay migrate chuỗi DB thành `Approved`?
