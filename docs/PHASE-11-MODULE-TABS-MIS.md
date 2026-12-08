# Phase 11 — Module forms as tabs, and the MIS module

## What this phase adds

1. **Module setting "Show forms as tabs".** A module can draw its published forms
   as a strip of tabs above the form, so a person switches between them like the
   pages of one report. This is how the legacy Safety Monthly Report works
   (Man Power, Accident / Incident, Plant Safety Inspection ...).
2. **The MIS module** — `MIS - Safety Monthly Report` — built as configuration
   only: 13 forms, 14 new master lists, and the module entry with the tab setting
   switched on. No engine code names it.
3. **Rule editor fix** (from the rules review): a one-test rule saved as
   `{ condition }` now shows its condition in the builder, and a rule can be set to
   *All of these are true* or *Any one of these is true*.

## How it behaves

- Clicking a tabbed module in the sidebar opens its first form directly; the tabs
  above it are the module's published, active forms in their configured order.
- Switching tabs with changes that are not saved asks first
  ("Switch without saving" / Cancel). After **Save draft** it does not ask.
- Every tab is still its own form with its own submissions, drafts, reference
  numbers and (if configured) approval route.
- Resuming a particular draft from My Submissions shows that form alone, without
  tabs.
- Modules without the setting look exactly as before.

Turn it on or off in **Configuration › Modules › Edit › Show forms as tabs**.

## The MIS forms

| Tab | Form code | Notes |
|---|---|---|
| Man Power | `MIS_MAN_POWER` | Manpower, man-hours, man-days lost; SR, AFR, IFR, NMFR, training index |
| Accident / Incident | `MIS_ACCIDENT_INCIDENT` | Direct / indirect per accident class, cumulative, DIR status; details required for a loss time accident |
| Plant Safety Inspection | `MIS_PLANT_SAFETY_INSPECTION` | Rounds, observations, cumulative, complied, pending |
| Safety Observation | `MIS_SAFETY_OBSERVATION` | Recommendations by department and source |
| Process Hazard Analysis | `MIS_PROCESS_HAZARD_ANALYSIS` | PHA studies and process documentation of new products |
| Safety Committee Meetings | `MIS_SAFETY_COMMITTEE` | Meetings, frequency, status, recommendations |
| Work Permit | `MIS_WORK_PERMIT` | Permits by type, for month and cumulative |
| Health & OHC | `MIS_HEALTH_OHC` | Occupational / non-occupational cases, check-ups, counselling, product issues |
| Safety Training | `MIS_SAFETY_TRAINING` | Programmes, hours, direct / indirect training index |
| Capex Related | `MIS_CAPEX` | Budget, utilised, balance, % utilisation |
| Legal Correspondence & Mock Drills | `MIS_LEGAL_MOCK_DRILL` | Mock drills and statutory correspondence |
| Centralized Action Tracking Sheet | `MIS_ACTION_TRACKING` | Recommendations by source, compliance % |
| Other | `MIS_OTHER` | Industrial hygiene, initiatives, construction guidelines |

Every form starts with **Report period**: Month, Year, Site / location.

New master lists: `MONTH`, `SITE`, `ACCIDENT_CATEGORY`, `OBSERVATION_SOURCE`,
`PHA_TYPE`, `YES_NO`, `COMMITTEE_TYPE`, `MEETING_FREQUENCY`, `MEETING_STATUS`,
`MIS_PERMIT_TYPE`, `EMPLOYEE_GROUP`, `CAPEX_STATUS`, `ACTION_SOURCE`,
`GUIDELINE_STATUS`. The forms also use the existing `DEPARTMENT` and
`TRAINING_TYPE`. `SITE` holds sample values — edit them to the real sites.

**Cumulative figures.** The engine calculates within one form, so each form asks
for the *previous cumulative* (last month's report) and calculates
cumulative = previous + this month, then pending, percentages and rates from it.
In the repeating grids the cumulative, pending and compliance figures are
calculated as **totals under the table**; per-row calculated columns would need
an engine change.

Checked against the legacy report's own numbers with the real C# evaluator:
Total manpower 2321, cumulative man-hours 543285, SR 381.02, AFR 165.66,
IFR 368.13, NMFR 36.81, training index 0.47; Action tracking cumulative 70,
complied 28, pending 42.

## Install

1. Extract the Phase 11 zip into the project folder (the one with `README.md`,
   `backend`, `frontend`), replacing files when asked.
2. Database column — from the `backend` folder:

   ```
   dotnet ef migrations add Phase11ModuleFormTabs --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
   ```

   Start the API; it applies the migration. `db/phase11_schema_reference.sql`
   shows the expected change (`modules.show_forms_as_tabs boolean NOT NULL
   DEFAULT false`) and `db/phase11_verify.sql` checks it.
3. Frontend — `npm start` (or `ng build` for deployment).
4. Seed the MIS module, forms and lists:

   ```
   node tools/seed/seed.mjs --api http://localhost:5080 --password <admin password>
   ```

   Only missing rows are created; existing modules and forms are not touched.

## What changed in code

| Area | File |
|---|---|
| Domain | `Domain/Configuration/Module.cs` — `ShowFormsAsTabs` |
| Application | `Application/Configuration/Dtos/ModuleDtos.cs` — on the module, create/update requests and navigation |
| Infrastructure | `Infrastructure/Configuration/ModuleService.cs` — create, update, list and navigation mapping |
| Angular | `features/modules/module-form-tabs.component.ts` (new), `form-fill.component.ts/.html`, `module-home.component.ts`, `features/admin/modules/modules.page.ts`, `core/models/configuration.models.ts` |
| Angular (rules fix) | `features/admin/forms/builder/builder.store.ts`, `rule-editor.component.ts/.html/.scss` |
| Seeder | `tools/seed/seed.mjs` passes `showFormsAsTabs`; `data/masters.json`, `data/modules.json`, `data/forms/mis-*.json` |
| Database | `db/phase11_schema_reference.sql`, `db/phase11_verify.sql` |

One behaviour fix rides along: switching tabs reuses the form page, so the page
now forgets the previous form's draft id when it loads another form — otherwise
saving the second tab would have written into the first tab's draft.

## What to check

- Sidebar › **MIS - Safety Monthly Report** opens Man Power with 13 tabs above it.
- Type something, click another tab: you are asked first. Save draft, switch: no
  question, and My Submissions shows a separate draft per tab.
- Accident / Incident: 1 loss time accident shows and requires
  "Brief details of the loss time accidents".
- Configuration › Modules › Edit MIS: "Show forms as tabs" is ticked; unticking
  it brings back the normal list of forms.
- Incident Management and the other modules look as before.
- Builder › Rules on any seeded form: every rule shows its WHEN conditions.

## Verified in the sandbox

- Backend builds with 0 warnings; 271/271 smoke checks.
- All 19 seed forms accepted by the real `FormStructureValidator`; the MIS
  formulas checked by the real `FormEvaluator` against the legacy numbers
  (227/227 seed checks, with a negative control).
- `phase11_verify.sql` passes, and fails on a database without the column.
- Browser: 21/21 Phase 11 checks (tabs, order, unsaved-changes prompt, separate
  drafts per tab, rule on the accident form, setting on/off, other modules
  unchanged), with a negative control on the draft-id fix; earlier suites still
  pass.
- The no-business-code scan passes with the MIS codes included.
