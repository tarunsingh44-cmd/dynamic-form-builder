import { Component, DestroyRef, computed, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormBuilder,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatStepper, MatStepperModule } from '@angular/material/stepper';
import { Router } from '@angular/router';
import { Subscription, catchError, of, switchMap, takeWhile, timer } from 'rxjs';
import { AppConfigService } from '../../core/config/app-config';
import { applyServerFieldErrors } from '../../core/forms/server-errors';
import { ApiError } from '../../core/models/api.models';
import {
  ConnectionTestResult,
  InstallStatus,
  SetupField,
  SetupProvider,
  SetupStatus,
  isSetupFieldVisible,
} from '../../core/setup/setup.models';
import { SetupApi } from '../../core/setup/setup.service';

type AdminControl = 'userName' | 'fullName' | 'email' | 'password' | 'confirm';

const passwordsMatch: ValidatorFn = (group: AbstractControl): ValidationErrors | null => {
  const password = group.get('password')?.value;
  const confirm = group.get('confirm')?.value;
  return password && confirm && password !== confirm ? { mismatch: true } : null;
};

/**
 * Phase 12B — first-time setup of a new installation: the setup key, the database,
 * the first administrator, then install with live progress.
 *
 * The database step draws whatever fields the API describes for each database, so a
 * new database type needs no change here. Nothing on this page is trusted by the
 * API: it checks the key on every call, and validates and tests everything again
 * when Install is pressed.
 */
@Component({
  selector: 'app-setup-page',
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressBarModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatStepperModule,
  ],
  templateUrl: './setup.page.html',
  styleUrl: './setup.page.scss',
})
export class SetupPage {
  private readonly api = inject(SetupApi);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly fb = inject(FormBuilder);
  private readonly stepper = viewChild(MatStepper);

  protected readonly appName = inject(AppConfigService).appName;

  protected readonly status = signal<SetupStatus | null>(null);
  protected readonly loadFailed = signal(false);

  // ---- 1. Setup key
  protected readonly keyForm = this.fb.nonNullable.group({ key: ['', Validators.required] });
  protected readonly key = signal<string | null>(null);
  protected readonly keyBusy = signal(false);
  protected readonly keyError = signal<string | null>(null);
  protected readonly hideKey = signal(true);

  // ---- 2. Database
  protected readonly providers = computed(() => this.status()?.providers ?? []);
  protected readonly providerCode = signal<string | null>(null);
  protected readonly provider = computed(
    () => this.providers().find((p) => p.code === this.providerCode()) ?? null,
  );
  protected dbForm = new FormGroup<Record<string, FormControl>>({});
  private readonly dbValues = signal<Record<string, unknown>>({});
  protected readonly visibleFields = computed(() => {
    const provider = this.provider();
    const values = this.dbValues();
    return provider ? provider.fields.filter((f) => isSetupFieldVisible(f, provider, values)) : [];
  });
  protected readonly testBusy = signal(false);
  protected readonly testResult = signal<ConnectionTestResult | null>(null);
  protected readonly testError = signal<string | null>(null);
  protected readonly hidePassword = signal(true);
  private dbChanges?: Subscription;

  // ---- 3. Administrator
  protected readonly adminForm = this.fb.nonNullable.group(
    {
      userName: ['admin', [Validators.required, Validators.maxLength(256)]],
      fullName: ['System Administrator', [Validators.required, Validators.maxLength(150)]],
      email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
      password: ['', [Validators.required, Validators.minLength(8), Validators.maxLength(200)]],
      confirm: ['', Validators.required],
    },
    { validators: passwordsMatch },
  );
  protected readonly hideAdminPassword = signal(true);

  // ---- 4. Install
  protected readonly install = signal<InstallStatus | null>(null);
  protected readonly installBusy = signal(false);
  protected readonly installError = signal<string | null>(null);
  protected readonly lostContact = signal(false);
  protected readonly restart = signal<'waiting' | 'slow' | 'ready' | null>(null);

  protected readonly installing = computed(
    () => this.installBusy() || this.install()?.state === 'running',
  );
  protected readonly succeeded = computed(() => this.install()?.state === 'succeeded');
  protected readonly locked = computed(() => this.installing() || this.succeeded());

  constructor() {
    this.load();
  }

