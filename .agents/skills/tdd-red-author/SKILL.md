---
name: tdd-red-author
description: Viết test RED (xUnit unit/integration hoặc Playwright API) map 1-1 FR-xxx/HC-xx, gồm RBAC 403 và lỗi 400/404, xác nhận fail đúng lý do rồi khóa vào .claude/locked-tests.txt. Dùng ở SDD_PHASE=RED.
---

# TDD RED Author (pha `RED`)

Chỉ viết/sửa **test**. Không sửa `Services/**` code sản phẩm, không sửa `specs/**`.

## Đầu vào
- `specs/<REQ-ID>/spec.md` (FROZEN) + `acceptance.md`.
- `tests/TEST_CATALOG.md` để chọn project/tầng; `docs/contracts/rbac-matrix.md` cho ca `403`.

## Quy trình
1. Xác nhận `SDD_PHASE=RED` (`.claude/settings.local.json`). Sai pha → dừng, báo người dùng.
2. Chọn tầng: Tier 1 → `*.IntegrationTests` (in-process, PostgreSQL + JWT thật); logic thuần → `*.Tests`; contract Gateway bổ sung → `tests/playwright-api/`.
3. Mỗi `FR-xxx`/`HC-xx` ≥ 1 test, tên test chứa mã: `FR003_Analyst_OutsideRegion_Returns403`.
4. Bắt buộc có:
   - happy path (status + envelope `ApiResponse` `camelCase` + trạng thái DB);
   - `401` thiếu token; `403` sai role **và** đúng role sai vùng/assignment; `404` id không tồn tại;
   - `400`/`409` biên dữ liệu (rỗng, vượt độ dài, tọa độ ngoài miền, chuyển trạng thái sai).
5. Dữ liệu synthetic trong fixture (`@example.test`), không seed production, không mock thay DB/JWT ở Gate 5.
6. Chạy đúng project: `dotnet test <csproj> --filter "FullyQualifiedName~<Lớp>"`. Xác nhận **fail vì thiếu hành vi**, không vì lỗi compile/fixture (compile fail chỉ chấp nhận khi type mới chưa tồn tại — ghi rõ).
7. Append đường dẫn tương đối vào `.claude/locked-tests.txt` kèm comment: `# <REQ-ID> <FR> (YYYY-MM-DD): RED x/y fail — <lý do>`.
8. Cập nhật cột trạng thái trong `acceptance.md` chỉ khi đang ở pha `SPEC`; nếu không, báo người dùng cập nhật.

## Cấm
- Viết test pass ngay (không RED) rồi khóa. Assert yếu (`Assert.NotNull` thay cho kiểm giá trị).
- Sửa test đã khóa của slice khác.

## Đầu ra
- Bảng `FR/HC | file:test | kết quả RED (lý do fail)` + nội dung đã thêm vào `locked-tests.txt`.
- Nhắc người dùng chuyển `SDD_PHASE=CODE`.
