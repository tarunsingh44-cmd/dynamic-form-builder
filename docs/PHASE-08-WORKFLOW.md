# Phase 8 — Workflow & Approval

Phase 7 stored what people put into a form. This one decides who has to look at it
before it counts.

Three tables, two services, two controllers, three screens. Not one of them names a
business module, and configuring a sixth EHS module adds nothing to any of them.

---

## The rule this phase is built around

> The permission is the door. It is not the decision.

`submission.approve` gets somebody into the approvals area. Which approvals they
see, and which of those they may decide, is worked out server-side on every single
read from the validated token — the roles they hold, whether the task names them,
and whether they happen to be the person who filed it.

The order of those checks is the design, and it is in one place
(`WorkflowRules.CanDecide`):

```
1. Is the step actually pending?        no  -> refuse
2. Is the viewer the author?            yes -> refuse, unless the route allows it
3. Is the step unassigned?              yes -> anyone with the permission
4. Does the step name this person?      yes -> only them
5. Does the step name a role?           yes -> anyone holding it
```

Self-approval is refused at step 2 — **before** any of the reasons a person might
otherwise qualify. Holding the role, being named on the step, and holding the
blanket approve permission all lose to it. A safety officer filing an incident
about their own area must not be the person who signs it off, and there is no
permission that overrides that.

Angular renders a `canDecide` flag on each task. That flag is the server's own
answer, recomputed on every read, and the server checks the same rule again when
the decision is posted. The browser is being told, not asked.

### Who can see a submission

You can open a submission — and its approval route — when **any** of these holds:

- you filed it
- it is not a draft, and you hold `submission.read.all`
- it is not a draft, and it is **on your desk**: an open step names you, names a
  role you hold, or is unassigned and you may approve — or you decided one of its
  steps

The third line is what lets a role made for one job (a plant head who signs off
serious incidents) read the record in front of them without licence to read the
whole register. Skipped and cancelled steps grant nothing: a route that was not
taken is not a reason to read somebody's incident report.

Everybody else gets "not found" — from the record **and** from
`/api/approvals/submission/{id}`, which on first delivery of this phase answered
anyone who could sign in. Fixed before you ran it; noted here so the rule is on
record.

### What your inbox lists

Exactly what you can decide — no more. Your **own** submissions are left out of
your inbox and your badge unless the step explicitly allows self-approval. Without
that, a Safety Officer who files incidents gets an inbox full of his own records
with no button on any of them, because the self-approval rule refuses him.

---

## What an admin can now do without a developer

Create an approval route for any form, of any shape, through the UI:

- **who approves** — a role, a named person, or the submitter's reporting manager
- **in what order** — drag the steps; the position on screen is the order at runtime
- **how long they have** — working days, weekends excluded
- **whether the step applies at all** — a condition, in the Phase 6 language

Then publish it. The next submission of that form goes through it.

No Angular file changes. No .NET file changes. No migration. The route is rows in
`workflow_definitions` and `workflow_steps`.

---

## The decisions worth explaining

### Rejection sends it back; it is not a dead end

A rejected submission returns to its author as an **editable record**, keeping its
reference number, with the approver's reason on the timeline. They correct it and
hand it in again, and round two starts at step one.

The alternative — a terminal rejection and a fresh submission — makes one corrected
incident appear twice in the register. That sounds like a detail until somebody is
counting incidents for a statutory return.

### Every step is created up front

When a submission is handed in, the engine creates a task for **every** step at
once: the first `Pending`, the rest `Waiting`, and any whose condition did not hold
`Skipped` with a reason in words.

It costs a handful of rows and it buys two things people actually ask for. The
author sees the whole route ahead of them rather than one step at a time. And an
auditor sees the route that was **not** taken — "the plant head step was skipped
because the risk score was 4" is a row, not an absence.

### Nothing is ever auto-approved

If every step is conditional and none of the conditions hold, the submission stays
at **Submitted**. It does not become Approved.

"Approved" against a record no human looked at is precisely the thing an auditor
hunts for. Leaving it at Submitted is visibly incomplete, which is the honest
answer.

### A missing approver does not block the report

A reporting-manager step for somebody with no manager on file produces a task
flagged `IsUnassigned`, open to anyone with the approve permission, and it says why
on screen.

The alternative is an incident going unreported because of a gap in an HR record.
That trade is never worth making.

