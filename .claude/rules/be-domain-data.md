---
paths:
  - "Services/**/Application/**"
  - "Services/**/Domain/**"
  - "Services/**/Infrastructure/**"
  - "Services/**/*.Application/**"
  - "Services/**/*.Domain/**"
  - "Services/**/*.Infrastructure/**"
  - "Shared/**"
---

# BE Domain & Data (CQRS, EF Core, Shared)

1. CQRS theo `docs/conventions.md`: `XxxCommand`/`XxxQuery` + `Handler` (MediatR), validation trước, handler `if/return` tuyến tính ≤ 2 cấp.
2. DTO/Enum/hằng dùng chung đặt ở `Shared/UavPms.Shared.Contracts` (`UserRoles`, events, `StorageKeys`); cấm định nghĩa lại cục bộ.
3. **Chỉ OperationsService tạo EF migration** (apply qua GitHub Actions). Service khác chỉ map bảng/cột đã có trong `docs/database/ERD_v2_2_TARGET_SCHEMA.md`. Cấm `SQL DROP` tay.
4. Cấm `DroneHandover` mới (bảng đã DROP) và `MockAiWorker`/dữ liệu giả/seed demo vào DB thật.
5. 100% UTC (`DateTime.UtcNow`, `timestamptz`); không chuyển múi giờ ở BE.
6. Telemetry: chỉ RAM (`InMemoryDroneLiveStateService`); **cấm ghi `DroneTelemetry`**.
7. Lọc vùng/ownership trong `IQueryable` (SQL), dùng `MissionScope`/`DroneScope`/`RegionScope`/`IMissionAccessPolicy`/`GeographicAccessFilter`, không viết lại luật.
8. Ngưỡng nghiệp vụ đọc `SystemSettings` (không hardcode); job nhắc hạn kiểm cờ `*NotifiedAt` để không spam.
9. 1 hành động nghiệp vụ = 1 notification event; danh sách query mặc định `OrderByDescending`.
10. Media lưu storage key MinIO; upload qua `FileSanitizer`; EXIF GPS thắng tọa độ FE gửi.
