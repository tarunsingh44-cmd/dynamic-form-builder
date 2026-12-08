namespace MySetu.FormEngine.Application.Security;

/// <summary>
/// The engine's built-in roles. These are the only role names the *engine* itself
/// knows about — builder/admin capability. Business roles used by workflow steps
/// (Safety Officer, Plant Head, HOD ...) are rows in the roles table created by the
/// admin at runtime, never constants in code.
/// </summary>
public static class AppRoles
{
    /// <summary>Configures modules, forms, masters, workflows. The builder audience.</summary>
    public const string Administrator = "Administrator";

    /// <summary>Fills and submits dynamic forms. Default role for every user.</summary>
    public const string Employee = "Employee";

    /// <summary>Seeded so the reference workflows are runnable out of the box.</summary>
    public const string Manager = "Manager";

    /// <summary>Seeded so the reference workflows are runnable out of the box.</summary>
    public const string SafetyOfficer = "Safety Officer";

    public static readonly string[] Seeded =
    [
        Administrator,
        Employee,
        Manager,
        SafetyOfficer
    ];
}

/// <summary>
/// Fine-grained permissions, issued as "perm" claims on the JWT and enforced by
/// policies on the server. Controllers reference these constants, never role names,
/// so an admin can re-map permissions to roles without a redeploy.
/// </summary>
public static class Permissions
{
    public const string ClaimType = "perm";

    // Configuration (builder) surface
    public const string ModuleRead = "module.read";
    public const string ModuleWrite = "module.write";
    public const string FormRead = "form.read";
    public const string FormWrite = "form.write";
    public const string FormPublish = "form.publish";
    public const string MasterRead = "master.read";
    public const string MasterWrite = "master.write";
    public const string WorkflowRead = "workflow.read";
    public const string WorkflowWrite = "workflow.write";

    // Runtime surface
    public const string SubmissionCreate = "submission.create";
    public const string SubmissionReadOwn = "submission.read.own";
    public const string SubmissionReadAll = "submission.read.all";
    public const string SubmissionApprove = "submission.approve";

    /// <summary>
    /// Phase 10 — decide ANY pending step, not only the ones that fall to you. An
    /// override for administrators; recorded as one on the task and in the history.
    /// Never lets anybody decide their own submission.
    /// </summary>
    public const string SubmissionApproveAny = "submission.approve.any";

    // Administration
    public const string UserRead = "user.read";
    public const string UserWrite = "user.write";

    /// <summary>Phase 12C — see which database the engine runs on and its migrations.</summary>
    public const string SystemDatabaseRead = "system.database.read";

    /// <summary>Phase 12C — apply pending migrations and change the database connection.</summary>
    public const string SystemDatabaseManage = "system.database.manage";

    public static readonly string[] All =
    [
        ModuleRead, ModuleWrite,
        FormRead, FormWrite, FormPublish,
        MasterRead, MasterWrite,
        WorkflowRead, WorkflowWrite,
        SubmissionCreate, SubmissionReadOwn, SubmissionReadAll, SubmissionApprove,
        SubmissionApproveAny,
        UserRead, UserWrite,
        SystemDatabaseRead, SystemDatabaseManage
    ];

    /// <summary>
    /// Seed mapping only — persisted as role claims on first run. After that the
    /// database is the source of truth and this array is not consulted again.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> DefaultRoleGrants { get; } =
        new Dictionary<string, string[]>
        {
            [AppRoles.Administrator] = All,
            [AppRoles.Employee] =
            [
                ModuleRead, FormRead, MasterRead,
                SubmissionCreate, SubmissionReadOwn
            ],
            [AppRoles.Manager] =
            [
                ModuleRead, FormRead, MasterRead,
                SubmissionCreate, SubmissionReadOwn, SubmissionReadAll, SubmissionApprove
            ],
            [AppRoles.SafetyOfficer] =
            [
                ModuleRead, FormRead, MasterRead,
                SubmissionCreate, SubmissionReadOwn, SubmissionReadAll, SubmissionApprove
            ]
        };
}
