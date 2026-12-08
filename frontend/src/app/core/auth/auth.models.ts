export interface LoginRequest {
  userName: string;
  password: string;
}

export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
}

export interface AuthTokens {
  accessToken: string;
  refreshToken: string;
  accessTokenExpiresAtUtc: string;
  tokenType: string;
  user: CurrentUser;
}

/**
 * Roles and permissions here drive UI affordances only. The API re-checks every
 * one of them server-side, so tampering with local storage changes nothing but
 * which buttons this browser draws.
 */
export interface CurrentUser {
  id: string;
  userName: string;
  email: string;
  fullName: string;
  department?: string | null;
  designation?: string | null;
  roles: string[];
  permissions: string[];
  mustChangePassword: boolean;
}

/** Mirrors Application/Security/AppRoles.cs Permissions constants. */
export const Permission = {
  ModuleRead: 'module.read',
  ModuleWrite: 'module.write',
  FormRead: 'form.read',
  FormWrite: 'form.write',
  FormPublish: 'form.publish',
  MasterRead: 'master.read',
  MasterWrite: 'master.write',
  WorkflowRead: 'workflow.read',
  WorkflowWrite: 'workflow.write',
  SubmissionCreate: 'submission.create',
  SubmissionReadOwn: 'submission.read.own',
  SubmissionReadAll: 'submission.read.all',
  SubmissionApprove: 'submission.approve',
  /** Phase 10 — decide any pending step, as a recorded override. */
  SubmissionApproveAny: 'submission.approve.any',
  UserRead: 'user.read',
  UserWrite: 'user.write',
  /** Phase 12C — Administration › Database: see it, and change it. */
  SystemDatabaseRead: 'system.database.read',
  SystemDatabaseManage: 'system.database.manage',
} as const;

export type PermissionKey = (typeof Permission)[keyof typeof Permission];
