-- ---------------------------------------------------------------------------
-- Phase 7 schema verification. Re-runnable: cleans up before and after.
--
-- Every assertion here is about something the DATABASE guarantees, not something
-- the application happens to do. The application is checked separately, by the
-- smoke checks; this file answers "and if a bug in the service tried anyway?".
-- ---------------------------------------------------------------------------

\set ON_ERROR_STOP on
\timing off

-- Cleanup, children first. The foreign keys are RESTRICT on purpose, so the
-- order matters — and the children are found BY FORM rather than by their own
-- naming, because a submission's title is whatever the person typed, not
-- something this script chose.
DELETE FROM form_submissions    WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P7%');
DELETE FROM submission_counters WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P7%');
DELETE FROM form_snapshots      WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P7%');
DELETE FROM form_definitions    WHERE code LIKE 'P7%';
DELETE FROM modules             WHERE code LIKE 'P7%';
DELETE FROM app_users           WHERE user_name LIKE 'p7.%';

DO $$
DECLARE
    v_module uuid := gen_random_uuid();
    v_form   uuid := gen_random_uuid();
    v_user   uuid := gen_random_uuid();
BEGIN
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_module, 'P7_MODULE', 'Phase 7 module', 1, true, now());

    INSERT INTO form_definitions (id, module_id, code, name, status, is_active, created_at_utc)
    VALUES (v_form, v_module, 'P7_FORM', 'Phase 7 form', 'Published', true, now());

    INSERT INTO app_users (id, user_name, normalized_user_name, email, normalized_email,
                           email_confirmed, password_hash, security_stamp, concurrency_stamp,
                           phone_number_confirmed, two_factor_enabled, lockout_enabled,
                           access_failed_count, full_name, is_active, must_change_password,
                           created_at_utc)
    VALUES (v_user, 'p7.tester', 'P7.TESTER', 'p7@test.local', 'P7@TEST.LOCAL',
            true, 'x', 'x', 'x', false, false, true, 0, 'P7 Tester', true, false,
            now());
END $$;

-- ---------------------------------------------------------------------------
-- 1. Answers really are jsonb, and PostgreSQL can query inside them.
--
--    This is the whole justification for the design. If the column were json or
--    text, the containment operator below would not exist and reporting would
--    mean a schema change per module.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form  uuid;
    v_user  uuid;
    v_id    uuid := gen_random_uuid();
    v_hits  integer;
    v_type  text;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P7_FORM';
    SELECT id INTO v_user FROM app_users WHERE user_name = 'p7.tester';

    INSERT INTO form_submissions
        (id, form_id, module_id, status, answers_json, calculated_json,
         submitted_by, title, created_at_utc, is_deleted)
    SELECT v_id, v_form, module_id, 'Submitted',
           '{"area":"PLANT_1","incidentType":"NEAR_MISS","severityScore":3,
             "capaPlan":[{"actionOwner":"P Nair","actionCost":1200.50}]}'::jsonb,
           '{"riskScore":"9"}'::jsonb,
           v_user, 'P7 jsonb probe', now(), false
    FROM form_definitions WHERE id = v_form;

    SELECT data_type INTO v_type
    FROM information_schema.columns
    WHERE table_name = 'form_submissions' AND column_name = 'answers_json';

    IF v_type <> 'jsonb' THEN
        RAISE EXCEPTION 'answers_json is %, expected jsonb', v_type;
    END IF;

    -- Containment: the query a reporting screen would actually run.
    SELECT count(*) INTO v_hits
    FROM form_submissions
    WHERE answers_json @> '{"area":"PLANT_1"}'::jsonb;

    IF v_hits <> 1 THEN
        RAISE EXCEPTION 'jsonb containment found % rows, expected 1', v_hits;
    END IF;

    -- Reaching into a nested table answer, which is the shape a repeating grid
    -- stores. A key/value answers table could not do this at all.
    SELECT count(*) INTO v_hits
    FROM form_submissions,
         jsonb_array_elements(answers_json -> 'capaPlan') AS row
    WHERE (row ->> 'actionOwner') = 'P Nair';

    IF v_hits <> 1 THEN
        RAISE EXCEPTION 'reading into a table answer found % rows, expected 1', v_hits;
    END IF;

    RAISE NOTICE 'PASS  answers are jsonb and are queryable, including inside a table answer';
