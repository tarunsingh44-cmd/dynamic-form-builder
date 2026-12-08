-- ---------------------------------------------------------------------------
-- Phase 9 schema verification. Re-runnable: cleans up before and after.
--
-- Checks what the DATABASE guarantees after the Phase 9 migration:
--   1-2. show_sections_as_tabs exists and is off for every form that says nothing
--   3-5. a retired step keeps its position without blocking its replacement,
--        while two LIVE steps still cannot share one
--   6.   approval tasks still protect their step from deletion (why retiring exists)
--   7-9. reference numbers never repeat when one form code lives in two modules
--
-- Run it against a database that already has the Phase 9 migration applied:
--     psql -h localhost -U <app user> -d <database> -f db/phase9_verify.sql
-- ---------------------------------------------------------------------------

\set ON_ERROR_STOP on
\timing off

-- Cleanup, children first.
DELETE FROM submission_counters WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P9V%');
DELETE FROM workflow_steps WHERE workflow_definition_id IN
    (SELECT id FROM workflow_definitions WHERE code LIKE 'P9V%');
DELETE FROM workflow_definitions WHERE code LIKE 'P9V%';
DELETE FROM form_definitions WHERE code LIKE 'P9V%';
DELETE FROM modules WHERE code LIKE 'P9V%';

-- ---------------------------------------------------------------------------
-- Fixture: two modules, the SAME form code in each (the older one first), a third
-- form with a different code, and one route with a step at position 1.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_mod_a uuid := gen_random_uuid();
    v_mod_b uuid := gen_random_uuid();
    v_wf    uuid := gen_random_uuid();
    v_form  uuid := gen_random_uuid();
BEGIN
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_mod_a, 'P9V_MODULE_A', 'Phase 9 module A', 1, true, now()),
           (v_mod_b, 'P9V_MODULE_B', 'Phase 9 module B', 2, true, now());

    -- No show_sections_as_tabs in the column list: the default must apply.
    INSERT INTO form_definitions (id, module_id, code, name, status, is_active, created_at_utc)
    VALUES (v_form,            v_mod_a, 'P9V_FORM',  'Older copy',  'Published', true, now() - interval '1 day'),
           (gen_random_uuid(), v_mod_b, 'P9V_FORM',  'Newer copy',  'Published', true, now()),
           (gen_random_uuid(), v_mod_a, 'P9V_OTHER', 'Other form',  'Published', true, now());

    INSERT INTO workflow_definitions
        (id, form_id, code, name, status, is_active, created_at_utc, is_deleted)
    VALUES (v_wf, v_form, 'P9V_ROUTE', 'Phase 9 route', 'Published', true, now(), false);

    INSERT INTO workflow_steps
        (id, workflow_definition_id, sequence, name, approver_kind,
         allow_self_approval, created_at_utc)
    VALUES (gen_random_uuid(), v_wf, 1, 'Original first step', 'ReportingManager', false, now());
END $$;

-- ---------------------------------------------------------------------------
-- 1. The tabs column: present, NOT NULL, default false.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_nullable text;
    v_default  text;
BEGIN
    SELECT is_nullable, column_default INTO v_nullable, v_default
    FROM information_schema.columns
    WHERE table_name = 'form_definitions' AND column_name = 'show_sections_as_tabs';

    IF v_nullable IS NULL THEN
        RAISE EXCEPTION 'FAIL  form_definitions.show_sections_as_tabs is missing';
    END IF;

    IF v_nullable <> 'NO' OR v_default IS DISTINCT FROM 'false' THEN
        RAISE EXCEPTION 'FAIL  show_sections_as_tabs should be NOT NULL DEFAULT false (nullable %, default %)',
            v_nullable, v_default;
    END IF;

    RAISE NOTICE 'PASS  show_sections_as_tabs is NOT NULL DEFAULT false';
END $$;

-- ---------------------------------------------------------------------------
-- 2. A form that says nothing about tabs gets none. Existing forms look exactly as
--    they did before the upgrade.
-- ---------------------------------------------------------------------------
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM form_definitions
               WHERE code LIKE 'P9V%' AND show_sections_as_tabs) THEN
        RAISE EXCEPTION 'FAIL  a new form started with tabs on';
    END IF;

    RAISE NOTICE 'PASS  a form starts with its sections one under another';
END $$;

-- ---------------------------------------------------------------------------
-- 3. Two LIVE steps still cannot share a position (the Phase 8 rule is intact).
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_wf uuid;
BEGIN
    SELECT id INTO v_wf FROM workflow_definitions WHERE code = 'P9V_ROUTE';

    BEGIN
        INSERT INTO workflow_steps
            (id, workflow_definition_id, sequence, name, approver_kind,
             allow_self_approval, created_at_utc)
        VALUES (gen_random_uuid(), v_wf, 1, 'Second live step at 1', 'ReportingManager', false, now());

        RAISE EXCEPTION 'FAIL  two live steps at the same position were accepted';
    EXCEPTION WHEN unique_violation THEN
        RAISE NOTICE 'PASS  two live steps cannot share a position';
    END;
