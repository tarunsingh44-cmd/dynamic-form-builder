-- ---------------------------------------------------------------------------
-- Phase 5 schema verification. Re-runnable: cleans up before and after.
--
-- Everything here is about ONE decision: a table column is a row in form_fields
-- whose parent is the table. These assertions are what make that decision safe.
-- ---------------------------------------------------------------------------

\set ON_ERROR_STOP on
\timing off

DELETE FROM form_definitions WHERE code LIKE 'P5%';
DELETE FROM modules          WHERE code LIKE 'P5%';
DELETE FROM masters          WHERE code LIKE 'P5%';

DO $$
DECLARE
    v_module uuid := gen_random_uuid();
    v_form   uuid := gen_random_uuid();
    v_master uuid := gen_random_uuid();
BEGIN
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_module, 'P5_MODULE', 'Phase 5 module', 1, true, now());

    INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
    VALUES (v_form, v_module, 'P5_FORM', 'Phase 5 form', now());

    INSERT INTO masters (id, code, name, is_active, created_at_utc)
    VALUES (v_master, 'P5_MATERIAL', 'Phase 5 material', true, now());

    INSERT INTO master_items (id, master_id, code, label, display_order, is_active, created_at_utc)
    VALUES (gen_random_uuid(), v_master, 'CEMENT', 'Cement', 1, true, now()),
           (gen_random_uuid(), v_master, 'SAND', 'Sand', 2, true, now()),
           (gen_random_uuid(), v_master, 'OLD', 'Discontinued', 3, false, now());
END $$;

-- ---------------------------------------------------------------------------
-- 1. A field belongs to a row OR to a table, never to both and never to
--    neither. Enforced in the database, because a field with two parents would
--    render twice and submit once and nothing in code would notice.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form     uuid;
    v_section  uuid := gen_random_uuid();
    v_row      uuid := gen_random_uuid();
    v_table    uuid := gen_random_uuid();
    v_both     boolean := false;
    v_neither  boolean := false;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P5_FORM';

    INSERT INTO form_sections (id, form_definition_id, code, title, display_order, created_at_utc)
    VALUES (v_section, v_form, 'MATERIALS', 'Materials', 1, now());

    INSERT INTO form_rows (id, form_section_id, display_order, created_at_utc)
    VALUES (v_row, v_section, 1, now());

    INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type, field_name,
                             label, column_span, display_order, table_config_json, created_at_utc)
    VALUES (v_table, v_form, v_row, 'Table', 'lineItems', 'Line items', 12, 0,
            '{"minRows":1,"allowAddRows":true,"allowDeleteRows":true}'::jsonb, now());

    BEGIN
        INSERT INTO form_fields (id, form_definition_id, form_row_id, parent_field_id,
                                 component_type, field_name, label, column_span,
                                 display_order, created_at_utc)
        VALUES (gen_random_uuid(), v_form, v_row, v_table, 'Textbox', 'twoParents',
                'Two parents', 12, 0, now());
    EXCEPTION WHEN check_violation THEN
        v_both := true;
    END;

    BEGIN
        INSERT INTO form_fields (id, form_definition_id, component_type, field_name,
                                 label, column_span, display_order, created_at_utc)
        VALUES (gen_random_uuid(), v_form, 'Textbox', 'noParent', 'No parent', 12, 0, now());
    EXCEPTION WHEN check_violation THEN
        v_neither := true;
    END;

    IF NOT (v_both AND v_neither) THEN
        RAISE EXCEPTION 'FAIL: a field must have exactly one parent (both=%, neither=%)',
            v_both, v_neither;
    END IF;

    RAISE NOTICE 'PASS: a field belongs to a row or to a table, never both or neither';
END $$;

-- ---------------------------------------------------------------------------
-- 2. A column name shares the form-wide unique index with every other field.
--    A column and a top-level field colliding would be the same silent
--    overwrite the index has always existed to prevent.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form     uuid;
    v_table    uuid;
    v_row      uuid;
    v_rejected boolean := false;
