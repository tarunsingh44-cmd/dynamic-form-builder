using System.Globalization;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Formulas;
using MySetu.FormEngine.Domain.Rules;

namespace MySetu.FormEngine.Application.Configuration;

/// <summary>
/// Given a form definition and a set of answers, works out what the form should
/// look like and what its calculations come to.
///
/// This lives in Application with no dependencies, which is what lets it be the
/// SAME code in two places that matter: the evaluate endpoint Angular calls while
/// someone is filling a form in, and Phase 7's submit, where its answer is the one
/// that gets stored. A rule enforced only in the browser is not enforced, and a
/// total the browser worked out is a total the browser could have been told to lie
/// about.
///
/// It is deliberately pure — no database, no clock, no user. Everything it needs
/// arrives as arguments, which is also why the smoke checks can exercise it.
/// </summary>
public static class FormEvaluator
{
    public static EvaluateResponseDto Evaluate(
        FormDefinitionContractDto form,
        IReadOnlyDictionary<string, object?> answers)
    {
        List<FormFieldDto> allFields = Flatten(form);

        // ---- 1. calculations, in dependency order

        Dictionary<string, IReadOnlyCollection<string>> reads = new(StringComparer.Ordinal);
        Dictionary<string, FormulaNode> parsed = new(StringComparer.Ordinal);

        foreach (FormFieldDto field in allFields.Where(f => !string.IsNullOrWhiteSpace(f.Formula)))
        {
            FormulaParser.Result result = FormulaParser.Parse(field.Formula);

            if (!result.IsValid)
            {
                // A formula that does not parse cannot have been saved, so reaching
                // here means the definition was edited outside the engine. Skip it
                // rather than failing the whole submission.
                continue;
            }

            List<string> fields = [];
            List<string> tables = [];
            FormulaParser.CollectReferences(result.Node!, fields, tables);

            parsed[field.FieldName] = result.Node!;
            reads[field.FieldName] = fields.Concat(tables).Distinct(StringComparer.Ordinal).ToList();
        }

        DependencyGraph.Result graph = DependencyGraph.Order(reads);

        Dictionary<string, decimal?> numbers = ReadNumbers(allFields, answers);
        Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, decimal?>>> tableRows =
            ReadTables(allFields, answers);

        Dictionary<string, string?> calculated = new(StringComparer.Ordinal);

        // A cycle means no order exists. The validator refuses one at save time, so
        // this is the belt to that braces: compute nothing rather than loop.
        foreach (string fieldName in graph.HasCycle ? [] : graph.Order)
        {
            FormFieldDto field = allFields.First(f => f.FieldName == fieldName);

            decimal? value = FormulaEvaluator.Evaluate(
                parsed[fieldName],
                new FormulaEvaluator.Context(numbers, tableRows));

            // Written back before the next field is computed — that is what the
            // topological order is FOR. Skip this and grandTotal reads a stale total.
            numbers[fieldName] = value;

            int places = field.ComponentType == ComponentType.Decimal
                ? field.Validation.DecimalPlaces ?? 2
                : 0;

            calculated[fieldName] = FormulaEvaluator.Format(value, places);
        }

        // ---- 2. rules

        Dictionary<string, string?> text = ReadText(allFields, answers, calculated);

        Dictionary<string, FieldStateDto> states = allFields.ToDictionary(
            field => field.FieldName,
            field => new FieldStateDto
            {
                FieldName = field.FieldName,

                // Start from the DESIGNED state, every time. Applying rules on top
                // of a reset is what makes them order-independent: without it,
                // turning a condition off would leave the last thing that happened
                // to the field in place.
                IsVisible = !field.IsHidden,
                IsRequired = field.IsRequired,
                IsReadOnly = field.IsReadOnly || field.IsCalculated
            },
            StringComparer.Ordinal);

        HashSet<string> hiddenSections = new(StringComparer.OrdinalIgnoreCase);

        foreach (FormRuleDto rule in form.Rules.Where(r => r.IsActive).OrderBy(r => r.Priority))
        {
            if (!RuleEvaluator.Matches(ToDomain(rule.Condition), text))
            {
                continue;
            }

            foreach (RuleActionDto action in rule.Actions)
            {
                Apply(action, states, hiddenSections, form);
            }
        }

        // A field in a hidden section is hidden, whatever its own state says.
        foreach (FormSectionDto section in form.Sections.Where(s => hiddenSections.Contains(s.Code)))
        {
            foreach (FormFieldDto field in section.Rows.SelectMany(r => r.Fields))
            {
                if (states.TryGetValue(field.FieldName, out FieldStateDto? state))
                {
                    state.IsVisible = false;
                }
            }
        }

        return new EvaluateResponseDto
        {
            Calculated = calculated,
            Fields = states.Values.OrderBy(s => s.FieldName, StringComparer.Ordinal).ToList(),
            HiddenSections = hiddenSections.OrderBy(code => code, StringComparer.Ordinal).ToList(),
            EvaluationOrder = graph.Order.ToList()
        };
    }

