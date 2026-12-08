import { NgComponentOutlet, NgTemplateOutlet } from '@angular/common';
import {
  Component,
  DoCheck,
  Input,
  OnChanges,
  OnDestroy,
  SimpleChanges,
  inject,
  signal,
} from '@angular/core';
import {
  AbstractControl,
  FormGroup,
  ReactiveFormsModule,
  TouchedChangeEvent,
} from '@angular/forms';
import { MatDividerModule } from '@angular/material/divider';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatIconModule } from '@angular/material/icon';
import { MatTabsModule } from '@angular/material/tabs';
import { Subscription } from 'rxjs';
import {
  FormDefinitionContract,
  FormFieldDefinition,
  FormSectionDefinition,
} from '../core/models/form-structure.models';
import { ComponentRegistry } from './component-registry';
import { FieldState } from './rule-engine';

/**
 * Draws a form from its definition. This is the component the whole product exists
 * to make possible.
 *
 * It contains no knowledge of any business module, no switch on field type, and no
 * special case for anything. Sections, rows and fields come from the database; each
 * field is handed to whatever component the registry returns for its type.
 *
 * THE SAME COMPONENT serves the admin's preview and the end user filling the form
 * in. That is not a convenience — it is the only way to guarantee that what an
 * admin previews is exactly what an employee will see.
 */
@Component({
  selector: 'app-dynamic-form-renderer',
  imports: [
    NgComponentOutlet,
    NgTemplateOutlet,
    ReactiveFormsModule,
    MatExpansionModule,
    MatDividerModule,
    MatIconModule,
    MatTabsModule,
  ],
  templateUrl: './dynamic-form-renderer.component.html',
  styleUrl: './dynamic-form-renderer.component.scss',
})
export class DynamicFormRendererComponent implements OnChanges, DoCheck, OnDestroy {
  private readonly registry = inject(ComponentRegistry);

  @Input({ required: true }) definition!: FormDefinitionContract;
  @Input({ required: true }) form!: FormGroup;

  /** Shows the form's own title and instructions. Off inside the builder. */
  @Input() showHeader = true;

  /**
   * What the Phase 6 rules have made of each field. Optional: a form with no rules
   * passes nothing and every field falls back to its designed state, which is
   * exactly how phases 3 to 5 behaved.
   */
  @Input() fieldStates: Record<string, FieldState> | null = null;

  @Input() hiddenSections: Set<string> | null = null;

  protected resolve(field: FormFieldDefinition) {
    return this.registry.resolve(field.componentType);
  }

  /**
   * Inputs handed to the field component. Every field gets exactly two things:
   * its own definition and its own control.
   */
  protected inputsFor(field: FormFieldDefinition): Record<string, unknown> {
    return {
      // The EFFECTIVE field, not the designed one. A rule that makes a field
      // required has to move the asterisk too — the field components read
      // isRequired to draw it, and passing the designed value would enforce the
      // rule in validation while showing the opposite on screen.
      field: this.effective(field),

      // AbstractControl rather than FormControl: a table's control is a FormArray.
      // The component on the other end declares the type it actually wants, so the
      // renderer does not need to know which it handed over.
      control: this.form.get(field.fieldName) as AbstractControl,
    };
  }

  /**
   * The field as the rules have made it. Returns the original object untouched
   * when nothing changed, so a form with no rules allocates nothing per render.
   */
  private effective(field: FormFieldDefinition): FormFieldDefinition {
    const state = this.fieldStates?.[field.fieldName];

    if (!state || (state.isRequired === field.isRequired && state.isReadOnly === field.isReadOnly)) {
      return field;
    }

    return { ...field, isRequired: state.isRequired, isReadOnly: state.isReadOnly };
  }

  /**
   * A field with no control means the definition and the form group disagree —
   * possible while the builder is mid-edit. Skip it rather than throwing.
   */
  protected hasControl(field: FormFieldDefinition): boolean {
    return !!this.form.get(field.fieldName);
  }

