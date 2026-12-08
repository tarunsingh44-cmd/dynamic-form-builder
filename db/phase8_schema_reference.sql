-- ---------------------------------------------------------------------------
-- Phase 8 — Workflow & Approval
--
-- A hand-checked transcription of what "dotnet ef migrations add Phase8Workflow"
-- should produce. Diff it against the generated migration before applying.
--
-- Three tables. Not one of them names a business module, a form or a role, and
-- adding a sixth EHS module adds nothing here. An approval route is ROWS, created
-- through the API by an admin who never touches code — which is the acceptance
-- criterion for the whole product, applied to workflow.
--
-- IMPORTANT, and learned the hard way in Phase 6: run this as the application's
-- role, or ALTER TABLE ... OWNER TO <app role> afterwards. Objects created by
-- postgres are not writable by the app user, and the failure appears much later
-- as "permission denied for table approval_tasks".
-- ---------------------------------------------------------------------------

BEGIN;

-- ---------------------------------------------------------------------------
-- 1. workflow_definitions — the approval route for one form.
--
--    Optional, and one per form. A form with no PUBLISHED, active route behaves
--    exactly as it did in Phase 7: handing it in parks the record at Submitted and
--    nothing else happens. That is deliberate. A near-miss card that needs no
--    sign-off should not be forced through one, and it means Phase 8 changes
--    nothing about forms that were working yesterday.
--
--    Draft/Published like a form definition, and for the same reason: editing a
--    route while approvals are in flight changes the rules mid-game. A submission
--    keeps the route it started under.
--
--    AuditableEntity — soft-deleted, because approval_tasks point at it.
-- ---------------------------------------------------------------------------
CREATE TABLE workflow_definitions (
    id                 uuid                     NOT NULL,
    form_id            uuid                     NOT NULL,
    code               character varying(50)    NOT NULL,
    name               character varying(150)   NOT NULL,
    description        character varying(500),
    status             character varying(20)    NOT NULL,
    is_active          boolean                  NOT NULL,
    published_at_utc   timestamp with time zone,
    published_by       uuid,
    created_at_utc     timestamp with time zone NOT NULL,
    created_by         uuid,
    modified_at_utc    timestamp with time zone,
    modified_by        uuid,
    is_deleted         boolean                  NOT NULL DEFAULT false,
    deleted_at_utc     timestamp with time zone,
    deleted_by         uuid,
    CONSTRAINT pk_workflow_definitions PRIMARY KEY (id),
    -- Restrict, not Cascade. Deleting a form that has a route should fail loudly;
    -- the configuration layer soft-deletes forms anyway.
    CONSTRAINT fk_workflow_definitions_form_definitions_form_id
        FOREIGN KEY (form_id) REFERENCES form_definitions (id) ON DELETE RESTRICT
);

CREATE UNIQUE INDEX ix_workflow_definitions_code
    ON workflow_definitions (code)
    WHERE is_deleted = false;

-- One route per form, enforced by the database rather than by a check in a service
-- that somebody will later call from a second place. Filtered, so a deleted route
-- does not block configuring a new one.
CREATE UNIQUE INDEX ix_workflow_definitions_form
    ON workflow_definitions (form_id)
    WHERE is_deleted = false;

-- ---------------------------------------------------------------------------
-- 2. workflow_steps — one approval in the route.
--
--    AuditedEntity, NOT AuditableEntity: steps are replaced wholesale on every
--    save, exactly like a form's fields, so soft-deleting would pile up a dead row
--    for every step an admin ever reordered.
--
--    sequence is a NUMBER, not a next_step_id chain. Phase 8 runs steps strictly
--    one after another and the unique index below enforces that, but the column
--    shape is what lets "two steps share a sequence and both must sign" arrive
--    later without migrating a single stored workflow.
--
--    condition_json is jsonb and holds the SAME ConditionGroup shape a form rule
--    stores, because it IS one. Reusing the Phase 6 rule engine rather than
--    inventing a routing language is the single biggest decision in this phase: an
--    admin who can write "show the injury section when the type is an injury" can
--    already write "route to the Plant Head when the risk score is above 15", and
--    both are evaluated by the same code against the same answers.
--
--    No foreign key to roles or users. A step points at them by id, but a role
--    being renamed or a person leaving must not cascade into deleting an approval
--    route — the admin needs to see the broken step and fix it.
-- ---------------------------------------------------------------------------
CREATE TABLE workflow_steps (
    id                      uuid                     NOT NULL,
    workflow_definition_id  uuid                     NOT NULL,
    sequence                integer                  NOT NULL,
    name                    character varying(150)   NOT NULL,
    instructions            character varying(1000),
    approver_kind           character varying(30)    NOT NULL,
    approver_role_id        uuid,
    approver_user_id        uuid,
    sla_days                integer,
    condition_json          jsonb,
    allow_self_approval     boolean                  NOT NULL,
    created_at_utc          timestamp with time zone NOT NULL,
    created_by              uuid,
    modified_at_utc         timestamp with time zone,
    modified_by             uuid,
    CONSTRAINT pk_workflow_steps PRIMARY KEY (id),
    CONSTRAINT fk_workflow_steps_workflow_definitions_workflow_definition_id
        FOREIGN KEY (workflow_definition_id)
        REFERENCES workflow_definitions (id) ON DELETE CASCADE
);

