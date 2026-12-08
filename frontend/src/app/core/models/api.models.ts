/**
 * Mirrors the server's ApiResponse<T> envelope. Only api.client.ts ever sees this
 * type — every feature receives the unwrapped payload.
 */
export interface ApiResponse<T> {
  success: boolean;
  data?: T;
  error?: ApiErrorBody;
  timestampUtc: string;
}

export interface ApiErrorBody {
  code: string;
  message: string;
  fieldErrors?: Record<string, string[]>;
  traceId?: string;
}

export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
  hasNext: boolean;
  hasPrevious: boolean;
}

export interface PagedRequest {
  page?: number;
  pageSize?: number;
  search?: string | null;
  sortBy?: string | null;
  sortDescending?: boolean;
}

/**
 * Normalised failure used across the app. Components read `fieldErrors` to attach
 * server-side validation messages onto the matching reactive form controls.
 */
export class ApiError extends Error {
  constructor(
    readonly code: string,
    message: string,
    readonly status: number,
    readonly fieldErrors?: Record<string, string[]>,
    readonly traceId?: string,
  ) {
    super(message);
    this.name = 'ApiError';
  }

  get isUnauthorized(): boolean {
    return this.status === 401;
  }

  get isForbidden(): boolean {
    return this.status === 403;
  }

  get isValidation(): boolean {
    return this.status === 400 && !!this.fieldErrors;
  }
}
