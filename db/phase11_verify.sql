-- ---------------------------------------------------------------------------
-- Phase 11 — checks that the schema change is in place.
--
--   1. modules.show_forms_as_tabs exists, is boolean and NOT NULL
--   2. it defaults to FALSE, and a module inserted without it gets FALSE
--
-- Everything runs inside a transaction that is rolled back, so it leaves no rows
-- behind. Any failure raises an exception naming the check.
-- ---------------------------------------------------------------------------

BEGIN;

DO $$
DECLARE
    col record;
    flag boolean;
    probe uuid := gen_random_uuid();
BEGIN
    SELECT data_type, is_nullable, column_default
      INTO col
      FROM information_schema.columns
     WHERE table_name = 'modules' AND column_name = 'show_forms_as_tabs';

    IF NOT FOUND THEN
        RAISE EXCEPTION 'check 1 failed: modules.show_forms_as_tabs is missing';
    END IF;

    IF col.data_type <> 'boolean' OR col.is_nullable <> 'NO' THEN
        RAISE EXCEPTION 'check 1 failed: show_forms_as_tabs is % / nullable %', col.data_type, col.is_nullable;
    END IF;

    -- No show_forms_as_tabs in the column list: the default must apply.
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc, is_deleted)
    VALUES (probe, 'PHASE11_VERIFY_PROBE', 'Phase 11 verify probe', 0, true, now(), false);

    SELECT show_forms_as_tabs INTO flag FROM modules WHERE id = probe;

    IF flag IS DISTINCT FROM FALSE THEN
        RAISE EXCEPTION 'check 2 failed: a new module did not default to FALSE (got %)', flag;
    END IF;

    RAISE NOTICE 'Phase 11: 2 checks passed';
END $$;

ROLLBACK;
