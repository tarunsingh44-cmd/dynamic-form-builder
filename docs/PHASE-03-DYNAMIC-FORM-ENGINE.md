# Phase 3 — The Dynamic Form Engine

Phase 2 made a form a name in a table. This phase makes it a form.

An admin now describes sections, rows and fields as data; Angular draws them without
knowing what any of them mean. There is no `VehicleInspectionComponent`, and there
never will be — the acceptance criterion from your spec is satisfied for the first
time in a way you can see on screen.

---

## Architecture for this phase

### The data: three tables under a form

```
form_definitions ──< form_sections ──< form_rows ──< form_fields
```

- **`form_sections`** — a titled group, optionally collapsible. Its `code` is unique
  per form, so Phase 6's workflow can say "the Approver may edit the FINDINGS
  section" without pointing at a database id.
- **`form_rows`** — a horizontal band. Rows exist so the drag-and-drop builder in
  Phase 4 has somewhere to drop a field *beside* another one, rather than only below
  it.
- **`form_fields`** — one input. It carries its component type, its label, its flags
  (required / read-only / hidden), its column span, and either a `master_code` or a
  fixed option list.

**These three are `AuditedEntity`, not `AuditableEntity` — audit columns, no soft
delete.** That is deliberate, and it is the decision the rest of the phase rests on.
Nothing in the system references a section, row or field by id: submissions are keyed
by **field name**, workflows by **section code**, calculations by field name. So when
a structure is re-saved, the old rows can genuinely go away. They cascade from the
form, and a replace-the-whole-structure save is a delete plus an insert inside one
transaction. Had they been soft-deleted, every read would have to filter them and
every unique index would need a `WHERE is_deleted = false` that buys nothing.

### The field name is the contract

A submission stores `{"vehicleNumber": "MH-12-AB-1234"}`. That key is the field name,
and it is the only durable identifier a field has. So:

- `FieldNameRules` (Domain, dependency-free) normalises `"  incident date "` into
  `incidentDate` — **keeping the author's casing** rather than forcing a convention,
  because the name shows up in exported data that humans read.
- Reserved keys are refused: `id`, `status`, `createdAt`, `__proto__`, `constructor`
  and the rest. `__proto__` is not paranoia — it is a real prototype-pollution hole
  the moment a submission object is built from user-named keys.
- Field names are unique **within a form**, enforced by a database index, not only by
  the validator. Two forms may both have `remarks`.

### One registry, eight components, no `switch`

```
ComponentType (data)  →  ComponentRegistry (Map)  →  ngComponentOutlet  →  the field
```

`ComponentRegistry` is a `Map<ComponentType, Type<unknown>>`. The renderer asks it
for a type and hands the answer to `ngComponentOutlet`. There is **no `switch` on
field type anywhere in the Angular source** — adding a file-upload component in Phase
5 means writing the component and adding one line to the map.

`resolve()` never throws. An unknown type falls back to `UnsupportedFieldComponent`,
which draws a labelled placeholder saying so. A form definition written by a future
version of the builder therefore degrades to "this field needs a newer client"
instead of a blank page.

The eight types in this phase: `textbox`, `textarea`, `number`, `decimal`, `date`,
`dropdown`, `radio`, `checkbox`.

### A field component sees its field and nothing else

Every field extends `DynamicFieldBase`, whose entire surface is two inputs: its own
`FormFieldDefinition` and its own `FormControl`. A field component never sees the
form, never sees a sibling, and never knows which module it belongs to. That is the
property that lets one component serve every form the product will ever have.

### The form is a flat `FormGroup`

Not nested by section. `DynamicFormFactory.build()` produces one `FormGroup` keyed by
field name, because submissions, the Phase 5 rules, and the Phase 8 calculations all
address fields by name. A nested group would mean every one of those has to know
which section a field currently lives in — and then a field moving between sections
in the builder would silently break a rule.

Two details in the factory that are easy to get wrong:

- **`toSubmissionValue` uses `getRawValue()`, not `.value`.** A disabled control is
  excluded from `.value`. Read-only fields are disabled. So `.value` would silently
  drop every read-only answer from every submission — a data-loss bug that no test
  catches unless you look for it.
- **Dates are serialised by hand, not with `toISOString()`.** `toISOString` converts
  to UTC first, so an inspection dated 1 June at 00:00 IST is stored as 31 May. The
  factory writes `yyyy-MM-dd` from the local date parts.

