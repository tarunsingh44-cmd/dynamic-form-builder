-- =============================================================================
-- Phase 12A — SQL Server verification. Run in SSMS / Azure Data Studio against
-- the SQL Server database AFTER the API has started once with
-- Database:Provider = SqlServer (that is what creates the tables).
--
-- Read-only except for one block that runs inside a transaction and is rolled
-- back, so it leaves nothing behind. Every line of the result should say PASS.
-- =============================================================================
SET NOCOUNT ON;

IF OBJECT_ID('tempdb..#results') IS NOT NULL DROP TABLE #results;
CREATE TABLE #results (seq int IDENTITY(1,1), outcome varchar(4), check_name nvarchar(300), detail nvarchar(400) NULL);

-- 1. Migrations ran ----------------------------------------------------------
INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN OBJECT_ID('__ef_migrations_history') IS NOT NULL
             AND (SELECT COUNT(*) FROM __ef_migrations_history) > 0 THEN 'PASS' ELSE 'FAIL' END,
       'EF migrations history exists and has rows',
       NULL;

-- 2. Every table of the engine exists ----------------------------------------
INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN COUNT(t.name) = 24 THEN 'PASS' ELSE 'FAIL' END,
       'All 24 engine tables exist',
       CONCAT(COUNT(t.name), ' of 24 found')
FROM (VALUES ('app_users'), ('app_roles'), ('app_user_roles'), ('app_user_claims'), ('app_user_logins'),
             ('app_role_claims'), ('app_user_tokens'), ('refresh_tokens'), ('modules'), ('form_definitions'),
             ('masters'), ('master_items'), ('form_sections'), ('form_rows'), ('form_fields'), ('form_rules'),
             ('form_submissions'), ('form_snapshots'), ('submission_attachments'), ('submission_events'),
             ('submission_counters'), ('workflow_definitions'), ('workflow_steps'), ('approval_tasks')) AS expected(name)
LEFT JOIN sys.tables t ON t.name = expected.name;

-- 3. Soft-delete filters were translated to T-SQL ------------------------------
INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN COUNT(*) = 7 THEN 'PASS' ELSE 'FAIL' END,
       'Seven unique indexes are filtered on [is_deleted] = 0',
       CONCAT(COUNT(*), ' found')
FROM sys.indexes i
WHERE i.has_filter = 1 AND i.is_unique = 1
  AND REPLACE(REPLACE(i.filter_definition, '(', ''), ')', '') LIKE '%is_deleted]=0%';

INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN COUNT(*) = 1 THEN 'PASS' ELSE 'FAIL' END,
       'Workflow step sequence is unique among live steps ([is_retired] = 0)',
       CONCAT(COUNT(*), ' found')
FROM sys.indexes i
WHERE i.has_filter = 1 AND i.is_unique = 1
  AND OBJECT_NAME(i.object_id) = 'workflow_steps'
  AND REPLACE(REPLACE(i.filter_definition, '(', ''), ')', '') LIKE '%is_retired]=0%';

-- 4. Many drafts may have no reference number yet ------------------------------
INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN i.filter_definition LIKE '%reference_number%IS NOT NULL%' THEN 'PASS' ELSE 'FAIL' END,
       'Reference number index skips NULLs (drafts) as well as deleted rows',
       i.filter_definition
FROM sys.indexes i
WHERE i.name = 'ix_form_submissions_reference_number';

-- 5. The one-parent check constraint was spelled out for T-SQL -----------------
INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN COUNT(*) = 1 THEN 'PASS' ELSE 'FAIL' END,
       'form_fields check: exactly one of row / parent table is set',
       MAX(c.definition)
FROM sys.check_constraints c
WHERE c.name = 'ck_form_fields_one_parent'
  AND c.definition LIKE '%form_row_id%IS NOT NULL%parent_field_id%IS NULL%';

-- 6. Cascades: the natural chain cascades, the three SQL Server would refuse do not
INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN fk.delete_referential_action_desc = expected.action THEN 'PASS' ELSE 'FAIL' END,
       CONCAT('Delete rule ', expected.child_table, '.', expected.child_column, ' -> ', expected.action),
       fk.delete_referential_action_desc
