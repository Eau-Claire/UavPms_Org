# UAV-PMS Backend — Dữ liệu thực tế cho Report 1–4

> **Mốc đối chiếu:** commit `7ad006e` (đang chạy trên production), DB production đọc ngày 02/12/2026.
> Mọi đường dẫn tính từ gốc repo BE. Ký hiệu trạng thái:
> **[CODE]** đúng theo source hiện tại · **[PROD]** cấu hình / dữ liệu thật trên production · **[CHƯA XONG]** hạn chế hoặc tính năng chưa hoàn thành.

---

## 1. SystemSettings

**Nguồn:**
- Danh sách key: `Shared/UavPms.Shared.Contracts/Constants/SettingKeys.cs`.
- Đọc key theo nhóm (OTP / Token / AI / Drone): `Services/*/Infrastructure/Services/SystemSettingService.cs`, giống nhau ở Ops, AI và Identity.
- Đọc từng key lẻ (không qua service): `Services/OperationsService/UavPms.OperationsService.Infrastructure/Services/MissionResourceGuard.cs` (`GetPositiveIntSettingAsync`, `GetPositiveDoubleSettingAsync`, `GetFlightPlanningSettingsAsync`).

**Cách đọc [CODE]:**
- Identity và AI đọc DB mỗi lần, không cache.
- Ops cache trong RAM 60 giây (`SystemSettingService.CacheDuration`).
- Key thiếu, hoặc giá trị không hợp lệ (≤ 0 với các key "Positive"), thì dùng **Default** trong code.
- Chỉ SystemAdmin được đọc và sửa (`SystemSettingsController`, `[Authorize(Roles = SystemAdmin)]`).

| Key | Default (code) | Giá trị PROD | DataType (PROD) | Mô tả / nơi dùng |
|---|---|---|---|---|
| **Auth** | | | | |
| `Auth:AccessTokenExpiryMinutes` | 60 | **180** | Int | Hạn JWT access token. `JwtProvider.GenerateAccessToken`, `UserTokenService` |
| `Auth:RefreshTokenExpiryDays` | 7 | 7 | Int | Hạn refresh token. `UserTokenService.cs:78` |
| `Auth:DeviceTrustDays` | 30 | 30 | Int | Gia hạn thiết bị tin cậy. `LoginCommandHandler.DeviceTrustDaysAsync` |
| `Auth:StepUpTokenExpiryMinutes` | 5 | 5 | Int | `StepUpOtpStrategy.cs:38` |
| `Auth:VerificationTokenExpiryMinutes` | 10 | 10 | Int | Token quên mật khẩu. `ForgotPasswordOtpStrategy.cs:32` |
| **Otp** | | | | |
| `Otp:ExpiryMinutes` | 15 | 15 | Int | `RedisOtpService`, `OtpTimingDto.From` |
| `Otp:CooldownSeconds` | 30 | 30 | Int | Thời gian chờ gửi lại. `RedisOtpService.cs:49` |
| `Otp:MaxAttempts` | 5 | 5 | Int | `RedisOtpService.cs:138` |
| `Otp:BypassCode` | `""` (tắt) | **đang bật** (mã thử) | String | OTP mock cho môi trường test. Xóa giá trị là tắt mock (`RedisOtpService.cs:57,91`). **[PROD] tạm thời** |
| **Assessment (MF01)** | | | | |
| `Assessment:ValidityHours` | 168 | 168 *(seed 02/12)* | Int | Hạn hồ sơ đánh giá, trần 168 h. `MissionResourceGuard.GetAssessmentValidityHoursAsync` |
| `Assessment:MaxWindMetersPerSecond` | 12 | 12 | Double | `PreMissionAssessmentService.cs:608` → `AssessmentWeatherForecast.EvaluateAsync` |
| `Assessment:AverageSpeedKmh` | 36 | 36 | Double | Mục 4 |
| `Assessment:ReserveBatteryPercent` | 20 | 20 | Double | Mục 4 (phải < 100, sai thì dùng mặc định) |
| `Assessment:InspectionMinutesPerTower` | 3 | 3 | Double | Mục 4 |
| `Assessment:MaxSplitFlights` | 4 | 4 | Int | Mục 4 |
| `Assessment:FallbackTowerSpacingKm` | 0.35 | 0.35 | Double | Mục 4 |
| **Ai** | | | | |
| `Ai:EmergencyConfidenceThreshold` | 0.80 | 0.80 | Double | Gửi kèm từng request gRPC chấm điểm (`GrpcInspectionEvaluationClient`) |
| `Ai:CriticalScoreThreshold` | 90 | 90 | Double | như trên |
| `Ai:HighScoreThreshold` | 75 | 75 | Double | như trên |
| `Ai:MediumScoreThreshold` | 50 | 50 | Double | như trên |
| `Ai:EmergencyWeight` | 45 | 45 | Double | như trên |
| `Ai:MaxConfidenceWeight` | 55 | 55 | Double | như trên |
| `Ai:RunTimeoutMinutes` | 30 | 30 | Int | `AiRunTimeoutJob` (AI service): lượt AI quá hạn → Failed `AI_TIMEOUT` |
| `Ai:DefaultPreferredModel` | SERVER | SERVER | String | **Không có nơi dùng**, bị ẩn khỏi màn hình (`SystemSettingService.KeysWithoutConsumer`) |
| `Ai:TimeoutSeconds` | 60 | 60 | Int | **Không có nơi dùng**, bị ẩn |
| `AiLabel:<nhãn>` (6 key) | — | có | String | Ánh xạ nhãn model → `DefectCategory`; `NONE` = bỏ qua (`ProcessAiAnalysisResultCommandHandler`) |
| **Media** | | | | |
| `Media:MaxUploadSizeMb` | 50 | 50 | Int | Giới hạn upload, **kẹp ≤ trần máy chủ** `InspectionMedia:MaxFileSizeBytes` = 50 MB (`appsettings.json`; gateway Kestrel 52 MB). `UploadInspectionImageCommandValidator.MaxFileSizeBytesAsync` |
| **Drone** | | | | |
| `Drone:CriticalBatteryThreshold` / `WarningBatteryThreshold` / `MinRfLinkThreshold` | 30 / 50 / 50 | 30 / 50 / 50 | Double | `DroneTechnicalHealthEvaluationPolicy.cs:70-72` |
| `Drone:InspectionValidityDays` | 7 | 7 | Int | `DroneTechnicalInspectionService.cs:103` |
| **Mission** | | | | |
| `Mission:ConfirmationDeadlineHours` | 24 | 24 | Int | `PreMissionAssessmentService.cs:957` |
| `Mission:StartToleranceMinutes` | 120 | 120 | Int | `MissionLifecycleService.cs:465` |
| `Mission:CheckInGeofenceRadiusMeters` | 50 | 50 *(seed 02/12)* | Double | `MissionLifecycleService.cs:291` |
| **Maintenance** | | | | |
| `Maintenance:EmergencySlaDays` | 1 | 1 *(seed 02/12)* | Int | Hạn phiếu tự sinh (khẩn). Ops `MissionLifecycleService.cs:1529`, AI `ReviewMissionAiDetectionCommandHandler.cs:152` |
| `Maintenance:StandardSlaDays` | 7 | 7 *(seed 02/12)* | Int | như trên (thường) |
| **Reminder** | | | | |
| `Reminder:CheckInOverdueMinutes` / `EmergencyReviewMinutes` / `MaintenanceDueHours` / `MaintenanceEmergencyDueHours` / `MissionOverdueMinutes` | 15 / 30 / 24 / 2 / 30 | giống | Int | `DeadlineReminderJob.cs:99,171,219,221,142` |
| `Schedule:DefaultPlannedDurationHours` | 4 | thiếu | — | **Không có nơi dùng**, bị ẩn |