  protected visibleFields(fields: FormFieldDefinition[]): FormFieldDefinition[] {
    return fields.filter((field) => this.isFieldVisible(field) && this.hasControl(field));
  }

  /**
   * A rule's answer wins over the designed state, in both directions — it can show
   * a field designed hidden, and hide one designed visible.
   */
  private isFieldVisible(field: FormFieldDefinition): boolean {
    const state = this.fieldStates?.[field.fieldName];
    return state ? state.isVisible : !field.isHidden;
  }

  /**
   * A section with nothing visible in it is not drawn at all. Once Phase 5 rules
   * can hide fields, this is what stops an empty heading being left behind.
   */
  protected isSectionVisible(section: FormSectionDefinition): boolean {
    // A rule hiding the section wins outright, even over a field inside it that a
    // later rule showed — otherwise "hide the accident section" would leave one
    // stray field floating with no heading above it.
    if (this.hiddenSections?.has(section.code)) {
      return false;
    }

    return section.rows.some((row) => this.visibleFields(row.fields).length > 0);
  }

  protected sortedSections(): FormSectionDefinition[] {
    return [...this.definition.sections].sort((a, b) => a.displayOrder - b.displayOrder);
  }

  // ------------------------------------------------------------ Phase 9: tabs
  //
  // The same sections, rows, fields and rules — only drawn as tabs. The form
  // group is untouched by the choice, so a submission is identical either way.
  //
  // The one thing tabs make harder is finding a mistake: the field that needs
  // attention may be on a tab you are not looking at. So every tab label carries
  // a count of its fields that need attention, and a submit attempt that finds
  // problems — ours or the server's — moves you to the first tab that has one,
  // unless the tab you are on has one too.

  protected readonly selectedTab = signal(0);

  private formEvents?: Subscription;
  private jumpPending = false;
  private lastErrorTotal = 0;

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['form']) {
      this.formEvents?.unsubscribe();

      // markAllAsTouched() on the whole form is what a submit attempt does, and it
      // is the one touched-event whose source is the form itself rather than a field
      // somebody tabbed out of.
      this.formEvents = this.form?.events.subscribe((event) => {
        if (event instanceof TouchedChangeEvent && event.touched && event.source === this.form) {
          this.jumpPending = true;
        }
      });
    }
  }

  ngDoCheck(): void {
    if (!this.definition?.showSectionsAsTabs || !this.form) {
      return;
    }

    const sections = this.visibleSections();
    const counts = sections.map((section) => this.errorCount(section));
    const total = counts.reduce((sum, count) => sum + count, 0);

    // Errors appearing from nothing is a submit attempt the server answered —
    // the client-side check had passed, so no touched-event announced it.
    const appeared = this.lastErrorTotal === 0 && total > 0;
    this.lastErrorTotal = total;

    if (!this.jumpPending && !appeared) {
      return;
    }

    this.jumpPending = false;

    const current = Math.min(this.selectedTab(), sections.length - 1);

    if (current >= 0 && counts[current] > 0) {
      return;
    }

    const first = counts.findIndex((count) => count > 0);

    if (first >= 0) {
      this.selectedTab.set(first);
    }
  }

  ngOnDestroy(): void {
    this.formEvents?.unsubscribe();
  }

  protected visibleSections(): FormSectionDefinition[] {
    return this.sortedSections().filter((section) => this.isSectionVisible(section));
  }

  /**
   * Fields on this tab that need attention: invalid, and either touched or edited.
   * Untouched fields do not count, so a fresh form does not open covered in red.
   * A table counts once, however many of its rows are wrong.
   */
  protected errorCount(section: FormSectionDefinition): number {
    let count = 0;

    for (const row of section.rows) {
      for (const field of this.visibleFields(row.fields)) {
        const control = this.form.get(field.fieldName);

        if (control && control.invalid && (control.touched || control.dirty)) {
          count++;
        }
      }
    }

    return count;
  }
}
