-- ---------------------------------------------------------------------------
-- Phase 8 schema verification. Re-runnable: cleans up before and after.
--
-- Every assertion here is about something the DATABASE guarantees, not something
-- the application happens to do. The application is checked separately, by the
-- smoke checks; this file answers "and if a bug in the service tried anyway?".
--
-- Run it against a database that already has the Phase 8 migration applied:
--     psql -h localhost -U <app user> -d <database> -f db/phase8_verify.sql
-- ---------------------------------------------------------------------------

\set ON_ERROR_STOP on
\timing off

-- Cleanup, children first. The foreign keys are RESTRICT on purpose, so the order
-- matters — and children are found BY their parent rather than by their own
-- naming, because a step's name is whatever the admin typed.
DELETE FROM approval_tasks WHERE workflow_definition_id IN
    (SELECT id FROM workflow_definitions WHERE code LIKE 'P8%');
DELETE FROM form_submissions WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P8%');
DELETE FROM submission_counters WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P8%');
DELETE FROM form_snapshots WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P8%');
DELETE FROM workflow_steps WHERE workflow_definition_id IN
    (SELECT id FROM workflow_definitions WHERE code LIKE 'P8%');
DELETE FROM workflow_definitions WHERE code LIKE 'P8%';
DELETE FROM form_definitions WHERE code LIKE 'P8%';
DELETE FROM modules WHERE code LIKE 'P8%';
DELETE FROM app_users WHERE user_name LIKE 'p8.%';

-- ---------------------------------------------------------------------------
-- Fixture: a module, two forms, a user, and one route with two steps.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_module uuid := gen_random_uuid();
    v_form   uuid := gen_random_uuid();
    v_form2  uuid := gen_random_uuid();
    v_user   uuid := gen_random_uuid();
    v_wf     uuid := gen_random_uuid();
BEGIN
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_module, 'P8_MODULE', 'Phase 8 module', 1, true, now());

    INSERT INTO form_definitions (id, module_id, code, name, status, is_active, created_at_utc)
    VALUES (v_form,  v_module, 'P8_FORM',  'Phase 8 form',  'Published', true, now()),
           (v_form2, v_module, 'P8_FORM2', 'Phase 8 form 2','Published', true, now());

    INSERT INTO app_users (id, user_name, normalized_user_name, email, normalized_email,
                           email_confirmed, password_hash, security_stamp, concurrency_stamp,
                           phone_number_confirmed, two_factor_enabled, lockout_enabled,
                           access_failed_count, full_name, is_active, must_change_password,
                           created_at_utc)
    VALUES (v_user, 'p8.tester', 'P8.TESTER', 'p8@test.local', 'P8@TEST.LOCAL',
            true, 'x', 'x', 'x', false, false, true, 0, 'P8 Tester', true, false, now());

    INSERT INTO workflow_definitions
        (id, form_id, code, name, status, is_active, created_at_utc, is_deleted)
    VALUES (v_wf, v_form, 'P8_ROUTE', 'Phase 8 route', 'Published', true, now(), false);

    INSERT INTO workflow_steps
        (id, workflow_definition_id, sequence, name, approver_kind,
         allow_self_approval, created_at_utc)
    VALUES (gen_random_uuid(), v_wf, 1, 'Safety review',   'Role', false, now()),
           (gen_random_uuid(), v_wf, 2, 'Plant head sign', 'Role', false, now());
END $$;

-- ---------------------------------------------------------------------------
-- 1. One route per form. The database refuses the second, not a service check.
--
--    This is the assertion that matters most on this table. A form with two
--    published routes has no defined behaviour at hand-in time, and a duplicate
--    created by a second code path would only surface when somebody filed a
--    report.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form uuid;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P8_FORM';

    BEGIN
        INSERT INTO workflow_definitions
            (id, form_id, code, name, status, is_active, created_at_utc, is_deleted)
        VALUES (gen_random_uuid(), v_form, 'P8_ROUTE_DUP', 'Second route',
                'Draft', true, now(), false);

        RAISE EXCEPTION 'FAIL  a second route was accepted for the same form';
    EXCEPTION WHEN unique_violation THEN
        RAISE NOTICE 'PASS  a form cannot have two routes';
    END;
