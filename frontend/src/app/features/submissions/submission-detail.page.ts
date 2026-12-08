import { Component, inject, signal } from '@angular/core';
import { FormGroup } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  SUBMISSION_EVENT_META,
  SUBMISSION_STATUS_META,
  SubmissionAttachment,
  SubmissionDetail,
  SubmissionEvent,
  SubmissionStatus,
} from '../../core/models/submission.models';
import { SubmissionService } from '../../core/services/submission.service';
import { NotificationService } from '../../core/ui/notification.service';
import { DynamicFormFactory } from '../../dynamic-form/dynamic-form.factory';
import { DynamicFormRendererComponent } from '../../dynamic-form/dynamic-form-renderer.component';
import { FieldState } from '../../dynamic-form/rule-engine';
import { ApprovalPanelComponent } from '../approvals/approval-panel.component';

/**
 * A submitted record, read-only, with its files and its history.
 *
 * It renders through the SAME DynamicFormRenderer the person filled it in with —
 * and through the definition SNAPSHOT the server sends back, which is the structure
 * as it was when this was filed rather than as it is today. A form edited last
 * month does not silently rewrite a record from last year.
 *
 * Read-only is achieved by disabling the form group, not by a second read-only
 * renderer. One renderer, one set of layout bugs.
 */
@Component({
  selector: 'app-submission-detail-page',
  imports: [
    RouterLink,
    MatCardModule,
    MatButtonModule,
    MatIconModule,
    MatDividerModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    DynamicFormRendererComponent,
    ApprovalPanelComponent,
  ],
  templateUrl: './submission-detail.page.html',
  styleUrl: './submission-detail.page.scss',
})
export class SubmissionDetailPage {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly submissions = inject(SubmissionService);
  private readonly factory = inject(DynamicFormFactory);
  private readonly notifications = inject(NotificationService);

  protected readonly detail = signal<SubmissionDetail | null>(null);
  protected readonly form = signal<FormGroup | null>(null);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly notFound = signal(false);

  protected readonly hiddenSections = signal<Set<string>>(new Set());

  /**
   * Every field marked read-only, which is how the renderer is told this is a
   * record rather than a form.
   *
   * Disabling the FormGroup greys the inputs but says nothing to the components
   * ABOUT the form — a table would still draw "Add row" and a delete button on
   * each row, because those are driven by the field's read-only flag rather than
   * by the control's disabled state. Going through fieldStates, which the renderer
   * already merges onto each field, fixes it everywhere at once instead of adding
   * a second notion of read-only to every component. Found by looking at a
   * screenshot of a submitted record.
   */
  protected readonly fieldStates = signal<Record<string, FieldState>>({});

  constructor() {
    this.route.paramMap.subscribe((params) => {
      const id = params.get('submissionId');

      if (!id) {
        this.notFound.set(true);
        this.loading.set(false);
        return;
      }

      this.load(id);
    });
  }

  private load(id: string): void {
    this.loading.set(true);
    this.notFound.set(false);

    this.submissions.get(id).subscribe({
      next: (detail) => {
        this.apply(detail);
        this.loading.set(false);
      },
      error: () => {
        this.notFound.set(true);
        this.loading.set(false);
      },
    });
  }

  private apply(detail: SubmissionDetail): void {
    this.detail.set(detail);

    // The stored answers PLUS the values the server calculated. The two are kept
    // apart in the database so a total can never be mistaken for something a person
    // typed; on screen they belong in the same form, in their own fields.
    const values: Record<string, unknown> = { ...detail.answers };

    for (const [field, value] of Object.entries(detail.calculated)) {
      values[field] = value;
    }

    const group = this.factory.build(detail.definition, values);

    // Disabled, not a separate viewer. Every field type already knows how to draw
    // itself disabled, because the builder's read-only flag has used it since
    // Phase 4.
    group.disable({ emitEvent: false });

    this.form.set(group);

    const states: Record<string, FieldState> = {};

    for (const section of detail.definition.sections) {
      for (const row of section.rows) {
        for (const field of row.fields) {
          states[field.fieldName] = {
            isVisible: true,
            isRequired: field.isRequired,
            isReadOnly: true,
          };
        }
      }
    }

    this.fieldStates.set(states);

    // From the server, not re-derived here. It ran the rules over these exact
    // answers; running them again in the browser is a second chance to disagree.
    this.hiddenSections.set(new Set(detail.hiddenSections));
  }

  /**
   * Re-fetches the whole record after an approval decision.
   *
   * Not a local patch of the task that changed: approving step one moves step two
   * into somebody's inbox, changes the submission's status and adds a history entry.
   * Re-reading is one request and cannot drift from what the server decided.
   */
  protected reload(): void {
    const detail = this.detail();

    if (detail) {
      this.load(detail.id);
    }
  }

  protected reopen(): void {
    const detail = this.detail();

    if (!detail || this.busy()) {
      return;
    }

    this.busy.set(true);

    this.submissions.reopen(detail.id, 'Reopened for correction').subscribe({
      next: () => {
        this.busy.set(false);
        this.notifications.success('Reopened. It is editable again, and the change is in the history.');
        void this.router.navigate(['/submissions', detail.id, 'edit']);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.notifications.error(
          error instanceof Error ? error.message : 'That could not be reopened.',
        );
      },
    });
  }

  protected cancel(): void {
    const detail = this.detail();

    if (!detail || this.busy()) {
      return;
    }

    this.busy.set(true);

    this.submissions.cancel(detail.id, 'Cancelled by the author').subscribe({
      next: (updated) => {
        this.busy.set(false);
        this.apply(updated);
        this.notifications.success('Cancelled. The record is kept.');
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.notifications.error(
          error instanceof Error ? error.message : 'That could not be cancelled.',
        );
      },
    });
  }

  protected download(attachment: SubmissionAttachment): void {
    const detail = this.detail();

    if (!detail) {
      return;
    }

    this.submissions.downloadAttachment(detail.id, attachment.id).subscribe({
      next: (blob) => {
        // An object URL and a synthetic click: the request has to carry the bearer
        // token, so a plain href would come back 401.
        const url = URL.createObjectURL(blob);
        const anchor = document.createElement('a');

        anchor.href = url;
        anchor.download = attachment.fileName;
        anchor.click();

        URL.revokeObjectURL(url);
      },
      error: (error: unknown) =>
        this.notifications.error(
          error instanceof Error ? error.message : 'That file could not be downloaded.',
        ),
    });
  }

  protected statusMeta(status: SubmissionStatus) {
    return SUBMISSION_STATUS_META[status] ?? SUBMISSION_STATUS_META.draft;
  }

  protected eventMeta(event: SubmissionEvent) {
    return SUBMISSION_EVENT_META[event.eventType] ?? { label: event.eventType, icon: 'circle' };
  }

  protected moment(value?: string | null): string {
    return value ? new Date(value).toLocaleString() : '—';
  }

  protected size(bytes: number): string {
    if (bytes < 1024) {
      return `${bytes} B`;
    }

    if (bytes < 1024 * 1024) {
      return `${Math.round(bytes / 1024)} KB`;
    }

    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }
}
