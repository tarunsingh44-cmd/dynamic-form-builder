import { Injectable, computed, inject, signal } from '@angular/core';
import { normaliseCode } from '../../../../core/forms/code-rules';
import { toCamelCase, uniqueFieldName } from '../../../../core/forms/field-name-rules';
import {
  ComponentType,
  FieldOption,
  FormDefinitionContract,
  SaveFormStructureRequest,
} from '../../../../core/models/form-structure.models';
import { ConditionGroup } from '../../../../core/forms/rules';
import { MasterDataService } from '../../../../core/services/configuration.services';
import {
  ComponentDescriptor,
  ComponentRegistry,
} from '../../../../dynamic-form/component-registry';
import {
  BuilderField,
  BuilderRow,
  BuilderRule,
  BuilderSection,
  buildField,
  canBeColumn,
  emptyRow,
  emptyRule,
  emptySection,
  newUid,
} from './builder.models';

/**
 * The builder's single source of truth.
 *
 * Provided by the builder page, not at root: closing the page should take the draft
 * with it. A root-provided store would quietly carry one form's half-finished edits
 * into the next form the admin opens.
 *
 * Everything here is a pure transformation of `sections`. There is no two-way
 * binding to the canvas and no mutation in place — each operation writes a new
 * array, which is what makes the undo stack below possible at all and what keeps
 * the signal graph honest.
 */
@Injectable()
export class BuilderStore {
  private readonly masters = inject(MasterDataService);
  private readonly registry = inject(ComponentRegistry);

  readonly sections = signal<BuilderSection[]>([]);

  /** The rules, in the order they are applied. */
  readonly rules = signal<BuilderRule[]>([]);

  readonly selectedRuleUid = signal<string | null>(null);

  /** The field the properties panel is editing, by uid. */
  readonly selectedFieldUid = signal<string | null>(null);

  /** The section whose header is being edited, by uid. */
  readonly selectedSectionUid = signal<string | null>(null);

  readonly dirty = signal(false);

  /**
   * Phase 9 — show the sections as tabs to the person filling the form in. A
   * form-level setting, saved with the structure; the canvas itself always shows
   * the sections one under another, because that is how you edit them.
   */
  readonly showSectionsAsTabs = signal(false);

  /**
   * Resolved master lists, cached by code. The canvas shows the real options an
   * operator would see rather than an empty dropdown, which is the difference
   * between a preview you can trust and one you have to save to check.
   */
  readonly masterOptions = signal<Record<string, FieldOption[]>>({});

  /** Server errors from the last save, keyed by the path the API returned. */
  readonly serverErrors = signal<Record<string, string[]>>({});
  readonly serverSummary = signal<string | null>(null);

  private undoStack: BuilderSection[][] = [];
  private redoStack: BuilderSection[][] = [];

  readonly canUndo = signal(false);
  readonly canRedo = signal(false);

  readonly fieldCount = computed(() =>
    this.sections().reduce(
      (total, section) =>
        total + section.rows.reduce((rowTotal, row) => rowTotal + row.fields.length, 0),
      0,
    ),
  );

  /** The table a selected column belongs to, or null when a top-level field is selected. */
  readonly selectedColumnParent = computed<BuilderField | null>(() => {
    const uid = this.selectedFieldUid();

    if (!uid) {
      return null;
    }

    return (
      this.topLevelFields().find((field) =>
        field.columns.some((column) => column.uid === uid),
      ) ?? null
    );
  });

  /**
   * Every field on the form INCLUDING table columns.
   *
   * Columns belong here because the two things this feeds both need them: field
   * names must be unique across the whole form, and the properties panel edits a
   * column the same way it edits any other field.
   */
  readonly allFields = computed<BuilderField[]>(() =>
    this.sections().flatMap((section) =>
      section.rows.flatMap((row) => row.fields.flatMap((field) => [field, ...field.columns])),
    ),
  );

  /** Top-level fields only — what the header counts and the canvas draws. */
  readonly topLevelFields = computed<BuilderField[]>(() =>
    this.sections().flatMap((section) => section.rows.flatMap((row) => row.fields)),
  );

  readonly fieldNames = computed(() => this.allFields().map((field) => field.fieldName));