END $$;

-- ---------------------------------------------------------------------------
-- 2. ...unless the first is soft-deleted. The index is filtered for exactly this.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form uuid;
    v_new  uuid := gen_random_uuid();
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P8_FORM2';

    INSERT INTO workflow_definitions
        (id, form_id, code, name, status, is_active, created_at_utc, is_deleted)
    VALUES (gen_random_uuid(), v_form, 'P8_GONE', 'Retired route',
            'Draft', true, now(), true);

    INSERT INTO workflow_definitions
        (id, form_id, code, name, status, is_active, created_at_utc, is_deleted)
    VALUES (v_new, v_form, 'P8_FRESH', 'Replacement route',
            'Draft', true, now(), false);

    RAISE NOTICE 'PASS  a deleted route does not block configuring a new one';
END $$;

-- ---------------------------------------------------------------------------
-- 3. Two steps cannot share a position.
--
--    Steps run strictly one after another in Phase 8, so two at the same position
--    have no defined order. Refused here rather than resolved arbitrarily — and
--    THIS is the index that gets relaxed, deliberately, when parallel approval
--    arrives.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_wf uuid;
BEGIN
    SELECT id INTO v_wf FROM workflow_definitions WHERE code = 'P8_ROUTE';

    BEGIN
        INSERT INTO workflow_steps
            (id, workflow_definition_id, sequence, name, approver_kind,
             allow_self_approval, created_at_utc)
        VALUES (gen_random_uuid(), v_wf, 1, 'Another step at 1', 'Role', false, now());

        RAISE EXCEPTION 'FAIL  two steps at the same position were accepted';
    EXCEPTION WHEN unique_violation THEN
        RAISE NOTICE 'PASS  two steps cannot share a position';
    END;
END $$;

-- ---------------------------------------------------------------------------
-- 4. A step's condition really is jsonb, and PostgreSQL can query inside it.
--
--    Same justification as answers_json in Phase 7: if the column were text, the
--    containment operator below would not exist, and "which routes depend on the
--    risk score" would be a LIKE over a string.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_wf   uuid;
    v_id   uuid := gen_random_uuid();
    v_type text;
    v_hits integer;
BEGIN
    SELECT id INTO v_wf FROM workflow_definitions WHERE code = 'P8_ROUTE';

    INSERT INTO workflow_steps
        (id, workflow_definition_id, sequence, name, approver_kind,
         allow_self_approval, condition_json, created_at_utc)
    VALUES (v_id, v_wf, 3, 'Conditional step', 'Role', false,
            '{"all":[{"condition":{"field":"riskScore","operator":"greaterThan","value":"15"}}]}',
            now());

    SELECT data_type INTO v_type
    FROM information_schema.columns
    WHERE table_name = 'workflow_steps' AND column_name = 'condition_json';

    IF v_type <> 'jsonb' THEN
        RAISE EXCEPTION 'FAIL  condition_json is % rather than jsonb', v_type;
    END IF;

    SELECT count(*) INTO v_hits
    FROM workflow_steps
    WHERE condition_json -> 'all' -> 0 -> 'condition' ->> 'field' = 'riskScore';

    IF v_hits <> 1 THEN
        RAISE EXCEPTION 'FAIL  expected 1 step routing on riskScore, found %', v_hits;
    END IF;

    RAISE NOTICE 'PASS  a step condition is queryable jsonb';
END $$;

-- ---------------------------------------------------------------------------
-- 5. There is NO is_overdue column, and that is the design.
--
--    Overdue is computed from due_at_utc whenever a task is read. A stored flag
--    written by a nightly job is wrong all day, and silently wrong for ever if
--    the job stops. If somebody adds the column in a later phase, this fails and
--    asks them to justify it.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_found integer;
BEGIN
    SELECT count(*) INTO v_found
    FROM information_schema.columns
    WHERE table_name = 'approval_tasks' AND column_name = 'is_overdue';

    IF v_found <> 0 THEN
        RAISE EXCEPTION 'FAIL  approval_tasks has an is_overdue column; overdue must be computed';
    END IF;

    RAISE NOTICE 'PASS  overdue is computed, not stored';
