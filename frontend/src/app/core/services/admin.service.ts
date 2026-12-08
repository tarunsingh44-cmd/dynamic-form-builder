import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiClient } from '../http/api.client';
import { PagedRequest, PagedResult } from '../models/api.models';
import {
  CreateUserRequest,
  PermissionInfo,
  Role,
  SaveRoleRequest,
  UpdateUserRequest,
  UserAdmin,
} from '../models/admin.models';

/**
 * Phase 9 — people. Every rule about who may change whom lives on the server:
 * nobody grants a permission they do not hold, nobody deactivates themselves, the
 * last administrator stays one. This service only carries the requests.
 */
@Injectable({ providedIn: 'root' })
export class UserAdminService {
  private readonly api = inject(ApiClient);

  list(request: PagedRequest): Observable<PagedResult<UserAdmin>> {
    return this.api.getPaged<UserAdmin>('/users', request);
  }

  get(id: string): Observable<UserAdmin> {
    return this.api.get<UserAdmin>(`/users/${id}`);
  }

  create(request: CreateUserRequest): Observable<UserAdmin> {
    return this.api.post<UserAdmin>('/users', request);
  }

  update(id: string, request: UpdateUserRequest): Observable<UserAdmin> {
    return this.api.put<UserAdmin>(`/users/${id}`, request);
  }

  resetPassword(id: string, newPassword: string): Observable<unknown> {
    return this.api.post<unknown>(`/users/${id}/reset-password`, { newPassword });
  }
}

/** Phase 9 — roles and what each may do. */
@Injectable({ providedIn: 'root' })
export class RoleAdminService {
  private readonly api = inject(ApiClient);

  list(): Observable<Role[]> {
    return this.api.get<Role[]>('/roles');
  }

  /** What every permission means, from the server — no list of our own. */
  permissions(): Observable<PermissionInfo[]> {
    return this.api.get<PermissionInfo[]>('/roles/permissions');
  }

  create(request: SaveRoleRequest): Observable<Role> {
    return this.api.post<Role>('/roles', request);
  }

  update(id: string, request: SaveRoleRequest): Observable<Role> {
    return this.api.put<Role>(`/roles/${id}`, request);
  }

  remove(id: string): Observable<unknown> {
    return this.api.delete<unknown>(`/roles/${id}`);
  }
}