FROM (VALUES ('form_sections', 'form_definition_id', 'CASCADE'),
             ('form_rows', 'form_section_id', 'CASCADE'),
             ('form_fields', 'form_row_id', 'CASCADE'),
             ('form_fields', 'form_definition_id', 'NO_ACTION'),
             ('form_fields', 'parent_field_id', 'NO_ACTION'),
             ('app_users', 'manager_id', 'NO_ACTION'),
             ('approval_tasks', 'submission_id', 'CASCADE'),
             ('form_submissions', 'form_id', 'NO_ACTION')) AS expected(child_table, child_column, action)
LEFT JOIN sys.foreign_key_columns fkc
       ON OBJECT_NAME(fkc.parent_object_id) = expected.child_table
      AND COL_NAME(fkc.parent_object_id, fkc.parent_column_id) = expected.child_column
LEFT JOIN sys.foreign_keys fk ON fk.object_id = fkc.constraint_object_id;

-- 7. Column types --------------------------------------------------------------
INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN TYPE_NAME(c.user_type_id) = 'nvarchar' AND c.max_length = -1 THEN 'PASS' ELSE 'FAIL' END,
       'form_submissions.answers_json is nvarchar(max) (jsonb on PostgreSQL)',
       CONCAT(TYPE_NAME(c.user_type_id), '(', c.max_length, ')')
FROM sys.columns c
WHERE c.object_id = OBJECT_ID('form_submissions') AND c.name = 'answers_json';

INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN TYPE_NAME(c.user_type_id) = 'datetimeoffset' THEN 'PASS' ELSE 'FAIL' END,
       'form_submissions.created_at_utc is datetimeoffset (timestamptz on PostgreSQL)',
       TYPE_NAME(c.user_type_id)
FROM sys.columns c
WHERE c.object_id = OBJECT_ID('form_submissions') AND c.name = 'created_at_utc';

-- 8. Reference numbers: the API's exact T-SQL, run against two throw-away forms
--    that share a code, inside a transaction that is rolled back.
DECLARE @counterSql nvarchar(max) = N'SET NOCOUNT ON;
DECLARE @code nvarchar(100), @canonical uniqueidentifier, @top int, @next int;

SELECT @code = code FROM form_definitions WHERE id = @formId;

SELECT TOP (1) @canonical = id
  FROM form_definitions
 WHERE code = @code
 ORDER BY created_at_utc, id;

IF @canonical IS NULL
BEGIN
    SELECT CAST(NULL AS int);
    RETURN;
END

SELECT @top = COALESCE(MAX(c.last_value), 0)
  FROM submission_counters c WITH (UPDLOCK, HOLDLOCK)
  JOIN form_definitions f ON f.id = c.form_id
 WHERE f.code = @code AND c.[year] = @year;

UPDATE submission_counters
   SET @next = last_value = CASE WHEN last_value > @top THEN last_value ELSE @top END + 1
 WHERE form_id = @canonical AND [year] = @year;

IF @@ROWCOUNT = 0
BEGIN
    SET @next = @top + 1;

    INSERT INTO submission_counters (form_id, [year], last_value)
    VALUES (@canonical, @year, @next);
END

SELECT @next;';
DECLARE @m1 uniqueidentifier = NEWID(), @m2 uniqueidentifier = NEWID(),
        @f1 uniqueidentifier = NEWID(), @f2 uniqueidentifier = NEWID();
DECLARE @issued TABLE (seq int IDENTITY(1,1), value int NULL);

BEGIN TRANSACTION;

INSERT INTO modules (id, code, name, display_order, is_active, show_forms_as_tabs, created_at_utc, is_deleted)
VALUES (@m1, 'ZZ_PHASE12A_CHECK_1', 'Phase 12A check (rolled back)', 0, 1, 0, SYSDATETIMEOFFSET(), 0),
       (@m2, 'ZZ_PHASE12A_CHECK_2', 'Phase 12A check (rolled back)', 0, 1, 0, SYSDATETIMEOFFSET(), 0);

