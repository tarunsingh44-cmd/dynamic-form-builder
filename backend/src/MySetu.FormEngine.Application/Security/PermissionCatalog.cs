namespace MySetu.FormEngine.Application.Security;

/// <summary>One permission as the role editor shows it.</summary>
public sealed record PermissionInfo(string Code, string Group, string Label, string Description);

/// <summary>
/// What each permission means, in words an administrator can act on.
///
/// Lives on the server beside <see cref="Permissions"/> so the role editor in Angular
/// carries no list of its own: it asks for this catalogue and draws what comes back.
/// Adding a permission to the engine means adding it to <see cref="Permissions.All"/>
/// and a line here — the screen follows without a change.
///
/// Every code in <see cref="Permissions.All"/> must appear here exactly once; the
/// smoke checks hold that line.
/// </summary>
public static class PermissionCatalog
{
    public static IReadOnlyList<PermissionInfo> All { get; } =
    [
        new(Permissions.ModuleRead, "Configuration", "See modules",
            "Needed to see modules in the sidebar and open their forms. Almost everybody needs it."),
        new(Permissions.ModuleWrite, "Configuration", "Configure modules",
            "Create, rename, reorder and retire modules."),
        new(Permissions.FormRead, "Configuration", "Open forms",
            "Needed to fill a form in. Almost everybody needs it."),
        new(Permissions.FormWrite, "Configuration", "Design forms",
            "Create forms and edit their fields, tables, rules and formulas in the builder."),
        new(Permissions.FormPublish, "Configuration", "Publish forms",
            "Make a form available to end users, or take it back to draft."),
        new(Permissions.MasterRead, "Configuration", "Read master lists",
            "Needed for dropdowns to load. Almost everybody needs it."),
        new(Permissions.MasterWrite, "Configuration", "Maintain master lists",
            "Add and edit departments, areas, incident types and every other list."),
        new(Permissions.WorkflowRead, "Configuration", "See approval routes",
            "Open the workflow screens without changing anything."),
        new(Permissions.WorkflowWrite, "Configuration", "Configure approval routes",
            "Create routes, add steps and publish them."),

        new(Permissions.SubmissionCreate, "Submissions", "Fill in forms",
            "Start, save and submit records."),
        new(Permissions.SubmissionReadOwn, "Submissions", "See own submissions",
            "See the records you filed yourself."),
        new(Permissions.SubmissionReadAll, "Submissions", "See everyone's submissions",
            "See every submitted record in the register, not just your own. Drafts stay private."),
        new(Permissions.SubmissionApprove, "Submissions", "Approve",
            "Use the approvals inbox and decide steps that fall to you. Holding it never lets anybody approve their own record."),
        new(Permissions.SubmissionApproveAny, "Submissions", "Approve any step (override)",
            "See every pending approval and decide it, even when it is not yours. Recorded as an override. Still never your own record."),

        new(Permissions.UserRead, "Administration", "See users and roles",
            "Open the Users & Roles screens without changing anything."),
        new(Permissions.UserWrite, "Administration", "Manage users and roles",
            "Create users, reset passwords, create roles and decide what each role may do. You can only grant permissions you hold yourself."),
        new(Permissions.SystemDatabaseRead, "Administration", "See the database",
            "Open the Database screen: which database the engine runs on, whether it is reachable, and its applied and pending updates. Never shows the password."),
        new(Permissions.SystemDatabaseManage, "Administration", "Manage the database",
            "Apply pending database updates, and point the engine at the same database on another server or with a new password. Updates change the live database; a new connection restarts the API.")
    ];
}
