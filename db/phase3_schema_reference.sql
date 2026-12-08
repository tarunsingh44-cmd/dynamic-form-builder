-- ---------------------------------------------------------------------------
-- mySetu Dynamic Form Engine — Phase 3 reference schema (form structure)
--
-- SOURCE OF TRUTH IS EF CORE. Hand-checked transcription of what
-- `dotnet ef migrations add Phase3Structure` produces.
--
-- Three tables describe the shape of every form the product will ever have.
-- "Vehicle Number" is a row in form_fields, not a column anywhere.
--
-- NOTE the absence of is_deleted on all three. These rows are REPLACED wholesale
-- every time the builder saves (see Domain/Common/AuditedEntity.cs), and nothing
-- points at them by id — a submission records answers against the field NAME. Soft
-- deleting would accumulate a dead row for every field an admin ever moved.
-- ---------------------------------------------------------------------------

BEGIN;

-- ---------------------------------------------------------------------------
-- form_sections — "Man Power", "Accident / Incident". Tabs in the legacy report;
-- rows here.
-- ---------------------------------------------------------------------------
CREATE TABLE form_sections (
    id                       uuid NOT NULL,
    form_definition_id       uuid NOT NULL,
    code                     character varying(50)  NOT NULL,
    title                    character varying(150) NOT NULL,
    description              character varying(500),
    display_order            integer NOT NULL DEFAULT 0,
    is_collapsible           boolean NOT NULL DEFAULT false,
    is_collapsed_by_default  boolean NOT NULL DEFAULT false,
    created_at_utc           timestamptz NOT NULL,
    created_by               uuid,
    modified_at_utc          timestamptz,
    modified_by              uuid,
    CONSTRAINT pk_form_sections PRIMARY KEY (id),
    CONSTRAINT fk_form_sections_form_definitions_form_definition_id
        FOREIGN KEY (form_definition_id) REFERENCES form_definitions (id) ON DELETE CASCADE
);

CREATE UNIQUE INDEX ix_form_sections_form_definition_id_code
    ON form_sections (form_definition_id, code);

CREATE INDEX ix_form_sections_form_definition_id_display_order
    ON form_sections (form_definition_id, display_order);

-- ---------------------------------------------------------------------------
-- form_rows — one horizontal line inside a section. Fields claim columns of 12.
--
-- A row is its own table rather than a number on the field so the Phase 4 builder
-- can move a field between rows with a foreign key change instead of renumbering
-- everybody.
-- ---------------------------------------------------------------------------
CREATE TABLE form_rows (
    id               uuid NOT NULL,
    form_section_id  uuid NOT NULL,
    display_order    integer NOT NULL DEFAULT 0,
    created_at_utc   timestamptz NOT NULL,
    created_by       uuid,
    modified_at_utc  timestamptz,
    modified_by      uuid,
    CONSTRAINT pk_form_rows PRIMARY KEY (id),
    CONSTRAINT fk_form_rows_form_sections_form_section_id
        FOREIGN KEY (form_section_id) REFERENCES form_sections (id) ON DELETE CASCADE
);

CREATE INDEX ix_form_rows_form_section_id_display_order
    ON form_rows (form_section_id, display_order);

-- ---------------------------------------------------------------------------
-- form_fields — every input on every form.
--
-- component_type is text (Textbox, Dropdown, ...) so the table reads as a form.
-- static_options and validation are JSONB: sparse per-type bags, not columns —
-- min_length means nothing on a checkbox, minimum means nothing on text.
-- ---------------------------------------------------------------------------
CREATE TABLE form_fields (
    id                  uuid NOT NULL,
    form_definition_id  uuid NOT NULL,
    form_row_id         uuid NOT NULL,
    component_type      character varying(30)  NOT NULL,
    field_name          character varying(64)  NOT NULL,
    label               character varying(200) NOT NULL,
    placeholder         character varying(200),
    help_text           character varying(500),
    default_value       character varying(500),
    is_required         boolean NOT NULL DEFAULT false,
    is_read_only        boolean NOT NULL DEFAULT false,
    is_hidden           boolean NOT NULL DEFAULT false,
    column_span         integer NOT NULL DEFAULT 12,
    display_order       integer NOT NULL DEFAULT 0,
    master_code         character varying(50),
    static_options_json jsonb,
    validation_json     jsonb,
    created_at_utc      timestamptz NOT NULL,
    created_by          uuid,
    modified_at_utc     timestamptz,
    modified_by         uuid,
    CONSTRAINT pk_form_fields PRIMARY KEY (id),
    CONSTRAINT fk_form_fields_form_definitions_form_definition_id
        FOREIGN KEY (form_definition_id) REFERENCES form_definitions (id) ON DELETE CASCADE,
    CONSTRAINT fk_form_fields_form_rows_form_row_id
        FOREIGN KEY (form_row_id) REFERENCES form_rows (id) ON DELETE CASCADE
);

-- THE constraint that matters. Two fields sharing a name on one form would mean
-- one silently overwriting the other's answer on every submission.
CREATE UNIQUE INDEX ix_form_fields_form_definition_id_field_name
    ON form_fields (form_definition_id, field_name);

CREATE INDEX ix_form_fields_form_row_id_display_order
    ON form_fields (form_row_id, display_order);

COMMIT;
