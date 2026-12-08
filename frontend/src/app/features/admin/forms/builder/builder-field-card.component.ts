import { NgComponentOutlet } from '@angular/common';
import { CdkDragHandle } from '@angular/cdk/drag-drop';
import {
  Component,
  EventEmitter,
  Input,
  Output,
  computed,
  inject,
  signal,
} from '@angular/core';
import { FormControl } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  FieldOption,
  FormDefinitionContract,
  FormFieldDefinition,
} from '../../../../core/models/form-structure.models';
import { ComponentRegistry } from '../../../../dynamic-form/component-registry';
import { DynamicFormFactory } from '../../../../dynamic-form/dynamic-form.factory';
import { BuilderField, optionsFor } from './builder.models';

/**
 * One field on the canvas: the real component, drawn by the real registry, wrapped
 * in the chrome an editor needs.
 *
 * Drawing the actual component rather than a grey rectangle is the whole reason to
 * build this instead of a list editor. An admin sees a dropdown with its real
 * options, a date field with a real picker, a required marker where the asterisk
 * will actually be — so "preview" is not a separate mode they have to remember to
 * switch into.
 *
 * The control is a throwaway. Nothing it holds is ever read: it exists because the
 * field components need somewhere to write, and the canvas is a picture of a form,
 * not a form.
 */
@Component({
  selector: 'app-builder-field-card',
  imports: [NgComponentOutlet, CdkDragHandle, MatIconModule, MatMenuModule, MatTooltipModule],
  template: `
    <div
      class="card"
      [class.card--selected]="selected"
      [class.card--hidden]="field.isHidden"
      [class.card--invalid]="errors.length > 0"
      [attr.data-field-card]="field.fieldName"
      (click)="select.emit()"
      (keydown.enter)="select.emit()"
      tabindex="0"
      role="button"
    >
      <div class="card__bar">
        <mat-icon class="card__grip" cdkDragHandle>drag_indicator</mat-icon>

        <span class="card__type">
          <mat-icon>{{ icon() }}</mat-icon>
          {{ typeName() }}
        </span>

        <code class="card__name">{{ field.fieldName }}</code>

        <span class="card__spacer"></span>

        @if (field.isHidden) {
          <mat-icon class="card__flag" matTooltip="Hidden from the person filling it in">
            visibility_off
          </mat-icon>
        }
        @if (field.isReadOnly) {
          <mat-icon class="card__flag" matTooltip="Read-only">lock</mat-icon>
        }

        <button
          type="button"
          class="card__menu"
          [matMenuTriggerFor]="menu"
          (click)="$event.stopPropagation()"
          aria-label="Field actions"
        >
          <mat-icon>more_vert</mat-icon>
        </button>

        <mat-menu #menu="matMenu">
          <button mat-menu-item type="button" (click)="duplicate.emit()">
            <mat-icon>content_copy</mat-icon>
            Duplicate
          </button>
          <button mat-menu-item type="button" (click)="remove.emit()">
            <mat-icon>delete</mat-icon>
            Delete
          </button>
        </mat-menu>
      </div>

      <div class="card__body">
        <ng-container
          [ngComponentOutlet]="component()"
          [ngComponentOutletInputs]="inputs()"
        />
      </div>

      @if (errors.length > 0) {
        <ul class="card__errors">
          @for (error of errors; track error) {
            <li>{{ error }}</li>
          }
        </ul>
      }
    </div>
  `,
  styles: [
    `
      .card {
        border: 1px solid var(--mat-sys-outline-variant, rgba(128, 128, 128, 0.3));
        border-radius: 10px;
        background: var(--mat-sys-surface, transparent);
        cursor: pointer;
        transition: border-color 120ms ease, box-shadow 120ms ease;
      }

      .card:hover {
        border-color: var(--mat-sys-primary, #3f51b5);
      }

      .card--selected {
        border-color: var(--mat-sys-primary, #3f51b5);
        box-shadow: 0 0 0 1px var(--mat-sys-primary, #3f51b5);
      }

      .card--invalid {
        border-color: var(--mat-sys-error, #b3261e);
        box-shadow: 0 0 0 1px var(--mat-sys-error, #b3261e);
      }

      .card--hidden .card__body {
        opacity: 0.5;
      }

      .card__bar {
        display: flex;
        align-items: center;
        gap: 8px;
        padding: 4px 6px 4px 4px;
        border-bottom: 1px solid var(--mat-sys-outline-variant, rgba(128, 128, 128, 0.2));
        font-size: 11px;
      }

      .card__grip {
        cursor: grab;
        opacity: 0.45;
        font-size: 18px;
        width: 18px;
        height: 18px;
      }

      .card__type {
        display: inline-flex;
        align-items: center;
        gap: 4px;
        opacity: 0.75;
        white-space: nowrap;
      }

      .card__type mat-icon {
        font-size: 15px;
        width: 15px;
        height: 15px;
      }

      .card__name {
        font-size: 11px;
        opacity: 0.55;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
      }

      .card__spacer {
        flex: 1;
      }

      .card__flag {
        font-size: 15px;
        width: 15px;
        height: 15px;
        opacity: 0.6;
      }

      .card__menu {
        display: inline-flex;
        border: 0;
        background: none;
        color: inherit;
        cursor: pointer;
        padding: 2px;
        border-radius: 4px;
      }

      .card__menu mat-icon {
        font-size: 17px;
        width: 17px;
        height: 17px;
      }

      .card__body {
        padding: 10px 10px 0;
      }

      /* The throwaway control must not look like something to fill in. */
      .card__body ::ng-deep .mat-mdc-form-field {
        width: 100%;
        pointer-events: none;
      }

      .card__errors {
        margin: 0;
        padding: 6px 12px 8px 28px;
        font-size: 11.5px;
        color: var(--mat-sys-error, #b3261e);
      }
    `,
  ],
})
export class BuilderFieldCardComponent {
  private readonly registry = inject(ComponentRegistry);
  private readonly factory = inject(DynamicFormFactory);

