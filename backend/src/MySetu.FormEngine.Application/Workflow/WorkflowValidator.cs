using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Application.Workflow.Dtos;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Rules;

namespace MySetu.FormEngine.Application.Workflow;

/// <summary>
/// Checks a whole route before anything touches the database.
///
/// Everything it refuses is something that would otherwise fail at the worst
/// possible moment — when somebody has just filed an incident report and the engine
/// has to decide who signs it. A route that cannot be executed is worse than no
/// route, because the submission is stuck in a state nobody is looking at.
///
/// Errors are keyed by path (<c>steps[1].approverRoleId</c>) so the builder can put
/// the message on the step that is wrong, exactly like the form builder does.
///
/// Pure, no dependencies, exercised directly by the smoke checks.
/// </summary>
public static class WorkflowValidator
{
    public const int MaxSteps = 20;

    public sealed record Outcome(IReadOnlyDictionary<string, string[]> Errors)
    {
        public bool IsValid => Errors.Count == 0;
    }

    /// <param name="form">
    /// The form this route belongs to. Needed because a step's condition refers to
    /// FIELD NAMES, and a condition pointing at a field that does not exist is a
    /// step that will silently never apply.
    /// </param>
    public static Outcome Validate(SaveWorkflowStepsRequest request, FormDefinitionContractDto form)
    {
        Dictionary<string, List<string>> errors = [];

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

        if (request.Steps.Count == 0)
        {
            Add("steps", "A workflow needs at least one step. Delete the workflow instead if the form needs no approval.");
        }

        if (request.Steps.Count > MaxSteps)
        {
            Add("steps", $"A workflow can have at most {MaxSteps} steps.");
        }

        // Every field name on the form, table columns included — what a condition
        // may legally refer to.
        HashSet<string> fieldNames = new(
            FormEvaluator.Flatten(form).Select(field => field.FieldName),
            StringComparer.Ordinal);

        // Phase 10 — the User fields OUTSIDE tables: what a "person chosen in a field"
        // step may route to. A column has one answer per row, so it cannot say who.
        HashSet<string> userFields = new(
            form.Sections
                .SelectMany(section => section.Rows)
                .SelectMany(row => row.Fields)
                .Where(field => field.ComponentType == ComponentType.User)
                .Select(field => field.FieldName),
            StringComparer.Ordinal);

        HashSet<int> seenSequences = [];

        for (int i = 0; i < request.Steps.Count; i++)
        {
            SaveWorkflowStepRequest step = request.Steps[i];
            string key = $"steps[{i}]";

            if (string.IsNullOrWhiteSpace(step.Name))
            {
                Add($"{key}.name", "Step name is required.");
            }

            if (step.Sequence < 1)
            {
                Add($"{key}.sequence", "Step order must be 1 or more.");
            }
            else if (!seenSequences.Add(step.Sequence))
            {
                // Phase 8 runs steps strictly one after another, so two steps at the
                // same position have no defined order. Refused now rather than
                // resolved arbitrarily — when parallel steps arrive, THIS is the
                // check that gets relaxed, deliberately, rather than a behaviour
                // somebody was already depending on by accident.
                Add($"{key}.sequence",
                    $"Two steps are both at position {step.Sequence}. Steps run one after another.");
            }

            if (!Enum.IsDefined(step.ApproverKind))
            {
                Add($"{key}.approverKind", "Unknown approver type.");
                continue;
            }

            switch (step.ApproverKind)
            {
                case ApproverKind.Role when step.ApproverRoleId is null:
                    Add($"{key}.approverRoleId", "Choose the role that approves this step.");
                    break;

                case ApproverKind.Role when step.ApproverUserId is not null:
                    Add($"{key}.approverUserId",
                        "This step approves by role, so it cannot also name a person.");
                    break;

                case ApproverKind.User when step.ApproverUserId is null:
                    Add($"{key}.approverUserId", "Choose the person who approves this step.");
                    break;

                case ApproverKind.User when step.ApproverRoleId is not null:
                    Add($"{key}.approverRoleId",
                        "This step approves by person, so it cannot also name a role.");
                    break;

                case ApproverKind.ReportingManager
                    when step.ApproverRoleId is not null || step.ApproverUserId is not null:
                    Add($"{key}.approverKind",
                        "A reporting-manager step works out its approver from the submitter, so it takes neither a role nor a person.");
                    break;

                case ApproverKind.FieldUser when string.IsNullOrWhiteSpace(step.ApproverFieldName):
                    Add($"{key}.approverFieldName", "Choose the field that names the approver.");
                    break;

                case ApproverKind.FieldUser when !userFields.Contains(step.ApproverFieldName!.Trim()):
                    Add($"{key}.approverFieldName", userFields.Count == 0
                        ? "This form has no person field outside a table. Add one in the form builder first."
                        : $"'{step.ApproverFieldName}' is not a person field on this form.");
                    break;

                case ApproverKind.FieldUser
                    when step.ApproverRoleId is not null || step.ApproverUserId is not null:
                    Add($"{key}.approverKind",
                        "This step approves by the person chosen on the form, so it takes neither a role nor a person.");
                    break;
            }

            if (step.ApproverKind != ApproverKind.FieldUser && !string.IsNullOrWhiteSpace(step.ApproverFieldName))
            {
                Add($"{key}.approverFieldName", "Only a 'person chosen on the form' step names a field.");
            }

            if (step.SlaDays is int sla && sla is < 1 or > 365)
            {
                Add($"{key}.slaDays", "The time allowed must be between 1 and 365 working days.");
            }

            if (step.Condition is not null)
            {
                ValidateCondition(step.Condition, $"{key}.condition", fieldNames, Add, depth: 0);
            }
        }

        Dictionary<string, string[]> frozen = errors.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToArray(),
            StringComparer.Ordinal);

        return new Outcome(frozen);
    }

    /// <summary>
    /// The same walk the form's rule validator makes, including the depth limit —
    /// a condition arrives as JSON from a client, and a deeply nested tree would
    /// recurse this into a stack overflow before it ever reached the database.
    /// </summary>
    private static void ValidateCondition(
        ConditionGroupDto group,
        string key,
        IReadOnlySet<string> fieldNames,
        Action<string, string> add,
        int depth)
    {
        if (depth > 10)
        {
            add(key, "This condition is nested too deeply.");
            return;
        }

        bool hasChildren = group.All.Count > 0 || group.Any.Count > 0;

        if (group.Condition is null && !hasChildren)
        {
            // An empty condition on a step is not an error — it means "always" — so
            // the caller passes null for that. Reaching here means a half-written
            // condition, which would silently mean "always" and route things
            // nobody intended to route.
            add(key, "This condition is incomplete. Finish it, or remove it to make the step always apply.");
            return;
        }

        if (group.Condition is RuleConditionDto condition)
        {
            if (string.IsNullOrWhiteSpace(condition.Field))
            {
                add($"{key}.field", "A condition needs a field.");
            }
            else if (!fieldNames.Contains(condition.Field))
            {
                add($"{key}.field",
                    $"'{condition.Field}' is not a field on this form, so this step would never apply.");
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
            ValidateCondition(group.All[i], $"{key}.all[{i}]", fieldNames, add, depth + 1);
        }

        for (int i = 0; i < group.Any.Count; i++)
        {
            ValidateCondition(group.Any[i], $"{key}.any[{i}]", fieldNames, add, depth + 1);
        }
    }
}
