# mySetu Dynamic Form Engine — MVP Architecture

> Scope: the 9-phase MVP. Form versioning, free-positioned layouts and advanced
> formulas are explicitly out of scope.

## 1. The single acceptance criterion

> **Can an admin create a new module, form, table, rule set and approval workflow
> without a developer modifying Angular or .NET business code?**

Every design decision below is justified by that question. The rule we hold
ourselves to:

| Layer | Contains | Never contains |
|---|---|---|
| .NET | The engine: generic services, generic controllers, one renderer contract | `AccidentService`, `VehicleInspectionController` |
| Angular | The engine: `DynamicFormRenderer`, component registry, reusable components | `SafetyTrainingComponent`, a hard-coded module list |
| PostgreSQL | Configuration rows + submission rows | A physical table per business module |

**The engine provides behaviour. Configuration provides business definition.**

If a requirement cannot be expressed as configuration, the fix is a new *component
type* or a new *rule action* in the engine — a generic capability — not a module-specific
class.

---

## 2. Backend shape

A modular monolith in four projects. Deliberately not microservices: a submission
must be able to read its form definition and write its approval row in one
transaction.

```
backend/
  MySetu.FormEngine.sln
  Directory.Build.props        target framework, nullable, lang version — one place
  Directory.Packages.props     every NuGet version — one place
  src/
    MySetu.FormEngine.Domain/          entities, enums, invariants      (no dependencies at all)
    MySetu.FormEngine.Application/     contracts, DTOs, use cases       (no NuGet; DataAnnotations only)
    MySetu.FormEngine.Infrastructure/  EF Core, Identity, JWT, seeding
    MySetu.FormEngine.Api/             thin controllers, middleware, DI
  tests/
    MySetu.FormEngine.SmokeChecks/     dependency-free assertions, runs on any agent
```

Dependency direction is inward only: `Api → Infrastructure → Application → Domain`.

Domain and Application have **zero** external dependencies. That is not purity for
its own sake — it is what lets the rule engine and formula engine (Phase 6) be
tested and reasoned about without a database, and what lets `SmokeChecks` run on a
build agent with no NuGet feed.

### Cross-cutting concerns, each solved exactly once

| Concern | Where | Why it matters later |
|---|---|---|
| Response shape | `Api/Common/ApiResponse.cs` | Angular has one unwrap path for every endpoint, including generated ones |
| `Result` → HTTP status | `ResultExtensions` | Controllers stay thin; a new error kind never touches a controller |
| Unhandled errors | `ExceptionHandlingMiddleware` | Same envelope on failure as on success |
| Audit stamps + soft delete | `AuditingSaveChangesInterceptor` | Every future entity is audited without remembering to do it |
| snake_case names | `ModelBuilderExtensions` + `SnakeCaseNamer` | No `[Table]`/`[Column]` attributes anywhere; no quoted identifiers in PostgreSQL |
| Soft-delete filtering | Global query filters, applied by reflection | Deleted configuration cannot leak into a read path |
| Paging | `PagedRequest` / `PagedResult<T>` | One data source in Angular serves every list |

---

## 3. The metadata model

This is the heart of the system. Configuration is **relational** so it can be
queried, validated with foreign keys, and edited field by field. Only two things
are JSONB, and each earns it.

```mermaid
erDiagram
    MODULES ||--o{ FORM_DEFINITIONS : contains
    FORM_DEFINITIONS ||--o{ FORM_SECTIONS : has
    FORM_SECTIONS ||--o{ FORM_ROWS : has
    FORM_ROWS ||--o{ FORM_FIELDS : holds
    FORM_FIELDS ||--o{ FORM_TABLE_COLUMNS : "if type = table"
    FORM_DEFINITIONS ||--o{ FORM_RULES : has
    FORM_RULES ||--o{ FORM_RULE_CONDITIONS : when
    FORM_RULES ||--o{ FORM_RULE_ACTIONS : then
    FORM_DEFINITIONS ||--o{ FORM_CALCULATIONS : has
    FORM_DEFINITIONS ||--o{ FORM_BUTTONS : has
    MASTERS ||--o{ MASTER_ITEMS : has
    MASTERS ||--o{ FORM_FIELDS : "data source for dropdowns"
    FORM_DEFINITIONS ||--|| WORKFLOWS : "approved by"
    WORKFLOWS ||--o{ WORKFLOW_STEPS : ordered
    FORM_DEFINITIONS ||--o{ FORM_SUBMISSIONS : "instantiated as"
    FORM_SUBMISSIONS ||--o{ SUBMISSION_ATTACHMENTS : has
    FORM_SUBMISSIONS ||--o{ SUBMISSION_APPROVALS : has
    FORM_SUBMISSIONS ||--o{ SUBMISSION_COMMENTS : has
    FORM_SUBMISSIONS ||--o{ SUBMISSION_HISTORY : records
    APP_USERS ||--o{ FORM_SUBMISSIONS : initiates
    APP_ROLES ||--o{ WORKFLOW_STEPS : "can approve"
    APP_ROLES ||--o{ APP_ROLE_CLAIMS : grants
    APP_USERS }o--o{ APP_ROLES : via_app_user_roles
    APP_USERS ||--o{ REFRESH_TOKENS : owns
```