END $$;

-- ---------------------------------------------------------------------------
-- 4. Retire the step, and its replacement can take the same position. This is
--    what an admin editing a used route does.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_wf uuid;
BEGIN
    SELECT id INTO v_wf FROM workflow_definitions WHERE code = 'P9V_ROUTE';

    UPDATE workflow_steps SET is_retired = true
    WHERE workflow_definition_id = v_wf AND sequence = 1;

    INSERT INTO workflow_steps
        (id, workflow_definition_id, sequence, name, approver_kind,
         allow_self_approval, created_at_utc)
    VALUES (gen_random_uuid(), v_wf, 1, 'Replacement first step', 'ReportingManager', false, now());

    RAISE NOTICE 'PASS  a retired step does not block its replacement at the same position';
END $$;

-- ---------------------------------------------------------------------------
-- 5. ...and a route can be edited more than once: several retired steps may sit at
--    the same position, still with only one live one.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_wf   uuid;
    v_live int;
    v_all  int;
BEGIN
    SELECT id INTO v_wf FROM workflow_definitions WHERE code = 'P9V_ROUTE';

    UPDATE workflow_steps SET is_retired = true
    WHERE workflow_definition_id = v_wf AND sequence = 1 AND NOT is_retired;

    INSERT INTO workflow_steps
        (id, workflow_definition_id, sequence, name, approver_kind,
         allow_self_approval, created_at_utc)
    VALUES (gen_random_uuid(), v_wf, 1, 'Third version of step 1', 'ReportingManager', false, now());

    SELECT count(*) FILTER (WHERE NOT is_retired), count(*) INTO v_live, v_all
    FROM workflow_steps WHERE workflow_definition_id = v_wf AND sequence = 1;

    IF v_live <> 1 OR v_all <> 3 THEN
        RAISE EXCEPTION 'FAIL  expected 1 live and 3 total steps at position 1, found % and %', v_live, v_all;
    END IF;

    RAISE NOTICE 'PASS  a route edited twice keeps both old versions and one live step';
END $$;

-- ---------------------------------------------------------------------------
-- 6. Approval tasks still protect the step they point at. This is WHY steps are
--    retired: deleting one that approvals used must stay impossible.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_rule "char";
BEGIN
    SELECT confdeltype INTO v_rule
    FROM pg_constraint
    WHERE conname = 'fk_approval_tasks_workflow_steps_workflow_step_id';

    IF v_rule IS DISTINCT FROM 'r' THEN
        RAISE EXCEPTION 'FAIL  approval_tasks -> workflow_steps should be ON DELETE RESTRICT (found %)', v_rule;
    END IF;

    RAISE NOTICE 'PASS  a step that approvals point at cannot be deleted';
END $$;

-- ---------------------------------------------------------------------------
-- 7-9. Reference numbers per form CODE.
--
--    The statement below is the one SubmissionService.NextSequenceAsync runs, with
--    its two parameters written in. Before Phase 9 each form row counted on its own,
--    so the same code in two modules produced FORMCODE-2026-000001 twice and the
--    second submit failed on the unique reference number.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_a      uuid;
    v_b      uuid;
    v_other  uuid;
    v_year   int := 2099;
    v_got    int[] := '{}';
    v_next   int;
    v_form   uuid;
