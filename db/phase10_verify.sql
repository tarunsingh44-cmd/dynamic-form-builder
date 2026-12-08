-- ---------------------------------------------------------------------------
-- Phase 10 schema verification. Re-runnable: cleans up before and after.
--
-- Checks what the DATABASE guarantees after the Phase 10 migration:
--   1-3. a list can hang off another, and its values off the parent's values;
--        neither a parent list nor a parent value can be hard-deleted from under
--        its children (the service refuses logical deletes first and says why)
--   4.   the new form-field columns
--   5.   the route's "person chosen on the form" column
--   6.   approval tasks record an override, false for every existing task
--
-- Run it against a database that already has the Phase 10 migration applied:
--     psql -h localhost -U <app user> -d <database> -f db/phase10_verify.sql
-- ---------------------------------------------------------------------------

\set ON_ERROR_STOP on
\timing off

-- Cleanup, children first.
DELETE FROM master_items WHERE parent_item_id IN
    (SELECT i.id FROM master_items i JOIN masters m ON m.id = i.master_id WHERE m.code LIKE 'P10V%');
DELETE FROM master_items WHERE master_id IN (SELECT id FROM masters WHERE code LIKE 'P10V%');
UPDATE masters SET parent_master_id = NULL WHERE code LIKE 'P10V%';
DELETE FROM masters WHERE code LIKE 'P10V%';

-- ---------------------------------------------------------------------------
-- Fixture: ZONE (two values) and SPOT hanging off it (one value under each zone).
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_zone uuid := gen_random_uuid();
    v_spot uuid := gen_random_uuid();
    v_north uuid := gen_random_uuid();
    v_south uuid := gen_random_uuid();
BEGIN
    INSERT INTO masters (id, code, name, is_active, created_at_utc)
    VALUES (v_zone, 'P10V_ZONE', 'Zone', true, now());

    INSERT INTO masters (id, code, name, is_active, created_at_utc, parent_master_id)
    VALUES (v_spot, 'P10V_SPOT', 'Spot', true, now(), v_zone);

    INSERT INTO master_items (id, master_id, code, label, display_order, is_active, created_at_utc)
    VALUES (v_north, v_zone, 'NORTH', 'North', 10, true, now()),
           (v_south, v_zone, 'SOUTH', 'South', 20, true, now());

    INSERT INTO master_items (id, master_id, code, label, display_order, is_active, created_at_utc, parent_item_id)
    VALUES (gen_random_uuid(), v_spot, 'N1', 'North 1', 10, true, now(), v_north),
           (gen_random_uuid(), v_spot, 'S1', 'South 1', 20, true, now(), v_south);
END $$;

-- ---------------------------------------------------------------------------
-- 1. A list hangs off another, and the key is RESTRICT.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_rule "char";
BEGIN
    SELECT confdeltype INTO v_rule FROM pg_constraint
    WHERE conname = 'fk_masters_masters_parent_master_id';

    IF v_rule IS DISTINCT FROM 'r' THEN
        RAISE EXCEPTION 'FAIL  masters.parent_master_id should be ON DELETE RESTRICT (found %)', v_rule;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM masters c JOIN masters p ON p.id = c.parent_master_id
                   WHERE c.code = 'P10V_SPOT' AND p.code = 'P10V_ZONE') THEN
        RAISE EXCEPTION 'FAIL  the fixture list did not hang off its parent';
    END IF;

    RAISE NOTICE 'PASS  a list can hang off another list (RESTRICT)';
END $$;

-- ---------------------------------------------------------------------------
-- 2. A parent list cannot be hard-deleted while a list hangs off it.
-- ---------------------------------------------------------------------------
DO $$
BEGIN
    BEGIN
        DELETE FROM master_items WHERE master_id = (SELECT id FROM masters WHERE code = 'P10V_ZONE')
            AND id NOT IN (SELECT parent_item_id FROM master_items WHERE parent_item_id IS NOT NULL);
        DELETE FROM masters WHERE code = 'P10V_ZONE';

        RAISE EXCEPTION 'FAIL  a parent list was deleted from under the list that hangs off it';
    EXCEPTION WHEN foreign_key_violation THEN
        RAISE NOTICE 'PASS  a parent list cannot be deleted from under its child list';
    END;
