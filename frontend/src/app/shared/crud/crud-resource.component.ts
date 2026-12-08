import { DatePipe } from '@angular/common';
import { Component, Input, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router, RouterLink } from '@angular/router';
import { Observable, Subject, debounceTime, distinctUntilChanged, takeUntil } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { ApiClient } from '../../core/http/api.client';
import { PagedResult } from '../../core/models/api.models';
import { NotificationService } from '../../core/ui/notification.service';
import { ConfirmDialogComponent, ConfirmDialogData } from '../confirm-dialog.component';
import { CrudFormDialogComponent, CrudFormDialogData } from './crud-form-dialog.component';
import { CrudColumn, CrudResourceConfig, CrudRowAction, CrudTone } from './crud.models';

type Row = Record<string, unknown>;

/**
 * One screen for every configuration resource.
 *
 * It reads a CrudResourceConfig and provides the list, search, sort, paging,
 * create/edit dialog, delete confirmation and custom row actions. Modules, Forms,
 * Master Lists and Master Values are the same component with different metadata —
 * which is the whole point of the product, applied to its own admin area.
 */
@Component({
  selector: 'app-crud-resource',
  imports: [
    DatePipe,
    RouterLink,
    MatTableModule,
    MatPaginatorModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatIconModule,
    MatMenuModule,
    MatChipsModule,
    MatTooltipModule,
    MatProgressBarModule,
    MatDialogModule,
  ],
  templateUrl: './crud-resource.component.html',
  styleUrl: './crud-resource.component.scss',
})
export class CrudResourceComponent implements OnInit, OnDestroy {
  private readonly api = inject(ApiClient);
  private readonly dialog = inject(MatDialog);
  private readonly notifications = inject(NotificationService);
  private readonly router = inject(Router);

  protected readonly auth = inject(AuthService);

  @Input({ required: true }) config!: CrudResourceConfig;

  protected readonly rows = signal<Row[]>([]);
  protected readonly total = signal(0);
  protected readonly loading = signal(false);
  protected readonly loadFailed = signal(false);

  protected pageIndex = 0;
  protected pageSize = 25;
  protected search = '';
  protected sortKey = '';
  protected sortDesc = false;

  protected displayedColumns: string[] = [];

  private readonly searchChanges = new Subject<string>();
  private readonly destroyed = new Subject<void>();

  ngOnInit(): void {
    this.sortKey = this.config.defaultSort?.key ?? '';
    this.sortDesc = this.config.defaultSort?.desc ?? false;

    this.displayedColumns = [...this.config.columns.map((column) => column.key), '__actions'];

    this.searchChanges
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntil(this.destroyed))
      .subscribe((term) => {
        this.search = term;
        this.pageIndex = 0;
        this.load();
      });

