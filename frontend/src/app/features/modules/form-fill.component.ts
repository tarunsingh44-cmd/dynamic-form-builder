import { Component, computed, inject, signal } from '@angular/core';
import { FormGroup } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiError } from '../../core/models/api.models';
import { FormDefinitionContract } from '../../core/models/form-structure.models';
import { SubmissionDetail } from '../../core/models/submission.models';
import { FormDefinitionService, ModuleService } from '../../core/services/configuration.services';
import { SubmissionService } from '../../core/services/submission.service';
import { NotificationService } from '../../core/ui/notification.service';
import { DynamicFormFactory } from '../../dynamic-form/dynamic-form.factory';
import { DynamicFormRendererComponent } from '../../dynamic-form/dynamic-form-renderer.component';
import { FieldState, PreparedRules, RuleEngine } from '../../dynamic-form/rule-engine';
import {
  applyServerFieldErrors,
  clearServerFieldErrors,
} from '../../core/forms/server-errors';
import { ModuleFormTabsComponent } from './module-form-tabs.component';

/**
 * What an employee sees when they open a form, and where a draft is resumed.
 *
 * One component for every form in the product. It fetches a definition by module
 * and form code — or an existing submission by id — hands it to the SAME renderer
 * the admin preview uses, and gets out of the way. There is no
 * VehicleInspectionComponent and there never will be.
 *
 * Phase 7 gives its buttons somewhere to go: Save draft and Submit both post the
 * answers to /api/submissions, and the server has the final word on all of it.
 */