### Where JSONB is used, and why

| Column | Justification |
|---|---|
| `form_submissions.data` | The shape is defined at runtime by configuration. A relational value table would mean one row per field per submission — thousands of rows to read one report, plus a type column that stringifies everything. JSONB keeps a submission atomic, indexable with GIN where needed, and keeps dynamic table rows (an array of objects) natural. |
| `form_fields.validation`, `form_fields.options`, `*.settings` | Per-component-type bags. `minLength` is meaningless on a checkbox; a wide sparse table would be mostly NULL. New component types add keys here instead of columns. |

Everything else — modules, forms, sections, rows, fields, table columns, rules,
conditions, actions, calculations, buttons, masters, workflows, steps, approvals,
comments, history — is **relational**, with real foreign keys.

Rules are stored **decomposed**, never as code:

```
form_rules              (name, logic_operator: And | Or)
  form_rule_conditions  (source_field_name, operator, value)
  form_rule_actions     (action_type, target_field_name)
```

`IF IncidentReported = Yes THEN Show IncidentDate, Require IncidentDescription`
becomes one rule row, one condition row and two action rows. **No JavaScript is ever
stored in the database and none is ever evaluated** — the client walks typed rows,
and the server re-walks the same rows on submit.

### Configuration lifecycle

`Draft → Published`, and nothing else in the MVP. A published form can be
deactivated but not versioned. A submission stores `form_definition_id`, so it can
always be rendered with the definition it was created against.

---

## 4. Generic API surface

Endpoints are per *engine concept*, never per business module. There is no
`/api/vehicle-inspection` — there never will be.

| Area | Endpoints |
|---|---|
| Auth | `POST /api/auth/login`, `refresh`, `logout`, `change-password`, `GET /api/auth/me` |
| Users | `GET/POST /api/users`, `PATCH /api/users/{id}/active`, `GET /api/users/roles` |
| Modules | `GET/POST/PUT/DELETE /api/modules` |
| Forms | `GET/POST/PUT /api/forms`, `POST /api/forms/{id}/publish` |
| Builder | `GET /api/forms/{id}/definition`, `PUT /api/forms/{id}/definition` |
| Masters | `GET/POST /api/masters`, `GET /api/masters/{code}/items` |
| Workflow | `GET/PUT /api/forms/{id}/workflow` |
| Submissions | `POST /api/submissions`, `PUT /api/submissions/{id}`, `POST /api/submissions/{id}/submit`, `POST /api/submissions/{id}/action` |
| Attachments | `POST /api/submissions/{id}/attachments`, `GET`/`DELETE .../{attachmentId}` |
| History | `GET /api/submissions/{id}/history` |

`GET /api/forms/{id}/definition` is the contract that makes the whole thing work:
one payload carrying sections, rows, fields, table columns, rules, calculations and
buttons. The Angular renderer consumes it, and it is the *same* payload for admin
preview and end-user entry.

---

## 5. Angular shape

```
frontend/src/app/
  core/
    config/      runtime tenant config (app-config.json) — no rebuild per tenant
    http/        ApiClient (single wire format), auth + error interceptors
    auth/        session signals, guards, token storage
    forms/       shared reactive-form helpers (server error binding)
    layout/      navigation built from permissions + the modules API
    ui/          notifications
  layout/        ShellComponent — toolbar, sidenav, outlet
  features/
    auth/        login, change password
    home/        dashboard
    errors/      one component for 403/404, text from route data
```

Phases 3–4 add, without changing the above:

- **`DynamicFormRenderer`** — walks a form definition and builds a `FormGroup`
  (fields) / `FormArray` (table rows) tree.
- **`ComponentRegistry`** — a `Map<componentType, ComponentType>`:
  `textbox → DynamicTextboxComponent`, `dropdown → DynamicDropdownComponent`,
  `table → DynamicTableComponent`. Rendering is `ngComponentOutlet` over registry
  lookups, so a new component type is one registry entry plus one component — and
  no change to the renderer.
- **Form builder** — palette (left) / canvas (centre) / property editor (right)
  using Angular CDK drag-and-drop, editing the same definition object the renderer
  consumes. Preview is literally the renderer in read-write mode: there is no
  second rendering path to drift.

The navigation service already separates *engine chrome* (Configuration,
Administration) from *business modules*, which arrive from `GET /api/modules`. No
business module name is written in Angular source.

---

## 6. Rule and formula engines (Phase 6)

Both are plain interpreters over typed configuration, implemented **twice on
purpose** — once in TypeScript for live UI feedback, once in C# as the authority.

**Rules.** Conditions: `= != > < >= <= IsEmpty IsNotEmpty`.
Actions: `Show Hide Enable Disable Required NotRequired`.
Evaluation is a single pass over the rule list against current form values,
producing a per-field state map. Cycles are impossible because actions only set
visibility/enablement/requiredness — they never write values.

