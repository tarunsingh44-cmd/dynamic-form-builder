import { Injectable, computed, inject, signal } from '@angular/core';
import { AuthService } from '../auth/auth.service';
import { Permission } from '../auth/auth.models';
import { ModuleNavigation } from '../models/configuration.models';

export interface NavItem {
  label: string;
  icon: string;
  route: string;
  /** Any one of these permissions is enough to see the item. Empty = always visible. */
  permissions?: string[];
}

export interface NavSection {
  title: string;
  items: NavItem[];
}

/**
 * Builds the sidenav.
 *
 * Two distinct sources, on purpose:
 *  - engine chrome (Administration, My Work) is part of the product, so it lives here;
 *  - business modules (Safety Monthly Report, Vehicle Inspection, ...) are DATA and
 *    are loaded from /api/modules in Phase 2. No business module name is ever written
 *    into this file.
 */
@Injectable({ providedIn: 'root' })
export class NavigationService {
  private readonly auth = inject(AuthService);

  /** Filled from the modules API in Phase 2; empty until then. */
  private readonly moduleItems = signal<NavItem[]>([]);

  private readonly engineSections: NavSection[] = [
    {
      title: 'My Work',
      items: [
        { label: 'Dashboard', icon: 'dashboard', route: '/' },
        {
          label: 'My Submissions',
          icon: 'assignment',
          route: '/submissions',
          permissions: [Permission.SubmissionReadOwn],
        },
        {
          label: 'Pending Approvals',
          icon: 'how_to_reg',
          route: '/approvals',
          permissions: [Permission.SubmissionApprove],
        },
      ],
    },
    {
      title: 'Configuration',
      items: [
        {
          label: 'Modules',
          icon: 'widgets',
          route: '/admin/modules',
          permissions: [Permission.ModuleWrite],
        },
        {
          label: 'Forms',
          icon: 'dynamic_form',
          route: '/admin/forms',
          permissions: [Permission.FormWrite],
        },
        {
          label: 'Master Data',
          icon: 'list_alt',
          route: '/admin/masters',
          permissions: [Permission.MasterWrite],
        },
        {
          label: 'Workflows',
          icon: 'account_tree',
          route: '/admin/workflows',
          permissions: [Permission.WorkflowWrite],
        },
      ],
    },
    {
      title: 'Administration',
      items: [
        {
          label: 'Users & Roles',
          icon: 'people',
          route: '/admin/users',
          permissions: [Permission.UserRead],
        },
        {
          label: 'Database',
          icon: 'storage',
          route: '/admin/database',
          permissions: [Permission.SystemDatabaseRead],
        },
      ],
    },
  ];

  /** Permission-filtered sections; empty sections are dropped. */
  readonly sections = computed<NavSection[]>(() => {
    const visible = this.engineSections
      .map((section) => ({
        title: section.title,
        items: section.items.filter((item) => this.isVisible(item)),
      }))
      .filter((section) => section.items.length > 0);

    const modules = this.moduleItems().filter((item) => this.isVisible(item));

    return modules.length > 0
      ? [...visible.slice(0, 1), { title: 'Modules', items: modules }, ...visible.slice(1)]
      : visible;
  });

  /** Called by the modules feature once /api/modules has answered. */
  setModuleItems(items: NavItem[]): void {
    this.moduleItems.set(items);
  }

  /**
   * Phase 2: turns what /api/modules/navigation returned into sidebar entries.
   *
   * This is the whole point of the module table — the labels, icons, order and
   * routes below all come from the database, and this file contains no business
   * module name.
   */
  setModulesFromApi(modules: ModuleNavigation[]): void {
    this.moduleItems.set(
      modules.map((module) => ({
        label: module.name,
        icon: module.icon || 'folder',
        route: `/modules/${module.routeSegment}`,
        permissions: [Permission.ModuleRead],
      })),
    );
  }

  private isVisible(item: NavItem): boolean {
    return !item.permissions?.length || this.auth.hasAnyPermission(item.permissions);
  }
}
