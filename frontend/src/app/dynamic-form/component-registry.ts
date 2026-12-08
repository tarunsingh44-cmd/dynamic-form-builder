import { Injectable, Type } from '@angular/core';
import {
  ComponentType,
  FieldValidation,
} from '../core/models/form-structure.models';
import {
  DynamicCheckboxComponent,
  DynamicDateComponent,
  DynamicDropdownComponent,
  DynamicRadioComponent,
} from './fields/choice-fields.component';
import {
  DynamicDecimalComponent,
  DynamicNumberComponent,
} from './fields/number-fields.component';
import {
  DynamicTextareaComponent,
  DynamicTextboxComponent,
} from './fields/text-fields.component';
import { DynamicTableComponent } from './fields/table-field.component';
import { DynamicUserComponent } from './fields/user-field.component';
import { UnsupportedFieldComponent } from './fields/unsupported-field.component';

/**
 * How the palette groups the field types. Purely presentational — nothing branches
 * on it, and a new group appears simply by naming one.
 */
export type PaletteGroup = 'Text' | 'Numbers & dates' | 'Choices' | 'Structure';

export const PALETTE_GROUPS: readonly PaletteGroup[] = [
  'Text',
  'Numbers & dates',
  'Choices',
  'Structure',
] as const;

/**
 * Everything the engine knows about one field type, in one place.
 *
 * Phase 3 held only the component here. The builder needs three more things — what
 * to call the type, what icon to show, and what a freshly dropped field should look
 * like — and those belong in the SAME entry, not in a parallel list beside it. A
 * second list is a second thing to remember to update, and the first time someone
 * forgets, a new field type silently never appears in the palette.
 */
export interface ComponentDescriptor {
  type: ComponentType;

  /**
   * The component that draws this field, both in the canvas and for an end user.
   *
   * Typed loosely because a container field (the table) extends
   * DynamicContainerFieldBase rather than DynamicFieldBase. Both take the same two
   * inputs, so ngComponentOutlet cannot tell them apart and neither can the
   * renderer — but the two bases cannot share a type without widening the control
   * on all eight scalar components.
   */
  component: Type<unknown>;

  /** What the palette calls it. */
  displayName: string;

  /** Material icon ligature for the palette chip. */
  icon: string;

  /** One line in the palette tooltip: when to reach for this type. */
  hint: string;

  group: PaletteGroup;

  /** Where a newly dropped field starts. The properties panel takes over from here. */
  defaults: {
    label: string;
    columnSpan: number;
    validation: FieldValidation;
  };
}

/**
 * The map from a stored component type to everything the engine knows about it.
 *
 * This is the engine's extension point. Supporting a new field type — a table in
 * Phase 5, an attachment in Phase 7, a signature pad next year — means writing one
 * component and adding one entry here. The renderer does not change, the palette
 * does not change, no existing form changes, and no business module is touched.
 *
 * It is also the reason there is no DynamicFormRenderer switch statement: a big
 * switch would have to be edited for every new type, and would quietly grow
 * per-module special cases.
 */
@Injectable({ providedIn: 'root' })
export class ComponentRegistry {
  private readonly descriptors = new Map<ComponentType, ComponentDescriptor>(
    (
      [
        {
          type: 'textbox',
          component: DynamicTextboxComponent,
          displayName: 'Text box',
          icon: 'short_text',
          hint: 'A single line — a name, a number plate, a reference.',
          group: 'Text',
          defaults: { label: 'Text box', columnSpan: 6, validation: {} },
        },
        {
          type: 'textarea',
          component: DynamicTextareaComponent,
          displayName: 'Paragraph',
          icon: 'notes',
          hint: 'Several lines — remarks, observations, a description.',
          group: 'Text',
          defaults: { label: 'Paragraph', columnSpan: 12, validation: { maxLength: 500 } },
        },
        {
          type: 'number',
          component: DynamicNumberComponent,
          displayName: 'Whole number',
          icon: 'tag',
          hint: 'Counts and readings with no decimal part.',
          group: 'Numbers & dates',
          defaults: { label: 'Whole number', columnSpan: 4, validation: {} },
        },
        {
          type: 'decimal',
          component: DynamicDecimalComponent,
          displayName: 'Decimal',
          icon: 'pin',
          hint: 'Measurements — a temperature, a percentage, a weight.',
          group: 'Numbers & dates',
          defaults: { label: 'Decimal', columnSpan: 4, validation: { decimalPlaces: 2 } },
        },
        {
          type: 'date',
          component: DynamicDateComponent,
          displayName: 'Date',
          icon: 'event',
          hint: 'A calendar date, typed or picked.',
          group: 'Numbers & dates',
          defaults: { label: 'Date', columnSpan: 4, validation: {} },
        },
        {
          type: 'dropdown',
          component: DynamicDropdownComponent,
          displayName: 'Dropdown',
          icon: 'arrow_drop_down_circle',
          hint: 'One choice from a long list — usually a master list.',
          group: 'Choices',
          defaults: { label: 'Dropdown', columnSpan: 6, validation: {} },
        },
        {
          type: 'radio',
          component: DynamicRadioComponent,
          displayName: 'Radio buttons',
          icon: 'radio_button_checked',
          hint: 'One choice from a handful, all visible at once.',
          group: 'Choices',
          defaults: { label: 'Radio buttons', columnSpan: 6, validation: {} },
        },
        {
          type: 'checkbox',
          component: DynamicCheckboxComponent,
          displayName: 'Checkbox',
          icon: 'check_box',
          hint: 'A single yes/no — confirmed, present, acknowledged.',
          group: 'Choices',
          defaults: { label: 'Checkbox', columnSpan: 4, validation: {} },
        },
        {
          type: 'user',
          component: DynamicUserComponent,
          displayName: 'Person',
          icon: 'person',
          hint: 'Somebody in the organisation — the responsible person, the area owner. An approval step can go to them.',
          group: 'Choices',
          defaults: { label: 'Responsible person', columnSpan: 6, validation: {} },
        },
        {
          type: 'table',
          component: DynamicTableComponent,
          displayName: 'Table',
          icon: 'table_chart',
          hint: 'A repeating grid — line items, readings, a list of checks.',
          group: 'Structure',
          defaults: { label: 'Table', columnSpan: 12, validation: {} },
        },
      ] satisfies ComponentDescriptor[]
    ).map((descriptor) => [descriptor.type, descriptor]),
  );

  /**
   * Never throws. A definition naming a type this build does not know — an older
   * client against a newer server, say — renders a visible placeholder rather than
   * taking the whole form down.
   */
  resolve(type: ComponentType): Type<unknown> {
    return this.descriptors.get(type)?.component ?? UnsupportedFieldComponent;
  }

  supports(type: ComponentType): boolean {
    return this.descriptors.has(type);
  }

  describe(type: ComponentType): ComponentDescriptor | undefined {
    return this.descriptors.get(type);
  }

  /** Later phases register their own types through this. */
  register(descriptor: ComponentDescriptor): void {
    this.descriptors.set(descriptor.type, descriptor);
  }

  get registeredTypes(): ComponentType[] {
    return [...this.descriptors.keys()];
  }

  /** What the palette draws, in the order the groups are declared. */
  get palette(): ComponentDescriptor[] {
    return [...this.descriptors.values()].sort(
      (a, b) => PALETTE_GROUPS.indexOf(a.group) - PALETTE_GROUPS.indexOf(b.group),
    );
  }
}
