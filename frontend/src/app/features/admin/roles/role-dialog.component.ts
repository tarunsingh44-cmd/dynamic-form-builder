import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Observable } from 'rxjs';
import { AuthService } from '../../../core/auth/auth.service';
import {
  applyServerFieldErrors,
  clearServerFieldErrors,
  firstErrorMessage,
} from '../../../core/forms/server-errors';
import { ApiError } from '../../../core/models/api.models';
import { PermissionInfo, Role } from '../../../core/models/admin.models';
import { RoleAdminService } from '../../../core/services/admin.service';

export interface RoleDialogData {
  mode: 'create' | 'edit';
  role?: Role;

  /** What every permission means, from /api/roles/permissions. */
  catalog: PermissionInfo[];

  /** For somebody who may look but not change (user.read without user.write). */
  readOnly?: boolean;
}

/**
 * A role's name and what it may do.
 *
 * The checkboxes are drawn from the server's catalogue, grouped the way it groups
 * them; this component has no permission list of its own. A permission the person
 * editing does not hold is shown but cannot be ticked — the server refuses it
 * anyway, and it is kinder to say so before they press Save.
 */
@Component({
  selector: 'app-role-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatCheckboxModule,
    MatButtonModule,
    MatIconModule,
    MatTooltipModule,
    MatProgressBarModule,
  ],
  templateUrl: './role-dialog.component.html',
  styleUrls: ['../users/users.page.scss', './roles.page.scss'],
})
export class RoleDialogComponent {
  protected readonly data = inject<RoleDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<RoleDialogComponent>);
  private readonly roles = inject(RoleAdminService);
  private readonly auth = inject(AuthService);
  private readonly fb = inject(FormBuilder);

  protected readonly busy = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly locked = this.data.role?.isLocked === true;
  protected readonly builtIn = this.data.role?.isSystemRole === true;

  /** Nothing on the form can change: Administrator, or a viewer without user.write. */
  protected readonly readOnly = this.locked || this.data.readOnly === true;

  protected readonly form: FormGroup = this.fb.group({
    name: [
      { value: this.data.role?.name ?? '', disabled: this.builtIn || this.readOnly },
      [Validators.required, Validators.minLength(2), Validators.maxLength(100)],
    ],
    description: [
      { value: this.data.role?.description ?? '', disabled: this.readOnly },
      [Validators.maxLength(300)],
    ],
  });

  /** The ticked permissions, kept as a signal so the counts update as you click. */
  protected readonly selected = signal<Set<string>>(new Set(this.data.role?.permissions ?? []));

  private readonly original = new Set(this.data.role?.permissions ?? []);

  protected readonly groups = computed(() => {
    const byGroup = new Map<string, PermissionInfo[]>();

    for (const permission of this.data.catalog) {
      const list = byGroup.get(permission.group) ?? [];
      list.push(permission);
      byGroup.set(permission.group, list);
    }

    return [...byGroup.entries()].map(([name, items]) => ({ name, items }));
  });

  protected isChecked(code: string): boolean {
    return this.selected().has(code);
  }

  /**
   * Whether this box can be changed. Unticking is always allowed; ticking needs
   * the person editing to hold the permission themselves.
   */
  protected isChangeable(code: string): boolean {
    if (this.readOnly) {
      return false;
    }

    return this.selected().has(code) || this.original.has(code) || this.auth.hasPermission(code);
  }

  protected toggle(code: string, checked: boolean): void {
    this.selected.update((current) => {
      const next = new Set(current);

      if (checked) {
        next.add(code);
      } else {
        next.delete(code);
      }

      return next;
    });
  }

  protected error(name: string): string | null {
    return firstErrorMessage(this.form.get(name));
  }

  protected save(): void {
    if (this.busy() || this.readOnly) {
      return;
    }

    clearServerFieldErrors(this.form);
    this.formError.set(null);

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();

    // In the catalogue's order, so the request reads the way the screen does.
    const permissions = this.data.catalog
      .map((permission) => permission.code)
      .filter((code) => this.selected().has(code));

    const request = {
      name: String(value.name).trim(),
      description: value.description?.trim() || null,
      permissions,
    };

    const save$: Observable<unknown> =
      this.data.mode === 'create'
        ? this.roles.create(request)
        : this.roles.update(this.data.role!.id, request);

    this.busy.set(true);

    save$.subscribe({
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
