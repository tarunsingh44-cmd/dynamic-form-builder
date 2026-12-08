# Phase 12D — Oracle as a third database

## What this phase adds

1. **Oracle works with the same code.** `Database:Provider` can now be `Oracle`, as
   well as `PostgreSQL` (the default) and `SqlServer`. Oracle has its own migrations
   project, `MySetu.FormEngine.Migrations.Oracle`, like SQL Server.
2. **Oracle Database 19c or newer.** The SQL is written for 19c, so one set of
   migrations runs on 19c, 21c and 23ai.
3. **The Setup page offers Oracle** as a third card (server, port, service name,
   schema, password). The Database page shows and changes an Oracle connection the
   same way as the other two.
4. **PostgreSQL and SQL Server are untouched.** Their models do not change, so they
   need no migration for this phase.
5. **No new permissions.** Administrators need nothing new.

Also in this phase, a fix on the Database page: when the connection was saved by
the Setup page or the Database page, the page now always says so (it showed
"MemoryConfigurationProvider" in one case), and Change connection stays available.

## How it works

The model is still written once, in PostgreSQL's terms. When the provider is
Oracle, `OracleConventions` adapts it; the rules themselves are in
`OracleDialect`, which has no EF Core in it so the smoke checks can test it.

| Written for PostgreSQL | On Oracle |
|---|---|
| `jsonb` columns (answers, rules, options …) | `NCLOB`. Nothing queries inside the JSON; rules, formulas and validation run in C#. |
| `timestamptz` | `TIMESTAMP(7) WITH TIME ZONE` |
| `bool` | `NUMBER(1)`, also on 23ai, so the same tables work on every version |
| Text with no length (only ASP.NET Identity's columns) | `NVARCHAR2(2000)`, or `NVARCHAR2(450)` in a key or index. Never `NCLOB`, because Oracle cannot compare an `NCLOB` with `=`, and Identity does that in every user update and permission check. |
| `''` (an empty text) | Oracle stores it as `NULL`. Text columns therefore allow `NULL` on Oracle (otherwise an empty required text would fail with ORA-01400). The API still checks required values, and puts `""` back when it reads a record. |
| Unique index "among the rows not deleted" (`WHERE is_deleted = false`) | Oracle has no filtered indexes. Each such index gets virtual columns, for example `code_live`, that hold the value for live rows and `NULL` for deleted ones. The unique index is on those, and Oracle leaves rows with all-`NULL` keys out of an index. Same result: a deleted module's code can be used again. |
| `employee_code IS NOT NULL` unique index | Not needed: Oracle already lets many rows have `NULL`. |
| Check constraint `(form_row_id IS NULL) <> (parent_field_id IS NULL)` | Written out as two cases, with quoted names. |
| Cascade delete paths SQL Server refuses | The same rule as SQL Server: they become `NO ACTION` in the database and EF Core cascades for loaded rows. Oracle would allow them, but one rule for both keeps the behaviour identical. |
| Lower-case table and column names | Oracle keeps lower case only in double quotes. EF Core quotes every name, so this is automatic. In your own SQL, write `"form_submissions"`, not `form_submissions`. |

Two code paths had database-specific SQL:

- **Search boxes** already use `LIKE` on `lower(column)` (Phase 12A). This works on
  Oracle as it is.
- **Reference numbers.** Oracle gets the same allocation in PL/SQL
  (`OracleSequence.cs`). It locks the form's row, reads the highest number for the
  code, and then updates the counter or inserts it. Two people pressing Submit at
  the same moment still get 42 and 43.

`UseOracleSQLCompatibility(DatabaseVersion19)` tells the provider to write 19c SQL.
It is called by name (the enum has moved between provider versions). If the
provider ever drops it, the API stops at startup and says so, rather than creating
23ai-only column types.

## Install this phase (your existing project)

1. Stop the API and Angular.
2. Extract the Phase 12D zip into the project folder (the one with `README.md`,
   `backend` and `frontend`), replacing files.
3. From `backend`:

   ```
   dotnet sln add src/MySetu.FormEngine.Migrations.Oracle/MySetu.FormEngine.Migrations.Oracle.csproj
   dotnet build
   ```

   `dotnet sln add` only makes the new project show in Visual Studio. `dotnet build`
   downloads the Oracle provider package (`Oracle.EntityFrameworkCore` 9.23.26301,
   which brings ODP.NET with it). The Oracle client is fully managed: nothing else
   to install on the server.
4. Start the API as usual. **Do not add a PostgreSQL or SQL Server migration.**
   Nothing changed for them, and one would come out empty.

## Run on Oracle

1. **The DBA creates the schema (once).** The application never creates Oracle
   users. Connected as a DBA to the right pluggable database (for example
   `ORCLPDB1`), replace the three values in angle brackets and run:

   ```sql
   CREATE USER <schema_name> IDENTIFIED BY "<password>"
     DEFAULT TABLESPACE <tablespace>
     QUOTA UNLIMITED ON <tablespace>;

   GRANT CREATE SESSION, CREATE TABLE, CREATE SEQUENCE, CREATE VIEW,
         CREATE PROCEDURE, CREATE TRIGGER TO <schema_name>;
   ```

   `CREATE SEQUENCE` is needed because Identity's claim tables use identity
   columns. The API signs in as this user and creates its tables in this schema.

2. **Create the Oracle baseline migration (once).** From `backend`:

   ```
   dotnet ef migrations add InitialCreate --project src/MySetu.FormEngine.Migrations.Oracle --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=Oracle
   ```

   No Oracle connection is needed for this step, and it works on a machine where
   Setup has not run yet (the API gives `dotnet ef` a placeholder connection string
   when none is configured). If it complains about an existing connection string of
   another database, add an Oracle-shaped one after the provider:
   `--ConnectionStrings:Default="User Id=formengine;Password=x;Data Source=localhost:1521/FREEPDB1"`.

3. **Point the API at Oracle.** Either use the Setup page on a new installation
   (choose **Oracle**), or in `appsettings.Development.json` (or `appsettings.json`
   on a server):

   ```json
   "Database": { "Provider": "Oracle" },
   "ConnectionStrings": {
     "Default": "User Id=<schema_name>;Password=<password>;Data Source=<host>:1521/<service_name>"
   }
   ```

   `Data Source` can also be a TNS alias from `tnsnames.ora` or a full
   `(DESCRIPTION=…)`. The Database page then shows that text as the server.

4. **Start the API.** It applies the migrations and seeds roles, permissions and
   the admin user from `Seed:*`, the same as on the other databases.

5. **Load the reference data,** exactly as on PostgreSQL:

   ```
   node tools/seed/seed.mjs --api http://localhost:5080 --password <admin password>
   ```

6. **Verify.** Open `db/phase12d_oracle_verify.sql` in SQL Developer (or SQLcl /
   SQL*Plus), sign in as the application's schema and run it as a script (F5).
   Every line should start with PASS and the last line should say
   ALL CHECKS PASSED. It checks:
   - the tables, the virtual `_live` columns and the unique indexes on them;
   - the check constraint and the delete rules;
   - the column types, including `NUMBER(1)` for yes/no columns;
   - that a deleted module's code can be reused but two live ones cannot;
   - that an empty text is accepted;
   - the reference-number PL/SQL, on throw-away rows that are rolled back.

To go back, set `Database:Provider` to the other database and restore its
connection string. Changing the provider never copies data.

## Try it on a developer machine (Docker)

If the client's Oracle is not reachable yet, Oracle Database Free runs in Docker:

```
docker run -d --name oracle-free -p 1521:1521 -e ORACLE_PWD=<a password you choose> container-registry.oracle.com/database/free:latest
docker logs -f oracle-free
```

Wait for `DATABASE IS READY TO USE!`, then create the schema from step 1:

```
docker exec -it oracle-free sqlplus sys/<the same password>@//localhost:1521/FREEPDB1 as sysdba
```

Use `DEFAULT TABLESPACE USERS QUOTA UNLIMITED ON USERS`, and in the connection
string `Data Source=localhost:1521/FREEPDB1`. Oracle Database Free is 23ai, so it
also proves that the 19c-compatible SQL runs on 23ai. Test on the client's own
version before go-live.

## Settings

| Key | Values | Default |
|---|---|---|
| `Database:Provider` | `PostgreSQL` (also `postgres`, `npgsql`), `SqlServer` (also `SQL Server`, `mssql`, `AzureSql`), `Oracle` (also `OracleDB`, `odp`) | `PostgreSQL` |
| `ConnectionStrings:Default` | The connection string for that database | — |
| `Seed:ApplyMigrationsOnStartup` | `true` / `false` | `true` |

## Good to know

- **Versions:** Oracle Database 19c, 21c or 23ai. 12c and 18c are not supported.
- **Updates are not all-or-nothing on Oracle.** Oracle commits every table change
  as it runs, so an update that fails half way is not rolled back. Take a backup
  (for example a Data Pump export) before applying updates. The Database page
  already asks you to confirm a backup.
- **One API applies updates.** On Oracle, two API instances starting at the same
  moment could both try to apply the same update. With more than one instance, set
  `Seed:ApplyMigrationsOnStartup` to `false` on all but one, or apply updates from
  the Database page.
- **Empty text.** Oracle cannot tell an empty text from no text. The API reads a
  whole record back with `""` where the field is declared as text, so screens and
  rules see what was saved. In SQL you write yourself, an empty text is `NULL`:
  use `IS NULL`, not `= ''`.
- **The `_live` columns** are virtual: Oracle computes them, they take no space,
  and the API never writes them. Do not drop them; reporting tools can ignore them.
- **Unicode:** text columns are `NVARCHAR2`/`NCLOB`, which use the national
  character set (AL16UTF16 by default), so any language is stored correctly
  whatever the database character set is.
- **Older verify scripts:** `db/phase1…11_verify.sql` are PostgreSQL scripts and
  `db/phase12a_sqlserver_verify.sql` is for SQL Server. For Oracle, use
  `db/phase12d_oracle_verify.sql`.

## Every later phase that changes the model

Add the migration once per database, with the same name:

```
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Migrations.SqlServer --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=SqlServer
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Migrations.Oracle --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=Oracle
```

Only for the databases you actually use.

## What changed in code

| Area | File |
|---|---|
| Provider setting | `Infrastructure/Persistence/DatabaseProviders.cs`: `Oracle`, its migrations assembly and EF provider name |
| Registration | `Infrastructure/DependencyInjection.cs`: `UseOracle` branch; `Persistence/OracleCompatibility.cs` (new: 19c SQL) |
| Model adaptation | `Persistence/Conventions/OracleConventions.cs` (new, applies the rules), `OracleDialect.cs` (new, the rules, EF-free), `ProviderConventions.cs` (calls them for Oracle) |
| Empty text | `Persistence/Interceptors/OracleEmptyTextInterceptor.cs` (new, registered only for Oracle) |
| Reference numbers | `Submissions/OracleSequence.cs` (new, PL/SQL); `SubmissionService.NextSequenceAsync` uses it on Oracle |
| Setup and Database pages | `Setup/DatabaseSetupCatalog.cs` (Oracle card and connection string), `DatabaseConnectionTester.cs` (Oracle connection and table check), `DatabaseInstaller.cs` (message names the right migrations project) |
| Settings source fix | `Setup/SetupSettingsStore.cs` (marks the saved settings), `Setup/DatabaseAdminService.cs` (recognises them) |
| dotnet ef before Setup | `Api/Program.cs` (one block): under `dotnet ef`, with no connection string, a placeholder from `DatabaseProviders.DesignTimeConnectionString` so the normal API (and its DbContext) is built instead of the Setup host |
| Packages | `Directory.Packages.props`, `Infrastructure.csproj`: `Oracle.EntityFrameworkCore` |
| Oracle migrations | `src/MySetu.FormEngine.Migrations.Oracle` (new project, referenced by the API) |
| Smoke checks | 28 new checks; `OracleDialect.cs` and `OracleCompatibility.cs` linked |
| Database | `db/phase12d_oracle_verify.sql` |

Angular has no changes: the Setup page draws whatever databases the API offers.

## Verified in the sandbox

- **Smoke checks:** 328/328 pass (300 earlier plus 28 new). They cover the provider
  names, every Oracle translation, the `_live` column names, the text lengths, the
  EZConnect address both ways (TNS aliases and descriptors too) and the
  compatibility call against four shapes of provider.
- **Type check:** all new and changed Oracle code type-checks with nullable
  warnings on, against EF Core 9, Oracle.EntityFrameworkCore 9 and ODP.NET
  signatures taken from their documentation. A deliberately broken call was
  caught, as a negative control.
- **Setup page, in the browser:** three database cards; Oracle shows server, port
  (1521), service name, schema and password, at desktop and phone width; the
  Setup page's own 42 checks still pass.
- **Database page, in the browser:** the 70 Phase 12C checks still pass.
- **Connection details:** 21 checks on the Oracle connection string: built from
  the fields and read back, a password with `;`, `=` and quotes, timeouts, TNS
  alias and descriptor, password never shown.
- **Not run here: a live Oracle.** The sandbox cannot download Oracle or NuGet
  packages. The steps above plus the verify script are the Oracle test. Watch
  these first:
  1. the first `dotnet ef migrations add` and the first start (table creation);
  2. sign in, change a user, change a role (Identity on Oracle);
  3. submit a form twice quickly (reference numbers);
  4. save a form with an empty optional text, open it again;
  5. delete a module and create a new one with the same code.
