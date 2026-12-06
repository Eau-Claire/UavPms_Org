# Bản đồ tài liệu UAV-PMS Backend

Mâu thuẫn giữa tài liệu → ưu tiên theo thứ tự mục 1. Agent bắt đầu từ `../AGENTS.md`.

## 1. Nguồn sự thật (thứ tự ưu tiên)

| # | File | Dùng khi |
|---|---|---|
| 1 | `../.specify/memory/constitution.md` | 7 bất biến `C-01..C-07` (hook khóa, chỉ sửa ở `SDD_PHASE=SPEC`) |
| 2 | `MASTER_SYSTEM_SPEC.md` (v2.2) | Nghiệp vụ, phạm vi, phân quyền §4, 5 luồng, enum, SystemSettings, danh mục bảng §3 |
| 3 | `../specs/<REQ-ID>/{spec,acceptance,tasks}.md`, `../specs/RTM.md` | Yêu cầu + Gate 5 từng batch; truy vết |
| 4 | `contracts/` (Lớp 4 — contract SSoT, đồng bộ sang FE) | Xem mục 2 |

## 2. Contracts (`contracts/`)

| File | Nội dung | Cập nhật khi |
|---|---|---|
| `openapi.json` | OpenAPI 3.0.1 (pretty-print 2 space) | Xuất lại bằng `../scripts/export-openapi.ps1` sau mỗi đổi REST |
| `api-index.md` | Bảng tra endpoint + cảnh báo route trùng/legacy `W-xx` (**generated**) | `node ../scripts/sync/generate-api-index.mjs` ngay sau khi xuất `openapi.json` |
| `rbac-matrix.md` | Luật role/vùng, luật service, mã lỗi, ma trận endpoint × role | Đổi `[Authorize]` hoặc luật scope |
| `realtime-events.md` | SignalR `/hubs/notifications` + MQTT telemetry RAM-only | Đổi event/group/vòng đời telemetry |
| `HANDOFF.md` | Trạng thái + delta BE↔FE còn mở (≤ 50 dòng) | Mỗi PR đổi hành vi FE thấy được |

## 3. Theo chủ đề

| Chủ đề | File |
|---|---|
| Kiến trúc service | `service-architecture.md` |
| Quy ước code, CQRS, `ApiResponse`, phân trang | `conventions.md` |
| Schema DB đích ERD v2.2, bảng đã/chờ DROP | `database/ERD_v2_2_TARGET_SCHEMA.md` |
| Tích hợp Vision Edge (thiết kế đích, chưa nối code) | `vision-edge-integration.md` |
| Tầng test & lệnh chạy | `../tests/TEST_CATALOG.md` |
| Sơ đồ (activity, class, sequence, state, ERD, use case, package) | `diagrams/` |
| Tra cứu viết báo cáo đồ án | `BA_REPORT_REFERENCE.md` |
| Báo cáo đồ án (Word export) | `reports/` — **AI bị chặn đọc** (`.claude/settings.json`), chỉ người mở |
| Ghi chép script import cột cũ (historical) | `../scripts/ops/production-pole-manifest-import.HISTORICAL.md` |

## 4. Cấu hình agent (4 lớp)

| Lớp | Vị trí | Ghi chú |
|---|---|---|
| 1 Always-on | `../AGENTS.md`, `../CLAUDE.md`, `../.codex/config.toml`, `../.agent/rules/00-core.md`, constitution | Entry point cho Claude Code / Codex / Antigravity |
| Guardrail | `../.claude/settings.json` (hook + deny), `../.claude/hooks/protect-sdd-and-tests.{mjs,sh}`, `../.claude/locked-tests.txt`, `../.claude/agents/spec-checker.md` | `SDD_PHASE=SPEC\|RED\|CODE` ở `settings.local.json` |
| 2 Scoped rules | `../.claude/rules/be-{api-contract,domain-data,rbac-scope,testing}.md` | Tự nạp theo `paths:` |
| 3 On-demand skills | `../.agents/skills/<tên>/SKILL.md` (8 skill) | `../.claude/skills/<tên>` chỉ trỏ về đây |
| 4 Contracts | `contracts/` | Mục 2 |

## 5. Đã xóa (lịch sử ở git)

`archive/` (api_spec, database_schema, roadmap, ERD plan, implementation plan, mock-ai-worker), `NON_DESTRUCTIVE_MIGRATION_AND_ROLLBACK_GUIDE.md`, `RBAC_PERMISSIONS.md` + `contracts/FE_HANDOFF_RBAC_REGION_SCOPE.md` (→ `rbac-matrix.md`), `realtime-notifications.md` (→ `realtime-events.md`), `vision_pms_integration.md` + `vpms_user_guide_integration.md` (→ `vision-edge-integration.md`), 14 `tests/**/README.md` (→ `TEST_CATALOG.md`).
