---
trigger: always_on
---

# Core Rule (Antigravity) — UAV-PMS Backend

- Đọc `AGENTS.md` (gốc repo) trước mọi việc: lệnh kiểm chứng, routing tài liệu, luật Contract-First, skill on-demand.
- Bất biến bắt buộc: `.specify/memory/constitution.md` (`C-01..C-07`). Vi phạm = FAIL review.
- Trước khi thêm/sửa endpoint: tra `docs/contracts/api-index.md`; quyền theo `docs/contracts/rbac-matrix.md`.
- `DroneHandover` đã gỡ (bảng `DroneHandovers` đã DROP): cấm đưa vào code, sơ đồ, SDD/báo cáo MF03. Cấm `MockAiWorker`, dữ liệu giả.
- Telemetry = MQTT RAM-only; SignalR chỉ `/hubs/notifications` (`docs/contracts/realtime-events.md`).
- Không sửa `specs/**`, constitution, test trong `.claude/locked-tests.txt` ngoài đúng pha SDD.
- Không đọc `docs/reports/**`, `.env*`, `secrets/**`, `../UavPms_Holdout/**`.
