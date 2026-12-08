import { ConditionGroup, FormRule, RuleActionItem } from '../forms/rules';

/**
 * The definition contract — the payload GET /api/forms/{id}/definition returns and
 * PUT accepts.
 *
 * This is the only thing DynamicFormRenderer knows about. It has no idea what a
 * Safety Monthly Report is, and it never will: a form is sections of rows of
 * fields, and a field is a component type plus its settings.
 */

/** Mirrors Domain/Enums/ComponentType.cs, serialised camelCase. */
export type ComponentType =
  | 'textbox'
  | 'textarea'
  | 'number'
  | 'decimal'
  | 'date'
  | 'dropdown'
  | 'checkbox'
  | 'radio'
  | 'table'
  | 'user';

export const COMPONENT_TYPES: readonly ComponentType[] = [
  'textbox',
  'textarea',
  'number',
  'decimal',
  'date',
  'dropdown',
  'checkbox',
  'radio',
  'table',
  'user',
] as const;

export interface FieldValidation {
  minLength?: number | null;
  maxLength?: number | null;
  minimum?: number | null;
  maximum?: number | null;
  decimalPlaces?: number | null;
}

export interface FieldOption {
  value: string;
  label: string;

  /**
   * Phase 10 — for a list that hangs off another (Sub-area under Area): the code
   * of the parent-list value this option belongs to.
   */
  parentValue?: string | null;
}

/**
 * Settings that only mean something to a table or to one of its columns. Both
 * shapes share one object because they share one storage column — splitting them
 * would mean the client picking a shape from the component type, and getting it
 * wrong the first time a column's type changed.
 */
export interface TableConfig {
  /**
   * Table: rows present when the form opens.
   *
   * A seed count, not a requirement — a table becomes mandatory by being marked
   * required or by a rule requiring it, the same as any other field.
   */
  minRows?: number | null;

  /** Table: refuses an add beyond this many rows. Null means no ceiling. */
  maxRows?: number | null;

  allowAddRows?: boolean;
  allowDeleteRows?: boolean;

  /** Table: "Add material", rather than a generic "Add row". */
  addRowLabel?: string | null;

  /** Column: sums this column under the grid. Numeric columns only. */
  showTotal?: boolean;
}

export interface FormFieldDefinition {
  id: string;
  componentType: ComponentType;

  /** The key this field's answer is stored under. Permanent once created. */
  fieldName: string;

  label: string;
  placeholder?: string | null;
  helpText?: string | null;
  defaultValue?: string | null;

  isRequired: boolean;
  isReadOnly: boolean;
  isHidden: boolean;

  /** Width in a 12-column grid. */
  columnSpan: number;
  displayOrder: number;

  masterCode?: string | null;

  /** Already resolved by the server — no per-dropdown request needed. */
  options: FieldOption[];

  validation: FieldValidation;

  table: TableConfig;

  /**
   * The columns, when componentType is 'table'. Empty otherwise, and never more
   * than one level deep — the server refuses a table inside a table.
   */
  columns: FormFieldDefinition[];

  /** The formula this field computes itself from, or null. */
  formula?: string | null;

  /**
   * True when a formula drives this field. Read this rather than re-deriving it
   * from `formula`, so a later phase can add another reason a field is computed
   * without every client learning about it.
   */
  isCalculated: boolean;

  /**
   * Phase 10 — cascading choice: the field whose answer narrows this one's
   * options. Inside a table it may be a column of the same row.
   */
  dependsOn?: string | null;

  /** Phase 10 — a User field offers only people holding this role. */
  userRoleId?: string | null;
  userRoleName?: string | null;
}

export interface FormRowDefinition {
  id: string;
  displayOrder: number;
  fields: FormFieldDefinition[];
}

export interface FormSectionDefinition {
  id: string;
  code: string;
  title: string;
  description?: string | null;
  displayOrder: number;
  isCollapsible: boolean;
  isCollapsedByDefault: boolean;
  rows: FormRowDefinition[];
}

export interface FormDefinitionContract {
  id: string;
  moduleId: string;
  moduleCode: string;
  moduleName: string;
  code: string;
  name: string;
  description?: string | null;
  instructions?: string | null;
  status: 'draft' | 'published';
  isActive: boolean;
  canEditStructure: boolean;
  canAcceptSubmissions: boolean;
  sections: FormSectionDefinition[];
  fieldCount: number;

  /**
   * Phase 9 — draw the sections as tabs rather than one under another. Absent
   * means false: the server leaves it out of the JSON when it is off, so records
   * filed before Phase 9 keep matching their snapshots.
   */
  showSectionsAsTabs?: boolean;