  readonly selectedField = computed<BuilderField | null>(() => {
    const uid = this.selectedFieldUid();
    return uid ? (this.allFields().find((field) => field.uid === uid) ?? null) : null;
  });

  readonly selectedSection = computed<BuilderSection | null>(() => {
    const uid = this.selectedSectionUid();
    return uid ? (this.sections().find((section) => section.uid === uid) ?? null) : null;
  });

  readonly selectedRule = computed<BuilderRule | null>(() => {
    const uid = this.selectedRuleUid();
    return uid ? (this.rules().find((rule) => rule.uid === uid) ?? null) : null;
  });

  /** What a rule's condition or action may point at, with a label for the picker. */
  readonly targetableFields = computed(() =>
    this.allFields().map((field) => ({
      fieldName: field.fieldName,
      label: field.label,
      componentType: field.componentType,
    })),
  );

  readonly targetableSections = computed(() =>
    this.sections().map((section) => ({ code: section.code, title: section.title })),
  );

  /** Numeric fields a formula may read — what the formula box offers as hints. */
  readonly calculableFields = computed(() =>
    this.allFields().filter(
      (field) =>
        field.componentType === 'number' ||
        field.componentType === 'decimal' ||
        field.componentType === 'checkbox',
    ),
  );

  /** Every row drop-list id, so each row can be connected to all the others. */
  readonly rowListIds = computed(() =>
    this.sections().flatMap((section) => section.rows.map((row) => `row-${row.uid}`)),
  );

  readonly sectionListIds = computed(() =>
    this.sections().map((section) => `section-${section.uid}`),
  );

  // ------------------------------------------------------------------ loading

  load(contract: FormDefinitionContract): void {
    this.showSectionsAsTabs.set(contract.showSectionsAsTabs === true);

    this.sections.set(
      contract.sections.map((section) => ({
        uid: newUid(),
        code: section.code,
        title: section.title,
        description: section.description ?? null,
        isCollapsible: section.isCollapsible,
        isCollapsedByDefault: section.isCollapsedByDefault,
        rows: section.rows.map((row) => ({
          uid: newUid(),
          fields: row.fields.map((field) => ({
            uid: newUid(),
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
            masterCode: field.masterCode ?? null,

            // The contract carries RESOLVED options. A master-backed field must keep
            // an empty static list, or saving would freeze today's master values
            // into the form and it would stop tracking the list.
            staticOptions: field.masterCode ? [] : field.options,
            validation: { ...field.validation },
            formula: field.formula ?? null,
            dependsOn: field.dependsOn ?? null,
            userRoleId: field.userRoleId ?? null,
            table: { ...field.table },
            columns: (field.columns ?? []).map((column) => ({
              uid: newUid(),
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
              masterCode: column.masterCode ?? null,
              staticOptions: column.masterCode ? [] : column.options,
              validation: { ...column.validation },
              formula: column.formula ?? null,
              dependsOn: column.dependsOn ?? null,
              userRoleId: column.userRoleId ?? null,
              table: { ...column.table },
              columns: [],
            })),
          })),
        })),
      })),
    );

    // Seed the option cache from what the server already resolved, so the canvas
    // draws real dropdowns on first paint without another round trip.
    const seeded: Record<string, FieldOption[]> = {};

    for (const section of contract.sections) {
      for (const row of section.rows) {
        for (const field of [...row.fields, ...row.fields.flatMap((f) => f.columns ?? [])]) {
          if (field.masterCode && field.options.length > 0) {
            seeded[field.masterCode] = field.options;
          }
        }
      }
    }

    this.rules.set(
      (contract.rules ?? []).map((rule) => ({
        uid: newUid(),
        code: rule.code,
        name: rule.name,
        description: rule.description ?? null,
        isActive: rule.isActive,
        condition: toEditorCondition(rule.condition),
        actions: rule.actions,
      })),
    );

    this.selectedRuleUid.set(null);
    this.masterOptions.set(seeded);
    this.undoStack = [];
    this.redoStack = [];
    this.canUndo.set(false);
    this.canRedo.set(false);
    this.dirty.set(false);
    this.clearServerErrors();
  }

