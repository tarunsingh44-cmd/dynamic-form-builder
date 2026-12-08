import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatTooltipModule } from '@angular/material/tooltip';
import { normaliseCode } from '../../../../core/forms/code-rules';
import { collectReferences } from '../../../../core/forms/formula';
import {
  normaliseFieldName,
  validateFieldName,
} from '../../../../core/forms/field-name-rules';
import { ComponentType, FieldOption } from '../../../../core/models/form-structure.models';
import { COLUMN_TYPES } from './builder.models';
import { parseFormula } from '../../../../core/forms/formula';
import { Master } from '../../../../core/models/configuration.models';
import { MasterDataService } from '../../../../core/services/configuration.services';
import { RoleOption } from '../../../../core/models/admin.models';
import { PeopleService } from '../../../../core/services/people.service';
import { ComponentRegistry } from '../../../../dynamic-form/component-registry';
import { BuilderStore } from './builder.store';

/**
 * Which properties a type shows. Mirrors ComponentTypeTraits.cs on the server, and
 * for the same reason: the alternative is a switch that gains a case every time a
 * field type is added, in a file nobody remembers to open.
 */
const NEEDS_OPTIONS: ReadonlySet<ComponentType> = new Set(['dropdown', 'radio']);
const IS_TEXT: ReadonlySet<ComponentType> = new Set(['textbox', 'textarea']);
const IS_NUMERIC: ReadonlySet<ComponentType> = new Set(['number', 'decimal']);

/**
 * Edits the selected field, or the selected section.
 *
 * Nothing here knows about a business module. It asks the field's type what kind of
 * thing it is and shows the settings that apply — so a form for a safety incident
 * and a form for a vehicle check are configured through the identical panel.
 */
@Component({
  selector: 'app-field-properties',
  imports: [
    FormsModule,
    MatButtonModule,
    MatCheckboxModule,
    MatDividerModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatMenuModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatTooltipModule,
  ],
  templateUrl: './field-properties.component.html',
  styleUrl: './field-properties.component.scss',
})
export class FieldPropertiesComponent {
  protected readonly store = inject(BuilderStore);
  private readonly registry = inject(ComponentRegistry);
  private readonly masters = inject(MasterDataService);
  private readonly people = inject(PeopleService);

  protected readonly masterList = signal<Master[]>([]);

  /** Phase 10 — roles a Person field may be limited to, from the server. */
  protected readonly roleOptions = signal<RoleOption[]>([]);

  protected readonly isUser = computed(() => this.field()?.componentType === 'user');

  /**
   * Phase 10 — the list the selected field's master list hangs off, if any. Only
   * then can the field depend on another: the server checks the same thing.
   */
  protected readonly parentList = computed(() => {
    const code = this.field()?.masterCode;
    const master = code
      ? this.masterList().find((candidate) => candidate.code.toUpperCase() === code.toUpperCase())
      : null;

    return master?.parentMasterCode
      ? { code: master.parentMasterCode, name: master.parentMasterName ?? master.parentMasterCode }
      : null;
  });

  /**
   * The fields this one may depend on: choices that read the parent list — a column
   * of the same table first, then fields outside it. Never a column of another
   * table, which has one answer per row.
   */
  protected readonly dependsOnCandidates = computed(() => {
    const field = this.field();
    const parent = this.parentList();

    if (!field || !parent) {
      return [];
    }

    const table = this.columnParent();
    const pool = [...(table ? table.columns : []), ...this.store.topLevelFields()];

    return pool.filter(
      (candidate) =>
        candidate.uid !== field.uid &&
        NEEDS_OPTIONS.has(candidate.componentType) &&
        (candidate.masterCode ?? '').toUpperCase() === parent.code.toUpperCase(),
    );
  });

  protected readonly field = this.store.selectedField;
  protected readonly section = this.store.selectedSection;

  protected readonly typeName = computed(() => {
    const type = this.field()?.componentType;
    return type ? (this.registry.describe(type)?.displayName ?? type) : '';
  });

  protected readonly needsOptions = computed(() => {
    const type = this.field()?.componentType;
    return !!type && NEEDS_OPTIONS.has(type);
  });