**Calculations.** `+ - * /` and `SUM()` only. Parsed into a small expression tree
(shunting-yard), with field references resolved against the submission data. No
`eval`, no `DataTable.Compute`, no scripting engine, and a dependency graph so
`Total = A + B` and `GrandTotal = SUM(Table.Total)` evaluate in the right order.

Server-side re-evaluation on submit is not optional: a calculated total that only
the browser computed is a number the user chose.

---

## 7. Security

- **JWT bearer** access tokens (short-lived) + **server-side refresh tokens**
  (rotated on every use, revocable). Revocation is the reason refresh tokens are
  rows in `refresh_tokens` rather than another JWT.
- **ASP.NET Core Identity** with Guid keys, renamed to `app_users` / `app_roles`.
- **Permissions, not roles, in code.** Controllers declare
  `[Authorize(Permissions.FormWrite)]`. Permissions are `perm` claims on roles, held
  in `app_role_claims`, so an admin can re-map a permission to a role as a *data*
  change. Role *names* used by workflow steps are rows too — business roles are
  created at runtime.
- **Nothing from Angular is trusted.** `ICurrentUser` reads only the validated
  `ClaimsPrincipal`. The roles and permissions returned by `/api/auth/me` drive which
  buttons are drawn; every request re-checks them. Editing localStorage changes the
  UI and nothing else.
- Sorting and filtering inputs are allow-listed before they reach a query.
- Login answers identically for unknown user and wrong password; lockout after 5
  failures for 15 minutes.

---

## 8. Phase map

| # | Phase | Adds | Status |
|---|---|---|---|
| 1 | Foundation | Solution, EF Core + PostgreSQL, Identity + JWT + permissions, audit/soft-delete, error envelope, Angular shell with auth | **Done** |
| 2 | Configuration | Modules, forms (Draft/Published), masters + items; module-driven navigation | **Done** |
| 3 | Dynamic Form Engine | Definition contract, `ComponentRegistry`, `DynamicFormRenderer`, basic components | **Done** |
| 4 | Form Builder | Palette / canvas / property editor, CDK drag-drop, reorder, duplicate, preview, publish | **Done** |
| 5 | Dynamic Tables | `DynamicTableComponent`, repeating rows, per-column validation, column totals | **Done** |
| 6 | Rules & Calculations | Rule engine, safe formula engine, dependency graph — evaluated on both sides | **Done** |
| 7 | Submissions, Attachments, History | Draft/edit/submit lifecycle, one reusable attachment path, document history | **Done** |
| 8 | Workflow & Approval | Configurable steps, role/user approvers, Approve / Reject / Return, states, comments | **Done** |
| 9 | Reference implementation | Safety Monthly Report sections as configuration; Vehicle Inspection and Employee Training Request as acceptance tests — created through the API with zero new code; Users & Roles screens; sections as tabs | **Done** |
| 10 | Enhancements | Dependent master lists and cascading dropdowns, Person field and routing to the person chosen, approval override permission, permission-based dashboard, corporate theme | **Done** |
| 11 | Module tabs & MIS | Module setting to show its forms as tabs; the MIS monthly report as 13 configured forms and 14 master lists; rule editor shows one-test and "any" rules | **Done** |
| 12A | Choose the database | `Database:Provider` selects PostgreSQL (default) or SQL Server; one model adapted per provider, SQL Server migrations in their own project | **Done** |
| 12B | Setup page | A new installation (no connection string) runs only the Setup API: one-time key, database choice with test, first administrator, install with progress, encrypted settings, restart | **Done** |
| 12C | Database page | Administration › Database: connection details and source, test, applied and waiting migrations with a backed-up Apply, change the connection to the same installation's database (tested, encrypted, restart); two permissions | **Done** |
| 12D | Oracle | `Database:Provider` = Oracle: Oracle Database 19c or newer (21c, 23ai), its own migrations project, model adapted by `OracleConventions` (NCLOB for JSON, bounded text, '' as NULL, virtual `_live` columns for "unique among the rows not deleted"), PL/SQL reference counter; offered on the Setup page and handled by the Database page | **Done** |

Two deliberate departures from the original 8-phase brief:

- **The spec's Phase 5 is split in two.** Tables, rules and calculations were one
  phase. Tables touch the renderer, the form factory (`FormArray` rather than
  `FormControl`), the submission shape and the builder; rules and calculations share
  a different set of machinery — a dependency graph and server-side re-evaluation —
  and share none of it with tables. One phase each is reviewable; all three together
  is not.
- **Submissions now come before workflow.** A workflow acts *on* a submission, so
  building the engine first leaves nothing for it to route and it can only be tested
  against a stub. With submissions in place first, the workflow engine has real
  records from the day it is written.

The acceptance tests in Phase 9 are the proof, not a demo: if creating Vehicle
Inspection requires touching the engine, the design is wrong and gets fixed before
continuing.

---

## 9. What Phase 1 actually delivers

See `docs/PHASE-01-FOUNDATION.md` for the file-by-file summary, how to run it, and
the verification that was performed.
