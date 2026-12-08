# Phase 12B — Setup page for a new installation

## What this phase adds

A new server no longer needs anyone to edit `appsettings.json` or run migrations by
hand. Start the API without a connection string, open the app in a browser, and
the Setup page walks through four steps:

1. **Setup key**: a one-time key the API prints when it starts.
2. **Database**: PostgreSQL or SQL Server and the connection details, then
   **Test connection**.
3. **Administrator**: user name, full name, email and password for the first
   administrator.
4. **Install**: live progress through these steps:
   1. connect;
   2. create the database and tables (each migration is listed as it is applied);
   3. add roles, permissions and the administrator;
   4. save the settings;
   5. restart the API.

When it finishes, the API restarts on the new database and the page offers
**Go to sign in**. From then on the Setup page is closed for good.

**Existing installations are not affected.** The Setup page only exists while the
API has no `ConnectionStrings:Default` from any source. Every deployment from
before this phase has one, so it never sees the page. No database migration is
needed for this phase.

## How it is protected

The server checks every rule below itself. Nothing the browser says is trusted.

- **No database, no engine.** When there is no connection string, the API starts
  in setup mode. It registers only the Setup API: no DbContext, no Identity and
  no controllers. Every other `/api` call answers `503 setup_required`.
- **One-time setup key.**
  - The key is printed in the API's log at startup and saved in
    `App_Data/setup-key.txt`. Only someone who can see the server's console or
    files can read it.
  - Every Setup call except the status needs the key in the `X-Setup-Key` header.
  - Five wrong keys lock the page for 15 minutes.
  - The key is deleted when setup succeeds.
- **Checked again on Install.** The install request is validated on the server,
  and the connection is tested again, whatever the page showed. The
  administrator password is checked against the API's own Identity rules before
  anything is installed.
- **Connection strings come from the driver's own builder.** Strings are built
  with `NpgsqlConnectionStringBuilder` or `SqlConnectionStringBuilder`. A `;` in a
  server name or password cannot add a setting.
- **The password is encrypted on disk.**
  - The saved settings use ASP.NET Core Data Protection.
  - On Windows the encryption keys are themselves protected with DPAPI for the
    machine, so a copy of the folder is useless on another server.
  - On Linux the keys sit beside the settings; restrict the folder to the account
    the API runs as.
- **The password is never sent back.** The status call carries no install
  details, and the summary on the page never shows a password.
- **HTTPS.** Outside Development the setup host redirects to HTTPS, like the
  normal API.

## What it saves

The files go in `App_Data` under the API folder:

| File | What |
|---|---|
| `database.settings.json` | The database type and the encrypted connection string |
| `keys/` | The encryption keys for the connection string |
| `setup-key.txt` | Only while setup is unfinished |

At startup the API loads `database.settings.json` above `appsettings*.json` and
user secrets, and below environment variables and the command line. An operator
can still override it with `ConnectionStrings__Default`.

If a redeploy replaces the whole API folder, keep these files elsewhere by setting
`Setup:DataDirectory`, for example as the environment variable
`Setup__DataDirectory=D:\mySetu\formengine-data`. The account the API runs as (the
IIS app pool identity, the service account) needs write access to that folder.

If the settings can no longer be decrypted (copied to another server, or the
`keys` folder deleted), the API stops at startup and says so. Delete
`database.settings.json` to run the Setup page again.

## After Install: the restart

The API stops itself three seconds after setup finishes.

- **IIS, a Windows service, systemd and Docker** start it again by themselves.
- **With `dotnet run`,** start it again by hand. The page waits, and says so after
  about 30 seconds.

On restart the API finds the saved settings and runs normally.

## Install this phase

1. Stop the API and Angular.
2. Extract the Phase 12B zip into the project folder (the one with `README.md`,
   `backend` and `frontend`), replacing files.
3. From `backend`, run `dotnet build`. There are no new packages and no migration.
4. From `frontend`, run `npm start`.

Your current setup keeps working as before, because it has a connection string.

## Try the Setup page on your machine

1. In `backend/src/MySetu.FormEngine.Api/appsettings.Development.json`, set
   `"Default": ""` under `ConnectionStrings`, and remove (or comment out) the
   `Database` section. An empty value here also hides the one in
   `appsettings.json`.
2. `dotnet run --project src/MySetu.FormEngine.Api`. The console shows
   `No database is configured ... setup key: XXXX-XXXX-XXXX-XXXX-XXXX`.
