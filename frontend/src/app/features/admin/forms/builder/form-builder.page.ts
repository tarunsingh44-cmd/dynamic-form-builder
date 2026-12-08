import { Component, computed, inject, signal } from '@angular/core';
import { FormGroup } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiError } from '../../../../core/models/api.models';
import {
  FormDefinitionContract,
  FormFieldDefinition,
} from '../../../../core/models/form-structure.models';
import { FormDefinitionService } from '../../../../core/services/configuration.services';
import { NotificationService } from '../../../../core/ui/notification.service';
import { ComponentDescriptor } from '../../../../dynamic-form/component-registry';
import { DynamicFormFactory } from '../../../../dynamic-form/dynamic-form.factory';
import { DynamicFormRendererComponent } from '../../../../dynamic-form/dynamic-form-renderer.component';
import { FieldState, RuleEngine } from '../../../../dynamic-form/rule-engine';
import { BuilderCanvasComponent } from './builder-canvas.component';
import { optionsFor } from './builder.models';
import { BuilderStore } from './builder.store';
import { FieldPaletteComponent } from './field-palette.component';
import { FieldPropertiesComponent } from './field-properties.component';
import { RuleEditorComponent } from './rule-editor.component';

/**
 * The drag-and-drop form builder.
 *
 * It replaces Phase 3's JSON editor and keeps everything that surrounded it: the
 * same GET to load, the same PUT to save, the same path-keyed errors, the same
 * renderer for the preview. The payload this page produces is byte-for-byte the
 * payload you could paste by hand a phase ago — which is the test that Phase 3's
 * contract was designed right rather than designed for its own editor.
 */
@Component({
  selector: 'app-form-builder-page',
  providers: [BuilderStore],
  imports: [
    RouterLink,
    MatButtonModule,
    MatIconModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    BuilderCanvasComponent,
    FieldPaletteComponent,
    FieldPropertiesComponent,
    RuleEditorComponent,
    DynamicFormRendererComponent,
  ],
  templateUrl: './form-builder.page.html',
  styleUrl: './form-builder.page.scss',
})
export class FormBuilderPage {
  private readonly route = inject(ActivatedRoute);
  private readonly forms = inject(FormDefinitionService);
  private readonly factory = inject(DynamicFormFactory);
  private readonly ruleEngine = inject(RuleEngine);
  private readonly notifications = inject(NotificationService);

  protected readonly store = inject(BuilderStore);

  protected readonly form = signal<FormDefinitionContract | null>(null);
  protected readonly loading = signal(true);
  protected readonly loadFailed = signal(false);
  protected readonly saving = signal(false);

  /** Swaps the canvas for the real renderer, full width. */
  protected readonly previewing = signal(false);

  /** Swaps the canvas for the rules pane. */
  protected readonly editingRules = signal(false);

  protected readonly previewForm = signal<FormGroup | null>(null);
  protected readonly previewContract = signal<FormDefinitionContract | null>(null);

  /** Rule state for the preview, so Preview shows the DRAFT's rules working. */
  protected readonly previewStates = signal<Record<string, FieldState>>({});
  protected readonly previewHidden = signal<Set<string>>(new Set());
  private previewSubscription?: { unsubscribe: () => void };

  /** The payload that would be sent, for support and for checking a save by eye. */
  protected readonly showJson = signal(false);

  protected readonly canEdit = computed(() => this.form()?.canEditStructure ?? false);

  private formId = '';

  constructor() {
    this.formId = this.route.snapshot.paramMap.get('formId') ?? '';

    if (!this.formId) {
      this.loadFailed.set(true);
      this.loading.set(false);
      return;
    }

    this.load();
  }

  private load(): void {
    this.loading.set(true);

    this.forms.getDefinition(this.formId).subscribe({
      next: (contract) => {
        this.form.set(contract);
        this.store.load(contract);
        this.loading.set(false);
      },
      error: () => {
        this.loadFailed.set(true);
        this.loading.set(false);
      },
    });
  }

  /**
   * Turns the live draft into a contract the renderer understands, so Preview shows
   * unsaved edits. Ids are synthetic — nothing persists them.
   */
  protected toggleRules(): void {
    this.editingRules.set(!this.editingRules());
    this.previewing.set(false);
    this.previewSubscription?.unsubscribe();
  }

