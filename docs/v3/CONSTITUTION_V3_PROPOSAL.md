# Đề xuất Cập nhật Technical Constitution lên v3.0

> **TÀI LIỆU ĐỀ XUẤT — CHƯA CÓ HIỆU LỰC.**
> Không tự sửa `.specify/memory/constitution.md`. Tài liệu này tổng hợp các điểm cần chỉnh trong `.specify/memory/constitution.md` (hiện tại `v2.2`) để phù hợp phạm vi V3 (`BE-REQ-201..206`) sau khi Human Owner phê duyệt.

---

## 1. Bảng đối chiếu thay đổi `v2.2 → v3.0`

| Điều khoản | Hiện tại (`v2.2`) | Đề xuất cho `v3.0` | Lý do & Tham chiếu V3 |
|---|---|---|---|
| **Header** | `UAV-PMS v2.2 — Technical Constitution`, dẫn chiếu `docs/MASTER_SYSTEM_SPEC.md` v2.2 | Nâng lên `v3.0`, dẫn chiếu `docs/MASTER_SYSTEM_SPEC.md` v3.0 | Đồng bộ phiên bản đặc tả hệ thống sau khi chốt phạm vi V3 |
| **C-01 Local-Only GIS** | `MapLibre` + local PMTiles `/maps/evnspc-south-z12.pmtiles` + local schematic fallback; cấm Google Maps, OSM, Mapbox, Carto, ArcGIS, CDN ngoài | **Giữ nguyên** (bổ sung ghi chú: không cam kết chế độ offline toàn bộ; giữ rào chắn local tile) | Khớp rào chắn bản đồ V3 |
| **C-02 5 Role & Superuser** | Ngoại lệ D-07 ghi: *"start/proof/**materials**/gửi nghiệm thu phiếu bảo trì chỉ Technician được giao (Admin nhận `403`)"* | **Sửa ngoại lệ D-07**: bỏ `materials` khỏi danh sách thao tác kỹ thuật (`start/proof/gửi nghiệm thu phiếu bảo trì chỉ Technician được giao; Admin nhận 403`). Ghi chú `MaterialLogs` giữ lịch sử read-only, ẩn luồng nhập vật tư mới | Phần 4 V3 (`BE-REQ-204`) gỡ luồng nhập vật tư mới trên phiếu bảo trì |
| **C-03 Bảo mật & Zero Fake** | Zero secrets/mock/fake, cấm `MockAiWorker`, cấm `DroneHandover` mới, chỉ `OperationsService` sở hữu EF Core migration (apply qua GitHub Actions), cấm `SQL DROP` tay | **Giữ nguyên + bổ sung 1 câu**: bảo toàn lịch sử kiểm toán — hủy phiếu bảo trì (`Cancelled`) không sửa/xóa khuyết tật đã duyệt; Report Snapshot V3 là bất biến (append-only, không ghi đè bản cũ) | Phần 4 (`BE-REQ-204`) & Phần 6 (`BE-REQ-206`) V3 |
| **C-04 Telemetry MQTT & Múi giờ** | Telemetry UAV qua MQTT (WSS, RAM-only, `<= 10s`, không ghi `DroneTelemetry`); SignalR chỉ `/hubs/notifications`; DB/BE lưu UTC, FE hiển thị `UTC+7` | **Giữ nguyên** (giữ nguyên nhận định `/hubs/telemetry` là legacy, không mở rộng) | Khớp rào chắn Telemetry V3 |
| **C-05 Hợp đồng API & UI đồng nhất** | 1 JSON envelope `ApiResponse` `camelCase`, `DESC`, `page`/`pageSize` 1-based, khử trùng lặp popup, cấm `"AI Review"` sau duyệt, cấm `"N/A"` | **Giữ nguyên + nhấn mạnh**: quy tắc cấm `"N/A"` và đồng bộ dữ liệu áp dụng cho cả tài liệu xuất PDF / Report Snapshot bất biến | Phần 6 (`BE-REQ-206`), xử lý tồn đọng fallback `"N/A"` ở `ReportSnapshot.cs` |
| **C-06 Code tuyến tính dễ bảo vệ** | Tái sử dụng `Shared/UavPms.Shared.Contracts` & `src/app/shared/utils/`, `if/return` tối đa 2 cấp, không nested ternary | **Giữ nguyên** | Không thay đổi |
| **C-07 Gate 5 & Locked TDD** | Chỉ code đúng `FR-xxx`/`HC-xx` của `spec.md` `FROZEN`; Tier 1: `RED -> LOCK -> GREEN`; cấm sửa assertion file khóa ở pha `CODE` | **Giữ nguyên + bổ sung**: khi spec V3 mới (`BE-REQ-201..206`) thay thế FR đã `FROZEN` của batch cũ (`BE-REQ-005`), phải ghi rõ danh sách FR bị thay thế và được Human Owner duyệt trước khi cập nhật test trong `.claude/locked-tests.txt` | Phần 3/4/5/6 V3 thay đổi hành vi một số FR của `BE-REQ-005` (`FR-012`, `FR-013`, `FR-014`, `FR-015`, xem `V3_CONFLICT_REPORT.md` §4) |

