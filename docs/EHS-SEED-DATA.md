# EHS reference data

Realistic content for the engine: master lists, users, modules and six working
EHS forms with real formulas and real conditional rules. (The sixth, the Safety
Monthly Report, was added in Phase 9 — see `docs/PHASE-09-REFERENCE.md`.)

Phase 10: **Sub Area hangs off Plant Area.** Every sub-area names its area, and the
Incident Report, Safety Observation and Work Permit forms offer only the
sub-areas of the area chosen — see `docs/PHASE-10-ENHANCEMENTS.md`.

It exists for two reasons. The obvious one is that an empty product is hard to
judge. The less obvious one is that it is the clearest test of the acceptance
criterion this project is built against:

> **Can an admin create a new form and workflow without a developer modifying
> Angular or .NET business code?**

Five EHS modules now exist. Not one line of Angular or C# was written to make
them. They are rows in `modules`, `forms`, `form_sections`, `form_rows`,
`form_fields` and `form_rules`, created through the same endpoints the admin
screens call.

---

## Running it

```
node tools/seed/seed.mjs --api http://localhost:5080 --password Admin@12345
```

Node 20 or newer, no `npm install`. Safe to run twice. Full options in
`tools/seed/README.md`.

---

## 1. Master lists — 15 lists, 192 items

| Code | Items | Used by |
| --- | ---: | --- |
| `DEPARTMENT` | 14 | every form |
| `AREA` | 12 | incident, observation, permit, monthly report |
| `SUB_AREA` | 26 | incident, observation, permit — hangs off `AREA` (Phase 10) |
| `SHIFT` | 4 | incident, observation, permit |
| `INCIDENT_TYPE` | 13 | incident report — drives which sections open |
| `INJURY_TYPE` | 15 | incident report |
| `BODY_PART` | 24 | incident report |
| `EMPLOYMENT_TYPE` | 5 | incident, observation, training, monthly report |
| `ROOT_CAUSE_CATEGORY` | 12 | incident investigation |
| `HAZARD_CATEGORY` | 16 | observation, permit |
| `OBSERVATION_TYPE` | 7 | observation card — drives which sections open |
| `PPE_TYPE` | 16 | observation, permit |
| `WORK_PERMIT_TYPE` | 10 | work permit — drives which sections open |
| `TRAINING_TYPE` | 12 | training record |
| `ACTION_STATUS` | 6 | incident CAPA table, observation closure |

Every list is referenced by at least one form. A master list nothing points at
is a maintenance burden, so there are none.

### One decision worth explaining

Risk **severity** and **likelihood** are plain Number fields with a 1 to 5
range and the scale written into the help text — not master lists.

A master item's code must start with a letter (`CodeRules`), so a dropdown
could never hold the value `4`, and `severityScore * likelihoodScore` would
have nothing to multiply. The engine also refuses a dropdown inside a formula
outright:

> `'severityScore' is a Dropdown and cannot be used in a calculation.`

That refusal is correct — it is the validator stopping a formula that would
silently evaluate to zero in production. So the scores are numbers, which is
also how a risk matrix is actually filled in on paper.

---

## 2. Users — 12, seven of them with more than one role

| User | Designation | Roles |
| --- | --- | --- |
| `r.deshmukh` | Plant Head | Administrator + Manager |
| `s.kulkarni` | EHS Head | Safety Officer + Manager |
| `p.nair` | Safety Officer | Safety Officer + Employee |
| `a.khan` | Production Manager | Manager + Employee |
| `g.singh` | Utilities Manager | Manager + Employee |
| `v.iyer` | Maintenance Engineer | Employee + Manager |
| `d.sharma` | Training Coordinator | Employee + Safety Officer |
| `m.patil` | Shift Supervisor | Employee |
| `s.jadhav` | Electrical Supervisor | Employee |
| `n.gupta` | QA Executive | Employee |
| `k.rao` | Stores In-charge | Employee |
| `t.fernandes` | Contractor Supervisor | Employee |

All sign in with `Setu@12345` and are asked to change it at first login, which
is what the engine does for any user an admin creates.

Multiple roles matter for Phase 8: permissions are the **union** of the roles'
grants, so `s.kulkarni` can both approve submissions (Manager) and configure
EHS masters (Safety Officer) without a bespoke role being invented.

---

## 3. Modules and forms

| Module | Form | Fields | Sections | Calculated | Rules |
| --- | --- | ---: | ---: | ---: | ---: |
| Incident Management | Incident & Accident Report | 39 | 5 | 4 | 8 |
| Safety Observations | Safety Observation Card | 32 | 5 | 2 | 8 |
| Work Permits | Work Permit Request | 56 | 6 | 5 | 10 |
| Training & Competency | Training Session Record | 28 | 4 | 7 | 6 |
| EHS Performance | Monthly EHS Performance Report | 48 | 7 | 11 | 6 |
| EHS Performance | Safety Monthly Report *(Phase 9, drawn as tabs)* | 75 | 13 | 29 | 5 |

(Field counts are top-level fields; table columns are extra.)

### Incident & Accident Report

Near miss through fatality in one form. `incidentType` decides what opens:
choose a first aid case and the **Injured Person** section appears with the
name, injury type and body part all made mandatory; choose a near miss and it
disappears again.

- `riskScore = severityScore * likelihoodScore`
- `escalationRequired = if(riskScore > 15, 1, 0)` — 1 means the Plant Head must
  be told within 24 hours, and it is what opens the statutory notification
  section
- A **Corrective & Preventive Actions** table with a cost column that totals
  under the grid, plus `totalActionCost = sum(capaPlan.actionCost)` and
  `plannedActionCount = count(capaPlan.actionCost)`