  protected togglePreview(): void {
    if (this.previewing()) {
      this.previewing.set(false);
      return;
    }

    this.editingRules.set(false);

    const current = this.form();

    if (!current) {
      return;
    }

    const masterOptions = this.store.masterOptions();

    const contract: FormDefinitionContract = {
      ...current,
      fieldCount: this.store.fieldCount(),

      // The DRAFT's layout choice, so Preview shows tabs the moment it is switched on.
      showSectionsAsTabs: this.store.showSectionsAsTabs(),

      // Preview runs the DRAFT's rules, not the saved ones — the whole point of
      // previewing a rule is seeing it work before you commit it.
      rules: this.store.rules().map((rule, index) => ({
        code: rule.code,
        name: rule.name,
        description: rule.description,
        priority: index,
        isActive: rule.isActive,
        condition: rule.condition,
        actions: rule.actions,
      })),
      sections: this.store.sections().map((section, sectionIndex) => ({
        id: section.uid,
        code: section.code,
        title: section.title,
        description: section.description,
        displayOrder: sectionIndex,
        isCollapsible: section.isCollapsible,
        isCollapsedByDefault: section.isCollapsible && section.isCollapsedByDefault,
        rows: section.rows.map((row, rowIndex) => ({
          id: row.uid,
          displayOrder: rowIndex,
          fields: row.fields.map(
            (field, fieldIndex): FormFieldDefinition => ({
              id: field.uid,
              componentType: field.componentType,
              fieldName: field.fieldName,
              label: field.label,
              placeholder: field.placeholder ?? null,
              helpText: field.helpText ?? null,
              defaultValue: field.defaultValue ?? null,
              isRequired: field.isRequired,
              isReadOnly: field.isReadOnly,
              isHidden: field.isHidden,
              columnSpan: field.columnSpan,
              displayOrder: fieldIndex,
              masterCode: field.masterCode ?? null,
              options: optionsFor(field, masterOptions),
              validation: field.validation,
              formula: field.formula ?? null,
              isCalculated: !!field.formula,
              table: field.table,
              columns: field.columns.map((column) => ({
                id: column.uid,
                componentType: column.componentType,
                fieldName: column.fieldName,
                label: column.label,
                placeholder: column.placeholder ?? null,
                helpText: column.helpText ?? null,
                defaultValue: column.defaultValue ?? null,
                isRequired: column.isRequired,
                isReadOnly: column.isReadOnly,
                isHidden: column.isHidden,
                columnSpan: column.columnSpan,
                displayOrder: 0,
                masterCode: column.masterCode ?? null,
                options: optionsFor(column, masterOptions),
                validation: column.validation,
                formula: column.formula ?? null,
                isCalculated: !!column.formula,
                table: column.table,
                columns: [],
              })),
            }),
          ),
        })),
      })),
    };

    this.previewContract.set(contract);

    const group = this.factory.build(contract);
    this.previewForm.set(group);

    // The preview runs the same engine the employee gets, over the draft's rules.
    // Previewing a rule that is not applied would be worse than no preview at all.
    const prepared = this.ruleEngine.prepare(contract);

    const run = (clearHidden: boolean): void => {
      const outcome = this.ruleEngine.apply(prepared, group, { clearHidden });
      this.previewStates.set(outcome.fields);
      this.previewHidden.set(outcome.hiddenSections);
    };

    run(false);

    this.previewSubscription?.unsubscribe();
    this.previewSubscription = group.valueChanges.subscribe(() => run(true));

    this.previewing.set(true);
  }

  protected save(): void {
    if (this.saving() || !this.canEdit()) {
      return;
    }

    this.saving.set(true);
    this.store.clearServerErrors();

    this.forms.saveDefinition(this.formId, this.store.toSaveRequest()).subscribe({
      next: (contract) => {
        this.saving.set(false);
        this.form.set(contract);

        // Reload from the server's answer rather than keeping the local draft: the
        // server normalises names and codes, and resolves master options. Showing
        // what it stored is the only way the canvas stays honest.
        this.store.load(contract);
        this.notifications.success('Form saved.');
      },
      error: (error: unknown) => {
        this.saving.set(false);

        if (error instanceof ApiError && error.fieldErrors) {
          this.store.setServerErrors(error.message, error.fieldErrors);
          this.notifications.error('The form has problems — the fields are marked.');
          return;
        }

        if (error instanceof ApiError) {
          this.store.setServerErrors(error.message, {});
          this.notifications.error(error.message);
        }
      },
    });
  }

  /** Discards the draft and goes back to whatever the server last stored. */
  protected revert(): void {
    const current = this.form();

    if (current) {
      this.store.load(current);
      this.notifications.info('Unsaved changes discarded.');
    }
  }

  /**
   * Click-to-add from the palette: appends to the last row of the last section,
   * creating either if the form is still empty. Dragging is the expressive way to
   * place a field; this is the fast way to get one on the page.
   */
  protected addFromPalette(descriptor: ComponentDescriptor): void {
    if (this.store.sections().length === 0) {
      this.store.addSection();
    }

    const section = this.store.sections().at(-1);

    if (!section) {
      return;
    }

    if (section.rows.length === 0) {
      this.store.addRow(section.uid);
    }

    const rowUid = this.store.sections().at(-1)?.rows.at(-1)?.uid;

    if (rowUid) {
      this.store.insertField(rowUid, descriptor, Number.MAX_SAFE_INTEGER);
    }
  }

  ngOnDestroy(): void {
    this.previewSubscription?.unsubscribe();
  }

  protected get jsonView(): string {
    return JSON.stringify(this.store.toSaveRequest(), null, 2);
  }
}
