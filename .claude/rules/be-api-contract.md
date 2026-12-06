---
paths:
  - "UavPms.ApiGateway/**"
  - "Services/**/API/**"
  - "Services/**/*.API/**"
---

# BE API Contract (Controller, Hub, Ocelot)

1. **Trước khi tạo/sửa route**: tra `docs/contracts/api-index.md`. Nhóm chức năng đã có → dùng route đó. Cấm route trùng nhóm, cấm gọi/nhân bản route trong mục Cảnh báo `W-xx`.
2. Trả 1 envelope `ApiResponse(success, message, data, errors)` `camelCase`; lỗi quyền `403` `errorCode: "FORBIDDEN"`, mã cụ thể ở `message`; lỗi nghiệp vụ `400`/`409` mã ở `errorCode`.
3. Mỗi action mới/sửa khai báo đủ `[ProducesResponseType]` `200` (kèm `typeof(...)`), `400`, `401`, `403`, `404` (+`409` khi có xung đột).
4. Danh sách: mặc định `DESC` mới nhất; phân trang `page`/`pageSize` **1-based**. Route mới cấm `pageIndex`.
5. Cấm thêm field `snake_case` hoặc `[JsonPropertyName("x_y")]` mới (`DroneTelemetryDto` là legacy, W-11).
6. Role bằng hằng `UserRoles.*` theo `docs/contracts/rbac-matrix.md`; vùng/ownership kiểm trong service, không chỉ ở attribute.
7. Ocelot: tách `/hubs/notifications/negotiate` (http) và WebSocket (ws), luôn yêu cầu JWT; không mở `/hangfire`, `/ai-service`, `/notifications/realtime/*` ra ngoài.
8. SignalR chỉ `/hubs/notifications`; cấm hub mới cho telemetry (C-04 MQTT). `/hubs/telemetry` hiện có là legacy.
9. Đổi REST → xuất lại `openapi.json` + `node scripts/sync/generate-api-index.mjs` + 1 dòng `docs/contracts/HANDOFF.md` trong cùng PR.
