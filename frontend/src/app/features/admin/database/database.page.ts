import { DatePipe } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Subscription, catchError, exhaustMap, of, takeWhile, timer } from 'rxjs';
import { Permission } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { ApiError } from '../../../core/models/api.models';
import {
  ConnectionVerdict,
  DatabaseStatus,
  MigrationJob,
  describeConnectionTest,
} from '../../../core/models/system-database.models';
import { SystemDatabaseService } from '../../../core/services/system-database.service';
import { NotificationService } from '../../../core/ui/notification.service';
import {
  ChangeConnectionDialogComponent,
  ChangeConnectionDialogData,
} from './change-connection-dialog.component';

/** How many applied updates show before "Show all". */
const APPLIED_SHOWN = 10;

/**
 * Phase 12C — Administration › Database: which database this installation runs on,
 * the updates (EF Core migrations) it has and is waiting for, applying them, and
 * pointing the engine at the same database somewhere else.
 *
 * Read permission shows everything except the buttons that change something; those
 * need system.database.manage, which the API checks again on every call.
 */
@Component({
  selector: 'app-database-page',
  imports: [
    DatePipe,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatIconModule,
    MatProgressBarModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './database.page.html',
  styleUrl: './database.page.scss',
})
export class DatabasePage {
  private readonly service = inject(SystemDatabaseService);
  private readonly auth = inject(AuthService);
  private readonly dialog = inject(MatDialog);
  private readonly notifications = inject(NotificationService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly canManage = computed(() =>
    this.auth.hasPermission(Permission.SystemDatabaseManage),
  );

  protected readonly status = signal<DatabaseStatus | null>(null);
  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);

  // ---- Connection
  protected readonly testBusy = signal(false);
  protected readonly testVerdict = signal<ConnectionVerdict | null>(null);

  // ---- Updates
  protected readonly backupConfirmed = signal(false);
  protected readonly backupError = signal<string | null>(null);
  protected readonly applyBusy = signal(false);
  protected readonly applyError = signal<string | null>(null);
  protected readonly job = signal<MigrationJob | null>(null);
  /** The run finished while this page was open (an old run's success is not news). */
  protected readonly finishedHere = signal(false);
  protected readonly showAllApplied = signal(false);
  private following?: Subscription;

  protected readonly running = computed(() => this.job()?.state === 'running');

  protected readonly progress = computed(() => {
    const job = this.job();
    return job && job.total > 0 ? Math.round((job.done / job.total) * 100) : 0;
  });

  /** Newest first. */
  protected readonly applied = computed(() => [...(this.status()?.applied ?? [])].reverse());

  protected readonly appliedShown = computed(() =>
    this.showAllApplied() ? this.applied() : this.applied().slice(0, APPLIED_SHOWN),
  );

  protected readonly appliedHidden = computed(() =>
    Math.max(0, this.applied().length - APPLIED_SHOWN),
  );

  /** A failed run matters only while something is still waiting. */
  protected readonly failedRun = computed(() => {
    const job = this.job();
    return job?.state === 'failed' && (this.status()?.pending.length ?? 0) > 0 ? job : null;
  });

  /** Readable names for the ids a run reports, from the list it started with. */
  private names = new Map<string, string>();

  constructor() {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.loadError.set(null);

    this.service
      .status()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => {
          this.loading.set(false);
          this.status.set(status);

          for (const migration of [...status.pending, ...status.applied]) {
            this.names.set(migration.id, migration.name);
          }

          if (status.migration && !this.running()) {
            this.job.set(status.migration);

            if (status.migration.state === 'running') {
              this.follow();
            }
          }
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.loadError.set(this.messageOf(error, 'The database details could not be loaded.'));
        },
      });
  }

  // -------------------------------------------------------------- connection

  protected testCurrent(): void {
    const status = this.status();

    if (!status || this.testBusy()) {
      return;
    }

    this.testBusy.set(true);
    this.testVerdict.set(null);

    this.service.testCurrent().subscribe({
      next: (result) => {
        this.testBusy.set(false);
        this.testVerdict.set(describeConnectionTest(result, status.database));
      },
      error: () => this.testBusy.set(false),
    });
  }

  protected changeConnection(): void {
    const status = this.status();

    if (!status || !this.canManage() || !status.source.canChange || this.running()) {
      return;
    }

    const data: ChangeConnectionDialogData = { status };

    this.dialog
      .open(ChangeConnectionDialogComponent, {
        data,
        width: '720px',
        maxWidth: '95vw',
        disableClose: true,
        autoFocus: 'first-tabbable',
      })
      .afterClosed()
      .subscribe((changed) => {
        if (changed) {
          this.testVerdict.set(null);
          this.notifications.success('The API is running on the new connection.');
          this.load();
        }
      });
  }

  // ----------------------------------------------------------------- updates

  protected apply(): void {
    const status = this.status();

    if (!status || !this.canManage() || this.running() || this.applyBusy()) {
      return;
    }

    if (!this.backupConfirmed()) {
      this.backupError.set('Tick this first: updates change the database and cannot be undone here.');
      return;
    }

    this.backupError.set(null);
    this.applyError.set(null);
    this.applyBusy.set(true);

    this.service.applyMigrations(true).subscribe({
      next: (job) => {
        this.applyBusy.set(false);
        this.job.set(job);
        this.finishedHere.set(false);
        this.follow();
      },
      error: (error: unknown) => {
        this.applyBusy.set(false);

        if (error instanceof ApiError) {
          const backup = error.fieldErrors?.['backupConfirmed'];

          if (backup?.length) {
            this.backupError.set(backup.join(' '));
            return;
          }

          // Someone else started a run, or already finished it: show the real state.
          if (error.code === 'update_running' || error.code === 'nothing_pending') {
            this.load();
          }
        }

        this.applyError.set(this.messageOf(error, 'The updates could not be started.'));
      },
    });
  }

  protected nameOf(id: string | null | undefined): string {
    return id ? (this.names.get(id) ?? id) : '';
  }

  /** Polls the run until it stops, then reloads the lists. */
  private follow(): void {
    this.following?.unsubscribe();

    this.following = timer(1000, 1000)
      .pipe(
        exhaustMap(() => this.service.migration().pipe(catchError(() => of(undefined)))),
        takeWhile((job) => job === undefined || job?.state === 'running', true),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((job) => {
        if (!job) {
          return;
        }

        this.job.set(job);

        if (job.state === 'running') {
          return;
        }

        this.backupConfirmed.set(false);

        if (job.state === 'succeeded') {
          this.finishedHere.set(true);
          this.notifications.success(
            `${job.total} database update${job.total === 1 ? '' : 's'} applied.`,
          );
        }

        this.load();
      });
  }

  private messageOf(error: unknown, fallback: string): string {
    return error instanceof ApiError || error instanceof Error ? error.message || fallback : fallback;
  }
}
