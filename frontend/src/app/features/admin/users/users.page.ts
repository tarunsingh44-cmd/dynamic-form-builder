import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTableModule } from '@angular/material/table';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { forkJoin } from 'rxjs';
import { AuthService } from '../../../core/auth/auth.service';
import { Permission } from '../../../core/auth/auth.models';
import { UserAdmin } from '../../../core/models/admin.models';
import { RoleAdminService, UserAdminService } from '../../../core/services/admin.service';
import { NotificationService } from '../../../core/ui/notification.service';
import { ResetPasswordDialogComponent } from './reset-password-dialog.component';
import { UserDialogComponent, UserDialogData } from './user-dialog.component';

/**
 * Phase 9 — people: who they are, what roles they hold, who they report to.
 *
 * The roles offered come from the roles table and the managers from the users
 * table; there is no list of either in this file. What the screen will and will
 * not let you do is a courtesy — the server makes every one of the same checks
 * again when the save arrives.
 */
@Component({
  selector: 'app-users-page',
  imports: [
    FormsModule,
    RouterLink,
    RouterLinkActive,
    MatCardModule,
    MatTableModule,
    MatPaginatorModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatIconModule,
    MatMenuModule,
    MatTabsModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './users.page.html',
  styleUrl: './users.page.scss',
})
export class UsersPage {
  private readonly users = inject(UserAdminService);
  private readonly roles = inject(RoleAdminService);
  private readonly dialog = inject(MatDialog);
  private readonly notifications = inject(NotificationService);
  private readonly auth = inject(AuthService);

  protected readonly rows = signal<UserAdmin[]>([]);
  protected readonly total = signal(0);
  protected readonly loading = signal(true);

  protected readonly page = signal(1);
  protected readonly pageSize = signal(25);
  protected readonly search = signal('');

  protected readonly canWrite = computed(() => this.auth.hasPermission(Permission.UserWrite));

  protected readonly columns = ['name', 'contact', 'roles', 'manager', 'status', 'actions'];

  constructor() {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);

    this.users
      .list({ page: this.page(), pageSize: this.pageSize(), search: this.search() || null })
      .subscribe({
        next: (result) => {
          this.rows.set(result.items);
          this.total.set(result.totalCount);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          this.rows.set([]);
          this.total.set(0);
          this.loading.set(false);
          this.notifications.error(
            error instanceof Error ? error.message : 'The users could not be loaded.',
          );
        },
      });
  }

  protected applySearch(): void {
    this.page.set(1);
    this.load();
  }

  protected onPage(event: PageEvent): void {
    this.page.set(event.pageIndex + 1);
    this.pageSize.set(event.pageSize);
    this.load();
  }

  protected create(): void {
    this.openDialog({ mode: 'create' });
  }

  protected edit(user: UserAdmin): void {
    this.openDialog({ mode: 'edit', user });
  }

  /**
   * The dialog needs the role names and the possible managers. Both are fetched
   * when it opens rather than cached, so a role created a minute ago on the Roles
   * tab is offered straight away.
   */
  private openDialog(partial: Pick<UserDialogData, 'mode' | 'user'>): void {
    forkJoin({
      roles: this.roles.list(),
      people: this.users.list({ page: 1, pageSize: 200, sortBy: 'fullName' }),
    }).subscribe({
      next: ({ roles, people }) => {
        const data: UserDialogData = {
          ...partial,
          roles: roles.map((role) => role.name),
          managers: people.items
            .filter((person) => person.isActive)
            .map((person) => ({ id: person.id, name: person.fullName })),
        };

        this.dialog
          .open(UserDialogComponent, { data, width: '720px', maxWidth: '95vw' })
          .afterClosed()
          .subscribe((saved) => {
            if (saved) {
              this.notifications.success(
                partial.mode === 'create'
                  ? 'User created. They must change the temporary password at first sign-in.'
                  : 'User saved.',
              );
              this.load();
            }
          });
      },
      error: (error: unknown) =>
        this.notifications.error(
          error instanceof Error ? error.message : 'The roles could not be loaded.',
        ),
    });
  }

  protected resetPassword(user: UserAdmin): void {
    this.dialog
      .open(ResetPasswordDialogComponent, { data: user, width: '480px', maxWidth: '95vw' })
      .afterClosed()
      .subscribe((done) => {
        if (done) {
          this.notifications.success(`Password reset. ${user.fullName} must change it at next sign-in.`);
          this.load();
        }
      });
  }

  /**
   * Activate or deactivate through the same full update the dialog uses, so the
   * same server rules apply: not yourself, not the last administrator.
   */
  protected toggleActive(user: UserAdmin): void {
    this.users
      .update(user.id, {
        email: user.email,
        fullName: user.fullName,
        department: user.department,
        designation: user.designation,
        employeeCode: user.employeeCode,
        managerId: user.managerId,
        roles: user.roles,
        isActive: !user.isActive,
      })
      .subscribe({
        next: () => {
          this.notifications.success(user.isActive ? 'User deactivated.' : 'User activated.');
          this.load();
        },
        error: (error: unknown) =>
          this.notifications.error(
            error instanceof Error ? error.message : 'That could not be changed.',
          ),
      });
  }

  protected lastSeen(user: UserAdmin): string {
    return user.lastLoginAtUtc ? new Date(user.lastLoginAtUtc).toLocaleDateString() : 'Never';
  }
}
