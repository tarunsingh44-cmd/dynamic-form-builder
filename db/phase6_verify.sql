-- ---------------------------------------------------------------------------
-- Phase 6 schema verification. Re-runnable: cleans up before and after.
-- ---------------------------------------------------------------------------

\set ON_ERROR_STOP on
\timing off

DELETE FROM form_definitions WHERE code LIKE 'P6%';
DELETE FROM modules          WHERE code LIKE 'P6%';

DO $$
DECLARE
    v_module uuid := gen_random_uuid();
    v_form   uuid := gen_random_uuid();
BEGIN
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_module, 'P6_MODULE', 'Phase 6 module', 1, true, now());

    INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
    VALUES (v_form, v_module, 'P6_FORM', 'Phase 6 form', now());
END $$;

-- ---------------------------------------------------------------------------
-- 1. A rule code is unique per form, and shareable across forms — same rule as
--    a section code, for the same reason: a later phase refers to one by code.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form     uuid;
    v_module2  uuid := gen_random_uuid();
    v_form2    uuid := gen_random_uuid();
    v_rejected boolean := false;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P6_FORM';

    INSERT INTO form_rules (id, form_definition_id, code, name, priority, is_active,
                            condition_json, actions_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, 'SHOW_ACCIDENT', 'Show accident details', 0, true,
            '{"condition":{"field":"hasAccident","operator":"Equals","value":"YES"}}'::jsonb,
            '[{"kind":"Field","target":"accidentDate","action":"Show"}]'::jsonb, now());

    BEGIN
        INSERT INTO form_rules (id, form_definition_id, code, name, priority, is_active,
                                condition_json, actions_json, created_at_utc)
        VALUES (gen_random_uuid(), v_form, 'SHOW_ACCIDENT', 'A duplicate', 1, true,
                '{}'::jsonb, '[]'::jsonb, now());
    EXCEPTION WHEN unique_violation THEN
        v_rejected := true;
    END;

    IF NOT v_rejected THEN
        RAISE EXCEPTION 'FAIL: two rules on one form were allowed to share a code';
    END IF;

    -- The same code on a different form is fine.
    INSERT INTO modules (id, code, name, display_order, is_active, created_at_utc)
    VALUES (v_module2, 'P6_MODULE_2', 'Phase 6 second', 2, true, now());

    INSERT INTO form_definitions (id, module_id, code, name, created_at_utc)
    VALUES (v_form2, v_module2, 'P6_FORM_2', 'Phase 6 second form', now());

    INSERT INTO form_rules (id, form_definition_id, code, name, priority, is_active,
                            condition_json, actions_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form2, 'SHOW_ACCIDENT', 'Same code, other form', 0, true,
            '{}'::jsonb, '[]'::jsonb, now());

    RAISE NOTICE 'PASS: rule codes are unique per form and shareable across forms';
END $$;

-- ---------------------------------------------------------------------------
-- 2. The condition tree and the action list round-trip through JSONB, and can
--    be queried into — which is what makes "which rules touch this field?"
--    answerable without loading every rule into memory.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form      uuid;
    v_condition jsonb;
    v_target    text;
    v_touching  integer;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P6_FORM';

    SELECT condition_json INTO v_condition
    FROM form_rules WHERE form_definition_id = v_form AND code = 'SHOW_ACCIDENT';

    IF v_condition -> 'condition' ->> 'field' <> 'hasAccident'
       OR v_condition -> 'condition' ->> 'value' <> 'YES' THEN
        RAISE EXCEPTION 'FAIL: the condition did not round-trip: %', v_condition;
    END IF;

    SELECT actions_json -> 0 ->> 'target' INTO v_target
    FROM form_rules WHERE form_definition_id = v_form AND code = 'SHOW_ACCIDENT';

    IF v_target <> 'accidentDate' THEN
        RAISE EXCEPTION 'FAIL: the action did not round-trip: %', v_target;
    END IF;

    SELECT count(*) INTO v_touching
    FROM form_rules r, jsonb_array_elements(r.actions_json) a
    WHERE r.form_definition_id = v_form AND a ->> 'target' = 'accidentDate';

    IF v_touching <> 1 THEN
        RAISE EXCEPTION 'FAIL: expected 1 rule touching accidentDate, found %', v_touching;
    END IF;

    RAISE NOTICE 'PASS: conditions and actions round-trip and stay queryable';
END $$;

-- ---------------------------------------------------------------------------
-- 3. A nested condition tree survives storage. "accident AND (high OR > 3 days)"
--    is the shape that justified a tree over a flat list.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form  uuid;
    v_depth integer;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P6_FORM';

    INSERT INTO form_rules (id, form_definition_id, code, name, priority, is_active,
                            condition_json, actions_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, 'NESTED', 'Nested condition', 1, true,
            '{"all":[
                {"condition":{"field":"hasAccident","operator":"Equals","value":"YES"}},
                {"any":[
                  {"condition":{"field":"severity","operator":"Equals","value":"HIGH"}},
                  {"condition":{"field":"daysLost","operator":"GreaterThan","value":"3"}}
                ]}
             ]}'::jsonb,
            '[{"kind":"Section","target":"ACCIDENT","action":"Show"}]'::jsonb, now());

    SELECT jsonb_array_length(condition_json -> 'all' -> 1 -> 'any') INTO v_depth
    FROM form_rules WHERE form_definition_id = v_form AND code = 'NESTED';

    IF v_depth <> 2 THEN
        RAISE EXCEPTION 'FAIL: the nested branch did not survive, found %', v_depth;
    END IF;

    RAISE NOTICE 'PASS: a nested condition tree survives storage';