  /** Fetches a master list for the canvas preview, once per code. */
  loadMaster(code: string): void {
    const trimmed = code.trim();

    if (!trimmed || this.masterOptions()[trimmed]) {
      return;
    }

    this.masters.lookup(trimmed).subscribe({
      next: (options) =>
        this.masterOptions.update((current) => ({
          ...current,
          [trimmed]: options.map((option) => ({ value: option.value, label: option.label })),
        })),

      // A code that does not exist yet is not an error worth shouting about — the
      // admin may still be typing it. The save is what refuses an unknown list.
      error: () => undefined,
    });
  }

  // -------------------------------------------------------------------- saving

  /** Not on the undo stack, like the rules: it is one switch, not a structure. */
  setShowSectionsAsTabs(value: boolean): void {
    if (this.showSectionsAsTabs() === value) {
      return;
    }

    this.showSectionsAsTabs.set(value);
    this.dirty.set(true);
  }

  toSaveRequest(): SaveFormStructureRequest {
    return {
      showSectionsAsTabs: this.showSectionsAsTabs(),
      // Priority comes from position, for the same reason displayOrder does: two
      // sources of truth for one fact is one too many.
      rules: this.rules().map((rule, index) => ({
        code: rule.code,
        name: rule.name,
        description: rule.description,
        priority: index,
        isActive: rule.isActive,
        condition: rule.condition,
        actions: rule.actions,
      })),
      sections: this.sections().map((section, sectionIndex) => ({
        code: section.code,
        title: section.title,
        description: section.description,
        displayOrder: sectionIndex,
        isCollapsible: section.isCollapsible,
        isCollapsedByDefault: section.isCollapsible && section.isCollapsedByDefault,
        rows: section.rows.map((row, rowIndex) => ({
          displayOrder: rowIndex,
          fields: row.fields.map((field, fieldIndex) => ({
            componentType: field.componentType,
            fieldName: field.fieldName,
            label: field.label,
            placeholder: field.placeholder,
            helpText: field.helpText,
            defaultValue: field.defaultValue,
            isRequired: field.isRequired,
            isReadOnly: field.isReadOnly,
            isHidden: field.isHidden,
            columnSpan: field.columnSpan,
            displayOrder: fieldIndex,
            masterCode: field.masterCode,
            staticOptions: field.masterCode ? [] : field.staticOptions,
            validation: field.validation,

            // Row settings travel only on a table; a total only on a column. The
            // server refuses them anywhere else, so sending {} keeps a plain field
            // from being rejected for carrying settings it never asked for.
            formula: field.formula || null,
            dependsOn: field.masterCode ? field.dependsOn || null : null,
            userRoleId: field.componentType === 'user' ? field.userRoleId || null : null,
            table: field.componentType === 'table' ? field.table : {},
            columns:
              field.componentType === 'table'
                ? field.columns.map((column, columnIndex) => ({
                    componentType: column.componentType,
                    fieldName: column.fieldName,
                    label: column.label,
                    placeholder: column.placeholder,
                    helpText: column.helpText,
                    defaultValue: column.defaultValue,
                    isRequired: column.isRequired,
                    isReadOnly: column.isReadOnly,
                    isHidden: column.isHidden,
                    columnSpan: column.columnSpan,
                    displayOrder: columnIndex,
                    masterCode: column.masterCode,
                    staticOptions: column.masterCode ? [] : column.staticOptions,
                    validation: column.validation,
                    formula: column.formula || null,
                    dependsOn: column.masterCode ? column.dependsOn || null : null,
                    userRoleId: column.componentType === 'user' ? column.userRoleId || null : null,
                    table: { showTotal: column.table.showTotal === true },
                    columns: [],
                  }))
                : [],
          })),
        })),
      })),
    };
  }

  setServerErrors(summary: string | null, errors: Record<string, string[]>): void {
    this.serverSummary.set(summary);
    this.serverErrors.set(errors);
  }

  clearServerErrors(): void {
    this.serverSummary.set(null);
    this.serverErrors.set({});
  }

