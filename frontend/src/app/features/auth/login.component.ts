import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { ActivatedRoute, Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { AppConfigService } from '../../core/config/app-config';
import { applyServerFieldErrors } from '../../core/forms/server-errors';
import { ApiError } from '../../core/models/api.models';

@Component({
  selector: 'app-login',
  imports: [
    ReactiveFormsModule,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatIconModule,
    MatProgressBarModule,
  ],
  templateUrl: './login.component.html',
  styleUrl: './login.component.scss',
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly config = inject(AppConfigService);

  protected readonly appName = this.config.appName;
  protected readonly tenantName = this.config.tenantName;

  protected readonly busy = signal(false);
  protected readonly failure = signal<string | null>(null);
  protected readonly hidePassword = signal(true);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    userName: ['', [Validators.required, Validators.maxLength(256)]],
    password: ['', [Validators.required, Validators.maxLength(200)]],
  });

  protected submit(): void {
    if (this.form.invalid || this.busy()) {
      this.form.markAllAsTouched();
      return;
    }

    this.busy.set(true);
    this.failure.set(null);

    this.auth.login(this.form.getRawValue()).subscribe({
      next: () => {
        this.busy.set(false);

        // mustChangePassword is enforced again by authGuard; routing there directly
        // avoids a pointless bounce through the dashboard.
        if (this.auth.mustChangePassword()) {
          void this.router.navigate(['/change-password']);
          return;
        }

        const returnUrl = this.route.snapshot.queryParamMap.get('returnUrl') ?? '/';
        void this.router.navigateByUrl(returnUrl);
      },
      error: (error: unknown) => {
        this.busy.set(false);

        if (error instanceof ApiError) {
          applyServerFieldErrors(this.form, error.fieldErrors);
          this.failure.set(error.message);
          return;
        }

        this.failure.set('Sign-in failed. Please try again.');
      },
    });
  }
}
