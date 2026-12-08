using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MySetu.FormEngine.Domain.Configuration;
using MySetu.FormEngine.Domain.Rules;

namespace MySetu.FormEngine.Infrastructure.Persistence.Configurations;

/// <summary>
/// Mapping for the Phase 3 structure tables.
///
/// Note what is NOT here: filtered unique indexes. These entities have no
/// is_deleted column because they are replaced wholesale on every builder save
/// (see AuditedEntity), so a plain unique index is both correct and simpler.
/// </summary>
public sealed class FormSectionConfiguration : IEntityTypeConfiguration<FormSection>
{
    public void Configure(EntityTypeBuilder<FormSection> builder)
    {
        builder.ToTable("form_sections");

        builder.Property(x => x.Code).HasMaxLength(CodeRules.MaxLength).IsRequired();
        builder.Property(x => x.Title).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);

        builder.HasIndex(x => new { x.FormDefinitionId, x.Code }).IsUnique();
        builder.HasIndex(x => new { x.FormDefinitionId, x.DisplayOrder });

        // Deleting a form takes its structure with it. Safe because a submission
        // stores answers by field NAME, not by a foreign key to these rows.
        builder.HasOne(x => x.FormDefinition)
            .WithMany()
            .HasForeignKey(x => x.FormDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.Rows)
            .WithOne(x => x.FormSection)
            .HasForeignKey(x => x.FormSectionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class FormRowConfiguration : IEntityTypeConfiguration<FormRow>
{
    public void Configure(EntityTypeBuilder<FormRow> builder)
    {
        builder.ToTable("form_rows");

        builder.HasIndex(x => new { x.FormSectionId, x.DisplayOrder });

        builder.HasMany(x => x.Fields)
            .WithOne(x => x.FormRow)
            .HasForeignKey(x => x.FormRowId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class FormFieldConfiguration : IEntityTypeConfiguration<FormField>
{
    public void Configure(EntityTypeBuilder<FormField> builder)
    {
        builder.ToTable("form_fields");

        builder.Property(x => x.ComponentType)
            .HasConversion<string>()
            .HasMaxLength(30)
            .IsRequired();

        builder.Property(x => x.FieldName).HasMaxLength(FieldNameRules.MaxLength).IsRequired();
        builder.Property(x => x.Label).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Placeholder).HasMaxLength(200);
        builder.Property(x => x.HelpText).HasMaxLength(500);
        builder.Property(x => x.DefaultValue).HasMaxLength(500);
        builder.Property(x => x.MasterCode).HasMaxLength(CodeRules.MaxLength);

        // JSONB, not text: these are sparse per-type bags, and PostgreSQL can index
        // and query into them if a later phase ever needs to.
        builder.Property(x => x.StaticOptionsJson).HasColumnType("jsonb");
        builder.Property(x => x.ValidationJson).HasColumnType("jsonb");
        builder.Property(x => x.TableConfigJson).HasColumnType("jsonb");
        builder.Property(x => x.Formula).HasMaxLength(500);

        // Phase 10. No foreign key on the role, for the reason a workflow step has
        // none: the role service refuses to delete a role a field still uses, and
        // says which.
        builder.Property(x => x.DependsOn).HasMaxLength(FieldNameRules.MaxLength);

        // THE important constraint, and it covers table columns too: a column name
        // is a key in the submission's row objects, so a clash between a column and
        // a top-level field would be the same silent overwrite.
        builder.HasIndex(x => new { x.FormDefinitionId, x.FieldName }).IsUnique();

        builder.HasIndex(x => new { x.FormRowId, x.DisplayOrder });
        builder.HasIndex(x => new { x.ParentFieldId, x.DisplayOrder });

        builder.HasOne(x => x.FormDefinition)
            .WithMany()
            .HasForeignKey(x => x.FormDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);

        // A table's columns. Cascade, so deleting the table takes its columns with
        // it — the same replace-wholesale story as every other structure row.
        builder.HasMany(x => x.Columns)
            .WithOne(x => x.ParentField)
            .HasForeignKey(x => x.ParentFieldId)
            .OnDelete(DeleteBehavior.Cascade);

        // Exactly one parent: a row, or a table. Enforced in the DATABASE rather
        // than only in the service, because a field with both would render twice and
        // submit once, and nothing in code would notice.
        builder.ToTable(table =>
            table.HasCheckConstraint(
                "ck_form_fields_one_parent",
                "(form_row_id IS NULL) <> (parent_field_id IS NULL)"));
    }
}


/// <summary>
/// Mapping for Phase 6's rules.
///
/// Same story as the structure tables: AuditedEntity, no soft delete, replaced
/// wholesale on every save. Nothing points at a rule by id — a workflow step that
/// wants one will name its CODE, for the same reason a submission names a field.
/// </summary>
public sealed class FormRuleConfiguration : IEntityTypeConfiguration<FormRule>
{
    public void Configure(EntityTypeBuilder<FormRule> builder)
    {
        builder.ToTable("form_rules");

        builder.Property(x => x.Code).HasMaxLength(CodeRules.MaxLength).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);

        // The condition is a tree and the actions are a list. Neither is a table's
        // shape, and nothing outside the rule engine queries into them.
        builder.Property(x => x.ConditionJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ActionsJson).HasColumnType("jsonb").IsRequired();

        builder.HasIndex(x => new { x.FormDefinitionId, x.Code }).IsUnique();
        builder.HasIndex(x => new { x.FormDefinitionId, x.Priority });

        builder.HasOne(x => x.FormDefinition)
            .WithMany()
            .HasForeignKey(x => x.FormDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
