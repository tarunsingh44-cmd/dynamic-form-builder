import { Injectable } from '@angular/core';
import { AuthTokens, CurrentUser } from './auth.models';

interface StoredSession {
  accessToken: string;
  refreshToken: string;
  accessTokenExpiresAtUtc: string;
  user: CurrentUser;
}

/**
 * Persists the session so a page refresh does not force a re-login.
 *
 * localStorage is used deliberately and its limits are accepted: it is per-browser,
 * readable by script on this origin, and the tokens it holds are worthless without
 * the server (access tokens are short-lived, refresh tokens are revocable and are
 * rotated on every use). Every access is guarded because storage throws in private
 * windows and when site data is blocked.
 */
@Injectable({ providedIn: 'root' })
export class TokenStorage {
  private static readonly Key = 'mysetu.formengine.session';

  /** In-memory mirror so the app still works when storage is unavailable. */
  private memory: StoredSession | null = null;

  read(): StoredSession | null {
    if (this.memory) {
      return this.memory;
    }

    try {
      const raw = localStorage.getItem(TokenStorage.Key);
      if (!raw) {
        return null;
      }

      const parsed = JSON.parse(raw) as StoredSession;
      if (!parsed?.accessToken || !parsed?.user) {
        return null;
      }

      this.memory = parsed;
      return parsed;
    } catch {
      return null;
    }
  }

  write(tokens: AuthTokens): void {
    const session: StoredSession = {
      accessToken: tokens.accessToken,
      refreshToken: tokens.refreshToken,
      accessTokenExpiresAtUtc: tokens.accessTokenExpiresAtUtc,
      user: tokens.user,
    };

    this.memory = session;

    try {
      localStorage.setItem(TokenStorage.Key, JSON.stringify(session));
    } catch {
      // Private window or blocked site data: the in-memory copy carries this tab.
    }
  }

  patchUser(user: CurrentUser): void {
    const current = this.read();
    if (!current) {
      return;
    }

    const next: StoredSession = { ...current, user };
    this.memory = next;

    try {
      localStorage.setItem(TokenStorage.Key, JSON.stringify(next));
    } catch {
      /* ignore */
    }
  }

  clear(): void {
    this.memory = null;

    try {
      localStorage.removeItem(TokenStorage.Key);
    } catch {
      /* ignore */
    }
  }
}
