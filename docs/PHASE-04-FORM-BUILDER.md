# Phase 4 — The Drag & Drop Form Builder

Phase 3 made a form definition something the engine could render. This phase makes
it something an admin can *draw*.

The JSON box is gone. Everything that surrounded it — the same GET, the same PUT,
the same path-keyed errors, the same renderer — is untouched.

**No backend change. No migration.** That is the headline: the builder was dropped
onto Phase 3's contract without altering a single line of it, which is the test that
the contract was designed properly rather than designed for its own editor.

---

## Architecture for this phase

### One registry, two consumers

```
ComponentRegistry ──> DynamicFormRenderer   (draws a field)
                  └─> FieldPalette          (offers a field)
```

Phase 3's registry held a component per type. The palette needs three more things —
a display name, an icon, and where a freshly dropped field should start — so the
entry became a `ComponentDescriptor` carrying all four.

That is the whole extension story. When Phase 5 adds a table component and Phase 6
adds a calculated field, each is **one component plus one entry**, and it appears in
the palette, in the canvas, in the preview and on the employee's screen with nothing
else edited. There is no list of field types anywhere in the palette's source — the
e2e suite asserts that by reading the palette out of the DOM and comparing it with
the registry's own types.

The alternative — a second list beside the registry — fails the first time someone
adds a type and forgets the other file. It fails silently, which is worse.

### The working copy is not the save contract

`BuilderSection` / `BuilderRow` / `BuilderField` look like the save shape with two
deliberate differences:

- **Every node carries a `uid`.** Browser-only, never sent, never stored. It is what
  CDK tracks a card by and what the properties panel selects on. The database id
  cannot do that job, because the thing the builder does most is create fields that
  do not have one yet.
- **There is no `displayOrder`.** Order *is* the array order; `displayOrder` is
  computed from the index at save time. Keeping both would be two sources of truth
  for one fact, and the first drag that updated one but not the other would produce
  a form that silently reorders itself on reload.

### Explicit drop-list ids, not `cdkDropListGroup`

Three levels of drop list: sections, rows within a section, fields within a row.

`cdkDropListGroup` connects every list inside it, which across nested levels means a
section could be dropped into a row. So each list is named (`section-<uid>`,
`row-<uid>`) and declares exactly what it accepts. More typing, far less surprising:
a field drag highlights only row lists, a row drag only section lists, and a palette
chip can land in any row but nowhere else.

The palette is itself a drop list whose enter-predicate always returns false — it is
a source, not a bin.

### The canvas draws real components

Each card renders the actual component the registry resolves, with a control built
by **`DynamicFormFactory.build()`** over a one-field contract. Not an approximation
maintained in a second place: the same defaults, the same coercion, the same
validators an employee will get. So a required marker on the canvas is the required
marker, and a dropdown shows the master list's real values.

The cards are deliberately **not interactive** (`pointer-events: none` on the form
field). The canvas is a picture of the form; Preview is where you fill it in. Mixing
the two invites an admin to type an answer into the thing they are designing.

### Master lists are resolved live

The store caches lookups by code and seeds the cache from what the server already
resolved on load, so the canvas draws real dropdowns on first paint with no extra
round trip. Picking a master in the properties panel fetches it immediately.

The properties panel lists the master lists that **exist**, active ones only —
nobody has to remember a code, and pointing a live form at a retired list is not
something the builder should make easy.

### Undo is snapshots, not inverse operations

Every mutation goes through one `commit()`, which pushes the current sections array,
applies a pure transformation, and marks the draft dirty. Undo pops.

Storing whole snapshots rather than reverse-operations is a size-for-simplicity
trade made on purpose: a form structure is a few kilobytes of plain objects, and a
bounded stack of fifty costs nothing next to getting inverse operations right for
eleven different edits. `commit()` is also the single place that clears stale server
errors, because a structural change invalidates the paths they pointed at.

### Errors land on the card that caused them

Phase 3's validator returns `sections[0].rows[1].fields[2].fieldName`. The store
walks the live draft to turn a uid into that path, so a rejected save outlines the
offending card in red and lists the message underneath it — not in a wall of text at
the top of the page.

This is the payoff for writing that validator path-first a phase early.

---

## Files

### Added — frontend

| File | Purpose |
|---|---|
| `core/forms/field-name-rules.ts` | TypeScript mirror of `FieldNameRules.cs`, plus unique-name derivation. Live feedback while typing. |
| `features/admin/forms/builder/builder.models.ts` | The working copy, and why it differs from the save contract. |
| `features/admin/forms/builder/builder.store.ts` | Every operation, undo/redo, master cache, uid→path error mapping, `toSaveRequest()`. |
| `features/admin/forms/builder/field-palette.component.ts` | Drawn entirely from the registry. |
| `features/admin/forms/builder/builder-field-card.component.ts` | One field: the real component plus editor chrome. |
| `features/admin/forms/builder/builder-canvas.component.*` | The three levels of drop list. |
| `features/admin/forms/builder/field-properties.component.*` | Settings chosen by the component's traits. |
| `features/admin/forms/builder/form-builder.page.*` | Three-pane shell, save round-trip, preview, payload view. |

### Changed — frontend

| File | Change |
|---|---|
| `dynamic-form/component-registry.ts` | Entries are now `ComponentDescriptor` rather than a bare component type. `resolve()` is unchanged, so the renderer was not touched. |
| `app.routes.ts` | One line: the same route loads the builder instead of the JSON editor. |

### Removed