END $$;

-- ---------------------------------------------------------------------------
-- 2. A reference number is unique — but any number of DRAFTS can have none.
--
--    NULLs are distinct in a unique index, which is exactly what lets the
--    application withhold a number until submit.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form     uuid;
    v_user     uuid;
    v_module   uuid;
    v_rejected boolean := false;
BEGIN
    SELECT f.id, f.module_id INTO v_form, v_module
    FROM form_definitions f WHERE f.code = 'P7_FORM';
    SELECT id INTO v_user FROM app_users WHERE user_name = 'p7.tester';

    -- Three drafts, no numbers, no complaint.
    INSERT INTO form_submissions
        (id, form_id, module_id, status, answers_json, calculated_json,
         submitted_by, title, created_at_utc, is_deleted)
    SELECT gen_random_uuid(), v_form, v_module, 'Draft', '{}'::jsonb, '{}'::jsonb,
           v_user, 'P7 draft ' || n, now(), false
    FROM generate_series(1, 3) AS n;

    INSERT INTO form_submissions
        (id, form_id, module_id, reference_number, status, answers_json, calculated_json,
         submitted_by, title, created_at_utc, is_deleted)
    VALUES (gen_random_uuid(), v_form, v_module, 'P7_FORM-2026-000001', 'Submitted',
            '{}'::jsonb, '{}'::jsonb, v_user, 'P7 first', now(), false);

    BEGIN
        INSERT INTO form_submissions
            (id, form_id, module_id, reference_number, status, answers_json, calculated_json,
             submitted_by, title, created_at_utc, is_deleted)
        VALUES (gen_random_uuid(), v_form, v_module, 'P7_FORM-2026-000001', 'Submitted',
                '{}'::jsonb, '{}'::jsonb, v_user, 'P7 duplicate', now(), false);
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'a duplicate reference number was accepted';
    END IF;

    RAISE NOTICE 'PASS  reference numbers are unique, and unnumbered drafts coexist';
END $$;

-- ---------------------------------------------------------------------------
-- 3. A soft-deleted submission releases its number.
--
--    The filtered index is what makes this true. Without WHERE is_deleted = false
--    a deleted draft would hold a number for ever.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form uuid;
    v_user uuid;
    v_mod  uuid;
BEGIN
    SELECT f.id, f.module_id INTO v_form, v_mod FROM form_definitions f WHERE f.code = 'P7_FORM';
    SELECT id INTO v_user FROM app_users WHERE user_name = 'p7.tester';

    UPDATE form_submissions
    SET is_deleted = true, deleted_at_utc = now()
    WHERE reference_number = 'P7_FORM-2026-000001';

    INSERT INTO form_submissions
        (id, form_id, module_id, reference_number, status, answers_json, calculated_json,
         submitted_by, title, created_at_utc, is_deleted)
    VALUES (gen_random_uuid(), v_form, v_mod, 'P7_FORM-2026-000001', 'Submitted',
            '{}'::jsonb, '{}'::jsonb, v_user, 'P7 reissued', now(), false);

    RAISE NOTICE 'PASS  a soft-deleted submission releases its reference number';
END $$;

-- ---------------------------------------------------------------------------
-- 4. A form with submissions cannot be deleted out from under them.
--
--    ON DELETE RESTRICT. The application soft-deletes forms so this never fires
--    in normal use; it is here for the day somebody runs a DELETE by hand.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form     uuid;
    v_rejected boolean := false;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P7_FORM';

    BEGIN
        DELETE FROM form_definitions WHERE id = v_form;
    EXCEPTION WHEN foreign_key_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'a form with submissions was deleted';
    END IF;

    RAISE NOTICE 'PASS  a form with submissions cannot be hard-deleted';
END $$;

-- ---------------------------------------------------------------------------
-- 5. Attachments and events follow their submission down; the storage key is
--    unique across the whole store.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_sub      uuid;
    v_left     integer;
    v_rejected boolean := false;