  /**
   * The server keys its errors by path — sections[0].rows[1].fields[2].fieldName.
   * This turns a live uid into that path so the offending card can be highlighted,
   * which is the whole reason Phase 3's validator was written path-first.
   */
  errorsForField(fieldUid: string): string[] {
    const errors = this.serverErrors();

    if (Object.keys(errors).length === 0) {
      return [];
    }

    const sections = this.sections();

    for (let s = 0; s < sections.length; s += 1) {
      for (let r = 0; r < sections[s].rows.length; r += 1) {
        const fields = sections[s].rows[r].fields;

        for (let f = 0; f < fields.length; f += 1) {
          const field = fields[f];
          const prefix = `sections[${s}].rows[${r}].fields[${f}]`;

          // The field itself: everything under its path, columns included, so a
          // table card turns red when one of its columns is what the server
          // refused. The admin's way in to a column is through the table.
          if (field.uid === fieldUid) {
            return Object.entries(errors)
              .filter(([path]) => path.startsWith(prefix))
              .flatMap(([, messages]) => messages);
          }

          // A column selected in the properties panel shows only its own errors.
          const columnIndex = field.columns.findIndex((column) => column.uid === fieldUid);

          if (columnIndex >= 0) {
            const columnPrefix = `${prefix}.columns[${columnIndex}]`;

            return Object.entries(errors)
              .filter(([path]) => path.startsWith(columnPrefix))
              .flatMap(([, messages]) => messages);
          }
        }
      }
    }

    return [];
  }

  errorsForSection(sectionUid: string): string[] {
    const errors = this.serverErrors();
    const index = this.sections().findIndex((section) => section.uid === sectionUid);

    if (index < 0 || Object.keys(errors).length === 0) {
      return [];
    }

    const prefix = `sections[${index}]`;

    return Object.entries(errors)
      .filter(([path]) => path.startsWith(prefix) && !path.includes('.fields['))
      .flatMap(([, messages]) => messages);
  }

  // ------------------------------------------------------------------ sections

  addSection(): void {
    this.commit((sections) => {
      const code = this.uniqueSectionCode('SECTION', sections);
      return [...sections, emptySection(`Section ${sections.length + 1}`, code)];
    });
  }

  updateSection(uid: string, patch: Partial<Omit<BuilderSection, 'uid' | 'rows'>>): void {
    this.commit((sections) =>
      sections.map((section) => (section.uid === uid ? { ...section, ...patch } : section)),
    );
  }

  removeSection(uid: string): void {
    this.commit((sections) => sections.filter((section) => section.uid !== uid));

    if (this.selectedSectionUid() === uid) {
      this.selectedSectionUid.set(null);
    }
  }

  duplicateSection(uid: string): void {
    this.commit((sections) => {
      const index = sections.findIndex((section) => section.uid === uid);

      if (index < 0) {
        return sections;
      }

      const taken = new Set(
        sections.flatMap((s) => s.rows.flatMap((r) => r.fields.map((f) => f.fieldName))),
      );

      const source = sections[index];

      const copy: BuilderSection = {
        ...source,
        uid: newUid(),
        code: this.uniqueSectionCode(source.code, sections),
        title: `${source.title} (copy)`,
        rows: source.rows.map((row) => ({
          uid: newUid(),
          fields: row.fields.map((field) => {
            const fieldName = uniqueFieldName(field.fieldName, taken);
            taken.add(fieldName);
            return { ...field, uid: newUid(), fieldName, validation: { ...field.validation } };
          }),
        })),
      };

      return [...sections.slice(0, index + 1), copy, ...sections.slice(index + 1)];
    });
  }

  moveSection(from: number, to: number): void {
    this.commit((sections) => reorder(sections, from, to));
  }

  // ---------------------------------------------------------------------- rows

  addRow(sectionUid: string): void {
    this.commit((sections) =>
      sections.map((section) =>
        section.uid === sectionUid ? { ...section, rows: [...section.rows, emptyRow()] } : section,
      ),
    );
  }

  removeRow(rowUid: string): void {
    this.commit((sections) =>
      sections.map((section) => ({
        ...section,
        rows: section.rows.filter((row) => row.uid !== rowUid),
      })),
    );
  }

  moveRow(fromSectionUid: string, toSectionUid: string, from: number, to: number): void {
    this.commit((sections) => {
      if (fromSectionUid === toSectionUid) {
        return sections.map((section) =>
          section.uid === fromSectionUid
            ? { ...section, rows: reorder(section.rows, from, to) }
            : section,
        );
      }

      const source = sections.find((section) => section.uid === fromSectionUid);
      const moved = source?.rows[from];

      if (!moved) {
        return sections;
      }

      return sections.map((section) => {
        if (section.uid === fromSectionUid) {
          return { ...section, rows: section.rows.filter((_, index) => index !== from) };
        }

        if (section.uid === toSectionUid) {
          const rows = [...section.rows];
          rows.splice(to, 0, moved);
          return { ...section, rows };
        }

        return section;
      });
    });
  }