| File | Why |
|---|---|
| `features/admin/forms/form-structure.page.*` | Phase 3's temporary JSON editor, labelled temporary on screen. The builder took its route. |

### Backend

Nothing. No entity, no service, no controller, no migration.

---

## Upgrading your working copy

```powershell
cd backend
dotnet build
dotnet run --project src/MySetu.FormEngine.Api
```

**No `dotnet ef migrations add` this time** — Phase 4 adds no tables. You should
still be on 16 tables plus `__ef_migrations_history`.

```powershell
cd frontend
npm install
npm start
```

If the builder does not appear, delete `frontend/.angular` and start again — that
cache is the usual reason a rebuilt app still looks like the old one.

---

## Try it

1. **Configuration → Forms**, row menu (⋮) on a **draft** form → **Edit structure**.
2. Click **Add the first section**.
3. **Drag "Text box"** from the palette into the empty row. It lands, gets a name,
   and is selected — the properties panel on the right is already editing it.
4. Change **Label** to "Vehicle Number". The card updates as you type.
5. Change **Field name** to `vehicleNumber`, set **Minimum length** to 4.
6. **Click** "Date" in the palette instead of dragging. Same result, faster.
7. Set it **Required**. The asterisk appears on the card — the same asterisk an
   employee will see.
8. **Drag the date card** next to the textbox. Then drag it back. Then drag a row by
   its grip handle into the other section.
9. Add a **Dropdown**, and in **Master list** pick one you created in Phase 2. The
   canvas fills in the real values straight away.
10. Set **Width** to Half on two fields in the same row and watch them share it.
11. Card menu → **Duplicate**. The copy gets its own field name rather than clashing.
12. Give two fields the same field name by hand. The message appears **while you
    type**, not at save.
13. Press the **payload button** (`{}` icon) to see exactly what will be sent. It is
    the same JSON you were pasting in Phase 3.
14. **Save.** Now break something — set Maximum length below Minimum length — and
    save again. The card goes red with the reason under it.
15. **Preview** draws it with the real renderer. Publish, then open it from the left
    menu as an employee.

Nothing was compiled at any point.

---

## Verification performed

**Angular 20.3 — production build clean.**

**C# — 115 assertions still pass**, unchanged, because no backend code changed.

**PostgreSQL — all 19 schema assertions across phases 1–3 still pass.**

**End-to-end in Chromium — 36 new checks, all pass.** Every field in this suite gets
onto the form by a **real mouse drag or a real click** — nothing types JSON. What it
covers:

- The palette contains exactly the registry's types, grouped
- A palette chip dragged into a row becomes a field, auto-named in camelCase
- Click-to-add works as well as dragging
- The canvas draws the real component, and does **not** accept input
- Editing the label updates the card immediately; Required shows the real asterisk
- The master picker lists the lists that exist; choosing one resolves its values
- Duplicate gives the copy its own field name; undo and redo both work
- A duplicate field name is reported while typing, not at save time
- The payload is the Phase 3 contract, `displayOrder` derived from position, and a
  master-backed field sends its code with **no** frozen options
- A refused save shows the summary **and marks the offending card**; fixing it clears
- Preview uses the same renderer; its dropdown shows real values and excludes an
  inactive one
- A form built entirely by dragging publishes, opens for an employee, validates, and
  produces answers

**Phase 2's 27 checks and Phase 3's 34 checks re-run and pass.**

### Three real bugs this found

1. **`toNumber(raw: string)` in the properties panel.** An `<input type="number">`
   hands `ngModel` a **number**, not a string, so `raw.trim()` threw on the first
   keystroke — inside a template binding, silently. Every numeric validation setting
   (minimum, maximum, lengths, decimal places) was therefore impossible to save, and
   the build was clean and the save returned 200 the whole time. Now typed `unknown`
   and handling both.
2. **A `mat-error` that never rendered.** The field-name clash message was a
   `mat-error`, but Material only projects one while the form field's own control is
   invalid — and this control has no validators, because the rule belongs to the
   whole form. It rendered nothing, ever. Now a plain paragraph.
3. **Auto-derived field names came out `TextBox`, not `textBox`.** `FieldNameRules`
   keeps the author's casing, which is right for a name an admin types and wrong for
   one the builder invents. Names derived from a label are now camelCased; a name
   typed or copied keeps whatever casing it has.

### One gap this closed in the test harness

The stand-in API's validator was missing `ValidateBounds` — the min/max, length and
decimal-places rules. The C# validator has always had them and the smoke checks
assert them, but the browser suite could not see them. Now mirrored, which is how
bug #1 above became visible.

### What this does not prove

Same limitation as Phases 2 and 3: nuget.org is blocked in the environment this was
built in, so the .NET API cannot be compiled here. The stand-in API matches the C#
controllers' contract by inspection, not by execution. `dotnet build` and the first
run on your machine remain the first real test of the backend — as the Phase 3
execution-strategy bug demonstrated.

---

## Still open

**Google Fonts.** Unchanged from Phase 3, and visible in this phase's screenshots:
the palette chips and card menus show their icon ligatures as text because this
sandbox blocks `fonts.googleapis.com`. On your machine it looks correct. Self-hosting
is a fifteen-minute job whenever you want it.

---

## Next

**Phase 5 — Dynamic Tables.** A repeating grid inside a form: add and remove rows,
per-column validation, column totals. It is the first field type that holds other
fields, so it exercises the registry, the form factory (`FormArray` rather than
`FormControl`), the submission shape and the builder all at once — which is why it
gets a phase of its own rather than sharing one with rules and calculations.
