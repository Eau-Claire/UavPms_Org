---
name: cross-stack-bugfix
description: Quy trình sửa bug tích hợp BE-FE (403 sai, thiếu field DTO, lệch status code, lệch realtime) - tái hiện, xác định gốc lỗi BE hay FE, cấm workaround, regression test RED, vá gọn ≤150 dòng, cập nhật contract/HANDOFF.
---

# Cross-Stack Bugfix (BE ↔ FE)

## 1. Tái hiện (bắt buộc trước khi sửa)
- Ghi: role + vùng của tài khoản, request (method, path, body đã che PII), status + body thực nhận, kỳ vọng.
- Gọi trực tiếp qua Gateway (`tests/playwright-api` hoặc `curl` với token test) để tách lỗi UI khỏi lỗi API.

## 2. Xác định gốc lỗi

| Triệu chứng | Đối chiếu | Gốc thường gặp |
|---|---|---|
| `403` không mong đợi | `rbac-matrix.md` §4 (role) + §2 (vùng/assignment) | BE sai attribute/scope **hoặc** user thiếu vùng (dữ liệu, không phải code) |
| Thiếu field / `undefined` ở FE | `openapi.json` schema + DTO thực trả | BE DTO thiếu field, hoặc FE đọc sai tên (`snake_case` vs `camelCase`) |
| Status code lệch | `api-index.md` + `[ProducesResponseType]` | BE nuốt exception → `500`/`200`; FE map sai |
| Realtime không tới / tới 2 lần | `realtime-events.md` | Sai group, phát 2 event, FE không dedupe `id` |
| Telemetry | `realtime-events.md` §2 | Mission chưa `InProgress`, mất quyền (R5), không có gói MQTT |

- Gốc ở FE → dừng, ghi delta `HANDOFF.md` (bên FE) với bằng chứng; không sửa BE cho "khớp" FE sai.

## 3. Sửa (gốc ở BE)
1. **Cấm workaround/che lỗi**: không `try/catch` nuốt lỗi, không nới role để hết `403`, không trả dữ liệu ngoài vùng, không sửa assertion.
2. Viết ≥ 1 regression test RED tái hiện đúng bug (`SDD_PHASE=RED`, khóa vào `locked-tests.txt` nếu Tier 1).
3. Vá tối thiểu **≤ 150 dòng diff**, đúng 1 nguyên nhân. Lớn hơn → tách slice, báo người dùng.
4. GREEN đúng project + chạy lại test liên quan cùng controller/handler.
5. Đổi hành vi/contract → tái sinh `openapi.json` + `node scripts/sync/generate-api-index.mjs`, thêm delta `HANDOFF.md`; đổi quyền → `rbac-matrix.md`.

## Đầu ra
- `Gốc lỗi: BE|FE|Dữ liệu` + bằng chứng file:dòng, test regression (RED→GREEN), diff tóm tắt, delta HANDOFF, Tóm tắt luồng để bảo vệ code.
