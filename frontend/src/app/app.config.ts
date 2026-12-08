import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
  provideZoneChangeDetection,
} from '@angular/core';
import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { provideRouter, withComponentInputBinding, withInMemoryScrolling } from '@angular/router';
import { MAT_FORM_FIELD_DEFAULT_OPTIONS } from '@angular/material/form-field';
import {
  DateAdapter,
  MAT_DATE_FORMATS,
  MAT_DATE_LOCALE,
  provideNativeDateAdapter,
} from '@angular/material/core';
import { routes } from './app.routes';
import { AppConfigService } from './core/config/app-config';
import {
  DAY_FIRST_DATE_FORMATS,
  DayFirstDateAdapter,
} from './core/forms/day-first-date-adapter';
import { authInterceptor } from './core/http/auth.interceptor';
import { errorInterceptor } from './core/http/error.interceptor';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZoneChangeDetection({ eventCoalescing: true }),

    provideRouter(
      routes,
      withComponentInputBinding(),
      withInMemoryScrolling({ scrollPositionRestoration: 'top', anchorScrolling: 'enabled' }),
    ),

    // Interceptor order matters: auth runs first so the retry it performs after a
    // token refresh is still wrapped by the error interceptor's normalisation.
    provideHttpClient(withFetch(), withInterceptors([authInterceptor, errorInterceptor])),

    provideAnimationsAsync(),

    // Outline appearance everywhere, so the dynamic renderer's generated fields
    // look identical to the hand-written admin forms.
    { provide: MAT_FORM_FIELD_DEFAULT_OPTIONS, useValue: { appearance: 'outline' } },

    // Needed by every dynamic Date field the renderer draws. It brings in the
    // calendar's own providers; the two entries after it replace the parts of it
    // that would otherwise follow the browser's locale.
    provideNativeDateAdapter(),

    // Dates read and type as dd/MM/yyyy on every machine. MAT_DATE_LOCALE alone
    // is not enough — it fixes how a date is shown but not how typed text is
    // read, so an en-US laptop would take 06/07/2026 as 7 June. See
    // DayFirstDateAdapter for why that matters more than it looks.
    { provide: MAT_DATE_LOCALE, useValue: 'en-IN' },
    { provide: DateAdapter, useClass: DayFirstDateAdapter, deps: [MAT_DATE_LOCALE] },
    { provide: MAT_DATE_FORMATS, useValue: DAY_FIRST_DATE_FORMATS },

    // Tenant configuration is fetched before the first route resolves, so the API
    // base URL is known by the time any request is made.
    provideAppInitializer(() => inject(AppConfigService).load()),
  ],
};
