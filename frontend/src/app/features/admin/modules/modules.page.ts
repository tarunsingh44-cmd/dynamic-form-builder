import { Component, inject } from '@angular/core';
import { Permission } from '../../../core/auth/auth.models';
import { CODE_HINT, normaliseCode } from '../../../core/forms/code-rules';
import { Module } from '../../../core/models/configuration.models';
import { ModuleService } from '../../../core/services/configuration.services';
import { CrudResourceComponent } from '../../../shared/crud/crud-resource.component';
import { CrudResourceConfig } from '../../../shared/crud/crud.models';

/**
 * The Modules screen is a configuration object, not a component full of markup.
 *
 * Creating "Vehicle Inspection" here adds a row; the sidebar picks it up on the next
 * navigation refresh. No Angular file mentions a business module by name.
 */
@Component({
  selector: 'app-modules-page',
  imports: [CrudResourceComponent],
  template: '<app-crud-resource [config]="config" />',
})
export class ModulesPage {
  private readonly modules = inject(ModuleService);

  protected readonly config: CrudResourceConfig<Module> = {
    title: 'Modules',
    subtitle:
      'Business areas such as Safety Monthly Report or Vehicle Inspection. Each one is a row — ' +
      'active modules appear in the left menu automatically.',
    itemLabel: 'module',
    endpoint: '/modules',
    permissions: { read: Permission.ModuleRead, write: Permission.ModuleWrite },
    defaultSort: { key: 'displayOrder' },
    searchPlaceholder: 'Code, name or description',
    emptyMessage:
      'No modules yet. Create one and it appears in the left menu as soon as it has a published form.',

    columns: [
      { key: 'code', header: 'Code', type: 'code', sortable: true },
      { key: 'name', header: 'Name', sortable: true },
      { key: 'description', header: 'Description', secondary: true },
      {
        key: 'formCount',
        header: 'Forms',
        type: 'number',
        align: 'end',
        secondary: true,
        value: (row) => `${row.publishedFormCount} / ${row.formCount}`,
      },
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
        placeholder: 'MY_MODULE',
        transform: normaliseCode,
      },
      { key: 'name', label: 'Name', type: 'text', required: true, maxLength: 150 },
      { key: 'description', label: 'Description', type: 'textarea', maxLength: 500, rows: 2 },
      {
        key: 'icon',
        label: 'Menu icon',
        type: 'text',
        maxLength: 60,
        width: 'half',
        hint: 'Material icon name, e.g. fact_check',
        defaultValue: 'folder',
      },
      {
        key: 'displayOrder',
        label: 'Menu order',
        type: 'number',
        min: 0,
        max: 9999,
        width: 'half',
        defaultValue: 0,
      },
      { key: 'isActive', label: 'Active', type: 'checkbox', defaultValue: true },
      {
        key: 'showFormsAsTabs',
        label: 'Show forms as tabs',
        type: 'checkbox',
        defaultValue: false,
        hint: 'Users switch between this module’s forms with tabs above the form, like the pages of one report.',
      },
    ],

    rowActions: [
      {
        id: 'toggle-active',
        label: 'Activate / deactivate',
        icon: 'toggle_on',
        permission: Permission.ModuleWrite,
        confirm: (row) =>
          row.isActive
            ? `Deactivate "${row.name}"? It disappears from the menu but keeps its forms and data.`
            : null,
        run: (row) => this.modules.setActive(row.id, !row.isActive),
        successMessage: (row) => (row.isActive ? 'Module deactivated.' : 'Module activated.'),
      },
    ],

    // Code is set once, so it is not sent on update.
    toUpdatePayload: (value) => ({
      name: value['name'],
      description: value['description'],
      icon: value['icon'],
      displayOrder: value['displayOrder'],
      isActive: value['isActive'],
      showFormsAsTabs: value['showFormsAsTabs'],
    }),

    // Anything that changes a module can change the sidebar.
    onChanged: () => this.modules.refreshNavigation(),
  };
}
