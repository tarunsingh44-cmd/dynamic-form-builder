using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Domain.Configuration;
using MySetu.FormEngine.Domain.Submissions;
using MySetu.FormEngine.Domain.Workflow;
using MySetu.FormEngine.Infrastructure.Identity;
using MySetu.FormEngine.Infrastructure.Persistence.Conventions;

namespace MySetu.FormEngine.Infrastructure.Persistence;

/// <summary>
/// The single DbContext for the whole engine.
///
/// Phase 1 maps identity + refresh tokens only. Later phases add configuration and
/// runtime sets to this same context; they do not get their own contexts, because
/// a submission must be able to join its form definition in one transaction.
/// </summary>
public class AppDbContext : IdentityDbContext<
    ApplicationUser,
    ApplicationRole,
    Guid,
    IdentityUserClaim<Guid>,
    IdentityUserRole<Guid>,
    IdentityUserLogin<Guid>,
    IdentityRoleClaim<Guid>,
    IdentityUserToken<Guid>>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    // Phase 2 — configuration.
    public DbSet<Module> Modules => Set<Module>();
    public DbSet<FormDefinition> FormDefinitions => Set<FormDefinition>();
    public DbSet<Master> Masters => Set<Master>();
    public DbSet<MasterItem> MasterItems => Set<MasterItem>();

    // Phase 3 — form structure. Replaced wholesale on every builder save.
    public DbSet<FormSection> FormSections => Set<FormSection>();
    public DbSet<FormRow> FormRows => Set<FormRow>();
    public DbSet<FormField> FormFields => Set<FormField>();

    // Phase 6 — conditional behaviour, stored beside the structure it spans.
    public DbSet<FormRule> FormRules => Set<FormRule>();

    // Phase 7 — runtime. Every filled-in form in the product lives in
    // form_submissions; there is no table per business module, by design.
    public DbSet<FormSubmission> FormSubmissions => Set<FormSubmission>();
    public DbSet<FormSnapshot> FormSnapshots => Set<FormSnapshot>();
    public DbSet<SubmissionAttachment> SubmissionAttachments => Set<SubmissionAttachment>();
    public DbSet<SubmissionEvent> SubmissionEvents => Set<SubmissionEvent>();
    public DbSet<SubmissionCounter> SubmissionCounters => Set<SubmissionCounter>();

    // Phase 8 — approval routes and the tasks they produce. One route per form,
    // and no table here names a business module either.
    public DbSet<WorkflowDefinition> WorkflowDefinitions => Set<WorkflowDefinition>();
    public DbSet<WorkflowStep> WorkflowSteps => Set<WorkflowStep>();
    public DbSet<ApprovalTask> ApprovalTasks => Set<ApprovalTask>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Every IEntityTypeConfiguration in this assembly. Phase 3 onwards adds its
        // mapping files to Persistence/Configurations and nothing here changes.
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Identity's default table names are renamed once, here, so they read like the
        // rest of the schema instead of AspNetUsers/AspNetRoles.
        builder.Entity<ApplicationUser>(b =>
        {
            b.ToTable("app_users");
            b.Property(x => x.FullName).HasMaxLength(150).IsRequired();
            b.Property(x => x.Department).HasMaxLength(150);
            b.Property(x => x.Designation).HasMaxLength(150);
            b.Property(x => x.EmployeeCode).HasMaxLength(50);
            b.HasIndex(x => x.EmployeeCode).IsUnique().HasFilter("employee_code IS NOT NULL");

            b.HasOne(x => x.Manager)
                .WithMany()
                .HasForeignKey(x => x.ManagerId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<ApplicationRole>(b =>
        {
            b.ToTable("app_roles");
            b.Property(x => x.Description).HasMaxLength(400);
        });

        builder.Entity<IdentityUserRole<Guid>>().ToTable("app_user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("app_user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("app_user_logins");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("app_role_claims");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("app_user_tokens");

        builder.Entity<RefreshToken>(b =>
        {
            b.ToTable("refresh_tokens");
            b.HasKey(x => x.Id);
            b.Property(x => x.Token).HasMaxLength(200).IsRequired();
            b.Property(x => x.ReplacedByToken).HasMaxLength(200);
            b.Property(x => x.CreatedByIp).HasMaxLength(64);
            b.HasIndex(x => x.Token).IsUnique();
            b.HasIndex(x => new { x.UserId, x.ExpiresAtUtc });

            b.HasOne(x => x.User)
                .WithMany(x => x.RefreshTokens)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Conventions last: they rewrite names produced by everything above.
        builder.ApplySnakeCaseNames();
        builder.ApplyUtcDateTimeConventions();
        builder.ApplySoftDeleteQueryFilters();

        // Phase 12A — last of all: adapts the PostgreSQL-flavoured bits above to SQL
        // Server when that is the provider. Does nothing on PostgreSQL.
        builder.ApplyProviderConventions(Database);
    }
}