  protected readonly isText = computed(() => {
    const type = this.field()?.componentType;
    return !!type && IS_TEXT.has(type);
  });

  protected readonly isNumeric = computed(() => {
    const type = this.field()?.componentType;
    return !!type && IS_NUMERIC.has(type);
  });

  protected readonly isDecimal = computed(() => this.field()?.componentType === 'decimal');

  protected readonly isTable = computed(() => this.field()?.componentType === 'table');

  /** Only a numeric field can compute itself — a calculated date is not a thing. */
  protected readonly canCalculate = computed(() => this.isNumeric());

  /**
   * Parses as the admin types, so a missing bracket is reported while they are
   * looking at the formula rather than at save time when they have moved on.
   */
  protected readonly formulaError = computed(() => {
    const formula = this.field()?.formula;

    if (!formula || !formula.trim()) {
      return null;
    }

    const parsed = parseFormula(formula);

    if (parsed.error) {
      return parsed.error;
    }

    // The client can catch a name that is not on the form; it cannot catch a
    // cycle without building the whole graph, so that stays the server's job.
    const known = new Set(this.store.allFields().map((field) => field.fieldName));
    const referenced = new Set<string>();
    const tables = new Set<string>();

    collectReferences(parsed.node!, referenced, tables);

    for (const name of [...referenced, ...tables]) {
      if (!known.has(name)) {
        return `'${name}' is not a field on this form.`;
      }
    }

    return null;
  });

  /** Field names a formula may read, offered as chips rather than typed from memory. */
  protected readonly formulaHints = computed(() =>
    this.store
      .calculableFields()
      .filter((field) => field.uid !== this.field()?.uid)
      .map((field) => field.fieldName),
  );

  protected readonly tableHints = computed(() =>
    this.store
      .allFields()
      .filter((field) => field.componentType === 'table')
      .flatMap((table) =>
        table.columns
          .filter((column) => column.componentType === 'number' || column.componentType === 'decimal')
          .map((column) => `sum(${table.fieldName}.${column.fieldName})`),
      ),
  );