  // -------------------------------------------------------------------- fields

  /** A drop from the palette. The descriptor decides where the new field starts. */
  insertField(rowUid: string, descriptor: ComponentDescriptor, index: number): void {
    const taken = this.fieldNames();

    // camelCase, because this name is a key in the submission's JSON and the admin
    // did not choose it — the builder did. A name they type later is left alone.
    const fieldName = toCamelCase(uniqueFieldName(descriptor.defaults.label, taken));

    const field = buildField(
      descriptor.type,
      fieldName,
      descriptor.defaults.label,
      descriptor.defaults.columnSpan,
      descriptor.defaults.validation,
    );

    this.commit((sections) =>
      sections.map((section) => ({
        ...section,
        rows: section.rows.map((row) => {
          if (row.uid !== rowUid) {
            return row;
          }

          const fields = [...row.fields];
          fields.splice(Math.min(index, fields.length), 0, field);
          return { ...row, fields };
        }),
      })),
    );

    this.selectedFieldUid.set(field.uid);
    this.selectedSectionUid.set(null);
  }

  /**
   * Patches a field wherever it is — on a row, or as a column of a table.
   *
   * One method for both, because the properties panel edits a column exactly as it
   * edits any other field and should not have to know which it has.
   */
  updateField(uid: string, patch: Partial<Omit<BuilderField, 'uid'>>): void {
    this.commit((sections) =>
      sections.map((section) => ({
        ...section,
        rows: section.rows.map((row) => ({
          ...row,
          fields: row.fields.map((field) => {
            if (field.uid === uid) {
              return { ...field, ...patch };
            }

            if (field.columns.some((column) => column.uid === uid)) {
              return {
                ...field,
                columns: field.columns.map((column) =>
                  column.uid === uid ? { ...column, ...patch } : column,
                ),
              };
            }

            return field;
          }),
        })),
      })),
    );
  }

  // ------------------------------------------------------------ table columns

  /** Appends a column to a table. The column is selected, ready to be named. */
  addColumn(tableUid: string, componentType: ComponentType): void {
    const descriptor = this.registry.describe(componentType);

    if (!descriptor || !canBeColumn(componentType)) {
      return;
    }

    const fieldName = toCamelCase(
      uniqueFieldName(descriptor.defaults.label, this.fieldNames()),
    );

    const column = buildField(
      componentType,
      fieldName,
      descriptor.defaults.label,
      descriptor.defaults.columnSpan,
      descriptor.defaults.validation,
    );

    this.commit((sections) =>
      sections.map((section) => ({
        ...section,
        rows: section.rows.map((row) => ({
          ...row,
          fields: row.fields.map((field) =>
            field.uid === tableUid
              ? { ...field, columns: [...field.columns, column] }
              : field,
          ),
        })),
      })),
    );

    this.selectedFieldUid.set(column.uid);
    this.selectedSectionUid.set(null);
  }

  removeColumn(uid: string): void {
    this.commit((sections) =>
      sections.map((section) => ({
        ...section,
        rows: section.rows.map((row) => ({
          ...row,
          fields: row.fields.map((field) =>
            field.columns.some((column) => column.uid === uid)
              ? { ...field, columns: field.columns.filter((column) => column.uid !== uid) }
              : field,
          ),
        })),
      })),
    );

    if (this.selectedFieldUid() === uid) {
      this.selectedFieldUid.set(null);
    }
  }

  moveColumn(tableUid: string, from: number, to: number): void {
    this.commit((sections) =>
      sections.map((section) => ({
        ...section,
        rows: section.rows.map((row) => ({
          ...row,
          fields: row.fields.map((field) =>
            field.uid === tableUid
              ? { ...field, columns: reorder(field.columns, from, to) }
              : field,
          ),
        })),
      })),
    );
  }