**Các giá trị vẫn ghi cứng trong code [CODE]:**
- Trần hồ sơ đánh giá 168 h (FR-006): `MissionResourceGuard.MaxAssessmentValidityHours`.
- File minh chứng phiếu bảo trì ≤ 50 MB: `MaintenanceTicketService.cs:364`. Không đọc từ `Media:MaxUploadSizeMb`.
- Định dạng upload `jpg/jpeg/png/webp/tif/tiff/mp4`: `UploadInspectionImageCommandValidator.cs`.
- Lỗi khẩn khi `SeverityWeight ≥ 4`: `DetectedAnomaly.EmergencySeverityWeight`.
- Gộp lỗi trùng trong video (IoU ≥ 0,5, lệch ≤ 1 s): `DetectionMatcher.cs:24-25`.
- Lệch tối đa giữa frame và điểm GPS: 1,5 s (`VideoGpsTrack.MaxGapSeconds`).

## 2. Schema `InspectionMedia`

**Nguồn:**
- Entity: `Services/OperationsService/UavPms.OperationsService.Domain/Entities/InspectionMedia.cs`.
- Cấu hình: `…Infrastructure/Persistence/Configurations/UavPmsConfigurations.cs` (`InspectionMediaConfiguration`).
- Read model phía AI: `Services/AIInspectionService/UavPms.AIInspectionService.Domain/Entities/InspectionMedia.cs`.

Cột trên **[PROD]** (đọc từ `information_schema`):

| Cột | Kiểu PostgreSQL | Null | Ghi chú |
|---|---|---|---|
| Id | uuid | NO | PK |
| MissionId | uuid | **NO** | Bắt buộc. Upload độc lập (không thuộc nhiệm vụ) đã bỏ (`UploadStandaloneAnalysisCommandHandler.cs:73`) |
| TowerId | uuid | YES | BE tự gắn theo GPS (mục 3) |
| CaptureLocation | geometry (Point 4326) | YES | EXIF GPS, hoặc tọa độ FE gửi khi ảnh không có EXIF |
| UploadedBy | uuid | YES | |
| MediaType | varchar | NO | `Image` / `Video` |
| FileUrl | varchar(2048) | NO | Khóa đối tượng MinIO |
| ValidationStatus | varchar | NO | |
| CapturedAt | timestamptz | NO | |
| Checksum | varchar(64) | YES | SHA-256, unique theo (MissionId, Checksum) khi chưa xóa |
| FileSizeBytes | bigint | YES | |
| WidthPx / HeightPx | integer | YES | |
| DurationSeconds / Fps | double precision | YES | Chỉ video |
| **GpsTrackJson** | **jsonb** | **YES** | Chỉ video: `[{"seconds":0,"latitude":..,"longitude":..}]`, mỗi giây một điểm, đọc từ luồng phụ đề GPS (DJI, `tx3g`) |
| CreatedAt / UpdatedAt / CreatedBy / UpdatedBy / IsDeleted / DeletedAt | — | — | `BaseEntity` |

**Migration:** `Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/20261202145018_AddInspectionMediaGpsTrack.cs`.
- Nội dung: `ALTER TABLE "InspectionMedia" ADD "GpsTrackJson" jsonb`.
- **[PROD]** đã áp ngày 02/12/2026 (có backup `~/db-backups/pre-AddInspectionMediaGpsTrack-20261202T145259Z.dump`).

## 3. DTO: Media Upload và Mission Detail

### 3.1 `POST /api/v1/missions/{id}/media`

**Nguồn:** `MissionController.UploadMedia`.

Request (`multipart/form-data`). **Không có `towerId`**, từ commit `ec14f86`; FE gửi thừa thì bị bỏ qua.

| Trường | Kiểu | Bắt buộc | Ghi chú |
|---|---|---|---|
| `file` | IFormFile | Có | jpg/jpeg/png/webp/tif/tiff/mp4, ≤ `Media:MaxUploadSizeMb`, kiểm tra chữ ký file |
| `capturedAt` | DateTime? | Không | Không gửi thì dùng EXIF `DateTimeOriginal`, cuối cùng là giờ hiện tại. Không được ở tương lai quá 5 phút |
| `latitude`, `longitude` | double? | Không | **Chỉ dùng khi ảnh không có EXIF GPS** (`5b1b1ca`) |

`POST /api/v1/inspections/upload` (`InspectionController.UploadImage`) dùng cùng command, thêm trường `missionId` trong form.

**Xử lý [CODE]:** `UploadInspectionImageCommandHandler.Handle`
1. Kiểm tra nhiệm vụ: không ở Draft/PendingAcceptance/Cancelled.
2. Kiểm tra quyền `CanUploadAsync`: SystemAdmin, hoặc Inspector/Analyst được giao và có vùng.
3. SHA-256: file trùng trong cùng nhiệm vụ thì trả lại media cũ với `isDuplicate: true`.
4. Lấy GPS: **EXIF thắng**, không có thì dùng `latitude`/`longitude`.
5. Gắn cột: `NearestMissionTowerIdAsync`, cột mục tiêu gần nhất theo Haversine, không giới hạn bán kính, hai cột cách bằng nhau thì lấy `Sequence` nhỏ hơn. Không có GPS thì `null`.
6. Video: lưu `GpsTrackJson` (`VideoGpsTrack.Extract`).
7. Ghi outbox `InspectionMediaUploadedEvent`, đẩy realtime `MEDIA_UPLOADED`.

