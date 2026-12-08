import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiClient } from '../http/api.client';
import { PagedRequest, PagedResult } from '../models/api.models';
import {
  CreateSubmissionRequest,
  SaveSubmissionRequest,
  SubmissionAttachment,
  SubmissionDetail,
  SubmissionListItem,
  SubmissionQuery,
} from '../models/submission.models';

/**
 * Every submission of every form, through one service — the client half of the
 * generic runtime.
 *
 * Nothing here names a module. `list()` takes a module code as DATA; it does not
 * have a method per module, and the day a sixth EHS module is configured this file
 * does not change.
 */
@Injectable({ providedIn: 'root' })
export class SubmissionService {
  private readonly api = inject(ApiClient);

  list(request: PagedRequest & SubmissionQuery): Observable<PagedResult<SubmissionListItem>> {
    return this.api.get<PagedResult<SubmissionListItem>>(
      '/submissions',
      request as Record<string, unknown>,
    );
  }

  get(id: string): Observable<SubmissionDetail> {
    return this.api.get<SubmissionDetail>(`/submissions/${id}`);
  }

  create(request: CreateSubmissionRequest): Observable<SubmissionDetail> {
    return this.api.post<SubmissionDetail>('/submissions', request);
  }

  save(id: string, request: SaveSubmissionRequest): Observable<SubmissionDetail> {
    return this.api.put<SubmissionDetail>(`/submissions/${id}`, request);
  }

  reopen(id: string, reason?: string | null): Observable<SubmissionDetail> {
    return this.api.post<SubmissionDetail>(`/submissions/${id}/reopen`, { reason });
  }

  cancel(id: string, reason?: string | null): Observable<SubmissionDetail> {
    return this.api.post<SubmissionDetail>(`/submissions/${id}/cancel`, { reason });
  }

  remove(id: string): Observable<unknown> {
    return this.api.delete<unknown>(`/submissions/${id}`);
  }

  addAttachment(
    id: string,
    file: File,
    fieldName?: string | null,
  ): Observable<SubmissionAttachment> {
    const form = new FormData();
    form.append('file', file, file.name);

    if (fieldName) {
      form.append('fieldName', fieldName);
    }

    return this.api.upload<SubmissionAttachment>(`/submissions/${id}/attachments`, form);
  }

  downloadAttachment(id: string, attachmentId: string): Observable<Blob> {
    return this.api.download(`/submissions/${id}/attachments/${attachmentId}`);
  }

  removeAttachment(id: string, attachmentId: string): Observable<unknown> {
    return this.api.delete<unknown>(`/submissions/${id}/attachments/${attachmentId}`);
  }
}
