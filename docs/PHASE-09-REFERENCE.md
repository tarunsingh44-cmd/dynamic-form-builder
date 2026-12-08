# Phase 9 — Reference implementation, Users & Roles, acceptance

This is the last phase. It answers the product's single acceptance question:

> **Can an admin create a new form and workflow without a developer modifying
> Angular or .NET business code?**

The answer is a script you run against your own API, not a claim in a document.
`tools/acceptance/acceptance.mjs` builds two modules that did not exist when the
engine was written, **Vehicle Inspection** and **Employee Training Request**. It
builds them entirely through the public API that the admin screens call, runs real
submissions through them as five different people, and then scans the engine's
source to show that neither module is named anywhere in it.

Phase 9 also closes the gaps that stopped an admin doing everything alone:

- a **Users & Roles** screen, so a new approver role ("Fleet Manager", "Plant Head") no longer needs a developer or SQL;
- a **show sections as tabs** option, used by the legacy **Safety Monthly Report**, which is rebuilt as configuration with all 13 sections;
- **fonts and icons served by the app itself**, so plants without internet access see icons instead of words.

---

## What an admin can now do without a developer

| Task | Where |
| --- | --- |
| Create a role and tick what it may do | Users & Roles → Roles → **New role** |
| Change what a role may do | Roles → row menu → **Edit** |
| Delete a role nobody uses | Roles → row menu → **Delete** |
| Create a user with several roles and a reporting manager | Users & Roles → **New user** |
| Change a user's roles, manager, details, or active state | Users → row menu → **Edit** |
| Reset a forgotten password (they must change it at next sign-in) | Users → row menu → **Reset password** |
| Deactivate someone who has left | Users → row menu → **Deactivate** |
| Route an approval step to a role created five minutes ago | Workflows → **Edit steps** (the new role is in the list immediately) |
| Show a long form as tabs | Form builder → **Tabs: off / on** in the toolbar |
| Change a route that has already produced approvals | Workflows → **Edit steps** (this used to fail — see below) |

Together with Phases 2–8, that is the whole chain: module → master lists → form
(sections, tables, rules, formulas) → publish → roles and people → approval
route → publish.

---

## Users & Roles — the rules the server enforces

The specification says: *"Backend must enforce permissions. Never trust
authorization information sent from Angular."* Every rule below is checked in
`UserAdminService` / `RoleAdminService`. The screen greys things out as a
convenience; a direct API call gets the same refusal (403 or 400, with the reason).

**Nobody gives out a permission they do not hold.** This applies both when giving
someone a role and when editing what a role may do. A user manager who holds
`user.write` but not `workflow.write` cannot create a role with `workflow.write`,
and cannot give anyone a role that has it. On the screen, those boxes are greyed
out and say why. Removing a permission is always allowed.

**Nobody manages someone more powerful than themselves.** If the target person
holds any permission the caller does not, the caller cannot edit them, reset their
password, or deactivate them. Without this, a user manager could reset the
administrator's password and sign in as them. The acceptance runner and the browser
suite both try exactly that and expect a 403.

**Nobody locks everybody out.**

- You cannot deactivate yourself.
- You cannot remove your own Administrator role.
- The last active administrator cannot be deactivated or demoted.
- The Administrator role itself is locked: it always holds all 15 permissions, and the dialog opens read-only.

**Built-in roles keep their names** (Administrator, Employee, Manager, Safety
Officer), because the engine seeds them by name. What each may do can still be
changed, but a built-in role cannot be left with no permissions at all.

**A role in use cannot be deleted.** "In use" means held by anyone, named by a live
approval step, or awaited by a pending approval. The screen shows how many people
and steps use each role, and Delete stays greyed out, reading *Delete (in use)*,
until the role is unused.

**Reporting managers cannot loop.** A person cannot be their own manager, the
manager must be an active user, and a chain like "A reports to B, B reports to A"
is refused. The check walks the whole chain upward, so longer loops are caught too.
Without it, a reporting-manager approval step would go round in a circle.

