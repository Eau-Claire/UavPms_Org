@AGENTS.md

## Claude Code
- Hiến pháp (hook khóa): `.specify/memory/constitution.md` — `C-01..C-07`.
- Rule theo vùng file (tự nạp qua `paths:`): `.claude/rules/` — `be-api-contract`, `be-domain-data`, `be-rbac-scope`, `be-testing`.
- Skill on-demand: `.claude/skills/<tên>` trỏ về `.agents/skills/<tên>/SKILL.md` (8 skill, xem `AGENTS.md` §7).
- Đối chiếu diff ↔ spec (read-only, rẻ): subagent `spec-checker`.
- Pha SDD: env `SDD_PHASE` trong `.claude/settings.local.json`; hook `.claude/hooks/protect-sdd-and-tests.mjs`.

## Compact instructions
Khi `/compact` hoặc tóm tắt, giữ **nguyên văn**:
1. `REQ-ID` đang làm (`BE-REQ-xxx`, batch `P0-x`) và mọi `FR-xxx`, `HC-xx` liên quan.
2. `SDD_PHASE` hiện tại + file test vừa thêm vào `.claude/locked-tests.txt`.
3. Danh sách đường dẫn file đã sửa trong slice; lỗi build/test/Gate 5 chưa xử lý.
4. Trạng thái `openapi.json` / `api-index.md` / `HANDOFF.md` (đã tái sinh hay chưa).