### Overdue is computed, never stored

There is no `is_overdue` column, and `db/phase8_verify.sql` fails if somebody adds
one. Overdue is derived from `due_at_utc` whenever a task is read.

A flag written by a nightly job is wrong all day, and silently wrong for ever if
the job stops.

### Working days, but no holiday calendar

An SLA of "two days" agreed in a management review means two working days, so
weekends are skipped. Public holidays are **not** handled: they are per-country,
per-state and per-plant, so doing it properly means a holiday calendar in master
data — and doing it half-properly is worse than not doing it.

### Steps run one after another — for now

`sequence` is a number, not a `next_step_id` chain, and two steps may not share a
position (a unique index refuses it). Parallel approval is a later phase, and when
it arrives **that index** is what gets relaxed — deliberately, rather than a
behaviour somebody was already depending on by accident. No stored workflow needs
migrating.

### The routing language is the rules language

A step's condition is the same `ConditionGroup` a form rule uses, evaluated by the
same `RuleEvaluator` against the same answers.

This is the single biggest decision in the phase. An admin who has written *"show
the injury section when the incident type is an injury"* already knows how to write
*"route to the plant head when the risk score is above 15"*. There is no second
expression language to learn, to document, or to get subtly wrong.

The answers a route is evaluated against are the **server's** text view, calculated
values folded in — so a step that routes on the risk score reads the score the
engine worked out, not one a browser sent.

---

## What was added

### Backend

| File | What it is |
| --- | --- |
| `Domain/Enums/WorkflowEnums.cs` | `ApproverKind`, `ApprovalTaskStatus`, `ApprovalDecision` |
| `Domain/Workflow/WorkflowDefinition.cs` | The route and its steps |
| `Domain/Workflow/ApprovalTask.cs` | One step of one submission |
| `Domain/Rules/WorkflowRules.cs` | Who may decide, what happens next, working days, overdue |
| `Domain/Rules/SubmissionLifecycleRules.cs` | *Edited* — the approval transitions |
| `Application/Workflow/WorkflowPlanner.cs` | Which steps apply to these answers |
| `Application/Workflow/WorkflowValidator.cs` | Refuses a route that cannot be executed |
| `Application/Workflow/Dtos/WorkflowDtos.cs` | The wire contract |
| `Infrastructure/Workflow/WorkflowService.cs` | Admin CRUD, steps replaced wholesale |
| `Infrastructure/Workflow/ApprovalService.cs` | The runtime engine |
| `Infrastructure/Submissions/SubmissionService.cs` | *Edited* — hands in to the route |
| `Api/Controllers/WorkflowsController.cs` | `/api/workflows` |
| `Api/Controllers/ApprovalsController.cs` | `/api/approvals` |

### Frontend

| File | What it is |
| --- | --- |
| `core/models/workflow.models.ts` | The TypeScript mirror of the contract |
| `core/services/workflow.service.ts` | `WorkflowService` and `ApprovalService` |
| `features/admin/workflows/workflows.page.*` | The route list, on the shared CRUD screen |
| `features/admin/workflows/workflow-steps.page.*` | The step designer |
| `features/approvals/approvals.page.*` | The inbox |
| `features/approvals/approval-panel.component.*` | The decision panel and the progress timeline |
| `features/submissions/submission-detail.page.*` | *Edited* — the panel goes on the record |
| `layout/shell.component.*` | *Edited* — the pending-approvals badge |

### Database

`db/phase8_schema_reference.sql` — a hand-checked transcription of what the
migration should produce. Diff it against the generated migration before applying.

---

## Running it

```
dotnet build
dotnet ef migrations add Phase8Workflow --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet ef database update --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet run --project src/MySetu.FormEngine.Api
```

Then, in the frontend folder:

```
npm start
```

---

## What to check after running

### The designer

1. **Workflows** appears under Configuration in the sidebar. Open it.
2. Create a route against a published form. Give it a code and a name.
3. Row menu → **Edit steps**.
4. **Add step**, name it *Safety review*, approver **Anyone holding a role** →
   *Safety Officer*, time allowed **2**.
5. **Add step**, name it *Management sign-off*, role *Manager*, time allowed **3**.
   (The EHS seed has four roles — Administrator, Employee, Manager, Safety
   Officer. There is no Plant Head role yet, and no screen to create one.)
