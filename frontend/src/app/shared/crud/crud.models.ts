import { Observable } from 'rxjs';

/**
 * The metadata that drives every admin list-and-edit screen.
 *
 * Modules, Forms, Master Lists and Master Values are four configuration objects
 * over ONE component — the same principle the form engine itself runs on, applied
 * to the admin area. Adding another configuration screen in a later phase means
 * writing another config, not another table and another dialog.
 *
 * Note the deliberate boundary: these configs are TypeScript, evaluated at build
 * time, and describe screens that are part of the product. They are NOT the
 * database-stored form definitions the Phase 3 renderer consumes — that is a
 * different input with sections, rules, tables and calculations.
 *
 * T defaults to `any` on purpose: a config carries callbacks that take a row, which
 * makes T contravariant, so `CrudResourceConfig<Module>` would not be assignable to
 * a component input typed with a concrete row type. Pages still declare their own T
 * and keep full type-checking inside the config they write.
 */

export type CrudColumnType = 'text' | 'code' | 'number' | 'boolean' | 'date' | 'status';

export interface CrudColumn<T = any> {
  key: string;
  header: string;
  type?: CrudColumnType;
  sortable?: boolean;
  align?: 'start' | 'end';

  /** Dropped below the small breakpoint to keep the table readable on a phone. */
  secondary?: boolean;

  /** Derived display value; defaults to row[key]. */
  value?: (row: T) => string | number | boolean | null | undefined;

  /** For type 'status': which tone the chip takes. */
  tone?: (row: T) => CrudTone;
}

export type CrudTone = 'neutral' | 'success' | 'muted' | 'warn';

export type CrudFieldType = 'text' | 'textarea' | 'number' | 'checkbox' | 'select';

export interface CrudSelectOption {
  value: string | number;
  label: string;
}

export interface CrudField {
  key: string;
  label: string;
  type: CrudFieldType;
  required?: boolean;
  maxLength?: number;
  minLength?: number;
  min?: number;
  max?: number;
  rows?: number;
  hint?: string;
  placeholder?: string;
  defaultValue?: unknown;

  /**
   * Shown only while creating. Codes use this: they are the stable key other rows
   * and URLs point at, so they are set once and then read-only.
   */
  createOnly?: boolean;

  /**
   * Static options, or a loader called when the dialog opens.
   *
   * The loader receives the value being edited so it can keep an option that no
   * longer belongs in the list. A dropdown that offers only ACTIVE rows would
   * otherwise render blank when editing a record that points at a deactivated one,
   * and then fail its own required validation.
   */
  options?:
    | CrudSelectOption[]
    | ((value: Record<string, unknown>) => Observable<CrudSelectOption[]>);

  /** Half-width fields pair up on a wide dialog and stack on a narrow one. */
  width?: 'full' | 'half';

  /** Live-normalises what the user types, e.g. a code preview. */
  transform?: (raw: string) => string;
}

export interface CrudRowAction<T = any> {
  id: string;
  label: string;
  icon: string;

  /** Permission the caller needs; the server enforces it again regardless. */
  permission?: string;

  visible?: (row: T) => boolean;

  /** Return a question to confirm first, or null to run immediately. */
  confirm?: (row: T) => string | null;

  run: (row: T) => Observable<unknown>;
  successMessage?: (row: T) => string;
}

export interface CrudResourceConfig<T = any> {
  title: string;
  subtitle?: string;

  /** Singular, lower case: "module", "master list". Used in buttons and messages. */
  itemLabel: string;

  /** API path relative to the tenant's base URL, e.g. "/modules". */
  endpoint: string;

  permissions: { read: string; write: string };

  columns: CrudColumn<T>[];
  fields: CrudField[];

  defaultSort?: { key: string; desc?: boolean };
  searchPlaceholder?: string;
  emptyMessage?: string;

  rowActions?: CrudRowAction<T>[];

  canEdit?: (row: T) => boolean;
  canDelete?: (row: T) => boolean;

  /** Row -> dialog value. Defaults to the row itself. */
  toFormValue?: (row: T) => Record<string, unknown>;

  /** Dialog value -> request body. Defaults to the value itself. */
  toCreatePayload?: (value: Record<string, unknown>) => unknown;
  toUpdatePayload?: (value: Record<string, unknown>, row: T) => unknown;

  /** Extra query string sent with every list call (filters). */
  extraQuery?: () => Record<string, unknown>;

  /** Clicking a row navigates here — used to drill into a list's values. */
  rowLink?: (row: T) => unknown[] | null;

  /** Rendered above the title when this screen is nested. */
  backLink?: { label: string; commands: unknown[] };

  /** Called after any successful create, update, delete or row action. */
  onChanged?: () => void;
}
