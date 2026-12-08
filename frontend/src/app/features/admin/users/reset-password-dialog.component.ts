import { Component, inject, signal } from '@angular/core';
import {
  AbstractControl,
  FormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import {
  applyServerFieldErrors,
  clearServerFieldErrors,
  firstErrorMessage,
} from '../../../core/forms/server-errors';
import { ApiError } from '../../../core/models/api.models';
import { UserAdmin } from '../../../core/models/admin.models';
import { UserAdminService } from '../../../core/services/admin.service';

function samePassword(group: AbstractControl): ValidationErrors | null {
  const first = group.get('newPassword')?.value;
  const second = group.get('confirm')?.value;
  return first && second && first !== second ? { mismatch: true } : null;
}

/**
 * Sets a temporary password. The person must change it at their next sign-in, and
 * any session they had is ended — whoever was using their account is signed out.
 */
@Component({
  selector: 'app-reset-password-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatIconModule,
  ],
  template: `
    <h2 mat-dialog-title>Reset password — {{ user.fullName }}</h2>

    <mat-dialog-content>
      <form [formGroup]="form" class="ua-form" (ngSubmit)="save()" id="reset-form">
        <p class="ua-note">
          They will be asked to choose their own password the next time they sign in,
          and anybody currently signed in as them is signed out.
        </p>

        @if (formError(); as message) {
          <p class="ua-banner" role="alert">
            <mat-icon>error_outline</mat-icon>
            <span>{{ message }}</span>
          </p>
        }

        <mat-form-field appearance="outline" class="ua-full">
          <mat-label>Temporary password</mat-label>
          <input
            matInput
            type="password"
            formControlName="newPassword"
            autocomplete="new-password"
            data-field="newPassword"
          />
          <mat-error>{{ error('newPassword') }}</mat-error>
        </mat-form-field>

        <mat-form-field appearance="outline" class="ua-full">
          <mat-label>Type it again</mat-label>
          <input
            matInput
            type="password"
            formControlName="confirm"
            autocomplete="new-password"
            data-field="confirm"
          />
        </mat-form-field>

        @if (form.hasError('mismatch') && form.get('confirm')?.touched) {
          <p class="ua-inline-error">The two passwords do not match.</p>
        }
      </form>
    </mat-dialog-content>

    <mat-dialog-actions align="end">
      <button mat-button type="button" mat-dialog-close [disabled]="busy()">Cancel</button>
      <button
        mat-flat-button
        color="primary"
        type="submit"
        form="reset-form"
        [disabled]="busy()"
        data-action="confirm-reset"
      >
        Reset password
      </button>
    </mat-dialog-actions>
  `,
  styleUrl: './users.page.scss',
})
export class ResetPasswordDialogComponent {
  protected readonly user = inject<UserAdmin>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<ResetPasswordDialogComponent>);
  private readonly users = inject(UserAdminService);
  private readonly fb = inject(FormBuilder);

  protected readonly busy = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly form = this.fb.group(
    {
      newPassword: ['', [Validators.required, Validators.minLength(8)]],
      confirm: ['', [Validators.required]],
    },
    { validators: samePassword },
  );

  protected error(name: string): string | null {
    return firstErrorMessage(this.form.get(name));
  }

  protected save(): void {
    if (this.busy()) {
      return;
    }

    clearServerFieldErrors(this.form);
    this.formError.set(null);

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.busy.set(true);

    this.users.resetPassword(this.user.id, this.form.value.newPassword!).subscribe({
      next: () => {
        this.busy.set(false);
        this.dialogRef.close(true);
      },
      error: (error: unknown) => {
        this.busy.set(false);

        if (error instanceof ApiError) {
          const unmatched = applyServerFieldErrors(this.form, error.fieldErrors);
          this.formError.set(unmatched.length > 0 ? unmatched.join(' ') : error.message);
          return;
        }

        this.formError.set(error instanceof Error ? error.message : 'That could not be reset.');
      },
    });
  }
}
