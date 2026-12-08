-- ---------------------------------------------------------------------------
-- Phase 7 — Submissions, Attachments & History
--
-- A hand-checked transcription of what "dotnet ef migrations add Phase7Submissions"
-- should produce. Diff it against the generated migration before applying.
--
-- Five tables. Not one of them names a business module, and adding a sixth EHS
-- module adds nothing here — which is the whole point.
--
-- IMPORTANT, and learned the hard way in Phase 6: run this as the application's
-- role, or ALTER TABLE ... OWNER TO <app role> afterwards. Objects created by
-- postgres are not writable by the app user, and the failure appears much later
-- as "permission denied for table form_submissions".
-- ---------------------------------------------------------------------------

BEGIN;

-- ---------------------------------------------------------------------------
-- 1. form_snapshots — a frozen copy of one form's structure.
--
--    The engine lets an admin revert a published form to draft, edit it and
--    publish again. Rename daysLost to daysAbsent and every incident report
--    already filed still holds its answer under the old key: the data is there,
--    nothing knows how to show it. Every system that skips this discovers it the
--    same way — an auditor opens a two-year-old record and half of it is blank.
--
--    A table rather than a column on the submission because a thousand reports
--    filed against an unchanged form would otherwise carry a thousand identical
--    copies. Here they share one row, found by the hash of the structure itself,
--    so a snapshot only costs anything when somebody actually edits the form.
--
--    AuditedEntity: written once, never updated, never deleted while a
--    submission points at it.
-- ---------------------------------------------------------------------------
CREATE TABLE form_snapshots (
    id                 uuid                     NOT NULL,
    form_id            uuid                     NOT NULL,
    structure_hash     character varying(64)    NOT NULL,
    contract_json      jsonb                    NOT NULL,
    form_code          character varying(50)    NOT NULL,
    form_name          character varying(150)   NOT NULL,
    created_at_utc     timestamp with time zone NOT NULL,
    created_by         uuid,
    modified_at_utc    timestamp with time zone,
    modified_by        uuid,
    CONSTRAINT pk_form_snapshots PRIMARY KEY (id),
    CONSTRAINT fk_form_snapshots_form_definitions_form_id
        FOREIGN KEY (form_id) REFERENCES form_definitions (id) ON DELETE RESTRICT
);

-- The de-duplication itself: one row per distinct structure per form.
CREATE UNIQUE INDEX ix_form_snapshots_form_hash
    ON form_snapshots (form_id, structure_hash);

-- ---------------------------------------------------------------------------
-- 2. form_submissions — every filled-in form in the product.
--
--    There is no incident_reports table and there never will be. The spec forbids
--    a physical table per business module, and it is right to: a new module would
--    mean a migration, an entity, a repository and a controller.
--
--    The alternative to a table per module is usually one row per ANSWER. That is
--    worse: reading one submission becomes a join returning forty rows, and
--    "incidents in Plant 1 last month" becomes a self-join per field. So answers
--    live in one jsonb column — the one place in this engine where jsonb earns
--    its place:
--      * one row per submission, read and written in one operation;
--      * PostgreSQL can index and query INSIDE it (see the optional GIN index
--        at the bottom), so reporting is possible without a schema change;
--      * the shape is already defined, by the form definition.
--
--    calculated_json is separate from answers_json on purpose: a total must never
--    be mistaken for something a person typed, and the values in it are the
--    SERVER's, computed from the definition. Whatever the browser sent for a
--    calculated field is discarded on the way in.
--
--    reference_number is NULL until submitted. Numbering drafts would burn a
--    number every time somebody opened a form and wandered off, and gaps in an
--    incident register are the kind of thing an auditor asks about for twenty
--    minutes. PostgreSQL treats NULLs as distinct in a unique index, so any
--    number of drafts coexist under it.
-- ---------------------------------------------------------------------------
CREATE TABLE form_submissions (
    id                 uuid                     NOT NULL,
    reference_number   character varying(80),
    title              character varying(200),
    form_id            uuid                     NOT NULL,
    module_id          uuid                     NOT NULL,
    snapshot_id        uuid,
    status             character varying(30)    NOT NULL,
    answers_json       jsonb                    NOT NULL,
    calculated_json    jsonb                    NOT NULL,
    submitted_by       uuid                     NOT NULL,
    submitted_at_utc   timestamp with time zone,
    comment            character varying(2000),
    created_at_utc     timestamp with time zone NOT NULL,
    created_by         uuid,
    modified_at_utc    timestamp with time zone,
    modified_by        uuid,
    is_deleted         boolean                  NOT NULL DEFAULT false,
    deleted_at_utc     timestamp with time zone,
    deleted_by         uuid,
    CONSTRAINT pk_form_submissions PRIMARY KEY (id),

    -- RESTRICT, not CASCADE. Deleting a form that has submissions must fail
    -- loudly rather than quietly taking two years of incident reports with it.
    CONSTRAINT fk_form_submissions_form_definitions_form_id
        FOREIGN KEY (form_id) REFERENCES form_definitions (id) ON DELETE RESTRICT,
    CONSTRAINT fk_form_submissions_modules_module_id
        FOREIGN KEY (module_id) REFERENCES modules (id) ON DELETE RESTRICT,
    CONSTRAINT fk_form_submissions_form_snapshots_snapshot_id
        FOREIGN KEY (snapshot_id) REFERENCES form_snapshots (id) ON DELETE RESTRICT
);

