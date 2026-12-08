using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Formulas;
using MySetu.FormEngine.Domain.Rules;

namespace MySetu.FormEngine.Application.Configuration;

/// <summary>
/// Checks a whole submitted structure before anything touches the database.
///
/// It lives in Application, has no dependencies, and is exercised directly by the
/// smoke checks — which matters because this is the gate that decides whether a
/// form definition is coherent. Everything it rejects is something that would
/// otherwise fail confusingly at render time or, worse, silently lose answers.
/// </summary>
public static class FormStructureValidator
{
    public const int MaxColumnSpan = 12;

    public sealed record Outcome(
        IReadOnlyDictionary<string, string[]> Errors,
        IReadOnlyCollection<string> ReferencedMasterCodes,
        IReadOnlyList<Dependency>? Dependencies = null,
        IReadOnlyCollection<Guid>? ReferencedRoleIds = null)
    {
        public bool IsValid => Errors.Count == 0;
    }

    /// <summary>
    /// Phase 10 — one cascading choice: <see cref="FieldName"/> reads
    /// <see cref="MasterCode"/> and depends on <see cref="ParentFieldName"/>, which
    /// reads <see cref="ParentMasterCode"/>. The service checks against the database
    /// that the first list really hangs off the second; this validator cannot see
    /// the lists, only the form.
    /// </summary>
    public sealed record Dependency(
        string Key,
        string FieldName,
        string MasterCode,
        string ParentFieldName,
        string ParentMasterCode);

    public static Outcome Validate(SaveFormStructureRequest request)
    {
        Dictionary<string, List<string>> errors = [];
        HashSet<string> masterCodes = new(StringComparer.OrdinalIgnoreCase);

        HashSet<string> seenSectionCodes = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenFieldNames = new(StringComparer.OrdinalIgnoreCase);

        // Phase 6 needs to know what a rule or a formula may legally point at, and
        // in which shape. Gathered as the structure is walked rather than in a
        // second pass, so a name is only ever read out of one place.
        Dictionary<string, ComponentType> fieldTypes = new(StringComparer.Ordinal);
        HashSet<string> tableNames = new(StringComparer.Ordinal);
        Dictionary<string, string> columnOwner = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyCollection<string>> formulaReads = new(StringComparer.Ordinal);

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

        if (request.Sections.Count == 0)
        {
            Add("sections", "A form needs at least one section.");
        }

        for (int s = 0; s < request.Sections.Count; s++)
        {
            SaveSectionRequest section = request.Sections[s];
            string sectionKey = $"sections[{s}]";

            string sectionCode = CodeRules.Normalise(section.Code);
            string? sectionCodeError = CodeRules.Validate(sectionCode);

            if (sectionCodeError is not null)
            {
                Add($"{sectionKey}.code", sectionCodeError);
            }
            else if (!seenSectionCodes.Add(sectionCode))
            {
                Add($"{sectionKey}.code", $"Section code '{sectionCode}' is used more than once.");
            }

            if (string.IsNullOrWhiteSpace(section.Title))
            {
                Add($"{sectionKey}.title", "Section title is required.");
            }

            for (int r = 0; r < section.Rows.Count; r++)
            {
                SaveRowRequest row = section.Rows[r];
                string rowKey = $"{sectionKey}.rows[{r}]";

                // A row's fields share 12 columns. Overflowing is allowed to wrap
                // rather than being rejected, but an empty row is a builder artefact
                // worth reporting so it does not render as a blank gap.
                if (row.Fields.Count == 0)
                {
                    Add(rowKey, "This row has no fields. Remove it or add a field.");
                }

                for (int f = 0; f < row.Fields.Count; f++)
                {
                    ValidateField(
                        row.Fields[f],
                        $"{rowKey}.fields[{f}]",
                        seenFieldNames,
                        masterCodes,
                        Add,
                        isColumn: false,
                        fieldTypes,
                        tableNames,
                        columnOwner,
                        formulaReads);
                }
            }
        }

        ValidateFormulaReferences(fieldTypes, tableNames, columnOwner, formulaReads, Add);
        ValidateRules(request.Rules, fieldTypes, seenSectionCodes, Add);

        (List<Dependency> dependencies, HashSet<Guid> roleIds) = ValidatePhase10(request, Add);

        Dictionary<string, string[]> frozen = errors.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToArray());

