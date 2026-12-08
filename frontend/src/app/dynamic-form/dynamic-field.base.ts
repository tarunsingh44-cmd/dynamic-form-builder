import { Directive, Input, signal } from '@angular/core';
import { FormControl } from '@angular/forms';
import { FormFieldDefinition } from '../core/models/form-structure.models';

/**
 * What every dynamic field component receives, and all it receives: its own
 * definition and its own control.
 *
 * A field component never sees the form, never sees its siblings, and never knows
 * which business module it is part of. That is what makes one component serve every
 * form the product will ever have.
 */
@Directive()
export abstract class DynamicFieldBase {
  private readonly fieldState = signal<FormFieldDefinition | null>(null);
  private readonly controlState = signal<FormControl | null>(null);

  @Input({ required: true })
  set field(value: FormFieldDefinition) {
    this.fieldState.set(value);
  }

  get field(): FormFieldDefinition {
    return this.fieldState()!;
  }

  @Input({ required: true })
  set control(value: FormControl) {
    this.controlState.set(value);
  }

  get control(): FormControl {
    return this.controlState()!;
  }

  /**
   * True while the field should show a validation message.
   *
   * A plain method, NOT a computed. A control's validity and touched state are not
   * signals, so a computed over them caches its first answer and never updates —
   * the field silently stops reporting errors. Called from the template, this
   * re-evaluates on every change detection pass, which is what tracking
   * non-reactive state costs.
   */
  protected hasError(): boolean {
    const control = this.controlState();
    return !!control && control.invalid && (control.touched || control.dirty);
  }

  /**
   * One message per field, chosen in a fixed order so a field with several broken
   * rules always says the same thing rather than flickering between them.
   */
  protected errorMessage(): string | null {
    const control = this.controlState();
    const field = this.fieldState();

    if (!control?.errors || !field || !this.hasError()) {
      return null;
    }

    const errors = control.errors;

    if (errors['required'] || errors['requiredTrue']) {
      return `${field.label} is required.`;
    }

    if (errors['minlength']) {
      return `Enter at least ${errors['minlength'].requiredLength} characters.`;
    }

    if (errors['maxlength']) {
      return `Use at most ${errors['maxlength'].requiredLength} characters.`;
    }

    if (errors['min']) {
      return `Minimum is ${errors['min'].min}.`;
    }

    if (errors['max']) {
      return `Maximum is ${errors['max'].max}.`;
    }

    if (errors['decimalPlaces']) {
      const allowed = errors['decimalPlaces'].allowed as number;
      return allowed === 0
        ? 'Enter a whole number.'
        : `Use at most ${allowed} decimal place${allowed === 1 ? '' : 's'}.`;
    }

    if (errors['wholeNumber']) {
      return 'Enter a whole number.';
    }

    // A server-side message that arrived for this control (Phase 7 onwards).
    if (errors['server']) {
      return (errors['server'] as string[])[0];
    }

    return `${field.label} is not valid.`;
  }
}