  protected load(): void {
    this.loadFailed.set(false);

    this.api
      .status()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => {
          if (!status.required) {
            this.api.markDone();
            void this.router.navigate(['/login']);
            return;
          }

          this.status.set(status);

          if (!this.providerCode() && status.providers?.length) {
            this.selectProvider(status.providers[0].code);
          }
        },
        error: () => this.loadFailed.set(true),
      });
  }

  // ------------------------------------------------------------------ 1. key

  protected verifyKey(): void {
    if (this.keyForm.invalid || this.keyBusy()) {
      this.keyForm.markAllAsTouched();
      return;
    }

    const key = this.keyForm.controls.key.value.trim();
    this.keyBusy.set(true);
    this.keyError.set(null);

    this.api.verifyKey(key).subscribe({
      next: () => {
        this.keyBusy.set(false);
        this.key.set(key);
        // Let the step's [completed] binding update before moving on.
        setTimeout(() => this.stepper()?.next());
      },
      error: (error: unknown) => {
        this.keyBusy.set(false);
        this.keyError.set(this.messageOf(error, 'The setup key could not be checked.'));
      },
    });
  }

  // ------------------------------------------------------------- 2. database

  protected selectProvider(code: string): void {
    if (this.providerCode() === code || this.locked()) {
      return;
    }

    const provider = this.providers().find((p) => p.code === code);

    if (!provider) {
      return;
    }

    this.providerCode.set(code);

    const form = new FormGroup<Record<string, FormControl>>({});

    for (const field of provider.fields) {
      form.addControl(field.key, new FormControl(this.initialValue(field), {
        nonNullable: true,
        validators: this.validatorsFor(field),
      }));
    }

    this.dbChanges?.unsubscribe();
    this.dbForm = form;
    this.dbValues.set(form.getRawValue());
    this.applyVisibility(provider);
    this.testResult.set(null);
    this.testError.set(null);

    this.dbChanges = form.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.dbValues.set(form.getRawValue());
        this.applyVisibility(provider);
        // Any change means the last test no longer describes these details.
        this.testResult.set(null);
        this.testError.set(null);
      });
  }

  protected testConnection(): void {
    const provider = this.provider();
    const key = this.key();

    if (!provider || !key || this.testBusy()) {
      return;
    }

    if (this.dbForm.invalid) {
      this.dbForm.markAllAsTouched();
      return;
    }

    this.testBusy.set(true);
    this.testResult.set(null);
    this.testError.set(null);

    this.api.testConnection(key, { provider: provider.code, values: this.databaseValues() }).subscribe({
      next: (result) => {
        this.testBusy.set(false);
        this.testResult.set(result);
      },
      error: (error: unknown) => {
        this.testBusy.set(false);

        if (error instanceof ApiError) {
          applyServerFieldErrors(this.dbForm, error.fieldErrors);
        }

        this.testError.set(this.messageOf(error, 'The connection could not be tested.'));
      },
    });
  }

  protected optionLabel(field: SetupField, value: unknown): string {
    if (field.type === 'checkbox') {
      return value ? 'Yes' : 'No';
    }

    return field.options?.find((o) => o.value === value)?.label ?? String(value ?? '');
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

  // -------------------------------------------------------- 3. administrator

  protected adminError(name: AdminControl): string | null {
    const control = this.adminForm.controls[name];

    if (!control.touched || !control.errors) {
      return null;
    }

    const errors = control.errors;

    if (errors['server']) {
      return (errors['server'] as string[]).join(' ');
    }

    if (errors['required']) {
      return 'This is required.';
    }

    if (errors['email']) {
      return 'Enter a valid email address.';
    }

    if (errors['minlength']) {
      return 'At least 8 characters.';
    }

    return 'This is not valid.';
  }

  protected confirmAdmin(): void {
    if (this.adminForm.invalid) {
      this.adminForm.markAllAsTouched();
      return;
    }

    setTimeout(() => this.stepper()?.next());
  }

  // --------------------------------------------------------------- 4. install

  protected summary(): { label: string; value: string }[] {
    const provider = this.provider();

    if (!provider) {
      return [];
    }

    const values = this.dbForm.getRawValue();

    return [
      { label: 'Database', value: provider.label },
      ...this.visibleFields()
        .filter((f) => f.type !== 'password')
        .map((f) => ({ label: f.label, value: this.optionLabel(f, values[f.key]) })),
      { label: 'Administrator', value: this.adminForm.controls.userName.value },
      { label: 'Administrator email', value: this.adminForm.controls.email.value },
    ];
  }

  protected startInstall(): void {
    const provider = this.provider();
    const key = this.key();

    if (!provider || !key || this.installing() || this.succeeded()) {
      return;
    }

    const admin = this.adminForm.getRawValue();

    this.installBusy.set(true);
    this.installError.set(null);
    this.lostContact.set(false);

    this.api
      .install(key, {
        provider: provider.code,
        values: this.databaseValues(),
        administrator: {
          userName: admin.userName.trim(),
          fullName: admin.fullName.trim(),
          email: admin.email.trim(),
          password: admin.password,
        },
      })
      .subscribe({
        next: (status) => {
          this.installBusy.set(false);
          this.install.set(status);
          this.followProgress(key);
        },
        error: (error: unknown) => {
          this.installBusy.set(false);

          // Started from another window, or this page was reloaded mid-install.
          if (error instanceof ApiError && error.code === 'install_in_progress') {
            this.followProgress(key);
            return;
          }

          this.installError.set(this.messageOf(error, 'Install could not start.'));

          if (error instanceof ApiError && error.fieldErrors) {
            this.showFieldErrors(error.fieldErrors);
          }
        },
      });
  }

  protected tryAgain(): void {
    this.install.set(null);
    this.installError.set(null);
    this.startInstall();
  }

  protected goToSignIn(): void {
    void this.router.navigate(['/login']);
  }

  protected stepIcon(status: string): string {
    switch (status) {
      case 'done':
        return 'check_circle';
      case 'failed':
        return 'error';
      default:
        return 'radio_button_unchecked';
    }
  }

  // ---------------------------------------------------------------- helpers

  private followProgress(key: string): void {
    let misses = 0;

    timer(1000, 1000)
      .pipe(
        switchMap(() => this.api.progress(key).pipe(catchError(() => of(undefined)))),
        takeWhile((status) => status === undefined || status === null || status.state === 'running', true),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((status) => {
        if (status === undefined) {
          misses++;
          this.lostContact.set(misses >= 10);
          return;
        }

        misses = 0;
        this.lostContact.set(false);

        if (status) {
          this.install.set(status);

          if (status.state === 'succeeded') {
            this.waitForRestart();
          }
        }
      });
  }

  /** The API stops itself after setup; wait until it is back with its database. */
  private waitForRestart(): void {
    this.restart.set('waiting');
    let attempts = 0;

    timer(4000, 2000)
      .pipe(
        switchMap(() => this.api.status().pipe(catchError(() => of(null)))),
        takeWhile((status) => !(status && !status.required), true),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((status) => {
        attempts++;

        if (status && !status.required) {
          this.api.markDone();
          this.restart.set('ready');
          return;
        }

        if (attempts >= 15) {
          this.restart.set('slow');
        }
      });
  }

  /** administrator.* goes to the administrator step, anything else to the database step. */
  private showFieldErrors(fieldErrors: Record<string, string[]>): void {
    const admin: Record<string, string[]> = {};
    const database: Record<string, string[]> = {};

    for (const [key, messages] of Object.entries(fieldErrors)) {
      if (key.startsWith('administrator.')) {
        admin[key.substring('administrator.'.length)] = messages;
      } else {
        database[key] = messages;
      }
    }

    applyServerFieldErrors(this.adminForm, admin);
    applyServerFieldErrors(this.dbForm, database);

    const target = Object.keys(database).length > 0 ? 1 : 2;

    // After change detection: the steps were locked while the request ran, and a
    // locked step refuses to be selected until its [editable] binding catches up.
    setTimeout(() => {
      const stepper = this.stepper();

      if (stepper) {
        stepper.selectedIndex = target;
      }
    });
  }

  /** Every field as text, the way the API reads them; hidden fields included (it ignores them). */
  private databaseValues(): Record<string, string> {
    const raw = this.dbForm.getRawValue();
    const values: Record<string, string> = {};

    for (const field of this.provider()?.fields ?? []) {
      const value = raw[field.key];
      values[field.key] = field.type === 'checkbox' ? (value ? 'true' : 'false') : String(value ?? '');
    }

    return values;
  }

  private applyVisibility(provider: SetupProvider): void {
    const values = this.dbForm.getRawValue();

    for (const field of provider.fields) {
      const control = this.dbForm.get(field.key);
      const visible = isSetupFieldVisible(field, provider, values);

      if (visible && control?.disabled) {
        control.enable({ emitEvent: false });
      } else if (!visible && control?.enabled) {
        control.disable({ emitEvent: false });
      }
    }
  }

  private initialValue(field: SetupField): string | boolean {
    if (field.type === 'checkbox') {
      return (field.defaultValue ?? 'false').toLowerCase() === 'true';
    }

    return field.defaultValue ?? '';
  }

  private validatorsFor(field: SetupField): ValidatorFn[] {
    const validators: ValidatorFn[] = [];

    if (field.required && field.type !== 'checkbox') {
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
