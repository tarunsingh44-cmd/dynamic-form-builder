# EHS reference data seeder

Loads a realistic EHS configuration into a running instance: 29 master lists,
12 users with multiple roles, 6 modules and 19 published forms with formulas and
rules.

## Run it

Start the API, then:

```
node tools/seed/seed.mjs --api http://localhost:5080 --password Admin@12345
```

Needs Node 20 or newer. No npm install — the script has no dependencies.

It is safe to run again: anything already present by code is left alone, and
only the missing rows are created. That includes forms: one that already exists
is never rewritten (so changes made in the builder survive a re-run) unless you
ask for it with `--update-forms`.

## Options

| Option | Default | What it does |
| --- | --- | --- |
| `--api <url>` | `http://localhost:5080` | API base URL |
| `--user <name>` | `admin` | Admin user to sign in as |
| `--password <secret>` | `Admin@12345` | That user's password |
| `--user-password <pw>` | `Setu@12345` | Password given to every seeded user |
| `--skip <a,b>` | — | Skip stages: `masters`, `users`, `modules`, `forms` |
| `--no-publish` | — | Leave the seeded forms in Draft |
| `--update-forms` | — | Also rewrite forms that already exist, from the files here |
| `--verbose` | — | Print every request |

## Why the API and not SQL

Every row goes in through the same endpoints the admin screens call, so it is
validated by the same code. A form definition that the seeder writes is a form
definition the product would have accepted from the builder — nothing can land
in the database that the engine itself would refuse.

It also means the seeder needs no database credentials, and it works unchanged
against a laptop, a test server or a fresh production install.

## What is in the data

```
data/masters.json              29 master lists, 261 items
data/users.json                12 users, 7 of them with more than one role
data/modules.json              6 modules, each naming its form files
data/forms/*.json              the 19 form definitions (13 of them the MIS monthly report)
```

A list can hang off another (Phase 10): give it `"parentMaster": "AREA"` and give
each of its values `"parent": "<code in AREA>"`. The parent list must come earlier
in the file. Re-running fills in missing parents on existing lists and values and
never changes one already set. `SUB_AREA` hangs off `AREA` this way.

Each file under `data/forms/` carries the form's identity plus a `structure`
object that is exactly the body of `PUT /api/forms/{id}/definition`. That means
you can also paste a `structure` straight into the builder if you want to look
at one form on its own.

To change the seed, edit the JSON. Nothing in the seeder knows anything about
EHS — add another form file and name it in `modules.json` and it gets created
the same way.

## After it runs

Sign in as any seeded user with `Setu@12345`. Every one of them is asked to
change the password at first login, exactly like a real new joiner.

Useful accounts:

| User | Roles | Good for |
| --- | --- | --- |
| `r.deshmukh` | Administrator + Manager | Admin screens and the builder |
| `s.kulkarni` | Safety Officer + Manager | Approvals and all submissions |
| `p.nair` | Safety Officer + Employee | Filling forms and reviewing |
| `m.patil` | Employee | The plain end-user view |

## The MIS module (Phase 11)

`MIS - Safety Monthly Report` is the legacy monthly safety report rebuilt as 13
forms - Man Power, Accident / Incident, Plant Safety Inspection, Safety
Observation, Process Hazard Analysis, Safety Committee Meetings, Work Permit,
Health & OHC, Safety Training, Capex Related, Legal Correspondence & Mock Drills,
Centralized Action Tracking Sheet and Other (`data/forms/mis-*.json`).

Its entry in `modules.json` has `"showFormsAsTabs": true`, so the forms are drawn
as tabs above the form and a person switches between them like the pages of one
report. Every form starts with the same Report period section (Month, Year, Site).

Cumulative figures: each form asks for the previous cumulative (last month's
report) and calculates cumulative = previous + this month, and pending,
percentages and the safety rates from it.

