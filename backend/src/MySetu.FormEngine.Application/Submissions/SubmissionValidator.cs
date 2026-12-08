using System.Globalization;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Application.Submissions;

/// <summary>
/// Checks a set of answers against a form definition, and returns the answers that
/// should actually be stored.
///
/// It does two jobs, and the second one is the important one.
///
/// The obvious job is validation: required fields, bounds, lengths, dropdown values
/// that exist, table row counts. Angular already checks all of this, and Angular's
/// check is a courtesy to the person typing. It is not enforcement. Anyone can post
/// to this API with curl.
///
/// The job that matters is deciding what the submission IS:
///
///   * a calculated field's value comes from the server's own evaluation, never from
///     the request. A browser can be told to send any risk score it likes, and a
///     risk score that came from the browser is not a risk score;
///   * a field the rules have hidden has its answer DROPPED, not stored. Otherwise
///     changing the incident type from "lost time injury" to "near miss" leaves days
///     lost sitting in the record, invisible on screen and very much present in the
///     export;
///   * a required field is required only if the rules have left it visible and
///     required, which is not the same as what the designer marked on it.
///
/// All three of those come from running the same <see cref="FormEvaluator"/> the
/// browser ran. One engine, two places, no chance of them disagreeing about which
/// fields were on screen.
///
/// Pure, no dependencies, exercised directly by the smoke checks.
/// </summary>
public static class SubmissionValidator
{
    public sealed record Outcome(
        IReadOnlyDictionary<string, string[]> Errors,
        Dictionary<string, object?> Answers,
        Dictionary<string, string?> Calculated,
        IReadOnlyCollection<string> HiddenSections)
    {
        public bool IsValid => Errors.Count == 0;
    }

    /// <param name="contract">The definition to validate against — for a submitted
    /// record this is the SNAPSHOT it was filed under, not the live form.</param>
    /// <param name="answers">What the client sent, keys being field names.</param>
    /// <param name="target">
    /// What the submission is about to become. A draft is allowed to be incomplete —
    /// refusing to save a half-written incident report because the shift has not been
    /// chosen yet is how people end up not reporting incidents.
    /// </param>
    public static Outcome Validate(
        FormDefinitionContractDto contract,
        IReadOnlyDictionary<string, object?> answers,
        SubmissionStatus target)
    {
        bool full = Domain.Rules.SubmissionLifecycleRules.RequiresFullValidation(target);

        Dictionary<string, List<string>> errors = [];
        Dictionary<string, object?> stored = new(StringComparer.Ordinal);

        void Add(string key, string message)
        {
            if (!errors.TryGetValue(key, out List<string>? list))
            {
                list = [];
                errors[key] = list;
            }

            if (!list.Contains(message))
            {
                list.Add(message);
            }
        }

        // The same pass the browser makes: calculations in dependency order, then
        // rules over a reset. Its answer is what decides which fields count.
        EvaluateResponseDto evaluation = FormEvaluator.Evaluate(contract, answers);

        Dictionary<string, FieldStateDto> states = evaluation.Fields
            .ToDictionary(state => state.FieldName, state => state, StringComparer.Ordinal);

        HashSet<string> hiddenSections = new(evaluation.HiddenSections, StringComparer.OrdinalIgnoreCase);

        // Phase 10 — every field by name, columns included, so a cascading choice can
        // find the field it depends on and name it in a message.
        Dictionary<string, FormFieldDto> byName = new(StringComparer.Ordinal);

        foreach (FormFieldDto any in contract.Sections.SelectMany(sec => sec.Rows).SelectMany(row => row.Fields)
                     .SelectMany(f => f.Columns.Prepend(f)))
        {
            byName.TryAdd(any.FieldName, any);
        }

        foreach (FormSectionDto section in contract.Sections)
        {
            bool sectionHidden = hiddenSections.Contains(section.Code);

            foreach (FormFieldDto field in section.Rows.SelectMany(row => row.Fields))
            {
                FieldStateDto state = states.TryGetValue(field.FieldName, out FieldStateDto? found)
                    ? found
                    : new FieldStateDto { FieldName = field.FieldName, IsVisible = !field.IsHidden };

                // Not on screen means not in the record. Dropping rather than
                // keeping is the whole reason a rule-driven form can be trusted:
                // what was asked and what was answered stay the same set.
                if (sectionHidden || !state.IsVisible)
                {
                    continue;
                }

                if (field.IsCalculated)
                {
                    // Whatever the client sent for this field is ignored. The value
                    // written to Calculated later is the server's own.
                    continue;
                }

                answers.TryGetValue(field.FieldName, out object? raw);

                if (field.ComponentType == ComponentType.Table)
                {
                    stored[field.FieldName] = ValidateTable(field, raw, state, states, full, Add, answers, byName);
                    continue;
                }

                // `full &&` matters: without it a draft enforces required fields,
                // which defeats the entire purpose of having drafts. Found by the
                // check that saves a completely empty incident report.
                object? value = ValidateScalar(
                    field, raw, field.FieldName, full, full && state.IsRequired, Add);

                if (value is not null)
                {
                    stored[field.FieldName] = value;
                }
            }
        }

        // Phase 10 — cascading choices outside tables, once every answer is known.
        foreach ((string name, object? value) in stored.ToList())
        {
            if (byName.TryGetValue(name, out FormFieldDto? field) && field.DependsOn is string parentName)
            {
                CheckDependency(field, value, stored.GetValueOrDefault(parentName), byName, name, Add);
            }
        }

        Dictionary<string, string[]> frozen = errors.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToArray(),
            StringComparer.Ordinal);

