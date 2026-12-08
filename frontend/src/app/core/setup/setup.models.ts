/**
 * Phase 12B — the Setup page's contract with /api/setup. Mirrors the C# records in
 * Infrastructure/Setup.
 */

export type SetupFieldType = 'text' | 'number' | 'password' | 'select' | 'checkbox';

export interface SetupFieldOption {
  value: string;
  label: string;
}

/** The field shows only while another field has this value. */
export interface SetupFieldCondition {
  field: string;
  value: string;
}

/** One input on the database step, described by the server. */
export interface SetupField {
  key: string;
  label: string;
  type: SetupFieldType;
  required: boolean;
  defaultValue?: string | null;
  hint?: string | null;
  options?: SetupFieldOption[] | null;
  visibleWhen?: SetupFieldCondition | null;
}

export interface SetupProvider {
  code: string;
  label: string;
  description: string;
  fields: SetupField[];
}

export interface SetupStatus {
  required: boolean;
  providers?: SetupProvider[] | null;
  setupKeyFile?: string | null;
}

export interface ConnectionTestResult {
  ok: boolean;
  message: string;
  serverVersion?: string | null;
  databaseExists: boolean;
  hasEngineTables: boolean;
  userCount?: number | null;
}

export type InstallStepStatus = 'pending' | 'running' | 'done' | 'failed';

export interface InstallStep {
  key: string;
  label: string;
  status: InstallStepStatus;
  detail?: string | null;
}

export interface InstallStatus {
  state: 'running' | 'succeeded' | 'failed';
  steps: InstallStep[];
  error?: string | null;
  target?: string | null;
}

export interface SetupDatabaseRequest {
  provider: string;
  values: Record<string, string>;
}

export interface SetupAdministrator {
  userName: string;
  email: string;
  fullName: string;
  password: string;
}

export interface SetupInstallRequest extends SetupDatabaseRequest {
  administrator: SetupAdministrator;
}

/** Is a field showing, given the current values (or the defaults where nothing is set)? */
export function isSetupFieldVisible(
  field: SetupField,
  provider: SetupProvider,
  values: Record<string, unknown>,
): boolean {
  const condition = field.visibleWhen;

  if (!condition) {
    return true;
  }

  const other = provider.fields.find((f) => f.key === condition.field);
  const current = values[condition.field] ?? other?.defaultValue ?? '';

  return String(current).toLowerCase() === condition.value.toLowerCase();
}
