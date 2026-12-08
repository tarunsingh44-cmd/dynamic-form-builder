-- =============================================================================
-- Phase 12D — Oracle verification. Run in SQL Developer (Run Script, F5), SQLcl
-- or SQL*Plus, signed in AS THE APPLICATION'S SCHEMA (the user in the API's
-- connection string), AFTER the API has started once with
-- Database:Provider = Oracle (that is what creates the tables).
--
-- Read-only except for one part that inserts throw-away rows and rolls them back
-- to a savepoint, so it leaves nothing behind. Every line printed should start
-- with PASS, and the last line should say ALL CHECKS PASSED.
-- =============================================================================
SET SERVEROUTPUT ON SIZE UNLIMITED

DECLARE
    v_pass  PLS_INTEGER := 0;
    v_fail  PLS_INTEGER := 0;
    v_n     NUMBER;
    v_text  VARCHAR2(4000);
    v_long  VARCHAR2(32767);

    PROCEDURE report(p_ok BOOLEAN, p_name VARCHAR2, p_detail VARCHAR2 DEFAULT NULL) IS
    BEGIN
        IF p_ok THEN
            v_pass := v_pass + 1;
            DBMS_OUTPUT.PUT_LINE('PASS  ' || p_name);
        ELSE
            v_fail := v_fail + 1;
            DBMS_OUTPUT.PUT_LINE('FAIL  ' || p_name || CASE WHEN p_detail IS NOT NULL THEN '  -> ' || p_detail END);
        END IF;
    END;

    PROCEDURE check_rule(p_table VARCHAR2, p_column VARCHAR2, p_expected VARCHAR2) IS
        v_rule VARCHAR2(30);
    BEGIN
        SELECT MAX(c.delete_rule) INTO v_rule
          FROM user_constraints c
          JOIN user_cons_columns cc ON cc.constraint_name = c.constraint_name
         WHERE c.constraint_type = 'R' AND c.table_name = p_table AND cc.column_name = p_column;
        report(v_rule = p_expected, 'Delete rule ' || p_table || '.' || p_column || ' -> ' || p_expected, NVL(v_rule, 'missing'));
    END;

    -- The API's reference-number PL/SQL (OracleSequence.cs), statement for
    -- statement, as a local function: bind variables become parameters.
    FUNCTION next_number(p_form_id RAW, p_year NUMBER) RETURN NUMBER IS
        v_code      "form_definitions"."code"%TYPE;
        v_canonical "form_definitions"."id"%TYPE;
        v_top       NUMBER;
        v_next      NUMBER;
    BEGIN
        SELECT "code" INTO v_code FROM "form_definitions" WHERE "id" = p_form_id;

        SELECT "id" INTO v_canonical FROM (
            SELECT "id" FROM "form_definitions" WHERE "code" = v_code ORDER BY "created_at_utc", "id"
        ) WHERE ROWNUM = 1;

        SELECT "id" INTO v_canonical FROM "form_definitions" WHERE "id" = v_canonical FOR UPDATE;

        SELECT NVL(MAX(c."last_value"), 0) INTO v_top
          FROM "submission_counters" c
          JOIN "form_definitions" f ON f."id" = c."form_id"
         WHERE f."code" = v_code AND c."year" = p_year;

        UPDATE "submission_counters"
           SET "last_value" = GREATEST("last_value", v_top) + 1
         WHERE "form_id" = v_canonical AND "year" = p_year
        RETURNING "last_value" INTO v_next;

        IF SQL%ROWCOUNT = 0 THEN
            v_next := v_top + 1;
            INSERT INTO "submission_counters" ("form_id", "year", "last_value")
            VALUES (v_canonical, p_year, v_next);
        END IF;

        RETURN v_next;
    EXCEPTION
        WHEN NO_DATA_FOUND THEN
            RETURN NULL;
    END;

