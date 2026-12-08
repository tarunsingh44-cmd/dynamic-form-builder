import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { ApiClient } from '../../core/http/api.client';
import { CountItem, Dashboard } from '../../core/models/dashboard.models';
import { SUBMISSION_STATUS_META, SubmissionStatus } from '../../core/models/submission.models';
import { BarListComponent } from './charts/bar-list.component';
import { ColumnChartComponent } from './charts/column-chart.component';

interface ReadinessResponse {
  database: string;
  pendingMigrations: string[];
}

/**
 * Phase 10 — the home page: the numbers that matter to the person signed in.
 *
 * Everything here comes from GET /api/dashboard, which the server builds from the
 * caller's PERMISSIONS: an employee sees their own records, an approver also sees
 * their queue, somebody who reads the whole register also sees the organisation,
 * and a configurer also sees what is set up. The page draws whichever blocks
 * arrive; it never decides by role name, so a role an admin invents tomorrow gets
 * the right home page without a release.
 */
@Component({
  selector: 'app-dashboard',
  imports: [
    RouterLink,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
    BarListComponent,
    ColumnChartComponent,
  ],
  templateUrl: './dashboard.component.html',
  styleUrl: './dashboard.component.scss',
})
export class DashboardComponent {
  private readonly api = inject(ApiClient);

  protected readonly auth = inject(AuthService);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly data = signal<Dashboard | null>(null);
  protected readonly readiness = signal<ReadinessResponse | null>(null);

  protected readonly firstName = computed(
    () => (this.auth.user()?.fullName ?? '').trim().split(/\s+/)[0] || 'there',
  );

  protected readonly greeting = computed(() => {
    const hour = new Date().getHours();
    return hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening';
  });

  protected readonly today = new Date().toLocaleDateString(undefined, {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  });

  /** Submitted this month against last month, in words. */
  protected readonly monthDelta = computed(() => {
    const org = this.data()?.organisation;

    if (!org) {
      return null;
    }

    const difference = org.submittedThisMonth - org.submittedLastMonth;

    return difference === 0
      ? 'Same as last month'
      : `${difference > 0 ? '+' : '−'}${Math.abs(difference)} vs last month`;
  });

  /** Status keys come from the server; the words for them come from the one table. */
  protected readonly statusItems = computed<CountItem[]>(() =>
    (this.data()?.organisation?.byStatus ?? []).map((item) => ({
      ...item,
      label: SUBMISSION_STATUS_META[item.key as SubmissionStatus]?.label ?? item.label,
    })),
  );

  protected readonly nothingToShow = computed(() => {
    const data = this.data();
    return !!data && !data.mine && !data.approvals && !data.organisation && !data.configuration;
  });

  constructor() {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);

    this.api.get<Dashboard>('/dashboard').subscribe({
      next: (data) => {
        this.data.set(data);
        this.loading.set(false);

        if (data.configuration) {
          this.checkReadiness();
        }
      },
      error: () => {
        this.failed.set(true);
        this.loading.set(false);
      },
    });
  }

  protected statusMeta(status: SubmissionStatus) {
    return SUBMISSION_STATUS_META[status] ?? SUBMISSION_STATUS_META.draft;
  }

  protected when(value: string): string {
    return new Date(value).toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
  }

  private checkReadiness(): void {
    this.api.get<ReadinessResponse>('/health/ready').subscribe({
      next: (result) => this.readiness.set(result),
      error: () => this.readiness.set({ database: 'unreachable', pendingMigrations: [] }),
    });
  }
}