BEGIN
    SELECT id INTO v_a FROM form_definitions WHERE code = 'P9V_FORM' AND name = 'Older copy';
    SELECT id INTO v_b FROM form_definitions WHERE code = 'P9V_FORM' AND name = 'Newer copy';
    SELECT id INTO v_other FROM form_definitions WHERE code = 'P9V_OTHER';

    -- Alternate between the two copies: A, B, B, A, B.
    FOREACH v_form IN ARRAY ARRAY[v_a, v_b, v_b, v_a, v_b] LOOP
        WITH me AS (SELECT code FROM form_definitions WHERE id = v_form),
        canonical AS (SELECT f.id FROM form_definitions f, me WHERE f.code = me.code
                      ORDER BY f.created_at_utc, f.id LIMIT 1),
        peers AS (SELECT COALESCE(MAX(c.last_value), 0) AS top
                    FROM submission_counters c JOIN form_definitions f ON f.id = c.form_id, me
                   WHERE f.code = me.code AND c."year" = v_year)
        INSERT INTO submission_counters (form_id, "year", last_value)
        SELECT canonical.id, v_year, peers.top + 1 FROM canonical, peers
        ON CONFLICT (form_id, "year")
        DO UPDATE SET last_value = GREATEST(submission_counters.last_value, (SELECT top FROM peers)) + 1
        RETURNING last_value INTO v_next;

        v_got := v_got || v_next;
    END LOOP;

    IF v_got <> ARRAY[1, 2, 3, 4, 5] THEN
        RAISE EXCEPTION 'FAIL  one code in two modules should count 1..5, got %', v_got;
    END IF;

    RAISE NOTICE 'PASS  the same form code in two modules shares one sequence: %', v_got;

    -- 8. A counter row left behind by the OLD statement on the newer copy (it had
    --    counted to 2 on its own) must not drag the number backwards.
    INSERT INTO submission_counters (form_id, "year", last_value) VALUES (v_b, v_year, 2);

    WITH me AS (SELECT code FROM form_definitions WHERE id = v_b),
    canonical AS (SELECT f.id FROM form_definitions f, me WHERE f.code = me.code
                  ORDER BY f.created_at_utc, f.id LIMIT 1),
    peers AS (SELECT COALESCE(MAX(c.last_value), 0) AS top
                FROM submission_counters c JOIN form_definitions f ON f.id = c.form_id, me
               WHERE f.code = me.code AND c."year" = v_year)
    INSERT INTO submission_counters (form_id, "year", last_value)
    SELECT canonical.id, v_year, peers.top + 1 FROM canonical, peers
    ON CONFLICT (form_id, "year")
    DO UPDATE SET last_value = GREATEST(submission_counters.last_value, (SELECT top FROM peers)) + 1
    RETURNING last_value INTO v_next;

    IF v_next <> 6 THEN
        RAISE EXCEPTION 'FAIL  after an old per-row counter the next number should be 6, got %', v_next;
    END IF;

    RAISE NOTICE 'PASS  a counter left by the old statement does not cause a repeat (next is %)', v_next;

    -- 9. A different code, or a different year, starts at 1 as before.
    WITH me AS (SELECT code FROM form_definitions WHERE id = v_other),
    canonical AS (SELECT f.id FROM form_definitions f, me WHERE f.code = me.code
                  ORDER BY f.created_at_utc, f.id LIMIT 1),
    peers AS (SELECT COALESCE(MAX(c.last_value), 0) AS top
                FROM submission_counters c JOIN form_definitions f ON f.id = c.form_id, me
               WHERE f.code = me.code AND c."year" = v_year)
    INSERT INTO submission_counters (form_id, "year", last_value)
    SELECT canonical.id, v_year, peers.top + 1 FROM canonical, peers
    ON CONFLICT (form_id, "year")
    DO UPDATE SET last_value = GREATEST(submission_counters.last_value, (SELECT top FROM peers)) + 1
    RETURNING last_value INTO v_next;

    IF v_next <> 1 THEN
        RAISE EXCEPTION 'FAIL  a different form code should start at 1, got %', v_next;
    END IF;

    WITH me AS (SELECT code FROM form_definitions WHERE id = v_a),
    canonical AS (SELECT f.id FROM form_definitions f, me WHERE f.code = me.code
                  ORDER BY f.created_at_utc, f.id LIMIT 1),
    peers AS (SELECT COALESCE(MAX(c.last_value), 0) AS top
                FROM submission_counters c JOIN form_definitions f ON f.id = c.form_id, me
               WHERE f.code = me.code AND c."year" = v_year + 1)
    INSERT INTO submission_counters (form_id, "year", last_value)
    SELECT canonical.id, v_year + 1, peers.top + 1 FROM canonical, peers
    ON CONFLICT (form_id, "year")
    DO UPDATE SET last_value = GREATEST(submission_counters.last_value, (SELECT top FROM peers)) + 1
    RETURNING last_value INTO v_next;

    IF v_next <> 1 THEN
        RAISE EXCEPTION 'FAIL  a new year should start at 1, got %', v_next;
    END IF;

    RAISE NOTICE 'PASS  a different form code, and a new year, each start at 1';
END $$;

-- ---------------------------------------------------------------------------
-- Cleanup.
-- ---------------------------------------------------------------------------
DELETE FROM submission_counters WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P9V%');
DELETE FROM workflow_steps WHERE workflow_definition_id IN
    (SELECT id FROM workflow_definitions WHERE code LIKE 'P9V%');
DELETE FROM workflow_definitions WHERE code LIKE 'P9V%';
DELETE FROM form_definitions WHERE code LIKE 'P9V%';
DELETE FROM modules WHERE code LIKE 'P9V%';

\echo 'Phase 9 schema verification complete.'
