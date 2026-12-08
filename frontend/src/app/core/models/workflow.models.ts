import { ConditionGroup } from '../forms/rules';

/**
 * The Phase 8 contract — what /api/workflows and /api/approvals exchange.
 *
 * Shape, not meaning, like every other model here. There is no IncidentWorkflow
 * type and there never will be: a route is a form id and an ordered list of steps,
 * and a step is who approves plus when it applies.
 *
 * The condition on a step is the SAME ConditionGroup the form rules use. Phase 8
 * added no second condition language, so the operators, the evaluation and the
 * C# twin are all the ones Phase 6 already proved.
 */

/** Mirrors Domain/Enums/ApproverKind.cs, serialised camelCase. */
export type ApproverKind = 'role' | 'user' | 'reportingManager' | 'fieldUser';

/** Mirrors Domain/Enums/ApprovalTaskStatus.cs. */
export type ApprovalTaskStatus =
  | 'waiting'
  | 'pending'
  | 'approved'
  | 'rejected'
  | 'skipped'
  | 'cancelled';

/** Mirrors Domain/Enums/ApprovalDecision.cs. */
export type ApprovalDecision = 'approved' | 'rejected' | 'reassigned';

export const APPROVER_KINDS: readonly ApproverKind[] = [
  'role',
  'user',
  'reportingManager',
  'fieldUser',
] as const;

export const APPROVER_KIND_LABELS: Record<ApproverKind, string> = {
  role: 'Anyone holding a role',
  user: 'A named person',
  reportingManager: "The submitter's reporting manager",
  fieldUser: 'The person chosen on the form',
};

export const APPROVER_KIND_HINTS: Record<ApproverKind, string> = {
  role: 'Whoever holds the role when the submission arrives. Survives people changing jobs.',
  user: 'Always this one person. Use it for a named signatory, not for a job.',
  reportingManager:
    'Worked out from the submitter when the submission is handed in. If nobody is recorded, the step falls to anyone who may approve rather than getting stuck.',
  fieldUser:
    'Whoever the submitter picked in a person field on the form — "Responsible person", "Area owner". If nobody was picked, the step falls to anyone who may approve.',
};

/**
 * How each task state is shown. One table, so the inbox chip, the timeline dot and
 * the submission page all agree.
 */
export const APPROVAL_TASK_META: Record<
  ApprovalTaskStatus,
  { label: string; icon: string; tone: 'neutral' | 'info' | 'success' | 'warn' | 'danger' }
> = {
  waiting: { label: 'Waiting', icon: 'schedule', tone: 'neutral' },
  pending: { label: 'With approver', icon: 'hourglass_top', tone: 'warn' },
  approved: { label: 'Approved', icon: 'task_alt', tone: 'success' },
  rejected: { label: 'Sent back', icon: 'undo', tone: 'danger' },
  skipped: { label: 'Not needed', icon: 'skip_next', tone: 'neutral' },
  cancelled: { label: 'Cancelled', icon: 'block', tone: 'neutral' },
};

// ---------------------------------------------------------------- configuration

export interface WorkflowStep {
  id: string;
  sequence: number;
  name: string;
  instructions?: string | null;

  approverKind: ApproverKind;

  approverRoleId?: string | null;
  approverRoleName?: string | null;

  approverUserId?: string | null;
  approverUserName?: string | null;

  /** Phase 10 — for 'fieldUser': the person field on the form. */
  approverFieldName?: string | null;

  slaDays?: number | null;
  allowSelfApproval: boolean;

  /** Null means the step always applies. */
  condition?: ConditionGroup | null;
}

export interface WorkflowDefinition {
  id: string;
  formId: string;
  formCode: string;
  formName: string;
  moduleName: string;

  code: string;
  name: string;
  description?: string | null;

  status: 'draft' | 'published';
  isActive: boolean;
  publishedAtUtc?: string | null;

  /** Computed by the server from the lifecycle rules. Never re-derived here. */
  canEditSteps: boolean;
  canPublish: boolean;
  canRevertToDraft: boolean;

  steps: WorkflowStep[];

  createdAtUtc: string;
  modifiedAtUtc?: string | null;
}

export interface CreateWorkflowRequest {
  formId: string;
  code: string;
  name: string;
  description?: string | null;
}

export interface UpdateWorkflowRequest {
  name: string;
  description?: string | null;
  isActive: boolean;
}

export interface SaveWorkflowStepRequest {
  sequence: number;
  name: string;
  instructions?: string | null;
  approverKind: ApproverKind;
  approverRoleId?: string | null;
  approverUserId?: string | null;
  approverFieldName?: string | null;
  slaDays?: number | null;
  allowSelfApproval: boolean;
  condition?: ConditionGroup | null;
}

export interface SaveWorkflowStepsRequest {
  steps: SaveWorkflowStepRequest[];
}

export interface WorkflowQuery {
  formId?: string | null;
  moduleId?: string | null;
  status?: string | null;
}

/** A role or a person a step can approve by. Both come from the database. */
export interface ApproverOption {
  id: string;
  name: string;
  detail?: string | null;
}

// --------------------------------------------------------------------- runtime

export interface ApprovalTask {
  id: string;
  submissionId: string;

  round: number;
  sequence: number;
  stepName: string;
  instructions?: string | null;

  status: ApprovalTaskStatus;
  approverKind: ApproverKind;

  approverLabel?: string | null;
  isUnassigned: boolean;

  dueAtUtc?: string | null;
  isOverdue: boolean;

  decidedByName?: string | null;
  decidedAtUtc?: string | null;
  decision?: ApprovalDecision | null;
  comment?: string | null;
  skipReason?: string | null;

  /**
   * Whether THIS caller may decide it, computed server-side on every read.
   *
   * The buttons obey it; they never work it out from the role in the token. The
   * server checks it again when the decision arrives, so this flag is a courtesy
   * to the person looking at the screen, not the control.
   */
  canDecide: boolean;

  /** Phase 10 — true when the caller would decide it only through the override. */
  canDecideAsOverride?: boolean;

  /** Phase 10 — it was decided through the override. */
  decidedAsOverride?: boolean;
}

export interface ApprovalInboxItem {
  taskId: string;
  submissionId: string;
  referenceNumber: string;
  title?: string | null;

  formName: string;
  moduleName: string;
  moduleCode: string;

  stepName: string;
  sequence: number;
  round: number;

  submittedByName: string;
  submittedAtUtc?: string | null;

  dueAtUtc?: string | null;
  isOverdue: boolean;
  isUnassigned: boolean;

  /** Phase 10 — false in the "all pending" view when deciding would be an override. */
  isYours?: boolean;
}

export interface ApprovalDecisionRequest {
  comment?: string | null;
}

export interface ReassignRequest {
  toUserId: string;
  reason?: string | null;
}
