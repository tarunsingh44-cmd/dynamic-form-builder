import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { AppConfigService } from '../config/app-config';
import { ApiResponse, PagedRequest, PagedResult } from '../models/api.models';

/**
 * The single HTTP entry point for the whole app.
 *
 * It resolves the tenant's API base URL, unwraps the ApiResponse envelope and
 * builds query strings. Features inject this, never HttpClient, so there is exactly
 * one place that knows the wire format.
 */
@Injectable({ providedIn: 'root' })
export class ApiClient {
  private readonly http = inject(HttpClient);
  private readonly config = inject(AppConfigService);

  get<T>(path: string, params?: Record<string, unknown>): Observable<T> {
    return this.http
      .get<ApiResponse<T>>(this.url(path), { params: this.toParams(params) })
      .pipe(map((response) => this.unwrap(response)));
  }

  getPaged<T>(path: string, request: PagedRequest): Observable<PagedResult<T>> {
    return this.get<PagedResult<T>>(path, request as Record<string, unknown>);
  }

  post<T>(path: string, body?: unknown): Observable<T> {
    return this.http
      .post<ApiResponse<T>>(this.url(path), body ?? {})
      .pipe(map((response) => this.unwrap(response)));
  }

  put<T>(path: string, body?: unknown): Observable<T> {
    return this.http
      .put<ApiResponse<T>>(this.url(path), body ?? {})
      .pipe(map((response) => this.unwrap(response)));
  }

  patch<T>(path: string, body?: unknown, params?: Record<string, unknown>): Observable<T> {
    return this.http
      .patch<ApiResponse<T>>(this.url(path), body ?? {}, { params: this.toParams(params) })
      .pipe(map((response) => this.unwrap(response)));
  }

  delete<T>(path: string): Observable<T> {
    return this.http
      .delete<ApiResponse<T>>(this.url(path))
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Multipart upload; the envelope is unwrapped the same way. */
  upload<T>(path: string, form: FormData): Observable<T> {
    return this.http
      .post<ApiResponse<T>>(this.url(path), form)
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Raw blob download (attachments); no envelope on this response. */
  download(path: string): Observable<Blob> {
    return this.http.get(this.url(path), { responseType: 'blob' });
  }

  url(path: string): string {
    const clean = path.startsWith('/') ? path : `/${path}`;
    return `${this.config.apiBaseUrl}${clean}`;
  }

  private unwrap<T>(response: ApiResponse<T>): T {
    // A 2xx with success=false should not happen, but never silently return undefined.
    if (!response?.success) {
      throw new Error(response?.error?.message ?? 'Request failed.');
    }

    return response.data as T;
  }

  private toParams(source?: Record<string, unknown>): HttpParams {
    let params = new HttpParams();

    if (!source) {
      return params;
    }

    for (const [key, value] of Object.entries(source)) {
      if (value === null || value === undefined || value === '') {
        continue;
      }

      params = params.set(key, String(value));
    }

    return params;
  }
}
