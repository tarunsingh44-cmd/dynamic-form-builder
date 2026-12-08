-- ---------------------------------------------------------------------------
-- mySetu Dynamic Form Engine — Phase 1 seed (roles, permission grants, admin)
--
-- The API seeds the same content on startup (Infrastructure/Seed/DbSeeder.cs); this
-- script exists for tenants provisioned by DBA scripts and for restoring a database
-- without booting the app. It is idempotent — running it twice changes nothing.
--
-- Admin credentials: admin / Admin@12345  (must_change_password = true)
-- The password_hash below is ASP.NET Core Identity PasswordHasher v3
-- (PBKDF2-HMAC-SHA512, 100000 iterations, 128-bit salt, 256-bit subkey). The
-- iteration count is embedded in the hash, so Identity verifies it regardless of
-- the server's configured default.
-- ---------------------------------------------------------------------------

BEGIN;

-- ----------------------------- roles ---------------------------------------
INSERT INTO app_roles (id, name, normalized_name, concurrency_stamp, description, is_system_role)
VALUES
    ('11111111-1111-1111-1111-111111111101', 'Administrator',  'ADMINISTRATOR',  gen_random_uuid()::text, 'Built-in engine role: Administrator',  true),
    ('11111111-1111-1111-1111-111111111102', 'Employee',       'EMPLOYEE',       gen_random_uuid()::text, 'Built-in engine role: Employee',       true),
    ('11111111-1111-1111-1111-111111111103', 'Manager',        'MANAGER',        gen_random_uuid()::text, 'Built-in engine role: Manager',        true),
    ('11111111-1111-1111-1111-111111111104', 'Safety Officer', 'SAFETY OFFICER', gen_random_uuid()::text, 'Built-in engine role: Safety Officer', true)
ON CONFLICT (id) DO NOTHING;

-- ------------------------ permission grants --------------------------------
-- claim_type 'perm' matches Permissions.ClaimType; these rows are what the JWT's
-- permission claims are built from at login.
WITH grants (role_id, permission) AS (
    VALUES
        -- Administrator: everything
        ('11111111-1111-1111-1111-111111111101'::uuid, 'module.read'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'module.write'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'form.read'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'form.write'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'form.publish'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'master.read'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'master.write'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'workflow.read'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'workflow.write'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'submission.create'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'submission.read.own'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'submission.read.all'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'submission.approve'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'user.read'),
        ('11111111-1111-1111-1111-111111111101'::uuid, 'user.write'),

        -- Employee: fill and track own submissions
        ('11111111-1111-1111-1111-111111111102'::uuid, 'module.read'),
        ('11111111-1111-1111-1111-111111111102'::uuid, 'form.read'),
        ('11111111-1111-1111-1111-111111111102'::uuid, 'master.read'),
        ('11111111-1111-1111-1111-111111111102'::uuid, 'submission.create'),
        ('11111111-1111-1111-1111-111111111102'::uuid, 'submission.read.own'),

        -- Manager: Employee + see all + approve
        ('11111111-1111-1111-1111-111111111103'::uuid, 'module.read'),
        ('11111111-1111-1111-1111-111111111103'::uuid, 'form.read'),
        ('11111111-1111-1111-1111-111111111103'::uuid, 'master.read'),
        ('11111111-1111-1111-1111-111111111103'::uuid, 'submission.create'),
        ('11111111-1111-1111-1111-111111111103'::uuid, 'submission.read.own'),
        ('11111111-1111-1111-1111-111111111103'::uuid, 'submission.read.all'),
        ('11111111-1111-1111-1111-111111111103'::uuid, 'submission.approve'),

        -- Safety Officer: same runtime rights as Manager
        ('11111111-1111-1111-1111-111111111104'::uuid, 'module.read'),
        ('11111111-1111-1111-1111-111111111104'::uuid, 'form.read'),
        ('11111111-1111-1111-1111-111111111104'::uuid, 'master.read'),
        ('11111111-1111-1111-1111-111111111104'::uuid, 'submission.create'),
        ('11111111-1111-1111-1111-111111111104'::uuid, 'submission.read.own'),
        ('11111111-1111-1111-1111-111111111104'::uuid, 'submission.read.all'),
        ('11111111-1111-1111-1111-111111111104'::uuid, 'submission.approve')
)
INSERT INTO app_role_claims (role_id, claim_type, claim_value)
SELECT g.role_id, 'perm', g.permission
FROM grants g
WHERE NOT EXISTS (
    SELECT 1
    FROM app_role_claims existing
    WHERE existing.role_id = g.role_id
      AND existing.claim_type = 'perm'
      AND existing.claim_value = g.permission
);

-- --------------------------- admin user ------------------------------------
INSERT INTO app_users (
    id, user_name, normalized_user_name, email, normalized_email, email_confirmed,
    password_hash, security_stamp, concurrency_stamp,
    phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count,
    full_name, designation, is_active, must_change_password, created_at_utc
)
VALUES (
    '30ba0460-52a8-42c7-bc57-3990c6b3563f',
    'admin', 'ADMIN', 'admin@mysetu.local', 'ADMIN@MYSETU.LOCAL', true,
    'AQAAAAIAAYagAAAAEMkGEMu2xLGXBNloi+KfJLGgUNKI889cuqCGI0tBpnJSBp4kl5wbChSotKd71WA0Rw==',
    replace(gen_random_uuid()::text, '-', ''),
    gen_random_uuid()::text,
    false, false, true, 0,
    'System Administrator', 'System Administrator', true, true, now()
)
ON CONFLICT (id) DO NOTHING;

INSERT INTO app_user_roles (user_id, role_id)
VALUES
    ('30ba0460-52a8-42c7-bc57-3990c6b3563f', '11111111-1111-1111-1111-111111111101'),
    ('30ba0460-52a8-42c7-bc57-3990c6b3563f', '11111111-1111-1111-1111-111111111102')
ON CONFLICT (user_id, role_id) DO NOTHING;

COMMIT;