Response `data` = `UploadInspectionImageResult` (`…/Commands/UploadImage/UploadInspectionImageResult.cs`):
`mediaId, missionId, towerId?, fileUrl, mediaType, capturedAt, checksum?, fileSizeBytes?, widthPx?, heightPx?, durationSeconds?, fps?, isDuplicate`.
**Không trả tọa độ chụp.**

### 3.2 `GET /api/v1/missions/{id}`

**Nguồn:** `GetMissionDetailsQueryHandler` → `MissionDto` (`…/Features/Missions/DTOs/MissionDto.cs`).

Trường:
`id, missionCode, title, routeData, assignedToUserId, assignedToEmail, droneCode, inspectorId?, inspectorEmail, uavId?, scheduledStartAt?, regionId?, regionName?, scheduleId?, scheduleName?, `**`preMissionAssessmentId?, preMissionAssessmentCode?`**`, missionType, priority, objective, priorityDefects[], emergencyReason?, isImmediate, triggerReason?, plannedStart?, plannedEnd?, actualStart?, actualCompleted?, boundaryWkt?, team[] (MissionAssignmentDto), status, description, managerId?, managerEmail, targets[] (MissionTargetDto), assignedToUsername?, droneId?, confirmationDeadline?, managerInstructions?, createdAt, updatedAt?`.

- `preMissionAssessmentCode` = `PMA-` + 8 ký tự đầu của Id viết hoa (`AssessmentMappingExtensions.AssessmentCode`). Từ commit `51da3f3`. Cùng có trong `GET /missions`, `GET /missions/my`, `PUT /missions/{id}`.
- `MissionTargetDto`: `towerId, towerCode, sequence, inspectionStatus, latitude?, longitude?, regionId?`.

### 3.3 Lỗi AI kèm GPS

**Nguồn:** `ProcessAiAnalysisResultCommandHandler`.

`DetectedAnomaly.Location` lấy theo thứ tự ưu tiên:
1. GPS do worker gửi (hiện worker không gửi).
2. Video: tra `GpsTrackJson` theo `FrameTimeSeconds`.
3. Ảnh: `InspectionMedia.CaptureLocation` (từ `2ff25e7`).

`TowerId` = cột worker gửi, nếu không có thì cột của media, nếu vẫn không có thì `IMissionTowerLocator.NearestTowerAsync` (`Services/AIInspectionService/UavPms.AIInspectionService.Infrastructure/Services/MissionTowerLocator.cs`).

## 4. Công thức MF01 (BR-21)

**Nguồn:**
- `Services/OperationsService/UavPms.OperationsService.Application/Features/Assessments/Policies/UavScopeSuitabilityPolicy.cs`
- `FlightPlanningSettings.cs` (cùng thư mục)
- `MissionResourceGuard.GetFlightPlanningSettingsAsync`

Ký hiệu: v = `AverageSpeedKmh`, r = `ReserveBatteryPercent`, m = `InspectionMinutesPerTower`, S = `MaxSplitFlights`, f = `FallbackTowerSpacingKm`.

- **Chiều dài hành lang** `corridorKm` = tổng khoảng cách Haversine (bán kính Trái Đất 6371,0088 km) giữa các cột liên tiếp, theo thứ tự `Sequence`. Chặng có cột thiếu tọa độ thì cộng `f` km. Làm tròn 3 chữ số (`EstimateCorridorKm`).
- **Thời gian nhiệm vụ** `missionMinutes = round(corridorKm / v × 60 + towerCount × m, 1)` (`MissionMinutes`).
- **Thời gian bay hiệu dụng** `effectiveFlightMinutes = round(enduranceMinutes × (1 − r/100), 1)`.
- **Quãng bay theo pin** `enduranceDistanceKm = effectiveFlightMinutes / 60 × v`. **Phủ tối đa** `maxCoverageKm = round(min(enduranceDistanceKm, operationalRangeKm), 2)`.
- **Số chuyến** `flightsNeeded = max(1, ceil(missionMinutes / effectiveFlightMinutes), ceil(corridorKm / operationalRangeKm))`.
- **Kết luận:**
  - `flightsNeeded = 1` → `Suitable`.
  - `≤ S` → `SuitableWithSplit`.
  - `> S` → `Unsuitable`.
  - UAV chưa khai báo thời gian bay hoặc tầm hoạt động (≤ 0) → `Unsuitable`.
- **Ước tính GIS** (`UavManagementService.EstimateGisScopeDronesAsync`):
  - Không có số cột thì `assetCount = max(1, round(corridorKm / f))`.
  - Không có dữ liệu đầu vào nào thì `corridorKm = 5` km (giá trị ghi cứng).
  - Response trả `averageSpeedKmh`, `reserveBatteryPercent`, `inspectionMinutesPerAsset` theo DB.

## 5. MaintenanceTicket

**Nguồn:**
- Logic: `Services/OperationsService/UavPms.OperationsService.Infrastructure/Services/MaintenanceTicketService.cs`.
- Trạng thái: `…Domain/Enums/TicketStatus.cs` (`Open=0, Assigned=1, InProgress=2, PendingVerification=3, Closed=4, Cancelled=5`).

**Tạo tự động khi duyệt lỗi (BRL-09):**
- Ops: `MissionLifecycleService.cs:1505-1545`. AI: `ReviewMissionAiDetectionCommandHandler.cs:150-175`.
- Điều kiện: lỗi được Approve, nhiệm vụ không phải nhiệm vụ độc lập (`STD-`), và lỗi đó chưa có phiếu.
- Mỗi lỗi chỉ có một phiếu.
- `Status = Open`, `TechnicianId = null`, `ManagerId` = Manager của nhiệm vụ.
- `Priority`: lỗi khẩn → `Emergency`; Analyst chọn mức Low → `Low`; còn lại → `High`.
- `DueDate = now + Maintenance:EmergencySlaDays/StandardSlaDays`. `TicketCode = TKT-yyyyMMdd-NNNN`.
- Thông báo Manager kèm đẩy chuông realtime (`MaintenanceTicketNotifications.NotifyManagerTicketCreated`).

**Tạo tay:** `POST /maintenance/tickets` (Admin, Manager trong vùng).
- Thực tế luôn phải chọn Technician (`LoadTechnicianAsync` báo lỗi nếu trống), nên phiếu tạo tay ở trạng thái `Assigned`. Technician phải còn hoạt động và có vùng của phiếu (từ 03/12).
- Mã phiếu tạo tay **khác** phiếu tự sinh: `TCK-yyyyMMdd-NNN` (số thứ tự trong ngày, 3 chữ số, `MaintenanceTicketService.cs:88`). Phiếu tự sinh dùng `TKT-yyyyMMdd-NNNN` (4 chữ số ngẫu nhiên).

