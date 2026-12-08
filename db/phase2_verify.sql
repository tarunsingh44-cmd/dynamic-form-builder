-- ---------------------------------------------------------------------------
-- Phase 2 schema verification. Each block asserts one guarantee the configuration
-- services depend on. Any failure raises an exception and aborts.
-- Safe to run repeatedly: it cleans up before and after itself.
-- ---------------------------------------------------------------------------

\set ON_ERROR_STOP on
\timing off

-- Clear anything a previously aborted run left behind.
DELETE FROM master_items WHERE code LIKE 'VFY%';
DELETE FROM masters      WHERE code LIKE 'VFY%';
DELETE FROM form_definitions WHERE code LIKE 'VFY%';
DELETE FROM modules      WHERE code LIKE 'VFY%';

-- 1. A module code is unique among live rows, but a soft-deleted row releases it.
--    This is what lets an admin delete a module and recreate it under the same code.
DO $$
DECLARE
    v_first  uuid := gen_random_uuid();
    v_second uuid := gen_random_uuid();
    v_rejected boolean := false;
BEGIN
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_first, 'VFY_MOD', 'Verify Module', 1, true, now());

    BEGIN
        INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
        VALUES (gen_random_uuid(), 'VFY_MOD', 'Duplicate', 2, true, now());
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'Duplicate live module code was accepted';
    END IF;

    -- Soft delete, exactly as the auditing interceptor does.
    UPDATE modules SET is_deleted = true, deleted_at_utc = now() WHERE id = v_first;

    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_second, 'VFY_MOD', 'Recreated Module', 1, true, now());

    DELETE FROM modules WHERE id IN (v_first, v_second);

    RAISE NOTICE 'PASS: module code unique while live, reusable after soft delete';
END $$;

-- 2. Form codes are unique per module, so two modules may share a code.
DO $$
DECLARE
    v_module_a uuid := gen_random_uuid();
    v_module_b uuid := gen_random_uuid();
    v_rejected boolean := false;
BEGIN
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_module_a, 'VFY_A', 'Verify Module A', 1, true, now()),
           (v_module_b, 'VFY_B', 'Verify Module B', 2, true, now());

    INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
    VALUES (gen_random_uuid(), v_module_a, 'VFY_MONTHLY', 'Monthly A', now());

    -- Same code, different module: allowed.
    INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
    VALUES (gen_random_uuid(), v_module_b, 'VFY_MONTHLY', 'Monthly B', now());

    BEGIN
        INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
        VALUES (gen_random_uuid(), v_module_a, 'VFY_MONTHLY', 'Monthly A duplicate', now());
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'Duplicate form code within one module was accepted';
    END IF;

    RAISE NOTICE 'PASS: form codes unique per module, shareable across modules';
END $$;

-- 3. status defaults to Draft. A form can never be born published.
DO $$
DECLARE
    v_module uuid;
    v_form   uuid := gen_random_uuid();
    v_status text;
BEGIN
    SELECT id INTO v_module FROM modules WHERE code = 'VFY_A';

    INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
    VALUES (v_form, v_module, 'VFY_DEFAULTS', 'Defaults probe', now());

    SELECT f.status INTO v_status FROM form_definitions f WHERE f.id = v_form;

    IF v_status <> 'Draft' THEN
        RAISE EXCEPTION 'Expected a new form to default to Draft, got %', v_status;
    END IF;

    RAISE NOTICE 'PASS: a new form definition defaults to Draft';
END $$;

-- 4. Deleting a module that still holds forms is refused by the database, not just
--    by the service. Restrict, not cascade.
DO $$
DECLARE
    v_module uuid;
    v_blocked boolean := false;
BEGIN
    SELECT id INTO v_module FROM modules WHERE code = 'VFY_A';

    BEGIN
        DELETE FROM modules WHERE id = v_module;
    EXCEPTION WHEN foreign_key_violation THEN
        v_blocked := true;
    END;

    IF NOT v_blocked THEN
        RAISE EXCEPTION 'A module with forms was hard-deleted; the FK is not RESTRICT';
    END IF;

    RAISE NOTICE 'PASS: a module holding forms cannot be hard-deleted';
