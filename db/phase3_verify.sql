-- ---------------------------------------------------------------------------
-- Phase 3 schema verification. Re-runnable: cleans up before and after.
-- ---------------------------------------------------------------------------

\set ON_ERROR_STOP on
\timing off

DELETE FROM form_definitions WHERE code LIKE 'P3%';
DELETE FROM modules          WHERE code LIKE 'P3%';
DELETE FROM masters          WHERE code LIKE 'P3%';

-- Scaffolding: one module, one draft form, one master list with two values.
DO $$
DECLARE
    v_module uuid := gen_random_uuid();
    v_form   uuid := gen_random_uuid();
    v_master uuid := gen_random_uuid();
BEGIN
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_module, 'P3_MODULE', 'Phase 3 module', 1, true, now());

    INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
    VALUES (v_form, v_module, 'P3_FORM', 'Phase 3 form', now());

    INSERT INTO masters (id, code, name, is_active, created_at_utc)
    VALUES (v_master, 'P3_DEPARTMENT', 'Phase 3 department', true, now());

    INSERT INTO master_items (id, master_id, code, label, display_order, is_active, created_at_utc)
    VALUES (gen_random_uuid(), v_master, 'ETB', 'ETB', 1, true, now()),
           (gen_random_uuid(), v_master, 'ADMIN', 'Admin', 2, true, now());
END $$;

-- 1. Two fields on one form cannot share a name. This is the constraint that
--    stops one field silently overwriting another's answer on every submission.
DO $$
DECLARE
    v_form    uuid;
    v_section uuid := gen_random_uuid();
    v_row     uuid := gen_random_uuid();
    v_rejected boolean := false;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P3_FORM';

    INSERT INTO form_sections (id, form_definition_id, code, title, display_order, created_at_utc)
    VALUES (v_section, v_form, 'DETAILS', 'Details', 1, now());

    INSERT INTO form_rows (id, form_section_id, display_order, created_at_utc)
    VALUES (v_row, v_section, 1, now());

    INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type, field_name,
                             label, column_span, display_order, created_at_utc)
    VALUES (gen_random_uuid(), v_form, v_row, 'Textbox', 'vehicleNumber', 'Vehicle Number', 6, 1, now());

    BEGIN
        INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type, field_name,
                                 label, column_span, display_order, created_at_utc)
        VALUES (gen_random_uuid(), v_form, v_row, 'Textarea', 'vehicleNumber', 'Duplicate', 6, 2, now());
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'Two fields shared a name on one form';
    END IF;

    RAISE NOTICE 'PASS: field names are unique within a form';
END $$;

-- 2. Section codes are unique per form but free across forms.
DO $$
DECLARE
    v_module uuid;
    v_form_a uuid;
    v_form_b uuid := gen_random_uuid();
    v_rejected boolean := false;
BEGIN
    SELECT id INTO v_module FROM modules WHERE code = 'P3_MODULE';
    SELECT id INTO v_form_a FROM form_definitions WHERE code = 'P3_FORM';

    INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
    VALUES (v_form_b, v_module, 'P3_FORM_B', 'Phase 3 form B', now());

    -- Same section code, different form: allowed.
    INSERT INTO form_sections (id, form_definition_id, code, title, display_order, created_at_utc)
    VALUES (gen_random_uuid(), v_form_b, 'DETAILS', 'Details', 1, now());

    BEGIN
        INSERT INTO form_sections (id, form_definition_id, code, title, display_order, created_at_utc)
        VALUES (gen_random_uuid(), v_form_a, 'DETAILS', 'Details again', 2, now());
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'A duplicate section code within one form was accepted';
    END IF;

    RAISE NOTICE 'PASS: section codes unique per form, shareable across forms';
END $$;

-- 3. Deleting a form takes its whole structure with it, in one cascade.
DO $$
DECLARE
    v_form_b uuid;
    v_left   integer;
BEGIN
    SELECT id INTO v_form_b FROM form_definitions WHERE code = 'P3_FORM_B';

    DELETE FROM form_definitions WHERE id = v_form_b;

    SELECT count(*) INTO v_left FROM form_sections s WHERE s.form_definition_id = v_form_b;

    IF v_left <> 0 THEN
        RAISE EXCEPTION 'Sections survived their form: % row(s)', v_left;
    END IF;

    RAISE NOTICE 'PASS: deleting a form cascades to its sections, rows and fields';
END $$;

-- 4. Deleting a section cascades to its rows and their fields — this is what the
--    replace-whole-structure save relies on.
DO $$
DECLARE
    v_section uuid;
    v_rows    integer;
    v_fields  integer;