-- Two steps at the same position have no defined order while steps run strictly
-- one after another, so the database refuses it rather than resolving it
-- arbitrarily. When parallel steps arrive, THIS is the index that is deliberately
-- relaxed — rather than a behaviour somebody was already depending on by accident.
CREATE UNIQUE INDEX ix_workflow_steps_sequence
    ON workflow_steps (workflow_definition_id, sequence);

-- ---------------------------------------------------------------------------
-- 3. approval_tasks — the runtime instance of a step, for one submission.
--
--    Every applicable step is created the moment a submission is handed in, not
--    one at a time as the previous finishes. It costs a handful of rows and buys
--    the thing people actually ask for: the person who filed the report sees the
--    whole route ahead of them, and an auditor sees the route that was NOT taken,
--    because a step whose condition did not hold is recorded as Skipped with a
--    reason rather than omitted.
--
--    round is which attempt this belongs to: 1 for the first hand-in, 2 after a
--    send-back and resubmit. Without it a corrected incident shows two
--    contradictory sets of approvals on one timeline with no way to tell which
--    belonged to which attempt.
--
--    is_unassigned is true when the route asked for somebody the engine could not
--    find — usually a reporting-manager step for a person with no manager on file.
--    The task is still created and anyone with submission.approve can clear it.
--    Blocking instead would mean an incident going unreported because of a gap in
--    an HR record, and that trade is never worth making.
--
--    NOTE: there is no is_overdue column, on purpose. Overdue is computed from
--    due_at_utc whenever a task is read. A flag written by a nightly job is wrong
--    all day, and silently wrong for ever if the job stops.
-- ---------------------------------------------------------------------------
CREATE TABLE approval_tasks (
    id                      uuid                     NOT NULL,
    submission_id           uuid                     NOT NULL,
    workflow_step_id        uuid                     NOT NULL,
    workflow_definition_id  uuid                     NOT NULL,
    round                   integer                  NOT NULL,
    sequence                integer                  NOT NULL,
    step_name               character varying(150)   NOT NULL,
    status                  character varying(20)    NOT NULL,
    approver_kind           character varying(30)    NOT NULL,
    approver_role_id        uuid,
    assigned_to_user_id     uuid,
    is_unassigned           boolean                  NOT NULL,
    due_at_utc              timestamp with time zone,
    decided_by              uuid,
    decided_by_name         character varying(150),
    decided_at_utc          timestamp with time zone,
    decision                character varying(20),
    comment                 character varying(2000),
    skip_reason             character varying(500),
    created_at_utc          timestamp with time zone NOT NULL,
    created_by              uuid,
    modified_at_utc         timestamp with time zone,
    modified_by             uuid,
    is_deleted              boolean                  NOT NULL DEFAULT false,
    deleted_at_utc          timestamp with time zone,
    deleted_by              uuid,
    CONSTRAINT pk_approval_tasks PRIMARY KEY (id),
    CONSTRAINT fk_approval_tasks_form_submissions_submission_id
        FOREIGN KEY (submission_id) REFERENCES form_submissions (id) ON DELETE CASCADE,
    -- Restrict on the step and the route: something that has been used cannot be
    -- deleted out from under the approvals it produced. Publishing already freezes
    -- the steps, so this only fires on a hand-run DELETE.
    CONSTRAINT fk_approval_tasks_workflow_steps_workflow_step_id
        FOREIGN KEY (workflow_step_id) REFERENCES workflow_steps (id) ON DELETE RESTRICT,
    CONSTRAINT fk_approval_tasks_workflow_definitions_workflow_definition_id
        FOREIGN KEY (workflow_definition_id)
        REFERENCES workflow_definitions (id) ON DELETE RESTRICT
);

-- THE index. An inbox asks "what is Pending for me", and asks it on every page load
-- for every approver. Status leads because it is by far the most selective column:
-- after a year of history, Pending is a handful of rows out of tens of thousands.
CREATE INDEX ix_approval_tasks_inbox_user
    ON approval_tasks (status, assigned_to_user_id);

-- The same question for a role step, where there is no assignee.
CREATE INDEX ix_approval_tasks_inbox_role
    ON approval_tasks (status, approver_role_id);

-- The timeline on one submission: every round, in order.
CREATE INDEX ix_approval_tasks_submission
    ON approval_tasks (submission_id, round, sequence);

COMMIT;

-- ---------------------------------------------------------------------------
-- Permissions used by this phase. They already exist in the seed from Phase 1 —
-- workflow.read, workflow.write and submission.approve — so Phase 8 adds no
-- permission rows. It only starts enforcing the two workflow ones.
--
-- Worth restating, because it is the security rule for the whole product:
-- permissions arrive as "perm" claims in the JWT and are checked by an
-- authorization policy on every endpoint. WHICH approvals a caller may see and
-- decide is then worked out server-side from that validated token — the roles they
-- hold, whether the task names them, and whether they are the person who filed it.
-- Nothing Angular sends is trusted, and the canDecide flag it renders is the
-- server's own answer, recomputed and re-checked when a decision is posted.
-- ---------------------------------------------------------------------------