---

## 2. Văn bản đề xuất thay thế (chờ Human Owner duyệt trước khi áp vào `.specify/memory/constitution.md`)

> Chỉ trích các mục có thay đổi nội dung so với `v2.2`.

### Header (Đề xuất)
```markdown
# UAV-PMS v3.0 — Technical Constitution (Bất biến Kỹ thuật)

> Khóa bởi hook `.claude/hooks/protect-sdd-and-tests.mjs` (`exit 2`, chỉ sửa ở `SDD_PHASE=SPEC`). Vi phạm bất kỳ `C-xx` = FAIL review/CI, bất kể ngữ cảnh chat. Chi tiết: `docs/MASTER_SYSTEM_SPEC.md`, `docs/contracts/`.
```

### C-02 (Đề xuất)
```markdown
- **C-02 5 Role & Superuser**: Đúng 5 role `SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`; multi-role = hợp quyền; cấm role mới. `SystemAdmin` Superuser, **không** bị lọc `UserGeographicScopes` — **ngoại lệ duy nhất (D-07)**: start/proof/gửi nghiệm thu phiếu bảo trì chỉ Technician được giao (Admin nhận `403`; luồng nhập vật tư mới trên phiếu bị ẩn ở V3, `MaterialLogs` giữ lịch sử read-only). Vùng = chỉ vùng gán trực tiếp (không kế thừa vùng con). BE luôn kiểm authority & ownership tại server từ JWT đã xác thực.
```

### C-03 (Đề xuất bổ sung cuối điều khoản)
```markdown
- **C-03 Bảo mật & Zero Fake**: Zero secrets/PII/tọa độ thô/JWT/OTP/mật khẩu/email thật trong log, URL, artifact. Zero Mock/Fake Data, cấm OTP bypass. **Cấm `MockAiWorker`**. **Cấm `DroneHandover` mới** (mã cũ còn lại trong `OperationsService` = deprecated, không mở rộng). Chỉ `OperationsService` sở hữu EF Core migration (apply qua GitHub Actions); cấm chạy tay `SQL DROP`. Bảo toàn kiểm toán: hủy phiếu bảo trì không sửa/xóa khuyết tật đã duyệt; Report Snapshot đã phát hành là bất biến (append-only, không ghi đè bản cũ).
```

### C-05 (Đề xuất làm rõ cuối điều khoản)
```markdown
- **C-05 Hợp đồng API & UI đồng nhất**: 1 JSON envelope `ApiResponse` `camelCase`; danh sách mặc định `DESC` (mới nhất lên đầu); phân trang `page`/`pageSize` 1-based; khử trùng lặp Popup Notification ở BE (1 event + `Distinct`) và FE (dedupe ID); cấm `"AI Review"` sau duyệt; cấm `"N/A"` trên UI, API response và PDF/Report Snapshot.
```

### C-07 (Đề xuất bổ sung cuối điều khoản)
```markdown
- **C-07 Gate 5 & Locked TDD**: Chỉ code đúng `FR-xxx`/`HC-xx` của `spec.md` `FROZEN`. Tier 1: `RED -> LOCK -> GREEN`; cấm sửa assertion của file trong `.claude/locked-tests.txt` ở pha `CODE`. Coding agent không sửa `specs/`, constitution, không đọc `../UavPms_Holdout/`. Khi spec mới thay thế một phần FR đã `FROZEN` trước đó, phải ghi rõ danh sách FR bị thay thế và có phê duyệt của Human Owner trước khi mở khóa test liên quan.
```
