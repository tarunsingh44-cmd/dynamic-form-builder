-- ---------------------------------------------------------------------------
-- Phase 9 — Reference implementation, Users & Roles, tabs
--
-- A hand-checked transcription of what "dotnet ef migrations add Phase9Reference"
-- should produce. Diff it against the generated migration before applying.
--
-- Small on purpose. Users & Roles needed NO schema change: roles, their
-- permissions (role claims of type "perm"), the user-role join and the reporting
-- manager have all existed since Phase 1. Phase 9 adds the screens and the rules,
-- not tables.
--
-- IMPORTANT, and learned the hard way in Phase 6: run this as the application's
-- role, or ALTER TABLE ... OWNER TO <app role> afterwards.
-- ---------------------------------------------------------------------------

BEGIN;

-- ---------------------------------------------------------------------------
-- 1. form_definitions.show_sections_as_tabs
--
--    Draw the sections as tabs instead of one under another. A presentation
--    choice: the same sections, fields and rules either way, and a submission's
--    answers are identical whichever is chosen. False for every existing form, so
--    nothing that worked yesterday looks different today.
-- ---------------------------------------------------------------------------
ALTER TABLE form_definitions
    ADD show_sections_as_tabs boolean NOT NULL DEFAULT FALSE;

-- ---------------------------------------------------------------------------
-- 2. workflow_steps.is_retired — the fix for editing a route that has been used.
--
--    Phase 8 replaced a route's steps by deleting the old ones. Approval tasks
--    point at their step with a RESTRICT foreign key (on purpose — the audit trail
--    must not be deletable), so the first time an admin edited a route that had
--    produced approvals, the save failed.
--
--    Now a step that approvals point at is RETIRED instead of deleted: kept for the
--    approvals that still read it (its self-approval switch, its instructions, the
--    time allowed for the step after it), invisible to the route itself. A step
--    nothing points at is still deleted.
-- ---------------------------------------------------------------------------
ALTER TABLE workflow_steps
    ADD is_retired boolean NOT NULL DEFAULT FALSE;

-- The position must be unique among LIVE steps only: a retired step keeps the
-- position it had, and its replacement needs to be allowed beside it.
DROP INDEX ix_workflow_steps_sequence;

CREATE UNIQUE INDEX ix_workflow_steps_sequence
    ON workflow_steps (workflow_definition_id, sequence)
    WHERE is_retired = false;

COMMIT;
