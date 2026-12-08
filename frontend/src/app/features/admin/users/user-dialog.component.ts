import { Component, inject, signal } from '@angular/core';
import { FormBuilder, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { Observable } from 'rxjs';
import {
  applyServerFieldErrors,
  clearServerFieldErrors,
  firstErrorMessage,
} from '../../../core/forms/server-errors';
import { ApiError } from '../../../core/models/api.models';
import { UserAdmin } from '../../../core/models/admin.models';
import { UserAdminService } from '../../../core/services/admin.service';

export interface UserDialogData {
  mode: 'create' | 'edit';
  user?: UserAdmin;

  /** Role names from the roles table. */
  roles: string[];

  /** Active people who can be somebody's reporting manager. */
  managers: { id: string; name: string }[];
}

/**
 * Create or edit a person: details, roles and reporting manager in one save.
 *
 * It makes the HTTP call itself so the server's refusals land on the right input —
 * "Another user already has that email address" under Email, "That would make a
 * loop" under Reporting manager — and closes only when the save succeeds.
 */
@Component({
  selector: 'app-user-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatButtonModule,
    MatIconModule,
    MatProgressBarModule,
  ],
  templateUrl: './user-dialog.component.html',
  styleUrl: './users.page.scss',
})
export class UserDialogComponent {
  protected readonly data = inject<UserDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<UserDialogComponent>);
  private readonly users = inject(UserAdminService);
  private readonly fb = inject(FormBuilder);

  protected readonly busy = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly form: FormGroup;

  /** A person cannot report to themselves; the server refuses it too. */
  protected readonly managerOptions: { id: string; name: string }[];

  constructor() {
    const user = this.data.user;

    this.form = this.fb.group({
      userName: [
        { value: user?.userName ?? '', disabled: this.data.mode === 'edit' },
        this.data.mode === 'create' ? [Validators.required, Validators.maxLength(256)] : [],
      ],
      fullName: [user?.fullName ?? '', [Validators.required, Validators.maxLength(150)]],
      email: [user?.email ?? '', [Validators.required, Validators.email, Validators.maxLength(256)]],
      employeeCode: [user?.employeeCode ?? '', [Validators.maxLength(50)]],
      department: [user?.department ?? '', [Validators.maxLength(150)]],
      designation: [user?.designation ?? '', [Validators.maxLength(150)]],
      roles: [user?.roles ?? ['Employee'], [Validators.required]],
      managerId: [user?.managerId ?? null],
      isActive: [user?.isActive ?? true],
      password: [
        '',
        this.data.mode === 'create' ? [Validators.required, Validators.minLength(8)] : [],
      ],
    });

    this.managerOptions = this.data.managers.filter((option) => option.id !== user?.id);

    // Disabled on the control, not with a [disabled] binding — a reactive form owns
    // its controls' state. getRawValue() still sends it, as true.
    if (user?.isCurrentUser) {
      this.form.get('isActive')!.disable();
    }
  }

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

    const value = this.form.getRawValue();
    const blank = (text: string | null | undefined) => (text && text.trim() ? text.trim() : null);

    const request$: Observable<unknown> =
      this.data.mode === 'create'
        ? this.users.create({
            userName: value.userName.trim(),
            fullName: value.fullName.trim(),
            email: value.email.trim(),
            employeeCode: blank(value.employeeCode),
            department: blank(value.department),
            designation: blank(value.designation),
            managerId: value.managerId || null,
            roles: value.roles,
            password: value.password,
          })
        : this.users.update(this.data.user!.id, {
            fullName: value.fullName.trim(),
            email: value.email.trim(),
            employeeCode: blank(value.employeeCode),
            department: blank(value.department),
            designation: blank(value.designation),
            managerId: value.managerId || null,
            isActive: value.isActive,
            roles: value.roles,
          });

    this.busy.set(true);

    request$.subscribe({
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

        this.formError.set(error instanceof Error ? error.message : 'That could not be saved.');
      },
    });
  }
}