BEGIN
    SELECT id INTO v_sub FROM form_submissions WHERE title = 'P7 jsonb probe';

    INSERT INTO submission_attachments
        (id, submission_id, file_name, storage_key, content_type, size_bytes,
         content_hash, created_at_utc, is_deleted)
    VALUES (gen_random_uuid(), v_sub, 'guard.jpg', '202609/aaaaaaaa', 'image/jpeg',
            2048, repeat('a', 64), now(), false);

    BEGIN
        INSERT INTO submission_attachments
            (id, submission_id, file_name, storage_key, content_type, size_bytes,
             content_hash, created_at_utc, is_deleted)
        VALUES (gen_random_uuid(), v_sub, 'other.jpg', '202609/aaaaaaaa', 'image/jpeg',
                1024, repeat('b', 64), now(), false);
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'two attachments shared one storage key';
    END IF;

    INSERT INTO submission_events
        (id, submission_id, event_type, from_status, to_status, actor_name,
         occurred_at_utc, detail)
    VALUES (gen_random_uuid(), v_sub, 'Submitted', 'Draft', 'Submitted',
            'P7 Tester', now(), 'verification');

    DELETE FROM form_submissions WHERE id = v_sub;

    SELECT count(*) INTO v_left FROM submission_attachments WHERE submission_id = v_sub;
    IF v_left <> 0 THEN
        RAISE EXCEPTION '% attachments survived their submission', v_left;
    END IF;

    SELECT count(*) INTO v_left FROM submission_events WHERE submission_id = v_sub;
    IF v_left <> 0 THEN
        RAISE EXCEPTION '% events survived their submission', v_left;
    END IF;

    RAISE NOTICE 'PASS  storage keys are unique, and files and history cascade with the record';
END $$;

-- ---------------------------------------------------------------------------
-- 6. The counter really is atomic.
--
--    This is the statement the service runs. Called twice it must hand out 1 then
--    2 — never 1 twice, which is what SELECT MAX(...) + 1 does under concurrency.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form  uuid;
    v_first integer;
    v_next  integer;
    v_again integer;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P7_FORM';

    INSERT INTO submission_counters (form_id, year, last_value)
    VALUES (v_form, 2026, 1)
    ON CONFLICT (form_id, year)
    DO UPDATE SET last_value = submission_counters.last_value + 1
    RETURNING last_value INTO v_first;

    INSERT INTO submission_counters (form_id, year, last_value)
    VALUES (v_form, 2026, 1)
    ON CONFLICT (form_id, year)
    DO UPDATE SET last_value = submission_counters.last_value + 1
    RETURNING last_value INTO v_next;

    -- A different year is a different counter, starting again at 1.
    INSERT INTO submission_counters (form_id, year, last_value)
    VALUES (v_form, 2027, 1)
    ON CONFLICT (form_id, year)
    DO UPDATE SET last_value = submission_counters.last_value + 1
    RETURNING last_value INTO v_again;

    IF v_first <> 1 OR v_next <> 2 THEN
        RAISE EXCEPTION 'counter handed out % then %, expected 1 then 2', v_first, v_next;
    END IF;

    IF v_again <> 1 THEN
        RAISE EXCEPTION 'a new year started at %, expected 1', v_again;
    END IF;

    RAISE NOTICE 'PASS  the reference counter increments atomically, per form and per year';
END $$;

-- ---------------------------------------------------------------------------
-- 7. A snapshot is shared, not copied.
--
--    Same form, same structure hash: the second insert must be refused, which is
--    what makes a thousand submissions against an unchanged form cost one row.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form     uuid;
    v_rejected boolean := false;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P7_FORM';

    INSERT INTO form_snapshots
        (id, form_id, structure_hash, contract_json, form_code, form_name, created_at_utc)
    VALUES (gen_random_uuid(), v_form, repeat('c', 64), '{"sections":[]}'::jsonb,
            'P7_FORM', 'Phase 7 form', now());

    BEGIN
        INSERT INTO form_snapshots
            (id, form_id, structure_hash, contract_json, form_code, form_name, created_at_utc)
        VALUES (gen_random_uuid(), v_form, repeat('c', 64), '{"sections":[]}'::jsonb,
                'P7_FORM', 'Phase 7 form', now());
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'the same structure was snapshotted twice';
    END IF;

    -- A DIFFERENT structure for the same form is a new row — that is the point.
    INSERT INTO form_snapshots
        (id, form_id, structure_hash, contract_json, form_code, form_name, created_at_utc)
    VALUES (gen_random_uuid(), v_form, repeat('d', 64), '{"sections":[1]}'::jsonb,
            'P7_FORM', 'Phase 7 form', now());

    RAISE NOTICE 'PASS  one snapshot per distinct structure, shared by every submission under it';