    private static void Apply(
        RuleActionDto action,
        Dictionary<string, FieldStateDto> states,
        HashSet<string> hiddenSections,
        FormDefinitionContractDto form)
    {
        if (action.Kind == RuleTargetKind.Section)
        {
            if (action.Action == RuleAction.Hide)
            {
                hiddenSections.Add(action.Target);
            }
            else if (action.Action == RuleAction.Show)
            {
                hiddenSections.Remove(action.Target);

                FormSectionDto? section = form.Sections.FirstOrDefault(s =>
                    string.Equals(s.Code, action.Target, StringComparison.OrdinalIgnoreCase));

                foreach (FormFieldDto field in section?.Rows.SelectMany(r => r.Fields) ?? [])
                {
                    // Showing a section does not un-hide a field the designer hid on
                    // purpose. "Show the accident section" should not reveal the
                    // internal reference number that is hidden on every form.
                    if (!field.IsHidden && states.TryGetValue(field.FieldName, out FieldStateDto? state))
                    {
                        state.IsVisible = true;
                    }
                }
            }

            return;
        }

        if (!states.TryGetValue(action.Target, out FieldStateDto? target))
        {
            return;
        }

        switch (action.Action)
        {
            case RuleAction.Show:
                target.IsVisible = true;
                break;

            case RuleAction.Hide:
                target.IsVisible = false;
                break;

            case RuleAction.Require:
                target.IsRequired = true;
                break;

            case RuleAction.Optional:
                target.IsRequired = false;
                break;

            case RuleAction.Lock:
                target.IsReadOnly = true;
                break;

            case RuleAction.Unlock:
                // A calculated field is never unlocked by a rule. The engine owns
                // its value; letting someone type over it would mean the stored
                // answer and the formula disagreeing with no way to tell which
                // was meant.
                target.IsReadOnly = IsCalculated(action.Target, form);
                break;
        }
    }

    private static bool IsCalculated(string fieldName, FormDefinitionContractDto form)
        => Flatten(form).Any(f => f.FieldName == fieldName && f.IsCalculated);

    /// <summary>
    /// The answers as the RULES saw them: text, keyed by field name, with the
    /// calculated values folded in.
    ///
    /// Public because Phase 8 routes an approval on the same view. A workflow step
    /// that says "route to the Plant Head when the risk score is above 15" has to
    /// read the score the ENGINE worked out, not the one the browser sent, and the
    /// only way to guarantee that is for both to read it from here.
    /// </summary>
    public static Dictionary<string, string?> ReadAnswersAsText(
        FormDefinitionContractDto form,
        IReadOnlyDictionary<string, object?> answers,
        IReadOnlyDictionary<string, string?> calculated)
        => ReadText(Flatten(form), answers, calculated);

    /// <summary>Every field on the form, table columns included.</summary>
    public static List<FormFieldDto> Flatten(FormDefinitionContractDto form)
        => form.Sections
            .SelectMany(section => section.Rows)
            .SelectMany(row => row.Fields)
            .SelectMany(field => field.Columns.Append(field))
            .ToList();

