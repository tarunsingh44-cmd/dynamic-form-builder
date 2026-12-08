import { Routes } from '@angular/router';
import { anonymousOnlyGuard, authGuard, permissionGuard } from './core/auth/auth.guards';
import { Permission } from './core/auth/auth.models';
import { setupDoneGuard, setupRequiredGuard } from './core/setup/setup.guards';

/**
 * Phase 1 routing: an anonymous login route and an authenticated shell.
 *
 * From Phase 2 the shell's children grow (admin config, builder, dynamic form,
 * submissions) but the shape stays: everything authenticated hangs off the shell,
 * every feature is lazy-loaded.
 */
export const routes: Routes = [
  // Phase 12B — first-time setup of a new installation (no database yet). Outside the
  // shell and without a session: there are no users before it has run.
  {
    path: 'setup',
    canActivate: [setupRequiredGuard],
    title: 'Setup',
    loadComponent: () => import('./features/setup/setup.page').then((m) => m.SetupPage),
  },
  {
    path: 'login',
    canActivate: [setupDoneGuard, anonymousOnlyGuard],
    title: 'Sign in',
    loadComponent: () =>
      import('./features/auth/login.component').then((m) => m.LoginComponent),
  },
  {
    path: '',
    canActivate: [setupDoneGuard, authGuard],
    loadComponent: () => import('./layout/shell.component').then((m) => m.ShellComponent),
    children: [
      {
        path: '',
        pathMatch: 'full',
        title: 'Dashboard',
        loadComponent: () =>
          import('./features/home/dashboard.component').then((m) => m.DashboardComponent),
      },
      {
        path: 'change-password',
        title: 'Change password',
        loadComponent: () =>
          import('./features/auth/change-password.component').then(
            (m) => m.ChangePasswordComponent,
          ),
      },
      // Phase 2 — configuration.
      //
      // These guards require the WRITE permission, not read. The read permissions
      // (module.read, form.read, master.read) exist so an ordinary user can see
      // modules in the sidebar and open a form to fill in; they are not a licence
      // to open the configuration screens. The sidebar already hides these entries
      // on the same rule, and the server enforces it a third time on every call.
      {
        path: 'admin/modules',
        title: 'Modules',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.ModuleWrite] },
        loadComponent: () =>
          import('./features/admin/modules/modules.page').then((m) => m.ModulesPage),
      },
      {
        path: 'admin/forms',
        title: 'Forms',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.FormWrite] },
        loadComponent: () => import('./features/admin/forms/forms.page').then((m) => m.FormsPage),
      },
      {
        // Phase 4's drag-and-drop builder, on the same route Phase 3's temporary
        // JSON editor used. Same GET, same PUT, same payload — only the editor
        // changed, which is what made the swap a one-line edit here.
        path: 'admin/forms/:formId/structure',
        title: 'Form builder',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.FormWrite] },
        loadComponent: () =>
          import('./features/admin/forms/builder/form-builder.page').then(
            (m) => m.FormBuilderPage,
          ),
      },
      // Phase 8 — approval routes. Two screens for every form in the product:
      // the list, and the step designer. Nothing here names a form.
      {
        path: 'admin/workflows',
        pathMatch: 'full',
        title: 'Workflows',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.WorkflowWrite] },
        loadComponent: () =>
          import('./features/admin/workflows/workflows.page').then((m) => m.WorkflowsPage),
      },
      {
        path: 'admin/workflows/:workflowId/steps',
        title: 'Workflow steps',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.WorkflowRead] },
        loadComponent: () =>
          import('./features/admin/workflows/workflow-steps.page').then(
            (m) => m.WorkflowStepsPage,
          ),
      },
      {
        path: 'admin/masters',
        title: 'Master data',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.MasterWrite] },
        loadComponent: () =>
          import('./features/admin/masters/masters.page').then((m) => m.MastersPage),
      },
      {
        path: 'admin/masters/:masterId/values',
        title: 'Master values',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.MasterWrite] },
        loadComponent: () =>
          import('./features/admin/masters/master-values.page').then((m) => m.MasterValuesPage),
      },

      // One route for every business module that will ever exist. The segment is
      // the module's code, so nothing here names a module.
      {
        path: 'modules/:moduleCode',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.ModuleRead] },
        loadComponent: () =>
          import('./features/modules/module-home.component').then((m) => m.ModuleHomeComponent),
      },
      {
        // One route for every form in the product. The renderer does the rest.
        path: 'modules/:moduleCode/forms/:formCode',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.FormRead] },
        loadComponent: () =>
          import('./features/modules/form-fill.component').then((m) => m.FormFillComponent),
      },

      // Phase 7 — submissions. Three routes for every filled-in form in the
      // product: the list, the read-only record, and resuming a draft. Nothing
      // here names a module or a form.
      {
        path: 'submissions',
        pathMatch: 'full',
        title: 'Submissions',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.SubmissionReadOwn] },
        loadComponent: () =>
          import('./features/submissions/submissions.page').then((m) => m.SubmissionsPage),
      },
      {
        // The SAME component the form is filled in with, resuming a saved draft.
        // A second "edit submission" component would be a second set of rule and
        // formula bugs.
        path: 'submissions/:submissionId/edit',
        title: 'Edit submission',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.SubmissionCreate] },
        loadComponent: () =>
          import('./features/modules/form-fill.component').then((m) => m.FormFillComponent),
      },
      {
        path: 'submissions/:submissionId',
        title: 'Submission',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.SubmissionReadOwn] },
        loadComponent: () =>
          import('./features/submissions/submission-detail.page').then(
            (m) => m.SubmissionDetailPage,
          ),
      },

      // Phase 9 — people and roles. The sidebar has offered "Users & Roles" since
      // Phase 1; until now it led to "Page not found". Read permission opens the
      // screens; every change needs user.write, checked again on the server.
      {
        path: 'admin/users',
        title: 'Users',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.UserRead] },
        loadComponent: () =>
          import('./features/admin/users/users.page').then((m) => m.UsersPage),
      },
      {
        path: 'admin/roles',
        title: 'Roles',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.UserRead] },
        loadComponent: () =>
          import('./features/admin/roles/roles.page').then((m) => m.RolesPage),
      },

      // Phase 12C — which database the engine runs on, its updates, and moving it.
      // Read permission opens the page; every change needs system.database.manage,
      // checked again on the server.
      {
        path: 'admin/database',
        title: 'Database',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.SystemDatabaseRead] },
        loadComponent: () =>
          import('./features/admin/database/database.page').then((m) => m.DatabasePage),
      },

      // Phase 8 — the approver's inbox. One screen for every form in the product;
      // the decision itself is taken on the submission, not here.
      {
        path: 'approvals',
        title: 'Pending approvals',
        canActivate: [permissionGuard],
        data: { permissions: [Permission.SubmissionApprove] },
        loadComponent: () =>
          import('./features/approvals/approvals.page').then((m) => m.ApprovalsPage),
      },

      {
        path: 'forbidden',
        title: 'Not allowed',
        data: {
          icon: 'block',
          title: 'You do not have access to that',
          body: 'Your roles do not grant the permission this screen needs. Ask an administrator if you think that is wrong.',
        },
        loadComponent: () =>
          import('./features/errors/message-page.component').then((m) => m.MessagePageComponent),
      },
      {
        path: '**',
        title: 'Not found',
        data: {
          icon: 'search_off',
          title: 'Page not found',
          body: 'The address you opened does not match any screen in this application.',
        },
        loadComponent: () =>
          import('./features/errors/message-page.component').then((m) => m.MessagePageComponent),
      },
    ],
  },
];
