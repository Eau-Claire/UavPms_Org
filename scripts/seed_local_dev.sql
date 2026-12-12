-- Minimal local seed. Run it AFTER OperationsService has applied the migrations (RUN_MIGRATIONS=true).
-- The migrations already seed: 6 roles, 6 defect categories (DefectCategories), default SystemSettings and a few demo users.
-- This script only adds what the migrations do not:
--   1. The Ho Chi Minh City region (City) + 2 wards (Ward) with coordinates, so lines/towers can be drawn on the map.
--   2. A SystemAdmin account with YOUR REAL EMAIL (sign-in requires an OTP sent by email through Brevo).
--   3. The HCMC region scope for every active user (region-scoped roles only see data inside their scope).
-- Idempotent: safe to run more than once.
--
-- Usage:
--   psql "<connection string>" -v admin_email=you@gmail.com -v admin_password='Passw0rd@123' -f scripts/seed_local_dev.sql

\set ON_ERROR_STOP on
\if :{?admin_email}
\else
  \echo 'Missing -v admin_email=<your real email>'
  \quit
\endif
\if :{?admin_password}
\else
  \echo 'Missing -v admin_password=<8+ chars with upper, lower, digit and special character>'
  \quit
\endif

CREATE EXTENSION IF NOT EXISTS pgcrypto;

-- 1. Ho Chi Minh City region and 2 sample wards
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

-- 2. SystemAdmin account with your email (bcrypt hash, same as IdentityService)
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

-- 3. HCMC region scope for every active user
INSERT INTO "UserGeographicScopes" ("Id", "UserId", "RegionId", "CreatedAt", "IsDeleted")
SELECT md5(u."Id"::text || ':hcm-root')::uuid, u."Id", '10000000-0000-0000-0000-000000000001'::uuid, now(), false
FROM "Users" u
WHERE u."Status" = 'Active' AND NOT u."IsDeleted"
ON CONFLICT DO NOTHING;
