/**
 * Phase 9 — the Users & Roles contract (/api/users, /api/roles).
 *
 * Like every model here it is SHAPE. There is no role list in this file and there
 * never will be: roles come from the roles table, and what each permission means
 * comes from /api/roles/permissions, so the screens draw whatever the server has.
 */

export interface UserAdmin {
  id: string;
  userName: string;
  email: string;
  fullName: string;
  department?: string | null;
  designation?: string | null;
  employeeCode?: string | null;

  /** Who a "reporting manager" approval step resolves to for this person. */
  managerId?: string | null;
  managerName?: string | null;

  isActive: boolean;
  mustChangePassword: boolean;

  roles: string[];

  createdAtUtc: string;
  lastLoginAtUtc?: string | null;

  /** True for the person looking at the list. The server enforces the same thing. */
  isCurrentUser: boolean;
}

export interface CreateUserRequest {
  userName: string;
  email: string;
  fullName: string;
  department?: string | null;
  designation?: string | null;
  employeeCode?: string | null;
  managerId?: string | null;
  password: string;
  roles: string[];
}

export interface UpdateUserRequest {
  email: string;
  fullName: string;
  department?: string | null;
  designation?: string | null;
  employeeCode?: string | null;
  managerId?: string | null;
  isActive: boolean;
  roles: string[];
}

export interface Role {
  id: string;
  name: string;
  description?: string | null;

  /** Seeded by the engine: keeps its name, cannot be deleted. */
  isSystemRole: boolean;

  /** Administrator: always every permission, never editable. */
  isLocked: boolean;

  permissions: string[];
  userCount: number;

  /** Live approval steps that route to this role. */
  stepCount: number;

  /** Computed server-side. The screen obeys it; the server re-checks on delete. */
  canDelete: boolean;
}

export interface SaveRoleRequest {
  name: string;
  description?: string | null;
  permissions: string[];
}

export interface PermissionInfo {
  code: string;
  group: string;
  label: string;
  description: string;
}

/** Phase 10 — one choice in a User field: a name to pick, not an account. */
export interface PersonOption {
  id: string;
  fullName: string;
  userName: string;
  department?: string | null;
  designation?: string | null;
  isActive: boolean;
}

/** Phase 10 — a role as the builder's User-field settings list it. */
export interface RoleOption {
  id: string;
  name: string;
}