@Component({
  selector: 'app-form-fill',
  imports: [
    RouterLink,
    MatButtonModule,
    MatIconModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    DynamicFormRendererComponent,
    ModuleFormTabsComponent,
  ],
  templateUrl: './form-fill.component.html',
  styleUrl: './form-fill.component.scss',
})
export class FormFillComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly forms = inject(FormDefinitionService);
  private readonly submissions = inject(SubmissionService);
  private readonly factory = inject(DynamicFormFactory);
  private readonly rules = inject(RuleEngine);
  private readonly notifications = inject(NotificationService);
  private readonly modules = inject(ModuleService);

  protected readonly definition = signal<FormDefinitionContract | null>(null);
  protected readonly form = signal<FormGroup | null>(null);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly notFound = signal(false);
  protected readonly moduleSegment = signal('');

  /** Phase 11 — the form code in the URL, and whether we came in through a module. */
  protected readonly formCodeParam = signal('');
  protected readonly onModuleRoute = signal(false);

  /**
   * Phase 11 — the module whose forms are drawn as tabs above this one, or null.
   * Read from the navigation the sidebar already loaded; only when filling a new
   * form from its module, never while resuming a particular draft.
   */
  protected readonly tabModule = computed(() => {
    if (!this.onModuleRoute()) {
      return null;
    }

    const segment = this.moduleSegment().toLowerCase().replace(/_/g, '-');
    const module = this.modules.navigation().find((m) => m.routeSegment === segment);

    return module?.showFormsAsTabs && module.forms.length > 0 ? module : null;
  });

  /** Set once a draft exists on the server; null while the form is unsaved. */
  protected readonly submissionId = signal<string | null>(null);
  protected readonly reference = signal<string | null>(null);

  /** What the rules have made of each field right now. */
  protected readonly fieldStates = signal<Record<string, FieldState>>({});
  protected readonly hiddenSections = signal<Set<string>>(new Set());

  private prepared: PreparedRules | null = null;
  private subscription?: { unsubscribe: () => void };

  constructor() {
    this.route.paramMap.subscribe((params) => {
      const submissionId = params.get('submissionId');

      if (submissionId) {
        this.onModuleRoute.set(false);
        this.loadSubmission(submissionId);
        return;
      }

      const moduleCode = params.get('moduleCode');
      const formCode = params.get('formCode');

      this.moduleSegment.set(moduleCode ?? '');
      this.formCodeParam.set(formCode ?? '');
      this.onModuleRoute.set(true);

      if (!moduleCode || !formCode) {
        this.notFound.set(true);
        this.loading.set(false);
        return;
      }

      this.load(moduleCode, formCode);
    });
  }

  private load(moduleCode: string, formCode: string): void {
    this.loading.set(true);
    this.notFound.set(false);

    // Phase 11 — switching tabs reuses this component. A draft saved on the
    // previous form must not become the record the next form saves into.
    this.submissionId.set(null);
    this.reference.set(null);

    this.forms.getDefinitionByCode(moduleCode, formCode).subscribe({
      next: (contract) => {
        this.definition.set(contract);

        const group = this.factory.build(contract);
        this.form.set(group);
        this.attachRules(contract, group);

        this.loading.set(false);
      },
      error: () => {
        this.definition.set(null);
        this.form.set(null);
        this.notFound.set(true);
        this.loading.set(false);
      },
    });
  }

  /**
   * Resumes a draft.
   *
   * The definition comes from the submission rather than from the form code, for
   * the same reason the view page does it that way: the server decides which
   * structure this record belongs to, and the client renders what it is given.
   */
  private loadSubmission(id: string): void {
    this.loading.set(true);
    this.notFound.set(false);

    this.submissions.get(id).subscribe({
      next: (detail) => {
        if (!detail.canEdit) {
          // A submitted record is not editable. Sending them to the read-only view
          // is more useful than an error about a state they did not choose.
          void this.router.navigate(['/submissions', id], { replaceUrl: true });
          return;
        }

        this.applyDetail(detail);
        this.loading.set(false);
      },
      error: () => {
        this.notFound.set(true);
        this.loading.set(false);
      },
    });
  }

  private applyDetail(detail: SubmissionDetail): void {
    this.definition.set(detail.definition);
    this.submissionId.set(detail.id);
    this.reference.set(detail.referenceNumber || null);
    this.moduleSegment.set(detail.definition.moduleCode?.toLowerCase().replace(/_/g, '-') ?? '');

    const group = this.factory.build(detail.definition, detail.answers);
    this.form.set(group);
    this.attachRules(detail.definition, group);
  }

  /**
   * Parses the formulas once, then re-applies rules on every change.
   *
   * Parsing here rather than inside the change handler is deliberate: a formula
   * does not change while the form is open, and re-parsing on every keystroke
   * would make a long form feel heavy for no benefit.
   */
  private attachRules(contract: FormDefinitionContract, group: FormGroup): void {
    this.subscription?.unsubscribe();

    this.prepared = this.rules.prepare(contract);

    // First pass with clearHidden off: a field hidden on load has no answer to
    // lose, and this is where a saved draft arrives — wiping it before the person
    // has touched anything would be the worst possible bug.
    this.applyRules(group, false);

    this.subscription = group.valueChanges.subscribe(() => this.applyRules(group, true));
  }

  private applyRules(group: FormGroup, clearHidden: boolean): void {
    if (!this.prepared) {
      return;
    }

    const outcome = this.rules.apply(this.prepared, group, { clearHidden });

    this.fieldStates.set(outcome.fields);
    this.hiddenSections.set(outcome.hiddenSections);
  }

  /**
   * Saves without handing in.
   *
   * Deliberately does NOT run the browser's validation first: a draft is allowed
   * to be incomplete, and the server agrees — it skips required checks for a draft
   * too. Refusing to save a half-written incident report is how people end up not
   * reporting incidents.
   */
  protected saveDraft(): void {
    this.persist(false);
  }

  protected submit(): void {
    const group = this.form();

    if (!group) {
      return;
    }

    group.markAllAsTouched();

    if (group.invalid) {
      // Only visible fields are reported. A rule-hidden field cannot be invalid —
      // the engine strips its validators — but naming one would send someone
      // hunting for a field that is not on their screen.
      const states = this.fieldStates();

      // Named by the label the person sees, not the internal field name.
      const labels = new Map(
        (this.definition()?.sections ?? [])
          .flatMap((section) => section.rows.flatMap((row) => row.fields))
          .map((field) => [field.fieldName, field.label] as const),
      );

      const broken = Object.entries(group.controls)
        .filter(([name, control]) => control.invalid && states[name]?.isVisible !== false)
        .map(([name]) => labels.get(name) || name);

      this.notifications.error(
        `${broken.length} field${broken.length === 1 ? '' : 's'} need attention: ${broken.join(', ')}`,
      );
      return;
    }

    this.persist(true);
  }

  private persist(submit: boolean): void {
    const contract = this.definition();
    const group = this.form();

    if (!contract || !group || this.saving()) {
      return;
    }

    this.saving.set(true);

    // A field the person has since corrected must stop complaining about the last
    // attempt, or the form can look permanently broken after one failed save.
    clearServerFieldErrors(group);

    const answers = this.factory.toSubmissionValue(contract, group);
    const id = this.submissionId();

    const request$ = id
      ? this.submissions.save(id, { answers, submit })
      : this.submissions.create({ formId: contract.id, answers, submit });

    request$.subscribe({
      next: (detail) => {
        this.saving.set(false);
        this.submissionId.set(detail.id);
        this.reference.set(detail.referenceNumber || null);

        if (submit) {
          this.notifications.success(
            `Submitted as ${detail.referenceNumber}. It is now read-only.`,
          );
          void this.router.navigate(['/submissions', detail.id]);
          return;
        }

        // Saved: switching tabs now has nothing to warn about.
        group.markAsPristine();
        this.notifications.success('Draft saved. You can come back to it from My Submissions.');
      },
      error: (error: unknown) => {
        this.saving.set(false);

        if (error instanceof ApiError && error.fieldErrors) {
          // The server's messages go onto the matching controls, so they appear
          // under the offending field rather than in a snackbar the user has to
          // hold in their head while they scroll.
          const unmatched = applyServerFieldErrors(group, error.fieldErrors);

          this.notifications.error(
            unmatched.length > 0
              ? `${error.message} ${unmatched.join(' ')}`
              : error.message,
          );
          return;
        }

        this.notifications.error(
          error instanceof Error ? error.message : 'That could not be saved.',
        );
      },
    });
  }

  protected reset(): void {
    const contract = this.definition();

    if (contract) {
      const group = this.factory.build(contract);
      this.form.set(group);
      this.attachRules(contract, group);
    }
  }

  ngOnDestroy(): void {
    this.subscription?.unsubscribe();
  }
}