### Dates read and type as dd/MM/yyyy, everywhere

`DayFirstDateAdapter` (in `core/forms/`) replaces Material's native adapter.

This is worth a paragraph because the obvious fix does not work. `MAT_DATE_LOCALE`
controls how a date is **displayed**, but the native adapter's `parse()` is
`new Date(Date.parse(value))` — it ignores the locale entirely and follows the
browser's own rules. On a laptop set to en-US, `15/06/2026` is simply rejected, and,
much worse, `06/07/2026` is read as **7 June** rather than 6 July. A date field that
is quietly wrong by a month, on a safety record, is not a cosmetic problem, and a
plant floor is exactly where browser locales are least predictable.

So the adapter fixes the format in the product rather than leaving it to the machine.
It also refuses `31/02/2026` instead of rolling it forward to 3 March. No extra
package: the moment and date-fns adapters would do the same job, but they are another
dependency to carry into an air-gapped plant for thirty lines of arithmetic.

### Master-backed options are resolved by the server, every time

A dropdown stores `masterCode: "DEPARTMENT"`, never a copy of the department list.
The read endpoint resolves it — one query for every master the form references, not
one per field — and returns the **active** values in display order. Add a department
tomorrow and every form using that list has it, with nothing re-saved.

Fixed option lists are still supported for the genuinely local case ("Passed /
Failed") and are stored as JSONB.

### Save semantics: replace the whole structure

`PUT /api/forms/{id}/definition` takes the entire structure and replaces it, inside a
transaction. Not a patch. A builder canvas produces a whole tree on every save, so a
patch protocol would mean diffing on the client and trusting the diff — and a dropped
delete would leave an orphan field that shows up in a submission six weeks later.

Validation is pure and lives in the Application layer (`FormStructureValidator`, no
NuGet dependencies, therefore unit-testable on any build agent). Its errors are keyed
by **path**:

```
sections[0].rows[1].fields[2].fieldName → "Another field in this form is already called 'remarks'."
```

Phase 4's builder will use those exact paths to put a red outline on the offending
card. The temporary JSON editor in this phase already lists them path-first.

### The same renderer, both times

`/admin/forms/:formId/structure` (the admin preview) and
`/modules/:moduleCode/forms/:formCode` (what an operator fills in) instantiate the
**same** `DynamicFormRendererComponent` with the same contract. The spec asked for
that explicitly, and the e2e suite asserts it rather than trusting it.

### The temporary JSON editor

The structure screen is a JSON box with a live preview beside it, labelled on screen
as temporary. Phase 4 replaces the box with the drag-and-drop canvas; **everything
around it survives** — the preview, the save round-trip, the path-keyed error
mapping, the "Stored answers" tab — because the builder will produce exactly the same
`SaveFormStructureRequest` this box produces.

It exists now for a specific reason: without it, Phase 3 could only be exercised
through Swagger, and a definition contract nobody has driven end to end is a contract
nobody has really checked.

---

## Files

### Added — backend

| File | Purpose |
|---|---|
| `Domain/Enums/ComponentType.cs` | The eight types, plus `ComponentTypeTraits` (needs options / numeric / text / boolean) so validation asks a question instead of listing types. |
| `Domain/Rules/FieldNameRules.cs` | Normalise, validate, reserved-key list. Pure and dependency-free. |
| `Domain/Common/AuditedEntity.cs` | Audit columns without soft delete, with the reasoning in the file. |
| `Domain/Configuration/FormStructure.cs` | `FormSection`, `FormRow`, `FormField`. |
| `Application/Configuration/Dtos/FormStructureDtos.cs` | The read contract (`FormDefinitionContractDto`, options already resolved) and the write contract (`SaveFormStructureRequest`). |
| `Application/Configuration/FormStructureValidator.cs` | Every structural rule, path-keyed, pure. Also collects the master codes the service must check. |
| `Application/Configuration/IFormStructureService.cs` | The service contract. |
| `Infrastructure/Persistence/Configurations/FormStructureConfigurations.cs` | EF mapping, the unique `(form_definition_id, field_name)` index, JSONB columns. |
| `Infrastructure/Configuration/FormStructureService.cs` | Read with one-query master resolution; transactional replace-whole-structure save. |

### Changed — backend

| File | Change |
|---|---|
| `Api/Controllers/FormsController.cs` | Three endpoints added: `GET {id}/definition`, `GET by-code/{moduleCode}/{formCode}/definition`, `PUT {id}/definition`. |
| `Infrastructure/Persistence/AppDbContext.cs` | Three `DbSet`s. |
| `Infrastructure/DependencyInjection.cs` | One service registration. |

### Added — frontend

| File | Purpose |
|---|---|
| `core/models/form-structure.models.ts` | Contract types, plus `toSaveRequest()` — which sends `masterCode` and *empty* options for master-backed fields, so a live list is never frozen into a saved form. |
| `core/forms/day-first-date-adapter.ts` | dd/MM/yyyy on every machine. See above. |
| `dynamic-form/dynamic-field.base.ts` | The two-input base every field component extends. |
| `dynamic-form/component-registry.ts` | The `Map`. The extension point for every later phase. |
| `dynamic-form/dynamic-form.factory.ts` | Builds the flat `FormGroup`, applies validators from configuration, maps back to submission values. |
| `dynamic-form/dynamic-form-renderer.component.*` | Sections, the 12-column row grid, `ngComponentOutlet`. |
| `dynamic-form/fields/text-fields.component.ts` | Textbox, textarea. |
| `dynamic-form/fields/number-fields.component.ts` | Number, decimal, date. |
| `dynamic-form/fields/choice-fields.component.ts` | Dropdown, radio, checkbox. |
| `dynamic-form/fields/unsupported-field.component.ts` | The fallback that keeps an unknown type from blanking the page. |
| `features/admin/forms/form-structure.page.*` | The temporary JSON editor, live preview and stored-answers tab. |
| `features/modules/form-fill.component.*` | What an operator sees. Submit is disabled until Phase 7. |

### Changed — frontend

| File | Change |
|---|---|
| `app.config.ts` | `provideNativeDateAdapter()`, then the day-first adapter and its formats. |
| `app.routes.ts` | Two routes added; **admin routes now require write permissions** (see below). |
| `core/services/configuration.services.ts` | Three methods on `FormDefinitionService`. |
| `features/admin/forms/forms.page.ts` | **Only active modules in the picker** (see below). |
| `features/modules/module-home.component.html` | The "Fill in" button is live. |
| `shared/crud/*` | The generic-variance default (`T = any`) so a typed config assigns to the component input. |

Nothing existing was restructured.

---

## The two Phase 2 points you raised

**1. `/admin/modules` in the address bar said "You do not have access to that" for a
Manager who could see the menu item.**

That was my inconsistency, not a design decision: the sidebar was gated on the
*write* permission, the route guard on *read*. A Manager has `module.read` but not
`module.write`, so the guard let them in and then every button on the page was
disabled — the worst of both answers.

Fixed by making the route guards match the screens. Every `/admin/*` route now
requires the **write** permission, because a configuration screen with nothing
enabled is not a screen worth reaching. A Manager now gets the same answer from the
menu and from the address bar.

**2. Inactive modules appeared in the Forms page dropdown.**

Fixed, with one wrinkle worth knowing about. The **create/edit dialog** lists active
modules only. But if you open a form whose module was deactivated *after* the form
was created, that module is fetched and appended to the list, labelled
`Engineering (inactive)`. Without that, opening the dialog would silently blank a
required field, and saving would move the form somewhere you did not choose.

The **filter bar** above the list still shows every module, active or not — you need
to be able to find the forms that belong to a module you have just deactivated.

---

## Upgrading your working copy

Same pattern as Phase 2. Your `Migrations` folder is not in this package, so
extracting over your tree leaves it alone.

```powershell
cd backend
dotnet build
dotnet ef migrations add Phase3FormStructure --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet run --project src/MySetu.FormEngine.Api
```

You should end up with **16 tables** plus `__ef_migrations_history` — the 13 from
Phase 2 plus `form_sections`, `form_rows`, `form_fields`.

```powershell
cd frontend
npm install
npm start
```

`db/phase3_schema_reference.sql` is a hand-checked transcription of what the
migration should produce, if you would rather read the SQL first.

---

## Try it

1. **Configuration → Forms**, open the row menu on a *draft* form → **Edit
   structure**. (A published form opens read-only; revert it to draft first.)
2. The JSON box starts with the form's current structure — empty, to begin with.
   Paste a structure in. The shape is one `sections` array; each section has `rows`,
   each row has `fields`.
3. Click **Preview**. The right pane draws it immediately, without saving.
4. Click **Save structure**. Now break something — give two fields the same
   `fieldName`, or point a dropdown at a master list that does not exist — and save
   again. The error names the exact path, `sections[0].rows[1].fields[2].fieldName`.
5. Switch to the **Stored answers** tab and type in the preview. That JSON is exactly
   what Phase 7 will save.
6. Publish the form, then open it from the left menu as an end user. **Same
   renderer.** Submit is disabled — that is Phase 7.

Nothing was compiled between steps 1 and 6. That is the acceptance criterion.

---

## Verification performed

**PostgreSQL 16 — schema applied and asserted** (`db/phase3_verify.sql`, all pass,
re-runnable):

| Assertion | Result |
|---|---|
| Field names are unique within a form | pass |
| Section codes are unique per form and shareable across forms | pass |
| Deleting a form cascades to its sections, rows and fields | pass |
| Deleting a section clears its rows and fields — the replace-save depends on this | pass |
| Validation rules and fixed options round-trip through JSONB | pass |
| A field resolves its choices from master data in one query | pass |
| Phases 1 and 2 intact, 16 tables present | pass |

**C# — compiled and executed**, `TreatWarningsAsErrors=true`, now **115 assertions**
(was 80). New coverage: field-name normalisation and the reserved-key list, every
structural validation rule, the trait groups (asserting every component type falls
into exactly one), and that errors come back keyed by path.

**Angular 20.3 — production build clean**, lazy chunks per feature.

**End-to-end in Chromium — 36 checks, all pass.** As in Phase 2: nuget.org is blocked
in the environment this was built in, so the built Angular app was driven in a real
browser against a stand-in API implementing the same routes and envelope, backed by
the **real PostgreSQL schema**. What it covers:

- The registry draws all eight component types from configuration alone
- A hidden field is not drawn but still has a control and still produces an answer
- A read-only field is disabled, keeps its default, and **is still included in the
  answers** (the `getRawValue()` bug, asserted rather than assumed)
- A dropdown resolves its options from the master list, and an **inactive** master
  value is not offered
- Answers are keyed by field name; a checkbox default is a boolean, not a string
- Duplicate field names, an optionless dropdown, and an unknown master code are all
  rejected — with the path the builder will need
- Required, minimum-length and whole-number validation all come from the definition
- A date typed as `15/06/2026` is accepted and read as 15 June
- The end-user page reaches the form by module and form code, and the **same**
  renderer draws it

**Phase 2's 27 e2e checks were re-run and still pass** — the date-adapter change
touches every screen with a date on it, so this was not optional.

### Three real bugs this found

Worth recording, because they are the kind that do not announce themselves:

1. **`hasError` was a `computed()` over `control.invalid` and `control.touched`.**
   Neither is a signal, so the computed cached its first answer and never
   recalculated — validation messages would simply never appear, on any field, ever.
   It is now a plain method.
2. **The date parsing problem described above.** The first attempt (`MAT_DATE_LOCALE`
   alone) looked right and did nothing, which is how this class of bug survives code
   review.
3. **An unknown master code returned only the per-field detail**, losing the summary
   that explains what actually went wrong. The summary is now shown above the list.

### What this does not prove

The stand-in API matches the C# controllers' contract by inspection, not by
execution. It verifies the Angular side against that contract; it cannot catch a
place where the real C# diverges from it. `dotnet build` on your machine is still the
first real test of the backend.

---

## Still open

**Google Fonts.** `frontend/src/index.html` still loads Roboto and Material Icons
from `fonts.googleapis.com` at runtime. You can see the cost in the screenshots —
this sandbox blocks Google, so sidebar icons render as their ligature text. On your
machine it looks correct; in an air-gapped plant it will not. Self-hosting is a
fifteen-minute job I cannot do here, because the font files are behind the blocked
host. Say the word for Phase 4.

---

## Next

**Phase 4 — the Drag & Drop Form Builder.** Angular CDK drag-and-drop over the
canvas, a field palette, a properties panel, and section/row manipulation — producing
the same `SaveFormStructureRequest` the JSON box produces today, against the same
endpoint, rendered by the same renderer.