  /**
   * Changes a column's type in place, keeping its name and label.
   *
   * A column is usually created before the admin has decided what goes in it, and
   * deleting it to change its mind would lose the name they already typed — which
   * is the one property on a field that is expensive to retype.
   */
  changeColumnType(uid: string, componentType: ComponentType): void {
    if (!canBeColumn(componentType)) {
      return;
    }

    const descriptor = this.registry.describe(componentType);

    this.updateField(uid, {
      componentType,

      // Options and validation belong to the old type. Carrying "minimum length"
      // onto a date field would be silently refused at save time.
      masterCode: null,
      staticOptions: [],
      dependsOn: null,
      userRoleId: null,
      validation: { ...(descriptor?.defaults.validation ?? {}) },
      table: {},
    });
  }

  removeField(uid: string): void {
    this.commit((sections) =>
      sections.map((section) => ({
        ...section,
        rows: section.rows.map((row) => ({
          ...row,
          fields: row.fields.filter((field) => field.uid !== uid),
        })),
      })),
    );

    if (this.selectedFieldUid() === uid) {
      this.selectedFieldUid.set(null);
    }
  }

  duplicateField(uid: string): void {
    const source = this.allFields().find((field) => field.uid === uid);

    if (!source) {
      return;
    }

    // Names are claimed one at a time: a table and all of its columns are copied in
    // the same operation, so checking each against the ORIGINAL list would hand two
    // new columns the same name.
    const taken = new Set(this.fieldNames());

    const claim = (preferred: string): string => {
      const name = uniqueFieldName(preferred, taken);
      taken.add(name);
      return name;
    };

    const copy: BuilderField = {
      ...source,
      uid: newUid(),
      fieldName: claim(source.fieldName),
      label: `${source.label} (copy)`,
      staticOptions: source.staticOptions.map((option) => ({ ...option })),
      validation: { ...source.validation },
      table: { ...source.table },
      columns: source.columns.map((column) => ({
        ...column,
        uid: newUid(),
        fieldName: claim(column.fieldName),
        staticOptions: column.staticOptions.map((option) => ({ ...option })),
        validation: { ...column.validation },
        table: { ...column.table },
        columns: [],
      })),
    };

    this.commit((sections) =>
      sections.map((section) => ({
        ...section,
        rows: section.rows.map((row) => {
          const index = row.fields.findIndex((field) => field.uid === uid);

          if (index < 0) {
            return row;
          }

          const fields = [...row.fields];
          fields.splice(index + 1, 0, copy);
          return { ...row, fields };
        }),
      })),
    );

    this.selectedFieldUid.set(copy.uid);
  }

  moveField(fromRowUid: string, toRowUid: string, from: number, to: number): void {
    this.commit((sections) => {
      if (fromRowUid === toRowUid) {
        return sections.map((section) => ({
          ...section,
          rows: section.rows.map((row) =>
            row.uid === fromRowUid ? { ...row, fields: reorder(row.fields, from, to) } : row,
          ),
        }));
      }

      const moved = sections
        .flatMap((section) => section.rows)
        .find((row) => row.uid === fromRowUid)?.fields[from];

      if (!moved) {
        return sections;
      }

      return sections.map((section) => ({
        ...section,
        rows: section.rows.map((row) => {
          if (row.uid === fromRowUid) {
            return { ...row, fields: row.fields.filter((_, index) => index !== from) };
          }

          if (row.uid === toRowUid) {
            const fields = [...row.fields];
            fields.splice(to, 0, moved);
            return { ...row, fields };
          }

          return row;
        }),
      }));
    });
  }

  // ------------------------------------------------------------------- rules

  addRule(): void {
    const taken = new Set(this.rules().map((rule) => rule.code.toUpperCase()));

    let code = 'RULE_1';
    let index = 1;

    while (taken.has(code)) {
      index += 1;
      code = `RULE_${index}`;
    }

    const rule = emptyRule(code, `Rule ${index}`);

    this.rules.update((rules) => [...rules, rule]);
    this.selectedRuleUid.set(rule.uid);
    this.markDirty();
  }

  updateRule(uid: string, patch: Partial<Omit<BuilderRule, 'uid'>>): void {
    this.rules.update((rules) =>
      rules.map((rule) => (rule.uid === uid ? { ...rule, ...patch } : rule)),
    );
    this.markDirty();
  }

