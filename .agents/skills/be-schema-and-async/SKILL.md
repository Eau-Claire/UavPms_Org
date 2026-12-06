---
name: be-schema-and-async
description: Chỉ nạp khi chạm EF Core migration (OperationsService), PostGIS spatial query, gRPC (Protos + InspectionEvaluationService), RabbitMQ consumer, Hangfire job, MQTT telemetry bridge hoặc SignalR /hubs/notifications.
---

# Schema & Async Infrastructure

Tier 1 mặc định. Đọc `docs/database/ERD_v2_2_TARGET_SCHEMA.md` và `docs/contracts/realtime-events.md` trước.

## EF Core Migration
- **Chỉ** `Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/`. Service khác chỉ map cột đã tồn tại.
- `dotnet ef migrations add <Tên> --project Services/OperationsService/UavPms.OperationsService.Infrastructure --startup-project Services/OperationsService/UavPms.OperationsService.API`.
- Non-destructive trước: thêm cột nullable / backfill / ràng buộc `NOT VALID`; drop bảng chỉ khi spec cho phép và dữ liệu đã xử lý.
- Apply qua GitHub Actions (rehearsal → production cần duyệt riêng). **Cấm `SQL DROP`/`TRUNCATE` tay.**
- Cập nhật `ERD_v2_2_TARGET_SCHEMA.md` (bảng Changed/Physical vs target) cùng PR.

## PostGIS
- `geometry(Point,4326)`, `NetTopologySuite`; khoảng cách dùng `geography` hoặc Haversine có sẵn (check-in ≤ `Mission:CheckInGeofenceRadiusMeters`).
- Lọc vùng trong SQL; không log tọa độ thô.

## gRPC (`Protos/`, InspectionEvaluationService)
- Đổi `.proto` = đổi contract: giữ số field cũ, chỉ thêm field mới; cập nhật cả client (AIInspection) và server.
- Ngưỡng chấm gửi kèm request từ `SystemSettings` (`Ai:*`).

## RabbitMQ
- Hằng topology ở `Shared/UavPms.Shared.Contracts/Events/EventTopologyConstants.cs`; queue AI `ai.analysis.server.{image,video}.requested`, DLX `ai.analysis.dlx`.
- Consumer idempotent (`SourceEventId` unique), ack sau commit; outbox (`OutboxMessages`) cho event phát từ transaction.

## Hangfire
- Ngưỡng từ `SystemSettings` (`Reminder:*`), không hardcode; chống trùng bằng cờ `*NotifiedAt`; giới hạn batch (≤ 200/lượt).

## MQTT Telemetry (C-04)
- `MqttDroneConsumer` → `InMemoryDroneLiveStateService` (RAM, TTL). **Cấm ghi `DroneTelemetry`, cấm simulator.** Offline > 30 s.
- Không thêm hub SignalR cho telemetry; `/hubs/telemetry` là legacy (HANDOFF D-02).

## SignalR `/hubs/notifications`
- 1 hành động = 1 event; `Distinct` connectionId; group theo `realtime-events.md` §1.2; handler dùng `IRealtimeNotificationService`.
