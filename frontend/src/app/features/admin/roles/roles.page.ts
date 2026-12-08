import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTableModule } from '@angular/material/table';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../../core/auth/auth.service';
import { Permission } from '../../../core/auth/auth.models';
import { PermissionInfo, Role } from '../../../core/models/admin.models';
import { RoleAdminService } from '../../../core/services/admin.service';
import { NotificationService } from '../../../core/ui/notification.service';
import { RoleDialogComponent, RoleDialogData } from './role-dialog.component';

/**
 * Phase 9 — roles and what each may do.
 *
 * This is the screen that closes the gap Phase 8 left open: a workflow step can
 * route to "Fleet Manager" only if Fleet Manager exists, and until now nothing
 * short of a developer could make one.
 */
@Component({
  selector: 'app-roles-page',
  imports: [
    RouterLink,
    RouterLinkActive,
    MatCardModule,
    MatTableModule,
    MatButtonModule,
    MatIconModule,
    MatMenuModule,
    MatTabsModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './roles.page.html',
  styleUrls: ['../users/users.page.scss', './roles.page.scss'],
})
export class RolesPage {
  private readonly roles = inject(RoleAdminService);
  private readonly dialog = inject(MatDialog);
  private readonly notifications = inject(NotificationService);
  private readonly auth = inject(AuthService);

  protected readonly rows = signal<Role[]>([]);
  protected readonly catalog = signal<PermissionInfo[]>([]);
  protected readonly loading = signal(true);

  protected readonly canWrite = computed(() => this.auth.hasPermission(Permission.UserWrite));

  protected readonly columns = ['name', 'permissions', 'people', 'steps', 'actions'];

  constructor() {
    this.load();

    this.roles.permissions().subscribe({
      next: (catalog) => this.catalog.set(catalog),
      error: () => this.catalog.set([]),
    });
  }

  protected load(): void {
    this.loading.set(true);

    this.roles.list().subscribe({
      next: (roles) => {
        this.rows.set(roles);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.rows.set([]);
        this.loading.set(false);
        this.notifications.error(
          error instanceof Error ? error.message : 'The roles could not be loaded.',
        );
      },
    });
  }

  protected create(): void {
    this.open({ mode: 'create', catalog: this.catalog() });
  }

  protected edit(role: Role): void {
    this.open({ mode: 'edit', role, catalog: this.catalog(), readOnly: !this.canWrite() });
  }

  private open(data: RoleDialogData): void {
    this.dialog
      .open(RoleDialogComponent, { data, width: '720px', maxWidth: '95vw' })
      .afterClosed()
      .subscribe((saved) => {
        if (saved) {
          this.notifications.success(
            data.mode === 'create'
              ? 'Role created. It can be given to people and used in approval steps straight away.'
              : 'Role saved. People holding it get the change at their next sign-in.',
          );
          this.load();
        }
      });
  }

  protected remove(role: Role): void {
    this.roles.remove(role.id).subscribe({
      next: () => {
        this.notifications.success(`'${role.name}' deleted.`);
        this.load();
      },
      error: (error: unknown) =>
        this.notifications.error(
          error instanceof Error ? error.message : 'That role could not be deleted.',
        ),
    });
  }

  /** "12 of 15", or the labels when there are only a few. */
  protected summary(role: Role): string {
    const total = this.catalog().length || 15;

    if (role.permissions.length === total) {
      return 'Every permission';
    }

    if (role.permissions.length <= 3) {
      const labels = role.permissions.map(
        (code) => this.catalog().find((permission) => permission.code === code)?.label ?? code,
      );

      return labels.length > 0 ? labels.join(', ') : 'No permissions';
    }

    return `${role.permissions.length} of ${total} permissions`;
  }
}