END $$;

-- ---------------------------------------------------------------------------
-- 6. The inbox indexes exist. Without them, every approver's page load is a
--    sequential scan of every approval ever taken.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_missing text;
BEGIN
    SELECT string_agg(expected, ', ')
    INTO v_missing
    FROM (VALUES
            ('ix_approval_tasks_inbox_user'),
            ('ix_approval_tasks_inbox_role'),
            ('ix_approval_tasks_submission'),
            ('ix_workflow_steps_sequence'),
            ('ix_workflow_definitions_form'),
            ('ix_workflow_definitions_code')
         ) AS t(expected)
    WHERE NOT EXISTS (
        SELECT 1 FROM pg_indexes
        WHERE schemaname = 'public' AND indexname = t.expected
    );

    IF v_missing IS NOT NULL THEN
        RAISE EXCEPTION 'FAIL  missing indexes: %', v_missing;
    END IF;

    RAISE NOTICE 'PASS  every Phase 8 index is present';
END $$;

-- ---------------------------------------------------------------------------
-- 7. A route that has produced approvals cannot be deleted out from under them.
--
--    RESTRICT, not CASCADE. Losing the approvals would lose the audit trail, and
--    an approval trail that can disappear is worth nothing in an audit.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form uuid;
    v_wf   uuid;
    v_step uuid;
    v_user uuid;
    v_sub  uuid := gen_random_uuid();
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P8_FORM';
    SELECT id INTO v_wf   FROM workflow_definitions WHERE code = 'P8_ROUTE';
    SELECT id INTO v_user FROM app_users WHERE user_name = 'p8.tester';
    SELECT id INTO v_step FROM workflow_steps
        WHERE workflow_definition_id = v_wf AND sequence = 1;

    INSERT INTO form_submissions
        (id, form_id, module_id, status, answers_json, calculated_json,
         submitted_by, title, created_at_utc, is_deleted)
    SELECT v_sub, v_form, module_id, 'UnderReview', '{}'::jsonb, '{}'::jsonb,
           v_user, 'P8 fixture', now(), false
    FROM form_definitions WHERE id = v_form;

    INSERT INTO approval_tasks
        (id, submission_id, workflow_step_id, workflow_definition_id, round, sequence,
         step_name, status, approver_kind, is_unassigned, created_at_utc, is_deleted)
    VALUES (gen_random_uuid(), v_sub, v_step, v_wf, 1, 1,
            'Safety review', 'Pending', 'Role', false, now(), false);

    BEGIN
        DELETE FROM workflow_steps WHERE id = v_step;
        RAISE EXCEPTION 'FAIL  a step with approvals against it was deleted';
    EXCEPTION WHEN foreign_key_violation THEN
        RAISE NOTICE 'PASS  a used step cannot be deleted';
    END;
END $$;

-- ---------------------------------------------------------------------------
-- 8. Deleting the SUBMISSION does take its approvals with it.
--
--    The opposite rule from the one above, and deliberately so: the tasks belong
--    to the submission. Leaving them behind would mean orphan rows in every
--    approver's inbox pointing at a record that no longer exists.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_sub  uuid;
    v_left integer;
BEGIN
    SELECT id INTO v_sub FROM form_submissions WHERE title = 'P8 fixture';

    DELETE FROM form_submissions WHERE id = v_sub;

    SELECT count(*) INTO v_left FROM approval_tasks WHERE submission_id = v_sub;

    IF v_left <> 0 THEN
        RAISE EXCEPTION 'FAIL  % approval(s) outlived their submission', v_left;
    END IF;

    RAISE NOTICE 'PASS  approvals are removed with their submission';
END $$;

