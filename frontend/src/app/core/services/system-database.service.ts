import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of, timeout } from 'rxjs';
import { ApiClient } from '../http/api.client';
import {
  ChangeConnectionResult,
  DatabaseStatus,
  MigrationJob,
} from '../models/system-database.models';
import { ConnectionTestResult } from '../setup/setup.models';
import { SetupApi } from '../setup/setup.service';

/**
 * Phase 12C — calls to /api/system/database. The server checks the permission on
 * every one (system.database.read to look, system.database.manage to change) and
 * tests every connection again itself; nothing here is trusted.
 */
@Injectable({ providedIn: 'root' })
export class SystemDatabaseService {
  private readonly api = inject(ApiClient);
  private readonly setup = inject(SetupApi);

  status(): Observable<DatabaseStatus> {
    return this.api.get<DatabaseStatus>('/system/database');
  }

  /** Tests the connection the API is using now. */
  testCurrent(): Observable<ConnectionTestResult> {
    return this.api.post<ConnectionTestResult>('/system/database/test');
  }

  /** The last run of updates started from this page, or null. */
  migration(): Observable<MigrationJob | null> {
    return this.api.get<MigrationJob | null>('/system/database/migrate');
  }

  applyMigrations(backupConfirmed: boolean): Observable<MigrationJob> {
    return this.api.post<MigrationJob>('/system/database/migrate', { backupConfirmed });
  }

  /** Tests proposed details for the same database type. A blank password means the current one. */
  testProposed(values: Record<string, string>): Observable<ConnectionTestResult> {
    return this.api.post<ConnectionTestResult>('/system/database/connection/test', { values });
  }

  /** Saves the details and restarts the API on them. */
  changeConnection(values: Record<string, string>): Observable<ChangeConnectionResult> {
    return this.api.post<ChangeConnectionResult>('/system/database/connection', { values });
  }

  /**
   * Is the API answering? Uses the anonymous setup status, which every API since
   * Phase 12B serves and the error interceptor never toasts — so it can be polled
   * while the API restarts.
   */
  isUp(): Observable<boolean> {
    return this.setup.status().pipe(
      // A request held open while IIS starts the new process answers as soon as it
      // is up; one that never answers must not stall the polling for ever.
      timeout(8000),
      map(() => true),
      catchError(() => of(false)),
    );
  }
}
