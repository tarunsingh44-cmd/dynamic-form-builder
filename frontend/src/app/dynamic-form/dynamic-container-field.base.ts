import { Directive, Input, signal } from '@angular/core';
import { FormArray, FormGroup } from '@angular/forms';
import { FormFieldDefinition } from '../core/models/form-structure.models';

/**
 * The base for a field that holds other fields. Today that is the table, and only
 * the table.
 *
 * It exists as a SIBLING of DynamicFieldBase rather than as a widening of it.
 * DynamicFieldBase types its control as FormControl, and every one of the eight
 * scalar components binds `[formControl]="control"` against that type. Widening it
 * to AbstractControl would have meant a cast in each of those eight templates to
 * buy one new component — so the table gets its own base with a FormArray, takes
 * the same two inputs, and neither the renderer nor the registry notices the
 * difference.
 */
@Directive()
export abstract class DynamicContainerFieldBase {
  private readonly fieldState = signal<FormFieldDefinition | null>(null);
  private readonly controlState = signal<FormArray | null>(null);

  @Input({ required: true })
  set field(value: FormFieldDefinition) {
    this.fieldState.set(value);
  }

  get field(): FormFieldDefinition {
    return this.fieldState()!;
  }

  @Input({ required: true })
  set control(value: FormArray) {
    this.controlState.set(value);
  }

  get control(): FormArray {
    return this.controlState()!;
  }

  /** The signal, for a computed that must recalculate when the field changes. */
  protected get fieldSignal() {
    return this.fieldState;
  }

  protected get controlSignal() {
    return this.controlState;
  }

  /** Each entry in the array is one row of answers, keyed by column field name. */
  protected get rows(): FormGroup[] {
    return (this.controlState()?.controls ?? []) as FormGroup[];
  }

  /**
   * True while the container itself should report a problem — too few rows, too
   * many. A plain method for the same reason DynamicFieldBase.hasError is: a
   * control's validity is not a signal, so a computed over it caches its first
   * answer and then silently stops updating.
   */
  protected hasError(): boolean {
    const control = this.controlState();
    return !!control && control.invalid && (control.touched || control.dirty);
  }

  protected errorMessage(): string | null {
    const control = this.controlState();
    const field = this.fieldState();

    if (!control?.errors || !field || !this.hasError()) {
      return null;
    }

    const errors = control.errors;

    if (errors['minRows']) {
      const required = errors['minRows'].required as number;
      return `${field.label} needs at least ${required} row${required === 1 ? '' : 's'}.`;
    }

    if (errors['maxRows']) {
      const allowed = errors['maxRows'].allowed as number;
      return `${field.label} allows at most ${allowed} row${allowed === 1 ? '' : 's'}.`;
    }

    if (errors['required']) {
      return `${field.label} needs at least one row.`;
    }

    return null;
  }
}