        return new Outcome(
            frozen,
            stored,
            new Dictionary<string, string?>(evaluation.Calculated, StringComparer.Ordinal),
            evaluation.HiddenSections);
    }

    // ----------------------------------------------------------------- tables

    private static List<object?> ValidateTable(
        FormFieldDto table,
        object? raw,
        FieldStateDto tableState,
        IReadOnlyDictionary<string, FieldStateDto> states,
        bool full,
        Action<string, string> add,
        IReadOnlyDictionary<string, object?> answers,
        IReadOnlyDictionary<string, FormFieldDto> byName)
    {
        List<object?> rows = [];

        List<object?> incoming = raw is IEnumerable<object?> list
            ? list.ToList()
            : [];

        if (raw is not null && raw is not IEnumerable<object?>)
        {
            add(table.FieldName, $"{table.Label} must be a list of rows.");
            return rows;
        }

        int rowNumber = 0;

        foreach (object? item in incoming)
        {
            if (item is not IReadOnlyDictionary<string, object?> source)
            {
                add($"{table.FieldName}[{rowNumber}]", "This row is not in the expected shape.");
                rowNumber++;
                continue;
            }

            Dictionary<string, object?> row = new(StringComparer.Ordinal);
            bool anyValue = false;

            // An entirely blank row is a row the user added and did not fill. It is
            // dropped below rather than reported column by column, so nothing in it
            // is enforced until something is in it.
            bool rowStarted = HasAnyValue(source, table);

            foreach (FormFieldDto column in table.Columns)
            {
                source.TryGetValue(column.FieldName, out object? cell);

                // A column's required flag applies to every row, which is the only
                // reading that makes sense while rules address a column by one name.
                bool required = full
                    && rowStarted
                    && (states.TryGetValue(column.FieldName, out FieldStateDto? columnState)
                        ? columnState.IsRequired
                        : column.IsRequired);

                object? value = ValidateScalar(
                    column,
                    cell,
                    $"{table.FieldName}[{rowNumber}].{column.FieldName}",
                    full && rowStarted,
                    required,
                    add);

                if (value is not null)
                {
                    row[column.FieldName] = value;
                    anyValue = true;
                }
            }

            // Phase 10 — a column that depends on a column of this row, or on a field
            // outside the table.
            foreach (FormFieldDto column in table.Columns)
            {
                if (column.DependsOn is string parentName && row.TryGetValue(column.FieldName, out object? cellValue))
                {
                    object? parentValue = table.Columns.Any(c => c.FieldName == parentName)
                        ? row.GetValueOrDefault(parentName)
                        : answers.GetValueOrDefault(parentName);

                    CheckDependency(column, cellValue, parentValue, byName,
                        $"{table.FieldName}[{rowNumber}].{column.FieldName}", add);
                }
            }

            // Blank rows are dropped silently. A grid that opens with three empty
            // rows and gets one filled in should store one row, not three.
            if (anyValue)
            {
                rows.Add(row);
            }

            rowNumber++;
        }

        if (!full)
        {
            return rows;
        }

        // MinRows seeds the grid; it does not make the table mandatory. Those are
        // two different things and conflating them is a trap:
        //
        //   a designer sets minRows to 1 so the grid opens with a row instead of a
        //   bare header. The operator files a near miss with nothing to add, leaves
        //   the row blank, and submit fails over a table nobody ever said was
        //   required — after every other field was filled in.
        //
        // So a floor applies only when the table is actually required, by design or
        // by a rule, which is how isRequired works on every other field in the
        // engine. A form that genuinely needs a gas test says so with a rule.
        if (tableState.IsRequired)
        {
            int min = Math.Max(1, table.Table.MinRows ?? 0);

            if (rows.Count < min)
            {
                add(table.FieldName, min == 1
                    ? $"{table.Label} needs at least one row."
                    : $"{table.Label} needs at least {min} rows.");
            }
        }

        if (table.Table.MaxRows is int max && rows.Count > max)
        {
            add(table.FieldName, $"{table.Label} allows at most {max} rows.");
        }

        return rows;
    }

    private static bool HasAnyValue(IReadOnlyDictionary<string, object?> row, FormFieldDto table)
        => table.Columns.Any(column =>
            row.TryGetValue(column.FieldName, out object? cell) && !IsBlank(cell));

    // ---------------------------------------------------------------- scalars

    /// <summary>
    /// Normalises one answer into what gets stored, and reports what is wrong with
    /// it. Returns null when there is nothing to store — which is a blank answer,
    /// not an error; the error, if there is one, has already been reported.
    /// </summary>
    private static object? ValidateScalar(
        FormFieldDto field,
        object? raw,
        string key,
        bool full,
        bool required,
        Action<string, string> add)
    {
        // A checkbox is always answered. false is an answer, and storing it is what
        // lets "the harness was not worn" be different from "nobody said".
        if (field.ComponentType == ComponentType.Checkbox)
        {
            bool ticked = AsBool(raw);

            if (required && !ticked)
            {
                add(key, $"{field.Label} must be ticked.");
            }

            return ticked;
        }

        if (IsBlank(raw))
        {
            if (required)
            {
                add(key, $"{field.Label} is required.");
            }

            return null;
        }

        switch (field.ComponentType)
        {
            case ComponentType.Textbox:
            case ComponentType.Textarea:
            {
                string text = raw as string ?? Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty;
                text = text.Trim();

                if (text.Length == 0)
                {
                    if (required)
                    {
                        add(key, $"{field.Label} is required.");
                    }

                    return null;
                }

                if (full && field.Validation.MinLength is int min && text.Length < min)
                {
                    add(key, $"{field.Label} must be at least {min} characters.");
                }

                if (field.Validation.MaxLength is int max && text.Length > max)
                {
                    // Enforced even on a draft: this one is about what the column
                    // can hold, not about whether the person has finished.
                    add(key, $"{field.Label} must be {max} characters or fewer.");
                }

                return text;
            }

            case ComponentType.Number:
            {
                if (!TryDecimal(raw, out decimal number))
                {
                    add(key, $"{field.Label} must be a number.");
                    return null;
                }

                if (number != decimal.Truncate(number))
                {
                    add(key, $"{field.Label} must be a whole number.");
                    return null;
                }

                CheckRange(field, number, key, add);
                return decimal.Truncate(number);
            }

            case ComponentType.Decimal:
            {
                if (!TryDecimal(raw, out decimal number))
                {
                    add(key, $"{field.Label} must be a number.");
                    return null;
                }

                CheckRange(field, number, key, add);

                // Rounded to the field's own precision rather than stored as sent.
                // A field defined to two places that holds four is a field whose
                // definition and data disagree, and the disagreement surfaces later
                // as a total that does not add up on screen.
                int places = Math.Clamp(field.Validation.DecimalPlaces ?? 2, 0, 6);
                return Math.Round(number, places, MidpointRounding.AwayFromZero);
            }

            case ComponentType.Date:
            {
                string text = raw as string ?? Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty;

                if (!TryDate(text, out DateOnly date))
                {
                    add(key, $"{field.Label} is not a valid date.");
                    return null;
                }

                // Stored yyyy-MM-dd, always. The wire format is the storage format,
                // there is no timezone on a date, and a date that crosses midnight
                // on its way to the database is a bug nobody enjoys finding.
                return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            case ComponentType.Dropdown:
            case ComponentType.Radio:
            {
                string text = (raw as string ?? Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty).Trim();

                LookupOptionDto? match = field.Options.FirstOrDefault(option =>
                    string.Equals(option.Value, text, StringComparison.OrdinalIgnoreCase));

                if (match is null)
                {
                    add(key, $"'{text}' is not one of the choices for {field.Label}.");
                    return null;
                }

                // The option's own spelling, not the caller's. Matching is forgiving,
                // storage is canonical — so a report grouping by this value gets one
                // group rather than three.
                return match.Value;
            }

            case ComponentType.User:
            {
                // A person, by user id. Whether that person exists, is active and holds
                // the field's role needs the database, so the service checks it; here
                // it only has to be an id.
                string text = (raw as string ?? Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty).Trim();

                if (!Guid.TryParse(text, out Guid person))
                {
                    add(key, $"Choose {field.Label} from the list of people.");
                    return null;
                }

                return person.ToString("D");
            }

            default:
                add(key, $"{field.Label} has a field type this server does not understand.");
                return null;
        }
    }

    /// <summary>
    /// Phase 10 — a cascading choice must be one of the options under the answer its
    /// parent field was given: a Sub-area of the Area chosen. Checked here as well as
    /// in the browser, because a browser can be told to send any Sub-area it likes.
    /// </summary>
    private static void CheckDependency(
        FormFieldDto field,
        object? value,
        object? parentValue,
        IReadOnlyDictionary<string, FormFieldDto> byName,
        string key,
        Action<string, string> add)
    {
        if (value is not string chosen || chosen.Length == 0)
        {
            return;
        }

        string parentLabel = field.DependsOn is string parentName && byName.TryGetValue(parentName, out FormFieldDto? parent)
            ? parent.Label
            : field.DependsOn ?? "the field it depends on";

        string? parentText = parentValue as string ?? (parentValue is null ? null : Convert.ToString(parentValue, CultureInfo.InvariantCulture));

        if (string.IsNullOrWhiteSpace(parentText))
        {
            add(key, $"Choose {parentLabel} before {field.Label}.");
            return;
        }

        LookupOptionDto? option = field.Options.FirstOrDefault(o =>
            string.Equals(o.Value, chosen, StringComparison.OrdinalIgnoreCase));

        if (option is null || !string.Equals(option.ParentValue, parentText.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            add(key, $"'{option?.Label ?? chosen}' is not one of the choices for {field.Label} under the {parentLabel} chosen.");
        }
    }

    private static void CheckRange(FormFieldDto field, decimal value, string key, Action<string, string> add)
    {
        if (field.Validation.Minimum is decimal min && value < min)
        {
            add(key, $"{field.Label} cannot be less than {min.ToString(CultureInfo.InvariantCulture)}.");
        }

        if (field.Validation.Maximum is decimal max && value > max)
        {
            add(key, $"{field.Label} cannot be more than {max.ToString(CultureInfo.InvariantCulture)}.");
        }
    }

    // ------------------------------------------------------------- conversion

    private static bool IsBlank(object? value) => value switch
    {
        null => true,
        string text => text.Trim().Length == 0,
        _ => false
    };

    private static bool AsBool(object? value) => value switch
    {
        bool flag => flag,
        decimal number => number != 0m,
        int number => number != 0,
        long number => number != 0,
        double number => number != 0d,
        string text => bool.TryParse(text.Trim(), out bool parsed) ? parsed : text.Trim() == "1",
        _ => false
    };

    private static bool TryDecimal(object? value, out decimal number)
    {
        switch (value)
        {
            case decimal already:
                number = already;
                return true;

            case int integer:
                number = integer;
                return true;

            case long integer:
                number = integer;
                return true;

            case double floating:
                // A double that cannot fit a decimal is out of range for any field
                // this engine defines, so it is a validation failure rather than an
                // overflow exception.
                if (floating is > (double)decimal.MaxValue or < (double)decimal.MinValue ||
                    double.IsNaN(floating) || double.IsInfinity(floating))
                {
                    number = 0m;
                    return false;
                }

                number = (decimal)floating;
                return true;

            case bool flag:
                number = flag ? 1m : 0m;
                return true;

            case string text:
                // InvariantCulture, always. A server in a comma-decimal locale would
                // otherwise read "1.5" as fifteen.
                return decimal.TryParse(
                    text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out number);

            default:
                number = 0m;
                return false;
        }
    }

    private static bool TryDate(string text, out DateOnly date)
    {
        string trimmed = text.Trim();

        if (DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
        {
            return true;
        }

        // A client that sends a full ISO timestamp is being helpful rather than
        // wrong; take the date part and move on.
        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset moment))
        {
            date = DateOnly.FromDateTime(moment.UtcDateTime);
            return true;
        }

        date = default;
        return false;
    }
}
