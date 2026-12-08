import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { exhaustMap, takeWhile, tap, timer } from 'rxjs';
import { applyServerFieldErrors } from '../../../core/forms/server-errors';
import { ApiError } from '../../../core/models/api.models';
import {
  ConnectionVerdict,
  DatabaseStatus,
  describeConnectionTest,
} from '../../../core/models/system-database.models';
import { SystemDatabaseService } from '../../../core/services/system-database.service';
import { SetupField, isSetupFieldVisible } from '../../../core/setup/setup.models';

export interface ChangeConnectionDialogData {
  status: DatabaseStatus;
}

type Phase = 'edit' | 'saving' | 'restarting' | 'ready';

/** Polling starts this long after the save, once the API has had time to stop. */
const FIRST_CHECK_MS = 3000;
const CHECK_EVERY_MS = 1500;
/** Up without ever being seen down (IIS holds requests while it restarts) counts after this. */
const TRUST_UP_AFTER_MS = 12000;
/** After this, say it is taking long and what to check. */
const SLOW_AFTER_MS = 45000;

/**
 * Phase 12C — points the engine at the same database somewhere else: a moved server,
 * a new login or password. The database type does not change here.
 *
 * Fields come from the API (the same description the Setup page draws), filled with
 * the current values; passwords are never sent to the browser, so a blank password
 * means "keep the current one". Save is offered only after a test that reached a
 * database with this application's tables, and the API tests again before it saves.
 */