**Revoking access takes effect at the next token refresh.** Deactivating someone,
removing a role, or resetting a password revokes all of that person's refresh
tokens. Their current access token still works until it expires (at most 60
minutes, `Jwt:AccessTokenMinutes`); after that they are signed out.

The permission list itself comes from the server (`GET /api/roles/permissions`):
15 permissions in three groups, each with a label and a plain-English description.
Angular has no list of its own to drift out of date.

![Users](screenshots/phase9-users.png)
![Editing a role](screenshots/phase9-role.png)

---

## Sections as tabs

Tabs are a presentation choice set per form. The sections, fields, rules and
answers are exactly the same whichever way the form is drawn, and a submission
made on the tabbed layout is identical to one made on the stacked layout.

- **Builder**: the toolbar has a **Tabs: off / on** button. The preview shows the draft as tabs before it is saved, and Save stores the choice with the structure.
- **Filling in**: each visible section becomes a tab. A section hidden by a rule disappears from the tab strip.
- **Errors**: each tab shows a red count of the fields on it that need attention.
- **Submit**: if you press Submit while the problem is on another tab, the form moves you to the first tab with a problem. It stays put if the tab you are on has problems of its own.
- **Server errors**: when the server rejects a submission the browser thought was fine, the form jumps to the first tab with an error in the same way.
- **Read-only record**: drawn with the same tabs.
- **Existing forms**: they default to off and look exactly as before. An older client that saves without mentioning the setting leaves it as it was.

---

## The Safety Monthly Report — the legacy form as configuration

`tools/seed/data/forms/safety-monthly-report.json` has all 13 legacy sections, in
the legacy order, drawn as tabs:

> Man Power · Accident / Incident · Plant Safety Inspection · Safety Observation ·
> PHA · Safety Committee · Work Permit · Occupational Health · Training · Capex ·
> Legal & Statutory · Action Tracking · Other

The form has 75 fields, 9 repeating tables, 29 calculated values and 5 rules. The
calculations are the ones the legacy report computed by hand:

- LTIFR, TRIFR and severity rate per million man-hours, all taken from the Man Power tab's man-hours;
- observation closure %;
- permit compliance %;
- capex utilisation;
- training man-hours.

The rules are conditional:

- a serious incident needs a summary;
- a committee that met lists its meetings;
- one that did not explains why;
- occupational illness needs remarks;
- a legal notice needs its details.

It lives in the EHS Performance module alongside the existing Monthly EHS
Performance Report. The seeder adds it; nothing in the engine knows it exists.

![The Safety Monthly Report after a failed submit](screenshots/phase9-monthly-report-tabs.png)

---

## Fonts and icons ship with the app

Roboto and Material Icons now come from npm packages
(`@fontsource/roboto`, `material-icons`) and are bundled into the build.
`index.html` no longer links to Google. On a machine with no internet access, the
sidebar shows icons rather than the words "dashboard", "description" and so on.

---

## Bugs found and fixed in this phase

The acceptance runner was written to find the places where the engine was *not*
yet good enough. It found real ones.

**1. Editing a route that had already been used failed (Phase 8).**
Saving steps replaced them by deleting the old ones. Approval tasks point at their
step with a RESTRICT foreign key, deliberately, so the audit trail cannot be
deleted. As a result, the first time an admin edited a route that had produced any
approvals, the save failed with a foreign-key error.

Now a step that approvals point at is **retired** (`workflow_steps.is_retired`)
instead of deleted. It is kept for the approvals that still read it and is
invisible to the route itself. A step nothing points at is still deleted. The
unique "one step per position" index now covers live steps only. The acceptance
runner's section 5 edits a used route and checks that old and new approvals both
still read correctly.