3. Open http://localhost:4200. You are sent to `/setup`.
4. Enter the key and choose a database. A new database name, for example
   `formengine_setup`, shows how Install creates it. Test, add the administrator,
   then press Install.
5. When the API stops, run `dotnet run` again. The page continues to **Go to sign
   in**. Sign in with the administrator you just created; no password change is
   asked for.

To go back: delete `backend/src/MySetu.FormEngine.Api/App_Data/database.settings.json`
and restore your connection string.

## For SQL Server installs

The SQL Server migrations must be in the build. Create them once with the command
in Phase 12A (`dotnet ef migrations add InitialCreate --project
src/MySetu.FormEngine.Migrations.SqlServer ...`), then build or publish. If they
are missing, the Install step says exactly that and installs nothing.

## API

| Call | Who | What |
|---|---|---|
| `GET /api/setup/status` | anyone | `required`, the database choices and their fields, where the key file is. A configured API answers `required: false` and nothing else. |
| `POST /api/setup/verify-key` | key | Checks the key |
| `POST /api/setup/test-connection` | key | `{ provider, values }` → `ok`, message, server version, whether the database exists or already has the engine's tables |
| `POST /api/setup/install` | key | `{ provider, values, administrator }` → starts the install (202), or field errors (400) |
| `GET /api/setup/install` | key | Install progress: state, steps, error |

The fields for each database come from `DatabaseSetupCatalog`. The page draws
whatever it is given, so adding Oracle later is a catalog entry and a provider, not
a page change.

## What changed in code

| Area | File |
|---|---|
| Startup | `Api/Program.cs`: loads the saved settings; runs the setup host when there is no connection string; maps the status in normal mode |
| Setup host | `Api/Setup/SetupHost.cs`, `Api/Setup/SetupEndpoints.cs` (new) |
| Setup logic | `Infrastructure/Setup/` (new): `SetupService` (key, lockout, install steps), `DatabaseSetupCatalog` (fields, connection strings), `DatabaseConnectionTester`, `DatabaseInstaller` (the API's own `AddInfrastructure`, migrations one at a time, the seeder), `SetupSettingsStore` (encrypted settings), `SetupPaths` |
| Seeder | `Infrastructure/Seed/DbSeeder.cs`: `Seed:AdminMustChangePassword` (default true; the Setup page sets it false) |
| Angular | `features/setup/setup.page.*` (new), `core/setup/*` (new), `app.routes.ts` (the `/setup` route; the guards that send a new installation there), `core/http/error.interceptor.ts` (Setup errors are shown on the page, not as toasts) |
| Repository | `.gitignore`: `App_Data/` |

## Verified in the sandbox

- **Type check:** the backend type-checks against the real ASP.NET Core
  reference assemblies (Identity, Data Protection, minimal APIs), plus EF Core 9,
  Npgsql and SqlClient signatures checked against their sources. Every changed C#
  file parses cleanly. The smoke checks still pass, 294/294.
- **The real setup code, running:** the real `SetupHost`, `SetupEndpoints`,
  `SetupService`, `DatabaseSetupCatalog` and `SetupSettingsStore` ran on ASP.NET
  Core. Only the database driver and EF steps were faked. Checked:
  - the status call;
  - `503` for every other API call;
  - wrong key → `403` with the attempts left, then `429` after five, and the
    right key refused while locked;
  - a key in lower case without dashes is accepted;
  - field validation and an unknown provider;
  - a `;` in the server name or password cannot change the database.
- **Browser, 42/42 checks:** the production Angular build against that host.
  - Every address leads to `/setup`.
  - The key is checked.
  - The fields come from the server, and Windows sign-in hides user and password.
  - A failed test blocks Continue; changing a detail clears the last result.
  - An existing installation is pointed out.
  - Page-side password checks run, and the API's password rule comes back onto
    the field.
  - The summary never shows a password.
  - A failing migration stops the install with its reason, and Change details
    works.
  - Live progress, then success, then the wait for the restart, then Go to sign
    in.
  - `/setup` closes afterwards.
  - The settings file contains no readable password, and the key file is deleted.
  - The restarted API reads the connection back decrypted.
  - The database step fits a phone screen.
  - No browser errors.
- **Startup rules:**
  - an existing connection string skips setup;
  - saved settings load;
  - an environment variable still overrides them;
  - a damaged settings file, or a missing `keys` folder, stops startup with a
    clear message.
- **Not run here:** a live PostgreSQL or SQL Server install through the real EF
  Core migrations and seeder. NuGet is not available in the sandbox. Use the
  "Try the Setup page" steps above.