- Ticking *reportable to the authority* **locks** the incident type and date —
  once the classification has gone to a regulator it cannot quietly change

### Safety Observation Card

Unsafe act, unsafe condition, positive observation. The type opens one of two
detail sections and closes the other.

- `riskScore = severityScore * likelihoodScore`
- `closureDays = if(riskScore > 15, 1, if(riskScore > 8, 7, 30))` — a nested
  `if`, so the deadline comes out of the score instead of out of a policy
  document nobody reads
- A positive observation makes the two risk scores **optional** — the one place
  the `optional` action earns its keep, relaxing a field the designer marked
  required

### Work Permit Request

One permit form covering ten permit types.

- Hot work opens fire watch, extinguisher type and cleared radius
- Confined space opens a **gas test log** table with
  `lowestOxygenPercent = min(gasTestLog.oxygenPercent)` and
  `highestLelPercent = max(gasTestLog.lelPercent)`
- Work at height opens the access and fall-protection fields, and a second
  rule — permit type **and** height at or above 2 m — makes the harness,
  the anchor point and the fall-arrest type mandatory
- `ppeItemCount` adds up eight checkboxes. A checkbox reads as 1 or 0 inside a
  formula, which is why no separate boolean type exists anywhere in the engine
- `totalManHours = numberOfWorkers * estimatedHours`, and a rule that reads that
  **calculated** value: above 40 man-hours, or more than 10 workers, the Safety
  Officer has to sign
- Safety Officer approval **locks** the permit type, scope, worker count and
  duration

### Training Session Record

An attendance grid and everything else derived from it.

- `participantCount = count(attendance.attendedHours)`
- `totalTrainingManHours = sum(attendance.attendedHours)`
- `averagePostTestScore = round(avg(attendance.postTestScore), 1)`
- `averageImprovement = round(avg(attendance.postTestScore) - avg(attendance.preTestScore), 1)`
- `retrainingRequired = if(participantCount == 0, 0, if(averagePostTestScore < passMarkPercent, 1, 0))`
  — and a rule that reads it, so a group below the pass mark cannot be saved
  without a retraining date
- `costPerParticipant = round(trainingCostAmount / participantCount, 2)` — blank
  on an empty sheet, because division by zero has no answer and the engine says
  so rather than guessing

### Monthly EHS Performance Report

The statutory monthly return, and the longest calculation chain in the seed.

```
manhoursLog (table)
  └─ totalManhours = sum(manhoursLog.categoryManhours)
       ├─ ltifr          = round(lostTimeInjuryCount * 1000000 / totalManhours, 2)
       ├─ trifr          = round(recordableCount     * 1000000 / totalManhours, 2)
       └─ severityRate   = round(totalDaysLost       * 1000000 / totalManhours, 2)
              └─ frequencySeverityIndex = round(ltifr * severityRate / 1000, 2)

recordableCount = firstAid + medicalTreatment + restrictedWork + lostTime + fatality

actionPlanRequired = if(fatalityCount > 0, 1,
                       if(totalManhours == 0, 0,
                          if(ltifr > ltifrTarget, 1, 0)))
```

`actionPlanRequired` is what opens the **Action Plan** section and makes the
corrective plan, the review meeting date and the Plant Head sign-off mandatory.
The dependency graph works that order out for itself: `ltifr` is computed and
written back before `frequencySeverityIndex` reads it, and before
`actionPlanRequired` reads either.

Also here: `observationClosureRate` (blank when no observations were raised),
`trainingHoursPerEmployee`, and an environmental block.

---

## How a conditional section is written

Sections are **visible by design**; there is no "hidden by default" flag on a
section, and rules do not fire their opposite when the condition turns false.
So a conditional section is two rules:

```
HIDE_HOT_WORK      permitType  notEquals  HOT_WORK   →  hide section HOT_WORK
REQUIRE_HOT_WORK   permitType  equals     HOT_WORK   →  show section HOT_WORK
                                                        require fireWatchName …
```

The hide rule does the work. `notEquals` against an unanswered field is true,
so the section is correctly shut the moment the form opens, before anything has
been chosen. The show rule is there to be readable in the rule list and to carry
the `require` actions.

Where more than one value applies, the hide rule becomes an `all` of
`notEquals` and the show rule becomes a single `isOneOf` — the injury section on
the incident report is the example.

---

## Verification

Before shipping, every seeded structure was run through the engine's own code:

- **`FormStructureValidator`** — the exact class the `PUT .../definition`
  endpoint calls. All five forms accepted; every master code they reference
  exists in `masters.json`; every code normalises to itself, so nothing is
  silently renamed on the way in.
- **`FormEvaluator`** — the exact class the evaluate endpoint and Phase 7's
  submit will call. 34 scenarios covering every formula and every rule above:
  the risk scores, the LTIFR chain, the aggregates over tables, the
  division-by-zero blanks, the lock actions, and each conditional section opening
  and closing.
- **The seeder itself** was run twice against a stand-in API with the same
  routes and the same envelope: 15 masters, 188 items, 12 users, 5 modules and
  5 published forms on the first pass, and nothing duplicated on the second.

94 of 94 checks passed. The harness was then deliberately fed four wrong
expectations and reported exactly those four failures, so the passes are real
ones rather than assertions that never ran.

---

## Changing it

The seeder knows nothing about EHS. To add a sixth form:

1. Write `tools/seed/data/forms/<name>.json` — `module`, `code`, `name`,
   `description`, `instructions`, and a `structure` that is the body of
   `PUT /api/forms/{id}/definition`.
2. Name the file in the right module's `forms` array in `modules.json`.
3. Run the seeder again.

Or build it in the UI, which is the point of the whole thing, and use
`GET /api/forms/{id}/definition` to read it back out as JSON.
