import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { ApiClient } from '../http/api.client';
import { AuthTokens, ChangePasswordRequest, CurrentUser, LoginRequest } from './auth.models';
import { TokenStorage } from './token-storage';

/**
 * Session state as signals, so templates and guards read the current user without
 * subscriptions. This is the only place that knows how a session starts or ends.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly api = inject(ApiClient);
  private readonly storage = inject(TokenStorage);
  private readonly router = inject(Router);

  private readonly userState = signal<CurrentUser | null>(null);
  private readonly accessTokenState = signal<string | null>(null);

  readonly user = this.userState.asReadonly();
  readonly isAuthenticated = computed(() => this.userState() !== null);
  readonly mustChangePassword = computed(() => this.userState()?.mustChangePassword === true);

  private readonly permissionSet = computed(
    () => new Set(this.userState()?.permissions ?? []),
  );

  constructor() {
    this.restore();
  }

  /** Rehydrates from storage on app start; no network call needed. */
  private restore(): void {
    const session = this.storage.read();
    if (!session) {
      return;
    }

    this.accessTokenState.set(session.accessToken);
    this.userState.set(session.user);
  }

  get accessToken(): string | null {
    return this.accessTokenState() ?? this.storage.read()?.accessToken ?? null;
  }

  get refreshToken(): string | null {
    return this.storage.read()?.refreshToken ?? null;
  }

  login(request: LoginRequest): Observable<AuthTokens> {
    return this.api
      .post<AuthTokens>('/auth/login', request)
      .pipe(tap((tokens) => this.applyTokens(tokens)));
  }

  /** Used by the interceptor when an access token has expired. */
  refresh(): Observable<AuthTokens> {
    return this.api
      .post<AuthTokens>('/auth/refresh', { refreshToken: this.refreshToken ?? '' })
      .pipe(tap((tokens) => this.applyTokens(tokens)));
  }

  /** Re-reads roles/permissions from the server, e.g. after an admin change. */
  loadCurrentUser(): Observable<CurrentUser> {
    return this.api.get<CurrentUser>('/auth/me').pipe(
      tap((user) => {
        this.userState.set(user);
        this.storage.patchUser(user);
      }),
    );
  }

  changePassword(request: ChangePasswordRequest): Observable<unknown> {
    return this.api.post('/auth/change-password', request);
  }

  /** Best-effort server revoke, then always clear locally and go to /login. */
  logout(redirect = true): void {
    const token = this.refreshToken;

    if (token) {
      this.api.post('/auth/logout', { refreshToken: token }).subscribe({
        error: () => undefined,
      });
    }

    this.clearSession();

    if (redirect) {
      void this.router.navigate(['/login']);
    }
  }

  clearSession(): void {
    this.storage.clear();
    this.userState.set(null);
    this.accessTokenState.set(null);
  }

  hasPermission(permission: string): boolean {
    return this.permissionSet().has(permission);
  }

  hasAnyPermission(permissions: readonly string[]): boolean {
    if (permissions.length === 0) {
      return true;
    }

    const granted = this.permissionSet();
    return permissions.some((permission) => granted.has(permission));
  }

  hasRole(role: string): boolean {
    return (this.userState()?.roles ?? []).some(
      (candidate) => candidate.toLowerCase() === role.toLowerCase(),
    );
  }

  private applyTokens(tokens: AuthTokens): void {
    this.storage.write(tokens);
    this.accessTokenState.set(tokens.accessToken);
    this.userState.set(tokens.user);
  }
}
