-- ---------------------------------------------------------------------------
-- Phase 5 — Dynamic Tables
--
-- A hand-checked transcription of what "dotnet ef migrations add Phase5Tables"
-- should produce. Diff it against the generated migration before applying.
--
-- Phase 5 adds NO new tables. A table field's columns are rows in form_fields,
-- pointing at their table through parent_field_id — so a column inherits every
-- component type, every validation rule, every master list and every renderer
-- component the engine already has. A separate form_table_columns table would
-- have had to grow all of that again, and then drift from it.
-- ---------------------------------------------------------------------------

BEGIN;

-- ---------------------------------------------------------------------------
-- 1. A column belongs to its table, not to a row on the grid, so form_row_id
--    stops being mandatory.
-- ---------------------------------------------------------------------------
ALTER TABLE form_fields
    ALTER COLUMN form_row_id DROP NOT NULL;

-- ---------------------------------------------------------------------------
-- 2. The self-reference. ON DELETE CASCADE, so deleting a table takes its
--    columns with it — the same replace-wholesale story as every other
--    structure row.
-- ---------------------------------------------------------------------------
ALTER TABLE form_fields
    ADD COLUMN parent_field_id uuid;

ALTER TABLE form_fields
    ADD CONSTRAINT fk_form_fields_form_fields_parent_field_id
        FOREIGN KEY (parent_field_id) REFERENCES form_fields (id) ON DELETE CASCADE;

CREATE INDEX ix_form_fields_parent_field_id_display_order
    ON form_fields (parent_field_id, display_order);

-- ---------------------------------------------------------------------------
-- 3. Table settings, sparse, by type:
--      on a Table  — minRows, maxRows, allowAddRows, allowDeleteRows,
--                    addRowLabel
--      on a COLUMN — showTotal
--    JSONB for the same reason validation_json is JSONB: five mostly-NULL
--    columns would say less clearly than one NULL here does.
-- ---------------------------------------------------------------------------
ALTER TABLE form_fields
    ADD COLUMN table_config_json jsonb;

-- ---------------------------------------------------------------------------
-- 4. Exactly one parent. In the DATABASE, not only in the service: a field
--    belonging to both a row and a table would render twice and submit once,
--    and nothing in application code would notice.
-- ---------------------------------------------------------------------------
ALTER TABLE form_fields
    ADD CONSTRAINT ck_form_fields_one_parent
        CHECK ((form_row_id IS NULL) <> (parent_field_id IS NULL));

-- ---------------------------------------------------------------------------
-- NOT changed, deliberately:
--
--   ix_form_fields_form_definition_id_field_name  (UNIQUE)
--
-- It now covers table columns as well, because a column name is a key inside
-- the submission's row objects. Keeping every name on a form unique is what
-- lets a Phase 6 formula say "quantity" without also having to say which table
-- it meant. The cost is that two tables cannot both have a "quantity" column;
-- they have "materialQuantity" and "wasteQuantity" instead, which reads better
-- in an export anyway.
-- ---------------------------------------------------------------------------

COMMIT;
