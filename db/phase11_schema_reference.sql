-- ---------------------------------------------------------------------------
-- Phase 11 — module forms as tabs
--
-- A hand-checked transcription of what
--   dotnet ef migrations add Phase11ModuleFormTabs
-- should produce. Diff it against the generated migration before applying.
--
-- One column. A module can now ask for its published forms to be drawn as a strip
-- of tabs above the form, so a person switches between them like the pages of one
-- report (the legacy Safety Monthly Report). Presentation only: every form keeps
-- its own definition and its own submissions. False for every existing module, so
-- nothing that worked yesterday looks different today.
--
-- Run as the application's role, or ALTER TABLE ... OWNER TO <app role> afterwards.
-- ---------------------------------------------------------------------------

BEGIN;

ALTER TABLE modules
    ADD show_forms_as_tabs boolean NOT NULL DEFAULT FALSE;

COMMIT;
