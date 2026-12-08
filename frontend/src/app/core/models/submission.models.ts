import { FormDefinitionContract } from './form-structure.models';
import { ApprovalTask } from './workflow.models';

/**
 * The Phase 7 runtime contract — what /api/submissions returns and accepts.
 *
 * Like every other model in this app it describes SHAPE, not meaning. There is no
 * IncidentSubmission type and there never will be: a submission is a form id, a
 * bag of answers keyed by field name, and a status.
 */

/** Mirrors Domain/Enums/SubmissionStatus.cs, serialised camelCase. */
export type SubmissionStatus =
  | 'draft'
  | 'submitted'
  | 'underReview'
  | 'approved'
  | 'rejected'
  | 'cancelled';

/** Mirrors Domain/Enums/SubmissionEventType.cs. */
export type SubmissionEventType =
  | 'created'
  | 'draftSaved'
  | 'submitted'
  | 'reopened'
  | 'cancelled'
  | 'attachmentAdded'
  | 'attachmentRemoved'
  | 'sentForApproval'
  | 'approved'
  | 'rejected';

/**
 * How each status is shown. One table, so the chip in the list, the chip on the
 * detail page and the timeline all agree — and adding Phase 8's approval states
 * means editing this object and nothing else.
 */
export const SUBMISSION_STATUS_META: Record<
  SubmissionStatus,
  { label: string; icon: string; tone: 'neutral' | 'info' | 'success' | 'warn' | 'danger' }
> = {
  draft: { label: 'Draft', icon: 'edit_note', tone: 'neutral' },
  submitted: { label: 'Submitted', icon: 'send', tone: 'info' },
  underReview: { label: 'Under review', icon: 'hourglass_top', tone: 'warn' },
  approved: { label: 'Approved', icon: 'task_alt', tone: 'success' },
  rejected: { label: 'Rejected', icon: 'cancel', tone: 'danger' },
  cancelled: { label: 'Cancelled', icon: 'block', tone: 'neutral' },
};

export const SUBMISSION_EVENT_META: Record<SubmissionEventType, { label: string; icon: string }> = {
  created: { label: 'Started', icon: 'add_circle_outline' },
  draftSaved: { label: 'Draft saved', icon: 'save' },
  submitted: { label: 'Submitted', icon: 'send' },
  reopened: { label: 'Reopened', icon: 'lock_open' },
  cancelled: { label: 'Cancelled', icon: 'block' },
  attachmentAdded: { label: 'File attached', icon: 'attach_file' },
  attachmentRemoved: { label: 'File removed', icon: 'delete_outline' },
  sentForApproval: { label: 'Sent for approval', icon: 'forward_to_inbox' },
  approved: { label: 'Approved', icon: 'task_alt' },
  rejected: { label: 'Rejected', icon: 'cancel' },
};

export interface SubmissionListItem {
  id: string;
  referenceNumber: string;
  formId: string;
  formCode: string;
  formName: string;
  moduleId: string;
  moduleCode: string;
  moduleName: string;
  status: SubmissionStatus;
  title?: string | null;
  submittedBy: string;
  submittedByName: string;
  submittedAtUtc?: string | null;
  attachmentCount: number;
  createdAtUtc: string;
  modifiedAtUtc?: string | null;

  /** Computed by the server from the lifecycle rules. Never re-derived here. */
  canEdit: boolean;
  canDelete: boolean;
}

export interface SubmissionAttachment {
  id: string;
  fieldName?: string | null;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  contentHash: string;
  createdAtUtc: string;
  uploadedByName: string;
}

export interface SubmissionEvent {
  id: string;
  eventType: SubmissionEventType;
  fromStatus?: SubmissionStatus | null;
  toStatus?: SubmissionStatus | null;
  actorName: string;
  occurredAtUtc: string;
  detail?: string | null;
}

export interface SubmissionDetail {
  id: string;
  referenceNumber: string;
  status: SubmissionStatus;
  formId: string;
  moduleId: string;

  /**
   * The definition to render this submission with. For a submitted record it is
   * the SNAPSHOT taken when it was filed, not today's form — which is what makes a
   * two-year-old report still render as the thing that was actually filled in.
   */
  definition: FormDefinitionContract;

  /** True when that snapshot no longer matches the live form. */
  isHistoricStructure: boolean;

  answers: Record<string, unknown>;

  /** Calculated values as the SERVER worked them out, keyed by field name. */
  calculated: Record<string, string | null>;

  /** Section codes the rules had hidden when this was filed. */
  hiddenSections: string[];

  submittedBy: string;
  submittedByName: string;
  submittedAtUtc?: string | null;
  comment?: string | null;

  createdAtUtc: string;
  modifiedAtUtc?: string | null;

  attachments: SubmissionAttachment[];
  history: SubmissionEvent[];

  /**
   * Phase 8 — the approval route for this record, every round of it, already
   * carrying whether THIS caller may decide each step. Empty when the form has no
   * route, which is most forms.
   */
  approvals: ApprovalTask[];

  canEdit: boolean;
  canSubmit: boolean;
  canReopen: boolean;
  canCancel: boolean;
  canDelete: boolean;
  canChangeAttachments: boolean;
}

export interface CreateSubmissionRequest {
  formId: string;
  answers: Record<string, unknown>;
  comment?: string | null;
  submit?: boolean;
}

export interface SaveSubmissionRequest {
  answers: Record<string, unknown>;
  comment?: string | null;
  submit?: boolean;
}

export interface SubmissionQuery {
  moduleId?: string | null;
  formId?: string | null;
  moduleCode?: string | null;
  formCode?: string | null;
  status?: SubmissionStatus | null;
  mine?: boolean | null;
  from?: string | null;
  to?: string | null;
}
