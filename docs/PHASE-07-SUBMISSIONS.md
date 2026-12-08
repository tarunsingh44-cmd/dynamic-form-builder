# Phase 7 — Submissions, Attachments & History

The engine can now be *used*. Phases 1–6 built the machine that renders a form;
this one stores what people put into it.

Five tables, one service, one controller, three screens. Not one of them names a
business module, and configuring a sixth EHS module adds nothing to any of them.

---

## The rule this phase is built around

> Nothing the client sends is trusted except the answers to fields that were
> actually on screen.

Everything below follows from that.

| The client sends | What is stored |
| --- | --- |
| An answer to a field a rule has hidden | **Nothing.** The answer is dropped. |
| A value for a calculated field | **Nothing.** The server computes its own. |
| A status, a reference number, a timestamp | **Nothing.** The server decides all three. |
| `"4.567"` in a field defined to one decimal place | `4.6` |
| `"hot_work"` in a dropdown | `HOT_WORK` — the option's own spelling |
| `"2026-09-02T11:30:00Z"` in a date field | `2026-09-02` |

The first row is the one that matters most. Change an incident from "lost time
injury" to "near miss" and *days lost* leaves the screen — if the answer stayed in
the record it would be invisible on screen and very much present in the export.
The server drops it, so what was asked and what was answered stay the same set.

The second is the one that matters for trust. A browser can be told to send any
risk score it likes, and a risk score that came from a browser is not a risk score.

Both come from running the same `FormEvaluator` the browser ran. One engine, two
places, no chance of them disagreeing about which fields were on screen.

---

## What was added

### Backend

| File | What it is |
| --- | --- |
| `Domain/Enums/SubmissionStatus.cs` | Every state a submission will ever have, including Phase 8's, plus the event types |
| `Domain/Submissions/FormSubmission.cs` | The submission, its attachments, its history events |
| `Domain/Submissions/FormSnapshot.cs` | A frozen, de-duplicated copy of a form's structure |
| `Domain/Submissions/SubmissionCounter.cs` | The running number behind a reference |
| `Domain/Rules/SubmissionLifecycleRules.cs` | What may be done in each state, and who may see it. Pure |
| `Application/Submissions/SubmissionValidator.cs` | Checks the answers, and decides what is stored. Pure |
| `Application/Submissions/Dtos/SubmissionDtos.cs` | The read and write contracts |
| `Application/Submissions/ISubmissionService.cs` | The service contract, `IFileStore`, `AttachmentOptions` |
| `Infrastructure/Submissions/SubmissionService.cs` | The one service, for every form |
| `Infrastructure/Submissions/LocalFileStore.cs` | Attachment bytes on disk, behind the interface |
| `Infrastructure/Persistence/Configurations/SubmissionConfigurations.cs` | Mapping and indexes |
| `Api/Controllers/SubmissionsController.cs` | The one controller, for every form |
| `Api/Common/ObjectJsonConverter.cs` | **A bug fix — see below** |

### Frontend

| File | What it is |
| --- | --- |
| `core/models/submission.models.ts` | The runtime contract, plus one table that maps a status to its chip |
| `core/services/submission.service.ts` | One service for every submission of every form |
| `core/forms/server-errors.ts` | Gained `clearServerFieldErrors`; the Phase 1 helper already did the rest |
| `features/submissions/submissions.page.*` | The list, with filters and paging |
| `features/submissions/submission-detail.page.*` | The record, read-only, with files and history |
| `features/modules/form-fill.component.*` | Save draft and Submit now do something; a draft can be resumed |

Three routes were added. None of them names a module or a form:

```
/submissions                      the list
/submissions/:id                  the record, read-only
/submissions/:id/edit             resume a draft — the SAME fill component
```

---

## A bug this phase found in Phase 6

`POST /api/forms/{id}/evaluate` has never worked.

Answers arrive as `Dictionary<string, object?>`, because a form's shape is
configuration and cannot be a typed class. System.Text.Json's default for a
property typed `object` is a `JsonElement` — a parser handle, not a value. The
evaluators live in Domain and Application, which carry no package dependencies at
all, so their type switches fall through to "not a number" and "not a string".

Nothing threw. Every formula read its inputs as zero and returned zero; every rule
compared against an empty string and did not fire. The endpoint answered 200 with a
confidently wrong body.

`ObjectJsonConverter`, registered once on the API's serializer options, reads JSON
into plain CLR values instead. One class, one line in `ApiServiceCollectionExtensions`,
and it fixes the evaluate endpoint and every Phase 7 save at the same time. The
alternative was teaching three dependency-free evaluators about a JSON library,
which is the wrong direction for the dependency to point.