END $$;

-- ---------------------------------------------------------------------------
-- 4. A formula lives on the field, and survives alongside its validation.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form    uuid;
    v_section uuid := gen_random_uuid();
    v_row     uuid := gen_random_uuid();
    v_formula text;
    v_places  integer;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P6_FORM';

    INSERT INTO form_sections (id, form_definition_id, code, title, display_order, created_at_utc)
    VALUES (v_section, v_form, 'COSTS', 'Costs', 1, now());

    INSERT INTO form_rows (id, form_section_id, display_order, created_at_utc)
    VALUES (v_row, v_section, 1, now());

    INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type, field_name,
                             label, column_span, display_order, validation_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, v_row, 'Decimal', 'quantity', 'Quantity', 4, 0,
            '{}'::jsonb, now()),
           (gen_random_uuid(), v_form, v_row, 'Decimal', 'rate', 'Rate', 4, 1,
            '{}'::jsonb, now());

    INSERT INTO form_fields (id, form_definition_id, form_row_id, component_type, field_name,
                             label, column_span, display_order, is_read_only, formula,
                             validation_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, v_row, 'Decimal', 'total', 'Total', 4, 2, true,
            'quantity * rate', '{"decimalPlaces":2}'::jsonb, now());

    SELECT formula, (validation_json ->> 'decimalPlaces')::int
    INTO v_formula, v_places
    FROM form_fields WHERE field_name = 'total' AND form_definition_id = v_form;

    IF v_formula <> 'quantity * rate' OR v_places <> 2 THEN
        RAISE EXCEPTION 'FAIL: the formula did not round-trip: % / %', v_formula, v_places;
    END IF;

    RAISE NOTICE 'PASS: a formula lives on its field, beside its validation';
END $$;

-- ---------------------------------------------------------------------------
-- 5. Deleting a form takes its rules with it. The replace-whole-structure save
--    depends on this, exactly as it does for sections and fields.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form uuid;
    v_left integer;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P6_FORM';

    DELETE FROM form_definitions WHERE id = v_form;

    SELECT count(*) INTO v_left FROM form_rules WHERE form_definition_id = v_form;

    IF v_left <> 0 THEN
        RAISE EXCEPTION 'FAIL: % rules survived their form', v_left;
    END IF;

    RAISE NOTICE 'PASS: deleting a form clears its rules';
END $$;

-- ---------------------------------------------------------------------------
-- 6. Rules come back in priority order — which is the only thing that decides
--    who wins when two rules disagree about the same target.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_form  uuid;
    v_order text;
BEGIN
    SELECT id INTO v_form FROM form_definitions WHERE code = 'P6_FORM_2';

    INSERT INTO form_rules (id, form_definition_id, code, name, priority, is_active,
                            condition_json, actions_json, created_at_utc)
    VALUES (gen_random_uuid(), v_form, 'THIRD', 'Third', 2, true, '{}'::jsonb, '[]'::jsonb, now()),
           (gen_random_uuid(), v_form, 'SECOND', 'Second', 1, true, '{}'::jsonb, '[]'::jsonb, now());

    SELECT string_agg(code, ',' ORDER BY priority) INTO v_order
    FROM form_rules WHERE form_definition_id = v_form;

    IF v_order <> 'SHOW_ACCIDENT,SECOND,THIRD' THEN
        RAISE EXCEPTION 'FAIL: rules did not order by priority, got %', v_order;
    END IF;

    RAISE NOTICE 'PASS: rules come back in priority order';
END $$;

-- ---------------------------------------------------------------------------
-- 7. Earlier phases intact. 17 tables now — Phase 6 adds form_rules.
-- ---------------------------------------------------------------------------
DO $$
DECLARE
    v_tables integer;
    v_perms  integer;
BEGIN
    SELECT count(*) INTO v_tables
    FROM information_schema.tables
    WHERE table_schema = 'public' AND table_type = 'BASE TABLE';

    IF v_tables < 17 THEN
        RAISE EXCEPTION 'FAIL: expected at least 17 tables, found %', v_tables;
    END IF;

    SELECT count(DISTINCT claim_value) INTO v_perms
    FROM app_role_claims WHERE claim_type LIKE '%perm%';

    IF v_perms < 15 THEN
        RAISE EXCEPTION 'FAIL: expected the 15 seeded permissions, found %', v_perms;
    END IF;

    RAISE NOTICE 'PASS: earlier phases intact, % tables and % permissions', v_tables, v_perms;
END $$;

DELETE FROM form_definitions WHERE code LIKE 'P6%';
DELETE FROM modules          WHERE code LIKE 'P6%';

\echo '== all Phase 6 schema assertions passed =='
