import { Component, inject } from '@angular/core';
import { map } from 'rxjs';
import { Permission } from '../../../core/auth/auth.models';
import { CODE_HINT, normaliseCode } from '../../../core/forms/code-rules';
import { Master } from '../../../core/models/configuration.models';
import { MasterDataService } from '../../../core/services/configuration.services';
import { CrudResourceComponent } from '../../../shared/crud/crud-resource.component';
import { CrudResourceConfig } from '../../../shared/crud/crud.models';

/**
 * Master lists — Department, Incident Type, Training Type, Work Permit Type and
 * whatever else an admin needs.
 *
 * All of them live in the same two tables. Clicking a row opens its values.
 */
@Component({
  selector: 'app-masters-page',
  imports: [CrudResourceComponent],
  template: '<app-crud-resource [config]="config" />',
})
export class MastersPage {
  private readonly masters = inject(MasterDataService);

  protected readonly config: CrudResourceConfig<Master> = {
    title: 'Master data',
    subtitle:
      'Reusable lists that dropdowns will draw from. Department, Incident Type and Training ' +
      'Type are rows here — not tables, and not values written into the application.',
    itemLabel: 'master list',
    endpoint: '/masters',
    permissions: { read: Permission.MasterRead, write: Permission.MasterWrite },
    defaultSort: { key: 'name' },
    searchPlaceholder: 'Code, name or description',
    emptyMessage: 'No master lists yet. Create one, then add its values.',

    columns: [
      { key: 'code', header: 'Code', type: 'code', sortable: true },
      { key: 'name', header: 'Name', sortable: true },
      { key: 'description', header: 'Description', secondary: true },
      {
        key: 'parentMasterName',
        header: 'Hangs off',
        value: (row) => row.parentMasterName ?? '—',
      },
      {
        key: 'itemCount',
        header: 'Values',
        type: 'number',
        align: 'end',
        value: (row) => `${row.activeItemCount} / ${row.itemCount}`,
      },
      {
        key: 'isActive',
        header: 'Status',
        type: 'status',
        value: (row) => (row.isActive ? 'Active' : 'Inactive'),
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
        placeholder: 'DEPARTMENT',
        transform: normaliseCode,
      },
      { key: 'name', label: 'Name', type: 'text', required: true, maxLength: 150 },
      { key: 'description', label: 'Description', type: 'textarea', maxLength: 500, rows: 2 },
      {
        // Phase 10 — Sub-area hangs off Area. Each value then names its Area, and a
        // form can offer only the sub-areas of the area chosen.
        key: 'parentMasterId',
        label: 'Hangs off (parent list)',
        type: 'select',
        defaultValue: '',
        hint: 'Optional. Set it on Sub-area to Area, and each sub-area names the area it is in.',
        options: (value) =>
          this.masters.list({ page: 1, pageSize: 200 }).pipe(
            map((result) => [
              { value: '', label: '— none —' },
              ...result.items
                .filter((master) => master.id !== value['id'])
                .map((master) => ({ value: master.id, label: `${master.name} (${master.code})` })),
            ]),
          ),
      },
      { key: 'isActive', label: 'Active', type: 'checkbox', defaultValue: true },
    ],

    rowActions: [
      {
        id: 'toggle-active',
        label: 'Activate / deactivate',
        icon: 'toggle_on',
        permission: Permission.MasterWrite,
        confirm: (row) =>
          row.isActive
            ? `Deactivate "${row.name}"? Dropdowns that use it will show no options.`
            : null,
        run: (row) => this.masters.setActive(row.id, !row.isActive),
        successMessage: (row) => (row.isActive ? 'List deactivated.' : 'List activated.'),
      },
    ],

    rowLink: (row) => ['/admin/masters', row.id, 'values'],

    toFormValue: (row) => ({ ...row, parentMasterId: row.parentMasterId ?? '' }),

    toCreatePayload: (value) => ({ ...value, parentMasterId: value['parentMasterId'] || null }),

    toUpdatePayload: (value) => ({
      name: value['name'],
      description: value['description'],
      isActive: value['isActive'],
      parentMasterId: value['parentMasterId'] || null,
    }),
  };
}
