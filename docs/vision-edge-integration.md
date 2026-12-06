# Vision Edge ↔ PMS Integration

> Gộp từ `vision_pms_integration.md` + `vpms_user_guide_integration.md` (đã xóa). Cập nhật 2026-12-06.
> **Trạng thái: CHƯA nối trong code.** `VisionBridgeController`, `/api/v1/vision/*`, `/api/v1/devices/*` **không còn** trong `Services/` (đã kiểm `grep`). Không có trong `docs/contracts/openapi.json`.
> Tài liệu này giữ **thiết kế đích** + luật bắt buộc khi làm lại. Muốn làm phải có `specs/<REQ-ID>/spec.md` FROZEN trước.

## 1. Đường AI đang chạy thật (dùng cái này)

| Bước | Thành phần | Ghi chú |
|---|---|---|
| 1 | FE upload `POST /missions/{id}/media` hoặc `POST /ai-analysis/upload` | Bắt buộc `missionId` (`MISSION_REQUIRED`); upload chỉ khi mission `InProgress`/`Suspended`/`Completed` |
| 2 | `AIInspectionService` tạo `AIAnalysisRuns` (`ExecutionLocation = 'Cloud'`, `Pending`) | Media lưu MinIO (storage key) |
| 3 | RabbitMQ `ai.analysis.server.{image,video}.requested` (DLX `ai.analysis.dlx`) | FastAPI worker thật trên VPS — **cấm `MockAiWorker`** |
| 4 | Callback → `DetectedAnomalies` (`AnalysisRunId`), gắn cột gần nhất theo EXIF GPS / phụ đề DJI / OCR frame | Không GPS → `TowerId = NULL`, Analyst gắn tay |
| 5 | SignalR `/hubs/notifications`: `AiAnalysisStatusChanged`, `NotificationReceived` | Xem `docs/contracts/realtime-events.md` |

Timeout: run kẹt `Queued`/`Processing` quá `Ai:RunTimeoutMinutes` → `Failed` (`AI_TIMEOUT`).

## 2. Thiết kế đích Vision Edge (chưa làm)

```
Vision Edge (Python, YOLO + ByteTrack, trên UAV/RPi)
   ├─ Telemetry  ──MQTT──▶ broker ──▶ OperationsService (RAM-only, C-04)
   └─ Detection  ──HTTPS + API key──▶ Gateway ──▶ AIInspectionService
```

| Hạng mục | Quyết định |
|---|---|
| Transport detection | HTTP REST qua **Ocelot Gateway** (không gọi thẳng port service) |
| Auth | **API key / device token bắt buộc** — cấm `AllowAnonymous` (bản cũ để anonymous) |
| Lưu kết quả | 1 `AIAnalysisRuns` `ExecutionLocation = 'Edge'`, `UavId` = UAV của mission, `Status = Completed`; mỗi detection → `DetectedAnomalies` với `AiDetectionId` = `TrackId` (unique `(AnalysisRunId, AiDetectionId)`) |
| Gắn mission | Mission `InProgress` đang dùng UAV đó; không có → từ chối (không tạo mission giả) |
| Gắn cột | Cột mục tiêu gần nhất theo GPS (`IMissionTowerLocator`); không có → `TowerId = NULL` |
| Danh mục lỗi | Map `class_name` → `DefectCategories.CategoryCode`; class lạ → từ chối, không tự tạo category |
| Thời gian | Edge gửi ISO 8601 có offset/`Z`; BE lưu UTC (`C-04`) |
| Ảnh | Qua `FileSanitizer` (chữ ký file, EXIF) → MinIO; cấm lưu đĩa cục bộ `uav_storage/` |
| Device register/heartbeat | Chưa chốt. Nếu làm: UAV mới `Pending` chờ SystemAdmin duyệt; heartbeat cập nhật RAM, không ghi pin giả lập |

### Payload detection đề xuất (`camelCase`)

```json
{
  "droneCode": "UAV001",
  "missionId": "<guid>",
  "className": "InsulatorDamage",
  "confidence": 0.85,
  "capturedAt": "2026-12-06T02:00:00Z",
  "latitude": 10.7769,
  "longitude": 106.7009,
  "trackId": 42,
  "boundingBox": { "x": 12.5, "y": 30.0, "width": 8.0, "height": 6.5 }
}
```

- BBox theo `0..100%` (`C-05`). Ảnh gửi kèm `multipart/form-data` field `image`.
- Response bọc `ApiResponse` (`success`, `message`, `data: { runId, anomalyIds[] }`).

## 3. Cấm (rút từ bản cũ — đều vi phạm constitution)

| Bản cũ làm | Vì sao cấm |
|---|---|
| Seed `Guid.Empty` Region/Substation/Tower/Asset làm "nơi chứa mặc định" | `C-03` Zero Mock; các bảng Substation/Asset đã DROP |
| Seed user/UAV/mission mẫu `UAV001`, `MS-0001` để bắt cặp | `C-03`; test dùng dữ liệu synthetic trong fixture, không seed prod |
| Heartbeat gửi pin/nhiệt độ giả lập | `C-03`, `C-04` |
| `UPDATE "UAVs" SET "Status"='Active'` tay để "duyệt" | Duyệt qua API có RBAC + `AuditLogs` |
| Trạng thái mission `Executing` | Enum chuẩn là `InProgress` (spec §8.1) |
| `EmergencyAlert` tự sinh khi detection khẩn | `EmergencyAlerts` chờ DROP; khẩn đọc từ defect (`Emergency`) |
| Đường dẫn tuyệt đối máy cá nhân (`/home/...`) | Không phụ thuộc máy dev |

## 4. Class mapping (test → production)

| Vision test | DefectCategory production |
|---|---|
| `Anomaly` | `Corrosion` |
| `SuspiciousBehavior` | `SurfaceCrack` |
| — | `VegetationEncroachment`, `MissingComponents`, `InsulatorDamage` |

## 5. Checklist khi làm lại (Tier 1: Auth + RBAC + upload)

- [ ] `spec.md` + `acceptance.md` FROZEN; tra `docs/contracts/api-index.md` để không trùng `/ai-analysis/*`, `/missions/{id}/media`.
- [ ] Nạp skill `uav-security-gate` (API key, upload, tọa độ, log không lộ GPS thô).
- [ ] Test RED: thiếu key `401`, mission không `InProgress` `400`, class lạ `400`, UAV ngoài mission `403`, trùng `TrackId` idempotent.
- [ ] Ocelot route + `[ProducesResponseType]` đủ `200/400/401/403/404`; tái sinh `openapi.json` + `api-index.md`; ghi `HANDOFF.md`.
