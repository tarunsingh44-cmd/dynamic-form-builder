import { Component, Directive, OnChanges, OnDestroy, OnInit, signal } from '@angular/core';
import { AbstractControl, FormControl, ReactiveFormsModule } from '@angular/forms';
import { Subscription } from 'rxjs';
import { FieldOption } from '../../core/models/form-structure.models';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { MatSelectModule } from '@angular/material/select';
import { DynamicFieldBase } from '../dynamic-field.base';

/**
 * A date, no time component. The control holds a Date for the picker's benefit;
 * the submission layer in Phase 7 writes it back as a plain yyyy-MM-dd string so a
 * date never drifts across a time zone.
 */
@Component({
  selector: 'app-dynamic-date',
  imports: [
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
    MatDatepickerModule,
  ],
  template: `
    <mat-form-field appearance="outline" subscriptSizing="dynamic" class="dyn-field">
      <mat-label>{{ field.label }}</mat-label>
      <input
        matInput
        [matDatepicker]="picker"
        [formControl]="control"
        [required]="field.isRequired"
        [readonly]="field.isReadOnly"
        [attr.data-field]="field.fieldName"
      />
      <mat-datepicker-toggle matIconSuffix [for]="picker" [disabled]="field.isReadOnly" />
      <mat-datepicker #picker />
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
export class DynamicDateComponent extends DynamicFieldBase {}

/**
 * Phase 10 — what a dropdown and a radio share: cascading choices.
 *
 * A field that depends on another (Sub-area on Area) offers only the options whose
 * parentValue is the answer given there. It finds that answer through its own
 * control's place in the form — a column of the same row first, then a field on the
 * form — so it still never needs the other field's definition, and a table row's
 * Sub-area follows that row's own Area.
 *
 * When the parent answer changes, a choice that no longer belongs under it is
 * cleared. Nothing is cleared on the first read, so a saved record that somehow
 * disagrees is shown as saved and left for the server to explain.
 */
@Directive()
abstract class DynamicChoiceBase extends DynamicFieldBase implements OnInit, OnChanges, OnDestroy {
  protected readonly parentValue = signal<string | null>(null);

  private wired: FormControl | null = null;
  private parentChanges: Subscription | null = null;

  /** The options to offer now: all of them, or those under the parent answer. */
  protected visibleOptions(): FieldOption[] {
    const field = this.field;

    if (!field.dependsOn) {
      return field.options;
    }

    const parent = (this.parentValue() ?? '').toLowerCase();

    return parent
      ? field.options.filter((option) => (option.parentValue ?? '').toLowerCase() === parent)
      : [];
  }

  /** True while a dependent field is waiting for the answer it depends on. */
  protected waitingForParent(): boolean {
    return !!this.field.dependsOn && !this.parentValue();
  }

  ngOnInit(): void {
    this.wire();
  }

  ngOnChanges(): void {
    this.wire();
  }

  ngOnDestroy(): void {
    this.parentChanges?.unsubscribe();
  }

  private wire(): void {
    const control = this.control;
    const dependsOn = this.field?.dependsOn;

    if (!control || control === this.wired) {
      return;
    }

    this.wired = control;
    this.parentChanges?.unsubscribe();
    this.parentChanges = null;

    if (!dependsOn) {
      return;
    }

    const parent: AbstractControl | null =
      control.parent?.get(dependsOn) ?? control.root?.get(dependsOn) ?? null;

    if (!parent) {
      return;
    }

    this.parentValue.set(toText(parent.value));

    this.parentChanges = parent.valueChanges.subscribe((value) => {
      this.parentValue.set(toText(value));

      const current = control.value;

      if (current !== null && current !== undefined && current !== '' &&
          !this.visibleOptions().some((option) => option.value === current)) {
        control.setValue(null);
      }
    });
  }
}

function toText(value: unknown): string | null {
  return value === null || value === undefined || value === '' ? null : String(value);
}

/**
 * Single choice from a list.
 *
 * The options are already on the field — the server resolved them from master data
 * when it built the definition — so this component makes no request of its own and
 * has no idea a master list exists.
 */
@Component({
  selector: 'app-dynamic-dropdown',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatSelectModule],
  template: `
    <mat-form-field appearance="outline" subscriptSizing="dynamic" class="dyn-field">
      <mat-label>{{ field.label }}</mat-label>
      <mat-select
        [formControl]="control"
        [required]="field.isRequired"
        [attr.data-field]="field.fieldName"
      >
        @if (!field.isRequired) {
          <mat-option [value]="null">—</mat-option>
        }
        @for (option of visibleOptions(); track option.value) {
          <mat-option [value]="option.value">{{ option.label }}</mat-option>
        } @empty {
          <mat-option [value]="null" disabled>
            @if (waitingForParent()) {
              Choose the field this depends on first
            } @else {
              No options — check the master list this field points at
            }
          </mat-option>
        }
      </mat-select>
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
export class DynamicDropdownComponent extends DynamicChoiceBase {}

/** The same choice, shown inline. Suits two or three options; a dropdown suits more. */
@Component({
  selector: 'app-dynamic-radio',
  imports: [ReactiveFormsModule, MatRadioModule],
  template: `
    <div class="dyn-inline">
      <span class="dyn-inline__label">
        {{ field.label }}@if (field.isRequired) {<span aria-hidden="true"> *</span>}
      </span>

      <mat-radio-group
        class="dyn-radio-group"
        [formControl]="control"
        [attr.data-field]="field.fieldName"
        [attr.aria-label]="field.label"
      >
        @for (option of visibleOptions(); track option.value) {
          <mat-radio-button [value]="option.value">{{ option.label }}</mat-radio-button>
        } @empty {
          <span class="dyn-inline__hint">
            @if (waitingForParent()) {
              Choose the field this depends on first
            } @else {
              No options — check the master list this field points at
            }
          </span>
        }
      </mat-radio-group>

      @if (field.helpText) {
        <p class="dyn-inline__hint">{{ field.helpText }}</p>
      }
      @if (errorMessage(); as message) {
        <p class="dyn-inline__error">{{ message }}</p>
      }
    </div>
  `,
  styleUrl: './dynamic-field.shared.scss',
})
export class DynamicRadioComponent extends DynamicChoiceBase {}

/**
 * A single true/false box.
 *
 * "Required" means something different here — false is a perfectly good answer, so
 * required is enforced as requiredTrue ("must be ticked") by the model builder.
 */
@Component({
  selector: 'app-dynamic-checkbox',
  imports: [ReactiveFormsModule, MatCheckboxModule],
  template: `
    <div class="dyn-inline">
      <mat-checkbox [formControl]="control" [attr.data-field]="field.fieldName">
        {{ field.label }}
      </mat-checkbox>

      @if (field.helpText) {
        <p class="dyn-inline__hint">{{ field.helpText }}</p>
      }
      @if (errorMessage(); as message) {
        <p class="dyn-inline__error">{{ message }}</p>
      }
    </div>
  `,
  styleUrl: './dynamic-field.shared.scss',
})
export class DynamicCheckboxComponent extends DynamicFieldBase {}