@Component({
  selector: 'app-change-connection-dialog',
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatCheckboxModule,
    MatDialogModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
  ],
  templateUrl: './change-connection-dialog.component.html',
  styleUrl: './database.page.scss',
})
export class ChangeConnectionDialogComponent {
  protected readonly data = inject<ChangeConnectionDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject<MatDialogRef<ChangeConnectionDialogComponent, boolean>>(MatDialogRef);
  private readonly service = inject(SystemDatabaseService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly provider = this.data.status.fields;
  protected readonly form = new FormGroup<Record<string, FormControl>>({});
  private readonly values = signal<Record<string, unknown>>({});

  protected readonly visibleFields = computed(() => {
    const values = this.values();
    return this.provider.fields.filter((f) => isSetupFieldVisible(f, this.provider, values));
  });

  protected readonly hidePassword = signal(true);

  protected readonly phase = signal<Phase>('edit');
  protected readonly testBusy = signal(false);
  protected readonly verdict = signal<ConnectionVerdict | null>(null);
  protected readonly testError = signal<string | null>(null);
  protected readonly saveError = signal<string | null>(null);
  protected readonly target = signal('');
  protected readonly slow = signal(false);

  protected readonly canSave = computed(
    () => this.phase() === 'edit' && !this.testBusy() && this.verdict()?.usable === true,
  );

  constructor() {
    const current = this.data.status.currentValues ?? {};

    for (const field of this.provider.fields) {
      this.form.addControl(
        field.key,
        new FormControl(this.initialValue(field, current[field.key]), {
          nonNullable: true,
          validators: this.validatorsFor(field),
        }),
      );
    }

    this.values.set(this.form.getRawValue());
    this.applyVisibility();

    this.form.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.values.set(this.form.getRawValue());
      this.applyVisibility();
      // Any change means the last test no longer describes these details.
      this.verdict.set(null);
      this.testError.set(null);
      this.saveError.set(null);
    });
  }

  protected test(): void {
    if (this.testBusy() || this.phase() !== 'edit') {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.testBusy.set(true);
    this.verdict.set(null);
    this.testError.set(null);
    this.saveError.set(null);

    const values = this.payload();

    this.service.testProposed(values).subscribe({
      next: (result) => {
        this.testBusy.set(false);
        this.verdict.set(describeConnectionTest(result, values['database'] ?? ''));
      },
      error: (error: unknown) => {
        this.testBusy.set(false);

        if (error instanceof ApiError) {
          applyServerFieldErrors(this.form, error.fieldErrors);
        }

        this.testError.set(this.messageOf(error, 'The connection could not be tested.'));
      },
    });
  }

  protected save(): void {
    if (!this.canSave()) {
      return;
    }

    this.phase.set('saving');
    this.saveError.set(null);

    this.service.changeConnection(this.payload()).subscribe({
      next: (result) => {
        this.target.set(result.target);
        this.phase.set('restarting');
        this.waitForRestart();
      },
      error: (error: unknown) => {
        this.phase.set('edit');

        if (error instanceof ApiError) {
          applyServerFieldErrors(this.form, error.fieldErrors);
        }

        // The API tested again and said no: the earlier test no longer stands.
        this.verdict.set(null);
        this.saveError.set(this.messageOf(error, 'The connection could not be changed.'));
      },
    });
  }

  protected cancel(): void {
    if (this.phase() === 'edit') {
      this.dialogRef.close(false);
    }
  }

  protected done(): void {
    this.dialogRef.close(true);
  }

  protected errorFor(control: AbstractControl | null, field: SetupField): string | null {
    if (!control || !control.touched || !control.errors) {
      return null;
    }

    const errors = control.errors;

    if (errors['server']) {
      return (errors['server'] as string[]).join(' ');
    }

    if (errors['required']) {
      return `${field.label} is required.`;
    }

    if (errors['min'] || errors['max'] || errors['pattern']) {
      return `${field.label} must be a number from 1 to 65535.`;
    }

    return `${field.label} is not valid.`;
  }

  /**
   * The API stops about two seconds after it answers, and IIS, a service or Docker
   * start it again on the new settings. Wait until it has gone and come back — or,
   * where IIS holds the requests and it never looks down, until it has answered
   * after long enough for the old process to be gone.
   */
  private waitForRestart(): void {
    const started = Date.now();
    let seenDown = false;

    timer(FIRST_CHECK_MS, CHECK_EVERY_MS)
      .pipe(
        exhaustMap(() => this.service.isUp()),
        tap((up) => {
          if (!up) {
            seenDown = true;
          }

          this.slow.set(Date.now() - started >= SLOW_AFTER_MS);
        }),
        takeWhile((up) => !(up && (seenDown || Date.now() - started >= TRUST_UP_AFTER_MS)), true),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        complete: () => {
          // Completes when it is back (or when the dialog is destroyed, where nothing is shown).
          this.slow.set(false);
          this.phase.set('ready');
        },
      });
  }

  /** Every field as text, the way the API reads it. Hidden fields included; it ignores them. */
  private payload(): Record<string, string> {
    const raw = this.form.getRawValue();
    const values: Record<string, string> = {};

    for (const field of this.provider.fields) {
      const value = raw[field.key];
      values[field.key] =
        field.type === 'checkbox' ? (value ? 'true' : 'false') : String(value ?? '').trim();
    }

    return values;
  }

  private applyVisibility(): void {
    const values = this.form.getRawValue();

    for (const field of this.provider.fields) {
      const control = this.form.get(field.key);
      const visible = isSetupFieldVisible(field, this.provider, values);

      if (visible && control?.disabled) {
        control.enable({ emitEvent: false });
      } else if (!visible && control?.enabled) {
        control.disable({ emitEvent: false });
      }
    }
  }

  private initialValue(field: SetupField, current: string | null | undefined): string | boolean {
    // Never prefilled: the API does not send passwords. Blank keeps the current one.
    if (field.type === 'password') {
      return '';
    }

    const value = current ?? field.defaultValue ?? '';

    if (field.type === 'checkbox') {
      return String(value).toLowerCase() === 'true';
    }

    return value;
  }

  private validatorsFor(field: SetupField): ValidatorFn[] {
    const validators: ValidatorFn[] = [];

    // Passwords are optional here: blank keeps the current one.
    if (field.required && field.type !== 'checkbox' && field.type !== 'password') {
      validators.push(Validators.required);
    }

    if (field.type === 'number') {
      validators.push(Validators.pattern(/^\d+$/), Validators.min(1), Validators.max(65535));
    }

    return validators;
  }

  private messageOf(error: unknown, fallback: string): string {
    return error instanceof ApiError || error instanceof Error ? error.message || fallback : fallback;
  }
}
