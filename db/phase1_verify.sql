-- ---------------------------------------------------------------------------
-- Phase 1 schema verification. Each block asserts one structural guarantee the
-- backend code depends on. Any failure raises an exception and aborts.
-- Safe to run repeatedly: every test cleans up after itself.
-- ---------------------------------------------------------------------------

\set ON_ERROR_STOP on
\timing off

-- Clear any rows a previously aborted run left behind, so the script is re-runnable.
DELETE FROM app_users
WHERE normalized_user_name IN
      ('VTEST1', 'VTEST2', 'VTEST3', 'VTEST4', 'VMGR', 'VREP', 'VTOK', 'VTZ');

-- 1. Permission resolution: the union of role claims and direct user claims.
--    This is the query shape AuthService.ResolvePermissionsAsync produces.
\echo '== 1. effective permissions for admin =='
SELECT DISTINCT rc.claim_value AS permission
FROM app_users u
JOIN app_user_roles ur ON ur.user_id = u.id
JOIN app_role_claims rc ON rc.role_id = ur.role_id AND rc.claim_type = 'perm'
WHERE u.normalized_user_name = 'ADMIN'
UNION
SELECT uc.claim_value
FROM app_users u
JOIN app_user_claims uc ON uc.user_id = u.id AND uc.claim_type = 'perm'
WHERE u.normalized_user_name = 'ADMIN'
ORDER BY permission;

DO $$
DECLARE
    granted integer;
BEGIN
    SELECT count(DISTINCT rc.claim_value) INTO granted
    FROM app_users u
    JOIN app_user_roles ur ON ur.user_id = u.id
    JOIN app_role_claims rc ON rc.role_id = ur.role_id AND rc.claim_type = 'perm'
    WHERE u.normalized_user_name = 'ADMIN';

    IF granted <> 15 THEN
        RAISE EXCEPTION 'Expected the administrator to resolve 15 permissions, got %', granted;
    END IF;

    RAISE NOTICE 'PASS: administrator resolves % distinct permissions', granted;
END $$;

-- 2. employee_code is unique when present but allows many NULLs.
DO $$
DECLARE
    duplicate_rejected boolean := false;
BEGIN
    INSERT INTO app_users (id, user_name, normalized_user_name, email, normalized_email,
                           email_confirmed, phone_number_confirmed, two_factor_enabled,
                           lockout_enabled, access_failed_count, full_name, employee_code,
                           is_active, must_change_password, created_at_utc)
    VALUES
        (gen_random_uuid(), 'vtest1', 'VTEST1', 'v1@t.local', 'V1@T.LOCAL', true, false, false, true, 0, 'Verify One',  NULL, true, false, now()),
        (gen_random_uuid(), 'vtest2', 'VTEST2', 'v2@t.local', 'V2@T.LOCAL', true, false, false, true, 0, 'Verify Two',  NULL, true, false, now()),
        (gen_random_uuid(), 'vtest3', 'VTEST3', 'v3@t.local', 'V3@T.LOCAL', true, false, false, true, 0, 'Verify Three','EMP-100', true, false, now());

    BEGIN
        INSERT INTO app_users (id, user_name, normalized_user_name, email, normalized_email,
                               email_confirmed, phone_number_confirmed, two_factor_enabled,
                               lockout_enabled, access_failed_count, full_name, employee_code,
                               is_active, must_change_password, created_at_utc)
        VALUES (gen_random_uuid(), 'vtest4', 'VTEST4', 'v4@t.local', 'V4@T.LOCAL', true, false, false, true, 0, 'Verify Four', 'EMP-100', true, false, now());
    EXCEPTION WHEN unique_violation THEN
        duplicate_rejected := true;
    END;

    IF NOT duplicate_rejected THEN
        RAISE EXCEPTION 'Duplicate employee_code was accepted; the partial unique index is missing';
    END IF;

    RAISE NOTICE 'PASS: two NULL employee codes allowed, duplicate non-null rejected';
END $$;

-- 3. Manager self-reference clears on delete instead of blocking it.
DO $$
DECLARE
    v_manager_id uuid := gen_random_uuid();
    v_report_id  uuid := gen_random_uuid();
    v_remaining  uuid;
