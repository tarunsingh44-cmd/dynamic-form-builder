import { Injectable, inject } from '@angular/core';
import { FormArray, FormGroup, Validators } from '@angular/forms';
import {
  FormulaContext,
  FormulaNode,
  collectReferences,
  evaluateFormula,
  formatComputed,
  parseFormula,
} from '../core/forms/formula';
import { ConditionGroup, RuleActionItem, matchesGroup } from '../core/forms/rules';
import {
  FormDefinitionContract,
  FormFieldDefinition,
} from '../core/models/form-structure.models';
import { DynamicFormFactory } from './dynamic-form.factory';

/**
 * What a field currently looks like, after the rules have run.
 *
 * Separate from the definition on purpose: the definition is what the admin
 * designed and never changes while a form is open, this is what the rules have
 * made of it right now.
 */
export interface FieldState {
  isVisible: boolean;
  isRequired: boolean;
  isReadOnly: boolean;
}

export interface RuleOutcome {
  fields: Record<string, FieldState>;
  hiddenSections: Set<string>;
  calculated: Record<string, string | null>;
}

/**
 * Applies a form's rules and calculations to a live FormGroup.
 *
 * It runs on every value change, which makes three things matter:
 *
 *   1. It must be cheap. The formulas are parsed ONCE when the form loads, not on
 *      every keystroke — parsing is the expensive part and the definition does not
 *      change while the form is open.
 *   2. It must be idempotent. Every pass starts by resetting each field to its
 *      DESIGNED state and then applies the rules that fire, so turning a condition
 *      off undoes exactly what turning it on did. Without that reset, rules would
 *      accumulate and the form would depend on the order someone typed things in.
 *   3. It must not fight the user. Writes back to the form use emitEvent: false,
 *      or setting a calculated value would trigger another pass, which would set it
 *      again, forever.
 *
 * The browser's answer is for responsiveness only. Phase 7 asks the SERVER at
 * submit and stores what it says — a rule enforced only here is not enforced.
 */
@Injectable({ providedIn: 'root' })
export class RuleEngine {
  private readonly factory = inject(DynamicFormFactory);

  /**
   * Parses every formula once. Returns the evaluation order, or the cycle that
   * prevents one — though the server refuses a cycle at save time, so a form that
   * reaches here should never have one.
   */
  prepare(contract: FormDefinitionContract): PreparedRules {
    const formulas = new Map<string, FormulaNode>();
    const reads = new Map<string, string[]>();

    for (const field of this.allFields(contract)) {
      if (!field.formula) {
        continue;
      }

      const parsed = parseFormula(field.formula);

      if (!parsed.node) {
        // A formula that does not parse cannot have been saved, so this means the
        // definition was edited outside the engine. Skip it rather than taking the
        // whole form down over one field.
        continue;
      }

      const fields = new Set<string>();
      const tables = new Set<string>();
      collectReferences(parsed.node, fields, tables);

      formulas.set(field.fieldName, parsed.node);
      reads.set(field.fieldName, [...fields, ...tables]);
    }

    return new PreparedRules(contract, formulas, order(reads));
  }

