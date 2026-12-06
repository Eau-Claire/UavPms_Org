---
paths:
  - "Services/IdentityService/**"
  - "Services/**/Authorization/**"
  - "Services/**/Policies/**"
  - "Services/**/Security/**"
  - "Shared/UavPms.Shared.Contracts/Constants/UserRoles.cs"
---

# BE RBAC & Geographic Scope

1. Đúng 5 role `SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician` (hằng `UserRoles.*`). Cấm role mới; tạo user thiếu role → `400`, không tự gán `SystemAdmin`.
2. `SystemAdmin` **bỏ qua** `UserGeographicScopes` ở mọi truy vấn. Ngoại lệ duy nhất (R2): sửa chữa phiếu bảo trì chỉ Technician được giao → Admin `403`; không mở thêm quyền.
3. Vùng = **chỉ vùng gán trực tiếp**; không kế thừa vùng con. User không vùng → rỗng.
4. Inspector/Analyst/Technician cần **assignment Active đúng vai trò VÀ vùng**; Manager theo vùng (không ngoại lệ người tạo).
5. Kiểm authority + ownership tại server từ claim JWT đã xác thực; từ chối bằng `ForbiddenException("<MÃ_CỤ_THỂ>")`. Thiếu claim → từ chối.
6. Đối chiếu `docs/contracts/rbac-matrix.md` (§4 role, §2 luật service). Đổi role/luật → sửa file đó + `HANDOFF.md` cùng PR.
7. Identity là vùng **Human-Approval-Required**: đổi/reset mật khẩu, khóa tài khoản phải thu hồi `RefreshTokens` + `TrustedDevices` trong cùng transaction.
8. Cấm OTP bypass (`123456`), cấm trả/log OTP, JWT, mật khẩu, email thật. OTP thật qua email + Redis.
9. Nạp skill `uav-security-gate` trước khi sửa vùng này.
