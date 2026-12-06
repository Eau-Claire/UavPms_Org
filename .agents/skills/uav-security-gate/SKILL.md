---
name: uav-security-gate
description: Checklist bảo mật bắt buộc trước khi sửa/review IdentityService, UserGeographicScopes/ownership (chống IDOR), upload media (FileSanitizer/EXIF/MinIO), tọa độ PostGIS, logging (zero PII/JWT/OTP) và AuditLogs.
---

# UAV Security Gate

Chạy checklist **trước khi sửa** (lập kế hoạch) và **trước khi báo xong** (tự kiểm). Mục nào FAIL → sửa hoặc ghi rõ lý do + xin Human Owner.

## A. Identity / Auth (Human-Approval-Required)
- [ ] Có approval Human Owner cho batch chạm user/role, OTP, JWT, password, session.
- [ ] Không OTP bypass (`123456`), OTP sinh ngẫu nhiên, lưu Redis có TTL, giới hạn lần thử/resend.
- [ ] Đổi/reset mật khẩu, khóa tài khoản → thu hồi `RefreshTokens` + `TrustedDevices` trong **cùng transaction**.
- [ ] JWT hạn theo `Auth:AccessTokenExpiryMinutes`; refresh token xoay vòng, phát hiện tái sử dụng.

## B. Scope / Ownership (chống IDOR)
- [ ] Mọi `GET/PUT/DELETE /{id}` kiểm vùng + assignment/ownership **sau khi load**, không tin id từ client.
- [ ] Danh sách lọc trong SQL theo `MissionScope`/`DroneScope`/`IMissionAccessPolicy`/`GeographicAccessFilter`.
- [ ] `SystemAdmin` bỏ qua vùng; role khác thiếu vùng → rỗng/`403`, không lộ tồn tại bản ghi ngoài vùng.
- [ ] Test có ca "đúng role, sai vùng" và "đúng vùng, không được giao".

## C. Upload media
- [ ] Qua `FileSanitizer` (chữ ký file thật, không tin extension/MIME), giới hạn `Media:MaxUploadSizeMb` ≤ trần máy chủ.
- [ ] EXIF GPS đọc server-side, thắng tọa độ FE; strip metadata nhạy cảm khi phục vụ lại nếu spec yêu cầu.
- [ ] Lưu MinIO bằng storage key, tên object không do client quyết định; không path traversal.
- [ ] Upload chỉ khi mission `InProgress`/`Suspended`/`Completed`, bắt buộc `missionId`.

## D. Tọa độ & dữ liệu nhạy cảm
- [ ] Không log lat/lng thô, ảnh UAV, JWT, OTP, mật khẩu, email thật, SMTP/MQTT secret.
- [ ] Error response không chứa stack trace, SQL, secret, email người nhận.

## E. Logging & Audit
- [ ] Log theo mã lỗi + correlation ID; mức `Warning` cho từ chối quyền, không kèm payload.
- [ ] Thao tác quản trị (user, role, vùng, settings, duyệt defect, đóng phiếu) ghi `AuditLogs` (ai, khi nào UTC, đối tượng, hành động).

## F. Gateway & secret
- [ ] Route mới có `AuthenticationOptions`; không mở `/hangfire`, `/ai-service`, `/notifications/realtime/*`.
- [ ] Secret qua env/GitHub Secrets; không commit `.env`, `roles.json`, `appsettings.*` chứa mật khẩu.

## Đầu ra
- Bảng `Mục | PASS/FAIL/N/A | bằng chứng file:dòng`.
