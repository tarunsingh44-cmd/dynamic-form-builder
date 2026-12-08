import { BreakpointObserver, Breakpoints } from '@angular/cdk/layout';
import { Component, ViewChild, computed, inject, signal } from '@angular/core';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatMenuModule } from '@angular/material/menu';
import { MatSidenav, MatSidenavModule } from '@angular/material/sidenav';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { map } from 'rxjs';
import { AuthService } from '../core/auth/auth.service';
import { Permission } from '../core/auth/auth.models';
import { AppConfigService } from '../core/config/app-config';
import { NavigationService } from '../core/layout/navigation.service';
import { ModuleService } from '../core/services/configuration.services';
import { ApprovalService } from '../core/services/workflow.service';

/**
 * Application chrome: toolbar, sidenav, router outlet.
 *
 * Every authenticated route renders inside this shell, including the form builder
 * and the end-user dynamic form, so there is one layout to maintain.
 */
@Component({
  selector: 'app-shell',
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    MatToolbarModule,
    MatSidenavModule,
    MatListModule,
    MatIconModule,
    MatButtonModule,
    MatMenuModule,
    MatDividerModule,
    MatTooltipModule,
    MatBadgeModule,
  ],
  templateUrl: './shell.component.html',
  styleUrl: './shell.component.scss',
})
export class ShellComponent {
  private readonly breakpoints = inject(BreakpointObserver);
  private readonly navigation = inject(NavigationService);
  private readonly config = inject(AppConfigService);

  private readonly modules = inject(ModuleService);
  private readonly approvals = inject(ApprovalService);

  protected readonly auth = inject(AuthService);
  protected readonly sections = this.navigation.sections;

  constructor() {
    // Load the module list once the authenticated shell mounts. A failure here is
    // not fatal: the engine's own sections still render, so the admin can go and
    // fix whatever is wrong.
    this.modules.loadNavigation().subscribe({
      next: (modules) => this.navigation.setModulesFromApi(modules),
      error: () => this.navigation.setModulesFromApi([]),
    });

    // Phase 8 — the count behind the Pending Approvals badge. Asked for once, then
    // kept current by the approval service itself whenever a decision is taken, so
    // the sidebar is not polling.
    if (this.auth.hasPermission(Permission.SubmissionApprove)) {
      this.approvals.refreshCount().subscribe({ error: () => undefined });
    }
  }

  /**
   * The badge for a nav entry, or null for none.
   *
   * Keyed by route rather than by label so it survives renaming the entry, and
   * driven by a signal the approval service owns — the shell has no idea what an
   * approval is beyond "a number that belongs on this route".
   */
  protected badgeFor(route: string): number | null {
    if (route !== '/approvals') {
      return null;
    }

    const count = this.approvals.pendingCount();
    return count > 0 ? count : null;
  }

  @ViewChild('sidenav') private sidenav?: MatSidenav;

  /** Under the medium breakpoint the drawer becomes an overlay instead of a rail. */
  protected readonly isHandset = toSignal(
    this.breakpoints
      .observe([Breakpoints.XSmall, Breakpoints.Small])
      .pipe(map((state) => state.matches)),
    { initialValue: false },
  );

  protected readonly collapsed = signal(false);

  protected readonly appName = computed(() => this.config.appName);
  protected readonly tenantName = computed(() => this.config.tenantName);

  protected readonly initials = computed(() => {
    const name = this.auth.user()?.fullName?.trim();
    if (!name) {
      return '?';
    }

    return name
      .split(/\s+/)
      .slice(0, 2)
      .map((part) => part[0]?.toUpperCase() ?? '')
      .join('');
  });

  protected toggleSidenav(): void {
    if (this.isHandset()) {
      void this.sidenav?.toggle();
      return;
    }

    this.collapsed.update((value) => !value);
  }

  protected closeIfHandset(): void {
    if (this.isHandset()) {
      void this.sidenav?.close();
    }
  }

  protected signOut(): void {
    this.auth.logout();
  }
}
