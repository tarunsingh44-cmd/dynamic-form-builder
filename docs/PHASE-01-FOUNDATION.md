# Phase 1 — Foundation

Nothing business-specific is in this phase. It builds the floor that phases 2–8
stand on, and it deliberately solves each cross-cutting concern once so later
phases add features instead of re-solving plumbing.

## What was built

### Backend

| File | Purpose |
|---|---|
| `Directory.Build.props` | Target framework, nullable, lang version in one place. `EngineTargetFramework` is overridable so an older SDK can still compile the tree. |
| `Directory.Packages.props` | Central Package Management — every NuGet version lives here, nowhere else. |
| `Domain/Common/BaseEntity.cs` | Guid-keyed root. Guids because configuration rows move between tenants and environments. |
| `Domain/Common/IAuditable.cs`, `AuditableEntity.cs` | Audit + soft-delete contracts, implemented by every future entity. |
| `Application/Common/Result.cs` | `Result` / `Result<T>` with an `ErrorKind`. Expected failures are returned, not thrown. |
| `Application/Common/PagedResult.cs` | One paging contract; `PageSize` self-clamps to 1..200. |
| `Application/Common/Errors/AppException.cs` | `NotFound` / `Conflict` / `Forbidden` / `Validation` with their kinds attached. |
| `Application/Abstractions/ICurrentUser.cs` | The caller, read from validated claims only. Also `IDateTimeProvider` so time is testable. |
| `Application/Security/AppRoles.cs` | The four seeded engine roles, the 15 permission constants, and the seed-time role→permission map. |
| `Application/Auth/*` | `IAuthService`, `IUserAdminService`, `ITokenService`, and the auth DTOs with DataAnnotations. |
| `Infrastructure/Persistence/AppDbContext.cs` | The single DbContext. Identity tables renamed to `app_users` / `app_roles` / … |
| `Infrastructure/Persistence/Conventions/*` | snake_case naming, `timestamptz` for every `DateTimeOffset`, soft-delete query filters applied by reflection. |
| `Infrastructure/Persistence/Interceptors/AuditingSaveChangesInterceptor.cs` | Stamps audit columns and converts hard deletes to soft deletes at `SaveChanges` level. |
| `Infrastructure/Identity/*` | `ApplicationUser` (with `ManagerId` for "reporting manager" approvers), `ApplicationRole`, `RefreshToken`, `JwtOptions`, `JwtTokenService`, `AuthService`, `UserAdminService`. |
| `Infrastructure/Seed/DbSeeder.cs` | Idempotent: roles, permission claims, one administrator. Skips roles an admin has already curated. |
| `Infrastructure/DependencyInjection.cs` | One `AddInfrastructure` + one `AddApiSecurity`. A policy is registered per permission. |
| `Api/Common/ApiResponse.cs` | The response envelope and the only `Result` → HTTP mapping. |
| `Api/Middleware/ExceptionHandlingMiddleware.cs` | Same envelope for unhandled failures; internals logged, not returned (except in Development). |
| `Api/Controllers/*` | `AuthController`, `UsersController`, `HealthController` — all thin. |
| `Api/Extensions/ApiServiceCollectionExtensions.cs` | JSON conventions, model-binding errors in the shared envelope, CORS from config, Swagger with a bearer scheme. |
| `tests/MySetu.FormEngine.SmokeChecks` | 47 assertions, zero NuGet dependencies. |

### Frontend

| File | Purpose |
|---|---|
| `public/app-config.json` | **Runtime** tenant config. One compiled bundle per release, one config file per tenant — no rebuild to change an API URL. |
| `core/config/app-config.ts` | Loads it before the first route resolves; falls back to same-origin `/api`. |
| `core/http/api.client.ts` | The only place that knows the wire format. Features never inject `HttpClient`. |
| `core/http/auth.interceptor.ts` | Attaches the bearer token; on 401 refreshes **once** and queues concurrent requests behind it via `RefreshCoordinator`. |
| `core/http/error.interceptor.ts` | Normalises every failure into `ApiError`. Field validation is not toasted — it goes onto the controls. |
| `core/auth/token-storage.ts` | Guarded `localStorage` with an in-memory mirror, so private windows and blocked site data still work. |
| `core/auth/auth.service.ts` | Session as signals: `user`, `isAuthenticated`, `mustChangePassword`, permission checks. |
| `core/auth/auth.guards.ts` | `authGuard` (with `returnUrl` and forced password change), `permissionGuard` (from route data), `anonymousOnlyGuard`. |
| `core/forms/server-errors.ts` | Binds server `fieldErrors` onto reactive controls, tolerating ASP.NET key shapes. Reused by the dynamic renderer later. |
| `core/layout/navigation.service.ts` | Permission-filtered sidenav. Engine chrome is in code; **business modules come from the API** and are injected as a section. |
| `layout/shell.component.*` | Toolbar + collapsible sidenav + outlet; overlay drawer under the small breakpoint. |
| `features/auth/login.component.*` | Reactive login with server-error binding and a `returnUrl` round-trip. |
| `features/auth/change-password.component.*` | Cross-field match validation; the server revokes all refresh tokens, so it signs out by design. |
| `features/home/dashboard.component.*` | Shows engine state — identity, effective permissions, DB readiness, pending migrations. No invented business widgets. |
| `features/errors/message-page.component.ts` | One component for 403/404; text comes from route data. |