It was found by checking the assumption rather than by a failing test — worth
saying, because a test would not have caught it either: the mock API used by the
end-to-end suite parses JSON in JavaScript and never had the problem.

---

## The five tables

### `form_submissions` — every filled-in form in the product

There is no `incident_reports` table and there never will be. The spec forbids a
physical table per business module, and it is right to: a new module would mean a
migration, an entity, a repository and a controller — exactly the hand-written code
this engine exists to avoid.

The usual alternative is one row per *answer*. That is worse, not better: reading
one submission becomes a join returning forty rows, and "incidents in Plant 1 last
month" becomes a self-join per field.

So the answers live in one `jsonb` column. This is the one place in the engine where
jsonb earns its place:

* one row per submission, read and written in one operation;
* PostgreSQL can index and query **inside** it, so reporting is possible without a
  schema change:

  ```sql
  SELECT * FROM form_submissions WHERE answers_json @> '{"area":"PLANT_1"}';
  ```
* the shape is already defined — by the form definition — so nothing is lost by not
  repeating it in DDL.

What jsonb does not do is validate. That is `SubmissionValidator`'s job, and it runs
before anything reaches the database.

`calculated_json` is a separate column from `answers_json` on purpose: a total must
never be mistaken for something a person typed.

`reference_number` is **null until submitted**. Numbering drafts would burn a number
every time somebody opened a form and wandered off, and gaps in an incident register
are the kind of thing an auditor asks about for twenty minutes. PostgreSQL treats
NULLs as distinct in a unique index, so any number of drafts coexist under it.

### `form_snapshots` — so old records still make sense

The engine lets an admin revert a published form to draft, edit it and publish
again. That is a good feature and it is also a loaded gun: rename `daysLost` to
`daysAbsent` and every incident report already filed still holds its answer under
the old key. The data is there; nothing knows how to show it. Every system that
skips this discovers it the same way — an auditor opens a two-year-old record and
half of it is blank.

So a submission records the structure it was filed under, and is **read back through
that structure**. A draft has no snapshot: it follows the live form, because the
person is filling it in right now.

A table rather than a column, because a thousand reports filed against an unchanged
form would otherwise carry a thousand identical 30 KB copies. Here they share one
row, found by the SHA-256 of the structure itself, so a snapshot only costs anything
when somebody actually edits the form. The verification proves both halves: the same
structure twice is refused, a different structure is a new row.

### `submission_attachments` — metadata only

The bytes go to an `IFileStore`. Local disk today; swapping in Azure Blob is one
class and one line in `DependencyInjection`, which is why storage keys are opaque
strings.

The stored name is **generated, never the user's**. A filename that arrives over
HTTP is attacker-controlled — `../../appsettings.json` is a perfectly valid string —
and sanitising your way out of that is a game you eventually lose. Files are also
fanned out by month, because a single directory with 200,000 files in it is slow to
list on every filesystem worth naming, and that is the state a busy plant reaches in
about a year.

Content type is an **allow-list**, not a block-list: a block-list is a list you have
to keep adding to forever, and the one you forgot is the one that matters. Size is
checked twice — once from the declared length before a byte is written, once from
what actually landed, because a Content-Length header is a claim.

Download is always `Content-Disposition: attachment`, never inline. Rendering a
user-supplied file inline on the API's own origin is how an uploaded HTML file
becomes a script running with the user's session.

### `submission_events` — the history

Append-only. Nothing updates or deletes a row here, which is exactly what makes it
worth trusting. The actor's name is denormalised on purpose: a history entry that
renders "Deleted user" two years later has lost the thing it was written down for.

Phase 8 adds its approval events to this same table, because "sent for approval" and
"saved a draft" belong on one timeline, not two.

### `submission_counters` — the running number

`INCIDENT_REPORT-2026-000042`. Per form and per year: that is how a plant files
paper, and a single global counter tells anyone reading a reference how many
incidents you have had — the kind of thing that ends up in a tender document.

A table rather than a PostgreSQL sequence, because a sequence would have to be
`CREATE`d for every form an admin adds: dynamic DDL issued by application code at
runtime, which is a thing to avoid on principle and a thing your DBA will ask about
on a multi-tenant deployment.

A table rather than `SELECT MAX(...) + 1`, because that is a race — two operators
hitting Submit in the same second both read 41. The service uses one statement:

```sql
INSERT INTO submission_counters (form_id, "year", last_value)
VALUES ($1, $2, 1)
ON CONFLICT (form_id, "year")
DO UPDATE SET last_value = submission_counters.last_value + 1
RETURNING last_value
```

PostgreSQL executes that atomically, so the second caller waits and gets 43.

---

## Drafts, and who may see what

A **draft is allowed to be incomplete.** Refusing to save a half-written incident
report because the shift has not been chosen yet is how people end up not reporting
incidents. The one switch that decides this is
`SubmissionLifecycleRules.RequiresFullValidation`, and both the validator and the
service read it from there.

