using System.Globalization;

namespace MySetu.FormEngine.Domain.Rules;

/// <summary>
/// Decides whether a condition is true, given a set of answers.
///
/// Dependency-free and mirrored in TypeScript. Every comparison rule below is a
/// place the two could drift, so each is stated rather than left to the language's
/// defaults.
/// </summary>
public static class RuleEvaluator
{
    /// <summary>
    /// An empty group is TRUE.
    ///
    /// That reads backwards until you think about what it means in practice: a rule
    /// whose condition an admin has not finished writing should not start hiding
    /// half the form. "No conditions" means "nothing stops this", and the validator
    /// refuses an empty condition at save time anyway — this is the runtime being
    /// harmless rather than the runtime being clever.
    /// </summary>
    public static bool Matches(ConditionGroup group, IReadOnlyDictionary<string, string?> answers)
    {
        if (group.IsEmpty)
        {
            return true;
        }

        if (group.Condition is not null)
        {
            return Matches(group.Condition, answers);
        }

        if (group.All.Count > 0 && !group.All.All(child => Matches(child, answers)))
        {
            return false;
        }

        if (group.Any.Count > 0 && !group.Any.Any(child => Matches(child, answers)))
        {
            return false;
        }

        return true;
    }

    public static bool Matches(RuleCondition condition, IReadOnlyDictionary<string, string?> answers)
    {
        answers.TryGetValue(condition.Field, out string? raw);

        string value = raw ?? string.Empty;

        switch (condition.Operator)
        {
            case ConditionOperator.IsEmpty:
                return string.IsNullOrWhiteSpace(value);

            case ConditionOperator.IsNotEmpty:
                return !string.IsNullOrWhiteSpace(value);

            case ConditionOperator.IsOneOf:
                return condition.Values.Any(candidate => Same(candidate, value));

            case ConditionOperator.Equals:
                return Same(condition.Value, value);

            case ConditionOperator.NotEquals:
                return !Same(condition.Value, value);

            case ConditionOperator.Contains:
                return !string.IsNullOrEmpty(condition.Value) &&
                       value.Contains(condition.Value, StringComparison.OrdinalIgnoreCase);

            case ConditionOperator.StartsWith:
                return !string.IsNullOrEmpty(condition.Value) &&
                       value.StartsWith(condition.Value, StringComparison.OrdinalIgnoreCase);

            default:
                return CompareNumbers(condition, value);
        }
    }

    /// <summary>
    /// Case-insensitive, and true/false compare as booleans.
    ///
    /// A checkbox answer arrives as "true" from one path and "True" from another;
    /// an admin types "YES" in the builder against a stored "yes". Being strict here
    /// would produce rules that work in the preview and not in production.
    /// </summary>
    private static bool Same(string? expected, string actual)
    {
        string left = (expected ?? string.Empty).Trim();
        string right = actual.Trim();

        if (bool.TryParse(left, out bool leftBool) && bool.TryParse(right, out bool rightBool))
        {
            return leftBool == rightBool;
        }

        // Numbers compare numerically, so 5 matches 5.0 rather than only "5".
        if (TryNumber(left, out decimal leftNumber) && TryNumber(right, out decimal rightNumber))
        {
            return leftNumber == rightNumber;
        }

        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A comparison against something that is not a number is FALSE, never an error.
    ///
    /// The alternative is a rule that throws while someone is halfway through typing
    /// a number, which would take the form down over a keystroke.
    /// </summary>
    private static bool CompareNumbers(RuleCondition condition, string actual)
    {
        if (!TryNumber(actual, out decimal left) ||
            !TryNumber(condition.Value, out decimal right))
        {
            return false;
        }

        return condition.Operator switch
        {
            ConditionOperator.GreaterThan => left > right,
            ConditionOperator.GreaterOrEqual => left >= right,
            ConditionOperator.LessThan => left < right,
            ConditionOperator.LessOrEqual => left <= right,
            _ => false
        };
    }

    private static bool TryNumber(string? text, out decimal value)
        => decimal.TryParse(
            (text ?? string.Empty).Trim(),
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out value);
}
