import {
  ComponentType,
  FieldOption,
  FieldValidation,
  SaveFieldRequest,
  TableConfig,
} from '../../../../core/models/form-structure.models';
import { ConditionGroup, RuleActionItem } from '../../../../core/forms/rules';

/**
 * The builder's working copy.
 *
 * It is NOT the save contract, and the difference is deliberate:
 *
 * - Every node carries a `uid`. It exists only in the browser, never reaches the
 *   server, and never persists. It is what CDK drag-drop tracks a card by and what
 *   the properties panel selects on. Using the database id instead would fail for
 *   the thing the builder does most — a field that has just been dropped has no
 *   database id yet.
 *
 * - There is no `displayOrder` field. Order is the array order, and displayOrder is
 *   computed from the index at save time. Storing it as well would mean two sources
 *   of truth for the same thing, and the first drag that updates one but not the
 *   other produces a form that reorders itself on reload.
 */

export interface BuilderField
  extends Omit<SaveFieldRequest, 'displayOrder' | 'columns'> {
  uid: string;

  /**
   * A table's columns, as builder fields of their own — same uid, same editing, one
   * level deep. A column is a field, so it gets the same editor rather than a
   * parallel "column" type that would have to grow every property again.
   */
  columns: BuilderField[];
}

/**
 * A rule in the draft. Same idea as BuilderField: a uid so the editor can track
 * and select one before it has a database id.
 */
export interface BuilderRule {
  uid: string;
  code: string;
  name: string;
  description: string | null;
  isActive: boolean;
  condition: ConditionGroup;
  actions: RuleActionItem[];
}

export function emptyRule(code: string, name: string): BuilderRule {
  return {
    uid: newUid(),
    code,
    name,
    description: null,
    isActive: true,

    // One empty leaf, so the editor opens on a condition to fill in rather than on
    // a blank panel with an "add" button nobody notices.
    condition: { all: [{ condition: { field: '', operator: 'equals', value: '' } }] },
    actions: [],
  };
}

export interface BuilderRow {
  uid: string;
  fields: BuilderField[];
}

export interface BuilderSection {
  uid: string;
  code: string;
  title: string;
  description: string | null;
  isCollapsible: boolean;
  isCollapsedByDefault: boolean;
  rows: BuilderRow[];
}

/** Where a field sits, for the operations that need to address one. */
export interface FieldAddress {
  sectionUid: string;
  rowUid: string;
  fieldUid: string;
}

export function newUid(): string {
  // randomUUID needs a secure context. A plant serving the app over plain HTTP on
  // an internal address would otherwise throw here and take the builder down, so
  // there is a fallback — these ids never leave the browser, so uniqueness within
  // one editing session is the only requirement.
  const uuid = globalThis.crypto?.randomUUID?.bind(globalThis.crypto);

  return uuid ? uuid() : `uid-${Math.random().toString(36).slice(2)}-${Date.now().toString(36)}`;
}

export function emptyRow(): BuilderRow {
  return { uid: newUid(), fields: [] };
}

export function emptySection(title: string, code: string): BuilderSection {
  return {
    uid: newUid(),
    code,
    title,
    description: null,
    isCollapsible: false,
    isCollapsedByDefault: false,
    rows: [emptyRow()],
  };
}

export function buildField(
  componentType: ComponentType,
  fieldName: string,
  label: string,
  columnSpan: number,
  validation: FieldValidation,
): BuilderField {
  return {
    uid: newUid(),
    componentType,
    fieldName,
    label,
    placeholder: null,
    helpText: null,
    defaultValue: null,
    isRequired: false,
    isReadOnly: false,
    isHidden: false,
    columnSpan,
    masterCode: null,
    staticOptions: [],
    validation: { ...validation },

    // A new table opens with one row showing, and nothing looks more broken than a
    // grid with a header and no body.
    table: componentType === 'table' ? { ...DEFAULT_TABLE_CONFIG } : {},
    columns: [],
    formula: null,
    dependsOn: null,
    userRoleId: null,
  };
}

export const DEFAULT_TABLE_CONFIG: TableConfig = {
  minRows: 1,
  maxRows: null,
  allowAddRows: true,
  allowDeleteRows: true,
  addRowLabel: null,
};

/** The types the server will accept as a column. Mirrors CanBeTableColumn. */
export const COLUMN_TYPES: readonly ComponentType[] = [
  'textbox',
  'number',
  'decimal',
  'date',
  'dropdown',
  'checkbox',
  'user',
] as const;

export function canBeColumn(type: ComponentType): boolean {
  return COLUMN_TYPES.includes(type);
}

/** The options a field would show, given whatever master lists have been fetched. */
export function optionsFor(
  field: BuilderField,
  masterOptions: Record<string, FieldOption[]>,
): FieldOption[] {
  if (field.masterCode) {
    return masterOptions[field.masterCode] ?? [];
  }

  return field.staticOptions;
}