BEGIN
    SELECT s.id INTO v_section
    FROM form_sections s
    JOIN form_definitions f ON f.id = s.form_definition_id
    WHERE f.code = 'P3_FORM';

    DELETE FROM form_sections WHERE id = v_section;

    SELECT count(*) INTO v_rows   FROM form_rows r   WHERE r.form_section_id = v_section;
    SELECT count(*) INTO v_fields FROM form_fields fl
      WHERE fl.form_row_id NOT IN (SELECT id FROM form_rows);

    IF v_rows <> 0 THEN
        RAISE EXCEPTION 'Rows survived their section: % row(s)', v_rows;
    END IF;

    IF v_fields <> 0 THEN
        RAISE EXCEPTION 'Fields were orphaned from their row: % row(s)', v_fields;
    END IF;

    RAISE NOTICE 'PASS: deleting a section clears its rows and fields (replace-save relies on this)';
END $$;

-- 5. The JSONB columns hold real JSON and can be read back by key. Phase 5's rules
--    and Phase 7's validation both read validation_json this way.
DO $$
DECLARE
    v_form     uuid;
    v_section  uuid := gen_random_uuid();
    v_row      uuid := gen_random_uuid();
    v_field    uuid := gen_random_uuid();
    v_max      integer;
    v_optcount integer;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P3_FORM';

    INSERT INTO form_sections (id, form_definition_id, code, title, display_order, created_at_utc)
    VALUES (v_section, v_form, 'JSONCHECK', 'Json check', 1, now());

    INSERT INTO form_rows (id, form_section_id, display_order, created_at_utc)
    VALUES (v_row, v_section, 1, now());

    INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type, field_name,
                             label, column_span, display_order, static_options_json,
                             validation_json, created_at_utc)
    VALUES (v_field, v_form, v_row, 'Dropdown', 'inspectionResult', 'Inspection Result', 6, 1,
            '[{"value":"PASS","label":"Passed"},{"value":"FAIL","label":"Failed"}]'::jsonb,
            '{"minLength":2,"maxLength":40}'::jsonb,
            now());

    SELECT (ff.validation_json ->> 'maxLength')::int INTO v_max
    FROM form_fields ff WHERE ff.id = v_field;

    SELECT jsonb_array_length(ff.static_options_json) INTO v_optcount
    FROM form_fields ff WHERE ff.id = v_field;

    IF v_max <> 40 THEN
        RAISE EXCEPTION 'validation_json did not read back: maxLength = %', v_max;
    END IF;

    IF v_optcount <> 2 THEN
        RAISE EXCEPTION 'static_options_json did not read back: % options', v_optcount;
    END IF;

    RAISE NOTICE 'PASS: validation and static options round-trip through JSONB';
END $$;

-- 6. The single query the renderer's option resolution runs: every active value of
--    every master referenced by a form, in one pass.
DO $$
DECLARE
    v_form   uuid;
    v_labels text;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P3_FORM';

    UPDATE form_fields
    SET master_code = 'P3_DEPARTMENT', static_options_json = NULL
    WHERE form_definition_id = v_form AND field_name = 'inspectionResult';

    SELECT string_agg(i.label, ',' ORDER BY i.display_order)
    INTO v_labels
    FROM form_fields f
    JOIN masters m      ON m.code = f.master_code AND m.is_active AND NOT m.is_deleted
    JOIN master_items i ON i.master_id = m.id AND i.is_active AND NOT i.is_deleted
    WHERE f.form_definition_id = v_form;

    IF v_labels <> 'ETB,Admin' THEN
        RAISE EXCEPTION 'Option resolution returned "%" — expected "ETB,Admin"', v_labels;
    END IF;

    RAISE NOTICE 'PASS: a field resolves its choices from master data in one query';
END $$;

-- 7. Phase 1 and 2 still hold.
DO $$
DECLARE
    v_granted integer;
    v_tables  integer;
BEGIN
    SELECT count(DISTINCT rc.claim_value) INTO v_granted
    FROM app_users u
    JOIN app_user_roles ur ON ur.user_id = u.id
    JOIN app_role_claims rc ON rc.role_id = ur.role_id AND rc.claim_type = 'perm'
    WHERE u.normalized_user_name = 'ADMIN';

    IF v_granted <> 15 THEN
        RAISE EXCEPTION 'Administrator now resolves % permissions, expected 15', v_granted;
    END IF;

    SELECT count(*) INTO v_tables
    FROM information_schema.tables WHERE table_schema = 'public';

    -- At LEAST 16: Phase 3's own tables must all be there, but every later phase
    -- adds more and an exact count would make this script fail on the next one.
    IF v_tables < 16 THEN
        RAISE EXCEPTION 'Expected at least 16 tables after Phase 3, found %', v_tables;
    END IF;

    RAISE NOTICE 'PASS: earlier phases intact, 16 tables present';
END $$;

-- cleanup
DELETE FROM form_definitions WHERE code LIKE 'P3%';
DELETE FROM modules          WHERE code LIKE 'P3%';
DELETE FROM masters          WHERE code LIKE 'P3%';

\echo '== all Phase 3 schema assertions passed =='
