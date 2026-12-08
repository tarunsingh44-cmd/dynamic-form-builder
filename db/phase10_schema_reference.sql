-- ---------------------------------------------------------------------------
-- Phase 10 — dependent master lists, person fields, the approval override
--
-- A hand-checked transcription of what "dotnet ef migrations add Phase10Enhancements"
-- should produce. Diff it against the generated migration before applying.
--
-- IMPORTANT, and learned the hard way in Phase 6: run this as the application's
-- role, or ALTER TABLE ... OWNER TO <app role> afterwards.
-- ---------------------------------------------------------------------------

BEGIN;

-- ---------------------------------------------------------------------------
-- 1. Dependent master lists: Sub-area hangs off Area.
--
--    A list names its parent list; each value of it names the parent value it
--    sits under. RESTRICT both ways: a list or a value that others hang off cannot
--    disappear from under them. (Deletes are logical in this engine, so the
--    service refuses first and says why; the keys are the backstop.)
-- ---------------------------------------------------------------------------
ALTER TABLE masters
    ADD parent_master_id uuid NULL;

ALTER TABLE masters
    ADD CONSTRAINT fk_masters_masters_parent_master_id
        FOREIGN KEY (parent_master_id) REFERENCES masters (id) ON DELETE RESTRICT;

CREATE INDEX ix_masters_parent_master_id ON masters (parent_master_id);

ALTER TABLE master_items
    ADD parent_item_id uuid NULL;

ALTER TABLE master_items
    ADD CONSTRAINT fk_master_items_master_items_parent_item_id
        FOREIGN KEY (parent_item_id) REFERENCES master_items (id) ON DELETE RESTRICT;

CREATE INDEX ix_master_items_parent_item_id ON master_items (parent_item_id);

-- ---------------------------------------------------------------------------
-- 2. Form fields.
--
--    depends_on   — cascading choice: the field whose answer narrows this one.
--    user_role_id — a Person field offering only one role's people. No foreign key,
--                   for the reason a workflow step has none: the role service refuses
--                   to delete a role a field still uses, and says which.
-- ---------------------------------------------------------------------------
ALTER TABLE form_fields
    ADD depends_on character varying(64) NULL;

ALTER TABLE form_fields
    ADD user_role_id uuid NULL;

-- ---------------------------------------------------------------------------
-- 3. Approval steps routed to "the person chosen on the form".
-- ---------------------------------------------------------------------------
ALTER TABLE workflow_steps
    ADD approver_field_name character varying(64) NULL;

-- ---------------------------------------------------------------------------
-- 4. Decided through the "approve any step" override. On the task itself, so an
--    audit finds every override with one query.
-- ---------------------------------------------------------------------------
ALTER TABLE approval_tasks
    ADD decided_as_override boolean NOT NULL DEFAULT FALSE;

COMMIT;

-- ---------------------------------------------------------------------------
-- NOT part of the migration — the new permission.
--
-- The API grants submission.approve.any to the Administrator role by itself on
-- startup (Seed:RunOnStartup, on by default). Only if that is switched off, run
-- this once, then sign out and in again so the token carries it:
--
--   INSERT INTO app_role_claims (role_id, claim_type, claim_value)
--   SELECT r.id, 'perm', 'submission.approve.any'
--     FROM app_roles r
--    WHERE r.name = 'Administrator'
--      AND NOT EXISTS (SELECT 1 FROM app_role_claims c
--                       WHERE c.role_id = r.id AND c.claim_value = 'submission.approve.any');
-- ---------------------------------------------------------------------------
