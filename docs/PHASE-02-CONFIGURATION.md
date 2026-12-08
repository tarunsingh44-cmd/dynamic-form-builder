# Phase 2 — Module, Form and Master Data configuration

The first phase where an admin creates something. Nothing in this phase knows what a
"Safety Monthly Report" or a "Vehicle Inspection" is — those become rows.

## Architecture for this phase

### The shape of the data

Four tables carry every module, every form and every list the product will ever
have:

```
modules ──< form_definitions
masters ──< master_items
```

- **`modules`** — a business area. Its `code` doubles as the URL segment, so
  `SAFETY_MONTHLY_REPORT` is reachable at `/modules/safety-monthly-report`. The
  segment is derived server-side and returned in the DTO; Angular never builds it.
- **`form_definitions`** — a form inside a module, with a two-state lifecycle. Phase
  3 hangs sections and fields off this row, Phase 6 a workflow, Phase 7 submissions.
- **`masters` / `master_items`** — Department, Incident Type, Training Type, Work
  Permit Type. All of them, in two tables. From Phase 3 a dropdown points at a master
  by code rather than carrying its options.

### Three decisions worth knowing about

**Codes are normalised, and then frozen.** `CodeRules` (in Domain, dependency-free)
turns `"  incident type "` into `INCIDENT_TYPE`. A code is set at creation and is
never editable afterwards, because it is the key that URLs point at and — from Phase
3 — the value that gets written into submission data. Renaming a *label* must never
rewrite history; that is why `MasterItem` carries both `Code` and `Label`.

**Uniqueness is scoped, and only among live rows.** Module codes are globally
unique; form codes are unique *within* a module (two modules may each have a
`MONTHLY`); master value codes are unique within their list. Every one of those
indexes is filtered on `is_deleted = false`, so soft-deleting a module releases its
code for reuse instead of burning it forever.

**The lifecycle rules live in the Domain, and the API publishes its answers.**
`FormLifecycleRules` says what may happen in each state. The `FormDefinitionDto`
carries `canPublish`, `canRevertToDraft`, `canEditStructure` and
`canAcceptSubmissions` as computed flags, so the UI's Publish button appears because
the server said so — not because Angular checked `status === 'draft'` on its own.
When Phase 4's builder toolbar needs the same answers, it reads the same flags.

### The admin screens are configuration too

Modules, Forms, Master Lists and Master Values are **one Angular component** driven
by four `CrudResourceConfig` objects — columns, fields, row actions, payload
mapping. The engine's own principle, applied to its own admin area: adding a fifth
configuration screen in a later phase means writing a config, not a table and a
dialog.

The boundary is deliberate, and worth being explicit about: these configs are
TypeScript evaluated at build time and describe screens that are part of the
*product*. They are **not** the database-stored form definitions the Phase 3
renderer will consume — that is a different input, with sections, rows, rules,
tables and calculations, and it gets its own renderer.

### Where the sidebar comes from

`GET /api/modules/navigation` returns active modules with their published, active
forms. `ShellComponent` calls it once when the authenticated shell mounts and hands
the result to `NavigationService.setModulesFromApi()`. That is the whole mechanism —
no module name appears anywhere in Angular source, and the spec's "module names must
come from the database" is satisfied by construction rather than by discipline.

---

## Files

### Added — backend