A draft is still refused if it contains something that could never be stored — text
longer than the column, say. That check is about the database, not about whether the
person has finished.

**A draft belongs to its author and to nobody else** — not to a manager with
`submission.read.all`, not to an administrator. That is a judgement, so it is worth
stating: a half-written incident report is a thought in progress, and a manager
reading other people's unfinished thoughts is how a near-miss culture dies. Once it
is submitted, `read.all` applies normally.

A submission the caller may not see returns **not found**, not forbidden. Telling
someone that a record they cannot see exists is a small leak, and on an incident
register it is not always a small one.

| | Author | `read.all` | `approve` |
| --- | --- | --- | --- |
| See their own draft | yes | — | — |
| See someone else's draft | — | **no** | **no** |
| See a submitted record | yes | yes | yes |
| Edit | only their own draft | no | no |
| Reopen / cancel | yes | no | yes |
| Delete | only their own draft | no | no |

Submitted records are **frozen**: editing evidence in place without a trace is the
thing an audit is looking for. Reopening is the supported route, and it leaves a line
in the history. A reopened record keeps its original reference number — an incident
that was corrected is the same incident.

---

## A design trap this phase closed

`minRows` on a table used to mean two things: how many rows the grid opens with, and
how many rows a submission must have.

Conflating them is a trap. A designer sets `minRows: 1` so the grid opens with a row
instead of a bare header. An operator files a near miss with nothing to add, leaves
the row blank, fills in every other field — and submit fails over a table nobody ever
said was required.

Now `minRows` seeds the grid, and a table is mandatory only if it is marked required
or a rule requires it, exactly like every other field. The two EHS forms that really
do need a row — the confined-space gas test log and the training attendance sheet —
say so with a rule, which is where that belongs.

---

## What to check after running it

Run the migration, then:

```
dotnet ef migrations add Phase7Submissions --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet ef database update --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
```

Diff the generated migration against `db/phase7_schema_reference.sql` before applying
it. If you create the tables by hand as `postgres`, remember to
`ALTER TABLE ... OWNER TO` the application role — that is the Phase 6 lesson, and it
surfaces much later as "permission denied for table form_submissions".

Then, in the app:

1. **Open a form and press Submit with it empty.** Every required field should report
   itself, under the field. Nothing is saved.
2. **Press Save draft with it empty.** It saves. It appears in My Submissions as a
   Draft with no reference number.
3. **Fill an incident report as a near miss, put something in the injury fields
   first, then switch the type.** Submit. Open the record: the injury section is not
   there, and the injury answers are not in the record.
4. **Check the risk score on the saved record.** It is the server's, computed from
   severity × likelihood — not whatever was on screen.
5. **Try to edit a submitted record.** Refused. Reopen it, edit, submit again: the
   reference number is the same, and the history shows the reopen.
6. **Open a record as a different user.** A manager with `submission.read.all` sees
   submitted records and not drafts.
7. **Attach a file, then try a `.exe`.** The second is refused by content type.
8. **Filter the list by module and by status,** and switch between Mine and
   Everyone's.

Two things to notice that are easy to miss: the reference number appears only on
submit, and the read-only view offers no way to add or delete a table row.

---

## Verification

| What | Result |
| --- | --- |
| PostgreSQL schema (`db/phase7_verify.sql`), on a real server | 10 / 10 |
| Earlier phases' schema verification, re-run | 33 assertions, no regressions |
| `SubmissionValidator` + lifecycle rules, in C#, against the real EHS forms | 29 / 29 |
| EHS seed still accepted by the real validator | 94 / 94 |
| C# ↔ TypeScript engine parity | every case matches |
| Infrastructure + Api typecheck against EF stubs | 0 errors |
| Angular production build | clean |
| End-to-end in a real browser against the real schema | 48 / 48 |
| Earlier phases' end-to-end suites, re-run | 27 + 41 + 36 + 40 + 45, all pass |

Both the C# checks and the end-to-end suite were deliberately fed wrong expectations
afterwards and reported exactly those failures, so the passes are real rather than
assertions that never ran.

### Three bugs the verification found

1. **Required fields were enforced on drafts.** `full && state.IsRequired` was
   written as `state.IsRequired`. Caught by the check that saves a completely empty
   incident report — the one case a human tester skips because it feels pointless.
2. **The submission service double-prefixed `/api`,** so every request went to
   `/api/api/submissions`. The unit-level checks could not see it; a real browser
   found it immediately.
3. **A read-only record still offered "Add row" and a row delete.** Disabling the
   form group greys the inputs but says nothing to the components *about* the form.
   Found by looking at a screenshot, not by an assertion — which is the argument for
   taking them.
