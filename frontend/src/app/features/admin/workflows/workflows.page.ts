import { Component, ViewChild, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { EMPTY, Observable, catchError, map, of, switchMap } from 'rxjs';
import { Permission } from '../../../core/auth/auth.models';
import { CODE_HINT, normaliseCode } from '../../../core/forms/code-rules';
import { WorkflowDefinition } from '../../../core/models/workflow.models';
import {
  FormDefinitionService,
  ModuleService,
} from '../../../core/services/configuration.services';
import { WorkflowService } from '../../../core/services/workflow.service';
import { CrudResourceComponent } from '../../../shared/crud/crud-resource.component';
import { CrudResourceConfig, CrudSelectOption } from '../../../shared/crud/crud.models';

/**
 * Approval routes, on the same shared CRUD screen as modules, forms and masters.
 *
 * A route here is a header only — which form it belongs to, what it is called, and
 * whether it is published. The steps that make it useful are edited on the builder
 * behind "Edit steps", exactly as a form's fields are edited behind "Edit
 * structure". The two screens are deliberately the same shape, because they are the
 * same job: configure behaviour as data.
 *
 * Publish and Revert are row actions driven by the flags the API computed
 * (canPublish / canRevertToDraft), never by a status check written here.
 */
@Component({
  selector: 'app-workflows-page',
  imports: [
    CrudResourceComponent,
    FormsModule,
    MatFormFieldModule,
    MatSelectModule,
    MatButtonModule,
    MatIconModule,
  ],
  templateUrl: './workflows.page.html',
  styleUrl: './workflows.page.scss',
})
export class WorkflowsPage {
  private readonly workflows = inject(WorkflowService);
  private readonly forms = inject(FormDefinitionService);
  private readonly modules = inject(ModuleService);
  private readonly router = inject(Router);

  @ViewChild(CrudResourceComponent) private resource?: CrudResourceComponent;

  protected readonly moduleFilter = signal<string | null>(null);
  protected readonly statusFilter = signal<string | null>(null);

  protected readonly moduleOptions = signal<CrudSelectOption[]>([]);

  protected readonly config: CrudResourceConfig<WorkflowDefinition> = {
    title: 'Workflows',
    subtitle:
      'An approval route belongs to one form. Add the steps, publish it, and every ' +
      'submission of that form from then on goes through them. A form with no route ' +
      'is approved the moment it is handed in.',
    itemLabel: 'workflow',
    endpoint: '/workflows',
    permissions: { read: Permission.WorkflowRead, write: Permission.WorkflowWrite },
    defaultSort: { key: 'name' },
    searchPlaceholder: 'Code, name or form',
    emptyMessage:
      'No approval routes yet. Create one against a published form, then add its steps.',

    columns: [
      { key: 'code', header: 'Code', type: 'code', sortable: true },
      { key: 'name', header: 'Name', sortable: true },
      { key: 'formName', header: 'Form', sortable: true, secondary: true },
      { key: 'moduleName', header: 'Module', secondary: true },
      {
        key: 'steps',
        header: 'Steps',
        align: 'end',
        value: (row) => row.steps.length,
      },
      {
        key: 'status',
        header: 'Status',
        type: 'status',
        sortable: true,
        value: (row) => (row.status === 'published' ? 'Published' : 'Draft'),
        tone: (row) => (row.status === 'published' ? 'success' : 'neutral'),
      },
      { key: 'isActive', header: 'Active', type: 'boolean', align: 'end', secondary: true },
    ],

    fields: [
      {
        key: 'formId',
        label: 'Form',
        type: 'select',
        required: true,
        createOnly: true,
        hint: 'One route per form. A form that already has one is not offered.',
        options: (value) => this.loadFormOptions(value['formId'] as string | undefined),
      },
      {
        key: 'code',
        label: 'Code',
        type: 'text',
        required: true,
        maxLength: 50,
        createOnly: true,
        hint: CODE_HINT,
        placeholder: 'INCIDENT_APPROVAL',
        transform: normaliseCode,
      },
      { key: 'name', label: 'Name', type: 'text', required: true, maxLength: 150 },
      { key: 'description', label: 'Description', type: 'textarea', maxLength: 500, rows: 2 },
      { key: 'isActive', label: 'Active', type: 'checkbox', defaultValue: true },
    ],

    rowActions: [
      {
        id: 'steps',
        label: 'Edit steps',
        icon: 'account_tree',
        permission: Permission.WorkflowRead,
        run: (row) => {
          void this.router.navigate(['/admin/workflows', row.id, 'steps']);
          return EMPTY;
        },
      },
      {
        id: 'publish',
        label: 'Publish',
        icon: 'publish',
        permission: Permission.WorkflowWrite,
        visible: (row) => row.canPublish,
        confirm: (row) =>
          `Publish "${row.name}"? Submissions of ${row.formName} handed in from now on ` +
          'will go through these steps. Anything already in progress keeps the route it started on.',
        run: (row) => this.workflows.publish(row.id),
        successMessage: () => 'Workflow published.',
      },
      {
        id: 'revert',
        label: 'Revert to draft',
        icon: 'undo',
        permission: Permission.WorkflowWrite,
        visible: (row) => row.canRevertToDraft,
        confirm: (row) =>
          `Move "${row.name}" back to draft? New submissions of ${row.formName} will be ` +
          'approved on hand-in until you publish it again.',
        run: (row) => this.workflows.revertToDraft(row.id),
        successMessage: () => 'Workflow moved back to draft.',
      },
    ],

    // A published route is deleted only after being reverted; the API refuses it too.
    canDelete: (row) => row.status !== 'published',

    toFormValue: (row) => ({
      formId: row.formId,
      code: row.code,
      name: row.name,
      description: row.description,
      isActive: row.isActive,
    }),

    toCreatePayload: (value) => ({
      formId: value['formId'],
      code: value['code'],
      name: value['name'],
      description: value['description'],
    }),

    toUpdatePayload: (value) => ({
      name: value['name'],
      description: value['description'],
      isActive: value['isActive'],
    }),

    extraQuery: () => ({
      moduleId: this.moduleFilter() ?? undefined,
      status: this.statusFilter() ?? undefined,
    }),
  };

  constructor() {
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
   * The forms that can still take a route: every form, minus the ones that already
   * have one.
   *
   * The server enforces the same thing with a unique index, so this is the dialog
   * being honest rather than the rule. The form being edited is kept in the list
   * for the same reason the form screen keeps a deactivated module — otherwise the
   * required validator fails on a row nobody touched.
   */
  private loadFormOptions(keepFormId?: string): Observable<CrudSelectOption[]> {
    return this.forms.list({ page: 1, pageSize: 500, sortBy: 'name' }).pipe(
      switchMap((forms) =>
        this.workflows.list({ page: 1, pageSize: 500 }).pipe(
          map((routes) => {
            const taken = new Set(
              routes.items.filter((route) => route.formId !== keepFormId).map((r) => r.formId),
            );

            return forms.items
              .filter((form) => !taken.has(form.id))
              .map((form) => ({
                value: form.id,
                label: `${form.moduleName} · ${form.name}`,
              }));
          }),
          catchError(() =>
            of(
              forms.items.map((form) => ({
                value: form.id,
                label: `${form.moduleName} · ${form.name}`,
              })),
            ),
          ),
        ),
      ),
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
