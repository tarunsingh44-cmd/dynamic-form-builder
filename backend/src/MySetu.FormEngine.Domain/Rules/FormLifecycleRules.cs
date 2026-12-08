using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Domain.Rules;

/// <summary>
/// What may be done to a form definition in each state. Kept as pure functions so
/// the same answers are used by the service, by the API, and (from Phase 4) by the
/// builder's toolbar — instead of three places each guessing.
/// </summary>
public static class FormLifecycleRules
{
    /// <summary>
    /// Draft and Published are the only states, and the transition is reversible:
    /// an admin who published early can pull the form back to Draft to fix it.
    /// Re-issuing the same transition is refused rather than treated as a no-op, so
    /// a double-clicked Publish button cannot silently re-stamp the publish audit.
    /// </summary>
    public static bool CanTransition(FormStatus from, FormStatus to) => (from, to) switch
    {
        (FormStatus.Draft, FormStatus.Published) => true,
        (FormStatus.Published, FormStatus.Draft) => true,
        _ => false
    };

    public static string? DescribeTransitionFailure(FormStatus from, FormStatus to)
        => CanTransition(from, to)
            ? null
            : from == to
                ? $"The form is already {from}."
                : $"A form cannot move from {from} to {to}.";

    /// <summary>
    /// Structure (sections, fields, table columns, rules) is frozen once published.
    /// Phase 3 onwards calls this before accepting a definition edit; without it, a
    /// field could be removed from under submissions that are mid-approval.
    /// </summary>
    public static bool CanEditStructure(FormStatus status) => status == FormStatus.Draft;

    /// <summary>
    /// Naming and descriptions stay editable in both states: correcting a typo in a
    /// label is not a structural change and should not require unpublishing.
    /// </summary>
    public static bool CanEditDescriptiveFields(FormStatus status) => true;

    /// <summary>
    /// Only a published, active form may be filled in. Phase 7 enforces the same
    /// answer server-side when a submission is created.
    /// </summary>
    public static bool CanAcceptSubmissions(FormStatus status, bool isActive)
        => status == FormStatus.Published && isActive;
}