## How to run it

```bash
# 1. PostgreSQL
docker compose up -d db          # or point ConnectionStrings:Default at your own server

# 2. API
cd backend
dotnet restore
dotnet tool install --global dotnet-ef          # once
dotnet ef migrations add InitialCreate \
        --project src/MySetu.FormEngine.Infrastructure \
        --startup-project src/MySetu.FormEngine.Api
dotnet run --project src/MySetu.FormEngine.Api  # http://localhost:5080/swagger
```

The API applies migrations and seeds on startup (`Seed:ApplyMigrationsOnStartup`,
`Seed:RunOnStartup` — switch both off where a pipeline owns migrations).

```bash
# 3. Angular
cd frontend
npm install
npm start                                        # http://localhost:4200
```

Sign in with **admin / Admin@12345**. The account is seeded with
`must_change_password = true`, so the first thing it does is force a password change.

Set a real signing key before anything but local dev:

```bash
cd backend/src/MySetu.FormEngine.Api
dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)"
dotnet user-secrets set "Seed:AdminPassword" "<a real password>"
```

## Verification performed

This was checked, not assumed. Note the sandbox limitation under it.

**PostgreSQL 16 — schema and seed actually executed** (`db/phase1_*.sql`):

| Assertion | Result |
|---|---|
| Full Phase 1 schema applies cleanly | pass |
| Seed applies, and re-applies with zero inserts (idempotent) | pass |
| Administrator resolves exactly 15 distinct permissions via role claims | pass |
| `employee_code` allows many NULLs, rejects a duplicate non-NULL (partial unique index) | pass |
| Deleting a manager clears `manager_id` on their reports (`SET NULL`, not a blocked delete) | pass |
| Refresh tokens are unique per value and cascade with their user | pass |
| `timestamptz` round-trips as the same instant under an `Asia/Kolkata` session | pass |

**C# — compiled and executed** with `TreatWarningsAsErrors=true`
(`tests/MySetu.FormEngine.SmokeChecks`, 47 assertions, all pass), covering:

- 18 snake_case cases, including `NormalizedUserName → normalized_user_name`,
  `FK_RefreshTokens_AppUsers_UserId → fk_refresh_tokens_app_users_user_id`,
  `__EFMigrationsHistory → __ef_migrations_history`, `JSONBData → jsonb_data`;
- `Result` / `AppError` / `PagedRequest` clamping and `PagedResult` paging maths;
- DataAnnotations on the auth DTOs actually rejecting empty and short input;
- the permission seed map: no duplicates, every grant is a declared permission,
  every role is a seeded role, Employee cannot approve or write configuration;
- exception → `ErrorKind` mapping;
- that the permission claim type and the JWT claim name are the same string, and
  that the JWT claim names are the short forms rather than WS-* URIs.

Two bugs were found and fixed by writing those last checks rather than by reading
the code:

1. **JWT roles would never have matched.** `JwtSecurityTokenHandler` rewrites the
   long `ClaimTypes.*` URIs to short names on *write* via its outbound claim-type
   map. Issuing `ClaimTypes.Role` therefore emitted `"role"`, while the validator
   was configured with `RoleClaimType = ClaimTypes.Role` — so `IsInRole` and
   `[Authorize(Roles = ...)]` would have failed silently, with no error anywhere.
   Fixed by issuing and validating one explicit set of short names
   (`Application/Security/JwtClaimNames.cs`) and clearing the handler's outbound map.
2. **The Angular auth interceptor decided "is this an API call?" by testing the URL
   for a `/api/` substring.** `apiBaseUrl` is per-tenant runtime configuration and
   need not contain `/api` — a tenant configured with, say,
   `https://plant1.example.com/formengine` would have had no bearer token attached
   to any request. It now compares against the configured base URL.

**Angular 20.3 — real production build** (`ng build --configuration production`):
compiles clean, no warnings, lazy chunks per feature
(`shell`, `login`, `change-password`, `dashboard`, `message-page`).

### What could **not** be verified here, and why

The sandbox this was built in blocks `nuget.org` and every Microsoft download host
at its egress proxy, so **`dotnet build` of the Infrastructure and Api projects was
not run** — EF Core, Npgsql, `Identity.EntityFrameworkCore`, `JwtBearer` and
Swashbuckle could not be restored. Consequences to check on first build on your
machine:

1. `dotnet restore` then `dotnet build` — the EF/Identity/Swagger plumbing in
   `Infrastructure` and `Api` is compiling for the first time there.
2. The versions in `Directory.Packages.props` are pinned to EF Core `9.0.4`, ASP.NET Core `9.0.0` / Npgsql
   `9.0.4` / Swashbuckle `7.2.0` because those are certainly published. Bump to the
   newest 9.0.x patch once restore works.
3. `db/phase1_schema_reference.sql` is a hand-checked transcription of what
   `InitialCreate` should produce, **not** a generated migration. Generate the real
   migration and diff it against that file; the naming convention it depends on is
   itself verified by the smoke checks.

Also note `frontend/angular.json` disables Google-Fonts inlining in the production
build (`optimization.fonts.inline: false`). Font inlining requires
`fonts.googleapis.com` at build time and fails a build behind a proxy; `index.html`
links the fonts at runtime instead. Re-enable it if your build agents have open
egress and you want the fonts inlined.