**Giao tay:** `PUT /maintenance/tickets/{id}/assign` (Admin, Manager).
- Chỉ áp dụng cho phiếu `Open` hoặc `Assigned` (giao lại được). Manager phải có vùng của phiếu (`EnsureManagerTicketScopeAsync`).
- Người được giao (từ 03/12, `EnsureTechnicianEligibleAsync`): có role Technician, tài khoản còn hoạt động (`TECHNICIAN_INACTIVE`), và có vùng của phiếu, tức vùng của cột lỗi (`TECHNICIAN_OUTSIDE_TICKET_REGION`). Danh sách chọn `GET /maintenance/tickets/technicians[?ticketId=]` lọc cùng luật: có `ticketId` thì Technician có vùng của phiếu; không có thì SystemAdmin thấy tất cả, Manager thấy Technician cùng vùng (`PickerRegionIdsAsync`).
- Sau khi giao: `Status = Assigned`, `AssignedAt = now`; đổi hạn thì đặt lại các cờ nhắc hạn.

**Chuyển trạng thái** (`UpdateTicketStatusAsync :236`, `CloseTicketAsync :478`):

| Từ | Sang | Ai | Điều kiện |
|---|---|---|---|
| Open / Assigned | InProgress | Technician được giao (hoặc Admin) | Phải đã có Technician |
| InProgress | PendingVerification | Technician được giao | Có đủ ảnh minh chứng Before **và** After |
| PendingVerification | InProgress (làm lại) | Manager / Admin | Bắt buộc ghi lý do (`REWORK_REASON_REQUIRED`) |
| PendingVerification | Closed | Manager / Admin | Có ảnh minh chứng (`PUT …/close`) |
| Open / Assigned | Cancelled | Manager / Admin | |
| Closed / Cancelled | — | — | Trạng thái cuối, không đổi được nữa |

**Mỗi bước ghi thêm:**
- Outbox `MaintenanceTicketRealtimeEvent` (`Created / Assigned / StatusChanged / ProofUploaded / Closed`).
- Thông báo cho bên còn lại kèm `NotificationPushEvent` để chuông nhảy ngay.

## 6. SignalR

**Hub 1:** `NotificationHub`, đường dẫn `/hubs/notifications`.
- Nguồn: `Services/NotificationService/UavPms.NotificationService.API/Hubs/NotificationHub.cs`; gửi qua `…/Services/RealtimeNotificationService.cs`.
- Hub yêu cầu đăng nhập.

| Nhóm | Ai vào | Cách vào |
|---|---|---|
| `user:{userId}` | Chính user đó | Tự động khi kết nối |
| `role:{role}` | Theo role trong JWT | Tự động |
| `mission_{id}` | SystemAdmin; Manager có `Mission.ManagerId` = mình; mọi thành viên được giao còn Active (Inspector / Analyst / Technician) (`NotificationHub.CanJoinMissionAsync`) | `JoinMissionGroup` / `LeaveMissionGroup` |
| `assessment_{id}` | SystemAdmin, hoặc Manager / Inspector có vùng của hồ sơ (`HasAssessmentRegionAsync`, read model `PreMissionAssessment`) | `JoinAssessmentGroup` |
| `assessments` / `assessments_region_{regionId}` | `assessments`: chỉ SystemAdmin. Manager / Inspector tự vào nhóm của từng vùng được gán | `JoinAssessmentsListGroup` / `LeaveAssessmentsListGroup` |
| `maintenance_{ticketId}` | Admin, Manager hoặc Technician của phiếu (kiểm tra DB) | `JoinMaintenanceGroup` |
| `maintenance` | Chỉ SystemAdmin | `JoinMaintenanceListGroup` |

| Sự kiện | Gửi tới |
|---|---|
| `NotificationReceived` | `user:{id}` hoặc `role:{r}` |
| `MissionLifecycleEvent` | `mission_{id}` |
| `AssessmentRealtimeEvent` | `assessment_{id}`, `assessments`, `assessments_region_{regionId}` (payload có `regionId`) |
| `MaintenanceTicketEvent` | `maintenance_{id}`, `maintenance`, `user:{manager}`, `user:{technician}`, `mission_{id}` |
| Trạng thái lượt AI | `user:{requestedBy}`, `mission_{id}` |

**Hub 2:** `TelemetryHub`, đường dẫn `/hubs/telemetry`.
- Nguồn: `Services/OperationsService/UavPms.OperationsService.API/Hubs/TelemetryHub.cs`. Hub yêu cầu đăng nhập.
- Nhóm `mission_{id}` (`JoinMission`) và `drone_{CODE}` (`JoinDrone`). Quyền vào kiểm tra theo `TelemetryScope`, cùng luật với REST.
- Sự kiện: `TelemetryUpdated`, `DroneOnline`, `DroneOffline`.
- `TelemetryAccessRevalidator` kiểm tra lại quyền mỗi 30 giây.

## 7. Hangfire và background worker

**Hangfire** (chỉ ở NotificationService, `Services/NotificationService/UavPms.NotificationService.API/Program.cs:214-218`):

| Job | Lịch | Ghi chú |
|---|---|---|
| `auto-cleanup-job` (`CleanupJob`) | Hằng tuần | |
| `push-notifications-sync` (`PushNotificationsJob`) | Mỗi phút | Gửi tối đa 200 thông báo mỗi lượt, thử lại email trong 24 h |
| `mission-confirmation-overdue-job` (`MissionConfirmationOverdueJob`) | Mỗi phút | Hangfire tắt thì chạy `MissionConfirmationOverdueHostedService` thay |
| `daily-summary-job` | — | **Đã xóa** (`RemoveIfExists`, commit `d920103`) |
| `ScheduledNotificationJob` | Hẹn giờ thủ công | Từ màn hình Hangfire dashboard |

**Hosted service:**
- **Ops:**
  - `OutboxDispatcher`: gửi outbox sang RabbitMQ.
  - `AiDetectionCompletedConsumer`.
  - `MqttDroneConsumer`: nhận telemetry MQTT vào RAM.
  - `DroneTelemetryMaintenanceJob`: quét offline mỗi 5 s, dọn bảng `DroneTelemetry` cũ mỗi 6 h.
  - `DeadlineReminderJob`: mỗi phút, đọc các key `Reminder:*`.
  - `PreMissionAssessmentExpiryJob`: mỗi 2 phút.
  - `TelemetryAccessRevalidator`.