END $$;

-- ---------------------------------------------------------------------------
-- 8. A submission cannot point at a snapshot that is then deleted.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form     uuid;
    v_mod      uuid;
    v_user     uuid;
    v_snap     uuid;
    v_rejected boolean := false;
BEGIN
    SELECT f.id, f.module_id INTO v_form, v_mod FROM form_definitions f WHERE f.code = 'P7_FORM';
    SELECT id INTO v_user FROM app_users WHERE user_name = 'p7.tester';
    SELECT id INTO v_snap FROM form_snapshots WHERE structure_hash = repeat('c', 64);

    INSERT INTO form_submissions
        (id, form_id, module_id, snapshot_id, reference_number, status,
         answers_json, calculated_json, submitted_by, title, created_at_utc, is_deleted)
    VALUES (gen_random_uuid(), v_form, v_mod, v_snap, 'P7_FORM-2026-000009', 'Submitted',
            '{}'::jsonb, '{}'::jsonb, v_user, 'P7 snapshotted', now(), false);

    BEGIN
        DELETE FROM form_snapshots WHERE id = v_snap;
    EXCEPTION WHEN foreign_key_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'a snapshot in use was deleted';
    END IF;

    RAISE NOTICE 'PASS  a snapshot in use cannot be deleted';
END $$;

-- ---------------------------------------------------------------------------
-- 9. The indexes the list screens depend on exist, by name.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_missing text;
BEGIN
    SELECT string_agg(expected, ', ') INTO v_missing
    FROM (VALUES
        ('ix_form_submissions_reference_number'),
        ('ix_form_submissions_submitted_by'),
        ('ix_form_submissions_module_status'),
        ('ix_form_submissions_form_status'),
        ('ix_form_snapshots_form_hash'),
        ('ix_submission_attachments_storage_key'),
        ('ix_submission_events_submission')
    ) AS wanted(expected)
    WHERE NOT EXISTS (
        SELECT 1 FROM pg_indexes WHERE schemaname = 'public' AND indexname = wanted.expected
    );

    IF v_missing IS NOT NULL THEN
        RAISE EXCEPTION 'missing indexes: %', v_missing;
    END IF;

    RAISE NOTICE 'PASS  every index the submission screens rely on is present';
END $$;

-- ---------------------------------------------------------------------------
-- 10. The table count moved by five and nothing was lost on the way.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_tables integer;
BEGIN
    SELECT count(*) INTO v_tables
    FROM information_schema.tables
    WHERE table_schema = 'public' AND table_type = 'BASE TABLE';

    -- A floor, not an exact count. Phase 6 asserted "exactly 16" and Phase 7
    -- broke it the moment it added a table — the assertion was measuring the
    -- wrong thing.
    IF v_tables < 22 THEN
        RAISE EXCEPTION 'expected at least 22 tables, found %', v_tables;
    END IF;

    RAISE NOTICE 'PASS  % tables present', v_tables;
END $$;

-- ---------------------------------------------------------------------------
-- Cleanup.
-- ---------------------------------------------------------------------------
DELETE FROM form_submissions    WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P7%');
DELETE FROM submission_counters WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P7%');
DELETE FROM form_snapshots      WHERE form_id IN
    (SELECT id FROM form_definitions WHERE code LIKE 'P7%');
DELETE FROM form_definitions    WHERE code LIKE 'P7%';
DELETE FROM modules             WHERE code LIKE 'P7%';
DELETE FROM app_users           WHERE user_name LIKE 'p7.%';

\echo 'Phase 7 schema verification complete.'
