using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MySetu.FormEngine.Domain.Configuration;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Rules;

namespace MySetu.FormEngine.Infrastructure.Persistence.Configurations;

/// <summary>
/// Mapping for the Phase 2 configuration tables.
///
/// These are picked up by ApplyConfigurationsFromAssembly, so Phase 3's sections and
/// fields will add their own file here and nothing in AppDbContext needs touching.
/// Table and column names are left in PascalCase: the snake_case convention rewrites
/// them afterwards.
/// </summary>
public sealed class ModuleConfiguration : IEntityTypeConfiguration<Module>
{
    public void Configure(EntityTypeBuilder<Module> builder)
    {
        builder.ToTable("modules");

        builder.Property(x => x.Code).HasMaxLength(CodeRules.MaxLength).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Icon).HasMaxLength(60);

        // Unique among live rows only: a soft-deleted module must not block an admin
        // from recreating the same code.
        builder.HasIndex(x => x.Code)
            .IsUnique()
            .HasFilter("is_deleted = false");

        builder.HasIndex(x => new { x.IsActive, x.DisplayOrder });

        builder.HasMany(x => x.Forms)
            .WithOne(x => x.Module)
            .HasForeignKey(x => x.ModuleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FormDefinitionConfiguration : IEntityTypeConfiguration<FormDefinition>
{
    public void Configure(EntityTypeBuilder<FormDefinition> builder)
    {
        builder.ToTable("form_definitions");

        builder.Property(x => x.Code).HasMaxLength(CodeRules.MaxLength).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Instructions).HasMaxLength(2000);

        // Stored as text: configuration tables get read by people. The database
        // default matters too — a row inserted by a seed script that omits status
        // must still land on Draft rather than an empty string.
        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(FormStatus.Draft)
            .IsRequired();

        builder.HasIndex(x => new { x.ModuleId, x.Code })
            .IsUnique()
            .HasFilter("is_deleted = false");

        builder.HasIndex(x => new { x.Status, x.IsActive });
    }
}

public sealed class MasterConfiguration : IEntityTypeConfiguration<Master>
{
    public void Configure(EntityTypeBuilder<Master> builder)
    {
        builder.ToTable("masters");

        builder.Property(x => x.Code).HasMaxLength(CodeRules.MaxLength).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);

        builder.HasIndex(x => x.Code)
            .IsUnique()
            .HasFilter("is_deleted = false");

        builder.HasMany(x => x.Items)
            .WithOne(x => x.Master)
            .HasForeignKey(x => x.MasterId)
            .OnDelete(DeleteBehavior.Cascade);

        // Phase 10 — Sub-area hangs off Area. Restrict: a list other lists depend on
        // cannot disappear from under them. (Deletes are logical, so the service
        // checks this first and says why; the key is the backstop.)
        builder.HasOne<Master>()
            .WithMany()
            .HasForeignKey(x => x.ParentMasterId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class MasterItemConfiguration : IEntityTypeConfiguration<MasterItem>
{
    public void Configure(EntityTypeBuilder<MasterItem> builder)
    {
        builder.ToTable("master_items");

        builder.Property(x => x.Code).HasMaxLength(CodeRules.MaxLength).IsRequired();
        builder.Property(x => x.Label).HasMaxLength(200).IsRequired();

        builder.HasIndex(x => new { x.MasterId, x.Code })
            .IsUnique()
            .HasFilter("is_deleted = false");

        // The lookup endpoint reads exactly this: one master, active rows, in order.
        builder.HasIndex(x => new { x.MasterId, x.IsActive, x.DisplayOrder });

        // Phase 10 — the Area this Sub-area belongs to.
        builder.HasOne<MasterItem>()
            .WithMany()
            .HasForeignKey(x => x.ParentItemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
