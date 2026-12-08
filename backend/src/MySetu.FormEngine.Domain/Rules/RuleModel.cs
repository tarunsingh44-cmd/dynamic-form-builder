namespace MySetu.FormEngine.Domain.Rules;

/// <summary>
/// What a condition compares. Stored as text for the same reason every other enum
/// in this engine is: a configuration table gets read by people.
/// </summary>
public enum ConditionOperator
{
    Equals,
    NotEquals,
    GreaterThan,
    GreaterOrEqual,
    LessThan,
    LessOrEqual,
    Contains,
    StartsWith,
    IsEmpty,
    IsNotEmpty,
    IsOneOf
}

/// <summary>What a rule does when its condition is true.</summary>
public enum RuleAction
{
    Show,
    Hide,
    Require,
    Optional,

    /// <summary>Make read-only.</summary>
    Lock,

    /// <summary>Make editable again.</summary>
    Unlock
}

/// <summary>A rule targets a single field, or a whole section by its code.</summary>
public enum RuleTargetKind
{
    Field,
    Section
}

/// <summary>
/// One comparison: "hasAccident equals YES".
///
/// Values are held as strings because that is what a form answer is at the edge —
/// a dropdown stores a code, a checkbox stores true/false, a number arrives as
/// text. The comparison decides how to read it, which keeps one shape in the
/// database instead of a typed column per operator.
/// </summary>
public sealed class RuleCondition
{
    public string Field { get; set; } = string.Empty;

    public ConditionOperator Operator { get; set; }

    public string? Value { get; set; }

    /// <summary>For IsOneOf. Ignored by every other operator.</summary>
    public List<string> Values { get; set; } = [];
}

/// <summary>
/// A condition tree. Exactly one of All, Any or Condition is set at each node.
///
/// A tree rather than a flat list because "accident AND (severity is high OR days
/// lost &gt; 3)" is a real requirement, and flattening it would mean an admin
/// writing three rules that have to stay in step by hand.
/// </summary>
public sealed class ConditionGroup
{
    public RuleCondition? Condition { get; set; }

    public List<ConditionGroup> All { get; set; } = [];

    public List<ConditionGroup> Any { get; set; } = [];

    public bool IsLeaf => Condition is not null;

    public bool IsEmpty => Condition is null && All.Count == 0 && Any.Count == 0;
}

/// <summary>
/// One thing a rule does. A rule holds several, because "if there was an accident"
/// usually means showing a section AND requiring four of its fields — one rule with
/// five actions, not five rules that must all be edited together.
/// </summary>
public sealed class RuleActionItem
{
    public RuleTargetKind Kind { get; set; }

    /// <summary>A field name, or a section code.</summary>
    public string Target { get; set; } = string.Empty;

    public RuleAction Action { get; set; }
}

/// <summary>
/// The default state a rule's targets return to when its condition is false.
///
/// Every action has an opposite, and applying the opposite is what makes rules
/// order-independent: the engine resets every target to its designed state first,
/// then applies the rules that fire. Without that, turning a condition off would
/// leave the last thing that happened to the field in place.
/// </summary>
public static class RuleActions
{
    public static RuleAction Opposite(RuleAction action) => action switch
    {
        RuleAction.Show => RuleAction.Hide,
        RuleAction.Hide => RuleAction.Show,
        RuleAction.Require => RuleAction.Optional,
        RuleAction.Optional => RuleAction.Require,
        RuleAction.Lock => RuleAction.Unlock,
        RuleAction.Unlock => RuleAction.Lock,
        _ => action
    };

    /// <summary>Only these two make sense on a whole section.</summary>
    public static bool AppliesToSection(RuleAction action)
        => action is RuleAction.Show or RuleAction.Hide;
}

/// <summary>Which operators need a value, and which read a list instead.</summary>
public static class ConditionOperators
{
    public static bool NeedsValue(ConditionOperator op)
        => op is not (ConditionOperator.IsEmpty or ConditionOperator.IsNotEmpty
            or ConditionOperator.IsOneOf);

    public static bool NeedsValues(ConditionOperator op) => op is ConditionOperator.IsOneOf;

    /// <summary>
    /// Operators that only mean something against a number. Comparing text with
    /// &gt; is a mistake worth catching at save time rather than silently answering
    /// false forever.
    /// </summary>
    public static bool IsNumeric(ConditionOperator op)
        => op is ConditionOperator.GreaterThan or ConditionOperator.GreaterOrEqual
            or ConditionOperator.LessThan or ConditionOperator.LessOrEqual;
}