4. **A duplicated `server-errors.ts`.** A Phase 1 helper already mapped server field
   errors onto controls, including `rows[0].amount` paths, and the dynamic field base
   already read `errors['server']` as a `string[]`. The new copy stored a joined
   string, so every server message would have rendered as its first character. The
   copy was deleted, the Phase 1 helper gained the one function it lacked, and an
   assertion now checks the whole sentence appears under the field.

The end-to-end suite also found an ordering bug in the sandbox's own JavaScript
mirror of the structure validator: it registered a table's name *after* an early
return, so `sum(table.column)` was rejected as "not a field on this form". The C#
had it right; only the mirror was wrong.

---

## Fixed after the first real run

Two defects that only a live EF Core + PostgreSQL run could show, both in the
reference-number allocator.

**1. `'FromSql' or 'SqlQuery' was called with non-composable SQL…`** — Submit failed
with this every time; Save draft was fine, because only Submit allocates a number.

`INSERT … ON CONFLICT … RETURNING` is *non-composable*: EF cannot wrap it in a
subquery. `SqlQueryRaw<int>(...).FirstAsync()` composes a `LIMIT 1` over it, and EF
refuses at runtime. The statement is not a query, so it no longer goes through the
query layer — it is issued as raw ADO on the same connection, enlisted in the same
transaction, and the text below is exactly what reaches PostgreSQL:

```sql
INSERT INTO submission_counters (form_id, "year", last_value)
VALUES (@formId, @year, 1)
ON CONFLICT (form_id, "year")
DO UPDATE SET last_value = submission_counters.last_value + 1
RETURNING last_value
```

Ten concurrent writers against a real server return 1…10 with no duplicates, which
is the property the whole design exists for.

**2. `The database operation was expected to affect 1 row(s), but actually affected
0 row(s)`** — submitting a *saved draft* failed, while filling a form in and
submitting straight away worked. That asymmetry is the whole diagnosis.

History lines were created as `submission.Events.Add(...)`. When EF discovers a new
child hanging off a **tracked** parent it has to decide insert-or-update, and it
decides from whether the primary key already has a value. Every entity here gets its
Guid in its constructor, so the key is always set — EF concluded "this row exists"
and issued an `UPDATE submission_events … WHERE id = <never inserted>`.

Where the parent is itself `Added` — create-and-submit in one call — everything
reachable from it is `Added` too and no guess is made. That is why one path worked
and the other did not, and why it looked like a mystery rather than a bug.

The fix is one line: add through the DbSet, which has no heuristic. It also repaired
three other operations that shared the same shape — reopen, cancel, and attaching a
file, all of which start from a tracked submission.

`tools/check-ef-tracking.py` now refuses the pattern outright. It cannot be caught by
compiling (both forms compile) and it cannot be caught by the end-to-end suite (whose
stand-in API is Node and never loads EF Core), so a grep is the only thing that sees
it before a real server does.

**3. A retry would have duplicated the history and then hard-failed.** Found while
fixing the first. `EnableRetryOnFailure` re-runs the whole unit of work, but a
rollback undoes the *database*, not the change tracker — so the second attempt
appended a second "Submitted" event and a second snapshot row with the same
structure hash, which the unique index refuses. A transient blip would have become
a permanent error. The unit now discards what the previous attempt added before
starting again.

### The gap that let the first one through

The end-to-end suite drives a real browser against the real schema, but its API is a
Node stand-in — so it exercises the Angular half and the SQL half and **never loads
EF Core at all**. The typecheck compiles Infrastructure against hand-written EF
stubs, which proves the call compiles, not that EF accepts it at runtime.

That gap is structural in an environment with no access to the NuGet feed: EF Core
cannot be restored, so it cannot be run. The honest statement is that anything which
depends on EF's own query translation is verified by review and by the SQL it
produces, not by execution. The first run against a real server is where it gets
tested, and this was it.

---

## Still open

* **Self-hosting Roboto and Material Icons** for air-gapped plants. This is why the
  icons render as their ligature text in the screenshots — the sandbox has no
  outbound network, and so does a plant with no internet.
* **Attachments on a field.** The column exists (`field_name`); a file-upload
  component type does not. Adding one later moves no data.
* **A GIN index on `answers_json`.** Deliberately not in the migration: it costs real
  write throughput, and until a tenant has reporting queries worth measuring, paying
  for it on every insert is a guess. The SQL is in the schema reference, commented,
  ready for the day the query exists.

---

## Next

**Phase 8 — Workflow & Approval.** The states are already in the enum, the history
table is already the right shape, and `submission.approve` already exists as a
permission. What is missing is the workflow definition an admin configures: steps,
who approves each one, and what happens when they do.
