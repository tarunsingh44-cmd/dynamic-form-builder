import { Component, EventEmitter, Input, Output, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  APPROVAL_TASK_META,
  ApprovalTask,
  ApproverOption,
} from '../../core/models/workflow.models';
import { ApprovalService, WorkflowService } from '../../core/services/workflow.service';
import { NotificationService } from '../../core/ui/notification.service';

/**
 * The approval route on a submission: where it has got to, and — for the person
 * whose turn it is — the decision itself.
 *
 * It sits on the submission page rather than on a screen of its own, because an
 * approver has to read the record before signing it. Same page, same renderer, with
 * the buttons on it.
 *
 * `canDecide` is the SERVER's answer, recomputed on every read of the submission and
 * checked again when the decision is posted. Nothing in this component works out
 * who may approve from the token — the browser would get it wrong the first time
 * somebody filed a report about their own area.
 */
@Component({
  selector: 'app-approval-panel',
  imports: [
    FormsModule,
    MatCardModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatTooltipModule,
  ],
  templateUrl: './approval-panel.component.html',
  styleUrl: './approval-panel.component.scss',
})
export class ApprovalPanelComponent {
  private readonly approvals = inject(ApprovalService);
  private readonly workflows = inject(WorkflowService);
  private readonly notifications = inject(NotificationService);

  /** Every task for this submission, every round, as the server ordered them. */
  @Input({ required: true }) set tasks(value: ApprovalTask[]) {
    this.items.set(value ?? []);
  }

  /** Raised after any decision so the page can reload the record. */
  @Output() readonly decided = new EventEmitter<void>();

  protected readonly items = signal<ApprovalTask[]>([]);
  protected readonly comment = signal('');
  protected readonly busy = signal(false);

  protected readonly reassigning = signal(false);
  protected readonly reassignTo = signal<string | null>(null);
  protected readonly people = signal<ApproverOption[]>([]);

  protected readonly meta = APPROVAL_TASK_META;

  /** The round currently running — the only one whose steps are still live. */
  protected readonly currentRound = computed(() =>
    this.items().reduce((highest, task) => Math.max(highest, task.round), 1),
  );

  protected readonly current = computed(() => this.items().filter((t) => t.round === this.currentRound()));

  protected readonly earlierRounds = computed(() =>
    this.items().filter((task) => task.round < this.currentRound()),
  );

  /** The one task this person is being asked to decide, if any. */
  protected readonly mine = computed(() => this.current().find((task) => task.canDecide) ?? null);

  /** Whose turn it is, whether or not that is this person. */
  protected readonly pending = computed(
    () => this.current().find((task) => task.status === 'pending') ?? null,
  );

  protected approve(): void {
    const task = this.mine();

    if (!task || this.busy()) {
      return;
    }

    this.busy.set(true);

    this.approvals.approve(task.id, { comment: this.comment() || null }).subscribe({
      next: () => {
        this.busy.set(false);
        this.comment.set('');
        this.notifications.success('Approved.');
        this.decided.emit();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.notifications.error(
          error instanceof Error ? error.message : 'That approval could not be recorded.',
        );
      },
    });
  }

  /**
   * Sends it back to the author for correction — not a terminal rejection.
   *
   * They fix it and hand it in again under the SAME reference number, which is what
   * keeps a corrected incident from appearing twice in the register. The reason is
   * mandatory, and the server refuses a blank one too: a send-back without a reason
   * is useless to the person who has to act on it.
   */
  protected reject(): void {
    const task = this.mine();

    if (!task || this.busy()) {
      return;
    }

    if (!this.comment().trim()) {
      this.notifications.error('Say what needs correcting before sending it back.');
      return;
    }

    this.busy.set(true);

    this.approvals.reject(task.id, { comment: this.comment() }).subscribe({
      next: () => {
        this.busy.set(false);
        this.comment.set('');
        this.notifications.success('Sent back to the author with your reason.');
        this.decided.emit();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.notifications.error(
          error instanceof Error ? error.message : 'That could not be sent back.',
        );
      },
    });
  }

  protected startReassign(): void {
    this.reassigning.set(true);

    if (this.people().length === 0) {
      this.workflows.userOptions(null).subscribe({
        next: (options) => this.people.set(options),
        error: () => this.people.set([]),
      });
    }
  }

  protected reassign(): void {
    const task = this.mine();
    const to = this.reassignTo();

    if (!task || !to || this.busy()) {
      return;
    }

    this.busy.set(true);

    this.approvals.reassign(task.id, { toUserId: to, reason: this.comment() || null }).subscribe({
      next: () => {
        this.busy.set(false);
        this.reassigning.set(false);
        this.reassignTo.set(null);
        this.comment.set('');
        this.notifications.success('Passed to them. It is on their list now, not yours.');
        this.decided.emit();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.notifications.error(
          error instanceof Error ? error.message : 'That could not be reassigned.',
        );
      },
    });
  }

  protected moment(value?: string | null): string {
    return value ? new Date(value).toLocaleString() : '—';
  }

  protected day(value?: string | null): string {
    return value ? new Date(value).toLocaleDateString() : '';
  }
}
