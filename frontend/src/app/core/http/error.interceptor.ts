import { HttpErrorResponse, HttpEvent, HttpHandlerFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { Observable, catchError, throwError } from 'rxjs';
import { ApiError, ApiResponse } from '../models/api.models';
import { NotificationService } from '../ui/notification.service';

/**
 * Turns every transport failure into a single ApiError type and surfaces it once.
 *
 * Field-level validation is NOT toasted: the component binds those messages onto
 * the offending form controls, which is where the user is looking.
 */
export function errorInterceptor(
  req: HttpRequest<unknown>,
  next: HttpHandlerFn,
): Observable<HttpEvent<unknown>> {
  const notifications = inject(NotificationService);

  return next(req).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse)) {
        return throwError(() => error);
      }

      const apiError = toApiError(error);

      const silent =
        apiError.isValidation ||
        apiError.status === 401 ||
        req.url.endsWith('app-config.json') ||
        // Phase 12B: the Setup page shows its errors in place, and polls while the API restarts.
        req.url.includes('/setup/');

      if (!silent) {
        notifications.error(apiError.message);
      }

      return throwError(() => apiError);
    }),
  );
}

function toApiError(error: HttpErrorResponse): ApiError {
  // Network / CORS / server unreachable: status 0, no body.
  if (error.status === 0) {
    return new ApiError(
      'network_error',
      'Cannot reach the server. Check your connection and try again.',
      0,
    );
  }

  const body = error.error as ApiResponse<unknown> | string | null;

  if (body && typeof body === 'object' && 'error' in body && body.error) {
    return new ApiError(
      body.error.code,
      body.error.message,
      error.status,
      body.error.fieldErrors,
      body.error.traceId,
    );
  }

  const fallback: Record<number, string> = {
    401: 'Your session has expired. Please sign in again.',
    403: 'You do not have permission to do that.',
    404: 'The requested item was not found.',
    409: 'That change conflicts with the current state.',
    413: 'The file is too large.',
    500: 'Something went wrong on the server.',
    503: 'The service is temporarily unavailable.',
  };

  return new ApiError(
    `http_${error.status}`,
    fallback[error.status] ?? error.message ?? 'Request failed.',
    error.status,
  );
}
