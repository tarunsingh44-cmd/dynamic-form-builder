using MySetu.FormEngine.Domain.Common;

namespace MySetu.FormEngine.Domain.Configuration;

/// <summary>
/// One conditional behaviour on a form: when this is true, do these things.
///
/// A row of its own rather than a property on the field it affects, because one
/// condition usually drives several targets. "If there was an accident" means show
/// a section AND require four fields inside it — one rule with five actions, not
/// five rules that have to be kept in step by hand and that each restate the same
/// condition.
///
/// The condition and the actions are JSONB. They are a tree and a list, neither of
/// which is a table's shape, and nothing outside the rule engine ever queries into
/// them.
/// </summary>
public class FormRule : AuditedEntity
{
    public Guid FormDefinitionId { get; set; }

    /// <summary>Stable key, unique within the form. Phase 8's workflow may target it.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>What an admin calls it: "Show accident details".</summary>
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>
    /// Rules are applied in this order. It matters only when two rules disagree
    /// about the same target — the later one wins, which is the same answer a
    /// stylesheet gives and the one admins expect.
    /// </summary>
    public int Priority { get; set; }

    /// <summary>
    /// A rule can be switched off without deleting it, which is what an admin
    /// actually wants while working out why a field will not appear.
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>The ConditionGroup tree, serialised.</summary>
    public string ConditionJson { get; set; } = "{}";

    /// <summary>The list of RuleActionItem, serialised.</summary>
    public string ActionsJson { get; set; } = "[]";

    public FormDefinition? FormDefinition { get; set; }
}