        return new Outcome(frozen, masterCodes, dependencies, roleIds);
    }

    // ---------------------------------------------------------------- Phase 10

    private sealed record Placed(SaveFieldRequest Field, string Key, string Name, string? Table);

    /// <summary>
    /// Cascading choices and User fields, checked in a walk of their own so the
    /// long-standing checks above keep their shape.
    ///
    /// A dependent field must be a choice read from a master list, and so must the
    /// field it depends on. Inside a table it may depend on a column of the same
    /// table — the row's own choice — or on a field outside the table; a field
    /// outside a table cannot depend on a column, because a column has one answer
    /// per row and the field would not know which. No loops.
    /// </summary>
    private static (List<Dependency> Dependencies, HashSet<Guid> RoleIds) ValidatePhase10(
        SaveFormStructureRequest request,
        Action<string, string> add)
    {
        List<Placed> placed = [];

        for (int s = 0; s < request.Sections.Count; s++)
        {
            for (int r = 0; r < request.Sections[s].Rows.Count; r++)
            {
                List<SaveFieldRequest> fields = request.Sections[s].Rows[r].Fields;

                for (int f = 0; f < fields.Count; f++)
                {
                    string key = $"sections[{s}].rows[{r}].fields[{f}]";
                    string name = FieldNameRules.Normalise(fields[f].FieldName);
                    placed.Add(new Placed(fields[f], key, name, null));

                    for (int c = 0; c < fields[f].Columns.Count; c++)
                    {
                        placed.Add(new Placed(
                            fields[f].Columns[c],
                            $"{key}.columns[{c}]",
                            FieldNameRules.Normalise(fields[f].Columns[c].FieldName),
                            name));
                    }
                }
            }
        }

        Dictionary<string, Placed> byName = new(StringComparer.Ordinal);

        foreach (Placed item in placed)
        {
            byName.TryAdd(item.Name, item);
        }

        List<Dependency> dependencies = [];
        HashSet<Guid> roleIds = [];

        static bool ReadsMaster(SaveFieldRequest field)
            => ComponentTypeTraits.NeedsOptions(field.ComponentType) && !string.IsNullOrWhiteSpace(field.MasterCode);

        foreach (Placed item in placed)
        {
            SaveFieldRequest field = item.Field;

            if (field.UserRoleId is Guid roleId)
            {
                if (field.ComponentType != ComponentType.User)
                {
                    add($"{item.Key}.userRoleId", $"Only a User field can be limited to a role, not a {field.ComponentType}.");
                }
                else
                {
                    roleIds.Add(roleId);
                }
            }

            if (string.IsNullOrWhiteSpace(field.DependsOn))
            {
                continue;
            }

            string target = FieldNameRules.Normalise(field.DependsOn);

            if (!ReadsMaster(field))
            {
                add($"{item.Key}.dependsOn",
                    "Only a dropdown or radio that reads a master list can depend on another field.");
                continue;
            }

            if (target == item.Name)
            {
                add($"{item.Key}.dependsOn", "A field cannot depend on itself.");
                continue;
            }

            if (!byName.TryGetValue(target, out Placed? parent))
            {
                add($"{item.Key}.dependsOn", $"'{target}' is not a field on this form.");
                continue;
            }

            if (parent.Table is not null && parent.Table != item.Table)
            {
                add($"{item.Key}.dependsOn", item.Table is null
                    ? $"'{target}' is a column of '{parent.Table}', with one answer per row. A field outside the table cannot depend on it."
                    : $"'{target}' is a column of another table.");
                continue;
            }

            if (!ReadsMaster(parent.Field))
            {
                add($"{item.Key}.dependsOn", $"'{target}' must be a dropdown or radio that reads a master list.");
                continue;
            }

            dependencies.Add(new Dependency(
                item.Key,
                item.Name,
                CodeRules.Normalise(field.MasterCode),
                target,
                CodeRules.Normalise(parent.Field.MasterCode)));
        }

        // Loops: Area depends on Sub-area depends on Area. Followed from each field,
        // bounded by the number of dependencies, so a loop always ends the walk.
        Dictionary<string, string> edges = dependencies
            .GroupBy(d => d.FieldName)
            .ToDictionary(g => g.Key, g => g.First().ParentFieldName, StringComparer.Ordinal);

        foreach (Dependency dependency in dependencies)
        {
            string cursor = dependency.ParentFieldName;

            for (int hops = 0; hops <= edges.Count; hops++)
            {
                if (cursor == dependency.FieldName)
                {
                    add($"{dependency.Key}.dependsOn", "These fields depend on each other in a loop.");
                    break;
                }

                if (!edges.TryGetValue(cursor, out string? next))
                {
                    break;
                }

                cursor = next;
            }
        }

        return (dependencies, roleIds);
    }

    private static void ValidateField(
        SaveFieldRequest field,
        string key,
        HashSet<string> seenFieldNames,
        HashSet<string> masterCodes,
        Action<string, string> add,
        bool isColumn,
        Dictionary<string, ComponentType> fieldTypes,
        HashSet<string> tableNames,
        Dictionary<string, string> columnOwner,
        Dictionary<string, IReadOnlyCollection<string>> formulaReads,
        string? owningTable = null)
    {
        string fieldName = FieldNameRules.Normalise(field.FieldName);
        string? nameError = FieldNameRules.Validate(fieldName);

        if (nameError is not null)
        {
            add($"{key}.fieldName", nameError);
        }
        else if (!seenFieldNames.Add(fieldName))
        {
            // The killer bug this prevents: two fields writing to the same key, so
            // one silently overwrites the other's answer on every submission.
            add($"{key}.fieldName", $"Field name '{fieldName}' is already used on this form.");
        }

        if (string.IsNullOrWhiteSpace(field.Label))
        {
            add($"{key}.label", "Label is required.");
        }

        if (!Enum.IsDefined(field.ComponentType))
        {
            add($"{key}.componentType", "Unknown component type.");
            return;
        }

        if (field.ColumnSpan is < 1 or > MaxColumnSpan)
        {
            add($"{key}.columnSpan", $"Width must be between 1 and {MaxColumnSpan} columns.");
        }

        // Choices: exactly one source, and it must not be empty.
        if (ComponentTypeTraits.NeedsOptions(field.ComponentType))
        {
            bool hasMaster = !string.IsNullOrWhiteSpace(field.MasterCode);
            bool hasStatic = field.StaticOptions.Count > 0;

            if (hasMaster && hasStatic)
            {
                add($"{key}.masterCode",
                    "Choose either a master list or fixed options, not both.");
            }
            else if (!hasMaster && !hasStatic)
            {
                add($"{key}.masterCode",
                    "A dropdown or radio needs a master list or at least one fixed option.");
            }

            if (hasMaster)
            {
                masterCodes.Add(CodeRules.Normalise(field.MasterCode));
            }

            if (hasStatic)
            {
                HashSet<string> seenValues = new(StringComparer.OrdinalIgnoreCase);

                foreach (LookupOptionDto option in field.StaticOptions)
                {
                    if (string.IsNullOrWhiteSpace(option.Value) || string.IsNullOrWhiteSpace(option.Label))
                    {
                        add($"{key}.staticOptions", "Every fixed option needs a value and a label.");
                        break;
                    }

                    if (!seenValues.Add(option.Value))
                    {
                        add($"{key}.staticOptions", $"Option value '{option.Value}' appears twice.");
                        break;
                    }
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(field.MasterCode) || field.StaticOptions.Count > 0)
        {
            add($"{key}.masterCode",
                $"A {field.ComponentType} does not take options.");
        }

        fieldTypes[fieldName] = field.ComponentType;

        if (field.ComponentType == ComponentType.Table)
        {
            tableNames.Add(fieldName);
        }

        if (owningTable is not null)
        {
            columnOwner[fieldName] = owningTable;
        }

        ValidateBounds(field, key, add);
        ValidateFormula(field, fieldName, key, add, formulaReads);
        ValidateTable(field, key, seenFieldNames, masterCodes, add, isColumn,
            fieldTypes, tableNames, columnOwner, formulaReads);
    }

    /// <summary>
    /// A formula must parse, and must sit on a field that can hold a number.
    ///
    /// Parsing here rather than at render time is the point: an admin finds out the
    /// bracket is missing while they are looking at the formula, not six weeks later
    /// when an operator opens the form and a field is blank.
    /// </summary>
    private static void ValidateFormula(
        SaveFieldRequest field,
        string fieldName,
        string key,
        Action<string, string> add,
        Dictionary<string, IReadOnlyCollection<string>> formulaReads)
    {
        if (string.IsNullOrWhiteSpace(field.Formula))
        {
            return;
        }

        if (!ComponentTypeTraits.IsNumeric(field.ComponentType))
        {
            add($"{key}.formula",
                $"A {field.ComponentType} cannot be calculated. Use a Number or Decimal field.");
            return;
        }

        FormulaParser.Result parsed = FormulaParser.Parse(field.Formula);

        if (!parsed.IsValid)
        {
            add($"{key}.formula", parsed.Error ?? "That formula could not be read.");
            return;
        }

        List<string> fields = [];
        List<string> tables = [];
        FormulaParser.CollectReferences(parsed.Node!, fields, tables);

        formulaReads[fieldName] = fields.Concat(tables).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Every name a formula reads must exist, and must be the right shape.
    ///
    /// Run after the whole structure is known, because a formula is allowed to read
    /// a field declared later on the form — forbidding that would make the order
    /// fields happen to sit in part of the contract.
    /// </summary>
    private static void ValidateFormulaReferences(
        Dictionary<string, ComponentType> fieldTypes,
        HashSet<string> tableNames,
        Dictionary<string, string> columnOwner,
        Dictionary<string, IReadOnlyCollection<string>> formulaReads,
        Action<string, string> add)
    {
        foreach ((string owner, IReadOnlyCollection<string> reads) in formulaReads)
        {
            foreach (string name in reads)
            {
                if (tableNames.Contains(name))
                {
                    continue;
                }

                if (!fieldTypes.TryGetValue(name, out ComponentType type))
                {
                    add($"formulas.{owner}", $"'{name}' is not a field on this form.");
                    continue;
                }

                if (!ComponentTypeTraits.IsNumeric(type) && type != ComponentType.Checkbox)
                {
                    // A checkbox reads as 1 or 0, which is genuinely useful in an
                    // if(). Anything else in a sum is a mistake worth naming.
                    add($"formulas.{owner}",
                        $"'{name}' is a {type} and cannot be used in a calculation.");
                }

                if (columnOwner.ContainsKey(name))
                {
                    // A column has one value per ROW; a formula outside the table has
                    // no way to say which. sum(table.column) is the way to mean it.
                    add($"formulas.{owner}",
                        $"'{name}' is a column of '{columnOwner[name]}'. " +
                        $"Use sum({columnOwner[name]}.{name}) or another aggregate.");
                }
            }
        }

        DependencyGraph.Result graph = DependencyGraph.Order(formulaReads);

        if (graph.HasCycle)
        {
            add("formulas", "These calculations depend on each other in a loop: " +
                string.Join(" → ", graph.Cycle) + ".");
        }
    }

    /// <summary>
    /// A rule must point at things that exist, and ask for something that makes
    /// sense on them.
    /// </summary>
    private static void ValidateRules(
        List<SaveRuleRequest> rules,
        Dictionary<string, ComponentType> fieldTypes,
        HashSet<string> sectionCodes,
        Action<string, string> add)
    {
        HashSet<string> seenCodes = new(StringComparer.OrdinalIgnoreCase);

        for (int r = 0; r < rules.Count; r++)
        {
            SaveRuleRequest rule = rules[r];
            string key = $"rules[{r}]";

            string code = CodeRules.Normalise(rule.Code);
            string? codeError = CodeRules.Validate(code);

            if (codeError is not null)
            {
                add($"{key}.code", codeError);
            }
            else if (!seenCodes.Add(code))
            {
                add($"{key}.code", $"Rule code '{code}' is used more than once.");
            }

            if (string.IsNullOrWhiteSpace(rule.Name))
            {
                add($"{key}.name", "Rule name is required.");
            }

            ValidateConditionGroup(rule.Condition, $"{key}.condition", fieldTypes, add, depth: 0);

            if (rule.Actions.Count == 0)
            {
                add($"{key}.actions", "A rule needs at least one action, or it does nothing.");
            }

            for (int a = 0; a < rule.Actions.Count; a++)
            {
                RuleActionDto action = rule.Actions[a];
                string actionKey = $"{key}.actions[{a}]";

                if (string.IsNullOrWhiteSpace(action.Target))
                {
                    add($"{actionKey}.target", "An action needs a target.");
                    continue;
                }

                if (action.Kind == RuleTargetKind.Section)
                {
                    if (!sectionCodes.Contains(CodeRules.Normalise(action.Target)))
                    {
                        add($"{actionKey}.target",
                            $"'{action.Target}' is not a section on this form.");
                    }

                    if (!RuleActions.AppliesToSection(action.Action))
                    {
                        add($"{actionKey}.action",
                            $"A section can only be shown or hidden, not {action.Action}.");
                    }

                    continue;
                }

                if (!fieldTypes.ContainsKey(action.Target))
                {
                    add($"{actionKey}.target", $"'{action.Target}' is not a field on this form.");
                }
            }
        }
    }

    private static void ValidateConditionGroup(
        ConditionGroupDto group,
        string key,
        Dictionary<string, ComponentType> fieldTypes,
        Action<string, string> add,
        int depth)
    {
        // A depth limit, because the condition arrives as JSON from a client and a
        // deeply nested tree would recurse this validator into a stack overflow
        // before it ever reached the database.
        if (depth > 10)
        {
            add(key, "This condition is nested too deeply.");
            return;
        }

        bool hasChildren = group.All.Count > 0 || group.Any.Count > 0;

        if (group.Condition is null && !hasChildren)
        {
            add(key, "A rule needs a condition, or it would always fire.");
            return;
        }

        if (group.Condition is not null)
        {
            RuleConditionDto condition = group.Condition;

            if (string.IsNullOrWhiteSpace(condition.Field))
            {
                add($"{key}.field", "A condition needs a field.");
            }
            else if (!fieldTypes.ContainsKey(condition.Field))
            {
                add($"{key}.field", $"'{condition.Field}' is not a field on this form.");
            }

            if (ConditionOperators.NeedsValue(condition.Operator) &&
                string.IsNullOrWhiteSpace(condition.Value))
            {
                add($"{key}.value", $"{condition.Operator} needs a value to compare against.");
            }

            if (ConditionOperators.NeedsValues(condition.Operator) && condition.Values.Count == 0)
            {
                add($"{key}.values", "Choose at least one value to match.");
            }
        }

        for (int i = 0; i < group.All.Count; i++)
        {
            ValidateConditionGroup(group.All[i], $"{key}.all[{i}]", fieldTypes, add, depth + 1);
        }

        for (int i = 0; i < group.Any.Count; i++)
        {
            ValidateConditionGroup(group.Any[i], $"{key}.any[{i}]", fieldTypes, add, depth + 1);
        }
    }

    /// <summary>
    /// The table rules, and the rules for a field that finds itself inside one.
    ///
    /// Note that columns share <paramref name="seenFieldNames"/> with every other
    /// field on the form. A column name is a key in the submission's row objects, and
    /// keeping the whole form's names unique is what lets a Phase 6 formula say
    /// "quantity" without also having to say which table it meant.
    /// </summary>
    private static void ValidateTable(
        SaveFieldRequest field,
        string key,
        HashSet<string> seenFieldNames,
        HashSet<string> masterCodes,
        Action<string, string> add,
        bool isColumn,
        Dictionary<string, ComponentType> fieldTypes,
        HashSet<string> tableNames,
        Dictionary<string, string> columnOwner,
        Dictionary<string, IReadOnlyCollection<string>> formulaReads)
    {
        TableConfigDto config = field.Table;

        if (field.ComponentType == ComponentType.Table)
        {
            if (isColumn)
            {
                // A grid inside a grid is a spreadsheet, and a spreadsheet is a
                // different product. Refused here rather than left to fail at render.
                add($"{key}.componentType", "A table cannot be a column of another table.");
                return;
            }

            if (field.Columns.Count == 0)
            {
                add($"{key}.columns", "A table needs at least one column.");
            }

            if (config.MinRows is < 0)
            {
                add($"{key}.table.minRows", "Minimum rows cannot be negative.");
            }

            if (config.MaxRows is < 1)
            {
                add($"{key}.table.maxRows", "Maximum rows must be at least 1.");
            }

            if (config.MinRows is int min && config.MaxRows is int max && min > max)
            {
                add($"{key}.table.minRows", "Minimum rows cannot be greater than maximum rows.");
            }

            if (!config.AllowAddRows && config.MinRows is null or 0)
            {
                // Otherwise the table renders as a permanently empty grid, and the
                // person filling the form has no way to tell it is not broken.
                add($"{key}.table.allowAddRows",
                    "A table that cannot have rows added needs a minimum row count.");
            }

            if (config.ShowTotal)
            {
                add($"{key}.table.showTotal", "A total belongs on a column, not on the table.");
            }

            for (int c = 0; c < field.Columns.Count; c++)
            {
                SaveFieldRequest column = field.Columns[c];
                string columnKey = $"{key}.columns[{c}]";

                if (!ComponentTypeTraits.CanBeTableColumn(column.ComponentType) &&
                    column.ComponentType != ComponentType.Table)
                {
                    add($"{columnKey}.componentType",
                        $"A {column.ComponentType} cannot be used as a table column.");
                }

                ValidateField(column, columnKey, seenFieldNames, masterCodes, add,
                    isColumn: true, fieldTypes, tableNames, columnOwner, formulaReads,
                    owningTable: FieldNameRules.Normalise(field.FieldName));
            }

            return;
        }

        if (field.Columns.Count > 0)
        {
            add($"{key}.columns", $"A {field.ComponentType} does not have columns.");
        }

        if (config.ShowTotal && !ComponentTypeTraits.IsNumeric(field.ComponentType))
        {
            add($"{key}.table.showTotal",
                $"A {field.ComponentType} column cannot be totalled.");
        }

        if (!isColumn && config.ShowTotal)
        {
            add($"{key}.table.showTotal", "Only a table column can be totalled.");
        }

        // Row settings on something that is not a table are a sign the client sent
        // the wrong shape — worth saying so rather than storing them and ignoring them.
        if (config.MinRows is not null || config.MaxRows is not null)
        {
            add($"{key}.table", $"Row limits do not apply to a {field.ComponentType}.");
        }
    }

    private static void ValidateBounds(SaveFieldRequest field, string key, Action<string, string> add)
    {
        FieldValidationDto validation = field.Validation;

        if (ComponentTypeTraits.IsText(field.ComponentType))
        {
            if (validation.MinLength is < 0)
            {
                add($"{key}.validation.minLength", "Minimum length cannot be negative.");
            }

            if (validation.MaxLength is < 1)
            {
                add($"{key}.validation.maxLength", "Maximum length must be at least 1.");
            }

            if (validation.MinLength is int min && validation.MaxLength is int max && min > max)
            {
                add($"{key}.validation.minLength",
                    "Minimum length cannot be greater than maximum length.");
            }
        }
        else if (validation.MinLength is not null || validation.MaxLength is not null)
        {
            add($"{key}.validation",
                $"Length limits do not apply to a {field.ComponentType}.");
        }

        if (ComponentTypeTraits.IsNumeric(field.ComponentType))
        {
            if (validation.Minimum is decimal minimum &&
                validation.Maximum is decimal maximum &&
                minimum > maximum)
            {
                add($"{key}.validation.minimum", "Minimum cannot be greater than maximum.");
            }

            if (field.ComponentType == ComponentType.Number && validation.DecimalPlaces is > 0)
            {
                add($"{key}.validation.decimalPlaces",
                    "A whole-number field cannot have decimal places. Use a Decimal field.");
            }

            if (validation.DecimalPlaces is < 0 or > 6)
            {
                add($"{key}.validation.decimalPlaces", "Decimal places must be between 0 and 6.");
            }
        }
        else if (validation.Minimum is not null || validation.Maximum is not null)
        {
            add($"{key}.validation",
                $"Minimum and maximum do not apply to a {field.ComponentType}.");
        }
    }
}