  /**
   * The rules, in the order they are applied. Part of the definition because the
   * renderer cannot draw the form correctly without them — a field a rule hides on
   * load must never flash into view first.
   */
  rules: FormRule[];
}

// ---------------------------------------------------------------------------
// Write shape — what the Phase 4 builder will PUT. The whole structure at once.
// ---------------------------------------------------------------------------

export interface SaveFieldRequest {
  componentType: ComponentType;
  fieldName: string;
  label: string;
  placeholder?: string | null;
  helpText?: string | null;
  defaultValue?: string | null;
  isRequired: boolean;
  isReadOnly: boolean;
  isHidden: boolean;
  columnSpan: number;
  displayOrder: number;
  masterCode?: string | null;
  staticOptions: FieldOption[];
  validation: FieldValidation;
  table: TableConfig;
  columns: SaveFieldRequest[];

  /** A formula, on a number or decimal field only. */
  formula?: string | null;

  /** Phase 10 — cascading choice. */
  dependsOn?: string | null;

  /** Phase 10 — User field limited to a role. */
  userRoleId?: string | null;
}

export interface SaveRowRequest {
  displayOrder: number;
  fields: SaveFieldRequest[];
}

export interface SaveSectionRequest {
  code: string;
  title: string;
  description?: string | null;
  displayOrder: number;
  isCollapsible: boolean;
  isCollapsedByDefault: boolean;
  rows: SaveRowRequest[];
}

export interface SaveFormStructureRequest {
  sections: SaveSectionRequest[];

  /**
   * Rules travel with the structure, in the same call. Separately would mean a
   * window where a form has new fields and old rules pointing at names that no
   * longer exist.
   */
  rules: SaveRuleRequest[];

  /** Phase 9. Omitted or null leaves the current setting alone. */
  showSectionsAsTabs?: boolean | null;
}

export interface SaveRuleRequest {
  code: string;
  name: string;
  description?: string | null;
  priority: number;
  isActive: boolean;
  condition: ConditionGroup;
  actions: RuleActionItem[];
}

/**
 * Turns a read contract back into the write shape, so an existing form can be
 * loaded into an editor and saved again without losing anything.
 *
 * Options need care: the contract carries RESOLVED options, so a master-backed
 * field must send its masterCode and an empty list — sending the resolved values
 * as fixed options would silently freeze a live master list into the form.
 */
export function toSaveRequest(contract: FormDefinitionContract): SaveFormStructureRequest {
  return {
    rules: (contract.rules ?? []).map((rule) => ({
      code: rule.code,
      name: rule.name,
      description: rule.description ?? null,
      priority: rule.priority,
      isActive: rule.isActive,
      condition: rule.condition,
      actions: rule.actions,
    })),
    sections: contract.sections.map((section) => ({
      code: section.code,
      title: section.title,
      description: section.description ?? null,
      displayOrder: section.displayOrder,
      isCollapsible: section.isCollapsible,
      isCollapsedByDefault: section.isCollapsedByDefault,
      rows: section.rows.map((row) => ({
        displayOrder: row.displayOrder,
        fields: row.fields.map((field) => ({
          componentType: field.componentType,
          fieldName: field.fieldName,
          label: field.label,
          placeholder: field.placeholder ?? null,
          helpText: field.helpText ?? null,
          defaultValue: field.defaultValue ?? null,
          isRequired: field.isRequired,
          isReadOnly: field.isReadOnly,
          isHidden: field.isHidden,
          columnSpan: field.columnSpan,
          displayOrder: field.displayOrder,
          masterCode: field.masterCode ?? null,
          staticOptions: field.masterCode ? [] : field.options,
          validation: field.validation,
          formula: field.formula ?? null,
          dependsOn: field.dependsOn ?? null,
          userRoleId: field.userRoleId ?? null,
          table: field.table ?? {},

          // One level, never recursive past it: the server refuses a table inside
          // a table, so a column's own columns are always empty.
          columns: (field.columns ?? []).map((column) => ({
            componentType: column.componentType,
            fieldName: column.fieldName,
            label: column.label,
            placeholder: column.placeholder ?? null,
            helpText: column.helpText ?? null,
            defaultValue: column.defaultValue ?? null,
            isRequired: column.isRequired,
            isReadOnly: column.isReadOnly,
            isHidden: column.isHidden,
            columnSpan: column.columnSpan,
            displayOrder: column.displayOrder,
            masterCode: column.masterCode ?? null,
            staticOptions: column.masterCode ? [] : column.options,
            validation: column.validation,
            formula: column.formula ?? null,
            dependsOn: column.dependsOn ?? null,
            userRoleId: column.userRoleId ?? null,
            table: column.table ?? {},
            columns: [],
          })),
        })),
      })),
    })),
  };
}
