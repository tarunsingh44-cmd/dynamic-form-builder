import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/**
 * Runtime configuration, fetched from /app-config.json before the app bootstraps.
 *
 * Deliberately runtime and not a build-time environment file: the same compiled
 * bundle is deployed to every tenant, and each tenant's nginx serves its own
 * app-config.json. No rebuild per tenant, no API URL baked into JavaScript.
 */
export interface AppConfig {
  apiBaseUrl: string;
  appName: string;
  tenantName: string;
  accessTokenRefreshSkewSeconds: number;
  featureFlags: Record<string, boolean>;
}

const FALLBACK_CONFIG: AppConfig = {
  apiBaseUrl: '/api',
  appName: 'mySetu Form Engine',
  tenantName: '',
  accessTokenRefreshSkewSeconds: 60,
  featureFlags: {},
};

@Injectable({ providedIn: 'root' })
export class AppConfigService {
  private readonly http = inject(HttpClient);
  private readonly state = signal<AppConfig>(FALLBACK_CONFIG);

  readonly config = this.state.asReadonly();

  get apiBaseUrl(): string {
    return this.state().apiBaseUrl.replace(/\/+$/, '');
  }

  get appName(): string {
    return this.state().appName;
  }

  get tenantName(): string {
    return this.state().tenantName;
  }

  isEnabled(flag: string): boolean {
    return this.state().featureFlags?.[flag] === true;
  }

  /** Called by provideAppInitializer; a missing file falls back to same-origin /api. */
  async load(): Promise<void> {
    try {
      const loaded = await firstValueFrom(
        this.http.get<Partial<AppConfig>>('app-config.json', {
          headers: { 'Cache-Control': 'no-cache' },
        }),
      );

      this.state.set({ ...FALLBACK_CONFIG, ...loaded } as AppConfig);
    } catch {
      console.warn('[AppConfig] app-config.json not found, using same-origin defaults.');
      this.state.set(FALLBACK_CONFIG);
    }
  }
}