**2. Reference numbers could repeat, and the second submit failed (Phase 7).**
Numbers were counted per form row. When the same form code existed in two modules,
both counted from 1, so the second `VEHICLE_INSPECTION_CHECKLIST-2026-000001` hit
the unique index and the submit failed. Numbers are now counted per form **code**.
A counter row left behind by the old logic can only push the number up, never back.
`db/phase9_verify.sql` covers this, and with the old statement put back it fails
with `1,1,2,2,3`.

**3. Re-running the seeder overwrote forms edited in the builder.**
Existing forms are now left exactly as they are. `--update-forms` rewrites them
when you actually want that.

**4. The submit message used internal names.**
It said *"9 fields need attention: reportMonth, reportYear…"*. It now uses the
labels people see: *"Month, Year, Plant / Department…"*.

**5. The engine's own source named a business module.**
A placeholder in the modules screen said `VEHICLE_INSPECTION`. It is harmless, but
it is exactly what the no-business-code check exists to catch, so it now says
`MY_MODULE`.

---

## What was added

### Backend

| File | Change |
| --- | --- |
| `Application/Security/PermissionCatalog.cs` | **New.** The 15 permissions with group, label and description |
| `Application/Auth/Dtos/UserAdminDtos.cs` | **New.** User, role and permission DTOs |
| `Application/Auth/IAuthService.cs` | `IUserAdminService` gains get / update / reset password; new `IRoleAdminService` |
| `Application/Auth/Dtos/AuthDtos.cs` | `CreateUserRequest` gains `EmployeeCode`, `ManagerId` |
| `Infrastructure/Identity/UserAdminService.cs` | Edit, reset password and the guards above. Search and create logic are unchanged |
| `Infrastructure/Identity/RoleAdminService.cs` | **New.** Role create / edit / delete with the guards above |
| `Api/Controllers/UsersController.cs` | `GET {id}`, `PUT {id}`, `POST {id}/reset-password` |
| `Api/Controllers/RolesController.cs` | **New.** `api/roles` — list and permissions (user.read); create, edit, delete (user.write) |
| `Infrastructure/DependencyInjection.cs` | Registers `IRoleAdminService` |
| `Domain/Configuration/FormDefinition.cs` | `ShowSectionsAsTabs` |
| `Application/Configuration/Dtos/FormStructureDtos.cs` | Tabs flag on the contract (left out of the snapshot when false, so existing snapshot hashes do not change) and on the save request (null = leave as is) |
| `Infrastructure/Configuration/FormStructureService.cs` | Reads and saves the flag |
| `Domain/Workflow/WorkflowDefinition.cs` | `WorkflowStep.IsRetired` |
| `Infrastructure/Persistence/Configurations/WorkflowConfigurations.cs` | Step position index filtered to live steps |
| `Infrastructure/Workflow/WorkflowService.cs` | Retire-instead-of-delete when saving steps; publish and build ignore retired steps |
| `Infrastructure/Workflow/ApprovalService.cs` | Starting a round ignores retired steps |
| `Infrastructure/Submissions/SubmissionService.cs` | Reference counter per form code |
| `tests/.../SmokeChecks/Program.cs` | Three permission-catalogue checks (245 total) |

### Frontend

| File | Change |
| --- | --- |
| `core/models/admin.models.ts`, `core/services/admin.service.ts` | **New.** Users and roles API |
| `features/admin/users/*` | **New.** Users list, user dialog, reset-password dialog |
| `features/admin/roles/*` | **New.** Roles list and role dialog |
| `app.routes.ts` | `admin/users`, `admin/roles` (need `user.read`) |
| `dynamic-form/dynamic-form-renderer.component.*` | Tabs, per-tab error counts, jump to the first tab with a problem |
| `features/admin/forms/builder/*` | Tabs toggle, preview, save |
| `core/models/form-structure.models.ts` | `showSectionsAsTabs` |
| `features/modules/form-fill.component.ts` | Submit message uses labels |
| `features/admin/modules/modules.page.ts` | Placeholder `MY_MODULE` |
| `package.json`, `angular.json`, `src/index.html` | Self-hosted Roboto and Material Icons |

