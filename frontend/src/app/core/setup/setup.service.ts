import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, firstValueFrom, map } from 'rxjs';
import { AppConfigService } from '../config/app-config';
import { ApiResponse } from '../models/api.models';
import {
  ConnectionTestResult,
  InstallStatus,
  SetupDatabaseRequest,
  SetupInstallRequest,
  SetupStatus,
} from './setup.models';

/**
 * Phase 12B — calls to /api/setup. Every call but the status carries the one-time
 * setup key in the X-Setup-Key header; the server checks it every time.
 *
 * Errors still go through the error interceptor, so they arrive as ApiError with
 * field errors. They are not toasted: the Setup page shows them where they belong.
 */
@Injectable({ providedIn: 'root' })
export class SetupApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(AppConfigService);

  /** Once the API has said setup is done, that cannot change while this page is open. */
  private done = false;

  status(): Observable<SetupStatus> {
    return this.http
      .get<ApiResponse<SetupStatus>>(this.url('/setup/status'))
      .pipe(map((response) => response.data as SetupStatus));
  }

  /**
   * For the route guards. A failed call counts as "not required": an API that cannot
   * be reached, or one older than Phase 12B, must never trap people on the Setup page.
   */
  async isRequired(): Promise<boolean> {
    if (this.done) {
      return false;
    }

    try {
      const status = await firstValueFrom(this.status());

      if (!status.required) {
        this.done = true;
      }

      return status.required;
    } catch {
      return false;
    }
  }

  markDone(): void {
    this.done = true;
  }

  verifyKey(key: string): Observable<void> {
    return this.http
      .post<ApiResponse<unknown>>(this.url('/setup/verify-key'), {}, { headers: this.headers(key) })
      .pipe(map(() => undefined));
  }

  testConnection(key: string, request: SetupDatabaseRequest): Observable<ConnectionTestResult> {
    return this.http
      .post<ApiResponse<ConnectionTestResult>>(this.url('/setup/test-connection'), request, {
        headers: this.headers(key),
      })
      .pipe(map((response) => response.data as ConnectionTestResult));
  }

  install(key: string, request: SetupInstallRequest): Observable<InstallStatus> {
    return this.http
      .post<ApiResponse<InstallStatus>>(this.url('/setup/install'), request, {
        headers: this.headers(key),
      })
      .pipe(map((response) => response.data as InstallStatus));
  }

  progress(key: string): Observable<InstallStatus | null> {
    return this.http
      .get<ApiResponse<InstallStatus | null>>(this.url('/setup/install'), {
        headers: this.headers(key),
      })
      .pipe(map((response) => response.data ?? null));
  }

  private headers(key: string): HttpHeaders {
    return new HttpHeaders({ 'X-Setup-Key': key });
  }

  private url(path: string): string {
    return `${this.config.apiBaseUrl}${path}`;
  }
}