6. On that second step, **Add condition** → field *Risk Score* → *is more than* → `15`.
7. **Save steps**. The list on the left should show both, in order, with a one-line
   summary of who approves each.
8. Drag the second step above the first, save, and reopen: the order sticks and
   nobody typed a number.
9. **Publish**. Reopen the page — the steps are now read-only and it says why.

Things that should be **refused**, each with the message on the step that is wrong:

- a step with a role chosen but no role
- a step that names both a role and a person
- a reporting-manager step that also names a role
- a time allowed of 0 or 400
- two steps in the same position
- publishing a route with no steps

### The runtime

10. Fill the form in as somebody who is **not** an approver. Submit it.
11. The status should be **Under review**, not Submitted. Open the record — the
    approval panel shows the whole route, step 1 with its approver and step 2 still
    waiting.
12. If you gave step 2 a condition, file a low-risk one too: step 2 should read
    **Not needed**, with the reason.
13. Sign in as the safety officer. **Pending Approvals** in the sidebar carries a
    badge. The inbox lists it with the step, who filed it and the deadline.
14. Open it from the inbox. The decision panel is on the record itself — read it,
    then decide.
15. Press **Send back** with the comment box empty: it is refused and says a reason
    is required.
16. Write a reason and send it back.
17. Sign in as the author. The record is **editable again**, keeps its reference
    number, and the reason is on the approval panel.
18. Correct it and submit. It returns to **Under review**, at step 1, as **round 2**
    — round 1 is still there under "Earlier rounds".
19. Approve as the safety officer: the status stays Under review and it moves to the
    manager, whose clock starts now rather than when it was filed.
20. Approve as a manager: the submission becomes **Approved** and is no longer
    editable.

### The rule that matters

21. Sign in as the **author** and open their own submission while it is out for
    approval — even as an administrator, and even when they hold the step's role.
    There is **no** approve button, it is **not** in their own inbox or badge, and
    calling the endpoint directly returns 403 *"You cannot approve your own
    submission."*
22. Sign in as somebody without `submission.approve`: the inbox is not in the
    sidebar, `/approvals` lands on "You do not have access to that", and the
    endpoint returns 403.
23. Sign in as an approver for step 2 and try to decide step 1: refused, because it
    is not its turn.

### Nothing else changed

24. A form with **no** route still behaves exactly as it did in Phase 7: submitting
    parks it at Submitted, with no approvals at all.

---

## How this was verified

nuget.org is blocked through this sandbox's proxy, so EF Core cannot be restored
and the .NET API cannot be run here. That is stated plainly because it bounds what
the evidence below is worth.

| What | How | Result |
| --- | --- | --- |
| The rules themselves | `WorkflowValidator`, `WorkflowPlanner`, `WorkflowRules` and the lifecycle exercised directly against the real EHS incident-report definition | **48/48**, and 5 deliberately broken rules made them fail |
| The schema | `db/phase8_schema_reference.sql` applied to a real PostgreSQL 16 as the app role, then `db/phase8_verify.sql` | **10/10**, re-runnable |
| The C# compiles | Domain + Application + Infrastructure + Api compiled by source against EF stubs | `Build succeeded`, 0 warnings |
| The EF tracked-parent trap | `tools/check-ef-tracking.py` over `backend/src` | no child added through a navigation |
| The Angular app | `ng build --configuration production` | clean |
| The screens and the flow | Chromium against the built app, a Node stand-in API and the real PostgreSQL schema | **74/74** — and switching off either the "on your desk" rule or the own-submission filter made it fail |
| Nothing regressed | Phases 1–7 browser suites re-run | **230/230** |

What the browser suite proves: the builder saves a route the server accepts, the
inbox shows the right rows for the right person, a send-back round trip works end to
end, and the self-approval refusal holds from the UI and from a direct API call.

What it does **not** prove: that EF Core accepts these queries at runtime. The
stand-in API never loads EF Core. Anything depending on EF's own query translation
or change tracking is verified by review, by the SQL the schema file emits, and by
the tracking guard — not by execution. The Phase 7 bug that only appeared on a real
run came from exactly that gap, which is why the guard exists.

---

## Still open

Self-hosting Roboto and Material Icons, for plants with no internet access. Both are
still fetched from Google, so on an air-gapped machine the icons render as ligature
text. It is a packaging change, not a code change, and it is unrelated to this phase.