BEGIN
    SELECT id INTO v_form  FROM form_definitions WHERE code = 'P5_FORM';
    SELECT id INTO v_table FROM form_fields WHERE field_name = 'lineItems';
    SELECT id INTO v_row   FROM form_rows LIMIT 1;

    INSERT INTO form_fields (id, form_definition_id, parent_field_id, component_type,
                             field_name, label, column_span, display_order,
                             table_config_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, v_table, 'Dropdown', 'material', 'Material', 4, 0,
            '{"showTotal":false}'::jsonb, now());

    BEGIN
        INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type,
                                 field_name, label, column_span, display_order, created_at_utc)
        VALUES (gen_random_uuid(), v_form, v_row, 'Textbox', 'material',
                'A top-level field with a column''s name', 6, 1, now());
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'FAIL: a top-level field was allowed to reuse a column name';
    END IF;

    RAISE NOTICE 'PASS: column names share the form-wide unique index';
END $$;

-- ---------------------------------------------------------------------------
-- 3. Deleting a table takes its columns with it, and deleting the FORM takes
--    the whole lot — the replace-whole-structure save depends on both.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form      uuid;
    v_table     uuid;
    v_before    integer;
    v_after     integer;
BEGIN
    SELECT id INTO v_form  FROM form_definitions WHERE code = 'P5_FORM';
    SELECT id INTO v_table FROM form_fields WHERE field_name = 'lineItems';

    INSERT INTO form_fields (id, form_definition_id, parent_field_id, component_type,
                             field_name, label, column_span, display_order,
                             table_config_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, v_table, 'Decimal', 'quantity', 'Quantity', 4, 1,
            '{"showTotal":true}'::jsonb, now()),
           (gen_random_uuid(), v_form, v_table, 'Date', 'receivedOn', 'Received on', 4, 2,
            '{"showTotal":false}'::jsonb, now());

    SELECT count(*) INTO v_before FROM form_fields WHERE parent_field_id = v_table;

    IF v_before <> 3 THEN
        RAISE EXCEPTION 'FAIL: expected 3 columns before delete, found %', v_before;
    END IF;

    DELETE FROM form_fields WHERE id = v_table;

    SELECT count(*) INTO v_after FROM form_fields WHERE parent_field_id = v_table;

    IF v_after <> 0 THEN
        RAISE EXCEPTION 'FAIL: % columns survived their table', v_after;
    END IF;

    RAISE NOTICE 'PASS: deleting a table cascades to its columns';
END $$;

-- ---------------------------------------------------------------------------
-- 4. Deleting the form clears tables and columns together.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form     uuid;
    v_section  uuid := gen_random_uuid();
    v_row      uuid := gen_random_uuid();
    v_table    uuid := gen_random_uuid();
    v_left     integer;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P5_FORM';

    INSERT INTO form_sections (id, form_definition_id, code, title, display_order, created_at_utc)
    VALUES (v_section, v_form, 'SECOND', 'Second', 2, now());

    INSERT INTO form_rows (id, form_section_id, display_order, created_at_utc)
    VALUES (v_row, v_section, 1, now());

    INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type, field_name,
                             label, column_span, display_order, table_config_json, created_at_utc)
    VALUES (v_table, v_form, v_row, 'Table', 'checks', 'Checks', 12, 0,
            '{"minRows":2}'::jsonb, now());

    INSERT INTO form_fields (id, form_definition_id, parent_field_id, component_type,
                             field_name, label, column_span, display_order,
                             table_config_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, v_table, 'Checkbox', 'passed', 'Passed', 3, 0,
            '{"showTotal":false}'::jsonb, now());

    DELETE FROM form_definitions WHERE id = v_form;

    SELECT count(*) INTO v_left FROM form_fields WHERE form_definition_id = v_form;

    IF v_left <> 0 THEN
        RAISE EXCEPTION 'FAIL: % fields survived their form', v_left;
    END IF;

    RAISE NOTICE 'PASS: deleting a form clears tables and their columns';
END $$;

-- ---------------------------------------------------------------------------
-- 5. The table settings bag round-trips, and reads back as what went in.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_module   uuid := gen_random_uuid();
    v_form     uuid := gen_random_uuid();
    v_section  uuid := gen_random_uuid();
    v_row      uuid := gen_random_uuid();
    v_table    uuid := gen_random_uuid();
    v_config   jsonb;
    v_total    boolean;
