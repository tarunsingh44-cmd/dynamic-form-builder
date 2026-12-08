import { Component, inject, signal } from '@angular/core';
import {
  AbstractControl,
  FormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { applyServerFieldErrors, firstErrorMessage } from '../../core/forms/server-errors';
import { ApiError } from '../../core/models/api.models';
import { NotificationService } from '../../core/ui/notification.service';

@Component({
  selector: 'app-change-password',
  imports: [
    ReactiveFormsModule,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatIconModule,
  ],
  templateUrl: './change-password.component.html',
  styleUrl: './change-password.component.scss',
})
export class ChangePasswordComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly notifications = inject(NotificationService);

  protected readonly busy = signal(false);
  protected readonly formLevelErrors = signal<string[]>([]);
  protected readonly forced = this.auth.mustChangePassword;

  protected readonly form = inject(FormBuilder).nonNullable.group(
    {
      currentPassword: ['', [Validators.required]],
      newPassword: ['', [Validators.required, Validators.minLength(8)]],
      confirmPassword: ['', [Validators.required]],
    },
    { validators: [matchPasswords] },
  );

  protected errorFor(controlName: string): string | null {
    return firstErrorMessage(this.form.get(controlName));
  }

  protected submit(): void {
    if (this.form.invalid || this.busy()) {
      this.form.markAllAsTouched();
      return;
    }

    this.busy.set(true);
    this.formLevelErrors.set([]);

    const { currentPassword, newPassword } = this.form.getRawValue();

    this.auth.changePassword({ currentPassword, newPassword }).subscribe({
      next: () => {
        this.busy.set(false);
        this.notifications.success('Password changed. Please sign in again.');

        // The server revoked every refresh token, so the session is over by design.
        this.auth.clearSession();
        void this.router.navigate(['/login']);
      },
      error: (error: unknown) => {
        this.busy.set(false);

        if (error instanceof ApiError) {
          const unmatched = applyServerFieldErrors(this.form, error.fieldErrors);
          this.formLevelErrors.set(unmatched.length > 0 ? unmatched : [error.message]);
          return;
        }

        this.formLevelErrors.set(['Password could not be changed.']);
      },
    });
  }
}

/** Cross-field rule; reported on the confirm control so the message lands there. */
function matchPasswords(group: AbstractControl): ValidationErrors | null {
  const next = group.get('newPassword');
  const confirm = group.get('confirmPassword');

  if (!next || !confirm || !confirm.value) {
    return null;
  }

  if (next.value === confirm.value) {
    if (confirm.hasError('mismatch')) {
      const { mismatch, ...rest } = confirm.errors ?? {};
      confirm.setErrors(Object.keys(rest).length > 0 ? rest : null);
    }

    return null;
  }

  confirm.setErrors({ ...(confirm.errors ?? {}), mismatch: true });
  return { mismatch: true };
}
