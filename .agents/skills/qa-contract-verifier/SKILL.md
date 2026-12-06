---
name: qa-contract-verifier
description: Chạy ở phiên sạch độc lập sau khi code xong - kiểm git diff docs/contracts/api-index.md không tạo route trùng, verify ApiResponse camelCase và mã lỗi 401/403/404 bằng tests/playwright-api hoặc api-test.
---

# QA Contract Verifier (phiên sạch, sau `CODE`)

Không dùng lại phiên đã code. Không sửa code sản phẩm; chỉ chạy kiểm tra và (nếu được giao) viết test contract mới.

## Đầu vào
- Nhánh/PR của slice, `specs/<REQ-ID>/acceptance.md`, `docs/contracts/*`.

## 1. Contract tĩnh
1. `node scripts/sync/generate-api-index.mjs` → `git diff --stat docs/contracts/` phải **không đổi** so với commit (nếu đổi → dev quên tái sinh → FAIL).
2. `git diff <base> -- docs/contracts/api-index.md`:
   - Route mới có nằm trong nhóm đã có (cùng tag + tiền tố path) không? Có → yêu cầu giải thích, mặc định FAIL.
   - Số cảnh báo `W-xx` không được tăng.
   - Route mới có Response Schema (≠ `—`).
3. `git diff <base> -- docs/contracts/openapi.json`: không thêm property `snake_case`; query phân trang là `page`/`pageSize`.
4. Đổi REST/role/realtime → có dòng tương ứng trong `HANDOFF.md` / `rbac-matrix.md` / `realtime-events.md`.

## 2. Contract động (cần stack chạy qua Gateway `http://127.0.0.1:5194`)
- `cd tests/playwright-api && npx playwright test specs/<nhóm>.spec.js` hoặc `api-test` (`POST http://localhost:8081/api/run`).
- Với mỗi route mới/sửa kiểm:

| Ca | Kỳ vọng |
|---|---|
| Không token | `401` |
| Role không có trong `rbac-matrix.md` | `403` `errorCode: "FORBIDDEN"` |
| Role đúng, sai vùng/assignment | `403` mã cụ thể ở `message` |
| Id không tồn tại | `404` |
| Body sai | `400` có `errors` |
| Thành công | `200`, body `{ success, message, data }` toàn `camelCase`, list `DESC`, thời gian có `Z` |

- Thiếu stack → ghi "chưa chạy động", không đánh PASS.

## Đầu ra
- Bảng `Route | Ca | Kỳ vọng | Thực tế | PASS/FAIL` + kết luận `CONTRACT_PASS` / `CONTRACT_FAIL` kèm file:dòng.