-- ---------------------------------------------------------------------------
-- 9. Rounds and sequences hold a full send-back history on one submission.
--
--    Round 1 rejected at step 1, round 2 approved through both. Both rounds live
--    side by side, which is the whole reason the round column exists.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form  uuid;
    v_wf    uuid;
    v_s1    uuid;
    v_s2    uuid;
    v_user  uuid;
    v_sub   uuid := gen_random_uuid();
    v_r1    integer;
    v_r2    integer;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P8_FORM';
    SELECT id INTO v_wf   FROM workflow_definitions WHERE code = 'P8_ROUTE';
    SELECT id INTO v_user FROM app_users WHERE user_name = 'p8.tester';
    SELECT id INTO v_s1 FROM workflow_steps WHERE workflow_definition_id = v_wf AND sequence = 1;
    SELECT id INTO v_s2 FROM workflow_steps WHERE workflow_definition_id = v_wf AND sequence = 2;

    INSERT INTO form_submissions
        (id, form_id, module_id, status, answers_json, calculated_json,
         submitted_by, title, created_at_utc, is_deleted)
    SELECT v_sub, v_form, module_id, 'Approved', '{}'::jsonb, '{}'::jsonb,
           v_user, 'P8 two rounds', now(), false
    FROM form_definitions WHERE id = v_form;

    INSERT INTO approval_tasks
        (id, submission_id, workflow_step_id, workflow_definition_id, round, sequence,
         step_name, status, approver_kind, is_unassigned, created_at_utc, is_deleted)
    VALUES
        (gen_random_uuid(), v_sub, v_s1, v_wf, 1, 1, 'Safety review',   'Rejected',  'Role', false, now(), false),
        (gen_random_uuid(), v_sub, v_s2, v_wf, 1, 2, 'Plant head sign', 'Cancelled', 'Role', false, now(), false),
        (gen_random_uuid(), v_sub, v_s1, v_wf, 2, 1, 'Safety review',   'Approved',  'Role', false, now(), false),
        (gen_random_uuid(), v_sub, v_s2, v_wf, 2, 2, 'Plant head sign', 'Approved',  'Role', false, now(), false);

    SELECT count(*) INTO v_r1 FROM approval_tasks WHERE submission_id = v_sub AND round = 1;
    SELECT count(*) INTO v_r2 FROM approval_tasks WHERE submission_id = v_sub AND round = 2;

    IF v_r1 <> 2 OR v_r2 <> 2 THEN
        RAISE EXCEPTION 'FAIL  expected 2 tasks in each round, found % and %', v_r1, v_r2;
    END IF;

    RAISE NOTICE 'PASS  a send-back and a retry live side by side as rounds';
END $$;

-- ---------------------------------------------------------------------------
-- 10. Table count floor. A floor, not an exact count — Phase 6 asserted "exactly
--     16" and Phase 7 broke it the moment it added a table.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_tables integer;
BEGIN
    SELECT count(*) INTO v_tables
    FROM information_schema.tables
    WHERE table_schema = 'public' AND table_type = 'BASE TABLE';

    IF v_tables < 25 THEN
        RAISE EXCEPTION 'expected at least 25 tables, found %', v_tables;
    END IF;

    RAISE NOTICE 'PASS  % tables present', v_tables;
END $$;

-- ---------------------------------------------------------------------------
-- Cleanup.
-- ---------------------------------------------------------------------------
DELETE FROM approval_tasks WHERE workflow_definition_id IN
    (SELECT id FROM workflow_definitions WHERE code LIKE 'P8%');
DELETE FROM form_submissions WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P8%');
DELETE FROM submission_counters WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P8%');
DELETE FROM form_snapshots WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P8%');
DELETE FROM workflow_steps WHERE workflow_definition_id IN
    (SELECT id FROM workflow_definitions WHERE code LIKE 'P8%');
DELETE FROM workflow_definitions WHERE code LIKE 'P8%';
DELETE FROM form_definitions WHERE code LIKE 'P8%';
DELETE FROM modules WHERE code LIKE 'P8%';
DELETE FROM app_users WHERE user_name LIKE 'p8.%';

\echo 'Phase 8 schema verification complete.'