  private readonly fieldState = signal<BuilderField | null>(null);
  private readonly optionState = signal<Record<string, FieldOption[]>>({});

  @Input({ required: true })
  set field(value: BuilderField) {
    this.fieldState.set(value);
  }

  get field(): BuilderField {
    return this.fieldState()!;
  }

  @Input({ required: true })
  set masterOptions(value: Record<string, FieldOption[]>) {
    this.optionState.set(value);
  }

  @Input() selected = false;

  /** Server errors that pointed at this field's path on the last save. */
  @Input() errors: string[] = [];

  @Output() readonly select = new EventEmitter<void>();
  @Output() readonly duplicate = new EventEmitter<void>();
  @Output() readonly remove = new EventEmitter<void>();

  protected readonly icon = computed(
    () => this.registry.describe(this.fieldState()!.componentType)?.icon ?? 'help_outline',
  );

  protected readonly typeName = computed(
    () =>
      this.registry.describe(this.fieldState()!.componentType)?.displayName ??
      this.fieldState()!.componentType,
  );

  protected readonly component = computed(() =>
    this.registry.resolve(this.fieldState()!.componentType),
  );

  /**
   * The definition and control the real field component expects, derived from the
   * draft.
   *
   * Both are rebuilt whenever the field changes, deliberately: a card that kept its
   * control would keep a stale required marker after the flag was switched off, and
   * a stale default after the default was edited.
   *
   * The control comes from DynamicFormFactory.build() over a one-field contract
   * rather than being hand-made here. That is what makes the canvas show the same
   * default, the same coercion and the same validators an employee will get — not
   * an approximation of them maintained in a second place.
   */
  protected readonly inputs = computed<Record<string, unknown>>(() => {
    const field = this.fieldState()!;

    const definition: FormFieldDefinition = {
      id: field.uid,
      componentType: field.componentType,
      fieldName: field.fieldName,
      label: field.label,
      placeholder: field.placeholder ?? null,
      helpText: field.helpText ?? null,
      defaultValue: field.defaultValue ?? null,
      isRequired: field.isRequired,
      isReadOnly: field.isReadOnly,

      // Hidden fields ARE drawn on the canvas — dimmed, with an icon. An admin has
      // to be able to select a field to un-hide it, and a field they cannot see is
      // a field they cannot fix.
      isHidden: false,
      columnSpan: field.columnSpan,
      displayOrder: 0,
      masterCode: field.masterCode ?? null,
      options: optionsFor(field, this.optionState()),
      validation: field.validation,
      formula: field.formula ?? null,
      isCalculated: !!field.formula,
      table: field.table,

      // Columns carry their resolved options too, so a master-backed column shows
      // real values on the canvas exactly as a top-level dropdown does.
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
        isHidden: false,
        columnSpan: column.columnSpan,
        displayOrder: 0,
        masterCode: column.masterCode ?? null,
        options: optionsFor(column, this.optionState()),
        validation: column.validation,
        formula: column.formula ?? null,
        isCalculated: !!column.formula,
        table: column.table,
        columns: [],
      })),
    };

    const group = this.factory.build(singleFieldContract(definition));

    // A half-typed field name leaves the group without that key. Fall back rather
    // than hand ngComponentOutlet a null control and break the card.
    const control =
      (group.get(definition.fieldName) as FormControl | null) ??
      new FormControl({ value: null, disabled: definition.isReadOnly });

    return { field: definition, control };
  });
}

/**
 * Wraps one field in the smallest contract the factory will accept, so the card can
 * reuse the real form-building path instead of a parallel imitation of it.
 */
function singleFieldContract(field: FormFieldDefinition): FormDefinitionContract {
  return {
    id: '',
    moduleId: '',
    moduleCode: '',
    moduleName: '',
    code: '',
    name: '',
    description: null,
    instructions: null,
    status: 'draft',
    isActive: true,
    canEditStructure: true,
    canAcceptSubmissions: false,
    fieldCount: 1,

    // No rules on a single-field preview: a card shows the field as DESIGNED, and
    // a rule that hid it would leave the admin editing something they cannot see.
    rules: [],
    sections: [
      {
        id: '',
        code: 'PREVIEW',
        title: '',
        description: null,
        displayOrder: 0,
        isCollapsible: false,
        isCollapsedByDefault: false,
        rows: [{ id: '', displayOrder: 0, fields: [field] }],
      },
    ],
  };
}
