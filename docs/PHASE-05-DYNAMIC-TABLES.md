# Phase 5 — Dynamic Tables

The first field type that contains other fields.

A table is a repeating grid: the person filling the form in adds rows, each row has
the same columns, and a numeric column can carry a total. It is the shape half the
Safety Monthly Report needs — line items, readings, a list of checks — and until now
the engine had no way to express it.

---

## Architecture for this phase

### A table is a component type. Its columns are fields.

Not a new structure level, not a new table in the database:

```
form_rows ──< form_fields ──< form_fields   (columns, via parent_field_id)
```

A column is a row in `form_fields` whose `parent_field_id` points at its table. That
one decision is what makes the rest of the phase small: a column gets every
component type, every validation rule, every master list and every renderer
component the engine already has. A `FormTableColumn` entity would have had to grow
all of that again, and then drift from it — a column would have gained decimal
places six months after a field did, and nobody would have noticed until a plant
reported it.

The cost is a nullable `form_row_id` and a self-referencing foreign key. Both are
cheaper than a parallel hierarchy.

**A field belongs to a row or to a table, never both, never neither** — a check
constraint in the database, not a convention in the service:

```sql
CHECK ((form_row_id IS NULL) <> (parent_field_id IS NULL))
```

A field with two parents would render twice and submit once, and nothing in
application code would notice. This is exactly the class of bug worth spending a
constraint on.

### Field names stay unique across the whole form

The existing unique index on `(form_definition_id, field_name)` now covers columns
too, deliberately. A column name is a key inside the submission's row objects, so a
clash between a column and a top-level field is the same silent overwrite the index
has always existed to prevent.

It also means a Phase 6 formula can say `quantity` without also having to say which
table it meant. The cost is that two tables cannot both have a `quantity` column —
they have `materialQuantity` and `wasteQuantity`, which reads better in an export
anyway.

### The submission shape gains arrays — and only here

```json
{
  "deliveryNote": "DN-4471",
  "lineItems": [
    { "material": "CEMENT", "quantity": 12.5, "receivedOn": "2026-06-15" },
    { "material": "SAND",   "quantity": 7.5,  "receivedOn": "2026-06-16" }
  ]
}
```

The Angular model follows: a flat `FormGroup` with a `FormArray` at each table key,
each array entry a `FormGroup` keyed by column field name.

This is the single exception to Phase 3's "everything flat", and it is worth being
precise about how contained it is. The array sits at the **top level**, keyed by the
table's own field name. A formula still addresses one name; Phase 7 still stores one
key. Nothing nests past this, because a table inside a table is refused.

Cell values go through the **same** per-type conversion a top-level field does — so
a date in a cell is stored `yyyy-MM-dd` exactly like a date on the form, and a
number in a cell is a number rather than whatever the input left behind.

### One new base class, and not one change to the eight existing components

`DynamicFieldBase` types its control as `FormControl`, and all eight scalar
components bind `[formControl]="control"` against it. Widening that to
`AbstractControl` would have meant a cast in eight templates to buy one new
component.

So the table extends a **sibling**, `DynamicContainerFieldBase`, whose control is a
`FormArray`. It takes the same two inputs, so `ngComponentOutlet` cannot tell them
apart and neither can the renderer or the registry. The only change outside the new
files is one word in the renderer: the cast widened from `FormControl` to
`AbstractControl`.

### A cell is a field that does not know it is in a cell

`DynamicTableComponent` resolves each cell through the same `ComponentRegistry` and
hands it the same two inputs. A "Material" dropdown inside a table and a
"Department" dropdown on the form are the identical component with a different row
behind it.

Which is why the column types are a **set**, not a chain of special cases:

```csharp
public static bool CanBeTableColumn(ComponentType type)
    => type is Textbox or Number or Decimal or Date or Dropdown or Checkbox;
```

Textarea and Radio are out on layout grounds — one is too tall for a cell, the other
too wide. Table is out because a grid inside a grid is a spreadsheet, and a
spreadsheet is a different product. Changing any of that is changing one line.

### Totals are shown, not trusted

A numeric column can carry `showTotal`, summed under the grid as you type. It is
**not** the number that gets stored. Phase 7 recalculates every total server-side at
submit, because a total the browser worked out is a total the browser could have
been told to lie about.

### Where the settings live

One nullable `table_config_json` column, sparse, meaning different things by
position:

