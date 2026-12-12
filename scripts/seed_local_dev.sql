-- Seed tối thiểu cho môi trường local, chạy SAU khi OperationsService đã apply migration (RUN_MIGRATIONS=true).
-- Migration đã tự seed: 6 role, 6 loại khiếm khuyết (DefectCategories), SystemSettings mặc định và vài user demo.
-- Script này chỉ thêm phần migration không có:
--   1. Vùng TP. Hồ Chí Minh (City) + 2 phường (Ward) có tọa độ để tạo tuyến/cột trên bản đồ.
--   2. Một tài khoản SystemAdmin dùng EMAIL THẬT của bạn (đăng nhập cần OTP gửi qua email Brevo).
--   3. Phạm vi địa lý HCM cho mọi user đang Active (role theo vùng cần scope mới thấy dữ liệu).
-- Idempotent: chạy lại nhiều lần không lỗi.
--
-- Cách chạy:
--   psql "<chuỗi kết nối>" -v admin_email=ban@gmail.com -v admin_password='MatKhau@123' -f scripts/seed_local_dev.sql

\set ON_ERROR_STOP on
\if :{?admin_email}
\else
  \echo 'Thiếu -v admin_email=<email thật của bạn>'
  \quit
\endif
\if :{?admin_password}
\else
  \echo 'Thiếu -v admin_password=<mật khẩu: >= 8 ký tự, có hoa, thường, số, ký tự đặc biệt>'
  \quit
\endif

CREATE EXTENSION IF NOT EXISTS pgcrypto;

-- 1. Vùng TP. Hồ Chí Minh và 2 phường mẫu
INSERT INTO "Regions" ("Id", "Name", "RegionName", "Code", "Type", "Geom", "IsActive", "CreatedAt", "IsDeleted") VALUES
('10000000-0000-0000-0000-000000000001', 'TP. Hồ Chí Minh', 'TP. Hồ Chí Minh', 'HCM', 'City',
 ST_GeomFromText('POLYGON((106.50 10.60,106.90 10.60,106.90 11.00,106.50 11.00,106.50 10.60))', 4326), true, now(), false)
ON CONFLICT ("Code") DO NOTHING;

INSERT INTO "Regions" ("Id", "Name", "RegionName", "Code", "Type", "ParentId", "Geom", "IsActive", "CreatedAt", "IsDeleted") VALUES
('10000000-0000-0000-0000-000000000101', 'Phường Bến Nghé, Quận 1', 'Phường Bến Nghé, Quận 1', 'HCM-Q1-BN', 'Ward',
 '10000000-0000-0000-0000-000000000001', ST_SetSRID(ST_MakePoint(106.7020, 10.7780), 4326), true, now(), false),
('10000000-0000-0000-0000-000000000107', 'Phường Thảo Điền, TP. Thủ Đức', 'Phường Thảo Điền, TP. Thủ Đức', 'HCM-TDUC-TD', 'Ward',
 '10000000-0000-0000-0000-000000000001', ST_SetSRID(ST_MakePoint(106.7320, 10.8030), 4326), true, now(), false)
ON CONFLICT ("Code") DO NOTHING;

-- 2. Tài khoản SystemAdmin dùng email của bạn (mật khẩu băm bcrypt giống IdentityService)
INSERT INTO "Users" ("Id", "Email", "PasswordHash", "FullName", "Phone", "Status", "IsEmailVerified", "CreatedAt", "UpdatedAt", "IsDeleted")
VALUES (gen_random_uuid(), :'admin_email', crypt(:'admin_password', gen_salt('bf', 10)), 'Local Admin', '0900000000', 'Active', true, now(), now(), false)
ON CONFLICT ("Email") DO UPDATE SET
    "PasswordHash" = EXCLUDED."PasswordHash",
    "Status" = 'Active',
    "IsEmailVerified" = true,
    "IsDeleted" = false;

INSERT INTO "UserRoles" ("UserId", "RoleId", "AssignedAt")
SELECT u."Id", r."Id", now()
FROM "Users" u JOIN "Roles" r ON r."RoleName" = 'SystemAdmin'
WHERE u."Email" = :'admin_email'
ON CONFLICT DO NOTHING;

-- 3. Phạm vi địa lý HCM cho mọi user Active
INSERT INTO "UserGeographicScopes" ("Id", "UserId", "RegionId", "CreatedAt", "IsDeleted")
SELECT md5(u."Id"::text || ':hcm-root')::uuid, u."Id", '10000000-0000-0000-0000-000000000001'::uuid, now(), false
FROM "Users" u
WHERE u."Status" = 'Active' AND NOT u."IsDeleted"
ON CONFLICT DO NOTHING;