-- Filtered on is_deleted so a soft-deleted draft does not hold a number hostage.
CREATE UNIQUE INDEX ix_form_submissions_reference_number
    ON form_submissions (reference_number)
    WHERE is_deleted = false;

-- The three lists the product actually shows, in the order they filter.
-- Composite rather than single-column: PostgreSQL can use the leading columns of
-- a composite index, but cannot combine three separate ones as cheaply.
CREATE INDEX ix_form_submissions_submitted_by
    ON form_submissions (submitted_by, created_at_utc);

CREATE INDEX ix_form_submissions_module_status
    ON form_submissions (module_id, status, created_at_utc);

CREATE INDEX ix_form_submissions_form_status
    ON form_submissions (form_id, status, created_at_utc);

-- ---------------------------------------------------------------------------
-- 3. submission_attachments — metadata only. The bytes are in the file store.
--
--    storage_key is a GENERATED name, never the user's. A filename that arrives
--    over HTTP is attacker-controlled — "../../appsettings.json" is a valid
--    string — and sanitising your way out of that is a game you eventually lose.
--
--    content_hash is SHA-256 of what was actually written: it proves a file has
--    not changed since it was attached, and it spots the same photo uploaded
--    four times.
-- ---------------------------------------------------------------------------
CREATE TABLE submission_attachments (
    id                 uuid                     NOT NULL,
    submission_id      uuid                     NOT NULL,
    field_name         character varying(64),
    file_name          character varying(260)   NOT NULL,
    storage_key        character varying(200)   NOT NULL,
    content_type       character varying(150)   NOT NULL,
    size_bytes         bigint                   NOT NULL,
    content_hash       character varying(64)    NOT NULL,
    created_at_utc     timestamp with time zone NOT NULL,
    created_by         uuid,
    modified_at_utc    timestamp with time zone,
    modified_by        uuid,
    is_deleted         boolean                  NOT NULL DEFAULT false,
    deleted_at_utc     timestamp with time zone,
    deleted_by         uuid,
    CONSTRAINT pk_submission_attachments PRIMARY KEY (id),
    CONSTRAINT fk_submission_attachments_form_submissions_submission_id
        FOREIGN KEY (submission_id) REFERENCES form_submissions (id) ON DELETE CASCADE
);

CREATE INDEX ix_submission_attachments_submission_id
    ON submission_attachments (submission_id);

-- Finding the row that owns a file, from the file. Needed by any orphan sweep:
-- bytes in the store with no row pointing at them.
CREATE UNIQUE INDEX ix_submission_attachments_storage_key
    ON submission_attachments (storage_key);

-- ---------------------------------------------------------------------------
-- 4. submission_events — the history. Append-only: nothing updates or deletes a
--    row here, which is exactly what makes it worth trusting.
--
--    actor_name is denormalised on purpose. A history entry that renders
--    "Deleted user" two years later has lost the thing it was written down for.
--
--    No is_deleted, no modified_*: an event did or did not happen.
-- ---------------------------------------------------------------------------
CREATE TABLE submission_events (
    id                 uuid                     NOT NULL,
    submission_id      uuid                     NOT NULL,
    event_type         character varying(30)    NOT NULL,
    from_status        character varying(30),
    to_status          character varying(30),
    actor_id           uuid,
    actor_name         character varying(150)   NOT NULL,
    occurred_at_utc    timestamp with time zone NOT NULL,
    detail             character varying(2000),
    CONSTRAINT pk_submission_events PRIMARY KEY (id),
    CONSTRAINT fk_submission_events_form_submissions_submission_id
        FOREIGN KEY (submission_id) REFERENCES form_submissions (id) ON DELETE CASCADE
);

-- One timeline per submission, oldest first. The only way this table is read.
CREATE INDEX ix_submission_events_submission
    ON submission_events (submission_id, occurred_at_utc);

-- ---------------------------------------------------------------------------
-- 5. submission_counters — the running number behind INCIDENT_REPORT-2026-000042.
--
--    A table rather than a PostgreSQL sequence, because a sequence would have to
--    be CREATEd for every form an admin adds: dynamic DDL issued by application
--    code at runtime, which is a thing to avoid on principle and a thing your DBA
--    will ask about on a multi-tenant deployment.
--
--    A table rather than SELECT MAX(...) + 1, because that is a race — two
--    operators hitting Submit in the same second both read 41. The service uses
--    INSERT ... ON CONFLICT DO UPDATE ... RETURNING, which PostgreSQL executes
--    atomically, so the second caller waits and gets 43.
--
--    Per form AND per year: that is how a plant files paper, and a single global
--    counter tells anyone reading a reference number how many incidents you have
--    had — the kind of thing that ends up in a tender document.
-- ---------------------------------------------------------------------------
CREATE TABLE submission_counters (
    form_id            uuid    NOT NULL,
    year               integer NOT NULL,
    last_value         integer NOT NULL,
    CONSTRAINT pk_submission_counters PRIMARY KEY (form_id, year)
);

COMMIT;

-- ---------------------------------------------------------------------------
-- OPTIONAL, and not part of the migration.
--
-- A GIN index makes queries INTO the answers fast:
--
--     SELECT * FROM form_submissions WHERE answers_json @> '{"area":"PLANT_1"}';
--
-- It is left out of the migration deliberately. A GIN index on a wide jsonb
-- column costs real write throughput, and until a tenant has reporting queries
-- worth measuring, paying for it on every insert is a guess. Add it when the
-- query exists:
--
--     CREATE INDEX ix_form_submissions_answers
--         ON form_submissions USING gin (answers_json jsonb_path_ops);
-- ---------------------------------------------------------------------------
