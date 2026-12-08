using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Application.Workflow.Dtos;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Rules;

namespace MySetu.FormEngine.Application.Workflow;

/// <summary>
/// Decides which steps of a route a particular submission actually has to go
/// through.
///
/// This is the whole of Phase 8's cleverness, and it is deliberately small,
/// because the interesting decision was made elsewhere: a step's condition is a
/// Phase 6 <c>ConditionGroup</c>, evaluated by the Phase 6 <c>RuleEvaluator</c>,
/// against the same answers the form's own rules saw.
///
/// Inventing a routing language instead would have meant a second condition editor,
/// a second evaluator, a second set of operators and a second set of bugs — and an
/// admin who already knows how to write "show the injury section when the incident
/// type is an injury" would have had to learn a different way to say "route to the
/// Plant Head when the risk score is above 15". They are the same sentence.
///
/// Pure, no dependencies, exercised directly by the smoke checks.
/// </summary>
public static class WorkflowPlanner
{
    /// <param name="Applies">
    /// False when the step's condition did not hold. The step is still returned —
    /// the caller records it as Skipped rather than dropping it, because "why did
    /// this not go to the Plant Head?" deserves an answer on the record.
    /// </param>
    public sealed record PlannedStep(
        Guid StepId,
        int Sequence,
        string Name,
        string? Instructions,
        ApproverKind ApproverKind,
        Guid? ApproverRoleId,
        Guid? ApproverUserId,
        int? SlaDays,
        bool AllowSelfApproval,
        bool Applies,
        string? SkipReason,
        string? ApproverFieldName = null);

    /// <param name="answers">
    /// Answers as text, keyed by field name, with the calculated values folded in —
    /// exactly what the form's own rules were evaluated against. A route that reads
    /// a total the engine worked out is reading the server's number, not the
    /// browser's.
    /// </param>
    public static IReadOnlyList<PlannedStep> Plan(
        IReadOnlyList<WorkflowStepDto> steps,
        IReadOnlyDictionary<string, string?> answers)
    {
        List<PlannedStep> planned = [];

        foreach (WorkflowStepDto step in steps.OrderBy(s => s.Sequence))
        {
            bool applies = true;
            string? skipReason = null;

            if (step.Condition is ConditionGroupDto condition && !IsEmpty(condition))
            {
                applies = RuleEvaluator.Matches(ToDomain(condition), answers);

                if (!applies)
                {
                    skipReason = $"The condition on '{step.Name}' did not hold for this submission.";
                }
            }

            planned.Add(new PlannedStep(
                step.Id,
                step.Sequence,
                step.Name,
                step.Instructions,
                step.ApproverKind,
                step.ApproverRoleId,
                step.ApproverUserId,
                step.SlaDays,
                step.AllowSelfApproval,
                applies,
                skipReason,
                step.ApproverFieldName));
        }

        return planned;
    }

    /// <summary>
    /// True when a route has nothing to do for this submission — every step was
    /// conditional and none of the conditions held.
    ///
    /// The caller needs this because the answer is not "approve it automatically".
    /// A submission that nobody has to sign stays at Submitted, the same as a form
    /// with no route at all. Auto-approving would put "Approved" against a record
    /// no human ever looked at, which is precisely the thing an auditor is hunting
    /// for.
    /// </summary>
    public static bool NothingToDo(IReadOnlyList<PlannedStep> planned)
        => planned.All(step => !step.Applies);

    private static bool IsEmpty(ConditionGroupDto group)
        => group.Condition is null && group.All.Count == 0 && group.Any.Count == 0;

    // ---- DTO to domain, so the planner stays dependency-free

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