-- status omitted on purpose: the database default must fill in 'Draft'
INSERT INTO form_definitions (id, module_id, code, name, is_active, display_order, show_sections_as_tabs, created_at_utc, is_deleted)
VALUES (@f1, @m1, 'ZZ_P12A_FORM', 'Phase 12A check', 1, 0, 0, SYSDATETIMEOFFSET(), 0),
       (@f2, @m2, 'ZZ_P12A_FORM', 'Phase 12A check', 1, 0, 0, DATEADD(MINUTE, 1, SYSDATETIMEOFFSET()), 0);

INSERT INTO @issued (value) EXEC sp_executesql @counterSql, N'@formId uniqueidentifier, @year int', @formId = @f1, @year = 2099;
INSERT INTO @issued (value) EXEC sp_executesql @counterSql, N'@formId uniqueidentifier, @year int', @formId = @f1, @year = 2099;
INSERT INTO @issued (value) EXEC sp_executesql @counterSql, N'@formId uniqueidentifier, @year int', @formId = @f2, @year = 2099;
INSERT INTO @issued (value) EXEC sp_executesql @counterSql, N'@formId uniqueidentifier, @year int', @formId = @f1, @year = 2100;
INSERT INTO @issued (value) EXEC sp_executesql @counterSql, N'@formId uniqueidentifier, @year int', @formId = '00000000-0000-0000-0000-000000000001', @year = 2099;

DECLARE @defaultStatus nvarchar(30) = (SELECT status FROM form_definitions WHERE id = @f1);
DECLARE @rowsForF2 int = (SELECT COUNT(*) FROM submission_counters WHERE form_id = @f2);
DECLARE @lastForF1 int = (SELECT last_value FROM submission_counters WHERE form_id = @f1 AND [year] = 2099);

ROLLBACK TRANSACTION;

INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN (SELECT value FROM @issued WHERE seq = 1) = 1
             AND (SELECT value FROM @issued WHERE seq = 2) = 2 THEN 'PASS' ELSE 'FAIL' END,
       'Reference counter: first two numbers for a form are 1 and 2',
       CONCAT('issued: ', (SELECT value FROM @issued WHERE seq = 1), ', ', (SELECT value FROM @issued WHERE seq = 2));

INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN (SELECT value FROM @issued WHERE seq = 3) = 3 AND @rowsForF2 = 0 AND @lastForF1 = 3 THEN 'PASS' ELSE 'FAIL' END,
       'Reference counter: a second form with the same code continues the same sequence (3)',
       CONCAT('third = ', (SELECT value FROM @issued WHERE seq = 3), ', rows for 2nd form = ', @rowsForF2, ', stored = ', @lastForF1);

INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN (SELECT value FROM @issued WHERE seq = 4) = 1 THEN 'PASS' ELSE 'FAIL' END,
       'Reference counter: a new year starts again at 1', NULL;

INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN (SELECT value FROM @issued WHERE seq = 5) IS NULL THEN 'PASS' ELSE 'FAIL' END,
       'Reference counter: an unknown form returns NULL (the API reports it)', NULL;

INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN @defaultStatus = 'Draft' THEN 'PASS' ELSE 'FAIL' END,
       'form_definitions.status defaults to Draft', @defaultStatus;

INSERT INTO #results (outcome, check_name, detail)
SELECT CASE WHEN NOT EXISTS (SELECT 1 FROM modules WHERE code LIKE 'ZZ_PHASE12A_CHECK_%') THEN 'PASS' ELSE 'FAIL' END,
       'The throw-away rows were rolled back', NULL;

-- Result ----------------------------------------------------------------------
SELECT outcome, check_name, detail FROM #results ORDER BY seq;

SELECT CASE WHEN EXISTS (SELECT 1 FROM #results WHERE outcome <> 'PASS')
            THEN 'SOME CHECKS FAILED' ELSE 'ALL CHECKS PASSED' END AS summary,
       COUNT(*) AS checks
FROM #results;