- **AI:**
  - `InspectionMediaUploadedConsumer`, `AIAnalysisResultConsumer`, `AIAnalysisRequestTopologyInitializer`, `OutboxDispatcher`.
  - `AiRunTimeoutJob`: mỗi phút, đọc `Ai:RunTimeoutMinutes`.
  - `MockAIAnalysisConsumer`: chỉ chạy khi `MockAI:Enabled=true`. **[PROD] đang false.**
- **Notification:** `NotificationPushConsumer`, `MaintenanceTicketRealtimeConsumer`, `MaintenanceTicketAssignedConsumer`, `MissionCreatedConsumer`, `MissionDispatchedConsumer`, `MissionLifecycleRealtimeConsumer`, `AssessmentRealtimeConsumer`, `DefectDetectedConsumer`, `AIAnalysisStatusChangedConsumer`.

## 8. Ma trận RBAC theo endpoint

**Nguồn:**
- Sinh tự động từ `[Authorize(Roles=…)]` của mọi controller trong `Services/*/*API/Controllers/*.cs` (cấp action, nếu không có thì lấy cấp controller).
- Hằng số role: `Shared/UavPms.Shared.Contracts/Constants/UserRoles.cs`.
- Đã đối chiếu khớp 156/156 dòng với `docs/RBAC_PERMISSIONS.md`.

**Phạm vi vùng** được kiểm tra thêm trong service (`RegionScope`, `MissionScope`, `DroneScope`, `IMissionAccessPolicy`). Vì vậy dấu ✓ trong bảng chỉ là **điều kiện cần**.

**Các endpoint không cần đăng nhập** (cố ý):
- `/auth/*`: đăng nhập, OTP, refresh, reset mật khẩu. Mỗi endpoint tự kiểm tra token/OTP.
- `/notifications/realtime/*`: đường nội bộ, phải có header `X-Internal-Key`, gateway không mở ra ngoài.

