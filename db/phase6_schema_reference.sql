-- ---------------------------------------------------------------------------
-- Phase 6 — Rules & Calculations
--
-- A hand-checked transcription of what "dotnet ef migrations add Phase6Rules"
-- should produce. Diff it against the generated migration before applying.
--
-- One new table and one new column. A rule spans the structure — one condition
-- drives fields in three different sections — so it sits beside the structure
-- rather than inside it. A formula does NOT get a table: it is a property of the
-- field that computes itself.
-- ---------------------------------------------------------------------------

BEGIN;

-- ---------------------------------------------------------------------------
-- 1. The formula. On the field, because a "Total Cost" IS a decimal field that
--    happens to work itself out — giving it a component type of its own would
--    mean a second component, a second set of validation rules and a second
--    thing to remember in the builder, all to express the same input.
-- ---------------------------------------------------------------------------
ALTER TABLE form_fields
    ADD COLUMN formula character varying(500);

-- ---------------------------------------------------------------------------
-- 2. Rules.
--
--    condition_json is a ConditionGroup tree: a leaf comparison, or an "all" /
--    "any" list of child groups. That shape is what lets an admin express
--    "accident AND (severity is high OR days lost > 3)" as one rule instead of
--    three that have to be kept in step by hand.
--
--    actions_json is a list of {kind, target, action}. One rule holds several,
--    because "if there was an accident" usually means showing a section AND
--    requiring four of its fields.
--
--    Both are JSONB: a tree and a list, neither of which is a table's shape, and
--    nothing outside the rule engine ever queries into them.
--
--    AuditedEntity, so no is_deleted — rules are replaced wholesale on every
--    builder save, exactly like sections, rows and fields. Nothing points at a
--    rule by id; a Phase 8 workflow step that wants one will name its CODE.
-- ---------------------------------------------------------------------------
CREATE TABLE form_rules (
    id                 uuid NOT NULL,
    form_definition_id uuid NOT NULL,
    code               character varying(50)  NOT NULL,
    name               character varying(150) NOT NULL,
    description        character varying(500),
    priority           integer NOT NULL DEFAULT 0,
    is_active          boolean NOT NULL DEFAULT true,
    condition_json     jsonb NOT NULL,
    actions_json       jsonb NOT NULL,
    created_at_utc     timestamptz NOT NULL,
    created_by         uuid,
    modified_at_utc    timestamptz,
    modified_by        uuid,
    CONSTRAINT pk_form_rules PRIMARY KEY (id),
    CONSTRAINT fk_form_rules_form_definitions_form_definition_id
        FOREIGN KEY (form_definition_id) REFERENCES form_definitions (id) ON DELETE CASCADE
);

-- A rule code is how a later phase refers to one, so it must be unique per form
-- for the same reason a section code is.
CREATE UNIQUE INDEX ix_form_rules_form_definition_id_code
    ON form_rules (form_definition_id, code);

-- Rules are applied in priority order. It only matters when two rules disagree
-- about the same target — the later one wins, which is the answer a stylesheet
-- gives and the one admins expect.
CREATE INDEX ix_form_rules_form_definition_id_priority
    ON form_rules (form_definition_id, priority);

-- ---------------------------------------------------------------------------
-- NOT in the database, deliberately:
--
--   The dependency graph between calculated fields.
--
-- It is derived from the formulas every time the form is read, and a cycle is
-- refused at SAVE time by the validator. Storing the graph would mean a second
-- copy of a fact the formulas already state, and the first edit that updated one
-- without the other would produce a form that evaluates in the wrong order —
-- silently, and only for the field that happened to move.
-- ---------------------------------------------------------------------------

COMMIT;
