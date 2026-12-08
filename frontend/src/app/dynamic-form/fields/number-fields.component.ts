import { Component } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { DynamicFieldBase } from '../dynamic-field.base';

/**
 * Whole numbers. "Direct", "Indirect", "No of Inspection Rounds" in the legacy
 * report are all this component.
 *
 * step="1" is not validation — it is a hint to the browser's spinner. The actual
 * whole-number rule is a validator, because a user can always type.
 */
@Component({
  selector: 'app-dynamic-number',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatInputModule],
  template: `
    <mat-form-field appearance="outline" subscriptSizing="dynamic" class="dyn-field">
      <mat-label>{{ field.label }}</mat-label>
      <input
        matInput
        type="number"
        step="1"
        [formControl]="control"
        [placeholder]="field.placeholder ?? ''"
        [required]="field.isRequired"
        [readonly]="field.isReadOnly"
        [attr.min]="field.validation.minimum ?? null"
        [attr.max]="field.validation.maximum ?? null"
        [attr.data-field]="field.fieldName"
      />
      @if (field.helpText) {
        <mat-hint>{{ field.helpText }}</mat-hint>
      }
      @if (errorMessage(); as message) {
        <mat-error>{{ message }}</mat-error>
      }
    </mat-form-field>
  `,
  styleUrl: './dynamic-field.shared.scss',
})
export class DynamicNumberComponent extends DynamicFieldBase {}

/**
 * Numbers with decimals — rates, costs, frequencies. The number of decimal places
 * is configuration, and the step follows from it so the spinner behaves sensibly.
 */
@Component({
  selector: 'app-dynamic-decimal',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatInputModule],
  template: `
    <mat-form-field appearance="outline" subscriptSizing="dynamic" class="dyn-field">
      <mat-label>{{ field.label }}</mat-label>
      <input
        matInput
        type="number"
        [step]="step"
        [formControl]="control"
        [placeholder]="field.placeholder ?? ''"
        [required]="field.isRequired"
        [readonly]="field.isReadOnly"
        [attr.min]="field.validation.minimum ?? null"
        [attr.max]="field.validation.maximum ?? null"
        [attr.data-field]="field.fieldName"
      />
      @if (field.helpText) {
        <mat-hint>{{ field.helpText }}</mat-hint>
      }
      @if (errorMessage(); as message) {
        <mat-error>{{ message }}</mat-error>
      }
    </mat-form-field>
  `,
  styleUrl: './dynamic-field.shared.scss',
})
export class DynamicDecimalComponent extends DynamicFieldBase {
  protected get step(): string {
    const places = this.field.validation.decimalPlaces ?? 2;
    return places <= 0 ? '1' : `0.${'0'.repeat(places - 1)}1`;
  }
}
