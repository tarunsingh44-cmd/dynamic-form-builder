import { CdkDragDrop, DragDropModule, moveItemInArray } from '@angular/cdk/drag-drop';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiError } from '../../../core/models/api.models';
import {
  CONDITION_OPERATORS,
  ConditionGroup,
  ConditionOperator,
  OPERATOR_LABELS,
  operatorNeedsValue,
  operatorNeedsValues,
} from '../../../core/forms/rules';
import { FormDefinitionContract, FormFieldDefinition } from '../../../core/models/form-structure.models';
import {
  APPROVER_KINDS,
  APPROVER_KIND_HINTS,
  APPROVER_KIND_LABELS,
  ApproverKind,
  ApproverOption,
  SaveWorkflowStepRequest,
  WorkflowDefinition,
} from '../../../core/models/workflow.models';
import { FormDefinitionService } from '../../../core/services/configuration.services';
import { WorkflowService } from '../../../core/services/workflow.service';
import { NotificationService } from '../../../core/ui/notification.service';

/** One condition line as the editor holds it — always field/operator/value. */
interface StepConditionDraft {
  field: string;
  operator: ConditionOperator;
  value: string;
  values: string;
}

/** A step being edited. `uid` is local only; it never reaches the server. */
interface StepDraft {
  uid: string;
  name: string;
  instructions: string;
  approverKind: ApproverKind;
  approverRoleId: string | null;
  approverUserId: string | null;
  approverFieldName: string | null;
  slaDays: number | null;
  allowSelfApproval: boolean;
  conditions: StepConditionDraft[];
}

let uidSeed = 0;

/**
 * The approval route designer — the workflow half of what the form builder does
 * for fields.
 *
 * Three deliberate decisions show up all over this file:
 *
 *  - The order on screen IS the order at runtime. Sequence numbers are assigned
 *    from the list position on save, so an admin drags a step and never types a
 *    number. The server still stores sequence, which is what lets parallel steps
 *    arrive later without migrating anything.
 *
 *  - The field picker for a condition is built from the FORM's definition, table
 *    columns included. An admin cannot write a condition against a field that does
 *    not exist, which is the failure mode that makes a step silently never apply.
 *
 *  - Roles and people are fetched from the server. There is no role list in this
 *    codebase, so "Plant Head" created this morning is routable this afternoon.
 *
 * Validation errors come back keyed by path — steps[1].approverRoleId — and are
 * shown on the step they belong to. The browser validates nothing the server does
 * not validate again.
 */