### Database

`db/phase9_schema_reference.sql` adds two columns and changes one index; the
Users & Roles screens needed **no** schema change. `db/phase9_verify.sql` has 9
assertions.

### Tools

| File | What it is |
| --- | --- |
| `tools/acceptance/acceptance.mjs` | The acceptance test. Zero dependencies, Node 20+ |
| `tools/acceptance/definitions/vehicle-inspection.json` | The whole Vehicle Inspection module as data: master list, role, form with a checklist table, a defect score formula, two rules, and a two-step route whose second step only applies when the score is above 5 |
| `tools/acceptance/definitions/employee-training-request.json` | Employee Training Request as data: routed to the requester's own reporting manager, then HR only when the total cost is above 20,000 |
| `tools/check-no-business-code.mjs` | Scans `backend/src` and `frontend/src` (comments removed) for every configured module and form code in every casing, plus the class names the specification forbids |
| `tools/seed/seed.mjs` | `--update-forms`; existing forms left alone by default |
| `tools/seed/data/forms/safety-monthly-report.json` | The 13-section report |

---

## Running it

```powershell
# 1. Frontend packages: new font packages were added
cd frontend
npm install

# 2. Migration
cd ..\backend
dotnet build
dotnet ef migrations add Phase9Reference --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet ef database update --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet run --project src/MySetu.FormEngine.Api

# 3. In another window: add the Safety Monthly Report (everything else is left as it is)
cd D:\DynamicFromBuilder
node tools/seed/seed.mjs --api http://localhost:5080 --password Admin@12345

# 4. The acceptance test
node tools/acceptance/acceptance.mjs --api http://localhost:5080 --password Admin@12345

# 5. Frontend
cd frontend
npm start
```

Diff the generated migration against `db/phase9_schema_reference.sql` before
applying it. It should contain two `AddColumn`s and the index drop/recreate with
`is_retired = false`, and nothing else.

The acceptance runner prints one line per check and ends with
`ACCEPTANCE: PASSED` or `ACCEPTANCE: FAILED`. The exit code is non-zero on
failure, so it can go in a CI job. Everything it creates is left in place for you
to open in the browser:

- modules `VEHICLE_INSPECTION` and `EMPLOYEE_TRAINING`;
- people `acc.driver`, `acc.supervisor`, `acc.fleet`, `acc.safety` and `acc.hr`, all with password `Accept@2026`.

Run it again and it builds a fresh copy (`VEHICLE_INSPECTION_2`, …) rather than
touching the first. Options: `--people-password`, `--no-scan`, `--verbose`.

---

## What to check after running

### Users & Roles

1. The sidebar has **Users & Roles** under Administration. Your own row is marked **you** and its menu has no Deactivate.
2. **Roles** tab → open **Administrator**. It says it cannot be changed, all 15 boxes are ticked and greyed, and there is no Save.
3. **New role** → *Plant Head* (the seed has no such role, which is exactly the Phase 8 gap this closes). Tick *See modules*, *Open forms*, *Approve*. The count reads **3 of 15**. Save it.
4. **Workflows** → Edit steps → approver *Anyone holding a role*. The new role is in the list straight away.
5. **Users** tab → **New user** → give them the role from step 3 + *Employee* and reporting manager *Suhas Kulkarni*. Their row shows both roles, the manager, and *Must change password*.
6. Try the same username again. The dialog stays open and says it already exists.
7. Edit **Suhas Kulkarni** and set his manager to the user from step 5, who reports to him. This is refused as a loop.
8. **Reset password** with two different entries. This is caught before anything is sent. Then do it properly, sign in as that person, and you are made to change it.
9. **Deactivate** them. The row shows Inactive and they can no longer sign in.
10. Open the menu on a role people hold: Delete is greyed out as *Delete (in use)*. Delete the role from step 3 once nobody holds it and no step uses it.