| File | Purpose |
|---|---|
| `Domain/Enums/FormStatus.cs` | Draft / Published. Stored as text, because people read configuration tables. |
| `Domain/Rules/CodeRules.cs` | Normalise, validate, route-segment. Pure and dependency-free. |
| `Domain/Rules/FormLifecycleRules.cs` | What each state allows. One source of truth for service, API and the Phase 4 toolbar. |
| `Domain/Configuration/Module.cs` | The module row. |
| `Domain/Configuration/FormDefinition.cs` | The form row and its publish stamps. |
| `Domain/Configuration/Master.cs` | `Master` and `MasterItem`. |
| `Application/Configuration/Dtos/*.cs` | Module, Form and Master DTOs with DataAnnotations. |
| `Application/Configuration/IConfigurationServices.cs` | `IModuleService`, `IFormDefinitionService`, `IMasterDataService`. |
| `Infrastructure/Persistence/Configurations/ConfigurationEntityConfigurations.cs` | EF mapping, filtered unique indexes, status stored as text. |
| `Infrastructure/Configuration/ConfigurationGuards.cs` | The handful of checks all three services share. |
| `Infrastructure/Configuration/ModuleService.cs` | Search, CRUD, reorder, navigation. |
| `Infrastructure/Configuration/FormDefinitionService.cs` | CRUD plus the Draft/Published transitions. |
| `Infrastructure/Configuration/MasterDataService.cs` | Lists, values, and the lookup endpoint. |
| `Api/Controllers/ModulesController.cs` | Generic module endpoints. |
| `Api/Controllers/FormsController.cs` | Forms, publish and revert. |
| `Api/Controllers/MastersController.cs` | Lists, values and `GET /api/masters/lookup/{code}`. |

### Added — frontend

| File | Purpose |
|---|---|
| `core/models/configuration.models.ts` | Module, Form, Master types mirroring the DTOs. |
| `core/services/configuration.services.ts` | `ModuleService`, `FormDefinitionService`, `MasterDataService`. |
| `core/forms/code-rules.ts` | TypeScript mirror of `CodeRules`, for live feedback while typing. |
| `shared/crud/crud.models.ts` | The metadata that drives every admin screen. |
| `shared/crud/crud-resource.component.*` | List, search, sort, page, create/edit, delete, row actions. |
| `shared/crud/crud-form-dialog.component.*` | Builds a reactive form from a field list; owns the save round-trip so server validation lands on the right control. |
| `shared/confirm-dialog.component.ts` | One confirmation dialog for the app. |
| `features/admin/modules/modules.page.ts` | A config object. |
| `features/admin/forms/forms.page.*` | A config object plus a module/status filter bar. |
| `features/admin/masters/masters.page.ts` | A config object. |
| `features/admin/masters/master-values.page.ts` | A config object built once its parent list has loaded. |
| `features/modules/module-home.component.*` | What an end user sees when they pick a module. |

### Changed — small, additive edits to Phase 1 files

| File | Change |
|---|---|
| `Infrastructure/Persistence/AppDbContext.cs` | Four `DbSet`s and one `ApplyConfigurationsFromAssembly` line. Phase 1's Identity mapping is untouched. |
| `Infrastructure/DependencyInjection.cs` | Three service registrations. |
| `frontend/src/app/app.routes.ts` | Five routes added. |
| `frontend/src/app/core/layout/navigation.service.ts` | One method, `setModulesFromApi`. |
| `frontend/src/app/layout/shell.component.ts` | A constructor that loads the module list. |
| `backend/Directory.Packages.props` | EF Core `9.0.0` → `9.0.4` (the NU1605 fix from your restore). |

Nothing existing was restructured.

---

## Upgrading your working copy

Your `Migrations` folder was generated on your machine and is not in this package,
so extracting Phase 2 over your tree leaves it alone. Then:

```powershell
cd backend
dotnet build
dotnet ef migrations add Phase2Configuration --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet run --project src/MySetu.FormEngine.Api
```

The API applies the new migration on startup. On the Angular side:

```powershell
cd frontend
npm install
npm start
```

If you would rather look at the SQL first, `db/phase2_schema_reference.sql` is a
hand-checked transcription of what the migration should produce — diff it against
the generated file.

---

## Try it

1. **Configuration → Modules → New module.** Code `vehicle inspection` normalises to
   `VEHICLE_INSPECTION` as you type. Icon `directions_car`.
