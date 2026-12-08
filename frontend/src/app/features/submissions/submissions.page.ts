import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { Permission } from '../../core/auth/auth.models';
import { ModuleNavigation } from '../../core/models/configuration.models';
import {
  SUBMISSION_STATUS_META,
  SubmissionListItem,
  SubmissionStatus,
} from '../../core/models/submission.models';
import { ModuleService } from '../../core/services/configuration.services';
import { SubmissionService } from '../../core/services/submission.service';
import { NotificationService } from '../../core/ui/notification.service';

/**
 * Every submission the signed-in user is allowed to see, for every form.
 *
 * One screen, not one per module. The module and form filters are populated from
 * /api/modules/navigation, so a sixth EHS module appears in the dropdown the moment
 * an admin configures it — no change here.
 *
 * What the list CONTAINS is decided by the server from the caller's permissions.
 * The "Everyone's" scope below is a convenience, not a security boundary: asking
 * for it without submission.read.all simply returns the same rows as "Mine".
 */
@Component({
  selector: 'app-submissions-page',
  imports: [
    FormsModule,
    RouterLink,
    MatCardModule,
    MatTableModule,
    MatPaginatorModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatButtonModule,
    MatIconModule,
    MatMenuModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './submissions.page.html',
  styleUrl: './submissions.page.scss',
})
export class SubmissionsPage {
  private readonly submissions = inject(SubmissionService);
  private readonly modules = inject(ModuleService);
  private readonly notifications = inject(NotificationService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly auth = inject(AuthService);

  protected readonly rows = signal<SubmissionListItem[]>([]);
  protected readonly total = signal(0);
  protected readonly loading = signal(true);

  protected readonly page = signal(1);
  protected readonly pageSize = signal(25);

  protected readonly search = signal('');
  protected readonly status = signal<SubmissionStatus | ''>('');
  protected readonly moduleId = signal<string>('');
  protected readonly mine = signal(true);

  protected readonly navigation = signal<ModuleNavigation[]>([]);

  protected readonly canSeeAll = computed(() =>
    this.auth.hasPermission(Permission.SubmissionReadAll),
  );

  protected readonly columns = ['reference', 'form', 'title', 'status', 'who', 'when', 'actions'];

  protected readonly statuses: { value: SubmissionStatus | ''; label: string }[] = [
    { value: '', label: 'Any status' },
    { value: 'draft', label: 'Draft' },
    { value: 'submitted', label: 'Submitted' },
    { value: 'cancelled', label: 'Cancelled' },
  ];

  constructor() {
    // Deep-linkable: /submissions?module=<id>&status=submitted. The module home
    // page and the dashboard both link in this way.
    this.route.queryParamMap.subscribe((params) => {
      this.moduleId.set(params.get('module') ?? '');

      const status = params.get('status');
      this.status.set((status as SubmissionStatus) ?? '');

      const scope = params.get('scope');
      this.mine.set(scope !== 'all');

      this.load();
    });

    this.modules.loadNavigation().subscribe({
      next: (modules) => this.navigation.set(modules),
      error: () => this.navigation.set([]),
    });
  }

  protected load(): void {
    this.loading.set(true);

    this.submissions
      .list({
        page: this.page(),
        pageSize: this.pageSize(),
        search: this.search() || null,
        status: this.status() || null,
        moduleId: this.moduleId() || null,
        mine: this.mine() ? true : null,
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
            error instanceof Error ? error.message : 'The submissions could not be loaded.',
          );
        },
      });
  }

  protected applyFilters(): void {
    this.page.set(1);
    this.load();
  }

  protected setScope(mine: boolean): void {
    this.mine.set(mine);
    this.applyFilters();
  }

  protected onPage(event: PageEvent): void {
    this.page.set(event.pageIndex + 1);
    this.pageSize.set(event.pageSize);
    this.load();
  }

  protected open(row: SubmissionListItem): void {
    // A draft goes straight back to the form; anything else to the read-only view.
    void this.router.navigate(
      row.canEdit ? ['/submissions', row.id, 'edit'] : ['/submissions', row.id],
    );
  }

  protected remove(row: SubmissionListItem, event: Event): void {
    event.stopPropagation();

    this.submissions.remove(row.id).subscribe({
      next: () => {
        this.notifications.success('Draft deleted.');
        this.load();
      },
      error: (error: unknown) =>
        this.notifications.error(
          error instanceof Error ? error.message : 'That draft could not be deleted.',
        ),
    });
  }

  protected meta(status: SubmissionStatus) {
    return SUBMISSION_STATUS_META[status] ?? SUBMISSION_STATUS_META.draft;
  }

  protected when(row: SubmissionListItem): string {
    const value = row.submittedAtUtc ?? row.createdAtUtc;
    return new Date(value).toLocaleString();
  }
}
