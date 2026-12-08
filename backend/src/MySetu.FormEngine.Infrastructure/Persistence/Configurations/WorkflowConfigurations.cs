using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MySetu.FormEngine.Domain.Rules;
using MySetu.FormEngine.Domain.Workflow;

namespace MySetu.FormEngine.Infrastructure.Persistence.Configurations;

/// <summary>
/// Mapping for the Phase 8 tables.
///
/// The configuration side is small and rarely read. The runtime side —
/// approval_tasks — is the opposite: it is read on every inbox refresh by every
/// approver, and it grows for ever. Its indexes are the ones worth arguing about.
/// </summary>
public sealed class WorkflowDefinitionConfiguration : IEntityTypeConfiguration<WorkflowDefinition>
{
    public void Configure(EntityTypeBuilder<WorkflowDefinition> builder)
    {
        builder.ToTable("workflow_definitions");

        builder.Property(x => x.Code).HasMaxLength(CodeRules.MaxLength).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(x => x.Code)
            .IsUnique()
            .HasFilter("is_deleted = false")
            .HasDatabaseName("ix_workflow_definitions_code");

        // One route per form, enforced by the database rather than by a check in a
        // service that somebody will later call from a second place. Filtered so a
        // deleted route does not block configuring a new one.
        builder.HasIndex(x => x.FormId)
            .IsUnique()
            .HasFilter("is_deleted = false")
            .HasDatabaseName("ix_workflow_definitions_form");

        // Restrict, not Cascade. Deleting a form that has a route should fail
        // loudly; the configuration layer soft-deletes forms anyway.
        builder.HasOne<Domain.Configuration.FormDefinition>()
            .WithMany()
            .HasForeignKey(x => x.FormId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(x => x.Steps)
            .WithOne(x => x.WorkflowDefinition)
            .HasForeignKey(x => x.WorkflowDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class WorkflowStepConfiguration : IEntityTypeConfiguration<WorkflowStep>
{
    public void Configure(EntityTypeBuilder<WorkflowStep> builder)
    {
        builder.ToTable("workflow_steps");

        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Instructions).HasMaxLength(1000);
        builder.Property(x => x.ApproverKind).HasConversion<string>().HasMaxLength(30).IsRequired();

        // The same shape a form rule stores its condition in, because it IS one.
        builder.Property(x => x.ConditionJson).HasColumnType("jsonb");

        // Phase 10 — the User field whose answer is the approver.
        builder.Property(x => x.ApproverFieldName).HasMaxLength(FieldNameRules.MaxLength);

        // Unique among the LIVE steps only (Phase 9). A retired step keeps the
        // position it had, and the replacement step at that position must still
        // be allowed to exist beside it.
        builder.HasIndex(x => new { x.WorkflowDefinitionId, x.Sequence })
            .IsUnique()
            .HasFilter("is_retired = false")
            .HasDatabaseName("ix_workflow_steps_sequence");

        // No FK to roles or users. A step points at them by id, but a role being
        // renamed or a person leaving must not cascade into deleting an approval
        // route — the admin needs to see the broken step and fix it, which is what
        // the builder shows them.
    }
}

public sealed class ApprovalTaskConfiguration : IEntityTypeConfiguration<ApprovalTask>
{
    public void Configure(EntityTypeBuilder<ApprovalTask> builder)
    {
        builder.ToTable("approval_tasks");

        builder.Property(x => x.StepName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.ApproverKind).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.Decision).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.DecidedByName).HasMaxLength(150);
        builder.Property(x => x.Comment).HasMaxLength(2000);
        builder.Property(x => x.SkipReason).HasMaxLength(500);

        // THE index. An inbox asks "what is Pending for me", and it asks it on
        // every page load for every approver. Status leads because it is the most
        // selective column by far: in a year of history, Pending is a handful of
        // rows out of tens of thousands.
        builder.HasIndex(x => new { x.Status, x.AssignedToUserId })
            .HasDatabaseName("ix_approval_tasks_inbox_user");

        // The same question for a role step, where there is no assignee.
        builder.HasIndex(x => new { x.Status, x.ApproverRoleId })
            .HasDatabaseName("ix_approval_tasks_inbox_role");

        // The timeline on one submission: every round, in order.
        builder.HasIndex(x => new { x.SubmissionId, x.Round, x.Sequence })
            .HasDatabaseName("ix_approval_tasks_submission");

        builder.HasOne<Domain.Submissions.FormSubmission>()
            .WithMany()
            .HasForeignKey(x => x.SubmissionId)
            .OnDelete(DeleteBehavior.Cascade);

        // Restrict on the step: a route that has been used cannot be deleted out
        // from under the approvals it produced. Publishing already freezes the
        // steps, so this only fires on a hand-run DELETE.
        builder.HasOne<WorkflowStep>()
            .WithMany()
            .HasForeignKey(x => x.WorkflowStepId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<WorkflowDefinition>()
            .WithMany()
            .HasForeignKey(x => x.WorkflowDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