2. **Configuration → Forms → New form.** Pick the module, code `daily check`, name
   "Daily Vehicle Check". It is created as a **Draft**.
3. Open the row menu → **Publish**.
4. **Reload the page.** "Vehicle Inspection" is now in the left menu, under a
   MODULES heading, with the icon you chose.
5. Click it. The module page lists the published form. The "Fill in" button is
   disabled — the renderer arrives in Phase 3.
6. **Configuration → Master data → New master list**, code `department`. Click the
   row to open its values and add a few.

At no point did anything get compiled. That is the acceptance criterion for this
phase.

---

## Verification performed

**PostgreSQL 16 — schema applied and asserted** (`db/phase2_verify.sql`, all pass,
re-runnable):

| Assertion | Result |
|---|---|
| A module code is unique while live, and reusable after a soft delete | pass |
| Form codes are unique per module and shareable across modules | pass |
| A new form defaults to `Draft` at the database level | pass |
| A module holding forms cannot be hard-deleted (`RESTRICT`, not cascade) | pass |
| The lookup query skips inactive values and orders by `display_order`; values cascade with their list | pass |
| Value codes are unique per list and shareable across lists | pass |
| Phase 1's permission seed is unaffected | pass |

**C# — compiled and executed**, `TreatWarningsAsErrors=true`, now **80 assertions**
(was 47). New coverage: 12 code-normalisation cases, normalisation idempotence, the
validation boundaries (length, leading digit, illegal characters), route-segment
derivation, the guarantee that anything the normaliser produces passes validation,
and every form-lifecycle transition including the refused self-transitions.

**Angular 20.3 — production build clean**, lazy chunks per feature.

**End-to-end in Chromium — 27 checks, all pass.** Because nuget.org is blocked in
the environment this was built in, the .NET API could not be compiled; so the built
Angular app was driven in a real browser against a stand-in API implementing the
same routes and the same envelope, backed by the **real PostgreSQL schema**. What
that covers:

- sign in, dashboard, all 15 permissions listed;
- the Modules screen rendering from its column metadata;
- live code normalisation in the dialog (`vehicle inspection 123` → `VEHICLE_INSPECTION_123`);
- a **duplicate code** keeping the dialog open and landing as a field error on the Code input;
- a code starting with a digit refused inline;
- the module dropdown on the form dialog populated from the API;
- a new form appearing as Draft, offering Publish and not Revert;
- publishing, then offering Revert and not Publish, and hiding Delete;
- the module appearing in the **sidebar after reload, read from the database**;
- the module page resolving by route segment and listing its published form;
- master lists, the drill-down into values, the back link, and the create-only Code
  field being absent when editing;
- no uncaught JavaScript errors.

Screenshots of the result are in `docs/screenshots/`.

### What this does not prove

The stand-in API matches the C# controllers' contract by inspection, not by
execution. It verifies the Angular side is correct **against that contract**; it
cannot catch a place where the real C# diverges from it. `dotnet build` on your
machine remains the first real test of the backend.

---

## One thing to decide before a plant deployment

`frontend/src/index.html` loads Roboto and **Material Icons from
fonts.googleapis.com at runtime**. Where that host is unreachable — an air-gapped
plant, a restricted-egress tenant — every icon renders as its ligature text
("menu", "search") instead of a glyph. You can see it in the screenshots: this
sandbox blocks Google, so the sidebar icons show as text stubs.

The fix is to self-host the two fonts under `frontend/public/fonts/` and replace the
two `<link>` tags with a local `@font-face`. I could not do it here because the font
files themselves are behind the blocked host. Say the word and I will wire it up in
Phase 3 — you would download the files once on your machine, and every tenant after
that is self-contained.

---

## Next

**Phase 3 — Dynamic Form Engine.** The form definition contract (sections → rows →
fields), the `ComponentRegistry`, `DynamicFormRenderer`, and the basic component
types. This is where a form definition stops being a name and starts being a form.