| On a table | On a column |
|---|---|
| `minRows`, `maxRows` | `showTotal` |
| `allowAddRows`, `allowDeleteRows` | |
| `addRowLabel` | |

The validator refuses each in the wrong place — a total on a date, row limits on a
textbox — rather than storing them and quietly ignoring them.

### The builder edits columns through the table

A table dropped on the canvas draws as a real grid. Selecting it shows row settings
and a column list; clicking a column opens it in the same properties panel every
other field uses, with a breadcrumb back to its table. Columns reorder with up/down
buttons rather than drag, because a three-level drag inside a drag-and-drop canvas
is a lot of ambiguity to buy very little.

Changing a column's type keeps its name and label, and clears the options and
validation that belonged to the old type — a column is usually created before the
admin has decided what goes in it, and the name is the expensive part to retype.

The table card stays highlighted while one of its columns is being edited, since the
column is not on the canvas and the selection would otherwise appear to vanish.

---

## Files

### Added

| File | Purpose |
|---|---|
| `dynamic-form/dynamic-container-field.base.ts` | The FormArray-shaped sibling of `DynamicFieldBase`, and why it is a sibling. |
| `dynamic-form/fields/table-field.component.*` | The grid: rows, add, remove, totals, cells drawn by the registry. |
| `db/phase5_schema_reference.sql` | Hand-checked transcription of the migration. |
| `db/phase5_verify.sql` | Seven assertions against a live database. |

### Changed — backend

| File | Change |
|---|---|
| `Domain/Enums/ComponentType.cs` | `Table = 8`, plus `IsContainer` and `CanBeTableColumn`. |
| `Domain/Configuration/FormStructure.cs` | `FormRowId` is nullable; `ParentFieldId`, `TableConfigJson`, `Columns`. |
| `Application/Configuration/Dtos/FormStructureDtos.cs` | `TableConfigDto`; `Columns` on both the read and write contracts. |
| `Application/Configuration/FormStructureValidator.cs` | `ValidateTable`, and `ValidateField` gained an `isColumn` flag so a column goes through the identical rules. |
| `Infrastructure/Persistence/Configurations/FormStructureConfigurations.cs` | Self-referencing FK, the check constraint, the jsonb column, one index. |
| `Infrastructure/Configuration/FormStructureService.cs` | Loads and saves columns; master resolution now covers columns in the same single query. |

### Changed — frontend

| File | Change |
|---|---|
| `core/models/form-structure.models.ts` | `'table'`, `TableConfig`, `columns` on both contracts. |
| `dynamic-form/component-registry.ts` | The table descriptor, in a new "Structure" palette group. |
| `dynamic-form/dynamic-form.factory.ts` | `buildTable`, `buildTableRow`, array-aware `toSubmissionValue`, row-count validators. |
| `dynamic-form/dynamic-form-renderer.component.ts` | One word: the cast widened to `AbstractControl`. |
| `features/admin/forms/builder/*` | Column operations in the store, the column editor in the properties panel, table-aware selection and error mapping on the canvas. |

Nothing existing was restructured.

---

## Upgrading your working copy

**This phase has a migration.**

```powershell
cd backend
dotnet build
dotnet ef migrations add Phase5Tables --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet run --project src/MySetu.FormEngine.Api
```

Still **16 tables** afterwards — Phase 5 adds columns and a constraint, not tables.
`form_fields` gains `parent_field_id` and `table_config_json`, and `form_row_id`
becomes nullable.

Worth a glance at the generated migration before it runs: `db/phase5_schema_reference.sql`
is what it should amount to. In particular check the check constraint is there — EF
sometimes needs `dotnet ef migrations add` run after a clean build to pick one up.

```powershell
cd frontend
npm install
npm start
```

---

## Try it

1. Open a **draft** form's builder. Drag or click **Table** from the palette — it is
   under a new **Structure** group.
2. The properties panel shows row settings and says the table needs a column.
3. Set the label to "Line items", the add-button text to "Add material", and
   **Maximum rows** to 3.
4. **Add a column** → Dropdown. It opens with a breadcrumb reading *column of Line
   items*. Name it `material` and point it at a master list — the canvas fills in the
   real values straight away.
5. Back to the table card, **add a column** → Decimal, name it `quantity`, and switch
   on **Show a total**. A footer appears on the canvas.
6. Add a **Date** column. Notice it offers no total — a total of a date is not a
   thing, and the server would refuse it.
7. Press the payload button (`{}`). The columns are nested inside the table, their
   order derived from position, the total flag on the column and the row limits on
   the table.
