import { ConnectionTestResult, SetupProvider } from '../setup/setup.models';

/**
 * Phase 12C — Administration › Database. Mirrors the C# records in
 * Infrastructure/Setup/DatabaseAdminService.cs and MigrationNames.cs.
 */

/** One EF Core migration ("database update"). */
export interface MigrationInfo {
  id: string;
  /** Readable form of the id, e.g. "Phase 11 Module Form Tabs". */
  name: string;
  createdUtc?: string | null;
}

/** Where the connection string comes from, and whether this page may change it. */
export interface SettingsSource {
  description: string;
  file?: string | null;
  canChange: boolean;
  reason?: string | null;
}

export type MigrationJobState = 'running' | 'succeeded' | 'failed';

/** A run of pending updates started from this page. */
export interface MigrationJob {
  state: MigrationJobState;
  total: number;
  done: number;
  current?: string | null;
  error?: string | null;
  applied: string[];
  startedBy: string;
  startedAtUtc: string;
  finishedAtUtc?: string | null;
}

/** GET /api/system/database. Never carries a password. */
export interface DatabaseStatus {
  provider: string;
  providerLabel: string;
  server: string;
  database: string;
  login: string;
  source: SettingsSource;
  connected: boolean;
  connectionMessage: string;
  serverVersion?: string | null;
  applyMigrationsOnStartup: boolean;
  applied: MigrationInfo[];
  pending: MigrationInfo[];
  migrationsError?: string | null;
  /** The connection fields for this database type, as the Setup page draws them. */
  fields: SetupProvider;
  /** The current values of those fields, passwords left out. */
  currentValues: Record<string, string | null>;
  migration?: MigrationJob | null;
}

export interface ChangeConnectionResult {
  restarting: boolean;
  /** Where the API now points, e.g. "SQL Server · DBHOST · formengine · login app". */
  target: string;
}

export interface ConnectionVerdict {
  tone: 'success' | 'warn' | 'danger';
  title: string;
  text: string;
  /** True only for a reachable database that has this application's tables. */
  usable: boolean;
}

/**
 * A connection test, worded for a running installation. (The API words its own
 * message for the Setup page, where an empty database is what you want.)
 */
export function describeConnectionTest(result: ConnectionTestResult, database: string): ConnectionVerdict {
  if (!result.ok) {
    return { tone: 'danger', title: 'Connection failed', text: result.message, usable: false };
  }

  if (!result.databaseExists) {
    return {
      tone: 'danger',
      title: 'Database not found',
      text: `The server answered, but the database '${database}' does not exist on it.`,
      usable: false,
    };
  }

  if (!result.hasEngineTables) {
    return {
      tone: 'warn',
      title: "Not this application's database",
      text: `Connected, but '${database}' does not have this application's tables, so it is not this installation.`,
      usable: false,
    };
  }

  const users = result.userCount ?? null;

  return {
    tone: 'success',
    title: 'Connection works',
    text:
      users === null
        ? `Connected to '${database}'. It has this application's tables.`
        : `Connected to '${database}'. It has this application's tables and ${users} user${users === 1 ? '' : 's'}.`,
    usable: true,
  };
}
