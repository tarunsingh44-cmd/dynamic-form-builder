# Phase 12C — Database page (Administration › Database)

## What this phase adds

A new page, **Administration › Database**, for the people who look after the
installation. It has two cards.

**Connection**

- Database type, server, database, the login it signs in with, and the server
  version.
- Where the settings come from: `appsettings.json`, the file saved by the Setup
  page or this screen, or an environment variable.
- **Test connection.**
- **Change connection:** point the engine at the same database somewhere else,
  for example after the database has moved to another server or its password has
  changed. The API restarts to use the new details.

**Database updates**

- The updates (EF Core migrations) already applied, and the ones this version of
  the application has that the database does not, by readable name and date.
- **Apply N updates**, after you confirm there is a current backup, with live
  progress.

No database migration and no new packages are needed for this phase.

## Who can do what

There are two new permissions, in the "Administration" group of Users & Roles ›
Roles:

| Permission | Shown as | Allows |
|---|---|---|
| `system.database.read` | See the database | Open the page, Test connection, see update progress |
| `system.database.manage` | Manage the database | Apply updates, test new connection details, change the connection |

The **Administrator** role gets both automatically the next time the API starts,
because the seeder adds missing permissions to it. Nobody else has them until you
grant them.

Permissions travel in the sign-in token. After the first start, **sign out and
sign in again** to see the page.

Testing *new* connection details needs **manage**, not read, because it makes the
server open a connection to whatever host it is given.

## How it is protected

The server checks every rule below itself. The buttons on the page only decide what
is drawn.

- **Permission on every call.** Each endpoint has its own `[Authorize]` policy.
  Calling the API directly without the permission returns 403.
- **The password never leaves the server.**
  - The page receives the current values without the password.
  - The password box starts empty. Leave it blank to keep the current password.
  - Logs record the new target (type, server, database, login), never the
    password.
- **The database type cannot change here.** A different type would be an empty
  database, and that is a new installation (the Setup page), not a setting.
- **Only the same installation.** New details are accepted only when they reach a
  database that already has this application's tables. An empty database, or one
  that does not exist, is refused with `not_this_application`.
- **Tested again on Save.** The server tests the details again before saving,
  whatever the page showed.
- **Not when something else sets it.** If the connection string comes from an
  environment variable or the command line, those would override anything saved
  here.
  - The page shows the reason and disables Change connection.
  - The server refuses with `connection_not_changeable`.
- **Encrypted on disk.** The settings use the same Data Protection encryption as
  the Setup page (on Windows, protected with DPAPI for the machine).
- **Connection strings from the driver's own builder.** A `;` in a server name or
  password cannot add a setting.
- **Updates need a backup confirmation.** The server refuses without
  `backupConfirmed: true`.
- **One thing at a time.**
  - Only one update run can be active.
  - The connection cannot change while updates run.
  - Updates cannot start once a connection change has been saved and the API is
    restarting.
- **Logged with the person.** Who changed the connection and to what, who started
  updates, and how they ended. These are written at warning level, so they appear
  in production logs.

## Change connection: what happens

1. The fields are filled in from the current connection, except the password.
2. Change what is different, then press **Test**. Save is offered only when the
   test says **Connection works**. Changing any field clears the test.
3. Press **Save and restart the API**. Then:
   1. the server tests the details again;
   2. it copies the current `database.settings.json`, if there is one, to
      `database.settings.previous.json`;
   3. it saves the new details, encrypted, in `database.settings.json`;
   4. it stops itself about two seconds later.
4. **IIS, a Windows service, systemd and Docker** start the API again by
   themselves. **With `dotnet run`,** start it again by hand.
5. The page waits until the API is back, then shows the new server. If it takes
   longer than about 45 seconds, the page says what to check.

`database.settings.json` loads above `appsettings*.json`. Once you save a
connection here, it wins over the one in `appsettings.json` or
`appsettings.Development.json`, and the page shows the source as "Saved by the
Setup page or this screen".

If the new database has different user accounts, the API asks you to sign in
again.

### If the API does not start on the new details

The files are in the API's `App_Data` folder, or in `Setup:DataDirectory` if you
set one.

- **If `database.settings.previous.json` is there:** copy it over
  `database.settings.json`.
- **If it is not there** (the connection came from `appsettings.json` before):
  delete `database.settings.json`.

Then start the API again. In PowerShell, from the API folder:

```powershell
# There is a previous file:
Copy-Item -Path ".\App_Data\database.settings.previous.json" -Destination ".\App_Data\database.settings.json" -Force

# There is no previous file:
Remove-Item -Path ".\App_Data\database.settings.json"
```

## Apply updates

- With `Seed:ApplyMigrationsOnStartup` on (the default), waiting updates are also
  applied the next time the API starts. The page says which setting is in force.
- The page is for installations that turned that setting off (updates applied
  under control), or for applying updates now without a restart.
- Tick **I have a current backup of this database**, then press **Apply N
  updates**.
- Updates are applied one at a time, in order, with progress.
- If one fails, the run stops there:
  - the page shows which update failed and the database's error;
  - nothing after it is applied;
  - EF Core runs each migration in its own transaction where the database allows,
    so the failed one is normally rolled back;
  - fix the cause (the API log has the details), then press Apply again. It
    carries on from where it stopped.
- Do not stop the API while updates run.

## API