| Service | Method | Endpoint | Admin | Manager | Inspector | Analyst | Technician |
|---|---|---|:-:|:-:|:-:|:-:|:-:|
| AIInspection | POST | `/ai-analysis/upload` | ✓ |  | ✓ | ✓ |  |
| AIInspection | GET | `/ai-analysis/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |
| AIInspection | GET | `/anomalies` | ✓ | ✓ |  | ✓ |  |
| AIInspection | GET | `/anomalies/pending` | ✓ |  |  | ✓ |  |
| AIInspection | GET | `/anomalies/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |
| AIInspection | PUT | `/anomalies/{id:guid}/tower` | ✓ |  |  | ✓ |  |
| AIInspection | GET | `/anomalies/{id:guid}/tower-suggestions` | ✓ | ✓ |  | ✓ |  |
| AIInspection | PUT | `/anomalies/{id:guid}/validate` | ✓ |  |  | ✓ |  |
| AIInspection | GET | `/missions/{missionId:guid}/ai-analysis/detections` | ✓ | ✓ | ✓ | ✓ | ✓ |
| AIInspection | PUT | `/missions/{missionId:guid}/ai-analysis/detections/{detectionId:guid}/review` | ✓ |  |  | ✓ |  |
| AIInspection | POST | `/missions/{missionId:guid}/ai-analysis/from-media/{mediaId:guid}` | ✓ |  |  | ✓ |  |
| Identity | POST | `/auth/login` *(không cần đăng nhập — xem ghi chú)* | — | — | — | — | — |
| Identity | POST | `/auth/otp/send` *(không cần đăng nhập — xem ghi chú)* | — | — | — | — | — |
| Identity | POST | `/auth/otp/verify` *(không cần đăng nhập — xem ghi chú)* | — | — | — | — | — |
| Identity | POST | `/auth/refresh-token` *(không cần đăng nhập — xem ghi chú)* | — | — | — | — | — |
| Identity | POST | `/auth/reset-password` *(không cần đăng nhập — xem ghi chú)* | — | — | — | — | — |
| Identity | POST | `/auth/validate-session` *(không cần đăng nhập — xem ghi chú)* | — | — | — | — | — |
| Identity | GET | `/users` | ✓ |  |  |  |  |
| Identity | POST | `/users` | ✓ |  |  |  |  |
| Identity | GET | `/users/assignable` | ✓ | ✓ |  |  |  |
| Identity | POST | `/users/change-password` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Identity | GET | `/users/me` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Identity | DELETE | `/users/{id:guid}` | ✓ |  |  |  |  |
| Identity | GET | `/users/{id:guid}` | ✓ |  |  |  |  |
| Identity | PATCH | `/users/{id:guid}` | ✓ |  |  |  |  |
| Identity | PUT | `/users/{id:guid}` | ✓ |  |  |  |  |
| Identity | POST | `/users/{id:guid}/reset-password` | ✓ |  |  |  |  |
| Identity | POST | `/users/{id:guid}/suspend` | ✓ |  |  |  |  |
| Notification | GET | `/notifications` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Notification | POST | `/notifications/realtime/assessment-event` *(không cần đăng nhập — xem ghi chú)* | — | — | — | — | — |
| Notification | POST | `/notifications/realtime/mission-event` *(không cần đăng nhập — xem ghi chú)* | — | — | — | — | — |
| Notification | GET | `/notifications/unread-count` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Notification | DELETE | `/notifications/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Notification | GET | `/notifications/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Notification | PUT | `/notifications/{id:guid}/read` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/audit-logs` | ✓ |  |  |  |  |
| Operations | POST | `/drone-technical-inspections` | ✓ |  |  |  | ✓ |
| Operations | GET | `/drone-technical-inspections/drone/{droneId:guid}/latest` | ✓ | ✓ | ✓ |  | ✓ |
| Operations | GET | `/drones` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/drones` | ✓ | ✓ |  |  |  |
| Operations | GET | `/drones/available` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/drones/eligible` | ✓ | ✓ | ✓ |  | ✓ |
| Operations | GET | `/drones/estimate-gis-scope` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/drones/estimate-gis-scope` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/drones/{droneCode}/telemetry/latest` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | DELETE | `/drones/{droneId:guid}/flight-controller` | ✓ |  |  |  | ✓ |
| Operations | GET | `/drones/{droneId:guid}/flight-controller` | ✓ | ✓ | ✓ |  | ✓ |
| Operations | POST | `/drones/{droneId:guid}/flight-controller` | ✓ |  |  |  | ✓ |
| Operations | GET | `/drones/{droneId:guid}/flight-controller/history` | ✓ | ✓ | ✓ |  | ✓ |
| Operations | DELETE | `/drones/{id:guid}` | ✓ | ✓ |  |  |  |
| Operations | GET | `/drones/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | PUT | `/drones/{id:guid}` | ✓ | ✓ |  |  |  |
| Operations | POST | `/drones/{id:guid}/basic-technical-check` | ✓ |  |  |  | ✓ |
| Operations | GET | `/drones/{id:guid}/status` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/drones/{id:guid}/technical-inspections` | ✓ | ✓ | ✓ |  | ✓ |
| Operations | GET | `/flight-controllers/{uid}/drone` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/gis/infrastructure` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/inspections/mission/{missionId:guid}` | ✓ | ✓ | ✓ | ✓ |  |
| Operations | GET | `/inspections/report/{id:guid}` | ✓ | ✓ | ✓ | ✓ |  |
| Operations | POST | `/inspections/upload` | ✓ |  | ✓ | ✓ |  |
| Operations | GET | `/maintenance/tickets` | ✓ | ✓ |  |  | ✓ |
| Operations | POST | `/maintenance/tickets` | ✓ | ✓ |  |  |  |
| Operations | GET | `/maintenance/tickets/my` |  |  |  |  | ✓ |
| Operations | GET | `/maintenance/tickets/technicians` | ✓ | ✓ |  |  |  |
| Operations | GET | `/maintenance/tickets/{id:guid}` | ✓ | ✓ |  |  | ✓ |
| Operations | PUT | `/maintenance/tickets/{id:guid}/assign` | ✓ | ✓ |  |  |  |
| Operations | PUT | `/maintenance/tickets/{id:guid}/close` | ✓ | ✓ |  |  |  |
| Operations | POST | `/maintenance/tickets/{id:guid}/materials` | ✓ |  |  |  | ✓ |
| Operations | POST | `/maintenance/tickets/{id:guid}/proof` | ✓ |  |  |  | ✓ |
| Operations | PUT | `/maintenance/tickets/{id:guid}/status` | ✓ | ✓ |  |  | ✓ |
| Operations | GET | `/missions` | ✓ | ✓ |  | ✓ |  |
| Operations | POST | `/missions/check-resource-conflicts` | ✓ | ✓ |  |  |  |
| Operations | GET | `/missions/my` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | DELETE | `/missions/{id:guid}` | ✓ | ✓ |  |  |  |
| Operations | GET | `/missions/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | PUT | `/missions/{id:guid}` | ✓ | ✓ |  |  |  |
| Operations | GET | `/missions/{id:guid}/activities` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/missions/{id:guid}/activities` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/missions/{id:guid}/assignments` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/missions/{id:guid}/assignments` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{id:guid}/assignments/accept` | ✓ |  | ✓ | ✓ | ✓ |
| Operations | POST | `/missions/{id:guid}/assignments/postpone` | ✓ |  | ✓ | ✓ | ✓ |
| Operations | DELETE | `/missions/{id:guid}/assignments/{assignmentId:guid}` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{id:guid}/assignments/{assignmentId:guid}/reassign` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{id:guid}/cancel` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{id:guid}/check-in` | ✓ |  | ✓ |  |  |
| Operations | GET | `/missions/{id:guid}/communications` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/missions/{id:guid}/communications` | ✓ | ✓ | ✓ |  |  |
| Operations | POST | `/missions/{id:guid}/complete` | ✓ | ✓ | ✓ |  |  |
| Operations | POST | `/missions/{id:guid}/confirm` | ✓ |  | ✓ |  |  |
| Operations | GET | `/missions/{id:guid}/detections` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | PUT | `/missions/{id:guid}/drone` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{id:guid}/flight-log` | ✓ | ✓ | ✓ |  |  |
| Operations | GET | `/missions/{id:guid}/flight-logs` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/missions/{id:guid}/incidents` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/missions/{id:guid}/incidents` | ✓ | ✓ | ✓ |  |  |
| Operations | GET | `/missions/{id:guid}/maintenance-tasks` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/missions/{id:guid}/media` | ✓ |  | ✓ | ✓ |  |
| Operations | POST | `/missions/{id:guid}/postpone` | ✓ | ✓ |  |  |  |
| Operations | PATCH | `/missions/{id:guid}/priority` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{id:guid}/remind` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{id:guid}/resume` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{id:guid}/scope/resolve` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{id:guid}/start` | ✓ |  | ✓ |  |  |
| Operations | POST | `/missions/{id:guid}/suspend` | ✓ | ✓ |  |  |  |
| Operations | PUT | `/missions/{id:guid}/targets/{towerId:guid}/inspection` | ✓ |  | ✓ |  |  |
| Operations | PUT | `/missions/{id:guid}/towers` | ✓ | ✓ |  |  |  |
| Operations | POST | `/missions/{missionId:guid}/detections/{detectionId:guid}/review` | ✓ |  |  | ✓ |  |
| Operations | GET | `/monitor/alerts` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/monitor/defects-statistics` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/monitor/inspections` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/monitor/mission-status` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/monitor/recent-defects` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/monitor/summary` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/pre-mission-assessments` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/pre-mission-assessments` | ✓ | ✓ |  |  |  |
| Operations | GET | `/pre-mission-assessments/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/pre-mission-assessments/{id:guid}/cancel` | ✓ | ✓ |  |  |  |
| Operations | POST | `/pre-mission-assessments/{id:guid}/confirm` | ✓ | ✓ |  |  |  |
| Operations | POST | `/pre-mission-assessments/{id:guid}/consume` | ✓ | ✓ |  |  |  |
| Operations | POST | `/pre-mission-assessments/{id:guid}/create-mission` | ✓ | ✓ |  |  |  |
| Operations | POST | `/pre-mission-assessments/{id:guid}/evaluate` | ✓ | ✓ |  |  |  |
| Operations | POST | `/pre-mission-assessments/{id:guid}/mark-completed` | ✓ | ✓ |  |  |  |
| Operations | POST | `/pre-mission-assessments/{id:guid}/re-evaluate` | ✓ | ✓ |  |  |  |
| Operations | GET | `/pre-mission-assessments/{id:guid}/resource-readiness` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | GET | `/regions` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/regions` | ✓ |  |  |  |  |
| Operations | DELETE | `/regions/{id:guid}` | ✓ |  |  |  |  |
| Operations | GET | `/regions/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | PUT | `/regions/{id:guid}` | ✓ | ✓ |  |  |  |
| Operations | GET | `/reports` | ✓ | ✓ |  | ✓ |  |
| Operations | POST | `/reports` | ✓ | ✓ |  | ✓ |  |
| Operations | GET | `/reports/statistics` | ✓ | ✓ |  | ✓ |  |
| Operations | DELETE | `/reports/{id:guid}` | ✓ | ✓ |  | ✓ |  |
| Operations | GET | `/reports/{id:guid}` | ✓ | ✓ |  | ✓ |  |
| Operations | PUT | `/reports/{id:guid}` | ✓ | ✓ |  | ✓ |  |
| Operations | PUT | `/reports/{id:guid}/approve` | ✓ | ✓ |  |  |  |
| Operations | GET | `/reports/{id:guid}/download` | ✓ | ✓ |  | ✓ |  |
| Operations | POST | `/reports/{id:guid}/generate` | ✓ | ✓ |  | ✓ |  |
| Operations | PUT | `/reports/{id:guid}/reject` | ✓ | ✓ |  |  |  |
| Operations | PUT | `/reports/{id:guid}/submit` | ✓ | ✓ |  | ✓ |  |
| Operations | GET | `/system-settings` | ✓ |  |  |  |  |
| Operations | POST | `/system-settings/reload` | ✓ |  |  |  |  |
| Operations | GET | `/system-settings/{key}` | ✓ |  |  |  |  |
| Operations | PUT | `/system-settings/{key}` | ✓ |  |  |  |  |
| Operations | GET | `/towers` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/towers` | ✓ | ✓ |  |  |  |
| Operations | POST | `/towers/import` | ✓ | ✓ |  |  |  |
| Operations | POST | `/towers/spatial-query` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | DELETE | `/towers/{id:guid}` | ✓ | ✓ |  |  |  |
| Operations | GET | `/towers/{id:guid}` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | PUT | `/towers/{id:guid}` | ✓ | ✓ |  |  |  |
| Operations | GET | `/towers/{id:guid}/history` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | POST | `/uavs/{droneId:guid}/inspections` | ✓ |  |  |  | ✓ |
| Operations | GET | `/users/{userId:guid}/geographic-scopes` | ✓ | ✓ | ✓ | ✓ | ✓ |
| Operations | PUT | `/users/{userId:guid}/geographic-scopes` | ✓ | ✓ |  |  |  |

