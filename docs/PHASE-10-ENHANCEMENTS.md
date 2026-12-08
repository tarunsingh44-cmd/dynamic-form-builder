# Phase 10 — Dependent lists, person fields, approval override, dashboard, new look

Five improvements asked for before closing the project. Each one is configuration
an admin sets up in the screens; none of them names a module or a form in the
engine's code, and `tools/check-no-business-code.mjs` still prints `OK`.

1. **Dependent master lists and cascading dropdowns.** A list can hang off another
   list, for example Sub Area off Plant Area. A form's Sub Area dropdown then
   offers only the sub-areas of the area chosen.
2. **The administrator can approve any workflow.** This is a new permission,
   *Approve any step (override)*, which Administrator holds by default. Every
   override is recorded as one, and nobody can use it on their own submission.
3. **A modern look.** Navy sidebar, corporate blue with a teal accent, a soft grey
   page and white cards. A new sign-in screen.
4. **A dashboard with statistics that depend on what you are allowed to do.**
5. **A Person field in the form builder.** It lists the users (optionally only one
   role's people), and an approval step can be routed to the person chosen.

---

## 1. Dependent master lists and cascading dropdowns

### Setting it up (Master data screen)

- **Master data → edit a list → "Hangs off (parent list)".** Choose the parent
  list. Sub Area hangs off Plant Area.
- **Open the list's values.** A new column shows each value's parent. The value
  dialog gains a required **"Belongs to (Plant Area)"** choice.
- **In a form, select the Sub Area dropdown.** The properties panel gains
  **"Depends on"**. Pick the field where the area is chosen. If exactly one field
  on the form reads the parent list, it is chosen for you when you pick the
  master list.

It works inside tables too. A table column can depend on another column of the
same row, so each row's Sub Area follows that row's own Area. It can also depend
on a field outside the table.

![Sub Area values with their Plant Area](screenshots/phase10-sub-area-values.png)

### What the person filling the form sees

- Before an area is chosen, Sub Area says **"Choose the field this depends on first"**.
- After Plant 1 is chosen, it lists only Plant 1's sub-areas.
- If the area is changed, a sub-area that no longer belongs is **cleared**, so a
  stale choice can never be submitted by accident.

![Sub Area after choosing Utility Block](screenshots/phase10-cascade.png)

### What the server enforces

Nothing here depends on the browser behaving itself.

- **A sub-area must belong to the area chosen.** If a request pairs a sub-area
  with a different area, it is refused, even on a draft. The error message names
  both fields.
- **A list cannot hang off itself,** and loops are refused (Area off Sub Area off
  Area).
- **A list's parent cannot change once its values name parents.** Changing it
  would point all of them at the wrong list.
- **A parent list cannot be deleted while another list hangs off it.**
- **A value cannot be deleted while values sit under it.** The message suggests
  hiding it instead.
- **A value's parent must come from the parent list.**
- **In the builder, a field can depend only on a master-list choice.** The
  field's own list must hang off that choice's list. If it doesn't, the form
  refuses to save and says so, so the filter can never silently match nothing.

### Seed data

`masters.json` now makes **Sub Area hang off Plant Area**. Each of its 22 values
names its area, and 4 values were added so the Admin Building, Canteen and
Plant 2 have sub-areas too.

Re-running the seeder fills in missing parents only. It never changes a parent
that is already set.

The seeded Incident Report, Safety Observation and Work Permit forms have their
Sub Area depend on Area.

---

## 2. Approve any step (override)

**The permission.** A new permission, `submission.approve.any`, shown as
**"Approve any step (override)"**.

- The API grants it to the **Administrator** role by itself on startup, so every
  existing installation gets it.
- It can be given to any other role in Users & Roles, like every other permission.
- Anybody who does not hold it cannot give it out.

**The approvals inbox.** Holders see a **Mine / All pending** switch.

- *All pending* lists every pending step in the system.
- Steps that are not on your desk are marked **override**.

**Opening one of those records.** The decision panel says whose step it is and
that deciding it will be recorded as an override.

**After the decision:**

- The step is marked `decided_as_override` in the database, so an audit finds
  every override with one query.
- The history line says "Decided as an override (step was not on …'s desk)."
- The approval timeline shows an **override** tag.

**Still refused:**

- **Your own submission.** Self-approval stays blocked even with the override,
  whatever the step's self-approval switch says.
- **Steps that are not pending,** such as waiting, decided or cancelled steps.

**Visibility.** Holders can open any submission that has a pending step, because
they may need to decide it.

---

## 3. The new look

**Colours.** The palette is generated from **corporate blue `#1F4E9D`** with a
**teal accent `#0F9D8A`**. It lives in `src/_theme-colors.scss`, generated by
Angular Material's own `theme-color` schematic.

**Layout:**

- a navy gradient sidebar with a teal marker on the active item;
- a white, blurred toolbar;
- a soft grey page;
- white cards with a light shadow;
- rounder buttons and fields;
- table headers in small capitals;
- a branded sign-in screen.

**One place to change.** Every colour is a token defined once, at the top of
`src/styles.scss` (`--fe-brand`, `--fe-accent`, `--fe-nav-bg` and the status
colours). Re-branding a tenant means editing that block.

**No restructuring.** No screen was rearranged; the changes are style only. Every
earlier browser test still passes. Five checks were updated because what they
checked changed on purpose: the old Phase 1 dashboard, the permission count (now
16), and table headers now drawn in capitals.

![Sign in](screenshots/phase10-login.png)

---

## 4. The dashboard

The Phase 1 placeholder (account card, permission list) is replaced.
`GET /api/dashboard` returns only the blocks the caller's **permissions** allow,
and the page draws whatever arrives. No role name appears anywhere, so a role an
admin creates tomorrow gets the right dashboard.

| Block | Shown to holders of | What it shows |
| --- | --- | --- |
| **Approvals** | `submission.approve` | Waiting on you (the inbox's own number), overdue, what you approved and sent back in the last 30 days. Override holders also get *Pending everywhere*. |
| **My work** | `submission.create` or `submission.read.own` | Your drafts, in review, approved, sent back. Each tile opens the submissions list filtered to that status. Also your five most recent records. |
| **Across the organisation** | `submission.read.all` | Submitted this month (against last month), under review, approved this month, overdue approvals. Also a six-month trend chart, records by status, the busiest modules and forms over the last 90 days. |
| **Set-up** | any configuration or user-admin permission | Modules, published and draft forms, approval routes, master lists, active users, and system health. |

**Chart rules:**

- one hue;
- thin, rounded columns;
- only the latest month and the peak are labelled;
- a tooltip on hover and on keyboard focus;
- a "Show as table" option.

Long lists fold into "Other". The charts are plain SVG and HTML with no chart
library, so nothing new is downloaded and it works offline.

![Dashboard](screenshots/phase10-dashboard.png)
![Dashboard charts](screenshots/phase10-dashboard-charts.png)

---

## 5. The Person field

**The builder.** A new **Person** field sits in the builder palette under
Choices. In the properties panel, **"Only people holding"** limits it to one role
(for example, only Safety Officers); left empty, it offers every active user. A
Person field can also be a **table column**, such as "Action by" on each row.

**Filling it in.** The field is a type-ahead: typing filters by name, username,
department or designation.

- The stored answer is the person's **user id**.
- The screen, including the read-only record, shows their **name**.
- A person who has since left still shows by name on old records.

**The server checks:**

- the person exists;
- the person is active;
- the person holds the field's role.

A made-up id, or somebody without the role, is refused.

**The list is open to form fillers.** `GET /api/users/lookup` needs only
`form.read`, because everybody filling a form needs it. It returns names and
titles, not accounts.

**Routing an approval to the person chosen.** In the workflow step editor, choose
the new approver type **"The person chosen on the form"**, then the Person field.
If the form has one Person field, it is picked for you.

- The approver is resolved when the submission is handed in, like a reporting
  manager.
- If nobody was chosen, or the person has left, the step is open to any approver
  and is never stuck.
- The self-approval rule still applies.
- A role that a Person field uses cannot be deleted.

---

## The acceptance test covers all of it

`tools/acceptance/acceptance.mjs` has a new section 8. The Vehicle Inspection
definition file gained:

- an **Inspection Yard** list;
- a **Yard Bay** list that hangs off it;
- a Bay dropdown that depends on the Yard;
- an **"Inspected by"** Person field limited to Fleet Managers.

All of this is configuration in the file, which names roles and lists by name.

The runner then checks:

- the bay and person fields are wired as configured;
- the driver can read the Fleet Manager list;
- a bay from the other yard is refused;
- a person without the role is refused;
- a correct record stores both;
- the administrator can decide the Fleet Manager's step only as an override, and the override is recorded;
- the administrator cannot override their own submission.

The source scan still finds no business code.

---

## What was added

### Backend

| File | Change |
| --- | --- |
| `Domain/Configuration/Master.cs` | `Master.ParentMasterId`, `MasterItem.ParentItemId` |
| `Domain/Configuration/FormStructure.cs` | `FormField.DependsOn`, `FormField.UserRoleId` |
| `Domain/Enums/ComponentType.cs` | `User = 9`; allowed as a table column |
| `Domain/Enums/WorkflowEnums.cs` | `ApproverKind.FieldUser = 3` |
| `Domain/Workflow/*` | `WorkflowStep.ApproverFieldName`, `ApprovalTask.DecidedAsOverride` |
| `Domain/Rules/WorkflowRules.cs` | `CanOverride` (pending, not your own, holds the permission) |
| `Application/Security/AppRoles.cs`, `PermissionCatalog.cs` | `submission.approve.any` |
| `Application/Configuration/Dtos/*` | Parent fields on master DTOs; `ParentValue` on options; `DependsOn` / `UserRoleId` / `UserRoleName` on fields. All are left out of the JSON when empty, so existing snapshot hashes do not change. |
| `Application/Configuration/FormStructureValidator.cs` | Dependency and Person-field rules; returns the list pairs for the database check |
| `Application/Submissions/SubmissionValidator.cs` | Person answers must be ids; cascading choices must sit under the parent answer (rows included) |
| `Application/Workflow/*` | `ApproverFieldName` on steps, validation for "person chosen on the form", `CanDecideAsOverride` / `DecidedAsOverride` / `IsYours` on DTOs, inbox `allPending` |
| `Application/Dashboard/DashboardDtos.cs` | **New.** Dashboard contract and service interface |
| `Application/Auth/*` | `LookupPeopleAsync`, `LookupRolesAsync`, `PersonOptionDto`, `RoleOptionDto` |
| `Infrastructure/Configuration/MasterDataService.cs` | Parent lists and values, their checks, parents on lookups |
| `Infrastructure/Configuration/FormStructureService.cs` | Parent codes on options, dependency and role checks on save, new columns mapped |
| `Infrastructure/Submissions/SubmissionService.cs` | People chosen must exist, be active and hold the role |
| `Infrastructure/Workflow/ApprovalService.cs` | Route to the person chosen; the override; "all pending"; override visibility |
| `Infrastructure/Workflow/WorkflowService.cs` | Saves and returns `ApproverFieldName` |
| `Infrastructure/Identity/*` | People and role lookups; a role used by a Person field cannot be deleted |
| `Infrastructure/Seed/DbSeeder.cs` | Administrator gains any permission a release adds |
| `Infrastructure/Dashboard/DashboardService.cs` | **New.** |
| `Infrastructure/Persistence/Configurations/*` | New columns and the two RESTRICT keys |
| `Api/Controllers/DashboardController.cs` | **New.** `GET api/dashboard` |
| `Api/Controllers/UsersController.cs` | `GET api/users/lookup`, `GET api/users/lookup/roles` (need `form.read`) |
| `Api/Controllers/ApprovalsController.cs` | `?all=true` |
| `tests/.../SmokeChecks/Program.cs` | 26 new checks (271 total); the two type-count guards updated for the Person type |

### Frontend

| File | Change |
| --- | --- |
| `styles.scss`, `_theme-colors.scss` | The theme and its tokens |
| `layout/shell.component.scss`, `features/auth/login.component.scss` | Navy sidebar, toolbar, sign-in |
| `features/home/*` | **Rebuilt** dashboard, plus `charts/column-chart` and `charts/bar-list` |
| `dynamic-form/fields/choice-fields.component.ts` | Dropdown and radio cascade on their parent field |
| `dynamic-form/fields/user-field.component.ts` | **New.** The Person field |
| `dynamic-form/component-registry.ts` | Registers Person |
| `core/services/people.service.ts` | **New.** People and role lookups, cached per role |
| `features/admin/forms/builder/*` | "Depends on", "Only people holding", Person as a column type |
| `features/admin/masters/*` | Parent list and parent value |
| `features/admin/workflows/*` | "The person chosen on the form" |
| `features/approvals/*` | Mine / All pending, override notice and tag |
| `core/models/*`, `core/auth/auth.models.ts` | The new shapes and the permission |

### Database

`db/phase10_schema_reference.sql` covers:

- two columns and two RESTRICT keys for the master lists;
- two form-field columns;
- one workflow-step column;
- one approval-task column.

`db/phase10_verify.sql` has 6 assertions.

### Tools

- `tools/seed/seed.mjs` and `data/masters.json` add parent lists and parent
  values; the three seed forms cascade Sub Area on Area.
- `tools/acceptance/*` handles `parentMaster`, parent values, Person fields named
  by role, `approverFieldName`, and the new section 8.

---

## Running it

```powershell
# 1. Migration
cd backend
dotnet build
dotnet ef migrations add Phase10Enhancements --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet ef database update --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet run --project src/MySetu.FormEngine.Api    # grants the override to Administrator on startup

# 2. In another window: link Sub Area to Plant Area in your data
cd D:\DynamicFromBuilder
node tools/seed/seed.mjs --api http://localhost:5080 --password Admin@12345

# 3. The acceptance test
node tools/acceptance/acceptance.mjs --api http://localhost:5080 --password Admin@12345

# 4. Frontend (no new packages this time)
cd frontend
npm start
```

**Diff the generated migration.** Compare it with
`db/phase10_schema_reference.sql`. It should contain six `AddColumn`s, two foreign
keys and two indexes, and nothing else.

**Sign out and in again.** The override permission is in your token only after a
fresh sign-in.

**Your existing Incident / Observation / Permit forms.** The seeder leaves them
alone. To make their Sub Area depend on Area, do one of these:

- open each form in the builder, select Sub Area, set **Depends on → Plant Area**, then save and publish;
- if you have not edited the seeded forms, run the seeder once with `--update-forms`.

---

## What to check after running

### Dependent lists

1. **Master data.** Sub Area shows *Hangs off: Plant Area*. Open its values: every value names its area.
2. **New Sub Area value.** Saving without *Belongs to* is refused. Choose Maintenance Workshop and save: it appears under that area.
3. **Edit Plant Area.** Set *Hangs off* to Sub Area: this is refused as a loop.
4. **Try to delete Plant 1.** This is refused while sub-areas sit under it.
5. **Open a Work Permit.** Sub Area asks you to choose the area first. Choose *Plant 1*: only its four sub-areas are offered. Pick one, then switch the area to *Utility Block*: Sub Area clears.

### The builder and the Person field

6. **In a draft form, add a Person field** (Choices → Person). Set *Only people holding → Safety Officer* and save.
7. **Add two dropdowns** reading Plant Area and Sub Area. Select the Sub Area one: *Depends on* offers the Area field. Save.
8. **Workflows → a route on that form → Add step → Who approves → *The person chosen on the form*.** The person field is picked for you. Save and publish.
9. **Fill the form as an employee.** Type part of a name: only Safety Officers are offered. Submit. The approval goes to the person you chose, and the read-only record shows their name.

### The override

10. **Sign in as admin → Pending approvals → *All pending*.** The step from check 9 is listed and marked **override**.
11. **Open it.** The panel says whose step it is. Approve. The timeline shows **override** and the history says "Decided as an override".
12. **As admin, submit a record of your own that routes to somebody else, then try to approve it.** It is refused.
13. **Sign in as someone without the override** (for example a Safety Officer). There is no *All pending* switch.

### Dashboard and look

14. **Sign in as an employee.** Only *My work* and recent records show. The tiles open the matching lists.
15. **Sign in as an approver, then as admin.** Approvals, organisation charts and set-up appear as each person's permissions allow. *Waiting on you* matches the sidebar badge.
16. **The look.** Navy sidebar, blue and teal, grey page, white cards, and the new sign-in screen.

---

## How this was verified

nuget.org is blocked through this sandbox's proxy, so EF Core cannot be run here.
The acceptance runner against your API is the first real run on EF Core.

| What | How | Result |
| --- | --- | --- |
| The C# compiles | All four projects compiled by source against EF stubs | `Build succeeded`, 0 warnings |
| The EF tracked-parent trap | `tools/check-ef-tracking.py` | clean |
| Engine rules | Smoke checks | **271/271**. Breaking the override self-check, the cascade check or the loop check makes them fail. |
| Seed and acceptance definitions | `FormStructureValidator` / `FormEvaluator` / `WorkflowValidator` plus parent-list consistency | **135/135** |
| Phase 8 engine | Workflow harness | **48/48** |
| The schema | `phase10_schema_reference.sql` on PostgreSQL 16, then `phase10_verify.sql` | **6/6**. Dropping a key or a default makes it fail. |
| The acceptance runner | Against the stand-in API on the real schema | **PASSED** every run (184–191 checks, depending on what earlier runs left in place) |
| No business code | `check-no-business-code.mjs` | clean |
| The screens | Phase 10 browser suite in Chromium | **64/64**. Removing the cascade clear makes it fail. |
| Nothing regressed | Phase 1–9 browser suites | **358/358** (5 checks updated for the new dashboard, the 16th permission and capitalised headers) |

---

## Still open

These are carried over from Phase 9:

- **Password change is enforced only by Angular.** The API does not yet refuse
  other requests from somebody who must change their password.
- **Access lasts until the token expires.** Deactivating someone or removing a
  role takes effect at their next token refresh, up to 60 minutes later.

New in this phase:

- **The dark theme was dropped.** The app is now designed and shown in light mode
  only.
- **The Person list is capped at 2,000 people per role,** which is enough for a
  plant. A searchable server-side lookup would be the next step for a very large
  organisation.
