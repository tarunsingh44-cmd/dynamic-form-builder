# Phase 12A — Choose the database: PostgreSQL or SQL Server

## What this phase adds

1. **One setting picks the database.** `Database:Provider` is `PostgreSQL` (the
   default) or `SqlServer`. The connection string stays in
   `ConnectionStrings:Default`, as before.
2. **PostgreSQL is untouched.** Without the setting the engine behaves exactly as
   in Phase 11. The PostgreSQL model is unchanged, so **no PostgreSQL migration is
   needed** for this phase.
3. **SQL Server works with the same code.** It has its own migrations project,
   `MySetu.FormEngine.Migrations.SqlServer`. The API creates the database, applies
   the migrations and seeds the admin at startup, the same way it does on PostgreSQL.

Phase 12B adds the browser Setup page that writes this setting. Oracle comes later,
when a client needs it.

## How it works

There is one model and one set of entity configurations. They are still written in
PostgreSQL's terms. When the provider is SQL Server, `ProviderConventions` adapts
the few spots that are not valid there. On PostgreSQL it does nothing.

| Written for PostgreSQL | On SQL Server |
|---|---|
| `jsonb` columns (answers, rules, options …) | `nvarchar(max)`. Nothing queries inside the JSON; rules, formulas and validation run in C#. |
| `timestamptz` | `datetimeoffset` |
| Index filter `is_deleted = false` | `[is_deleted] = 0` |
| A unique index lets many rows have NULL (many drafts with no reference number yet) | `AND [reference_number] IS NOT NULL` is added to the filter, because SQL Server allows only one NULL |
| Check constraint `(form_row_id IS NULL) <> (parent_field_id IS NULL)` | Written out as two cases. T-SQL cannot compare two conditions. |
| Cascade delete form → field (a second path beside form → section → row → field), table → its columns, user → manager | SQL Server refuses these (multiple cascade paths or a cycle). They become `NO ACTION` in the database, and EF Core cascades for loaded rows. The only place the engine hard-deletes these rows (saving a form's structure) loads them first; forms are soft-deleted and users are never deleted. |

Two code paths had PostgreSQL-only SQL:

- **Search boxes.** `ILIKE` is replaced by `LIKE` on `lower(column)` with a
  lower-cased term. Search is case-insensitive on every database and gives the
  same results as before on PostgreSQL.
- **Reference numbers.** The PostgreSQL statement (`INSERT … ON CONFLICT …
  RETURNING`) is kept as it was. SQL Server gets the same allocation in T-SQL:
  the peer counters are read under `UPDLOCK, HOLDLOCK`, then the row is updated, or
  inserted if it is new. Two people pressing Submit at the same moment still get
  42 and 43.

The model is cached per provider. A process that opens both kinds of database,
which the Phase 12B Setup page will do, never mixes them up.

## Install (your existing PostgreSQL setup)

1. Stop the API and Angular.
2. Extract the Phase 12A zip into the project folder (the one with `README.md`,
   `backend` and `frontend`), replacing files.
3. From `backend`:

   ```
   dotnet sln add src/MySetu.FormEngine.Migrations.SqlServer/MySetu.FormEngine.Migrations.SqlServer.csproj
   dotnet build
   ```

   `dotnet sln add` only makes the new project show in Visual Studio. The build
   works without it. `dotnet build` downloads the SQL Server provider package.
4. Start the API as usual. **Do not add a PostgreSQL migration.** Nothing changed
   for PostgreSQL, and one would come out empty.

## Run on SQL Server

1. **Create the SQL Server baseline migration (once).** From `backend`:

   ```
   dotnet ef migrations add InitialCreate --project src/MySetu.FormEngine.Migrations.SqlServer --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=SqlServer
   ```

   Everything after the lone `--` goes to the API's configuration. No SQL Server
   connection is needed for this step. If it ever complains about the connection
   string, add a SQL Server-shaped one after the provider:
   `--ConnectionStrings:Default="Server=.;Database=formengine;Trusted_Connection=True"`.

2. **Point the API at SQL Server.** In `appsettings.Development.json` (or
   `appsettings.json` on a server):

   ```json
   "Database": { "Provider": "SqlServer" },
   "ConnectionStrings": {
     "Default": "Server=localhost;Database=formengine;Trusted_Connection=True;TrustServerCertificate=True"
   }
   ```

   Other connection string forms:

   | Where | Connection string |
   |---|---|
   | Local, Windows login | `Server=localhost;Database=formengine;Trusted_Connection=True;TrustServerCertificate=True` |
   | Server, SQL login | `Server=SQLHOST,1433;Database=formengine;User Id=formengine;Password=…;TrustServerCertificate=True` |
   | Azure SQL | `Server=tcp:<name>.database.windows.net,1433;Database=formengine;User ID=…;Password=…;Encrypt=True` |

   `TrustServerCertificate=True` is for servers with a self-signed certificate (a
   local install). Leave it out when the server has a proper certificate.

3. **Start the API.** It creates the database if the login has the right to,
   applies the migrations and seeds roles, permissions and the admin user from
   `Seed:*`.

4. **Load the reference data,** exactly as on PostgreSQL:

   ```
   node tools/seed/seed.mjs --api http://localhost:5080 --password <admin password>
   ```

5. **Verify.** Open `db/phase12a_sqlserver_verify.sql` in SSMS or Azure Data
   Studio, connect to the new database and run it. Every row should say PASS. It
   checks:
   - the tables and the translated filters;
   - the check constraint and the delete rules;
   - the column types;
   - the reference-number T-SQL itself. This runs against two throw-away forms
     inside a transaction that is rolled back.

To go back to PostgreSQL, remove the `Database` section (or set it to
`PostgreSQL`) and restore the PostgreSQL connection string.

## Every later phase that changes the model

Add the migration once per database, with the same name:

```
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Migrations.SqlServer --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=SqlServer
```

## Settings

| Key | Values | Default |
|---|---|---|
| `Database:Provider` | `PostgreSQL` (also `postgres`, `npgsql`), `SqlServer` (also `SQL Server`, `mssql`, `AzureSql`) | `PostgreSQL` |
| `ConnectionStrings:Default` | The connection string for that database | — |
| `Seed:ApplyMigrationsOnStartup` | `true` / `false`. Turn it off to run migrations from a pipeline instead. | `true` |

An unknown provider stops the API at startup with a message that says what to
write. A typo never silently opens a different database.

## Good to know

- **SQL Server version:** SQL Server 2016 or newer. 2019, 2022 or Azure SQL is
  recommended.
- **Readers and writers:** turn on `READ_COMMITTED_SNAPSHOT` on a busy SQL Server
  database so readers do not wait for writers. Azure SQL has it on already.

  ```sql
  ALTER DATABASE formengine SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
  ```

- **No data copy:** changing the provider does not copy data from one database
  to the other. Each database is its own installation.
- **Older verify scripts:** `db/phase1…11_verify.sql` are PostgreSQL scripts. For
  SQL Server, use `db/phase12a_sqlserver_verify.sql`.

## What changed in code

| Area | File |
|---|---|
| Provider setting | `Infrastructure/Persistence/DatabaseProviders.cs` (new) |
| Registration | `Infrastructure/DependencyInjection.cs`: `UseSqlServer` or `UseNpgsql` by setting; model cache per provider |
| Model adaptation | `Persistence/Conventions/ProviderConventions.cs` (new, applies the rules) and `SqlServerDialect.cs` (new, the rules themselves, EF-free); one line at the end of `AppDbContext.OnModelCreating` |
| Model cache | `Persistence/ProviderAwareModelCacheKeyFactory.cs` (new) |
| Search | `UserAdminService`, `MasterDataService`, `ModuleService`, `FormDefinitionService`, `WorkflowService`, `SubmissionService`: `ILike` → `Like(lower(…))` |
| Reference numbers | `SubmissionService.NextSequenceAsync`: T-SQL statement for SQL Server |
| Packages | `Directory.Packages.props`, `Infrastructure.csproj`: `Microsoft.EntityFrameworkCore.SqlServer` |
| SQL Server migrations | `src/MySetu.FormEngine.Migrations.SqlServer` (new project, referenced by the API) |
| Smoke checks | 23 new checks; `DatabaseProviders.cs` and `SqlServerDialect.cs` linked like the snake_case namer |
| Database | `db/phase12a_sqlserver_verify.sql` |

## Verified in the sandbox

- **Smoke checks:** 294/294 pass (271 earlier plus 23 new), 0 warnings with
  warnings-as-errors. The new checks cover:
  - provider names;
  - each SQL Server translation;
  - the cascade choice on the engine's real foreign keys. Exactly form → field,
    table → column and user → manager stop cascading; the chain form → section →
    row → field keeps cascading. Diamonds, cycles and parallel keys are checked
    too.

  A deliberately broken ordering made the cascade checks fail, as a negative
  control.
- **Type check:** the new EF-facing code (provider switch, conventions, model cache
  key, counter selection) type-checks with nullable warnings on against the EF Core
  9 API signatures, which were checked against the EF Core 9 docs and source. Every changed
  C# file parses cleanly.
- **On PostgreSQL:**
  - the new search (`lower(col) LIKE`) matched the old `ILIKE` in 42 of 42
    term/value combinations;
  - the spelled-out check constraint matched the original in all four NULL
    combinations.
- **T-SQL:** each statement of the reference-number T-SQL parses as T-SQL.
- **Not run here:** a live SQL Server. The sandbox cannot download SQL Server or
  NuGet packages. Steps 1–5 above plus the verify script are the SQL Server test.