BEGIN
    -- 1. Migrations ran -------------------------------------------------------
    BEGIN
        EXECUTE IMMEDIATE 'SELECT COUNT(*) FROM "__ef_migrations_history"' INTO v_n;
        report(v_n > 0, 'EF migrations history exists and has rows', v_n || ' rows');
    EXCEPTION
        WHEN OTHERS THEN
            report(FALSE, 'EF migrations history exists and has rows', SQLERRM);
    END;

    -- 2. Every table of the engine exists, in lower case -------------------------
    SELECT COUNT(*) INTO v_n
      FROM user_tables
     WHERE table_name IN ('app_users', 'app_roles', 'app_user_roles', 'app_user_claims', 'app_user_logins',
                          'app_role_claims', 'app_user_tokens', 'refresh_tokens', 'modules', 'form_definitions',
                          'masters', 'master_items', 'form_sections', 'form_rows', 'form_fields', 'form_rules',
                          'form_submissions', 'form_snapshots', 'submission_attachments', 'submission_events',
                          'submission_counters', 'workflow_definitions', 'workflow_steps', 'approval_tasks');
    report(v_n = 24, 'All 24 engine tables exist', v_n || ' of 24 found');

    -- 3. "Unique among the rows not deleted": virtual _live columns + unique indexes
    SELECT COUNT(*) INTO v_n
      FROM user_tab_cols
     WHERE virtual_column = 'YES'
       AND (table_name, column_name) IN (
            ('modules', 'code_live'),
            ('form_definitions', 'module_id_live'), ('form_definitions', 'code_live'),
            ('masters', 'code_live'),
            ('master_items', 'master_id_live'), ('master_items', 'code_live'),
            ('form_submissions', 'reference_number_live'),
            ('workflow_definitions', 'code_live'), ('workflow_definitions', 'form_id_live'),
            ('workflow_steps', 'workflow_definition_id_live'), ('workflow_steps', 'sequence_live'));
    report(v_n = 11, 'The 11 virtual _live columns exist', v_n || ' of 11 found');

    SELECT COUNT(DISTINCT i.index_name) INTO v_n
      FROM user_indexes i
      JOIN user_ind_columns ic ON ic.index_name = i.index_name
     WHERE i.uniqueness = 'UNIQUE' AND ic.column_name LIKE '%\_live' ESCAPE '\';
    report(v_n = 8, 'Eight unique indexes are built on the _live columns', v_n || ' found');

    -- (DATA_DEFAULT and SEARCH_CONDITION are LONG: PL/SQL may fetch them, SQL may not compare them)
    BEGIN
        SELECT data_default INTO v_long FROM user_tab_cols WHERE table_name = 'workflow_steps' AND column_name = 'sequence_live';
    EXCEPTION
        WHEN NO_DATA_FOUND THEN v_long := NULL;
    END;
    report(v_long LIKE '%is_retired%0%', 'Workflow step sequence is unique among live steps (is_retired = 0)', NVL(SUBSTR(v_long, 1, 300), 'missing'));

    -- 4. The one-parent check constraint ---------------------------------------
    BEGIN
        SELECT search_condition INTO v_long FROM user_constraints WHERE constraint_type = 'C' AND constraint_name = 'ck_form_fields_one_parent';
    EXCEPTION
        WHEN NO_DATA_FOUND THEN v_long := NULL;
    END;
    report(v_long LIKE '%form_row_id%IS NOT NULL%parent_field_id%IS NULL%',
           'form_fields check: exactly one of row / parent table is set', NVL(SUBSTR(v_long, 1, 300), 'missing'));

    -- 5. Delete rules: the natural chain cascades, the rest are handled by the API
    check_rule('form_sections', 'form_definition_id', 'CASCADE');
    check_rule('form_rows', 'form_section_id', 'CASCADE');
    check_rule('form_fields', 'form_row_id', 'CASCADE');
    check_rule('form_fields', 'form_definition_id', 'NO ACTION');
    check_rule('form_fields', 'parent_field_id', 'NO ACTION');
    check_rule('app_users', 'manager_id', 'NO ACTION');
    check_rule('approval_tasks', 'submission_id', 'CASCADE');
    check_rule('form_submissions', 'form_id', 'NO ACTION');

    -- 6. Column types (Oracle 19c compatible) ------------------------------------
    SELECT MAX(data_type) INTO v_text FROM user_tab_columns WHERE table_name = 'form_submissions' AND column_name = 'answers_json';
    report(v_text = 'NCLOB', 'form_submissions.answers_json is NCLOB (jsonb on PostgreSQL)', v_text);

    SELECT MAX(data_type) INTO v_text FROM user_tab_columns WHERE table_name = 'form_submissions' AND column_name = 'created_at_utc';
    report(v_text LIKE 'TIMESTAMP%WITH TIME ZONE', 'form_submissions.created_at_utc is TIMESTAMP WITH TIME ZONE', v_text);

    SELECT MAX(data_type || '(' || data_precision || ')') INTO v_text FROM user_tab_columns WHERE table_name = 'modules' AND column_name = 'is_deleted';
    report(v_text = 'NUMBER(1)', 'Yes/no columns are NUMBER(1), so the same tables work on 19c, 21c and 23ai', v_text);

    SELECT MAX(data_type || '(' || char_length || ')') INTO v_text FROM user_tab_columns WHERE table_name = 'app_users' AND column_name = 'concurrency_stamp';
    report(v_text = 'NVARCHAR2(2000)', 'Identity''s concurrency stamp is NVARCHAR2, not NCLOB (it is compared in every update)', v_text);

    SELECT MAX(data_type || '(' || char_length || ')') INTO v_text FROM user_tab_columns WHERE table_name = 'app_role_claims' AND column_name = 'claim_value';
    report(v_text = 'NVARCHAR2(2000)', 'Permission claims are NVARCHAR2, not NCLOB (they are compared and DISTINCTed)', v_text);

    -- 7. Behaviour, on throw-away rows that are rolled back at the end ----------
    SAVEPOINT phase12d_check;

    DECLARE
        m1 RAW(16) := SYS_GUID();  m2 RAW(16) := SYS_GUID();  m3 RAW(16) := SYS_GUID();
        f1 RAW(16) := SYS_GUID();  f2 RAW(16) := SYS_GUID();
        n1 NUMBER; n2 NUMBER; n3 NUMBER; n4 NUMBER; n5 NUMBER;
        v_status   VARCHAR2(100);
        v_rows_f2  NUMBER;
        v_last_f1  NUMBER;
        v_blocked  BOOLEAN := FALSE;
        v_empty_ok BOOLEAN := FALSE;
    BEGIN
        -- a deleted module and a live one may share a code ...
        INSERT INTO "modules" ("id", "code", "name", "display_order", "is_active", "show_forms_as_tabs", "created_at_utc", "is_deleted")
        VALUES (m1, 'ZZ_PHASE12D_CHECK', 'Phase 12D check (rolled back)', 0, 1, 0, SYSTIMESTAMP, 1);
        INSERT INTO "modules" ("id", "code", "name", "display_order", "is_active", "show_forms_as_tabs", "created_at_utc", "is_deleted")
        VALUES (m2, 'ZZ_PHASE12D_CHECK', 'Phase 12D check (rolled back)', 0, 1, 0, SYSTIMESTAMP, 0);

        -- ... but two live ones may not
        BEGIN
            INSERT INTO "modules" ("id", "code", "name", "display_order", "is_active", "show_forms_as_tabs", "created_at_utc", "is_deleted")
            VALUES (m3, 'ZZ_PHASE12D_CHECK', 'Phase 12D check (rolled back)', 0, 1, 0, SYSTIMESTAMP, 0);
        EXCEPTION
            WHEN DUP_VAL_ON_INDEX THEN v_blocked := TRUE;
        END;

        -- an empty text is stored (as NULL) instead of failing with ORA-01400
        BEGIN
            INSERT INTO "modules" ("id", "code", "name", "description", "display_order", "is_active", "show_forms_as_tabs", "created_at_utc", "is_deleted")
            VALUES (SYS_GUID(), 'ZZ_PHASE12D_EMPTY', 'Phase 12D check (rolled back)', '', 0, 1, 0, SYSTIMESTAMP, 0);
            v_empty_ok := TRUE;
        EXCEPTION
            WHEN OTHERS THEN NULL;
        END;

        -- two forms in different modules that share a code; status left to its default
        INSERT INTO "form_definitions" ("id", "module_id", "code", "name", "is_active", "display_order", "show_sections_as_tabs", "created_at_utc", "is_deleted")
        VALUES (f1, m2, 'ZZ_P12D_FORM', 'Phase 12D check', 1, 0, 0, SYSTIMESTAMP, 0);
        INSERT INTO "modules" ("id", "code", "name", "display_order", "is_active", "show_forms_as_tabs", "created_at_utc", "is_deleted")
        VALUES (m3, 'ZZ_PHASE12D_CHECK_2', 'Phase 12D check (rolled back)', 0, 1, 0, SYSTIMESTAMP, 0);
        INSERT INTO "form_definitions" ("id", "module_id", "code", "name", "is_active", "display_order", "show_sections_as_tabs", "created_at_utc", "is_deleted")
        VALUES (f2, m3, 'ZZ_P12D_FORM', 'Phase 12D check', 1, 0, 0, SYSTIMESTAMP + INTERVAL '1' MINUTE, 0);

        n1 := next_number(f1, 2099);
        n2 := next_number(f1, 2099);
        n3 := next_number(f2, 2099);
        n4 := next_number(f1, 2100);
        n5 := next_number(HEXTORAW('00000000000000000000000000000001'), 2099);

        SELECT "status" INTO v_status FROM "form_definitions" WHERE "id" = f1;
        SELECT COUNT(*) INTO v_rows_f2 FROM "submission_counters" WHERE "form_id" = f2;
        SELECT "last_value" INTO v_last_f1 FROM "submission_counters" WHERE "form_id" = f1 AND "year" = 2099;

        ROLLBACK TO phase12d_check;

        report(v_blocked, 'A deleted module and a live one may share a code; two live ones may not');
        report(v_empty_ok, 'An empty text is accepted (Oracle keeps it as NULL)');
        report(n1 = 1 AND n2 = 2, 'Reference counter: first two numbers for a form are 1 and 2', 'issued: ' || n1 || ', ' || n2);
        report(n3 = 3 AND v_rows_f2 = 0 AND v_last_f1 = 3,
               'Reference counter: a second form with the same code continues the same sequence (3)',
               'third = ' || n3 || ', rows for 2nd form = ' || v_rows_f2 || ', stored = ' || v_last_f1);
        report(n4 = 1, 'Reference counter: a new year starts again at 1', TO_CHAR(n4));
        report(n5 IS NULL, 'Reference counter: an unknown form returns NULL (the API reports it)', TO_CHAR(n5));
        report(v_status = 'Draft', 'form_definitions.status defaults to Draft', v_status);
    EXCEPTION
        WHEN OTHERS THEN
            ROLLBACK TO phase12d_check;
            report(FALSE, 'Behaviour checks ran', SQLERRM);
    END;

    SELECT COUNT(*) INTO v_n FROM "modules" WHERE "code" LIKE 'ZZ\_PHASE12D\_%' ESCAPE '\';
    report(v_n = 0, 'The throw-away rows were rolled back', v_n || ' left');

    -- Result --------------------------------------------------------------------
    DBMS_OUTPUT.PUT_LINE(CHR(10) || CASE WHEN v_fail = 0 THEN 'ALL CHECKS PASSED' ELSE 'SOME CHECKS FAILED' END
                         || ' (' || v_pass || ' passed, ' || v_fail || ' failed)');
END;
/
