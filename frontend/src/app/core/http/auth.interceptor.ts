import {
  HttpErrorResponse,
  HttpEvent,
  HttpHandlerFn,
  HttpRequest,
} from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, filter, switchMap, take, throwError } from 'rxjs';
import { BehaviorSubject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { AppConfigService } from '../config/app-config';

/** API paths, relative to the configured base URL, that must stay tokenless. */
const ANONYMOUS_PATHS = ['/auth/login', '/auth/refresh', '/auth/logout'];

/**
 * Serialises token refresh across concurrent 401s: the first failure refreshes,
 * every other request waits for the new token instead of firing its own refresh.
 */
@Injectable({ providedIn: 'root' })
export class RefreshCoordinator {
  private refreshing = false;
  private readonly token$ = new BehaviorSubject<string | null>(null);

  get isRefreshing(): boolean {
    return this.refreshing;
  }

  begin(): void {
    this.refreshing = true;
    this.token$.next(null);
  }

  complete(token: string): void {
    this.refreshing = false;
    this.token$.next(token);
  }

  fail(): void {
    this.refreshing = false;
    this.token$.next(null);
  }

  /** Emits once the in-flight refresh has produced a token. */
  waitForToken(): Observable<string> {
    return this.token$.pipe(
      filter((token): token is string => token !== null),
      take(1),
    );
  }
}

export function authInterceptor(
  req: HttpRequest<unknown>,
  next: HttpHandlerFn,
): Observable<HttpEvent<unknown>> {
  const auth = inject(AuthService);
  const coordinator = inject(RefreshCoordinator);
  const config = inject(AppConfigService);

  // Only requests to this tenant's API get a token — decided from the configured
  // base URL, not from a '/api/' substring, because apiBaseUrl is per tenant and
  // need not contain '/api' at all.
  const base = config.apiBaseUrl;
  const isApiRequest = base.length > 0 && req.url.startsWith(base);

  // The auth endpoints themselves must stay tokenless, and must never trigger a
  // refresh: refreshing on a failed refresh would loop.
  const isAuthEndpoint = ANONYMOUS_PATHS.some((path) => req.url.startsWith(`${base}${path}`));

  if (!isApiRequest || isAuthEndpoint) {
    return next(req);
  }

  const token = auth.accessToken;
  const authorised = token ? withBearer(req, token) : req;

  return next(authorised).pipe(
    catchError((error: unknown) => {
      const is401 = error instanceof HttpErrorResponse && error.status === 401;

      if (!is401 || !auth.refreshToken) {
        return throwError(() => error);
      }

      // Another request is already refreshing: queue behind it.
      if (coordinator.isRefreshing) {
        return coordinator
          .waitForToken()
          .pipe(switchMap((fresh) => next(withBearer(req, fresh))));
      }

      coordinator.begin();

      return auth.refresh().pipe(
        switchMap((tokens) => {
          coordinator.complete(tokens.accessToken);
          return next(withBearer(req, tokens.accessToken));
        }),
        catchError((refreshError: unknown) => {
          coordinator.fail();
          auth.logout();
          return throwError(() => refreshError);
        }),
      );
    }),
  );
}

function withBearer(req: HttpRequest<unknown>, token: string): HttpRequest<unknown> {
  return req.clone({ setHeaders: { Authorization: `Bearer ${token}` } });
}
