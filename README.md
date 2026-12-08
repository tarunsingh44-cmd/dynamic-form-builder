# mySetu Dynamic Form Engine

A configuration-driven form builder and approval-workflow engine.

An admin creates a module, designs a form, configures rules, calculations and an
approval workflow — and it works. No new Angular component, no new .NET controller,
no new database table.

**Stack:** Angular 20 (standalone, Material, CDK drag-drop, Reactive Forms) ·
ASP.NET Core / .NET 9 Web API · EF Core Code First · PostgreSQL, SQL Server or Oracle ·
ASP.NET Core Identity + JWT.

---

## Status

| Phase | | |
|---|---|---|
| 1 | Foundation | **done** |
| 2 | Modules, forms, master data | **done** |
| 3 | Dynamic form engine | **done** |
| 4 | Form builder (drag & drop) | **done** |
| 5 | Dynamic tables | **done** |
| 6 | Rules & calculations | **done** |
| 7 | Submissions, attachments, history | **done** |
| 8 | Workflow & approval | **done** |
| 9 | Reference implementation + acceptance tests | **done** |
| 10 | Dependent lists, person fields, approval override, dashboard, new look | **done** |
| 11 | Module forms as tabs, MIS monthly report module (13 forms) | **done** |
| 12A | Choose the database: PostgreSQL or SQL Server (`Database:Provider`) | **done** |
| 12B | Setup page for a new installation: database, administrator, install | **done** |
| 12C | Administration › Database: connection, updates, change connection | **done** |
| 12D | Oracle as a third database (19c, 21c, 23ai) | **done** |

Read [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) first — it covers the metadata
model, the generic API surface and the phase map.
Then the per-phase notes for what exists today, how to run it, and what was
verified: [`docs/PHASE-01-FOUNDATION.md`](docs/PHASE-01-FOUNDATION.md),
[`docs/PHASE-02-CONFIGURATION.md`](docs/PHASE-02-CONFIGURATION.md),
[`docs/PHASE-03-DYNAMIC-FORM-ENGINE.md`](docs/PHASE-03-DYNAMIC-FORM-ENGINE.md),
[`docs/PHASE-04-FORM-BUILDER.md`](docs/PHASE-04-FORM-BUILDER.md),
[`docs/PHASE-05-DYNAMIC-TABLES.md`](docs/PHASE-05-DYNAMIC-TABLES.md),
[`docs/PHASE-06-RULES-AND-CALCULATIONS.md`](docs/PHASE-06-RULES-AND-CALCULATIONS.md),
[`docs/PHASE-07-SUBMISSIONS.md`](docs/PHASE-07-SUBMISSIONS.md),
[`docs/PHASE-08-WORKFLOW.md`](docs/PHASE-08-WORKFLOW.md),
[`docs/PHASE-09-REFERENCE.md`](docs/PHASE-09-REFERENCE.md),
[`docs/PHASE-10-ENHANCEMENTS.md`](docs/PHASE-10-ENHANCEMENTS.md),
[`docs/PHASE-11-MODULE-TABS-MIS.md`](docs/PHASE-11-MODULE-TABS-MIS.md),
[`docs/PHASE-12A-MULTI-DATABASE.md`](docs/PHASE-12A-MULTI-DATABASE.md),
[`docs/PHASE-12B-SETUP-PAGE.md`](docs/PHASE-12B-SETUP-PAGE.md),
[`docs/PHASE-12C-DATABASE-PAGE.md`](docs/PHASE-12C-DATABASE-PAGE.md) and
[`docs/PHASE-12D-ORACLE.md`](docs/PHASE-12D-ORACLE.md).

---

## Quick start

```bash
# PostgreSQL
docker compose up -d db

# API  ->  http://localhost:5080/swagger
cd backend
dotnet restore
dotnet ef migrations add InitialCreate \
        --project src/MySetu.FormEngine.Infrastructure \
        --startup-project src/MySetu.FormEngine.Api
dotnet run --project src/MySetu.FormEngine.Api

# Angular  ->  http://localhost:4200
cd ../frontend
npm install
npm start
```

Sign in with **admin / Admin@12345**; a password change is forced on first login.