    private static Dictionary<string, decimal?> ReadNumbers(
        List<FormFieldDto> fields,
        IReadOnlyDictionary<string, object?> answers)
    {
        Dictionary<string, decimal?> numbers = new(StringComparer.Ordinal);

        foreach (FormFieldDto field in fields)
        {
            if (!answers.TryGetValue(field.FieldName, out object? raw))
            {
                continue;
            }

            // A checkbox reads as 1 or 0, so if(isUrgent, 10, 5) works without a
            // separate boolean type anywhere in the engine.
            if (field.ComponentType == ComponentType.Checkbox)
            {
                numbers[field.FieldName] = IsTrue(raw) ? 1m : 0m;
                continue;
            }

            if (TryNumber(raw, out decimal value))
            {
                numbers[field.FieldName] = value;
            }
        }

        return numbers;
    }

    private static Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, decimal?>>> ReadTables(
        List<FormFieldDto> fields,
        IReadOnlyDictionary<string, object?> answers)
    {
        Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, decimal?>>> tables =
            new(StringComparer.Ordinal);

        foreach (FormFieldDto table in fields.Where(f => f.ComponentType == ComponentType.Table))
        {
            if (!answers.TryGetValue(table.FieldName, out object? raw) ||
                raw is not IEnumerable<object?> rows)
            {
                tables[table.FieldName] = [];
                continue;
            }

            List<IReadOnlyDictionary<string, decimal?>> parsed = [];

            foreach (object? row in rows)
            {
                Dictionary<string, decimal?> cells = new(StringComparer.Ordinal);

                if (row is IReadOnlyDictionary<string, object?> map)
                {
                    foreach (FormFieldDto column in table.Columns)
                    {
                        if (map.TryGetValue(column.FieldName, out object? cell) &&
                            TryNumber(cell, out decimal value))
                        {
                            cells[column.FieldName] = value;
                        }
                    }
                }

                parsed.Add(cells);
            }

            tables[table.FieldName] = parsed;
        }

        return tables;
    }

    /// <summary>
    /// Answers as text, for the rule evaluator — with calculated values folded in,
    /// so a rule can react to a total the engine just worked out.
    /// </summary>
    private static Dictionary<string, string?> ReadText(
        List<FormFieldDto> fields,
        IReadOnlyDictionary<string, object?> answers,
        IReadOnlyDictionary<string, string?> calculated)
    {
        Dictionary<string, string?> text = new(StringComparer.Ordinal);

        foreach (FormFieldDto field in fields)
        {
            if (calculated.TryGetValue(field.FieldName, out string? computed))
            {
                text[field.FieldName] = computed;
                continue;
            }

            if (answers.TryGetValue(field.FieldName, out object? raw))
            {
                text[field.FieldName] = ToText(raw);
            }
        }

        return text;
    }

    private static string? ToText(object? value) => value switch
    {
        null => null,
        bool flag => flag ? "true" : "false",
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString(CultureInfo.InvariantCulture),
        int number => number.ToString(CultureInfo.InvariantCulture),
        long number => number.ToString(CultureInfo.InvariantCulture),
        string text => text,
        _ => value.ToString()
    };

    private static bool IsTrue(object? value) => value switch
    {
        bool flag => flag,
        string text => bool.TryParse(text, out bool parsed) ? parsed : text == "1",
        int number => number != 0,
        decimal number => number != 0m,
        _ => false
    };

    private static bool TryNumber(object? value, out decimal number)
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
                number = (decimal)floating;
                return true;

            case bool flag:
                number = flag ? 1m : 0m;
                return true;

            case string text:
                // InvariantCulture, always. A server set to a locale that uses a
                // comma for the decimal point would otherwise read "1.5" as 15.
                return decimal.TryParse(
                    text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out number);

            default:
                number = 0m;
                return false;
        }
    }

    // ---- DTO to domain, so the evaluator stays dependency-free

    private static ConditionGroup ToDomain(ConditionGroupDto dto) => new()
    {
        Condition = dto.Condition is null
            ? null
            : new RuleCondition
            {
                Field = dto.Condition.Field,
                Operator = dto.Condition.Operator,
                Value = dto.Condition.Value,
                Values = dto.Condition.Values
            },
        All = dto.All.Select(ToDomain).ToList(),
        Any = dto.Any.Select(ToDomain).ToList()
    };
}
