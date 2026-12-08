import { Component, Inject, OnInit, inject, signal } from '@angular/core';
import {
  FormBuilder,
  FormGroup,
  ReactiveFormsModule,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import {
  MAT_DIALOG_DATA,
  MatDialogModule,
  MatDialogRef,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { Observable, of } from 'rxjs';
import { applyServerFieldErrors, firstErrorMessage } from '../../core/forms/server-errors';
import { ApiError } from '../../core/models/api.models';
import { CrudField, CrudSelectOption } from './crud.models';

export interface CrudFormDialogData {
  title: string;
  fields: CrudField[];
  value: Record<string, unknown>;
  mode: 'create' | 'edit';
  save: (value: Record<string, unknown>) => Observable<unknown>;
}

/**
 * Builds a reactive form from a field list and owns the save round-trip.
 *
 * It performs the HTTP call itself rather than handing the value back, because that
 * is the only way server-side validation can land on the right control: the dialog
 * stays open, binds `fieldErrors` onto the inputs, and closes only on success.
 */
@Component({
  selector: 'app-crud-form-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatCheckboxModule,
    MatButtonModule,
    MatIconModule,
    MatProgressBarModule,
  ],
  templateUrl: './crud-form-dialog.component.html',
  styleUrl: './crud-form-dialog.component.scss',
})
export class CrudFormDialogComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<CrudFormDialogComponent>);

  protected readonly busy = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly optionsByKey = signal<Record<string, CrudSelectOption[]>>({});

  protected form!: FormGroup;
  protected visibleFields: CrudField[] = [];

  constructor(@Inject(MAT_DIALOG_DATA) protected readonly data: CrudFormDialogData) {}

  ngOnInit(): void {
    // createOnly fields (codes) disappear on edit rather than being disabled: a
    // greyed-out box invites the user to try, a missing one explains itself.
    this.visibleFields = this.data.fields.filter(
      (field) => this.data.mode === 'create' || !field.createOnly,
    );

    const controls: Record<string, unknown[]> = {};

    for (const field of this.visibleFields) {
      const initial =
        this.data.value[field.key] ??
        field.defaultValue ??
        (field.type === 'checkbox' ? false : field.type === 'number' ? 0 : '');

      controls[field.key] = [initial, this.validatorsFor(field)];
    }

    this.form = this.fb.group(controls);
    this.loadOptions();
  }

  private validatorsFor(field: CrudField): ValidatorFn[] {
    const validators: ValidatorFn[] = [];

    if (field.required && field.type !== 'checkbox') {
      validators.push(Validators.required);
    }

    if (field.maxLength) {
      validators.push(Validators.maxLength(field.maxLength));
    }

    if (field.minLength) {
      validators.push(Validators.minLength(field.minLength));
    }

    if (field.min !== undefined) {
      validators.push(Validators.min(field.min));
    }

    if (field.max !== undefined) {
      validators.push(Validators.max(field.max));
    }

    return validators;
  }

  private loadOptions(): void {
    for (const field of this.visibleFields) {
      if (field.type !== 'select' || !field.options) {
        continue;
      }

      const source: Observable<CrudSelectOption[]> =
        typeof field.options === 'function'
          ? field.options(this.data.value)
          : of(field.options);

      source.subscribe({
        next: (options) =>
          this.optionsByKey.update((current) => ({ ...current, [field.key]: options })),
        error: () =>
          this.optionsByKey.update((current) => ({ ...current, [field.key]: [] })),
      });
    }
  }

  protected optionsFor(field: CrudField): CrudSelectOption[] {
    return this.optionsByKey()[field.key] ?? [];
  }

  protected errorFor(field: CrudField): string | null {
    return firstErrorMessage(this.form.get(field.key));
  }

  /** Live normalisation, e.g. showing "SAFETY_MONTHLY_REPORT" as the user types. */
  protected onTransform(field: CrudField): void {
    if (!field.transform) {
      return;
    }

    const control = this.form.get(field.key);
    const raw = (control?.value as string) ?? '';
    const next = field.transform(raw);

    if (next !== raw) {
      control?.setValue(next, { emitEvent: false });
    }
  }

  protected submit(): void {
    if (this.form.invalid || this.busy()) {
      this.form.markAllAsTouched();
      return;
    }

    this.busy.set(true);
    this.formError.set(null);

    this.data.save(this.form.getRawValue()).subscribe({
      next: (saved) => {
        this.busy.set(false);
        this.dialogRef.close(saved ?? true);
      },
      error: (error: unknown) => {
        this.busy.set(false);

        if (error instanceof ApiError) {
          const unmatched = applyServerFieldErrors(this.form, error.fieldErrors);
          this.formError.set(unmatched.length > 0 ? unmatched.join(' ') : error.message);
          return;
        }

        this.formError.set('Could not save. Please try again.');
      },
    });
  }

  protected cancel(): void {
    this.dialogRef.close();
  }
}
