import { Component } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { DynamicFieldBase } from '../dynamic-field.base';

/**
 * Single-line text. Note how little there is to it: the component renders what the
 * definition says and nothing else. "Vehicle Number", "Description of Observation"
 * and "Contractor Name" are all this component with a different row behind them.
 */
@Component({
  selector: 'app-dynamic-textbox',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatInputModule],
  template: `
    <mat-form-field appearance="outline" subscriptSizing="dynamic" class="dyn-field">
      <mat-label>{{ field.label }}</mat-label>
      <input
        matInput
        type="text"
        [formControl]="control"
        [placeholder]="field.placeholder ?? ''"
        [required]="field.isRequired"
        [readonly]="field.isReadOnly"
        [attr.maxlength]="field.validation.maxLength ?? null"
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
export class DynamicTextboxComponent extends DynamicFieldBase {}

/** Multi-line text. Row count comes from the definition's help of a sensible default. */
@Component({
  selector: 'app-dynamic-textarea',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatInputModule],
  template: `
    <mat-form-field appearance="outline" subscriptSizing="dynamic" class="dyn-field">
      <mat-label>{{ field.label }}</mat-label>
      <textarea
        matInput
        rows="3"
        [formControl]="control"
        [placeholder]="field.placeholder ?? ''"
        [required]="field.isRequired"
        [readonly]="field.isReadOnly"
        [attr.maxlength]="field.validation.maxLength ?? null"
        [attr.data-field]="field.fieldName"
      ></textarea>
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
export class DynamicTextareaComponent extends DynamicFieldBase {}