  removeRule(uid: string): void {
    this.rules.update((rules) => rules.filter((rule) => rule.uid !== uid));

    if (this.selectedRuleUid() === uid) {
      this.selectedRuleUid.set(null);
    }

    this.markDirty();
  }

  moveRule(from: number, to: number): void {
    this.rules.update((rules) => reorder(rules, from, to));
    this.markDirty();
  }

  selectRule(uid: string): void {
    this.selectedRuleUid.set(uid);
    this.selectedFieldUid.set(null);
    this.selectedSectionUid.set(null);
  }

  /** Whether a rule needs ALL of its tests to hold, or ANY one of them. */
  conditionMatch(rule: BuilderRule): 'all' | 'any' {
    return rule.condition.any !== undefined && !(rule.condition.all?.length) ? 'any' : 'all';
  }

  /** A rule's tests, whichever list ("all" or "any") they are in. */
  conditionList(rule: BuilderRule): ConditionGroup[] {
    return (this.conditionMatch(rule) === 'any' ? rule.condition.any : rule.condition.all) ?? [];
  }

  /** Switches a rule between "all of these" and "any of these", keeping its tests. */
  setConditionMatch(ruleUid: string, match: 'all' | 'any'): void {
    const rule = this.rules().find((r) => r.uid === ruleUid);

    if (!rule) {
      return;
    }

    const list = this.conditionList(rule);
    this.updateRule(ruleUid, { condition: match === 'any' ? { any: list } : { all: list } });
  }

  /** Adds a condition to the rule's list of tests. */
  addCondition(ruleUid: string): void {
    const rule = this.rules().find((r) => r.uid === ruleUid);

    if (!rule) {
      return;
    }

    this.setConditionList(rule, [
      ...this.conditionList(rule),
      { condition: { field: '', operator: 'equals' as const, value: '' } },
    ]);
  }

  updateCondition(ruleUid: string, index: number, patch: Record<string, unknown>): void {
    const rule = this.rules().find((r) => r.uid === ruleUid);

    if (!rule) {
      return;
    }

    this.setConditionList(
      rule,
      this.conditionList(rule).map((group, i) =>
        i === index ? { ...group, condition: { ...group.condition!, ...patch } } : group,
      ),
    );
  }

  removeCondition(ruleUid: string, index: number): void {
    const rule = this.rules().find((r) => r.uid === ruleUid);

    if (!rule) {
      return;
    }

    this.setConditionList(rule, this.conditionList(rule).filter((_, i) => i !== index));
  }

  /** Writes the tests back into the list the rule uses, and nothing else. */
  private setConditionList(rule: BuilderRule, list: ConditionGroup[]): void {
    this.updateRule(rule.uid, {
      condition: this.conditionMatch(rule) === 'any' ? { any: list } : { all: list },
    });
  }

  addAction(ruleUid: string): void {
    const rule = this.rules().find((r) => r.uid === ruleUid);

    if (!rule) {
      return;
    }

    this.updateRule(ruleUid, {
      actions: [...rule.actions, { kind: 'field', target: '', action: 'show' }],
    });
  }

  updateAction(ruleUid: string, index: number, patch: Record<string, unknown>): void {
    const rule = this.rules().find((r) => r.uid === ruleUid);

    if (!rule) {
      return;
    }

    this.updateRule(ruleUid, {
      actions: rule.actions.map((action, i) =>
        i === index ? { ...action, ...patch } : action,
      ),
    });
  }

  removeAction(ruleUid: string, index: number): void {
    const rule = this.rules().find((r) => r.uid === ruleUid);

    if (!rule) {
      return;
    }

    this.updateRule(ruleUid, { actions: rule.actions.filter((_, i) => i !== index) });
  }

  /**
   * Rules are not on the undo stack.
   *
   * The stack snapshots `sections`, and extending it to cover rules as well would
   * mean every field drag also snapshotting the rules — the cost of an undo step
   * growing for a list that changes far less often. Rules are edited deliberately,
   * one at a time, in a panel with a delete confirmation; the canvas is where
   * accidents happen.
   */
  private markDirty(): void {
    this.dirty.set(true);

    if (Object.keys(this.serverErrors()).length > 0) {
      this.clearServerErrors();
    }
  }

  selectField(uid: string): void {
    this.selectedFieldUid.set(uid);
    this.selectedSectionUid.set(null);
    this.selectedRuleUid.set(null);
  }