## 9. Class, method và entity thay đổi từ 01/12 đến `7ad006e`

Lấy theo `git log 04d88e8..7ad006e` (10 commit). Không tính test và tài liệu.

| Commit | Thay đổi chính | File / class chính |
|---|---|---|
| `02aefbc` | Sửa lỗi 500 khi import cột; BRL-09 (phiếu Open); realtime tiến độ phiếu; Auth/AI đọc setting tức thì; đọc EXIF khi upload | `TowerCommands` (`ImportTowersCommandHandler`, `IsValidCoordinate`), `ITowerRepository/TowerRepository.GetAllTowerCodesAsync`, `MissionLifecycleService.ReviewDetectionAsync`, `ReviewMissionAiDetectionCommandHandler`, `MaintenanceTicketService` (`AddTicketEventAsync`, `NotifyTicketParty`), `MaintenanceTicketNotifications.PushEventFor`, `Shared/Events/MaintenanceTicketRealtimeEvent` (mới), `OutboxDispatcher`, `NotificationHub` (nhóm maintenance), `RealtimeNotificationService.SendMaintenanceTicketEventAsync`, `MaintenanceTicketRealtimeConsumer` (mới), entity `MaintenanceTicket` phía Notification (mới), `JwtProvider/IJwtProvider.GenerateAccessToken(expiryMinutes)`, `UserTokenService`, `OtpTimingDto` (mới), `AuthResultDto`, `LoginCommandHandler`, `SendOtpCommand(Handler)`, `AuthController`, `SystemSettingService` (Identity/AI, bỏ cache), `GrpcInspectionEvaluationClient`, `InspectionEvaluationGrpcService.ThresholdsFor`, `Protos/inspection_evaluation.proto` (`EvaluationThresholds`), `AiRunTimeoutJob`, `MissionController.UploadMedia`, `UploadInspectionImageCommandValidator` |
| `68ea584` | Xóa sơ đồ trạng thái EmergencyAlert | tài liệu |
| `d920103` | Chuông Manager cho phiếu tự sinh; bỏ alias `POST /missions/{id}/flight-logs`; bỏ `DailySummaryJob`; ngưỡng gió và ngày tin cậy thiết bị đọc từ setting | `AssessmentWeatherForecast.EvaluateAsync(maxWind…)`, `PreMissionAssessmentService`, `LoginCommandHandler.DeviceTrustDaysAsync`, `SettingKeys` (+`AssessmentMaxWindMetersPerSecond`, `AiRunTimeoutMinutes`), Ops `SystemSettingService.KeysWithoutConsumer`, xóa `DailySummaryJob` |
| `ec14f86` | Cột gắn theo GPS; bỏ `towerId` khỏi API upload | `UploadInspectionImageCommand` (bỏ `TowerId`), `UploadInspectionImageCommandHandler`, `UploadInspectionImageCommandValidator`, `MissionController.UploadMedia`, `InspectionController.UploadImage` |
| `51da3f3` | `MissionDto` trả hồ sơ đánh giá | `MissionDto` (+2 trường), `AssessmentMappingExtensions.AssessmentCode` (mới), `GetMissionDetails/ListMissions/GetMyMissions/UpdateMission` handler |
| `bd04ada` | GPS theo frame video từ phụ đề DJI | `Shared/Media/VideoGpsTrack`, `GpsTrackPoint`, `SubtitleGpsParser` (mới), **entity `InspectionMedia.GpsTrackJson` (Ops + AI) + migration `AddInspectionMediaGpsTrack`**, entity `MissionTarget` phía AI (mới, read model `MissionTargets`), `IMissionTowerLocator` + `MissionTowerLocator` (mới), `ProcessAiAnalysisResultCommandHandler` (`FrameLocation`, `NearestMissionTowerAsync`), `GetAnomalyTowerSuggestionsQueryHandler.HaversineMeters` (public) |
| `5369359` | Thông số bay MF01 và giới hạn upload đọc từ setting | `FlightPlanningSettings` (mới), `UavScopeSuitabilityPolicy` (bỏ hằng số, thêm `MissionMinutes`), `DroneEligibilityPolicy.Evaluate(flightPlan)`, `DroneReadinessEvaluator`, `UavManagementService.EstimateGisScopeDronesAsync`, `MissionResourceGuard.GetFlightPlanningSettingsAsync`, `UploadInspectionImageCommandValidator` (rule kiểm dung lượng async), `SettingKeys` (+6 key) |
| `2ff25e7` | Lỗi AI trên ảnh lấy vị trí chụp | `ProcessAiAnalysisResultCommandHandler.ImageLocation` |
| `5b1b1ca` | EXIF GPS thắng tọa độ FE | `UploadInspectionImageCommandHandler.Handle` (bước 2b) |
| `7ad006e` | Siết RBAC | `RegionController` (Create/Delete chỉ SystemAdmin), `ReportController` (bỏ Technician), `MissionController` (Accept/Postpone/Start/Confirm), `UserRoles.AdminInspectorAnalystTechnician` (mới), xóa `PublicSystemSettingsController` |

