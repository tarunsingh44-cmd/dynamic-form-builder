import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { ApiClient } from '../http/api.client';
import { PagedRequest, PagedResult } from '../models/api.models';
import {
  ApprovalDecisionRequest,
  ApprovalInboxItem,
  ApprovalTask,
  ApproverOption,
  CreateWorkflowRequest,
  ReassignRequest,
  SaveWorkflowStepsRequest,
  UpdateWorkflowRequest,
  WorkflowDefinition,
  WorkflowQuery,
} from '../models/workflow.models';

/**
 * Approval routes, for every form in the product — the client half of the
 * configuration side.
 *
 * Nothing here names a form or a module. A route is created by passing a form id
 * as DATA, which is what lets an admin add an approval chain to a form that did
 * not exist when this file was written.
 */
@Injectable({ providedIn: 'root' })
export class WorkflowService {
  private readonly api = inject(ApiClient);

  list(request: PagedRequest & WorkflowQuery): Observable<PagedResult<WorkflowDefinition>> {
    return this.api.get<PagedResult<WorkflowDefinition>>(
      '/workflows',
      request as Record<string, unknown>,
    );
  }

  get(id: string): Observable<WorkflowDefinition> {
    return this.api.get<WorkflowDefinition>(`/workflows/${id}`);
  }

  /** Null when the form has no route yet — a success, not a 404. */
  getForForm(formId: string): Observable<WorkflowDefinition | null> {
    return this.api.get<WorkflowDefinition | null>(`/workflows/by-form/${formId}`);
  }

  create(request: CreateWorkflowRequest): Observable<WorkflowDefinition> {
    return this.api.post<WorkflowDefinition>('/workflows', request);
  }

  update(id: string, request: UpdateWorkflowRequest): Observable<WorkflowDefinition> {
    return this.api.put<WorkflowDefinition>(`/workflows/${id}`, request);
  }

  saveSteps(id: string, request: SaveWorkflowStepsRequest): Observable<WorkflowDefinition> {
    return this.api.put<WorkflowDefinition>(`/workflows/${id}/steps`, request);
  }

  publish(id: string): Observable<WorkflowDefinition> {
    return this.api.post<WorkflowDefinition>(`/workflows/${id}/publish`);
  }

  revertToDraft(id: string): Observable<WorkflowDefinition> {
    return this.api.post<WorkflowDefinition>(`/workflows/${id}/revert-to-draft`);
  }

  remove(id: string): Observable<unknown> {
    return this.api.delete<unknown>(`/workflows/${id}`);
  }

  /**
   * The roles a step can approve by, from the roles table.
   *
   * Angular carries no hard-coded role list anywhere, which is exactly what lets an
   * admin create "Plant Head" at runtime and route to it the same afternoon.
   */
  roleOptions(): Observable<ApproverOption[]> {
    return this.api.get<ApproverOption[]>('/workflows/approver-options/roles');
  }

  userOptions(search?: string | null): Observable<ApproverOption[]> {
    return this.api.get<ApproverOption[]>('/workflows/approver-options/users', { search });
  }
}

/**
 * The runtime half: an approver's inbox and the decisions taken from it.
 *
 * `pendingCount` is a signal rather than a fetch-per-render because the sidebar
 * badge and the inbox both want it, and both want it to change the moment a
 * decision lands.
 */
@Injectable({ providedIn: 'root' })
export class ApprovalService {
  private readonly api = inject(ApiClient);

  private readonly pending = signal(0);

  /** Read by the shell for the badge. Refreshed after every decision. */
  readonly pendingCount = this.pending.asReadonly();

  inbox(
    request: PagedRequest & { overdueOnly?: boolean; all?: boolean },
  ): Observable<PagedResult<ApprovalInboxItem>> {
    return this.api.get<PagedResult<ApprovalInboxItem>>(
      '/approvals',
      request as Record<string, unknown>,
    );
  }

  refreshCount(): Observable<number> {
    return this.api
      .get<number>('/approvals/count')
      .pipe(tap((count) => this.pending.set(count)));
  }

  forSubmission(submissionId: string): Observable<ApprovalTask[]> {
    return this.api.get<ApprovalTask[]>(`/approvals/submission/${submissionId}`);
  }

  approve(taskId: string, request: ApprovalDecisionRequest): Observable<ApprovalTask> {
    return this.api
      .post<ApprovalTask>(`/approvals/${taskId}/approve`, request)
      .pipe(tap(() => this.refreshCount().subscribe({ error: () => undefined })));
  }

  reject(taskId: string, request: ApprovalDecisionRequest): Observable<ApprovalTask> {
    return this.api
      .post<ApprovalTask>(`/approvals/${taskId}/reject`, request)
      .pipe(tap(() => this.refreshCount().subscribe({ error: () => undefined })));
  }

  reassign(taskId: string, request: ReassignRequest): Observable<ApprovalTask> {
    return this.api
      .post<ApprovalTask>(`/approvals/${taskId}/reassign`, request)
      .pipe(tap(() => this.refreshCount().subscribe({ error: () => undefined })));
  }
}