  selectSection(uid: string): void {
    this.selectedSectionUid.set(uid);
    this.selectedFieldUid.set(null);
    this.selectedRuleUid.set(null);
  }

  clearSelection(): void {
    this.selectedFieldUid.set(null);
    this.selectedSectionUid.set(null);
    this.selectedRuleUid.set(null);
  }

  /** Server errors keyed at rules[n]... , for the rule editor to show. */
  errorsForRule(uid: string): string[] {
    const errors = this.serverErrors();
    const index = this.rules().findIndex((rule) => rule.uid === uid);

    if (index < 0 || Object.keys(errors).length === 0) {
      return [];
    }

    const prefix = `rules[${index}]`;

    return Object.entries(errors)
      .filter(([path]) => path.startsWith(prefix))
      .flatMap(([, messages]) => messages);
  }

  /** Formula errors are keyed formulas.<fieldName>, not by path. */
  formulaErrors(fieldName: string): string[] {
    const errors = this.serverErrors();

    return [
      ...(errors[`formulas.${fieldName}`] ?? []),
      ...(errors['formulas'] ?? []),
    ];
  }

  // ------------------------------------------------------------- undo and redo

  undo(): void {
    const previous = this.undoStack.pop();

    if (!previous) {
      return;
    }

    this.redoStack.push(this.sections());
    this.sections.set(previous);
    this.syncHistoryFlags();
    this.dirty.set(true);
  }

  redo(): void {
    const next = this.redoStack.pop();

    if (!next) {
      return;
    }

    this.undoStack.push(this.sections());
    this.sections.set(next);
    this.syncHistoryFlags();
    this.dirty.set(true);
  }

  /**
   * Every mutation goes through here: push the current state, apply, mark dirty.
   *
   * Undo storing whole snapshots rather than reverse-operations is a size/simplicity
   * trade made on purpose — a form structure is a few kilobytes of plain objects,
   * and a bounded stack of them costs nothing next to getting inverse operations
   * right for eleven different edits.
   */
  private commit(change: (sections: BuilderSection[]) => BuilderSection[]): void {
    const current = this.sections();
    const next = change(current);

    if (next === current) {
      return;
    }

    this.undoStack.push(current);

    if (this.undoStack.length > 50) {
      this.undoStack.shift();
    }

    this.redoStack = [];
    this.sections.set(next);
    this.syncHistoryFlags();
    this.dirty.set(true);

    // A structural change invalidates the paths the last save's errors pointed at.
    if (Object.keys(this.serverErrors()).length > 0) {
      this.clearServerErrors();
    }
  }

  private syncHistoryFlags(): void {
    this.canUndo.set(this.undoStack.length > 0);
    this.canRedo.set(this.redoStack.length > 0);
  }

  private uniqueSectionCode(preferred: string, sections: BuilderSection[]): string {
    const taken = new Set(sections.map((section) => section.code.toUpperCase()));
    const base = normaliseCode(preferred) || 'SECTION';

    if (!taken.has(base)) {
      return base;
    }

    for (let suffix = 2; suffix < 1000; suffix += 1) {
      const candidate = `${base}_${suffix}`;

      if (!taken.has(candidate)) {
        return candidate;
      }
    }

    return `${base}_${Date.now()}`;
  }
}

/**
 * The shape the rules pane edits: ONE list of tests, joined by "all" or "any".
 *
 * A rule saved with a single test may arrive as { condition: {...} } instead of
 * { all: [{ condition: {...} }] }. Both mean exactly the same to the rule engine,
 * but the pane only reads lists, so without this the rule's WHEN looked empty.
 */
function toEditorCondition(group: ConditionGroup): ConditionGroup {
  if (group.condition) {
    return { all: [{ condition: group.condition }] };
  }

  return (group.any?.length ?? 0) > 0 ? { any: [...group.any!] } : { all: [...(group.all ?? [])] };
}

function reorder<T>(items: T[], from: number, to: number): T[] {
  if (from === to || from < 0 || from >= items.length) {
    return items;
  }

  const next = [...items];
  const [moved] = next.splice(from, 1);
  next.splice(Math.max(0, Math.min(to, next.length)), 0, moved);
  return next;
}
