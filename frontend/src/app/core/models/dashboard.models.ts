import { SubmissionStatus } from './submission.models';

/**
 * Phase 10 — GET /api/dashboard.
 *
 * Every block is optional: the server includes it only when the caller's
 * permissions allow it, and the page draws whatever arrives. Nothing here — and
 * nothing on the page — decides by role name.
 */
export interface Dashboard {
  generatedAtUtc: string;
  mine?: MyWorkStats | null;
  approvals?: ApproverStats | null;
  organisation?: OrganisationStats | null;
  configuration?: ConfigurationStats | null;
}

export interface MyWorkStats {
  drafts: number;
  inReview: number;
  approved: number;
  returned: number;
  total: number;
  recent: RecentSubmission[];
}

export interface RecentSubmission {
  id: string;
  referenceNumber?: string | null;
  title?: string | null;
  formName: string;
  status: SubmissionStatus;
  updatedAtUtc: string;
}

export interface ApproverStats {
  pendingForYou: number;
  overdueForYou: number;
  approvedLast30Days: number;
  returnedLast30Days: number;
  pendingEverywhere?: number | null;
}

export interface OrganisationStats {
  submittedThisMonth: number;
  submittedLastMonth: number;
  underReview: number;
  approvedThisMonth: number;
  overdueApprovals: number;
  byStatus: CountItem[];
  byModule: CountItem[];
  topForms: CountItem[];
  trend: CountItem[];
}

export interface ConfigurationStats {
  modules: number;
  publishedForms: number;
  draftForms: number;
  publishedWorkflows: number;
  masterLists: number;
  activeUsers: number;
}

export interface CountItem {
  key: string;
  label: string;
  count: number;
}