END $$;

-- ---------------------------------------------------------------------------
-- 3. A parent value cannot be hard-deleted while values sit under it.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_rule "char";
BEGIN
    SELECT confdeltype INTO v_rule FROM pg_constraint
    WHERE conname = 'fk_master_items_master_items_parent_item_id';

    IF v_rule IS DISTINCT FROM 'r' THEN
        RAISE EXCEPTION 'FAIL  master_items.parent_item_id should be ON DELETE RESTRICT (found %)', v_rule;
    END IF;

    BEGIN
        DELETE FROM master_items
        WHERE code = 'NORTH' AND master_id = (SELECT id FROM masters WHERE code = 'P10V_ZONE');

        RAISE EXCEPTION 'FAIL  a parent value was deleted from under its children';
    EXCEPTION WHEN foreign_key_violation THEN
        RAISE NOTICE 'PASS  a value with values under it cannot be deleted';
    END;
END $$;

-- ---------------------------------------------------------------------------
-- 4. Form fields: depends_on and user_role_id, both optional.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_found int;
BEGIN
    SELECT count(*) INTO v_found FROM information_schema.columns
    WHERE table_name = 'form_fields'
      AND ((column_name = 'depends_on' AND data_type = 'character varying' AND character_maximum_length = 64)
        OR (column_name = 'user_role_id' AND data_type = 'uuid'))
      AND is_nullable = 'YES';

    IF v_found <> 2 THEN
        RAISE EXCEPTION 'FAIL  form_fields should have nullable depends_on varchar(64) and user_role_id uuid (found %)', v_found;
    END IF;

    RAISE NOTICE 'PASS  form fields can depend on another field and limit a person field to a role';
END $$;

-- ---------------------------------------------------------------------------
-- 5. Workflow steps: the person field a step routes to.
-- ---------------------------------------------------------------------------
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_name = 'workflow_steps' AND column_name = 'approver_field_name'
                     AND is_nullable = 'YES' AND character_maximum_length = 64) THEN
        RAISE EXCEPTION 'FAIL  workflow_steps.approver_field_name is missing';
    END IF;

    RAISE NOTICE 'PASS  a step can route to the person chosen in a field';
END $$;

-- ---------------------------------------------------------------------------
-- 6. Approval tasks: decided_as_override NOT NULL DEFAULT false — so every task
--    decided before Phase 10 reads as an ordinary decision.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_nullable text;
    v_default  text;
BEGIN
    SELECT is_nullable, column_default INTO v_nullable, v_default
    FROM information_schema.columns
    WHERE table_name = 'approval_tasks' AND column_name = 'decided_as_override';

    IF v_nullable IS DISTINCT FROM 'NO' OR v_default IS DISTINCT FROM 'false' THEN
        RAISE EXCEPTION 'FAIL  decided_as_override should be NOT NULL DEFAULT false (nullable %, default %)', v_nullable, v_default;
    END IF;

    RAISE NOTICE 'PASS  approval tasks record an override, false unless one happened';
END $$;

-- ---------------------------------------------------------------------------
-- Cleanup.
-- ---------------------------------------------------------------------------
DELETE FROM master_items WHERE parent_item_id IN
    (SELECT i.id FROM master_items i JOIN masters m ON m.id = i.master_id WHERE m.code LIKE 'P10V%');
DELETE FROM master_items WHERE master_id IN (SELECT id FROM masters WHERE code LIKE 'P10V%');
UPDATE masters SET parent_master_id = NULL WHERE code LIKE 'P10V%';
DELETE FROM masters WHERE code LIKE 'P10V%';

\echo 'Phase 10 schema verification complete.'