    this.load();
  }

  ngOnDestroy(): void {
    this.destroyed.next();
    this.destroyed.complete();
  }

  // ------------------------------------------------------------------ loading

  /**
   * Public so a host screen with its own filters (the Forms page) can ask for a
   * reload after changing what extraQuery() returns.
   */
  load(): void {
    this.loading.set(true);
    this.loadFailed.set(false);

    const query: Record<string, unknown> = {
      page: this.pageIndex + 1,
      pageSize: this.pageSize,
      search: this.search || undefined,
      sortBy: this.sortKey || undefined,
      sortDescending: this.sortDesc,
      ...(this.config.extraQuery?.() ?? {}),
    };

    this.api.get<PagedResult<Row>>(this.config.endpoint, query).subscribe({
      next: (result) => {
        this.rows.set(result.items ?? []);
        this.total.set(result.totalCount ?? 0);
        this.loading.set(false);
      },
      error: () => {
        this.rows.set([]);
        this.total.set(0);
        this.loading.set(false);
        this.loadFailed.set(true);
      },
    });
  }

  /** Reload from the first page — used after a filter changes. */
  reload(): void {
    this.pageIndex = 0;
    this.load();
  }

  protected onSearch(value: string): void {
    this.searchChanges.next(value.trim());
  }

  protected onPage(event: PageEvent): void {
    this.pageIndex = event.pageIndex;
    this.pageSize = event.pageSize;
    this.load();
  }

  protected toggleSort(column: CrudColumn): void {
    if (!column.sortable) {
      return;
    }

    if (this.sortKey === column.key) {
      this.sortDesc = !this.sortDesc;
    } else {
      this.sortKey = column.key;
      this.sortDesc = false;
    }

    this.load();
  }

  // ------------------------------------------------------------------ display

  protected cellValue(column: CrudColumn, row: Row): unknown {
    return column.value ? column.value(row) : row[column.key];
  }

  protected toneFor(column: CrudColumn, row: Row): CrudTone {
    return column.tone ? column.tone(row) : 'neutral';
  }

  protected get canWrite(): boolean {
    return this.auth.hasPermission(this.config.permissions.write);
  }

  protected canEditRow(row: Row): boolean {
    return this.canWrite && (this.config.canEdit?.(row) ?? true);
  }

  protected canDeleteRow(row: Row): boolean {
    return this.canWrite && (this.config.canDelete?.(row) ?? true);
  }

  protected visibleActions(row: Row): CrudRowAction[] {
    return (this.config.rowActions ?? []).filter((action) => {
      if (action.permission && !this.auth.hasPermission(action.permission)) {
        return false;
      }

      return action.visible?.(row) ?? true;
    });
  }

  protected hasRowMenu(row: Row): boolean {
    return this.canEditRow(row) || this.canDeleteRow(row) || this.visibleActions(row).length > 0;
  }

  protected openRow(row: Row): void {
    const commands = this.config.rowLink?.(row);

    if (commands) {
      void this.router.navigate(commands);
    }
  }

  // ------------------------------------------------------------------ actions

  protected create(): void {
    const data: CrudFormDialogData = {
      title: `New ${this.config.itemLabel}`,
      fields: this.config.fields,
      value: {},
      mode: 'create',
      save: (value) =>
        this.api.post(this.config.endpoint, this.config.toCreatePayload?.(value) ?? value),
    };

    this.dialog
      .open(CrudFormDialogComponent, { data, autoFocus: 'first-tabbable' })
      .afterClosed()
      .subscribe((saved) => {
        if (!saved) {
          return;
        }

        this.notifications.success(`${this.titleCase(this.config.itemLabel)} created.`);
        this.afterChange();
      });
  }

  protected edit(row: Row): void {
    const data: CrudFormDialogData = {
      title: `Edit ${this.config.itemLabel}`,
      fields: this.config.fields,
      value: this.config.toFormValue?.(row) ?? { ...row },
      mode: 'edit',
      save: (value) =>
        this.api.put(
          `${this.config.endpoint}/${row['id']}`,
          this.config.toUpdatePayload?.(value, row) ?? value,
        ),
    };

    this.dialog
      .open(CrudFormDialogComponent, { data, autoFocus: 'first-tabbable' })
      .afterClosed()
      .subscribe((saved) => {
        if (!saved) {
          return;
        }

        this.notifications.success(`${this.titleCase(this.config.itemLabel)} updated.`);
        this.afterChange();
      });
  }

  protected remove(row: Row): void {
    const label = (row['name'] ?? row['label'] ?? row['code'] ?? 'this item') as string;

    const data: ConfirmDialogData = {
      title: `Delete ${this.config.itemLabel}?`,
      message: `"${label}" will be removed. This cannot be undone from the screen.`,
      confirmLabel: 'Delete',
      destructive: true,
    };

    this.dialog
      .open(ConfirmDialogComponent, { data })
      .afterClosed()
      .subscribe((confirmed) => {
        if (!confirmed) {
          return;
        }

        this.api.delete(`${this.config.endpoint}/${row['id']}`).subscribe({
          next: () => {
            this.notifications.success(`${this.titleCase(this.config.itemLabel)} deleted.`);
            this.afterChange();
          },
          // The error interceptor has already surfaced the reason — a module that
          // still holds forms, for instance — so nothing to add here.
          error: () => undefined,
        });
      });
  }

  protected runAction(action: CrudRowAction, row: Row): void {
    const question = action.confirm?.(row) ?? null;

    if (!question) {
      this.execute(action, row);
      return;
    }

    const data: ConfirmDialogData = {
      title: action.label,
      message: question,
      confirmLabel: action.label,
    };

    this.dialog
      .open(ConfirmDialogComponent, { data })
      .afterClosed()
      .subscribe((confirmed) => {
        if (confirmed) {
          this.execute(action, row);
        }
      });
  }

  private execute(action: CrudRowAction, row: Row): void {
    const request: Observable<unknown> = action.run(row);

    request.subscribe({
      next: () => {
        const message = action.successMessage?.(row) ?? `${action.label} done.`;
        this.notifications.success(message);
        this.afterChange();
      },
      error: () => undefined,
    });
  }

  private afterChange(): void {
    this.load();
    this.config.onChanged?.();
  }

  private titleCase(value: string): string {
    return value.length === 0 ? value : value[0].toUpperCase() + value.slice(1);
  }
}