BEGIN
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_module, 'P5_JSON', 'Phase 5 json', 2, true, now());

    INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
    VALUES (v_form, v_module, 'P5_JSON_FORM', 'Phase 5 json form', now());

    INSERT INTO form_sections (id, form_definition_id, code, title, display_order, created_at_utc)
    VALUES (v_section, v_form, 'ONLY', 'Only', 1, now());

    INSERT INTO form_rows (id, form_section_id, display_order, created_at_utc)
    VALUES (v_row, v_section, 1, now());

    INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type, field_name,
                             label, column_span, display_order, table_config_json, created_at_utc)
    VALUES (v_table, v_form, v_row, 'Table', 'readings', 'Readings', 12, 0,
            '{"minRows":1,"maxRows":20,"allowAddRows":true,"allowDeleteRows":false,"addRowLabel":"Add reading"}'::jsonb,
            now());

    INSERT INTO form_fields (id, form_definition_id, parent_field_id, component_type,
                             field_name, label, column_span, display_order,
                             table_config_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, v_table, 'Decimal', 'litres', 'Litres', 4, 0,
            '{"showTotal":true}'::jsonb, now());

    SELECT table_config_json INTO v_config FROM form_fields WHERE id = v_table;

    IF (v_config ->> 'maxRows')::int <> 20
       OR (v_config ->> 'allowDeleteRows')::boolean <> false
       OR v_config ->> 'addRowLabel' <> 'Add reading' THEN
        RAISE EXCEPTION 'FAIL: table settings did not round-trip: %', v_config;
    END IF;

    SELECT (table_config_json ->> 'showTotal')::boolean INTO v_total
    FROM form_fields WHERE field_name = 'litres';

    IF NOT v_total THEN
        RAISE EXCEPTION 'FAIL: the column total flag did not round-trip';
    END IF;

    RAISE NOTICE 'PASS: table and column settings round-trip through JSONB';
END $$;

-- ---------------------------------------------------------------------------
-- 6. A table's columns resolve their master options in the same single query a
--    top-level dropdown does — the read path treats them identically.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form     uuid;
    v_table    uuid;
    v_section  uuid := gen_random_uuid();
    v_row      uuid := gen_random_uuid();
    v_offered  integer;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P5_JSON_FORM';

    INSERT INTO form_sections (id, form_definition_id, code, title, display_order, created_at_utc)
    VALUES (v_section, v_form, 'SOURCED', 'Sourced', 2, now());

    INSERT INTO form_rows (id, form_section_id, display_order, created_at_utc)
    VALUES (v_row, v_section, 1, now());

    v_table := gen_random_uuid();

    INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type, field_name,
                             label, column_span, display_order, table_config_json, created_at_utc)
    VALUES (v_table, v_form, v_row, 'Table', 'deliveries', 'Deliveries', 12, 0,
            '{"minRows":1}'::jsonb, now());

    INSERT INTO form_fields (id, form_definition_id, parent_field_id, component_type,
                             field_name, label, column_span, display_order, master_code,
                             table_config_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, v_table, 'Dropdown', 'deliveredMaterial',
            'Material', 4, 0, 'P5_MATERIAL', '{"showTotal":false}'::jsonb, now());

    SELECT count(*) INTO v_offered
    FROM form_fields f
    JOIN masters m      ON m.code = f.master_code AND m.is_active AND NOT m.is_deleted
    JOIN master_items i ON i.master_id = m.id AND i.is_active AND NOT i.is_deleted
    WHERE f.parent_field_id = v_table;

    IF v_offered <> 2 THEN
        RAISE EXCEPTION 'FAIL: expected 2 active options for a table column, found %', v_offered;
    END IF;

    RAISE NOTICE 'PASS: a table column resolves master options like any other field';
END $$;

-- ---------------------------------------------------------------------------
-- 7. Earlier phases intact. Still 16 tables — Phase 5 adds columns, not tables.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_tables integer;
    v_perms  integer;
BEGIN
    SELECT count(*) INTO v_tables
    FROM information_schema.tables
    WHERE table_schema = 'public' AND table_type = 'BASE TABLE';

    IF v_tables < 16 THEN
        RAISE EXCEPTION 'FAIL: expected at least 16 tables, found %', v_tables;
    END IF;

    SELECT count(DISTINCT claim_value) INTO v_perms
    FROM app_role_claims WHERE claim_type LIKE '%perm%';

    IF v_perms < 15 THEN
        RAISE EXCEPTION 'FAIL: expected the 15 seeded permissions, found %', v_perms;
    END IF;

    RAISE NOTICE 'PASS: earlier phases intact, % tables and % permissions', v_tables, v_perms;
END $$;

DELETE FROM form_definitions WHERE code LIKE 'P5%';
DELETE FROM modules          WHERE code LIKE 'P5%';
DELETE FROM masters          WHERE code LIKE 'P5%';

\echo '== all Phase 5 schema assertions passed =='