@Component({
  selector: 'app-workflow-steps-page',
  imports: [
    FormsModule,
    RouterLink,
    DragDropModule,
    MatCardModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatCheckboxModule,
    MatDividerModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './workflow-steps.page.html',
  styleUrl: './workflow-steps.page.scss',
})
export class WorkflowStepsPage {
  private readonly route = inject(ActivatedRoute);
  private readonly workflows = inject(WorkflowService);
  private readonly forms = inject(FormDefinitionService);
  private readonly notifications = inject(NotificationService);

  protected readonly workflow = signal<WorkflowDefinition | null>(null);
  protected readonly definition = signal<FormDefinitionContract | null>(null);

  protected readonly steps = signal<StepDraft[]>([]);
  protected readonly selected = signal<string | null>(null);

  protected readonly roles = signal<ApproverOption[]>([]);
  protected readonly users = signal<ApproverOption[]>([]);

  protected readonly loading = signal(true);
  protected readonly loadFailed = signal(false);
  protected readonly saving = signal(false);
  protected readonly dirty = signal(false);

  /** Server validation, keyed by the path the API sent. */
  protected readonly errors = signal<Record<string, string[]>>({});
  protected readonly generalErrors = signal<string[]>([]);

  protected readonly approverKinds = APPROVER_KINDS;
  protected readonly approverKindLabels = APPROVER_KIND_LABELS;
  protected readonly approverKindHints = APPROVER_KIND_HINTS;
  protected readonly operators = CONDITION_OPERATORS;
  protected readonly operatorLabels = OPERATOR_LABELS;

  protected readonly step = computed(() => {
    const uid = this.selected();
    return this.steps().find((candidate) => candidate.uid === uid) ?? null;
  });

  protected readonly stepIndex = computed(() => {
    const uid = this.selected();
    return this.steps().findIndex((candidate) => candidate.uid === uid);
  });

  /**
   * Every field a condition may test, table columns included — the same set the
   * server's validator builds from the same definition.
   */
  protected readonly conditionFields = computed<{ name: string; label: string }[]>(() => {
    const contract = this.definition();

    if (!contract) {
      return [];
    }

    const out: { name: string; label: string }[] = [];

    for (const section of contract.sections) {
      for (const row of section.rows) {
        for (const field of row.fields) {
          out.push({ name: field.fieldName, label: `${section.title} · ${field.label}` });

          for (const column of field.columns ?? []) {
            out.push({
              name: column.fieldName,
              label: `${field.label} · ${column.label}`,
            });
          }
        }
      }
    }

    return out;
  });

  /**
   * Phase 10 — the person fields OUTSIDE tables: what a "person chosen on the form"
   * step may route to. A column names a person per row, so it cannot say who.
   */
  protected readonly personFields = computed<{ name: string; label: string }[]>(() =>
    (this.definition()?.sections ?? []).flatMap((section) =>
      section.rows.flatMap((row) =>
        row.fields
          .filter((field) => field.componentType === 'user')
          .map((field) => ({ name: field.fieldName, label: `${section.title} · ${field.label}` })),
      ),
    ),
  );

  /** Read-only once published, so the toolbar and the panes agree with the server. */
  protected readonly editable = computed(() => this.workflow()?.canEditSteps ?? false);

  constructor() {
    this.route.paramMap.subscribe((params) => {
      const id = params.get('workflowId');

      if (!id) {
        this.loadFailed.set(true);
        this.loading.set(false);
        return;
      }

      this.load(id);
    });
  }

  private load(id: string): void {
    this.loading.set(true);
    this.loadFailed.set(false);

    this.workflows.get(id).subscribe({
      next: (workflow) => {
        this.workflow.set(workflow);
        this.steps.set(workflow.steps.map((step) => this.toDraft(step)));
        this.selected.set(this.steps()[0]?.uid ?? null);
        this.dirty.set(false);
        this.loading.set(false);

        // The form's fields, for the condition picker.
        this.forms.getDefinition(workflow.formId).subscribe({
          next: (contract) => this.definition.set(contract),
          error: () => this.definition.set(null),
        });
      },
      error: () => {
        this.loadFailed.set(true);
        this.loading.set(false);
      },
    });

    this.workflows.roleOptions().subscribe({
      next: (options) => this.roles.set(options),
      error: () => this.roles.set([]),
    });

    this.workflows.userOptions(null).subscribe({
      next: (options) => this.users.set(options),
      error: () => this.users.set([]),
    });
  }

  private toDraft(step: WorkflowDefinition['steps'][number]): StepDraft {
    return {
      uid: `s${++uidSeed}`,
      name: step.name,
      instructions: step.instructions ?? '',
      approverKind: step.approverKind,
      approverRoleId: step.approverRoleId ?? null,
      approverUserId: step.approverUserId ?? null,
      approverFieldName: step.approverFieldName ?? null,
      slaDays: step.slaDays ?? null,
      allowSelfApproval: step.allowSelfApproval,
      conditions: this.readConditions(step.condition),
    };
  }

  /**
   * Flattens the stored ConditionGroup into the lines the editor shows.
   *
   * The editor offers one level — a list of tests that must ALL hold — because
   * that is what an approval route needs and a nested tree editor is where the form
   * builder's rules pane spent most of its complexity. The stored shape is the full
   * Phase 6 group either way, so a deeper condition written through the API still
   * evaluates correctly; it simply shows here as the lines it contains.
   */
  private readConditions(group?: ConditionGroup | null): StepConditionDraft[] {
    if (!group) {
      return [];
    }

    const out: StepConditionDraft[] = [];

    const walk = (node: ConditionGroup): void => {
      if (node.condition) {
        out.push({
          field: node.condition.field,
          operator: node.condition.operator,
          value: node.condition.value ?? '',
          values: (node.condition.values ?? []).join(', '),
        });
      }

      (node.all ?? []).forEach(walk);
      (node.any ?? []).forEach(walk);
    };

    walk(group);
    return out;
  }

  private toConditionGroup(step: StepDraft): ConditionGroup | null {
    const usable = step.conditions.filter((line) => line.field.trim().length > 0);

    if (usable.length === 0) {
      return null;
    }

    return {
      all: usable.map((line) => ({
        condition: {
          field: line.field,
          operator: line.operator,
          value: operatorNeedsValue(line.operator) ? line.value : null,
          values: operatorNeedsValues(line.operator)
            ? line.values
                .split(',')
                .map((value) => value.trim())
                .filter((value) => value.length > 0)
            : [],
        },
      })),
    };
  }

  // ----------------------------------------------------------------- editing

  protected addStep(): void {
    const draft: StepDraft = {
      uid: `s${++uidSeed}`,
      name: `Step ${this.steps().length + 1}`,
      instructions: '',
      approverKind: 'role',
      approverRoleId: null,
      approverUserId: null,
      approverFieldName: null,
      slaDays: 2,
      allowSelfApproval: false,
      conditions: [],
    };

    this.steps.update((steps) => [...steps, draft]);
    this.selected.set(draft.uid);
    this.dirty.set(true);
  }

  protected removeStep(uid: string, event?: Event): void {
    event?.stopPropagation();

    this.steps.update((steps) => steps.filter((step) => step.uid !== uid));

    if (this.selected() === uid) {
      this.selected.set(this.steps()[0]?.uid ?? null);
    }

    // The server's messages are keyed by position (steps[1].approverRoleId), so
    // once the positions change they would point at the wrong step.
    this.errors.set({});
    this.dirty.set(true);
  }

  protected onDrop(event: CdkDragDrop<StepDraft[]>): void {
    this.steps.update((steps) => {
      const copy = [...steps];
      moveItemInArray(copy, event.previousIndex, event.currentIndex);
      return copy;
    });

    // Positions changed, so position-keyed messages would now be on the wrong step.
    this.errors.set({});
    this.dirty.set(true);
  }

  protected patch(uid: string, changes: Partial<StepDraft>): void {
    this.steps.update((steps) =>
      steps.map((step) => (step.uid === uid ? { ...step, ...changes } : step)),
    );

    this.dirty.set(true);
  }

  /**
   * Switching who approves clears the other side of the choice.
   *
   * Leaving a stale role id behind on a step that now names a person is exactly
   * what the server refuses ("this step approves by person, so it cannot also name
   * a role"), and the admin would have no way of seeing why.
   */
  protected onKindChanged(uid: string, kind: ApproverKind): void {
    this.patch(uid, {
      approverKind: kind,
      approverRoleId: kind === 'role' ? (this.step()?.approverRoleId ?? null) : null,
      approverUserId: kind === 'user' ? (this.step()?.approverUserId ?? null) : null,
      approverFieldName:
        kind === 'fieldUser'
          ? (this.step()?.approverFieldName ??
            (this.personFields().length === 1 ? this.personFields()[0].name : null))
          : null,
    });
  }

  protected addCondition(uid: string): void {
    const step = this.steps().find((candidate) => candidate.uid === uid);

    if (!step) {
      return;
    }

    this.patch(uid, {
      conditions: [
        ...step.conditions,
        { field: '', operator: 'equals', value: '', values: '' },
      ],
    });
  }

  protected patchCondition(
    uid: string,
    index: number,
    changes: Partial<StepConditionDraft>,
  ): void {
    const step = this.steps().find((candidate) => candidate.uid === uid);

    if (!step) {
      return;
    }

    this.patch(uid, {
      conditions: step.conditions.map((line, i) => (i === index ? { ...line, ...changes } : line)),
    });
  }

  protected removeCondition(uid: string, index: number): void {
    const step = this.steps().find((candidate) => candidate.uid === uid);

    if (!step) {
      return;
    }

    this.patch(uid, { conditions: step.conditions.filter((_, i) => i !== index) });
  }

  protected needsValue(operator: ConditionOperator): boolean {
    return operatorNeedsValue(operator);
  }

  protected needsValues(operator: ConditionOperator): boolean {
    return operatorNeedsValues(operator);
  }

  // ------------------------------------------------------------------ saving

  protected save(): void {
    const workflow = this.workflow();

    if (!workflow || this.saving()) {
      return;
    }

    this.saving.set(true);
    this.errors.set({});
    this.generalErrors.set([]);

    const payload: SaveWorkflowStepRequest[] = this.steps().map((step, index) => ({
      // Position on screen becomes position at runtime. Nobody types a number.
      sequence: index + 1,
      name: step.name,
      instructions: step.instructions || null,
      approverKind: step.approverKind,
      approverRoleId: step.approverKind === 'role' ? step.approverRoleId : null,
      approverUserId: step.approverKind === 'user' ? step.approverUserId : null,
      approverFieldName: step.approverKind === 'fieldUser' ? step.approverFieldName : null,
      slaDays: step.slaDays ?? null,
      allowSelfApproval: step.allowSelfApproval,
      condition: this.toConditionGroup(step),
    }));

    this.workflows.saveSteps(workflow.id, { steps: payload }).subscribe({
      next: (updated) => {
        this.saving.set(false);
        this.workflow.set(updated);
        this.steps.set(updated.steps.map((step) => this.toDraft(step)));
        this.selected.set(this.steps()[this.stepIndex()]?.uid ?? this.steps()[0]?.uid ?? null);
        this.dirty.set(false);
        this.notifications.success('Steps saved.');
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.showErrors(error);
      },
    });
  }

  protected publish(): void {
    const workflow = this.workflow();

    if (!workflow || this.saving()) {
      return;
    }

    this.saving.set(true);

    this.workflows.publish(workflow.id).subscribe({
      next: (updated) => {
        this.saving.set(false);
        this.workflow.set(updated);
        this.steps.set(updated.steps.map((step) => this.toDraft(step)));
        this.notifications.success(
          'Published. Submissions handed in from now on go through these steps.',
        );
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.showErrors(error);
      },
    });
  }

  protected revert(): void {
    const workflow = this.workflow();

    if (!workflow || this.saving()) {
      return;
    }

    this.saving.set(true);

    this.workflows.revertToDraft(workflow.id).subscribe({
      next: (updated) => {
        this.saving.set(false);
        this.workflow.set(updated);
        this.notifications.success('Back to draft. The steps are editable again.');
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.showErrors(error);
      },
    });
  }

  /**
   * Splits the API's path-keyed errors into per-step messages and everything else.
   *
   * The paths the server sends are steps[1].approverRoleId, so the index in the
   * key is the index in this list — which is why the list order and the payload
   * order must not diverge.
   */
  private showErrors(error: unknown): void {
    if (error instanceof ApiError && error.fieldErrors) {
      this.errors.set(error.fieldErrors);

      const general = Object.entries(error.fieldErrors)
        .filter(([key]) => !key.startsWith('steps['))
        .flatMap(([, messages]) => messages);

      this.generalErrors.set(general);

      // Jump to the first step the server complained about — otherwise an admin
      // with twelve steps sees a red banner and has to hunt.
      const firstStep = Object.keys(error.fieldErrors)
        .map((key) => /^steps\[(\d+)\]/.exec(key)?.[1])
        .filter((index): index is string => index !== undefined)
        .map(Number)
        .sort((a, b) => a - b)[0];

      if (firstStep !== undefined && this.steps()[firstStep]) {
        this.selected.set(this.steps()[firstStep].uid);
      }

      this.notifications.error(error.message || 'The steps could not be saved.');
      return;
    }

    this.notifications.error(
      error instanceof Error ? error.message : 'The steps could not be saved.',
    );
  }

  /** Messages the server attached to one property of one step. */
  protected errorsFor(index: number, property: string): string[] {
    const all = this.errors();
    const exact = all[`steps[${index}].${property}`];

    if (exact) {
      return exact;
    }

    // Condition errors arrive as steps[1].condition.all[0].field and friends.
    return Object.entries(all)
      .filter(([key]) => key.startsWith(`steps[${index}].${property}`))
      .flatMap(([, messages]) => messages);
  }

  protected stepHasError(index: number): boolean {
    return Object.keys(this.errors()).some((key) => key.startsWith(`steps[${index}]`));
  }

  // ------------------------------------------------------------------ display

  protected describe(step: StepDraft): string {
    const who =
      step.approverKind === 'role'
        ? (this.roles().find((role) => role.id === step.approverRoleId)?.name ?? 'a role')
        : step.approverKind === 'user'
          ? (this.users().find((user) => user.id === step.approverUserId)?.name ?? 'a person')
          : step.approverKind === 'fieldUser'
            ? `person in ${this.personFields().find((field) => field.name === step.approverFieldName)?.label.split(' · ').pop() ?? 'a field'}`
            : 'reporting manager';

    const when = step.conditions.length > 0 ? ` · when ${step.conditions.length} condition(s) hold` : '';
    const sla = step.slaDays ? ` · ${step.slaDays} day(s)` : '';

    return `${who}${sla}${when}`;
  }

  protected fieldLabel(name: string): string {
    return this.conditionFields().find((field) => field.name === name)?.label ?? name;
  }

  /** Purely to keep the template's type narrowing happy. */
  protected columnsOf(field: FormFieldDefinition): FormFieldDefinition[] {
    return field.columns ?? [];
  }
}