BEGIN
    INSERT INTO app_users (id, user_name, normalized_user_name, email, normalized_email,
                           email_confirmed, phone_number_confirmed, two_factor_enabled,
                           lockout_enabled, access_failed_count, full_name,
                           is_active, must_change_password, created_at_utc)
    VALUES (v_manager_id, 'vmgr', 'VMGR', 'mgr@t.local', 'MGR@T.LOCAL', true, false, false, true, 0, 'Verify Manager', true, false, now());

    INSERT INTO app_users (id, user_name, normalized_user_name, email, normalized_email,
                           email_confirmed, phone_number_confirmed, two_factor_enabled,
                           lockout_enabled, access_failed_count, full_name, manager_id,
                           is_active, must_change_password, created_at_utc)
    VALUES (v_report_id, 'vrep', 'VREP', 'rep@t.local', 'REP@T.LOCAL', true, false, false, true, 0, 'Verify Report', v_manager_id, true, false, now());

    DELETE FROM app_users WHERE id = v_manager_id;

    SELECT u.manager_id INTO v_remaining FROM app_users u WHERE u.id = v_report_id;

    IF v_remaining IS NOT NULL THEN
        RAISE EXCEPTION 'manager_id was not cleared on manager delete';
    END IF;

    RAISE NOTICE 'PASS: deleting a manager clears manager_id on their reports';
END $$;

-- 4. Refresh tokens cascade with their user, and the token value is unique.
DO $$
DECLARE
    v_user_id uuid := gen_random_uuid();
    v_leftover integer;
    duplicate_rejected boolean := false;
BEGIN
    INSERT INTO app_users (id, user_name, normalized_user_name, email, normalized_email,
                           email_confirmed, phone_number_confirmed, two_factor_enabled,
                           lockout_enabled, access_failed_count, full_name,
                           is_active, must_change_password, created_at_utc)
    VALUES (v_user_id, 'vtok', 'VTOK', 'tok@t.local', 'TOK@T.LOCAL', true, false, false, true, 0, 'Verify Token', true, false, now());

    INSERT INTO refresh_tokens (id, user_id, token, created_at_utc, expires_at_utc)
    VALUES (gen_random_uuid(), v_user_id, 'verify-token-a', now(), now() + interval '7 days');

    BEGIN
        INSERT INTO refresh_tokens (id, user_id, token, created_at_utc, expires_at_utc)
        VALUES (gen_random_uuid(), v_user_id, 'verify-token-a', now(), now() + interval '7 days');
    EXCEPTION WHEN unique_violation THEN
        duplicate_rejected := true;
    END;

    IF NOT duplicate_rejected THEN
        RAISE EXCEPTION 'Duplicate refresh token value was accepted';
    END IF;

    DELETE FROM app_users WHERE id = v_user_id;

    SELECT count(*) INTO v_leftover FROM refresh_tokens rt WHERE rt.user_id = v_user_id;

    IF v_leftover <> 0 THEN
        RAISE EXCEPTION 'Refresh tokens survived their user: % row(s)', v_leftover;
    END IF;

    RAISE NOTICE 'PASS: refresh tokens are unique per value and cascade with the user';
END $$;

-- 5. timestamptz round-trips as UTC regardless of the session time zone.
DO $$
DECLARE
    v_user_id uuid := gen_random_uuid();
    v_stored  timestamptz;
BEGIN
    SET LOCAL TIME ZONE 'Asia/Kolkata';

    INSERT INTO app_users (id, user_name, normalized_user_name, email, normalized_email,
                           email_confirmed, phone_number_confirmed, two_factor_enabled,
                           lockout_enabled, access_failed_count, full_name,
                           is_active, must_change_password, created_at_utc)
    VALUES (v_user_id, 'vtz', 'VTZ', 'tz@t.local', 'TZ@T.LOCAL', true, false, false, true, 0, 'Verify Tz', true, false,
            '2026-09-12T10:30:00+00:00');

    SELECT u.created_at_utc INTO v_stored FROM app_users u WHERE u.id = v_user_id;

    IF v_stored <> '2026-09-12T10:30:00+00:00'::timestamptz THEN
        RAISE EXCEPTION 'timestamptz did not round-trip: %', v_stored;
    END IF;

    DELETE FROM app_users WHERE id = v_user_id;

    RAISE NOTICE 'PASS: timestamptz round-trips as the same instant under a +05:30 session';
END $$;

-- cleanup of rows created by test 2
DELETE FROM app_users WHERE normalized_user_name IN ('VTEST1', 'VTEST2', 'VTEST3', 'VTEST4', 'VREP');

\echo '== all Phase 1 schema assertions passed =='
