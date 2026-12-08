using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MySetu.FormEngine.Domain.Submissions;

namespace MySetu.FormEngine.Infrastructure.Persistence.Configurations;

/// <summary>
/// Mapping for the Phase 7 runtime tables.
///
/// The interesting decisions are all about the indexes. A configuration table is
/// read a few hundred times a day; a submissions table is read on every screen, by
/// every user, filtered four different ways, and it is the table that grows without
/// limit. Getting the indexes wrong here is the difference between a plant with two
/// years of history and a plant with a support ticket.
/// </summary>
public sealed class FormSubmissionConfiguration : IEntityTypeConfiguration<FormSubmission>
{
    public void Configure(EntityTypeBuilder<FormSubmission> builder)
    {
        builder.ToTable("form_submissions");

        // Nullable: a draft has no number yet. PostgreSQL treats NULLs as distinct
        // in a unique index, so any number of drafts coexist under the same index.
        builder.Property(x => x.ReferenceNumber).HasMaxLength(80);
        builder.Property(x => x.Title).HasMaxLength(200);
        builder.Property(x => x.Comment).HasMaxLength(2000);

        // Text, not an integer. A DBA reading this table during a migration sees
        // 'Submitted'; the same reason every other enum in the engine is text.
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(30).IsRequired();

        // The answers. jsonb rather than json: jsonb is parsed once on write, is
        // indexable, and compares by value — json is a string that happens to look
        // like data.
        builder.Property(x => x.AnswersJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.CalculatedJson).HasColumnType("jsonb").IsRequired();

        // Unique across the whole table, and filtered on is_deleted so a soft-deleted
        // draft does not hold its number hostage forever.
        builder.HasIndex(x => x.ReferenceNumber)
            .IsUnique()
            .HasFilter("is_deleted = false")
            .HasDatabaseName("ix_form_submissions_reference_number");

        // The three lists the product actually shows, in the order they filter:
        //   "my submissions"            -> submitted_by, then newest first
        //   "everything in this module" -> module_id, status, newest first
        //   "everything on this form"   -> form_id, status, newest first
        // Composite rather than single-column, because PostgreSQL can use the
        // leading columns of a composite index but cannot combine three separate
        // ones as cheaply.
        builder.HasIndex(x => new { x.SubmittedBy, x.CreatedAtUtc })
            .HasDatabaseName("ix_form_submissions_submitted_by");

        builder.HasIndex(x => new { x.ModuleId, x.Status, x.CreatedAtUtc })
            .HasDatabaseName("ix_form_submissions_module_status");

        builder.HasIndex(x => new { x.FormId, x.Status, x.CreatedAtUtc })
            .HasDatabaseName("ix_form_submissions_form_status");

        // Restrict, not Cascade. Deleting a form that has submissions must fail
        // loudly rather than quietly taking two years of incident reports with it.
        // The configuration layer soft-deletes forms anyway, so this never fires in
        // normal use — it is here for the day someone runs a DELETE by hand.
        builder.HasOne<Domain.Configuration.FormDefinition>()
            .WithMany()
            .HasForeignKey(x => x.FormId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Domain.Configuration.Module>()
            .WithMany()
            .HasForeignKey(x => x.ModuleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<FormSnapshot>()
            .WithMany()
            .HasForeignKey(x => x.SnapshotId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(x => x.Attachments)
            .WithOne()
            .HasForeignKey(x => x.SubmissionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.Events)
            .WithOne()
            .HasForeignKey(x => x.SubmissionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class FormSnapshotConfiguration : IEntityTypeConfiguration<FormSnapshot>
{
    public void Configure(EntityTypeBuilder<FormSnapshot> builder)
    {
        builder.ToTable("form_snapshots");

        builder.Property(x => x.StructureHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.FormCode).HasMaxLength(50).IsRequired();
        builder.Property(x => x.FormName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.ContractJson).HasColumnType("jsonb").IsRequired();

        // The de-duplication itself. One row per distinct structure per form, so a
        // thousand submissions against an unchanged form share one snapshot and a
        // snapshot only appears when someone actually edits the form.
        builder.HasIndex(x => new { x.FormId, x.StructureHash })
            .IsUnique()
            .HasDatabaseName("ix_form_snapshots_form_hash");

        builder.HasOne<Domain.Configuration.FormDefinition>()
            .WithMany()
            .HasForeignKey(x => x.FormId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SubmissionAttachmentConfiguration : IEntityTypeConfiguration<SubmissionAttachment>
{
    public void Configure(EntityTypeBuilder<SubmissionAttachment> builder)
    {
        builder.ToTable("submission_attachments");

        builder.Property(x => x.FileName).HasMaxLength(260).IsRequired();
        builder.Property(x => x.StorageKey).HasMaxLength(200).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(150).IsRequired();
        builder.Property(x => x.ContentHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.FieldName).HasMaxLength(64);

        builder.HasIndex(x => x.SubmissionId);

        // Finding the row that owns a file, from the file. Needed by any future
        // orphan sweep: bytes in the store with no row pointing at them.
        builder.HasIndex(x => x.StorageKey)
            .IsUnique()
            .HasDatabaseName("ix_submission_attachments_storage_key");
    }
}

public sealed class SubmissionEventConfiguration : IEntityTypeConfiguration<SubmissionEvent>
{
    public void Configure(EntityTypeBuilder<SubmissionEvent> builder)
    {
        builder.ToTable("submission_events");

        builder.Property(x => x.EventType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.ActorName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Detail).HasMaxLength(2000);

        // One timeline per submission, oldest first. That is the only way this
        // table is ever read.
        builder.HasIndex(x => new { x.SubmissionId, x.OccurredAtUtc })
            .HasDatabaseName("ix_submission_events_submission");
    }
}

public sealed class SubmissionCounterConfiguration : IEntityTypeConfiguration<SubmissionCounter>
{
    public void Configure(EntityTypeBuilder<SubmissionCounter> builder)
    {
        builder.ToTable("submission_counters");

        // Composite key: the pair IS the identity. This is what the atomic
        // INSERT ... ON CONFLICT in the service conflicts on.
        builder.HasKey(x => new { x.FormId, x.Year });

        builder.Property(x => x.LastValue).IsRequired();
    }
}