8. Set **Minimum rows** to 9 with a maximum of 3, and save. The **table card** goes
   red with the reason.
9. Fix it, save, publish, and open the form as an employee.
10. The grid opens with one row. Add two more — the button disables at three. Remove
    one; it comes back.
11. Type quantities and watch the total add up.
12. **Check answers** and look at the browser console: `lineItems` is an array of row
    objects keyed by column name, the dropdown stored its **code** not its label, and
    the date is `yyyy-MM-dd`.

Nothing was compiled between steps 1 and 12.

---

## Verification performed

**PostgreSQL 16 — schema applied and asserted** (`db/phase5_verify.sql`, all pass,
re-runnable):

| Assertion | Result |
|---|---|
| A field belongs to a row or to a table, never both and never neither | pass |
| Column names share the form-wide unique index | pass |
| Deleting a table cascades to its columns | pass |
| Deleting a form clears tables and their columns together | pass |
| Table and column settings round-trip through JSONB | pass |
| A table column resolves master options like any other field | pass |
| Earlier phases intact — 16 tables, 15 permissions | pass |

**C# — compiled and executed**, `TreatWarningsAsErrors=true`, now **133 assertions**
(was 115). The 18 new ones cover: a table with columns validating, a master
referenced by a *column* being collected, an empty table, a nested table and the path
its rejection is keyed by, textarea and radio refused as columns, a column name
clashing with a top-level field, two tables sharing a column name, row limits
inverted, a table nobody can add rows to, a total on a date, a total on a top-level
field, row limits on a non-table, columns on a non-table, a column still obeying the
ordinary field rules, and that exactly six types may be a column.

**Angular 20.3 — production build clean.**

**End-to-end in Chromium — 40 new checks, all pass.** The table is assembled by
clicking, saved, published, and filled in. What it covers:

- Table appears in the palette; a new one starts with one row and says it needs a
  column
- The canvas draws a real grid; a total flag draws a real footer
- A column opens in the same properties panel, with a breadcrumb back to its table
- A column offers only the types a column may be; a date column offers no total
- Columns nest inside the table in the payload, ordered by position, with the total
  on the column and the row limits on the table
- A plain field carries no table settings at all
- An inverted row range is refused and marks the **table card**
- An employee's grid opens at its minimum, adds and removes rows, stops at the
  maximum, and the button comes back on delete
- A cell dropdown resolves the real master values and excludes an inactive one
- The column total adds up as you type
- The answer is an array of row objects keyed by column field name, storing the
  dropdown's **code**, a date as `yyyy-MM-dd`, and a number as a number

**Phases 2, 3 and 4 re-run: 27, 34 and 36 checks, all still pass.**

### A note on what went right

No product bugs surfaced in this phase, which is unusual enough to be worth
explaining rather than celebrating. Two things did the work:

1. **The type system found every call site.** Adding `table` and `columns` to
   `FormFieldDefinition` broke the build in five places — the card, the preview
   contract, the store's load and save, the models — and each break was a place that
   would otherwise have silently produced a field with no columns.
2. **The rules were written in the dependency-free validator first**, then mirrored
   into the mock API, then exercised in the browser. The eighteen smoke checks were
   green before a single line of Angular was written.

### What this does not prove

Unchanged from earlier phases: nuget.org is blocked in the environment this was
built in, so the .NET API cannot be compiled here. Domain and Application compile
and run — that is where the validator lives, which is why 133 assertions mean
something — but **Infrastructure does not**, and this phase changed it more than any
since Phase 2: EF mapping, a self-referencing relationship, a check constraint, and
nested writes inside the existing transaction.

`dotnet build` and the first migration on your machine are the real test of those,
as the Phase 3 execution-strategy bug showed. Worth checking specifically:
the generated migration includes the check constraint, and saving a form with a
table writes columns with `form_row_id` NULL.

---

## Still open

**Google Fonts.** Unchanged. Icons render as their ligature text in these
screenshots because this sandbox blocks `fonts.googleapis.com`.

---

## Next

**Phase 6 — Rules & Calculations.** Show, hide, require or lock a field based on
another field's answer; formula fields that recompute as you type. Both need a
dependency graph so `total` recalculates when `quantity` changes, and both must be
re-evaluated **server-side** at submit — a rule enforced only in Angular is not
enforced. Tables make this more interesting than it sounds: a formula that sums a
table column is the first thing anyone will ask for.