  protected appendToFormula(token: string): void {
    const field = this.field();

    if (!field) {
      return;
    }

    const current = field.formula ?? '';
    const separator = current && !/[\s(+\-*/,]$/.test(current) ? ' ' : '';

    this.patch({ formula: `${current}${separator}${token}` });
  }

  /** The table a selected column belongs to, or null for a top-level field. */
  protected readonly columnParent = this.store.selectedColumnParent;

  /** What a column may be. Mirrors ComponentTypeTraits.CanBeTableColumn. */
  protected readonly columnTypes = computed(() =>
    COLUMN_TYPES.map((type) => ({
      type,
      label: this.registry.describe(type)?.displayName ?? type,
      icon: this.registry.describe(type)?.icon ?? 'help_outline',
    })),
  );

  /** Only a numeric column can be totalled — a total of a date is not a thing. */
  protected readonly canTotal = computed(() => {
    const field = this.field();
    return !!field && !!this.columnParent() && IS_NUMERIC.has(field.componentType);
  });

  /**
   * A field name must be unique, and the builder should say so while the admin is
   * typing rather than at save time — by which point they have moved on.
   */
  protected readonly fieldNameError = computed(() => {
    const field = this.field();

    if (!field) {
      return null;
    }

    const message = validateFieldName(field.fieldName);

    if (message) {
      return message;
    }

    const clash = this.store
      .allFields()
      .some(
        (other) =>
          other.uid !== field.uid &&
          other.fieldName.toLowerCase() === field.fieldName.toLowerCase(),
      );

    return clash ? 'Another field in this form already uses this name.' : null;
  });

  constructor() {
    // The master picker lists what exists rather than asking the admin to remember
    // codes. Active only: pointing a live form at a retired list is not a thing the
    // builder should make easy.
    this.masters.list({ page: 1, pageSize: 200, isActive: true }).subscribe({
      next: (result) => this.masterList.set(result.items),
      error: () => this.masterList.set([]),
    });

    this.people.roles().subscribe({
      next: (roles) => this.roleOptions.set(roles),
      error: () => this.roleOptions.set([]),
    });
  }

  // ------------------------------------------------------------------- fields

  protected patch(patch: Record<string, unknown>): void {
    const field = this.field();

    if (field) {
      this.store.updateField(field.uid, patch);
    }
  }

  protected patchValidation(patch: Record<string, number | null>): void {
    const field = this.field();

    if (field) {
      this.store.updateField(field.uid, { validation: { ...field.validation, ...patch } });
    }
  }

  protected patchTable(patch: Record<string, unknown>): void {
    const field = this.field();

    if (field) {
      this.store.updateField(field.uid, { table: { ...field.table, ...patch } });
    }
  }

  // ------------------------------------------------------------------ columns

  protected addColumn(type: ComponentType): void {
    const table = this.field();

    if (table) {
      this.store.addColumn(table.uid, type);
    }
  }

  protected changeColumnType(type: ComponentType): void {
    const column = this.field();

    if (column) {
      this.store.changeColumnType(column.uid, type);
    }
  }

  protected onLabelChanged(label: string): void {
    this.patch({ label });
  }

  protected onFieldNameChanged(raw: string): void {
    this.patch({ fieldName: normaliseFieldName(raw) });
  }

  protected onMasterChanged(code: string | null): void {
    // Choosing a master clears any fixed options: a field reads from one source or
    // the other, and keeping both would leave the admin guessing which one wins.
    this.patch({ masterCode: code || null, staticOptions: [], dependsOn: null });

    if (code) {
      this.store.loadMaster(code);

      // Phase 10 — a list that hangs off another almost always depends on the one
      // field that reads that list. When there is exactly one, choose it; the admin
      // can still change it.
      const candidates = this.dependsOnCandidates();

      if (candidates.length === 1) {
        this.patch({ dependsOn: candidates[0].fieldName });
      }
    }
  }

  /**
   * Takes `unknown`, deliberately. An <input type="number"> hands ngModel a NUMBER
   * when the text parses and an empty STRING when it is cleared, so a signature of
   * `string` compiles happily and then throws on the first keystroke — silently, in
   * a template binding, which is why it survived a clean build and a green save.
   */
  protected toNumber(raw: unknown): number | null {
    if (raw === null || raw === undefined || raw === '') {
      return null;
    }

    const parsed = typeof raw === 'number' ? raw : Number(String(raw).trim());
    return Number.isFinite(parsed) ? parsed : null;
  }

  // ------------------------------------------------------------ fixed options

  protected addOption(): void {
    const field = this.field();

    if (!field) {
      return;
    }

    this.patch({
      staticOptions: [...field.staticOptions, { value: '', label: '' }],
    });
  }

  protected updateOption(index: number, patch: Partial<FieldOption>): void {
    const field = this.field();

    if (!field) {
      return;
    }

    this.patch({
      staticOptions: field.staticOptions.map((option, i) =>
        i === index ? { ...option, ...patch } : option,
      ),
    });
  }

  /** The stored value is a code, so it is normalised the same way every code is. */
  protected onOptionValueChanged(index: number, raw: string): void {
    this.updateOption(index, { value: normaliseCode(raw) });
  }

  protected removeOption(index: number): void {
    const field = this.field();

    if (!field) {
      return;
    }

    this.patch({ staticOptions: field.staticOptions.filter((_, i) => i !== index) });
  }

  // ----------------------------------------------------------------- sections

  protected patchSection(patch: Record<string, unknown>): void {
    const section = this.section();

    if (section) {
      this.store.updateSection(section.uid, patch);
    }
  }

  protected onSectionCodeChanged(raw: string): void {
    this.patchSection({ code: normaliseCode(raw) });
  }

  protected readonly columnSpans = [
    { value: 12, label: 'Full width' },
    { value: 6, label: 'Half' },
    { value: 4, label: 'One third' },
    { value: 3, label: 'One quarter' },
    { value: 8, label: 'Two thirds' },
    { value: 9, label: 'Three quarters' },
  ];
}