  /**
   * One pass: compute the formulas in dependency order, then apply the rules.
   *
   * @param clearHidden when a rule hides a field, clear its answer. True while
   *   someone is filling the form in — if they say "no accident", the date they
   *   typed before changing their mind must not reach the submission. False on the
   *   first pass after load, where clearing would wipe a saved draft.
   */
  apply(
    prepared: PreparedRules,
    form: FormGroup,
    options: { clearHidden: boolean } = { clearHidden: true },
  ): RuleOutcome {
    const contract = prepared.contract;
    const fields = this.allFields(contract);

    // ---- 1. calculations

    const context = this.readContext(contract, form);
    const calculated: Record<string, string | null> = {};

    for (const fieldName of prepared.order) {
      const node = prepared.formulas.get(fieldName);
      const field = fields.find((f) => f.fieldName === fieldName);

      if (!node || !field) {
        continue;
      }

      const value = evaluateFormula(node, context);

      // Written back into the context before the next field is computed — that is
      // what the dependency order is FOR. Skip this and grandTotal reads a total
      // that is one keystroke stale.
      context.values[fieldName] = value;

      const places = field.componentType === 'decimal' ? (field.validation.decimalPlaces ?? 2) : 0;
      const text = formatComputed(value, places);
      calculated[fieldName] = text;

      const control = form.get(fieldName);

      if (control) {
        const next = text === null ? null : Number(text);

        // Only write when it actually changed. A no-op setValue still marks the
        // form dirty, which would make "you have unsaved changes" fire on a form
        // nobody has touched.
        if (control.value !== next) {
          control.setValue(next, { emitEvent: false });
        }
      }
    }

    // ---- 2. rules, over a full reset

    const state: Record<string, FieldState> = {};

    for (const field of fields) {
      state[field.fieldName] = {
        isVisible: !field.isHidden,
        isRequired: field.isRequired,
        isReadOnly: field.isReadOnly || field.isCalculated,
      };
    }

    const answers = this.readAnswers(contract, form, calculated);
    const hiddenSections = new Set<string>();

    const active = contract.rules
      .filter((rule) => rule.isActive)
      .slice()
      .sort((a, b) => a.priority - b.priority);

    for (const rule of active) {
      if (!matchesGroup(rule.condition as ConditionGroup, answers)) {
        continue;
      }

      for (const action of rule.actions as RuleActionItem[]) {
        this.applyAction(action, state, hiddenSections, contract);
      }
    }

    for (const section of contract.sections) {
      if (!hiddenSections.has(section.code)) {
        continue;
      }

      for (const field of section.rows.flatMap((row) => row.fields)) {
        const target = state[field.fieldName];

        if (target) {
          target.isVisible = false;
        }
      }
    }

    // ---- 3. push the state onto the live controls

    for (const field of fields) {
      const control = form.get(field.fieldName);
      const current = state[field.fieldName];

      if (!control || !current) {
        continue;
      }

      if (!current.isVisible && options.clearHidden) {
        const empty = field.componentType === 'checkbox' ? false : null;

        // A rule-hidden field loses its answer. This is the one place rule-hidden
        // and designed-hidden differ: isHidden fields are for system values and
        // keep theirs, but a field the user can no longer see must not carry an
        // answer they can no longer change.
        if (control instanceof FormArray) {
          if (control.length > 0) {
            control.clear({ emitEvent: false });
          }
        } else if (control.value !== empty) {
          control.setValue(empty, { emitEvent: false });
        }
      }

      const validators = current.isVisible ? this.validatorsFor(field, current) : [];
      control.setValidators(validators);

      // Read-only means disabled, and a disabled control is excluded from .value —
      // which is exactly why the factory reads submissions with getRawValue().
      if (current.isReadOnly && control.enabled) {
        control.disable({ emitEvent: false });
      } else if (!current.isReadOnly && control.disabled) {
        control.enable({ emitEvent: false });
      }

      control.updateValueAndValidity({ emitEvent: false });
    }

    return { fields: state, hiddenSections, calculated };
  }

  private validatorsFor(field: FormFieldDefinition, state: FieldState) {
    const base = this.factory.validatorsFor({ ...field, isRequired: false });

    if (!state.isRequired) {
      return base;
    }

    return [
      field.componentType === 'checkbox' ? Validators.requiredTrue : Validators.required,
      ...base,
    ];
  }

  private applyAction(
    action: RuleActionItem,
    state: Record<string, FieldState>,
    hiddenSections: Set<string>,
    contract: FormDefinitionContract,
  ): void {
    if (action.kind === 'section') {
      if (action.action === 'hide') {
        hiddenSections.add(action.target);
        return;
      }

      if (action.action === 'show') {
        hiddenSections.delete(action.target);

        const section = contract.sections.find(
          (s) => s.code.toLowerCase() === action.target.toLowerCase(),
        );

        for (const field of section?.rows.flatMap((row) => row.fields) ?? []) {
          // Showing a section does not un-hide a field the designer hid on
          // purpose — "show the accident section" must not reveal the internal
          // reference that is hidden on every form.
          if (!field.isHidden && state[field.fieldName]) {
            state[field.fieldName].isVisible = true;
          }
        }
      }

      return;
    }

    const target = state[action.target];

    if (!target) {
      return;
    }

    switch (action.action) {
      case 'show':
        target.isVisible = true;
        break;
      case 'hide':
        target.isVisible = false;
        break;
      case 'require':
        target.isRequired = true;
        break;
      case 'optional':
        target.isRequired = false;
        break;
      case 'lock':
        target.isReadOnly = true;
        break;
      case 'unlock': {
        const field = this.allFields(contract).find((f) => f.fieldName === action.target);

        // A calculated field is never unlocked. The engine owns its value, and
        // letting someone type over it would mean the stored answer and the
        // formula disagreeing with no way to tell which was meant.
        target.isReadOnly = field?.isCalculated === true;
        break;
      }
    }
  }