SQL Server instead of PostgreSQL: set `"Database": { "Provider": "SqlServer" }` and a
SQL Server connection string, and create its migrations once — see
[`docs/PHASE-12A-MULTI-DATABASE.md`](docs/PHASE-12A-MULTI-DATABASE.md).
Oracle (19c or newer) works the same way with `"Provider": "Oracle"` — see
[`docs/PHASE-12D-ORACLE.md`](docs/PHASE-12D-ORACLE.md).

A new server can skip the settings entirely: start the API with no connection string
and open the app — the Setup page asks for the database and the first administrator
and installs everything. See [`docs/PHASE-12B-SETUP-PAGE.md`](docs/PHASE-12B-SETUP-PAGE.md).

Once it runs, **Administration › Database** shows which database it uses, applies
waiting updates and moves it to another server — see
[`docs/PHASE-12C-DATABASE-PAGE.md`](docs/PHASE-12C-DATABASE-PAGE.md).

Before any shared environment:

```bash
cd backend/src/MySetu.FormEngine.Api
dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)"
dotnet user-secrets set "Seed:AdminPassword" "<a real password>"
```

## Database backup

[`db/formengine.backup`](db/formengine.backup) is a PostgreSQL backup of the `formengine`
database (taken 8 December 2026, PostgreSQL 18, custom format `pg_dump -F c`). It contains the
configured modules, forms, workflows, master data and submissions.

```powershell
createdb -U postgres formengine
pg_restore -U postgres -d formengine --no-owner db/formengine.backup
```

Or in pgAdmin: right-click the new database → **Restore…** → choose `db/formengine.backup`.

`Jwt:SigningKey` and database passwords are not stored in this repository. Set them with
`dotnet user-secrets` (see above) or environment variables.

## Layout

```
backend/       .NET solution — Domain / Application / Infrastructure / Api + smoke checks
frontend/      Angular 20 application
db/            reference DDL, seed and schema assertions (PostgreSQL; phase12a_* for SQL Server)
docs/          architecture and per-phase notes
```

## Checks

```bash
# C#: 294 dependency-free assertions (naming, Result, paging, permissions,
# code normalisation, form lifecycle, field names, structure and table validation,
# the formula parser and evaluator, the dependency graph, the rule engine,
# the database provider choice and the SQL Server dialect rules)
cd backend && dotnet run --project tests/MySetu.FormEngine.SmokeChecks

# PostgreSQL: structural assertions against a live database
psql -h localhost -U formengine -d formengine -f db/phase1_verify.sql
psql -h localhost -U formengine -d formengine -f db/phase2_verify.sql
psql -h localhost -U formengine -d formengine -f db/phase3_verify.sql
psql -h localhost -U formengine -d formengine -f db/phase5_verify.sql
psql -h localhost -U formengine -d formengine -f db/phase6_verify.sql
psql -h localhost -U formengine -d formengine -f db/phase7_verify.sql
psql -h localhost -U formengine -d formengine -f db/phase8_verify.sql
psql -h localhost -U formengine -d formengine -f db/phase9_verify.sql
psql -h localhost -U formengine -d formengine -f db/phase10_verify.sql
psql -h localhost -U formengine -d formengine -f db/phase11_verify.sql

# SQL Server (when Database:Provider is SqlServer): run in SSMS / Azure Data Studio
#   db/phase12a_sqlserver_verify.sql

# The acceptance criterion, against the running API: builds Vehicle Inspection and
# Employee Training Request through the public API and runs them end to end
node tools/acceptance/acceptance.mjs --api http://localhost:5080 --password Admin@12345

# The engine's source names no business module or form
node tools/check-no-business-code.mjs

# Angular
cd frontend && npm run build
```

## Per-tenant configuration

The Angular bundle carries no tenant-specific values. `frontend/public/app-config.json`
is read at runtime, so one build is deployed everywhere and each tenant's nginx
serves its own file:

```json
{
  "apiBaseUrl": "/api",
  "appName": "mySetu Form Engine",
  "tenantName": "Plant 1",
  "accessTokenRefreshSkewSeconds": 60,
  "featureFlags": { "showBuilderPreviewToolbar": true }
}
```

On the API side, `ConnectionStrings:Default`, `Jwt:*`, `Cors:AllowedOrigins` and
`Seed:*` come from configuration / environment variables per deployment.

## The rule this codebase is held to

The engine provides behaviour. Configuration provides business definition.

There is no `AccidentController`, no `SafetyTrainingComponent`, and no physical
table per business module — and if a requirement seems to need one, the answer is a
new generic capability in the engine, not a module-specific class.