**The rule that matters.** Create a role with only *See users and roles*, *Manage
users and roles* and *See modules*, give it to a new user, and sign in as them.

- In New role, *Configure approval routes* is greyed out.
- In Users, trying to reset the administrator's password is refused.
- Calling `POST /api/roles` with `workflow.write` directly returns 403.

### Tabs

11. **EHS Performance → Safety Monthly Report** opens as 13 tabs, Man Power first.
12. On **Safety Committee**, the form asks why there was no meeting. Tick *the committee met* and the question is replaced by the meetings table.
13. Go to **Capex** and press **Submit**. Man Power and Accident / Incident show red counts, Capex shows none, and you are moved to Man Power. The message names the fields by their labels.
14. In the **Form builder**, open any draft. Click **Tabs: off** so it reads **Tabs: on**, then **Preview** (shown as tabs) and **Save**. Publish it and fill it in: it is tabbed.
15. Every other form still shows its sections one under another.

### The fixes

16. Open a route that has approvals (for example the one created in Phase 8). Add or reorder a step and **Save steps**. It saves. Old submissions still show the route they went through.
17. `db/phase9_verify.sql` runs clean (9 PASS).
18. `node tools/check-no-business-code.mjs` prints `OK`.

### Fonts

19. With the network cable out (or the browser offline), icons are still icons.

---

## How this was verified

nuget.org is blocked through this sandbox's proxy, so EF Core cannot be restored
and the real API cannot be run here. This limits what the evidence below proves.
**The acceptance runner against your API is the first real run of this phase on
EF Core. Please send its output.**

| What | How | Result |
| --- | --- | --- |
| The C# compiles | Domain + Application + Infrastructure + Api compiled by source against EF stubs | `Build succeeded`, 0 warnings |
| The EF tracked-parent trap | `tools/check-ef-tracking.py` | no child added through a navigation |
| Engine rules | Smoke checks | **245/245** |
| The seed and acceptance definitions | Every form through `FormStructureValidator` and `FormEvaluator`, every route through `WorkflowValidator`, plus 24 fill-in scenarios on the Safety Monthly Report and the two acceptance forms | **129/129** |
| Phase 8 engine | Workflow harness re-run after the retire change | **48/48** |
| The schema | `phase9_schema_reference.sql` on real PostgreSQL 16 as the app role, then `phase9_verify.sql` | **9/9**. The old index and the old counter statement make it fail. |
| All schema scripts | `phase1` … `phase9_verify.sql` | **62/62** |
| The acceptance runner | Against a Node stand-in API that mirrors the C# rules on the real PostgreSQL schema, run repeatedly | **PASSED** every run (151–162 checks depending on what already exists). It found bugs 1 and 2 above. |
| No business code | `check-no-business-code.mjs` over 221 source files, 17 configured codes | clean |
| The Angular app | `ng build --configuration production` | clean; zero Google Fonts references |
| The screens | Phase 9 browser suite in Chromium | **54/54**, three runs in a row. Switching off the jump-to-tab made it fail. |
| Nothing regressed | Phases 1–8 browser suites | **304/304** |

---

## Still open

- **Password change is only enforced by Angular.** A user with *must change password* is sent to the change-password screen and cannot go anywhere else in the app. The API itself does not refuse their other requests until they have changed it. The fix is small (a check in the JWT validation or a filter), and it belongs with the next security pass.
- **Access lasts until the token expires.** Deactivating someone or removing a role takes effect at their next token refresh, at most `Jwt:AccessTokenMinutes` (60) later. Shorten that setting if it matters.
- **A different person per step on the same route** ("the approver is whoever filled in field X") was not chosen for this phase.
- **Steps are sequential.** Parallel approval would relax the step-position index on purpose (see Phase 8).
- **No holiday calendar** for SLA working days (Phase 8).