| Call | Permission | What |
|---|---|---|
| `GET /api/system/database` | read | Type, server, database, login, settings source, connected or not, server version, applied and waiting updates, the connection fields with current values (no passwords), the last update run |
| `POST /api/system/database/test` | read | Tests the connection in use |
| `GET /api/system/database/migrate` | read | Progress of the last update run (or `null`) |
| `POST /api/system/database/migrate` | manage | `{ backupConfirmed: true }` → starts applying every waiting update |
| `POST /api/system/database/connection/test` | manage | `{ values }` → tests new details for the same database type |
| `POST /api/system/database/connection` | manage | `{ values }` → saves them and restarts the API |

Error codes:

- `validation_failed`: a field is missing, or the backup was not confirmed;
- `connection_failed`: the new details do not connect;
- `not_this_application`: they connect to a database without this application's
  tables;
- `connection_not_changeable`: the connection comes from an environment variable
  or the command line;
- `update_running`: updates are being applied;
- `restarting`: a new connection was just saved;
- `nothing_pending`: there is nothing to apply.

## What changed in code

| Area | File |
|---|---|
| Permissions | `Application/Security/AppRoles.cs` (two permissions, in `All`), `Application/Security/PermissionCatalog.cs` (their names in Roles) |
| Page logic | `Infrastructure/Setup/DatabaseAdminService.cs` (new), `MigrationRunner.cs` (new: EF Core's own migrator), `MigrationNames.cs` (new: readable names from migration ids) |
| Connection fields | `Infrastructure/Setup/DatabaseSetupCatalog.cs`: additions only (`ValuesFrom`, `WithoutPasswords`, `WithConnectTimeout`, `ForConnectionChange`) |
| API | `Api/Controllers/SystemDatabaseController.cs` (new), `Api/Setup/DatabaseAdministration.cs` (new), `Api/Program.cs` (one line) |
| Smoke checks | `tests/MySetu.FormEngine.SmokeChecks`: 6 new checks |
| Angular | `features/admin/database/*` (new), `core/services/system-database.service.ts` (new), `core/models/system-database.models.ts` (new), `core/auth/auth.models.ts` (two permissions), `core/layout/navigation.service.ts` (the menu item), `app.routes.ts` (the route) |

## Install this phase

1. Stop the API and Angular.
2. Extract the Phase 12C zip into the project folder (the one with `README.md`,
   `backend` and `frontend`), replacing files.
3. From `backend`, run `dotnet build`. There are no new packages and no migration.
4. Start the API. The seeder gives the Administrator role the two new permissions.
5. From `frontend`, run `npm start`.
6. Sign out, sign in again as an administrator, and open **Administration ›
   Database**.

## Try it on your machine

- **Test connection:** shows "Connection works" and the number of users.
- **Change connection without changing anything real:** use another name for the
  same server. For example, change `localhost` to `.`, `(local)` or the computer's
  name. Test, then Save and restart the API.
  - With `dotnet run`, the API stops; start it again and the page carries on.
  - Afterwards the page shows the settings come from the saved file. To go back to
    `appsettings.Development.json`, stop the API and delete
    `backend\src\MySetu.FormEngine.Api\App_Data\database.settings.json`.
- **Refusals:** a database name that does not exist, or a database without this
  application's tables, is refused. A wrong password shows the server's error.
- **Apply updates:** nothing is waiting today. The button appears when a later
  version brings a migration and `Seed:ApplyMigrationsOnStartup` is false.

## Verified in the sandbox

- **Type check:** the backend type-checks against the real ASP.NET Core reference
  assemblies, with the EF Core, Npgsql and SqlClient signatures used checked
  against their sources. The smoke checks pass, 300/300.
- **The real page backend, running.** The real `SystemDatabaseController`,
  `DatabaseAdminService`, `AddDatabaseAdministration`, `DatabaseSetupCatalog`,
  `SetupSettingsStore`, `AddSetupSettings`, `CurrentUser` and permission policies
  ran on ASP.NET Core. Only the database driver, EF Core and the JWT sign-in were
  faked. Checked:
  - 401 without sign-in, 403 without the permission, and 403 for every manage
    call made with read only;
  - the status never contains the password;
  - a blank password reuses the current one;
  - a `;` in the server name stays inside the server name;
  - validation errors, `connection_failed`, `not_this_application`,
    `connection_not_changeable`, `update_running` (twice), `restarting` and
    `nothing_pending`;
  - a failing update stops the run with its error, and the retry carries on;
  - a saved change restarts the API, the restarted API reads it back
    decrypted, and a second change keeps `database.settings.previous.json`.
- **Browser, 70/70 checks:** the production Angular build against that backend.
  - The page is refused and hidden from the menu without the permission.
  - Read only: all details, no Apply or Change buttons; Test connection works.
  - Apply: the backup tick is required; progress shows; a failure shows where and
    why; the retry finishes; the lists refresh.
  - Change connection:
    - fields are prefilled, and the password is empty;
    - an empty database, a missing database and a wrong password are each
      reported;
    - Windows sign-in hides user name and password;
    - any change cancels the test;
    - Save, restart, and the new server shown;
    - the dialog cannot be closed while the API restarts;
    - a slow restart says what to check and still finishes.
  - An environment-variable connection disables Change connection, with the
    reason.
  - An unreachable database still opens the page, and Change connection fixes it.
  - It fits a phone screen. There are no browser errors.
- **Not run here:** a live SQL Server or PostgreSQL connection and the real EF Core
  migrator. NuGet is not available in the sandbox. Use the "Try it" steps above.
