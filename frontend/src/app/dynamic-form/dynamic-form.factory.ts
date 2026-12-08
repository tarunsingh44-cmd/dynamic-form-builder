import { Injectable } from '@angular/core';
import {
  AbstractControl,
  FormArray,
  FormControl,
  FormGroup,
  ValidationErrors,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import {
  FormDefinitionContract,
  FormFieldDefinition,
} from '../core/models/form-structure.models';

/**
 * Turns a stored definition into a live reactive form, and turns that form back
 * into the object a submission stores.
 *
 * Deliberately separate from the renderer: the renderer draws, this decides what
 * the data actually is. Phase 5's rules will toggle validators on this same group,
 * and Phase 7 submits exactly what toSubmissionValue produces.
 *
 * Every control is created flat, keyed by fieldName — NOT nested by section. A
 * submission is a flat map of answers, a rule refers to a field by name from
 * anywhere on the form, and a formula sums fields across sections. Nesting by
 * section would make all three awkward for no gain.
 */
@Injectable({ providedIn: 'root' })
export class DynamicFormFactory {
  /**
   * @param contract the definition to build from
   * @param existing answers to prefill with, e.g. an existing draft (Phase 7)
   */
  build(contract: FormDefinitionContract, existing?: Record<string, unknown>): FormGroup {
    const controls: Record<string, AbstractControl> = {};

    for (const field of this.allFields(contract)) {
      // A table is the one field whose answer is not a value but a list of them.
      if (field.componentType === 'table') {
        controls[field.fieldName] = this.buildTable(field, existing?.[field.fieldName]);
        continue;
      }

      const value =
        existing && field.fieldName in existing
          ? this.coerce(field, existing[field.fieldName])
          : this.initialValue(field);

      controls[field.fieldName] = new FormControl(
        { value, disabled: field.isReadOnly },
        { validators: this.validatorsFor(field) },
      );
    }

    return new FormGroup(controls);
  }

  /**
   * A table's control: a FormArray of FormGroups, one per row.
   *
   * This is the single exception to "the form is flat". It is worth being explicit
   * about why it is not a deeper exception: the array sits at the TOP level keyed
   * by the table's field name, and every row's group is keyed by column field name
   * — so a Phase 6 formula still addresses one name, and Phase 7 still stores one
   * key. Nothing nests beyond this.
   */
  private buildTable(field: FormFieldDefinition, existing: unknown): FormArray {
    const rows = Array.isArray(existing) ? (existing as Record<string, unknown>[]) : [];

    // An empty table opens with its minimum rows already there. A grid with a
    // header and nothing under it reads as broken rather than as empty.
    const minRows = field.table.minRows ?? 0;
    const seed = rows.length > 0 ? rows : Array.from({ length: minRows }, () => ({}));

    const array = new FormArray(
      seed.map((row) => this.buildTableRow(field, row)),
      { validators: this.tableValidatorsFor(field) },
    );

    if (field.isReadOnly) {
      array.disable();
    }

    return array;
  }

  /**
   * One row of a table. Public because DynamicTableComponent calls it every time
   * someone adds a row — a new row has to be built exactly the way the first ones
   * were, and having two places that know how would guarantee they diverge.
   */
  buildTableRow(field: FormFieldDefinition, existing?: Record<string, unknown>): FormGroup {
    const controls: Record<string, FormControl> = {};

    for (const column of field.columns) {
      const value =
        existing && column.fieldName in existing
          ? this.coerce(column, existing[column.fieldName])
          : this.initialValue(column);

      controls[column.fieldName] = new FormControl(
        { value, disabled: column.isReadOnly },
        { validators: this.validatorsFor(column) },
      );
    }

    return new FormGroup(controls);
  }

  /** Every field on the form, flattened in render order. */
  allFields(contract: FormDefinitionContract): FormFieldDefinition[] {
    return contract.sections
      .slice()
      .sort((a, b) => a.displayOrder - b.displayOrder)
      .flatMap((section) =>
        section.rows
          .slice()
          .sort((a, b) => a.displayOrder - b.displayOrder)
          .flatMap((row) => row.fields.slice().sort((a, b) => a.displayOrder - b.displayOrder)),
      );
  }

  /**
   * The answers, keyed by field name — the shape that goes into the submission's
   * JSON from Phase 7.
   *
   * getRawValue, not value: a read-only field is a DISABLED control, and Angular
   * leaves disabled controls out of .value. Using .value here would silently drop
   * every read-only answer, which is the kind of bug that only shows up in a report
   * three months later.
   */
  toSubmissionValue(
    contract: FormDefinitionContract,
    form: FormGroup,
  ): Record<string, unknown> {
    const raw = form.getRawValue() as Record<string, unknown>;
    const result: Record<string, unknown> = {};

    for (const field of this.allFields(contract)) {
      const value = raw[field.fieldName];

      // A table's answer is an array of row objects, each keyed by column field
      // name. The rows go through the SAME per-type conversion a top-level field
      // does, so a date in a cell is stored yyyy-MM-dd exactly like a date on the
      // form — not as whatever the picker happened to leave in the control.
      if (field.componentType === 'table') {
        const rows = Array.isArray(value) ? (value as Record<string, unknown>[]) : [];

        result[field.fieldName] = rows.map((row) => {
          const answer: Record<string, unknown> = {};

          for (const column of field.columns) {
            const cell = row?.[column.fieldName];

            answer[column.fieldName] =
              column.componentType === 'date'
                ? this.toDateOnly(cell)
                : cell === '' ? null : cell;
          }

          return answer;
        });

        continue;
      }

      if (field.componentType === 'date') {
        result[field.fieldName] = this.toDateOnly(value);
        continue;
      }

      result[field.fieldName] = value === '' ? null : value;
    }

    return result;
  }

  // ------------------------------------------------------------------ values

  private initialValue(field: FormFieldDefinition): unknown {
    const raw = field.defaultValue;

    switch (field.componentType) {
      case 'checkbox':
        return raw === 'true' || raw === '1';

      case 'number':
      case 'decimal': {
        if (raw === null || raw === undefined || raw.trim() === '') {
          return null;
        }

        const parsed = Number(raw);
        return Number.isFinite(parsed) ? parsed : null;
      }

      case 'date': {
        if (!raw) {
          return null;
        }

        // "today" is worth supporting as a default because half the forms in an
        // EHS system want it and hard-coding a date in configuration would rot.
        if (raw.toLowerCase() === 'today') {
          return new Date();
        }

        const parsed = new Date(raw);
        return Number.isNaN(parsed.getTime()) ? null : parsed;
      }

      default:
        return raw ?? '';
    }
  }

  private coerce(field: FormFieldDefinition, value: unknown): unknown {
    if (value === null || value === undefined) {
      return this.initialValue(field);
    }

    switch (field.componentType) {
      case 'checkbox':
        return value === true || value === 'true' || value === 1;

      case 'number':
      case 'decimal': {
        const parsed = Number(value);
        return Number.isFinite(parsed) ? parsed : null;
      }

      case 'date': {
        const parsed = value instanceof Date ? value : new Date(String(value));
        return Number.isNaN(parsed.getTime()) ? null : parsed;
      }

      default:
        return String(value);
    }
  }

  /** yyyy-MM-dd from local parts — never toISOString, which shifts the day. */
  private toDateOnly(value: unknown): string | null {
    if (!value) {
      return null;
    }

    const date = value instanceof Date ? value : new Date(String(value));

    if (Number.isNaN(date.getTime())) {
      return null;
    }

    const month = `${date.getMonth() + 1}`.padStart(2, '0');
    const day = `${date.getDate()}`.padStart(2, '0');

    return `${date.getFullYear()}-${month}-${day}`;
  }

  // -------------------------------------------------------------- validators

  validatorsFor(field: FormFieldDefinition): ValidatorFn[] {
    const validators: ValidatorFn[] = [];
    const rules = field.validation ?? {};

    if (field.isRequired) {
      // A checkbox is always answered, so "required" on one can only sensibly mean
      // "must be ticked".
      validators.push(
        field.componentType === 'checkbox' ? Validators.requiredTrue : Validators.required,
      );
    }

    if (field.componentType === 'textbox' || field.componentType === 'textarea') {
      if (rules.minLength != null) {
        validators.push(Validators.minLength(rules.minLength));
      }

      if (rules.maxLength != null) {
        validators.push(Validators.maxLength(rules.maxLength));
      }
    }

    if (field.componentType === 'number' || field.componentType === 'decimal') {
      if (rules.minimum != null) {
        validators.push(Validators.min(rules.minimum));
      }

      if (rules.maximum != null) {
        validators.push(Validators.max(rules.maximum));
      }
    }

    if (field.componentType === 'number') {
      validators.push(wholeNumberValidator());
    }

    if (field.componentType === 'decimal') {
      validators.push(decimalPlacesValidator(rules.decimalPlaces ?? 2));
    }

    return validators;
  }

  /**
   * A table's own rules, about the number of rows rather than about a value.
   *
   * "Required" on a table means at least one row — there is no other sensible
   * reading of it, and treating it as Validators.required would check the array
   * object for emptiness, which is never null and so always passes.
   */
  tableValidatorsFor(field: FormFieldDefinition): ValidatorFn[] {
    const validators: ValidatorFn[] = [];
    const minimum = Math.max(field.table.minRows ?? 0, field.isRequired ? 1 : 0);

    if (minimum > 0) {
      validators.push(minRowsValidator(minimum));
    }

    if (field.table.maxRows != null) {
      validators.push(maxRowsValidator(field.table.maxRows));
    }

    return validators;
  }
}

export function minRowsValidator(required: number): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const length = control instanceof FormArray ? control.length : 0;
    return length < required ? { minRows: { required, actual: length } } : null;
  };
}

export function maxRowsValidator(allowed: number): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const length = control instanceof FormArray ? control.length : 0;
    return length > allowed ? { maxRows: { allowed, actual: length } } : null;
  };
}

/** A whole-number field must not accept 3.5, whatever the browser allows typing. */
export function wholeNumberValidator(): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const value = control.value;

    if (value === null || value === undefined || value === '') {
      return null;
    }

    const parsed = Number(value);
    return Number.isInteger(parsed) ? null : { wholeNumber: true };
  };
}

/** Caps how precise a decimal answer may be, from the field's configuration. */
export function decimalPlacesValidator(allowed: number): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const value = control.value;

    if (value === null || value === undefined || value === '') {
      return null;
    }

    const text = String(value);
    const dot = text.indexOf('.');

    if (dot < 0) {
      return null;
    }

    const places = text.length - dot - 1;
    return places > allowed ? { decimalPlaces: { allowed, actual: places } } : null;
  };
}
