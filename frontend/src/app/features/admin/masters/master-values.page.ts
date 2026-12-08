import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { map } from 'rxjs';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Permission } from '../../../core/auth/auth.models';
import { CODE_HINT, normaliseCode } from '../../../core/forms/code-rules';
import { Master, MasterItem } from '../../../core/models/configuration.models';
import { MasterDataService } from '../../../core/services/configuration.services';
import { CrudResourceComponent } from '../../../shared/crud/crud-resource.component';
import { CrudResourceConfig } from '../../../shared/crud/crud.models';

/**
 * The values inside one master list.
 *
 * Same CRUD component again — only the endpoint is nested and the title comes from
 * the parent list. The config is built once the parent has loaded, so the heading
 * can name the list rather than saying "Values".
 */
@Component({
  selector: 'app-master-values-page',
  imports: [CrudResourceComponent, MatProgressSpinnerModule],
  template: `
    @if (config(); as resourceConfig) {
      <app-crud-resource [config]="resourceConfig" />
    } @else if (failed()) {
      <p class="values__error">That master list could not be loaded.</p>
    } @else {
      <div class="values__loading"><mat-spinner diameter="32" /></div>
    }
  `,
  styles: [
    `
      .values__loading {
        display: grid;
        place-items: center;
        padding: 48px;
      }

      .values__error {
        padding: 24px;
        opacity: 0.75;
      }
    `,
  ],
})
export class MasterValuesPage {
  private readonly route = inject(ActivatedRoute);
  private readonly masters = inject(MasterDataService);

  protected readonly config = signal<CrudResourceConfig<MasterItem> | null>(null);
  protected readonly failed = signal(false);

  constructor() {
    const masterId = this.route.snapshot.paramMap.get('masterId');

    if (!masterId) {
      this.failed.set(true);
      return;
    }

    this.masters.get(masterId).subscribe({
      next: (master) => this.config.set(this.buildConfig(master)),
      error: () => this.failed.set(true),
    });
  }

  private buildConfig(master: Master): CrudResourceConfig<MasterItem> {
    // Phase 10 — in a list that hangs off another, every value names its parent.
    const parentId = master.parentMasterId ?? null;
    const parentName = master.parentMasterName ?? 'parent list';

    return {
      title: master.name,
      subtitle:
        `Values in the "${master.code}" list. A dropdown stores the code, so renaming a label ` +
        'never rewrites answers that were already saved.',
      itemLabel: 'value',
      endpoint: `/masters/${master.id}/items`,
      permissions: { read: Permission.MasterRead, write: Permission.MasterWrite },
      defaultSort: { key: 'displayOrder' },
      searchPlaceholder: 'Code or label',
      emptyMessage: 'This list has no values yet.',
      backLink: { label: 'All master data', commands: ['/admin/masters'] },

      columns: [
        { key: 'code', header: 'Code', type: 'code', sortable: true },
        { key: 'label', header: 'Label', sortable: true },
        ...(parentId
          ? [{ key: 'parentLabel', header: parentName, value: (row: MasterItem) => row.parentLabel ?? '— not set —' }]
          : []),
        {
          key: 'displayOrder',
          header: 'Order',
          type: 'number',
          align: 'end',
          sortable: true,
          secondary: true,
        },
        {
          key: 'isActive',
          header: 'Status',
          type: 'status',
          value: (row) => (row.isActive ? 'Active' : 'Hidden'),
          tone: (row) => (row.isActive ? 'success' : 'muted'),
        },
      ],

      fields: [
        {
          key: 'code',
          label: 'Code',
          type: 'text',
          required: true,
          maxLength: 50,
          createOnly: true,
          hint: CODE_HINT,
          transform: normaliseCode,
        },
        { key: 'label', label: 'Label', type: 'text', required: true, maxLength: 200 },
        ...(parentId
          ? [
              {
                key: 'parentItemId',
                label: `Belongs to (${parentName})`,
                type: 'select' as const,
                required: true,
                hint: `Which ${parentName} value this sits under. Forms offer it only when that is chosen.`,
                options: () =>
                  this.masters.listItems(parentId, { page: 1, pageSize: 200 }).pipe(
                    map((result) =>
                      result.items.map((item) => ({
                        value: item.id,
                        label: item.isActive ? item.label : `${item.label} (hidden)`,
                      })),
                    ),
                  ),
              },
            ]
          : []),
        {
          key: 'displayOrder',
          label: 'Order',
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
          id: 'toggle-active',
          label: 'Show / hide',
          icon: 'visibility',
          permission: Permission.MasterWrite,
          confirm: (row) =>
            row.isActive
              ? `Hide "${row.label}"? It disappears from new entries but stays readable in old ones.`
              : null,
          run: (row) => this.masters.setItemActive(master.id, row.id, !row.isActive),
          successMessage: (row) => (row.isActive ? 'Value hidden.' : 'Value shown.'),
        },
      ],

      toCreatePayload: (value) => ({ ...value, parentItemId: value['parentItemId'] || null }),

      toUpdatePayload: (value) => ({
        label: value['label'],
        displayOrder: value['displayOrder'],
        isActive: value['isActive'],
        parentItemId: value['parentItemId'] || null,
      }),
    };
  }
}
