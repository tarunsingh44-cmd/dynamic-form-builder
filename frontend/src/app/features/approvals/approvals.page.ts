import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router, RouterLink } from '@angular/router';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { Permission } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { ApprovalInboxItem } from '../../core/models/workflow.models';
import { ApprovalService } from '../../core/services/workflow.service';
import { NotificationService } from '../../core/ui/notification.service';

/**
 * What is waiting on the signed-in person, across every form in the product.
 *
 * One screen, not one per module, and nothing here names a module or a form. WHICH
 * rows appear is worked out entirely on the server from the validated token — the
 * roles held, the tasks that name the person, and the ones nobody could be resolved
 * for. Asking for this list is not the same as being allowed to decide the things
 * in it, which is why each row still carries its own permission check when opened.
 */
@Component({
  selector: 'app-approvals-page',
  imports: [
    FormsModule,
    RouterLink,
    MatCardModule,
    MatTableModule,
    MatPaginatorModule,
    MatFormFieldModule,
    MatInputModule,
    MatCheckboxModule,
    MatButtonModule,
    MatIconModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    MatButtonToggleModule,
  ],
  templateUrl: './approvals.page.html',
  styleUrl: './approvals.page.scss',
})
export class ApprovalsPage {
  private readonly approvals = inject(ApprovalService);
  private readonly notifications = inject(NotificationService);
  private readonly router = inject(Router);

  protected readonly rows = signal<ApprovalInboxItem[]>([]);
  protected readonly total = signal(0);
  protected readonly loading = signal(true);

  protected readonly page = signal(1);
  protected readonly pageSize = signal(25);
  protected readonly search = signal('');
  protected readonly overdueOnly = signal(false);

  /**
   * Phase 10 — holders of the "approve any step" override may switch to every
   * pending step in the system. The server decides what the switch returns; for
   * anybody else it is ignored.
   */
  protected readonly canOverride = inject(AuthService).hasPermission(Permission.SubmissionApproveAny);
  protected readonly scope = signal<'mine' | 'all'>('mine');

  protected readonly columns = ['reference', 'form', 'step', 'who', 'due', 'actions'];

  constructor() {
    this.load();
    this.approvals.refreshCount().subscribe({ error: () => undefined });
  }

  protected load(): void {
    this.loading.set(true);

    this.approvals
      .inbox({
        page: this.page(),
        pageSize: this.pageSize(),
        search: this.search() || null,
        overdueOnly: this.overdueOnly(),
        all: this.scope() === 'all' || undefined,
      })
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
            error instanceof Error ? error.message : 'Your approvals could not be loaded.',
          );
        },
      });
  }

  protected applyFilters(): void {
    this.page.set(1);
    this.load();
  }

  protected onPage(event: PageEvent): void {
    this.page.set(event.pageIndex + 1);
    this.pageSize.set(event.pageSize);
    this.load();
  }

  /**
   * Opens the submission itself, not a separate approval screen.
   *
   * An approver has to read the thing before signing it, so the decision belongs on
   * the record — one page, the same renderer, with the buttons on it.
   */
  protected open(row: ApprovalInboxItem): void {
    void this.router.navigate(['/submissions', row.submissionId]);
  }

  protected due(row: ApprovalInboxItem): string {
    return row.dueAtUtc ? new Date(row.dueAtUtc).toLocaleDateString() : 'No deadline';
  }

  protected submitted(row: ApprovalInboxItem): string {
    return row.submittedAtUtc ? new Date(row.submittedAtUtc).toLocaleDateString() : '—';
  }
}