**Entity / DB đổi:** chỉ thêm cột `InspectionMedia.GpsTrackJson` (migration duy nhất trong giai đoạn này). Ở phía AI và Notification có thêm read model `MissionTarget` và `MaintenanceTicket`, không tạo bảng mới (map vào bảng có sẵn).

**Thay đổi trên production, không qua code:**
- Seed 9 setting: `Assessment:MaxWindMetersPerSecond`, `Ai:RunTimeoutMinutes`, `Reminder:MissionOverdueMinutes` (01/12), cùng 6 key ở `5369359` (02/12).
- Áp migration `AddInspectionMediaGpsTrack`.

## 10. Đối chiếu với danh sách 25 mục cập nhật tài liệu

**Phát hiện mới, chưa có trong 25 mục:**

| # | Phát hiện | Loại | Nguồn |
|---|---|---|---|
| 26 | Production **thiếu 4 key** `Assessment:ValidityHours`, `Mission:CheckInGeofenceRadiusMeters`, `Maintenance:EmergencySlaDays`, `Maintenance:StandardSlaDays`. Code đang chạy bằng mặc định 168 h / 50 m / 1 ngày / 7 ngày, và Admin không thấy các key này trên màn System Settings | [PROD] | mục 1  — **Đã xử lý 02/12:** seed 4 key lên production (backup `pre-SeedMissingSettings-20261202T164027Z.dump`). |
| 27 | `Auth:AccessTokenExpiryMinutes` = **180** trên production (code mặc định 60). Report nên ghi "cấu hình được, hiện 180 phút" | [PROD] | mục 1 |
| 28 | `Ai:DefaultPreferredModel`, `Ai:TimeoutSeconds`, `Schedule:DefaultPlannedDurationHours` không có nơi dùng, bị ẩn. Bảng 38 không nên liệt kê | [CODE] | `SystemSettingService.KeysWithoutConsumer` |
| 29 | `InspectionMedia.MissionId` là **NOT NULL**; upload độc lập đã bỏ. Tài liệu còn ghi "MissionId nullable / Standalone Test" cần sửa | [CODE]+[PROD] | mục 2 |
| 30 | Response upload **không trả tọa độ**. FE chỉ thấy GPS qua kết quả lỗi AI | [CODE] | mục 3.1 |
| 31 | Nhóm realtime `assessments` / `role:Manager` nhận sự kiện hồ sơ đánh giá **của mọi vùng**: vào nhóm chỉ cần role SystemAdmin/Manager/Inspector, không kiểm tra vùng. Không khớp với REST (có lọc vùng). Nên ghi là hạn chế, hoặc sửa giống nhóm `maintenance` (chỉ Admin) | **[CHƯA XONG]** | mục 6, `NotificationHub.cs:178-220`, `RealtimeNotificationService.cs:158-171`  — **Đã sửa 02/12** (commit sau `7ad006e`): nhóm theo vùng, `assessments` chỉ Admin, bỏ `role:Manager`. |
| 32 | File minh chứng phiếu bảo trì vẫn ghi cứng ≤ 50 MB, không theo `Media:MaxUploadSizeMb` | [CODE] | `MaintenanceTicketService.cs:364` |
| 33 | Phía AI còn code cũ đổi `EmergencyAlert` sang `Resolved` khi từ chối lỗi, dù cảnh báo khẩn đã bỏ khỏi luồng | [CHƯA XONG] (dọn dẹp) | `ReviewMissionAiDetectionCommandHandler.cs:~200-218` |
| 34 | Hạn SLA phía AI có giá trị mặc định 1/7 ngày ghi cứng (lặp với Ops) | [CODE] | `ReviewMissionAiDetectionCommandHandler.cs:152` |
| 35 | GPS frame video **chưa thử trên video DJI thật**. Chỉ hoạt động khi drone bật "Video Caption" (phụ đề nằm trong MP4); không đọc file `.SRT` rời | [CHƯA XONG] | `VideoGpsTrack.cs` |
| 36 | Ước tính GIS không có đầu vào thì dùng hành lang 5 km ghi cứng | [CODE] | `UavManagementService.cs` (`corridorKm = 5.0`) |
| 37 | OTP mock (`Otp:BypassCode`) **đang bật** trên production. Report cần ghi là cấu hình kiểm thử, tắt bằng cách xóa giá trị | [PROD] | mục 1 |
| 38 | Nhóm realtime `mission_{id}` của NotificationHub chỉ cho Manager phụ trách và Inspector được giao. **Analyst/Technician được giao không nhận** `MissionLifecycleEvent` / `MaintenanceTicketEvent` qua nhóm nhiệm vụ (Technician vẫn nhận qua `user:{id}`). Cần quyết định: ghi là hạn chế, hay mở cho mọi thành viên được giao | **[CHƯA XONG]** | `NotificationHub.cs:125-135`  — **Đã sửa 02/12**: mọi thành viên được giao vào được `mission_{id}`. |
| 39 | Giao phiếu bảo trì **không kiểm tra** Technician còn hoạt động và cùng vùng với phiếu (tài liệu bản đầu ghi sai là có kiểm tra) | [CODE] | `MaintenanceTicketService.EnsureTechnicianEligibleAsync` — **Đã sửa 03/12**: chặn `TECHNICIAN_INACTIVE` / `TECHNICIAN_OUTSIDE_TICKET_REGION` khi giao và khi tạo tay. |
| 40 | Hai định dạng mã phiếu: tạo tay `TCK-yyyyMMdd-NNN`, tự sinh `TKT-yyyyMMdd-NNNN` | [CODE] | `MaintenanceTicketService.cs:88`, `MissionLifecycleService.cs` |
| 41 | Màn System Settings của FE chỉ có tab AI / Drone / Auth / Otp / Mission (+ Tất cả). Các key nhóm Assessment, Media, Maintenance, Reminder chỉ thấy ở tab "Tất cả tham số" | [FE] | `UavPms_FE/src/app/features/system-settings/pages/system-settings/system-settings.ts:41-48` |

25 mục cũ vẫn đúng. Mục 18 (dung lượng upload) cần ghi thêm `.tif/.tiff` và trần 50 MB của máy chủ.