END $$;

-- 5. Master values cascade with their list, and the lookup query returns only
--    active rows, in display order.
DO $$
DECLARE
    v_master uuid := gen_random_uuid();
    v_labels text;
    v_left   integer;
BEGIN
    INSERT INTO masters (id, code, name, is_active, created_at_utc)
    VALUES (v_master, 'VFY_DEPARTMENT', 'Verify Department', true, now());

    INSERT INTO master_items (id, master_id, code, label, display_order, is_active, created_at_utc)
    VALUES
        (gen_random_uuid(), v_master, 'VFY_ETB',      'ETB',          2, true,  now()),
        (gen_random_uuid(), v_master, 'VFY_ADMIN',    'Admin',        1, true,  now()),
        (gen_random_uuid(), v_master, 'VFY_RETIRED',  'Retired unit', 3, false, now());

    -- Exactly the query MasterDataService.GetLookupAsync issues.
    SELECT string_agg(i.label, ',' ORDER BY i.display_order, i.label)
    INTO v_labels
    FROM master_items i
    WHERE i.master_id = v_master AND i.is_active AND NOT i.is_deleted;

    IF v_labels <> 'Admin,ETB' THEN
        RAISE EXCEPTION 'Lookup returned "%" — expected "Admin,ETB"', v_labels;
    END IF;

    DELETE FROM masters WHERE id = v_master;

    SELECT count(*) INTO v_left FROM master_items mi WHERE mi.master_id = v_master;

    IF v_left <> 0 THEN
        RAISE EXCEPTION 'Master values survived their list: % row(s)', v_left;
    END IF;

    RAISE NOTICE 'PASS: lookup skips inactive values and orders by display_order; values cascade';
END $$;

-- 6. A master value code is unique within its list but free across lists —
--    "ADMIN" may exist in both Department and Incident Type.
DO $$
DECLARE
    v_one uuid := gen_random_uuid();
    v_two uuid := gen_random_uuid();
    v_rejected boolean := false;
BEGIN
    INSERT INTO masters (id, code, name, is_active, created_at_utc)
    VALUES (v_one, 'VFY_LIST_ONE', 'List One', true, now()),
           (v_two, 'VFY_LIST_TWO', 'List Two', true, now());

    INSERT INTO master_items (id, master_id, code, label, display_order, is_active, created_at_utc)
    VALUES (gen_random_uuid(), v_one, 'VFY_SHARED', 'Shared', 1, true, now()),
           (gen_random_uuid(), v_two, 'VFY_SHARED', 'Shared', 1, true, now());

    BEGIN
        INSERT INTO master_items (id, master_id, code, label, display_order, is_active, created_at_utc)
        VALUES (gen_random_uuid(), v_one, 'VFY_SHARED', 'Shared again', 2, true, now());
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'Duplicate value code within one master list was accepted';
    END IF;

    RAISE NOTICE 'PASS: value codes unique per list, shareable across lists';
END $$;

-- 7. Phase 1 still holds: the administrator has not lost any permission.
DO $$
DECLARE
    v_granted integer;
BEGIN
    SELECT count(DISTINCT rc.claim_value) INTO v_granted
    FROM app_users u
    JOIN app_user_roles ur ON ur.user_id = u.id
    JOIN app_role_claims rc ON rc.role_id = ur.role_id AND rc.claim_type = 'perm'
    WHERE u.normalized_user_name = 'ADMIN';

    IF v_granted <> 15 THEN
        RAISE EXCEPTION 'Administrator now resolves % permissions, expected 15', v_granted;
    END IF;

    RAISE NOTICE 'PASS: Phase 1 permission seed is unaffected by Phase 2';
END $$;

-- cleanup
DELETE FROM master_items WHERE code LIKE 'VFY%';
DELETE FROM masters      WHERE code LIKE 'VFY%';
DELETE FROM form_definitions WHERE code LIKE 'VFY%';
DELETE FROM modules      WHERE code LIKE 'VFY%';

\echo '== all Phase 2 schema assertions passed =='
