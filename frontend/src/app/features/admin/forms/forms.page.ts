import { Component, ViewChild, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { EMPTY, Observable, catchError, map, of, switchMap } from 'rxjs';
import { Permission } from '../../../core/auth/auth.models';
import { CODE_HINT, normaliseCode } from '../../../core/forms/code-rules';
import { FormDefinition } from '../../../core/models/configuration.models';
import {
  FormDefinitionService,
  ModuleService,
} from '../../../core/services/configuration.services';
import { CrudResourceComponent } from '../../../shared/crud/crud-resource.component';
import { CrudResourceConfig, CrudSelectOption } from '../../../shared/crud/crud.models';

/**
 * Forms, with a module and status filter on top of the shared CRUD screen.
 *
 * Publish and Revert are row actions rather than separate screens, and whether they
 * are offered comes from the flags the API computed (canPublish / canRevertToDraft),
 * not from a status check written here.
 */
@Component({
  selector: 'app-forms-page',
  imports: [
    CrudResourceComponent,
    FormsModule,
    MatFormFieldModule,
    MatSelectModule,
    MatButtonModule,
    MatIconModule,
  ],
  templateUrl: './forms.page.html',
  styleUrl: './forms.page.scss',
})
export class FormsPage {
  private readonly forms = inject(FormDefinitionService);
  private readonly modules = inject(ModuleService);
  private readonly router = inject(Router);

  @ViewChild(CrudResourceComponent) private resource?: CrudResourceComponent;

  protected readonly moduleFilter = signal<string | null>(null);
  protected readonly statusFilter = signal<string | null>(null);

  /** Module options for both the filter bar and the dialog's module picker. */
  protected readonly moduleOptions = signal<CrudSelectOption[]>([]);

  protected readonly config: CrudResourceConfig<FormDefinition> = {
    title: 'Forms',
    subtitle:
      'A form belongs to a module and starts as a draft. Publishing makes it available to ' +
      'end users; the designer that fills it with fields arrives in Phase 4.',
    itemLabel: 'form',
    endpoint: '/forms',
    permissions: { read: Permission.FormRead, write: Permission.FormWrite },
    defaultSort: { key: 'displayOrder' },
    searchPlaceholder: 'Code, name or description',
    emptyMessage: 'No forms yet. Create a module first, then add a form to it.',

    columns: [
      { key: 'code', header: 'Code', type: 'code', sortable: true },
      { key: 'name', header: 'Name', sortable: true },
      { key: 'moduleName', header: 'Module', sortable: true, secondary: true },
      {
        key: 'status',
        header: 'Status',
        type: 'status',
        sortable: true,
        value: (row) => (row.status === 'published' ? 'Published' : 'Draft'),
        tone: (row) => (row.status === 'published' ? 'success' : 'neutral'),
      },
      {
        key: 'isActive',
        header: 'Active',
        type: 'boolean',
        align: 'end',
        secondary: true,
      },
      {
        key: 'publishedAtUtc',
        header: 'Published',
        type: 'date',
        secondary: true,
      },
    ],

    fields: [
      {
        key: 'moduleId',
        label: 'Module',
        type: 'select',
        required: true,
        options: (value) => this.loadModuleOptions(value['moduleId'] as string | undefined),
      },
      {
        key: 'code',
        label: 'Code',
        type: 'text',
        required: true,
        maxLength: 50,
        createOnly: true,
        hint: CODE_HINT,
        placeholder: 'MONTHLY_REPORT',
        transform: normaliseCode,
      },
      { key: 'name', label: 'Name', type: 'text', required: true, maxLength: 150 },
      { key: 'description', label: 'Description', type: 'textarea', maxLength: 500, rows: 2 },
      {
        key: 'instructions',
        label: 'Instructions for the person filling it in',
        type: 'textarea',
        maxLength: 2000,
        rows: 3,
      },
      {
        key: 'displayOrder',
        label: 'Order within the module',
        type: 'number',
        min: 0,
        max: 9999,
        width: 'half',
        defaultValue: 0,
      },
      { key: 'isActive', label: 'Active', type: 'checkbox', defaultValue: true },
    ],

    rowActions: [
      {
        id: 'structure',
        label: 'Edit structure',
        icon: 'dashboard_customize',
        permission: Permission.FormRead,
        run: (row) => {
          void this.router.navigate(['/admin/forms', row.id, 'structure']);
          return EMPTY;
        },
      },
      {
        id: 'publish',
        label: 'Publish',
        icon: 'publish',
        permission: Permission.FormPublish,
        visible: (row) => row.canPublish,
        confirm: (row) =>
          `Publish "${row.name}"? End users will be able to open it, and its structure becomes read-only.`,
        run: (row) => this.forms.publish(row.id),
        successMessage: () => 'Form published.',
      },
      {
        id: 'revert',
        label: 'Revert to draft',
        icon: 'undo',
        permission: Permission.FormPublish,
        visible: (row) => row.canRevertToDraft,
        confirm: (row) =>
          `Move "${row.name}" back to draft? End users will no longer see it while you edit.`,
        run: (row) => this.forms.revertToDraft(row.id),
        successMessage: () => 'Form moved back to draft.',
      },
      {
        id: 'toggle-active',
        label: 'Activate / deactivate',
        icon: 'toggle_on',
        permission: Permission.FormWrite,
        run: (row) => this.forms.setActive(row.id, !row.isActive),
        successMessage: (row) => (row.isActive ? 'Form deactivated.' : 'Form activated.'),
      },
    ],

    // A published form is deleted only after being reverted; the API refuses it too.
    canDelete: (row) => row.status !== 'published',

    toFormValue: (row) => ({
      moduleId: row.moduleId,
      code: row.code,
      name: row.name,
      description: row.description,
      instructions: row.instructions,
      displayOrder: row.displayOrder,
      isActive: row.isActive,
    }),

    toCreatePayload: (value) => ({
      moduleId: value['moduleId'],
      code: value['code'],
      name: value['name'],
      description: value['description'],
      instructions: value['instructions'],
      displayOrder: value['displayOrder'],
    }),

    toUpdatePayload: (value) => ({
      moduleId: value['moduleId'],
      name: value['name'],
      description: value['description'],
      instructions: value['instructions'],
      displayOrder: value['displayOrder'],
      isActive: value['isActive'],
    }),

    extraQuery: () => ({
      moduleId: this.moduleFilter() ?? undefined,
      status: this.statusFilter() ?? undefined,
    }),

    // Publishing changes which forms the sidebar offers.
    onChanged: () => this.modules.refreshNavigation(),
  };

  constructor() {
    // The FILTER bar lists every module, active or not: you may well want to find
    // the forms that belong to a module you have just retired. Only the dialog's
    // picker is restricted to active ones, because that one assigns a home.
    this.modules
      .list({ page: 1, pageSize: 200, sortBy: 'name' })
      .pipe(
        map((result) =>
          result.items.map((module) => ({
            value: module.id,
            label: module.isActive ? module.name : `${module.name} (inactive)`,
          })),
        ),
      )
      .subscribe({
        next: (options) => this.moduleOptions.set(options),
        error: () => this.moduleOptions.set([]),
      });
  }

  /**
   * Active modules only — a deactivated module must not be offered as a home for a
   * new form.
   *
   * The exception is the module a form already belongs to: if it has since been
   * deactivated it is fetched and appended, marked inactive, so editing that form
   * does not silently blank its Module field. Without this the required validator
   * would fail on a form the admin never touched.
   */
  private loadModuleOptions(keepModuleId?: string): Observable<CrudSelectOption[]> {
    return this.modules.list({ page: 1, pageSize: 200, sortBy: 'name', isActive: true }).pipe(
      map((result) =>
        result.items.map((module) => ({ value: module.id, label: module.name })),
      ),
      switchMap((options) => {
        if (!keepModuleId || options.some((option) => option.value === keepModuleId)) {
          return of(options);
        }

        return this.modules.get(keepModuleId).pipe(
          map((module) => [...options, { value: module.id, label: `${module.name} (inactive)` }]),
          catchError(() => of(options)),
        );
      }),
    );
  }

  protected onFilterChanged(): void {
    this.resource?.reload();
  }

  protected clearFilters(): void {
    this.moduleFilter.set(null);
    this.statusFilter.set(null);
    this.onFilterChanged();
  }

  protected get hasFilters(): boolean {
    return this.moduleFilter() !== null || this.statusFilter() !== null;
  }
}
