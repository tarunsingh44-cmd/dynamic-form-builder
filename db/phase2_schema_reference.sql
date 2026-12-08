-- ---------------------------------------------------------------------------
-- mySetu Dynamic Form Engine — Phase 2 reference schema (configuration tables)
--
-- SOURCE OF TRUTH IS EF CORE. Hand-checked transcription of what
-- `dotnet ef migrations add Phase2Configuration` produces from the entity
-- configurations in Persistence/Configurations. Provided so the shape can be
-- reviewed, and validated, without the .NET toolchain.
--
-- Four tables hold every module, every form and every master list the product will
-- ever have. There is no table per business module, and there will not be one.
-- ---------------------------------------------------------------------------

BEGIN;

-- ---------------------------------------------------------------------------
-- modules — "Safety Monthly Report", "Vehicle Inspection", ...
-- Each row is a module. No matching C# class, no Angular component, no table.
-- ---------------------------------------------------------------------------
CREATE TABLE modules (
    id              uuid NOT NULL,
    code            character varying(50)  NOT NULL,
    name            character varying(150) NOT NULL,
    description     character varying(500),
    icon            character varying(60),
    display_order   integer NOT NULL DEFAULT 0,
    is_active       boolean NOT NULL DEFAULT true,
    created_at_utc  timestamptz NOT NULL,
    created_by      uuid,
    modified_at_utc timestamptz,
    modified_by     uuid,
    is_deleted      boolean NOT NULL DEFAULT false,
    deleted_at_utc  timestamptz,
    deleted_by      uuid,
    CONSTRAINT pk_modules PRIMARY KEY (id)
);

-- Unique among LIVE rows only. Soft-deleting a module must not permanently burn
-- its code: an admin who deletes "VEHICLE_INSPECTION" can recreate it.
CREATE UNIQUE INDEX ix_modules_code
    ON modules (code)
    WHERE is_deleted = false;

CREATE INDEX ix_modules_is_active_display_order
    ON modules (is_active, display_order);

-- ---------------------------------------------------------------------------
-- form_definitions — a form inside a module.
-- Phase 3 hangs sections/rows/fields off this row; Phase 6 a workflow;
-- Phase 7 submissions reference it. Status is text, not an integer, because
-- people read configuration tables.
-- ---------------------------------------------------------------------------
CREATE TABLE form_definitions (
    id               uuid NOT NULL,
    module_id        uuid NOT NULL,
    code             character varying(50)  NOT NULL,
    name             character varying(150) NOT NULL,
    description      character varying(500),
    instructions     character varying(2000),
    status           character varying(20) NOT NULL DEFAULT 'Draft',
    is_active        boolean NOT NULL DEFAULT true,
    display_order    integer NOT NULL DEFAULT 0,
    published_at_utc timestamptz,
    published_by     uuid,
    created_at_utc   timestamptz NOT NULL,
    created_by       uuid,
    modified_at_utc  timestamptz,
    modified_by      uuid,
    is_deleted       boolean NOT NULL DEFAULT false,
    deleted_at_utc   timestamptz,
    deleted_by       uuid,
    CONSTRAINT pk_form_definitions PRIMARY KEY (id),
    -- Restrict, not cascade: deleting a module must never silently take its forms
    -- (and, from Phase 7, the submissions that point at them) with it.
    CONSTRAINT fk_form_definitions_modules_module_id
        FOREIGN KEY (module_id) REFERENCES modules (id) ON DELETE RESTRICT
);

-- Codes are unique per module, not globally: two modules may each have MONTHLY.
CREATE UNIQUE INDEX ix_form_definitions_module_id_code
    ON form_definitions (module_id, code)
    WHERE is_deleted = false;

CREATE INDEX ix_form_definitions_status_is_active
    ON form_definitions (status, is_active);

CREATE INDEX ix_form_definitions_module_id
    ON form_definitions (module_id);

-- ---------------------------------------------------------------------------
-- masters / master_items — every list an admin maintains.
-- Department, Incident Type, Training Type and Work Permit Type are ROWS here,
-- not tables. From Phase 3 a dropdown points at a master by code.
-- ---------------------------------------------------------------------------
CREATE TABLE masters (
    id              uuid NOT NULL,
    code            character varying(50)  NOT NULL,
    name            character varying(150) NOT NULL,
    description     character varying(500),
    is_active       boolean NOT NULL DEFAULT true,
    created_at_utc  timestamptz NOT NULL,
    created_by      uuid,
    modified_at_utc timestamptz,
    modified_by     uuid,
    is_deleted      boolean NOT NULL DEFAULT false,
    deleted_at_utc  timestamptz,
    deleted_by      uuid,
    CONSTRAINT pk_masters PRIMARY KEY (id)
);

CREATE UNIQUE INDEX ix_masters_code
    ON masters (code)
    WHERE is_deleted = false;

CREATE TABLE master_items (
    id              uuid NOT NULL,
    master_id       uuid NOT NULL,
    code            character varying(50)  NOT NULL,
    label           character varying(200) NOT NULL,
    display_order   integer NOT NULL DEFAULT 0,
    is_active       boolean NOT NULL DEFAULT true,
    created_at_utc  timestamptz NOT NULL,
    created_by      uuid,
    modified_at_utc timestamptz,
    modified_by     uuid,
    is_deleted      boolean NOT NULL DEFAULT false,
    deleted_at_utc  timestamptz,
    deleted_by      uuid,
    CONSTRAINT pk_master_items PRIMARY KEY (id),
    CONSTRAINT fk_master_items_masters_master_id
        FOREIGN KEY (master_id) REFERENCES masters (id) ON DELETE CASCADE
);

CREATE UNIQUE INDEX ix_master_items_master_id_code
    ON master_items (master_id, code)
    WHERE is_deleted = false;

-- Exactly the shape the lookup endpoint reads: one master, active rows, in order.
CREATE INDEX ix_master_items_master_id_is_active_display_order
    ON master_items (master_id, is_active, display_order);

COMMIT;
