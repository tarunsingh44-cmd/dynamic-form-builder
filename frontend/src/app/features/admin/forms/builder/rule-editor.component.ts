import { Component, computed, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatTooltipModule } from '@angular/material/tooltip';
import { normaliseCode } from '../../../../core/forms/code-rules';
import {
  ACTION_LABELS,
  CONDITION_OPERATORS,
  ConditionOperator,
  OPERATOR_LABELS,
  RULE_ACTIONS,
  RuleActionKind,
  RuleTargetKind,
  actionAppliesToSection,
  operatorNeedsValue,
  operatorNeedsValues,
} from '../../../../core/forms/rules';
import { BuilderStore } from './builder.store';

/**
 * The rules pane: a list on the left of what exists, an editor for the selected
 * one.
 *
 * Every picker is driven by the DRAFT rather than by anything typed here — the
 * fields a condition can test are the fields currently on the canvas, and the
 * sections an action can show are the sections currently on it. An admin cannot
 * write a rule that points at nothing, which is most of what made rules hard to
 * get right in the legacy application.
 */
@Component({
  selector: 'app-rule-editor',
  imports: [
    FormsModule,
    MatButtonModule,
    MatDividerModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatTooltipModule,
  ],
  templateUrl: './rule-editor.component.html',
  styleUrl: './rule-editor.component.scss',
})
export class RuleEditorComponent {
  protected readonly store = inject(BuilderStore);

  protected readonly operators = CONDITION_OPERATORS;
  protected readonly actions = RULE_ACTIONS;
  protected readonly operatorLabels = OPERATOR_LABELS;
  protected readonly actionLabels = ACTION_LABELS;

  protected readonly rule = this.store.selectedRule;

  protected readonly conditions = computed(() => {
    const rule = this.rule();
    return rule ? this.store.conditionList(rule) : [];
  });

  /** "all" = every test must hold; "any" = at least one. */
  protected readonly match = computed(() => {
    const rule = this.rule();
    return rule ? this.store.conditionMatch(rule) : 'all';
  });

  protected readonly fields = this.store.targetableFields;
  protected readonly sections = this.store.targetableSections;

  protected needsValue(op: ConditionOperator): boolean {
    return operatorNeedsValue(op);
  }

  protected needsValues(op: ConditionOperator): boolean {
    return operatorNeedsValues(op);
  }

  /** A section can only be shown or hidden, so the picker offers only those. */
  protected actionsFor(kind: RuleTargetKind): readonly RuleActionKind[] {
    return kind === 'section' ? this.actions.filter(actionAppliesToSection) : this.actions;
  }

  protected onCodeChanged(uid: string, raw: string): void {
    this.store.updateRule(uid, { code: normaliseCode(raw) });
  }

  /**
   * Switching a target between a field and a section clears the target, because
   * a field name is never a section code and leaving the old one would save a rule
   * that points at nothing.
   */
  protected onKindChanged(uid: string, index: number, kind: RuleTargetKind): void {
    const rule = this.rule();
    const current = rule?.actions[index];

    this.store.updateAction(uid, index, {
      kind,
      target: '',
      action:
        kind === 'section' && current && !actionAppliesToSection(current.action)
          ? 'show'
          : (current?.action ?? 'show'),
    });
  }

  /** Values for isOneOf, typed as a comma-separated list. */
  protected valuesText(values: string[] | undefined): string {
    return (values ?? []).join(', ');
  }

  protected onValuesChanged(uid: string, index: number, raw: string): void {
    this.store.updateCondition(uid, index, {
      values: raw
        .split(',')
        .map((value) => value.trim())
        .filter((value) => value.length > 0),
    });
  }

  /**
   * A one-line summary for the list, so an admin can find the rule they mean
   * without opening each one.
   */
  protected summarise(uid: string): string {
    const rule = this.store.rules().find((r) => r.uid === uid);

    if (!rule) {
      return '';
    }

    const list = this.store.conditionList(rule);
    const first = list[0]?.condition;
    const count = list.length;

    const when = first?.field
      ? `${first.field} ${this.operatorLabels[first.operator]}${
          this.needsValue(first.operator) ? ` ${first.value ?? ''}` : ''
        }`
      : 'nothing yet';

    const extra = count > 1
      ? ` ${this.store.conditionMatch(rule) === 'any' ? 'or' : 'and'} ${count - 1} more`
      : '';
    const then = rule.actions.length === 1
      ? `${this.actionLabels[rule.actions[0].action]} ${rule.actions[0].target || '…'}`
      : `${rule.actions.length} actions`;

    return `${when}${extra} → ${then}`;
  }
}