  private readContext(contract: FormDefinitionContract, form: FormGroup): FormulaContext {
    const raw = form.getRawValue() as Record<string, unknown>;
    const values: Record<string, number | null> = {};
    const tables: Record<string, Record<string, number | null>[]> = {};

    for (const field of this.allFields(contract)) {
      if (field.componentType === 'table') {
        const rows = Array.isArray(raw[field.fieldName])
          ? (raw[field.fieldName] as Record<string, unknown>[])
          : [];

        tables[field.fieldName] = rows.map((row) => {
          const cells: Record<string, number | null> = {};

          for (const column of field.columns) {
            cells[column.fieldName] = toNumber(row?.[column.fieldName]);
          }

          return cells;
        });

        continue;
      }

      // Top-level only: a column's value lives in a table row, and a formula
      // outside the table reaches it through sum() rather than by name.
      if (raw[field.fieldName] !== undefined) {
        values[field.fieldName] = toNumber(raw[field.fieldName]);
      }
    }

    return { values, tables };
  }

  /** Answers as text for the rule evaluator, with calculated values folded in. */
  private readAnswers(
    contract: FormDefinitionContract,
    form: FormGroup,
    calculated: Record<string, string | null>,
  ): Record<string, string | null> {
    const raw = form.getRawValue() as Record<string, unknown>;
    const answers: Record<string, string | null> = {};

    for (const field of this.allFields(contract)) {
      if (field.fieldName in calculated) {
        answers[field.fieldName] = calculated[field.fieldName];
        continue;
      }

      answers[field.fieldName] = toText(raw[field.fieldName]);
    }

    return answers;
  }

  private allFields(contract: FormDefinitionContract): FormFieldDefinition[] {
    return contract.sections
      .flatMap((section) => section.rows)
      .flatMap((row) => row.fields)
      .flatMap((field) => [field, ...field.columns]);
  }
}

/** A form's formulas, parsed once, with the order to evaluate them in. */
export class PreparedRules {
  constructor(
    readonly contract: FormDefinitionContract,
    readonly formulas: Map<string, FormulaNode>,
    readonly order: string[],
  ) {}

  get hasWork(): boolean {
    return this.formulas.size > 0 || this.contract.rules.length > 0;
  }
}

/**
 * Topological order, mirroring DependencyGraph.cs. A cycle yields an empty order —
 * compute nothing rather than loop, since the server refuses a cycle at save time
 * and reaching one here means the definition came from somewhere else.
 */
function order(reads: Map<string, string[]>): string[] {
  const edges = new Map<string, string[]>();

  for (const [node, names] of reads) {
    edges.set(node, names.filter((name) => reads.has(name)));
  }

  const result: string[] = [];
  const state = new Map<string, number>();
  let cyclic = false;

  const walk = (node: string): void => {
    const mark = state.get(node) ?? 0;

    if (mark === 2 || cyclic) {
      return;
    }

    if (mark === 1) {
      cyclic = true;
      return;
    }

    state.set(node, 1);

    for (const next of [...(edges.get(node) ?? [])].sort()) {
      walk(next);
    }

    state.set(node, 2);
    result.push(node);
  };

  for (const node of [...reads.keys()].sort()) {
    walk(node);
  }

  return cyclic ? [] : result;
}

function toNumber(value: unknown): number | null {
  if (value === null || value === undefined || value === '') {
    return null;
  }

  if (typeof value === 'boolean') {
    return value ? 1 : 0;
  }

  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : null;
}

function toText(value: unknown): string | null {
  if (value === null || value === undefined) {
    return null;
  }

  if (typeof value === 'boolean') {
    return value ? 'true' : 'false';
  }

  if (value instanceof Date) {
    const month = `${value.getMonth() + 1}`.padStart(2, '0');
    const day = `${value.getDate()}`.padStart(2, '0');
    return `${value.getFullYear()}-${month}-${day}`;
  }

  return String(value);
}
